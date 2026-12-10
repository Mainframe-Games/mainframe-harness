# Plan: Charts in OpenUI blocks

**Status:** in progress
**Docs:** [openui](../design/openui.md) (charts are listed there as a non-goal; this plan removes that), [harness](../design/harness.md)
**Started:** 2026-12-11

## Goal

A reply can draw a bar chart, a sparkline, a line or area chart and a pie chart inside an ` ```openui ` block, in the
theme the app is wearing.

## Why it is possible now

The non-goal said "RmlUi has no chart widget". A chart does not need a widget:

- A bar is a div with a width. The usage meter (`#usage .ubar` / `.ufill`) and the `Progress` component already are
  bar charts.
- Anything with a curve is an image. The engine rasterises any `src` ending in `.svg`
  (`VulkanUiRenderer.cs:526` → `Imaging/Svg.Rasterize`), and the transcript already draws images from absolute paths.
  So the renderer writes an SVG to a file and points an `<img>` at it. No new package.

## Not in scope

- Data from anywhere but the block. Values are literals Claude writes, the way `Table` already works. Binding a chart
  to `$state` waits until something needs it.
- Interaction: no hover, no tooltip, no click-through. RmlUi hit-tests the image, not the plot.
- Axes worth the name on the SVG charts: one label at each end of each axis, not a tick scale.
- Charts in the **Select text** copy view. An image has no text; it is skipped there, as pictures are.

## Steps

- [ ] `Core/OpenUi/OuiCharts.cs`: SVG for a line/area chart, a pie/donut and a sparkline, plus the scale maths
      (min, max, nice bounds, point mapping). Pure string in, string out. Verified by: unit tests over one series,
      several series, a flat series, a single point, an empty series, and values that are all zero.
- [ ] `OuiCharts.FileFor(svg, folder)`: writes the SVG under a name that is its own content hash, so an unchanged
      chart reuses RmlUi's cached texture and a changed one gets a fresh name. Verified by: a test that the same SVG
      returns the same path and writes once, and a different SVG a different path.
- [ ] `harness-library.json`: `BarChart`, `Sparkline`, `LineChart`, `PieChart`, each with its signature, description
      and example. The prompt and the renderer both come from this file, so they cannot drift. Verified by:
      `OpenUiPromptTests` sees the new components.
- [ ] `OpenUiRml`: `BarChart` as divs (labels, bars, values); the other three as `<img>` from `OuiCharts`. Colours
      come from the active `Theme`, passed down from `OuiInstance`. Verified by: `OpenUiRmlTests` for well-formed RML
      and escaped labels, as the other components have.
- [ ] `harness.rcss`: `.oui-chart` and the bar rows, themed through the same variables the rest of the UI uses.
      Verified by: `just shot` of a block holding all four, in two themes.
- [ ] `design/openui.md`: charts leave the non-goals and join the library table. Gates.

## Done when

- A block with `BarChart`, `Sparkline`, `LineChart` and `PieChart` draws all four in the transcript, and the
  screenshot shows them.
- Switching the theme redraws them in the new colours.
- An empty or single-point series draws something sane instead of throwing.
- `just build` (0 warnings), `just test`, `just docs-build`, `just workflow-check` pass.

## Open questions

- None. The owner chose: bars and SVG together, all four types, literal values only.
