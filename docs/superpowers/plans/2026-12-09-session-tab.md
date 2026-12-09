# Session Tab Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the side panel's Git tab with a Session tab showing the live session's model, context use, running subagents and background tasks, skills used, memory and MCP status; move staging and commit into the full-window Git view.

**Architecture:** `StreamJsonParser` already reads every line the harness needs — it just discards most of `system/init` and all of `result.usage`. Tasks 1-4 widen the Core records and expose them on `ClaudeSession`; no new tracker, because running subagents and background tasks are already `TranscriptItem`s with `ToolStatus.Running`. Tasks 5-6 are UI: git moves into the Git view's existing detail pane, and a new `HarnessUi.Session.cs` partial renders the panel.

**Tech Stack:** C# / .NET 11, xUnit, RmlUi 6.3 via MainframeEngine.

**Spec:** `docs/superpowers/specs/2026-12-09-session-tab-design.md`

## Global Constraints

- `just build` must pass with **0 warnings** — warnings are errors.
- `just test` is Core only, no GPU. UI partials are not unit tested; they are checked with `just shot`.
- Every dynamic string written into RML goes through `Markup.E`. RmlUi rejects a whole `SetRml` string containing a stray `{{` or `}}` (see 9f7f6c9); `Markup.E` escapes braces, raw interpolation does not.
- No new NuGet packages.
- The UI fonts have no check marks, crosses or emoji: use `Markup.Ok`, `Markup.Fail`, `Markup.Pending`.
- A live `<input>` cannot live inside a string passed to `SetRml` — re-rendering wipes its value.
- Parser changes must never throw on a missing or wrong-typed field; unknown shapes give null/empty.

## Review Focus

1. **An `init` line without the new fields** (older CLI, or the trimmed `Fixtures.Init`): every new list must come back empty, not null, and the panel must still render. Test in Task 1.
2. **`contextWindow` absent or 0** in `modelUsage`: the percentage must not divide by zero; the panel shows `--`. Test in Task 2.
3. **A session resumed from the store** never receives an `init` event, so `Context` stays null for the whole session. The panel must fall back to `ClaudeSession.Model` and show nothing else, not an empty-looking bug. Test in Task 4.
4. **A `memory_paths` directory that does not exist or cannot be read**: the file count is 0 and no exception escapes. Test in Task 6.
5. **A skill, server or command name containing `{`, `}` or `<`** (an MCP server named `plugin:{x}` or a background command with a brace): it must render escaped, not blank the panel. Test in Task 6.

---

### Task 1: `SessionContext` from `system/init`

**Files:**
- Modify: `Src/MainframeHarness.Core/Claude/StreamJsonParser.cs` (the `ClaudeEvent` records at the top, and the `"system"` case in `Parse`)
- Test: `Tests/MainframeHarness.Core.Tests/Claude/ParserAndSummaryTests.cs`, `Tests/MainframeHarness.Core.Tests/Claude/Fixtures.cs`

**Interfaces:**
- Produces:
  ```csharp
  public sealed record McpServer(string Name, string Status);
  public sealed record SessionContext(
      string? Cwd, string? PermissionMode, string? OutputStyle, string? Version,
      IReadOnlyList<string> Skills, IReadOnlyList<string> Agents, IReadOnlyList<string> Plugins,
      IReadOnlyList<McpServer> McpServers, IReadOnlyList<string> MemoryPaths);
  public sealed record SystemInitEvent(string? SessionId, string? Model, SessionContext Context) : ClaudeEvent;
  ```
  `Context` is never null. Fields read from the line: `cwd`, `permissionMode`, `output_style`, `claude_code_version`, `skills[]`, `agents[]`, `plugins[].name`, `mcp_servers[].name` + `.status`, and the *values* of the `memory_paths` object.

- [ ] **Step 1: Add fixtures**

In `Fixtures.cs`, add a `FullInit` const: a one-line `system/init` JSON carrying `cwd":"/tmp/x"`, `session_id":"s9"`, `model":"claude-opus-5"`, `permissionMode":"acceptEdits"`, `output_style":"default"`, `claude_code_version":"2.1.267"`, `skills":["ponytail","superpowers:brainstorming"]`, `agents":["Explore","Plan"]`, `plugins":[{"name":"superpowers","version":"7.0.2"}]`, `mcp_servers":[{"name":"blender","status":"connected"},{"name":"claude.ai Sentry","status":"needs-auth"}]`, `memory_paths":{"auto":"/tmp/x/memory/"}`. Keep the existing `Init` const unchanged — it is the no-new-fields case.

- [ ] **Step 2: Write the failing tests**

