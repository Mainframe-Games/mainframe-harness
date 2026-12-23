using MainframeEngine;
using MainframeEngine.UI;
using MainframeEngine.UI.Rml;

namespace MainframeHarness.Ui;

/// <summary>
/// The harness window's one RmlUi document. Static layout is in Assets/Harness/main.rml; every dynamic region is
/// rebuilt as an RML string when its data changes (<see cref="SetRml"/> skips unchanged strings). Clicks are routed
/// from one listener by the <c>data-action</c> / <c>data-arg</c> attributes of the clicked element or its ancestors.
/// The feature areas live in the partial files next to this one.
/// </summary>
internal sealed partial class HarnessUi : UiDocument
{
    private readonly HarnessApp _app;
    private readonly HarnessOptions _options;
    private readonly UiThread _ui = new();
    private readonly Dictionary<string, string> _rmlCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Action<string?>> _actions = new(StringComparer.Ordinal);
    private string _status = "";
    private DateTime _statusTime;
    private string _sideTab = "session";
    private bool _gitViewOpen;
    private static bool _codeFontLoaded;

    public HarnessUi(HarnessApp app, HarnessOptions options)
    {
        _app = app;
        _options = options;
        Source = "Assets/Harness/main.rml";
        _ui.OnError = message => SetStatus(message, error: true);
        RegisterActions();
        // Before the document loads: the sheet main.rml links has to exist, and the saved theme and font are the first paint.
        var saved = Core.Settings.HarnessSettings.Load(Core.Settings.HarnessSettings.DefaultPath);
        ThemeFiles.Write(Core.Settings.Themes.ById(saved.Theme), Core.Settings.UiFonts.ById(saved.UiFont), out _);
    }

    /// <summary>
    /// The harness's own fonts: Geist, the text font (family "Geist"; Settings can swap in the engine's Lato), and
    /// JetBrains Mono, the font of every code-like region (transcripts, diffs, markdown code, SHAs). Runs before the
    /// document loads, like <see cref="LoadTerminalFont"/>.
    /// </summary>
    public static void LoadCodeFont()
    {
        if (_codeFontLoaded) return;
        _codeFontLoaded = true;
        var dir = Path.Combine(AppContext.BaseDirectory, "Assets", "Harness", "fonts");
        (string File, string Family, RmlFontStyle Style, int Weight)[] faces =
        [
            ("Geist-Regular.ttf", "Geist", RmlFontStyle.Normal, 400),
            ("Geist-Bold.ttf", "Geist", RmlFontStyle.Normal, 700),
            ("Geist-Italic.ttf", "Geist", RmlFontStyle.Italic, 400),
            ("JetBrainsMono-Regular.ttf", "JetBrains Mono", RmlFontStyle.Normal, 400),
            ("JetBrainsMono-Bold.ttf", "JetBrains Mono", RmlFontStyle.Normal, 700),
        ];
        foreach (var face in faces)
        {
            var path = Path.Combine(dir, face.File);
            if (!File.Exists(path)) continue;
            try
            {
                RmlCore.LoadFontFace(PinnedFile(path), face.Family, face.Style, face.Weight);
            }
            catch (Exception e) when (e is IOException or RmlException)
            {
                // A missing face: RmlUi falls back to the engine's fonts (Lato, Roboto Mono).
            }
        }
    }

