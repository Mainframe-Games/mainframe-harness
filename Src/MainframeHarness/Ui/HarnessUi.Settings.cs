using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MainframeHarness.Core.Claude;
using MainframeHarness.Core.Codex;
using MainframeHarness.Core.Process;
using MainframeHarness.Core.Settings;

namespace MainframeHarness.Ui;

/// <summary>The model picker (composer button, ⇧⌘M, <c>/model</c>) and the settings window (⌘,).</summary>
internal sealed partial class HarnessUi
{
    private static readonly (string Id, string Name, string Description)[] Models =
    [
        ("", "Default", "The Claude Code default for your account"),
        ("opus", "Opus", "Most capable, for complex work"),
        ("sonnet", "Sonnet", "Fast and capable, for everyday work"),
        ("haiku", "Haiku", "Fastest, for quick answers"),
        ("claude-fable-5-2", "Fable 5.2", "claude-fable-5-2"),
    ];

    private static readonly (string Id, string Name)[] PermissionModes =
    [
        ("auto", "Auto"), ("acceptEdits", "Accept edits"), ("default", "Ask"), ("plan", "Plan"), ("bypassPermissions", "Bypass"),
    ];

    private bool _modelMenuOpen;
    private bool _workspaceMenuOpen;
    private bool _settingsOpen;

    private void RegisterSettingsActions(Action<string, Action<string?>> on)
    {
        on("pick-model", _ => { _modelMenuOpen = !_modelMenuOpen; RenderModel(); });
        on("set-model", arg =>
        {
            // From the composer's menu an empty ChatGPT session turns into a Claude one; Settings only sets the default.
            if (!_settingsOpen && _current is { Active: CodexSession s } p && CanPickAgent(s))
                ReplaceActive(p, new ClaudeSession(OptionsFor(s.Options.WorkingDirectory, null)));
            SetModel(arg ?? "");
            RenderSessions(force: true);
        });
        on("set-codex-model", arg => { if (arg is not null) SetCodexModel(arg); });
        on("custom-model", _ =>
        {
            _modelMenuOpen = false;
            RenderModel();
            ShowDialog("Custom model", "A model id or alias the claude CLI accepts (claude --model).", _settings.Model ?? "", "Use", SetModel);
        });
        on("pick-workspace", _ => { _workspaceMenuOpen = !_workspaceMenuOpen; RenderWorkspaces(); });
        on("settings", _ => { _settingsOpen = true; _workspaceMenuOpen = false; RenderWorkspaces(); RenderSettings(); });
        on("settings-ws-new", _ => NewWorkspace());
        on("settings-ws-show", arg => { if (arg is not null) { SwitchWorkspace(arg); RenderSettings(); } });
        on("settings-ws-rename", arg => { if (Named(arg) is { } w) RenameWorkspace(w); });
        on("settings-ws-delete", arg => { if (Named(arg) is { } w) DeleteWorkspace(w); });
        on("settings-close", _ => { _settingsOpen = false; RenderSettings(); });
        on("settings-remove-folder", arg => { if (arg is not null) { _settings.Current.Folders.Remove(arg); SettingsChanged(rescan: true); } });
        on("settings-unhide", arg => { if (arg is not null) { _settings.HiddenProjects.Remove(arg); SettingsChanged(rescan: true); } });
        on("settings-perm", arg =>
        {
            if (arg is null) return;
            OnPermissionModeChanged(arg);
            if (GetElementById("perm-mode") is { } perm) perm.Value = arg;
            SettingsChanged(rescan: false);
        });
        on("settings-bypass", _ =>
        {
            _settings.AllowBypassPermissions = !_settings.AllowBypassPermissions;
            if (!_settings.AllowBypassPermissions && _settings.PermissionMode == "bypassPermissions")
                _actions["settings-perm"]("auto");
            foreach (var s in _projects.SelectMany(p => p.Sessions))
            {
                if (s is ClaudeSession c)
                    c.UpdateOptions(c.Options with { AllowBypassPermissions = _settings.AllowBypassPermissions });
                else if (!_settings.AllowBypassPermissions && s.Options.PermissionMode == "bypassPermissions")
                    s.UpdateOptions(s.Options with { PermissionMode = "auto" }); // no flag of its own to take away
            }

            SettingsChanged(rescan: false);
        });
        on("settings-file", _ => { SaveSettings(); _ui.Run(() => _launcher.OpenInVsCodeAsync(Core.Settings.HarnessSettings.DefaultPath), r => ReportResult(r, null)); });
    }

