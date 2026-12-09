# Other models, through opencode

**Status:** proposal, not built; later than the others (the owner works in Claude Code first). **Idea from:**
opencode's Claude Agent provider (`specs/v2/claude-agent-provider.md`, "History and Switching Models") and its HTTP
server (`packages/protocol/openapi.json`).

A session tab can run on a model that is not Claude, through the `opencode` the person has installed. Claude Code stays
the default and the only first-class backend; the harness writes no provider code of its own.

## Intent

The owner wants to use other models now and then, without giving up Claude Code for the daily work. There are two ways
to get there:

1. Write a provider layer in the harness: API keys, request formats, tool calling and an agent loop per vendor. This is
   OpenHarness's road, and it breaks the harness's non-goal of never rebuilding the agent.
2. Drive an agent that already speaks to every vendor. opencode is one: the providers in the models.dev catalog, its own tools, permissions,
   sessions and compaction, all behind a local HTTP API with a published OpenAPI document.

This proposal is the second. The harness stays a client of agents, never an agent.

## Goals

- Start a session on any model opencode offers, in any project or worktree, from the same model picker.
- That session looks and behaves like a Claude one: transcript, tool lines, the permission bar, interrupt, queue.
- Carry a conversation from one backend to the other on request.

## Non-goals

- Live history sync between backends (switching a running session's model across backends turn by turn). opencode
  does this with history fingerprints, checkpoints and Claude session forks (`claude-agent/sync/`); it is a lot of
  machinery for a rare need.
- Running Claude through opencode. opencode can (its `claude-agent` provider runs the real `claude`), but the harness
  already runs `claude` directly with every feature; going through opencode would turn features off (opencode disables
  Claude Code's memory, compaction and CLAUDE.md loading so its own win).
- Reading or storing anyone's API keys or logins. opencode keeps its own (`opencode auth login` in a terminal).
- Bundling opencode. It is the person's install, like `claude`.

## Design

### Step 1: the seam

Extract `IAgentSession` from what the UI uses on `ClaudeSession` today, and nothing more: `Items`, `State`, `InTurn`,
`Title`, `Model`, `Usage`, `TotalCostUsd`, `Queued`, `PendingPermissions`, `Version`, `Send`, `Interrupt`,
`AnswerPermission`, `UpdateOptions`, `DrainChanges`, `Dispose` (`InTurn`, `PendingPermissions` and
`AnswerPermission` arrive with PR #8). `ClaudeSession` implements it unchanged; the UI holds
`IAgentSession`. Claude-only parts (`Context`, the Session tab's skills and MCP lists, `AllowAndRetry`) stay on
`ClaudeSession` and the UI checks the type for them. This step changes no behaviour and is worth doing only together
with step 2.

### Step 2: `OpencodeSession`

- **Server:** one opencode server per harness, not per session. Prefer the person's background service when it runs
  (`opencode service status` names it; `opencode service get password` gives its local credential), else start a
  private one (`--standalone`). Commands to confirm against the installed version; the API document's title says
  "Experimental HttpApi", so the harness reads the server's version at connect and refuses versions it was not tested
  with, with a clear message.
- **Calls** (from `openapi.json`):

| Harness | opencode |
| --- | --- |
| New session in a folder | `POST /api/session` |
| Send | `POST /api/session/{id}/prompt` |
| Model | `GET /api/model`, `GET /api/provider`, `POST /api/session/{id}/model` |
| Interrupt | `POST /api/session/{id}/interrupt` |
| Permission prompt | events from `GET /api/event`; answer with `POST /api/session/{id}/permission/{requestID}/reply`, `{ "decision": "once" \| "always" \| "reject" }` |
| Transcript | `GET /api/session/{id}/message/...` and the event stream |

- **Events:** `GET /api/event` is a server-sent event stream; a reader thread turns events into the same queue of
  changes `ClaudeSession` drains, so `Items` stays single-threaded.
- **Mapping:** opencode's tool parts map onto the existing tool items (`ToolSummaries` gets opencode's tool names:
  `shell`, `edit`, `read`, …); its permission requests onto `PendingPermissions` (`once` = Allow, `always` = Always,
  `reject` = Deny), so the permission bar and notifications work unchanged.
- **HTTP** through `HttpClient` and `System.Text.Json`: no new package.

### Step 3: carry a conversation across

**Continue in…** on a tab opens a new tab on the other backend, seeded with one message: the conversation so far as
plain text (user and assistant text, tool lines as their one-line summaries, no thinking), wrapped the way opencode
wraps history Claude has not seen:

```text
<conversation-checkpoint>
The following is conversation history from another session that you have not seen. Treat it as prior conversation,
not a new request. Continue with the user messages after this checkpoint.
...
</conversation-checkpoint>
```

The original tab stays as it was. Long histories are cut from the start to fit the new model's context, with a line
saying how much was left out.

## UI

![The model picker with opencode models, and Continue in](../../images/other-models.svg)

- The model picker gains a second group, "opencode", listing its connected providers' models (from `GET /api/model`),
  shown only when opencode is installed.
- A tab on opencode shows the model's provider beside its name in the tab and the Session tab, so it is never mistaken
  for a Claude session.
- The Session tab shows what it can for an opencode session (model, context, cost); skills, MCP and memory rows are
  hidden.

## Edge cases

- **opencode not installed or the server will not start:** the group is absent from the picker; nothing else changes.
- **Server restarts or upgrades mid-session:** the tab goes to `Error` with the reason; the session can be reopened by
  id (opencode stores its sessions).
- **Plan limits and billing** are opencode's and the provider's; the harness shows opencode's reported cost.

## Testing

- Step 1: the existing tests, unchanged, pass with the UI on the interface.
- Step 2: parser tests on recorded event-stream lines from a real `opencode` run, like the Claude fixtures; a fake
  server for `OpencodeSession` (an `HttpMessageHandler` replaying recorded responses).
- By hand: one session per backend in the same project; a permission prompt answered from the bar on each.

## Open questions

- Is the background service or a private server the better default? The background service shares sessions with the
  opencode TUI and desktop app, which may or may not be wanted.
- Codex's CLI could be a third backend the same way. Not researched.

## Size

Step 1 about an hour. Step 2 two to three days. Step 3 half a day.
