namespace MainframeHarness.Core;

/// <summary>
/// Wakes the app's render-on-demand loop when background work has something for the UI (a Claude event, terminal
/// output, a recipe's line). The app sets <see cref="Handler"/> to the engine's frame request; Core has no engine
/// dependency. Thread-safe; with no handler (tests) it does nothing.
/// </summary>
public static class UiWake
{
    public static Action? Handler { get; set; }

    public static void Request() => Handler?.Invoke();
}
