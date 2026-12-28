extends CanvasLayer
## Bastion in-game HUD. Layout built from the "In-game HUD" artboard (1920x1080).
##
## The HUD only shows state and reports clicks. Game code drives it through the
## set_* / add_* functions below and listens to its signals. Nothing here knows
## about units or buildings directly.

const UIStyle := preload("res://ui/bastion/ui_style.gd")
const MatchConfig := preload("res://ui/bastion/match_config.gd")

signal build_requested(item_name: String)  # left-click on a build item (or F-key)
signal build_cancelled(item_name: String)  # right-click on a build item
signal command_selected(command: String)  # "Move", "Stop", "Attack move", ...
signal control_group_selected(group: int)  # 1..6
signal minimap_clicked(normalized_pos: Vector2)  # 0..1 across the minimap
signal minimap_ordered(normalized_pos: Vector2)  # right-click on the minimap
signal objectives_pressed
signal menu_pressed
signal repair_pressed
signal sell_pressed
signal power_toggle_pressed
signal selected_unit_pressed(index: int)  # clicked a unit in the selection grid
signal garrison_slot_pressed(passenger_id: int)  # clicked an occupied garrison/cargo slot to unload that unit
signal unload_all_pressed  # clicked Unload All in the garrison/cargo header
signal stance_selected(stance: int)  # 0=Guard, 1=HoldPosition, 2=Aggressive, 3=HoldFire
signal spacing_selected(spacing: int)  # 0=Normal, 1=Tight, 2=Spread
signal selection_build_requested(item_id: String, is_unit: bool, shift_held: bool)
signal selection_build_cancelled(item_id: String, is_unit: bool)
signal superweapon_pressed
signal jump_requested(world_pos: Vector3)

const SIDEBAR_W := 384
var MINIMAP_TEXTURE: Texture2D = UIStyle.art("tripoint_minimap.jpg")

# Build menu: tab id, title, tab icon, items [name, icon path, lock reason]
const TAB_ICONS := {
	"structures": "M4 20V9l8-5 8 5v11zM9 20v-6h6v6",
	"defence": "M12 3l7 3v6c0 4.5-3 7.5-7 9-4-1.5-7-4.5-7-9V6z",
	"infantry": "M12 7a2.5 2.5 0 1 0 0-5a2.5 2.5 0 1 0 0 5M7 21v-7l5-4 5 4v7",
	"vehicles": "M2 15h20l-2 4H4zM6 15v-3h9l2 3M10 12V9h5v3M15 10h7",
	"aircraft": "M12 2l2 8 8 6v2l-8-2-1 5 2 1v1h-6v-1l2-1-1-5-8 2v-2l8-6z",
	"naval": "M12 6a2 2 0 1 0 0-4a2 2 0 1 0 0 4M12 6v15M5 13a7 7 0 0 0 14 0M8 10h8",
}
const C2 := "a2 2 0 1 0 0-4a2 2 0 1 0 0 4"
const STAR := "M12 2.5l2.8 6 6.6.8-4.9 4.5 1.3 6.5L12 17l-5.8 3.3 1.3-6.5L2.6 9.3l6.6-.8z"
var BUILD_TABS := [
	["structures", "Structures", [
		["Command Centre", "M4 20V9l8-5 8 5v11zM9 20v-6h6v6M12 4V2", ""],
		["Power Plant", "M13 3L5 13h6l-1 8 8-11h-6z", ""],
		["Refinery", "M5 20V8a3 3 0 0 1 6 0v12M13 20v-9a3 3 0 0 1 6 0v9M3 20h18", ""],
		["Barracks", "M3 20V10l9-5 9 5v10M3 20h18M8 20v-5h8v5", ""],
		["War Factory", "M3 20V8l6 4V8l6 4V8l6 4v8zM7 16h3M14 16h3", ""],
		["Airfield", "M9 3h6l2 18H7zM12 6v3M12 12v3M12 18v1", ""],
		["Shipyard", TAB_ICONS["naval"], ""],
		["Radar", "M5 11a8 8 0 0 0 8 8zM9 15l5-5M16.5 7.5a1.5 1.5 0 1 0-3 0a1.5 1.5 0 1 0 3 0M13 19v3M9 22h8", ""],
		["Tech Centre", "M12 3l8 4.5v9L12 21l-8-4.5v-9zM12 9v6M9 12h6", "Needs Radar"]]],
	["defence", "Defence", [
		["Wall", "M3 8h18v10H3zM3 13h18M8 8v5M16 8v5M12 13v5", ""],
		["Gate", "M4 20V6h16v14M9 20v-8h6v8M4 10h16", ""],
		["MG Nest", "M4 18a8 8 0 0 1 16 0zM12 10V6M12 6h7", ""],
		["Anti-Tank Gun", "M4 18h12M6 18l2-5h6l2 5M12 13l8-6M18.5 5.5l3 3", ""],
		["AA Battery", "M5 20h14M12 20v-6M8 14h8M9 14l-3-9M15 14l3-9", ""],
		["Coastal Gun", "M3 20h18M6 20v-6h10v6M16 16h6M9 14v-3h4v3", "Needs Shipyard"]]],
	["infantry", "Infantry", [
		["Rifle Squad", "M12 7a2.5 2.5 0 1 0 0-5a2.5 2.5 0 1 0 0 5M7 21v-7l5-4 5 4v7M12 14v7", ""],
		["Rocket Team", "M9 7a2.5 2.5 0 1 0 0-5a2.5 2.5 0 1 0 0 5M5 21v-7l4-4 4 4v7M12 9l9-4M19 4l3 3", ""],
		["Engineer", "M14.7 6.3a4 4 0 0 0 5 5L12 19a2.1 2.1 0 0 1-3-3z", ""],
		["Medic", "M9 3h6v6h6v6h-6v6H9v-6H3V9h6z", ""],
		["Sniper", "M12 3v5M12 16v5M3 12h5M16 12h5M6 12a6 6 0 1 0 12 0a6 6 0 1 0-12 0", ""],
		["Commando", STAR, "Needs Tech"]]],
	["vehicles", "Vehicles", [
		["Scout Buggy", "M3 16h18M5 16l2-5h7l5 3v2M7.5 19" + C2 + "M17 19" + C2, ""],
		["APC", "M3 16V9h13l5 4v3zM6.5 19" + C2 + "M12 19" + C2 + "M17.5 19" + C2 + "M7 12h5", ""],
		["Main Battle Tank", TAB_ICONS["vehicles"], ""],
		["Artillery", "M2 16h14l-2 4H4zM5 16v-3h7v3M9 13L21 4M19 3l3 3", ""],
		["AA Track", "M2 16h16l-2 4H4zM6 16v-3h8v3M8 13l-2-8M12 13l2-8", ""],
		["Superheavy", "M1 14h22l-2 6H3zM5 14v-4h11l3 4M8 10V6h7v4M15 7h8M15 9h8", "Needs Tech"]]],
	["aircraft", "Aircraft", [
		["Scout Drone", "M6 6l12 12M18 6L6 18M6 8" + C2 + "M18 8" + C2 + "M6 20" + C2 + "M18 20" + C2, ""],
		["Fighter", TAB_ICONS["aircraft"], ""],
		["Gunship", "M3 6h18M12 6v3M7 9h9a4 4 0 0 1 0 8h-6l-3-4zM16 17v3M11 20h8M3 11v4", ""],
		["Transport", "M12 2c1.5 0 2 2 2 4v3l8 4v2l-8-1v5l3 2v1H7v-1l3-2v-5l-8 1v-2l8-4V6c0-2 .5-4 2-4z", ""],
		["Bomber", "M12 4l10 13-5-2-2 3-3-2-3 2-2-3-5 2z", "Needs Tech"]]],
	["naval", "Naval", [
		["Patrol Boat", "M3 15h18l-3 5H6zM8 15v-4h6l2 4M11 11V7", ""],
		["Submarine", "M3 15a4 4 0 0 1 4-4h10a4 4 0 0 1 0 8H7a4 4 0 0 1-4-4zM10 11V7h4v4M12 7V4h3", ""],
		["Destroyer", "M2 15h20l-3 5H5zM6 15v-3h10v3M9 12V8h4v4M16 13h5M11 8V4", ""],
		["Sea Transport", "M2 14h20l-2 6H4zM5 14V9h6v5M13 14v-3h5v3", ""],
		["Amphibious Walker", "M4 9h16l-2 5H6zM8 9V6h6v3M7 14l-2 6M12 14v6M17 14l2 6M3 20h4M10 20h4M17 20h4", ""],
		["Carrier", "M2 13h20l-2 6H4zM4 13v-3h14v3M14 10V6h3v4M6 10h6", "Needs Tech"]]],
]

var COMMANDS := [
	["Move", "M", "M5 12h14M13 6l6 6-6 6"],
	["Stop", "S", "M6 6h12v12H6z"],
	["Hold position", "H", TAB_ICONS["defence"]],
	["Attack move", "A", "M5 12a7 7 0 1 0 14 0a7 7 0 1 0-14 0M12 2v5M12 17v5M2 12h5M17 12h5"],
	["Patrol", "P", "M4 12a8 8 0 0 1 14-5M20 12a8 8 0 0 1-14 5M18 3v4h-4M6 21v-4h4"],
	["Guard", "G", "M2 12s4-7 10-7 10 7 10 7-4 7-10 7S2 12 2 12zM9 12a3 3 0 1 0 6 0a3 3 0 1 0-6 0"],
	["Force fire", "F", "M12 2v4M12 18v4M2 12h4M18 12h4M8 12a4 4 0 1 0 8 0a4 4 0 1 0-8 0"],
	["Scatter", "X", "M5 9V5h4M15 5h4v4M19 15v4h-4M9 19H5v-4M9 9L5 5M15 9l4-4M15 15l4 4M9 15l-4 4"],
	["Waypoint mode", "Z", "M6 21V4M6 4h11l-3 4 3 4H6"],
	["Formation", "V", "M4 6h4v4H4zM10 6h4v4h-4zM16 6h4v4h-4zM7 14h4v4H7zM13 14h4v4h-4z"],
	["Select all of type", "W", "M4 4h6v6H4zM14 4h6v6h-6zM4 14h6v6H4zM14 14h6v6h-6z"],
	["Deploy", "D", "M12 3v12M7 10l5 5 5-5M4 21h16"],
]

const ITEM_KEYS := ["F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9"]
const MAX_EVENTS := 5
const EVENT_LIFETIME := 14.0

var faction_name := "Coalition"
var accent := Color("#4DA3FF")
var accent_soft := Color(0.302, 0.639, 1.0, 0.14)
var accent_ink := Color("#07111C")

var _root: Control
var _credits_label: Label
var _power_label: RichTextLabel
var _power_bar: PowerBar
var _clock_label: Label
var _alert: PanelContainer
var _alert_label: Label
var _alert_jump: Variant = null
var _countdown_box: VBoxContainer
var _events: VBoxContainer
var _group_buttons: Array = []
var _group_counts := {1: 0, 2: 0, 3: 0, 4: 0, 5: 0, 6: 0}
var _active_group := 0
var _command_buttons := {}
var _active_command := "Move"
var _tab_buttons := {}
var _tab := "vehicles"
var _tab_title: Label
var _queue_total: Label
var _item_grid: GridContainer
var _focus := ""
var _focus_name: Label
var _focus_queue: Label
var _focus_cost: Label
var _queue := {}  # item name -> count
var _progress := {}  # item name -> 0..1 for the item currently building
var _locks := {}  # item name -> lock reason ("" = unlocked); overrides BUILD_TABS
var _costs := {}  # item name -> [cost, seconds]
var _notes := {}  # item name -> what it is, for the tooltip
var _disabled_commands := {}  # command name -> true
var _status_dot: ColorRect
var _status_label: Label
var _portrait_note: Label
var _focus_hint: Label
var _minimap: MinimapOverlay

# Selection panel
var _sel_content: Control
var _sel_empty: Label
var _sel_name: Label
var _sel_kind: Label
var _sel_health_pct: Label
var _sel_health_fill: ColorRect
var _sel_stats := {}
var _sel_grid: GridContainer
var _garrison_panel: VBoxContainer
var _garrison_title: Label
var _garrison_count: Label
var _garrison_hint: Label
var _garrison_unload_btn: Button
var _garrison_grid: GridContainer
var _garrison_shows := ""
var _garrison_slot_bars := {}
var _build_panel: VBoxContainer
var _build_title: Label
var _build_status: Label
var _build_hint: Label
var _build_grid: GridContainer
var _build_shows := ""
var _build_cards := {}  # item_id -> Dictionary of child node refs
var _tactics_panel: PanelContainer
var _stance_buttons := {}  # int stance -> Button
var _spacing_buttons := {}  # int spacing -> Button
var _sidebar_buttons := {}  # "repair"/"sell"/"power" -> Button
var _sw_panel: PanelContainer
var _sw_name: Label
var _sw_status: Label
var _sw_fill: ColorRect
var _sw_btn: Button
var _sel_rank: VBoxContainer
var _portrait_icon: TextureRect


