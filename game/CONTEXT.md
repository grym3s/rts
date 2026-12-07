# game — Godot 4.7 .NET presentation (primary)

Owns: high-angle 3D RTS camera, input → `Command`s, selection, rendering of sim state, UI, and debug overlays. `Main.cs` owns the `SimWorld` and steps it at `SimWorld.TicksPerSecond`, interpolating for display. Simulation map X/Y maps to Godot world X/Z; Godot Y is height.
Reads: `SimWorld` state and events (read-only), `content/`.
Writes: `Command`s into the sim's inbox. Nothing else in `sim/`.
Tests: `make godot-test` (headless import + run + `SMOKE PASS`); gdUnit4 scene tests to be added with the first area.
Do NOT: mutate sim state; put game rules here; use sim `Fix64` for anything but conversion at the render boundary; add Godot types to `sim/`.
Areas: `world/` (scenario loader, terrain, veins, destructible bridges, world state accessors), `camera/`, `selection/`, `orders/` (input→command), `render/`, `debug/`, `ui/` (HUD: faction pick, economy bar, build sidebar, production queue, ability bar, minimap, tooltips, match result screen).
Godot hygiene: one scene per area, small; `.tscn`/`.tres` text; do not edit another area's scene in the same PR unless the issue says so.
Known limits (2026-12-01): world/, ui/ and audio/ are live (M4 integration via `ui/HudBridge.cs` + `Main.cs`); `--fps-test <seconds>` prints one `FPS_TEST` frame-time line and quits; `--focus=x,z[,distance]` starts the camera on a map point and `--hide-hud` hides the 2D layers (for reproducible `--write-movie` captures) (see `docs/t21-skirmish30-playtest.md` for measured numbers); project files hand-written, first editor open may rewrite `project.godot`/`Game.sln` — commit that as its own change.
