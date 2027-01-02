extends RefCounted
## Bastion UI style kit. Preload it: const UIStyle := preload("res://ui/bastion/ui_style.gd")
## Colours, fonts, faction data, SVG icon generation and StyleBox helpers
## shared by every screen. Ported from the "Bastion UI" design canvas.

# --- Palette -----------------------------------------------------------------
const BG := Color("#070A0E")
const BG_HUD := Color("#0B0F13")
const PANEL := Color("#131920")
const PANEL_DARK := Color("#0A0E12")
const PANEL_DEEP := Color("#080B0E")
const SEL_BG := Color("#16202B")
const LINE_1 := Color("#232C35")
const LINE_2 := Color("#2A343E")
const LINE_3 := Color("#2F3A45")
const LINE_4 := Color("#3A4652")
const TEXT := Color("#E8EDF2")
const TEXT_2 := Color("#C4CED8")
const TEXT_3 := Color("#A9B6C2")
const TEXT_MUTED := Color("#8494A3")
const TEXT_DIM := Color("#5E6B77")
const INK := Color("#06090C")
const GOOD := Color("#4CC38A")
const GOOD_TEXT := Color("#6FE0A8")
const WARN := Color("#E8C547")
const DANGER := Color("#FF6B61")
const DANGER_TEXT := Color("#FFA69F")

const PLAYER_COLOURS := [
	["blue", Color("#4DA3FF")],
	["amber", Color("#E8A33D")],
	["teal", Color("#5FE0C8")],
	["coral", Color("#FF8A80")],
	["violet", Color("#C3AEFF")],
	["white", Color("#E8EDF2")],
]

# --- Icons (24x24 stroke paths, same as the design) ---------------------------
const ICON := {
	"coalition": "M12 2l8 3.5v6.5c0 4.6-3.4 8-8 10-4.6-2-8-5.4-8-10V5.5zM8 11l4 3 4-3",
	"hegemony": "M12 2.5l2.8 6 6.6.8-4.9 4.5 1.3 6.5L12 17l-5.8 3.3 1.3-6.5L2.6 9.3l6.6-.8z",
	"ascendant": "M12 2l7 10-7 10-7-10zM12 8l3 4-3 4-3-4z",
	"random": "M4 4h16v16H4zM8.5 8.5h.01M15.5 15.5h.01M12 12h.01M15.5 8.5h.01M8.5 15.5h.01",
	"arrow_right": "M5 12h14M13 6l6 6-6 6",
	"arrow_left": "M19 12H5M11 6l-6 6 6 6",
	"lock": "M6 11h12v10H6zM8 11V7a4 4 0 0 1 8 0v4",
	"credits": "M12 3l8 4.5v9L12 21l-8-4.5v-9zM12 8v8M9.5 10h4a1.5 1.5 0 0 1 0 3h-3a1.5 1.5 0 0 0 0 3h4",
	"power": "M13 2L4 14h7l-1 8 9-12h-7z",
	"clock": "M21 12a9 9 0 1 1-18 0a9 9 0 1 1 18 0M12 7v5l3 2",
	"flag": "M5 21V4M5 4h12l-3 4 3 4H5",
	"menu": "M4 7h16M4 12h16M4 17h16",
	"wrench": "M14.7 6.3a4 4 0 0 0 5 5L12 19a2.1 2.1 0 0 1-3-3z",
	"rig": "M9 21l3-17 3 17M10 14h4M4 21h16M12 4h6",
	"radar": "M5 11a8 8 0 0 0 8 8zM9 15l5-5M13 19v3M9 22h8",
	"anchor": "M12 6a2 2 0 1 0 0-4a2 2 0 1 0 0 4M12 6v15M5 13a7 7 0 0 0 14 0M8 10h8",
	"warning": "M12 3l10 18H2zM12 10v5M12 18h.01",
	"tank_small": "M3 6.5h17v3H3zM3 14.5h17v3H3zM4.5 9.5h14v5h-14zM9 9.5l1.5-1h4l1.5 1v5l-1.5 1h-4L9 14.5zM16 12h6",
}