    protected override void OnReady()
    {
        base.OnReady();
        if (_options.Tab is { } tab)
            _sideTab = tab;
        if (_options.View == "git")
            _gitViewOpen = true;
        if (Tree is { } tree)
            tree.FilesDropped += OnFilesDropped;
        if (Layer?.Server is { } server)
            server.HotReloaded += (_, path) => OnHotReloaded(path);
        LoadSettingsAndProjects();
        RenderWorkspaces();
        if (_options.ScreenshotPath is null)
            InstallMenuBar();
        ApplyPanelSizes();
        RenderModel();
        if (GetElementById("model-select") is { } modelSelect)
            modelSelect.Value = _settings.Model ?? "";
        if (_options.Transcript is { } transcript && _current is { } shown)
        {
            NewSession(shown.Info.Path, null).LoadHistory(Core.Claude.ClaudeSessionStore.LoadTranscript(transcript));
            RenderSessions(force: true);
        }

        if (_options.Send is { } send && _current is { } target && GetElementById("composer-input") is { } composer)
        {
            // Always a new session: the restored tabs are the owner's own conversations, and a scripted message must
            // not land in one. Nor may it make a git worktree behind their back.
            _worktreeWanted.Remove(NewSession(target.Info.Path, null));
            composer.Value = send;
            SendComposer();
        }

        if (_options.Doc is { } doc && CurrentPath is { } root)
            OpenDoc(Path.Combine(root, doc));
        ApplyViewState();
        foreach (var action in _options.Actions)
        {
            var colon = action.IndexOf(':', StringComparison.Ordinal);
            if (_actions.TryGetValue(colon < 0 ? action : action[..colon], out var run))
                run(colon < 0 ? null : action[(colon + 1)..]);
        }
    }

    protected override void OnLoaded()
    {
        base.OnLoaded();
        var root = Document.AsElement();
        root.AddEventListener("click", OnClick);
        // Capture phase: RmlUi's text widgets stop keydown propagation (Enter would never reach a bubble listener),
        // and stopping it here keeps Enter from inserting a new line in the composer.
        root.AddEventListener("keydown", OnKeyDown, inCapturePhase: true);
        root.AddEventListener("keyup", OnKeyUp);
        root.AddEventListener("mousedown", OnMouseDown);
        root.AddEventListener("mousemove", OnMouseMove);
        root.AddEventListener("mouseup", OnMouseUp);
        root.AddEventListener("change", OnChange);
        _rmlCache.Clear();
        ApplyPanelSizes();
        ApplyViewState();
    }

    protected override void OnProcess(in GameTime gameTime)
    {
        base.OnProcess(gameTime);
        _app.TickScreenshot();
        _ui.Drain();
        DrainCommands();
        TickTerminal();
        TickProjects();
        TickSessions();
        TickGit();
        TickUsage();
        TickJust();
        TickDictation();
        TickTranscriptScroll();
        TickOpenUi();
        RenderStatus();
        ScheduleNextFrame();
    }

    /// <summary>
    /// Render on demand: background work wakes the loop itself (<see cref="Core.UiWake"/>), and input always draws. What
    /// is left is the timed work the ticks above poll for: ask for a frame when the earliest of it is due.
    /// </summary>
    private void ScheduleNextFrame()
    {
        if (Tree is not { } tree)
            return;
        if (_scrollTranscript > 0)
        {
            tree.Frames.Request(); // the jump to the transcript's end lands over the next frames
            return;
        }

        var now = DateTime.UtcNow;
        var next = _usageTime.AddMinutes(5); // the usage refresh (TickUsage)
        void Due(DateTime at) { if (at < next) next = at; }
        if (_current is { } cur)
        {
            if (!cur.StatusLoading) Due(cur.StatusTime.AddSeconds(4));
            Due(cur.PrTime.AddSeconds(60));
            if (cur.Active is { State: Core.Claude.SessionState.Working }) Due(now.AddSeconds(1)); // the turn's clock
        }

        if (_projects.Count > 0)
            Due(_lastAllStatus.AddSeconds(_statusCursor >= _projects.Count ? 30 : 0.5));
        if (_status.Length > 0)
            Due(_statusTime.AddSeconds(12));
        tree.Frames.RequestIn(next > now ? next - now : TimeSpan.Zero);
    }

    public void Shutdown()
    {
        SaveSettings();
        StopAllSessions();
        StopDictation();
        StopTerminals();
    }

    // ── Click routing ────────────────────────────────────────────────────────

