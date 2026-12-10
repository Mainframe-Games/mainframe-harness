# Plan: Render on demand

**Status:** done, see [[logs/2026-12-10-render-on-demand|log]]
**Docs:** [[harness]]
**Started:** 2026-12-10

## Goal

The harness stops drawing every frame when nothing changes. Engine 1.2.2 has the hook (`EngineOptions.RenderOnDemand`,
`SceneTree.Frames`; engine ADR in its `docs/design/engine-lifecycle.md#render-on-demand`): the loop sleeps on SDL
events, input always draws, and the app asks for frames when something else changed.

## Not in scope

- Lower cost per frame (re-rendering the transcript's RML on every event). A streaming reply still draws one frame per
  event.
- Throttling the Git status polls themselves (one `git status` per project every 0.5 s round robin, then a 30 s rest).

## Steps

- [x] Bump `MainframeEngineVersion` to 1.2.2 and set `RenderOnDemand` (off for `--screenshot`, which counts frames).
      Verified by: `just build`.
- [x] Every background producer wakes the loop through `Core.UiWake` (Core has no engine reference): Claude stream
      events and process exit, PTY output and exit, `just` recipe lines and exit, dictation partial text, `UiThread`
      posts and finished tasks, macOS menu bar commands. Verified by: a unit test that a Claude event calls the handler.
- [x] Timed polls ask for their frame: `HarnessUi.ScheduleNextFrame` requests the earliest of the current project's
      status (4 s), the round robin (0.5 s / 30 s), the PR (60 s), usage (5 min), the status message's expiry (12 s),
      the working turn's clock (1 s) and the transcript scroll landing. Verified by: idle CPU below.
- [x] Animations: the harness has none of its own (no `@keyframes`, no level meter, no cursor blink); RmlUi
      transitions and the caret are the engine's (`GetNextUpdateDelay`). Verified by: reading `harness.rcss` and the
      terminal renderer.
- [x] Measure idle and streaming CPU before and after. Verified by: the numbers in the log and the PR.

## Done when

- Idle CPU drops from about 20% to near the design's 1% target, and a streaming reply still updates as events arrive.
