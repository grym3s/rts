extends Control
## Bastion main menu. Layout built from the "Main menu" artboard (1920x1080).

const UIStyle := preload("res://ui/bastion/ui_style.gd")
const MatchConfig := preload("res://ui/bastion/match_config.gd")

signal campaign_requested(faction: String)

const SKIRMISH_SCENE := "res://ui/bastion/skirmish/skirmish_setup.tscn"
const MULTIPLAYER_SCENE := "res://ui/bastion/multiplayer/multiplayer_lobby.tscn"
var BG_TEXTURE: Texture2D = UIStyle.art("menu_bg.png")

var _toast: Label


func _ready() -> void:
	UIStyle.apply_design_scale(self)
	theme = UIStyle.get_ui_theme()
	_build_background()
	_build_left_column()
	_build_campaign_cards()
	_build_footer()
	_build_toast()


func _build_background() -> void:
	var base := ColorRect.new()
	base.color = UIStyle.BG
	add_child(UIStyle.full_rect(base))

	var bg := TextureRect.new()
	bg.texture = BG_TEXTURE
	bg.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	bg.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_COVERED
	bg.mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(UIStyle.full_rect(bg))

	# Faction markers sit on the islands of the background art (1920x1080 coords).
	_add_marker(bg, Vector2(1130, 177), "ascendant", "ASCENDANT", UIStyle.faction("Ascendant")["accent"])
	_add_marker(bg, Vector2(882, 560), "coalition", "COALITION", UIStyle.faction("Coalition")["accent"])
	_add_marker(bg, Vector2(1377, 560), "hegemony", "HEGEMONY", UIStyle.faction("Hegemony")["accent"])
	_add_contested(bg, Vector2(1130, 427))

	var fade_left := UIStyle.gradient_rect([
		[0.0, Color(0.027, 0.039, 0.055, 0.94)],
		[0.3, Color(0.027, 0.039, 0.055, 0.78)],
		[0.5, Color(0.027, 0.039, 0.055, 0.0)],
		[1.0, Color(0.027, 0.039, 0.055, 0.0)],
	])
	add_child(UIStyle.full_rect(fade_left))
	var fade_bottom := UIStyle.gradient_rect([
		[0.0, Color(0.027, 0.039, 0.055, 0.0)],
		[0.7, Color(0.027, 0.039, 0.055, 0.0)],
		[1.0, Color(0.027, 0.039, 0.055, 0.9)],
	], true)
	add_child(UIStyle.full_rect(fade_bottom))
	add_child(UIStyle.full_rect(UIStyle.scanlines(0.14, 4.0)))


func _add_marker(parent: Control, pos: Vector2, icon_key: String, text: String, colour: Color) -> void:
	var col := VBoxContainer.new()
	col.alignment = BoxContainer.ALIGNMENT_BEGIN
	col.add_theme_constant_override("separation", 6)
	col.mouse_filter = Control.MOUSE_FILTER_IGNORE
	UIStyle.place(col, pos, Vector2(160, 80))

	var badge := PanelContainer.new()
	badge.add_theme_stylebox_override("panel", UIStyle.box(Color(0.027, 0.039, 0.055, 0.9), colour, 1))
	badge.custom_minimum_size = Vector2(46, 46)
	badge.size_flags_horizontal = Control.SIZE_SHRINK_CENTER
	badge.add_child(UIStyle.icon_rect(icon_key, colour, 28, 1.8))
	col.add_child(badge)

	var tag := PanelContainer.new()
	var tag_box := UIStyle.box(Color(0.027, 0.039, 0.055, 0.85))
	tag_box.content_margin_left = 10
	tag_box.content_margin_right = 10
	tag_box.content_margin_top = 3
	tag_box.content_margin_bottom = 3
	tag.add_theme_stylebox_override("panel", tag_box)
	tag.size_flags_horizontal = Control.SIZE_SHRINK_CENTER
	tag.add_child(UIStyle.title(text, 14, colour, 3))
	col.add_child(tag)
	UIStyle.passthrough(col)
	parent.add_child(col)


