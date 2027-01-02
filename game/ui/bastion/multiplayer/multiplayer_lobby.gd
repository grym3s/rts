extends Control
## Multiplayer lobby. Bastion-styled (UIStyle), wired to the NetLobby autoload (ENet).
## Host or join a match, set your name / faction / team, toggle ready, and the host broadcasts
## StartMatch which flips every peer into the lockstep match scene.

const UIStyle := preload("res://ui/bastion/ui_style.gd")

const MAIN_MENU_SCENE := "res://ui/bastion/main_menu/main_menu.tscn"
const GAME_SCENE := "res://main.tscn"
const DEFAULT_PORT := 7777

var BG_TEXTURE: Texture2D = UIStyle.art("menu_bg.png")

var _status_label: Label
var _slots_box: VBoxContainer
var _address_edit: LineEdit
var _name_edit: LineEdit
var _faction_btn: OptionButton
var _team_btn: OptionButton
var _ready_button: Button
var _start_button: Button
var _toast: PanelContainer
var _hosted := false
var _joined := false


func _ready() -> void:
	UIStyle.apply_design_scale(self)
	theme = UIStyle.get_ui_theme()
	_build_background()
	var root := VBoxContainer.new()
	root.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	root.offset_left = 96
	root.offset_top = 44
	root.offset_right = -96
	root.offset_bottom = -48
	root.add_theme_constant_override("separation", 22)
	add_child(root)
	root.add_child(_build_header())
	root.add_child(_build_connect())
	root.add_child(_build_settings())
	root.add_child(_build_slots())
	root.add_child(_build_actions())
	_build_toast()
	NetLobby.LobbyChanged.connect(_refresh)
	NetLobby.MatchStarted.connect(_on_match_started)
	NetLobby.Joined.connect(_on_joined)
	_refresh()


func _unhandled_input(event: InputEvent) -> void:
	if event.is_action_pressed("ui_cancel"):
		get_viewport().set_input_as_handled()
		UIStyle.goto(self, MAIN_MENU_SCENE)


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
	wrap.add_theme_constant_override("separation", 16)
	var row := HBoxContainer.new()
	wrap.add_child(row)
	var back := Button.new()
	back.text = "MAIN MENU"
	back.icon = UIStyle.icon("arrow_left", UIStyle.TEXT_3, 18, 2.0)
	back.flat = true
	back.size_flags_horizontal = Control.SIZE_SHRINK_BEGIN
	back.add_theme_font_size_override("font_size", 14)
	back.add_theme_color_override("font_color", UIStyle.TEXT_3)
	back.add_theme_color_override("font_hover_color", Color.WHITE)
	var empty := StyleBoxEmpty.new()
	for s in ["normal", "hover", "pressed", "hover_pressed"]:
		back.add_theme_stylebox_override(s, empty)
	back.pressed.connect(func(): UIStyle.goto(self, MAIN_MENU_SCENE))
	row.add_child(back)
	row.add_child(UIStyle.title("Multiplayer", 60, UIStyle.TEXT, 5))
	var rule := ColorRect.new()
	rule.color = UIStyle.LINE_2
	rule.custom_minimum_size = Vector2(0, 1)
	wrap.add_child(rule)
	return wrap


func _build_connect() -> Control:
	var panel := HBoxContainer.new()
	panel.add_theme_constant_override("separation", 12)

	var host := Button.new()
	host.text = "HOST MATCH"
	host.custom_minimum_size = Vector2(0, 56)
	host.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	var accent: Color = UIStyle.faction("Coalition")["accent"]
	UIStyle.style_button(host, accent, Color(0, 0, 0, 0), 0, 14)
	host.pressed.connect(_on_host)
	panel.add_child(host)

	var addr_label := UIStyle.label("or join", 15, UIStyle.TEXT_3)
	addr_label.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	panel.add_child(addr_label)

	_address_edit = LineEdit.new()
	_address_edit.text = "127.0.0.1"
	_address_edit.custom_minimum_size = Vector2(200, 56)
	_address_edit.placeholder_text = "IP address"
	panel.add_child(_address_edit)

	var join := Button.new()
	join.text = "JOIN"
	join.custom_minimum_size = Vector2(0, 56)
	join.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	UIStyle.style_button(join, UIStyle.PANEL, UIStyle.LINE_4, 1)
	join.pressed.connect(_on_join)
	panel.add_child(join)

	_status_label = UIStyle.caption("Not connected.", 14, UIStyle.TEXT_3, 1)
	return panel


