# Mainframe Harness — local commands. `just` lists them.

solution := "MainframeHarness.slnx"
app := "Src/MainframeHarness"
images := justfile_directory() / "docs/images"

# List recipes
default:
    @just --list

# Build the solution (0 warnings: warnings are errors)
build config="Debug":
    dotnet build {{solution}} -c {{config}}

# Unit tests for the core library (git, Claude stream parser, docs, projects; no GPU)
test:
    dotnet test {{solution}}

# Run the harness (extra flags after the recipe: --project <path>, --view git, --tab docs|flow, --size 1600x1000)
run *args:
    dotnet run --project {{app}} -c Release -- {{args}}

# Run from source in Debug: .rml/.rcss edits under Assets/ hot-reload
dev *args:
    dotnet run --project {{app}} -- {{args}}

# One screenshot (no person needed): just shot out.png --view git
shot out *args:
    dotnet run --project {{app}} -- --screenshot {{out}} --frames 180 {{args}}

# Projects the README shots list: public repositories only
public := "mainframe-engine,mainframe-editor,mainframe-engine-showcase,mainframe-harness,workflow"

# The README screenshots in docs/images (needs a display; project defaults to the engine checkout next to this one)
screenshots project=(justfile_directory() / "../mainframe-engine"):
    dotnet build {{solution}}
    dotnet run --project {{app}} --no-build -- --show-projects {{public}} --project {{project}} --frames 180 --screenshot {{images}}/git-view.png --view git
    dotnet run --project {{app}} --no-build -- --show-projects {{public}} --project {{project}} --frames 180 --screenshot {{images}}/docs-workflow.png --tab flow --doc docs/design/game-ui.md
    dotnet run --project {{app}} --no-build -- --show-projects {{public}} --project {{project}} --frames 180 --screenshot {{images}}/docs-tab.png --tab docs --doc docs/design/navigation.md

# The README's session shot: a real Claude Code turn (haiku, read-only prompt) in this repository
screenshot-session:
    dotnet build {{solution}}
    dotnet run --project {{app}} --no-build -- --show-projects {{public}} --project {{justfile_directory()}} --model haiku --frames 2700 --screenshot {{images}}/session.png --send "Use TodoWrite to plan three steps, then: read the justfile, read README.md, and tell me in a short paragraph what this app is for and which recipe runs it."

# Format check, as a reviewer would run it
format-check:
    dotnet format {{solution}} --verify-no-changes
