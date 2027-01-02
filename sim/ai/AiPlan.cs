using Rts.Sim.Core;
using Rts.Sim.Units;

namespace Rts.Sim.Ai;

/// <summary>How a computer player plays its side: what it builds in which order, how many units
/// it gathers before the first attack, and where its money goes first. Each side draws one of its
/// plans per match from the world's seeded Rng (so a replay draws the same one). All numbers are tuning.</summary>
public sealed record AiPlan(string Name, string[] BuildOrder)
{
    /// <summary>Units gathered before the first attack; each later wave asks for 3 more, up to 24.</summary>
    public int FirstWave { get; init; } = 6;
    /// <summary>The factory that gets first call on the credits (null = none).</summary>
    public string? Favoured { get; init; }
    /// <summary>Once the favoured factory stands, infantry is trained only with this much to spare,
    /// so cheap bodies don't eat the price of a tank. Keep it small: at 1000 the side starves.</summary>
    public int InfantryReserve { get; init; }
    /// <summary>How many Heavy-armour units it wants for each unit of any other type.</summary>
    public int HeavyShare { get; init; } = 1;
    /// <summary>At most one unarmed Marking unit per this many army units (0 = no limit).</summary>
    public int ArmyPerMarker { get; init; }
    /// <summary>Plays behind its walls: crews its bunkers, meets attackers on its own line, sends cheap
    /// infantry out at guns that outrange the turrets, and puts a turret beside each outpost.</summary>
    public bool Fortress { get; init; }
    /// <summary>Minute at which a fortress leaves its walls and fights like any other plan (`Marching`; 0 = never).
    /// Waiting longer, or for a stronger army than the enemy's, only let its income run out first.</summary>
    public int MarchAt { get; init; }
    /// <summary>The same plan once it marches: the army guards the newest outpost and goes out in waves from 12 up.
    /// No Micro: pulling hurt tanks back home only breaks up the attack.</summary>
    public AiPlan Marching() => this with { Fortress = false, FirstWave = 12, Micro = false, SellsWalls = true };
    /// <summary>Marching, and its enemies drained of money and army, it sells turrets to pay for tanks (AiSell).</summary>
    public bool SellsWalls { get; init; }
    /// <summary>Ore near its yards under which it founds an outpost.</summary>
    public int ExpandAt { get; init; } = AiBrain.LowOre;
    /// <summary>Sends anti-air along with its siege units, one per armed enemy aircraft. Coalition only: when
    /// Ascendant did it too it beat Hegemony 48-7.</summary>
    public bool Escort { get; init; }
    /// <summary>While an enemy carrier is out: trains flak that hits only aircraft (one per two raiders)
    /// and puts more flak turrets up, by the power plants too.</summary>
    public bool Flak { get; init; }
    /// <summary>Looks after its tanks at home: hurt ones pull back to a repairer, the line doesn't chase
    /// past its cover, and its guns pick one target at a time. The finishing push ignores all that.</summary>
    public bool Micro { get; init; }
    /// <summary>Strike aircraft gathered before they raid on their own (0 = they go with the army).</summary>
    public int AirWave { get; init; }
    /// <summary>Harvesters it runs even with a single refinery (every side runs two per refinery). The rush pays
    /// for its early attacks with a late second refinery; without this third harvester it starves.</summary>
    public int Harvesters { get; init; }
    /// <summary>Ships gathered before the fleet sails (0 = not a naval plan; any ships guard the coast).</summary>
    public int FleetWave { get; init; }

    public static readonly AiPlan Coalition = new("balanced", new[]
        {
            "coalition-reactor", "coalition-refinery", "coalition-barracks", "coalition-reactor", "coalition-vehicle-bay", "coalition-refinery",
            "coalition-guard-turret", "coalition-reactor", "coalition-sensor-command", "coalition-guard-turret", "coalition-reactor",
            "coalition-airbase", "coalition-reactor", "coalition-aerospace-command", "coalition-reactor", "coalition-reactor",
            "coalition-orbital-lance", "coalition-precision-turret", "coalition-sam-site", "coalition-reactor", "coalition-vehicle-bay",
            "coalition-barracks",
        })
    { FirstWave = 12, ArmyPerMarker = 8, Escort = true };

