---
summary: >-
  A permission prompt denied in the bar no longer comes back as "Allow and continue" when the turn ends; the follow-up
  #8 missed when it was squash-merged.
---

# 2026-12-10: A denied prompt does not ask again

Branch `sessions/inline-deny-fix`. No plan: a small fix to #8 (inline permission prompts).

## What changed

- `ClaudeSession` remembers the tool calls denied through the permission bar and leaves them out of the result's
  `permission_denials`, so the turn ends `Idle` instead of `NeedsYou` with **Allow and continue** for a call the
  person just refused.

## Decisions

- None.

## Dead ends

- None.

## Verified

- Against the real CLI (`claude` 2.1.267, Haiku) with a script sending the harness's JSON: a call denied through the
  prompt is also listed in the result's `permission_denials`, which is what this fixes; Always (the `acceptEdits`
  suggestion) stops the next Write asking; deny with interrupt ends the turn at once.
- `PermissionPromptTests.ADenyAnsweredHereDoesNotAskAgainAtTheEnd`.
- Gates: `just build` (0 warnings), `just test` (207 passed), `just docs-build`, `just workflow-check`.
- The owner ran the branch with `just dev`: the bar shows for a Write outside the project, and Allow wrote the file.

## Not verified

- Deny, Always and Stop clicked in the app.

## State changes

- None.

## Next

- None.
