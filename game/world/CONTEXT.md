# game/world — scenario loading and terrain presentation

Owns: the scenario/typed-map loader, the 3D terrain/vein/bridge visuals, and the read-only
world state accessors shared by game/orders/, game/render/ and game/ui/.
Reads: `content/scenarios/`, `content/maps/`, `SimWorld` state (read-only), `BridgeStore`,
`EconomyStore`. Writes: nothing in sim/ — this area only reads sim state and emits nothing.
Writes to the sim: none. Commands are emitted by game/orders/ only.
Tests: `make godot-test` (headless import + run + `SMOKE PASS`).
Do NOT: put game rules here; mutate sim state; reference Godot types from sim/.

Areas: `ScenarioLoader.cs` (typed scenario + map loader), `Terrain3DBuilder.cs` (0.5m sub-cell Terrain3D heightfield ground — playable land flush at 0, terraced coastal cliffs, smooth organic sandy beaches, 512px procedural Voronoi PBR textures, automatic tactical dirt-road painting, triplanar cliffs, dual-scaling, and biome color maps), `WorldPropsBuilder.cs` (deterministic GPU-instanced MultiMeshInstance3D coastal boulders, pines, scrub bushes, and grass tufts placed clear of playable lanes/bases), `TerrainBuilder.cs` (animated depth-tinted coastal ocean water shader with shoreline foam + 3D concrete/curb/pier bridge decks rebuilt on collapse/repair), `VeinVisuals.cs` (faceted glowing crystal cluster outcrops anchored in rock mounds, shrinking as pools deplete), `OilRigVisuals.cs` (3D industrial offshore/inland oil derrick with animated pumpjack, faction-colored beacon/tanks, and 6m worldspace capture zone ring + live radial progress arc), `BridgeVisuals.cs` (bridge HP/collapsed state + bridge hut markers), `WorldState.cs` (read-only accessors), `MatchSetup.cs` (the skirmish screen's choices turned into scenario data).