func _ready() -> void:
	layer = 10
	set_faction(MatchConfig.local_faction(), false)
	_root = Control.new()
	_root.name = "Root"
	_root.theme = UIStyle.get_ui_theme()
	_root.mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(UIStyle.full_rect(_root))
	_build_vignette()
	_build_top_bar()
	_build_countdown_banner()
	_build_event_feed()
	_build_superweapon_banner()
	_build_control_groups()
	_build_selection_panel()
	_build_sidebar()
	clear_selection()


# =============================================================================
# Public API
# =============================================================================

func set_faction(fname: String, rebuild: bool = true) -> void:
	var f := UIStyle.faction(fname)
	faction_name = fname if UIStyle.FACTIONS.has(fname) else "Coalition"
	accent = f["accent"]
	accent_soft = f["soft"]
	accent_ink = f["ink"]
	if rebuild and _root != null:
		for c in _root.get_children():
			c.queue_free()
		_command_buttons.clear()
		_tab_buttons.clear()
		_group_buttons.clear()
		_sel_stats.clear()
		_grid_shows = ""
		_garrison_shows = ""
		_garrison_slot_bars.clear()
		_build_shows = ""
		_build_cards.clear()
		_stance_buttons.clear()
		_spacing_buttons.clear()
		_sidebar_buttons.clear()
		_build_vignette()
		_build_top_bar()
		_build_countdown_banner()
		_build_event_feed()
		_build_superweapon_banner()
		_build_control_groups()
		_build_selection_panel()
		_build_sidebar()
		clear_selection()


func set_credits(amount: int) -> void:
	_credits_label.text = _thousands(amount)


func set_power(used: int, capacity: int) -> void:
	_power_label.text = "[font_size=24]%d[/font_size][color=#8494A3][font_size=18] / %d[/font_size][/color]" % [used, capacity]
	_power_bar.ratio = 0.0 if capacity <= 0 else float(used) / float(capacity)
	_power_bar.low_power = used > capacity
	_power_bar.tooltip_text = "Power use %d%%" % int(_power_bar.ratio * 100.0)


## Game clock in seconds.
func set_clock(seconds: float) -> void:
	var s := int(seconds)
	if s >= 3600:
		_clock_label.text = "%d:%02d:%02d" % [s / 3600, (s / 60) % 60, s % 60]
	else:
		_clock_label.text = "%d:%02d" % [s / 60, s % 60]


## Red alert pill in the top bar. Empty text hides it. Optional jump_pos (Vector3) makes it click-to-jump.
func set_alert(text: String, jump_pos: Variant = null) -> void:
	_alert_jump = jump_pos if jump_pos is Vector3 else null
	_alert_label.text = (text + "  ·  Click to view") if (text != "" and _alert_jump != null) else text
	_alert.visible = text != ""
	_alert.mouse_filter = Control.MOUSE_FILTER_STOP if _alert_jump != null else Control.MOUSE_FILTER_IGNORE
	_alert.mouse_default_cursor_shape = Control.CURSOR_POINTING_HAND if _alert_jump != null else Control.CURSOR_ARROW


## Displays active 5-minute no-construction-yard defeat countdowns under the top bar.
## entries: Array of {label: String, subtext: String, time: String, own: bool}
func set_countdowns(entries: Array) -> void:
	if _countdown_box == null:
		return
	for c in _countdown_box.get_children():
		c.queue_free()
	_countdown_box.visible = not entries.is_empty()
	for raw in entries:
		var e: Dictionary = raw
		var own: bool = bool(e.get("own", false))
		var p := PanelContainer.new()
		var bg := Color(0.28, 0.06, 0.06, 0.94) if own else Color(0.18, 0.13, 0.05, 0.92)
		var border := UIStyle.DANGER if own else UIStyle.WARN
		var box := UIStyle.box(bg, border, 2 if own else 1, 4)
		box.content_margin_left = 14
		box.content_margin_right = 14
		box.content_margin_top = 7
		box.content_margin_bottom = 7
		p.add_theme_stylebox_override("panel", box)
		p.mouse_filter = Control.MOUSE_FILTER_IGNORE
		var row := HBoxContainer.new()
		row.add_theme_constant_override("separation", 12)
		row.mouse_filter = Control.MOUSE_FILTER_IGNORE
		var icon := UIStyle.icon_rect("warning", UIStyle.DANGER_TEXT if own else UIStyle.WARN, 18, 2.0)
		row.add_child(_v_center(icon))
		if own:
			UIStyle.pulse(icon, 1.2)
		var col := VBoxContainer.new()
		col.add_theme_constant_override("separation", 1)
		col.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		col.mouse_filter = Control.MOUSE_FILTER_IGNORE
		col.add_child(UIStyle.title(str(e.get("label", "")), 13, UIStyle.DANGER_TEXT if own else UIStyle.WARN, 2))
		var sub := str(e.get("subtext", ""))
		if sub != "":
			col.add_child(UIStyle.label(sub, 12, UIStyle.TEXT_2))
		row.add_child(col)
		var tm := UIStyle.label(str(e.get("time", "5:00")), 20, Color.WHITE if own else UIStyle.WARN, UIStyle.display_font(700))
		tm.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
		row.add_child(tm)
		p.add_child(row)
		_countdown_box.add_child(p)


## kind: "good" (faction colour), "danger" (red) or "info" (grey).
## Optional jump_pos (Vector3) turns the toast into a click-to-jump alert.
func add_event(text: String, kind: String = "info", jump_pos: Variant = null) -> void:
	var colour := UIStyle.TEXT_3
	if kind == "good":
		colour = accent
	elif kind == "danger":
		colour = UIStyle.DANGER
	var clickable := jump_pos is Vector3
	var p := PanelContainer.new()
	var base_bg := Color(0.11, 0.045, 0.05, 0.90) if (clickable and kind == "danger") else Color(0.031, 0.043, 0.059, 0.84 if clickable else 0.78)
	var b := UIStyle.box(base_bg, colour if clickable else Color.TRANSPARENT, 1 if clickable else 0, 3 if clickable else 0)
	b.content_margin_left = 12
	b.content_margin_right = 12
	b.content_margin_top = 7
	b.content_margin_bottom = 7
	p.add_theme_stylebox_override("panel", b)
	p.mouse_filter = Control.MOUSE_FILTER_STOP if clickable else Control.MOUSE_FILTER_IGNORE
	if clickable:
		p.mouse_default_cursor_shape = Control.CURSOR_POINTING_HAND
		p.tooltip_text = "Click to jump camera to this location"
		var target_pos: Vector3 = jump_pos
		p.gui_input.connect(func(ev: InputEvent):
			if ev is InputEventMouseButton and ev.pressed and ev.button_index == MOUSE_BUTTON_LEFT:
				jump_requested.emit(target_pos)
				get_viewport().set_input_as_handled()
		)
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", 12)
	row.mouse_filter = Control.MOUSE_FILTER_IGNORE
	var dot := ColorRect.new()
	dot.color = colour
	dot.custom_minimum_size = Vector2(7, 7)
	dot.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	dot.rotation_degrees = 45
	dot.pivot_offset = Vector2(3.5, 3.5)
	dot.mouse_filter = Control.MOUSE_FILTER_IGNORE
	row.add_child(dot)
	var clk := UIStyle.label(_clock_label.text, 13, UIStyle.TEXT_MUTED, UIStyle.display_font(600))
	clk.mouse_filter = Control.MOUSE_FILTER_IGNORE
	row.add_child(clk)
	var t := UIStyle.label(text, 14, UIStyle.TEXT)
	t.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	t.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	t.mouse_filter = Control.MOUSE_FILTER_IGNORE
	row.add_child(t)
	if clickable:
		var tag := UIStyle.label("VIEW", 11, colour, UIStyle.display_font(700))
		tag.size_flags_vertical = Control.SIZE_SHRINK_CENTER
		tag.mouse_filter = Control.MOUSE_FILTER_IGNORE
		row.add_child(tag)
	p.add_child(row)
	_events.add_child(p)
	_events.move_child(p, 0)
	while _events.get_child_count() > MAX_EVENTS:
		var old := _events.get_child(_events.get_child_count() - 1)
		_events.remove_child(old)
		old.queue_free()
	var tw := p.create_tween()
	tw.tween_interval(EVENT_LIFETIME + (4.0 if clickable else 0.0))
	tw.tween_property(p, "modulate:a", 0.0, 0.6)
	tw.tween_callback(p.queue_free)


## Unit count shown on a control group button (0 shows "–").
func set_control_group(group: int, count: int) -> void:
	_group_counts[group] = count
	_refresh_groups()


func set_active_control_group(group: int) -> void:
	_active_group = group
	_refresh_groups()


## Always-visible Superweapon charge / fire banner (hidden when info is empty).
func set_superweapon(info: Dictionary) -> void:
	if _sw_panel == null:
		return
	if info.is_empty():
		_sw_panel.visible = false
		return
	_sw_panel.visible = true
	_sw_name.text = str(info.get("name", "SUPERWEAPON")).to_upper()
	_sw_status.text = str(info.get("status", ""))
	_sw_btn.text = str(info.get("button", "FIRE SUPERWEAPON (G)"))
	var state: String = str(info.get("state", "charging"))
	var prog: float = clampf(float(info.get("progress", 0.0)), 0.0, 1.0)
	_sw_fill.anchor_right = prog
	var bar_col := accent
	var border_col := UIStyle.LINE_3
	var btn_bg := UIStyle.PANEL
	var txt_col := UIStyle.TEXT_2
	if state == "ready":
		bar_col = UIStyle.GOOD
		border_col = accent
		btn_bg = UIStyle.SEL_BG
		txt_col = Color.WHITE
	elif state == "armed":
		bar_col = UIStyle.WARN
		border_col = UIStyle.WARN
		btn_bg = Color(0.24, 0.18, 0.06, 0.96)
		txt_col = UIStyle.WARN
	elif state == "danger":
		bar_col = UIStyle.DANGER
		border_col = UIStyle.DANGER
		btn_bg = Color(0.20, 0.07, 0.07, 0.92)
		txt_col = UIStyle.DANGER_TEXT
	_sw_fill.color = bar_col
	_sw_status.add_theme_color_override("font_color", bar_col if state != "charging" else accent)
	var pbox := _sw_panel.get_theme_stylebox("panel") as StyleBoxFlat
	if pbox != null:
		pbox.border_color = border_col
	UIStyle.style_button(_sw_btn, btn_bg, border_col, 2 if state in ["ready", "armed"] else 1)
	_sw_btn.add_theme_color_override("font_color", txt_col)
	_sw_btn.icon = UIStyle.icon("M12 2v4M12 18v4M2 12h4M18 12h4M8 12a4 4 0 1 0 8 0a4 4 0 1 0-8 0", txt_col, 18, 2.0)


## Highlights Repair, Sell or Power in the right sidebar when armed, and updates their tooltips.
func set_sidebar_mode(mode: String, sell_tip: String = "", power_tip: String = "", repair_tip: String = "") -> void:
	var keys := [["repair", "wrench"], ["sell", "credits"], ["power", "power"]]
	for k in keys:
		var id: String = k[0]
		if not _sidebar_buttons.has(id):
			continue
		var b: Button = _sidebar_buttons[id]
		var on := id == mode
		b.icon = UIStyle.icon(k[1], accent if on else UIStyle.TEXT, 18, 2.0)
		UIStyle.style_button(b, UIStyle.SEL_BG if on else UIStyle.PANEL, accent if on else UIStyle.LINE_3, 2 if on else 1)
		b.add_theme_color_override("font_color", accent if on else UIStyle.TEXT)
	if _sidebar_buttons.has("repair") and repair_tip != "":
		(_sidebar_buttons["repair"] as Button).tooltip_text = repair_tip
	if _sidebar_buttons.has("sell") and sell_tip != "":
		(_sidebar_buttons["sell"] as Button).tooltip_text = sell_tip
	if _sidebar_buttons.has("power") and power_tip != "":
		(_sidebar_buttons["power"] as Button).tooltip_text = power_tip


func set_active_command(command: String) -> void:
	_active_command = command
	_refresh_commands()