# Faction data: name -> accent, soft tint, ink (text on accent), emblem, blurb
const FACTIONS := {
	"Coalition": {
		"accent": Color("#4DA3FF"), "soft": Color(0.302, 0.639, 1.0, 0.14), "ink": Color("#07111C"),
		"icon": "coalition", "blurb": "Heavy powered battle armour. High tech, built bulkier and cheaper.",
	},
	"Hegemony": {
		"accent": Color("#E8A33D"), "soft": Color(0.91, 0.639, 0.239, 0.14), "ink": Color("#1A1104"),
		"icon": "hegemony", "blurb": "Today's military, patched up and pushed to its limit.",
	},
	"Ascendant": {
		"accent": Color("#5FE0C8"), "soft": Color(0.373, 0.878, 0.784, 0.14), "ink": Color("#04201B"),
		"icon": "ascendant", "blurb": "Lightweight, super-advanced tech born from a crashed ship.",
	},
}

static var _theme: Theme
static var _icon_cache := {}
static var _font_cache := {}
static var _scanline_shader: Shader


## Shared Theme for every Bastion screen (built once).
static func get_ui_theme() -> Theme:
	if _theme == null:
		_theme = _build_theme()
	return _theme


static func faction(name: String) -> Dictionary:
	if FACTIONS.has(name):
		return FACTIONS[name]
	return FACTIONS["Coalition"]


# --- Fonts -------------------------------------------------------------------
# Drop ChakraPetch-Bold.ttf / ChakraPetch-SemiBold.ttf / Inter-Regular.ttf /
# Inter-Medium.ttf into res://ui/bastion/fonts/ and they are picked up automatically.
# Until then a Windows system font is used (Bahnschrift is close to the look).

## Display font (Chakra Petch). weight 600 or 700. spacing = extra px per glyph.
static func display_font(weight: int = 700, spacing: int = 0) -> Font:
	var key := "d%d_%d" % [weight, spacing]
	if _font_cache.has(key):
		return _font_cache[key]
	var file := "res://ui/bastion/fonts/ChakraPetch-Bold.ttf" if weight >= 700 else "res://ui/bastion/fonts/ChakraPetch-SemiBold.ttf"
	var base: Font = _load_font(file, ["Chakra Petch", "Bahnschrift", "Segoe UI", "Arial"], weight)
	var f := FontVariation.new()
	f.base_font = base
	f.spacing_glyph = spacing
	_font_cache[key] = f
	return f


## Body font (Inter). weight 400 or 500.
static func body_font(weight: int = 400, spacing: int = 0) -> Font:
	var key := "b%d_%d" % [weight, spacing]
	if _font_cache.has(key):
		return _font_cache[key]
	var file := "res://ui/bastion/fonts/Inter-Medium.ttf" if weight >= 500 else "res://ui/bastion/fonts/Inter-Regular.ttf"
	var base: Font = _load_font(file, ["Inter", "Segoe UI", "Arial"], weight)
	var f := FontVariation.new()
	f.base_font = base
	f.spacing_glyph = spacing
	_font_cache[key] = f
	return f


static func _load_font(path: String, system_names: Array, weight: int) -> Font:
	if ResourceLoader.exists(path):
		var loaded = load(path)
		if loaded is Font:
			return loaded
	var sf := SystemFont.new()
	sf.font_names = PackedStringArray(system_names)
	sf.font_weight = weight
	sf.antialiasing = TextServer.FONT_ANTIALIASING_GRAY
	return sf


# --- Labels ------------------------------------------------------------------
static func label(text: String, size: int = 15, colour: Color = TEXT, font: Font = null) -> Label:
	var l := Label.new()
	l.text = text
	l.add_theme_font_size_override("font_size", size)
	l.add_theme_color_override("font_color", colour)
	if font != null:
		l.add_theme_font_override("font", font)
	l.mouse_filter = Control.MOUSE_FILTER_IGNORE
	return l


## Uppercase display label (Chakra Petch).
static func title(text: String, size: int, colour: Color = TEXT, spacing: int = 2, weight: int = 700) -> Label:
	var l := label(text, size, colour, display_font(weight, spacing))
	l.uppercase = true
	return l


