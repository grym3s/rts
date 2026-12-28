extends Control
## Skirmish setup. Layout built from the "Skirmish setup" artboard (1920x1080).
## Writes the chosen settings to the MatchConfig autoload, then loads the match.

const UIStyle := preload("res://ui/bastion/ui_style.gd")
const MatchConfig := preload("res://ui/bastion/match_config.gd")

const MAIN_MENU_SCENE := "res://ui/bastion/main_menu/main_menu.tscn"
const GAME_SCENE := "res://main.tscn"
const PRESET_PATH := "user://skirmish_preset.cfg"
var BG_TEXTURE: Texture2D = UIStyle.art("menu_bg.png")
var MAP_TEXTURE: Texture2D = UIStyle.art("tripoint_map.jpg")

const FACTION_CHOICES := ["Coalition", "Hegemony", "Ascendant", "Random"]
const WHO_OPTIONS := [
	["You", "Open", "Closed"],
	["AI · Normal", "AI · Easy", "AI · Hard", "Open", "Closed"],
	["AI · Normal", "AI · Easy", "AI · Hard", "Open", "Closed"],
]
# Shown but greyed out: the computer has one strength so far.
const NOT_YET := ["AI · Easy", "AI · Hard"]
const NOT_YET_TIP := "Not in the game yet"
const TEAM_OPTIONS := ["None", "1", "2", "3"]
const CREDIT_OPTIONS := ["Standard", "Low", "High"]
const SPEED_OPTIONS := ["Normal", "Slow", "Fast"]
const RULES := [
	["bridges", "Destructible bridges"],
	["rig", "Central oil rig"],
	["naval", "Naval units"],
	["superweapons", "Superweapons"],
]
# Start positions and map pins, in 760x591 map-panel pixels.
const START_SPOTS := [Vector2(578, 441), Vector2(182, 441), Vector2(380, 135)]
const PINS := [
	[Vector2(282, 288), "radar", "Seam radar, north-west"],
	[Vector2(478, 288), "radar", "Seam radar, north-east"],
	[Vector2(380, 458), "radar", "Seam radar, south"],
	[Vector2(380, 40), "anchor", "North harbour"],
	[Vector2(92, 520), "anchor", "South-west harbour"],
	[Vector2(680, 530), "anchor", "South-east harbour"],
]

var _rows: Array = []  # per slot: {badge, badge_label, faction_buttons, faction_label, colour_button, start_marker, start_label}
var _rule_toggles := {}
var _slot_status: Label
var _slot_dot: ColorRect
var _credits_select: OptionButton
var _speed_select: OptionButton
var _toast: PanelContainer
var _map_img: TextureRect
var _map_rig: Panel
var _map_pins: Array = []
var _map_title: Label
var _map_subtitle: Label


func _ready() -> void:
	UIStyle.apply_design_scale(self)
	theme = UIStyle.get_ui_theme()
	_load_preset()
	MatchConfig.sanitize()
	_build_background()

	var root := VBoxContainer.new()
	root.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	root.offset_left = 96
	root.offset_top = 44
	root.offset_right = -96
	root.offset_bottom = -48
	root.add_theme_constant_override("separation", 28)
	add_child(root)
	root.add_child(_build_header())

	var body := HBoxContainer.new()
	body.size_flags_vertical = Control.SIZE_EXPAND_FILL
	body.add_theme_constant_override("separation", 48)
	root.add_child(body)
	body.add_child(_build_map_section())

	var right := VBoxContainer.new()
	right.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	right.add_theme_constant_override("separation", 36)
	body.add_child(right)
	right.add_child(_build_players())
	right.add_child(_build_rules())
	var spacer := Control.new()
	spacer.size_flags_vertical = Control.SIZE_EXPAND_FILL
	right.add_child(spacer)
	right.add_child(_build_actions())

	_build_toast()
	for i in MatchConfig.players.size():
		_refresh_row(i)
	_refresh_status()