## info keys: name, kind ("Vehicle"), healths (Array of 0..100 per unit),
## icon (path or ICON key), stats {Armour, Damage, Strong vs, Weak vs}, rank (0..3)
func set_selection(info: Dictionary) -> void:
	var healths: Array = info.get("healths", [])
	if healths.is_empty():
		clear_selection()
		return
	_sel_content.visible = true
	_sel_empty.visible = false
	_sel_name.text = info.get("name", "")
	_sel_kind.text = "%s · %d selected" % [info.get("kind", "Unit"), healths.size()]
	var total := 0.0
	for h in healths:
		total += float(h)
	var avg := total / healths.size()
	_sel_health_pct.text = "%d%%" % roundi(avg)
	_sel_health_pct.add_theme_color_override("font_color", _hp_text_colour(avg))
	_sel_health_fill.color = _hp_colour(avg)
	_sel_health_fill.anchor_right = avg / 100.0
	var stats: Dictionary = info.get("stats", {})
	for k in _sel_stats.keys():
		(_sel_stats[k] as Label).text = stats.get(k, "–")
	var icon_path: String = info.get("icon", "tank_small")
	_portrait_icon.texture = UIStyle.icon(icon_path, Color("#C9D4DE"), 120, 1.2)
	_portrait_note.text = info.get("note", "[UNIT PORTRAIT]")
	var rank: int = info.get("rank", 0)
	for i in _sel_rank.get_child_count():
		(_sel_rank.get_child(i) as CanvasItem).visible = i < rank
	if info.has("garrison") and info["garrison"] is Dictionary:
		_sel_grid.visible = false
		_build_panel.visible = false
		_garrison_panel.visible = true
		_fill_garrison_slots(info["garrison"])
	elif info.has("buildables") and info["buildables"] is Dictionary:
		_sel_grid.visible = false
		_garrison_panel.visible = false
		_build_panel.visible = true
		_fill_selection_buildables(info["buildables"])
	else:
		_garrison_panel.visible = false
		_build_panel.visible = false
		_sel_grid.visible = true
		_fill_selection_grid(healths, icon_path, str(info.get("name", "")))
	if info.has("tactics") and info["tactics"] is Dictionary:
		_tactics_panel.visible = true
		var t: Dictionary = info["tactics"]
		_refresh_tactics(int(t.get("stance", 0)), int(t.get("spacing", 0)))
	else:
		_tactics_panel.visible = false


func clear_selection() -> void:
	_sel_content.visible = false
	_sel_empty.visible = true


## Everything about the build items in one go, once per update: item name ->
## {lock, count, progress (-1 = none building), cost, seconds, note}.
func set_items(states: Dictionary) -> void:
	for item_name in states:
		var s: Dictionary = states[item_name]
		_locks[item_name] = s["lock"]
		_costs[item_name] = [s["cost"], s["seconds"]]
		_notes[item_name] = s["note"]
		if s["count"] > 0:
			_queue[item_name] = s["count"]
		else:
			_queue.erase(item_name)
		if s["progress"] >= 0.0:
			_progress[item_name] = s["progress"]
		else:
			_progress.erase(item_name)
	_refresh_items()


func select_tab(id: String) -> void:
	_select_tab(id)


## Greys out the commands the selection can't use. Only a hint: pressing one still emits.
func set_disabled_commands(names: Array) -> void:
	_disabled_commands.clear()
	for n in names:
		_disabled_commands[n] = true
	_refresh_commands()


## Small status beside the faction name; good = green dot, else red.
func set_status(text: String, good: bool) -> void:
	_status_label.text = text
	_status_dot.color = UIStyle.GOOD if good else UIStyle.DANGER


## Live minimap picture. map_rect is where the map lies inside it (0..1), so a map of another
## shape can have a border. Clicks and overlay positions then count across the map alone.
func set_minimap_live(tex: Texture2D, map_rect: Rect2) -> void:
	var img := _minimap.get_parent().get_child(0) as TextureRect
	img.texture = tex
	img.stretch_mode = TextureRect.STRETCH_SCALE
	_minimap.map_rect = map_rect


## Locks or unlocks a build item. reason = "" unlocks, e.g. "Needs Radar" locks.
func set_item_lock(item_name: String, reason: String) -> void:
	_locks[item_name] = reason
	_refresh_items()


func set_item_cost(item_name: String, cost: int, seconds: float) -> void:
	_costs[item_name] = [cost, seconds]
	_refresh_focus()


## Number of item_name waiting in the queue (including the one building).
func set_queue_count(item_name: String, count: int) -> void:
	if count <= 0:
		_queue.erase(item_name)
		_progress.erase(item_name)
	else:
		_queue[item_name] = count
	_refresh_items()


## Build progress 0..1 of the item at the front of its queue.
func set_build_progress(item_name: String, progress: float) -> void:
	_progress[item_name] = clampf(progress, 0.0, 1.0)
	_refresh_items()


func get_queue_count(item_name: String) -> int:
	return int(_queue.get(item_name, 0))


func is_item_locked(item_name: String) -> bool:
	return _lock_reason(item_name) != ""


func set_minimap_texture(tex: Texture2D) -> void:
	_minimap.get_parent().get_child(0).set("texture", tex)


## Minimap overlay data, all positions normalised 0..1.
## own_base / enemy_bases: Vector2 positions; own_units / enemy_units: Vector2 arrays;
## camera: Rect2; ping: Vector2 or null.
func set_minimap(data: Dictionary) -> void:
	_minimap.data = data
	_minimap.queue_redraw()


func is_point_over_ui(screen_pos: Vector2) -> bool:
	for c in _root.get_children():
		if c is Control and (c as Control).mouse_filter == Control.MOUSE_FILTER_STOP and (c as Control).visible:
			if (c as Control).get_global_rect().has_point(screen_pos):
				return true
	return false


# =============================================================================
# Build
# =============================================================================

func _build_vignette() -> void:
	var v := ColorRect.new()
	var sh := Shader.new()
	sh.code = """
shader_type canvas_item;
void fragment() {
	vec2 p = (UV - vec2(0.42, 0.45)) / vec2(0.7, 0.75);
	float d = length(p);
	COLOR = vec4(0.016, 0.027, 0.039, smoothstep(0.55, 1.0, d) * 0.62);
}
"""
	var m := ShaderMaterial.new()
	m.shader = sh
	v.material = m
	v.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_root.add_child(UIStyle.full_rect(v))


func _bar_box(top_to_bottom: Array, border_side: String) -> StyleBoxFlat:
	var s := UIStyle.box(top_to_bottom[0])
	s.border_color = UIStyle.LINE_3
	match border_side:
		"bottom":
			s.border_width_bottom = 1
		"top":
			s.border_width_top = 1
		"left":
			s.border_width_left = 1
	return s


func _build_top_bar() -> void:
	var bar := Panel.new()
	bar.name = "TopBar"
	bar.anchor_right = 1.0
	bar.offset_right = -SIDEBAR_W
	bar.offset_bottom = 60
	bar.add_theme_stylebox_override("panel", _bar_box([Color(0.067, 0.086, 0.11, 0.97)], "bottom"))
	_root.add_child(bar)
	var grad := UIStyle.gradient_rect([[0.0, Color(0, 0, 0, 0)], [1.0, Color(0, 0, 0, 0.25)]], true)
	bar.add_child(UIStyle.full_rect(grad))

	var row := HBoxContainer.new()
	row.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	row.offset_left = 24
	row.offset_right = -16
	row.add_theme_constant_override("separation", 20)
	bar.add_child(row)

	# Resources
	var res := HBoxContainer.new()
	res.add_theme_constant_override("separation", 28)
	res.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	row.add_child(res)
	var credits := _resource_block("credits", "Credits")
	_credits_label = credits[1]
	res.add_child(credits[0])
	var div := ColorRect.new()
	div.color = UIStyle.LINE_2
	div.custom_minimum_size = Vector2(1, 32)
	div.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	res.add_child(div)
	var power_row := HBoxContainer.new()
	power_row.add_theme_constant_override("separation", 12)
	power_row.add_child(_v_center(UIStyle.icon_rect("power", accent, 24, 2.0)))
	var pcol := VBoxContainer.new()
	pcol.alignment = BoxContainer.ALIGNMENT_CENTER
	pcol.add_theme_constant_override("separation", 2)
	var pl := RichTextLabel.new()
	pl.bbcode_enabled = true
	pl.fit_content = true
	pl.scroll_active = false
	pl.autowrap_mode = TextServer.AUTOWRAP_OFF
	pl.custom_minimum_size = Vector2(110, 0)
	pl.add_theme_font_override("normal_font", UIStyle.display_font(700))
	pl.add_theme_font_size_override("normal_font_size", 24)
	pl.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_power_label = pl
	pcol.add_child(pl)
	pcol.add_child(UIStyle.caption("Power", 12, UIStyle.TEXT_MUTED, 2))
	power_row.add_child(pcol)
	_power_bar = PowerBar.new()
	_power_bar.accent = accent
	_power_bar.custom_minimum_size = Vector2(130, 22)
	_power_bar.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	power_row.add_child(_power_bar)
	res.add_child(power_row)

	# Clock + alert
	var mid := HBoxContainer.new()
	mid.add_theme_constant_override("separation", 20)
	row.add_child(mid)
	var clock := HBoxContainer.new()
	clock.add_theme_constant_override("separation", 8)
	clock.add_child(_v_center(UIStyle.icon_rect("clock", UIStyle.TEXT_MUTED, 18, 2.0)))
	_clock_label = UIStyle.label("0:00", 22, UIStyle.TEXT, UIStyle.display_font(600))
	_clock_label.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	_clock_label.size_flags_vertical = Control.SIZE_FILL
	clock.add_child(_clock_label)
	mid.add_child(clock)
	_alert = PanelContainer.new()
	var ab := UIStyle.box(Color(0.898, 0.325, 0.294, 0.14), Color(1.0, 0.42, 0.38, 0.5), 1, 8)
	ab.corner_radius_top_right = 0
	ab.corner_radius_bottom_left = 0
	ab.corner_radius_top_left = 8
	ab.corner_radius_bottom_right = 8
	ab.content_margin_left = 14
	ab.content_margin_right = 14
	_alert.add_theme_stylebox_override("panel", ab)
	_alert.custom_minimum_size = Vector2(0, 34)
	_alert.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	var arow := HBoxContainer.new()
	arow.add_theme_constant_override("separation", 10)
	var warn := UIStyle.icon_rect("warning", UIStyle.DANGER_TEXT, 16, 2.0)
	arow.add_child(_v_center(warn))
	UIStyle.pulse(warn, 1.6)
	_alert_label = UIStyle.label("", 14, UIStyle.DANGER_TEXT, UIStyle.body_font(500))
	_alert_label.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	_alert_label.size_flags_vertical = Control.SIZE_FILL
	arow.add_child(_alert_label)
	_alert.add_child(arow)
	_alert.visible = false
	_alert.gui_input.connect(func(ev: InputEvent):
		if _alert_jump is Vector3 and ev is InputEventMouseButton and ev.pressed and ev.button_index == MOUSE_BUTTON_LEFT:
			jump_requested.emit(_alert_jump)
			get_viewport().set_input_as_handled()
	)
	mid.add_child(_alert)

	var spacer := Control.new()
	spacer.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	row.add_child(spacer)

	# Buttons
	var btns := HBoxContainer.new()
	btns.add_theme_constant_override("separation", 8)
	var obj := Button.new()
	obj.text = "Objectives"
	obj.icon = UIStyle.icon("flag", UIStyle.TEXT, 18, 2.0)
	obj.custom_minimum_size = Vector2(0, 44)
	obj.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	obj.add_theme_font_size_override("font_size", 14)
	obj.add_theme_constant_override("h_separation", 8)
	_style_hud_button(obj, false)
	obj.pressed.connect(func(): objectives_pressed.emit())
	btns.add_child(obj)
	var menu := Button.new()
	menu.icon = UIStyle.icon("menu", UIStyle.TEXT, 20, 2.0)
	menu.tooltip_text = "Game menu (Esc)"
	menu.custom_minimum_size = Vector2(44, 44)
	menu.icon_alignment = HORIZONTAL_ALIGNMENT_CENTER
	menu.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	_style_hud_button(menu, false)
	menu.pressed.connect(func(): menu_pressed.emit())
	# Buttons in a match never take keyboard focus: Tab, arrows and Space belong to the game.
	obj.focus_mode = Control.FOCUS_NONE
	menu.focus_mode = Control.FOCUS_NONE
	btns.add_child(menu)
	row.add_child(btns)

	set_credits(0)
	set_power(0, 0)


func _resource_block(icon_key: String, caption: String) -> Array:
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", 12)
	row.add_child(_v_center(UIStyle.icon_rect(icon_key, accent, 24, 2.0)))
	var col := VBoxContainer.new()
	col.alignment = BoxContainer.ALIGNMENT_CENTER
	col.add_theme_constant_override("separation", 2)
	var value := UIStyle.label("0", 24, UIStyle.TEXT, UIStyle.display_font(700, 1))
	col.add_child(value)
	col.add_child(UIStyle.caption(caption, 12, UIStyle.TEXT_MUTED, 2))
	row.add_child(col)
	return [row, value]


func _v_center(c: Control) -> Control:
	c.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	return c


