using System;
using Rts.Sim.Core;

namespace Rts.Sim.Orders;

/// <summary>What a unit is doing between ticks. Owned by this folder; navigation reads it, never writes it.</summary>
public sealed class MoveOrder
{
    public FixVec2 Target { get; }
    /// <summary>Remaining path waypoints after the one the unit is walking to (cell centres; last is the target).
    /// Replaced wholesale when A* completes; navigation advances the cursor, nobody else.</summary>
    public List<FixVec2> Path { get; set; }
    /// <summary>Waypoint index currently being pursued.</summary>
    public int Waypoint { get; set; }
    public int IssuedTick { get; }
    public int? PlannedPathLength { get; set; }
    /// <summary>GameMap.StructureEpoch when Path was planned (T31): navigation re-checks it after
    /// buildings appear or vanish.</summary>
    public int PlannedEpoch { get; set; }
    /// <summary>T40: a formation moves at its slowest member's speed. Null = the unit's own speed.</summary>
    public Fix64? SpeedCap { get; init; }

    public MoveOrder(FixVec2 target, List<FixVec2> path, int issuedTick)
    {
        Target = target;
        Path = path;
        IssuedTick = issuedTick;
    }

    public FixVec2? CurrentWaypoint => Waypoint < Path.Count ? Path[Waypoint] : null;
}

/// <summary>Tick-1 system: drain due `Command`s into per-unit orders (tick step 1, see ../../CONTEXT.md).</summary>
public static class OrderSystem
{
    /// <summary>Unit id → its current order. Absent = idle. Owned by the composition layer, passed in — never static —
    /// so multiple worlds can live in one process (tests) without cross-contamination.
    /// Re-issuing Move replaces the old order (no shift-queue until the game layer defines it).</summary>
    public static void ApplyCommands(Dictionary<EntityId, MoveOrder> orders, IReadOnlyList<Command> dueCommands,
        Func<EntityId, Rts.Sim.World.Unit?>? unitOf = null, Action<int, int>? spend = null,
        Rts.Sim.World.GameMap? map = null)
    {
        foreach (var c in dueCommands)
        {
            switch (c)
            {
                case SpendCommand s:
                    spend?.Invoke(s.Faction, s.Amount); // atomic TrySpend lives in EconomyStore
                    break;
                case MoveCommand m:
                    {
                        var (slots, cap) = Plan(m.Units, m.Formation, m.Target, unitOf, map);
                        foreach (var unit in m.Units)
                        {
                            orders[unit] = Order(unit, m.Target, slots, cap, m.Tick);
                            // a plain move overrides any fight; otherwise combat's chase re-paths it
                            if (unitOf != null && unitOf(unit) is { } u) Disengage(u);
                        }
                        break;
                    }
                case AttackMoveCommand am:
                    {
                        var (slots, cap) = Plan(am.Units, am.Formation, am.Target, unitOf, map);
                        foreach (var unit in am.Units)
                        {
                            orders[unit] = Order(unit, am.Target, slots, cap, am.Tick);
                            if (unitOf != null && unitOf(unit) is { } u)
                            {
                                Disengage(u);
                                u.AttackMoving = true;
                            }
                        }
                        break;
                    }
                case StanceCommand sc:
                    foreach (var unit in sc.Units)
                    {
                        if (unitOf == null || unitOf(unit) is not { } u || u.Faction != sc.Faction || u.Building != null) continue;
                        if (u.Stance == sc.Stance) continue;
                        u.Stance = sc.Stance;
                        // an automatic chase or run belongs to the old stance: call it off
                        if (u.Guarding || u.Returning || u.Fleeing)
                        {
                            orders.Remove(unit);
                            u.TargetId = EntityId.None;
                            u.Guarding = u.Returning = u.Fleeing = false;
                        }
                    }
                    break;
                case AttackCommand a:
                    foreach (var unit in a.Units)
                    {
                        if (unitOf == null || unitOf(unit) is not { } u) continue;
                        orders.Remove(unit); // stand and fire when in range; combat issues the chase
                        Disengage(u);
                        u.TargetId = a.Target;
                    }
                    break;
                case BridgeCommand bc:
                    foreach (var unit in bc.Units)
                    {
                        if (unitOf == null || unitOf(unit) is not { } u || u.Faction != bc.Faction) continue;
                        orders.Remove(unit); // BridgeSystem walks it there
                        Disengage(u);
                        u.BridgeTarget = bc.Bridge;
                    }
                    break;
                case CaptureCommand cc:
                    // T28: engineers only; CaptureSystem walks them there. The Weaver can't capture,
                    // but a bridge hut is a repair job, not a capture, so any engineer may take it,
                    // and the Weaver repairs its own side's buildings. A Mindbender channels instead.
                    var capTarget = unitOf?.Invoke(cc.Target);
                    var hutJob = capTarget?.Building is { BridgeId: >= 0 };
                    foreach (var unit in cc.Units)
                    {
                        if (unitOf == null || unitOf(unit) is not { } u || u.Faction != cc.Faction) continue;
                        var repairJob = u.RepairsStructures && capTarget?.Faction == u.Faction;
                        var can = u.MindControl || u.Ability.Sabotages || u.Ability.Hijacks
                            || (u.Engineer && (!u.CannotCapture || hutJob || repairJob));
                        if (!can || u.Hp.Raw <= 0) continue;
                        orders.Remove(unit);
                        Disengage(u);
                        u.CaptureTarget = cc.Target;
                    }
                    break;
                case PhaseCommand ph:
                    // T29: not a move order: the unit keeps doing what it was doing, untargetable
                    foreach (var unit in ph.Units)
                    {
                        if (unitOf == null || unitOf(unit) is not { } u) continue;
                        if (u.Faction != ph.Faction || !u.Phases || u.Hp.Raw <= 0 || ph.Tick < u.PhaseReadyTick) continue;
                        u.PhaseUntilTick = ph.Tick + Rts.Sim.Combat.OwnedVerbs.PhaseTicks;
                        u.PhaseReadyTick = u.PhaseUntilTick + Rts.Sim.Combat.OwnedVerbs.PhaseCooldownTicks;
                    }
                    break;
                case StopCommand:
                    foreach (var unit in ((StopCommand)c).Units)
                    {
                        orders.Remove(unit);
                        if (unitOf != null && unitOf(unit) is { } u) Disengage(u);
                    }
                    break;
            }
        }
    }

