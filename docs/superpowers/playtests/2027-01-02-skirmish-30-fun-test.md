# Skirmish 30 fun test — 2027-01-02 (agent run, six-pillar scores)

Source: T21 in `docs/superpowers/plans/2026-11-23-road-to-skirmish-30.md`; beads `rts-7gk`.
Base: `wt/t_4b0b8520` off `feat/terrain3d-godot-addon` @ `2a0df1d` (main diverged: local `e750ac3`, origin `c8d24bc`).
Run: Bastion (agent), brian-FAEX1-master, 2027-01-02 WITA. The card carries `human-gate`: played feel still needs Brian's sign-off; this note scores what an agent run can prove.

## What ran (exact counts)

- `make check` → structure checks passed.
- `make test` → Sim.Tests: **283 passed, 0 failed, 0 skipped** (net10.0). Includes `AiTests`: computer players deploy, build a base, train an army and send attack waves on the real Tri-Point skirmish, and the AI match is deterministic.
- `make host-test` → SimHost.Tests: **52 passed, 6 failed, 58 total**. All 6 failures are `Host_replay_matches_scenario_runner_golden_hash` (chokepoint-30, counters-6v4, tri-point-30, skirmish-10v10, match-end, guard-hold): the pins predate the GRY-924 formation-slot re-pin. The failure output itself proves parity: the host's actual match-end hash `4ed77e6e18ec4dd1` equals the scenario runner's hash for the same file, and the runner's tri-point-30 hash `b65eebe44154217c` matches the `ci.yml` pin; the tri-point-skirmish parity test passes (`be1b2938e81c256c` on both sides). So host↔runner wiring is intact — the six pins are stale, not a parity break. PR #80 (open) fixes two similar stale assertions on main.
- Scenario runs (`tools/scenario`):
  - `tri-point-30.json --expect b65eebe44154217c` → `tick=2400 units=37`, hash matches; a second run printed the identical hash → deterministic.
  - `tri-point-skirmish.json --expect be1b2938e81c256c` → `tick=900 units=29`, hash matches; assert `buildingCountIs 4` passes.
  - `chokepoint-30.json` → `tick=1000 units=30 hash=339a084b65dabed5`; asserts pass: all 30 riflemen arrive within 8.0 cells of (17,10) by tick 900; worst pairwise overlap ≤ 0.15.
  - `match-end.json` → `winner=0 endTick=138`; assert `matchWinner` passes.
  - `skirmish-10v10.json` → `tick=900 units=3 hash=447548e13b4795ee` (near-annihilation: a decided fight).
- Live game (`--shots` under xvfb, `RTS_SCENARIO=tri-point-30`, 27 `.glb` assets synced from Drive): `sim ready: tri-point-30 (260x232), 85 units, 45 veins, 10 bridges`; five 1280x720 frames saved at ticks 7 / 152 / 432 / 1102 / 2003. `ShotList` in `game/Main.cs` gained `04_clash` / `05_late` framing the battle site (both armies attack-move to the central Seam radar at 130,202 and clash around tick 1100).
- Environment notes: the terrain3d GDExtension `.so` shipped as an LFS pointer in the fresh worktree; `git lfs pull` fixed it before the run.

## Capture anomaly (follow-up)

`04_clash.png` (tick 1102) and `05_late.png` (tick 2003) are byte-identical (sha256 `5e23fcec…`). Same camera target, 901 ticks apart. Either the `SubViewport` grab returned a stale buffer or the battle frame converged. The visual verdicts below rest on this one battle frame plus the march frame.

## Pillar scores

| # | Pillar | Evidence | Verdict |
|---|--------|----------|---------|
| 1 | Orders acknowledge within one frame | `game/orders/OrderFeedback.cs`: one-frame pings per order kind (move green dot, attack-move orange dot, attack red ring, stop white ring); `Main.IssueOrder` adds an audio ack. Code verified; `--shots` issues no orders, so not exercised on screen. | **Pass on code**; human confirms in play |
| 2 | Group arrives without stringing out or clumping | `chokepoint-30` asserts: arrival within 8.0 cells by tick 900, worst overlap ≤ 0.15; GRY-924 formation-slot arrivals (ci.yml re-pin comments). March frame (tick 432): columns read as loose formations, friendly spacing ~half to one tile, no overlapping sprites, open contested gap between sides. | **Pass** (headless + march frame) |
| 3 | Units do not jitter, oscillate, or push through each other | Overlap ≤ 0.15 assert; T13 interpolation (`Main.DrawAlpha` feeds `UnitRenderer`); GRY-924 separation damping re-pin. | **Pass** (headless + code); feel confirmed in play |
| 4 | Targeting is legible | `game/render/CombatFeedback.cs`: per-shot tracers, muzzle flash and hit spark in the shooter's tint (lives 0.09/0.06/0.16 s, cap 256); F4 draws target lines and the counter-matrix math. Battle frame: tracer/spark accents over the unit layer, faction colours separable in melee. | **Pass** (frame + code); human judges "who shoots whom and why" |
| 5 | Fights decided by positioning and unit choice, not RNG | Deterministic fixed-point sim: tri-point-30 identical hash across runs; `AiTests` determinism test passes inside the 283; counter matrix (`DamageMatrix.Get`, surfaced in the F4 overlay). Fights decide: tri-point-30 → 37 survivors, skirmish-10v10 → 3 survivors, match-end → winner 0 at tick 138. | **Pass** (determinism + decided fights); "why it was won" is human judgment |
| 6 | A 30 v 30 engagement is readable at the default zoom | `RtsCamera.DefaultDistance = 92`; battle frame captured at distance 95 (≈ default). Frame read: fight location readable via density contrast, two sides separable by colour, health bars only on damaged units, deaths readable as toppled/desaturated bodies. | **Pass** (frame); human confirms at default zoom in play |

Tempo: structurally out of reach for one session (pillars doc, "One thing this test cannot see"). `AiTests` covers deploy → build → harvest → attack waves; judge tempo over repeated matches per `docs/t21-skirmish30-playtest.md`.

## Direction check

"If two of these still fail after tuning, the direction changes." Zero pillars fail on current evidence: five pass on headless/code/frame evidence, pillar 1 passes on code and awaits in-play confirmation. No direction change triggered.

## What remains (human gate + follow-ups)

- Brian plays `tri-point-skirmish` / `tri-point-30` per `docs/t21-skirmish30-playtest.md` and fills the scorecard there; agent frames do not replace played feel (pillars 1–4, 6).
- Re-pin the six stale SimHost replay hashes on this base, or land PR #80's fix lineage on main and rebase.
- Check the `ShotStep` grab timing: ticks 1102 and 2003 produced identical PNGs.
- Fresh worktrees need `git lfs pull` for `game/addons/terrain_3d/bin/*.so` before the first Godot run.