    private void SettingsChanged(bool rescan)
    {
        SaveSettings();
        if (rescan) ScanProjects();
        RenderSettings();
    }

    private void SetModel(string model)
    {
        model = model.Trim();
        _modelMenuOpen = false;
        if ((model.Length == 0 ? null : model) != _settings.Model)
            OnModelChanged(model);
        SaveSettings();
        RenderModel();
        RenderSettings();
    }

    private string? _defaultModelProbe;
    private bool _defaultModelProbed;

    /// <summary>
    /// The model a choice runs as, named for people: the active session's own report, else what the CLI last reported
    /// for that choice, else (for the default) $ANTHROPIC_MODEL / ~/.claude/settings.json / the newest stored session.
    /// </summary>
    private string ModelLabel(string? choice)
    {
        var key = choice ?? "";
        if (_settings.ResolvedModels.TryGetValue(key, out var seen)) return ClaudeModels.DisplayName(seen);
        if (key.Length > 0) return ClaudeModels.DisplayName(ClaudeModels.Resolve(key));
        if (!_defaultModelProbed)
        {
            _defaultModelProbed = true;
            _defaultModelProbe = ClaudeModels.ConfiguredDefault() is { } configured ? ClaudeModels.Resolve(configured) : ClaudeModels.LastUsed();
        }

        return _defaultModelProbe is { } d ? ClaudeModels.DisplayName(d) : "Default";
    }

    private CodexCatalog? _codex;
    private DateTime _codexTime;
    private bool _codexAsked;

    /// <summary>Asks Codex for its login and models when the menu opens: every five minutes, or every few seconds while it has none to offer.</summary>
    private void RefreshCodex()
    {
        if (_codexAsked || (DateTime.UtcNow - _codexTime).TotalSeconds < (_codex is { Models.Count: > 0 } ? 300 : 5))
            return;
        _codexAsked = true;
        _ui.Run(() => CodexClient.CatalogAsync(ToolPath.Resolve("codex")), catalog =>
        {
            _codexAsked = false;
            _codexTime = DateTime.UtcNow;
            _codex = catalog;
            RenderModel();
        });
    }

    /// <summary>
    /// A ChatGPT model for the active session alone: an empty one becomes a ChatGPT session, one already on ChatGPT
    /// switches from its next message, and a Claude conversation stays with Claude.
    /// </summary>
    private void SetCodexModel(string model)
    {
        _modelMenuOpen = false;
        if (_current is not { } p)
        {
            SetStatus("Pick a project first.", error: true);
            return;
        }

        var active = p.Active ?? NewSession(p.Info.Path, null);
        if (active is ClaudeSession && CanPickAgent(active))
        {
            active = new CodexSession(CodexOptionsFor(active.Options.WorkingDirectory, null, _settings.PermissionMode));
            ReplaceActive(p, active);
        }

        if (active is CodexSession)
        {
            active.UpdateOptions(active.Options with { Model = model });
            SetStatus($"Model: {CodexModelName(active)} (applies from the next message)");
        }

        RenderSessions(force: true);
    }

    /// <summary>The model a ChatGPT session runs next, by its name in Codex's list when that has been read.</summary>
    private string CodexModelName(AgentSession s) =>
        (s.Options.Model ?? s.Model) is not { } id ? "ChatGPT" : _codex?.Models.FirstOrDefault(m => m.Id == id)?.Name ?? id;