func _unhandled_input(event: InputEvent) -> void:
	if event.is_action_pressed("ui_cancel"):
		get_viewport().set_input_as_handled()
		UIStyle.goto(self, MAIN_MENU_SCENE)


# --- Background & header -------------------------------------------------------
func _build_background() -> void:
	var base := ColorRect.new()
	base.color = UIStyle.BG
	add_child(UIStyle.full_rect(base))
	var bg := TextureRect.new()
	bg.texture = BG_TEXTURE
	bg.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	bg.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_COVERED
	bg.modulate.a = 0.28
	bg.mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(UIStyle.full_rect(bg))
	add_child(UIStyle.full_rect(UIStyle.gradient_rect([
		[0.0, Color(0.027, 0.039, 0.055, 0.55)],
		[1.0, Color(0.027, 0.039, 0.055, 0.9)],
	], true)))
	add_child(UIStyle.full_rect(UIStyle.scanlines(0.14, 4.0)))


func _build_header() -> Control:
	var wrap := VBoxContainer.new()
	wrap.add_theme_constant_override("separation", 20)
	var row := HBoxContainer.new()
	wrap.add_child(row)

	var left := VBoxContainer.new()
	left.add_theme_constant_override("separation", 10)
	left.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	row.add_child(left)

	var back := Button.new()
	back.text = "MAIN MENU"
	back.icon = UIStyle.icon("arrow_left", UIStyle.TEXT_3, 18, 2.0)
	back.flat = true
	back.size_flags_horizontal = Control.SIZE_SHRINK_BEGIN
	back.add_theme_font_override("font", UIStyle.body_font(400, 1))
	back.add_theme_font_size_override("font_size", 14)
	back.add_theme_color_override("font_color", UIStyle.TEXT_3)
	back.add_theme_color_override("font_hover_color", Color.WHITE)
	back.add_theme_color_override("font_focus_color", Color.WHITE)
	back.add_theme_constant_override("h_separation", 8)
	var empty := StyleBoxEmpty.new()
	for s in ["normal", "hover", "pressed", "hover_pressed"]:
		back.add_theme_stylebox_override(s, empty)
	back.pressed.connect(func(): UIStyle.goto(self, MAIN_MENU_SCENE))
	left.add_child(back)
	left.add_child(UIStyle.title("Skirmish", 60, UIStyle.TEXT, 5))

	var status := HBoxContainer.new()
	status.add_theme_constant_override("separation", 10)
	status.size_flags_vertical = Control.SIZE_SHRINK_END
	_slot_dot = ColorRect.new()
	_slot_dot.custom_minimum_size = Vector2(8, 8)
	_slot_dot.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	_slot_dot.color = UIStyle.GOOD
	status.add_child(_slot_dot)
	_slot_status = UIStyle.caption("3 of 3 slots filled", 14, UIStyle.TEXT_3, 1)
	status.add_child(_slot_status)
	row.add_child(status)

	var rule := ColorRect.new()
	rule.color = UIStyle.LINE_2
	rule.custom_minimum_size = Vector2(0, 1)
	wrap.add_child(rule)
	return wrap


