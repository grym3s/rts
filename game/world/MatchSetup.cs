using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

namespace Rts.Game.World;

/// <summary>What the player picked on the skirmish screen (ui/bastion/match_config.gd), read once when a
/// match starts, and turned into scenario data. Sides are the sim's faction numbers.</summary>
public sealed record MatchSetup(int Player, IReadOnlyList<(int Faction, int Seat)> Sides, int StartingCredits, double Speed, bool OilRig, string MapId = ScenarioLoader.DefaultScenarioId)
{
    private static readonly string[] FactionNames = { "Coalition", "Hegemony", "Ascendant" };

    /// <summary>Tri-Point's start positions in the order the skirmish screen numbers them (south-east, south-west,
    /// north), as the scenario lists the units standing there.</summary>
    private static readonly int[] SeatToScenarioUnit = { 1, 0, 2 };

    /// <summary>Null until the player pressed Deploy. `anyway` takes the screen's defaults (the smoke test).</summary>
    public static MatchSetup? FromMenu(bool anyway = false)
    {
        var config = GD.Load<GDScript>("res://ui/bastion/match_config.gd");
        if (anyway) config.Call("lock_in");
        if (!config.Get("ready").AsBool()) return null;
        var player = -1;
        var sides = new List<(int, int)>();
        var slots = config.Get("players").AsGodotArray();
        for (var seat = 0; seat < slots.Count; seat++)
        {
            var slot = slots[seat].AsGodotDictionary();
            if (!config.Call("is_playing", slot).AsBool()) continue;
            var faction = Array.IndexOf(FactionNames, slot["faction"].AsString());
            sides.Add((faction, seat));
            if (slot["who"].AsString() == "You") player = faction;
        }
        var mapId = anyway ? ScenarioLoader.DefaultScenarioId : config.Get("map_id").AsString();
        if (string.IsNullOrWhiteSpace(mapId)) mapId = ScenarioLoader.DefaultScenarioId;
        return new MatchSetup(player, sides, config.Call("starting_credit_amount").AsInt32(),
            config.Get("game_speed").AsString() switch { "Slow" => 0.75, "Fast" => 1.5, _ => 1.0 },
            config.Get("rules").AsGodotDictionary()["rig"].AsBool(), mapId);
    }

    /// <summary>The scenario with these sides on their seats, this much money, and the rig or not.</summary>
    public ScenarioLoader.LoadedScenario ApplyTo(ScenarioLoader.LoadedScenario loaded)
    {
        var root = JsonNode.Parse(loaded.Scenario.GetRawText())!.AsObject();
        var units = root["units"]!.AsArray().Select(u => u!.DeepClone()).ToArray(); // one base vehicle per faction, in faction order
        root["units"] = new JsonArray(Sides.Select(s => (JsonNode)new JsonObject
        {
            ["unit"] = units[s.Faction]["unit"]!.DeepClone(),
            ["at"] = units[SeatToScenarioUnit[s.Seat]]["at"]!.DeepClone(),
        }).ToArray());
        root["startingCredits"] = StartingCredits;
        if (!OilRig)
            root["structures"] = new JsonArray(root["structures"]!.AsArray()
                .Where(s => (string?)s!["building"] != "neutral-oil-derrick").Select(s => s!.DeepClone()).ToArray());
        return loaded with { Scenario = JsonDocument.Parse(root.ToJsonString()).RootElement.Clone() };
    }
}
