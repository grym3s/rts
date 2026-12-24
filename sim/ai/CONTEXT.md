# sim/ai — the computer opponent

Owns: `AiPlayers` / `AiBrain` — for each faction listed in a scenario's `ai`, decides Commands from the current state once a second (deploy, build order, harvest, train, attack waves, defend), deterministically: no RNG beyond `SimWorld.Rng`, no floats, store order. It plays through the same Commands a player sends, so it can't cheat the rules.
Reads: the match world (units, economy, power, catalogs, map) — read-only.
Writes: Commands only, through `SimWorld.InputSources` (joined to the tick's input before due commands are picked).
Runs at: the start of every step, before tick step 1.
Tests: `sim/tests/AiTests.cs`; `make test`.
Do NOT: mutate state directly; read wall-clock time; know anything the rules don't give a player (it does see the whole map: no fog in the sim).
Change impact: `map/effects/CONTEXT.md` (commands)
Plans (`AiPlan`, tuning): Coalition `balanced` (first wave 12, at most one unarmed Marking unit per 8), Hegemony `tanks` (war factory paid first, infantry only with 300 to spare, 3 heavies per other unit), Ascendant one of `armour`, `turtle`, `rush`, `air`, drawn once per match from `SimWorld.Rng`. The draw follows the scenario `seed`: whoever starts a skirmish must pass a new seed each match, or Ascendant plays the same plan every time.
State: each brain's `Waves` count and Ascendant's plan are mixed into the world hash (`AiPlayers.Hash`; nothing without computer players, so scripted hashes are untouched).
Behaviour: deploy the MCV; one building at a time from its plan's build order (power first when it would go negative; refineries beside the nearest ore; defenses toward the base's way out, everything else at the back of the base first (`FindWayOut`: the road from the map centre, 18 steps short of the yard)), then extra factories when rich; idle harvesters sent to the nearest live vein; queues kept topped up (armed units, carriers, shield and Marking support); army gathers toward the way out and attack-moves the nearest enemy building once the wave (the plan's first wave, +3 a wave, cap 24) is gathered; visible enemies near its base pull idle army home; a charged superweapon fires at the costliest enemy building.
Known limits (2026-11-28): one plan per side (Ascendant four), fixed for the match, simple wave timing, no micro beyond attack-move, no transports / teleports / abilities beyond what units do on their own.
