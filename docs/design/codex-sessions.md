# ChatGPT sessions, through Codex

**Status:** built (2026-12-24)
**Milestone:** M16 (other models)

## Problem

Every session ran Claude Code. The owner also pays for ChatGPT with Codex and wants to pick Claude or ChatGPT for each
session, on that subscription.

## Design

A session runs on Claude Code or on ChatGPT, picked in the composer's model menu before the first message. A ChatGPT
session is one `codex app-server` process, OpenAI's interface for apps like this one, on the login the Codex CLI keeps.
The harness never reads or stores that login, and a ChatGPT plan is used, not API credits (the menu says so when Codex
is logged in with an API key).

M16 planned opencode's HTTP server for every other vendor. For ChatGPT alone `codex app-server` fits better: it speaks
JSON lines over stdin and stdout, as `claude` does, so there is no server, port or password. The
[opencode design](../superpowers/specs/2026-12-09-other-models-design.md) stays the road for other vendors.

## Parts

- `Core/Claude/AgentSession`: what both agents share. The process and its reader threads, the queue, the state, pending
  prompts, the transcript. `ClaudeSession` and `CodexSession` add their protocol.
- `Core/Codex/CodexSession`: the handshake, turns and answers. It is translated on the thread that calls
  `DrainChanges`, so it holds no locks.
- `Core/Codex/CodexItems`: Codex's thread items as transcript rows, under Claude Code's tool names (`Bash`, `Edit`), so
  they look and animate the same.
- `Core/Codex/CodexClient`: the login, the model list and a stored thread's history, each from a short-lived process.
- `Core/Settings/SavedTab`: an open tab in the settings file. `codex:` before the id marks a ChatGPT one.

| Harness | Codex |
| --- | --- |
| Start, reopen | `initialize`, `initialized`, then `thread/start` or `thread/resume` |
| Send, Stop | `turn/start`, `turn/interrupt` |
| Transcript | `item/started`, `item/agentMessage/delta`, `item/completed`, `turn/plan/updated` |
| Permission prompt | `item/commandExecution/requestApproval`, `item/fileChange/requestApproval` |
| Allow, Always, Deny | `accept`, `acceptForSession`, `decline` (`cancel` on Stop) |
| Context meter | `thread/tokenUsage/updated` |
| Reopened history | `thread/items/list`, else `thread/read` |
| Model menu | `account/read`, `model/list` |

## Permission modes

The approval policy and the sandbox go with every turn, so a new mode or model needs no restart. Prompts always go to
the person (`approvalsReviewer: user`), whatever Codex's own settings say.

| Mode | Approval policy | Sandbox |
| --- | --- | --- |
| plan | on-request | read-only |
| ask, accept edits, auto | on-request | workspace-write |
| bypass | never | full access |

In workspace-write, edits inside the project do not ask, so "ask" is looser than it is on Claude.

## Limits

- **Always** shows only when Codex offers `acceptForSession`. For a command that has to leave the sandbox Codex 0.180
  offers a permanent rule instead (`acceptWithExecpolicyAmendment`); the harness does not use it, so the prompt has
  only Allow and Deny.
- A session stays with the agent it started on. No carrying a conversation across.
- No skills, memory, MCP list, `/` menu, OpenUI blocks or cost on a ChatGPT session.
- A closed ChatGPT tab is not in the "Resume a session" list; `codex resume` in a terminal has it.
- Codex's requests for extra permissions, MCP forms and questions with options are refused, and the transcript says so.
- ChatGPT's rate limits are not in the top bar (`account/rateLimits/read` has them).

## Changes from the proposal

- The seam is an abstract class, `AgentSession`, not an `IAgentSession` interface: the queue, state and prompt logic is
  the same for both agents and would have been written twice.
- Sent pictures go to Codex as `localImage` inputs beside their paths.

## Scenarios

- Given a new session, when a ChatGPT model is picked and a message sent, then Codex starts a thread in the session's
  folder with that model. Test: `SendStartsAThreadInTheFolder`.
- Given a running turn, when Codex asks to run a command and Allow is pressed, then `accept` goes back and the turn goes
  on. Test: `AllowAcceptsTheCommand`.
- Given a pending prompt, when Codex resolves it itself, then it goes away. Test: `AResolvedPromptIsRemoved`.
- Given a running turn, when a message is typed, then it waits for the turn to end. Test: `AMessageMidTurnWaits`.
- Given Stop before Codex has named the turn, when the name arrives, then the turn is stopped.
  Test: `StopBeforeTheTurnHasANameStillStopsIt`.
- Given no Codex, or no login, when the menu opens, then no ChatGPT model is offered. Tests: `NoCodexNoModels`,
  `NoAccountAsksForLogin`.
- Given a ChatGPT tab, when the harness restarts, then the tab resumes the same thread. Test: `ASavedTabKeepsItsAgent`.
- Given settings from before this change, when they load, then every tab is Claude's. Test: `OldSavedTabsAreClaude`.

## Testing

`Tests/…/Codex/CodexTests.cs` runs real sessions against `fake-codex.sh`, a shell script that answers in the protocol.
It was written from the published documentation and schema. The same flows were run by hand against the real
Codex 0.180.0 on 2026-12-24: a turn, Allow, Deny, an edit prompt, Stop, and resuming
a thread with its history.
