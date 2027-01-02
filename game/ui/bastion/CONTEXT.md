# game/ui/bastion — the Bastion UI (GDScript): menu, skirmish setup, match HUD

Owns: the look and layout of the main menu, the skirmish screen, the in-match HUD, and the pause and result screens. Style kit in `ui_style.gd`; the skirmish choices in `match_config.gd` (static state, no autoloads).
Reads: its own `art/` images and optional `fonts/`. Nothing in `sim/` or `content/`: the match pushes everything in through `hud.gd`'s `set_*` functions.
Writes: HUD signals (what the player clicked). `skirmish_setup` saves a preset to `user://skirmish_preset.cfg`.
Runs at: `boot.tscn` opens `main_menu/main_menu.tscn`; Deploy opens `main.tscn`. `../BastionHud.cs` runs the HUD there and `game/world/MatchSetup.cs` reads `match_config.gd`. `demo/` is the old click-through with made-up numbers (F6 in the editor), not in the game.
Tests: `make godot-test` (`--smoke` plays a match with this HUD and checks the build menus of all three sides).
Do NOT: reference `SimWorld` or keep game rules, costs or unit lists here (`BUILD_TABS` and `COMMANDS` in `hud.gd` are replaced by `BastionHud` in a match; `BastionHud` borrows their icons by name, so keep those names); add autoloads.
Change impact: `map/effects/CONTEXT.md` (none: presentation only). Renaming a signal, a `set_*` function or a `match_config.gd` field breaks `BastionHud.cs` / `MatchSetup.cs` at run time, not at build time.
Known limits (2026-12-27): shown but not in the game yet, so greyed out: Easy and Hard computers, teams, and turning bridges, naval units or superweapons off (`LIVE_RULES`). Colours follow the faction. One side per faction. Campaign, Multiplayer, Unit Codex and Options show "not built yet". No unit portraits. Uses Bahnschrift/Segoe UI until the Chakra Petch and Inter font files are added to `fonts/`.