func _style_hud_button(b: Button, active: bool) -> void:
	var bg := UIStyle.SEL_BG if active else UIStyle.PANEL
	var border := accent if active else UIStyle.LINE_3
	UIStyle.style_button(b, bg, border, 1)
	var n := b.get_theme_stylebox("normal") as StyleBoxFlat
	var h := b.get_theme_stylebox("hover") as StyleBoxFlat
	for s in [n, h]:
		s.set_corner_radius_all(3)
		s.content_margin_left = 14
		s.content_margin_right = 14


func _build_countdown_banner() -> void:
	_countdown_box = VBoxContainer.new()
	_countdown_box.name = "YardCountdownBanner"
	_countdown_box.anchor_left = 0.5
	_countdown_box.anchor_right = 0.5
	_countdown_box.offset_left = -380
	_countdown_box.offset_right = 180
	_countdown_box.offset_top = 72
	_countdown_box.offset_bottom = 140
	_countdown_box.add_theme_constant_override("separation", 6)
	_countdown_box.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_countdown_box.visible = false
	_root.add_child(_countdown_box)


func _build_event_feed() -> void:
	_events = VBoxContainer.new()
	_events.name = "EventFeed"
	_events.add_theme_constant_override("separation", 4)
	_events.mouse_filter = Control.MOUSE_FILTER_IGNORE
	UIStyle.place(_events, Vector2(24, 80), Vector2(420, 0))
	_root.add_child(_events)


func _build_superweapon_banner() -> void:
	_sw_panel = PanelContainer.new()
	_sw_panel.name = "SuperweaponBanner"
	_sw_panel.anchor_left = 1.0
	_sw_panel.anchor_right = 1.0
	_sw_panel.offset_left = -SIDEBAR_W - 296
	_sw_panel.offset_right = -SIDEBAR_W - 20
	_sw_panel.offset_top = 74
	_sw_panel.offset_bottom = 178
	var box := UIStyle.box(Color(0.055, 0.075, 0.098, 0.95), UIStyle.LINE_3, 2, 4)
	box.content_margin_left = 12
	box.content_margin_right = 12
	box.content_margin_top = 10
	box.content_margin_bottom = 10
	_sw_panel.add_theme_stylebox_override("panel", box)
	_sw_panel.visible = false
	var col := VBoxContainer.new()
	col.add_theme_constant_override("separation", 7)
	var head := HBoxContainer.new()
	_sw_name = UIStyle.title("SUPERWEAPON", 14, UIStyle.TEXT, 2)
	_sw_name.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	head.add_child(_sw_name)
	_sw_status = UIStyle.label("", 13, accent, UIStyle.display_font(700))
	head.add_child(_sw_status)
	col.add_child(head)
	var track := ColorRect.new()
	track.color = Color("#1A222A")
	track.custom_minimum_size = Vector2(0, 8)
	track.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_sw_fill = ColorRect.new()
	_sw_fill.anchor_bottom = 1.0
	_sw_fill.anchor_right = 0.0
	_sw_fill.color = accent
	_sw_fill.mouse_filter = Control.MOUSE_FILTER_IGNORE
	track.add_child(_sw_fill)
	col.add_child(track)
	_sw_btn = Button.new()
	_sw_btn.text = "FIRE SUPERWEAPON (G)"
	_sw_btn.custom_minimum_size = Vector2(0, 38)
	_sw_btn.add_theme_font_size_override("font_size", 13)
	_sw_btn.add_theme_constant_override("h_separation", 8)
	_sw_btn.focus_mode = Control.FOCUS_NONE
	_sw_btn.tooltip_text = "Click to arm superweapon, then left-click target on the map (G)"
	_sw_btn.pressed.connect(func(): superweapon_pressed.emit())
	col.add_child(_sw_btn)
	_sw_panel.add_child(col)
	_root.add_child(_sw_panel)


func _build_control_groups() -> void:
	var row := HBoxContainer.new()
	row.name = "ControlGroups"
	row.add_theme_constant_override("separation", 6)
	row.anchor_top = 1.0
	row.anchor_bottom = 1.0
	row.offset_left = 24
	row.offset_top = -240 - 44
	row.offset_bottom = -240
	row.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_root.add_child(row)
	for n in range(1, 7):
		var b := Button.new()
		b.custom_minimum_size = Vector2(68, 44)
		b.tooltip_text = "Control group %d (Ctrl+%d sets it)" % [n, n]
		b.focus_mode = Control.FOCUS_NONE
		var inner := HBoxContainer.new()
		inner.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
		inner.alignment = BoxContainer.ALIGNMENT_CENTER
		inner.add_theme_constant_override("separation", 8)
		var num := UIStyle.label(str(n), 20, UIStyle.TEXT, UIStyle.display_font(700))
		num.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
		num.size_flags_vertical = Control.SIZE_FILL
		var cnt := UIStyle.label("–", 13, UIStyle.TEXT_3)
		cnt.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
		cnt.size_flags_vertical = Control.SIZE_FILL
		inner.add_child(num)
		inner.add_child(cnt)
		b.add_child(inner)
		UIStyle.passthrough(b)
		b.pressed.connect(_on_group_pressed.bind(n))
		row.add_child(b)
		_group_buttons.append([b, num, cnt])
	_refresh_groups()


func _on_group_pressed(n: int) -> void:
	_active_group = n
	_refresh_groups()
	control_group_selected.emit(n)


func _refresh_groups() -> void:
	for i in _group_buttons.size():
		var n := i + 1
		var parts: Array = _group_buttons[i]
		var b: Button = parts[0]
		var on := n == _active_group
		UIStyle.style_button(b, UIStyle.SEL_BG if on else Color(0.039, 0.051, 0.067, 0.92), accent if on else UIStyle.LINE_3, 1)
		(parts[1] as Label).add_theme_color_override("font_color", accent if on else UIStyle.TEXT)
		var c: int = _group_counts.get(n, 0)
		(parts[2] as Label).text = "×%d" % c if c > 0 else "–"