```csharp
[Fact]
public void InitContext()
{
    var e = Assert.IsType<SystemInitEvent>(StreamJsonParser.Parse(Fixtures.FullInit));
    Assert.Equal("acceptEdits", e.Context.PermissionMode);
    Assert.Equal("2.1.267", e.Context.Version);
    Assert.Equal(["ponytail", "superpowers:brainstorming"], e.Context.Skills);
    Assert.Equal(["superpowers"], e.Context.Plugins);
    Assert.Equal(["/tmp/x/memory/"], e.Context.MemoryPaths);
    Assert.Equal(("claude.ai Sentry", "needs-auth"), (e.Context.McpServers[1].Name, e.Context.McpServers[1].Status));
}

[Fact]
public void InitWithoutContextFields()
{
    var e = Assert.IsType<SystemInitEvent>(StreamJsonParser.Parse(Fixtures.Init));
    Assert.Equal("/tmp/x", e.Context.Cwd);
    Assert.Empty(e.Context.Skills);
    Assert.Empty(e.Context.McpServers);
    Assert.Empty(e.Context.MemoryPaths);
}
```

- [ ] **Step 3: Run them and watch them fail**

Run: `just test` — Expected: FAIL, `SystemInitEvent` has no `Context`.

- [ ] **Step 4: Implement**

Add the records above. In `Parse`, build the `SessionContext` from the init element. Add two private helpers next to the existing `Str`/`Flag`: `StringList(JsonElement e, string name)` returning the string items of an array (empty when absent or not an array), and `ObjectValues(JsonElement e, string name)` returning the string values of an object's properties. `Plugins` uses the `name` of each object in `plugins`.

- [ ] **Step 5: Run the tests**

Run: `just test` — Expected: PASS, including the existing `Init` test.

- [ ] **Step 6: Commit**

```bash
git add Src/MainframeHarness.Core/Claude/StreamJsonParser.cs Tests/MainframeHarness.Core.Tests/Claude/
git commit -m "Claude: parse the session context out of system/init"
```

---

### Task 2: `ResultUsage` from `result`

**Files:**
- Modify: `Src/MainframeHarness.Core/Claude/StreamJsonParser.cs` (`ResultEvent`, `ParseResult`)
- Test: `Tests/MainframeHarness.Core.Tests/Claude/ParserAndSummaryTests.cs`, `Fixtures.cs`

**Interfaces:**
- Produces:
  ```csharp
  public sealed record ResultUsage(long Input, long Output, long CacheRead, long CacheCreation, int ContextWindow)
  {
      /// <summary>Tokens the next turn starts with; 0 when the line carried no usage.</summary>
      public long ContextTokens => Input + CacheRead + CacheCreation;
  }
  ```
  `ResultEvent` gains a trailing `ResultUsage? Usage` parameter — null when the line has no `usage`.
  `ContextWindow` is the largest `contextWindow` among `modelUsage`'s entries, 0 when absent.

- [ ] **Step 1: Add fixtures**

`ResultUsageLine`: a `result` line with `usage":{"input_tokens":10,"cache_read_input_tokens":13614,"cache_creation_input_tokens":15472,"output_tokens":177}` and `modelUsage":{"claude-opus-5":{"contextWindow":200000}}`. `ResultNoWindow`: the same `usage` with `modelUsage":{"claude-opus-5":{}}`.

- [ ] **Step 2: Write the failing test**

```csharp
[Fact]
public void ResultUsageIsParsed()
{
    var u = Assert.IsType<ResultEvent>(StreamJsonParser.Parse(Fixtures.ResultUsageLine)).Usage;
    Assert.NotNull(u);
    Assert.Equal(29096, u.ContextTokens);
    Assert.Equal(200000, u.ContextWindow);
    Assert.Equal(177, u.Output);
    Assert.Equal(0, Assert.IsType<ResultEvent>(StreamJsonParser.Parse(Fixtures.ResultNoWindow)).Usage!.ContextWindow);
    Assert.Null(Assert.IsType<ResultEvent>(StreamJsonParser.Parse(Fixtures.ResultOk)).Usage);
}
```

- [ ] **Step 3: Run it and watch it fail**

Run: `just test` — Expected: FAIL, `ResultEvent` has no `Usage`.

- [ ] **Step 4: Implement**

Read the numbers in `ParseResult` with the same defensive style as the existing cost and duration reads: a missing or non-numeric field is 0.

- [ ] **Step 5: Run the tests** — Expected: PASS.

- [ ] **Step 6: Commit**

```bash
git commit -am "Claude: parse token usage and the context window out of result"
```

