# effects — if you are changing X, open these

First-order only. If a row and a folder contract disagree, fix the contract and this row in the same PR.

| Changing… | Open | Hits | Does not hit |
|---|---|---|---|
| the sim/game seam (`Command`, `SimState`, events) | `sim/core/CONTEXT.md`, `game/CONTEXT.md`, ADR 0001 | every consumer of sim state; golden replays | content files |
| `Fix64` / `Rng` | `sim/core/CONTEXT.md`, ADR 0003 | **all** sim behaviour and every golden replay hash | presentation |
| tick order | `sim/CONTEXT.md` | every system's assumptions about what ran before it | content |
| unit stats | `content/CONTEXT.md` | balance scenarios | code (unless a new field) |
| the counter matrix (armor × damage) | `docs/factions/counter-matrix.md`, ADR 0005 | **all** combat balance + every golden replay (once combat reads it); the in-game armor/damage table | navigation, presentation |
| an owned verb (Marking / Conscription / Phase) | `docs/factions/owned-verbs.md`, ADR 0005 | that faction's combat/economy balance; the matchup scenario covering it; golden replays (live since T29: Rifleman marks on hit, so any fight with riflemen changes hash) | the other factions' verbs; presentation |
| captures / ownership (T28) | `sim/combat/CONTEXT.md` (CaptureSystem), `sim/production/CONTEXT.md` (captured trees) | who may train or place what (a captured barracks, yard or MCV), oil income (`sim/economy` drip), the match (neutrals aren't a side), Unreal build/train menus; Tri-Point hashes (the derrick is in the roster) | scenarios without engineers or `structures` (hash unchanged until something changes hands) |
| navigation | `sim/navigation/CONTEXT.md` | movement scenarios, bench; building footprints (T31) also feed it via `GameMap` | combat, presentation |
| building footprints / placement (T31) | `sim/production/CONTEXT.md`, `sim/world/CONTEXT.md` | pathing around buildings, attack-move onto buildings, MCV deploy + build radius (T32), the Unreal build menu ghost (T36), `produce-1t1` hash, any scenario that places buildings | terrain-only scenarios (no buildings: hashes unchanged) |
| selling / switching buildings off | `sim/production/CONTEXT.md` (`CanSell`, `Unit.IsDown`, `BuildingState.Working`) | credits, power, training, turrets, repairs, superweapons, teleports, refineries, passengers (`sim/transport`), captures; HUD buttons, hotkeys and the dark look | golden replays (hashed only while set) |
| harvesting / refineries (T33) | `sim/economy/CONTEXT.md`, `sim/production/CONTEXT.md` | credit income, `produce-1t1` and `economy-2h` hashes, `power-*` scenario unit ids (a refinery ships a harvester, which takes the next entity id) | combat rules, presentation |
| Tri-Point geometry or fields (`tools/mapgen`) | `tools/mapgen/CONTEXT.md` | `tri-point-30` hash (CI + `tools/sim-host.tests`), Unreal `RtsBridge.Content.TriPoint`, minimap/terrain | sim rules |
| combat | `sim/combat/CONTEXT.md` | balance scenarios; `shot` / `death` events (health bars, tracers) | navigation, presentation |
| match rules (win / lose) | `sim/match/CONTEXT.md` | the host snapshot `match` field, the turtle and every other computer plan (a side with no base is out, ADR 0008) and `match_end` event; Unreal win/lose screen (T19); `match-end` scenario | golden replay hashes (match state is derived, not hashed) |
| the computer players or their plans | `sim/ai/CONTEXT.md` | every balance number in `docs/current-state.md`; `AiTests`; hashes of scenarios with an `ai` list | scripted scenarios (hash unchanged); the Godot game until it switches them on |
| repairs | `docs/factions/repair.md`, `sim/combat/CONTEXT.md` | balance (the Hegemony turtle most), what the computer shoots first | capture rules |
| model sizes | `game/render/CONTEXT.md` (`ModelSizing`) | drawing only. A building is drawn at its `footprint`, so change that in `content/` and the pathing and build room move with it | sim, unless a footprint changes |
| how things look/control | `game/CONTEXT.md` | nothing in `sim/` | sim |