    private void RegisterActions()
    {
        void On(string name, Action<string?> handler) => _actions[name] = handler;
        On("robot", mode => _robotDemo = mode); // --action robot:<mode>: the working line's robot, for screenshots
        On("side-tab", arg => { _sideTab = arg ?? "session"; ApplyViewState(); });
        On("refresh-usage", _ => _usageTime = default);
        On("show-git-view", _ =>
        {
            _gitViewOpen = true;
            ApplyViewState();
            RefreshGitView();
        });
        On("hide-git-view", _ => { _gitViewOpen = false; ApplyViewState(); });
        On("dialog-ok", _ => CloseDialog(true));
        On("dialog-cancel", _ => CloseDialog(false));
        RegisterProjectActions(On);
        RegisterSessionActions(On);
        RegisterGitActions(On);
        RegisterSessionPanelActions(On);
        RegisterGitViewActions(On);
        RegisterDocsActions(On);
        RegisterJustActions(On);
        RegisterDictationActions(On);
        RegisterCommandActions(On);
        RegisterSettingsActions(On);
        RegisterTerminalActions(On);
        RegisterLayoutActions(On);
        RegisterThemeActions(On);
        RegisterOpenUiActions(On);
    }

    private void OnClick(RmlEvent e)
    {
        var element = e.Target;
        for (var depth = 0; depth < 12 && !element.IsNull; depth++)
        {
            var action = element.GetAttribute("data-action");
            if (action is not null)
            {
                var arg = element.GetAttribute("data-arg");
                if (_actions.TryGetValue(action, out var handler))
                {
                    try
                    {
                        handler(arg);
                    }
                    catch (Exception ex)
                    {
                        SetStatus($"{action}: {ex.Message}", error: true);
                    }
                }

                return;
            }

            if (element.TagName == "a" && element.GetAttribute("href") is { } href)
            {
                OpenLink(href);
                return;
            }

            element = element.Parent;
        }

        HideJump();
    }

    private void OnKeyDown(RmlEvent e)
    {
        var key = (RmlKey)e.GetParameter("key_identifier", 0);
        var shift = e.GetParameter("shift_key", 0) != 0;
        var alt = e.GetParameter("alt_key", 0) != 0;
        var meta = e.GetParameter("meta_key", 0) != 0 || e.GetParameter("ctrl_key", 0) != 0;
        var targetId = e.Target.Id;

        if (_dialogOpen)
        {
            if (key is RmlKey.Return or RmlKey.NumpadEnter) CloseDialog(true);
            else if (key == RmlKey.Escape) CloseDialog(false);
            return;
        }

        if (meta && key == RmlKey.K)
        {
            GetElementById("jump")?.Focus();
            return;
        }

        if (alt && key == RmlKey.Space)
        {
            if (!IsDictating)
            {
                _pushToTalk = true;
                StartDictation();
            }

            e.StopPropagation();
            return;
        }

        if (targetId == "composer-input" && OnSlashKey(key))
        {
            e.StopPropagation();
            return;
        }

        if (targetId == "composer-input" && key is RmlKey.Return or RmlKey.NumpadEnter)
        {
            // RmlUi's text widget makes a line break from a text-input event, which no keyboard sends for Return.
            if (shift)
                (Parent as UiLayer)?.Context?.ProcessTextInput("\n");
            else
                SendComposer();
            e.StopPropagation();
            return;
        }

        if (key is RmlKey.Return or RmlKey.NumpadEnter && e.Target.GetAttribute("data-oui") is { } oui)
        {
            OpenUiInput(oui, e.Target, commit: true);
            e.StopPropagation();
            return;
        }

        if (targetId == "commit-msg" && key is RmlKey.Return or RmlKey.NumpadEnter)
        {
            Commit();
            return;
        }

        if (targetId == "term-capture" && OnTerminalKey(e))
        {
            e.StopPropagation();
            return;
        }

        if (targetId == "jump")
        {
            OnJumpKey(key);
            return;
        }

        if (key == RmlKey.Escape && (_modelMenuOpen || _settingsOpen || _workspaceMenuOpen))
        {
            _modelMenuOpen = _settingsOpen = _workspaceMenuOpen = false;
            RenderModel();
            RenderWorkspaces();
            RenderSettings();
            return;
        }

        if (key == RmlKey.Escape)
        {
            if (_selectText) ShowSelectText(false);
            else if (_docOpen) CloseDoc();
            else if (_gitViewOpen) { _gitViewOpen = false; ApplyViewState(); }
        }
    }

