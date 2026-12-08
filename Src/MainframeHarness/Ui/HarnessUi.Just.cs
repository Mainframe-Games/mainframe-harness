using System.Text;
using MainframeHarness.Core.Just;

namespace MainframeHarness.Ui;

internal sealed partial class HarnessUi
{
    private readonly JustRunner _just = new();
    private RunningCommand? _command;
    private readonly List<string> _outputLines = [];
    private readonly List<string> _drainBuffer = [];
    private string _commandTitle = "";

    private void RegisterJustActions(Action<string, Action<string?>> on)
    {
        on("run-just", _ =>
        {
            var recipe = GetElementById("just-select")?.Value;
            if (string.IsNullOrEmpty(recipe) || CurrentPath is null)
            {
                SetStatus("No just recipe selected.");
                return;
            }

            StartCommand($"just {recipe}", () => _just.Start(CurrentPath, recipe));
        });
        on("output-stop", _ => _command?.Kill());
        on("output-close", _ =>
        {
            _command?.Kill();
            _command?.Dispose();
            _command = null;
            SetHidden("output-panel", true);
        });
    }

    private void LoadRecipes(ProjectState project)
    {
        if (project.RecipesLoaded)
        {
            RenderRecipes();
            return;
        }

        _ui.Run(() => _just.ListAsync(project.Info.Path), recipes =>
        {
            project.Recipes = recipes;
            project.RecipesLoaded = true;
            if (project == _current)
            {
                RenderRecipes();
                RenderWorkflow();
            }
        });
    }

    private void RenderRecipes()
    {
        var recipes = _current?.Recipes ?? [];
        var sb = new StringBuilder();
        foreach (var r in recipes)
            sb.Append($"<option value=\"{Markup.E(r.Name)}\"{(r.Name == "test" ? " selected=\"selected\"" : "")}>{Markup.E(r.Name)}</option>");
        if (recipes.Count == 0)
            sb.Append("<option value=\"\">no justfile</option>");
        _rmlCache.Remove("just-select");
        SetRml("just-select", sb.ToString());
    }

    /// <summary>Runs a shell command line (a workflow gate) in the current project, output in the panel.</summary>
    private void RunShellCommand(string commandLine)
    {
        if (CurrentPath is not { } cwd)
            return;
        StartCommand(commandLine, () => RunningCommand.Start("/bin/zsh", ["-lc", commandLine], cwd));
    }

    private void StartCommand(string title, Func<RunningCommand> start)
    {
        if (_command is { HasExited: false })
        {
            SetStatus($"Still running: {_commandTitle}. Stop it first.", error: true);
            return;
        }

        _command?.Dispose();
        _outputLines.Clear();
        _commandTitle = title;
        try
        {
            _command = start();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            SetStatus($"{title}: {e.Message}", error: true);
            return;
        }

        SetHidden("output-panel", false);
        RenderOutput();
    }

    private void TickJust()
    {
        if (_command is null)
            return;
        _drainBuffer.Clear();
        var n = _command.DrainLines(_drainBuffer);
        if (n > 0)
        {
            _outputLines.AddRange(_drainBuffer);
            if (_outputLines.Count > 2000)
                _outputLines.RemoveRange(0, _outputLines.Count - 2000);
        }

        RenderOutput();
    }

    private void RenderOutput()
    {
        if (_command is null)
            return;
        var state = !_command.HasExited ? "running" : _command.ExitCode == 0 ? "exit 0" : $"exit {_command.ExitCode}";
        SetText("output-title", $"{_commandTitle}   {state}");
        var start = Math.Max(0, _outputLines.Count - 400);
        var sb = new StringBuilder();
        for (var i = start; i < _outputLines.Count; i++)
            sb.Append("<div>").Append(Markup.E(_outputLines[i])).Append("</div>");
        sb.Append("<div id=\"output-end\"></div>");
        var before = _rmlCache.GetValueOrDefault("output-body");
        SetRml("output-body", sb.ToString());
        if (!ReferenceEquals(before, _rmlCache.GetValueOrDefault("output-body")))
            GetElementById("output-end")?.Element.ScrollIntoView(false);
    }
}
