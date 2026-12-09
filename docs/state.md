# Current state

What is true and changes slowly, one fact per line. No dates, PR numbers or per-feature status: that lives in [[milestones]]. Only a state sync edits this file.

- A .NET desktop app on the `MainframeEngine` NuGet package; the UI is RmlUi documents on the engine's `UiServer`.
- `MainframeHarness.Core` holds everything that is not UI and has no engine dependency; `MainframeHarness` is the app.
- Claude Code sessions run the `claude` CLI over stream-json; Git goes through `git` and `gh`.
- Build and test with `just build` and `just test`; run with `just dev` (Debug, hot reload) or `just run`.
- Screenshots come from the app itself (`just shot`, `just screenshots`); binaries are in Git LFS.