# --- Map -----------------------------------------------------------------------
func _build_map_section() -> Control:
	var col := VBoxContainer.new()
	col.custom_minimum_size = Vector2(760, 0)
	col.add_theme_constant_override("separation", 16)

	var frame := Panel.new()
	frame.custom_minimum_size = Vector2(760, 591)
	frame.clip_contents = true
	frame.add_theme_stylebox_override("panel", UIStyle.box(Color("#0A2238"), UIStyle.LINE_3, 1))
	col.add_child(frame)

	var cur_map: Dictionary = MatchConfig.current_map()
	var img := TextureRect.new()
	img.texture = UIStyle.art(cur_map["art"])
	img.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	img.stretch_mode = TextureRect.STRETCH_SCALE
	img.tooltip_text = cur_map["tooltip"]
	frame.add_child(UIStyle.full_rect(img))
	_map_img = img

	# Oil rig
	var rig := Panel.new()
	var rig_box := UIStyle.box(Color(0.024, 0.035, 0.047, 0.9), Color.WHITE, 2)
	rig_box.set_corner_radius_all(17)
	rig.add_theme_stylebox_override("panel", rig_box)
	UIStyle.place(rig, cur_map["rig"], Vector2(34, 34))
	rig.tooltip_text = "Contested oil rig"
	var rig_icon := UIStyle.icon_rect("rig", Color.WHITE, 18, 2.0)
	rig.add_child(UIStyle.full_rect(rig_icon))
	frame.add_child(rig)
	_map_rig = rig

	_map_pins.clear()
	for p in cur_map["pins"]:
		var pin := Panel.new()
		var pin_box := UIStyle.box(Color(0.024, 0.035, 0.047, 0.88), UIStyle.TEXT_3, 1)
		pin_box.set_corner_radius_all(14)
		pin.add_theme_stylebox_override("panel", pin_box)
		var pos: Vector2 = p[0]
		UIStyle.place(pin, pos - Vector2(14, 14), Vector2(28, 28))
		pin.tooltip_text = p[2]
		pin.add_child(UIStyle.full_rect(UIStyle.icon_rect(p[1], UIStyle.TEXT, 16, 2.0)))
		frame.add_child(pin)
		_map_pins.append(pin)

	# Start markers (coloured per slot, refreshed in _refresh_row)
	var starts: Array = cur_map["starts"]
	for i in starts.size():
		var m := Panel.new()
		var spot: Vector2 = starts[i]
		UIStyle.place(m, spot - Vector2(19, 19), Vector2(38, 38))
		var n := UIStyle.title(str(i + 1), 20, UIStyle.INK, 0)
		n.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
		n.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
		m.add_child(UIStyle.full_rect(n))
		frame.add_child(m)
		var rd := _ensure_row(i)
		rd["start_marker"] = m

	# Corner brackets
	var accent: Color = UIStyle.faction("Coalition")["accent"]
	frame.add_child(_bracket(accent, true))
	frame.add_child(_bracket(accent, false))

	# Legend
	var legend := HBoxContainer.new()
	legend.add_theme_constant_override("separation", 24)
	var sq := Panel.new()
	sq.custom_minimum_size = Vector2(14, 14)
	sq.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	sq.add_theme_stylebox_override("panel", UIStyle.box(UIStyle.TEXT, UIStyle.INK, 2))
	legend.add_child(_legend_item(sq, "Start position"))
	legend.add_child(_legend_item(UIStyle.icon_rect("rig", UIStyle.TEXT, 16), "Contested oil rig"))
	legend.add_child(_legend_item(UIStyle.icon_rect("radar", UIStyle.TEXT, 16), "Seam radar"))
	legend.add_child(_legend_item(UIStyle.icon_rect("anchor", UIStyle.TEXT, 16), "Harbour"))
	col.add_child(legend)

	# Map name row
	var name_row := HBoxContainer.new()
	name_row.add_theme_constant_override("separation", 24)
	var names := VBoxContainer.new()
	names.add_theme_constant_override("separation", 4)
	names.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_map_title = UIStyle.title(cur_map["name"], 34, UIStyle.TEXT, 2)
	_map_subtitle = UIStyle.caption(cur_map["subtitle"], 14, UIStyle.TEXT_3, 1)
	names.add_child(_map_title)
	names.add_child(_map_subtitle)
	name_row.add_child(names)
	var change := Button.new()
	change.text = "Change map"
	change.custom_minimum_size = Vector2(0, 44)
	change.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	change.add_theme_font_size_override("font_size", 14)
	change.pressed.connect(_cycle_map)
	name_row.add_child(change)
	col.add_child(name_row)

	# Map facts
	var facts := GridContainer.new()
	facts.columns = 2
	facts.add_theme_constant_override("h_separation", 32)
	facts.add_theme_constant_override("v_separation", 10)
	for fact in [["Centre", "Contested oil rig"], ["Crossings", "Destructible causeways"], ["Seams", "Capturable radar"], ["Water", "Circles the map"]]:
		var cell := VBoxContainer.new()
		cell.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		cell.add_theme_constant_override("separation", 9)
		var line := HBoxContainer.new()
		var k := UIStyle.label(fact[0], 14, UIStyle.TEXT_MUTED)
		k.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		line.add_child(k)
		line.add_child(UIStyle.label(fact[1], 14, UIStyle.TEXT))
		cell.add_child(line)
		var under := ColorRect.new()
		under.color = UIStyle.LINE_1
		under.custom_minimum_size = Vector2(0, 1)
		cell.add_child(under)
		facts.add_child(cell)
	col.add_child(facts)
	return col