    private void AppendCodexModels(StringBuilder sb, AgentSession? active)
    {
        sb.Append($"<div class=\"label\" style=\"margin-top: 8dp;\">CHATGPT{(_codex?.Account is { } account ? " · " + Markup.E(account) : "")}</div>");
        if (_codex is null)
            sb.Append("<div class=\"mrow dim small\">Asking Codex…</div>");
        else if (!_codex.Installed)
            sb.Append("<div class=\"mrow dim small\">Needs the Codex CLI, which did not start. Install it with: brew install --cask codex</div>");
        else if (_codex.Account is null)
            sb.Append($"<div class=\"mrow\" {Markup.Act("codex-login")}><div class=\"mname\">Log in…</div><div class=\"dim small\">Runs {AuthError.CodexLoginCommand} in the Terminal tab</div></div>");
        else
            foreach (var m in _codex.Models)
            {
                var sel = active is CodexSession && (active.Options.Model ?? active.Model) == m.Id;
                sb.Append($"<div class=\"mrow{(sel ? " sel" : "")}\" {Markup.Act("set-codex-model", m.Id)}>")
                  .Append($"<div class=\"mname\">{(sel ? Markup.Ok : "")} {Markup.E(m.Name)}</div><div class=\"dim small\">{Markup.E(m.Description)}</div></div>");
            }
    }

    private void RenderModel()
    {
        // The running session's report (system init) is the truth; remember it for the choice it ran with.
        var active = _current?.Active;
        var codex = active is CodexSession;
        if (active is ClaudeSession { Model: { } running })
            _settings.ResolvedModels[active.Options.Model ?? ""] = running;
        SetRml("model-btn", codex
            ? $"{Markup.Icon("terminal", "c-green")}{Markup.E(CodexModelName(active!))}"
            : $"{Markup.Icon("claude", "c-amber")}{Markup.E(ModelLabel(_settings.Model))}");
        SetHidden("model-menu", !_modelMenuOpen);
        if (!_modelMenuOpen) return;
        RefreshCodex();
        var sb = new StringBuilder();
        // Once a conversation has started it stays with its agent, so only that agent's models are offered.
        var free = active is null || CanPickAgent(active);
        if (free || !codex)
            AppendClaudeModels(sb, codex);
        if (free || codex)
            AppendCodexModels(sb, active);
        sb.Append(free
            ? "<div class=\"dim small\" style=\"margin-top: 6dp;\">Claude or ChatGPT is picked per session, before its first message.</div>"
            : "<div class=\"dim small\" style=\"margin-top: 6dp;\">Applies from the next message; the session resumes with the new model.</div>");
        SetRml("model-menu", sb.ToString());
    }

    private void AppendClaudeModels(StringBuilder sb, bool codex)
    {
        sb.Append("<div class=\"label\">CLAUDE</div>");
        foreach (var (id, name, description) in Models)
        {
            var sel = !codex && (id.Length == 0 ? null : id) == _settings.Model;
            var detail = id.Length == 0 ? $"Your Claude Code default: {ModelLabel(null)}" : description;
            sb.Append($"<div class=\"mrow{(sel ? " sel" : "")}\" {Markup.Act("set-model", id)}>")
              .Append($"<div class=\"mname\">{(sel ? Markup.Ok : "")} {Markup.E(name)}</div><div class=\"dim small\">{Markup.E(detail)}</div></div>");
        }

        sb.Append($"<div class=\"mrow\" {Markup.Act("custom-model")}><div class=\"mname\">Custom…</div><div class=\"dim small\">Any model id</div></div>");
    }

