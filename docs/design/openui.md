# OpenUI in session replies

**Status:** built (2026-12-10), from the proposal accepted that day; log: [[logs/2026-12-10-openui|log]]
**Milestone:** none

## Problem

Claude's replies in a session are markdown only. A reply that is really a choice ("deploy, wait or roll back?"), a
status board or a small form comes out as prose and a list, and the owner answers by typing. The harness already turns
some questions into buttons (`AnswerOptions`), but only by guessing from the text.

[OpenUI](https://github.com/thesysdev/openui) (MIT) defines OpenUI Lang 1.0, a compact, line-oriented language that a
model writes to describe UI from a component library the host defines. Its runtimes are React, Vue, Svelte, Angular,
SwiftUI and Compose, and its core is TypeScript. None runs in a .NET app with an RmlUi UI. Its spec
(`spec/language.md`) is normative and ships conformance fixtures (`spec/fixtures/1.0`) meant for clients in other
languages.

## Goals

- Claude can answer with live UI: cards, tables, tags, progress, buttons and small forms, drawn in the transcript.
- A button click or form submit goes back to the session as a message.
- OpenUI Lang 1.0 runs on a C# port in `MainframeHarness.Core`, checked against the spec's fixtures. No JS, no Node,
  no new package.
- The owner can turn it off in Settings. When it is off, sessions run exactly as they do today.

## Non-goals

- `Query` and `Mutation` (the UI fetching or writing data through host tools). They parse, and render as a muted
  "data queries are not supported" note. They need their own permission story, separate from Claude Code's.
- Charts. RmlUi has no chart widget; `Table` and `Progress` cover most numbers.
- Keeping `$state` across an app restart.
- Using OpenUI for the harness's own panels.
- OpenUI Cloud, the Gateway, or any Thesys service.

## Design

### What Claude sees

When **Settings › Sessions › Generative UI** is on (default on, `HarnessSettings.GenerativeUi`), `BuildArgs` adds
`--append-system-prompt <text>`. The text comes from `OpenUiPrompt.Build(OpenUiLibrary.Harness)`:

- the language in brief (statements, references, `root`, `$state`, the `@` built-ins, `@ToAssistant`, `@OpenUrl`);
- each component with its positional arguments, in order, and one example;
- the rules: write OpenUI only inside a fenced ` ```openui ` block, only when UI serves better than prose (a choice, a
  table, a status, a form), and keep everything else markdown.

The prompt goes on every process start, `--resume` included. A toggle change updates every open session's options, so
its process restarts (with `--resume`) at its next message and the change applies from there. The prompt is generated from the library definition, so the
components Claude is told about and the ones the renderer draws cannot drift apart.

### Where a block renders

Assistant text is split into markdown runs and ` ```openui ` runs before `MarkdownToRml.Convert`
(`OpenUiBlocks.Split`). Markdown runs go through `MarkdownToRml` as today; each OpenUI run is parsed, evaluated and
rendered to RML by `OpenUiRml.Render`, inside `<div class="oui">`. With the toggle off, a fenced `openui` block renders
as an ordinary code block.

### The port (`Src/MainframeHarness.Core/OpenUi/`)

- `Lexer`, `Parser`: the EBNF of spec §1.6, the statement-boundary and comment rules, forward references, `root`
  as the entry point. Output: `OuiProgram` (statements by name, plus errors with spec §8 codes).
- `StreamParser`: spec §4. Fed chunks, it yields the program for the prefix received so far; at the end its result
  equals a batch parse.
- `Evaluator`: expressions, the precedence table, ternaries, `$state` reads and writes, and the §3.4 built-ins. The
  §3.1 coercions (ECMA-262 `ToNumber`, loose equality, `Number::toString`) are reproduced exactly, as the spec
  requires of clients in other languages.
- `OuiLibrary`: component name → positional parameters with types and defaults. `OpenUiLibrary.Harness` is the v1 set.
- `OpenUiRml`: an evaluated tree → RML, one method per component, every string escaped through `Markup`.

Core keeps its rule: no engine dependency, all of it unit tested.

### The v1 library (16 components)

| Group | Components |
|---|---|
| Layout | `Stack`, `Row`, `Card`, `Separator` |
| Content | `Header`, `Text` (markdown inside, through `MarkdownToRml`), `Code`, `Callout` (info / warn / error), `Tag`, `Table`, `List`, `Progress` |
| Input | `Button`, `TextInput`, `Select`, `Checkbox` |

Inputs bind to `$state` variables. A `Button` whose action is `@ToAssistant(message)` sends `message` followed by
the block's current `$state` values, one `name: value` line each, so a small form needs no `Form` component.
`@OpenUrl(url)` opens http and https URLs in the default browser and ignores any other scheme.

### Interaction

Clicks route like the rest of the UI: `data-action="oui"` with `data-arg="<item>:<block>:<node>"`; inputs carry the
same key in `data-oui`, read in the window's `change` handler. Each rendered block keeps an `OuiInstance` (the program,
its `$state` and its form fields) on the session, keyed by transcript item and block index. A state change redraws
that block's own element on the next frame (`TickOpenUi`), not the transcript, so the scroll position stays. A text
field redraws on Return only: redrawing it while it is typed in would take its focus. The newest reply is every item
after the last user message. A click's events go through `OuiHost.Deliver`: `continue_conversation` through
`ClaudeSession.Send`, `open_url` back to the window when it is http or https.

