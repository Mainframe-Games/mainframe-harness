using MainframeEngine;
using MainframeEngine.UI;
using Silk.NET.Maths;

namespace MainframeHarness;

/// <summary>The harness window: an engine whose scene tree holds one UI layer with the harness documents.</summary>
public sealed class HarnessApp : Engine
{
    private readonly HarnessOptions _options;
    private uint _frame;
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

    protected override void OnUpdate(in GameTime gameTime)
    {
        _frame++;
        if (_options.ScreenshotPath is not null && _frame == (uint)_options.ScreenshotFrame)
            CaptureFrame();
    }

    protected override void OnFrameCaptured(FrameCapture capture)
    {
        capture.SavePng(_options.ScreenshotPath!);
        Quit(0);
    }
}
