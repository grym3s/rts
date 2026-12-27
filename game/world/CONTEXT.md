# game/world — scenario loading and terrain presentation

Owns: the scenario/typed-map loader, the 3D terrain/vein/bridge visuals, and the read-only
world state accessors shared by game/orders/, game/render/ and game/ui/.
Reads: `content/scenarios/`, `content/maps/`, `SimWorld` state (read-only), `BridgeStore`,
`EconomyStore`. Writes: nothing in sim/ — this area only reads sim state and emits nothing.
Writes to the sim: none. Commands are emitted by game/orders/ only.
Tests: `make godot-test` (headless import + run + `SMOKE PASS`).
Do NOT: put game rules here; mutate sim state; reference Godot types from sim/.

Areas: `ScenarioLoader.cs` (typed scenario + map loader), `Terrain3DBuilder.cs` (Terrain3D heightfield ground — land flat at 0, cliffs raised, water/bridge beds sunk — built from `GameMap` tiles at one vertex per cell; the map's 3D ground), `TerrainBuilder.cs` (water surface plane + bridge decks, rebuilt on bridge collapse/repair), `VeinVisuals.cs` (crystal blocks shrinking as pools deplete), `BridgeVisuals.cs` (bridge HP/collapsed state + bridge hut markers), `WorldState.cs` (read-only accessors), `MatchSetup.cs` (the skirmish screen's choices turned into scenario data).
