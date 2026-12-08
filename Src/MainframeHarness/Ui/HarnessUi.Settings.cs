using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MainframeHarness.Core.Process;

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
    private bool _settingsOpen;

    private void RegisterSettingsActions(Action<string, Action<string?>> on)
    {
        on("pick-model", _ => { _modelMenuOpen = !_modelMenuOpen; RenderModel(); });
        on("set-model", arg => SetModel(arg ?? ""));
        on("custom-model", _ =>
        {
            _modelMenuOpen = false;
            RenderModel();
            ShowDialog("Custom model", "A model id or alias the claude CLI accepts (claude --model).", _settings.Model ?? "", "Use", SetModel);
        });
        on("settings", _ => { _settingsOpen = true; RenderSettings(); });
        on("settings-close", _ => { _settingsOpen = false; RenderSettings(); });
        on("settings-remove-root", arg => { if (arg is not null) { _settings.Roots.Remove(arg); SettingsChanged(rescan: true); } });
        on("settings-remove-folder", arg => { if (arg is not null) { _settings.Projects.Remove(arg); SettingsChanged(rescan: true); } });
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
                s.UpdateOptions(s.Options with { AllowBypassPermissions = _settings.AllowBypassPermissions });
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

    /// <summary>"claude-opus-5-5" → "Opus 5.5", "claude-haiku-4-5-20251001" → "Haiku 4.5", aliases capitalised.</summary>
    private static string ModelName(string? model)
    {
        if (string.IsNullOrEmpty(model)) return "Default";
        if (Models.FirstOrDefault(m => m.Id == model) is { Name: { } known } && known.Length > 0 && model.Length > 0) return known;
        var m = Regex.Match(model, @"^claude-([a-z]+)-(\d+)-(\d+)");
        return m.Success ? $"{CultureInfo.InvariantCulture.TextInfo.ToTitleCase(m.Groups[1].Value)} {m.Groups[2].Value}.{m.Groups[3].Value}" : model;
    }

    private void RenderModel()
    {
        var active = _current?.Active;
        var label = ModelName(_settings.Model);
        // The model the running session reported (system init), when it differs from the choice: "Default (Opus 5.5)".
        if (active?.Model is { } running && ModelName(running) is var actual && actual != label)
            label = actual.StartsWith(label, StringComparison.Ordinal) ? actual : $"{label} ({actual})";
        SetRml("model-btn", $"{Markup.Icon("claude", "c-amber")}{Markup.E(label)}");
        SetHidden("model-menu", !_modelMenuOpen);
        if (!_modelMenuOpen) return;
        var sb = new StringBuilder("<div class=\"label\">MODEL</div>");
        foreach (var (id, name, description) in Models)
        {
            var sel = (id.Length == 0 ? null : id) == _settings.Model;
            sb.Append($"<div class=\"mrow{(sel ? " sel" : "")}\" {Markup.Act("set-model", id)}>")
              .Append($"<div class=\"mname\">{(sel ? Markup.Ok : "")} {Markup.E(name)}</div><div class=\"dim small\">{Markup.E(description)}</div></div>");
        }

        sb.Append($"<div class=\"mrow\" {Markup.Act("custom-model")}><div class=\"mname\">Custom…</div><div class=\"dim small\">Any model id</div></div>")
          .Append("<div class=\"dim small\" style=\"margin-top: 6dp;\">Applies from the next message; the session resumes with the new model.</div>");
        SetRml("model-menu", sb.ToString());
    }

    private void RenderSettings()
    {
        SetHidden("settings-backdrop", !_settingsOpen);
        if (!_settingsOpen) return;
        var sb = new StringBuilder();
        sb.Append($"<div class=\"row\"><div class=\"spacer\" style=\"font-size: 16dp; font-weight: bold;\">Settings</div><div class=\"btn icon-only\" title=\"Close (Esc)\" {Markup.Act("settings-close")}>{Markup.Icon("x")}</div></div>");

        sb.Append("<div class=\"label set-h\">PROJECT FOLDERS</div><div class=\"dim small\">Every Git repository directly inside these folders is listed.</div>");
        foreach (var root in _settings.Roots)
            AppendPathRow(sb, root, "settings-remove-root", "Stop listing this folder's projects");
        sb.Append($"<div class=\"row\" style=\"margin-top: 6dp;\"><div class=\"btn\" {Markup.Act("add-root")}>{Markup.Icon("plus")}Add Projects Folder…</div></div>");

        sb.Append("<div class=\"label set-h\">OPENED FOLDERS</div><div class=\"dim small\">Single folders opened with File › Open Folder (Cmd+O); they need not be Git repositories.</div>");
        foreach (var folder in _settings.Projects)
            AppendPathRow(sb, folder, "settings-remove-folder", "Remove from the list");
        sb.Append($"<div class=\"row\" style=\"margin-top: 6dp;\"><div class=\"btn\" {Markup.Act("open-folder")}>{Markup.Icon("folder")}Open Folder…</div></div>");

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

    private static void AppendPathRow(StringBuilder sb, string path, string removeAction, string tip) =>
        sb.Append($"<div class=\"row set-row\">{Markup.Icon("folder", "ic-sm")}<div class=\"spacer ellipsis mono small\" style=\"margin-left: 6dp;\">{Markup.E(path.Replace(Home, "~", StringComparison.Ordinal))}</div>")
          .Append($"<div class=\"btn icon-only\" title=\"{tip}\" {Markup.Act(removeAction, path)}>{Markup.Icon("x", "ic-sm")}</div></div>");
}
