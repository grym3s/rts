#!/usr/bin/env bash
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$REPO_ROOT"

export PATH="$HOME/.dotnet:$PATH"

warnings=0

echo "=== [1/4] make check test ==="
make check test
echo "PASS: make check test"

echo "=== [2/4] game/assets/*.glb presence ==="
glb_count=0
if [ -d game/assets ]; then
  glb_count="$(find game/assets -type f -name '*.glb' | wc -l | tr -d ' ')"
fi
if [ "$glb_count" -gt 0 ]; then
  echo "PASS: found ${glb_count} .glb asset(s) under game/assets/"
else
  echo "WARN: no .glb assets found under game/assets/ (non-blocking)"
  echo "  Sync from Google Drive with:"
  echo '  rclone copy "gdrive:RTS Assets/game/assets" game/assets/'
  echo '  PATH="$HOME/.dotnet:$PATH" godot --path game --headless --import --quit'
  warnings=$((warnings + 1))
fi

echo "=== [3/4] Godot headless smoke test ==="
dotnet build game/Game.csproj --nologo -v minimal
import_log="$(mktemp)"
smoke_log="$(mktemp)"
trap 'rm -f "$smoke_log" "$import_log"' EXIT
import_rc=0
timeout 60 godot --path game --headless --import --quit >"$import_log" 2>&1 || import_rc=$?
if [ "$import_rc" -ne 0 ]; then
  echo "FAIL: godot headless --import exited ${import_rc} (expected 0)" >&2
  tail -n 20 "$import_log" >&2 || true
  exit 1
fi
smoke_rc=0
timeout 60 godot --path game --headless -- --smoke >"$smoke_log" 2>&1 || smoke_rc=$?
if [ "$smoke_rc" -eq 124 ]; then
  echo "FAIL: godot headless --smoke timed out after 60s" >&2
  tail -n 20 "$smoke_log" >&2 || true
  exit 1
fi
if [ "$smoke_rc" -ne 0 ]; then
  echo "FAIL: godot headless --smoke exited ${smoke_rc} (expected 0)" >&2
  tail -n 20 "$smoke_log" >&2 || true
  exit 1
fi
if grep -q "SMOKE PASS" "$smoke_log"; then
  echo "PASS: godot headless --smoke reported SMOKE PASS (exit ${smoke_rc})"
else
  echo "FAIL: godot headless --smoke did not report SMOKE PASS (exit ${smoke_rc})" >&2
  tail -n 20 "$smoke_log" >&2 || true
  exit 1
fi

echo "=== [4/4] Export readiness (non-blocking) ==="
check_export() {
  local label="$1"
  local bin_path="$2"
  local content_dir="$3"
  if [ -f "$bin_path" ]; then
    if [ -d "$content_dir" ]; then
      echo "PASS: ${label} binary (${bin_path}) and content/ (${content_dir}) present"
    else
      echo "WARN: ${label} binary present (${bin_path}) but missing ${content_dir}/ beside it"
      warnings=$((warnings + 1))
    fi
  else
    echo "WARN: ${label} export not built yet (${bin_path} missing)"
    warnings=$((warnings + 1))
  fi
}

check_export "Linux" "build/rts-linux/rts.x86_64" "build/rts-linux/content"
check_export "Windows" "build/rts-windows/rts.exe" "build/rts-windows/content"

echo "=== PREFLIGHT PASS (warnings: ${warnings}) ==="
