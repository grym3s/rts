# Bastion UI

GDScript prototype of the "Bastion UI" design canvas: main menu, skirmish setup and in-game HUD.
It sits beside the live C# HUD (`game/ui/HudRoot.cs`) for comparison and is not wired into the game.
Everything builds its nodes in code, so each `.tscn` is just a root node plus a script.

## Try it

Open `game/` in Godot, open `ui/bastion/main_menu/main_menu.tscn` and press **F6** (Run Current Scene).
Main menu → Skirmish → `skirmish/skirmish_setup.tscn` → Deploy → `demo/skirmish_game.tscn` (HUD over a placeholder world).
Esc in the match opens a pause menu with "Leave match". `main.tscn` and `project.godot` are untouched.

## Files

| Path | What it is |
|---|---|
| `ui_style.gd` | `UIStyle` (preloaded, static): palette, faction data, fonts, SVG icons, StyleBox helpers, theme |
| `match_config.gd` | `MatchConfig` (preloaded, static): players, factions, teams, colours, rules picked on the Skirmish screen |
| `main_menu/` | Main menu |
| `skirmish/` | Skirmish setup (map preview, player slots, rules, save preset to `user://skirmish_preset.cfg`) |
| `hud/` | In-game HUD (`CanvasLayer`) |
| `demo/` | Demo match: fakes credits and a build queue so the HUD can be clicked through |
| `art/` | Images from the design (menu backdrop, Tri-Point map, minimap, world placeholder) |
| `fonts/` | Drop font files here (see below) |

## Fonts

The design uses Chakra Petch (headings) and Inter (body). Download them from Google Fonts and drop these files into `ui/bastion/fonts/` (stored via Git LFS):

- `ChakraPetch-Bold.ttf`, `ChakraPetch-SemiBold.ttf`
- `Inter-Regular.ttf`, `Inter-Medium.ttf`

They're picked up automatically. Until then the UI falls back to Bahnschrift / Segoe UI.

## Using the HUD from game code

```gdscript
var hud = preload("res://ui/bastion/hud/hud.tscn").instantiate()
add_child(hud)

# Push state in
hud.set_credits(12450)
hud.set_power(340, 400)
hud.set_clock(elapsed_seconds)
hud.set_alert("Centre oil rig contested")   # "" hides it
hud.add_event("Engineer captured the Seam radar", "good")   # good / danger / info
hud.set_queue_count("Main Battle Tank", 3)
hud.set_build_progress("Main Battle Tank", 0.6)
hud.set_item_lock("Tech Centre", "")          # unlock; "Needs Radar" locks
hud.set_item_cost("Main Battle Tank", 900, 12) # replaces the [COST] placeholder
hud.set_control_group(1, 6)
hud.set_selection({"name": "Main Battle Tank", "kind": "Vehicle", "icon": "tank_small",
	"healths": [100, 92, 85], "stats": {"Armour": "Heavy", "Damage": "Armour-piercing",
	"Strong vs": "Vehicles", "Weak vs": "Rocket infantry, air"}, "rank": 2})
hud.clear_selection()
hud.set_minimap({"own_base": Vector2(0.76, 0.74), "enemy_bases": [...], "own_units": [...],
	"enemy_units": [...], "ping": Vector2(0.5, 0.57), "camera": Rect2(0.53, 0.69, 0.21, 0.15)})

# Listen for player actions
hud.build_requested.connect(func(item): ...)    # left-click or F1–F9
hud.build_cancelled.connect(func(item): ...)    # right-click
hud.command_selected.connect(func(cmd): ...)    # Move, Stop, Attack move... (M, S, A... keys)
hud.control_group_selected.connect(func(n): ...) # 1–6
hud.minimap_clicked.connect(func(pos): ...)     # normalised 0..1, also fires while dragging
hud.menu_pressed.connect(...)                   # also Esc
```

Hotkeys: F1–F9 build items, Tab / Shift+Tab switch build tabs, 1–6 control groups, command letters as shown on the buttons.

The HUD's faction colour comes from `MatchConfig.local_faction()` (`match_config.gd`); call `hud.set_faction("Hegemony")` to switch at runtime.

## Still placeholder

- Campaign, Multiplayer, Unit Codex and Options show a "not built yet" message.
- Unit portraits, costs and build times show `[UNIT PORTRAIT]`, `[COST]`, `[TIME]` until game data feeds them.
- The demo scene's 1000-credit / 6-second builds are fake values just to make the queue move.

## Relation to the C# HUD

The live HUD is `HudRoot` fed by `HudViewModel` snapshots through `HudBridge`. This prototype's API (signals + `set_*`) maps closely onto that contract: credits/power, build options and queue progress, minimap units and camera rect, cancel and minimap pan intents. If the look is adopted, the plan is to restyle `HudRoot` in C# against the existing view model rather than wire this GDScript in.