func _add_contested(parent: Control, pos: Vector2) -> void:
	var col := VBoxContainer.new()
	col.add_theme_constant_override("separation", 4)
	UIStyle.place(col, pos, Vector2(160, 84))
	var svg := "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"56\" height=\"56\" viewBox=\"0 0 56 56\" fill=\"none\" stroke=\"#FFFFFF\" stroke-width=\"2\"><circle cx=\"28\" cy=\"28\" r=\"13\"/><path d=\"M28 2v12M28 42v12M2 28h12M42 28h12\"/><circle cx=\"28\" cy=\"28\" r=\"3.5\" fill=\"#FFFFFF\"/></svg>"
	var reticle := TextureRect.new()
	reticle.texture = UIStyle.svg_texture(svg)
	reticle.custom_minimum_size = Vector2(56, 56)
	reticle.size_flags_horizontal = Control.SIZE_SHRINK_CENTER
	reticle.stretch_mode = TextureRect.STRETCH_KEEP_CENTERED
	col.add_child(reticle)
	UIStyle.pulse(reticle, 1.8)

	var tag := PanelContainer.new()
	var tag_box := UIStyle.box(Color(0.027, 0.039, 0.055, 0.85))
	tag_box.content_margin_left = 8
	tag_box.content_margin_right = 8
	tag_box.content_margin_top = 2
	tag_box.content_margin_bottom = 2
	tag.add_theme_stylebox_override("panel", tag_box)
	tag.size_flags_horizontal = Control.SIZE_SHRINK_CENTER
	tag.add_child(UIStyle.title("CONTESTED", 13, Color.WHITE, 3))
	col.add_child(tag)
	UIStyle.passthrough(col)
	col.mouse_filter = Control.MOUSE_FILTER_IGNORE
	parent.add_child(col)


func _build_left_column() -> void:
	var col := VBoxContainer.new()
	col.add_theme_constant_override("separation", 48)
	col.alignment = BoxContainer.ALIGNMENT_CENTER
	col.anchor_top = 0.0
	col.anchor_bottom = 1.0
	col.offset_left = 120
	col.offset_right = 840
	add_child(col)

	# Title block
	var head := VBoxContainer.new()
	head.add_theme_constant_override("separation", 20)
	col.add_child(head)
	head.add_child(UIStyle.caption("Coalition · Hegemony · Ascendant", 14, UIStyle.TEXT_3, 4))

	var title_row := HBoxContainer.new()
	title_row.add_theme_constant_override("separation", 24)
	var emblem_svg := "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100\" height=\"100\" viewBox=\"0 0 48 48\" fill=\"none\"><path d=\"M18 13H30V8L44 4L40 18H35V30H40L44 44L30 40V35H18V40L4 44L8 30H13V18H8L4 4L18 8Z\" stroke=\"#E8EDF2\" stroke-width=\"2.2\" fill=\"#E8EDF2\" fill-opacity=\"0.06\"/><path d=\"M24 17.5l6.5 6.5-6.5 6.5-6.5-6.5z\" fill=\"#E8EDF2\"/></svg>"
	var emblem := TextureRect.new()
	emblem.texture = UIStyle.svg_texture(emblem_svg)
	emblem.custom_minimum_size = Vector2(100, 100)
	emblem.stretch_mode = TextureRect.STRETCH_KEEP_CENTERED
	title_row.add_child(emblem)
	var h1 := UIStyle.title("BASTION", 112, UIStyle.TEXT, 7)
	h1.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	h1.add_theme_color_override("font_shadow_color", Color(0, 0, 0, 0.6))
	h1.add_theme_constant_override("shadow_offset_y", 4)
	h1.add_theme_constant_override("shadow_outline_size", 12)
	title_row.add_child(h1)
	head.add_child(title_row)

	var tag_row := HBoxContainer.new()
	tag_row.add_theme_constant_override("separation", 16)
	var bars := HBoxContainer.new()
	bars.add_theme_constant_override("separation", 4)
	bars.alignment = BoxContainer.ALIGNMENT_CENTER
	for f in ["Coalition", "Hegemony", "Ascendant"]:
		var bar := ColorRect.new()
		bar.color = UIStyle.faction(f)["accent"]
		bar.custom_minimum_size = Vector2(28, 4)
		bar.size_flags_vertical = Control.SIZE_SHRINK_CENTER
		bars.add_child(bar)
	tag_row.add_child(bars)
	tag_row.add_child(UIStyle.label("Three factions. Three fronts. One war.", 20, UIStyle.TEXT_2))
	head.add_child(tag_row)

	# Menu
	var nav := VBoxContainer.new()
	nav.add_theme_constant_override("separation", 2)
	nav.custom_minimum_size = Vector2(520, 0)
	nav.size_flags_horizontal = Control.SIZE_SHRINK_BEGIN
	col.add_child(nav)

	var cont := _primary_button("Continue", "Coalition campaign · Mission [N]")
	cont.pressed.connect(_on_campaign_card.bind("Coalition", false))
	nav.add_child(cont)
	var gap := Control.new()
	gap.custom_minimum_size = Vector2(0, 16)
	nav.add_child(gap)

	var items := [
		["01", "Campaign", func(): _toast_msg("Campaign missions aren't built yet.")],
		["02", "Skirmish", func(): UIStyle.goto(self, SKIRMISH_SCENE)],
		["03", "Multiplayer", func(): UIStyle.goto(self, MULTIPLAYER_SCENE)],
		["04", "Unit Codex", func(): _toast_msg("The Unit Codex isn't built yet.")],
		["05", "Options", func(): _toast_msg("Options aren't built yet.")],
		["06", "Quit", func(): get_tree().quit()],
	]
	for it in items:
		var b := _menu_item(it[0], it[1], UIStyle.TEXT_3 if it[1] == "Quit" else UIStyle.TEXT)
		b.pressed.connect(it[2])
		nav.add_child(b)
	cont.call_deferred("grab_focus")


