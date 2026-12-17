#!/usr/bin/env bash
#
# Deletes Unity's shader cache of the SEE project, so that the next player
# build compiles every shader variant from scratch (a "fresh" build whose
# duration can be measured).
#
# Usage (from Git Bash):
#   Tools/clear-shader-cache.sh [-n|--dry-run] [PROJECT_DIR]
#
# PROJECT_DIR defaults to the root of the Git repository you are in.
# Unity must be closed: it keeps the cache open while running.
#
# After running this script, start Unity and use File > Build Profiles >
# (arrow next to Build) > Clean Build, so that the player build cache is
# cleared as well. Editor.log then reports the build time in the line
# "Build completed with a result of ... in N seconds".

set -euo pipefail

dry_run=false
if [[ "${1:-}" == "-n" || "${1:-}" == "--dry-run" ]]; then
    dry_run=true
    shift
fi

project_dir="${1:-$(git rev-parse --show-toplevel 2>/dev/null || pwd)}"
library="$project_dir/Library"

if [[ ! -d "$library" || ! -d "$project_dir/Assets" ]]; then
    echo "Error: '$project_dir' does not look like a Unity project (no Assets/ or Library/)." >&2
    exit 1
fi

# Refuse to run while Unity has this project open.
if [[ -e "$project_dir/Temp/UnityLockfile" ]]; then
    echo "Error: Unity seems to have this project open ($project_dir/Temp/UnityLockfile exists)." >&2
    echo "Close Unity and run this script again." >&2
    exit 1
fi
if command -v tasklist >/dev/null 2>&1 && tasklist //FI "IMAGENAME eq Unity.exe" 2>/dev/null | grep -qi "Unity.exe"; then
    echo "Error: a Unity Editor (Unity.exe) is running. Close it first." >&2
    exit 1
fi

targets=(
    "$library/ShaderCache"      # compiled shader variants
    "$library/ShaderCache.db"   # index of that cache
)

for target in "${targets[@]}"; do
    if [[ -e "$target" ]]; then
        size=$(du -sh "$target" 2>/dev/null | cut -f1)
        if $dry_run; then
            echo "Would delete: $target ($size)"
        else
            echo "Deleting:     $target ($size)"
            rm -rf -- "$target"
        fi
    else
        echo "Not present:  $target"
    fi
done

if $dry_run; then
    echo "Dry run: nothing was deleted."
else
    echo "Shader cache removed. Start Unity and make a Clean Build to measure a fresh build."
fi
