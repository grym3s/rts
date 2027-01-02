# game/assets — Godot-imported runtime resources only

Owns: nothing authored. Copies of prototype or approved animated 3D GLB exports from `art/export/<asset-id>/` that the game consumes, plus Godot's generated `.import` sidecars. Prototype status must remain explicit in the source manifest until visual and faction review are complete.
Reads: `art/export/`, `art/CONTEXT.md` (provenance).
Writes: nothing else. Sources live under `art/`; this folder is disposable from art exports.
Tests: `make godot-test` (import + headless run + smoke). `make check` enforces this CONTEXT.md.
Do NOT: store the only copy of a source model here; import anything not approved in `art/export/`; reference these assets from `sim/`.
Change impact: `game/render/CONTEXT.md` when a renderer starts consuming an asset; `docs/asset-pipeline.md` step 5.
Known limits (2026-12-27): git holds no models; Drive holds 82 (`docs/asset-storage.md`). The first set is the 15 Wave C1+C2 rigged and animated GLBs (`adept`, `bastion-gunship`, `bulwark`, `coalition-construction-yard`, `coalition-guard-turret`, `coalition-refinery`, `collector`, `conscript`, `engineer`, `foundry-crawler`, `gunboat`, `lancer-mbt`, `mobile-command`, `rifleman`, `seed-core`) with `Skeleton3D` rigs and `idle`/`move`/`fire` clips; unmatched catalog entries fall back via `ModelRegistry` or render as batched proxy meshes.