func _build_selection_panel() -> void:
	var p := Panel.new()
	p.name = "SelectionPanel"
	p.anchor_top = 1.0
	p.anchor_bottom = 1.0
	p.anchor_right = 1.0
	p.offset_top = -224
	p.offset_right = -SIDEBAR_W
	p.add_theme_stylebox_override("panel", _bar_box([Color(0.075, 0.098, 0.125, 0.98)], "top"))
	_root.add_child(p)
	p.add_child(UIStyle.full_rect(UIStyle.gradient_rect([[0.0, Color(0, 0, 0, 0)], [1.0, Color(0, 0, 0, 0.3)]], true)))
	var strip := ColorRect.new()
	strip.color = accent
	UIStyle.place(strip, Vector2(24, -2), Vector2(192, 3))
	p.add_child(strip)

	_sel_empty = UIStyle.caption("No units selected", 14, UIStyle.TEXT_MUTED, 2)
	_sel_empty.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	_sel_empty.offset_left = 24
	_sel_empty.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	p.add_child(_sel_empty)

	var row := HBoxContainer.new()
	row.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	row.offset_left = 24
	row.offset_right = -24
	row.offset_top = 16
	row.offset_bottom = -16
	row.add_theme_constant_override("separation", 24)
	p.add_child(row)
	_sel_content = row

	# Portrait
	var portrait := Panel.new()
	portrait.custom_minimum_size = Vector2(192, 192)
	portrait.add_theme_stylebox_override("panel", UIStyle.box(UIStyle.PANEL_DEEP, UIStyle.LINE_3, 1))
	_portrait_icon = TextureRect.new()
	_portrait_icon.stretch_mode = TextureRect.STRETCH_KEEP_CENTERED
	portrait.add_child(UIStyle.full_rect(_portrait_icon))
	portrait.add_child(UIStyle.full_rect(UIStyle.scanlines(0.28, 3.0)))
	var ph := UIStyle.label("[UNIT PORTRAIT]", 12, UIStyle.TEXT_MUTED, UIStyle.body_font(400, 1))
	UIStyle.place(ph, Vector2(10, 166))
	portrait.add_child(ph)
	_portrait_note = ph
	_sel_rank = VBoxContainer.new()
	_sel_rank.add_theme_constant_override("separation", 1)
	UIStyle.place(_sel_rank, Vector2(162, 10))
	for i in 3:
		var chev := TextureRect.new()
		chev.texture = UIStyle.svg_texture("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"20\" height=\"9\" viewBox=\"0 0 20 9\"><path d=\"M1 8l9-6 9 6\" fill=\"none\" stroke=\"#%s\" stroke-width=\"2.5\"/></svg>" % accent.to_html(false))
		_sel_rank.add_child(chev)
	portrait.add_child(_sel_rank)
	row.add_child(portrait)

	# Info
	var info := VBoxContainer.new()
	info.custom_minimum_size = Vector2(320, 0)
	info.add_theme_constant_override("separation", 14)
	var names := VBoxContainer.new()
	names.add_theme_constant_override("separation", 4)
	_sel_name = UIStyle.label("", 28, UIStyle.TEXT, UIStyle.display_font(700))
	_sel_name.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	names.add_child(_sel_name)
	_sel_kind = UIStyle.caption("", 13, UIStyle.TEXT_MUTED, 2)
	names.add_child(_sel_kind)
	info.add_child(names)
	var hp := VBoxContainer.new()
	hp.add_theme_constant_override("separation", 6)
	var hp_head := HBoxContainer.new()
	var hp_l := UIStyle.label("Group health", 13, UIStyle.TEXT_3)
	hp_l.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	hp_head.add_child(hp_l)
	_sel_health_pct = UIStyle.label("", 16, UIStyle.GOOD_TEXT, UIStyle.display_font(600))
	hp_head.add_child(_sel_health_pct)
	hp.add_child(hp_head)
	var track := ColorRect.new()
	track.color = Color("#1A222A")
	track.custom_minimum_size = Vector2(0, 12)
	_sel_health_fill = ColorRect.new()
	_sel_health_fill.anchor_bottom = 1.0
	_sel_health_fill.anchor_right = 1.0
	track.add_child(_sel_health_fill)
	hp.add_child(track)
	info.add_child(hp)
	var stats := GridContainer.new()
	stats.columns = 2
	stats.add_theme_constant_override("h_separation", 16)
	stats.add_theme_constant_override("v_separation", 10)
	for k in ["Armour", "Damage", "Strong vs", "Weak vs"]:
		var cell := VBoxContainer.new()
		cell.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		cell.add_theme_constant_override("separation", 0)
		cell.add_child(UIStyle.caption(k, 12, UIStyle.TEXT_MUTED, 1))
		var v := UIStyle.label("–", 14, UIStyle.TEXT)
		v.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
		cell.add_child(v)
		_sel_stats[k] = v
		stats.add_child(cell)
	info.add_child(stats)
	row.add_child(info)

	# Selected units grid
	_sel_grid = GridContainer.new()
	_sel_grid.columns = 6
	_sel_grid.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_sel_grid.add_theme_constant_override("h_separation", 8)
	_sel_grid.add_theme_constant_override("v_separation", 8)
	row.add_child(_sel_grid)

	# Garrison / cargo slots (replaces _sel_grid when a single bunker, tunnel, or transport is selected)
	_garrison_panel = VBoxContainer.new()
	_garrison_panel.name = "GarrisonPanel"
	_garrison_panel.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_garrison_panel.size_flags_vertical = Control.SIZE_FILL
	_garrison_panel.add_theme_constant_override("separation", 8)
	_garrison_panel.visible = false
	var ghead := HBoxContainer.new()
	ghead.custom_minimum_size = Vector2(0, 34)
	ghead.add_theme_constant_override("separation", 12)
	_garrison_title = UIStyle.title("GARRISON", 15, UIStyle.TEXT, 2)
	_garrison_title.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	_garrison_title.size_flags_vertical = Control.SIZE_FILL
	ghead.add_child(_garrison_title)
	_garrison_count = UIStyle.label("0 / 5", 16, accent, UIStyle.display_font(700))
	_garrison_count.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	_garrison_count.size_flags_vertical = Control.SIZE_FILL
	ghead.add_child(_garrison_count)
	_garrison_hint = UIStyle.label("", 12, UIStyle.TEXT_MUTED)
	_garrison_hint.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	_garrison_hint.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_garrison_hint.size_flags_vertical = Control.SIZE_FILL
	_garrison_hint.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	ghead.add_child(_garrison_hint)
	_garrison_unload_btn = Button.new()
	_garrison_unload_btn.text = "Unload All"
	_garrison_unload_btn.icon = UIStyle.icon("M12 15V3M7 8l5-5 5 5M4 21h16", UIStyle.TEXT, 16, 2.0)
	_garrison_unload_btn.custom_minimum_size = Vector2(126, 32)
	_garrison_unload_btn.add_theme_font_size_override("font_size", 13)
	_garrison_unload_btn.add_theme_constant_override("h_separation", 6)
	_garrison_unload_btn.tooltip_text = "Unload all garrisoned units (U)"
	_garrison_unload_btn.focus_mode = Control.FOCUS_NONE
	_garrison_unload_btn.pressed.connect(func(): unload_all_pressed.emit())
	ghead.add_child(_garrison_unload_btn)
	_garrison_panel.add_child(ghead)

	_garrison_grid = GridContainer.new()
	_garrison_grid.columns = 5
	_garrison_grid.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_garrison_grid.size_flags_vertical = Control.SIZE_EXPAND_FILL
	_garrison_grid.add_theme_constant_override("h_separation", 8)
	_garrison_grid.add_theme_constant_override("v_separation", 8)
	_garrison_panel.add_child(_garrison_grid)
	row.add_child(_garrison_panel)

	# Building production / unlocked-structures panel (replaces _sel_grid when a building with buildables is selected)
	_build_panel = VBoxContainer.new()
	_build_panel.name = "BuildPanel"
	_build_panel.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_build_panel.size_flags_vertical = Control.SIZE_FILL
	_build_panel.add_theme_constant_override("separation", 6)
	_build_panel.visible = false
	var bhead := HBoxContainer.new()
	bhead.custom_minimum_size = Vector2(0, 26)
	bhead.add_theme_constant_override("separation", 12)
	_build_title = UIStyle.title("BUILD", 15, UIStyle.TEXT, 2)
	_build_title.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	_build_title.size_flags_vertical = Control.SIZE_FILL
	bhead.add_child(_build_title)
	_build_status = UIStyle.label("", 13, accent, UIStyle.display_font(600))
	_build_status.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	_build_status.size_flags_vertical = Control.SIZE_FILL
	bhead.add_child(_build_status)
	_build_hint = UIStyle.label("", 12, UIStyle.TEXT_MUTED)
	_build_hint.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	_build_hint.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
	_build_hint.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_build_hint.size_flags_vertical = Control.SIZE_FILL
	_build_hint.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	bhead.add_child(_build_hint)
	_build_panel.add_child(bhead)

	var bscroll := ScrollContainer.new()
	bscroll.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	bscroll.size_flags_vertical = Control.SIZE_EXPAND_FILL
	bscroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	_build_grid = GridContainer.new()
	_build_grid.columns = 5
	_build_grid.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_build_grid.add_theme_constant_override("h_separation", 6)
	_build_grid.add_theme_constant_override("v_separation", 6)
	bscroll.add_child(_build_grid)
	_build_panel.add_child(bscroll)
	row.add_child(_build_panel)

	# Unit stance & formation spacing strip (visible when friendly mobile units are selected)
	_tactics_panel = PanelContainer.new()
	_tactics_panel.name = "TacticsPanel"
	_tactics_panel.custom_minimum_size = Vector2(210, 192)
	var tbox := UIStyle.box(UIStyle.PANEL_DEEP, UIStyle.LINE_2, 1, 2)
	tbox.content_margin_left = 10
	tbox.content_margin_right = 10
	tbox.content_margin_top = 8
	tbox.content_margin_bottom = 8
	_tactics_panel.add_theme_stylebox_override("panel", tbox)
	_tactics_panel.visible = false
	var tcol := VBoxContainer.new()
	tcol.add_theme_constant_override("separation", 6)
	tcol.add_child(UIStyle.caption("STANCE", 11, UIStyle.TEXT_MUTED, 2))
	var sgrid := GridContainer.new()
	sgrid.columns = 2
	sgrid.add_theme_constant_override("h_separation", 5)
	sgrid.add_theme_constant_override("v_separation", 5)
	var stances := [
		[2, "Aggressive", "Aggressive: pursue enemies freely without returning"],
		[0, "Guard", "Guard (default): defend area and return after chasing"],
		[1, "Hold Pos", "Hold Position (H): shoot enemies in range, never chase"],
		[3, "Hold Fire", "Hold Fire: stay passive unless ordered to attack"],
	]
	for st in stances:
		var sid: int = st[0]
		var sb := Button.new()
		sb.text = st[1]
		sb.tooltip_text = st[2]
		sb.custom_minimum_size = Vector2(0, 32)
		sb.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		sb.add_theme_font_size_override("font_size", 12)
		sb.focus_mode = Control.FOCUS_NONE
		sb.pressed.connect(func(): stance_selected.emit(sid))
		sgrid.add_child(sb)
		_stance_buttons[sid] = sb
	tcol.add_child(sgrid)

	var tdiv := ColorRect.new()
	tdiv.color = UIStyle.LINE_1
	tdiv.custom_minimum_size = Vector2(0, 1)
	tcol.add_child(tdiv)

	tcol.add_child(UIStyle.caption("SPACING", 11, UIStyle.TEXT_MUTED, 2))
	var spgrid := GridContainer.new()
	spgrid.columns = 3
	spgrid.add_theme_constant_override("h_separation", 5)
	var spacings := [
		[1, "Tight", "M8 10h2v4H8zM11 10h2v4h-2zM14 10h2v4h-2z", "Tight spacing (1 cell): compact for bridges and chokes"],
		[0, "Normal", "M5 10h2v4H5zM11 10h2v4h-2zM17 10h2v4h-2z", "Normal spacing (2 cells): standard formation"],
		[2, "Spread", "M2 10h2v4H2zM11 10h2v4h-2zM20 10h2v4h-2z", "Spread spacing (4 cells): wide formation against splash damage"],
	]
	for sp in spacings:
		var spid: int = sp[0]
		var spb := Button.new()
		spb.text = sp[1]
		spb.tooltip_text = sp[3]
		spb.set_meta("icon_path", sp[2])
		spb.custom_minimum_size = Vector2(0, 44)
		spb.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		spb.add_theme_font_size_override("font_size", 11)
		spb.icon_alignment = HORIZONTAL_ALIGNMENT_CENTER
		spb.vertical_icon_alignment = VERTICAL_ALIGNMENT_TOP
		spb.focus_mode = Control.FOCUS_NONE
		spb.pressed.connect(func(): spacing_selected.emit(spid))
		spgrid.add_child(spb)
		_spacing_buttons[spid] = spb
	tcol.add_child(spgrid)
	_tactics_panel.add_child(tcol)
	row.add_child(_tactics_panel)
	_refresh_tactics(0, 0)

	# Commands
	var cmds := GridContainer.new()
	cmds.columns = 4
	cmds.add_theme_constant_override("h_separation", 9)
	cmds.add_theme_constant_override("v_separation", 9)
	for c in COMMANDS:
		var b := Button.new()
		b.custom_minimum_size = Vector2(58, 58)
		b.tooltip_text = "%s (%s)" % [c[0], c[1]]
		b.icon_alignment = HORIZONTAL_ALIGNMENT_CENTER
		var key := UIStyle.label(c[1], 12, UIStyle.TEXT_MUTED, UIStyle.display_font(600))
		UIStyle.place(key, Vector2(5, 3))
		b.add_child(key)
		b.focus_mode = Control.FOCUS_NONE
		b.pressed.connect(_on_command.bind(String(c[0])))
		cmds.add_child(b)
		_command_buttons[c[0]] = [b, c[2]]
	row.add_child(cmds)
	_refresh_commands()


func _on_command(command: String) -> void:
	_active_command = command
	_refresh_commands()
	command_selected.emit(command)


func _refresh_commands() -> void:
	for cmd in _command_buttons.keys():
		var parts: Array = _command_buttons[cmd]
		var b: Button = parts[0]
		var on: bool = cmd == _active_command
		var off: bool = _disabled_commands.has(cmd)
		b.icon = UIStyle.icon(parts[1], accent if on else (UIStyle.LINE_4 if off else UIStyle.TEXT), 26, 2.0)
		UIStyle.style_button(b, UIStyle.SEL_BG if on else UIStyle.PANEL, accent if on else UIStyle.LINE_3, 1)


func _refresh_tactics(active_stance: int, active_spacing: int) -> void:
	for sid in _stance_buttons.keys():
		var b: Button = _stance_buttons[sid]
		var on: bool = sid == active_stance
		UIStyle.style_button(b, UIStyle.SEL_BG if on else UIStyle.PANEL, accent if on else UIStyle.LINE_3, 1)
		b.add_theme_color_override("font_color", accent if on else UIStyle.TEXT_2)
	for spid in _spacing_buttons.keys():
		var b: Button = _spacing_buttons[spid]
		var on: bool = spid == active_spacing
		var ipath: String = b.get_meta("icon_path")
		b.icon = UIStyle.icon(ipath, accent if on else UIStyle.TEXT_3, 18, 1.8)
		UIStyle.style_button(b, UIStyle.SEL_BG if on else UIStyle.PANEL, accent if on else UIStyle.LINE_3, 1)
		b.add_theme_color_override("font_color", accent if on else UIStyle.TEXT_2)


var _grid_shows := ""

func _fill_selection_grid(healths: Array, icon_path: String, unit_name: String) -> void:
	# Same units as last time: only move the health bars, so a click isn't lost to a rebuild.
	var shows := "%s|%s|%d" % [unit_name, icon_path, healths.size()]
	if shows == _grid_shows and _sel_grid.get_child_count() == 12:
		for i in mini(healths.size(), 12):
			var bar := _sel_grid.get_child(i).get_node("Track/Fill") as ColorRect
			bar.color = _hp_colour(float(healths[i]))
			bar.anchor_right = float(healths[i]) / 100.0
			(_sel_grid.get_child(i) as Button).tooltip_text = "%s %d, %d%% health" % [unit_name, i + 1, roundi(healths[i])]
		return
	_grid_shows = shows
	for c in _sel_grid.get_children():
		_sel_grid.remove_child(c)
		c.queue_free()
	for i in 12:
		if i < healths.size():
			var h := float(healths[i])
			var b := Button.new()
			b.custom_minimum_size = Vector2(0, 92)
			b.size_flags_horizontal = Control.SIZE_EXPAND_FILL
			b.focus_mode = Control.FOCUS_NONE
			b.icon = UIStyle.icon(icon_path, Color("#D5DEE6"), 46, 1.5)
			b.icon_alignment = HORIZONTAL_ALIGNMENT_CENTER
			b.tooltip_text = "%s %d, %d%% health" % [unit_name, i + 1, roundi(h)]
			UIStyle.style_button(b, Color("#0D1217"), UIStyle.LINE_3, 1)
			var n := UIStyle.label(str(i + 1), 12, UIStyle.TEXT_MUTED, UIStyle.display_font(600))
			UIStyle.place(n, Vector2(6, 4))
			b.add_child(n)
			var track := ColorRect.new()
			track.color = Color("#1A222A")
			track.anchor_top = 1.0
			track.anchor_bottom = 1.0
			track.anchor_right = 1.0
			track.offset_left = 6
			track.offset_right = -6
			track.offset_top = -11
			track.offset_bottom = -6
			track.mouse_filter = Control.MOUSE_FILTER_IGNORE
			var fill := ColorRect.new()
			track.name = "Track"
			fill.name = "Fill"
			fill.color = _hp_colour(h)
			fill.anchor_bottom = 1.0
			fill.anchor_right = h / 100.0
			fill.mouse_filter = Control.MOUSE_FILTER_IGNORE
			track.add_child(fill)
			b.add_child(track)
			b.pressed.connect(func(): selected_unit_pressed.emit(i))
			_sel_grid.add_child(b)
		else:
			var empty := Panel.new()
			empty.custom_minimum_size = Vector2(0, 92)
			empty.size_flags_horizontal = Control.SIZE_EXPAND_FILL
			var eb := UIStyle.box(Color(0.031, 0.043, 0.055, 0.5), UIStyle.LINE_1, 1)
			empty.add_theme_stylebox_override("panel", eb)
			empty.mouse_filter = Control.MOUSE_FILTER_IGNORE
			_sel_grid.add_child(empty)


