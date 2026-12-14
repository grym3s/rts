extends RefCounted
## Match settings chosen on the Skirmish screen (static state; preload this script).
## Game code reads this when a match starts.

static var player_name := "Commander"
static var map_name := "Tri-Point"

## One entry per slot: {who, faction, team, colour_index}
## who: "You", "Open", "Closed", "AI · Easy", "AI · Normal", "AI · Hard"
## faction: "Coalition", "Hegemony", "Ascendant" or "Random"
## team: 0 = none, 1..3
static var players: Array = [
	{"who": "You", "faction": "Coalition", "team": 0, "colour_index": 0},
	{"who": "AI · Hard", "faction": "Hegemony", "team": 0, "colour_index": 1},
	{"who": "AI · Normal", "faction": "Ascendant", "team": 0, "colour_index": 2},
]

static var starting_credits := "Standard"  # Low / Standard / High
static var game_speed := "Normal"  # Slow / Normal / Fast
static var rules := {
	"bridges": true,  # destructible bridges and causeways
	"rig": true,  # contested central oil rig
	"naval": true,
	"superweapons": false,
}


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
			return 5000
		"High":
			return 20000
	return 10000


## Resolves any "Random" factions once, right before the match loads.
static func lock_in() -> void:
	for p in players:
		p["faction"] = resolve_faction(p["faction"])
