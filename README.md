# RTS (working title)

A real-time strategy game built by two humans and their coding agents. Deterministic .NET simulation, Godot 4.7 .NET presentation (`game/`).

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