    public static readonly AiPlan Hegemony = new("tanks", new[]
        {
            "hegemony-furnace", "hegemony-refinery", "hegemony-conscription-hall", "hegemony-furnace", "hegemony-war-factory", "hegemony-refinery",
            "hegemony-bunker", "hegemony-furnace", "hegemony-industrial-works", "hegemony-cannon-tower", "hegemony-furnace", "hegemony-helipad",
            "hegemony-furnace", "hegemony-war-academy", "hegemony-furnace", "hegemony-furnace", "hegemony-siege-cannon", "hegemony-flak-cannon",
            "hegemony-repair-tower", "hegemony-spotlight-bunker", "hegemony-artillery-tower", "hegemony-furnace", "hegemony-war-factory", "hegemony-conscription-hall",
        })
    { Favoured = "hegemony-war-factory", InfantryReserve = 300, HeavyShare = 3, Flak = true };

    /// <summary>Walls first, a second income early, then wave after wave of tanks. Loses to artillery with a spotter and to massed aircraft.</summary>
    public static readonly AiPlan HegemonyTurtle = new("turtle", new[]
        {
            "hegemony-furnace", "hegemony-refinery", "hegemony-conscription-hall", "hegemony-furnace", "hegemony-war-factory", "hegemony-refinery",
            "hegemony-bunker", "hegemony-furnace", "hegemony-industrial-works", "hegemony-artillery-tower", "hegemony-furnace", "hegemony-cannon-tower", "hegemony-repair-tower",
            "hegemony-flak-cannon", "hegemony-furnace", "hegemony-helipad", "hegemony-bunker", "hegemony-furnace", "hegemony-artillery-tower", "hegemony-war-academy",
            "hegemony-furnace", "hegemony-flak-cannon", "hegemony-furnace", "hegemony-siege-cannon", "hegemony-cannon-tower", "hegemony-furnace", "hegemony-artillery-tower",
            "hegemony-spotlight-bunker", "hegemony-furnace", "hegemony-war-factory", "hegemony-conscription-hall",
        })
    { Favoured = "hegemony-war-factory", InfantryReserve = 300, HeavyShare = 3, Flak = true, Micro = true, Fortress = true, MarchAt = 9, ExpandAt = 70_000, FirstWave = 24 };

    public static readonly AiPlan CoalitionAir = new("airforce", new[]
        {
            "coalition-reactor", "coalition-refinery", "coalition-barracks", "coalition-vehicle-bay", "coalition-reactor", "coalition-refinery",
            "coalition-guard-turret", "coalition-reactor", "coalition-sensor-command", "coalition-reactor", "coalition-airbase", "coalition-airbase",
            "coalition-sam-site", "coalition-reactor", "coalition-guard-turret", "coalition-aerospace-command", "coalition-reactor", "coalition-airbase",
            "coalition-reactor", "coalition-reactor", "coalition-orbital-lance", "coalition-precision-turret", "coalition-reactor", "coalition-airbase",
        })
    { FirstWave = 12, ArmyPerMarker = 8, Escort = true, Favoured = "coalition-airbase", InfantryReserve = 600, AirWave = 8 };

    public static readonly AiPlan CoalitionNavy = new("navy", new[]
        {
            "coalition-reactor", "coalition-refinery", "coalition-barracks", "coalition-reactor", "coalition-vehicle-bay", "coalition-refinery",
            "coalition-shipyard", "coalition-guard-turret", "coalition-reactor", "coalition-sensor-command", "coalition-reactor", "coalition-guard-turret",
            "coalition-aerospace-command", "coalition-shipyard", "coalition-reactor", "coalition-sam-site", "coalition-precision-turret", "coalition-reactor", "coalition-reactor",
            "coalition-orbital-lance", "coalition-airbase", "coalition-reactor", "coalition-barracks",
        })
    { FirstWave = 12, ArmyPerMarker = 8, Escort = true, Favoured = "coalition-shipyard", InfantryReserve = 600, FleetWave = 4 };

