using MainframeEngine;
using MainframeEngine.UI.Rml;
using MainframeHarness.Platform;

namespace MainframeHarness.Ui;

/// <summary>
/// Commands shared by the menu bar, buttons and keys: opening folders, the project list, edit keys. The macOS menu bar
/// queues command names in <see cref="MacNative.Commands"/>; <see cref="DrainCommands"/> runs them each frame.
/// </summary>
internal sealed partial class HarnessUi
{
    private static readonly MenuMods CmdShift = MenuMods.Cmd | MenuMods.Shift;

    private void InstallMenuBar()
    {
        const string app = "Mainframe Harness";
        MacNative.InstallMenuBar(
        [
            (app, [
                new("About " + app, "about"),
                MenuEntry.Separator,
                new("Settings…", "settings", ","),
                MenuEntry.Separator,
                new("Hide " + app, Key: "h", Selector: "hide:"),
                new("Hide Others", Key: "h", Mods: MenuMods.Cmd | MenuMods.Option, Selector: "hideOtherApplications:"),
                new("Show All", Selector: "unhideAllApplications:"),
                MenuEntry.Separator,
                new("Quit " + app, Key: "q", Selector: "terminate:"),
            ]),
            ("File", [
                new("Open Folder…", "open-folder", "o"),
                new("Add Projects Folder…", "add-root", "o", CmdShift),
                MenuEntry.Separator,
                new("New Claude Session", "session-new", "t"),
                new("Close Session", "close-session", "w"),
                MenuEntry.Separator,
                new("Remove Project from List", "remove-project"),
                new("Rescan Projects", "refresh-projects", "r"),
            ]),
            ("Edit", [
                new("Undo", "edit-undo", "z"),
                new("Redo", "edit-redo", "z", CmdShift),
                MenuEntry.Separator,
                new("Cut", "edit-cut", "x"),
                new("Copy", "edit-copy", "c"),
                new("Paste", "edit-paste", "v"),
                new("Select All", "edit-select-all", "a"),
            ]),
            ("View", [
                new("Git View", "toggle-git-view", "g"),
                MenuEntry.Separator,
                new("Git Panel", "side-git", "1"),
                new("Docs Panel", "side-docs", "2"),
                new("Workflow Panel", "side-flow", "3"),
                MenuEntry.Separator,
                new("Choose Model…", "pick-model", "m", CmdShift),
                new("Reset Panel Sizes", "reset-layout"),
            ]),
            ("Go", [
                new("Jump To…", "jump", "k"),
                MenuEntry.Separator,
                new("Previous Project", "prev-project", "["),
                new("Next Project", "next-project", "]"),
                MenuEntry.Separator,
                new("Open in VS Code", "open-vscode", "e", CmdShift),
                new("Open on GitHub", "open-github", "g", CmdShift),
                new("Open in Terminal", "open-terminal", "t", CmdShift),
                new("Reveal in Finder", "open-finder", "r", CmdShift),
            ]),
            ("Window", [
                new("Minimize", Key: "m", Selector: "performMiniaturize:"),
                new("Zoom", Selector: "performZoom:"),
                new("Enter Full Screen", Key: "f", Mods: MenuMods.Cmd | MenuMods.Ctrl, Selector: "toggleFullScreen:"),
                MenuEntry.Separator,
                new("Bring All to Front", Selector: "arrangeInFront:"),
            ]),
            ("Help", [
                new(app + " on GitHub", "help-repo"),
                new("Claude Code Docs", "help-claude"),
            ]),
        ]);
    }

    private void RegisterCommandActions(Action<string, Action<string?>> on)
    {
        on("open-folder", _ => OpenFolder());
        on("add-root", _ => AddProjectsFolder());
        on("remove-project", _ => RemoveProject());
        on("close-session", _ => { if (_current is { ActiveSession: >= 0 } p) _actions["session-close"](p.ActiveSession.ToString(System.Globalization.CultureInfo.InvariantCulture)); });
        on("toggle-git-view", _ => _actions[_gitViewOpen ? "hide-git-view" : "show-git-view"](null));
        on("side-git", _ => _actions["side-tab"]("git"));
        on("side-docs", _ => _actions["side-tab"]("docs"));
        on("side-flow", _ => _actions["side-tab"]("flow"));
        on("jump", _ => GetElementById("jump")?.Focus());
        on("prev-project", _ => StepProject(-1));
        on("next-project", _ => StepProject(1));
        on("about", _ => OpenUrl("https://github.com/Mainframe-Games/mainframe-harness"));
        on("help-repo", _ => OpenUrl("https://github.com/Mainframe-Games/mainframe-harness#readme"));
        on("help-claude", _ => OpenUrl("https://docs.claude.com/en/docs/claude-code/overview"));
        // Checks without a keyboard: focus a field, type, press Return through RmlUi (the real keydown path).
        on("type-enter", arg =>
        {
            if (arg?.Split('=', 2) is not [var id, var text] || GetElementById(id) is not { } field) return;
            field.Focus();
            field.Value = text;
            SendKey(RmlKey.Return, RmlKeyModifiers.None, editCommand: false);
        });
        on("edit-undo", _ => SendEditKey(RmlKey.Z, RmlKeyModifiers.Ctrl));
        on("edit-redo", _ => SendEditKey(RmlKey.Y, RmlKeyModifiers.Ctrl));
        on("edit-cut", _ => SendEditKey(RmlKey.X, RmlKeyModifiers.Ctrl));
        on("edit-copy", _ => SendEditKey(RmlKey.C, RmlKeyModifiers.Ctrl));
        on("edit-paste", _ => SendEditKey(RmlKey.V, RmlKeyModifiers.Ctrl));
        on("edit-select-all", _ => SendEditKey(RmlKey.A, RmlKeyModifiers.Ctrl));
    }

