# Proposal: ChatGPT sessions, through Codex

**Status:** draft
**Milestone:** M16 (other models)

## Problem

Every session runs Claude Code. The owner also pays for ChatGPT with Codex and wants to pick Claude or ChatGPT for each
session, on that subscription and not on API credits.

## Goals

- A new session runs on Claude or ChatGPT, chosen in the composer's model menu before the first message.
- A ChatGPT session looks and works like a Claude one: transcript, tool lines, permission bar, Stop, queued messages,
  worktree, reopened after a restart.
- It uses the ChatGPT login that Codex keeps. The harness never reads or stores it.

## Non-goals

- Changing a session from Claude to ChatGPT after its first message, or carrying a conversation across.
- Providers other than OpenAI. The [opencode design](../superpowers/specs/2026-12-09-other-models-design.md) stays the
  road for those.
- Claude-only parts on a ChatGPT session: the skills, memory and MCP rows of the Session tab, OpenUI blocks.
- Installing Codex.

## Design

**Codex directly, not opencode.** M16 planned opencode's HTTP server. For ChatGPT alone, `codex app-server` fits better:
it is OpenAI's own interface for apps like this one, it owns the ChatGPT login, and it speaks JSON lines over
stdin and stdout, one child process per session, as `ClaudeSession` does with `claude`. No server, port or password.

**The seam.** `IAgentSession` holds what the UI uses on every session: `Items`, `State`, `InTurn`, `Title`, `Model`,
`Usage`, `Queued`, `PendingPermissions`, `Send`, `Interrupt`, `AnswerPermission`, `DrainChanges`, `Dispose` and the few
beside them. `ClaudeSession` implements it unchanged. The UI checks for `ClaudeSession` where a part is Claude-only.

**`CodexSession`** (`Src/MainframeHarness.Core/Codex/`), from the
[app-server documentation](https://developers.openai.com/codex/app-server):

| Harness | Codex |
| --- | --- |
| Start | `initialize`, `initialized`, then `thread/start` with the folder and model |
| Reopen | `thread/resume` with the saved thread id; history from `thread/turns/list` and `thread/items/list` |
| Send | `turn/start` |
| Stop | `turn/interrupt` |
| Transcript | `item/started`, `item/agentMessage/delta`, `item/completed` |
| Permission prompt | `item/commandExecution/requestApproval`, `item/fileChange/requestApproval` |
| Allow, Always, Deny | `accept`, `acceptForSession`, `decline` |
| Turn ends | `turn/completed`: `completed`, `interrupted` or `failed` |
| Context meter | `thread/tokenUsage/updated` |
| Models | `model/list` |

**Permission modes** map onto Codex's approval policy and sandbox:

| Mode | Approval policy | Sandbox |
| --- | --- | --- |
| plan | on-request | read-only |
| manual, default, acceptEdits, auto | on-request | workspace-write |
| bypassPermissions | never | full access |

`dontAsk` maps to never with workspace-write. In workspace-write, edits inside the project do not ask, so `manual` is
looser than it is on Claude.

**UI.** The model menu gains a ChatGPT group under the Claude one. Picking from it before the first message makes the
session a Codex one; after it, only the models of the session's own agent are offered. The tab and the Session tab name
the agent. Saved tabs record it; an entry without one is Claude, so today's settings still load.

## Scenarios

- Given a new session, when a ChatGPT model is picked and a message sent, then `codex app-server` starts in the
  session's folder with that model. Test: `SendStartsAThreadInTheFolder`.
- Given a running ChatGPT turn, when Codex asks to run a command and the owner presses Allow, then `accept` goes back
  with the request's id and the turn goes on. Test: `AllowAcceptsTheCommand`.
- Given a pending prompt, when Codex sends `serverRequest/resolved`, then the prompt goes away.
  Test: `AResolvedPromptIsRemoved`.
- Given a running turn, when a message is typed, then it is queued and sent when the turn completes.
  Test: `AMessageMidTurnWaits`.
- Given Codex is not installed, when the model menu opens, then the ChatGPT group says so and nothing can be picked.
  Test: `NoCodexNoModels`.
- Given Codex has no ChatGPT login, when the model menu opens, then the group offers Log in, which runs `codex login` in
  the Terminal tab. Test: `NoAccountAsksForLogin`.
- Given a ChatGPT tab, when the harness restarts, then the tab resumes the same thread. Test: `ASavedTabKeepsItsAgent`.
- Given settings from before this change, when they load, then every saved tab is a Claude one.
  Test: `OldSavedTabsAreClaude`.

## Testing

- The existing Claude tests pass unchanged on the interface.
- Codex parser tests on lines recorded from a real `codex app-server`.
- `just shot` of the model menu, a ChatGPT transcript and a permission prompt.

## Human checklist

- [ ] Codex installed and logged in with ChatGPT.
- [ ] One real ChatGPT session end to end: an edit, a command allowed, one denied, Stop, restart and resume.

## Task list

- [ ] `IAgentSession`, no change in behaviour.
- [ ] `CodexSession` with its parser and tests.
- [ ] Model menu, saved tabs, names, login.
- [ ] README and `harness.md`.

## Open questions

- None that block the work. ChatGPT's rate limits (`account/rateLimits/read`) could join the top bar later.

## Related

- [Other models, through opencode](../superpowers/specs/2026-12-09-other-models-design.md)
- [Mainframe Harness](harness.md)
