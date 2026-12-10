# Milestones

What is shipped, and what gets built next, in order. Each row links to the page that holds its scope. Only a state sync edits this page.

| | Meaning |
|---|---|
| ✅ | Shipped and in the owner's hands |
| 🟡 | Partially built, or built but not reachable |
| ⬜ | No code |

## Shipped

| ID | Milestone | Status | Page |
|---|---|---|---|
| M1 | MVP: projects, sessions, Git, docs, workflow, `just`, terminal, dictation | ✅ | [harness](design/harness.md) |
| M2 | Composer: attachments, a message queued mid-turn, answer buttons, pasted pictures | ✅ | [harness](design/harness.md#main-window) |
| M3 | Session tab: what the session runs with, and what it is doing right now | ✅ | [session tab](superpowers/specs/2026-12-09-session-tab-design.md) |
| M4 | Permissions answered in the app: inline prompts, Always, a denial that sticks, `AskUserQuestion` | ✅ | [harness](design/harness.md#parts) |
| M5 | Claude usage: the 5-hour and weekly limits in the top bar | ✅ | [harness](design/harness.md#parts) |
| M6 | Look: JetBrains Mono for code, five dark themes in Settings | ✅ | [themes](logs/2026-12-10-ui-themes.md) |
| M7 | A worktree of its own per session, removed when the tab closes and nothing is lost | ✅ | [session worktrees](logs/2026-12-10-session-worktrees.md) |
| M8 | Transcript text highlighted and copied with the mouse, letter by letter | ✅ | [transcript selection](plans/2026-12-10-transcript-selection.md) |
| M9 | Generative UI: OpenUI blocks in a reply, drawn as live UI | ✅ | [openui](design/openui.md) |
| M10 | Idle cost: render on demand, 20.9% CPU to 1.4% | ✅ | [render on demand](logs/2026-12-10-render-on-demand.md) |
| M11 | An expired login offers a Log in button instead of a raw error | ✅ | [log in button](logs/2026-12-11-login-button.md) |

## Next

| ID | Milestone | Status | Page |
|---|---|---|---|
| M12 | Idle sessions sleep: the `claude` process stops after idle minutes, `--resume` brings it back | ⬜ | [idle sessions](superpowers/specs/2026-12-09-idle-sessions-design.md) |
| M13 | Notifications you can answer: a macOS banner per prompt and finished turn, Allow or Deny from it | ⬜ | [notifications](superpowers/specs/2026-12-09-notifications-design.md) |
| M14 | Rewind and fork: back to before a sent message, conversation and files, or branch a new tab there | ⬜ | [rewind and fork](superpowers/specs/2026-12-09-rewind-and-fork-design.md) |
| M15 | Text at scale in RmlUi: virtualised transcripts and diffs, so a long session stays smooth | ⬜ | [harness](design/harness.md#engine-needs) |
| M16 | Other models, through opencode: an `IAgentSession` seam and an HTTP backend, no provider code here | ⬜ | [other models](superpowers/specs/2026-12-09-other-models-design.md) |
| M17 | Repo tools: engine version drift across repos with a one-click bump, and a release button for `publish.yml` | ⬜ | [harness](design/harness.md#phases) |
| M18 | Released, not just run from source: signing, notarization, self-update, then Windows and Linux | ⬜ | [harness](design/harness.md#open-questions) |