## Small uppercase tracked caption (Inter), e.g. "CREDITS".
static func caption(text: String, size: int = 12, colour: Color = TEXT_MUTED, spacing: int = 2) -> Label:
	var l := label(text, size, colour, body_font(400, spacing))
	l.uppercase = true
	return l


# --- Icons -------------------------------------------------------------------
## Returns a texture for a 24x24 stroke path (an ICON key or raw path data).
static func icon(path_or_key: String, colour: Color = TEXT, size: int = 24, stroke: float = 2.0, fill_colour: Color = Color(0, 0, 0, 0)) -> Texture2D:
	var d: String = ICON.get(path_or_key, path_or_key)
	var key := "%s|%s|%d|%.2f|%s" % [d, colour.to_html(), size, stroke, fill_colour.to_html()]
	if _icon_cache.has(key):
		return _icon_cache[key]
	var fill := "none"
	var fill_op := 1.0
	if fill_colour.a > 0.0:
		fill = "#" + fill_colour.to_html(false)
		fill_op = fill_colour.a
	var svg := "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"24\" height=\"24\" viewBox=\"0 0 24 24\"><path d=\"%s\" fill=\"%s\" fill-opacity=\"%.3f\" stroke=\"#%s\" stroke-opacity=\"%.3f\" stroke-width=\"%.2f\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/></svg>" % [d, fill, fill_op, colour.to_html(false), colour.a, stroke]
	var img := Image.new()
	var err := img.load_svg_from_string(svg, float(size) / 24.0)
	var tex: Texture2D
	if err == OK:
		tex = ImageTexture.create_from_image(img)
	else:
		push_warning("UIStyle: could not render icon %s" % path_or_key)
		tex = PlaceholderTexture2D.new()
		(tex as PlaceholderTexture2D).size = Vector2(size, size)
	_icon_cache[key] = tex
	return tex


## Renders any SVG string (for one-off emblems).
static func svg_texture(svg: String, scale: float = 1.0) -> Texture2D:
	var img := Image.new()
	if img.load_svg_from_string(svg, scale) != OK:
		return PlaceholderTexture2D.new()
	return ImageTexture.create_from_image(img)


static func icon_rect(path_or_key: String, colour: Color, size: int, stroke: float = 2.0) -> TextureRect:
	var r := TextureRect.new()
	r.texture = icon(path_or_key, colour, size, stroke)
	r.custom_minimum_size = Vector2(size, size)
	r.stretch_mode = TextureRect.STRETCH_KEEP_CENTERED
	r.mouse_filter = Control.MOUSE_FILTER_IGNORE
	return r


# --- Boxes -------------------------------------------------------------------
## Flat box. chamfer > 0 cuts the top-right and bottom-left corners (design clip-path).
static func box(bg: Color, border: Color = Color(0, 0, 0, 0), border_w: int = 0, chamfer: int = 0, pad: int = 0) -> StyleBoxFlat:
	var s := StyleBoxFlat.new()
	s.bg_color = bg
	s.border_color = border
	s.set_border_width_all(border_w)
	s.set_content_margin_all(pad)
	if chamfer > 0:
		s.corner_detail = 1
		s.corner_radius_top_right = chamfer
		s.corner_radius_bottom_left = chamfer
	s.anti_aliasing = chamfer > 0
	return s


static func focus_box() -> StyleBoxFlat:
	var s := StyleBoxFlat.new()
	s.draw_center = false
	s.border_color = Color.WHITE
	s.set_border_width_all(2)
	s.set_expand_margin_all(3)
	return s


static func panel(bg: Color, border: Color = Color(0, 0, 0, 0), border_w: int = 0, pad: int = 0) -> PanelContainer:
	var p := PanelContainer.new()
	p.add_theme_stylebox_override("panel", box(bg, border, border_w, 0, pad))
	return p


