using System.Text;
using MainframeEngine.UI.Rml;

namespace MainframeHarness.Ui;

internal sealed partial class HarnessUi
{
    private readonly List<(string Label, string Kind, string Action, string Arg)> _jumpHits = [];
    private string _jumpQuery = "";

    private void OnJumpKey(RmlKey key)
    {
        if (key == RmlKey.Escape)
        {
            HideJump();
            return;
        }

        if (key is RmlKey.Return or RmlKey.NumpadEnter)
        {
            if (_jumpHits.Count > 0)
            {
                var hit = _jumpHits[0];
                HideJump();
                if (_actions.TryGetValue(hit.Action, out var handler))
                    handler(hit.Arg);
            }

            return;
        }

        _ui.Post(UpdateJump); // after RmlUi applied the key to the input's value
    }

    private void UpdateJump()
    {
        var query = (GetElementById("jump")?.Value ?? "").Trim();
        if (query == _jumpQuery)
            return;
        _jumpQuery = query;
        _jumpHits.Clear();
        if (query.Length == 0)
        {
            HideJump();
            return;
        }

        bool Match(string s) => s.Contains(query, StringComparison.OrdinalIgnoreCase);
        foreach (var p in _projects.Where(p => Match(p.Info.Name)))
            _jumpHits.Add((p.Info.Name, "project", "select-project", p.Info.Path));
        if (_current is { } cur)
        {
            foreach (var d in cur.Docs.Where(d => !d.IsFolder && (Match(d.Title) || Match(Path.GetFileName(d.Path)))))
                _jumpHits.Add((d.Title, "doc", "open-doc", d.Path));
            foreach (var r in cur.Recipes.Where(r => Match(r.Name)))
                _jumpHits.Add(("just " + r.Name, "recipe", "jump-recipe", r.Name));
        }

        var sb = new StringBuilder();
        foreach (var hit in _jumpHits.Take(12))
            sb.Append($"<div class=\"jr row\" {Markup.Act(hit.Action, hit.Arg)}><div class=\"spacer\">{Markup.E(hit.Label)}</div><div class=\"dim small\">{hit.Kind}</div></div>");
        if (_jumpHits.Count == 0)
            sb.Append("<div class=\"jr dim\">No match</div>");
        SetRml("jump-results", sb.ToString());
        SetHidden("jump-results", false);
        if (!_actions.ContainsKey("jump-recipe"))
        {
            _actions["jump-recipe"] = arg =>
            {
                HideJump();
                if (arg is not null && CurrentPath is { } cwd)
                    StartCommand($"just {arg}", () => _just.Start(cwd, arg));
            };
        }
    }

    private void HideJump()
    {
        SetHidden("jump-results", true);
        _jumpQuery = "";
    }
}
