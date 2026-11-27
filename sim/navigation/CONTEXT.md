# sim/navigation — get units from A to B without walking through each other

Owns: grid A* (8-dir, octile heuristic, no corner cutting), local separation, movement integration + wall slide.
T25: paths are planned per the unit's `MovementDomain` — passability comes from `GameMap.IsPassable(cx,cy,domain)` (land=land+bridge; naval=water+bridge; air=any in-bounds; hover/amphibious=everything but cliff). Buildings block land/hover/amphibious movement only. Separation is per medium: air never separates from anything; a ship under a bridge does not touch a truck on the bridge (naval vs land); naval vs hover/amphibious and all same-medium pairs separate.
Buildings (T31): footprint cells are unwalkable like cliffs. A goal inside a footprint (attack or
move onto a building) is swapped for the nearest open cell around it, closest to the start; the
path then ends at that cell's centre. A path planned before `GameMap.StructureEpoch` changed is
dropped and re-planned only if a remaining waypoint now sits in a footprint.
Reads: world grid (../world), unit positions (../world), orders (../orders).
Writes: unit positions/velocities only. Never health, never orders (order removal on arrival/unreachable is the one exception, by contract).
Runs at: tick step 3 (see ../CONTEXT.md). Plan budget: ≤25 A* runs/tick, spawn order.
Tests: `../tests/NavigationTests.cs`, `../tests/FootprintTests.cs`, `../tests/DomainTests.cs`; golden replay `content/scenarios/chokepoint-30.json`.
Do NOT touch from here: combat, presentation.
Change impact: see `map/effects/CONTEXT.md#navigation` — every change breaks golden hashes.
Known limits / leftover / ghost (2026-09-13): per-unit A* only — **flow fields are the known next step** if the 500-unit bench degrades; separation is pairwise O(n²) (`ponytail: fine to ~1k units; spatial hash if bench says so`); no formations by design (arrive-and-spread).
