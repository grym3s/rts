# RTS (working title)

A real-time strategy game built by two humans and their coding agents. Deterministic .NET simulation, Unreal Engine 5 presentation.

## Run

- Install the .NET SDK version in `global.json`.
- `make check test` runs structure checks and simulation tests without a game engine.
- `make scenario S=content/scenarios/smoke.json` runs a scenario headlessly.
- `make host-test` tests the companion simulation host used by Unreal.
- Build and open `unreal/RtsBridge.uproject` with an authorized Unreal installation. See `unreal/CONTEXT.md` for Linux and Windows build and headless automation commands, engine versions and host setup. Set `RTS_CONTENT_ROOT` to the repository root when launching.
- Unreal sends tick-stamped Commands to `tools/sim-host/` and renders snapshots and events. Game rules stay in `sim/`.

## Retained Godot lane

`game/` stays in parallel until the migration's slice 6 acceptance checks pass. See `docs/superpowers/specs/2026-09-26-unreal-rts-migration-design.md` for the retirement conditions. Do not delete Godot files or jobs before those checks pass.

`make run` opens the retained Godot project, not Unreal. `make godot-test` checks only that lane. Both require `godot` on PATH and the Godot .NET build described in `docs/workflow.md`.

## Structure

Start at `CLAUDE.md` (routing) and `CONTEXT.md` (how to walk). Everything else is one hop from there.