    private void DrainCommands()
    {
        while (MacNative.Commands.TryDequeue(out var command))
        {
            if (_actions.TryGetValue(command, out var handler))
            {
                try { handler(null); }
                catch (Exception e) { SetStatus($"{command}: {e.Message}", error: true); }
            }
        }
    }

    /// <summary>
    /// The Edit menu takes ⌘X/C/V/A/Z before the window sees them; RmlUi's text fields only know the Ctrl shortcuts, so
    /// the key goes to the focused field as Ctrl+key (which also makes ⌘C/⌘V work at all in RmlUi on macOS).
    /// </summary>
    private void SendEditKey(RmlKey key, RmlKeyModifiers modifiers) => SendKey(key, modifiers, editCommand: true);

    private void SendKey(RmlKey key, RmlKeyModifiers modifiers, bool editCommand)
    {
        if (Parent is UiLayer { Context: { } context })
        {
            // Not a Ctrl+key for the terminal: Paste fills its hidden input, which goes to the shell (bracketed).
            _injectingEditKey = editCommand;
            _pastePending |= editCommand && key == RmlKey.V;
            context.ProcessKeyDown(key, modifiers);
            context.ProcessKeyUp(key, modifiers);
            _injectingEditKey = false;
        }
    }

    private void OpenUrl(string url) => _ui.Run(() => _launcher.OpenUrlAsync(url), r => ReportResult(r, null));

    private void StepProject(int step)
    {
        if (_projects.Count == 0) return;
        var i = _current is null ? 0 : _projects.IndexOf(_current) + step;
        SelectProject(_projects[(i % _projects.Count + _projects.Count) % _projects.Count].Info.Path);
    }

    /// <summary>File › Open Folder: any folder, Git repository or not, is added to the list and selected.</summary>
    private void OpenFolder() => PickFolder("Open", "Open a folder as a project. It does not need to be a Git repository.", path =>
    {
        path = Path.GetFullPath(path).TrimEnd('/');
        if (!_settings.Projects.Contains(path) && !_projects.Any(p => PathEquals(p.Info.Path, path)))
            _settings.Projects.Add(path);
        _settings.HiddenProjects.Remove(path);
        SaveSettings();
        ScanProjects();
        SelectProject(path);
    });

    /// <summary>File › Add Projects Folder: every Git repository directly inside the folder is listed.</summary>
    private void AddProjectsFolder() => PickFolder("Add", "Add a folder of projects: every Git repository directly inside it is listed.", path =>
    {
        path = Path.GetFullPath(path).TrimEnd('/');
        if (!_settings.Roots.Contains(path))
            _settings.Roots.Add(path);
        SaveSettings();
        ScanProjects();
        SetStatus($"{_projects.Count} projects");
    });

    /// <summary>Removes the selected project from the list (its files are not touched).</summary>
    private void RemoveProject()
    {
        if (_current is not { } p) return;
        var path = p.Info.Path;
        if (!_settings.Projects.Remove(path))
            _settings.HiddenProjects.Add(path); // listed through a projects folder: hide it
        foreach (var s in p.Sessions) s.Dispose();
        _projects.Remove(p);
        _current = null;
        SaveSettings();
        ScanProjects();
        SelectProject(_projects.FirstOrDefault()?.Info.Path);
        SetStatus($"Removed {p.Info.Name} from the list (Settings can show it again).");
    }

    /// <summary>The native folder picker on macOS; a path prompt elsewhere.</summary>
    private void PickFolder(string prompt, string message, Action<string> onPicked)
    {
        if (MacNative.IsAvailable)
        {
            if (MacNative.PickFolder(prompt, message) is { } picked) onPicked(picked);
            return;
        }

        ShowDialog(prompt + " folder", message, "", prompt, text =>
        {
            var path = text.Trim().Replace("~", Home, StringComparison.Ordinal);
            if (Directory.Exists(path)) onPicked(path);
            else SetStatus($"Not a folder: {path}", error: true);
        });
    }
}