### Edge cases

1. **Streaming:** v1 renders a block when its assistant message arrives: the harness receives whole messages (it
   does not pass `--include-partial-messages`). `StreamParser` is built and tested now, so live rendering is a small
   change once the transcript streams text deltas, which is its own piece of work.
2. **Bad program:** a block with a fatal parse error renders as a code block with the error line under it.
3. **Unknown component or wrong arguments:** that node renders as a muted `unknown: Foo` chip; the rest of the block
   renders.
4. **Stale UI:** only blocks in the newest assistant reply are interactive. Older blocks render with every input and
   button disabled.
5. **Restart:** `$state` lives in memory. A reopened session redraws its blocks from their initial values.
6. **Mid-turn click:** a `@ToAssistant` sent while the session is working queues above the composer, like a typed
   message.

## Scenarios

Core (`Tests/MainframeHarness.Core.Tests/OpenUi/`):

- Given each fixture in `spec/fixtures/1.0` except those using `Query` or `Mutation`, when `input.oui` is parsed and
  evaluated, then the result equals `expected.json`. Test: `OpenUiConformanceTests.Fixture`.
- Given a fixture's `chunks.json`, when the chunks are fed to `StreamParser` one by one, then every prefix yields a
  program without a fatal error and the last equals the batch parse. Test: `OpenUiConformanceTests.Streaming`.
- Given a program using `Query(...)`, when it is rendered, then the `Query` node is a "data queries are not supported"
  note and its siblings render. Test: `OpenUiRmlTests.QueryIsUnsupported`.
- Given assistant text with markdown, a ` ```openui ` block and more markdown, when it is split, then there are three
  runs in order and the block's text excludes the fences. Test: `OpenUiBlocksTests.SplitsMixedReply`.
- Given an unterminated ` ```openui ` fence at the end of the text, when it is split, then the block runs to the end
  of the text. Test: `OpenUiBlocksTests.UnterminatedFenceRunsToEnd`.
- Given a block with a fatal parse error, when it is rendered, then the output is a code block holding the source and
  an error line with the spec error code. Test: `OpenUiRmlTests.ParseErrorShowsSource`.
- Given `root = Card([Foo("x"), Text("ok")])`, when it is rendered, then `Foo` is an `unknown: Foo` chip and `ok` is
  drawn. Test: `OpenUiRmlTests.UnknownComponentIsChip`.
- Given each of the 16 components with its prompt example, when it is rendered, then the RML holds that component's markup (asserted per component, no snapshot files).
  Test: `OpenUiRmlTests.Component`.