func _bracket(colour: Color, top_left: bool) -> Control:
	var c := Control.new()
	c.mouse_filter = Control.MOUSE_FILTER_IGNORE
	var h := ColorRect.new()
	var v := ColorRect.new()
	h.color = colour
	v.color = colour
	if top_left:
		UIStyle.place(c, Vector2.ZERO, Vector2(22, 22))
		UIStyle.place(h, Vector2.ZERO, Vector2(22, 3))
		UIStyle.place(v, Vector2.ZERO, Vector2(3, 22))
	else:
		UIStyle.place(c, Vector2(760 - 22, 591 - 22), Vector2(22, 22))
		UIStyle.place(h, Vector2(0, 19), Vector2(22, 3))
		UIStyle.place(v, Vector2(19, 0), Vector2(3, 22))
	c.add_child(h)
	c.add_child(v)
	return c


func _legend_item(mark: Control, text: String) -> Control:
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", 8)
	row.add_child(mark)
	row.add_child(UIStyle.label(text, 13, UIStyle.TEXT_3))
	return row


# --- Players -------------------------------------------------------------------
func _ensure_row(i: int) -> Dictionary:
	while _rows.size() <= i:
		_rows.append({})
	return _rows[i]


func _build_players() -> Control:
	var sec := VBoxContainer.new()
	sec.add_theme_constant_override("separation", 10)
	sec.add_child(UIStyle.title("Players", 22, UIStyle.TEXT, 3))

	var heads := HBoxContainer.new()
	heads.add_theme_constant_override("separation", 16)
	var head_specs := [["Slot", 48, false], ["Player", 0, true], ["Faction", 350, false], ["Team", 96, false], ["Colour", 44, false]]
	var pad := Control.new()
	pad.custom_minimum_size = Vector2(0, 0)
	heads.add_child(pad)
	for h in head_specs:
		var l := UIStyle.caption(h[0], 12, UIStyle.TEXT_MUTED, 2)
		l.custom_minimum_size = Vector2(h[1], 0)
		if h[2]:
			l.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		heads.add_child(l)
	var head_margin := MarginContainer.new()
	head_margin.add_theme_constant_override("margin_left", 16)
	head_margin.add_theme_constant_override("margin_right", 16)
	head_margin.add_child(heads)
	sec.add_child(head_margin)

	for i in MatchConfig.players.size():
		sec.add_child(_build_player_row(i))
	return sec


