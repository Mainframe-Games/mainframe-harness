using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using MainframeHarness.Core.Claude;
using MainframeHarness.Core.Docs;
using MainframeEngine.UI.Rml;
using MainframeHarness.Core.OpenUi;

namespace MainframeHarness.Ui;

/// <summary>OpenUI blocks in assistant replies (docs/design/openui.md): drawn, clicked, typed in.</summary>
internal sealed partial class HarnessUi
{
    // Each session's blocks by "<item>:<block>", kept so $state and typed values survive re-renders (in memory only).
    private readonly ConditionalWeakTable<AgentSession, Dictionary<string, OuiInstance>> _blocks = new();

    // Blocks to redraw next frame: redrawing inside RmlUi's own event (a select reports its value while it is being
    // built) would free the element that event is running on.
    private readonly HashSet<string> _openUiDirty = [];

    private static readonly string OpenUiSystemPrompt = OpenUiPrompt.Build(OuiLibrary.Harness);

    private void RegisterOpenUiActions(Action<string, Action<string?>> on)
    {
        on("oui", OpenUiClick);
        on("settings-genui", _ =>
        {
            // The prompt is an argument of the claude process: UpdateOptions restarts it (with --resume) at the next message.
            _settings.GenerativeUi = !_settings.GenerativeUi;
            foreach (var s in _projects.SelectMany(p => p.Sessions).OfType<ClaudeSession>())
                s.UpdateOptions(s.Options with { AppendSystemPrompt = _settings.GenerativeUi ? OpenUiSystemPrompt : null });
            SettingsChanged(rescan: false);
            RenderSessions(force: true, scroll: false);
        });
    }

    /// <summary>The first item of the newest reply: blocks from here on are live, older ones stale.</summary>
    private static int LiveFrom(AgentSession s)
    {
        for (var i = s.Items.Count - 1; i >= 0; i--)
            if (s.Items[i].Kind == TranscriptKind.User)
                return i + 1;
        return 0;
    }

    private static string BlockId(string key) => "oui-" + key.Replace(':', '-');

    /// <summary>An assistant message: markdown runs as before, each openui block in its own element.</summary>
    private void AppendAssistant(StringBuilder sb, AgentSession s, int item, string text, bool live)
    {
        var runs = _settings.GenerativeUi ? OpenUiBlocks.Split(text) : [];
        if (!runs.Any(r => r.IsOpenUi))
        {
            sb.Append(SelectableRml.Wrap(MarkdownToRml.Convert(text), _words));
            return;
        }

        var blocks = _blocks.GetOrCreateValue(s);
        var b = 0;
        foreach (var run in runs)
        {
            if (!run.IsOpenUi)
            {
                sb.Append(SelectableRml.Wrap(MarkdownToRml.Convert(run.Text), _words));
                continue;
            }

            var key = item.ToString(CultureInfo.InvariantCulture) + ":" + (b++).ToString(CultureInfo.InvariantCulture);
            if (blocks.TryGetValue(key, out var ui))
                ui.Update(run.Text);
            else
                blocks[key] = ui = new OuiInstance(run.Text);
            sb.Append($"<div id=\"{BlockId(key)}\">{ui.Render(key, stale: !live)}</div>");
        }
    }

    /// <summary>A live block's node from a <c>data-arg</c> or <c>data-oui</c>: "&lt;item&gt;:&lt;block&gt;:&lt;node&gt;".</summary>
    private (AgentSession Session, string Key, OuiInstance Ui, OuiComponent Node)? OpenUiNode(string? arg)
    {
        if (_current?.Active is not { } s || arg?.Split(':') is not [var a, var b, var n]
            || !int.TryParse(a, CultureInfo.InvariantCulture, out var item) || item < LiveFrom(s)
            || !int.TryParse(n, CultureInfo.InvariantCulture, out var index)
            || !_blocks.TryGetValue(s, out var blocks) || !blocks.TryGetValue(a + ":" + b, out var ui) || index >= ui.Nodes.Count)
            return null;
        return (s, a + ":" + b, ui, ui.Nodes[index]);
    }

    // Only that block's element: replacing the transcript would put its scroll back at the top.
    private void TickOpenUi()
    {
        if (_openUiDirty.Count == 0)
            return;
        if (_current?.Active is { } s && _blocks.TryGetValue(s, out var blocks))
            foreach (var key in _openUiDirty)
                if (blocks.TryGetValue(key, out var ui) && GetElementById(BlockId(key)) is { IsValid: true } element)
                    element.InnerRml = ui.Render(key, stale: false);
        _openUiDirty.Clear();
    }

    private void OpenUiClick(string? arg)
    {
        if (OpenUiNode(arg) is not { } f)
            return;
        var events = f.Ui.Click(f.Node);
        var queuing = f.Session.InTurn;
        var open = OuiHost.Deliver(f.Session, events);
        foreach (var url in open)
            OpenLink(url.AbsoluteUri);
        if (events.Count(e => e.Type == "open_url") > open.Count)
            SetStatus("Only http and https links open from a reply.", error: true);
        if (events.Any(e => e.Type == "continue_conversation"))
        {
            if (queuing)
                SetStatus("Queued: it sends when this turn ends.");
            RenderSessions(force: true);
        }
        else
            _openUiDirty.Add(f.Key);
    }

    /// <summary>An input changed: the value goes into the block's state. A text field redraws on Return only, since
    /// redrawing it while it is typed in would take its focus away.</summary>
    private void OpenUiInput(string arg, RmlElement target, bool commit)
    {
        if (OpenUiNode(arg) is not { } f)
            return;
        var changed = f.Ui.Input(f.Node, f.Node.Type == "Checkbox" ? target.GetAttribute("checked") is not null : target.Value ?? "");
        if (commit || (changed && f.Node.Type != "TextInput"))
            _openUiDirty.Add(f.Key);
    }
}
