# RTS — working title

A real-time strategy game. Deterministic simulation in `sim/` (.NET, engine-free), presented by Godot 4.7 .NET in `game/` (in-process `SimWorld`, no IPC bridge). `unreal/` is a frozen read-only UX/feature reference until Godot reaches Tri-Point skirmish parity.
Built on ICM: folders carry architecture, each working folder has a `CONTEXT.md`, `map/` cites code and never restates it. Load only what the task needs.

## Where things live

| Folder | Holds |
|---|---|
| `sim/` | game rules and state; fixed tick, fixed-point, no engine references — the thing that matters |
| `game/` | Godot 4.7 .NET presentation: input, camera, HUD, fog of war, debug overlays; calls `SimWorld` directly in-process, owns no rules |
| `tools/` | headless scenario runner, replay verify, bench, `sim-host` (headless bridge, not the presentation path) |
| `content/` | unit / building / map / scenario data (plain JSON) |
| `unreal/` | frozen Unreal 5.8 UX/feature reference (read-only; do not add features) |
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
| change the computer opponents | `sim/ai/CONTEXT.md` | `make test` (`AiTests` plays a full skirmish) |
| change how it looks or controls | `game/CONTEXT.md` | `make godot-test` (headless import + SMOKE PASS), manual check in the editor |
| change what the host sends or accepts | `tools/sim-host/CONTEXT.md` | `make host-test`; keep it additive to protocolVersion 1 |
| answer "what does changing X hit" | `map/effects/CONTEXT.md` | open the named contracts/cards |
| create a new sim system or presentation area | `_templates/folder-CONTEXT.md`, the parent `CONTEXT.md` | copy the template, fill every line, `make check` |
| record a decision | `decisions/CONTEXT.md` | new ADR by PR |
| make a Windows test build | `tools/test-build/CONTEXT.md` | `tools/test-build/build.sh` |
| know what works today and the balance numbers | `docs/current-state.md` | — |
| status of a task | GitHub Issues / PRs; the road to the demo is `docs/superpowers/plans/2026-11-23-road-to-skirmish-30.md` | not stored in this tree otherwise |
| understand why things are this way | `decisions/2026-08-17-foundation-ultra-review.md` | read only the section you need |

## Rules that are not negotiable

1. `sim/` never references any engine (CI checks).
2. Presentation (`game/`) changes sim state only through Commands.
3. Update the `CONTEXT.md` of any folder whose boundary you changed, in the same PR.
4. Don't load `map/` wholesale — use the effects index and open one card.
5. Validate with `make check test` before reporting done.

## Branches and other people's work

Several people and agents work in this repo, each on their own branches. Anyone may push to `main` and pull from any branch.

1. Never delete a branch, whether remote or local-tracking, and never close someone else's PR. That includes "cleanup" after a merge. Only the branch's owner removes it.
2. Never force-push, rebase or reset any branch you did not create, and never force-push `main`.
3. To bring someone else's work in, merge their branch into yours or into `main`. Do not cherry-pick it in a way that drops or rewrites their commits.
4. This repo has "delete branch on merge" turned on. Pushing commits from someone's open PR to `main` marks that PR merged and GitHub deletes their branch under your name. Before pushing to `main`, check whether it contains commits from an open PR. If it does, merge that PR through GitHub instead, or ask first.
5. After any push to `main`, list the remote branches. If any branch disappeared, push it back at its last commit (`git push origin <sha>:refs/heads/<name>`) and say so.
6. Never delete or overwrite files, docs or content that someone else wrote unless you were explicitly asked to. When in doubt, ask.
