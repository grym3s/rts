namespace Rts.Sim.Core;

public readonly record struct EntityId(int Value)
{
    public static readonly EntityId None = new(-1);
}

/// <summary>Monotonic EntityId allocator. Lives on SimWorld so ids are a pure function of the command stream.</summary>
public sealed class EntityIdAllocator
{
    private int _next;
    public EntityId Next() => new(_next++);
    /// <summary>Current count of issued ids; replay hash input so a forked allocator is visible.</summary>
    public int Count => _next;
}

/// <summary>A tick-stamped input crossing the sim boundary. Everything the player or AI does is one of these.</summary>
public abstract record Command(int Tick, int Faction);

/// <summary>`Formation` (T40, optional): null or `Formation.None` = everyone heads for Target and
/// spreads on arrival; otherwise each unit gets its own slot around Target and the group moves at its
/// slowest member's speed (sim/orders `Formations`).</summary>
public sealed record MoveCommand(int Tick, int Faction, EntityId[] Units, FixVec2 Target, bool Queue,
    Formation? Formation = null) : Command(Tick, Faction);
public sealed record AttackMoveCommand(int Tick, int Faction, EntityId[] Units, FixVec2 Target, bool Queue,
    Formation? Formation = null) : Command(Tick, Faction);

/// <summary>T40: which kind leads a mixed group. None = no ranks by kind.</summary>
public enum FormationOrder { None, VehiclesFront, InfantryFront }
/// <summary>T40: the group's shape. None with an Order set = a box.</summary>
public enum FormationShape { None, Line, Column, Wedge, Box }
/// <summary>T40: how a group moves together. Loose = wider gaps between slots.</summary>
public sealed record Formation(FormationOrder Order, FormationShape Shape, bool Loose)
{
    public static readonly Formation None = new(FormationOrder.None, FormationShape.None, false);
    public bool Active => Order != FormationOrder.None || Shape != FormationShape.None;
}

/// <summary>T40: what a unit does on its own. Guard holds its spot and shoots what comes into range;
/// Pursue chases what it sees (up to a leash) and walks back; Flee never engages on its own and
/// runs to the nearest friend when hit.</summary>
public enum Stance { Guard, Pursue, Flee }

/// <summary>T40: set the stance of own units. Not an order: it doesn't stop what they're doing,
/// except an automatic chase, which a switch away from Pursue calls off.</summary>
public sealed record StanceCommand(int Tick, int Faction, EntityId[] Units, Stance Stance) : Command(Tick, Faction);

/// <summary>T40: the wire names of stances and formations (host protocol, scenario files):
/// guard / pursue / flee; none / vehicles-front / infantry-front; none / line / column / wedge / box.
/// Null for a name it doesn't know (the decoders turn that into an error).</summary>
public static class T40Names
{
    public static string Name(Stance s) => s switch { Stance.Pursue => "pursue", Stance.Flee => "flee", _ => "guard" };
    public static Stance? ParseStance(string? s) => s switch
    {
        "guard" => Stance.Guard,
        "pursue" => Stance.Pursue,
        "flee" => Stance.Flee,
        _ => null,
    };
    public static FormationOrder? ParseOrder(string? s) => s switch
    {
        null or "none" => FormationOrder.None,
        "vehicles-front" => FormationOrder.VehiclesFront,
        "infantry-front" => FormationOrder.InfantryFront,
        _ => null,
    };
    public static FormationShape? ParseShape(string? s) => s switch
    {
        null or "none" => FormationShape.None,
        "line" => FormationShape.Line,
        "column" => FormationShape.Column,
        "wedge" => FormationShape.Wedge,
        "box" => FormationShape.Box,
        _ => null,
    };
}
public sealed record AttackCommand(int Tick, int Faction, EntityId[] Units, EntityId Target, bool Queue) : Command(Tick, Faction);
public sealed record StopCommand(int Tick, int Faction, EntityId[] Units) : Command(Tick, Faction);

/// <summary>Economy step-1 command: atomically deduct credits (fails silently when short —
/// the spend simply does not happen; sim/economy owns the balance).</summary>
public sealed record SpendCommand(int Tick, int Faction, int Amount) : Command(Tick, Faction);

