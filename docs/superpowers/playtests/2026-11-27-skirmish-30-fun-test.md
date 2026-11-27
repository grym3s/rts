# Skirmish 30 fun test — 2026-11-27 (first agent run)

Source: T21 in `docs/superpowers/plans/2026-11-23-road-to-skirmish-30.md`.
Base: `32b3630403d0cd02a80bbfe6711e5eb74f894cbe` (main at import).
Run: GRY-871, agent Bastion, 2026-11-27 (WITA).

## What ran

- `make check` → structure checks passed.
- `make test` (sim) → 148/148 passed.
- `make host-test` → 48/48 passed.
- `make scenario S=content/scenarios/tri-point-30.json` → `tick=2400 units=17 hash=c209ac08ca9974f4`; second run identical hash (deterministic).
- `make scenario S=content/scenarios/chokepoint-30.json` → asserts passed: all 30 rifles arrived by tick 600 within 2.5 of `[17,10]`, worst overlap ≤ 0.15.
- `make godot-test` → timed out at 600 s in this run (import step slow); unverified here. Godot is installed on this host; the Unreal editor is not (see GRY-288 report).

## Pillar score (agent-measurable parts)

Pillars come from `docs/game-design-pillars.md`. Human judgment is required for acceptance; these are the objective parts only.

| # | Pillar | Agent evidence | Verdict |
|---|--------|----------------|---------|
| 1 | Orders acknowledge within one frame | Presentation feature (T12, `feat/unreal-feedback-smoothing`); not measurable headless | Human check needed |
| 2 | Group arrives without stringing out or clumping | chokepoint-30 asserts pass: arrival within 2.5 cells, tick 600 | Objective pass; human to confirm in play |
| 3 | No jitter, oscillation, push-through | chokepoint-30 worst overlap ≤ 0.15 (assert passed); no idle-unit jitter measurement exists in the scenario runner | Objective partial; human to confirm in play |
| 4 | Targeting is legible | Presentation feature (T16 tracers); not measurable headless | Human check needed |
| 5 | Fights decided by positioning, not RNG | Deterministic: two identical runs, hash `c209ac08ca9974f4`; the 30v30 was heavily decided (17 of 60 units alive at tick 2400) | Objective partial (determinism + decided fight); "why it was won" is human judgment |
| 6 | 30v30 readable at default zoom | Visual; not measurable headless | Human check needed |

## What still stands for acceptance

- Both participants play the demo and record their own call per pillar. Agent inspection does not substitute (plan execution boundary).
- `make godot-test` needs a rerun (long import) or a timed run on a faster machine.
- Tempo is structurally out of reach for this test (see the pillars doc's "one thing this test cannot see"). Judge it over repeated, deliberate play.
- If two pillars still fail after tuning, the direction changes before anything else is built.
