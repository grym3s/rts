using System;
using Rts.Sim.Core;
using Rts.Sim.Navigation;
using Rts.Sim.World;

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
    /// Re-issuing Move replaces the old order (no shift-queue until the game layer defines it).
    /// With a `map`, a multi-unit Move/AttackMove spreads into formation slots (line/box grid
    /// oriented along the travel vector, walkability-checked per unit domain); without one, every
    /// unit gets the raw target (back-compat).</summary>
    public static void ApplyCommands(Dictionary<EntityId, MoveOrder> orders, IReadOnlyList<Command> dueCommands,
        Func<EntityId, Rts.Sim.World.Unit?>? unitOf = null, Action<int, int>? spend = null,
        GameMap? map = null)
    {
        foreach (var c in dueCommands)
        {
            switch (c)
            {
                case SpendCommand s:
                    spend?.Invoke(s.Faction, s.Amount); // atomic TrySpend lives in EconomyStore
                    break;
                case MoveCommand m:
                    var moveTargets = FormationTargets(map, m.Target, m.Units, unitOf);
                    for (var i = 0; i < m.Units.Length; i++)
                    {
                        var unit = m.Units[i];
                        orders[unit] = new MoveOrder(moveTargets[i], new List<FixVec2>(), m.Tick);
                        // a plain move overrides any fight; otherwise combat's chase re-paths it
                        if (unitOf != null && unitOf(unit) is { } u) Disengage(u);
                    }
                    break;
                case AttackMoveCommand am:
                    var attackTargets = FormationTargets(map, am.Target, am.Units, unitOf);
                    for (var i = 0; i < am.Units.Length; i++)
                    {
                        var unit = am.Units[i];
                        orders[unit] = new MoveOrder(attackTargets[i], new List<FixVec2>(), am.Tick);
                        if (unitOf != null && unitOf(unit) is { } u)
                        {
                            Disengage(u);
                            u.AttackMoving = true;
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
                            || repairJob || (u.Engineer && (!u.CannotCapture || hutJob));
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
                case StanceCommand st:
                    foreach (var unit in st.Units)
                    {
                        if (unitOf == null || unitOf(unit) is not { } u) continue;
                        if (u.Faction != st.Faction || u.Hp.Raw <= 0 || u.Building != null) continue;
                        u.Stance = st.Stance;
                        if (st.Stance == UnitStance.HoldPosition)
                        {
                            u.Guarding = false;
                            u.Returning = false;
                        }
                        else if (st.Stance == UnitStance.HoldFire)
                        {
                            u.TargetId = EntityId.None;
                            u.Guarding = false;
                            u.Returning = false;
                            u.AttackMoving = false;
                        }
                    }
                    break;
                case SpacingCommand sp:
                    var valid = new List<Rts.Sim.World.Unit>(sp.Units.Length);
                    foreach (var unit in sp.Units)
                    {
                        if (unitOf == null || unitOf(unit) is not { } u) continue;
                        if (u.Faction != sp.Faction || u.Hp.Raw <= 0 || u.Building != null || u.Inside != EntityId.None) continue;
                        u.Spacing = sp.Spacing;
                        valid.Add(u);
                    }
                    if (valid.Count > 1 && map != null)
                    {
                        // Reform around their current centroid (or active move destination if moving together)
                        var sumX = Fix64.Zero;
                        var sumY = Fix64.Zero;
                        foreach (var u in valid) { sumX += u.Position.X; sumY += u.Position.Y; }
                        var inv = Fix64.One / Fix64.FromInt(valid.Count);
                        var anchor = new FixVec2(sumX * inv, sumY * inv);
                        var validIds = valid.Select(u => u.Id).ToArray();
                        var reformTargets = FormationTargets(map, anchor, validIds, unitOf, sp.Spacing);
                        for (var i = 0; i < valid.Count; i++)
                        {
                            orders[valid[i].Id] = new MoveOrder(reformTargets[i], new List<FixVec2>(), sp.Tick);
                            Disengage(valid[i]);
                        }
                    }
                    break;
            }
        }
    }

    /// <summary>Grid cell spacing for a unit spacing preset: Tight = 1, Normal = 2, Spread = 4.</summary>
    public static Fix64 SpacingCells(UnitSpacing spacing) => spacing switch
    {
        UnitSpacing.Tight => Fix64.One,
        UnitSpacing.Spread => Fix64.FromInt(4),
        _ => Fix64.FromInt(2),
    };

    /// <summary>Per-unit destination slots for a multi-unit Move/AttackMove. Line/box grid
    /// oriented along the travel vector around the target; each slot is walkable for its unit's
    /// domain (nearest walkable cell wins). Deterministic: pure Fix64 math, no floats.</summary>
    private static List<FixVec2> FormationTargets(GameMap? map, FixVec2 target, EntityId[] unitIds,
        Func<EntityId, Rts.Sim.World.Unit?>? unitOf, UnitSpacing? overrideSpacing = null)
    {
        var n = unitIds.Length;
        if (n <= 1 || map == null || unitOf == null)
            return new List<FixVec2>(Enumerable.Repeat(target, n));
        var units = new List<Rts.Sim.World.Unit>(n);
        foreach (var id in unitIds)
        {
            var u = unitOf(id);
            if (u == null) return new List<FixVec2>(Enumerable.Repeat(target, n));
            units.Add(u);
        }
        var cx = Fix64.Zero; var cy = Fix64.Zero;
        foreach (var u in units) { cx += u.Position.X; cy += u.Position.Y; }
        var invN = Fix64.One / Fix64.FromInt(n);
        cx *= invN; cy *= invN;
        var delta = target - new FixVec2(cx, cy);
        var dist = delta.Length;
        var dir = dist.Raw > 0 ? delta.Normalized() : new FixVec2(Fix64.One, Fix64.Zero);
        var perp = new FixVec2(-dir.Y, dir.X);
        // deterministic integer grid sizing (no floats in sim/)
        var cols = 1;
        while (cols * cols < n) cols++;
        var rows = (n + cols - 1) / cols;
        var spacing = SpacingCells(overrideSpacing ?? units[0].Spacing);
        var slots = new List<FixVec2>(n);
        // GRY-924 review fix: reserve each chosen slot cell per movement layer (air vs surface)
        // so blocked slots expand outward to distinct reachable cells instead of collapsing
        // onto the same protruding cell (e.g. the one land cell on a shoreline).
        var reservedSurface = new HashSet<(int x, int y)>();
        var reservedAir = new HashSet<(int x, int y)>();
        for (var i = 0; i < n; i++)
        {
            var row = i / cols;
            var col = i % cols;
            var offX = perp.X * Fix64.FromInt(col - (cols - 1) / 2) * spacing + dir.X * Fix64.FromInt(row - (rows - 1) / 2) * spacing;
            var offY = perp.Y * Fix64.FromInt(col - (cols - 1) / 2) * spacing + dir.Y * Fix64.FromInt(row - (rows - 1) / 2) * spacing;
            var slot = target + new FixVec2(offX, offY);
            var cell = (GameMap.CellOf(slot.X), GameMap.CellOf(slot.Y));
            var reserved = units[i].Domain == MoveDomain.Air ? reservedAir : reservedSurface;
            if (!map.IsWalkable(cell.Item1, cell.Item2, units[i].Domain) || reserved.Contains(cell))
            {
                var found = Pathfinding.NearestOpenCell(map, cell, (GameMap.CellOf(units[i].Position.X), GameMap.CellOf(units[i].Position.Y)), units[i].Domain, reserved);
                slot = GameMap.CellCenter(found.Item1, found.Item2);
                cell = found;
            }
            reserved.Add(cell);
            slots.Add(slot);
        }
        return slots;
    }

    /// <summary>Every player order ends the unit's current fight: target, attack-move and guard state (T05).</summary>
    private static void Disengage(Rts.Sim.World.Unit u)
    {
        u.TargetId = EntityId.None;
        u.AttackMoving = false;
        u.Guarding = false;
        u.Returning = false;
        u.BridgeTarget = -1;
        u.CaptureTarget = EntityId.None;
        u.ChannelTicks = 0;
        u.BoardTarget = EntityId.None; // sim/transport: any other order calls off boarding
    }
}
