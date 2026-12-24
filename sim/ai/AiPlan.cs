using Rts.Sim.Core;
using Rts.Sim.Units;

namespace Rts.Sim.Ai;

/// <summary>How a computer player plays its side: what it builds in which order, how many units
/// it gathers before the first attack, and where its money goes first. Hegemony leans on tanks,
/// Coalition attacks in larger mixed groups, Ascendant draws one of four plans per match from the
/// world's seeded Rng (so a replay draws the same one). All numbers are tuning.</summary>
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

    public static readonly AiPlan Coalition = new("balanced", new[]
        {
            "coalition-reactor", "coalition-refinery", "coalition-barracks", "coalition-reactor", "coalition-vehicle-bay", "coalition-refinery",
            "coalition-guard-turret", "coalition-reactor", "coalition-sensor-command", "coalition-guard-turret", "coalition-reactor",
            "coalition-airbase", "coalition-reactor", "coalition-aerospace-command", "coalition-reactor", "coalition-reactor",
            "coalition-orbital-lance", "coalition-precision-turret", "coalition-sam-site", "coalition-reactor", "coalition-vehicle-bay",
            "coalition-barracks",
        })
    { FirstWave = 12, ArmyPerMarker = 8 };

    public static readonly AiPlan Hegemony = new("tanks", new[]
        {
            "hegemony-furnace", "hegemony-refinery", "hegemony-conscription-hall", "hegemony-furnace", "hegemony-war-factory", "hegemony-refinery",
            "hegemony-bunker", "hegemony-furnace", "hegemony-industrial-works", "hegemony-cannon-tower", "hegemony-furnace", "hegemony-helipad",
            "hegemony-furnace", "hegemony-war-academy", "hegemony-furnace", "hegemony-furnace", "hegemony-siege-cannon", "hegemony-flak-cannon",
            "hegemony-spotlight-bunker", "hegemony-artillery-tower", "hegemony-furnace", "hegemony-war-factory", "hegemony-conscription-hall",
        })
    { Favoured = "hegemony-war-factory", InfantryReserve = 300, HeavyShare = 3 };

    /// <summary>Ascendant's plans, drawn at random.</summary>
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
            "ascendant-conduit", "ascendant-wellspring", "ascendant-manifold", "ascendant-conduit", "ascendant-forge", "ascendant-wellspring",
            "ascendant-phase-turret", "ascendant-conduit", "ascendant-nexus", "ascendant-rift-node", "ascendant-conduit", "ascendant-aerie",
            "ascendant-conduit", "ascendant-ascendancy", "ascendant-conduit", "ascendant-conduit", "ascendant-rift", "ascendant-skyward-spire",
            "ascendant-teleport-node", "ascendant-conduit", "ascendant-forge", "ascendant-manifold",
        }) { FirstWave = 5 },
        new("air", new[]
        {
            "ascendant-conduit", "ascendant-wellspring", "ascendant-manifold", "ascendant-conduit", "ascendant-forge", "ascendant-wellspring",
            "ascendant-conduit", "ascendant-nexus", "ascendant-aerie", "ascendant-phase-turret", "ascendant-conduit", "ascendant-aerie",
            "ascendant-rift-node", "ascendant-conduit", "ascendant-ascendancy", "ascendant-conduit", "ascendant-conduit", "ascendant-rift",
            "ascendant-skyward-spire", "ascendant-conduit", "ascendant-aerie", "ascendant-manifold",
        }) { Favoured = "ascendant-aerie" },
    };

    /// <summary>The plan a side plays this match; null for a side without one.</summary>
    public static AiPlan? For(int faction, Rng rng) => faction switch
    {
        0 => Coalition,
        1 => Hegemony,
        2 => Ascendant[rng.NextInt(Ascendant.Length)],
        _ => null,
    };
}
