<p align="center">
  <img src="docs/images/logo.png" width="96" alt="Mainframe Harness logo"/>
</p>

<h1 align="center">Mainframe Harness</h1>

**One window for every project.** Pick a repository, talk or dictate to Claude Code about it, read its docs, run its
`just` recipes, and drive its Git — branch graph, hunk staging, worktrees, PRs and CI — without leaving the app.

The harness is a desktop app built on [Mainframe Engine](https://github.com/Mainframe-Games/mainframe-engine): an
`Engine` subclass whose whole UI is RmlUi documents, rendered by the engine's Vulkan renderer. It is also the engine's
toughest dogfood: a tool used all day, full of text, scrolling and live state.

![A Claude Code session in the harness: the transcript with tool calls, the composer, and the Session panel](docs/images/session.png)

## Why

Work on Mainframe spans about fifteen repositories, with several Claude Code sessions and Git worktrees in flight at
once. Each project used to mean a terminal for `claude`, another for `just`, VS Code, a Git GUI, a browser tab for the
PR and a Finder window. The harness puts all of that behind one project list:

- **See everything at a glance.** Every project you open or keep in a projects folder, its branch, its changes, open PRs, and
  which Claude sessions are working or waiting for you.
- **Talk to Claude Code where the code is.** Sessions per project and per worktree, typed or dictated, resumable, and
  shared with the `claude` CLI.
- **Never open a separate Git tool.** Status, hunk staging, commit, push, PR and CI, and a full history view with the
  branch graph, branches, worktrees, stashes and submodules.

## Features

### Projects

- **Open any folder** (File › Open Folder, ⌘O, or **+** in the sidebar), Git repository or not, or add a **projects
  folder** (⇧⌘O) to list every Git repository directly inside it. Each project shows its branch, change count and a dot
  for changes, an open PR, a working session or a session that needs you. Status refreshes in the background. A folder
  without Git offers **Initialize Git**.
- The project header opens the project in **VS Code**, on **GitHub**, in **Terminal** and in **Finder** with one click,
  and runs any `just` recipe with live output.
- **Jump to anything** with ⌘K: projects, docs and `just` recipes.
- **A native macOS menu bar** (app, File, Edit, View, Go, Window, Help) with the usual shortcuts; ⌘C/⌘V/⌘A/⌘Z work in
  every text field.
- **Resizable panels:** drag the edges of the sidebar, the side panel, and the Git view's refs, commit list and commit
  detail. Sizes are kept; View › Reset Panel Sizes restores them.
- **Settings** (⌘, or the gear): theme, UI font (Geist, the default, or the engine's Lato), projects folders, opened
  folders, hidden projects, permission mode, model, bypass permissions, dictation, and the settings file.

### Claude Code

- One tab per session; each runs the real `claude` CLI in stream-JSON mode, so every CLI feature, skill and setting
  works as in the terminal.
- The transcript shows messages (markdown), thinking, tool calls (click to expand their output), the plan, cost and
  model. A stop button interrupts the turn.
- **Claude or ChatGPT per session:** pick a ChatGPT model in the model menu before the first message and the session
  runs on OpenAI's [Codex CLI](https://github.com/openai/codex), on your ChatGPT plan. Transcript, permission prompts,
  Stop, queued messages and worktrees work the same. Needs `codex`, logged in with `codex login`.
- **Model picker** like Claude Code's: the composer shows the model in use (the one the session reports); click it, press
  ⇧⌘M or type `/model` to choose Default, Opus, Sonnet, Haiku, Fable 5.2 or any model id (`/model <name>` switches
  directly).
- **Permission mode** per message, **auto** by default. **Bypass permissions** is available by default
  (`--allow-dangerously-skip-permissions`: offered, never the starting mode); turn it off in Settings. When a tool
  needs approval, the turn pauses on a bar above the composer: **Allow**, **Deny**, or **Always** (the CLI's own
  suggestion, such as accepting edits for the session). A tool denied outright still gets **Allow and continue**.
- **Worktree** box, as in Claude Desktop: a new session can work in a Git worktree of its own,
  `.claude/worktrees/<name>` on branch `claude/<name>`, made from HEAD at the first message. The box is ticked by
  itself when another session is already open in the repository, so parallel sessions do not edit the same checkout.
  Closing the tab removes the worktree and its branch when they hold nothing; otherwise both stay and the status bar
  says why.
- Sessions are Claude Code's own: the empty tab lists the project's stored sessions (from the CLI's session store) to
  resume, and open tabs come back after a restart.
- **Dictation:** hold ⌥Space (or click the mic) to record; Whisper transcribes on the device and the text lands in the
  composer for review. It is never sent on its own.
- **Type while it works:** a message sent mid-turn waits above the composer and goes the moment the turn ends. Drop it
  with its ×.
- **Attached pictures are drawn in the transcript** under the message that sent them, with the path kept (that is what
  Claude read). Click one to open it full window, and step through every picture the session was sent.
- **Generative UI:** Claude can answer with [OpenUI](https://github.com/thesysdev/openui) blocks that the harness draws
  as live UI: cards, tables, status tags, progress, lists, code, buttons and small forms. A button sends its message
  back to the session, so a choice is one click. It runs on a C# port of OpenUI Lang 1.0 that passes the spec's
  conformance tests; turn it off in Settings.

  ![A reply with OpenUI blocks: a card, a table of results with status tags, a numbered list and a live form](docs/images/openui.png)
- **A robot at its desk** under the transcript shows what the turn is doing: thinking, reading, typing, searching the
  web, running a command or waiting on an agent, with how long it has been at it.

  ![The working robot in its six modes: thinking, reading, writing, searching, running and waiting](docs/images/robot.gif)
- **Answer by clicking:** when a reply ends in a question whose answers can be read off it — a list of bold labels, or a
  short yes-or-no — the options appear as buttons above the composer. Anything else is typed, as before.

### Session

The **Session** tab is the context of the Claude Code session you are talking to: the model, permission mode and cost,
how full its context window is, the working directory, the subagents running right now, the shells it sent to the
background, the skills it has used this session, the memory files it loaded, and any MCP server that failed or needs
authorizing. It is read
from the session's own output — `system/init` and each turn's result — so it costs nothing and needs no polling.

### Git

![Git view: refs and worktrees, the commit graph, commit detail and diff](docs/images/git-view.png)

- **Working tree:** the **Uncommitted changes** row at the top of the graph holds the staged and unstaged files, the
  diff with per-hunk stage and unstage, discard (asks first), and the commit bar. Push and PR are in the toolbar, so
  they work on a clean tree too.
- **Images diff as pictures:** a changed `.png`, `.jpg`, `.gif`, `.bmp`, `.tga` or `.svg` shows before and after side by side
  instead of "Binary file." Git LFS files work too — the harness asks git for the filtered blob, so a pointer arrives as
  the image it stands for.
- **Git view:** the commit graph with lanes and ref labels; branches with ahead/behind (check out, delete); worktrees
  with **VS Code / Claude / Terminal** buttons and the Claude session running in each; remotes, tags, stashes (apply,
  pop, drop) and submodules; the selected commit's message, files and diff, with **Ask Claude**, **Open on GitHub** and
  **New branch here**.
- Fetch, pull (rebase, autostash), push, open or create the PR, new branch, new worktree, stash. Everything destructive confirms first.

### Terminal

- The **Terminal** tab (or the `>_` button) is your own login shell (`$SHELL -l`) on a real pseudo-terminal, one per
  project, like VS Code's integrated terminal: your prompt (starship, p10k), aliases and colours (16, 256 and 24-bit),
  Nerd Font icons (it uses your installed Nerd Font Mono, else Menlo), Ctrl+C/D/Z/R, Tab completion, history,
  full-screen programs (vim, less, htop) on the alternate screen, ⌘V paste (bracketed), and scrollback. It resizes with
  the panel.

### Docs and workflow

![A design doc rendered in the harness, with the Workflow tab](docs/images/docs-workflow.png)

- **Docs:** the project's pinned docs (state, milestones, decisions, proposals, plans, logs, `AGENTS.md`, README),
  markdown rendered in the app, with **Edit** (VS Code) and **Ask Claude** (puts the file in the composer).
- **Workflow:** for projects that follow the [Mainframe workflow](https://github.com/Mainframe-Games/workflow): the
  stage, the gates as one-click commands, the open PR with its CI checks, the proposals waiting on you, and
  `just state-pending`.

![The Docs tab](docs/images/docs-tab.png)

## Run it

Requirements: macOS, the .NET 11 SDK, `git`. Optional: the `claude` CLI (sessions), the `codex` CLI (ChatGPT sessions), `gh` (PRs and CI), `just`
(recipes), VS Code's `code` command, `ffmpeg` (dictation; the Whisper model downloads on first use).

```bash
just run                    # Release build
just dev                    # Debug: .rml/.rcss edits under Assets/ hot-reload
just run --project ~/mainframe/mainframe-engine --view git
```

| Keys | |
|---|---|
| ⌘K | Jump to a project, doc or recipe |
| Enter / Shift+Enter | Send / new line in the composer |
| hold ⌥Space | Dictate |
| ⌘O / ⇧⌘O | Open a folder / add a projects folder |
| ⌘, | Settings |
| ⇧⌘M or `/model` | Choose the model |
| Esc | Close the doc, a menu, Settings or the Git view |

Settings live in `~/.mainframe/harness/settings.json` (and in the Settings window): projects folders, opened folders,
hidden projects, theme, UI font, permission mode, bypass permissions, model, panel sizes and the open sessions. A new install lists no
projects until you open a folder or add a projects folder.

## How it works

```
Src/MainframeHarness.Core/   no engine dependency, unit tested
  Git/        git + gh porcelain parsers, diff and hunk patches, the lane graph
  Claude/     ClaudeSession (claude -p --input-format stream-json), the stream parser, the session store
  Codex/      CodexSession (codex app-server), its items as transcript rows, the model list
  Projects/ Docs/ Workflow/ Just/ Launch/ Settings/ Process/
Src/MainframeHarness/        the app (MainframeEngine NuGet package)
  HarnessApp.cs               Engine subclass: one UiLayer, one document
  Ui/HarnessUi.*.cs           one partial per area: projects, sessions, git, git view, docs, just, dictation
  Assets/Harness/             main.rml, harness.rcss, SVG icons
Tests/MainframeHarness.Core.Tests
```

- The UI is one RmlUi document. Each dynamic region is rebuilt as an RML string when its data changes, and clicks
  route through `data-action` attributes to one table of handlers.
- Git and GitHub go through the `git` and `gh` you already use (config, hooks and credentials included). Background
  work runs on the thread pool; results are applied on the main thread.
- The design and its open questions: [docs/design/harness.md](docs/design/harness.md).

```bash
just build      # 0 warnings (warnings are errors)
just test       # core unit tests
just shot out.png --view git     # a screenshot without a person (also: --tab docs|flow, --doc <path>)
just robot-gifs                  # the working robot's GIFs in docs/images
just screenshots                 # regenerate the images in this README (just screenshot-session: the first one)
```

## Status

An MVP, for the owner's own use on macOS. Not yet done: the weekly usage meter, Mermaid diagrams in docs, idle throttling (the app renders at the display rate; this needs
an engine hook), Windows and Linux.

## License

MIT, see [LICENSE](LICENSE).
