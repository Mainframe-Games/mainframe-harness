# Plan: Highlight and copy text in the transcript

**Status:** in progress
**Docs:** [harness](../design/harness.md); the **Select text** mode shipped in #9
**Started:** 2026-12-10

## Goal

Dragging across a reply in the messages view highlights it where it is drawn, and Cmd+C puts it on the clipboard.
No mode to enter first.

## Not in scope

- Character-level selection. RmlUi has no document-wide text selection and the `mfrmlui` shim exposes no glyph
  hit-test, so the selection snaps to whole words. Going finer is an engine PR (`ElementText` selection), not this.
- Selecting across the tool rows, plan rows and buttons: message text only, so a drag never fights a click.
- The Docs view, the Git view and the side panels.
- Keeping a selection alive while a turn streams: new output rebuilds the transcript and drops it.

## Steps

- [ ] `Core/Claude/SelectableRml.cs`: wrap each word of an RML fragment in `<span class="w" data-w="N">`, leaving
      tags, entities and spacing alone, and return the plain words for the clipboard. Verified by: unit tests over
      tags, entities, code blocks and empty input.
- [ ] `HarnessUi.Sessions`: run message bodies through it, and keep the word list for the rendered transcript.
      Verified by: `just shot` of a session, the text reads the same as before.
- [ ] `HarnessUi.Selection` (new partial): mouse down, move and up over `.w` spans set a word range and mark it
      `sel`; a click outside clears it. Verified by: `just shot` after `--action select-words:3-9` shows the
      highlight.
- [ ] Copy: `edit-copy` (Cmd+C, Edit > Copy) puts the selected words on `UiServer.ClipboardText` when the transcript
      holds a selection, else behaves as now. Verified by: a headless check that the clipboard holds the words.
- [ ] Gates and a look at the picture.

## Done when

- A drag across a reply in the messages view shows the words highlighted, with no mode entered first.
- Cmd+C with that highlight puts exactly those words on the clipboard.
- Clicking a tool row, a button or a session tab still does what it did.
- `just build` (0 warnings), `just test`, `just docs-build`, `just workflow-check` pass.

## Open questions

- Owner: word-granularity now, or hold out for character-level selection in the engine first? Building word
  granularity; it is replaceable by the engine version later.
