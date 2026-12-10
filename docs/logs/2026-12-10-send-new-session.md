---
summary: >-
  `--send` always opens a new session and `--model` reaches every session the run opens. Before, a scripted message
  went into the owner's restored tab, on their saved model.
---

# 2026-12-10: `--send` opens a new session

Branch `sessions/send-new-session`. No plan: a small fix.

## What changed

- `--send` opens a new session for its message, with the Worktree box unticked. Before, `SendComposer` sent it to the
  project's active tab, which at start is a tab restored from the owner's settings: the message resumed one of their
  real conversations.
- `--model` is applied straight after the settings load, before `SelectProject` restores tabs. Before, it was applied
  after, so restored tabs kept the saved model while the picker showed the override.

## Decisions

- A scripted run never makes a git worktree: the box is unticked for the `--send` session even when another session
  is open in the checkout.

## Dead ends

- None.

## Verified

- Found from the OpenUI ship's one real turn: the `--send` prompt sits at line 1040 of the owner's stored session
  `3e34f613…` (begun the day before), every reply after it is `claude-opus-5`, and 333k input tokens is that session's
  context. It cost $3.25.
- After the fix, a fake `claude` first on `PATH` logged one start: `--model haiku`, no `--resume`. The stored session
  did not grow, no worktree was made, and the screenshot shows the message in a third, new tab.
- Gates: `just build` (0 warnings), `just test`, `just format-check`, `just docs-build`, `just workflow-check`.

## Not verified

- A paid real turn: the fake `claude` shows the arguments, which is what was wrong.

## State changes

- None.

## Next

- `OpenSessions` holds the harness project's tab id twice, so it restores as two tabs of the same session.
