# tools/bench — movement scale check

Owns: the default 500-unit × 1000-tick movement workload and its ms/tick report.
Reads: sim core/world/orders/navigation/units (as libraries), content/units for speeds.
Writes: stdout only. Runs: by hand or CI (not performance-gating yet — numbers feed `sim/navigation/CONTEXT.md` limits).
Usage: `dotnet run --project tools/bench -- [units] [ticks]` — positional integers, defaults 500 units / 1000 ticks (at least one unit, nonnegative ticks).
Commands: groups of up to ten, delivered once at tick zero. Start/goal sampling keeps at least one cell for a single-unit control; larger workloads keep the existing scatter.
Report: existing `units`, `ticks`, `ms/avg`, `arrived`, `hash` fields, followed by `commanded` (unit-command deliveries observed by the order system) and `moved` (units displaced from their initial position at report time).
Arrival: a unit must have no remaining order AND be within 0.25 map units of its assigned target at report time. Missing orders alone are not arrivals. This is not a cumulative completion count: later separation can push a unit away.
Timing: simulation steps only, including first-tick command delivery/path planning; excludes setup and report calculation. Uses sub-millisecond elapsed precision; zero ticks reports `ms/avg=0.000` and no work.
Limits: displacement can include separation, not only ordered travel. Groups share targets and may congest; unfinished movement is not performance acceptance. Rendering and both-machine checks are separate.
Regression: `dotnet test sim/tests/Sim.Tests.csproj --filter FullyQualifiedName~BenchmarkCliTests` builds and invokes the actual CLI, checks short/zero workloads, and uses one unit as a deterministic completed-arrival control.
Change impact: none golden — the bench is not a golden source; scenario hashes are.
Results (2026-11-28, Windows dev machine, Release): 500 units 0.65 ms/tick, 2000 units 8.75 ms/tick (1000 ticks, all arrived); a full three-AI Tri-Point skirmish (~250 units, every system on) runs about 0.15 ms/tick. The tick budget at 20 t/s is 50 ms. The 60 fps half of T22 is a play-test on both machines.