func _build_settings() -> Control:
	var sec := VBoxContainer.new()
	sec.add_theme_constant_override("separation", 10)
	sec.add_child(UIStyle.title("Your player", 22, UIStyle.TEXT, 3))

	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", 12)

	_name_edit = LineEdit.new()
	_name_edit.text = "Player"
	_name_edit.custom_minimum_size = Vector2(220, 52)
	_name_edit.placeholder_text = "Name"
	_name_edit.text_changed.connect(func(_t): _apply_settings())
	row.add_child(_name_edit)

	_faction_btn = OptionButton.new()
	_faction_btn.custom_minimum_size = Vector2(200, 52)
	for faction_name in UIStyle.FACTIONS:
		_faction_btn.add_item(faction_name)
	_faction_btn.item_selected.connect(func(_i): _apply_settings())
	row.add_child(_faction_btn)

	_team_btn = OptionButton.new()
	_team_btn.custom_minimum_size = Vector2(160, 52)
	_team_btn.add_item("Team 1")
	_team_btn.add_item("Team 2")
	_team_btn.item_selected.connect(func(_i): _apply_settings())
	row.add_child(_team_btn)

	sec.add_child(row)
	return sec


func _build_slots() -> Control:
	var sec := VBoxContainer.new()
	sec.add_theme_constant_override("separation", 10)
	sec.add_child(UIStyle.title("Players", 22, UIStyle.TEXT, 3))
	_slots_box = VBoxContainer.new()
	_slots_box.add_theme_constant_override("separation", 8)
	sec.add_child(_slots_box)
	return sec


func _build_actions() -> Control:
	var row := HBoxContainer.new()
	row.alignment = BoxContainer.ALIGNMENT_END
	row.add_theme_constant_override("separation", 16)

	_ready_button = Button.new()
	_ready_button.text = "READY"
	_ready_button.custom_minimum_size = Vector2(0, 68)
	_ready_button.add_theme_font_size_override("font_size", 16)
	var sb := UIStyle.box(UIStyle.PANEL, UIStyle.LINE_4, 1)
	sb.content_margin_left = 28
	sb.content_margin_right = 28
	_ready_button.add_theme_stylebox_override("normal", sb)
	_ready_button.pressed.connect(_on_ready)
	row.add_child(_ready_button)

	_start_button = Button.new()
	_start_button.text = "START MATCH"
	_start_button.icon = UIStyle.icon("arrow_right", Color("#07111C"), 24, 2.5)
	_start_button.custom_minimum_size = Vector2(0, 68)
	_start_button.add_theme_font_override("font", UIStyle.display_font(700, 3))
	_start_button.add_theme_font_size_override("font_size", 26)
	_start_button.add_theme_constant_override("h_separation", 16)
	var accent: Color = UIStyle.faction("Coalition")["accent"]
	UIStyle.style_button(_start_button, accent, Color(0, 0, 0, 0), 0, 18, Color("#07111C"))
	_start_button.pressed.connect(_on_start)
	row.add_child(_start_button)
	return row


func _can_set_slot() -> bool:
	return _hosted or _joined


func _apply_settings() -> void:
	if not _can_set_slot():
		return
	var name := _name_edit.text.strip_edges()
	if name == "":
		name = "Player"
	NetLobby.SetSlot(NetLobby.SelfId, name, _faction_btn.selected, _team_btn.selected)


func _on_host() -> void:
	NetLobby.Host(DEFAULT_PORT)
	_hosted = true
	_toast_msg("Hosting on port %d — waiting for players." % DEFAULT_PORT)
	_apply_settings()


func _on_join() -> void:
	var addr := _address_edit.text.strip_edges()
	if addr == "":
		addr = "127.0.0.1"
	NetLobby.Join(addr, DEFAULT_PORT)
	_toast_msg("Joining %s:%d..." % [addr, DEFAULT_PORT])


func _on_joined() -> void:
	_joined = true
	_toast_msg("Connected — set your player, then Ready.")
	_apply_settings()


func _on_ready() -> void:
	NetLobby.SetReady(true)
	_ready_button.text = "READY ✓"
	_toast_msg("Ready.")


func _on_start() -> void:
	NetLobby.StartMatch()


func _on_match_started() -> void:
	_toast_msg("Match starting...")
	UIStyle.goto(self, GAME_SCENE)


func _refresh() -> void:
	if _slots_box == null:
		return
	for child in _slots_box.get_children():
		child.queue_free()
	var slot_rows = NetLobby.GetSlotData()
	if slot_rows.is_empty():
		_slots_box.add_child(UIStyle.label("No players yet.", 15, UIStyle.TEXT_3))
		_status_label.text = "Not connected." if not (_hosted or _joined) else ("Hosting — waiting for players." if _hosted else "Connected.")
	else:
		var lines: Array = []
		for row in slot_rows:
			var ready_mark := "✓" if bool(row["ready"]) else "…"
			lines.append("P%d  %s  —  %s  team %d  [%s]" % [int(row["peer_id"]), row["name"], _faction_name(int(row["faction"])), int(row["team"]), ready_mark])
		_slots_box.add_child(UIStyle.label("\n".join(lines), 15, UIStyle.TEXT))
		_status_label.text = "%d player(s) in lobby." % slot_rows.size()
	var all_ready: bool = slot_rows.size() >= 2
	for row in slot_rows:
		if not bool(row["ready"]):
			all_ready = false
	_start_button.disabled = not (_hosted and all_ready)


func _faction_name(faction: int) -> String:
	var names := UIStyle.FACTIONS.keys()
	if faction >= 0 and faction < names.size():
		return names[faction]
	return "Faction %d" % faction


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