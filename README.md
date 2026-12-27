# RTS (working title)

A real-time strategy game built by two humans and their coding agents. Deterministic .NET simulation, Godot 4.7 .NET presentation (`game/`).

## Where it stands

`docs/current-state.md` says what works, what doesn't and the latest balance numbers. In short: three sides, 86 units and 53 buildings, economy, power, ships, aircraft, superweapons, repairs and selling all work, and computer players with nine plans play full matches in headless runs. The Godot game does not switch those computer players on yet, so a match there has no opponent.

To hand someone a Windows build with the full-size models, see `tools/test-build/CONTEXT.md`.

## Run

- Install the .NET SDK version in `global.json` and Godot 4.7 .NET (see `docs/workflow.md`).
- `make test` — build and test the simulation headlessly (no engine needed).
- `make scenario S=content/scenarios/smoke.json` — run a scenario headlessly.
- `make godot-test` — headless Godot import + run + `SMOKE PASS` grep.
- `make run` — launch the Godot game (`game/`).
- `make check` — structure checks CI runs.

The Unreal 5.8 shell in `unreal/` is a frozen read-only UX/feature reference until Godot reaches Tri-Point skirmish parity; do not add features there.

## Structure

Start at `CLAUDE.md` (routing) and `CONTEXT.md` (how to walk). Everything else is one hop from there.
