# sim/economy — credits, harvest loop, (later: power, production)

Owns: credit balances per faction (start 5000), vein pools (finite; size per scenario), refinery registry
(legacy scenario drop-off points; T33: refinery *buildings* are drop-offs too, read from UnitStore), harvester load/carry state transitions on `Unit`.
Reads: `world/UnitStore` (Harvest units), orders dictionary (issues deposit/fill MoveOrders), `content/units` role flags.
Writes: `EconomyStore` state; MoveOrders via the shared orders dict; `Unit.Load/Carrying/HomeVein`. Nothing else.
Runs at: tick step 2 (after commands, before navigation) — `../CONTEXT.md`.
Numbers: canon lives ONLY in `docs/factions/economy.md`; this folder cites, never restates.
Integer credits only — no fixed-point needed (every canon quantity is whole).
Tests: `sim/tests/EconomyTests.cs`, `make test`. Ported semantics: `tools/refmodel_economy.py` (D-001).
Do NOT: own buildings (sim/production places and completes them), power, production queues, or harvester pathing decisions — issue orders, navigation walks.
T33 (with `map` + `isRefinery` passed to IncomeStep/DepositStep, as both hosts do): a carrying
harvester heads for the nearest drop-off of its faction (scenario points first on ties, then
completed live refinery buildings in roster order; a dead refinery simply drops out, so harvesters
re-route); at a building it deposits once its cell touches the footprint (Chebyshev 1). An idle
empty harvester with no vein in FillRadius walks to its home vein while it lasts, else the
nearest live vein within `SeekRadius` = 12 cells; nothing in reach and a partial load: it goes to
unload. No refinery anywhere: it holds its load. Refinery = a building some harvester is
`builtFrom` (`UnitCatalog.IsRefinery`). Tests: `sim/tests/RefineryTests.cs`.
Load and fill speed are per harvester (`CapacityOf`, `RateOf`): content `verbs.harvestLoad` / `harvestRate`,
else the baseline constants. The Cultivator is the only one that differs. Test:
`AbilityTests.Each_harvester_fills_to_its_own_load_at_its_own_speed`.
A `NeverDepletes` harvester (Cultivator) drains a vein only to a pool of 1; there it is worn and the
Cultivator rests one tick in `WornFieldRest`. Test: `AbilityTests.A_cultivator_wears_its_field_down_but_never_dry`.
T38: `HarvestCommand` (passed to IncomeStep as `due`, applied first) makes a vein the home of your
live harvesters; empty or part-filled ones walk there, carrying ones deliver first and return to it.
A harvester walking to a live home vein fills only there, never at a vein it passes. Dry or unknown
veins and units that are not your harvesters are ignored. Tests: `sim/tests/RefineryTests.cs` (T38 section).
T27: three balances (`EconomyStore.FactionCount`: coalition 0, hegemony 1, ascendant 2). Factions 0 and 1 always
mix into the hash; ascendant only once its balance moves, so two-faction worlds keep their pins.
T28 oil drip (`DripStep`, step 2 after IncomeStep, reference Part 6.7): once a second each
finished, owned building with an `oilIncome` (content `verbs.oilIncome`, credits/s: the Oil Derrick
5, our tuning toward canon's 4-6 min payback) pays its owner; per owner the 1st pays 100%, the 2nd
70%, the rest 50% (floor; canon diminishing returns). Neutral derricks pay nobody. Tests:
`sim/tests/CaptureTests.cs`.
Known limits (2026-11-25): scenario refinery points remain for the old goldens (economy-2h);
fill/deposit radii are tuning constants; SpendCommand fails silently by design (atomic, no events yet).
