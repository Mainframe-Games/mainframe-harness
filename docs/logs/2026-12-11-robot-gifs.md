---
summary: >-
  The working robot's six modes are GIFs in the design doc, and all six together in the README. `just robot-gifs`
  records them through two new flags: `--sequence` (frames in a row at a fixed 1/30 s) and `--ui-scale`.
---

# 2026-12-11: GIFs of the working robot

Branch `feature/robot-gifs`. No plan: a small change.

## What changed

- `--sequence <n>`: with `--screenshot`, n frames in a row from `--frames`, saved as `name-000.png`…; the engine's
  `FixedDeltaTime` is 1/30 s, so RmlUi's animations step evenly whatever the capture costs.
- `--ui-scale <x>`: `UiServer.UserScale` at start, so a 48 x 32dp robot records at 3x.
- `just robot-gifs`: each mode through `--action robot:<mode>`, 72 frames, cropped and encoded with ffmpeg into
  `docs/images/robot/<mode>.gif`, and a 3 x 2 grid of all six into `docs/images/robot.gif`.
- `docs/design/harness.md` has a table of the modes, when each shows, and its GIF; the README shows the grid under
  Claude Code.

## Decisions

- Frames from the app itself, not a screen recording: a fixed delta gives even steps and needs no window position.
- GIF, not video: GitHub's README and the docs site both show it inline, and Astro keeps it animated (WebP, 72 frames).

## Dead ends

- None.

## Verified

- Frames from every GIF looked at, coalesced: each mode moves.
- `just docs-build`: the design page's images are 72-frame animated WebPs.
- Gates: `just build` (0 warnings), `just test`, `just format-check`, `just docs-build`, `just workflow-check`.

## Not verified

- The crop is fixed pixels for a window clamped to 2560 x 1316 (this Mac's screen); another screen may miss the robot.
- Loops are 2.4 s: `type` and `read` are seamless, others jump slightly at the wrap.
- Owner asked without the start questions.

## State changes

- None.

## Next

- None.
