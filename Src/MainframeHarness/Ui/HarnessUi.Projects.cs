using System.Text;
using MainframeEngine;
using MainframeHarness.Core.Projects;
using MainframeHarness.Core.Settings;

namespace MainframeHarness.Ui;

internal sealed partial class HarnessUi
{
    private HarnessSettings _settings = new();
    private readonly List<ProjectState> _projects = [];

    /// <summary>Every project visited this run, by path: switching workspace keeps its sessions alive.</summary>
    private readonly Dictionary<string, ProjectState> _projectStates = new(StringComparer.Ordinal);
    private ProjectState? _current;
    private DateTime _lastAllStatus;
    private int _statusCursor;

    private void RegisterProjectActions(Action<string, Action<string?>> on)
    {
        on("select-project", arg => SelectProject(arg));
        on("refresh-projects", _ => { ScanProjects(); SetStatus($"{_projects.Count} projects"); });
        on("open-vscode", _ => { if (CurrentPath is { } p) _ui.Run(() => _launcher.OpenInVsCodeAsync(p), r => ReportResult(r, "Opened in VS Code")); });
        on("open-terminal", _ => { if (CurrentPath is { } p) _ui.Run(() => _launcher.OpenTerminalAsync(p), r => ReportResult(r, null)); });
        on("open-finder", _ => { if (CurrentPath is { } p) _ui.Run(() => _launcher.RevealInFinderAsync(p), r => ReportResult(r, null)); });
        on("open-github", _ => OpenGitHub(null));
    }

    private string? CurrentPath => _current?.Info.Path;

    private void LoadSettingsAndProjects()
    {
        _settings = HarnessSettings.Load(HarnessSettings.DefaultPath);
        // Before SelectProject: the tabs it restores take their model from the settings.
        if (_options.Model is { } model)
            _settings.Model = model;
        ExpandLegacyRoots();
        ScanProjects();
        var wanted = _options.Project is { } p ? Path.GetFullPath(p) : _settings.LastProject;
        SelectProject(_projects.FirstOrDefault(x => PathEquals(x.Info.Path, wanted))?.Info.Path ?? _projects.FirstOrDefault()?.Info.Path);
        // A folder outside the roots opens too (a test repository for a check run).
        if (_options.Project is { } extra && (_current is null || !PathEquals(_current.Info.Path, Path.GetFullPath(extra))) && Directory.Exists(extra))
        {
            _projects.Add(new ProjectState(new ProjectInfo(Path.GetFileName(extra.TrimEnd('/')), Path.GetFullPath(extra), false, false)));
            SelectProject(Path.GetFullPath(extra));
        }

        var perm = GetElementById("perm-mode");
        if (perm is not null && _settings.PermissionMode is { } mode)
            perm.Value = mode;
    }

    private void SaveSettings()
    {
        if (_options.ScreenshotPath is not null)
            return; // a screenshot run must not change the owner's settings
        _settings.LastProject = CurrentPath;
        _settings.OpenSessions = _projectStates.Values
            .Where(p => p.Sessions.Any(s => s.SessionId is not null))
            .ToDictionary(p => p.Info.Path, p => p.Sessions.Where(s => s.SessionId is not null).Select(s => SavedSessionEntry(p, s)).ToList());
        try
        {
            _settings.Save(HarnessSettings.DefaultPath);
        }
        catch (IOException e)
        {
            Log.Warning($"[Harness] Settings not saved: {e.Message}");
        }
    }

    /// <summary>
    /// Settings from when a workspace scanned root folders: each root's repositories become folders of their own, so
    /// the list is the user's to edit. Runs once, then the roots are gone.
    /// </summary>
    private void ExpandLegacyRoots()
    {
        var hidden = new HashSet<string>(_settings.HiddenProjects, StringComparer.Ordinal);
        foreach (var workspace in _settings.Workspaces.Where(w => w.Roots.Count > 0))
        {
            foreach (var found in ProjectScanner.Scan(workspace.Roots, hidden))
                if (!workspace.Folders.Contains(found.Path, StringComparer.Ordinal))
                    workspace.Folders.Add(found.Path);
            workspace.Roots.Clear();
        }
    }

