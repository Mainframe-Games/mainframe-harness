---
summary: >-
  A turn that fails because the CLI's login ran out shows a Log in button under the error. It opens the Terminal tab
  and runs `claude auth login`. Other errors get no button.
---

# 2026-12-11: Log in button under an expired-login error

Branch `sessions/login-button`. No plan: a small change.

## What changed

- `AuthError` (Core) tells an authentication error from every other one by the CLI's wording, and says whether it is
  still current: no turn has ended after it.
- The transcript draws a Log in button under a current authentication error. The `claude-login` action opens the
  Terminal tab and types `claude auth login` into the project's shell.

## Decisions

- The button runs the command in the Terminal tab, not in a hidden process: the login opens a browser and may print a
  URL or ask for a code, which the owner has to see.
- The button goes away when a later turn ends, not when the login succeeds: the harness does not ask the CLI for its
  login state.

## Dead ends

- None.

## Verified

- A fake `claude` first on `PATH` answered with the owner's error (`Failed to authenticate: OAuth session expired and
  could not be refreshed`); the screenshot shows the button under it.
- Unit tests: the wording, the button's lifetime, no button for other errors.
- Gates: `just build` (0 warnings), `just test`, `just format-check`, `just docs-build`, `just workflow-check`.

## Not verified

- The click: the Terminal tab opening and `claude auth login` running to a finished login.
- The owner asked for the button without the start questions; the assumptions are the two decisions above.

## State changes

- None.

## Next

- The match is on the CLI's wording (stream-json carries no error code): a new wording needs a new phrase in
  `AuthError`.