    private void RenderSettings()
    {
        SetHidden("settings-backdrop", !_settingsOpen);
        if (!_settingsOpen) return;
        var sb = new StringBuilder();
        sb.Append($"<div class=\"row\"><div class=\"spacer\" style=\"font-size: 16dp; font-weight: bold;\">Settings</div><div class=\"btn icon-only\" title=\"Close (Esc)\" {Markup.Act("settings-close")}>{Markup.Icon("x")}</div></div>");

        sb.Append("<div class=\"label set-h\">THEME</div><div class=\"dim small\">Dark palettes over the same stylesheet; the window repaints at once.</div>");
        foreach (var theme in Themes.All)
        {
            var on = theme.Id == _settings.Theme;
            sb.Append($"<div class=\"row set-row\"><div class=\"chip{(on ? " on" : "")}\" style=\"width: 110dp; text-align: center;\" {Markup.Act("theme", theme.Id)}>{(on ? Markup.Ok + " " : "")}{Markup.E(theme.Name)}</div>")
              .Append($"<div class=\"dim small\">{Markup.E(theme.Description)}</div></div>");
        }

        sb.Append("<div class=\"label set-h\">UI FONT</div><div class=\"dim small\">The text font; code stays in JetBrains Mono.</div>");
        foreach (var font in UiFonts.All)
        {
            var on = font == UiFonts.ById(_settings.UiFont);
            sb.Append($"<div class=\"row set-row\"><div class=\"chip{(on ? " on" : "")}\" style=\"width: 110dp; text-align: center; font-family: {font.Family};\" {Markup.Act("ui-font", font.Id)}>{(on ? Markup.Ok + " " : "")}{Markup.E(font.Name)}</div>")
              .Append($"<div class=\"dim small\">{Markup.E(font.Description)}</div></div>");
        }

        sb.Append("<div class=\"label set-h\">WORKSPACES</div><div class=\"dim small\">Each one lists its own projects; the sidebar shows one at a time.</div>");
        foreach (var w in _settings.Workspaces)
        {
            var current = w == _settings.Current;
            sb.Append($"<div class=\"row set-row\"><div class=\"spacer ellipsis\"{(current ? " style=\"font-weight: bold;\"" : "")}>{Markup.E(w.Name)}")
              .Append($" <span class=\"dim small\">{w.Folders.Count} folders{(current ? " · showing" : "")}</span></div>");
            if (!current)
                sb.Append($"<div class=\"btn\" {Markup.Act("settings-ws-show", w.Name)}>Show</div>");
            sb.Append($"<div class=\"btn\" {Markup.Act("settings-ws-rename", w.Name)}>Rename</div>");
            if (_settings.Workspaces.Count > 1)
                sb.Append($"<div class=\"btn\" {Markup.Act("settings-ws-delete", w.Name)}>Delete</div>");
            sb.Append("</div>");
        }

        sb.Append($"<div class=\"row\" style=\"margin-top: 6dp;\"><div class=\"btn\" {Markup.Act("settings-ws-new")}>{Markup.Icon("plus")}New workspace…</div></div>");

        sb.Append($"<div class=\"label set-h\">FOLDERS IN {Markup.E(_settings.Current.Name.ToUpperInvariant())}</div>")
          .Append("<div class=\"dim small\">The workspace is exactly these folders; they need not be Git repositories.</div>");
        foreach (var folder in _settings.Current.Folders)
            AppendPathRow(sb, folder, "settings-remove-folder", "Remove from the workspace");
        sb.Append($"<div class=\"row\" style=\"margin-top: 6dp;\"><div class=\"btn\" {Markup.Act("open-folder")}>{Markup.Icon("folder")}Add Folder…</div>")
          .Append($"<div class=\"btn\" {Markup.Act("add-root")}>{Markup.Icon("plus")}Add All Projects in Folder…</div></div>");

        if (_settings.HiddenProjects.Count > 0)
        {
            sb.Append("<div class=\"label set-h\">HIDDEN PROJECTS</div>");
            foreach (var hidden in _settings.HiddenProjects)
                sb.Append($"<div class=\"row set-row\"><div class=\"spacer ellipsis mono small\">{Markup.E(hidden.Replace(Home, "~", StringComparison.Ordinal))}</div><div class=\"btn\" {Markup.Act("settings-unhide", hidden)}>Show</div></div>");
        }

