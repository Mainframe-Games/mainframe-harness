---
summary: >-
  Geist (OFL, v1.10.0) is the harness's text font, bundled in Assets/Harness/fonts; Settings › UI font switches to the
  engine's Lato live through the generated theme sheet. Bigger text, and the transcript keeps spaces next to code and
  bold and no longer splits words at line ends. The engine keeps Lato as its default.
---

# 2026-12-11: Geist and readable text in the harness

Branch `feature/geist-ui-font`. Small change, no plan.

## What changed

- `Assets/Harness/fonts/`: `Geist-Regular.ttf`, `Geist-Bold.ttf`, `Geist-Italic.ttf` (the upstream v1.10.0 release's
  static TTFs, LFS) and `OFL-Geist.txt`. `HarnessUi.LoadCodeFont` loads them as the family `Geist` with JetBrains Mono.
- `harness.rcss` is written in Geist. `UiFonts` (Geist, Lato) and `HarnessSettings.UiFont`; `ThemeCss.Generate` swaps
  `font-family: Geist;` for the chosen family in the generated `theme.rcss`, so the choice repaints at once like a
  theme and is the first paint at start-up. Settings has a UI FONT section.
- Sizes: body 14dp (was 13), the conversation 15dp, code in it 13dp.
- `SelectableRml`: a text run's leading whitespace goes inside its first word's span, and spaces alone between two
  tags become a `&#160;` span: RmlUi dropped both, so "**plus** SVG" read "plusSVG" and "`x` and" read "xand".
- `word-break: break-word` only on code in the transcript: on the per-word spans of prose it split "the" into "t" "he"
  at line ends.
- README: the setting.

## Decisions

- The owner picked Geist from screenshots of nine fonts, for the harness only: the engine's default stays Lato
  (engine PR #255, which made Geist the engine default, was closed unmerged).
- The font rides on the theme sheet rather than a second generated sheet: one reload path, one file.

## Dead ends

- Making Geist the engine's default (engine PR #255): not what the owner wanted.

## Verified

- `just build` (0 warnings), `just test` (390 passed, with `TheStylesheetIsWrittenInGeistAndLatoSwapsOnlyTheTextFont`
  and `UiFont` in `RoundTrips` and the defaults test), `just workflow-check`.
- Screenshots: Settings in Geist and with `--action ui-font:lato` in Lato; the Docs tab in Geist; a saved session
  (`--transcript`) before and after: spaces kept, whole-word wrapping, arrows drawn.
- `SelectableRmlTests.SpacesNextToInlineElementsAreKept`; 391 tests pass.

## Not verified

- The choice surviving a real restart: screenshot runs never save settings, so only the unit round trip covers it.

## State changes

- None.

## Next

- After the next engine release (engine `UiServerOptions.TextGamma`, branch `feature/ui-text-gamma`): bump
  `MainframeEngineVersion` and set `TextGamma = 1.5f` in `HarnessApp`'s `UiServerOptions` (the owner's choice).
