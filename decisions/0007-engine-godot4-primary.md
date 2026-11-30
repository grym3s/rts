---
status: accepted
date: 2026-11-30
supersedes: 0006
---
# 0007 — Presentation engine: Godot 4.7 .NET (primary), Unreal frozen as reference

Godot 4.7 .NET (`game/`) is the primary presentation engine. `sim/` stays engine-free and deterministic. The game calls `SimWorld` directly in-process from C# — no IPC bridge, no separate host process. `unreal/` is frozen as a read-only UX/feature reference spec until Godot reaches Tri-Point skirmish parity.

Why: one language (C#) across sim/tools/presentation, text-first project files, `--headless` CLI smoke gates, small API surface for agents, and a single .NET solution. ADR 0006 (Unreal + sim-host bridge) is superseded by this decision; the sim-host bridge remains available as a headless tooling path but is not the presentation path.

Rules:
- `sim/` never references any engine (CI checks).
- Presentation code lives in `game/` and reads sim state/events directly from the sim; it submits Commands only for mutations and never mutates sim state directly.
- `unreal/` is read-only reference until the retirement gate passes; do not add features there.
- `make godot-test` (headless import + run + SMOKE PASS) is the local M1 acceptance gate; CI smoke enforcement stays in GRY-906.

**Promotion condition:** ADR 0007 is accepted by the board decision of 2026-11-30 (GRY-901). It supersedes ADR 0006; ADR 0002 (Godot primary) is re-confirmed by this ADR rather than edited.