## Applies normal/hover/pressed/focus styles to a button. hover = lighter (design's brightness filter).
static func style_button(b: BaseButton, bg: Color, border: Color = LINE_3, border_w: int = 1, chamfer: int = 0, text_colour: Color = TEXT) -> void:
	var normal := box(bg, border, border_w, chamfer)
	var hover := box(_brighten(bg), _brighten(border), border_w, chamfer)
	var pressed := box(bg.darkened(0.08), border, border_w, chamfer)
	b.add_theme_stylebox_override("normal", normal)
	b.add_theme_stylebox_override("hover", hover)
	b.add_theme_stylebox_override("pressed", pressed)
	b.add_theme_stylebox_override("hover_pressed", hover)
	b.add_theme_stylebox_override("disabled", normal)
	b.add_theme_stylebox_override("focus", focus_box())
	for c in ["font_color", "font_hover_color", "font_pressed_color", "font_focus_color", "font_hover_pressed_color"]:
		b.add_theme_color_override(c, text_colour)
	for c in ["icon_normal_color", "icon_hover_color", "icon_pressed_color", "icon_focus_color", "icon_hover_pressed_color"]:
		b.add_theme_color_override(c, Color.WHITE)


static func _brighten(c: Color) -> Color:
	if c.a == 0.0:
		return Color(1, 1, 1, 0.07)
	return Color(minf(c.r * 1.25 + 0.02, 1.0), minf(c.g * 1.25 + 0.02, 1.0), minf(c.b * 1.25 + 0.02, 1.0), c.a)


## Makes every child of a Control ignore the mouse, so the parent button gets clicks.
static func passthrough(node: Node) -> void:
	for child in node.get_children():
		if child is Control:
			(child as Control).mouse_filter = Control.MOUSE_FILTER_IGNORE
		passthrough(child)


# --- Overlays ----------------------------------------------------------------
## Gradient overlay. stops = [[offset, Color], ...]. vertical = top-to-bottom.
static func gradient_rect(stops: Array, vertical: bool = false) -> TextureRect:
	var g := Gradient.new()
	var offsets := PackedFloat32Array()
	var colours := PackedColorArray()
	for s in stops:
		offsets.append(float(s[0]))
		colours.append(s[1])
	g.offsets = offsets
	g.colors = colours
	var gt := GradientTexture2D.new()
	gt.gradient = g
	gt.width = 256
	gt.height = 256
	gt.fill_from = Vector2(0, 0)
	gt.fill_to = Vector2(0, 1) if vertical else Vector2(1, 0)
	var r := TextureRect.new()
	r.texture = gt
	r.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	r.stretch_mode = TextureRect.STRETCH_SCALE
	r.mouse_filter = Control.MOUSE_FILTER_IGNORE
	return r


## CRT-style horizontal scanlines (1px dark line every `period` px).
static func scanlines(alpha: float = 0.14, period: float = 4.0) -> ColorRect:
	if _scanline_shader == null:
		_scanline_shader = Shader.new()
		_scanline_shader.code = """
shader_type canvas_item;
uniform float alpha = 0.14;
uniform float period = 4.0;
void fragment() {
	float y = mod(FRAGCOORD.y, period);
	COLOR = vec4(0.0, 0.0, 0.0, y < 1.0 ? alpha : 0.0);
}
"""
	var mat := ShaderMaterial.new()
	mat.shader = _scanline_shader
	mat.set_shader_parameter("alpha", alpha)
	mat.set_shader_parameter("period", period)
	var r := ColorRect.new()
	r.material = mat
	r.mouse_filter = Control.MOUSE_FILTER_IGNORE
	return r


## Loops a node's alpha like the design's CSS pulse.
static func pulse(node: CanvasItem, period: float = 1.8) -> void:
	var t := node.create_tween().set_loops()
	t.tween_property(node, "modulate:a", 0.3, period * 0.5).set_trans(Tween.TRANS_SINE)
	t.tween_property(node, "modulate:a", 1.0, period * 0.5).set_trans(Tween.TRANS_SINE)


static func full_rect(c: Control) -> Control:
	c.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	return c


## Places a control at a fixed position/size inside its parent (top-left anchored).
static func place(c: Control, pos: Vector2, size: Vector2 = Vector2.ZERO) -> Control:
	c.position = pos
	if size != Vector2.ZERO:
		c.size = size
		c.custom_minimum_size = size
	return c


