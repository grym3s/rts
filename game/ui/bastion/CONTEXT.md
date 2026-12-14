# game/ui/bastion — Bastion UI prototype (GDScript, unwired)

Owns: a GDScript port of the "Bastion UI" design canvas: main menu, skirmish setup and an in-game HUD, plus a demo scene that fakes credits and a build queue so the HUD can be clicked through. Style kit in `ui_style.gd`; skirmish choices in `match_config.gd` (static state, no autoloads).
Reads: its own `art/` images and optional `fonts/`. Nothing in `sim/`, `content/`, `Main.cs` or the C# HUD.
Writes: nothing outside this folder. `skirmish_setup` saves a preset to `user://skirmish_preset.cfg`.
Runs at: not in the game. Open `main_menu/main_menu.tscn` in the editor and press F6 (Run Current Scene). `main.tscn` and `project.godot` are untouched.
Tests: none yet. `make godot-test` must still pass (these scripts are imported but never loaded by `main.tscn`).
Do NOT: wire this into `Main.cs` or replace `ui/HudRoot.cs` from here; reference `SimWorld`; add autoloads to `project.godot`. If the look is adopted, port it to C# on `HudRoot` / `HudViewModel` in its own PR.
Change impact: `map/effects/CONTEXT.md` (none: presentation only, unwired)
Known limits (2026-12-07): the four `art/` images are listed in `art/README.md` but not yet committed (LFS upload pending), screens run without them; prototype for comparison against the C# HUD; demo costs/build times are fake; Campaign, Multiplayer, Unit Codex and Options show "not built yet"; uses Bahnschrift/Segoe UI until the Chakra Petch and Inter font files are added to `fonts/`; not yet opened in the editor on this branch.
