# Ascendant unit art — status

One row per Ascendant unit in `content/units/`. Status is the artist's own call; "in repo" says what is checked in under `art/`. Models live in Drive under `RTS Assets/art/export/ASCENDANT/<BRANCH>/<unit-id>/` (`docs/asset-storage.md`).

The two Drive columns were checked against the live folder on 2026-12-12. "Drive folder" is relative to `RTS Assets/art/export/ASCENDANT/`; every unit has its folder, and "empty" means nothing is in it yet. "Artist's file" is the file name exactly as it is in Drive, with its size. The files keep their upload names; none is named `<unit-id>.glb` yet.

| Unit | Built from | Tier | Role | Art status | Drive folder | Artist's file in Drive | In repo |
|---|---|---|---|---|---|---|---|
| Adept | Manifold | 1 | Basic infantry | Exported | `INFANTRY/adept/` (empty) | — | `export/adept/` |
| Weaver | Manifold | 1 | Engineer | Done | `INFANTRY/weaver/` | `Weaver (1).glb` (17.7 MB) | — |
| Disruptor | Manifold | 2 | Anti-armor infantry | Model in Drive | `INFANTRY/disruptor/` | `Disrupt our 1.glb` (160.1 MB) | — |
| Resonator | Manifold | 2 | Splash-damage infantry | To do | `INFANTRY/resonator/` (empty) | — | — |
| Skyward | Manifold | 2 | Anti-air infantry | Model in Drive | `INFANTRY/skyward/` | `Ascendant AA.glb` (21.3 MB) | — |
| Seer | Manifold | 2 | Sniper | Model in Drive | `INFANTRY/seer/` | `Ascendant sniper.glb` (25.4 MB) | — |
| Mindbender | Manifold | 2 | Infiltrator (mind control) | Done | `INFANTRY/mindbender/` | `Mind Bender (2).glb` (20.5 MB) | — |
| Oracle | Manifold | 3 | Commando | Model in Drive | `INFANTRY/oracle/` | `Ascedant comando.glb` (26.2 MB) | — |
| Glaive | Forge | 1 | Main battle tank (hover) | Model in Drive, unfiled | `VEHICLES/glaive/` (empty) | `the glaive 3d model.glb` (150.1 MB), loose in `VEHICLES/` | `work/glaive/` |
| Skimmer | Forge | 1 | Hover scout | To do | `VEHICLES/skimmer/` (empty) | — | — |
| Seed Core | Forge | 1 | MCV | Exported | `VEHICLES/seed-core/` (empty) | — | `export/seed-core/` |
| Anchor | Forge | 2 | Shield support | Model in Drive, unfiled | `VEHICLES/anchor/` (empty) | `Anchor.glb` (147.6 MB), loose in `VEHICLES/` | — |
| Lance Platform | Forge | 2 | Light anti-tank | To do | `VEHICLES/lance-platform/` (empty) | — | — |
| Monolith | Forge | 3 | Super-heavy | To do | `VEHICLES/monolith/` (empty) | — | — |
| Rift Lance | Forge | 3 | Artillery | Model in Drive, unfiled | `VEHICLES/rift-lance/` (empty) | `rift lance 3d model.glb` (155.5 MB) and `rift lance 3d model (1).glb` (155.5 MB), both loose in `VEHICLES/` | — |
| Cultivator | Wellspring | 1 | Harvester | To do | `VEHICLES/cultivator/` (empty) | — | — |
| Eye | Aerie | 2 | Air scout | To do | `AIR FORCE/eye/` (empty) | — | — |
| Wraith | Aerie | 2 | Gunship | In progress | `AIR FORCE/wraith/` (empty) | — | `work/wraith/` |
| Singularity | Aerie | 3 | Bomber | To do | `AIR FORCE/singularity/` (empty) | — | — |
| Ripple | Tidal Forge | 1 | Corvette (cloaked, hover) | To do | `NAVY/ripple/` (empty) | — | — |
| Sever-class | Tidal Forge | 2 | Destroyer (amphibious) | To do | `NAVY/sever/` (empty) | — | — |
| Warden | Tidal Forge | 2 | AA cruiser (shields ships) | To do | `NAVY/warden/` (empty) | — | — |
| Nest | Tidal Forge | 3 | Carrier | To do | `NAVY/nest/` (empty) | — | — |
| Nest Drone | Nest | 3 | Carrier aircraft | To do | `AIR FORCE/nest-drone/` (empty) | — | — |
| Rift Hull | Tidal Forge | 3 | Bombardment ship | To do | `NAVY/rift-hull/` (empty) | — | — |

## Files not yet matched to a unit

Two more of the artist's files sit loose in `VEHICLES/`. Their names do not say which unit they are, so they are not in the table until the artist confirms.

| File | Size |
|---|---|
| `energy shield 3d model.glb` | 153.8 MB |
| `ANti-tank.glb` | 20.2 MB |

## Script-built prototypes

Adept, Seed Core, Glaive and Wraith also have a script-built prototype GLB of about 0.1 MB each in the flat `RTS Assets/art/export/<unit-id>/` folders from the 2026-12-08 migration, built by `art/work/<unit-id>/build_<unit-id>.py`. Those are separate from the artist's models listed above.
