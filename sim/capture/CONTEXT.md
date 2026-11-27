# sim/capture — capture points: Seam radars and the central rig (T28)

Owns: `CaptureStore` (points, owners, rig hold progress, derived control state); the engineer-touch and rig-hold capture rules.
Reads: `world/UnitStore` (Engineer flag, positions, Hp), the scenario `captures` list (loaded by both hosts, written by `tools/mapgen`).
Writes: `CapturePoint.Owner/State/HoldFaction/HoldTicks`; sets the capturing engineer's `Hp = 0` (consumed — cleanup despawns it). Nothing else.
Runs at: tick step 7 (after deposits, before combat, so an arriving engineer captures before it can be shot) — `../CONTEXT.md`.

Rules (local canon, plan T28 + map features):
- Engineer touch (both kinds): the first live engineer of a non-owning faction within `PresenceRadius` captures the point instantly and is consumed. A same-owner engineer does nothing.
- Rig hold ("engineer-or-hold"): one faction alone in presence for `HoldTicks` captures it. Any lapse or contested presence resets the hold.
- Radar: engineer touch only — plain presence never captures it.

Provisional readings (Notion "Map Design: Tri-Point" is the canon and is not in this repo — first-class dependency, recorded on GRY-876):
- `PresenceRadius` (1.5 cells) and `HoldTicks` (600 = 30 s) are tuning constants until the page's numbers land.
- State reading: ≥2 factions present → Contested; 1 faction → Held (owner) / Occupied (non-owner); none → Held if owned, else Neutral. `Fortified` is unreachable until the weighted-majority reading arrives.
- Rig income (the offshore drip — `docs/factions/economy.md` defers its canon to the naval slice) and the reveal rules exist only in the Notion page: not implemented, not invented.

Determinism: point-list order, unit-store order, fixed-point only, no RNG. An empty store mixes nothing into the state hash, so pre-capture goldens stay byte-identical.
Tests: `sim/tests/CaptureTests.cs`, `make test`.
Do NOT: invent income amounts or reveal rules before the Notion page lands; write `Owner` from presentation (game/ reads state only); let non-engineers capture radars; emit capture progress as events before the presentation lane asks.
Change impact: `map/effects/CONTEXT.md` (captures row).
Known limits (2026-11-27): weighted majority, per-state income, reveal rules and the Fortified state are Notion-gated; no capture events yet; hold threshold is not yet content-tuned.
