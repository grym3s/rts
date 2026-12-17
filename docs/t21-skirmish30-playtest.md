# T21: Skirmish 30 human playtest prep (GRY-906 / rts-7gk.1)

Purpose: human testers play the live Tri-Point skirmish and judge the six pillars in `docs/game-design-pillars.md`. This document covers build setup, asset sync, preflight checks, launch steps, verified Linux baselines, and a blank scorecard. It does not record or judge fun.

## Preflight check

Run the automated preflight script from the repo root before starting a session:

```bash
bash tools/playtest-preflight.sh
```

The script runs `make check test`, checks for synced `.glb` assets under `game/assets/`, runs the headless Godot `--smoke` check, and reports Linux/Windows export readiness.

## Asset sync (Google Drive)

3D `.glb` models are stored in Google Drive and kept out of git. Pull them locally and import them into Godot before launching:

```bash
rclone copy "gdrive:RTS Assets/game/assets" game/assets/
PATH="$HOME/.dotnet:$PATH" godot --path game --headless --import --quit
```

Important: `.glb` files and Godot `.import` sidecars under `game/assets/` must stay untracked and uncommitted. Check `git status` before committing anything.

## Build and launch

### Single-machine playtest

- Linux export: `build/rts-linux/rts.x86_64` (requires `build/rts-linux/content/` beside the binary).
- Windows export (unverified on Windows hardware): `build/rts-windows/rts.exe` (requires `build/rts-windows/content/` beside the binary).
- From source: `PATH="$HOME/.dotnet:$PATH" godot --path game` (default scenario `tri-point-skirmish`).
- Scenario override: `RTS_SCENARIO=<id>` env var (scenario ids live under `content/scenarios/`).

### Two-player / two-machine skirmish

The two-machine path runs the **Godot client** on each tester's machine. The Godot client (`game/Main.cs`) owns the simulation in-process: `MatchWorld.FromScenario` builds the `SimWorld`, and `Main` steps it at a fixed rate while driving rendering and overlays. There is no network layer — each machine runs its own complete match in-process, so two-machine testing exercises both sides and both builds on the same revision. It is not a synced net match, and it does not use `sim-host`.

Launch a Godot client on each tester's machine (same revision, synced `game/assets/`):

```bash
# Linux export
./build/rts-linux/rts.x86_64
# Windows export
build\rts-windows\rts.exe
# Or from source
PATH="$HOME/.dotnet:$PATH" godot --path game
```

Both testers play `tri-point-skirmish` (default), then swap factions on the second match via Play Again so both sides and both machines are exercised on the same revision.

### `sim-host` — standalone headless sim (external engines, benches)

`sim-host` (`tools/sim-host/`) is a separate tool, not the Godot client's play path. It is a stdio newline-delimited-JSON process that exposes the composed `SimWorld` to non-.NET engines (Unreal first), and to headless benches and split-host driving: one `init` / `step` / `reset` / `query` request in, one response out per line (protocol v1; see `tools/sim-host/CONTEXT.md`). It runs the same sim wiring as the scenario runner but has no rendering and no Godot.

Publish and run it only when driving the sim externally:

```bash
PATH="$HOME/.dotnet:$PATH" make host-publish
# Linux
./dist/sim-host-linux-x64/sim-host
# Windows
dist\sim-host-win-x64\sim-host.exe
```

The two-machine skirmish above does not need `sim-host`; each tester's Godot client already runs the match in-process.

## Controls

- Left-drag: box select. Shift adds to selection. Ctrl+A selects all combat units.
- Number keys 1-3: control groups (set with Ctrl+digit, recall jumps the camera).
- Right-click: move, or attack the clicked enemy. F toggles attack-move mode, then left-click a destination. X stops. E deploys deployable units.
- WASD or arrow keys pan; mouse wheel zooms; the minimap pans on click and issues orders on right-click.
- HUD: faction pick at match start, credits/power bar, build sidebar (ghost follows the cursor), production queue, ability bar, hover tooltips, match result screen with Play Again.
- F1: selection/path overlay. F4: perf stats plus world-space paths, target lines, and `#id`/state labels. F6: toggle fog of war.

## What to judge (the six pillars + tempo)

Source of truth: `docs/game-design-pillars.md`.

1. Orders acknowledge within one frame (visible marker + unit reaction).
2. A group arrives without stringing out or clumping into a blob.
3. Units do not jitter, oscillate, or push through each other.
4. Targeting is legible: you can tell who is shooting whom and why.
5. Fights are decided by positioning and unit choice, not RNG.
6. A 30 v 30 engagement is readable at the default zoom.

Tempo note (cannot be cleared in one session): any mechanic that trades pace for depth (deploy-to-fire, long build times, slow projectiles, high time-to-kill) must be judged across repeated matches. Passing the six pillars once does not clear tempo.

Suggested run: play `tri-point-skirmish` to a win or loss, press Play Again, and play a second match as the other faction. Note every failing pillar, the zoom level, and any pacing drag.

## Verified Linux numbers (commit `174d99e`, `rts-43g.2` / `rts-468`)

- Headless sim bench (`500` units): `0.893 ms/tick`.
- Headless sim bench (`2000` units): `11.930 ms/tick`.
- Linux Radeon AI Pro R9700 (`perf-500` stress scenario): `307.9-322.7 FPS` and `309.8 FPS` across verified runs.
- Windows verification: pending (Windows export has not yet been verified on Windows hardware).

## Known caveats

- Windows verification is pending on real Windows hardware.
- `.glb` assets and `.import` files are synced via `rclone` and must remain untracked in git.
- Fog of war starts on; judge pillar 6 with fog on first, and use F6 only if isolating unit readability.

## Human playtest scorecard (BLANK: for human testers only)

> Leave this template blank in prep commits. Fill out a copy per human tester after real matches.

- Tester:
- Date / time:
- Machine / OS / GPU:
- Commit SHA / build (`linux export` / `windows export` / `source`):
- Match 1 faction & result:
- Match 2 faction & result:
- Assets synced (`game/assets/*.glb` present?): `[ ] Yes  [ ] No`

### Six pillars

| # | Pillar | Pass / Fail | Zoom level (if failed) | Observations |
|---|---|---|---|---|
| 1 | Orders acknowledge within one frame (visible marker + unit reaction) | `[ ] Pass  [ ] Fail` | | |
| 2 | A group arrives without stringing out or clumping into a blob | `[ ] Pass  [ ] Fail` | | |
| 3 | Units do not jitter, oscillate, or push through each other | `[ ] Pass  [ ] Fail` | | |
| 4 | Targeting is legible: you can tell who is shooting whom and why | `[ ] Pass  [ ] Fail` | | |
| 5 | Fights are decided by positioning and unit choice, not RNG | `[ ] Pass  [ ] Fail` | | |
| 6 | A 30 v 30 engagement is readable at the default zoom | `[ ] Pass  [ ] Fail` | | |

### Tempo check (multi-match)

| Check | Rating (`Too slow` / `About right` / `Too fast` / `Needs more matches`) | Notes |
|---|---|---|
| Overall match pace across repeated play | | |
| Deploy-to-fire responsiveness | | |
| Build times & production cadence | | |
| Projectile speed & time-to-kill | | |

### Overall verdict

- Pillars failed count (0-6):
- Blockers or bugs found:
- Go / No-go for next milestone (`[ ] Go  [ ] Tune  [ ] Re-evaluate`):
