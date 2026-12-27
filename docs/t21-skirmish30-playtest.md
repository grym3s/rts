# T21 — Skirmish 30 human playtest prep (GRY-906)

Purpose: a human plays the live Tri-Point skirmish and judges the six pillars in
`docs/game-design-pillars.md`. This document is prep only; it records how to run the
build, what to try, and the machine-measured numbers. It does not judge fun.

> **Update 2026-12-27.** Still open: nobody has done this play-test. Since it was written: buildings can be sold (Delete) and switched off (P), models are drawn at one scale, and a Windows build with the full-size models exists (`tools/test-build/CONTEXT.md`). **The Godot game has no opponent yet** (`game/CONTEXT.md`, Known limits), so pillars 4 to 6 can only be judged against sides that don't move. That needs fixing first.

## Build to run

- Linux export (verified on this machine): `build/rts-linux/rts.x86_64`
  (Release export of the GRY-906 revision; `--headless -- --smoke` prints `SMOKE PASS`).
- Windows export (built on this machine, not yet run on Windows): `build/rts-windows/rts.exe`.
- From source: `godot --path game` (default scenario `tri-point-skirmish`).
- Scenario override: `RTS_SCENARIO=<id>` env var (ids under `content/scenarios/`).

## Controls

- Left-drag: box select. Shift adds to selection. Ctrl+A selects all combat units.
- Number keys 1-3: control groups (set with Ctrl+digit, recall jumps the camera).
- Right-click: move, or attack the clicked enemy. F toggles attack-move mode, then
  left-click a destination. X stops. E deploys deployable units. P switches the
  selected buildings off or on, Delete sells them.
- WASD or arrow keys pan; mouse wheel zooms; the minimap pans on click and issues
  orders on right-click.
- HUD: faction pick at match start, credits/power bar, build sidebar (ghost follows
  the cursor), production queue, ability bar, hover tooltips, match result screen
  with Play Again.
- F1: selection/path overlay. F4: perf stats plus world-space paths, target lines
  and #id/state labels.

## What to judge (the six pillars)

1. Orders acknowledge within one frame (visible marker + unit reaction).
2. A group arrives without stringing out or clumping into a blob.
3. Units do not jitter, oscillate, or push through each other.
4. Targeting is legible: you can tell who is shooting whom and why.
5. Fights are decided by positioning and unit choice, not RNG.
6. A 30 v 30 engagement is readable at the default zoom.

Suggested run: play `tri-point-skirmish` to a win or loss, press Play Again, and
play a second match as the other faction. Note any pillar that fails and the zoom
level it failed at.

## Measured numbers (2026-12-01, this Linux machine, Radeon AI Pro R9700)

500-unit framerate, `RTS_SCENARIO=perf-500 ./rts.x86_64 -- --fps-test 20`
(Release export, 521 units, 20 s):

- fps_avg=54.0, fps_min=14.6, frame_ms_avg=18.54, frame_ms_p95=34.52,
  sim_step_ms=5.12, snapshot_ms=0.18.

Same scenario through the editor project (debug build): fps_avg=45.8,
frame_ms_p95=45.10. The default skirmish (about 30 units per side) runs at the
60 fps cap; the 54 fps average is the 500-unit stress case, not the playtest case.

Headless sim bench (`dotnet run -c Release --project tools/bench -- 500 1000`):
0.987 ms/avg per tick at 500 units (Release). Debug build: 9.465 ms/tick.

## Known caveats

- fps_min dips (14.6) during heavy combat spikes at 500 units; p95 stays under
  35 ms. Not expected to affect the 30-unit playtest.
- Windows export is built but unverified on Windows hardware.
- Fog of war starts on; the playtest judges readability with fog. F6 toggles fog
  if the tester wants to isolate pillar 6.
