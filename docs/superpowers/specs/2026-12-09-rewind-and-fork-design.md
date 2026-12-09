# Rewind and fork a session

**Status:** proposal, not built. **Idea from:** opencode's session revert (`packages/core/src/session/revert.ts`, file
snapshots in `snapshot.ts`) and its Claude fork (`plugin/provider/claude-agent/claude/fork.ts`, which calls the Agent
SDK's `forkSession(id, { upToMessageId })`).

From any message you sent, **Rewind to here** takes the conversation, and optionally the files Claude changed, back to
just before it. **Fork from here** opens a new tab that continues from that point and leaves the original untouched.

## Intent

When a turn goes wrong today, the only ways back are to tell Claude to undo it or to reset files with Git by hand, and
the conversation keeps the wrong turn either way. Claude Code in a terminal has `/rewind` (Esc Esc) for this; the
harness drives the same CLI in `-p` mode and has no equivalent. opencode builds rewind into every session.

The design's non-goals say the harness never rebuilds what Claude Code does itself, so the first choice is the CLI's
own checkpoints, not a copy of opencode's snapshot store.

## Goals

- Rewind the conversation to before any message you sent, with or without the file changes since.
- Fork a session at any message you sent into a new tab, keeping the original as it was.
- Before anything is undone, show exactly which files will change, and refuse to silently overwrite your own edits.

## Non-goals

- Undoing what Bash did outside the edit tools (a `git commit`, a deleted folder, a migration). See "What the CLI
  restores".
- Rewinding to the middle of a turn (between two tool calls). Points are the messages you sent.
- A history browser of every checkpoint.

## What the CLI offers (2.1.267, to confirm)

Seen in the CLI binary's strings; only `--fork-session` is in `--help`, so treat the rest as unstable until checked
on the version in use:

| Need | CLI |
| --- | --- |
| Branch a session | `--resume <id> --fork-session` (documented): resumes into a new session id |
| Cut the conversation at a message | `--resume <id> --resume-session-at <message uuid>` |
| Restore files to a message | `--resume <id> --rewind-files <user message uuid>`, a standalone run with no prompt; in stream mode a `control_request` with subtype `rewind_files` |
| Record checkpoints in `-p` mode | `CLAUDE_CODE_ENABLE_SDK_FILE_CHECKPOINTING` in the environment |

The Agent SDK wraps the same things (`forkSession`, `resumeSessionAt`, `rewindFiles`, the `enableFileCheckpointing`
option), which is what opencode calls.

### What the CLI restores

Claude Code's checkpoints cover files changed by its edit tools (Write, Edit, NotebookEdit). Changes Bash made are
not tracked. The confirm dialog says so whenever the turns being rewound ran Bash.

opencode covers Bash too, by snapshotting the whole worktree before each step into a separate Git directory of its own
(under its data folder, one per worktree, untracked files over 2 MB skipped) and restoring changed paths from it. That
is the fallback if the CLI's checkpoints prove too narrow; it is not v1, because it duplicates what the CLI does and
adds a store to keep.

## Design

### Message ids

Stream-json `user` and `assistant` lines carry a `uuid`. `StreamJsonParser` keeps it on `UserEvent` and
`AssistantEvent`, and `TranscriptItem` keeps it, so every user message in the transcript knows its id. Items loaded from
a stored session (`ClaudeSessionStore.LoadTranscript`) read the same field from the `.jsonl`.

### Rewind

1. The person picks **Rewind to here** on one of their messages and a scope: conversation and files, conversation only,
   or files only.
2. The dialog lists the files that will change. Source: the edit tool calls (`Write`, `Edit`, `NotebookEdit`) in the
   transcript after that message, with their paths. Files that also have uncommitted changes the person made since
   (`git status` shows them changed, but no tool call touched them after the last checkpoint) are flagged.
3. On confirm the session stops its process, then:
   - files: runs `claude --resume <id> --rewind-files <message uuid>` once, in the session's folder;
   - conversation: restarts with `--resume <id> --resume-session-at <uuid of the message before it>`, and drops the
     transcript items from that message on;
   - the rewound message's text goes back into the composer, so it can be edited and sent again.

### Fork

**Fork from here** opens a new tab whose session starts with `--resume <id> --fork-session --resume-session-at <uuid
of the message before it>`, shows the original's transcript up to that point, and puts the message's text in the
composer. Files are not touched: both tabs share the folder. For a fork that should not share files, the existing
worktree flow comes first (new worktree, then fork into it).

## UI

![Rewind and fork on a sent message, and the rewind dialog](../../images/rewind-fork.svg)

- Hovering one of your messages shows two icon buttons with tooltips at its top right: rewind and fork.
- The dialog uses the existing dialog backdrop: scope chips, the file list with "+12 −3" counts, a warning row when
  Bash ran or a file has your own changes, then Cancel and Rewind (Rewind in the danger style).
- While a turn is running, both buttons are disabled with the tooltip "Stop the turn first".

## Edge cases

- **The CLI has no checkpoint for that message** (session started before checkpointing was on, or by another client):
  the files scope is disabled with that reason; conversation-only still works.
- **Rewind across a compaction:** `--resume-session-at` may refuse a point before a compact boundary. Show the CLI's
  error and leave the session as it was.
- **Subagent edits:** subagents' file changes are part of the parent's checkpoints in the CLI; confirm.
- **Queued messages** are dropped by rewind, after a line in the dialog says so.

## Testing

- Parser tests: `uuid` kept on user and assistant events, live and stored.
- Session tests: rewind builds the right arguments and truncates `Items`; fork keeps the original's items.
- A script like the permission check (`--permission-prompt-tool stdio` probe) against the real CLI on Haiku: write a
  file, rewind files, check it is gone; fork, check the new session id and the original still resumes.

## Open questions

- Does the CLI need `CLAUDE_CODE_ENABLE_SDK_FILE_CHECKPOINTING` set when the session started, or can it be turned on
  for an existing session? This decides whether the harness sets it on every start (proposal: yes).
- Can `rewind_files` report what it would change without changing it? If so, use it for the dialog's file list
  instead of reading the transcript.

## Size

About two days: ids through the parser and store, the two commands, the dialog, tests and the CLI check.
