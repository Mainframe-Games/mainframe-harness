---
summary: >-
  Every code-like region in the harness is JetBrains Mono (OFL, shipped under Assets/Harness/fonts) instead of the
  engine's Roboto Mono. The Terminal tab keeps the user's Nerd Font.
---

# 2026-12-10: JetBrains Mono for code

Branch `app/jetbrains-mono`. Small work, no plan.

## What changed

- `Assets/Harness/fonts/`: `JetBrainsMono-Regular.ttf`, `JetBrainsMono-Bold.ttf` and their `OFL.txt`, from the
  JetBrainsMono 2.304 release, in Git LFS.
- `HarnessUi.LoadCodeFont` loads both faces from the output `Assets` folder as the RmlUi family `JetBrains Mono`.
  `HarnessApp.OnLoad` calls it before the document loads, next to `LoadTerminalFont`: RmlUi keeps a failed face
  lookup for elements styled before the face exists.
- `harness.rcss`: all 18 `"Roboto Mono"` rules are `"JetBrains Mono"` — transcripts, tool blocks, diffs, the change
  list, markdown code and pre, the output pane, SHAs, branch tags, gates, the commit detail pane.
- The Terminal tab's fallback when no Nerd Font and no Menlo is found is `JetBrains Mono`, not `Roboto Mono`.
- `AGENTS.md`'s font note, and `docs/images/` regenerated with `just screenshots`.

## Decisions

- The Terminal tab keeps the user's Nerd Font Mono: it has the prompt icons (starship, powerlevel) that JetBrains
  Mono does not. JetBrains Mono is only its fallback. The owner did not answer the question; this was the
  recommended answer.
- Regular and Bold only. No italic face: no mono region in the harness sets `font-style: italic` except the
  terminal, which is on `TermMono`.
- Loaded from `AppContext.BaseDirectory`, not through RmlUi's file interface: the font never needs hot reload, and
  the load runs before the UI server resolves `Assets/` paths.

## Dead ends

- None.

## Verified

- `just build` (0 warnings), `just test` (207 passed), `just docs-build` (14 pages), `just workflow-check`.
- `just shot --view git` and `--action select-change:W:AGENTS.md`: the graph, SHAs, branch tags, the change list and
  the diff all render in JetBrains Mono. The engine log shows both faces loaded.

## Not verified

- The docs site (`docs-site/`) still renders code blocks in its own default mono; only the app changed.
- A real session transcript was not looked at in the app; the transcript pane shares the rules the diff pane uses.

## State changes

- None.

## Next

- None.