    private void ScanProjects()
    {
        var hidden = new HashSet<string>(_settings.HiddenProjects, StringComparer.Ordinal);
        var found = ProjectScanner.Scan([], _settings.Current.Folders, hidden);
        if (_options.ShowProjects is { } only)
            found = found.Where(p => only.Contains(p.Name, StringComparer.Ordinal)).ToList();
        foreach (var p in _projects)
            _projectStates[p.Info.Path] = p;
        _projects.Clear();
        foreach (var info in found)
        {
            if (!_projectStates.TryGetValue(info.Path, out var existing))
                _projectStates[info.Path] = existing = new ProjectState(info);
            _projects.Add(existing);
        }
        if (_current is not null && !_projects.Contains(_current))
            _projects.Insert(0, _current);
        _lastAllStatus = DateTime.MinValue;
        RenderProjects();
    }

    private void SelectProject(string? path)
    {
        var project = _projects.FirstOrDefault(p => PathEquals(p.Info.Path, path));
        if (project is null)
            return;
        _current = project;
        _selectedChange = null;
        _gvSelected = 0;
        _gvLog = null;
        CloseDoc();
        RestoreSessions(project);
        RefreshStatus(project);
        RefreshPullRequest(project);
        LoadRecipes(project);
        LoadDocsAndWorkflow(project);
        RenderProjects();
        RenderHeader();
        RenderSessions(force: true);
        if (_gitViewOpen)
            RefreshGitView();
    }

    private void TickProjects()
    {
        if (_current is { } cur && !cur.StatusLoading && (DateTime.UtcNow - cur.StatusTime).TotalSeconds > 4)
            RefreshStatus(cur);

        // Other projects: one status refresh every half second, round robin, then rest for 30 s.
        if (_projects.Count > 0 && (DateTime.UtcNow - _lastAllStatus).TotalSeconds > 0.5)
        {
            if (_statusCursor >= _projects.Count)
            {
                if ((DateTime.UtcNow - _lastAllStatus).TotalSeconds < 30)
                    return;
                _statusCursor = 0;
            }

            var p = _projects[_statusCursor++];
            if (p != _current && !p.StatusLoading)
                RefreshStatus(p);
            _lastAllStatus = DateTime.UtcNow;
        }
    }

    private void RefreshStatus(ProjectState project)
    {
        project.StatusTime = DateTime.UtcNow;
        if (!project.IsGit)
            return;
        project.StatusLoading = true;
        _ui.Run(() => project.Git.StatusAsync(), status =>
        {
            project.StatusLoading = false;
            project.StatusTime = DateTime.UtcNow;
            var changed = project.Status is null || !SameStatus(project.Status, status);
            project.Status = status;
            if (changed)
            {
                if (project == _current)
                    ForgetWorkingPictures();
                RenderProjects();
                if (project == _current)
                {
                    RenderHeader();
                    RenderChanges();
                }
            }
        });
    }

    private static bool SameStatus(Core.Git.GitStatus a, Core.Git.GitStatus b) =>
        a.Branch == b.Branch && a.Ahead == b.Ahead && a.Behind == b.Behind && a.Entries.Count == b.Entries.Count &&
        a.Entries.Zip(b.Entries).All(x => x.First == x.Second);

    private void RenderProjects()
    {
        var sb = new StringBuilder();
        foreach (var p in _projects)
        {
            var sel = p == _current ? " sel" : "";
            var branch = p.Status?.Branch ?? (p.Status?.IsDetached == true ? "detached" : "…");
            var meta = !p.IsGit ? "folder · no Git" : p.Status is null ? "" : p.ChangeCount == 0 ? $"{branch} · clean" : $"{branch} · {p.ChangeCount} changed";
            if (p.PullRequest is not null)
                meta += " · PR";
            var dot = p.Sessions.Any(s => s.State == Core.Claude.SessionState.NeedsYou) ? "needs"
                : p.Sessions.Any(s => s.State == Core.Claude.SessionState.Working) ? "working"
                : p.PullRequest is not null ? "pr" : p.ChangeCount > 0 ? "changed" : "";
            sb.Append($"<div class=\"proj{sel}\" {Markup.Act("select-project", p.Info.Path)}>")
              .Append($"<div class=\"dot {dot}\"></div><div class=\"pname ellipsis\">{Markup.E(p.Info.Name)}</div>")
              .Append($"<div class=\"meta ellipsis\">{Markup.E(meta)}</div></div>");
        }

        if (_projects.Count == 0)
            sb.Append("<div class=\"dim small\">No folders in this workspace yet: use + to add one, or File &gt; Add All Projects in Folder.</div>");
        SetRml("project-list", sb.ToString());
    }

