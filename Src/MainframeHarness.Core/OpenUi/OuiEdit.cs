namespace MainframeHarness.Core.OpenUi;

/// <summary>Incremental editing (language.md §7): a patch of changed statements merged into a program by name.</summary>
public static class OuiEdit
{
    /// <summary>The merged program text: patch statements replace by name or are appended, <c>name = null</c>
    /// deletes, and value statements <c>root</c> cannot reach are removed (when there is a <c>root</c>).</summary>
    public static string Merge(string current, string patch)
    {
        // A list, not a Dictionary: removing then adding keys would reuse freed slots and scramble the order.
        var merged = OuiProgram.Parse(current).Statements.Values.ToList();
        foreach (var s in OuiProgram.Parse(patch).Statements.Values)
        {
            var at = merged.FindIndex(x => x.Name == s.Name);
            if (s.Expr is OuiLiteral { Value: null })
            {
                if (at >= 0)
                    merged.RemoveAt(at);
            }
            else if (at >= 0)
                merged[at] = s;
            else
                merged.Add(s);
        }
        if (merged.Any(s => s.Name == "root"))
        {
            var byName = merged.ToDictionary(s => s.Name, StringComparer.Ordinal);
            var reached = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string>(merged.Where(s => s.Kind is OuiStatementKind.Query or OuiStatementKind.Mutation)
                .Select(s => s.Name).Append("root"));
            while (queue.TryDequeue(out var name))
                if (reached.Add(name) && byName.TryGetValue(name, out var st))
                    foreach (var r in OuiEvaluator.References(st.Expr))
                        queue.Enqueue(r);
            merged.RemoveAll(s => s.Kind == OuiStatementKind.Value && !reached.Contains(s.Name));
        }
        return string.Join("\n", merged.Select(s => s.Source));
    }
}