    /// <summary>T40: the formation's slots and speed for a group move (null, null = plain move).
    /// Only the command's own live units take part.</summary>
    private static (Dictionary<EntityId, FixVec2>? Slots, Fix64? Cap) Plan(EntityId[] ids, Formation? f, FixVec2 target,
        Func<EntityId, Rts.Sim.World.Unit?>? unitOf, Rts.Sim.World.GameMap? map)
    {
        if (f is not { Active: true } || unitOf == null) return (null, null);
        var group = new List<Rts.Sim.World.Unit>();
        foreach (var id in ids)
            if (unitOf(id) is { Hp.Raw: > 0, Building: null, Inside.Value: < 0 } u && u.Speed.Raw > 0) group.Add(u);
        var slots = Formations.Slots(f, group, target, map);
        if (slots == null) return (null, null);
        return (slots, Formations.SlowestSpeed(group));
    }

    private static MoveOrder Order(EntityId unit, FixVec2 target, Dictionary<EntityId, FixVec2>? slots, Fix64? cap, int tick) =>
        slots != null && slots.TryGetValue(unit, out var slot)
            ? new MoveOrder(slot, new List<FixVec2>(), tick) { SpeedCap = cap }
            : new MoveOrder(target, new List<FixVec2>(), tick);

    /// <summary>Every player order ends the unit's current fight: target, attack-move and guard state (T05).</summary>
    private static void Disengage(Rts.Sim.World.Unit u)
    {
        u.TargetId = EntityId.None;
        u.AttackMoving = false;
        u.Guarding = false;
        u.Returning = false;
        u.Fleeing = false;
        u.BridgeTarget = -1;
        u.CaptureTarget = EntityId.None;
        u.ChannelTicks = 0;
        u.BoardTarget = EntityId.None; // sim/transport: any other order calls off boarding
    }
}
