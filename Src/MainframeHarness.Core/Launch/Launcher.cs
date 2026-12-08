using MainframeHarness.Core.Process;

namespace MainframeHarness.Core.Launch;

public enum LaunchOs { MacOs, Windows, Linux }

/// <summary>Opens things outside the harness: VS Code, a terminal, Finder, the browser. macOS first, others best effort.</summary>
public sealed class Launcher(ProcessRunner? runner = null, LaunchOs? os = null)
{
    private readonly ProcessRunner _runner = runner ?? ProcessRunner.Default;
    private readonly LaunchOs _os = os ?? (OperatingSystem.IsMacOS() ? LaunchOs.MacOs : OperatingSystem.IsWindows() ? LaunchOs.Windows : LaunchOs.Linux);

    public Task<ProcessResult> OpenInVsCodeAsync(string path) => RunAsync("code", [path], path);

    public Task<ProcessResult> OpenTerminalAsync(string path) => _os switch
    {
        LaunchOs.MacOs => RunAsync("open", ["-a", "Terminal", path], path),
        LaunchOs.Windows => RunAsync("cmd", ["/c", "start", "cmd"], path),
        _ => RunAsync("x-terminal-emulator", [], path),
    };

    /// <summary>Shows the folder (or the file's folder) in the file manager.</summary>
    public Task<ProcessResult> RevealInFinderAsync(string path) => OpenWithShellAsync(path);

    /// <summary>Opens the file with its default app.</summary>
    public Task<ProcessResult> OpenFileAsync(string path) => OpenWithShellAsync(path);

    /// <summary>Opens an http or https URL in the browser; any other scheme is refused without running anything.</summary>
    public Task<ProcessResult> OpenUrlAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return Task.FromResult(new ProcessResult(-1, "", "Only http and https URLs can be opened.", "open " + url));
        return OpenWithShellAsync(uri.AbsoluteUri);
    }

    private Task<ProcessResult> OpenWithShellAsync(string target) => _os switch
    {
        LaunchOs.MacOs => RunAsync("open", [target], target),
        LaunchOs.Windows => RunAsync("cmd", ["/c", "start", "", target], target),
        _ => RunAsync("xdg-open", [target], target),
    };

    private Task<ProcessResult> RunAsync(string file, string[] args, string pathHint)
    {
        var cwd = Directory.Exists(pathHint) ? pathHint : Path.GetDirectoryName(pathHint);
        if (string.IsNullOrEmpty(cwd) || !Directory.Exists(cwd))
            cwd = Environment.CurrentDirectory;
        return _runner.RunAsync(file, args, cwd);
    }
}