## Loads an image from ui/bastion/art/, or returns null if it isn't there yet
## (the art is stored via Git LFS and may be missing on a fresh checkout).
static func art(file: String) -> Texture2D:
	var path := "res://ui/bastion/art/" + file
	if ResourceLoader.exists(path):
		return load(path) as Texture2D
	push_warning("Bastion UI: missing art %s" % path)
	return null


## The design is laid out at 1920x1080. Scale the window's canvas to that size so the
## screens keep their proportions on 1440p, 4K and ultrawide monitors (wider screens
## get extra room at the sides instead of stretched rows). Set per window rather than
## in project.godot, so the live C# HUD is unaffected.
const DESIGN_SIZE := Vector2i(1920, 1080)

static func apply_design_scale(node: Node) -> void:
	var w := node.get_window()
	w.content_scale_size = DESIGN_SIZE
	w.content_scale_mode = Window.CONTENT_SCALE_MODE_CANVAS_ITEMS
	w.content_scale_aspect = Window.CONTENT_SCALE_ASPECT_EXPAND


static func goto(from: Node, scene_path: String) -> void:
	from.get_tree().change_scene_to_file(scene_path)


# --- Theme -------------------------------------------------------------------
static func _build_theme() -> Theme:
	var t := Theme.new()
	t.default_font = body_font(400)
	t.default_font_size = 15
	t.set_color("font_color", "Label", TEXT)

	var btn_n := box(PANEL, LINE_4, 1, 0, 0)
	btn_n.content_margin_left = 16
	btn_n.content_margin_right = 16
	var btn_h := btn_n.duplicate() as StyleBoxFlat
	btn_h.bg_color = _brighten(PANEL)
	btn_h.border_color = _brighten(LINE_4)
	var btn_p := btn_n.duplicate() as StyleBoxFlat
	btn_p.bg_color = SEL_BG
	for type in ["Button", "OptionButton", "MenuButton"]:
		t.set_stylebox("normal", type, btn_n)
		t.set_stylebox("hover", type, btn_h)
		t.set_stylebox("pressed", type, btn_p)
		t.set_stylebox("hover_pressed", type, btn_h)
		t.set_stylebox("disabled", type, btn_n)
		t.set_stylebox("focus", type, focus_box())
		t.set_font("font", type, body_font(500))
		t.set_font_size("font_size", type, 15)
		for c in ["font_color", "font_hover_color", "font_pressed_color", "font_focus_color", "font_hover_pressed_color"]:
			t.set_color(c, type, TEXT)
		t.set_color("font_disabled_color", type, TEXT_MUTED)

	# Dropdowns are darker than buttons in the design.
	var sel_n := box(PANEL_DARK, LINE_4, 1, 0, 0)
	sel_n.content_margin_left = 12
	sel_n.content_margin_right = 12
	var sel_h := sel_n.duplicate() as StyleBoxFlat
	sel_h.bg_color = Color("#121820")
	t.set_stylebox("normal", "OptionButton", sel_n)
	t.set_stylebox("hover", "OptionButton", sel_h)
	t.set_stylebox("pressed", "OptionButton", sel_h)
	t.set_stylebox("hover_pressed", "OptionButton", sel_h)
	t.set_icon("arrow", "OptionButton", icon("M6 9l6 6 6-6", TEXT_3, 16, 2.0))

	var pop := box(PANEL_DARK, LINE_4, 1, 0, 4)
	t.set_stylebox("panel", "PopupMenu", pop)
	t.set_stylebox("hover", "PopupMenu", box(SEL_BG, Color(0, 0, 0, 0), 0, 0, 0))
	t.set_color("font_color", "PopupMenu", TEXT)
	t.set_color("font_hover_color", "PopupMenu", Color.WHITE)
	t.set_font("font", "PopupMenu", body_font(400))
	t.set_font_size("font_size", "PopupMenu", 15)
	t.set_constant("v_separation", "PopupMenu", 10)

	t.set_stylebox("panel", "TooltipPanel", box(PANEL_DEEP, LINE_3, 1, 0, 8))
	t.set_color("font_color", "TooltipLabel", TEXT)
	t.set_font_size("font_size", "TooltipLabel", 13)
	return t