    /// <summary>
    /// The switcher: the workspace in view, and a menu of the others. Making, renaming and deleting them lives in
    /// Settings, so this stays a switch. (It is a menu, not a select: RmlUi keeps a select's old options when its RML
    /// is replaced, which showed every workspace twice.)
    /// </summary>
    private void RenderWorkspaces()
    {
        SetRml("workspace-btn", Markup.E(_settings.Current.Name));
        SetHidden("workspace-menu", !_workspaceMenuOpen);
        if (!_workspaceMenuOpen)
            return;
        var sb = new StringBuilder("<div class=\"label\">WORKSPACE</div>");
        foreach (var w in _settings.Workspaces)
            sb.Append($"<div class=\"mrow{(w == _settings.Current ? " sel" : "")}\" {Markup.Act("workspace", w.Name)}>{Markup.E(w.Name)}")
              .Append($" <span class=\"dim small\">{w.Folders.Count} folders</span></div>");
        sb.Append($"<div class=\"mrow\" {Markup.Act("settings")}>Manage workspaces…</div>");
        SetRml("workspace-menu", sb.ToString());
    }

    /// <summary>Shows another workspace: its own folders, its own projects, the sessions they had left running.</summary>
    private void SwitchWorkspace(string name)
    {
        _workspaceMenuOpen = false;
        if (name == _settings.Current.Name)
        {
            RenderWorkspaces();
            return;
        }

        _settings.CurrentWorkspace = name;
        _current = null;
        SaveSettings();
        ScanProjects();
        SelectProject(_projects.FirstOrDefault()?.Info.Path);
        RenderWorkspaces();
        RenderHeader();
        RenderSessions(force: true);
        SetStatus($"{name}: {_projects.Count} projects");
    }

    private void NewWorkspace() => ShowDialog("New workspace", "A workspace is its own set of project folders.", "", "Create", name =>
    {
        if (!NameIsFree(name))
            return;
        _settings.Workspaces.Add(new Workspace { Name = name });
        SwitchWorkspace(name);
        RenderSettings();
    });

    private void RenameWorkspace(Workspace workspace) => ShowDialog("Rename workspace", "", workspace.Name, "Rename", name =>
    {
        if (!NameIsFree(name))
            return;
        var wasCurrent = workspace == _settings.Current;
        workspace.Name = name;
        if (wasCurrent)
            _settings.CurrentWorkspace = name;
        SaveSettings();
        RenderWorkspaces();
        RenderSettings();
    });

    /// <summary>Removes the workspace from the list; the folders on disk are not touched.</summary>
    private void DeleteWorkspace(Workspace workspace)
    {
        if (_settings.Workspaces.Count < 2)
        {
            SetStatus("The last workspace cannot be deleted.", error: true);
            return;
        }

        Confirm("Delete workspace", $"Remove the workspace {workspace.Name} and its list of folders? The folders themselves are not touched.", "Delete", () =>
        {
            var wasCurrent = workspace == _settings.Current;
            _settings.Workspaces.Remove(workspace);
            if (wasCurrent)
                SwitchWorkspace(_settings.Workspaces[0].Name);
            else
                SaveSettings();
            RenderWorkspaces();
            RenderSettings();
        });
    }

    private bool NameIsFree(string name)
    {
        if (name.Length == 0)
            SetStatus("A workspace needs a name.", error: true);
        else if (_settings.Workspaces.Any(w => w.Name == name))
            SetStatus($"There is already a workspace called {name}.", error: true);
        else
            return true;
        return false;
    }

    private void RenderHeader()
    {
        var p = _current;
        SetText("project-name", p?.Info.Name ?? "No project");
        SetText("project-path", p?.Info.Path.Replace(Home, "~", StringComparison.Ordinal) ?? "");
        var s = p?.Status;
        var branch = s is null ? "" : s.IsDetached ? "detached HEAD" : s.Branch ?? "";
        if (s is not null && (s.Ahead > 0 || s.Behind > 0))
            branch += "  " + Markup.AheadBehind(s.Ahead, s.Behind);
        SetText("project-branch", branch);
        SetText("gv-title", p?.Info.Name ?? "");
        SetText("gv-branch", branch);
    }

    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static bool PathEquals(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a.TrimEnd('/'), b.TrimEnd('/'), StringComparison.Ordinal);

    private void ReportResult(Core.Process.ProcessResult result, string? success)
    {
        if (!result.Success)
            SetStatus(result.Message.Length > 0 ? result.Message : $"Failed: {result.CommandLine}", error: true);
        else if (success is not null)
            SetStatus(success);
    }
}
