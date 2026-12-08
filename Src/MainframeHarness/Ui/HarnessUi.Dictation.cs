using MainframeEngine.UI.Rml;
using MainframeHarness.Dictation;

namespace MainframeHarness.Ui;

internal sealed partial class HarnessUi
{
    private readonly DictationRecorder _dictation = new();
    private bool _transcribing;

    /// <summary>What the composer held when dictation started: the words heard are appended to it, pass after pass.</summary>
    private string _dictationBase = "";
    private string _dictationShown = "";

    private bool IsDictating => _dictation.IsRecording;

    private void RegisterDictationActions(Action<string, Action<string?>> on) =>
        on("toggle-mic", _ =>
        {
            if (IsDictating) StopDictationAndTranscribe();
            else StartDictation();
        });

    private void StartDictation()
    {
        if (IsDictating || _transcribing)
            return;
        try
        {
            _dictation.Start();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            SetStatus("Dictation needs ffmpeg on PATH (brew install ffmpeg).", error: true);
            return;
        }

        _dictationBase = (GetElementById("composer-input")?.Value ?? "").TrimEnd();
        _dictationShown = "";
        RenderDictation();
    }

    private void StopDictationAndTranscribe()
    {
        if (!IsDictating)
            return;
        _transcribing = true;
        RenderDictation();
        _ui.Run(() => _dictation.StopAndTranscribeAsync(), text =>
        {
            _transcribing = false;
            if (text.Length > 0) ShowDictated(text);
            else if (_dictationShown.Length == 0) SetStatus("Dictation: nothing heard.");
            RenderDictation();
        });
    }

    private void StopDictation() => _dictation.Dispose();

    private void TickDictation()
    {
        if (_transcribing && _ui.Busy == 0)
            _transcribing = false;
        if (IsDictating && _dictation.PartialText is { Length: > 0 } partial && partial != _dictationShown)
            ShowDictated(partial);
    }

    /// <summary>Puts the words heard so far in the composer, so dictation reads as typing.</summary>
    private void ShowDictated(string text)
    {
        _dictationShown = text;
        if (GetElementById("composer-input") is not { } input)
            return;
        input.Value = _dictationBase.Length == 0 ? text : _dictationBase + " " + text;
        input.Focus();
        // Setting Value puts RmlUi's caret back at the start; typing after dictation belongs at the end.
        SendKey(RmlKey.End, RmlKeyModifiers.Ctrl, editCommand: false);
    }

    private void RenderDictation()
    {
        GetElementById("mic")?.SetClass("recording", IsDictating);
        GetElementById("composer")?.SetClass("recording", IsDictating);
        SetText("dictation-state", IsDictating ? "Listening… release to finish" : _transcribing ? "Transcribing…" : "");
    }
}
