# tools/scenario — run a scenario headlessly

Owns: loading `content/scenarios/*.json`, stepping the sim N ticks, printing/asserting the state hash. Golden-replay tests will call this.
Reads: `sim/` public API, scenario JSON. Writes: stdout, exit code.
Tests: covered by `make scenario S=content/scenarios/smoke.json`; CI runs it.
Do NOT: add game rules; render anything.
Reads schemaVersion 2 (map, units, veins, structures, `ai`, commands, asserts); the format is described in `content/CONTEXT.md`.
Known limits (2026-12-27): changing only a scenario's `seed` changes which plan each computer player draws, not the fighting. For a fair balance round, also vary the starting cells and swap the seats.
