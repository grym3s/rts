# game/addons — vendored third-party Godot addons

Owns: third-party GDExtension addons the Godot project loads. Not a working area —
nothing here is hand-written by this repo.

Areas: `terrain_3d/` (Terrain3D v1.1.0, TokisanGames, MIT) — heightfield terrain system.
Ships a `.gdextension` (compatibility_minimum 4.5, so Godot 4.7 is fine), per-platform
binaries, and generated C# bindings under `csharp/`. Consumed by `game/world/` to render
map terrain; the deterministic `sim/` never sees it.

Upgrade: drop in a new Terrain3D release zip over this folder; do not edit files in place.
Re-run `make check test` and `make godot-test` after any upgrade.

Do NOT: hand-edit addon files (lost on upgrade); put game rules here; reference
`addons/` from `sim/` (sim stays engine-free, ADR 0001).

## Asset storage (docs/asset-storage.md)

First-party art (models, textures, audio) lives in Google Drive "RTS Assets", not git.
The vendored addon is the exception: its binaries stay in git via LFS. CI's headless gate
needs the GDExtension native library registered and CI has no Drive-sync step, so a fresh
clone must build without fetching from Drive. `.so/.dll/.dylib/.wasm/.exr` route through
Git LFS (`.gitattributes`); new first-party binaries still go to Drive, not git.