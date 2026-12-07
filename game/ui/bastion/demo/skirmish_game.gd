extends Control
## Stand-in match scene. There's no game world yet, so this shows a terrain
## image under the HUD and fakes an economy + build queue to exercise the HUD.
## Replace the DEMO parts with real systems as they land; keep the HUD wiring.

const UIStyle := preload("res://ui/bastion/ui_style.gd")
const MatchConfig := preload("res://ui/bastion/match_config.gd")

const MAIN_MENU_SCENE := "res://ui/bastion/main_menu/main_menu.tscn"
const HUD_SCENE := preload("res://ui/bastion/hud/hud.tscn")
var WORLD_PLACEHOLDER: Texture2D = UIStyle.art("hud_world_placeholder.jpg")

# DEMO values only, so the queue moves. Real costs/times belong in unit data.
const DEMO_COST := 1000
const DEMO_BUILD_SECONDS := 6.0

var hud
var credits := 0
var power_used := 340
var power_cap := 400
var clock := 0.0
var _speed := 1.0
var _queues := {}  # tab id -> Array of item names in order
var _item_tab := {}  # item name -> tab id
var _progress := {}  # tab id -> seconds into the front item
var _pause: Control
var _resume_button: Button


func _ready() -> void:
	UIStyle.apply_design_scale(self)
	var world := TextureRect.new()
	world.texture = WORLD_PLACEHOLDER
	world.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	world.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_COVERED
	world.mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(UIStyle.full_rect(world))

	hud = HUD_SCENE.instantiate()
	add_child(hud)
	for t in hud.BUILD_TABS:
		_queues[t[0]] = []
		_progress[t[0]] = 0.0
		for it in t[2]:
			_item_tab[it[0]] = t[0]

	match MatchConfig.game_speed:
		"Slow":
			_speed = 0.75
		"Fast":
			_speed = 1.5
	credits = MatchConfig.starting_credit_amount()
	hud.set_credits(credits)
	hud.set_power(power_used, power_cap)

	hud.build_requested.connect(_on_build_requested)
	hud.build_cancelled.connect(_on_build_cancelled)
	hud.menu_pressed.connect(_toggle_pause)
	hud.objectives_pressed.connect(func(): hud.add_event("Objectives: destroy both enemy Command Centres", "info"))
	hud.command_selected.connect(func(c: String): print("Command: ", c))
	hud.control_group_selected.connect(func(g: int): print("Control group: ", g))
	hud.minimap_clicked.connect(_on_minimap_clicked)
	hud.repair_pressed.connect(func(): hud.add_event("Repair mode (not wired yet)", "info"))
	hud.sell_pressed.connect(func(): hud.add_event("Sell mode (not wired yet)", "info"))
	hud.power_toggle_pressed.connect(func(): hud.add_event("Power toggle (not wired yet)", "info"))

	# DEMO state matching the design mock-up.
	for g in [[1, 6], [2, 12], [3, 4], [4, 2]]:
		hud.set_control_group(g[0], g[1])
	hud.set_active_control_group(1)
	hud.set_selection({
		"name": "Main Battle Tank",
		"kind": "Vehicle",
		"icon": "tank_small",
		"healths": [100, 92, 85, 74, 64, 38],
		"stats": {"Armour": "Heavy", "Damage": "Armour-piercing", "Strong vs": "Vehicles", "Weak vs": "Rocket infantry, air"},
		"rank": 2,
	})
	hud.set_minimap({
		"own_base": Vector2(268.0 / 352.0, 204.0 / 274.0),
		"enemy_bases": [Vector2(176.0 / 352.0, 62.0 / 274.0), Vector2(84.0 / 352.0, 204.0 / 274.0)],
		"own_units": [Vector2(232.0 / 352.0, 208.0 / 274.0), Vector2(238.0 / 352.0, 213.0 / 274.0), Vector2(228.0 / 352.0, 214.0 / 274.0), Vector2(242.0 / 352.0, 206.0 / 274.0)],
		"enemy_units": [Vector2(196.0 / 352.0, 212.0 / 274.0), Vector2(186.0 / 352.0, 213.0 / 274.0), Vector2(150.0 / 352.0, 154.0 / 274.0)],
		"ping": Vector2(176.0 / 352.0, 157.0 / 274.0),
		"camera": Rect2(188.0 / 352.0, 188.0 / 274.0, 74.0 / 352.0, 42.0 / 274.0),
	})
	hud.add_event("War Factory rally point set", "info")
	hud.add_event("Enemy armour on the western causeway", "danger")
	hud.add_event("Engineer captured the Seam radar", "good")
	hud.set_alert("Centre oil rig contested")
	_build_pause_menu()


