---
summary: >-
  The OpenUI prompt asks Claude to offer a suggested next move ("merge it and clean up") as one Button in the reply.
  A click sends its label. The answer bar's guessed buttons stay away from a reply that has its own.
---

# 2026-12-11: A suggested next move is a button in the reply

Branch `sessions/next-move-button`. No plan: a small change.

## What changed

- `OpenUiPrompt` gained one rule: when Claude ends by suggesting a next move that is the user's call, it offers it as
  one primary `Button` whose label is the prompt it sends (`@ToAssistant`).
- The answer bar (`RenderAnswers`) shows no guessed Yes/No under a reply that carries its own `@ToAssistant` button.

## Decisions

- The button comes from Claude, through the OpenUI blocks the transcript already draws, not from reading the prose:
  guessing an instruction out of a sentence would send a wrong prompt on one click.

## Dead ends

- None.

## Verified

- A hand-written transcript (`--transcript`) with the block: the screenshot shows the blue button under the reply.
- Unit test `OpenUiPromptTests.ASuggestedNextMoveIsAButtonThatSendsItsPrompt`: the rule's example is in the prompt and
  renders without errors.
- Gates: `just build` (0 warnings), `just test`, `just format-check`, `just docs-build`, `just workflow-check`.

## Not verified

- A real Claude turn: whether Claude offers the button when it suggests a next move, and the click sending it.
- The owner asked for the button without the start questions; the assumption is a button in the transcript that sends
  on one click.

## State changes

- None.

## Next

- With Generative UI off there is no such button: only the answer bar's guesses remain.