        sb.Append("<div class=\"label set-h\">CLAUDE CODE</div><div class=\"row set-row\"><div class=\"set-k\">Permission mode</div>");
        foreach (var (id, name) in PermissionModes.Where(m => m.Id != "bypassPermissions" || _settings.AllowBypassPermissions))
            sb.Append($"<div class=\"chip{(id == _settings.PermissionMode ? " on" : "")}\" {Markup.Act("settings-perm", id)}>{name}</div>");
        sb.Append("</div><div class=\"row set-row\"><div class=\"set-k\">Bypass permissions</div>")
          .Append($"<div class=\"chip{(_settings.AllowBypassPermissions ? " on" : "")}\" {Markup.Act("settings-bypass")}>{(_settings.AllowBypassPermissions ? "Available" : "Off")}</div>")
          .Append("<div class=\"dim small\" style=\"margin-left: 6dp;\">--allow-dangerously-skip-permissions: Claude may run any tool without asking once you pick Bypass.</div>");
        sb.Append("</div><div class=\"row set-row\"><div class=\"set-k\">Generative UI</div>")
          .Append($"<div class=\"chip{(_settings.GenerativeUi ? " on" : "")}\" {Markup.Act("settings-genui")}>{(_settings.GenerativeUi ? "On" : "Off")}</div>")
          .Append("<div class=\"dim small\" style=\"margin-left: 6dp;\">Claude may answer with OpenUI blocks: tables, statuses, buttons, forms. Applies from each session's next message.</div>");
        sb.Append("</div><div class=\"row set-row\"><div class=\"set-k\">Model</div>");
        foreach (var (id, name, _) in Models)
            sb.Append($"<div class=\"chip{((id.Length == 0 ? null : id) == _settings.Model ? " on" : "")}\" {Markup.Act("set-model", id)}>{name}</div>");
        sb.Append($"<div class=\"chip\" {Markup.Act("custom-model")}>Custom…</div></div>")
          .Append($"<div class=\"row set-row\"><div class=\"set-k\">claude CLI</div><div class=\"mono small dim\">{Markup.E(ToolPath.Resolve("claude").Replace(Home, "~", StringComparison.Ordinal))}</div></div>");

        sb.Append("<div class=\"label set-h\">DICTATION</div>")
          .Append($"<div class=\"row set-row\"><div class=\"set-k\">Whisper model</div><div class=\"mono small dim\">{Markup.E(Dictation.DictationRecorder.ModelPath.Replace(Home, "~", StringComparison.Ordinal))}{(File.Exists(Dictation.DictationRecorder.ModelPath) ? "" : " (downloads on first use)")}</div></div>")
          .Append($"<div class=\"row set-row\"><div class=\"set-k\">Recorder</div><div class=\"mono small dim\">{Markup.E(ToolPath.Resolve("ffmpeg"))}</div></div>");

        sb.Append($"<div class=\"label set-h\">FILE</div><div class=\"row set-row\"><div class=\"spacer mono small dim\">{Markup.E(Core.Settings.HarnessSettings.DefaultPath.Replace(Home, "~", StringComparison.Ordinal))}</div>")
          .Append($"<div class=\"btn\" {Markup.Act("settings-file")}>{Markup.Icon("code", "c-blue")}Open</div></div>");
        SetRml("settings-body", sb.ToString());
    }

    private Workspace? Named(string? name) => name is null ? null : _settings.Workspaces.Find(w => w.Name == name);

    private static void AppendPathRow(StringBuilder sb, string path, string removeAction, string tip) =>
        sb.Append($"<div class=\"row set-row\">{Markup.Icon("folder", "ic-sm")}<div class=\"spacer ellipsis mono small\" style=\"margin-left: 6dp;\">{Markup.E(path.Replace(Home, "~", StringComparison.Ordinal))}</div>")
          .Append($"<div class=\"btn icon-only\" title=\"{tip}\" {Markup.Act(removeAction, path)}>{Markup.Icon("x", "ic-sm")}</div></div>");
}