func _build_player_row(i: int) -> Control:
	var row_data := _ensure_row(i)
	var p: Dictionary = MatchConfig.players[i]

	var card := PanelContainer.new()
	var card_box := UIStyle.box(Color(0.071, 0.09, 0.118, 0.96), UIStyle.LINE_2, 1)
	card_box.content_margin_left = 16
	card_box.content_margin_right = 16
	card.add_theme_stylebox_override("panel", card_box)
	card.custom_minimum_size = Vector2(0, 80)

	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", 16)
	row.alignment = BoxContainer.ALIGNMENT_CENTER
	card.add_child(row)

	# Slot badge
	var badge := Panel.new()
	badge.custom_minimum_size = Vector2(44, 44)
	badge.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	var badge_wrap := CenterContainer.new()
	badge_wrap.custom_minimum_size = Vector2(48, 0)
	badge_wrap.add_child(badge)
	var num := UIStyle.title(str(i + 1), 24, UIStyle.INK, 0)
	num.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	num.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	badge.add_child(UIStyle.full_rect(num))
	row.add_child(badge_wrap)
	row_data["badge"] = badge

	# Who
	var who := OptionButton.new()
	who.custom_minimum_size = Vector2(0, 44)
	who.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	who.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	who.tooltip_text = "Player %d type" % (i + 1)
	var opts: Array = WHO_OPTIONS[i] if i < WHO_OPTIONS.size() else WHO_OPTIONS[2]
	for o in opts:
		who.add_item(o)
		if NOT_YET.has(o):
			who.set_item_disabled(who.item_count - 1, true)
			who.set_item_tooltip(who.item_count - 1, NOT_YET_TIP)
	who.select(maxi(opts.find(p["who"]), 0))
	who.item_selected.connect(func(idx: int):
		MatchConfig.players[i]["who"] = opts[idx]
		_refresh_status()
	)
	row.add_child(who)

	# Faction picker
	var fac := HBoxContainer.new()
	fac.custom_minimum_size = Vector2(350, 0)
	fac.add_theme_constant_override("separation", 14)
	var group := HBoxContainer.new()
	group.add_theme_constant_override("separation", 6)
	var buttons := []
	for fname in FACTION_CHOICES:
		var fb := Button.new()
		fb.custom_minimum_size = Vector2(48, 44)
		fb.size_flags_vertical = Control.SIZE_SHRINK_CENTER
		fb.tooltip_text = fname
		fb.icon_alignment = HORIZONTAL_ALIGNMENT_CENTER
		fb.pressed.connect(func():
			MatchConfig.choose_faction(i, fname)
			for k in MatchConfig.players.size():
				_refresh_row(k)
		)
		group.add_child(fb)
		buttons.append(fb)
	fac.add_child(group)
	var fl := UIStyle.label("", 17, UIStyle.TEXT, UIStyle.display_font(600, 1))
	fl.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	fac.add_child(fl)
	row.add_child(fac)
	row_data["faction_buttons"] = buttons
	row_data["faction_label"] = fl

	# Team
	var team := OptionButton.new()
	team.custom_minimum_size = Vector2(96, 44)
	team.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	team.tooltip_text = "Player %d team" % (i + 1)
	for t in TEAM_OPTIONS:
		team.add_item(t)
	team.select(clampi(int(p["team"]), 0, 3))
	team.disabled = true
	team.tooltip_text = "Teams: " + NOT_YET_TIP.to_lower()
	team.item_selected.connect(func(idx: int): MatchConfig.players[i]["team"] = idx)
	row.add_child(team)

	# Colour
	var colour := Button.new()
	colour.custom_minimum_size = Vector2(44, 44)
	colour.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	row.add_child(colour)
	row_data["colour_button"] = colour
	return card


func _refresh_row(i: int) -> void:
	var r: Dictionary = _rows[i]
	var p: Dictionary = MatchConfig.players[i]
	# A side's colour is its faction's: the game can't recolour units yet.
	var colour: Color = UIStyle.faction(p["faction"])["accent"] if p["faction"] != "Random" else UIStyle.TEXT

	var badge: Panel = r["badge"]
	badge.add_theme_stylebox_override("panel", UIStyle.box(colour, Color(0, 0, 0, 0), 0, 10))

	var marker: Panel = r["start_marker"]
	var mbox := UIStyle.box(colour, UIStyle.INK, 2)
	mbox.shadow_color = Color(0, 0, 0, 0.6)
	mbox.shadow_size = 6
	mbox.shadow_offset = Vector2(0, 3)
	marker.add_theme_stylebox_override("panel", mbox)
	marker.tooltip_text = "Player %d start" % (i + 1)

	var current: String = p["faction"]
	var buttons: Array = r["faction_buttons"]
	for k in FACTION_CHOICES.size():
		var fname: String = FACTION_CHOICES[k]
		var on := fname == current
		var fc: Color = UIStyle.faction(fname)["accent"] if fname != "Random" else UIStyle.TEXT
		var fb: Button = buttons[k]
		var icon_key: String = UIStyle.faction(fname)["icon"] if fname != "Random" else "random"
		fb.icon = UIStyle.icon(icon_key, fc if on else UIStyle.TEXT_3, 24, 1.8)
		UIStyle.style_button(fb, UIStyle.SEL_BG if on else UIStyle.PANEL_DARK, fc if on else UIStyle.LINE_4, 1)
	var fl: Label = r["faction_label"]
	fl.text = current
	var label_colour: Color = UIStyle.faction(current)["accent"] if current != "Random" else UIStyle.TEXT
	fl.add_theme_color_override("font_color", label_colour)

	var cb: Button = r["colour_button"]
	var cbox := UIStyle.box(colour, UIStyle.INK, 2)
	cbox.expand_margin_left = 1
	cbox.expand_margin_right = 1
	cbox.expand_margin_top = 1
	cbox.expand_margin_bottom = 1
	cb.add_theme_stylebox_override("normal", cbox)
	cb.add_theme_stylebox_override("hover", UIStyle.box(colour.lightened(0.15), UIStyle.INK, 2))
	cb.add_theme_stylebox_override("pressed", cbox)
	cb.add_theme_stylebox_override("hover_pressed", cbox)
	cb.tooltip_text = "Each faction has its own colour"


