using System.Diagnostics;
using MainframeHarness.Core.Process;
using Whisper.net;
using Whisper.net.Ggml;

namespace MainframeHarness.Dictation;

/// <summary>
/// Push-to-talk dictation: records the default microphone with ffmpeg (avfoundation on macOS) into a 16 kHz mono WAV,
/// then transcribes it on the device with Whisper.net. The model is shared with the Mainframe editor
/// (~/.mainframe/models/ggml-base.en.bin) and downloaded on first use when missing.
/// </summary>
public sealed class DictationRecorder : IDisposable
{
    private static readonly string ModelDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".mainframe", "models");

    private System.Diagnostics.Process? _ffmpeg;
    private string? _wavPath;
    private WhisperFactory? _factory;

    public bool IsRecording => _ffmpeg is { HasExited: false };

    public static string ModelPath => Path.Combine(ModelDirectory, "ggml-base.en.bin");

    /// <summary>Starts recording. Throws when ffmpeg is missing.</summary>
    public void Start()
    {
        if (IsRecording)
            return;
        _wavPath = Path.Combine(Path.GetTempPath(), $"harness-dictation-{Guid.NewGuid():N}.wav");
        var input = OperatingSystem.IsMacOS() ? new[] { "-f", "avfoundation", "-i", ":default" }
            : OperatingSystem.IsWindows() ? new[] { "-f", "dshow", "-i", "audio=default" }
            : new[] { "-f", "pulse", "-i", "default" };
        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-y" };
        args.AddRange(input);
        args.AddRange(["-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", _wavPath]);
        var info = ProcessRunner.CreateStartInfo("ffmpeg", args, Path.GetTempPath());
        info.RedirectStandardInput = true;
        _ffmpeg = System.Diagnostics.Process.Start(info) ?? throw new InvalidOperationException("ffmpeg did not start.");
        _ffmpeg.ErrorDataReceived += static (_, _) => { };
        _ffmpeg.BeginErrorReadLine();
        _ffmpeg.BeginOutputReadLine();
    }

    /// <summary>Stops recording and returns the transcript (empty when nothing was said or recording failed).</summary>
    public async Task<string> StopAndTranscribeAsync(CancellationToken cancellationToken = default)
    {
        var process = _ffmpeg;
        var wav = _wavPath;
        _ffmpeg = null;
        if (process is null || wav is null)
            return "";
        try
        {
            if (!process.HasExited)
            {
                await process.StandardInput.WriteAsync('q').ConfigureAwait(false);
                await process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                try { await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { process.Kill(); }
            }
        }
        finally
        {
            process.Dispose();
        }

        if (!File.Exists(wav) || new FileInfo(wav).Length < 16_000)
            return "";
        try
        {
            var factory = _factory ??= WhisperFactory.FromPath(await EnsureModelAsync(cancellationToken).ConfigureAwait(false));
            using var processor = factory.CreateBuilder().WithLanguage("en").Build();
            await using var stream = File.OpenRead(wav);
            var text = new System.Text.StringBuilder();
            await foreach (var segment in processor.ProcessAsync(stream, cancellationToken).ConfigureAwait(false))
                text.Append(segment.Text);
            return text.ToString().Trim();
        }
        finally
        {
            try { File.Delete(wav); } catch (IOException) { }
        }
    }

    private static async Task<string> EnsureModelAsync(CancellationToken cancellationToken)
    {
        if (File.Exists(ModelPath))
            return ModelPath;
        Directory.CreateDirectory(ModelDirectory);
        var partial = ModelPath + ".part";
        await using (var source = await WhisperGgmlDownloader.Default.GetGgmlModelAsync(GgmlType.BaseEn, QuantizationType.NoQuantization, cancellationToken).ConfigureAwait(false))
        await using (var target = File.Create(partial))
            await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
        File.Move(partial, ModelPath, overwrite: true);
        return ModelPath;
    }

    public void Dispose()
    {
        if (_ffmpeg is { HasExited: false } p)
        {
            try { p.Kill(); } catch (InvalidOperationException) { }
        }

        _ffmpeg?.Dispose();
        _factory?.Dispose();
    }
}