/// <summary>Step-1 command: found a building at a cell (sim/production). Requires the
/// catalog prereq chain and spends cost atomically; construction completes after
/// BuildTicks (step 2). Rejected whole when prereq/cost/cell fail.</summary>
public sealed record PlaceBuildingCommand(int Tick, int Faction, string BuildingId, FixVec2 Cell) : Command(Tick, Faction);

/// <summary>Step-1 command: queue a unit at a producing building (sim/production).
/// spent immediately; refunds on cancel or if the building dies with the queue.</summary>
public sealed record TrainCommand(int Tick, int Faction, EntityId BuildingId, string UnitId) : Command(Tick, Faction);

/// <summary>Step-1 command: remove queue item `Index` at a building, refunding its cost.</summary>
public sealed record CancelProductionCommand(int Tick, int Faction, EntityId BuildingId, int Index) : Command(Tick, Faction);

/// <summary>Step-1 command (T32): an MCV-style unit (`Unit.DeploysTo`) becomes its construction
/// yard where it stands — free (paid when trained), the yard's footprint must be clear, the yard
/// then builds for its BuildTicks like any placed building. Rejected whole otherwise.</summary>
public sealed record DeployCommand(int Tick, int Faction, EntityId Unit) : Command(Tick, Faction);

/// <summary>Step-1 command (T37): set a producing building's rally point. Units it trains from
/// then on walk there (a plain move order) as they spawn. Own, live buildings only.</summary>
public sealed record RallyCommand(int Tick, int Faction, EntityId BuildingId, FixVec2 Target) : Command(Tick, Faction);

/// <summary>Step-2 command (T38): send own harvesters to a vein. It becomes their home vein; an
/// empty or part-filled one walks there now, a carrying one delivers first and then returns to it.
/// Ignored for a dry or unknown vein and for units that are not your live harvesters.</summary>
public sealed record HarvestCommand(int Tick, int Faction, EntityId[] Units, int Vein) : Command(Tick, Faction);

/// <summary>T29 Phase: phase-capable units go untargetable for 2 s (10 s cooldown after).</summary>
public sealed record PhaseCommand(int Tick, int Faction, EntityId[] Units) : Command(Tick, Faction);

/// <summary>T29 Conscription: cash in conscriptable infantry (50% of cost near a hall, else 30%;
/// a Sapper detonates instead).</summary>
public sealed record ConscriptCommand(int Tick, int Faction, EntityId[] Units) : Command(Tick, Faction);

/// <summary>T28: engineers walk to `Target` (an enemy or neutral building, or an enemy MCV) and
/// capture it on touch: it changes owner and the engineer is consumed.</summary>
public sealed record CaptureCommand(int Tick, int Faction, EntityId[] Units, EntityId Target) : Command(Tick, Faction);

/// <summary>sim/transport: units walk to `Holder` (own transport, bunker or tunnel) and climb in
/// while it has room and takes their kind.</summary>
public sealed record LoadCommand(int Tick, int Faction, EntityId[] Units, EntityId Holder) : Command(Tick, Faction);

/// <summary>sim/transport: everyone in `Holder` gets out beside it (a tunnel: everyone in any of
/// the side's tunnels gets out at this one).</summary>
public sealed record UnloadCommand(int Tick, int Faction, EntityId Holder) : Command(Tick, Faction);

/// <summary>sim/transport: units near any other own Teleport Node appear beside `Node`.</summary>
public sealed record TeleportCommand(int Tick, int Faction, EntityId[] Units, EntityId Node) : Command(Tick, Faction);

/// <summary>sim/superweapons: a charged superweapon strikes `Target` after its telegraph delay.</summary>
public sealed record FireCommand(int Tick, int Faction, EntityId Building, FixVec2 Target) : Command(Tick, Faction);

/// <summary>T26: work on bridge `Bridge` (BridgeStore id): armed units attack it, engineers repair it.</summary>
public sealed record BridgeCommand(int Tick, int Faction, EntityId[] Units, int Bridge) : Command(Tick, Faction);
