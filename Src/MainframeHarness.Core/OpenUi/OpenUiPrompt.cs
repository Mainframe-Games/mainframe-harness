using System.Text;

namespace MainframeHarness.Core.OpenUi;

/// <summary>The system prompt that tells Claude it may answer with OpenUI blocks (docs/design/openui.md). Built from the
/// library, so the components Claude is told about are the ones the harness draws.</summary>
public static class OpenUiPrompt
{
    public static string Build(OuiLibrary library)
    {
        var sb = new StringBuilder();
        sb.Append("""
            # Generative UI in this app

            This conversation is shown in Mainframe Harness, which draws OpenUI Lang blocks as interactive UI. You may
            put one inside a fenced code block tagged `openui` when UI serves the reader better than prose: a choice for
            them to make, a status with several parts, a table of results, a short form. Keep everything else markdown,
            and most replies need no block at all. Never put OpenUI outside an `openui` fence. When you end by asking the
            user to pick between options, give each option a Button: a click sends its label back to you. When you end
            by suggesting a next move that is the user's call (merge it, commit, fix what you found), offer it as one
            Button whose label is the short prompt they would type: `Button("Merge it and clean up",
            @ToAssistant("Merge it and clean up"), "primary")`. Offer none when nothing is pending.

            ## The language

            - One statement per line: `name = expression`. `root = ...` is what is drawn; other names are referenced by
              name and may be defined after they are used.
            - Components are calls with positional arguments in the order below; trailing optional arguments can be
              left out, and `null` skips one in the middle.
            - Values: strings in double quotes, numbers, `true`/`false`, `null`, arrays `[a, b]`, objects `{key: value}`,
              `+ - * / %`, comparisons, `&&`, `||`, `!`, `cond ? a : b`, `a.b`, `a[0]`.
            - State: `$name = "initial"` declares a variable. Pass `$name` as an input's `value` to bind it, and read it
              anywhere (`Text("Branch: " + $branch)`).
            - Built-ins: `@Count(list)`, `@Sum`, `@Avg`, `@Min`, `@Max`, `@Round(n, digits)`, `@Filter(list, "field",
              "==", value)`, `@Sort(list, "field", "asc")`, `@Each(list, "item", template)`.
            - Actions (a Button's `action`): `@ToAssistant("message")` sends you that message as the user's reply, with
              the block's field values; `@ToAssistant("message", context)` adds a context value. `@OpenUrl("https://...")`
              opens a web page. `@Set($name, value)` and `@Reset($name)` change state. `Action([@Set(...),
              @ToAssistant(...)])` runs several in order.
            - Only the newest reply's blocks can be clicked; older ones are disabled. Queries, mutations and tools are not
              available here.

            ## Components

            """);
        foreach (var c in library.Components.Values)
        {
            sb.Append("- `").Append(c.Signature).Append("`: ").Append(c.Description).Append('\n');
            if (library.Examples.TryGetValue(c.Name, out var example))
                sb.Append("  ```openui\n  ").Append(example.Replace("\n", "\n  ", StringComparison.Ordinal)).Append("\n  ```\n");
        }
        sb.Append("""

            ## A whole reply

            The tests pass. Do you want a PR?

            ```openui
            root = Stack([Row([Tag("120 passed", "green"), Tag("0 failed", "gray")]), Row([Button("Open a PR", @ToAssistant("Open a PR"), "primary"), Button("Not yet")])])
            ```

            """);
        return sb.ToString();
    }
}
