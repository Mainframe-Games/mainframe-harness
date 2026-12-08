using System.Diagnostics;
using System.Text;

namespace MainframeHarness.Core.Process;

/// <summary>The result of one finished child process.</summary>
public sealed record ProcessResult(int ExitCode, string StdOut, string StdErr, string CommandLine)
{
    public bool Success => ExitCode == 0;

    /// <summary>Stderr when there is any, else stdout: what to show when a command failed.</summary>
    public string Message => string.IsNullOrWhiteSpace(StdErr) ? StdOut.Trim() : StdErr.Trim();
}

/// <summary>Runs command-line tools (git, gh, just, claude, open) and collects their output.</summary>
public class ProcessRunner
{
    public static ProcessRunner Default { get; } = new();

    /// <summary>Runs <paramref name="file"/> with <paramref name="args"/> in <paramref name="workingDirectory"/>.</summary>
    public virtual async Task<ProcessResult> RunAsync(string file, IEnumerable<string> args, string workingDirectory,
        string? stdin = null, CancellationToken cancellationToken = default)
    {
        var info = CreateStartInfo(file, args, workingDirectory);
        info.RedirectStandardInput = stdin is not null;
        var commandLine = file + " " + string.Join(' ', info.ArgumentList.Select(Quote));
        using var process = new System.Diagnostics.Process { StartInfo = info };
        try
        {
            process.Start();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return new ProcessResult(-1, "", $"Could not start {file}: {e.Message}", commandLine);
        }

        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        if (stdin is not null)
        {
            await process.StandardInput.WriteAsync(stdin.AsMemory(), cancellationToken).ConfigureAwait(false);
            process.StandardInput.Close();
        }

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw;
        }

        return new ProcessResult(process.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false), commandLine);
    }

    /// <summary>A start info with redirected output, UTF-8, no window, and the user's PATH (see <see cref="ToolPath"/>).</summary>
    public static ProcessStartInfo CreateStartInfo(string file, IEnumerable<string> args, string workingDirectory)
    {
        var info = new ProcessStartInfo(ToolPath.Resolve(file))
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        info.Environment["PATH"] = ToolPath.SearchPath;
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        info.Environment["NO_COLOR"] = "1";
        return info;
    }

    private static string Quote(string arg) => arg.Length == 0 || arg.Any(char.IsWhiteSpace) ? $"\"{arg}\"" : arg;
}

/// <summary>
/// Finds tools when the app starts from Finder or the Dock, where PATH is only /usr/bin:/bin: the usual Homebrew and
/// user folders are added.
/// </summary>
public static class ToolPath
{
    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static string SearchPath { get; } = string.Join(Path.PathSeparator, new[]
        {
            Environment.GetEnvironmentVariable("PATH") ?? "",
            "/opt/homebrew/bin", "/usr/local/bin", Path.Combine(Home, ".local/bin"), Path.Combine(Home, ".dotnet/tools"),
            "/Applications/Visual Studio Code.app/Contents/Resources/app/bin", "/usr/bin", "/bin",
        }.SelectMany(p => p.Split(Path.PathSeparator)).Where(p => p.Length > 0).Distinct());

    /// <summary>The full path of <paramref name="file"/> on <see cref="SearchPath"/>, or the name unchanged.</summary>
    public static string Resolve(string file)
    {
        if (Path.IsPathRooted(file))
            return file;
        foreach (var dir in SearchPath.Split(Path.PathSeparator))
        {
            var candidate = Path.Combine(dir, file);
            if (File.Exists(candidate))
                return candidate;
        }

        return file;
    }
}
