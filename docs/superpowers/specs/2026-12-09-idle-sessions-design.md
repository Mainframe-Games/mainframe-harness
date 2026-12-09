# Idle sessions sleep

**Status:** proposal, not built. **Idea from:** opencode's Claude Agent provider
(`specs/v2/claude-agent-provider.md`, "Processes"), which runs the same `claude` CLI the harness does.

A session's `claude` process stops after a few idle minutes and comes back with `--resume` on the next message. The
tab looks the same; only the process is gone.

## Intent

Every open session tab keeps one `claude` child process alive until the tab closes or the app quits
(`ClaudeSession.Start` keeps the process and its stdin open between turns). The harness is meant to stay open all day
across about 15 repositories, with several tabs each, so idle processes pile up: memory, MCP server children (each
`claude` starts its own MCP servers), and file watchers, all for sessions nobody is talking to. The design's anti-goals
already say the app must not burn resources while idle in the background; this is the Claude side of that.

opencode met the same problem with the same CLI and settled on: one long-lived process per session, stopped after 5
minutes idle, resumed from the saved session on the next message.

## Goals

- An idle session holds no process after the idle time (default 5 minutes).
- The next message to a sleeping session works exactly as it does today, apart from the resume start-up.
- Nothing a person is waiting on is ever cut off: a running turn, a permission prompt, a background task.

## Non-goals

- Sleeping the app itself (render throttling when the window is in the background). That is the separate "idle
  throttling" item, which needs an engine hook.
- Limiting how many sessions can be open.
- Keeping a pool of warm processes.

## Design

### When a session may sleep

A session sleeps when all of these have held for the idle time:

- `State` is `Idle` (not `Working`, `NeedsYou`, `Error` or `Exited`);
- `PendingPermissions` is empty;
- no background work is running: no tool item with `Background` still open, no subagent or background task the
  Session tab lists as running;
- `Queued` is empty.

The clock starts when the last of these becomes true, and any change resets it. Like opencode, time spent waiting on a
person (a permission prompt, a question) never counts as idle, because stopping then would cancel the call.

### Going to sleep

`ClaudeSession` gets one method, called once per frame from the UI with the current time:

```csharp
/// <summary>Stops the process when the session has been idle for <paramref name="after"/>; the next Send resumes it.</summary>
public void SleepIfIdle(DateTimeOffset now, TimeSpan after)
```

It closes stdin (the CLI exits on end of input) and kills the process tree if it has not gone within a few seconds,
the same as `Stop(restarting: true)`. A `sleeping` flag, like the existing `interrupting` flag, makes the
`ProcessExitedEvent` that follows land as `Idle` with no error item, instead of `Exited` or `Error`.

`State` stays `Idle`. A new `Asleep` property (true while there is no process and the session has a `SessionId`) lets
the UI say so.

### Waking up

Nothing new: `Send` already calls `Start()`, which starts the process with `--resume <SessionId>` when there is none.
The CLI answers a resume with the empty acknowledgement result the session already ignores (`NumTurns: 0`).

### Options and the idle time

- Setting: "Stop idle sessions after" with Off, 1, 5 (default) and 15 minutes, in `HarnessSettings`.
- An options change (`UpdateOptions`) already restarts the process on the next send; sleeping changes nothing there.

## UI

The tab's state dot gets a fourth look for asleep: hollow grey. The tooltip says "Asleep: the next message resumes it".
The Session tab's header shows "asleep" where it shows the process state. No other change.

## Edge cases

- **Resume fails** (the session file was deleted or moved): `--resume` already reports this as a result with `errors`,
  which the session shows as an error item (`AFailedResumeSaysWhyInsteadOfDyingQuietly`). The tab offers a new session.
- **Worktree removed while asleep:** the process cannot start in a missing folder; `Start` already fails with a reason.
- **Context and usage:** `Context` and `Usage` are kept while asleep; the next `system/init` replaces `Context`.
- **Prompt cache:** a resumed session sends the same prefix, so it should still hit the prompt cache within its TTL.
  Measure the first turn after a wake (cache read vs creation tokens) before calling this done.
- **Cost display:** `costBase` already carries the total across process restarts.

## Testing

- Unit tests in `SessionTests` drive `SleepIfIdle` with explicit times: no sleep while `Working`, while a permission
  is pending, while a background tool is open, or before the idle time; sleep after it; the exit that follows leaves
  `Idle` with no error item; `Send` after sleeping starts a process with `--resume` (assert on `BuildArgs`).
- By hand: open three sessions, wait out the idle time, check `ps` shows no `claude` children, then send to each.

## Open questions

- How much does one idle `claude` hold (memory, MCP children)? Measure before tuning the default; if it is small, the
  default could be 15 minutes.
- Should the visible tab ever sleep? Proposal: yes; resuming takes about a second and the person is about to type.

## Size

About half a day: the method, the flag, the setting, the dot, and the tests.