---

### Task 3: Mark background Bash calls

**Files:**
- Modify: `Src/MainframeHarness.Core/Claude/TranscriptItem.cs`, `Src/MainframeHarness.Core/Claude/TranscriptBuilder.cs` (the `ToolUseBlock tu` case in `ApplyAssistantBlock`)
- Test: `Tests/MainframeHarness.Core.Tests/Claude/SessionTests.cs`, `Fixtures.cs`

**Interfaces:**
- Produces: `TranscriptItem.Background` (`bool`, get/set), true when the tool is `Bash` and its input has `run_in_background: true`.

- [ ] **Step 1: Add a fixture**

`BashBackground`: a `Bash` tool_use, id `toolu_bg`, input `{"command":"npm test","run_in_background":true}`.

- [ ] **Step 2: Write the failing test**

```csharp
[Fact]
public void BackgroundBashIsMarked()
{
    var s = new ClaudeSession(new ClaudeSessionOptions());
    s.HandleLine(Fixtures.BashBackground);
    s.HandleLine(Fixtures.BashUse);
    s.DrainChanges();
    var tools = s.Items.Where(i => i.Kind == TranscriptKind.Tool).ToList();
    Assert.True(tools[0].Background);
    Assert.False(tools[1].Background);
}
```

- [ ] **Step 3: Run it and watch it fail** — Expected: FAIL, no `Background`.

- [ ] **Step 4: Implement** the property and set it in `ApplyAssistantBlock`.

- [ ] **Step 5: Run the tests** — Expected: PASS.

- [ ] **Step 6: Commit**

```bash
git commit -am "Claude: mark background Bash calls on the transcript item"
```

---

### Task 4: `ClaudeSession` exposes context and usage

