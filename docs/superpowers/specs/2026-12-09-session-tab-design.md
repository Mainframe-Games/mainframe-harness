# The Session tab

The side panel's Git tab becomes a Session tab: what this Claude Code session *is* and what it is
*doing right now*. Staging and committing move into the full-window Git view.

## Intent

The side panel sits next to a live Claude Code session, and today it shows git status — which the
full-window Git view already shows better. The one thing the panel is well placed to show, and
nothing in the app shows at all, is the session's own context: the model and mode it runs under, how
full its context window is, which skills it has reached for, which subagents and background tasks
are running, what memory it loaded, and which MCP servers answered.

## Goals

- Answer "what is this session working with, and what is it doing" without reading the transcript.
- Show live work — subagents, background tasks — while it is still running, not after it lands.
- Lose nothing: staging, hunk staging, commit, push and PR all keep working.

## Non-goals

- No control surface. The tab reports; it does not start subagents, edit memory or toggle skills.
- No history. It describes the session as it stands, not a timeline (the transcript is the timeline).
- No new git features. Git UI moves; it does not grow.

## Anti-goals

- A wall of static lists. The session has ~90 tools, ~60 skills and 8 agents *available*; dumping
  them buries the three things actually in use. What is in use goes on top; what is merely installed
  is a count.
- Polling Claude Code or reading its internals. Everything comes off the stream we already read.

## Constraints

- Data has to come from the `stream-json` the harness already reads. Verified against a live run:
  `system/init` carries `model`, `permissionMode`, `cwd`, `output_style`, `claude_code_version`,
  `skills`, `agents`, `plugins`, `mcp_servers` (each with `connected` / `failed` / `needs-auth`) and
  `memory_paths`; `result` carries `usage` and `modelUsage` (hence `contextWindow`).
- `StreamJsonParser` currently keeps only `session_id` and `model` from `init` and drops the rest.
- RmlUi: a re-rendered RML string wipes its children, so a live `<input>` cannot live inside one.
  The commit message box must stay a static element in `main.rml`.
- The side panel is ~320dp wide. Everything has to read at that width.

## Approaches

1. **Move git into the Git view, side panel becomes Session only.** *(picked)* The Git view's graph
   already draws an "Uncommitted changes" row (today it just closes the view) and has a 290dp detail
   pane with a left list and a right diff — the same shape the staging UI needs. `AppendChange`,
   `AppendDiff` and the hunk actions get reused as they are.
2. **Keep Git as a fourth tab, add Session as the new default.** Cheapest, breaks nothing, but
   leaves the panel it was asked to replace sitting right there.
3. **Fold session context into the existing Workflow tab.** Rejected: Workflow is about the branch's
   journey to a PR; stuffing runtime state in muddies both.

## Design

### Core (`MainframeHarness.Core/Claude`)

- `SessionContext` record: `Cwd`, `PermissionMode`, `OutputStyle`, `Version`, `Skills`, `Agents`,
  `Plugins`, `McpServers` (`McpServer(Name, Status)`), `MemoryPaths`. `SystemInitEvent` carries one.
- `ResultEvent` gains `ResultUsage(Input, Output, CacheRead, CacheCreation, ContextWindow)`.
- `ClaudeSession` exposes `Context` (last init) and `Usage` (last result). Both null until the first
  turn — the panel says so rather than guessing.
- `TranscriptItem` gains `bool Background`, set by `TranscriptBuilder` when a `Bash` tool_use has
  `run_in_background: true`. No new activity tracker: skills, subagents and background tasks are
  already `TranscriptItem`s with a `ToolName` and a `ToolStatus` of `Running` / `Ok` / `Error`.
- Tests: parser against a full captured `init` line and a `result` with `usage`; the background flag.

### The panel (`Ui/HarnessUi.Session.cs`, new partial)

Top to bottom, each block omitted when empty:

```
Opus 5  ·  auto  ·  $1.26            <- model, permission mode, cost
CONTEXT  29k / 200k                  <- bar, amber past 70%, red past 90%
~/mainframe/mainframe-harness

RUNNING · 2
  ...  Task   review the diff
  ...  Bash   npm test     background

SKILLS USED · 2
  ok   superpowers:brainstorming
  ok   ponytail

MEMORY
  AGENTS.md                          <- click opens in VS Code
  ~/.claude/.../memory/  4 files

MCP · 4 ok · 1 failed · 3 need auth
  x    plugin:make-an-anime:anime     <- only the unhappy ones are listed
  !    claude.ai Sentry

60 skills · 8 agents · 5 plugins available
```

- "Running" is any tool item still `Running` that is a `Task`/`Agent`, a background `Bash`, or a
  `Skill`; it disappears as results arrive.
- "Skills used" is `Skill` tool items, deduplicated, most recent first.
- Memory lists the project's `AGENTS.md` / `CLAUDE.md` and the count of files under `memory_paths`.
- Marks are icons, never glyphs (`Markup.Ok`, `Markup.Fail`); the tab re-renders on the existing tick
  so elapsed times stay honest.

### Git

- `main.rml`: the `side-git` tab becomes `side-session`; `#side-git` becomes `#side-session`;
  `#commit-box` moves out of the side panel and into `#git-view`, below `#git-body`.
- The graph's "Uncommitted changes" row selects index `-1` instead of closing the view. At `-1` the
  detail pane shows the staged and unstaged lists on the left (`AppendChange`) and the selected
  file's diff with hunk buttons on the right (`AppendDiff`), and `#commit-box` is shown.
- `RenderGitPanel` loses its side-panel rendering; the git actions, `AppendChange` and `Commit` stay.
- The Git view opens on the working tree when there are uncommitted changes, so the commit flow is
  one click from the header's Git button.
- `harness.rcss`: swap `#side-git.hidden` for `#side-session.hidden` in the id-by-id `.hidden` rule.
- Command palette: "Git Panel" becomes "Session Panel"; `--action side-tab:session` for screenshots.

## Left to the builder

- Exact spacing, and whether the context bar is a bar or a number at 320dp.
- Whether "Skills used" counts repeats (`x2`) or just lists.
- Which of `AGENTS.md` / `CLAUDE.md` to show when a repo has both (this one has both, and `CLAUDE.md`
  only imports `AGENTS.md`).
