# Current state

As of 2027-01-02, branch `main` (PR #66 and PR #67 merged). Update this page when something on it changes, and change the date.

## Pull requests

| PR | Branch | State |
|---|---|---|
| #66 | `playtest/bastion-ui-plus-perf65` | Merged into `main` (squash `7a3879b`, 2027-01-02) |
| #67 | `docs/agent-todos-road-to-done` | Merged into `main` (squash `c8d24bc`, 2027-01-02) |
| #65 | `perf/smooth-60fps-frame-pacing` | Closed, superseded by #66 |
| #64 | `ascendant-animation-batch-wave1` | Open, awaiting `grym3s`; #66's HQ models supersede its prototypes |

## What works

- **Simulation (`sim/`):** three sides, 86 units, 56 buildings (53 for the sides, 3 neutral). Harvesting, power, tech tiers, land, sea and air units, transports, tunnels and teleports, stealth and detection, captures, bridges that break, superweapons, repairs, selling and switching off, win and lose. All fixed-point, so a replay always gives the same result.
- **Godot game (`game/`):** main menu and skirmish setup (your side, who else plays and where, starting money, speed, oil rig on or off), build, train, fight one or two computer opponents, control groups, minimap, fog of war, sound, pause, result screen. The interface is the Bastion UI (`game/ui/bastion/`). Models are drawn at one scale, and a building is exactly as large as the ground it blocks.
- **Computer players (`sim/ai`):** play in the Godot game, the headless runners and the host. Each match draws new plans.
- **Test builds:** a Windows folder that fetches the full-size models from Google Drive (`tools/test-build/`).

## What does not

- **Computer players have one strength.** Easy and Hard, teams, and switching off bridges, naval units or superweapons are on the skirmish screen, greyed out.
- Campaign, Multiplayer, Unit Codex and Options on the main menu are not built.
- **No person has tested the balance or the fun.** Every balance number here comes from computer players against each other. `t21-skirmish30-playtest.md` is still open.
- **No build check on Windows by us.** Exports are made on Linux and only smoke-tested there.
- **Models:** the Drive kit (`tools/test-build/kit/models.json`) has full-size models for 81 of the 142 units and buildings (63 units, 18 buildings); 61 have none yet (23 units, 38 buildings). `missing.json` lists 58 and is stale by the three lookout towers #66 added. `neutral-oil-derrick` is drawn in code, so 60 Drive GLBs remain. A bare repo run shows a stand-in or a box for the uncovered ones; exported games and test builds load `models-local.pck` (102 assets: 84 interim multi-part PBR GLBs and 18 Tripo HQ), which draws every entity as a multi-part model until the HQ meshes land (Issues #75 and #76).
- Not built: Coalition's Intel meter, oil rigs players build themselves, multiplayer, building-destruction animations.

## The computer players

Each side draws one plan per match from the scenario's `seed`. The rules are in `sim/ai/CONTEXT.md`.

| Side | Plan | In a sentence |
|---|---|---|
| Coalition | balanced | Infantry and vehicles together, a first attack of 12, some air and anti-air |
| | airforce | Airbases first, raids of 8 or more on refineries and power plants |
| | navy | Shipyards first, a fleet of 4 or more with a carrier |
| Hegemony | tanks | War factory first, three heavy vehicles for every other unit |
| | turtle | Walls, bunkers and artillery. Marches at minute 9. Sells most of its turrets for tanks when it is short of cash and no rival has much left |
| Ascendant | armour | Vehicles first |
| | turtle | More turrets, a first attack of 12 |
| | rush | A first attack of 5, second refinery late |
| | air | Aircraft first |

With two rivals left, a computer side attacks each in turn, so a player is not left alone while the computers fight each other. Whatever the plan, it also answers what it sees: artillery and aircraft against walls, coastal guns with spotters against ships, anti-air against aircraft, detectors against snipers. It founds new bases when ore runs low, contests the oil rig, repairs, and never walls itself in.

## Balance

One-on-one matches (the three-way match the game starts has not been balanced), 30 minutes at most, every pair of plans from every seating, 312 matches at `e27417a`:

| Pair | Wins | Unfinished |
|---|---|---|
| Coalition and Ascendant | 73 to 57 | 14 of 144 |
| Coalition and Hegemony | 22 to 14 | 36 of 72 |
| Hegemony and Ascendant | 35 to 41 | 20 of 96 |

| Plan | Won | Lost | Unfinished |
|---|---|---|---|
| Coalition balanced | 33 | 23 | 16 |
| Coalition airforce | 31 | 27 | 14 |
| Coalition navy | 31 | 21 | 20 |
| Hegemony tanks | 34 | 32 | 18 |
| Hegemony turtle | 15 | 31 | 38 |
| Ascendant rush | 34 | 19 | 7 |
| Ascendant air | 24 | 23 | 13 |
| Ascendant turtle | 23 | 30 | 7 |
| Ascendant armour | 17 | 36 | 7 |

The bar set by the owner of this work: close enough that a player could change the outcome. Before it started, Ascendant won all of its first 72 matches.

Weakest now: the Hegemony turtle and Ascendant armour. Half the Coalition and Hegemony matches run out of time.

**When you change balance,** change one thing, play every pairing from all six seatings with different starting cells (a new `seed` alone only changes which plan is drawn), use at least 48 matches a pairing, and confirm on starting cells you did not tune on.

## Open decisions

- ADR 0008, a side with no base left loses (`../decisions/0008-no-base-means-loss.md`): built and on `main` (merged with #66); the ADR file still reads `proposed` until a maintainer accepts it.
- Does Hegemony keep the Field Repair vehicle beside the Repair Tower? (`factions/repair.md`)
- May people push straight to `main`? `../CLAUDE.md` and `workflow.md` disagree.
- If the full-size models run badly, what may be cut. Nothing has been shrunk.

## Checks

`make check test host-test` and `make godot-test`; CI also runs the 9 pinned replays. On 2027-01-02 at `main` (`c8d24bc`): structure checks pass, 382 of 382 sim tests pass, and CI is green on both `sim` and `godot`. Locally 56 of 58 host tests pass — two SimHost.Tests assertions are stale after #66 (a golden-hash pin not re-pinned, and a sell block that expects the old countdown) and are re-pinned on a follow-up card.
