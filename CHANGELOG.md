# Changelog — Bastion UI, Terrain Overhaul, Gameplay Fixes & Interim PBR Model Pack

Branch: `playtest/bastion-ui-plus-perf65` (built on `main` + Bastion UI `59e3baa` + PR #65 `59809b2`)

---

## Visuals, Terrain, Bridges, Water & Props

- **Terrain3D & Elevation Overhaul (`8188881`, `1df919b`, `70bff47`, `947e54d`, `eefa985`):**
  - Replaced blocky low-poly terrain with smooth `0.33m`-sampled curved coastal bluffs, `WaterLevel = -3.40m`, seabed `-7.80m`, cliffs `+5.20m`, ACES sky lighting, depth-projected fog, and smooth isotropic Perlin ocean waves with shoreline foam and sun glare (`95acc90`, `dc9ae89`).
  - Added connected A\* dirt road networks, dark evergreen conifers, choke-aware rock/tree exclusions, and sharp flat-faceted crystalline mineral outcrops (`VeinVisuals.cs`).
  - Fixed inverted prop winding and aligned Terrain3D land boundaries symmetrically with `GameMap`.
- **High-Clearance Bridges & Expanded Center Harbor (`dc9ae89`, `35680de`, `a0ba00d`, `eefa985`, `e00ad57`):**
  - Upgraded outer and inner bridges to Warren-truss and bowstring steel structures with naval ship clearance underneath, properly oriented rim bridges, and wider central plazas for heavy tanks.
  - Expanded Tri-Point Classic's center island into a 3-fold-symmetric ring with a `~13.7m` open turquoise inner harbor around the Oil Rig and added sloped ribbed-concrete naval landing ramps along coastal approaches.
- **Tri-Point Archipelago Map & Skirmish Selector (`211db5f`, `35680de`):**
  - Added the `tri-point-archipelago` map and wired the Skirmish map selector with **Tri-Point Classic** as the default first choice.
- **Procedural PBR Oil Rig (`652af5f`, `006c208`):**
  - Built a detailed Hegemony-quality weathered riveted steel Oil Rig (`OilRigVisuals.cs`) with helipad, crane, animated pumpjack/hoist/radar, shader flame flare, smoke, and live team capture zone ring.
- **3D Health Bar Fix & Building GLB Rendering (`96a4bae`, `a53cb7c`):**
  - Fixed `Batch` in `RenderBatches.cs` missing `MaterialOverride` (which caused MultiMesh health bars, selection rings, and markers to render as solid white boxes) and eliminated Z-fighting between `_hpBack` and `_hpFill`, scaling building health bars to footprint size.
  - Fixed `UnitRenderer.cs` so every visible building with a resolved GLB always renders its 3D model instead of falling back to cubes when >48 entities are on the map; raised the frustum-prioritized mobile unit pool from `48` → `160`.

---

## Models & Asset Pipeline

- **Local Override Model Pack (`8f4134a`, `7d50b3b`):**
  - Loaded `models-local.pck` with `replaceFiles: true` before `models.pck` so local HQ and forged models cleanly override bundled low-poly placeholders.
  - Cleaned the Ascendant `seed-core` Tripo GLB (removed smaller duplicate vehicle, extra drones, and floating blue cubes; oriented nose-forward).
- **84 Multi-Part PBR Procedural GLBs Packed in `models-local.pck` (102 total assets with 18 preserved Tripo HQ GLBs):**
  - Forged multi-part PBR GLBs with embedded albedo/normal/roughness-metallic textures and animated `Turret` / `Barrel` / `Rotor` child parts for all 30 Hegemony units, 3 missing Hegemony buildings (`hegemony-artillery-tower`, `hegemony-repair-tower`, `hegemony-watchtower`), all 31 Coalition units, all 16 Coalition buildings, 3 Ascendant buildings (`ascendant-nexus`, `ascendant-ascendancy`, `ascendant-sensor-tower`), and `neutral-seam-radar`.

---

## Gameplay, Combat, Production & Rules

- **Three Faction Lookout Towers (`b4f536e`):**
  - Added **Watchtower** (`hegemony-watchtower`), **Spotter Post** (`coalition-spotter-post`), and **Sensor Tower** (`ascendant-sensor-tower`) — cheap (`150` credits, `6s`, `-5` power, `2×2`, forward perimeter reach), unarmed structures providing 22-cell Seam Radar line of sight and `lowPriority` enemy auto-targeting.
- **5-Minute No-Construction-Yard Defeat Countdown (`96a4bae`):**
  - When a faction loses its Construction Yard and has neither an MCV nor a factory able to build one (`coalition-vehicle-bay`, `hegemony-war-factory`, `ascendant-forge`), a 5:00 elimination countdown starts (cancelling if construction capability returns).
  - On expiry, the faction is eliminated and all of its remaining units and buildings are removed from the match (captured neutral landmarks revert to Neutral).
- **Paid Building Self-Repair (`96a4bae`):**
  - Added `RepairBuildingCommand` and `BuildingState.SelfRepairing` so players can repair damaged friendly buildings directly over time for credits (50% building cost per 100% HP).
- **Instant Building Selling & Power/Refund Fix (`3395896`, `a394bb9`):**
  - Made selling instant with immediate 50% HP-scaled credit refund, immediate power drop across all factions (including Ascendant), immediate footprint release, and alive garrison ejection (no false "building lost" alert).
- **Superweapon Limit 1 (`3395896`):**
  - Enforced `PlaceVerdict.Limit` so each faction can build at most one superweapon at a time.
- **Combat, Bunkers, Cliffs, Naval & Bridges (`c056bbb`, `b7ab16f`, `33e845f`):**
  - Fixed unarmed building fog-of-war sight (`BuildingCatalog.DefaultSight`).
  - Fixed bunker right-click boarding, hidden passenger rendering, shooting out from bunkers, Sapper blast leak, and alive passenger ejection on bunker destruction.
  - Added single-passenger `UnloadCommand(..., EntityId? Passenger)`.
  - Added deterministic cliff line-of-sight blocking (`CombatSystem.HasLineOfSight`) and AI fog/vision checks so enemy snipers cannot fire through cliffs or fog.
  - Separated `Naval` movement under bridges from `Land` above (`NavigationSystem.cs`) so ships no longer enter land; placed water-standing buildings (`Shipyard`, `Tidal Forge`, `Sea Platform`, `Drift Platform`) flush at `WaterLevel`.
  - Fixed AA/Flak tracers and explosions to render at `AirAltitude`.
  - Plain right-click on intact bridges now moves across them (`Ctrl+RMB` attacks, Engineers repair damaged bridges); replaced the giant orange bridge AABB box with a compact floating HP bar.

---

## Bastion HUD & Controls

- **Bastion UI Integration + PR #65 Performance Merge (`3781cba`, `59809b2`, `59e3baa`):**
  - Connected the Bastion Main Menu, Skirmish Setup, and Match HUD with PR #65's 60 FPS frame pacing, texture minimap, bulk fog upload, and O(1) `CanReach`.
- **Interactive Building & Unit Controls (`c056bbb`, `4073f6e`, `38cb0da`, `b7ab16f`):**
  - Added interactive **Garrison / Cargo Slot UI** (click a slot to unload one unit, or Unload All).
  - Added **Unit Stance** (`Aggressive`, `Guard`, `Hold Position`, `Hold Fire`) and **Formation Spacing** (`Tight`, `Normal`, `Spread`) controls.
  - Added **in-selection build buttons** when selecting any finished production/tech/construction building.
  - Added **3D waypoint lines** for selected units and **3D rally beacon lines** for selected buildings.
- **Superweapon HUD, Click-to-Jump Alerts, Repair Mode & Countdown Banner (`3395896`, `96a4bae`):**
  - Added an always-visible top-right **Superweapon Charge & Fire Banner** plus 3D pulsing blast-radius ring (now also rendered for enemy launches in fog).
  - Made superweapon launch and under-attack notifications/alerts **click-to-jump** directly to the strike or attack position.
  - Wired sidebar **Repair**, **Sell**, and **Power** click-mode tools with live tooltips, 3D pulsing emerald repair ring + floating rotating `+` cross, and HUD `REPAIRING` status.
  - Added top-center **5-minute no-yard countdown banners** for both local and enemy factions.

---

## Verification

- `dotnet build RTS.sln -warnaserror` — 0 warnings, 0 errors
- `dotnet test sim/tests/Sim.Tests.csproj` — **382 / 382 passed**
- Golden deterministic replays — verified (with `tri-point-skirmish.json` re-pinned for expanded center harbor terrain)
- `godot --path game --headless res://render/selftest.tscn` — `RENDER_CHECK PASS`
- Windows release export `rts.exe --headless -- --smoke` — `SMOKE PASS tick 0->900`
