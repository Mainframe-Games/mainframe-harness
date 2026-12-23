using MainframeEngine;
using MainframeEngine.UI;
using Silk.NET.Maths;

namespace MainframeHarness;

/// <summary>The harness window: an engine whose scene tree holds one UI layer with the harness documents.</summary>
public sealed class HarnessApp : Engine
{
    private readonly HarnessOptions _options;
    private uint _frame;
    private int _captured;
    private Ui.HarnessUi? _ui;

    public HarnessApp(HarnessOptions options)
        : base(new EngineOptions
        {
            GameName = "Mainframe Harness",
            IconPath = "Assets/Harness/app-icon.png",
            WindowSize = new Vector2D<int>(options.Width, options.Height),
            WindowVisible = !options.Hidden,
            VSync = true,
            // Draw only when something changed (screenshots count frames, so they keep drawing every one).
            RenderOnDemand = options.ScreenshotPath is null,
            Audio = new AudioOptions { Enabled = false }, // no sound: an open device keeps CoreAudio's IO thread busy while idle
            EnableFrameCapture = options.ScreenshotPath is not null,
            FixedDeltaTime = options.Sequence > 0 ? 1f / 30f : 0f,
            DevOverlayVisible = false,
            Ui = new UiServerOptions { SourceContentDirectories = UiServerOptions.SourceDirectoriesOf(typeof(HarnessApp).Assembly) },
        })
    {
        _options = options;
    }

    public int ExitCode { get; private set; }

    protected override void OnLoad()
    {
        base.OnLoad();
        Core.UiWake.Handler = Tree.Frames.Request;
        if (Ui is { } ui)
            ui.UserScale = _options.UiScale;
        Renderer.SetClearColor(0.09f, 0.098f, 0.118f);
        var layer = new UiLayer { Name = "Harness", Layer = 0, ScaleMode = UiScaleMode.Dpi };
        MainframeHarness.Ui.HarnessUi.LoadCodeFont();
        MainframeHarness.Ui.HarnessUi.LoadTerminalFont();
        _ui = new Ui.HarnessUi(this, _options);
        layer.AddChild(_ui);
        Root.AddChild(layer);
    }

    protected override void OnClose()
    {
        _ui?.Shutdown();
        Core.UiWake.Handler = null;
        base.OnClose();
    }

    /// <summary>Counts frames for --screenshot and captures the wanted ones; <see cref="Ui.HarnessUi"/> calls it once per frame.</summary>
    internal void TickScreenshot()
    {
        _frame++;
        if (_options.ScreenshotPath is not null && _frame >= (uint)_options.ScreenshotFrame
            && _frame < (uint)(_options.ScreenshotFrame + Math.Max(1, _options.Sequence)))
            CaptureFrame();
    }

    protected override void OnFrameCaptured(FrameCapture capture)
    {
        var path = _options.ScreenshotPath!;
        if (_options.Sequence > 0)
            path = Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)}-{_captured:000}.png");
        capture.SavePng(path);
        if (++_captured >= Math.Max(1, _options.Sequence))
            Quit(0);
    }
}
