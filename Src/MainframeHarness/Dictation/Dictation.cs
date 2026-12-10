using System.Text;
using System.Text.RegularExpressions;
using MainframeHarness.Core.Process;
using Whisper.net;
using Whisper.net.Ggml;

namespace MainframeHarness.Dictation;

/// <summary>
/// Push-to-talk dictation: records the default microphone with ffmpeg (avfoundation on macOS) as raw 16 kHz mono PCM,
/// and transcribes it on the device with Whisper.net. While recording, a background loop re-transcribes everything
/// heard so far into <see cref="PartialText"/> so the words appear as they are spoken; the release runs one last pass
/// over the whole take. The model is shared with the Mainframe editor (~/.mainframe/models/ggml-base.en.bin) and
/// downloaded on first use when missing.
/// </summary>
public sealed partial class DictationRecorder : IDisposable
{
    private static readonly string ModelDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".mainframe", "models");

    private System.Diagnostics.Process? _ffmpeg;
    private string? _pcmPath;
    private WhisperFactory? _factory;
    private CancellationTokenSource? _live;
    private Task? _liveTask;
    private volatile string _partial = "";

    public bool IsRecording => _ffmpeg is { HasExited: false };

    /// <summary>What has been heard so far in the current take; empty until the first pass finishes.</summary>
    public string PartialText => _partial;

    public static string ModelPath => Path.Combine(ModelDirectory, "ggml-base.en.bin");

    /// <summary>Starts recording. Throws when ffmpeg is missing.</summary>
    public void Start()
    {
        if (IsRecording)
            return;
        _partial = "";
        _pcmPath = Path.Combine(Path.GetTempPath(), $"harness-dictation-{Guid.NewGuid():N}.pcm");
        var input = OperatingSystem.IsMacOS() ? new[] { "-f", "avfoundation", "-i", ":default" }
            : OperatingSystem.IsWindows() ? new[] { "-f", "dshow", "-i", "audio=default" }
            : new[] { "-f", "pulse", "-i", "default" };
        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-y" };
        args.AddRange(input);
        // Raw PCM, not WAV: a WAV written by a running ffmpeg has no valid length in its header until it exits.
        // -flush_packets writes every packet straight through; without it the file stays empty until ffmpeg exits,
        // and the live transcript has nothing to read.
        args.AddRange(["-ac", "1", "-ar", "16000", "-flush_packets", "1", "-f", "s16le", _pcmPath]);
        var info = ProcessRunner.CreateStartInfo("ffmpeg", args, Path.GetTempPath());
        info.RedirectStandardInput = true;
        _ffmpeg = System.Diagnostics.Process.Start(info) ?? throw new InvalidOperationException("ffmpeg did not start.");
        _ffmpeg.ErrorDataReceived += static (_, _) => { };
        _ffmpeg.BeginErrorReadLine();
        _ffmpeg.BeginOutputReadLine();
        _live = new CancellationTokenSource();
        _liveTask = Task.Run(() => ListenAsync(_pcmPath, _live.Token));
    }

    /// <summary>Stops recording and returns the whole take's transcript (empty when nothing was said).</summary>
    public async Task<string> StopAndTranscribeAsync(CancellationToken cancellationToken = default)
    {
        var process = _ffmpeg;
        var pcm = _pcmPath;
        _ffmpeg = null;
        if (process is null || pcm is null)
            return "";

        if (_live is { } live)
        {
            await live.CancelAsync().ConfigureAwait(false);
            if (_liveTask is { } task)
                try { await task.ConfigureAwait(false); }
                catch (OperationCanceledException) { }
            live.Dispose();
            _live = null;
            _liveTask = null;
        }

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

        try
        {
            var samples = ReadSamples(pcm);
            return samples.Length < 8_000 ? "" : await TranscribeAsync(samples, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            try { File.Delete(pcm); } catch (IOException) { }
        }
    }

    /// <summary>Transcribes the take so far, over and over, until the recording stops.</summary>
    private async Task ListenAsync(string pcm, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(300, token).ConfigureAwait(false);
                var samples = ReadSamples(pcm);
                if (samples.Length < 16_000) // under a second of audio: nothing to show yet
                    continue;
                var text = await TranscribeAsync(samples, token).ConfigureAwait(false);
                if (text.Length > 0)
                {
                    _partial = text;
                    Core.UiWake.Request();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e) when (e is IOException or DllNotFoundException or InvalidOperationException or ApplicationException)
        {
            // The live preview is a nicety; the transcript on release is what matters.
        }
    }

    private async Task<string> TranscribeAsync(float[] samples, CancellationToken token)
    {
        var factory = _factory ??= WhisperFactory.FromPath(await EnsureModelAsync(token).ConfigureAwait(false));
        using var processor = factory.CreateBuilder().WithLanguage("en").Build();
        var text = new StringBuilder();
        await foreach (var segment in processor.ProcessAsync(samples, token).ConfigureAwait(false))
            text.Append(segment.Text);
        return Clean(text.ToString());
    }

    /// <summary>The samples ffmpeg has written so far; it keeps writing to the same file as this reads it.</summary>
    private static float[] ReadSamples(string pcm)
    {
        byte[] bytes;
        try
        {
            using var stream = new FileStream(pcm, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            bytes = new byte[stream.Length];
            var read = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
            if (read != bytes.Length)
                Array.Resize(ref bytes, read);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        var samples = new float[bytes.Length / 2];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = BitConverter.ToInt16(bytes, i * 2) / 32768f;
        return samples;
    }

    /// <summary>
    /// Whisper narrates silence and noise in brackets ("[BLANK_AUDIO]", "(upbeat music)"); none of it was said.
    /// shortcut: this also drops brackets a speaker dictated, which push-to-talk notes practically never contain.
    /// </summary>
    private static string Clean(string text) => Annotations().Replace(text, " ").Trim();

    [GeneratedRegex(@"\[[^\]]*\]|\([^)]*\)|\s{2,}")]
    private static partial Regex Annotations();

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
        _live?.Cancel();
        if (_ffmpeg is { HasExited: false } p)
        {
            try { p.Kill(); } catch (InvalidOperationException) { }
        }

        _ffmpeg?.Dispose();
        _live?.Dispose();
        _factory?.Dispose();
    }
}
