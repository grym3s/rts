# game/world — scenario loading and terrain presentation

Owns: the scenario/typed-map loader, the 3D terrain/vein/bridge visuals, and the read-only
world state accessors shared by game/orders/, game/render/ and game/ui/.
Reads: `content/scenarios/`, `content/maps/` (rows + `features`, for roads and tree clearance),
`SimWorld` state (read-only), `GameMap` footprints (`StructureEpoch`), `BridgeStore`, `EconomyStore`,
and the fog texture from game/render/ `FogOfWarOverlay.FogTexture` (raised terrain darkens with fog). Writes: nothing in sim/ — this area only reads sim state and emits nothing.
Writes to the sim: none. Commands are emitted by game/orders/ only.
Tests: `make godot-test` (headless import + run + `SMOKE PASS`).
Do NOT: put game rules here; mutate sim state; reference Godot types from sim/.

Areas: `ScenarioLoader.cs` (typed scenario + map loader), `TerrainBuilder.cs` (one ground plane driven by a per-cell data texture — shore distance, water depth,
cliff proximity, building pads — plus cliff ridges (one smooth heightfield from a blurred, supersampled cliff mask, built once) and bridge/causeway deck ribbons; rebaked on
`StructureEpoch` / bridge state change, never per frame), `TerrainShaders.cs` (ground: grass + hill shading,
sand band, depth-tinted animated water + foam, roads, pads; cliff rock flanks + grassy crests by slope; deck asphalt; trees),
`TreeScatter.cs` (seeded MultiMesh tree clumps, hidden under building footprints), `VeinVisuals.cs` (crystal blocks shrinking as pools deplete), `BridgeVisuals.cs` (bridge HP/collapsed state + bridge hut markers), `WorldState.cs` (read-only accessors).

Look: Bastion art (`hud_world_placeholder.jpg`, `tripoint_map.jpg` on the UI prototype branch). Trees are
cosmetic only (no sim footprint); cliff ridge shape is visual only (passability stays per cell). Budget: terrain CPU cost ~0 per frame; one draw each for ground, cliffs,
decks and trees.
