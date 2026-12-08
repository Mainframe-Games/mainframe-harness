namespace MainframeHarness.Ui;

internal sealed partial class HarnessUi
{
    private bool _dialogOpen;
    private Action<string>? _dialogOk;

    /// <summary>A modal: <paramref name="input"/> null shows no text field. Destructive actions pass danger.</summary>
    private void ShowDialog(string title, string text, string? input, string okLabel, Action<string> onOk, bool danger = false)
    {
        _dialogOpen = true;
        _dialogOk = onOk;
        SetText("dialog-title", title);
        SetText("dialog-text", text);
        _rmlCache.Remove("dialog-ok");
        SetText("dialog-ok", okLabel);
        GetElementById("dialog-ok")?.SetClass("danger", danger);
        GetElementById("dialog-ok")?.SetClass("primary", !danger);
        var field = GetElementById("dialog-input");
        SetHidden("dialog-input", input is null);
        if (field is not null)
        {
            field.Value = input ?? "";
            if (input is not null)
                field.Focus();
        }

        SetHidden("dialog-backdrop", false);
    }

    private void CloseDialog(bool ok)
    {
        if (!_dialogOpen)
            return;
        _dialogOpen = false;
        SetHidden("dialog-backdrop", true);
        var value = GetElementById("dialog-input")?.Value ?? "";
        var handler = _dialogOk;
        _dialogOk = null;
        if (ok)
            handler?.Invoke(value.Trim());
    }

    private void Confirm(string title, string text, string okLabel, Action onOk) =>
        ShowDialog(title, text, null, okLabel, _ => onOk(), danger: true);
}
