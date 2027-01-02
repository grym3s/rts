# Workflow

## Tools (pinned)
- .NET SDK: see `global.json` (10.0.x). `sim/` targets net8.0; tests and tools target net10.0.
- Godot **4.7** .NET (presentation, `game/`): `make godot-test` (headless import + run + SMOKE PASS), `make run`. CI pins Godot 4.7.1 with `use-dotnet: true`; local install is 4.7.2 Mono — both are 4.7.x.
- `make test` (sim), `make host-test` (bridge), `make check` (structure), `make scenario S=…`.

## Branching and review
- `main` is protected: PR required, CI green, 1 approval, squash merge, no direct pushes (humans included). **Open question (2026-12-27):** `CLAUDE.md` says anyone may push to `main`. The two disagree and the owners have not settled it; use a PR until they do.
- A human reviews any PR touching `sim/core/`, `sim/CONTEXT.md`, `decisions/`, or the sim/game seam. Everything else: agent review + CI, human as approver of record. Agents open PRs; agents never merge.
- Issues are the task queue; labels are folder names. One issue → one PR where possible.

## CI (`.github/workflows/ci.yml`)
1. `dotnet build` + `dotnet test` on `sim/` and `tools/` (every push).
2. Structure checks: `_scripts/check.sh` (contracts present, no engine refs in sim, indexes fresh, formatting).
3. Godot headless import + build (PRs and main pushes): `dotnet build game/Game.csproj` + headless Godot run. Unreal has no CI lane: it is a frozen read-only reference, not the presentation path.

## Knowledge
- Observation → PR description. Promotion → ADR or `docs/` line, by PR. Contradiction → new ADR with `supersedes`.

## Assets
- Models, textures, audio and zips live in Google Drive, never in git: `docs/asset-storage.md`. The one exception is the vendored Terrain3D addon, which stays in Git LFS (`game/addons/CONTEXT.md`).
- Windows test builds with those models: `tools/test-build/CONTEXT.md`. The zips are never committed.
