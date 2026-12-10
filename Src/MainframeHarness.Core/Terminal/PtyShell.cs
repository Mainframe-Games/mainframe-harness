using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;

namespace MainframeHarness.Core.Terminal;

/// <summary>
/// The user's login shell on a real pseudo-terminal, as a native terminal runs it. The PTY comes from the system's
/// <c>script</c> (it forks the shell onto a new tty as its controlling terminal, which .NET cannot do without native
/// code); the harness talks to <c>script</c> through pipes. The window size is set on that tty with <c>stty</c>, which
/// sends the shell SIGWINCH.
/// </summary>
public sealed class PtyShell : IDisposable
{
    private readonly System.Diagnostics.Process _process;
    private readonly Stream _input;
    private readonly ConcurrentQueue<byte[]> _output = new();
    private readonly object _resizeLock = new();
    private (int Cols, int Rows) _wantedSize;
    private (int Cols, int Rows) _appliedSize;
    private bool _resizing;
    private string? _tty;
    private readonly List<byte[]> _typeahead = [];
    private long _lastOutputTicks;
    private bool _ready;

    private PtyShell(System.Diagnostics.Process process)
    {
        _process = process;
        _input = process.StandardInput.BaseStream;
        var reader = new Thread(ReadLoop) { IsBackground = true, Name = "pty-read" };
        reader.Start();
    }

    public bool HasExited => _process.HasExited && _output.IsEmpty;

    /// <summary>The shell this runs: $SHELL, else /bin/zsh.</summary>
    public static string DefaultShell => Environment.GetEnvironmentVariable("SHELL") is { Length: > 0 } s ? s : "/bin/zsh";

    public static PtyShell Start(string workingDirectory, string? shell = null)
    {
        shell ??= DefaultShell;
        var psi = new ProcessStartInfo
        {
            FileName = OperatingSystem.IsMacOS() ? "/usr/bin/script" : "script",
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        if (OperatingSystem.IsMacOS())
        {
            foreach (var a in new[] { "-q", "/dev/null", shell, "-l" }) psi.ArgumentList.Add(a);
        }
        else
        {
            foreach (var a in new[] { "-qfec", $"{shell} -l", "/dev/null" }) psi.ArgumentList.Add(a);
        }

        psi.Environment["TERM"] = "xterm-256color";
        psi.Environment["COLORTERM"] = "truecolor";
        psi.Environment["TERM_PROGRAM"] = "MainframeHarness";
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LANG")))
            psi.Environment["LANG"] = "en_US.UTF-8";
        var process = System.Diagnostics.Process.Start(psi) ?? throw new InvalidOperationException("Could not start script for the terminal.");
        process.ErrorDataReceived += static (_, _) => { };
        process.BeginErrorReadLine();
        return new PtyShell(process);
    }

    /// <summary>Hands every chunk the shell wrote since the last call to <paramref name="sink"/>; returns the byte count.</summary>
    public int Drain(Action<byte[]> sink)
    {
        // Shells flush the tty's input while they start, so typeahead waits for the first prompt (output, then quiet).
        if (!_ready && Interlocked.Read(ref _lastOutputTicks) is var last && last != 0 && Environment.TickCount64 - last > 250)
        {
            _ready = true;
            foreach (var bytes in _typeahead) Write(bytes);
            _typeahead.Clear();
        }

        var n = 0;
        while (_output.TryDequeue(out var chunk))
        {
            sink(chunk);
            n += chunk.Length;
        }

        return n;
    }

    public void Write(string text) => Write(Encoding.UTF8.GetBytes(text));

    public void Write(byte[] bytes)
    {
        if (_process.HasExited) return;
        if (!_ready)
        {
            _typeahead.Add(bytes);
            return;
        }

        try
        {
            _input.Write(bytes);
            _input.Flush();
        }
        catch (IOException)
        {
        }
    }

    /// <summary>Sets the terminal size (in the background: finding the tty and running stty take a few ms).</summary>
    public void Resize(int cols, int rows)
    {
        lock (_resizeLock)
        {
            _wantedSize = (cols, rows);
            if (_resizing || _wantedSize == _appliedSize) return;
            _resizing = true;
        }

        _ = Task.Run(ApplyResizes);
    }

    private async Task ApplyResizes()
    {
        while (true)
        {
            (int Cols, int Rows) size;
            lock (_resizeLock)
            {
                if (_wantedSize == _appliedSize || _process.HasExited) { _resizing = false; return; }
                size = _wantedSize;
            }

            _tty ??= await FindTtyAsync().ConfigureAwait(false);
            if (_tty is null) { lock (_resizeLock) _resizing = false; return; }
            await RunAsync("stty", [OperatingSystem.IsMacOS() ? "-f" : "-F", _tty, "rows", $"{size.Rows}", "cols", $"{size.Cols}"]).ConfigureAwait(false);
            lock (_resizeLock) _appliedSize = size;
        }
    }

    /// <summary>The shell's tty (/dev/ttysNNN): the child of script, read with pgrep and ps. Waits for the fork.</summary>
    private async Task<string?> FindTtyAsync()
    {
        for (var attempt = 0; attempt < 40 && !_process.HasExited; attempt++)
        {
            var child = (await RunAsync("pgrep", ["-P", $"{_process.Id}"]).ConfigureAwait(false)).Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (child is not null)
            {
                var tty = (await RunAsync("ps", ["-o", "tty=", "-p", child.Trim()]).ConfigureAwait(false)).Trim();
                if (tty.Length > 0 && tty != "??" && tty != "?")
                    return tty.StartsWith('/') ? tty : "/dev/" + tty;
            }

            await Task.Delay(50).ConfigureAwait(false);
        }

        return null;
    }

    private static async Task<string> RunAsync(string file, string[] args)
    {
        var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        try
        {
            using var p = System.Diagnostics.Process.Start(psi)!;
            var output = await p.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
            await p.WaitForExitAsync().ConfigureAwait(false);
            return output;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return "";
        }
    }

    private void ReadLoop()
    {
        var stream = _process.StandardOutput.BaseStream;
        var buffer = new byte[16384];
        try
        {
            int n;
            while ((n = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                _output.Enqueue(buffer.AsSpan(0, n).ToArray());
                Interlocked.Exchange(ref _lastOutputTicks, Environment.TickCount64);
                UiWake.Request();
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
        }

        // The output closed: wake the UI once the process is reaped too, so that frame sees HasExited.
        try { _process.WaitForExit(2000); } catch (InvalidOperationException) { }
        UiWake.Request();
    }

    public void Dispose()
    {
        try
        {
            if (!_process.HasExited) _process.Kill(entireProcessTree: true);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }

        _process.Dispose();
    }
}
