# RTS — working title

A real-time strategy game. Deterministic simulation in `sim/` (.NET, engine-free), presented by Unreal 5.8 in `unreal/` (ADR 0006) through the `tools/sim-host` process. The old Godot 4 shell in `game/` stays until T23 removes it.
Built on ICM: folders carry architecture, each working folder has a `CONTEXT.md`, `map/` cites code and never restates it. Load only what the task needs.

## Where things live

| Folder | Holds |
|---|---|
| `sim/` | game rules and state; fixed tick, fixed-point, no engine references — the thing that matters |
| `unreal/` | Unreal presentation, input, camera, HUD, debug overlays; talks to the sim only via host Commands |
| `game/` | legacy Godot presentation (kept until T23; no new work) |
| `tools/` | headless scenario runner, `sim-host` (stdio JSON bridge Unreal drives), replay verify, bench |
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
| change how it looks or controls | `unreal/CONTEXT.md` | `make host-publish`, build `RtsBridgeEditor`, `Automation RunTests RtsBridge` + manual check |
| change what the host sends Unreal | `tools/sim-host/CONTEXT.md` | `make host-test`, then the Unreal tests |
| answer "what does changing X hit" | `map/effects/CONTEXT.md` | open the named contracts/cards |
| create a new sim system or game area | `_templates/folder-CONTEXT.md`, the parent `CONTEXT.md` | copy the template, fill every line, `make check` |
| record a decision | `decisions/CONTEXT.md` | new ADR by PR |
| status of a task | GitHub Issues / PRs | not stored in this tree |
| understand why things are this way | `decisions/2026-08-17-foundation-ultra-review.md` | read only the section you need |

## Rules that are not negotiable

1. `sim/` never references Godot or Unreal (CI checks Godot).
2. Presentation (`unreal/`, `game/`) changes sim state only through Commands.
3. Update the `CONTEXT.md` of any folder whose boundary you changed, in the same PR.
4. Don't load `map/` wholesale — use the effects index and open one card.
5. Validate with `make check test` before reporting done.
