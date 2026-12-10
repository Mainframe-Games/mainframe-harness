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
    dotnet run --project {{app}} --no-build -- --show-projects {{public}} --project {{justfile_directory()}} --frames 240 --size 1440x1316 --screenshot {{images}}/openui.png --transcript Tests/MainframeHarness.Core.Tests/OpenUi/openui-transcript.jsonl

# The README's session shot: a real Claude Code turn (haiku, read-only prompt) in this repository
screenshot-session:
    dotnet build {{solution}}
    dotnet run --project {{app}} --no-build -- --show-projects {{public}} --project {{justfile_directory()}} --model haiku --frames 2700 --screenshot {{images}}/session.png --send "Use TodoWrite to plan three steps, then: read the justfile, read README.md, and tell me in a short paragraph what this app is for and which recipe runs it."

# 72 frames per mode at a fixed 1/30 s, the UI at 3x, cropped to the working line.
# The working robot's GIFs in docs/images: one per mode (robot/<mode>.gif) and all six (robot.gif). Needs a display, ffmpeg.
robot-gifs:
    #!/usr/bin/env bash
    set -euo pipefail
    dotnet build {{solution}}
    frames="$(mktemp -d)"; mkdir -p "{{images}}/robot"
    crop="crop=460:130:920:735"
    pal="split[x][y];[x]palettegen=max_colors=64:stats_mode=full[p];[y][p]paletteuse=dither=none"
    inputs=()
    for m in think read type search run wait; do
        mkdir -p "$frames/$m"
        dotnet run --project {{app}} --no-build -- --project {{justfile_directory()}} --frames 60 --sequence 72 --ui-scale 3 --size 3200x1400 --screenshot "$frames/$m/f.png" --action "robot:$m" >/dev/null
        ffmpeg -v error -y -framerate 30 -i "$frames/$m/f-%03d.png" -vf "$crop,$pal" -loop 0 "{{images}}/robot/$m.gif"
        inputs+=(-framerate 30 -i "$frames/$m/f-%03d.png")
    done
    ffmpeg -v error -y "${inputs[@]}" -filter_complex "[0]$crop[a];[1]$crop[b];[2]$crop[c];[3]$crop[d];[4]$crop[e];[5]$crop[f];[a][b][c][d][e][f]xstack=inputs=6:layout=0_0|w0_0|w0+w1_0|0_h0|w0_h0|w0+w1_h0,scale=iw*2/3:-1:flags=lanczos,$pal" -loop 0 "{{images}}/robot.gif"
    rm -r "$frames"

# Format check, as a reviewer would run it
format-check:
    dotnet format {{solution}} --verify-no-changes

# Serve the docs site (docs-site/, renders docs/) with live reload and open it
docs: _docs-deps
    npm --prefix docs-site run dev -- --open

# Build the docs site into docs-site/dist; fails on a broken link or a page that does not render
docs-build: _docs-deps
    npm --prefix docs-site run build

# Install the docs-site packages when node_modules is missing or older than package-lock.json
_docs-deps:
    #!/usr/bin/env bash
    set -euo pipefail
    if [ ! -f docs-site/package-lock.json ]; then
        npm --prefix docs-site install --no-audit --no-fund
    elif [ ! -f docs-site/node_modules/.package-lock.json ] || [ docs-site/package-lock.json -nt docs-site/node_modules/.package-lock.json ]; then
        npm --prefix docs-site ci --no-audit --no-fund
    fi

# Status changes merged since the last state sync (the mainframe-workflow plugin's clone; MAINFRAME_WORKFLOW overrides it)
state-pending:
    bash "${MAINFRAME_WORKFLOW:-$HOME/.claude/plugins/marketplaces/mainframe}/scripts/check.sh" --pending

# The workflow's check on this branch
workflow-check:
    bash "${MAINFRAME_WORKFLOW:-$HOME/.claude/plugins/marketplaces/mainframe}/scripts/check.sh"