func _refresh_status() -> void:
	var open := 0
	var filled := 0
	for p in MatchConfig.players:
		var who: String = p["who"]
		if who == "Closed":
			continue
		open += 1
		if who != "Open":
			filled += 1
	_slot_status.text = "%d of %d slots filled" % [filled, open]
	_slot_dot.color = UIStyle.GOOD if filled == open and filled >= 2 else UIStyle.WARN


# --- Rules ---------------------------------------------------------------------
func _build_rules() -> Control:
	var sec := VBoxContainer.new()
	sec.add_theme_constant_override("separation", 10)
	sec.add_child(UIStyle.title("Rules", 22, UIStyle.TEXT, 3))
	var grid := GridContainer.new()
	grid.columns = 2
	grid.add_theme_constant_override("h_separation", 10)
	grid.add_theme_constant_override("v_separation", 10)
	sec.add_child(grid)

	_credits_select = _select_cell(grid, "Starting credits", CREDIT_OPTIONS, MatchConfig.starting_credits)
	_credits_select.item_selected.connect(func(idx: int): MatchConfig.starting_credits = CREDIT_OPTIONS[idx])
	_speed_select = _select_cell(grid, "Game speed", SPEED_OPTIONS, MatchConfig.game_speed)
	_speed_select.item_selected.connect(func(idx: int): MatchConfig.game_speed = SPEED_OPTIONS[idx])
	for r in RULES:
		grid.add_child(_toggle_cell(r[0], r[1]))
	return sec


func _rule_cell() -> PanelContainer:
	var cell := PanelContainer.new()
	var b := UIStyle.box(Color(0.051, 0.067, 0.086, 0.96), UIStyle.LINE_2, 1)
	b.content_margin_left = 16
	b.content_margin_right = 16
	cell.add_theme_stylebox_override("panel", b)
	cell.custom_minimum_size = Vector2(0, 64)
	cell.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	return cell


func _select_cell(grid: GridContainer, text: String, options: Array, current: String) -> OptionButton:
	var cell := _rule_cell()
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", 16)
	var l := UIStyle.label(text, 15, UIStyle.TEXT)
	l.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	l.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	l.size_flags_vertical = Control.SIZE_FILL
	row.add_child(l)
	var sel := OptionButton.new()
	sel.custom_minimum_size = Vector2(150, 44)
	sel.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	for o in options:
		sel.add_item(o)
	sel.select(maxi(options.find(current), 0))
	row.add_child(sel)
	cell.add_child(row)
	grid.add_child(cell)
	return sel


