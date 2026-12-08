using MainframeHarness.Dictation;

namespace MainframeHarness.Ui;

internal sealed partial class HarnessUi
{
    private readonly DictationRecorder _dictation = new();
    private bool _transcribing;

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
            if (text.Length > 0)
            {
                var input = GetElementById("composer-input");
                if (input is not null)
                {
                    var current = input.Value ?? "";
                    input.Value = current.Length == 0 ? text : current.TrimEnd() + " " + text;
                    input.Focus();
                }
            }
            else
            {
                SetStatus("Dictation: nothing heard.");
            }

            RenderDictation();
        });
    }

    private void StopDictation() => _dictation.Dispose();

    private void TickDictation()
    {
        if (_transcribing && _ui.Busy == 0)
            _transcribing = false;
    }

    private void RenderDictation()
    {
        GetElementById("mic")?.SetClass("recording", IsDictating);
        GetElementById("composer")?.SetClass("recording", IsDictating);
        SetText("dictation-state", IsDictating ? "Listening… release to transcribe" : _transcribing ? "Transcribing…" : "");
    }
}
