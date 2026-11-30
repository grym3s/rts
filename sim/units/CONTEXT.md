# sim/units — content-driven spawn parameters

Owns: `UnitCatalog` (content/units/*.json v2 → id, speed, radius, HP, damage). The only place authoring doubles may enter the sim (FromDouble, authoring-time only). T29: the catalog applies the declared per-unit Phase stat tax (`verbs.phaseHpTax` / `verbs.phaseDpsTax`, canon 15%) once at load — a canon-declared adjustment, not an untuned balance pass; the sim sees only the taxed stat.
Reads: content/units/. Writes: nothing at runtime; per-match runtime unit state lives in ../world/UnitStore.
Runs at: load time (scenario/game boot).
Faction index: content `faction` -> `UnitCatalog.FactionIndex` (coalition 0, hegemony 1, ascendant 2; unknown names throw). Both catalogs use it, so the build menu and `place`/`train` faction checks never mix factions.
Tests: `../../../.github/workflows/ci.yml` golden replay step.
Do NOT: hold mutable unit state (world), stats beyond spawn-relevant fields (combat reads its own slices later), invent balance — the catalog mirrors content plus the declared Phase tax.
Change impact: unit stats row in `map/effects/CONTEXT.md`.