**Files:**
- Modify: `Src/MainframeHarness.Core/Claude/ClaudeSession.cs` (the properties block, `Apply`'s `SystemInitEvent` case, `ApplyResult`)
- Test: `Tests/MainframeHarness.Core.Tests/Claude/SessionTests.cs`

**Interfaces:**
- Consumes: `SessionContext` (Task 1), `ResultUsage` (Task 2).
- Produces: `ClaudeSession.Context` (`SessionContext?`, last init, null until the first turn) and `ClaudeSession.Usage` (`ResultUsage?`, last result that carried usage — a later result without usage does not clear it).

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void ContextAndUsageSurviveTheTurn()
{
    var s = new ClaudeSession(new ClaudeSessionOptions());
    Assert.Null(s.Context);
    s.HandleLine(Fixtures.FullInit);
    s.HandleLine(Fixtures.ResultUsageLine);
    s.HandleLine(Fixtures.ResultOk);
    s.DrainChanges();
    Assert.Equal("acceptEdits", s.Context!.PermissionMode);
    Assert.Equal(200000, s.Usage!.ContextWindow);
}
```

- [ ] **Step 2: Run it and watch it fail** — Expected: FAIL, no `Context`.

- [ ] **Step 3: Implement** both properties with private setters, assigned in `Apply` / `ApplyResult`. `Version++` already fires for both events, so the UI re-renders.

- [ ] **Step 4: Run the tests** — Expected: PASS, and `just build` is clean.

- [ ] **Step 5: Commit**

```bash
git commit -am "Claude: the session keeps its context and last token usage"
```

---

### Task 5: Staging and commit move into the Git view

**Files:**
- Modify: `Src/MainframeHarness/Assets/Harness/main.rml` (move `#commit-box` from `#side-panel` into `#git-view`, after `#git-body`)
- Modify: `Src/MainframeHarness/Ui/HarnessUi.GitView.cs` (`RenderGraph`'s uncommitted row, `SelectCommit`, `RenderCommitDetail`)
- Modify: `Src/MainframeHarness/Ui/HarnessUi.cs` (`ApplyViewState`'s `commit-box` line)
- Modify: `Src/MainframeHarness/Assets/Harness/harness.rcss` (`#commit-box` placement only if the move needs it)

**Interfaces:**
- Consumes: the existing `AppendChange(StringBuilder, StatusEntry, bool staged)`, `AppendDiff(...)`, `_selectedChange`, `LoadSelectedDiff()`, `Commit()`.
- Produces: `_gvSelected == -1` means "the working tree is selected".

- [ ] **Step 1: Move the element**

In `main.rml`, cut the whole `<div id="commit-box">…</div>` out of `#side-panel` and paste it as the last child of `#git-view`, after `</div>` closing `#git-body`.

- [ ] **Step 2: Select the working tree from the graph**

In `RenderGraph`, the uncommitted-changes row's action becomes `Markup.Act("gv-select", "-1")` and its title becomes `"Uncommitted changes: stage and commit"`. Give it `sel` when `_gvSelected == -1`. In `SelectCommit`, an index of `-1` sets `_gvSelected = -1`, clears `_gvDetail`, calls `LoadSelectedDiff()` and `RenderCommitDetail()` without asking git for a commit.

- [ ] **Step 3: Render the working tree in the detail pane**

In `RenderCommitDetail`, when `_gvSelected == -1`: build `cd-left` as the staged list then the unstaged list, each with its label row and its "Stage all" / "Unstage all" button, using `AppendChange` exactly as the old side panel did; build `cd-right` with `AppendDiff(right, _selectedDiff, staged: _selectedChange?.Staged ?? false, maxLines: 600, hunkButtons: true)` when a change is selected. When nothing is staged or unstaged, `cd-left` says "Working tree clean."

- [ ] **Step 4: Show the commit box only there**

In `ApplyViewState`, `SetHidden("commit-box", !_gitViewOpen || _gvSelected != -1)`.

- [ ] **Step 5: Open the Git view on the working tree when there are changes**

Where the Git view is opened (`show-git-view`), select `-1` instead of `0` when `_current?.ChangeCount > 0`.

- [ ] **Step 6: Check it by hand**

Run: `just build && just shot /tmp/gv.png --view git` — Expected: 0 warnings; the shot shows the graph with the uncommitted row selected, the staged/unstaged lists in the detail pane and the commit box below. Look at the image.

- [ ] **Step 7: Commit**

```bash
git commit -am "Git: stage, diff and commit from the Git view's working-tree row"
```

---

### Task 6: The Session panel

**Files:**
- Create: `Src/MainframeHarness/Ui/HarnessUi.Session.cs`
- Modify: `Src/MainframeHarness/Assets/Harness/main.rml` (`side-git` tab → `side-session`, `#side-git` → `#side-session`)
- Modify: `Src/MainframeHarness/Assets/Harness/harness.rcss` (`#side-git.hidden` → `#side-session.hidden` in the id-by-id rule; styles for the context bar)
- Modify: `Src/MainframeHarness/Ui/HarnessUi.cs` (`_sideTab` default `"session"`, the `SetHidden` lines, the `side-tab` fallback)
- Modify: `Src/MainframeHarness/Ui/HarnessUi.Git.cs` (`RenderGitPanel` loses its `SetRml("side-git", …)` body; keep the actions, `AppendChange`, `Commit`, `GitWrite`, the refresh helpers)
- Modify: `Src/MainframeHarness/Ui/HarnessUi.Commands.cs` ("Git Panel" → "Session Panel", `side-git` → `side-session`)
- Test: `Tests/MainframeHarness.Core.Tests/Claude/SessionContextViewTests.cs` (new)

**Interfaces:**
- Consumes: `ClaudeSession.Context`, `.Usage`, `.Items`, `.Model`, `.TotalCostUsd`, `.Options.PermissionMode`; `TranscriptItem.Background`.
- Produces: `MemoryFiles(string dir)` in Core, and `RenderSessionPanel()` called from the same places that called `RenderGitPanel()`.

- [ ] **Step 1: Write the failing test for the one piece of logic worth testing**

In Core, memory listing is the only part with a filesystem edge. Create `Src/MainframeHarness.Core/Claude/SessionMemory.cs` with `public static class SessionMemory { public static IReadOnlyList<string> Files(string dir); }` — the `.md` file names directly under `dir`, sorted, empty when the directory is missing or unreadable.

```csharp
[Fact]
public void MemoryFiles()
{
    var dir = Directory.CreateTempSubdirectory().FullName;
    File.WriteAllText(Path.Combine(dir, "b.md"), "x");
    File.WriteAllText(Path.Combine(dir, "a.md"), "x");
    File.WriteAllText(Path.Combine(dir, "notes.txt"), "x");
    Assert.Equal(["a.md", "b.md"], SessionMemory.Files(dir));
    Assert.Empty(SessionMemory.Files(Path.Combine(dir, "nope")));
}
```

- [ ] **Step 2: Run it and watch it fail** — Expected: FAIL, no `SessionMemory`.

- [ ] **Step 3: Implement `SessionMemory.Files`**

Catch `IOException`, `UnauthorizedAccessException` and `ArgumentException` and return `[]`, matching `ClaudeModels`' style.

- [ ] **Step 4: Run the tests** — Expected: PASS.

- [ ] **Step 5: Rename the tab**

`main.rml`: `data-arg="git"` → `data-arg="session"`, the label `Git` → `Session`, `id="side-git"` → `id="side-session"`. `harness.rcss`: the same swap in the `.hidden` rule. `HarnessUi.cs`: `_sideTab = "session"` as the default and in the `side-tab` fallback, and `SetHidden("side-session", _sideTab != "session")`; delete the `commit-box` line's old condition (Task 5 replaced it). `HarnessUi.Commands.cs`: the palette entry becomes `new("Session Panel", "side-session", "1")` and `on("side-session", _ => _actions["side-tab"]("session"))`.

- [ ] **Step 6: Write `RenderSessionPanel`**

In the new partial, build one RML string in the spec's order, each block skipped when it has nothing:

- Header row: `Markup.E(ClaudeModels.DisplayName(model))`, the permission mode, `$cost`.
- `CONTEXT` — when `Usage` is non-null and `ContextWindow > 0`: a label row with `{tokens/1000}k / {window/1000}k` and a `<div class="ctx"><div class="ctx-fill" style="width: {pct}%;"></div></div>`; the fill gets `warn` past 70% and `hot` past 90%. When `Usage` is null or the window is 0, the row reads `--` and no bar is drawn.
- `cwd`, home-collapsed with the existing `Home` constant.
- `RUNNING` — items where `ToolStatus == Running` and (`ToolName` is `Task` or `Agent`, or `Background`, or `ToolName == "Skill"`), each `Markup.Pending` + name + `Markup.E(Markup.Trim(summary, 60))`, with `background` after a background Bash.
- `SKILLS USED` — `Skill` items, deduplicated on their summary, most recent first, `Markup.Ok` when done.
- `MEMORY` — the project's `AGENTS.md` and `CLAUDE.md` when they exist on disk, each a row with `Markup.Act("open-path", path)`; then one row per `Context.MemoryPaths` entry: the home-collapsed path and `SessionMemory.Files(path).Count` files.
- `MCP` — a label row counting connected / failed / needs-auth, then a row per server whose status is not `connected` (`Markup.Fail` for `failed`, `Markup.Pending` otherwise).
- A closing dim line: `{Skills.Count} skills · {Agents.Count} agents · {Plugins.Count} plugins available`.

Every name, path and summary goes through `Markup.E`. Add an `open-path` action next to the other actions if none exists: `_ui.Run(() => _launcher.OpenInVsCodeAsync(arg), r => ReportResult(r, null))`.

When there is no session, the panel reads "No session yet. Send a message to start one." When `Context` is null but a session exists (a resumed session, before its first turn), draw the header from `ClaudeSession.Model` and `Options.PermissionMode` and skip every `Context`-derived block.

- [ ] **Step 7: Call it**

Replace every `RenderGitPanel()` call that was there to refresh the side panel with `RenderSessionPanel()`, and call `RenderSessionPanel()` from the per-frame session tick that already calls `RenderTranscript`, so running work updates live. `RenderGitPanel` keeps only what the Git view needs.

- [ ] **Step 8: Style it**

In `harness.rcss`, next to the other side-panel rules: `.ctx` (4dp tall, `#2c3039`, rounded), `.ctx-fill` (`#38bdf8`), `.ctx-fill.warn` (`#f59e0b`), `.ctx-fill.hot` (`#ef4444`).

- [ ] **Step 9: Check it by hand**

Run: `just build && just shot /tmp/session.png --action type-enter:composer-input=what skills are loaded?` — Expected: 0 warnings, and the shot shows the Session tab with the model header, a context bar, the running row while the turn is live, and the MCP counts. Look at the image. Confirm the escaping case by hand: a server named with a brace renders as text, not a blank panel.

- [ ] **Step 10: Commit**

```bash
git add -A && git commit -m "App: the side panel's Session tab, replacing the Git tab"
```

---

### Task 7: Documentation and the screenshots

**Files:**
- Modify: `AGENTS.md` (the `Layout` bullet naming the UI partials, and the `--action` list if a new action name is worth naming)
- Modify: `README.md` (whatever describes the side panel's tabs)
- Modify: `docs/design/harness.md`
- Regenerate: `docs/images/` via `just screenshots`

- [ ] **Step 1: Update the three documents** so they describe the Session tab and say that staging and commit live in the Git view.
- [ ] **Step 2: Run `just screenshots`** and look at the regenerated images.
- [ ] **Step 3: Run `just build && just test`** — Expected: 0 warnings, all green.
- [ ] **Step 4: Commit and open the PR**

```bash
git add -A && git commit -m "Docs: the Session tab"
git push -u origin session-tab
gh pr create --fill
```
