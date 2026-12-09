---
decisions: docs/decisions
decision_naming: dated
proposals: docs/design
plans: docs/plans
logs: docs/logs
state: docs/state.md
milestones: docs/milestones.md
state_max_lines: 100
layout:
lfs: required
engine: mainframe
---

# Project workflow

This project's settings for the [workflow](https://github.com/Mainframe-Games/workflow/blob/main/workflow/README.md). They win over the workflow pages.

In the block above, paths are relative to the repo root and a blank value means unused. `decision_naming` is `numbered`, `dated` or `slug`. `layout: standard` checks the [project layout](https://github.com/Mainframe-Games/workflow/blob/main/workflow/README.md#layout), `lfs: required` fails on a binary added or changed outside Git LFS, and `engine: mainframe` requires the `MainframeEngine` NuGet package. `layout` is blank here: the harness is an app (`Src/`, `Tests/`), not a game, so it has no `art/`, `game/` or `tools/`. Only a [state sync](https://github.com/Mainframe-Games/workflow/blob/main/workflow/state-sync.md) edits `state` and `milestones`.

## Gates

Commands that must pass before shipping.

- `just build` (0 warnings: warnings are errors)
- `just test`
- `just docs-build`
- `just workflow-check`

## Shipping

`move`

Use `move` when finished proposals move to a current-state doc. Use `status` when they stay where they are and gain a status and a dated build log.

## Commits

Subjects are `Area: outcome` (`App: …`, `Sessions: …`, `Git: …`, `Docs: …`); the PR number lands with the squash merge. Commit as work lands on the branch.

## Git

PRs squash-merge, and their branch is deleted on merge. GitHub enforces both.

One branch per change (`feature/<slug>`, or `<area>/<slug>`); `main` keeps a linear history. Push when the PR is ready.

## Human checks

- UI changes: `just shot out.png …` (or `--action` for a state) and look at the picture.
- What needs a person at the machine: dictation (the microphone prompt), the Terminal tab's login shell, the macOS menu
  bar and folder picker, and a real Claude Code session end to end. The owner uses the harness daily, so a change
  that touches them is tried in the app before it ships.
