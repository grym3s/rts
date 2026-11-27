# How to walk this repository

The engine-free simulation and its presentation boundary:

```
Unreal input ──► tick-stamped Commands ──► tools/sim-host ──► sim (.NET, deterministic, fixed-point)
Unreal display ◄── read-only snapshots / events ◄── tools/sim-host ◄── sim
```

- `sim/` owns all game state and rules. It depends on nothing but the .NET BCL.
- `unreal/` owns presentation, input and the companion process lifecycle. It sends Commands through the versioned JSON-lines bridge in `tools/sim-host/`. Only the host advances the simulation; Unreal renders snapshots and events without parallel game rules.
- `tools/` drives the same sim headlessly (scenarios, replays, benches and the companion host).
- `content/` supplies unit, map and scenario data.
- `game/` is the retained Godot lane. It converts input to Commands and renders SimState without direct state writes. Keep its files and jobs until slice 6 acceptance in `docs/superpowers/specs/2026-09-26-unreal-rts-migration-design.md` passes.

Start presentation work at `unreal/CONTEXT.md` and host/protocol work at `tools/sim-host/CONTEXT.md`. Use `game/CONTEXT.md` only for retained Godot work. `make run` and `make godot-test` still target Godot; Unreal build and automation commands are in `unreal/CONTEXT.md`.

Working folders (`sim/<system>/`, `unreal/`, `game/<area>/`, `tools/<tool>/`) each carry a `CONTEXT.md`: owns / reads / writes / tests / do-not-touch. Read the one for the folder you are editing; do not read them all.

## Universes

- **live** — in force; implement and cite against it.
- **leftover** — still present, no longer the main path; touch only if in scope.
- **ghost** — named or planned, not wired (e.g. visibility, formations). Do not implement against ghosts as if they existed.

## Name collisions

- "Unit" in design talk = an `EntityId` plus rows in the component arrays in `sim/units/` + `sim/world/UnitStore`, not a class.
- "Order" = a per-unit queued intent (Move, AttackMove, …); "Command" = a tick-stamped player/AI input that *creates* orders. Commands cross the seam; orders never do.
- "Scenario" = a `content/scenarios/*.json` start state + optional command log; "Replay" = a scenario plus a recorded command log and expected end-state hash.

## Where state lives

- Game state: in the sim, per run — never on disk except as scenarios/replays.
- Task state: GitHub Issues/PRs.
- Decisions: `decisions/`. Rules and pillars: `docs/`.
