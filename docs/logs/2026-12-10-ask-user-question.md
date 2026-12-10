---
summary: >-
  AskUserQuestion is drawn as the question with a button per option in place of the Allow bar; a click sends the
  answer back as the tool's `answers` input, with no "allow Claude to ask?" step first.
---

# 2026-12-10: AskUserQuestion answered from the bar

Branch `sessions/ask-user-question`. No plan: a small fix.

## What changed

- `UserQuestions.From` reads an AskUserQuestion permission request's questions (text, header, options with
  descriptions, multiSelect); any other shape falls back to the Allow bar.
- `ClaudeSession.AnswerQuestions` answers the request with `allow` and `updatedInput` = the input plus `answers`
  (question text to label; several labels joined with ", ").
- The permission bar draws the questions: a button per option, **Skip** (deny). One click answers a lone single-choice
  question; several questions or a pick-any one wait for **Send**.

## Decisions

- Before, the bar asked "Allow AskUserQuestion?" and allowing it sent the input back unanswered, so Claude saw no
  answer and asked again in prose. The owner wants the question itself, with no permission step.
- The `answers` field is the one the CLI's AskUserQuestion schema names as "collected by the permission component".
- No free-text "Other": Skip denies, and Claude then asks in prose, which the composer answers.

## Dead ends

- An OpenUI-only answer (turning AskUserQuestion off and asking for blocks instead): the owner wants the CLI's
  question prompt, without the permission step before it.
- Grepping the CLI binary for the answer format: its JS is not stored as plain text.

## Verified

- Unit tests: the questions are read from the request (and other shapes fall back); the response carries the
  questions unchanged plus `answers`.
- A fake `claude` sending an AskUserQuestion request: the screenshot shows the header, the question and three option
  buttons with Skip, and the tab is "needs you".
- Gates: `just build` (0 warnings), `just test`, `just format-check`, `just docs-build`, `just workflow-check`.

## Not verified

- A click on an option in the running app: `--action` runs at start-up, before the request arrives, so the click path
  (`ask-pick` to `AnswerQuestions`) is covered by unit tests only.
- A real CLI turn reading the answer back.

## State changes

- None.

## Next

- None.