func _fill_garrison_slots(g: Dictionary) -> void:
	var holder_id: int = int(g.get("holder_id", -1))
	var title: String = str(g.get("title", "GARRISON"))
	var capacity: int = maxi(1, int(g.get("capacity", 0)))
	var used: int = int(g.get("used", 0))
	var hint: String = str(g.get("hint", ""))
	var passengers: Array = g.get("passengers", [])

	_garrison_title.text = title
	_garrison_count.text = "%d / %d" % [used, capacity]
	_garrison_count.add_theme_color_override("font_color", accent if used > 0 else UIStyle.TEXT_MUTED)
	_garrison_hint.text = hint
	_garrison_unload_btn.disabled = used <= 0
	_garrison_unload_btn.icon = UIStyle.icon("M12 15V3M7 8l5-5 5 5M4 21h16", accent if used > 0 else UIStyle.TEXT_DIM, 16, 2.0)
	_style_hud_button(_garrison_unload_btn, used > 0)
	_garrison_unload_btn.add_theme_color_override("font_color", UIStyle.TEXT if used > 0 else UIStyle.TEXT_DIM)

	var sig := "%d|%d|%d|" % [holder_id, capacity, used]
	for p in passengers:
		sig += "%d:%s:%d," % [int(p.get("id", -1)), str(p.get("name", "")), int(p.get("slots", 1))]
	if sig == _garrison_shows:
		for p in passengers:
			var pid: int = int(p.get("id", -1))
			var hp: float = clampf(float(p.get("hp", 100.0)), 0.0, 100.0)
			if _garrison_slot_bars.has(pid):
				for entry in _garrison_slot_bars[pid]:
					var btn: Button = entry[0]
					var fill: ColorRect = entry[1]
					var pname: String = entry[2]
					fill.color = _hp_colour(hp)
					fill.anchor_right = hp / 100.0
					btn.tooltip_text = "Click to unload %s (%d%% health)" % [pname, roundi(hp)]
		return

	_garrison_shows = sig
	_garrison_slot_bars.clear()
	for c in _garrison_grid.get_children():
		_garrison_grid.remove_child(c)
		c.queue_free()

	var compact := capacity > 6
	var cols := ceili(float(capacity) / 2.0) if compact else maxi(capacity, 4)
	_garrison_grid.columns = cols
	var slot_h := 70 if compact else 146

	var slot_idx := 0
	for p in passengers:
		var pid: int = int(p.get("id", -1))
		var pname: String = str(p.get("name", "Unit"))
		var picon: String = str(p.get("icon", "tank_small"))
		var hp: float = clampf(float(p.get("hp", 100.0)), 0.0, 100.0)
		var span: int = maxi(1, int(p.get("slots", 1)))
		var entries := []
		for k in span:
			if slot_idx >= capacity:
				break
			var b := Button.new()
			b.custom_minimum_size = Vector2(0, slot_h)
			b.size_flags_horizontal = Control.SIZE_EXPAND_FILL
			b.focus_mode = Control.FOCUS_NONE
			b.tooltip_text = "Click to unload %s (%d%% health)" % [pname, roundi(hp)]
			if k == 0:
				UIStyle.style_button(b, Color("#0E151C"), accent, 1)
				var num := UIStyle.label(str(slot_idx + 1), 11 if compact else 12, accent, UIStyle.display_font(700))
				UIStyle.place(num, Vector2(6, 3))
				b.add_child(num)
				var eject := UIStyle.label("×", 12 if compact else 14, UIStyle.TEXT_3, UIStyle.display_font(700))
				eject.anchor_left = 1.0
				eject.anchor_right = 1.0
				eject.offset_left = -18
				eject.offset_right = -5
				eject.offset_top = 2
				eject.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
				eject.mouse_filter = Control.MOUSE_FILTER_IGNORE
				b.add_child(eject)
				var icon_rect := TextureRect.new()
				icon_rect.texture = UIStyle.icon(picon, Color("#DCE5EE"), 26 if compact else 48, 1.5)
				icon_rect.stretch_mode = TextureRect.STRETCH_KEEP_CENTERED
				icon_rect.anchor_right = 1.0
				icon_rect.anchor_bottom = 1.0
				icon_rect.offset_top = 4 if compact else 12
				icon_rect.offset_bottom = -22 if compact else -36
				icon_rect.mouse_filter = Control.MOUSE_FILTER_IGNORE
				b.add_child(icon_rect)
				var nl := UIStyle.label(pname, 11 if compact else 13, UIStyle.TEXT, UIStyle.body_font(500))
				nl.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
				nl.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
				nl.anchor_top = 1.0
				nl.anchor_bottom = 1.0
				nl.anchor_right = 1.0
				nl.offset_left = 4
				nl.offset_right = -4
				nl.offset_top = -24 if compact else -32
				nl.offset_bottom = -10 if compact else -14
				nl.mouse_filter = Control.MOUSE_FILTER_IGNORE
				b.add_child(nl)
			else:
				UIStyle.style_button(b, Color(0.055, 0.082, 0.11, 0.85), UIStyle.LINE_3, 1)
				var num := UIStyle.label(str(slot_idx + 1), 11 if compact else 12, UIStyle.TEXT_MUTED, UIStyle.display_font(600))
				UIStyle.place(num, Vector2(6, 3))
				b.add_child(num)
				var cont := UIStyle.label("↳ " + pname, 11, UIStyle.TEXT_3)
				cont.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
				cont.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
				cont.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
				cont.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
				cont.offset_left = 6
				cont.offset_right = -6
				cont.mouse_filter = Control.MOUSE_FILTER_IGNORE
				b.add_child(cont)
			var track := ColorRect.new()
			track.color = Color("#1A222A")
			track.anchor_top = 1.0
			track.anchor_bottom = 1.0
			track.anchor_right = 1.0
			track.offset_left = 6
			track.offset_right = -6
			track.offset_top = -8 if compact else -11
			track.offset_bottom = -4 if compact else -5
			track.mouse_filter = Control.MOUSE_FILTER_IGNORE
			var fill := ColorRect.new()
			fill.color = _hp_colour(hp)
			fill.anchor_bottom = 1.0
			fill.anchor_right = hp / 100.0
			fill.mouse_filter = Control.MOUSE_FILTER_IGNORE
			track.add_child(fill)
			b.add_child(track)
			b.pressed.connect(func(): garrison_slot_pressed.emit(pid))
			_garrison_grid.add_child(b)
			entries.append([b, fill, pname])
			slot_idx += 1
		_garrison_slot_bars[pid] = entries

	while slot_idx < capacity:
		var empty := Panel.new()
		empty.custom_minimum_size = Vector2(0, slot_h)
		empty.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		empty.add_theme_stylebox_override("panel", UIStyle.box(Color(0.031, 0.043, 0.055, 0.55), UIStyle.LINE_2, 1))
		empty.mouse_filter = Control.MOUSE_FILTER_IGNORE
		var num := UIStyle.label(str(slot_idx + 1), 11 if compact else 12, UIStyle.TEXT_DIM, UIStyle.display_font(600))
		UIStyle.place(num, Vector2(6, 3))
		empty.add_child(num)
		var el := UIStyle.caption("EMPTY", 10 if compact else 12, UIStyle.TEXT_DIM, 2)
		el.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
		el.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
		el.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
		empty.add_child(el)
		_garrison_grid.add_child(empty)
		slot_idx += 1

	if not compact and capacity < cols:
		for _pad in range(capacity, cols):
			var sp := Control.new()
			sp.size_flags_horizontal = Control.SIZE_EXPAND_FILL
			sp.mouse_filter = Control.MOUSE_FILTER_IGNORE
			_garrison_grid.add_child(sp)


func _fill_selection_buildables(bdata: Dictionary) -> void:
	var holder_id: int = int(bdata.get("holder_id", -1))
	var items: Array = bdata.get("items", [])
	_build_title.text = str(bdata.get("title", "BUILD"))
	_build_status.text = str(bdata.get("status", ""))
	_build_hint.text = str(bdata.get("hint", ""))

	var sig := "%d|" % holder_id
	for it in items:
		sig += "%s," % str(it.get("id", ""))
	if sig != _build_shows:
		_build_shows = sig
		_build_cards.clear()
		for c in _build_grid.get_children():
			_build_grid.remove_child(c)
			c.queue_free()
		var cols := clampi(items.size(), 4, 5)
		_build_grid.columns = cols
		var single_row := items.size() <= cols
		var card_h := 148 if single_row else 74
		for it in items:
			var item_id: String = str(it.get("id", ""))
			var is_unit: bool = bool(it.get("is_unit", true))
			var b := Button.new()
			b.custom_minimum_size = Vector2(0, card_h)
			b.size_flags_horizontal = Control.SIZE_EXPAND_FILL
			b.button_mask = MOUSE_BUTTON_MASK_LEFT | MOUSE_BUTTON_MASK_RIGHT
			b.focus_mode = Control.FOCUS_NONE

			var icon_rect := TextureRect.new()
			icon_rect.stretch_mode = TextureRect.STRETCH_KEEP_CENTERED
			icon_rect.anchor_right = 1.0
			icon_rect.anchor_bottom = 1.0
			icon_rect.offset_top = 18 if single_row else 6
			icon_rect.offset_bottom = -38 if single_row else -24
			icon_rect.mouse_filter = Control.MOUSE_FILTER_IGNORE
			b.add_child(icon_rect)

			var cost_lbl := UIStyle.label("", 11 if not single_row else 12, UIStyle.TEXT_3, UIStyle.display_font(600))
			cost_lbl.anchor_left = 1.0
			cost_lbl.anchor_right = 1.0
			cost_lbl.offset_left = -56
			cost_lbl.offset_right = -6
			cost_lbl.offset_top = 4
			cost_lbl.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
			cost_lbl.mouse_filter = Control.MOUSE_FILTER_IGNORE
			b.add_child(cost_lbl)

			var qbadge := PanelContainer.new()
			var qb := UIStyle.box(accent)
			qb.content_margin_left = 5
			qb.content_margin_right = 5
			qbadge.add_theme_stylebox_override("panel", qb)
			qbadge.custom_minimum_size = Vector2(20, 18)
			UIStyle.place(qbadge, Vector2(4, 4))
			qbadge.mouse_filter = Control.MOUSE_FILTER_IGNORE
			var qcount := UIStyle.label("", 12, accent_ink, UIStyle.display_font(700))
			qcount.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
			qcount.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
			qcount.mouse_filter = Control.MOUSE_FILTER_IGNORE
			qbadge.add_child(qcount)
			b.add_child(qbadge)

			var name_lbl := UIStyle.label(str(it.get("name", item_id)), 13 if single_row else 11, UIStyle.TEXT, UIStyle.body_font(500))
			name_lbl.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
			name_lbl.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
			name_lbl.anchor_top = 1.0
			name_lbl.anchor_bottom = 1.0
			name_lbl.anchor_right = 1.0
			name_lbl.offset_left = 4
			name_lbl.offset_right = -4
			name_lbl.offset_top = -30 if single_row else -22
			name_lbl.offset_bottom = -10 if single_row else -6
			name_lbl.mouse_filter = Control.MOUSE_FILTER_IGNORE
			b.add_child(name_lbl)

			var track := ColorRect.new()
			track.color = Color("#1A222A")
			track.anchor_top = 1.0
			track.anchor_bottom = 1.0
			track.anchor_right = 1.0
			track.offset_left = 4
			track.offset_right = -4
			track.offset_top = -7
			track.offset_bottom = -3
			track.mouse_filter = Control.MOUSE_FILTER_IGNORE
			var fill := ColorRect.new()
			fill.color = accent
			fill.anchor_bottom = 1.0
			fill.anchor_right = 0.0
			fill.mouse_filter = Control.MOUSE_FILTER_IGNORE
			track.add_child(fill)
			b.add_child(track)

			var lock_lbl := UIStyle.label("", 10, UIStyle.DANGER_TEXT)
			lock_lbl.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
			lock_lbl.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
			lock_lbl.anchor_right = 1.0
			lock_lbl.offset_left = 4
			lock_lbl.offset_right = -4
			lock_lbl.offset_top = 20 if single_row else 22
			lock_lbl.mouse_filter = Control.MOUSE_FILTER_IGNORE
			b.add_child(lock_lbl)

			b.gui_input.connect(_on_selection_build_input.bind(item_id, is_unit))
			_build_grid.add_child(b)
			_build_cards[item_id] = {
				"btn": b, "icon": icon_rect, "cost": cost_lbl, "qbadge": qbadge, "qcount": qcount,
				"name": name_lbl, "track": track, "fill": fill, "lock": lock_lbl, "single": single_row,
			}
		if single_row and items.size() < cols:
			for _pad in range(items.size(), cols):
				var sp := Control.new()
				sp.size_flags_horizontal = Control.SIZE_EXPAND_FILL
				sp.mouse_filter = Control.MOUSE_FILTER_IGNORE
				_build_grid.add_child(sp)

	for it in items:
		var item_id: String = str(it.get("id", ""))
		if not _build_cards.has(item_id):
			continue
		var refs: Dictionary = _build_cards[item_id]
		var b: Button = refs["btn"]
		var lock_reason: String = str(it.get("lock", ""))
		var locked := lock_reason != ""
		var affordable: bool = bool(it.get("affordable", true))
		var count: int = int(it.get("count", 0))
		var progress: float = float(it.get("progress", -1.0))
		var building_now := count > 0 and progress >= 0.0
		var single_row: bool = bool(refs["single"])
		var icon_sz := 48 if single_row else 28
		(refs["icon"] as TextureRect).texture = UIStyle.icon(str(it.get("icon", "tank_small")), UIStyle.TEXT_DIM if locked else Color("#DCE5EE"), icon_sz, 1.5)
		var cost_lbl: Label = refs["cost"]
		cost_lbl.text = _thousands(int(it.get("cost", 0)))
		cost_lbl.add_theme_color_override("font_color", UIStyle.TEXT_DIM if locked else (UIStyle.TEXT_3 if affordable else UIStyle.DANGER_TEXT))
		(refs["qbadge"] as Control).visible = count > 0
		(refs["qcount"] as Label).text = str(count)
		(refs["name"] as Label).add_theme_color_override("font_color", UIStyle.TEXT_MUTED if locked else UIStyle.TEXT)
		(refs["track"] as Control).visible = building_now
		if building_now:
			(refs["fill"] as ColorRect).anchor_right = clampf(progress, 0.0, 1.0)
		var lock_lbl: Label = refs["lock"]
		lock_lbl.visible = locked
		lock_lbl.text = lock_reason
		UIStyle.style_button(b, UIStyle.SEL_BG if count > 0 else Color("#0D1319"), accent if count > 0 else (UIStyle.LINE_1 if locked else UIStyle.LINE_3), 1)
		var note: String = str(it.get("note", ""))
		var tip := "%s · Cost %s · %ds" % [str(it.get("name", item_id)), _thousands(int(it.get("cost", 0))), int(it.get("seconds", 0))]
		if note != "":
			tip += "\n" + note
		if locked:
			tip += "\nLocked: " + lock_reason
		elif count > 0:
			tip += "\n%d queued (Right-click to cancel)" % count
		b.tooltip_text = tip


