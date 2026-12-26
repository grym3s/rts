#!/usr/bin/env bash
# Fetch Drive 'RTS Assets' binaries into the repo mirror (docs/asset-storage.md).
#
#   art/sync-assets.sh              pull: game/assets + art/export (.blend sources stay on Drive)
#   art/sync-assets.sh --push DIR   push one subtree back, e.g. --push art/export/rifleman
#
# Requires the gdrive: rclone remote on master (brian-FAEX1-master).
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
REMOTE="gdrive:RTS Assets"
cd "$ROOT"

command -v rclone >/dev/null 2>&1 || { echo "sync-assets: rclone not found" >&2; exit 1; }

if [[ "${1:-}" == "--push" ]]; then
  [[ -n "${2:-}" ]] || { echo "usage: $0 --push <subtree>" >&2; exit 2; }
  rclone copy "$2" "$REMOTE/$2" --stats-one-line
  echo "pushed: $2 -> $REMOTE/$2"
  exit 0
fi

rclone copy "$REMOTE/game/assets" game/assets --exclude "*.blend*" --stats-one-line
rclone copy "$REMOTE/art/export" art/export --exclude "*.blend*" --stats-one-line
glbs=$(find game/assets art/export -name '*.glb' | wc -l)
echo "synced: $glbs GLBs under game/assets + art/export"
