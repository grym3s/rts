# RTS (working title)

A real-time strategy game built by two humans and their coding agents. Deterministic .NET simulation, Unreal 5.8 presentation (the .NET `sim-host` process bridges the two). A legacy Godot 4 shell remains in `game/` until it is removed.

## Run

- Install the .NET SDK version in `global.json` and Unreal Engine 5.8 (see `docs/workflow.md`).
- `make test` — build and test the simulation headlessly (no engine needed).
- `make host-test` — test the sim host Unreal talks to; `make host-publish` — build it into `unreal/dist/<rid>/`.
- Build `RtsBridgeEditor` and open `unreal/RtsBridge.uproject` to play; steps and the automation tests are in `unreal/CONTEXT.md`.
- `make scenario S=content/scenarios/smoke.json` — run a scenario headlessly.
- `make check` — structure checks CI runs.

## Structure

Start at `CLAUDE.md` (routing) and `CONTEXT.md` (how to walk). Everything else is one hop from there.
