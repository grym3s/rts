# RTS — working title

A real-time strategy game. Deterministic simulation in `sim/` (.NET, engine-free); Unreal Engine 5 in `unreal/` presents it, and the Godot lane in `game/` is retained until slice 6 retirement in `docs/superpowers/specs/2026-09-26-unreal-rts-migration-design.md`.
Built on ICM: folders carry architecture, each working folder has a `CONTEXT.md`, `map/` cites code and never restates it. Load only what the task needs.

## Where things live

| Folder | Holds |
|---|---|
| `sim/` | game rules and state; fixed tick, fixed-point, no engine references — the thing that matters |
| `unreal/` | Unreal presentation shell; sends Commands to `tools/sim-host/` and renders its snapshots and events; no game rules |
| `game/` | retained Godot lane: presentation, input, camera, UI, debug overlays; talks to `sim/` only via Commands |
| `tools/` | headless scenario runner, replay verify, bench and the `sim-host/` companion process |
| `content/` | unit / map / scenario data (plain JSON) |
| `map/` | System Map: shared nouns + change-impact index (`map/effects/CONTEXT.md`) |
| `decisions/` | ADRs — accepted decisions; superseded ones marked; index generated |
| `docs/` | design pillars, conventions, workflow |
| `_scripts/` | regenerate indexes, structure checks (used by CI) |
| `_templates/` | starter `CONTEXT.md` to copy when a new working folder is created |

## Route by task

| If asked to… | Read first | Then |
|---|---|---|
| change movement / pathing | `sim/navigation/CONTEXT.md`, `map/effects/CONTEXT.md` | edit, `make test`, run scenarios |
| change combat / targeting / damage | `sim/combat/CONTEXT.md`, `map/effects/CONTEXT.md` | same |
| add or tune a unit type | `content/CONTEXT.md`, then `sim/units/CONTEXT.md` | data first; code only for new behaviour |
| change Unreal presentation or controls | `unreal/CONTEXT.md` | its build/automation commands; `make host-test` for the host |
| change the retained Godot lane | `game/CONTEXT.md` | `make godot-test` + manual check |
| change the sim host or protocol | `tools/sim-host/CONTEXT.md` | `make host-test` |
| answer "what does changing X hit" | `map/effects/CONTEXT.md` | open the named contracts/cards |
| create a new sim system or game area | `_templates/folder-CONTEXT.md`, the parent `CONTEXT.md` | copy the template, fill every line, `make check` |
| record a decision | `decisions/CONTEXT.md` | new ADR by PR |
| status of a task | GitHub Issues / PRs | not stored in this tree |
| understand why things are this way | `decisions/2026-08-17-foundation-ultra-review.md` | read only the section you need |

## Rules that are not negotiable

1. `sim/` never references the presentation engine (CI checks Godot/UnityEngine tokens — ADR 0001).
2. `unreal/` and `game/` change sim state only through Commands.
3. Update the `CONTEXT.md` of any folder whose boundary you changed, in the same PR.
4. Don't load `map/` wholesale — use the effects index and open one card.
5. Validate with `make check test` before reporting done.
