# Mainframe Harness — design

**Status:** MVP built (2026-12-09); see the [README](../../README.md) for what works
**Mockup:** [Mainframe Harness mockup](https://claude.ai/artifact/TCdhb2zgYRfNPiF38ZyacR) (clickable; screenshots below)

## What it is

One desktop app for every project in `~/mainframe`. Pick a project, talk or dictate to Claude Code about it, open its
code in VS Code, read its docs, and drive its Git, all from one window. The app is built on Mainframe Engine: an
`Engine` subclass with an RmlUi UI, the same way the editor works today and the Music and Video apps will
(engine ADR 0291).

## Why

What the owner asked for, in their words: "a harness for all my projects", rendered by Mainframe Engine, with access
to Claude Code ("type and dictate stuff to Claude Code"), the ability to pick the project being worked on, open the
code in VS Code, open documentation, and a Git GUI "just like SourceGit" (history, branches, worktrees).

The deeper reason is still open (see [Open questions](#open-questions)). Two reasons it plausibly fits, both
proposals, not the owner's words:

- One place for many repositories. Today the work spans about 15 folders, with several Claude sessions and worktrees in
  flight at once.
- Dogfooding. A tool app the owner uses every day exercises the engine's UI, text and idle behaviour far harder than a
  game does.

## Goals

- Every Git repository under `~/mainframe` shows in a project list, with its branch and status.
- Claude Code sessions per project and per worktree, with typed and dictated input.
- Open the selected project (or worktree) in VS Code, on GitHub, in a terminal, and in Finder in one click.
- A Git GUI good enough to stop opening a separate one: status, hunk staging, commit, push, PRs with CI, and a full
  history view with a branch graph, branches, remotes, tags, worktrees, stashes and submodules.
- Project docs one click away: the files the Mainframe workflow names (`AGENTS.md`, current state, milestones,
  decisions, proposals).

## Non-goals

- A code editor. VS Code edits code; the harness only opens it.
- Reimplementing Claude Code. The harness drives the real `claude` CLI and shows its output; it never rebuilds tools,
  permissions or skills itself.
- A merge conflict editor in v1. Conflicts open in VS Code.
- A scene or game editor. Game mode is frozen (ADR 0291) and this app does not bring it back.
- Windows and Linux in v1 (proposal: macOS first, since that is where the owner works; nothing may block the other two).

## Anti-goals

It has failed, even if it works, if:

- Git operations are slower or riskier than the terminal. Anything destructive asks first.
- It lags the CLI: a new Claude Code feature needs a harness release before it can be used.
- It burns CPU or GPU while idle in the background all day.
- It becomes a second editor that has to be kept alive on every engine bump, the way Game mode was.

## Layout

### Main window

![Main window with the Session tab](../images/harness-main.png)

- **Top bar:** jump-to search (⌘K: projects, files, docs, `just` recipes) and the weekly Claude usage meter.
- **Projects (left):** every repository, its branch, and a dot for changed files or an open PR.
- **Project header:** name, path, branch, and the buttons **VS Code**, **Git** (opens the Git view), **GitHub**,
  **Terminal**, **Finder**, and a `just` recipe runner.
- **Centre:** one tab per Claude Code session (working, needs you, or idle), the transcript with collapsed tool calls
  and the plan, and the composer: model, permission mode, attached files, the dictation button and send. A message typed
  mid-turn queues above the composer; a question whose answers can be read off the reply gets buttons; an attached
  picture is drawn under its message, and a click opens it full window with arrows through the rest.
- **Side panel (right):** four tabs.
  - **Session:** what the live session runs with — model, permission mode, cost, how full its context window is, and
    the working directory — and what it is doing: running subagents, the shells it sent to the background (that call
    returns the moment the shell starts, so the list is what was started, not what is still going), the skills it used, the
    memory files it loaded, and any MCP server that did not connect. It reads the session's own `system/init` and turn
    results; nothing here is polled.
  - **Docs:** the pinned project docs, rendered.
  - **Workflow:** the workflow stage, the project's gates as runnable `just` commands, the open PR and its CI, and what
    waits on the owner.
  - **Terminal:** the project's login shell.

![Workflow tab while dictating](../images/harness-workflow-dictation.png)

### Git view

![Git view](../images/harness-git.png)

- **Toolbar:** Fetch, Pull, Push, PR, Branch, Worktree, Stash, GitHub, Terminal; **‹ Harness** goes back.
- **Refs (left):** local branches with ahead/behind, worktrees (path, the Claude session running there, and VS Code /
  Claude / Terminal buttons, + for a new one), remotes, tags, stashes, submodules.
- **Graph (centre):** one coloured lane per branch, joining its base at the fork; ref labels on commits; the working
  tree as a dashed dot at the top. Tabs: History, Changes, Stashes.
- **Commit detail (bottom):** message, SHA, author, date, parents, files, and the diff, with **Ask Claude about this
  commit** and **Open on GitHub**.

## How it works

### Approaches considered

**Claude Code integration** (picked: A)

| | Approach | Trade-off |
|---|---|---|
| **A** | Run the `claude` CLI as a child process per session in headless stream mode (`-p`, `--input-format stream-json`, `--output-format stream-json`), resuming with `--resume <session id>` | Structured events the UI can draw; CLI features arrive for free. Permission prompts need their own channel (below). |
| B | The Claude Agent SDK in a Node or Python sidecar | Richer API, but a second runtime to ship next to a .NET app, and the SDK lags the CLI. |
| C | Embed a terminal emulator running the interactive `claude` TUI | Exact CLI behaviour, but needs a terminal renderer in RmlUi and gives no structure to draw tabs, plans or states from. |

**Git backend** (picked: A)

| | Approach | Trade-off |
|---|---|---|
| **A** | Shell out to `git` and `gh` and parse porcelain output | No new package; same behaviour as the terminal, hooks and config included; worktrees fully supported. A process per call. |
| B | LibGit2Sharp | In-process and fast, but a new dependency (needs discussion per repo rules), native binaries, and partial worktree and hook support. |

**UI technology:** Mainframe Engine with RmlUi, as the owner asked. Avalonia or a web shell would be quicker for text-heavy
UI; they are not considered because the point is to run on the engine.

**Engine reference** (decided: B, the owner asked for the NuGet package)

| | Approach | Trade-off |
|---|---|---|
| A | The engine as the `engine/` git submodule, like the editor and the planned Music and Video apps (ADR 0289 layout) | Same layout as the other tool apps; render-test helpers available from source. Submodule upkeep. |
| **B** | The `MainframeEngine` NuGet package, like the showcase | Simplest build; only released engine versions; no render-test host. |

### Parts

- **Shell:** `HarnessApp : Engine`, a `SceneTree` with `UiLayer`s and RmlUi documents under `Assets/Harness/`. Icon
  buttons with tooltips throughout, as in the editor.
- **Projects:** scan `~/mainframe` (configurable roots) for folders with `.git`; pinned order and hidden projects in
  the user settings (`UserDataPaths`). Status refresh on file changes (the engine's `DebouncedFileWatcher`) and on
  window focus.
- **Session worktrees:** an empty session in a Git project shows a Worktree box, ticked when another session is
  already open in the main checkout. The first message then runs `git worktree add .claude/worktrees/<name> -b
  claude/<name> HEAD` (`/.claude/worktrees/` goes in `.git/info/exclude`) and starts `claude` there. Closing the tab
  removes the worktree and deletes the branch only when it has no changes and no commit that no other local or
  remote-tracking branch holds (`Core/Git/SessionWorktrees`). Sessions started outside the harness are not counted.
- **Claude sessions:** one `claude` process per open session, working directory = the project or worktree. The
  transcript is drawn from the stream events: messages, tool calls (collapsed, expandable), the plan, results.
  Session state (working / needs you / idle) comes from the events. Sessions survive an app restart through their
  session ids. The transcript follows the newest output while it is parked at the end; scroll up and it holds that
  view, and the waiting output lands when it is scrolled back to the end (replacing the RML resets RmlUi's scroll, so
  streaming lays the new content out and scrolls inside the same frame, before it is drawn). While a turn runs, a line
  under the transcript says what it is doing and for how long, beside a robot at its desk whose animation follows the work: typing for edits and the
  answer, reading for files and code searches, an antenna signal for the web, a prompt and a filling bar for commands
  and other tools, a mug in hand while an agent works, and a hand on its chin while thinking (boxes animated in
  RCSS; the line lives outside the transcript's RML, so its clock does not re-lay the transcript or restart the
  animation, and the robot's RML is empty when idle so the render-on-demand loop can sleep).

  | Mode | When | |
  |---|---|---|
  | `think` | thinking, before the first word | ![The robot thinking, hand on its chin, thought bubbles rising](../images/robot/think.gif) |
  | `read` | `Read`, `Glob`, `Grep` | ![The robot reading, its eye scanning lines on the screen](../images/robot/read.gif) |
  | `type` | `Edit`, `Write`, and writing the answer | ![The robot typing, keys and code lines moving](../images/robot/type.gif) |
  | `search` | `WebFetch`, `WebSearch` | ![The robot searching the web, its antenna sending signals](../images/robot/search.gif) |
  | `run` | `Bash` and every other tool | ![The robot running a command, a prompt and a filling bar on the screen](../images/robot/run.gif) |
  | `wait` | `Task`, `Agent`: a subagent works | ![The robot waiting with a steaming mug in hand](../images/robot/wait.gif) |

  `just robot-gifs` re-records them: `--action robot:<mode>` with `--sequence 72` (72 frames in a row at a fixed
  1/30 s) and `--ui-scale 3`, cropped and encoded with ffmpeg.
- **ChatGPT sessions:** a session can run on ChatGPT instead, picked in the model menu before its first message: one
  `codex app-server` process, on the login the Codex CLI keeps. Both agents share `AgentSession` (queue, state,
  prompts, transcript). Design: [ChatGPT sessions](codex-sessions.md).
- **Generative UI:** a reply can hold ` ```openui ` blocks in OpenUI Lang 1.0, drawn as live RML from a 16-component
  library: layout, text, tables, tags, progress, buttons and form inputs. `Core/OpenUi` is a C# port of the language
  that passes the spec's conformance fixtures; `OpenUiPrompt` tells Claude about the library through
  `--append-system-prompt`, generated from the same definition the renderer draws. A button's `@ToAssistant` goes
  through `ClaudeSession.Send` (queued mid-turn like a typed message), `@OpenUrl` opens http and https only, and only
  the newest reply's blocks are live. `$state` is in memory. Settings › Generative UI turns it off. Design:
  [openui](openui.md).
- **Permissions:** the session's permission mode is chosen in the composer (passed as `--permission-mode`). Prompts that
  still need an answer come through `--permission-prompt-tool stdio`, no MCP server: the CLI writes a
  `control_request` (subtype `can_use_tool`: `tool_name`, `input`, `description`, `permission_suggestions`,
  `tool_use_id`) and waits; the harness answers with a `control_response` whose `response` is
  `{"behavior":"allow","updatedInput":…}` (plus `updatedPermissions`, the suggestions sent back, for **Always**) or
  `{"behavior":"deny","message":…}` (plus `"interrupt":true` when Stop is pressed). Meanwhile the session is NeedsYou,
  the bar above the composer shows the first pending call, and typed messages queue. A `control_cancel_request` drops
  a pending one. A tool denied outright (listed in the result's `permission_denials`) still shows **Allow and
  continue**, which adds it to `--allowedTools` and resumes the session.
- **Questions:** `AskUserQuestion` arrives as a permission request too, but the bar never asks whether Claude may ask.
  It shows the questions with a button per option (the option's description is its tooltip) and **Skip** (a deny).
  One click answers a lone single-choice question; several questions, or a pick-any one, wait for **Send**. The answer
  is `allow` with the tool's input sent back plus `answers` (question text to label, several labels joined with
  `, `), the field the CLI's own prompt fills.
- **Attachments:** files dropped on the window from Finder, and an image pasted into the composer (written to a PNG in
  the temporary folder), show as thumbnails above the input, each with a remove button. Their absolute paths go with
  the next message, on their own lines; Claude Code reads them from there, as it does with a path dropped on a
  terminal.
- **Dictation:** push-to-talk (proposal: hold ⌥Space; plain Space types spaces) records the microphone and transcribes
  with Whisper.net on the device, already used by the editor's video mode. The words appear in the composer while they
  are spoken: a background loop re-transcribes the take so far every few hundred milliseconds, and releasing runs one
  last pass over the whole take. The text lands in the composer for review; it is never sent on its own. The model
  downloads on first use, and the first pass of a session waits for it to load.
- **Workspaces:** the sidebar shows one workspace at a time, so work and personal stay apart. A workspace is exactly
  the folders its owner added, one project each; nothing is scanned behind their back, and **Add All Projects in
  Folder** only expands a folder's repositories into entries once, at the moment it is picked. The switcher above the
  project list only switches; Settings is where they are made, renamed, deleted and filled, so there is one place to
  manage them. Settings written before workspaces (which scanned root folders) become the first workspace with those
  repositories as its folders. A project
  keeps its sessions while another workspace is in view.
- **Open in:** `code <path>`, the GitHub URL from `git remote get-url origin` (or `gh browse`), Terminal.app at the
  path, `open <path>`. Each worktree gets the same buttons.
- **`just` runner:** recipes from `just --summary`; output in a panel; exit code shown on the button.
- **Docs:** the paths in `.agents/workflow.md`'s front matter when the project has one, else `README.md`, `AGENTS.md`
  and `docs/`. Markdown rendered in RmlUi; SVG through the engine's `mfsvg`; Mermaid shown as source in v1.
- **Workflow tab:** gates parsed from the `## Gates` list in `.agents/workflow.md`; proposals in the proposals folder
  whose status is not accepted or shipped; `just state-pending` output when the recipe exists. Projects without a
  workflow file hide the tab.
- **Git:** every read is `git` porcelain (`status --porcelain=v2`, `log` with a custom format, `for-each-ref`,
  `worktree list --porcelain`, `stash list`, `submodule status`); every write is a `git` command shown in an output
  log. The graph layout (lanes) is computed in the app from parent SHAs. PRs and CI through `gh pr view --json` and
  `gh pr checks`, refreshed on focus and every 60 s while a PR is open (this reads the API; it costs no Actions
  minutes).
- **Safety:** force push, `reset --hard`, deleting a branch, removing a worktree with changes, and dropping a stash
  each confirm in a dialog that names what is lost. Force push to `main` is refused outright.
- **Usage meter:** shows the weekly Claude usage and marks the owner's 50% stop. The data source is an open question.

### Engine needs

Per ADR 0290, the harness asks the engine for hooks rather than patching it. Expected:

- Idle throttling: render only when something changed. Done in engine 1.2.2 (`EngineOptions.RenderOnDemand`): the
  harness turns it on, background work wakes the loop through `Core.UiWake`, and `HarnessUi.ScheduleNextFrame` asks
  for a frame when the next timed poll is due. Idle CPU 1.4% (was 20.9%).
- Text at scale in RmlUi: long scrolling transcripts and diffs (virtualised lists), multi-line text input with IME.
  The spike (Phase 0) finds out what is missing.

## Phases

0. **Spike (throwaway):** the shell, one RmlUi transcript, one `claude` stream session, a composer. Measure idle CPU and
   GPU and scrolling a 5,000-line transcript. Decide whether RmlUi holds up before anything else is built.
   Proposal (my call, owner may change it): Phase 0 is a go/no-go gate. What it finds missing becomes engine issues,
   done in the engine before Phase 1 starts; if one turns out too large, stop and bring it back to the owner rather
   than cutting the UI down.
1. **Shell and projects:** project list and status, project header with every Open-in button, the `just` runner,
   Claude sessions with tabs, states and permissions.
2. **Git view:** status, hunk staging, commit, push, open PR; the CI card sits in the Workflow tab.
3. **Git view:** graph, refs, worktrees with their sessions, stashes, submodules, commit detail.
4. **Docs, Workflow and dictation.**

Later (not v1): the usage meter (once there is a data source), engine version drift across repos with a one-click
bump, a release button for `publish.yml`, Windows and Linux.

## Done when (v1)

- Every Git repository under `~/mainframe` is listed with its branch and change count, updated within a few seconds of a
  change on disk.
- A Claude Code session can be started, used, left and resumed in any project or worktree, with permission prompts
  answered in the app, and dictated text reviewed before sending.
- VS Code, GitHub, Terminal and Finder open the selected project or worktree in one click.
- A day's Git work (stage hunks, commit, push, open a PR, watch CI, create and remove worktrees, read the graph) needs
  no other Git tool.
- Idle in the background, the app uses no measurable GPU and under 1% CPU (target to confirm in the spike).

## Open questions

For the owner:

1. What does the Claude desktop app's Code tab (sessions per folder, dictation, diffs, PR tracking) not do for you
   that the harness must? The answer sets what Phase 1 has to beat.
2. ~~Engine reference~~ Settled: the NuGet package.
3. Should sessions be shared with the terminal and the desktop app? Proposal: yes. The harness lists sessions from
   Claude Code's own session store and resumes them with `--resume`, so one started in a terminal shows up here and the
   other way round. If no, the harness keeps its own list of session ids. This changes the session model and how
   worktrees map to sessions in the Git view.
4. Is it for you only, or released? Proposal: you only for v1, run from a dev `.app` (the engine's
   `build/macos/DevAppBundle.targets`, which also gives the Info.plist the microphone needs). A release adds a repo,
   CI, signing, notarization and self-update: one more phase.

Settled without asking: which projects to list. Configurable roots (default `~/mainframe`) plus a hide list covers
both "every Git folder" and "only workflow projects".

The MVP went with the proposals for 3 (sessions shared with the CLI store) and 4 (owner only).

For the builder to confirm early:

- The current shape of the `claude` stream-json events and of `--permission-prompt-tool`.
- A source for weekly usage numbers; drop the meter if there is none.

## Left to the builder

Code layout, class names, the lane-layout algorithm, the RmlUi document split, settings file shape, refresh intervals
other than those named, the confirmation dialogs' wording, and the tests (unit tests for the porcelain parsers and the
lane layout at least).
