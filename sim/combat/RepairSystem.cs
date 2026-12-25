using Rts.Sim.Core;
using Rts.Sim.Orders;
using Rts.Sim.Production;
using Rts.Sim.World;

namespace Rts.Sim.Combat;

/// <summary>Tick step 7, after CaptureSystem: repairers that work by themselves
/// (docs/factions/repair.md). The Coalition Fixer, standing idle, mends one hurt vehicle or
/// building beside it at a time and drives off when an armed enemy comes near. The Hegemony Repair Tower
/// does the same from its spot while switched to repairing, and then doesn't shoot (CombatSystem).
/// The Weaver is elsewhere: its aura in Support, its ordered jobs in CaptureSystem.
/// Deterministic: store order, no RNG, no floats.</summary>
public static class RepairSystem
{
    /// <summary>A fleeing unit goes when an armed enemy is this close to having it in range, and runs this far.</summary>
    private static readonly Fix64 FleeMargin = Fix64.FromInt(3);
    private const int FleeCells = 10;

    /// <summary>A turret that can switch to repairing.</summary>
    public static bool Switches(Unit u) => u.Building != null && u.Damage.Raw > 0 && u.Ability.MendRadius.Raw > 0;

    /// <summary>What can be mended: a live, hurt vehicle or a finished building. Infantry, aircraft and ships can't.</summary>
    public static bool Mendable(Unit t) =>
        t.Hp.Raw > 0 && t.Hp < t.MaxHp && t.Inside == EntityId.None
        && (t.Building is { } b ? b is { ConstructionRemaining: 0, BridgeId: < 0, Wrecked: false }
            : t.Armor is ArmorClass.Light or ArmorClass.Heavy && t.Domain is MoveDomain.Land or MoveDomain.Hover);

    public static void Step(GameMap map, UnitStore units, Dictionary<EntityId, MoveOrder> orders, IReadOnlyList<Command> due, int tick,
        Func<int, bool>? lowPower = null)
    {
        foreach (var c in due)
            if (c is RepairModeCommand rm && units.Find(rm.Building) is { } b && b.Faction == rm.Faction && Switches(b))
            {
                b.Repairing = rm.On;
                b.TargetId = EntityId.None;
            }

        foreach (var u in units.Units)
        {
            if (ReferenceEquals(u.Ability, Abilities.None) || !Support.Active(u, lowPower, tick)) continue;
            // an order (a player's, or its own flight) comes first
            if (u.Building == null && (orders.ContainsKey(u.Id) || u.BridgeTarget >= 0 || u.CaptureTarget != EntityId.None)) continue;
            if (u.Ability.Flees && Danger(u, units, tick) is { } enemy)
            {
                if (Away(u, enemy, map) is { } to) orders[u.Id] = new MoveOrder(to, new List<FixVec2>(), tick);
                continue;
            }
            if (u.Ability.MendRadius.Raw <= 0 || (Switches(u) && !u.Repairing)) continue;
            if (MostHurt(u, units, map) is { } t) t.Hp = Fix64.Min(t.MaxHp, t.Hp + u.Ability.MendPerTick);
        }
    }

    /// <summary>The friend in reach with the smallest share of its hit points left (store order on ties).</summary>
    private static Unit? MostHurt(Unit u, UnitStore units, GameMap map)
    {
        Unit? best = null;
        var bestLeft = Fix64.One;
        foreach (var t in units.Units)
        {
            if (t == u || t.Faction != u.Faction || !Mendable(t) || !InReach(u, t, map)) continue;
            var left = t.Hp / t.MaxHp;
            if (best == null || left < bestLeft) { best = t; bestLeft = left; }
        }
        return best;
    }

    /// <summary>Whether `t` is within `u`'s MendRadius: a building by its nearest edge, a vehicle by its centre.</summary>
    public static bool InReach(Unit u, Unit t, GameMap map)
    {
        var at = t.Position;
        if (t.Building != null && map.TryGetFootprint(t.Id.Value, out var fp))
            at = new FixVec2(
                Fix64.Max(Fix64.FromInt(fp.X), Fix64.Min(u.Position.X, Fix64.FromInt(fp.X + fp.W))),
                Fix64.Max(Fix64.FromInt(fp.Y), Fix64.Min(u.Position.Y, Fix64.FromInt(fp.Y + fp.H))));
        return (at - u.Position).LengthSquared <= u.Ability.MendRadius * u.Ability.MendRadius;
    }

    private static Unit? Danger(Unit u, UnitStore units, int tick)
    {
        Unit? worst = null;
        var worstD = Fix64.Zero;
        foreach (var e in units.Units)
        {
            if (e.Faction == u.Faction || e.Faction == Factions.Neutral || e.Hp.Raw <= 0 || e.Inside != EntityId.None) continue;
            if (e.Damage.Raw <= 0 || !CombatSystem.CanHit(e, u) || !Support.CanSee(u.Faction, e, tick)) continue;
            var d = (e.Position - u.Position).Length;
            if (d > e.Range + FleeMargin || d > u.Sight) continue; // it runs only from what it sees
            if (worst == null || d < worstD) { worst = e; worstD = d; }
        }
        return worst;
    }

    /// <summary>Of the eight directions, the free cell FleeCells off that is farthest from the enemy.</summary>
    private static FixVec2? Away(Unit u, Unit enemy, GameMap map)
    {
        FixVec2? best = null;
        var bestD = (enemy.Position - u.Position).LengthSquared;
        var (cx, cy) = (GameMap.CellOf(u.Position.X), GameMap.CellOf(u.Position.Y));
        for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
            {
                var (x, y) = (cx + dx * FleeCells, cy + dy * FleeCells);
                if ((dx == 0 && dy == 0) || !map.IsWalkable(x, y, u.Domain)) continue;
                var at = GameMap.CellCenter(x, y);
                var d = (enemy.Position - at).LengthSquared;
                if (d > bestD) { best = at; bestD = d; }
            }
        return best;
    }
}