    private void OnKeyUp(RmlEvent e)
    {
        var key = (RmlKey)e.GetParameter("key_identifier", 0);
        if (key == RmlKey.Space && _pushToTalk)
        {
            _pushToTalk = false;
            StopDictationAndTranscribe();
        }
    }

    private void OnChange(RmlEvent e)
    {
        switch (e.Target.Id)
        {
            case "composer-input":
                RenderSlashMenu();
                break;
            case "workspace-select":
                SwitchWorkspace(e.Target.Value ?? "");
                break;
            case "perm-mode":
                OnPermissionModeChanged(e.Target.Value ?? "");
                break;
            case "model-select":
                OnModelChanged(e.Target.Value ?? "");
                break;
            default:
                if (e.Target.GetAttribute("data-oui") is { } oui)
                    OpenUiInput(oui, e.Target, commit: false);
                break;
        }
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    /// <summary>Replaces an element's inner RML when the string changed.</summary>
    private void SetRml(string id, string rml)
    {
        if (_rmlCache.TryGetValue(id, out var old) && string.Equals(old, rml, StringComparison.Ordinal))
            return;
        var element = GetElementById(id);
        if (element is null || !element.IsValid)
            return;
        _rmlCache[id] = rml;
        element.InnerRml = rml;
    }

    private void SetText(string id, string text) => SetRml(id, Markup.E(text));

    private void SetHidden(string id, bool hidden) => GetElementById(id)?.SetClass("hidden", hidden);

    private void SetStatus(string text, bool error = false)
    {
        _status = error ? "Error: " + text : text;
        _statusTime = DateTime.UtcNow;
        if (error)
            Log.Warning($"[Harness] {text}");
    }

    private void RenderStatus()
    {
        if (_status.Length > 0 && (DateTime.UtcNow - _statusTime).TotalSeconds > 12)
            _status = "";
        var busy = _ui.Busy > 0 ? "Working… " : "";
        SetText("status-text", busy + _status);
    }

    private void ApplyViewState()
    {
        SetHidden("main-view", _gitViewOpen);
        SetHidden("side-panel", _gitViewOpen);
        SetHidden("sidebar", _gitViewOpen);
        SetHidden("git-view", !_gitViewOpen);
        SetHidden("side-session", _sideTab != "session");
        SetHidden("side-docs", _sideTab != "docs");
        SetHidden("side-flow", _sideTab != "flow");
        SetHidden("side-term", _sideTab != "term");
        SetHidden("split-sidebar", _gitViewOpen);
        SetHidden("split-side", _gitViewOpen);
        SetHidden("commit-box", !_gitViewOpen || _gvSelected != WorkingTree);
        SetHidden("doc-head", !_docOpen);
        SetHidden("doc-view", !_docOpen);
        SetHidden("transcript-wrap", _docOpen || _selectText);
        SetHidden("transcript-text", _docOpen || !_selectText);
        var tabs = GetElementById("side-tabs");
        if (tabs is not null && tabs.IsValid)
        {
            var parent = tabs.Element;
            for (var i = 0; i < parent.ChildCount; i++)
            {
                var el = parent.GetChild(i);
                el.SetClass("sel", el.GetAttribute("data-arg") == _sideTab);
            }
        }
    }
}
