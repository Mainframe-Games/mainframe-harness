---
summary: >-
  New Claude sessions can work in a git worktree of their own (.claude/worktrees/<name>, branch claude/<name>), ticked
  by itself when the repo already has a session open, removed on close when it holds nothing.
---

# 2026-12-10: Session worktrees

Branch `sessions/worktrees`. Plan: [session worktrees](../plans/2026-12-10-session-worktrees.md).

## What changed

- `Core/Git/SessionWorktrees`: names (word pairs), `CreateAsync` (exclude line, `worktree add -b claude/<name>` from
  HEAD), `RemoveIfEmptyAsync` (no changes, no commit only on that branch, then `worktree remove` and `branch -D`).
  `GitClient` gains `CommonDirAsync` and `CommitsOnlyOnAsync`.
- Composer: a Worktree box for empty sessions in Git projects, ticked when another session is open in the main
  checkout. The first send creates the worktree, then sends; a git failure puts the message back and starts nothing.
  The info line names the branch afterwards.
- Closing a tab in a session worktree removes it when it holds nothing, else the status bar says what it holds. A tab
  closed while its worktree is made removes the new worktree.
- `--project` opens a folder outside the roots even when other projects exist (for check runs on a test repo).

## Decisions

- Owner: auto rule = another harness session open in the repo; location and branch as Claude Desktop; remove on close
  only when nothing is lost; the box sits in the composer until the first send.
- "Nothing to lose" counts remote-tracking branches: a pushed branch is safe to delete locally.

## Dead ends

- None.

## Verified

- Unit tests on temp repos: create, exclude once, outside a repo, remove clean, keep changes, keep then remove once
  merged.
- `just shot` with two empty tabs: the second has the box ticked, the first not.
- A real session in a scratch repo: the box ticked, the first message made `.claude/worktrees/fond-darwin` on
  `claude/fond-darwin`, Claude worked there, the main checkout stayed clean.
- Closing a tab while its worktree was made: "Removed worktree kind-gauss: nothing in it to keep."
- An empty repository (no HEAD): "Could not create a worktree: fatal: invalid reference: HEAD", the message back in the
  composer, no session started.

## Not verified

- Closing a finished worktree session in the app (clean and dirty): covered by the Core tests, not tried by hand.

## State changes

- None.

## Next

- None.
