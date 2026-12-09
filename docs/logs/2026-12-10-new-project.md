---
summary: >-
  The harness follows the Mainframe workflow (2.0.0, the plugin): .agents/workflow.md, the docs site, the state file
  and milestones, and the workflow's check in CI.
---

# 2026-12-10: The Mainframe workflow

Branch `feature/new-project`. Followed the workflow's New project page.

## What changed

- `.agents/workflow.md`: the standard folders under `docs/`, `lfs: required`, `engine: mainframe`; gates, commits, Git
  and human checks filled in.
- `.claude/settings.json`: auto memory off, the `mainframe` marketplace and the `mainframe-workflow` plugin.
- `AGENTS.md` points at the workflow; `justfile` gains `docs`, `docs-build`, `state-pending` and `workflow-check`.
- `docs/`: `index.md`, `state.md`, `milestones.md`, `notes/`, `inbox/`, rendered by `docs-site/` (Astro Starlight).
- `.gitattributes`: the workflow's LFS types, duplicates of the existing ones dropped. `.gitignore`: `builds/` and
  Obsidian's per-user files.
- `.github/workflows/workflow.yml`: `check.sh` from the workflow at `v2.0.0` on every PR.

## Decisions

- `layout` is blank: the harness is an app (`Src/`, `Tests/`), not a game, so it has no `art/`, `game/` or `tools/`.
- `docs/superpowers/` stays where it is: its specs and plans predate the workflow and are not in its folders.

## Dead ends

- None.

## Verified

- `just workflow-check` passes (2.0.0, `lfs` and `engine` on).
- `just docs-build`: 11 pages.

## Not verified

- `just build` and `just test`: no code changed.
- `scripts/protect.sh` was not run; the repo's ruleset predates this.

## State changes

- The state file and the milestones are created (allowed on the install branch).

## Next

- None.
