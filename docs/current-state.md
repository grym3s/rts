# Current state

As of 2026-12-27, branch `claude/fervent-shannon-6pebu9` (not merged into `main`). Update this page when something on it changes, and change the date.

## What works

- **Simulation (`sim/`):** three sides, 86 units, 53 buildings (50 for the sides, 3 neutral). Harvesting, power, tech tiers, land, sea and air units, transports, tunnels and teleports, stealth and detection, captures, bridges that break, superweapons, repairs, selling and switching off, win and lose. All fixed-point, so a replay always gives the same result.
- **Godot game (`game/`):** pick a side, build, train, fight two computer opponents, minimap, fog of war, sound, result screen. Models are drawn at one scale, and a building is exactly as large as the ground it blocks.
- **Computer players (`sim/ai`):** play in the Godot game, the headless runners and the host. In the game they start when you pick a side, and each match draws new plans.
- **Test builds:** a Windows folder that fetches the full-size models from Google Drive (`tools/test-build/`).

## What does not

- **The Bastion UI is not wired in.** The newer main menu, skirmish setup and HUD (`game/ui/bastion/`, complete with its art) run on their own; the game still shows the older HUD.
- **You always face both other sides**, at one strength. There is no choice of opponents or difficulty yet.
- **No person has tested the balance or the fun.** Every balance number here comes from computer players against each other. `t21-skirmish30-playtest.md` is still open.
- **No build check on Windows by us.** Exports are made on Linux and only smoke-tested there.
- 58 units and buildings have no model yet and show a stand-in or a box. 82 have one.
- The letters Q, C, U, T and G on HUD buttons do nothing when pressed. The buttons do.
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

- ADR 0008, a side with no base left loses (`../decisions/0008-no-base-means-loss.md`): built, marked proposed until this branch is merged.
- Does Hegemony keep the Field Repair vehicle beside the Repair Tower? (`factions/repair.md`)
- May people push straight to `main`? `../CLAUDE.md` and `workflow.md` disagree.
- If the full-size models run badly, what may be cut. Nothing has been shrunk.

## Checks

`make check test host-test` and `make godot-test`; CI also runs the pinned replays. On 2026-12-27: 367 sim tests, 58 host tests and all 9 pinned replays pass.