func _primary_button(text: String, sub: String) -> Button:
	var accent: Color = UIStyle.faction("Coalition")["accent"]
	var b := Button.new()
	b.custom_minimum_size = Vector2(520, 76)
	UIStyle.style_button(b, accent, Color(0, 0, 0, 0), 0, 18)
	var row := HBoxContainer.new()
	row.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	row.offset_left = 24
	row.offset_right = -28
	row.add_theme_constant_override("separation", 24)
	var texts := VBoxContainer.new()
	texts.alignment = BoxContainer.ALIGNMENT_CENTER
	texts.add_theme_constant_override("separation", 2)
	texts.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	var ink := Color("#07111C")
	texts.add_child(UIStyle.title(text, 28, ink, 2))
	texts.add_child(UIStyle.label(sub, 14, ink, UIStyle.body_font(500)))
	row.add_child(texts)
	var arrow := UIStyle.icon_rect("arrow_right", ink, 26, 2.5)
	arrow.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	row.add_child(arrow)
	b.add_child(row)
	UIStyle.passthrough(b)
	return b


func _menu_item(num: String, text: String, colour: Color) -> Button:
	var b := Button.new()
	b.custom_minimum_size = Vector2(520, 56)
	var clear := UIStyle.box(Color(0, 0, 0, 0))
	var hover := UIStyle.box(Color(1, 1, 1, 0.07))
	b.add_theme_stylebox_override("normal", clear)
	b.add_theme_stylebox_override("pressed", hover)
	b.add_theme_stylebox_override("hover", hover)
	b.add_theme_stylebox_override("hover_pressed", hover)
	b.add_theme_stylebox_override("focus", UIStyle.focus_box())
	var row := HBoxContainer.new()
	row.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	row.offset_left = 24
	row.add_theme_constant_override("separation", 20)
	var n := UIStyle.label(num, 14, UIStyle.TEXT_MUTED, UIStyle.display_font(600, 1))
	n.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	n.size_flags_vertical = Control.SIZE_FILL
	row.add_child(n)
	var t := UIStyle.title(text, 28, colour, 2, 600)
	t.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	t.size_flags_vertical = Control.SIZE_FILL
	row.add_child(t)
	b.add_child(row)
	UIStyle.passthrough(b)
	# Slide-in on hover / focus, like the design's padding shift.
	var slide := func(to: float):
		var tw := row.create_tween()
		tw.tween_property(row, "offset_left", to, 0.12)
	b.mouse_entered.connect(slide.bind(32.0))
	b.mouse_exited.connect(slide.bind(24.0))
	b.focus_entered.connect(slide.bind(32.0))
	b.focus_exited.connect(slide.bind(24.0))
	return b


