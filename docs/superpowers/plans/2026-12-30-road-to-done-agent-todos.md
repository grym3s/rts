# Road to Done — Master Agent TODO & Handoff Playbook

> **Plan Date:** 2026-12-30 (`main` @ `60dd294`, verified against open CI-green **PR #66** `playtest/bastion-ui-plus-perf65` and held **PR #64** `ascendant-animation-batch-wave1`; **PR #65** closed as superseded by PR #66).
> **Live Task Status:** Tracked exclusively in **GitHub Issues (`#68`–`#77`) and PRs** per `AGENTS.md` and `docs/workflow.md`. This document is the dated implementation brief & architectural handoff reference—do not store or edit live task status here.

---

## How Agents Should Use This Document

1. **Check Step 0 first (`TODO-00`, Issue #68).** Wait until **PR #66** (`playtest/bastion-ui-plus-perf65`) is merged into `main` before branching Wave 1 feature work—PR #66 lands Bastion UI, PR #65 performance fixes, Terrain3D/Oil Rig overhaul, and 382 sim tests across 130 files.
2. **Claim an open GitHub Issue (`#68`–`#77`)**, create the suggested branch off up-to-date `main`, and read every file listed under **Read First** before editing code.
3. **Respect the ownership matrix and shared integration seams.** Edit only files under **Owned Files**, stay strictly out of **Do Not Touch**, and follow the shared-seam sequencing rules below so parallel PRs merge cleanly.
4. **Track progress on GitHub Issues & PRs** (link `Closes #<issue>` in your PR description, and update `docs/current-state.md` if major capabilities changed; agents open PRs and humans merge per `docs/workflow.md`).

### Non-Negotiable Repo Guardrails (`AGENTS.md` & `docs/workflow.md`)

- `sim/` **never** references Godot, Unity, or any engine, and **never** uses runtime `float`/`double` (`_scripts/check.sh` enforces both). Use `int`, `long`, `Fix64`, and `sim/core/Rng`.
- Presentation (`game/`) mutates simulation state **only** through tick-stamped `Command`s (`sim/core/Commands.cs`).
- Update `CONTEXT.md` for any working folder whose boundary you change. Any new working folder (`sim/<name>/`, `game/<name>/`, `content/<name>/`) **must** have a `CONTEXT.md` copied from `_templates/folder-CONTEXT.md`.
- **Golden replay invariance:** All 10 existing CI golden scenario hashes in `.github/workflows/ci.yml` must remain bit-for-bit identical for default skirmish settings.
- **Asset storage (`docs/asset-storage.md`):** **Never** commit `.glb` or `.blend` binaries to GitHub. Binaries live exclusively on Google Drive (`RTS Assets/game/assets/<id>/<id>.glb`); git holds manifests, scripts, and `tools/test-build/kit/{models,missing}.json`.
- **Branch safety (`AGENTS.md`):** Never delete any remote or local-tracking branch, never close someone else's PR, and never force-push `main` or branches you did not create.
- **Validation gate before opening any PR:** Run `make check test host-test`, `dotnet format RTS.sln --verify-no-changes`, and (for `game/` changes) `make godot-test`.

---

## Master Queue & Parallel Dispatch Plan

### Execution Waves

- **Wave 0 (Prerequisite — Sequential):** `TODO-00` (#68) — Approve & squash-merge PR #66 and PR #67 into `main` (hold PR #64 — superseded for `seer`/`sever`/`warden` by HQ animated GLBs in PR #66).
- **Wave 1 (Parallel tracks off updated `main`, isolated in dedicated folders with narrow integration seams listed below):**
  - **1A:** `TODO-02` (#70) — Skirmish Rules, AI Difficulty, Teams, Options & Unit Codex (`sim/match/MatchRules.cs`, `sim/ai/`, `game/ui/bastion/{skirmish,options,codex}/`)
  - **1B:** `TODO-03` (#71) — Deterministic Procedural Map Generator (`sim/mapgen/`, `game/world/ScenarioLoader.cs`)
  - **1C:** `TODO-04` (#72) — Animation Runtime Upgrade & Blender 5.3 HQ Rigging Pipeline (`game/render/{UnitRenderer,CombatFeedback,RenderSelfTest}.cs`, `art/`)
  - **1D:** `TODO-05` (#73) — Lockstep Multiplayer Networking & Lobby (`game/net/`, `game/ui/bastion/multiplayer/`, `game/Main.cs` `ITurnDriver`)
  - **1E:** `TODO-06` (#74) — Story Missions & 3-Faction Campaign System (`sim/campaign/`, `content/campaigns/`, `game/ui/bastion/campaign/`)
  - **1F (Local PC / Art):** `TODO-07` (#75) — Swap 17 Ascendant HQ Buildings + 3 Missing Units (Drive + `art/work/` + `tools/test-build/kit/`)
  - **1G (Local GPU PC):** `TODO-01` (#69) — Live GPU `--fps-test 20`, HQ GLB Poly/Texture LOD Budget & T21 Playtest Sign-Off
- **Wave 2 (Unblocked once Tripo3D tokens arrive; interim PBR GLBs already playable via `models-local.pck`):**
  - `TODO-08` (#76) — Hegemony 17 Missing Units & 5 Remaining Buildings
  - `TODO-09` (#77) — Coalition 31 HQ Units & 16 HQ Buildings + Neutral Bridge Hut

### Shared Integration Seams & Merge Coordination

Core implementation folders (`sim/mapgen/`, `sim/campaign/`, `game/net/`, `game/ui/bastion/{options,codex,multiplayer,campaign}/`, `art/`) are completely disjoint across Wave 1. Five existing integration files are touched by more than one track; follow this single-primary-owner rule to avoid conflicts:

| Shared File | Primary Owner | Secondary Track & Sequencing Rule |
|---|---|---|
| `game/ui/bastion/skirmish/skirmish_setup.gd` & `match_config.gd` | **TODO-02** (#70) | **TODO-03** (#71) builds `sim/mapgen/` + `ScenarioLoader.cs` + `MapGenTests.cs` first, then wires the Procedural Map UI hook on top of `TODO-02` (or in a tiny follow-up PR once #70 merges). |
| `sim/setup/MatchWorld.cs` | **TODO-03** (#71) *(adds `FromGenerated`)* | **TODO-06** (#74) adds an opt-in `MissionSystem` hook in `FromScenario`; keep both edits strictly additive and rebase the second PR if the first merges first. |
| `game/Main.cs` | **TODO-05** (#73) *(adds `ITurnDriver`)* | **TODO-03** (#71) routes procedural loading through `ScenarioLoader.cs` rather than editing `Main.cs`. |
| `game/ui/bastion/main_menu/main_menu.gd` | **TODO-02** (#70) *(Options & Codex)* | **TODO-05** (#73, Multiplayer) and **TODO-06** (#74, Campaign) wire separate button handlers; rebase cleanly if another lands first. |
| `game/render/UnitRenderer.cs` | **TODO-04** (#72) *(animations)* | **TODO-01** (#69) keeps any Graphics Quality pool-cap setting in a separate config helper and applies the 1-line `MobilePoolCap` read after `TODO-04` lands. |

### Issue Index (Check Linked GitHub Issues for Live Status)

| ID | GitHub Issue | Task | Priority | Agent Fit | Suggested Branch |
|---|---|---|---|---|---|
| **TODO-00** | [#68](https://github.com/grym3s/rts/issues/68) | Merge PR #66 & PR #67 to `main` (Hold PR #64 — Superseded HQ Models) | P0 · Do First | Human / Release Agent | `main` (via GitHub PR merges) |
| **TODO-01** | [#69](https://github.com/grym3s/rts/issues/69) | Hardware 60 FPS Verification, HQ Model LOD Budget & T21 Sign-Off | P0 · Critical | Local GPU Agent + Human | `perf/hw-fps-gate-and-lod-budget` |
| **TODO-02** | [#70](https://github.com/grym3s/rts/issues/70) | Skirmish Rules, AI Difficulty, Teams, Options Screen & Unit Codex | P1 · High | Coding Agent (Wave 1A) | `feat/skirmish-rules-teams-options-codex` |
| **TODO-03** | [#71](https://github.com/grym3s/rts/issues/71) | Deterministic Procedural Map Generator (Skirmish & Multiplayer) | P1 · High | Coding Agent (Wave 1B) | `feat/procedural-mapgen` |
| **TODO-04** | [#72](https://github.com/grym3s/rts/issues/72) | Animation Runtime Upgrade & Blender 5.3 HQ Rigging Pipeline | P1 · High | Coding + Blender Agent (Wave 1C) | `feat/animation-runtime-and-hq-rig-kit` |
| **TODO-05** | [#73](https://github.com/grym3s/rts/issues/73) | Lockstep Multiplayer Networking & Match Lobby | P2 · Medium | Coding Agent (Wave 1D) | `feat/lockstep-multiplayer` |
| **TODO-06** | [#74](https://github.com/grym3s/rts/issues/74) | Story Missions & 3-Faction Campaign System | P2 · Medium | Coding + Content Agent (Wave 1E) | `feat/story-campaign-missions` |
| **TODO-07** | [#75](https://github.com/grym3s/rts/issues/75) | Swap All 17 Ascendant Buildings (+ 3 Missing Units) to HQ GLBs | P1 · High | Local Art Agent (Wave 1F) | `art/ascendant-hq-buildings` |
| **TODO-08** | [#76](https://github.com/grym3s/rts/issues/76) | *(Blocked: Tripo3D Tokens)* Finish 17 Hegemony HQ Units & 5 Remaining Buildings | P1 · High | Tripo3D + Local Art Agent | `art/hegemony-hq-completion` |
| **TODO-09** | [#77](https://github.com/grym3s/rts/issues/77) | *(Blocked: Tripo3D Tokens)* Upgrade Coalition HQ Units (31) & Buildings (16) + Neutral Bridge Hut | P1 · High | Tripo3D + Local Art Agent | `art/coalition-hq-completion` |

*(For workstreams already completed on PR #66 — Terrain3D/Map/Oil Rig overhaul, Bastion UI core flow, and PR #65 perf code fixes — see [Completed on PR #66](#completed-on-pr-66-reference-only--do-not-redo).)*

---

## Verified 3D Asset & Roster Snapshot (PR #66, 2026-12-30)

Roster expanded in PR #66 to **142 total catalog entities** (**86 units + 56 buildings**, including `fixer` and 5 new faction lookout/artillery/repair towers):

- **In Google Drive `tools/test-build/kit/models.json`:** **81 catalog entities** (**63/86 units** + **18/56 buildings**), plus 1 extra non-catalog variant (`rifleman-v2`) = **82 rows** total in `models.json`.
- **Not in Drive `models.json`:** `142 − 81 = 61` catalog entities (**23 units + 38 buildings**):
  - **1 procedural structure complete in code:** `neutral-oil-derrick` (`OilRigVisuals.cs`, no Drive GLB required).
  - **60 catalog entities still need Drive GLBs** (`20` Ascendant + `22` Hegemony + `16` Coalition + `2` Neutral).
  - *Reconciliation with `tools/test-build/kit/missing.json`:* `missing.json` currently lists **58** rows because it still includes `neutral-oil-derrick` (`+1`) and does not yet list the 3 new PR #66 lookout towers (`ascendant-sensor-tower`, `coalition-spotter-post`, `hegemony-watchtower`, `−3`): `58 − 1 + 3 = 60`.
- **Interim coverage:** PR #66 bundles **84 interim multi-part PBR GLBs** inside `models-local.pck` (102 assets with 18 Tripo HQ GLBs) so every entity renders as a multi-part model while Tripo HQ meshes finish.

| Faction | Units in Drive | Missing Units (Drive) | Buildings in Drive | Missing Buildings (Drive) |
|---|---:|---|---:|---|
| **Ascendant** (42) | **22 / 25** | 3: `cultivator`, `monolith`, `nest-drone` | **0 / 17** | 17: all 17 (see `TODO-07`; 16 in `missing.json` + `ascendant-sensor-tower`) |
| **Hegemony** (50) | **13 / 30** | 17 (see `TODO-08`; interim PBR active) | **15 / 20** | 5: `hegemony-artillery-tower`, `hegemony-industrial-works`, `hegemony-repair-tower`, `hegemony-war-factory`, `hegemony-watchtower` *(4 in `missing.json` + `hegemony-watchtower`)* |
| **Coalition** (47) | **28 / 31** | 3: `fixer`, `skylift`, `spotter-drone` *(all 31 need HQ pass)* | **3 / 16** | 13 (see `TODO-09`; 12 in `missing.json` + `coalition-spotter-post`; 3 existing are procedural proto) |
| **Neutral** (3) | — | — | **0 / 3** | 2 needing Drive GLBs (`neutral-seam-radar`, `neutral-bridge-hut`); `neutral-oil-derrick` complete via `OilRigVisuals.cs` |
| **Total** (**142**) | **63 / 86** | **23 units** | **18 / 56** | **37 buildings needing Drive GLBs** (+ 1 procedural Oil Rig) = **60 Drive GLBs remaining** |

---

## Detailed Agent Handoff Briefs

---

### TODO-00 — Merge PR #66 & PR #67 to `main` (Hold PR #64 — Superseded HQ Models)

- **GitHub Issue:** [#68](https://github.com/grym3s/rts/issues/68) | **Priority:** P0 · Do First | **Agent Fit:** Human / Release Agent (15 min)
- **Suggested Branch:** `main` (via GitHub PR merges) + `chore/post-pr66-current-state`
- **Parallel Safety:** **Prerequisite** — merge PR #66 & PR #67 before launching Wave 1 feature agents so every agent branches cleanly off PR #66.

#### Verified Current State & Evidence
- **PR #66** (`karthnal/playtest/bastion-ui-plus-perf65`): 130 files, +14,352 / −1,066 lines, CI green (`godot` + `sim`, **382/382** sim tests, `RENDER_CHECK PASS`, Windows `SMOKE PASS`). Already absorbs commit `59809b2` from PR #65.
- **PR #67** (`karthnal/docs/agent-todos-road-to-done`): CI green; adds this master Road-to-Done agent TODO & handoff playbook.
- **PR #65** (`karthnal/perf/smooth-60fps-frame-pacing`): **Closed** by owner (`karthnal`) as superseded by PR #66.
- **PR #64** (`grym3s/ascendant-animation-batch-wave1`): **Do NOT merge as-is.** Contains procedural low-poly prototype build scripts (`build_seer.py`, `build_sever.py`, `build_warden.py`, `build_skimmer.py`, `build_resonator.py`), whereas `seer` (25.2 MB), `sever` (137.3 MB), and `warden` (141.6 MB) already have HQ animated Tripo3D GLBs wired in PR #66's `models.json`. Merging PR #64 as-is risks `art/build-asset.sh` regenerating and overwriting HQ models with old low-poly prototypes.

#### Objective
Get approving review from `grym3s` and squash-merge **PR #66** and **PR #67** onto `main` via GitHub (leaving PR #64 for `grym3s` to close or trim), then refresh the `docs/current-state.md` header.

#### Read First
- `AGENTS.md` (specifically *"Branches and other people's work"*)
- `docs/current-state.md` (on PR #66)
- `CHANGELOG.md` (on PR #66)

#### Owned Files
- `docs/current-state.md`

#### Do Not Touch
- **Do NOT approve or merge PR #64 as-is**, and do **not** close `grym3s`'s PR or delete `ascendant-animation-batch-wave1`.
- Do **not** force-push `main` or rebase PR #64 / PR #66.

#### Step-by-Step Implementation Plan
1. Confirm PR #66 and PR #67 checks are green (`gh pr checks 66 && gh pr checks 67`), and have a reviewer with write access (`grym3s`) approve and squash-merge **PR #66** and **PR #67** into `main` via GitHub.
2. Leave **PR #64** for `grym3s` to close as superseded or trim down to `resonator`/`skimmer` only.
3. Per `AGENTS.md` rule 5, run `git ls-remote --heads origin` after merging to verify no unexpected branch disappeared; restore any accidentally deleted branch immediately.
4. Open a small follow-up PR updating `docs/current-state.md` header from `claude/fervent-shannon-6pebu9 (not merged)` to `main` with current date and counts.

#### Checklist
- [x] PR #65 owner (`karthnal`) closed superseded PR #65 referencing PR #66.
- [x] Left heads-up note on PR #64 for `grym3s` noting `seer`/`sever`/`warden` now have HQ animated GLBs in PR #66.
- [ ] Approve & squash-merge **PR #66** into `main` via GitHub.
- [ ] Approve & squash-merge **PR #67** into `main` via GitHub.
- [ ] Update `docs/current-state.md` header and confirm `main` CI is green.

#### Acceptance Criteria & Verification
- [ ] `main` contains PR #66 (382+ sim tests, Bastion UI, Terrain3D/Oil Rig overhaul, PR #65 perf fixes) and PR #67 (agent TODO playbook).
- [ ] GitHub Actions CI on `main` is 100% green (`sim` + `godot`).
- [ ] `make check test host-test` passes locally on `main`.

---

### TODO-01 — Hardware 60 FPS Verification, HQ Model LOD Budget & T21 Sign-Off

- **GitHub Issue:** [#69](https://github.com/grym3s/rts/issues/69) | **Priority:** P0 · Critical | **Agent Fit:** Local PC Agent (`agy`) + Human Playtest
- **Suggested Branch:** `perf/hw-fps-gate-and-lod-budget`
- **Parallel Safety:** Safe in parallel after PR #66 — touches `art/optimize_hq_glbs.py`, a standalone quality-tier config helper, and `docs/t21-skirmish30-playtest.md` (coordinate any 1-line `MobilePoolCap` read in `UnitRenderer.cs` with `TODO-04`).

#### Verified Current State & Evidence
- Core frame-pacing fixes **landed** in PR #65 and were absorbed into PR #66: single-texture minimap, diffed HUD updates, bulk dirty Fog-of-War image upload, 3× audio replay fix, GLB view pooling + hysteresis, frustum-prioritized mobile GLB pool (`48 → 160`), buildings always rendering GLBs, and `O(1)` `GameMap.CanReach`.
- `docs/current-state.md` explicitly warns: *"If the full-size models run badly, what may be cut. Nothing has been shrunk."*
- `docs/t21-skirmish30-playtest.md` still records the older 2026-12-01 baseline (`54 fps avg / 34.5 ms p95` on `perf-500`) and needs post-PR #66 measurements against the Steam Hardware Survey average PC target (**1080p, 6–8 core CPU, 16 GB RAM, RTX 3060 / 4060 Laptop — smooth 60 FPS**).

#### Objective
Measure real GPU frame times on exported Windows/Linux release binaries with Drive + `models-local.pck` models loaded, enforce a triangle/texture/VRAM budget for Tripo HQ GLBs if `p95 > 14 ms` or VRAM exceeds 4 GB, wire a Graphics Quality preset hook for lower-tier GPUs (GTX 1650 / RTX 3050), and record T21 human fun-test results.

#### Read First
- `AGENTS.md`
- `docs/t21-skirmish30-playtest.md`
- `docs/current-state.md`
- `game/Main.cs`
- `game/render/UnitRenderer.cs`
- `game/render/ModelSizing.cs`

#### Owned Files
- `docs/t21-skirmish30-playtest.md`
- `art/optimize_hq_glbs.py` *(new Blender batch decimation/texture-cap script if needed)*
- `game/render/GraphicsQuality.cs` *(new quality-tier config helper; coordinate any 1-line `MobilePoolCap` read in `UnitRenderer.cs` with `TODO-04`)*

#### Do Not Touch
- `sim/` (do not change simulation rules or golden hashes).
- `game/world/Terrain3DBuilder.cs` (already overhauled in PR #66).
- `game/render/UnitRenderer.cs` while `TODO-04` (#72) is open (wait or coordinate).

#### Step-by-Step Implementation Plan
1. Run on a GPU machine with models synced (`tools/test-build/kit/setup-models.ps1` or `rclone copy "gdrive:RTS Assets/game/assets" game/assets/`).
2. Export release builds (`make export-windows` / `make export-linux`) and run:
   - `RTS_SCENARIO=tri-point-skirmish ./rts -- --fps-test 20`
   - `RTS_SCENARIO=perf-500 ./rts -- --fps-test 20`
3. Inspect `FPS_TEST` output: target `frame_ms_avg <= 12.0`, `frame_ms_p95 <= 14.0`, `frame_ms_p99 <= 16.6`, `hud_ms <= 0.5`, `renderer_ms <= 4.0`.
4. Run a GLB inventory pass across `game/assets/` checking triangle count, material count, and embedded texture dimensions. Flag any unit `> 8,000` tris, building `> 15,000` tris, or texture `> 1024×1024`.
5. If full-size Tripo HQ GLBs push `perf-500` p95 above `14 ms` or VRAM above `4 GB`, author `art/optimize_hq_glbs.py` (following `.agents/skills/blender-game-optimization`) targeting `<= 6k` tris/unit, `<= 12k` tris/building, `<= 1024px` textures while preserving `Turret`/`Barrel`/`Rotor` nodes, skinning, clips, and `team_accent` slots; re-validate via `art/validate_glb.py`.
6. Expose a clean quality-tier API (Shadow resolution / Terrain3D LOD / Mobile GLB pool cap `64 / 120 / 160`) consumable by the Options screen (`TODO-02`).
7. Record measured Release numbers, hardware specs, and the 6-pillar human fun-test checklist in `docs/t21-skirmish30-playtest.md`.

#### Checklist
- [x] Eliminate 2 Hz HUD/minimap hitches, 60k/tick Fog `SetPixel` calls, 3× audio replay, GLB pan thrash, and unreachable A* spikes *(landed in PR #65 & PR #66)*.
- [ ] Run `tri-point-skirmish` and `perf-500` with `-- --fps-test 20` on exported release binary with Drive + `models-local.pck` loaded.
- [ ] Audit triangle/texture/VRAM counts of all loaded Tripo HQ GLBs; add `art/optimize_hq_glbs.py` if any exceed budget.
- [ ] Add Graphics Quality tier hook (Shadows / Terrain3D LOD / Mobile GLB pool cap `64 / 120 / 160`).
- [ ] Record post-PR #66 hardware benchmarks & T21 6-pillar human playtest sign-off in `docs/t21-skirmish30-playtest.md`.

#### Acceptance Criteria & Verification
- [ ] `tri-point-skirmish` Release export locks 60 FPS (`p95 <= 14 ms`, `p99 <= 16.6 ms`) on RTX 3060 / 4060 class hardware.
- [ ] `perf-500` Release export sustains `>= 60 fps avg` and `p95 <= 16.6 ms`.
- [ ] `godot --path game --headless res://render/selftest.tscn` prints `RENDER_CHECK PASS`.
- [ ] `make check test host-test` passes.

---

### TODO-02 — Skirmish Rules, AI Difficulty, Teams, Options Screen & Unit Codex

- **GitHub Issue:** [#70](https://github.com/grym3s/rts/issues/70) | **Priority:** P1 · High | **Agent Fit:** Coding Agent (Wave 1A, 1–2 sessions)
- **Suggested Branch:** `feat/skirmish-rules-teams-options-codex`
- **Parallel Safety:** Safe in parallel after PR #66 — primary owner of `MatchRules`, `AiDifficulty`, `skirmish_setup.gd` / `match_config.gd`, Options screen, and Unit Codex screen.

#### Verified Current State & Evidence
- `docs/current-state.md` (PR #66): *"Easy and Hard, teams, and switching off bridges, naval units or superweapons are on the skirmish screen, greyed out. Unit Codex and Options on the main menu are not built. Coalition Intel meter not built."*
- `game/ui/bastion/skirmish/skirmish_setup.gd` (L395, L440, L599): AI Easy/Hard, Team dropdown, and rule toggles already exist in layout with `.disabled = true`.
- `game/ui/bastion/main_menu/main_menu.gd` (L180–181): Unit Codex and Options buttons exist and currently trigger "not built yet" toasts.
- `game/audio/RtsAudioController.cs`: Already exposes `SetBusLevel(bus, slider01)` and `SetBusMute` for Master / SFX / UI / Ambience.

#### Objective
Un-disable and wire Skirmish Setup rules (Easy/Normal/Hard AI, Teams/Alliances 1–3, toggleable Destructible Bridges, Naval Units, and Superweapons) end-to-end through `sim/` and `MatchSetup.cs`, and build the Bastion-styled **Options** screen (`user://settings.cfg`) and live data-driven **Unit Codex** screen.

#### Read First
- `AGENTS.md`
- `docs/current-state.md`
- `game/ui/bastion/skirmish/skirmish_setup.gd`
- `game/ui/bastion/match_config.gd`
- `game/ui/bastion/main_menu/main_menu.gd`
- `game/world/MatchSetup.cs`
- `sim/ai/CONTEXT.md`
- `sim/match/MatchSystem.cs`
- `sim/combat/CombatSystem.cs`
- `game/audio/RtsAudioController.cs`

#### Owned Files
- `sim/match/MatchRules.cs` *(new: `Teams`, `AllowSuperweapons`, `AllowNaval`, `DestructibleBridges`)*
- `sim/ai/AiPlayers.cs` *(add `AiDifficulty`: `Easy`, `Normal`, `Hard`; `Normal` must remain bit-identical)*
- `sim/match/MatchSystem.cs`, `sim/combat/CombatSystem.cs`, `sim/combat/CaptureSystem.cs`, `sim/production/ProductionSystem.cs` *(honor optional `MatchRules`; defaults = bit-identical)*
- `sim/ai/CONTEXT.md`, `sim/match/CONTEXT.md`, `game/ui/bastion/CONTEXT.md`
- `game/world/MatchSetup.cs`
- `game/ui/bastion/skirmish/skirmish_setup.gd`, `game/ui/bastion/match_config.gd` *(primary owner)*
- `game/ui/bastion/main_menu/main_menu.gd` *(wire Options & Unit Codex buttons)*
- `game/ui/bastion/options/` *(new Options screen + `user://settings.cfg` loader/saver)*
- `game/ui/bastion/codex/` *(new Unit Codex screen reading live JSONs + `DamageMatrix`)*
- `sim/tests/MatchTests.cs`, `sim/tests/AiTests.cs`

#### Do Not Touch
- `game/world/Terrain3DBuilder.cs`, `TerrainBuilder.cs`, `OilRigVisuals.cs`
- `sim/mapgen/` *(reserved for `TODO-03`)*
- `sim/campaign/` *(reserved for `TODO-06`)*
- `game/net/` *(reserved for `TODO-05`)*

#### Step-by-Step Implementation Plan
1. **CRITICAL INVARIANT:** Default `MatchRules` (FFA teams `[0, 1, 2]`, all toggles `true`, `AiDifficulty.Normal`) **must** produce bit-for-bit identical hashes for all 10 CI scenarios.
2. Add `MatchRules` in `sim/match/` with `int[] Teams`, `bool AllowSuperweapons = true`, `bool AllowNaval = true`, `bool DestructibleBridges = true`, and helper `AreAllies(int a, int b)` returning `a == b || (a >= 0 && b >= 0 && Teams[a] == Teams[b])`.
3. Thread `MatchRules` optionally into `MatchWorld`:
   - `CombatSystem.CanHit` / target acquisition skips allies.
   - `MatchSystem` declares team victory when all surviving non-neutral factions share one team.
   - `ProductionSystem` blocks superweapons when `!AllowSuperweapons` and naval buildings/units when `!AllowNaval`.
   - `BridgeSystem` ignores damage when `!DestructibleBridges`.
4. Add per-slot `AiDifficulty` (`Easy`, `Normal`, `Hard`) in `AiPlayers`: `Normal` preserves exact current behavior; `Easy` slows think cadence (e.g., 2× interval and smaller attack waves); `Hard` tightens response cadence with deterministic economy/production scaling.
5. Un-disable Team, AI Difficulty, and Rule toggles in `skirmish_setup.gd` and pass them through `MatchConfig` → `MatchSetup.cs`.
6. Build Bastion-styled **Options** screen (Master/SFX/UI/Ambience sliders → `RtsAudioController.SetBusLevel`, Fullscreen/Borderless/Windowed, VSync, Shadow Quality / Mobile GLB Pool tier, Camera Pan Speed) persisted to `user://settings.cfg` and applied on boot in `boot.tscn`.
7. Build Bastion-styled **Unit Codex** screen parsing `content/units/*.json`, `content/buildings/*.json`, and `DamageMatrix` live (faction tabs, stats, owned verbs, interactive Armor × DamageType counter table—zero hardcoded stats).
8. Update affected `CONTEXT.md` files.

#### Checklist
- [ ] Implement `AiDifficulty` (`Easy` / `Normal` / `Hard`) in `sim/ai/` and enable in `skirmish_setup.gd` + `MatchSetup.cs`.
- [ ] Implement Team / Alliance rules (`MatchRules.AreAllies`) across combat, capture, victory, visibility, and AI; enable Team dropdown in `skirmish_setup.gd`.
- [ ] Wire `Superweapons`, `Naval`, and `Destructible Bridges` rule toggles through `MatchConfig` → `MatchSetup.cs` → `MatchWorld`.
- [ ] Build Options screen (`game/ui/bastion/options/`) persisted to `user://settings.cfg`.
- [ ] Build live data-driven Unit Codex screen (`game/ui/bastion/codex/`).
- [ ] Add `sim/tests/` coverage for 2v1 Team victory, no friendly fire, AI difficulty determinism, and rule toggles.

#### Acceptance Criteria & Verification
- [ ] All 10 existing CI golden scenario hashes remain 100% unchanged.
- [ ] New unit tests pass for Team alliances, Easy/Hard AI determinism, and MatchRules toggles.
- [ ] Options settings persist across restarts; Unit Codex renders all 86 units + 56 buildings from JSON.
- [ ] `make check test host-test`, `dotnet format RTS.sln --verify-no-changes`, and `make godot-test` pass.

---

### TODO-03 — Deterministic Procedural Map Generator (Skirmish & Multiplayer)

- **GitHub Issue:** [#71](https://github.com/grym3s/rts/issues/71) | **Priority:** P1 · High | **Agent Fit:** Coding Agent (Wave 1B — self-contained C# module)
- **Suggested Branch:** `feat/procedural-mapgen`
- **Parallel Safety:** Core engine (`sim/mapgen/`, `ScenarioLoader.cs`, `MapGenTests.cs`) is 100% isolated. For shared UI files (`skirmish_setup.gd` / `match_config.gd`, owned by `TODO-02` #70), land the procedural UI hook after #70 merges (or rebase cleanly onto #70). Keep `MatchWorld.FromGenerated` additive so `TODO-06` (#74) rebases cleanly.

#### Verified Current State & Evidence
- Currently only 2 static maps exist (`content/maps/tri-point.json` and `tri-point-archipelago.json`), generated offline via Node.js (`tools/mapgen/tri-point.mjs`).
- No runtime deterministic C# map generator exists in `sim/`.
- `tools/mapgen/tri-point.mjs` documents the proven map invariants: rotational symmetry, 5-vein ore fields (5 × 5,000 = 25,000), neutral Seam radars, central Oil Rig, land & under-bridge naval flood-fill checks, and causeway cells.

#### Objective
Create a deterministic, fixed-point C# seeded map generator (`sim/mapgen/`) using `sim/core/Rng` so any skirmish or multiplayer lobby generates balanced, connectivity-verified maps directly in memory from `{Seed, Archetype, Size, PlayerCount, IncludeOilRig}`—rendering automatically through PR #66's Terrain3D, water, bridge, road, prop, vein, and Oil Rig pipeline.

#### Read First
- `AGENTS.md`
- `_templates/folder-CONTEXT.md`
- `tools/mapgen/CONTEXT.md`
- `tools/mapgen/tri-point.mjs`
- `sim/world/GameMap.cs`
- `sim/world/Bridges.cs`
- `sim/setup/MatchWorld.cs`
- `game/world/Terrain3DBuilder.cs`
- `game/ui/bastion/skirmish/skirmish_setup.gd`

#### Owned Files
- `sim/mapgen/CONTEXT.md` *(new — required by `_scripts/check.sh`)*
- `sim/mapgen/MapGenConfig.cs` *(new)*
- `sim/mapgen/ProceduralMapGenerator.cs` *(new)*
- `sim/mapgen/MapValidator.cs` *(new)*
- `sim/setup/MatchWorld.cs` *(primary owner for additive `FromGenerated` overload; leave `FromScenario` unchanged)*
- `game/world/ScenarioLoader.cs` *(route procedural `MapGenConfig` into `MatchWorld.FromGenerated` — do not edit `game/Main.cs`)*
- `game/ui/bastion/skirmish/skirmish_setup.gd`, `match_config.gd` *(additive Procedural Map selection + Seed / Archetype / Size controls + live 2D `ImageTexture` minimap preview — sequence/rebase after `TODO-02` #70)*
- `sim/tests/MapGenTests.cs` *(new)*

#### Do Not Touch
- `content/maps/tri-point.json`, `content/scenarios/*.json`
- `game/Main.cs` *(owned by `TODO-05` #73)*
- `sim/combat/`, `sim/ai/`, `sim/campaign/`, `game/net/`

#### Step-by-Step Implementation Plan
1. Enforce `_scripts/check.sh` strictly: **zero** `float`/`double` keywords in `sim/mapgen/*.cs` (use `int`, `long`, `Fix64`, `sim/core/Rng`), **zero** Godot references, and fill out `sim/mapgen/CONTEXT.md`.
2. Define `MapGenConfig` (`ulong Seed`, `MapArchetype`, `MapSize`: Small `160×160` / Medium `220×200` / Large `260×232`, `int PlayerCount`: `2 | 3 | 4`, `bool IncludeOilRig`) and `GeneratedMap` output (`GameMap`, `Causeways`, base spawns, 5-vein fields for main/natural/contested ore, neutral Oil Rig + Seam radars).
3. Implement 4 distinct balanced archetypes via rotational sector stamping (`180°` for 2p, `120°` for 3p, `90°` for 4p):
   - **Tri-Point Variant** (rotational islands + center rig + bridges/causeways)
   - **Twin Straits** (split continents + destructible bridges + naval straits)
   - **Highland Plateaus** (cliff chokepoints + ramps + coastal flanks)
   - **Archipelago Ring** (heavy naval + amphibious island hops)
4. Connect sectors with `Terrain.Bridge` (min width 3 cells) and/or causeways (`Terrain.Land` in `Causeways`, `MarkNoBuild`), keeping under-bridge naval channels `>= 4` cells wide.
5. Implement `MapValidator.Validate(GeneratedMap)`:
   - Every spawn has a clean `12×12` buildable pad + 5-vein main ore field on plain land.
   - Equal rush distance within tight tolerance.
   - Every player can reach every other player via `GameMap.CanReach(..., MoveDomain.Land)`.
   - All water bodies connect via `MoveDomain.Naval` flood-fill (for naval archetypes) and each base has valid shore cells within 20 cells for shipyards.
   - On failure, deterministically increment retry nonce and regenerate.
6. Add `MatchWorld.FromGenerated(...)` using the exact canonical `Wire()` tick order.
7. Wire Procedural Map controls (Seed input + Randomize button, Archetype, Size, live 2D `ImageTexture` minimap preview) into `skirmish_setup.gd` and verify clean rendering through `Terrain3DBuilder`, `TerrainBuilder`, `WorldPropsBuilder`, `OilRigVisuals`, and `VeinVisuals`.

#### Checklist
- [ ] Create `sim/mapgen/` with `CONTEXT.md` (zero floats, zero engine refs).
- [ ] Implement `MapGenConfig` and `GeneratedMap` contract.
- [ ] Implement 4 balanced archetypes (`TriPointVariant`, `TwinStraits`, `HighlandPlateaus`, `ArchipelagoRing`).
- [ ] Implement `MapValidator` with symmetry, rush-distance, land+bridge, naval, shore, and vein checks + deterministic retry.
- [ ] Add `MatchWorld.FromGenerated(...)` and wire Procedural Map UI + live minimap preview in `skirmish_setup.gd`.
- [ ] Add `sim/tests/MapGenTests.cs` covering 100+ seeds across all 4 archetypes & 2/3/4 players.

#### Acceptance Criteria & Verification
- [ ] `MapGenTests` passes 100 seeds × 4 archetypes × (2, 3, 4 players) with 100% validation pass rate.
- [ ] Generating the same `MapGenConfig` twice produces identical tile grids and identical `SimWorld.StateHash()` after 200 AI ticks.
- [ ] All 10 existing CI golden scenario hashes remain untouched.
- [ ] `make check test host-test`, `dotnet format RTS.sln --verify-no-changes`, and `make godot-test` pass.

---

### TODO-04 — Animation Runtime Upgrade & Blender 5.3 HQ Rigging Pipeline

- **GitHub Issue:** [#72](https://github.com/grym3s/rts/issues/72) | **Priority:** P1 · High | **Agent Fit:** Coding Agent (Runtime) + Blender Pipeline Agent (Wave 1C)
- **Suggested Branch:** `feat/animation-runtime-and-hq-rig-kit`
- **Parallel Safety:** 100% unblocked and parallel-safe after PR #66 — primary owner of `game/render/{UnitRenderer,CombatFeedback,RenderSelfTest}.cs` and `art/` pipeline scripts.

#### Verified Current State & Evidence
- 20 Ascendant GLBs on Drive already have `-animated.glb` files (`tools/test-build/kit/drive-files.json`), PR #64 adds 5 procedural wave-1 builds, and PR #66 added 84 multi-part PBR GLBs with `Turret`/`Barrel`/`Rotor` hooks.
- `game/render/UnitRenderer.cs` currently plays only `idle`, `move`, `fire` with `0s` hard cut (no crossfade) and has no `harvest`, `deploy`, `work`, `death`, or building-destruction playback.
- `docs/current-state.md` explicitly lists *"building-destruction animations"* as unbuilt.
- `art/work/{glaive,sentinel,wraith}/manifest.json` mark `fire` clip as `loop: true`, violating the one-shot fire contract in `docs/asset-pipeline.md`.

#### Objective
Upgrade `UnitRenderer.cs` and `CombatFeedback.cs` with smooth clip crossfading, gameplay clip playback (`harvest`, `deploy`, `work`, `death`), procedural building motion (`Radar`/`Core`), and building-destruction collapse animations; fix the 3 manifest bugs; and build reusable Blender 5.3 CLI scripts to rig/normalize incoming Tripo3D HQ infantry, vehicles, ships, aircraft, and buildings.

#### Read First
- `AGENTS.md`
- `docs/asset-pipeline.md`
- `docs/readability.md`
- `game/render/CONTEXT.md`
- `game/render/UnitRenderer.cs`
- `game/render/CombatFeedback.cs`
- `game/render/RenderSelfTest.cs`
- `art/validate_glb.py`
- `.agents/skills/blender-animation/SKILL.md`
- `.agents/skills/blender-character-rigging/SKILL.md`

#### Owned Files
- `game/render/UnitRenderer.cs`
- `game/render/CombatFeedback.cs`
- `game/render/RenderSelfTest.cs`
- `game/render/CONTEXT.md`
- `art/rig_humanoid_hq.py` *(new)*
- `art/prep_vehicle_hq.py` *(new)*
- `art/work/{glaive,sentinel,wraith}/manifest.json`

#### Do Not Touch
- `sim/` (presentation-only animation work; never modify sim rules or hashes).
- `game/ui/bastion/`, `game/world/Terrain3DBuilder.cs`.

#### Step-by-Step Implementation Plan
1. Keep every existing `RenderSelfTest` assertion passing (especially instant `fire` rewind on repeat shots and `LoopModeEnum.None` on `fire`/`death`/`deploy`).
2. Update `UnitRenderer.UpdateAnimation()`:
   - Use `animator.Play(clip, customBlend: 0.12)` for `idle` ↔ `move` ↔ `harvest` ↔ `work` transitions; keep `animator.Stop(); animator.Play("fire");` for crisp shot rewind.
   - Play `harvest` when harvester is stationary and actively gathering, `work` when a completed building has an active production queue, and `death` (if present) when a unit dies.
3. Add optional procedural part hooks in `UnitView` alongside `Turret`/`Barrel`/`Rotor`: `Radar` / `Dish` (continuous slow Y spin) and `Core` / `Crystal` (gentle vertical hover + Y spin for Ascendant structures).
4. Implement **Building Destruction Animation**: when `DeathCue(id)` fires for a building (`look.Building == true`), trigger `CombatFeedback.BuildingCollapse(pos, radius, factionColor)` — a ~1.4s sinking fractured silhouette / rubble slabs + staggered secondary fireballs + expanding dust ring (strictly pooled/capped at 12 live instances to protect 60 FPS).
5. Fix `fire` clip `loop: false` in `art/work/{glaive,sentinel,wraith}/manifest.json` and enforce non-looping fire clip validation in `art/validate_glb.py`.
6. Author `art/rig_humanoid_hq.py` (fits shared humanoid armature to static Tripo infantry GLB, auto-weights, transfers `idle`/`move`/`fire`/`death`, runs `loop_check.py` + `validate_glb.py`) and `art/prep_vehicle_hq.py` (normalizes Y-up, `+Y` Blender → `-Z` Godot forward, ground origin `Y=0`, footprint scale, poly/texture cap, `team_accent` slot, optional `Turret`/`Barrel`/`Rotor` split) following Blender 5.3 API rules (no `mat.use_nodes`, lookup Principled BSDF by `n.type == "BSDF_PRINCIPLED"`).
7. Add headless assertions in `game/render/RenderSelfTest.cs` covering `BuildingCollapse`, `Radar`/`Core` hooks, and optional `harvest`/`work` clip selection.

#### Checklist
- [ ] Add smooth clip crossfading (`0.12s`) and `harvest`/`deploy`/`work`/`death` clip playback in `UnitRenderer.cs`.
- [ ] Implement pooled **Building Destruction Animations** (`BuildingCollapse`) in `CombatFeedback.cs` + `UnitRenderer.cs`.
- [ ] Add procedural `Radar`/`Dish` and `Core`/`Crystal` building motion hooks in `UnitRenderer.cs`.
- [ ] Fix `fire: loop=false` in `art/work/{glaive,sentinel,wraith}/manifest.json` and validate in `art/validate_glb.py`.
- [ ] Author headless Blender 5.3 `art/rig_humanoid_hq.py` for Tripo HQ infantry.
- [ ] Author headless Blender 5.3 `art/prep_vehicle_hq.py` for Tripo HQ vehicles/ships/aircraft/buildings.
- [ ] Add regression tests in `game/render/RenderSelfTest.cs`.

#### Acceptance Criteria & Verification
- [ ] `godot --path game --headless res://render/selftest.tscn` prints `RENDER_CHECK PASS`.
- [ ] `make check test host-test` and `make godot-test` pass.
- [ ] Destroyed buildings visibly collapse with secondary explosions instead of popping out.
- [ ] Both Blender scripts run cleanly via `blender --background --python` and output GLBs passing `art/validate_glb.py`.

---

### TODO-05 — Lockstep Multiplayer Networking & Match Lobby

- **GitHub Issue:** [#73](https://github.com/grym3s/rts/issues/73) | **Priority:** P2 · Medium | **Agent Fit:** Coding Agent (Wave 1D — dedicated `game/net/` module)
- **Suggested Branch:** `feat/lockstep-multiplayer`
- **Parallel Safety:** Safe in parallel after PR #66 — isolated inside `game/net/` and `game/ui/bastion/multiplayer/`; primary owner of `game/Main.cs` (`ITurnDriver` seam). Wire only the Multiplayer button in `main_menu.gd` (rebase cleanly if `TODO-02` #70 merges first).

#### Verified Current State & Evidence
- The simulation foundation is already multiplayer-ready: deterministic `Fix64` math, seeded `Rng`, tick-stamped faction-tagged `Command`s (`sim/core/Commands.cs`), and `SimWorld.StateHash()` proven across 382 tests & 10 golden replays.
- `docs/superpowers/plans/2026-11-23-road-to-skirmish-30.md` notes the two remaining prerequisites: (1) stamp commands at `Tick + InputDelay`, (2) verify Windows ↔ Linux `StateHash()` parity.
- `game/ui/bastion/main_menu/main_menu.gd` (L179): Multiplayer button currently displays `"Multiplayer isn't built yet"`.

#### Objective
Build a deterministic lockstep networking layer strictly inside `game/net/` (keeping `sim/` 100% network-unaware!) over Godot's built-in `ENetMultiplayerPeer`, add Bastion Host/Join Lobby UI, verify Windows ↔ Linux determinism, and add 20-tick `StateHash()` desync detection + graceful disconnect handling.

#### Read First
- `AGENTS.md`
- `decisions/0003-fixed-point-deterministic-sim.md`
- `sim/core/SimWorld.cs`
- `sim/core/Commands.cs`
- `game/Main.cs`
- `game/orders/OrdersInput.cs`
- `game/ui/HudBridge.cs`
- `game/ui/bastion/main_menu/main_menu.gd`
- `game/ui/bastion/skirmish/skirmish_setup.gd`

#### Owned Files
- `game/net/CONTEXT.md` *(new — required by `_scripts/check.sh`)*
- `game/net/CommandCodec.cs` *(new)*
- `game/net/LockstepSession.cs` *(new)*
- `game/net/NetLobby.cs` *(new)*
- `game/ui/bastion/multiplayer/multiplayer_lobby.gd` & `.tscn` *(new)*
- `game/ui/bastion/main_menu/main_menu.gd` *(wire Multiplayer button only; rebase cleanly with `TODO-02`/`TODO-06`)*
- `game/Main.cs` *(primary owner — introduce `ITurnDriver`: `LocalTurnDriver` for single-player, `LockstepSession` for multiplayer)*
- `.github/workflows/ci.yml` *(optional `windows-latest` determinism verification job)*

#### Do Not Touch
- `sim/` (`sim/` **must** remain 100% network-free and engine-free).
- `game/world/Terrain3DBuilder.cs`, `OilRigVisuals.cs`, `sim/mapgen/`, `sim/campaign/`.

#### Step-by-Step Implementation Plan
1. Keep `sim/` untouched. Networking lives exclusively in `game/net/` and submits tick-stamped `Command`s to `SimWorld.Step()`.
2. Add a cross-OS determinism verification script (`tools/verify-determinism.sh` / CI check) confirming identical `StateHash()` on Windows & Linux for `tri-point-skirmish` and `perf-500`.
3. Abstract `Main.cs` simulation stepping behind `ITurnDriver`:
   - `LocalTurnDriver`: zero overhead, stamps `CurrentTick`, steps immediately (keeps single-player, `--smoke`, and `--fps-test` identical).
   - `LockstepSession`: stamps local commands at `CurrentTick + InputDelay` (default `3` ticks = `150 ms`), broadcasts reliable turn bundles every tick, buffers peer turns, and gates `SimWorld.Step()` until every active peer's turn for `CurrentTick` arrives (while keeping camera & UI smooth at 60 FPS; show `"Waiting for <player>..."` toast after `> 500 ms`).
4. Implement `CommandCodec.cs` serializing **every** `Command` record in `sim/core/Commands.cs` (Move, Attack, AttackMove, Stop, PlaceBuilding, Train, CancelProduction, Rally, Harvest, Deploy, Capture, Bridge, Load, Unload, Phase, Conscript, Teleport, Fire, SellBuilding, PowerToggle, RepairBuilding, Stance, Formation). Validate sender faction on receive to reject spoofed commands.
5. Implement `NetLobby.cs` on Godot `ENetMultiplayerPeer` (`CreateServer(port)` / `CreateClient(ip, port)`). Host owns lobby state (map ID or procedural `MapGenConfig` seed, slots, factions, teams, rules, Ready flags) and broadcasts `StartMatch`.
6. Exchange `SimWorld.StateHash()` every 20 ticks; on mismatch, dump tick + hashes + command log to `user://desync_<tick>.json` and display a Desync banner. Handle peer disconnects with pause timeout → surrender or AI takeover.
7. Build Bastion-styled Multiplayer Lobby (`game/ui/bastion/multiplayer/`) wired from Main Menu button 03.

#### Checklist
- [ ] Add Windows ↔ Linux cross-OS `StateHash()` determinism verification script / CI check.
- [ ] Create `game/net/` (with `CONTEXT.md`) and `CommandCodec.cs` covering 100% of `Command` types.
- [ ] Implement `LockstepSession.cs` (`Tick + InputDelay` buffering, peer turn gating, `ITurnDriver` seam in `Main.cs`).
- [ ] Implement `NetLobby.cs` over `ENetMultiplayerPeer` (Host/Join, lobby sync, `StartMatch`).
- [ ] Add 20-tick `StateHash()` desync detection + `user://desync_<tick>.json` dump + disconnect handling.
- [ ] Build Bastion Multiplayer Lobby UI (`game/ui/bastion/multiplayer/`) wired to Main Menu.
- [ ] Add loopback tests for `CommandCodec` round-trip and 2–3 peer lockstep parity across 600 ticks with jitter.

#### Acceptance Criteria & Verification
- [ ] `CommandCodec` round-trip test covers 100% of `Command` subclasses in `sim/core/Commands.cs`.
- [ ] Automated 2-peer and 3-peer lockstep test runs 600 ticks with random command bursts and asserts identical `SimWorld.StateHash()` across all peers.
- [ ] Single-player skirmish, `--smoke`, and `--fps-test` behave identically via `LocalTurnDriver`.
- [ ] Two local Godot instances over `127.0.0.1` can host, join, ready up, and finish a match with zero desync.
- [ ] `make check test host-test`, `dotnet format RTS.sln --verify-no-changes`, and `make godot-test` pass.

---

### TODO-06 — Story Missions & 3-Faction Campaign System

- **GitHub Issue:** [#74](https://github.com/grym3s/rts/issues/74) | **Priority:** P2 · Medium | **Agent Fit:** Coding Agent (Engine/UI) + Mission Authoring Agent (Wave 1E)
- **Suggested Branch:** `feat/story-campaign-missions`
- **Parallel Safety:** Core engine/content/UI (`sim/campaign/`, `content/campaigns/`, `game/ui/bastion/campaign/`) is 100% isolated. Keep the opt-in `MissionSystem` hook in `sim/setup/MatchWorld.cs` strictly additive (rebase cleanly if `TODO-03` #71 merges first) and wire only the Campaign cards/Continue handler in `main_menu.gd`.

#### Verified Current State & Evidence
- `sim/match/MatchSystem.cs` currently handles only elimination + 5-min no-yard countdown; there is no objective tracker, trigger/wave engine, mission tech-tree lock, comms/dialogue feed, or campaign save progression.
- `game/ui/bastion/main_menu/main_menu.gd` (L252–286, L366–371) already lays out the 3-faction campaign cards (Coalition, Hegemony, and locked Ascendant) plus a `"Continue"` button.
- `game/ui/bastion/hud/hud.gd` already has an `Objectives` button stub (`objectives_pressed` signal).

#### Objective
Build a deterministic, data-driven Campaign & Mission Trigger engine in `sim/campaign/`, wire Campaign Select, Mission Briefing, HUD Objectives/Comms, Debriefing, and `user://campaign_save.json` progression in Bastion UI, and author an initial 9-mission story campaign (3 missions per faction).

#### Read First
- `AGENTS.md`
- `_templates/folder-CONTEXT.md`
- `content/CONTEXT.md`
- `docs/factions/coalition.md`, `docs/factions/hegemony.md`, `docs/factions/ascendant.md`
- `sim/setup/MatchWorld.cs`
- `sim/match/MatchSystem.cs`
- `sim/core/SimWorld.cs`
- `game/ui/bastion/main_menu/main_menu.gd`
- `game/ui/BastionHud.cs`
- `game/ui/bastion/hud/hud.gd`

#### Owned Files
- `sim/campaign/CONTEXT.md` *(new — required by `_scripts/check.sh`)*
- `sim/campaign/MissionDefinition.cs` *(new)*
- `sim/campaign/MissionState.cs` *(new)*
- `sim/campaign/MissionSystem.cs` *(new)*
- `sim/setup/MatchWorld.cs` *(additive opt-in hook in `FromScenario` only when scenario JSON contains `"mission"`; rebase cleanly with `TODO-03` #71)*
- `content/campaigns/CONTEXT.md` + 9 campaign mission JSONs *(new)*
- `game/ui/bastion/campaign/` *(new Campaign Select, Briefing, Debrief, Save manager)*
- `game/ui/bastion/main_menu/main_menu.gd` *(wire Campaign cards & Continue button only; rebase cleanly with `TODO-02`/`TODO-05`)*
- `game/ui/BastionHud.cs`, `game/ui/bastion/hud/hud.gd` *(Objectives panel + Comms transmission banner)*
- `sim/tests/CampaignTests.cs` *(new)*

#### Do Not Touch
- Existing `content/scenarios/*.json` (do not alter golden skirmish scenarios).
- `sim/mapgen/`, `game/net/`, `game/world/Terrain3DBuilder.cs`.

#### Step-by-Step Implementation Plan
1. Follow `AGENTS.md`: **zero** floats and **zero** Godot references in `sim/campaign/`; create `sim/campaign/CONTEXT.md` and `content/campaigns/CONTEXT.md`.
2. Keep `MissionSystem` 100% opt-in: scenarios without a `"mission"` block run identically to today (preserving all 10 CI golden replay hashes).
3. Define `MissionDefinition`, `MissionState` (included in `StateHash()` when active), and `MissionSystem.Step()`:
   - Support named entity `Tag` strings on scenario spawns (e.g. `"convoy_1"`, `"radar_north"`).
   - **Trigger Conditions:** `TickAt`, `UnitCountAtLeast`, `EntityDestroyed`, `FactionEliminated`, `AreaEntered`, `StructureCaptured`, `CreditsAtLeast`, `ObjectiveComplete`.
   - **Trigger Actions:** `CompleteObjective`, `FailObjective`, `SpawnWave`, `UnlockTech`, `EmitDialogue`, `Victory`, `Defeat`, `SetAiWaveTarget`.
   - Enforce optional `allowedBuildings` / `allowedUnits` mission tech allowlists in `ProductionSystem` (expandable mid-mission via `UnlockTech`).
4. Build `CampaignSave` (`user://campaign_save.json`) persisting unlocked missions, completed missions, and best completion times per faction; unlock Ascendant campaign once either Coalition or Hegemony is completed.
5. Build Bastion Campaign UI: Main Menu Campaign cards & Continue → Mission Select → Briefing (narrative, primary/bonus objectives, Deploy) → Live HUD Objectives panel & Comms portrait/text toast → Victory Debrief with `"Next Mission"`.
6. Author 9 verified playable missions in `content/campaigns/`:
   - **Coalition (3):** *First Contact* (T1 basics), *Bridgehead* (bridges/naval), *Orbital Counter* (full tech + superweapon).
   - **Hegemony (3):** *Iron Harvest* (economy/expansion), *Siege of the Strait* (heavy armor + naval), *Colossus Push* (T3 + superweapon).
   - **Ascendant (3):** *Awakening* (phase/stealth), *Phase Strike* (teleport + air), *Ascendancy* (3-way finale).
7. Add `sim/tests/CampaignTests.cs` exercising all trigger conditions/actions, tech locks, objective victory/defeat overrides, and 600-tick headless smoke runs for all 9 mission JSONs.

#### Checklist
- [ ] Create `sim/campaign/` (with `CONTEXT.md`) defining `MissionDefinition`, `MissionState`, `MissionSystem`.
- [ ] Implement deterministic trigger conditions, actions, entity tags, and mission tech-tree locks.
- [ ] Wire opt-in `MissionSystem` into `MatchWorld.cs` (zero impact on skirmish hashes).
- [ ] Implement `CampaignSave` (`user://campaign_save.json`) including Ascendant unlock logic.
- [ ] Build Bastion Campaign UI (Select, Briefing, HUD Objectives/Comms, Debrief / Next Mission).
- [ ] Author 9 verified campaign mission JSONs in `content/campaigns/` (3 Coalition, 3 Hegemony, 3 Ascendant).
- [ ] Add `sim/tests/CampaignTests.cs` covering triggers, tech locks, replay determinism, and headless mission smoke runs.

#### Acceptance Criteria & Verification
- [ ] `CampaignTests` passes all trigger, tech-lock, win/loss override, and determinism tests.
- [ ] All 9 mission JSONs load via `MatchWorld.FromScenario()` and survive 600 headless ticks cleanly.
- [ ] Main Menu → Campaign → Briefing → Play → Objectives → Victory → Save Unlock works end-to-end.
- [ ] `make check test host-test`, `dotnet format RTS.sln --verify-no-changes`, and `make godot-test` pass.

---

### TODO-07 — Swap All 17 Ascendant Buildings (+ 3 Missing Units) to HQ GLBs

- **GitHub Issue:** [#75](https://github.com/grym3s/rts/issues/75) | **Priority:** P1 · High | **Agent Fit:** Local PC Art/Pipeline Agent (Wave 1F)
- **Suggested Branch:** `art/ascendant-hq-buildings`
- **Parallel Safety:** 100% isolated to Google Drive `RTS Assets`, `art/work/`, and `tools/test-build/kit/{models,missing}.json`.

#### Verified Current State & Evidence
- Ascendant units are **22 / 25** in Drive `models.json`; only **3 units** missing: `cultivator`, `monolith`, `nest-drone`.
- Ascendant buildings are **0 / 17** in Drive `models.json` (`16` listed in `missing.json` + newly added `ascendant-sensor-tower`; 3 have interim procedural PBR in `models-local.pck`).
- All 17 Ascendant building IDs not yet in Drive `models.json`:
  `ascendant-aerie`, `ascendant-anchor-spire`, `ascendant-ascendancy`, `ascendant-conduit`, `ascendant-construction-yard`, `ascendant-drift-platform`, `ascendant-forge`, `ascendant-manifold`, `ascendant-nexus`, `ascendant-phase-turret`, `ascendant-rift`, `ascendant-rift-node`, `ascendant-sensor-tower`, `ascendant-skyward-spire`, `ascendant-teleport-node`, `ascendant-tidal-forge`, `ascendant-wellspring`.

#### Objective
Ingest the new HQ Ascendant building GLBs (plus the 3 missing Ascendant units if ready) through Blender 5.3 normalization, tinting, turret/core pivot setup, QA validation, Google Drive upload, and `models.json` / `missing.json` updates.

#### Read First
- `docs/asset-storage.md`
- `docs/asset-pipeline.md`
- `docs/readability.md`
- `tools/test-build/kit/models.json`
- `tools/test-build/kit/missing.json`
- `game/render/ModelSizing.cs`
- `game/world/ModelLineup.cs`

#### Owned Files
- `art/work/ascendant-*/manifest.json` (17 building manifests)
- `tools/test-build/kit/models.json`, `tools/test-build/kit/missing.json`
- Google Drive `RTS Assets/game/assets/ascendant-<id>/<id>.glb` *(binaries ONLY on Drive)*

#### Do Not Touch
- **NEVER** commit `.glb` or `.blend` binaries to GitHub (`docs/asset-storage.md`).
- `sim/` and `game/` C# gameplay code.

#### Step-by-Step Implementation Plan
1. Inventory the local/Drive HQ Ascendant building GLBs and map each 1-to-1 to the 17 exact IDs listed above.
2. Process each GLB in headless Blender 5.3 (`art/prep_vehicle_hq.py` or batch script): center X/Z, set lowest vertex at `Y = 0`, orient front to `+Y` Blender (`-Z` glTF/Godot), apply transforms, cap triangles `<= 12k`, cap textures `<= 1024px`, assign neutral `team_accent` tint material (luminance `>= 0.65`) on faction trim/emissive regions per `docs/readability.md`.
3. Expose `Turret`/`Barrel` pivots on armed defenses (`ascendant-phase-turret`, `ascendant-rift-node`, `ascendant-anchor-spire`) and `Core`/`Radar` nodes on `ascendant-sensor-tower`, `ascendant-nexus`, `ascendant-conduit`.
4. Validate every GLB with `.agents/skills/blender-asset-qa/scripts/qa_check.py --profile game` and `python3 art/validate_glb.py <glb> --require-tint-slot`.
5. Upload approved GLBs via `rclone copy` to `gdrive:RTS Assets/game/assets/<id>/<id>.glb`, update `tools/test-build/kit/models.json` & `missing.json`, commit `art/work/<id>/manifest.json`, and remove superseded interim overrides from `models-local.pck`.
6. Visually inspect all 17 Ascendant buildings via `2 Look at Ascendant.bat` (`ModelLineup.cs`) at close, default, and far zoom.

#### Checklist
- [ ] Map all 17 new HQ Ascendant building GLBs to catalog IDs.
- [ ] Normalize scale, origin (`Y=0`), `-Z` forward, triangle/texture budgets, and `team_accent` slot in Blender 5.3.
- [ ] Split/pivot `Turret`/`Barrel` (defenses) and `Core`/`Radar` (sensor/nexus/conduit) nodes.
- [ ] Validate all 17 GLBs with `qa_check.py` + `art/validate_glb.py --require-tint-slot`.
- [ ] Upload to Drive `RTS Assets`, update `models.json` & `missing.json`, and commit manifests.
- [ ] Visual lineup check via `2 Look at Ascendant.bat`.

#### Acceptance Criteria & Verification
- [ ] All 17 Ascendant building IDs exist in Drive `RTS Assets` and `models.json` (`0` Ascendant buildings left in `missing.json`).
- [ ] Zero `.glb`/`.blend` files staged or committed in git (`git status`).
- [ ] All 17 GLBs pass `art/validate_glb.py` and render cleanly at footprint scale in `ModelLineup` and Tri-Point skirmish.
- [ ] `make check` and `make godot-test` pass.

---

### TODO-08 — Finish 17 Hegemony HQ Units & 5 Remaining Buildings *(Blocked on Tripo3D Tokens)*

- **GitHub Issue:** [#76](https://github.com/grym3s/rts/issues/76) | **Priority:** P1 · High | **Agent Fit:** Human (Tripo3D) → Local Art Pipeline Agent (Wave 2)
- **Suggested Branch:** `art/hegemony-hq-completion`
- **Parallel Safety:** Isolated to Drive `RTS Assets`, `art/work/`, and `tools/test-build/kit/{models,missing}.json`.

#### Verified Current State & Evidence
- **Buildings:** **15 / 20** already in Drive `models.json`. **5 missing** (`4` in `missing.json` + newly added `hegemony-watchtower`): `hegemony-artillery-tower`, `hegemony-industrial-works`, `hegemony-repair-tower`, `hegemony-war-factory`, `hegemony-watchtower`.
- **Units:** **13 / 30** in Drive `models.json`. **17 missing** (playable today via interim multi-part PBR GLBs in `models-local.pck`):
  - Infantry/Land (7): `at-squad`, `flak-squad`, `hijacker`, `champion`, `colossus`, `field-repair`, `troop-carrier`
  - Naval/Air (10): `bastion`, `bastion-carrier`, `flak-barge`, `pike`, `siege-barge`, `heavy-lander`, `hind`, `mig`, `heavy-bomber`, `heavy-lifter`

#### Objective
Once Tripo3D tokens are available, generate HQ meshes for the 5 missing Hegemony buildings and 17 missing Hegemony units, then batch-process through `art/rig_humanoid_hq.py` & `art/prep_vehicle_hq.py`, validate, upload to Drive, and update `models.json` / `missing.json`.

#### Read First
- `docs/asset-storage.md`, `docs/asset-pipeline.md`, `docs/factions/hegemony.md`
- `tools/test-build/kit/models.json`, `tools/test-build/kit/missing.json`

#### Owned Files
- `art/work/<hegemony-id>/manifest.json`
- `tools/test-build/kit/models.json`, `tools/test-build/kit/missing.json`
- Google Drive `RTS Assets/game/assets/<id>/<id>.glb` *(binaries ONLY on Drive)*

#### Do Not Touch
- **NEVER** commit `.glb`/`.blend` binaries to GitHub.
- `sim/` and `game/` gameplay code.

#### Checklist
- [ ] `[TOKENS]` Generate Tripo3D HQ meshes for the 5 missing Hegemony buildings.
- [ ] `[TOKENS]` Generate Tripo3D HQ meshes for the 7 missing Hegemony infantry/land units.
- [ ] `[TOKENS]` Generate Tripo3D HQ meshes for the 10 missing Hegemony naval/air units.
- [ ] Batch-run `art/rig_humanoid_hq.py` (infantry: `at-squad`, `flak-squad`, `hijacker`, `champion`) and `art/prep_vehicle_hq.py` (vehicles/ships/air/towers; `<= 6k` tris/unit, `<= 12k` tris/building, `<= 1024px` textures, `team_accent`, `Turret`/`Barrel`/`Rotor`).
- [ ] Validate via `qa_check.py` + `art/validate_glb.py --require-tint-slot`, upload to Drive, update `models.json` / `missing.json`, and review in `2 Look at Hegemony.bat`.

#### Acceptance Criteria & Verification
- [ ] All 30 Hegemony units and 20 Hegemony buildings present in Drive `models.json` (`0` Hegemony items left in `missing.json`).
- [ ] All GLBs pass `art/validate_glb.py` and visually verify cleanly in `2 Look at Hegemony.bat`.

---

### TODO-09 — Upgrade Coalition HQ Units (31) & Buildings (16) + Neutral Bridge Hut *(Blocked on Tripo3D Tokens)*

- **GitHub Issue:** [#77](https://github.com/grym3s/rts/issues/77) | **Priority:** P1 · High | **Agent Fit:** Human (Tripo3D) → Local Art Pipeline Agent (Wave 2)
- **Suggested Branch:** `art/coalition-hq-completion`
- **Parallel Safety:** Isolated to Drive `RTS Assets`, `art/work/`, and `tools/test-build/kit/{models,missing}.json`.

#### Verified Current State & Evidence
- **Buildings (16):** Only **3 / 16** in Drive (`construction-yard`, `guard-turret`, `refinery`, all older prototypes); **13 missing** (`12` in `missing.json` + newly added `coalition-spotter-post`): `coalition-aerospace-command`, `coalition-airbase`, `coalition-barracks`, `coalition-coastal-lance`, `coalition-orbital-lance`, `coalition-precision-turret`, `coalition-reactor`, `coalition-sam-site`, `coalition-sea-platform`, `coalition-sensor-command`, `coalition-shipyard`, `coalition-spotter-post`, `coalition-vehicle-bay`.
- **Units (31):** **28 / 31** in Drive (earlier prototypes needing HQ upgrade); **3 missing**: `fixer`, `skylift`, `spotter-drone`.
- **Neutral (3):** `neutral-oil-derrick` (**DONE** via `OilRigVisuals.cs`), `neutral-seam-radar` (interim PBR), `neutral-bridge-hut` (missing).

#### Objective
Once Tripo3D tokens arrive, generate HQ Coalition buildings (16), HQ Coalition units (31), and Neutral Seam Radar + Bridge Hut, then batch-process through `art/rig_humanoid_hq.py` & `art/prep_vehicle_hq.py`, validate, upload to Drive, and update `models.json` / `missing.json`.

#### Read First
- `docs/asset-storage.md`, `docs/asset-pipeline.md`, `docs/factions/coalition.md`
- `tools/test-build/kit/models.json`, `tools/test-build/kit/missing.json`

#### Owned Files
- `art/work/<coalition-id>/manifest.json`
- `tools/test-build/kit/models.json`, `tools/test-build/kit/missing.json`
- Google Drive `RTS Assets/game/assets/<id>/<id>.glb` *(binaries ONLY on Drive)*

#### Do Not Touch
- **NEVER** commit `.glb`/`.blend` binaries to GitHub.
- `game/world/OilRigVisuals.cs` (Oil Rig is already complete).

#### Checklist
- [ ] `[TOKENS]` Generate Tripo3D HQ meshes for all 16 Coalition buildings.
- [ ] `[TOKENS]` Generate Tripo3D HQ meshes for Coalition T1/T2 land units (`rifleman`, `grenadier`, `marksman`, `breacher`, `engineer`, `fixer`, `operative`, `recon-buggy`, `ifv`, `missile-rover`, `sam-rover`, `lancer-mbt`, `comms-rig`, `collector`, `mobile-command`).
- [ ] `[TOKENS]` Generate Tripo3D HQ meshes for Coalition T3, naval & air units (`lancer`, `ghost`, `precision-battery`, `sentinel`, `aegis`, `cutter`, `landing-ship`, `silent`, `vanguard`, `falcon`, `hawk`, `longbow`, `skylift`, `spotter-drone`, `vanguard-jet`, `vulture`).
- [ ] `[TOKENS]` Generate HQ GLBs for `neutral-seam-radar` and `neutral-bridge-hut`.
- [ ] Batch-process through `art/rig_humanoid_hq.py` / `art/prep_vehicle_hq.py` (`<= 6k` tris/unit, `<= 12k` tris/building, `<= 1024px` textures, `team_accent`, `Turret`/`Barrel`/`Rotor`), validate via `art/validate_glb.py`, upload to Drive, update `models.json` / `missing.json`, and review in `2 Look at Coalition.bat`.

#### Acceptance Criteria & Verification
- [ ] All 31 Coalition units, 16 Coalition buildings, and neutral structures present in Drive `models.json` (`0` missing entries across the entire 142-entity roster).
- [ ] All GLBs pass `art/validate_glb.py` and match Ascendant/Hegemony HQ quality in `2 Look at Coalition.bat`.

---

## Completed on PR #66 (Reference Only — Do Not Redo)

These workstreams are already implemented and CI-green on **PR #66** (`playtest/bastion-ui-plus-perf65`) and land on `main` via `TODO-00`:

- [x] **Map Visual, Terrain3D, Water, Bridges, Props & Oil Rig Overhaul** — `Terrain3DBuilder.cs`, `TerrainBuilder.cs`, `OilRigVisuals.cs`, `WorldPropsBuilder.cs`, `VeinVisuals.cs`, `BridgeVisuals.cs` (0.33m curved coastal bluffs, cliffs, ACES sky, depth-projected fog, Perlin ocean waves + foam, A* roads, conifers/boulders/crystalline veins, Warren-truss & bowstring bridges with naval clearance, procedural PBR Oil Rig, and 2nd map `tri-point-archipelago`).
- [x] **Bastion UI Core Flow** — `game/project.godot` boots `res://boot.tscn` → Main Menu → Skirmish Setup → `BastionHud.cs` (garrison/cargo slots, unit stances & formations, in-selection build buttons, 3D waypoint/rally lines, superweapon charge/fire banner, click-to-jump alerts, Repair/Sell/Power tools, and 5-min no-yard countdown).
- [x] **60 FPS Frame-Pacing Code Fixes (PR #65)** — single-texture minimap, diffed HUD updates, bulk dirty Fog upload, 3× audio replay fix, GLB view pooling + frustum-prioritized 160-unit pool, and `O(1)` `GameMap.CanReach`.