- Given a text containing `<script>` and `&` in a `Text`, `Header` and `Table` cell, when rendered, then they are
  escaped. Test: `OpenUiRmlTests.EscapesText`.
- Given a block with `$name` bound to a `TextInput` and a `Button` doing `@ToAssistant("Create it")`, when the input
  is set to `foo` and the button clicked, then the message sent is `Create it` then `name: foo`. Test:
  `OuiInstanceTests.ToAssistantSendsState`.
- Given a block in a reply that is not the newest, when it is rendered, then every input and button carries
  `disabled` and no `data-action`. Test: `OpenUiRmlTests.StaleBlockIsDisabled`.
- Given a working session, when a block's `@ToAssistant` fires, then the message is in `Queued` and is sent when the
  turn ends. Test: `SessionTests.OpenUiMessageQueuesMidTurn`.
- Given `@OpenUrl("file:///etc/passwd")`, when it fires, then nothing opens. Test: `OuiInstanceTests.OpenUrlHttpOnly`.
- Given `GenerativeUi` on, when `BuildArgs` runs, then the args hold `--append-system-prompt` with the generated text;
  given it off, then they do not. Test: `SessionTests.BuildArgsGenerativeUi`.
- Given the harness library, when the prompt is built, then every component in the library is named in it, with its
  parameters in order. Test: `OpenUiPromptTests.NamesEveryComponent`.
- Given `GenerativeUi` off, when assistant text holds a ` ```openui ` block, then it renders as a code block. Test:
  `OpenUiBlocksTests.OffRendersCode`.

## Testing

- The gates: `just build`, `just test`, `just docs-build`, `just workflow-check`.
- The fixtures are copied into `Tests/MainframeHarness.Core.Tests/OpenUi/fixtures/1.0/` with OpenUI's MIT licence
  beside them (`LICENSE-OPENUI`) and the commit they came from in a `SOURCE` file.
- A `just shot` of a replayed transcript (a fixture session under `Tests/`) showing all 16 components, a parse error
  and a stale disabled block, looked at in each of the five themes.
- No per-frame cost: blocks render only when their text or state changes, through `SetRml`.

## Changes from the proposal

- **Toggle timing.** A Settings change updates every open session's options, so its process restarts (with
  `--resume`) at the next message; the proposal had it wait for the session's next start.
- **Redraws wait a frame.** RmlUi reports a `<select>`'s value while it builds the element; redrawing the block inside
  that event freed the element under it and crashed the app. `OuiInstance.Input` also reports whether anything
  changed, so a rebuild cannot loop.
- **Names.** The library is `OuiLibrary.Harness` (no `OpenUiLibrary` class); escaping is `MarkdownToRml.Escape`
  (`Markup` lives in the app, which Core cannot reach); the session tests are in `SessionTests`, as the existing
  class is named.
- **Component checks.** `OpenUiRmlTests.Component` asserts each component's key markup instead of keeping snapshot
  files. `Card` takes a title first (the spec puts required arguments before optional ones); an untitled card
  passes `""`.
- **Placeholders.** The evaluator gained a `placeholders` mode (spec §10's host hook): an unknown component or an
  inline `Query` stays in the tree as a placeholder the renderer draws, instead of being dropped.
- **Interaction fixtures.** The spec's level-2 `interactions.json` cases run too (`OuiInstanceTests.Fixture`), 10 of
  12: the two that need a tool to answer are listed in the test.
- **The prompt** adds one rule after a real turn answered a choice in prose: when Claude ends on a choice, each
  option is a Button. A suggested next move ("merge it and clean up") is one Button too, labelled with the prompt
  it sends; the answer bar's guessed buttons stay away from a reply that has its own.
- **`--transcript <file.jsonl>`** opens a stored session file without starting `claude`, for the screenshots and
  `just screenshots`.

## Related

- [Harness design](harness.md): Sessions, permissions, the transcript.
- OpenUI: [repository](https://github.com/thesysdev/openui), [language spec](https://github.com/thesysdev/openui/blob/main/spec/language.md).
