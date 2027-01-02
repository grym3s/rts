extends CanvasLayer
## Pause menu and result screen over a running match, in the Bastion style.
## Shows state and reports clicks; BastionHud.cs decides what they do.

const UIStyle := preload("res://ui/bastion/ui_style.gd")

signal resumed
signal restart_pressed
signal leave_pressed
signal quit_pressed

var _pause: Control
var _result: Control
var _result_title: Label
var _result_text: Label


func _ready() -> void:
	layer = 20
	process_mode = Node.PROCESS_MODE_ALWAYS
	_pause = _screen()
	var col := _box(_pause)
	col.add_child(UIStyle.title("Paused", 40, UIStyle.TEXT, 4))
	_button(col, "Resume", resumed)
	_button(col, "Restart match", restart_pressed)
	_button(col, "Leave match", leave_pressed)

	_result = _screen()
	col = _box(_result)
	_result_title = UIStyle.title("", 60, UIStyle.TEXT, 6)
	_result_title.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	col.add_child(_result_title)
	_result_text = UIStyle.label("", 17, UIStyle.TEXT_2)
	_result_text.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	col.add_child(_result_text)
	_button(col, "Play again", restart_pressed)
	_button(col, "Main menu", leave_pressed)
	_button(col, "Quit", quit_pressed)


func show_pause(on: bool) -> void:
	_pause.visible = on


func show_result(title: String, text: String, colour: Color) -> void:
	_result_title.text = title
	_result_title.add_theme_color_override("font_color", colour)
	_result_text.text = text
	_result.visible = true


func _screen() -> Control:
	var s := Control.new()
	s.theme = UIStyle.get_ui_theme()
	s.visible = false
	add_child(UIStyle.full_rect(s))
	var dim := ColorRect.new()
	dim.color = Color(0.016, 0.027, 0.039, 0.7)
	s.add_child(UIStyle.full_rect(dim))
	return s


func _box(screen: Control) -> VBoxContainer:
	var box := PanelContainer.new()
	box.add_theme_stylebox_override("panel", UIStyle.box(Color("#0E1318"), UIStyle.LINE_3, 1, 0, 32))
	box.set_anchors_and_offsets_preset(Control.PRESET_CENTER)
	box.grow_horizontal = Control.GROW_DIRECTION_BOTH
	box.grow_vertical = Control.GROW_DIRECTION_BOTH
	screen.add_child(box)
	var col := VBoxContainer.new()
	col.custom_minimum_size = Vector2(400, 0)
	col.add_theme_constant_override("separation", 12)
	box.add_child(col)
	return col


func _button(col: VBoxContainer, text: String, sig: Signal) -> void:
	var b := Button.new()
	b.text = text
	b.custom_minimum_size = Vector2(0, 52)
	b.pressed.connect(func(): sig.emit())
	col.add_child(b)


func _unhandled_input(event: InputEvent) -> void:
	if _pause.visible and event.is_action_pressed("ui_cancel"):
		resumed.emit()
		get_viewport().set_input_as_handled()