func _on_selection_build_input(event: InputEvent, item_id: String, is_unit: bool) -> void:
	var mb := event as InputEventMouseButton
	if mb != null and mb.pressed:
		if mb.button_index == MOUSE_BUTTON_LEFT:
			selection_build_requested.emit(item_id, is_unit, mb.shift_pressed)
		elif mb.button_index == MOUSE_BUTTON_RIGHT:
			selection_build_cancelled.emit(item_id, is_unit)


func _hp_colour(h: float) -> Color:
	if h > 60.0:
		return UIStyle.GOOD
	if h > 30.0:
		return UIStyle.WARN
	return UIStyle.DANGER


func _hp_text_colour(h: float) -> Color:
	if h > 60.0:
		return UIStyle.GOOD_TEXT
	if h > 30.0:
		return UIStyle.WARN
	return UIStyle.DANGER_TEXT


func _build_sidebar() -> void:
	var side := Panel.new()
	side.name = "Sidebar"
	side.anchor_left = 1.0
	side.anchor_right = 1.0
	side.anchor_bottom = 1.0
	side.offset_left = -SIDEBAR_W
	side.add_theme_stylebox_override("panel", _bar_box([Color("#0E1318")], "left"))
	_root.add_child(side)

	var col := VBoxContainer.new()
	col.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	col.offset_left = 16
	col.offset_right = -16
	col.offset_top = 16
	col.offset_bottom = -16
	col.add_theme_constant_override("separation", 12)
	side.add_child(col)

	# Faction header
	var head := HBoxContainer.new()
	head.custom_minimum_size = Vector2(0, 40)
	var fh := HBoxContainer.new()
	fh.add_theme_constant_override("separation", 12)
	fh.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	fh.add_child(_v_center(UIStyle.icon_rect(UIStyle.faction(faction_name)["icon"], accent, 30, 1.8)))
	var fl := UIStyle.title(faction_name, 20, UIStyle.TEXT, 3)
	fl.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	fl.size_flags_vertical = Control.SIZE_FILL
	fh.add_child(fl)
	head.add_child(fh)
	var radar := HBoxContainer.new()
	radar.add_theme_constant_override("separation", 8)
	var rdot := ColorRect.new()
	rdot.color = UIStyle.GOOD
	rdot.custom_minimum_size = Vector2(7, 7)
	radar.add_child(_v_center(rdot))
	var rl := UIStyle.caption("Radar online", 12, UIStyle.TEXT_3, 1)
	rl.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	rl.size_flags_vertical = Control.SIZE_FILL
	radar.add_child(rl)
	_status_dot = rdot
	_status_label = rl
	head.add_child(radar)
	col.add_child(head)

	# Minimap
	var mm := Panel.new()
	mm.custom_minimum_size = Vector2(0, 274)
	mm.clip_contents = true
	mm.add_theme_stylebox_override("panel", UIStyle.box(Color("#0A2238"), UIStyle.LINE_3, 1))
	var mm_img := TextureRect.new()
	mm_img.texture = MINIMAP_TEXTURE
	mm_img.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	mm_img.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_COVERED
	mm_img.mouse_filter = Control.MOUSE_FILTER_IGNORE
	mm.add_child(UIStyle.full_rect(mm_img))
	_minimap = MinimapOverlay.new()
	_minimap.accent = accent
	_minimap.tooltip_text = "Minimap: click to move the camera"
	_minimap.clicked.connect(func(pos: Vector2): minimap_clicked.emit(pos))
	_minimap.ordered.connect(func(pos: Vector2): minimap_ordered.emit(pos))
	mm.add_child(UIStyle.full_rect(_minimap))
	mm.add_child(UIStyle.full_rect(UIStyle.scanlines(0.16, 3.0)))
	var mm_tag := PanelContainer.new()
	var tb := UIStyle.box(Color(0.031, 0.043, 0.059, 0.86))
	tb.content_margin_left = 10
	tb.content_margin_right = 10
	tb.content_margin_top = 4
	tb.content_margin_bottom = 4
	mm_tag.add_theme_stylebox_override("panel", tb)
	mm_tag.mouse_filter = Control.MOUSE_FILTER_IGNORE
	mm_tag.add_child(UIStyle.title(MatchConfig.map_name, 12, UIStyle.TEXT, 2, 600))
	mm.add_child(mm_tag)
	var corner_h := ColorRect.new()
	corner_h.color = accent
	corner_h.anchor_left = 1.0
	corner_h.anchor_right = 1.0
	corner_h.anchor_top = 1.0
	corner_h.anchor_bottom = 1.0
	corner_h.offset_left = -18
	corner_h.offset_top = -3
	corner_h.mouse_filter = Control.MOUSE_FILTER_IGNORE
	mm.add_child(corner_h)
	var corner_v := ColorRect.new()
	corner_v.color = accent
	corner_v.anchor_left = 1.0
	corner_v.anchor_right = 1.0
	corner_v.anchor_top = 1.0
	corner_v.anchor_bottom = 1.0
	corner_v.offset_left = -3
	corner_v.offset_top = -18
	corner_v.mouse_filter = Control.MOUSE_FILTER_IGNORE
	mm.add_child(corner_v)
	col.add_child(mm)

	# Tabs
	var tabs := GridContainer.new()
	tabs.columns = 6
	tabs.add_theme_constant_override("h_separation", 6)
	for t in BUILD_TABS:
		var b := Button.new()
		b.custom_minimum_size = Vector2(0, 48)
		b.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		b.tooltip_text = t[1]
		b.icon_alignment = HORIZONTAL_ALIGNMENT_CENTER
		b.focus_mode = Control.FOCUS_NONE
		b.pressed.connect(_select_tab.bind(String(t[0])))
		tabs.add_child(b)
		_tab_buttons[t[0]] = b
	col.add_child(tabs)

	var th := HBoxContainer.new()
	th.custom_minimum_size = Vector2(0, 22)
	_tab_title = UIStyle.title("", 18, UIStyle.TEXT, 3)
	_tab_title.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	th.add_child(_tab_title)
	_queue_total = UIStyle.label("", 13, UIStyle.TEXT_3)
	th.add_child(_queue_total)
	col.add_child(th)

	_item_grid = GridContainer.new()
	_item_grid.columns = 3
	_item_grid.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_item_grid.add_theme_constant_override("h_separation", 8)
	_item_grid.add_theme_constant_override("v_separation", 8)
	# Three rows show; longer lists scroll.
	var scroll := ScrollContainer.new()
	scroll.custom_minimum_size = Vector2(0, 412)
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	scroll.add_child(_item_grid)
	col.add_child(scroll)

	# Focus info
	var fbox := PanelContainer.new()
	fbox.add_theme_stylebox_override("panel", UIStyle.box(UIStyle.PANEL_DEEP, UIStyle.LINE_1, 1, 0, 12))
	var fcol := VBoxContainer.new()
	fcol.add_theme_constant_override("separation", 6)
	var frow := HBoxContainer.new()
	_focus_name = UIStyle.label("", 18, UIStyle.TEXT, UIStyle.display_font(700))
	_focus_name.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	frow.add_child(_focus_name)
	_focus_queue = UIStyle.label("", 13, accent)
	frow.add_child(_focus_queue)
	fcol.add_child(frow)
	_focus_cost = UIStyle.label("Cost [COST] · Build time [TIME]", 13, UIStyle.TEXT_3)
	fcol.add_child(_focus_cost)
	_focus_hint = UIStyle.label("", 12, UIStyle.TEXT_MUTED)
	fcol.add_child(_focus_hint)
	fbox.add_child(fcol)
	col.add_child(fbox)

	var spacer := Control.new()
	spacer.size_flags_vertical = Control.SIZE_EXPAND_FILL
	col.add_child(spacer)

	# Repair / Sell / Power
	var bottom := GridContainer.new()
	bottom.columns = 3
	bottom.add_theme_constant_override("h_separation", 8)
	var actions := [
		["repair", "Repair", "wrench", repair_pressed],
		["sell", "Sell", "credits", sell_pressed],
		["power", "Power", "power", power_toggle_pressed],
	]
	for a in actions:
		var b := Button.new()
		b.text = a[1]
		b.icon = UIStyle.icon(a[2], UIStyle.TEXT, 18, 2.0)
		b.custom_minimum_size = Vector2(0, 48)
		b.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		b.add_theme_font_size_override("font_size", 14)
		b.add_theme_constant_override("h_separation", 8)
		UIStyle.style_button(b, UIStyle.PANEL, UIStyle.LINE_3, 1)
		b.focus_mode = Control.FOCUS_NONE
		var sig: Signal = a[3]
		b.pressed.connect(func(): sig.emit())
		bottom.add_child(b)
		_sidebar_buttons[a[0]] = b
	col.add_child(bottom)

	_select_tab(_tab)


func _select_tab(id: String) -> void:
	_tab = id
	for tid in _tab_buttons.keys():
		var b: Button = _tab_buttons[tid]
		var on: bool = tid == id
		b.icon = UIStyle.icon(TAB_ICONS[tid], Color.WHITE if on else UIStyle.TEXT_3, 24, 1.8)
		UIStyle.style_button(b, accent_soft if on else UIStyle.PANEL, accent if on else UIStyle.LINE_3, 1)
		for s in ["normal", "hover", "pressed", "hover_pressed"]:
			var st := b.get_theme_stylebox(s) as StyleBoxFlat
			st.border_width_bottom = 3
	var items := _tab_items()
	_focus = items[0][0] if not items.is_empty() else ""
	for c in _item_grid.get_children():
		_item_grid.remove_child(c)
		c.queue_free()
	for i in items.size():
		_item_grid.add_child(_make_item(i, items[i]))
	_refresh_items()


func _tab_data() -> Array:
	for t in BUILD_TABS:
		if t[0] == _tab:
			return t
	return BUILD_TABS[0]


func _tab_items() -> Array:
	return _tab_data()[2]


func _lock_reason(item_name: String) -> String:
	if _locks.has(item_name):
		return _locks[item_name]
	for t in BUILD_TABS:
		for it in t[2]:
			if it[0] == item_name:
				return it[2]
	return ""