func _toggle_cell(id: String, text: String) -> Control:
	var cell := _rule_cell()
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", 12)
	var l := UIStyle.label(text, 15, UIStyle.TEXT)
	l.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	l.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	l.size_flags_vertical = Control.SIZE_FILL
	row.add_child(l)
	var state := UIStyle.title("ON", 13, UIStyle.TEXT_MUTED, 2, 600)
	state.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	state.size_flags_vertical = Control.SIZE_FILL
	row.add_child(state)

	var sw := Button.new()
	sw.custom_minimum_size = Vector2(60, 44)
	sw.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	sw.tooltip_text = text
	var empty := StyleBoxEmpty.new()
	for s in ["normal", "hover", "pressed", "hover_pressed", "disabled"]:
		sw.add_theme_stylebox_override(s, empty)
	sw.add_theme_stylebox_override("focus", UIStyle.focus_box())
	var track := Panel.new()
	UIStyle.place(track, Vector2(0, 9), Vector2(60, 26))
	track.mouse_filter = Control.MOUSE_FILTER_IGNORE
	var knob := ColorRect.new()
	UIStyle.place(knob, Vector2(3, 12), Vector2(26, 20))
	knob.mouse_filter = Control.MOUSE_FILTER_IGNORE
	sw.add_child(track)
	sw.add_child(knob)
	row.add_child(sw)
	cell.add_child(row)

	if not MatchConfig.LIVE_RULES.has(id):
		sw.disabled = true
		sw.tooltip_text = "Always on: turning it off is " + NOT_YET_TIP.to_lower()
		cell.modulate.a = 0.6
	_rule_toggles[id] = {"state": state, "track": track, "knob": knob}
	sw.pressed.connect(func():
		MatchConfig.rules[id] = not bool(MatchConfig.rules.get(id, false))
		_refresh_toggle(id)
	)
	_refresh_toggle(id)
	return cell


func _refresh_toggle(id: String) -> void:
	var on := bool(MatchConfig.rules.get(id, false))
	var t: Dictionary = _rule_toggles[id]
	var accent: Color = UIStyle.faction("Coalition")["accent"]
	var state: Label = t["state"]
	state.text = "ON" if on else "OFF"
	state.add_theme_color_override("font_color", accent if on else UIStyle.TEXT_MUTED)
	var track: Panel = t["track"]
	track.add_theme_stylebox_override("panel", UIStyle.box(UIStyle.SEL_BG if on else UIStyle.PANEL_DARK, accent if on else UIStyle.LINE_4, 1))
	var knob: ColorRect = t["knob"]
	knob.color = accent if on else Color("#6F7C88")
	var tw := knob.create_tween()
	tw.tween_property(knob, "position:x", 31.0 if on else 3.0, 0.1)


# --- Actions -------------------------------------------------------------------
func _build_actions() -> Control:
	var row := HBoxContainer.new()
	row.alignment = BoxContainer.ALIGNMENT_END
	row.add_theme_constant_override("separation", 16)

	var save := Button.new()
	save.text = "Save preset"
	save.custom_minimum_size = Vector2(0, 68)
	save.add_theme_font_size_override("font_size", 16)
	var sb := UIStyle.box(UIStyle.PANEL, UIStyle.LINE_4, 1)
	sb.content_margin_left = 28
	sb.content_margin_right = 28
	save.add_theme_stylebox_override("normal", sb)
	save.pressed.connect(_save_preset)
	row.add_child(save)

	var accent: Color = UIStyle.faction("Coalition")["accent"]
	var ink := Color("#07111C")
	var deploy := Button.new()
	deploy.text = "DEPLOY"
	deploy.icon = UIStyle.icon("arrow_right", ink, 24, 2.5)
	deploy.icon_alignment = HORIZONTAL_ALIGNMENT_RIGHT
	deploy.custom_minimum_size = Vector2(0, 68)
	deploy.add_theme_font_override("font", UIStyle.display_font(700, 3))
	deploy.add_theme_font_size_override("font_size", 26)
	deploy.add_theme_constant_override("h_separation", 16)
	UIStyle.style_button(deploy, accent, Color(0, 0, 0, 0), 0, 18, ink)
	for s in ["normal", "hover", "pressed", "hover_pressed"]:
		var st := deploy.get_theme_stylebox(s) as StyleBoxFlat
		st.content_margin_left = 48
		st.content_margin_right = 44
	deploy.pressed.connect(_deploy)
	row.add_child(deploy)
	return row


