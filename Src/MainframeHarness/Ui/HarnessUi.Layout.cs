using MainframeEngine;
using MainframeEngine.UI.Rml;

namespace MainframeHarness.Ui;

/// <summary>
/// Resizable panels: drag the <c>data-split</c> strips between them. Sizes are in dp, saved in the settings
/// (<c>panelSizes</c>); View › Reset Panel Sizes goes back to the stylesheet's.
/// </summary>
internal sealed partial class HarnessUi
{
    /// <summary>Split name → the element it sizes, the axis, which way a drag grows it, and the limits in dp.</summary>
    private static readonly Dictionary<string, (string Id, bool Vertical, int Sign, float Default, float Min, float Max)> Splits = new()
    {
        ["sidebar"] = ("sidebar", false, 1, 236, 150, 520),
        ["side"] = ("side-panel", false, -1, 380, 260, 900),
        ["refs"] = ("refs", false, 1, 280, 170, 560),
        ["detail"] = ("commit-detail", true, -1, 290, 110, 900),
        ["cdleft"] = ("cd-left", false, 1, 460, 200, 1100),
    };

    private (string Name, int StartX, int StartY, float StartSize)? _drag;

    private void RegisterLayoutActions(Action<string, Action<string?>> on)
    {
        // "sidebar=320": sets a panel size without dragging (screenshots, checks).
        on("panel-size", arg =>
        {
            if (arg?.Split('=', 2) is [var name, var value] && Splits.ContainsKey(name)
                && float.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var size))
                SetPanelSize(name, size);
        });
        on("reset-layout", _ =>
        {
            _settings.PanelSizes.Clear();
            foreach (var (_, split) in Splits)
                GetElementById(split.Id)?.Element.RemoveProperty(split.Vertical ? "height" : "width");
            SaveSettings();
        });
    }

    private void ApplyPanelSizes()
    {
        foreach (var (name, size) in _settings.PanelSizes)
            if (Splits.ContainsKey(name)) SetPanelSize(name, size);
    }

    private void SetPanelSize(string name, float size)
    {
        var split = Splits[name];
        size = Math.Clamp(size, split.Min, split.Max);
        _settings.PanelSizes[name] = size;
        GetElementById(split.Id)?.Element.SetProperty(split.Vertical ? "height" : "width", FormattableString.Invariant($"{size:0}dp"));
    }

    private void OnMouseDown(RmlEvent e)
    {
        OnWordMouseDown(e);
        if (e.Target.GetAttribute("data-split") is not { } name || !Splits.TryGetValue(name, out var split)) return;
        var size = _settings.PanelSizes.TryGetValue(name, out var saved) ? saved : split.Default;
        _drag = (name, e.GetParameter("mouse_x", 0), e.GetParameter("mouse_y", 0), size);
    }

    private void OnMouseMove(RmlEvent e)
    {
        OnWordMouseMove(e);
        if (_drag is not { } d) return;
        var split = Splits[d.Name];
        var ratio = Parent is UiLayer { Context: { } c } ? c.DensityIndependentPixelRatio : 1f;
        var delta = split.Vertical ? e.GetParameter("mouse_y", 0) - d.StartY : e.GetParameter("mouse_x", 0) - d.StartX;
        SetPanelSize(d.Name, d.StartSize + split.Sign * delta / ratio);
    }

    private void OnMouseUp(RmlEvent e)
    {
        _wordDrag = false;
        if (_drag is null) return;
        _drag = null;
        SaveSettings();
    }
}