func _process(delta: float) -> void:
	if get_tree().paused:
		return
	var dt := delta * _speed
	clock += dt
	hud.set_clock(clock)
	for tab in _queues.keys():
		var q: Array = _queues[tab]
		if q.is_empty():
			continue
		var item: String = q[0]
		_progress[tab] += dt
		var p: float = _progress[tab] / DEMO_BUILD_SECONDS
		if p >= 1.0:
			q.pop_front()
			_progress[tab] = 0.0
			hud.set_build_progress(item, 0.0)
			hud.set_queue_count(item, q.count(item))
			hud.add_event("%s ready" % item, "good")
			if not q.is_empty():
				hud.set_build_progress(q[0], 0.0)
		else:
			hud.set_build_progress(item, p)


func _on_build_requested(item: String) -> void:
	if credits < DEMO_COST:
		hud.add_event("Insufficient credits", "danger")
		return
	var tab: String = _item_tab.get(item, "structures")
	var q: Array = _queues[tab]
	credits -= DEMO_COST
	hud.set_credits(credits)
	q.append(item)
	hud.set_queue_count(item, q.count(item))
	if q.size() == 1:
		hud.set_build_progress(item, 0.0)


func _on_build_cancelled(item: String) -> void:
	var tab: String = _item_tab.get(item, "structures")
	var q: Array = _queues[tab]
	var idx := q.rfind(item)
	if idx < 0:
		return
	q.remove_at(idx)
	if idx == 0:
		_progress[tab] = 0.0
		if not q.is_empty():
			hud.set_build_progress(q[0], 0.0)
	credits += DEMO_COST
	hud.set_credits(credits)
	hud.set_queue_count(item, q.count(item))


func _on_minimap_clicked(pos: Vector2) -> void:
	var cam_size := Vector2(74.0 / 352.0, 42.0 / 274.0)
	var cam := Rect2(pos - cam_size * 0.5, cam_size)
	var data: Dictionary = hud._minimap.data
	data["camera"] = cam
	hud.set_minimap(data)


# --- Pause menu ------------------------------------------------------------------
func _build_pause_menu() -> void:
	process_mode = Node.PROCESS_MODE_ALWAYS
	_pause = Control.new()
	_pause.theme = UIStyle.get_ui_theme()
	_pause.visible = false
	var layer := CanvasLayer.new()
	layer.layer = 20
	add_child(layer)
	layer.add_child(UIStyle.full_rect(_pause))
	var dim := ColorRect.new()
	dim.color = Color(0.016, 0.027, 0.039, 0.7)
	_pause.add_child(UIStyle.full_rect(dim))

	var box := PanelContainer.new()
	box.add_theme_stylebox_override("panel", UIStyle.box(Color("#0E1318"), UIStyle.LINE_3, 1, 0, 32))
	box.set_anchors_and_offsets_preset(Control.PRESET_CENTER)
	box.grow_horizontal = Control.GROW_DIRECTION_BOTH
	box.grow_vertical = Control.GROW_DIRECTION_BOTH
	_pause.add_child(box)
	var col := VBoxContainer.new()
	col.custom_minimum_size = Vector2(360, 0)
	col.add_theme_constant_override("separation", 12)
	box.add_child(col)
	col.add_child(UIStyle.title("Paused", 40, UIStyle.TEXT, 4))
	var gap := Control.new()
	gap.custom_minimum_size = Vector2(0, 8)
	col.add_child(gap)
	var resume := Button.new()
	resume.text = "Resume"
	resume.custom_minimum_size = Vector2(0, 52)
	resume.pressed.connect(_toggle_pause)
	_resume_button = resume
	col.add_child(resume)
	var quit := Button.new()
	quit.text = "Leave match"
	quit.custom_minimum_size = Vector2(0, 52)
	quit.pressed.connect(func():
		get_tree().paused = false
		UIStyle.goto(self, MAIN_MENU_SCENE)
	)
	col.add_child(quit)
	hud.process_mode = Node.PROCESS_MODE_PAUSABLE


func _toggle_pause() -> void:
	var p := not get_tree().paused
	get_tree().paused = p
	_pause.visible = p
	if p:
		_resume_button.grab_focus()


func _unhandled_input(event: InputEvent) -> void:
	if get_tree().paused and event.is_action_pressed("ui_cancel"):
		_toggle_pause()
		get_viewport().set_input_as_handled()