func _build_campaign_cards() -> void:
	var wrap := VBoxContainer.new()
	wrap.add_theme_constant_override("separation", 14)
	wrap.anchor_left = 1.0
	wrap.anchor_right = 1.0
	wrap.anchor_top = 1.0
	wrap.anchor_bottom = 1.0
	wrap.offset_left = -1080
	wrap.offset_right = -120
	wrap.offset_bottom = -72
	wrap.grow_vertical = Control.GROW_DIRECTION_BEGIN
	add_child(wrap)
	wrap.add_child(UIStyle.caption("Campaigns", 13, UIStyle.TEXT_3, 4))

	var grid := HBoxContainer.new()
	grid.add_theme_constant_override("separation", 16)
	wrap.add_child(grid)
	var cards := [
		["Coalition", "Mission [N] of [TOTAL]", "IN PROGRESS", false],
		["Hegemony", "Mission 1", "NOT STARTED", false],
		["Ascendant", "Finish another campaign", "LOCKED", true],
	]
	for c in cards:
		grid.add_child(_campaign_card(c[0], c[1], c[2], c[3]))


func _campaign_card(fname: String, progress: String, state: String, locked: bool) -> Button:
	var f := UIStyle.faction(fname)
	var accent: Color = f["accent"]
	var b := Button.new()
	b.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	b.custom_minimum_size = Vector2(0, 150)
	UIStyle.style_button(b, Color(0.051, 0.067, 0.086, 0.94), UIStyle.LINE_3, 1)
	b.pressed.connect(_on_campaign_card.bind(fname, locked))

	var strip := ColorRect.new()
	strip.color = accent
	strip.anchor_right = 1.0
	strip.offset_bottom = 3
	b.add_child(strip)

	var col := VBoxContainer.new()
	col.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	col.offset_left = 20
	col.offset_top = 20
	col.offset_right = -20
	col.offset_bottom = -20
	col.add_theme_constant_override("separation", 12)
	var head := HBoxContainer.new()
	head.add_theme_constant_override("separation", 12)
	head.add_child(UIStyle.icon_rect(f["icon"], accent, 26, 1.8))
	head.add_child(UIStyle.title(fname, 22, UIStyle.TEXT, 2))
	col.add_child(head)
	var blurb := UIStyle.label(f["blurb"], 14, UIStyle.TEXT_2)
	blurb.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	col.add_child(blurb)
	var spacer := Control.new()
	spacer.size_flags_vertical = Control.SIZE_EXPAND_FILL
	col.add_child(spacer)
	var foot := HBoxContainer.new()
	var left := HBoxContainer.new()
	left.add_theme_constant_override("separation", 6)
	left.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	if locked:
		left.add_child(UIStyle.icon_rect("lock", UIStyle.TEXT_3, 13, 2.5))
	left.add_child(UIStyle.label(progress, 13, UIStyle.TEXT_3))
	foot.add_child(left)
	foot.add_child(UIStyle.title(state, 13, accent, 1, 600))
	col.add_child(foot)
	b.add_child(col)
	UIStyle.passthrough(b)
	return b


func _build_footer() -> void:
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", 32)
	row.anchor_top = 1.0
	row.anchor_bottom = 1.0
	row.offset_left = 120
	row.offset_top = -60
	row.offset_bottom = -40
	var version: String = ProjectSettings.get_setting("application/config/version", "")
	if version == "":
		version = "dev"
	row.add_child(UIStyle.label("Godot build %s" % version, 13, UIStyle.TEXT_MUTED, UIStyle.body_font(400, 1)))
	row.add_child(UIStyle.label("Commander: %s" % MatchConfig.player_name, 13, UIStyle.TEXT_MUTED, UIStyle.body_font(400, 1)))
	add_child(row)


func _build_toast() -> void:
	_toast = UIStyle.label("", 15, UIStyle.TEXT)
	var p := UIStyle.panel(Color(0.051, 0.067, 0.086, 0.96), UIStyle.LINE_3, 1, 14)
	p.name = "Toast"
	p.add_child(_toast)
	p.anchor_left = 0.5
	p.anchor_right = 0.5
	p.offset_top = 40
	p.grow_horizontal = Control.GROW_DIRECTION_BOTH
	p.modulate.a = 0.0
	p.mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(p)


func _toast_msg(msg: String) -> void:
	_toast.text = msg
	var p := _toast.get_parent() as Control
	p.reset_size()
	var tw := p.create_tween()
	tw.tween_property(p, "modulate:a", 1.0, 0.15)
	tw.tween_interval(2.2)
	tw.tween_property(p, "modulate:a", 0.0, 0.4)


func _on_campaign_card(fname: String, locked: bool) -> void:
	if locked:
		_toast_msg("Finish another campaign to unlock the Ascendant.")
		return
	campaign_requested.emit(fname)
	_toast_msg("Campaign missions aren't built yet.")
