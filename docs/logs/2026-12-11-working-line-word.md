---
summary: >-
  The working line's word and the robot's animation come from one function, so they cannot disagree. The start of a
  turn says "Thinking", not "Working".
---

# 2026-12-11: The working line's word matches the robot

Branch `sessions/working-line-thinking`. No plan: a small change.

## What changed

- `Activity` in `HarnessUi.Sessions.cs` returns the robot's mode and the word beside it together. It replaces
  `RobotMode` and `ToolVerb`, two switches over the same tool names.
- At the start of a turn, before anything comes back, the robot was thinking and the line said "Working". It says
  "Thinking".
- After a tool finishes and before the model answers, the line showed typing and "Writing" when the item before the
  tool was assistant text. It shows thinking and "Thinking".
- `--action robot:<mode>` shows the mode's word and a sample clock ("Waiting · 11s"), not the mode's raw name.

## Decisions

- One mode can have several words: `type` is "Writing" for the answer and "Editing" for an edit tool, `run` is
  "Running", "Started", "Using" or "Calling" by tool. The word is the more exact of the two; the rule is only that
  both come from the same branch.

## Verified

- Each mode through `--action robot:<mode>`: six screenshots, the working line of each looked at.
- Gates: `just build` (0 warnings), `just test`, `just format-check`, `just docs-build`, `just workflow-check`.

## Not verified

- A live turn in the app: the start of a turn and the gap after a tool were not watched.
- The owner asked for this without the start questions.

## State changes

- None.

## Next

- None.
