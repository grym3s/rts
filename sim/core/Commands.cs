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

public sealed record MoveCommand(int Tick, int Faction, EntityId[] Units, FixVec2 Target, bool Queue) : Command(Tick, Faction);
public sealed record AttackMoveCommand(int Tick, int Faction, EntityId[] Units, FixVec2 Target, bool Queue) : Command(Tick, Faction);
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

/// <summary>Step-1 command: take down an own finished building for part of its price
/// (`ProductionSystem.SellRefund`). It stops working at once and is gone the same tick
/// (`ProductionSystem.SellTicks` = 0); no way back.</summary>
public sealed record SellCommand(int Tick, int Faction, EntityId Building) : Command(Tick, Faction);

/// <summary>Step-1 command: switch an own finished building off or on. Off, it does nothing and neither
/// draws nor supplies power.</summary>
public sealed record SwitchCommand(int Tick, int Faction, EntityId Building, bool On) : Command(Tick, Faction);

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
/// the side's tunnels gets out at this one). When `Passenger` is set, only that one unit gets out.</summary>
public sealed record UnloadCommand(int Tick, int Faction, EntityId Holder, EntityId? Passenger = null) : Command(Tick, Faction);

/// <summary>sim/transport: units near any other own Teleport Node appear beside `Node`.</summary>
public sealed record TeleportCommand(int Tick, int Faction, EntityId[] Units, EntityId Node) : Command(Tick, Faction);

/// <summary>sim/superweapons: a charged superweapon strikes `Target` after its telegraph delay.</summary>
public sealed record FireCommand(int Tick, int Faction, EntityId Building, FixVec2 Target) : Command(Tick, Faction);

/// <summary>sim/combat RepairSystem: switch a Repair Tower to repairing (`On`) or back to shooting.</summary>
public sealed record RepairModeCommand(int Tick, int Faction, EntityId Building, bool On) : Command(Tick, Faction);

/// <summary>Step-1 command: toggle paid self-repair on an own finished damaged building (drains credits
/// over time while restoring HP until full or toggled off).</summary>
public sealed record RepairBuildingCommand(int Tick, int Faction, EntityId Building, bool On) : Command(Tick, Faction);

/// <summary>T26: work on bridge `Bridge` (BridgeStore id): armed units attack it, engineers repair it.</summary>
public sealed record BridgeCommand(int Tick, int Faction, EntityId[] Units, int Bridge) : Command(Tick, Faction);

/// <summary>Set engagement stance (Guard / HoldPosition / Aggressive / HoldFire) for own mobile units.</summary>
public sealed record StanceCommand(int Tick, int Faction, EntityId[] Units, Rts.Sim.World.UnitStance Stance) : Command(Tick, Faction);

/// <summary>Set formation spacing (Tight / Normal / Spread) for own mobile units, reforming multi-unit groups in place.</summary>
public sealed record SpacingCommand(int Tick, int Faction, EntityId[] Units, Rts.Sim.World.UnitSpacing Spacing) : Command(Tick, Faction);
