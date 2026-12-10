using System.Collections.Concurrent;
using MainframeHarness.Core.Process;

namespace MainframeHarness.Core.Just;

/// <summary>A started child process whose stdout and stderr lines the UI drains once per frame.</summary>
public sealed class RunningCommand : IDisposable
{
    private readonly ConcurrentQueue<string> _lines = new();
    private readonly System.Diagnostics.Process? _process;
    private volatile bool _done;
    private int _exitCode;

    private RunningCommand(System.Diagnostics.Process? process, string? startError)
    {
        _process = process;
        if (process is null)
        {
            _lines.Enqueue(startError ?? "could not start");
            _exitCode = -1;
            _done = true;
            return;
        }

        process.OutputDataReceived += (_, e) => { if (e.Data is not null) { _lines.Enqueue(e.Data); UiWake.Request(); } };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) { _lines.Enqueue(e.Data); UiWake.Request(); } };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        // WaitForExit() with no timeout returns only after the redirected streams are fully read.
        _ = Task.Run(() =>
        {
            process.WaitForExit();
            _exitCode = process.ExitCode;
            _done = true;
            UiWake.Request();
        });
    }

    /// <summary>Starts <paramref name="file"/>; a failure to start gives a command that has already exited with -1.</summary>
    public static RunningCommand Start(string file, IEnumerable<string> args, string workingDirectory)
    {
        var process = new System.Diagnostics.Process { StartInfo = ProcessRunner.CreateStartInfo(file, args, workingDirectory) };
        try
        {
            process.Start();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            process.Dispose();
            return new RunningCommand(null, $"Could not start {file}: {e.Message}");
        }

        return new RunningCommand(process, null);
    }

    /// <summary>True once the process ended and every output line is queued.</summary>
    public bool HasExited => _done;

    public int? ExitCode => _done ? _exitCode : null;

    /// <summary>Moves the queued lines into <paramref name="into"/>; returns how many.</summary>
    public int DrainLines(List<string> into)
    {
        var n = 0;
        while (_lines.TryDequeue(out var line))
        {
            into.Add(line);
            n++;
        }

        return n;
    }

    /// <summary>Kills the process and its children. Safe after exit.</summary>
    public void Kill()
    {
        try { _process?.Kill(entireProcessTree: true); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    public void Dispose() => Kill();
}