func _make_item(i: int, it: Array) -> Button:
	var item_name: String = it[0]
	var b := Button.new()
	b.name = "Item%d" % i
	b.custom_minimum_size = Vector2(0, 132)
	b.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	b.set_meta("item_name", item_name)
	b.button_mask = MOUSE_BUTTON_MASK_LEFT | MOUSE_BUTTON_MASK_RIGHT
	b.focus_mode = Control.FOCUS_NONE

	var art := Panel.new()
	art.name = "Art"
	art.anchor_right = 1.0
	art.offset_left = 1
	art.offset_top = 1
	art.offset_right = -1
	art.offset_bottom = 84
	var ab := UIStyle.box(UIStyle.PANEL_DEEP)
	ab.border_color = UIStyle.LINE_1
	ab.border_width_bottom = 1
	art.add_theme_stylebox_override("panel", ab)
	b.add_child(art)
	var icon := TextureRect.new()
	icon.name = "Icon"
	icon.stretch_mode = TextureRect.STRETCH_KEEP_CENTERED
	art.add_child(UIStyle.full_rect(icon))

	var veil := ColorRect.new()
	veil.name = "Veil"
	veil.color = Color(0.016, 0.027, 0.039, 0.66)
	veil.anchor_right = 1.0
	art.add_child(veil)
	var veil_edge := ColorRect.new()
	veil_edge.name = "VeilEdge"
	veil_edge.color = accent
	veil_edge.anchor_right = 1.0
	veil_edge.custom_minimum_size = Vector2(0, 2)
	art.add_child(veil_edge)
	var pct := UIStyle.label("", 20, Color.WHITE, UIStyle.display_font(700))
	pct.name = "Pct"
	pct.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	pct.anchor_right = 1.0
	pct.offset_top = 28
	pct.offset_bottom = 56
	pct.add_theme_color_override("font_shadow_color", Color(0, 0, 0, 0.9))
	pct.add_theme_constant_override("shadow_outline_size", 4)
	art.add_child(pct)

	var lock := PanelContainer.new()
	lock.name = "Lock"
	lock.add_theme_stylebox_override("panel", UIStyle.box(Color(0.016, 0.027, 0.039, 0.82)))
	lock.anchor_top = 1.0
	lock.anchor_bottom = 1.0
	lock.anchor_right = 1.0
	lock.offset_top = -24
	var lrow := HBoxContainer.new()
	lrow.alignment = BoxContainer.ALIGNMENT_CENTER
	lrow.add_theme_constant_override("separation", 5)
	lrow.add_child(_v_center(UIStyle.icon_rect("lock", UIStyle.TEXT_3, 12, 2.5)))
	var ltxt := UIStyle.label("", 11, UIStyle.TEXT_3)
	ltxt.name = "LockText"
	ltxt.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	ltxt.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	lrow.add_child(ltxt)
	lock.add_child(lrow)
	art.add_child(lock)

	var badge := PanelContainer.new()
	badge.name = "Queued"
	var bb := UIStyle.box(accent)
	bb.content_margin_left = 5
	bb.content_margin_right = 5
	badge.add_theme_stylebox_override("panel", bb)
	badge.custom_minimum_size = Vector2(24, 22)
	var bl := UIStyle.label("", 14, accent_ink, UIStyle.display_font(700))
	bl.name = "Count"
	bl.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	bl.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	badge.add_child(bl)
	art.add_child(badge)

	var key := PanelContainer.new()
	var kb := UIStyle.box(Color("#1A222A"), UIStyle.LINE_3, 1)
	kb.content_margin_left = 3
	kb.content_margin_right = 3
	key.add_theme_stylebox_override("panel", kb)
	key.custom_minimum_size = Vector2(20, 20)
	key.anchor_left = 1.0
	key.anchor_right = 1.0
	key.offset_left = -26
	key.offset_top = 4
	key.offset_right = -4
	key.offset_bottom = 24
	key.grow_horizontal = Control.GROW_DIRECTION_BEGIN
	var kl := UIStyle.label(ITEM_KEYS[i] if i < ITEM_KEYS.size() else "", 11, UIStyle.TEXT_3, UIStyle.display_font(600))
	kl.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	kl.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	key.add_child(kl)
	art.add_child(key)

	var nl := UIStyle.label(item_name, 13, UIStyle.TEXT, UIStyle.body_font(500))
	nl.name = "Name"
	nl.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	nl.anchor_right = 1.0
	nl.anchor_bottom = 1.0
	nl.offset_left = 8
	nl.offset_right = -8
	nl.offset_top = 91
	nl.offset_bottom = -4
	b.add_child(nl)

	UIStyle.passthrough(b)
	b.gui_input.connect(_on_item_input.bind(item_name))
	b.mouse_entered.connect(func():
		_focus = item_name
		_refresh_focus()
	)
	return b


func _on_item_input(event: InputEvent, item_name: String) -> void:
	var mb := event as InputEventMouseButton
	if mb != null and mb.pressed:
		if mb.button_index == MOUSE_BUTTON_LEFT:
			_request_build(item_name)
		elif mb.button_index == MOUSE_BUTTON_RIGHT:
			_focus = item_name
			if get_queue_count(item_name) > 0:
				build_cancelled.emit(item_name)
			_refresh_focus()


func _request_build(item_name: String) -> void:
	_focus = item_name
	if not is_item_locked(item_name):
		build_requested.emit(item_name)
	_refresh_items()


func _refresh_items() -> void:
	if _item_grid == null:
		return
	var total := 0
	for it in _tab_items():
		total += get_queue_count(it[0])
	_queue_total.text = "%d in queue" % total if total > 0 else "Queue empty"
	_tab_title.text = _tab_data()[1]
	for b in _item_grid.get_children():
		if b.is_queued_for_deletion():
			continue
		var item_name: String = b.get_meta("item_name")
		var it_icon := ""
		for it in _tab_items():
			if it[0] == item_name:
				it_icon = it[1]
		var reason := _lock_reason(item_name)
		var locked := reason != ""
		var count := get_queue_count(item_name)
		var building := count > 0 and _progress.has(item_name)
		var progress: float = _progress.get(item_name, 0.0)
		var art := b.get_node("Art")
		(art.get_node("Icon") as TextureRect).texture = UIStyle.icon(it_icon, UIStyle.TEXT_DIM if locked else Color("#D5DEE6"), 48, 1.4)
		var veil := art.get_node("Veil") as ColorRect
		var edge := art.get_node("VeilEdge") as ColorRect
		var pct := art.get_node("Pct") as Label
		veil.visible = building
		edge.visible = building
		pct.visible = building
		if building:
			# Veil shrinks from the top as the build completes.
			var h := 83.0 * (1.0 - progress)
			veil.offset_bottom = h
			edge.offset_top = h
			edge.offset_bottom = h + 2
			pct.text = "%d%%" % int(progress * 100.0)
		(art.get_node("Lock") as Control).visible = locked
		(art.get_node("Lock").get_child(0).get_node("LockText") as Label).text = reason.trim_prefix("Needs ")
		(art.get_node("Queued") as Control).visible = count > 0
		(art.get_node("Queued/Count") as Label).text = str(count)
		(b.get_node("Name") as Label).add_theme_color_override("font_color", UIStyle.TEXT_MUTED if locked else UIStyle.TEXT)
		var focused := item_name == _focus
		UIStyle.style_button(b as Button, UIStyle.PANEL, accent if focused else UIStyle.LINE_2, 1)
		var note: String = _notes.get(item_name, "")
		(b as Button).tooltip_text = item_name + ("" if note == "" else "\n" + note) + (", locked: " + reason if locked else (", %d queued" % count if count > 0 else ""))
	_refresh_focus()


func _refresh_focus() -> void:
	if _focus_name == null:
		return
	_focus_name.text = _focus
	var placed := _tab == "structures" or _tab == "defence"
	_focus_hint.text = "Click, then click where it should stand" if placed else "Click to queue · Shift for five · Right-click to cancel"
	var c := get_queue_count(_focus)
	if is_item_locked(_focus):
		_focus_queue.text = _lock_reason(_focus)
		_focus_queue.add_theme_color_override("font_color", UIStyle.TEXT_MUTED)
	else:
		_focus_queue.text = ("%d building" if placed else "%d queued") % c if c > 0 else ("" if placed else "Not queued")
		_focus_queue.add_theme_color_override("font_color", accent)
	if _costs.has(_focus):
		var cost: Array = _costs[_focus]
		_focus_cost.text = "Cost %s · Build time %ds" % [_thousands(int(cost[0])), int(cost[1])]
	else:
		_focus_cost.text = "Cost [COST] · Build time [TIME]"
	for b in _item_grid.get_children():
		if b.is_queued_for_deletion() or not b.has_meta("item_name"):
			continue
		var on: bool = b.get_meta("item_name") == _focus
		var st := (b as Button).get_theme_stylebox("normal") as StyleBoxFlat
		if st != null:
			st.border_color = accent if on else UIStyle.LINE_2


# =============================================================================
# Hotkeys
# =============================================================================

func _unhandled_input(event: InputEvent) -> void:
	if not event is InputEventKey:
		return
	var k := event as InputEventKey
	if not k.pressed or k.echo:
		return
	if k.ctrl_pressed or k.alt_pressed or k.meta_pressed:
		return
	var code := k.physical_keycode
	if code == KEY_ESCAPE:
		menu_pressed.emit()
		get_viewport().set_input_as_handled()
		return
	if code >= KEY_F1 and code <= KEY_F9:
		var idx := int(code - KEY_F1)
		var items := _tab_items()
		if idx < items.size():
			_request_build(items[idx][0])
			get_viewport().set_input_as_handled()
		return
	if code >= KEY_1 and code <= KEY_6:
		_on_group_pressed(int(code - KEY_0))
		get_viewport().set_input_as_handled()
		return
	if code == KEY_TAB:
		var ids := []
		for t in BUILD_TABS:
			ids.append(t[0])
		var next: int = (ids.find(_tab) + (-1 if k.shift_pressed else 1) + ids.size()) % ids.size()
		_select_tab(ids[next])
		get_viewport().set_input_as_handled()
		return
	if code == KEY_H and _tactics_panel != null and _tactics_panel.visible:
		stance_selected.emit(1)
		get_viewport().set_input_as_handled()
		return
	var letter := OS.get_keycode_string(code)
	for c in COMMANDS:
		if c[1] == letter:
			_on_command(c[0])
			get_viewport().set_input_as_handled()
			return


# =============================================================================
# Helpers
# =============================================================================

static func _thousands(n: int) -> String:
	var s := str(absi(n))
	var out := ""
	while s.length() > 3:
		out = "," + s.substr(s.length() - 3) + out
		s = s.substr(0, s.length() - 3)
	return ("-" if n < 0 else "") + s + out


## Ten skewed segments showing power use.
class PowerBar extends Control:
	var accent := Color("#4DA3FF")
	var ratio := 0.0:
		set(v):
			ratio = clampf(v, 0.0, 10.0)
			queue_redraw()
	var low_power := false:
		set(v):
			low_power = v
			queue_redraw()

	func _draw() -> void:
		var segs := 10
		var w := 10.0
		var gap := 3.0
		var h := size.y
		var skew := h * tan(deg_to_rad(14.0))
		var lit := int(round(minf(ratio, 1.0) * segs))
		for i in segs:
			var x := 4.0 + i * (w + gap)
			var col := Color("#2A343E")
			if i < lit:
				col = UIStyle.DANGER if low_power else accent
			var pts := PackedVector2Array([
				Vector2(x + skew, 0), Vector2(x + w + skew, 0),
				Vector2(x + w, h), Vector2(x, h)])
			draw_colored_polygon(pts, col)


## Draws bases, units, pings and the camera box over the minimap image.
class MinimapOverlay extends Control:
	signal clicked(normalized_pos: Vector2)
	signal ordered(normalized_pos: Vector2)
	var accent := Color("#4DA3FF")
	var data := {}
	var map_rect := Rect2(0, 0, 1, 1)
	var _dragging := false

	func _gui_input(event: InputEvent) -> void:
		var mb := event as InputEventMouseButton
		if mb != null and mb.button_index == MOUSE_BUTTON_LEFT:
			_dragging = mb.pressed
			if mb.pressed:
				clicked.emit(_norm(mb.position))
			accept_event()
			return
		if mb != null and mb.pressed and mb.button_index == MOUSE_BUTTON_RIGHT:
			ordered.emit(_norm(mb.position))
			accept_event()
			return
		var mm := event as InputEventMouseMotion
		if mm != null and _dragging:
			clicked.emit(_norm(mm.position))
			accept_event()

	func _norm(p: Vector2) -> Vector2:
		var n := (p / size - map_rect.position) / map_rect.size
		return n.clamp(Vector2.ZERO, Vector2.ONE)

	func _px(n: Vector2) -> Vector2:
		return (map_rect.position + n * map_rect.size) * size

	func _diamond(c: Vector2, r: float, col: Color) -> void:
		var pts := PackedVector2Array([c + Vector2(0, -r), c + Vector2(r, 0), c + Vector2(0, r), c + Vector2(-r, 0)])
		draw_colored_polygon(pts, col)
		pts.append(pts[0])
		draw_polyline(pts, Color("#06090C"), 1.5)

	func _draw() -> void:
		var red := Color("#FF6B61")
		var ink := Color("#06090C")
		for p in data.get("own_units", []):
			draw_circle(_px(p), 3.5, accent)
			draw_arc(_px(p), 3.5, 0, TAU, 12, ink, 1.0)
		for p in data.get("enemy_units", []):
			_diamond(_px(p), 4.0, red)
		if data.has("own_base"):
			var c := _px(data["own_base"])
			draw_rect(Rect2(c - Vector2(10, 10), Vector2(20, 20)), accent)
			draw_rect(Rect2(c - Vector2(10, 10), Vector2(20, 20)), ink, false, 1.5)
		for p in data.get("enemy_bases", []):
			_diamond(_px(p), 12.0, red)
		if data.get("ping") is Vector2:
			draw_arc(_px(data["ping"]), 7.0, 0, TAU, 24, Color.WHITE, 2.0)
		if data.get("camera") is Rect2:
			var r: Rect2 = data["camera"]
			draw_rect(Rect2(_px(r.position), _px(r.end) - _px(r.position)), Color.WHITE, false, 1.5)
