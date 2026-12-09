# Notifications you can answer

**Status:** proposal, not built. **Idea from:** opencode's push notification contract (`specs/v2/push.md`): one
notification per thing that needs the person, replaced or cleared by id, and permission prompts answered straight from
the notification.

When a session needs you and the harness is not the window in front, macOS shows a notification. A permission prompt
can be answered from it with **Allow** or **Deny**; anything else opens the session.

## Intent

The harness runs all day behind other windows, with sessions in several projects. Since inline permission prompts
(PR #8), a session that hits a prompt stops and waits, and today the only sign is an amber dot in a window nobody is
looking at. A turn that finishes is just as quiet. opencode solved this for phones with a small, well-specified message
format; the same rules work for local macOS notifications, with no server or relay.

## Goals

- A session that starts waiting on you (permission prompt, error) notifies once, when the harness is not frontmost.
- A finished turn notifies, when the harness is not frontmost (setting, on by default).
- A permission prompt is answered from the notification without opening the app.
- A notification never outlives the thing it is about: answering in the app, a cancel, or the turn ending removes it.

## Non-goals

- Phone notifications. That needs a relay and a client (what opencode's contract is for); revisit if the harness ever
  has a phone side.
- Notifications for Git, `just` recipes or CI. Possible later through the same code, not in this proposal.
- Sounds or badges beyond the system defaults.

## Rules taken from opencode

- **One id per thing.** The notification id is the permission request id, or the session id for "turn finished". A new
  one with the same id replaces the old; answering removes it (opencode's `clear`).
- **Attention is separate from news.** Prompts and errors need the person; a finished turn is news. A setting can limit
  notifications to attention only.
- **Offer only the replies the request allows.** Allow and Deny always; Always only where the CLI sent a permission
  suggestion (`PermissionRequestEvent.CanAlwaysAllow`), as the in-app bar does.
- **The app is the truth.** On activation the harness redraws from session state and removes notifications for
  anything no longer pending; a reply to a request that is already settled does nothing.
- **No contents on the lock screen.** The body is the one-line tool summary (`ToolSummaries.Describe`: tool and path or
  command), never file contents or a diff.

## Design

### Posting

`HarnessUi` already drains every session each frame. On a transition it posts:

| Transition | Title | Body | Actions |
| --- | --- | --- | --- |
| A `PermissionRequestEvent` arrives | session title | "Allow Write  src/x.cs?" | Allow, Deny (and Always when offered) |
| A turn ends `NeedsYou` or `Error` | session title | the result's reason, first line | none (tap opens) |
| A turn ends `Idle` | session title | "Done in 2m 14s" | none |

Only when the harness is not the active app (`NSApplication.isActive` is false). The subtitle is the project name.

### macOS side

`Platform/MacNative.cs` already talks to AppKit through the Objective-C runtime for the menu bar; notifications use
`UNUserNotificationCenter` the same way:

- Ask for authorization (alert and sound) the first time a notification would be posted, not at start-up.
- Register one category, `permission`, with actions `allow`, `always` and `deny`. `allow` and `always` carry
  `UNNotificationActionOptionAuthenticationRequired`, so approving from a locked screen asks for Touch ID or the
  password first. `deny` is `UNNotificationActionOptionDestructive`.
- `userInfo` holds the project path, session id and request id.
- The delegate's response callback queues a command (`perm-allow:<request id>` and so on) exactly as menu clicks queue
  theirs; `HarnessUi.DrainCommands` runs it through the same actions as the in-app bar. A tap with no action queues
  `open-session:<session id>` and activates the app.
- `UNUserNotificationCenter` needs a bundle with an identifier. The dev `.app` bundle from the engine package
  (`Info.plist.in`, `@BUNDLE_ID@`) has one; `dotnet run` without the bundle skips notifications with one log line.

### Settings

"Notifications" in Settings: Off, Needs you only, All (default). "Answer prompts from notifications": on by default;
off removes the actions, so every prompt opens the app.

## UI

![A permission notification with its actions](../../images/notification.svg)

## Edge cases

- **Several prompts at once:** each has its own notification; answering one does not touch the others.
- **The harness quits with notifications showing:** on next start it removes every delivered notification it posted
  (all ids are its own), since those sessions' processes are gone.
- **Focus mode / notifications off in System Settings:** nothing to do; the in-app bar still works.
- **A turn interrupted from the app:** its pending prompts are denied (`Interrupt`), which clears their notifications.

## Testing

- The decision of what to post is plain C#: a `Notifications.For(previous state, event)` function returning
  zero or one notification (id, title, body, actions), unit tested against the transitions above.
- The AppKit side is checked by hand: post each kind, answer each action, lock the screen and check Allow asks for
  authentication.

## Open questions

- Does `UNUserNotificationCenter` accept a delegate from a process started through the dev bundle's apphost symlink?
  Check first; if not, the fallback is `NSUserNotification` (deprecated, no authentication option) or no actions.

## Size

About a day and a half: the AppKit interop is most of it.
