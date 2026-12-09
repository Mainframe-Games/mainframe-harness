# Plan: Session worktrees

**Status:** done, see [log](../logs/2026-12-10-session-worktrees.md)
**Docs:** [harness design](../design/harness.md) (Claude sessions per project and per worktree)
**Started:** 2026-12-10

## Goal

A new Claude session can run in a git worktree of its own, the way Claude Desktop does it, and the harness ticks that
choice by itself when the repo already has a session open.

- An empty session in a git project shows a **Worktree** checkbox in the composer. It starts ticked when another harness
  session is already open in the project's main folder.
- The first send with it ticked runs `git worktree add <repo>/.claude/worktrees/<name> -b claude/<name>` from the
  repo's HEAD (`<name>` a random word pair), adds `.claude/worktrees/` to `.git/info/exclude`, and starts `claude`
  there. After that the checkbox is a label with the branch.
- Closing the tab removes the worktree and deletes its branch when neither holds anything: no uncommitted or
  untracked changes and no commits that no other branch has. Otherwise both stay and a notice says why.

## Not in scope

- Counting `claude` processes started outside the harness (terminal, Claude Desktop).
- A Settings switch for the automatic choice.
- Cutting the branch from `origin/main` instead of HEAD.
- Resumed and restored sessions: they keep running where they ran.

## Steps

- [x] Core `SessionWorktrees`: the name, path and branch for a new worktree, the `.git/info/exclude` line, and
  whether a worktree can be removed without losing work. Verified by: unit tests on a temporary repo.
- [x] Composer checkbox for empty sessions in git projects, default from the open sessions. Verified by: `just shot`
  with two sessions.
- [x] First send creates the worktree, then starts `claude` in it; a failed `worktree add` shows git's error and starts
  nothing. Verified by: a real session in the app.
- [ ] Closing the tab removes a worktree that holds nothing, keeps one that does, with a notice. Verified by: closing
  a clean and a dirty session in the app.
- [x] README and design doc mention it. Verified by: `just docs-build`.

## Done when

- A second session in a repo shows the box ticked; the first session's is not.
- Sending with the box ticked creates `.claude/worktrees/<name>` on `claude/<name>`, and the session works there.
- Closing a session whose worktree holds nothing removes the worktree and its branch; one with changes or unmerged
  commits is kept and a notice says which.
- A failed `worktree add` shows git's error and no `claude` process starts.
- `just build`, `just test`, `just docs-build` and `just workflow-check` pass.

## Open questions

- None.
