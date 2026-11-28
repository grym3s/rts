# sim/world — the playfield and its roster

Owns: `GameMap` (square cell grid; cell (cx,cy) spans [cx,cx+1]²; T25 typed terrain per cell via `SetTile`/`SetTileRect` — `TileType.Land|Water|Cliff|Bridge`, legacy `Block`/`BlockRect` set cliffs; `IsTerrainPassable(cx,cy,domain)` = terrain only per domain (land=land+bridge, naval=water+bridge, air=any in-bounds, hover/amphibious=everything but cliff); `IsPassable(cx,cy,domain)` = terrain + buildings (buildings block land/hover/amphibious; naval and air ignore them); `IsBlocked` = cliff; `IsWalkable` = land or bridge terrain and no building (land-domain legacy); `IsTerrainWalkable` = land or bridge, terrain only; building footprint layer T31: `StructureAt`, `StructureEpoch` bumps on every place/release, not hashed; T33 resource cells: `MarkResource` per vein, walkable but `CanOccupy` refuses them), `UnitStore` + `Unit` (positions, velocity, speed, radius; T25 `Domain` and `Targets` from the unit profile).
Reads: scenario data (via tools/scenario). Writes: its own structures only.
Runs at: created before the first tick; mutated by `sim/orders` + `sim/navigation` during a tick.
Tests: `../tests/NavigationTests.cs`, `../tests/FootprintTests.cs`, `../tests/DomainTests.cs`.
Do NOT: hold orders (that is `../orders`), pathfinding (`../navigation`), combat target/cooldown state (that is `../combat`).
Change impact: grid geometry or unit fields change scenario hashes — `map/effects/CONTEXT.md`.
