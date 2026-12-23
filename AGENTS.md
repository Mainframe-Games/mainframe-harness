# Mainframe Harness

Instructions for any coding agent, or person, working here. `CLAUDE.md` only imports this file.

Read `.agents/workflow.md` before starting work. This project follows the
[Mainframe workflow](https://github.com/Mainframe-Games/workflow): its `mf-*` skills are installed once per machine,
and `mf-start` begins every piece of work.

A desktop app on [Mainframe Engine](https://github.com/Mainframe-Games/mainframe-engine): one window for every project
(Claude Code sessions, Git, docs, `just`). Design: `docs/design/harness.md`. What it does: `README.md`.

## Build & Run

```bash
just build        # 0 warnings, warnings are errors
just test         # core unit tests (no GPU)
just dev          # run from source; .rml/.rcss under Assets/ hot-reload in Debug
just shot out.png --view git   # screenshot without a person; look at it after any UI change
just screenshots  # regenerate docs/images (README)
```

- The engine is the `MainframeEngine` NuGet package (`MainframeEngineVersion` in `Directory.Build.props`), like any
  game. An engine feature or fix the harness needs is an issue and a PR in the engine repo, then a version bump here.
- Do not add packages without discussing them first. Versions sit on each `PackageReference`
  (`ImportDirectoryPackagesProps` is off).
- `main` keeps a linear history: work on a branch, squash-merge PRs.

## Layout

- `Src/MainframeHarness.Core/` — everything that is not UI, no engine dependency, unit tested: `Git/` (git + gh
  porcelain parsers, patches, `GraphLayout`), `Claude/` (`ClaudeSession` over `claude -p --input-format stream-json`,
  `StreamJsonParser`, `ClaudeSessionStore`; `AgentSession` is the base both agents share), `Codex/` (`CodexSession` over
  `codex app-server`, `CodexClient`), `Projects/`, `Docs/` (`MarkdownToRml`), `Workflow/`, `Just/`, `Launch/`,
  `Settings/`, `Process/`.
- `Src/MainframeHarness/` — `HarnessApp : Engine` with one `UiLayer` and the `HarnessUi` document; `Ui/HarnessUi.*.cs`
  is one partial per area; `Assets/Harness/` holds `main.rml`, `harness.rcss` and the SVG icons. `Platform/MacNative.cs`
  is the macOS menu bar and folder picker over the Objective-C runtime (menu clicks queue a command name that
  `HarnessUi.DrainCommands` runs through the same `_actions` as `data-action`). `MacAppDisplayName`, `AppIcon.png` and
  `Info.plist.in` (microphone prompt) make the engine package's dev `.app` bundle.

## RmlUi rules learnt the hard way

- RmlUi has no user-agent stylesheet: every element is inline unless the RCSS says otherwise (`harness.rcss` makes
  `div` a block).
- Bare text inside a `display: flex` element is not drawn: wrap labels in an element, or make the container an
  inline block (`.btn`).
- There is no `!important`; an id rule that sets `display` beats `.hidden`, so `.hidden` is listed id by id at the end
  of `harness.rcss`. Add a new id there when it gets `display` and can be hidden.
- The fonts (LatoLatin for text, JetBrains Mono for code, loaded by `HarnessUi.LoadCodeFont`) have no arrows, check marks or emoji: use the icons (`Markup.Ok`, `Markup.Fail`)
  and words. `Markup.E` drops emoji.
- `UiDocument` has a member named `Rml`: the RML helpers are `Markup`.
- Dynamic regions go through `SetRml` (skips unchanged strings); clicks route through `data-action` / `data-arg`.
  Background work goes through `_ui.Run`, whose callback runs on the main thread.
- The text widget stops keydown propagation: the root keydown listener is in the capture phase. Its shortcuts are Ctrl
  only, so the Edit menu sends Ctrl+key to the context (`SendEditKey`): that is how ⌘C/⌘V work on macOS.
- The Terminal tab: `Core/Terminal/PtyShell` (the login shell on a PTY through the system `script`; size set with
  `stty` on its tty) and `TerminalScreen` (an xterm screen, unit tested); `HarnessUi.Terminal` draws cells as spans and
  feeds keys from a hidden input. Its font loads before the document (RmlUi keeps a failed lookup), spaces are `&#160;`
  (RmlUi drops whitespace-only spans), and RmlUi reports no element sizes, so the grid comes from the panel width.
- Whitespace standing alone between two inline elements is dropped as well: `SelectableRml` (one span per word, so
  the transcript can be highlighted) keeps each word's trailing space inside its own span.
- `--action name[:arg]` (repeatable) runs any UI action at start: `settings`, `pick-model`, `show-terminal`,
  `side-tab:session` (the side panel: `session`, `docs`, `flow`, `term`), `select-change:W:<path>` (a working-tree
  file in the Git view, `S:` for staged),
  `panel-size:sidebar=320`, `type-enter:<input id>=<text>` (a real Return keydown), `drop:<path>` (the Finder-drop
  path), `select-range:2-14` (highlights that slice of the transcript's text, no mouse), `robot:<mode>` (the working line's
  robot without a turn: `type`, `read`, `search`, `run`, `wait`, `think`). Use it for screenshots and checks.
  `--sequence <n>` saves n frames in a row at a fixed 1/30 s and `--ui-scale <x>` scales the UI: `just robot-gifs`.
