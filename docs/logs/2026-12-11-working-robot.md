---
summary: >-
  The working line under the transcript shows a small robot at a desk. Its animation follows what the turn is doing:
  typing, reading, searching the web, running a command, waiting on an agent, thinking.
---

# 2026-12-11: A robot at its desk on the working line

Branch `sessions/working-robot`. No plan: a small change.

## What changed

- The working line ("Thinking · 12s") left the transcript's RML. It is now `#working` under `#transcript`, with the
  robot (`#robot`) and the text (`#working-text`) as separate elements, and `#transcript-end` after it.
- The robot is plain boxes placed and animated by `harness.rcss`. `RobotMode` picks one of six modes from the running
  tool or the last transcript item: `type`, `read`, `search`, `run`, `wait`, `think`.
- `--action robot:<mode>` shows a mode without a turn, for screenshots.

## Decisions

- Boxes in RCSS, not SVG: RmlUi draws an SVG as one image and cannot animate its parts. Boxes also take the theme's
  colours, because `ThemeCss` substitutes them in `harness.rcss`.
- The working line is outside the transcript's RML so its clock does not replace the transcript every second: that
  would restart every animation, and it re-laid the whole transcript for one changed number.
- The robot's RML is empty when no turn runs: an animated element keeps RmlUi asking for frames, which would undo
  render on demand.
- The owner chose the design from mock-ups: a side view with a big head, a CRT and flying key caps.

## Dead ends

- A class named `dot` for the waiting dots collided with the sidebar's `.dot` rules. It is `wd`.

## Verified

- A live Haiku turn: the robot under the transcript, two frames apart showing the head, arms, keys and code moving.
- Each mode through `--action robot:<mode>`: one screenshot each, looked at.
- Gates: `just build` (0 warnings), `just test`, `just format-check`, `just docs-build`, `just workflow-check`.

## Not verified

- The motion itself on a Retina display: only still frames at 1x were looked at.
- CPU while a turn runs: the animation draws every frame, where the clock alone drew one a second.
- Themes other than the default.
- The owner asked for this without the start questions.

## State changes

- None.

## Next

- A change of mode replaces the robot's RML, so a quick Read, Edit, Read restarts the animation each time.
- MCP and Skill calls use `run`.