    /// <summary>Ascendant's plans.</summary>
    public static readonly AiPlan[] Ascendant =
    {
        new("armour", new[]
        {
            "ascendant-conduit", "ascendant-wellspring", "ascendant-manifold", "ascendant-conduit", "ascendant-forge", "ascendant-wellspring",
            "ascendant-phase-turret", "ascendant-conduit", "ascendant-nexus", "ascendant-forge", "ascendant-rift-node", "ascendant-conduit",
            "ascendant-ascendancy", "ascendant-conduit", "ascendant-aerie", "ascendant-conduit", "ascendant-rift", "ascendant-skyward-spire",
            "ascendant-conduit", "ascendant-forge", "ascendant-manifold",
        }) { Favoured = "ascendant-forge" },
        new("turtle", new[]
        {
            "ascendant-conduit", "ascendant-wellspring", "ascendant-manifold", "ascendant-conduit", "ascendant-forge", "ascendant-wellspring",
            "ascendant-phase-turret", "ascendant-phase-turret", "ascendant-conduit", "ascendant-nexus", "ascendant-rift-node", "ascendant-conduit",
            "ascendant-rift-node", "ascendant-conduit", "ascendant-aerie", "ascendant-ascendancy", "ascendant-conduit", "ascendant-rift-node",
            "ascendant-conduit", "ascendant-conduit", "ascendant-rift", "ascendant-skyward-spire", "ascendant-conduit", "ascendant-forge",
            "ascendant-manifold",
        }) { FirstWave = 12 },
        new("rush", new[]
        {
            "ascendant-conduit", "ascendant-wellspring", "ascendant-manifold", "ascendant-conduit", "ascendant-forge",
            "ascendant-phase-turret", "ascendant-conduit", "ascendant-nexus", "ascendant-rift-node", "ascendant-conduit", "ascendant-aerie",
            "ascendant-conduit", "ascendant-ascendancy", "ascendant-wellspring", "ascendant-conduit", "ascendant-conduit", "ascendant-rift", "ascendant-skyward-spire",
            "ascendant-teleport-node", "ascendant-conduit", "ascendant-forge", "ascendant-manifold",
        }) { FirstWave = 5, Harvesters = 3 },
        new("air", new[]
        {
            "ascendant-conduit", "ascendant-wellspring", "ascendant-manifold", "ascendant-conduit", "ascendant-forge", "ascendant-wellspring",
            "ascendant-conduit", "ascendant-nexus", "ascendant-aerie", "ascendant-phase-turret", "ascendant-conduit", "ascendant-aerie",
            "ascendant-rift-node", "ascendant-conduit", "ascendant-ascendancy", "ascendant-conduit", "ascendant-conduit", "ascendant-rift",
            "ascendant-skyward-spire", "ascendant-conduit", "ascendant-aerie", "ascendant-manifold",
        }) { Favoured = "ascendant-aerie" },
    };

    /// <summary>The plans a side draws from; empty for a side without any.</summary>
    public static AiPlan[] Of(int faction) => faction switch
    {
        0 => new[] { Coalition, CoalitionAir, CoalitionNavy },
        1 => new[] { Hegemony, HegemonyTurtle },
        2 => Ascendant,
        _ => Array.Empty<AiPlan>(),
    };

    /// <summary>The plan a side plays this match; null for a side without one.</summary>
    public static AiPlan? For(int faction, Rng rng) => Of(faction) is { Length: > 0 } plans ? plans[rng.NextInt(plans.Length)] : null;
}
