extends RefCounted
## Match settings chosen on the Skirmish screen (static state; preload this script).
## Game code reads this when a match starts.

static var player_name := "Commander"
static var map_id := "tri-point-archipelago"
static var map_name := "Tri-Point Archipelago"

const MAPS := [
	{
		"id": "tri-point-archipelago",
		"name": "Tri-Point Archipelago",
		"subtitle": "Large · 3 players · Combined arms & naval",
		"art": "tripoint_archipelago_map.png",
		"tooltip": "Tri-Point Archipelago: three spacious volcanic islands and three seam islands joined by straight tactical bridges around a central oil-rig atoll",
		"rig": Vector2(363, 304),
		"starts": [Vector2(630, 475), Vector2(130, 475), Vector2(381, 93)],
		"pins": [
			[Vector2(152, 290), "radar", "Seam radar, west island"],
			[Vector2(608, 290), "radar", "Seam radar, east island"],
			[Vector2(380, 509), "radar", "Seam radar, south island"],
			[Vector2(503, 66), "anchor", "North harbour cove"],
			[Vector2(181, 545), "anchor", "South-west harbour cove"],
			[Vector2(579, 545), "anchor", "South-east harbour cove"],
		],
	},
	{
		"id": "tri-point-skirmish",
		"name": "Tri-Point (Classic)",
		"subtitle": "Large · 3 players · Naval",
		"art": "tripoint_map.jpg",
		"tooltip": "Tri-Point (Classic): three islands with harbours, joined by causeways through three small seam islands, around a central lagoon with an oil rig",
		"rig": Vector2(363, 321),
		"starts": [Vector2(578, 441), Vector2(182, 441), Vector2(380, 135)],
		"pins": [
			[Vector2(282, 288), "radar", "Seam radar, north-west"],
			[Vector2(478, 288), "radar", "Seam radar, north-east"],
			[Vector2(380, 458), "radar", "Seam radar, south"],
			[Vector2(380, 40), "anchor", "North harbour"],
			[Vector2(92, 520), "anchor", "South-west harbour"],
			[Vector2(680, 530), "anchor", "South-east harbour"],
		],
	},
]


static func current_map() -> Dictionary:
	for m in MAPS:
		if m["id"] == map_id:
			return m
	return MAPS[0]


static func cycle_map() -> Dictionary:
	var idx := 0
	for i in MAPS.size():
		if MAPS[i]["id"] == map_id:
			idx = (i + 1) % MAPS.size()
			break
	var chosen: Dictionary = MAPS[idx]
	map_id = chosen["id"]
	map_name = chosen["name"]
	return chosen

## One entry per slot: {who, faction, team, colour_index}
## who: "You", "Open", "Closed", "AI · Easy", "AI · Normal", "AI · Hard"
## faction: "Coalition", "Hegemony", "Ascendant" or "Random"
## team: 0 = none, 1..3
static var players: Array = [
	{"who": "You", "faction": "Coalition", "team": 0, "colour_index": 0},
	{"who": "AI · Normal", "faction": "Hegemony", "team": 0, "colour_index": 1},
	{"who": "AI · Normal", "faction": "Ascendant", "team": 0, "colour_index": 2},
]

static var starting_credits := "Standard"  # Low / Standard / High
static var game_speed := "Normal"  # Slow / Normal / Fast
static var rules := {
	"bridges": true,  # destructible bridges and causeways
	"rig": true,  # contested central oil rig
	"naval": true,
	"superweapons": true,
}

## Rules the game can switch so far. The others are always on.
const LIVE_RULES := ["rig"]

## True once Deploy was pressed: the match (Main.cs, MatchSetup.cs) then uses these settings.
static var ready := false


## Faction the local player is using, with "Random" resolved.
static func local_faction() -> String:
	for p in players:
		if p["who"] == "You":
			return resolve_faction(p["faction"])
	return "Coalition"


static func resolve_faction(f: String) -> String:
	if f == "Random":
		var all := ["Coalition", "Hegemony", "Ascendant"]
		return all[randi() % all.size()]
	return f


static func starting_credit_amount() -> int:
	match starting_credits:
		"Low":
			return 2500
		"High":
			return 10000
	return 5000 # what the balance was tested with


static func is_playing(p: Dictionary) -> bool:
	return p["who"] != "Open" and p["who"] != "Closed"


## Resolves any "Random" factions once, right before the match loads. The game has one side per
## faction, so a random slot draws from the factions nobody else plays.
static func lock_in() -> void:
	var left := ["Coalition", "Hegemony", "Ascendant"]
	for p in players:
		if is_playing(p):
			left.erase(p["faction"])
	left.shuffle()
	for p in players:
		if is_playing(p) and p["faction"] == "Random":
			p["faction"] = left.pop_back()
	ready = true


## Gives slot i a faction. A slot that already has it takes over slot i's old one.
static func choose_faction(i: int, faction: String) -> void:
	var old: String = players[i]["faction"]
	if faction != "Random":
		for k in players.size():
			if k != i and players[k]["faction"] == faction:
				players[k]["faction"] = old
	players[i]["faction"] = faction


## Makes loaded settings playable: one side per faction, and only what the game supports.
static func sanitize() -> void:
	var seen := []
	for p in players:
		if String(p["who"]).begins_with("AI"):
			p["who"] = "AI · Normal"
		p["team"] = 0
		if p["faction"] != "Random" and seen.has(p["faction"]):
			p["faction"] = "Random"
		seen.append(p["faction"])
	for id in rules:
		if not LIVE_RULES.has(id):
			rules[id] = true
	var m := current_map()
	map_id = m["id"]
	map_name = m["name"]
