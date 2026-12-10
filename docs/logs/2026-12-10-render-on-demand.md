---
summary: >-
  The harness renders on demand (engine 1.2.2): idle CPU falls from 20.9% to 1.4%, a streaming reply from 20.0% to
  11.2%. Background work wakes the loop through Core.UiWake; timed polls ask for a frame when they are next due.
---

# 2026-12-10: Render on demand

Branch `feature/render-on-demand`. Plan: [[plans/2026-12-10-render-on-demand]].

## What changed

- Engine 1.2.2. `HarnessApp` sets `RenderOnDemand` (not for `--screenshot`, which waits for frame N) and turns audio
  off: the harness plays no sound, and an open device keeps CoreAudio's IO thread running while idle.
- `Core/UiWake.cs`: a static wake handler the app points at `Tree.Frames.Request`. Called by `ClaudeSession` (every
  stream event and the process exit), `PtyShell` (every read, and once the shell exits and is reaped), `RunningCommand`
  (every line and the exit), `Dictation` (new partial text), `UiThread` (every post and every finished task, after
  `Busy` falls) and `MacNative`'s menu bar callback.
- `HarnessUi.ScheduleNextFrame`, at the end of `OnProcess`: asks for a frame when the earliest timed poll is due (the
  current project's status, the round robin over the others, the PR, usage, the status message's expiry, a working
  turn's one-second clock) and every frame while the transcript's jump to the end has not landed.

## Decisions

- One static hook in Core rather than a callback per object. Every producer already runs on its own thread and the UI
  drains them all each frame, so "something changed, draw" is all a producer needs to say.
- No animation keep-alive: the harness has no CSS animations, no level meter and no cursor blink. Hover and the
  composer caret are RmlUi's, which the engine already schedules.

## Measurements

macOS, M-series, Release build, this worktree as the project, `ps` CPU time over the sample window:

| Case | Before (engine 1.2.1) | After |
| --- | --- | --- |
| Idle window, 60 s after a 40 s settle (before: 30 s after 15 s) | 20.9% | 1.4% (2.1% with audio on) |
| Streaming reply, 4 events/s, 20 s | 20.0% | 11.2% |

The streaming case used a fake `claude` on `PATH` that writes stream-json lines (the real CLI's login had expired on
this machine). What is left at idle is the Git status polling, not frames.

## Not checked

- Visually that nothing lags: typing, scrolling, a real streaming reply, the Terminal tab, dictation and the menu bar.
  The owner tries it in the app before it ships.

## State changes

- The design's "Idle throttling" engine need is met (engine 1.2.2).

## Next

- A streaming reply re-renders the whole transcript's RML on each event; that, not the frame, is most of the 11%.