func _deploy() -> void:
	var humans := 0
	var active := 0
	for p in MatchConfig.players:
		var who: String = p["who"]
		if who == "You":
			humans += 1
		if who != "Open" and who != "Closed":
			active += 1
	if humans == 0:
		_toast_msg("Put yourself in a slot before deploying.")
		return
	if active < 2:
		_toast_msg("You need at least one opponent.")
		return
	MatchConfig.lock_in()
	UIStyle.goto(self, GAME_SCENE)


func _cycle_map() -> void:
	var m: Dictionary = MatchConfig.cycle_map()
	_map_img.texture = UIStyle.art(m["art"])
	_map_img.tooltip_text = m["tooltip"]
	_map_title.text = m["name"]
	_map_subtitle.text = m["subtitle"]
	UIStyle.place(_map_rig, m["rig"], Vector2(34, 34))
	var pins: Array = m["pins"]
	for i in mini(_map_pins.size(), pins.size()):
		var pin: Panel = _map_pins[i]
		var p: Array = pins[i]
		UIStyle.place(pin, (p[0] as Vector2) - Vector2(14, 14), Vector2(28, 28))
		pin.tooltip_text = p[2]
	var starts: Array = m["starts"]
	for i in mini(_rows.size(), starts.size()):
		if _rows[i].has("start_marker"):
			UIStyle.place(_rows[i]["start_marker"], (starts[i] as Vector2) - Vector2(19, 19), Vector2(38, 38))
	_toast_msg("Map: %s" % m["name"])


func _save_preset() -> void:
	var cfg := ConfigFile.new()
	cfg.set_value("skirmish", "map_id", MatchConfig.map_id)
	cfg.set_value("skirmish", "players", MatchConfig.players)
	cfg.set_value("skirmish", "starting_credits", MatchConfig.starting_credits)
	cfg.set_value("skirmish", "game_speed", MatchConfig.game_speed)
	cfg.set_value("skirmish", "rules", MatchConfig.rules)
	if cfg.save(PRESET_PATH) == OK:
		_toast_msg("Preset saved.")
	else:
		_toast_msg("Couldn't save the preset.")


func _load_preset() -> void:
	var cfg := ConfigFile.new()
	if cfg.load(PRESET_PATH) != OK:
		return
	MatchConfig.map_id = cfg.get_value("skirmish", "map_id", MatchConfig.map_id)
	var players = cfg.get_value("skirmish", "players", null)
	if players is Array and players.size() == MatchConfig.players.size():
		MatchConfig.players = players
	MatchConfig.starting_credits = cfg.get_value("skirmish", "starting_credits", MatchConfig.starting_credits)
	MatchConfig.game_speed = cfg.get_value("skirmish", "game_speed", MatchConfig.game_speed)
	var rules = cfg.get_value("skirmish", "rules", null)
	if rules is Dictionary:
		MatchConfig.rules.merge(rules, true)


# --- Toast ---------------------------------------------------------------------
func _build_toast() -> void:
	_toast = UIStyle.panel(Color(0.051, 0.067, 0.086, 0.96), UIStyle.LINE_3, 1, 14)
	_toast.add_child(UIStyle.label("", 15, UIStyle.TEXT))
	_toast.anchor_left = 0.5
	_toast.anchor_right = 0.5
	_toast.offset_top = 40
	_toast.grow_horizontal = Control.GROW_DIRECTION_BOTH
	_toast.modulate.a = 0.0
	_toast.mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(_toast)


func _toast_msg(msg: String) -> void:
	(_toast.get_child(0) as Label).text = msg
	_toast.reset_size()
	var tw := _toast.create_tween()
	tw.tween_property(_toast, "modulate:a", 1.0, 0.15)
	tw.tween_interval(2.2)
	tw.tween_property(_toast, "modulate:a", 0.0, 0.4)
