#!/usr/bin/env bash
# Builds the Windows test folder and its zip in build/test-build/. See CONTEXT.md.
set -euo pipefail
cd "$(dirname "$0")/../.."
name="RTS test build"
out="$PWD/build/test-build/$name"
rm -rf "$out" "$out.zip"
mkdir -p "$out"
"${GODOT:-godot}" --path game --headless --export-release "Windows" "$out/rts.exe"
[ -s "$out/rts.exe" ] || { echo "Godot made no rts.exe" >&2; exit 1; }
cp -r content "$out/"
cp -r tools/test-build/kit/. "$out/"
(cd "$out/.." && python3 -m zipfile -c "$name.zip" "$name/")
echo "Built $out.zip"
