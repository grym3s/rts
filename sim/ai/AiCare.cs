using Rts.Sim.Combat;
using Rts.Sim.Core;
using Rts.Sim.Setup;
using Rts.Sim.Units;
using Rts.Sim.World;

namespace Rts.Sim.Ai;

/// <summary>How a computer side looks after what it has: repairers, hurt tanks, fire on one target at a
/// time, and shooting the enemy's repairers only when that is cheap (docs/factions/repair.md).
/// Integer maths and store order only.</summary>
public sealed partial class AiBrain
{
    /// <summary>Most mobile repairers a side keeps; the first comes with this many armed units in the field.</summary>
    private const int MaxRepairers = 1, ArmyPerRepairer = 8;
    /// <summary>A tank pulls back under HurtPercent of its hit points and returns to the line at FitPercent.</summary>
    private const int HurtPercent = 40, FitPercent = 85;
    /// <summary>An enemy repairer is shot only if the units already in reach kill it within this many ticks.</summary>
    private const int HuntTicks = 4 * SimWorld.TicksPerSecond;
    private static readonly Fix64 LineCells = Fix64.FromInt(14);

    private static bool Under(Unit u, int percent) => u.Hp * Fix64.FromInt(100) < u.MaxHp * Fix64.FromInt(percent);

    private static bool Mobile(Unit u) => u.Building == null && u.Damage.Raw == 0 && u.RepairsStructures;

    /// <summary>One mobile repairer per ArmyPerRepairer armed units, if this factory makes one.</summary>
    private static UnitCatalog.SpawnParams? Repairer(List<Unit> mine, List<UnitCatalog.SpawnParams> options)
    {
        if (options.FirstOrDefault(p => p.RepairsStructures && p.Damage.Raw == 0) is not { } kind) return null;
        var want = Math.Min(MaxRepairers, mine.Count(u => u.Building == null && u.Damage.Raw > 0) / ArmyPerRepairer);
        return mine.Count(u => u.TypeId == kind.Id) + mine.Sum(u => u.Building?.Queue.Count(q => q == kind.Id) ?? 0) < want ? kind : null;
    }

    /// <summary>Switches repair towers, and moves the mobile repairers: to the worst hurt thing near them that
    /// nobody shoots at, else behind the marching army, else to the rally.</summary>
    private void Repairers(int tick, MatchWorld m, List<Unit> mine, FixVec2 home, List<Unit> soldiers, List<Command> cmds)
    {
        foreach (var t in mine)
        {
            if (!RepairSystem.Switches(t) || t.Building is not { ConstructionRemaining: 0 }) continue;
            var on = mine.Any(u => u != t && RepairSystem.Mendable(u) && RepairSystem.InReach(t, u, m.Map))
                && !m.Units.Units.Any(e => Enemy(e) && e.Building == null && e.Inside == EntityId.None && CombatSystem.CanHit(t, e)
                    && (e.Position - t.Position).Length <= t.Range && Support.CanSee(Faction, e, tick));
            if (on != t.Repairing) cmds.Add(new RepairModeCommand(tick, Faction, t.Id, on));
        }
        var crew = mine.Where(u => Mobile(u) && u.Inside == EntityId.None).ToList();
        if (crew.Count == 0) return;
        soldiers.RemoveAll(crew.Contains);
        var marching = soldiers.Where(u => u.AttackMoving && u.Domain != MoveDomain.Air && u.Domain != MoveDomain.Naval).ToList();
        var post = Toward(home, WayOut(m, home), 8);
        if (marching.Count >= 4)
        {
            // behind the middle of the army, by the unit nearest it (a mean can lie in the sea)
            var mid = marching.OrderBy(u => (u.Position - home).LengthSquared).ElementAt(marching.Count / 2);
            post = Toward(mid.Position, home, 6);
        }
        var jobs = crew.Select(u => u.CaptureTarget).ToHashSet();
        foreach (var r in crew)
        {
            if (r.CaptureTarget != EntityId.None) continue;
            Unit? job = null;
            foreach (var u in mine)
                if (u != r && RepairSystem.Mendable(u) && Under(u, 75) && !jobs.Contains(u.Id) && (u.Position - r.Position).Length <= Fix64.FromInt(20) && !UnderFire(m, u, tick)
                    && (job == null || u.Hp / u.MaxHp < job.Hp / job.MaxHp)) job = u;
            if (job != null)
            {
                cmds.Add(new CaptureCommand(tick, Faction, new[] { r.Id }, job.Id));
                jobs.Add(job.Id);
            }
            else if (!m.Orders.ContainsKey(r.Id) && (r.Position - post).Length > Fix64.FromInt(5))
                cmds.Add(new MoveCommand(tick, Faction, new[] { r.Id }, post, false));
        }
    }

    /// <summary>An enemy it can see has `u` in range.</summary>
    private bool UnderFire(MatchWorld m, Unit u, int tick) =>
        m.Units.Units.Any(e => Enemy(e) && e.Damage.Raw > 0 && e.Inside == EntityId.None && (e.Position - u.Position).Length <= e.Range + Fix64.One
            && CombatSystem.CanHit(e, u) && Support.CanSee(Faction, e, tick));

    /// <summary>An enemy repairer in reach is shot by the units that already have it in range, if they
    /// finish it within HuntTicks and at least as many of ours as of theirs are there. Nobody walks to one: it may be bait.</summary>
    private void HuntRepairers(int tick, MatchWorld m, List<Unit> soldiers, List<Command> cmds)
    {
        foreach (var e in m.Units.Units)
        {
            if (!Enemy(e) || !Mobile(e) || e.Inside != EntityId.None || !Support.CanSee(Faction, e, tick)) continue;
            var guns = soldiers.Where(u => InRange(u, e)).ToList();
            if (guns.Count == 0 || !Kills(guns, e, HuntTicks)) continue;
            var cover = m.Units.Units.Count(f => f.Faction == e.Faction && f.Hp.Raw > 0 && f.Damage.Raw > 0 && (f.Position - guns[0].Position).Length <= f.Range);
            if (cover > soldiers.Count(u => (u.Position - guns[0].Position).Length <= Fix64.FromInt(8))) continue;
            Aimed(tick, guns, e, cmds);
        }
    }

    private static bool InRange(Unit u, Unit e) =>
        u.Damage.Raw > 0 && u.Inside == EntityId.None && (e.Position - u.Position).Length <= u.Range && CombatSystem.CanHit(u, e);

    private static bool Kills(List<Unit> guns, Unit e, int ticks)
    {
        var dealt = Fix64.Zero;
        foreach (var g in guns)
            dealt += g.Damage * DamageMatrix.Get(g.DamageType, e.Armor) * Fix64.FromInt(1 + ticks / Math.Max(1, g.CooldownTicks));
        return dealt >= e.Hp;
    }

    private void Aimed(int tick, List<Unit> guns, Unit e, List<Command> cmds)
    {
        var turn = guns.Where(u => u.TargetId != e.Id).Select(u => u.Id).ToArray();
        if (turn.Length > 0) cmds.Add(new AttackCommand(tick, Faction, turn, e.Id, false));
    }

    /// <summary>For a plan with Micro, near home only: hurt tanks go to the repairer and wait there, tanks
    /// drawn past the line come back, and the rest shoot at what they can kill together.</summary>
    private void Micro(int tick, MatchWorld m, List<Unit> mine, FixVec2 home, Unit? threat, bool late, List<Unit> soldiers, List<Command> cmds)
    {
        if (Plan is not { Micro: true }) return;
        var near = soldiers.Where(u => u.Domain is MoveDomain.Land or MoveDomain.Hover && (u.Position - home).Length <= HomeOre
            && !(late && u.AttackMoving)).ToList(); // the finishing push doesn't turn back

        // hurt tanks to the repairer; no repairer, no retreat: they would wait for ever
        var shop = mine.FirstOrDefault(u => RepairSystem.Switches(u) && u.Building is { ConstructionRemaining: 0 }) ?? mine.FirstOrDefault(Mobile);
        if (shop != null)
        {
            var bay = shop.Building != null ? Toward(shop.Position, home, 3) : shop.Position;
            foreach (var u in near)
            {
                if (u.Armor == ArmorClass.Infantry) continue;
                var waiting = (u.Position - bay).Length <= Fix64.FromInt(5);
                if (!Under(u, waiting ? FitPercent : HurtPercent)) continue;
                soldiers.Remove(u);
                var coming = !u.AttackMoving && m.Orders.TryGetValue(u.Id, out var o) && (o.Target - bay).Length <= Fix64.FromInt(5);
                if (!waiting && !coming) cmds.Add(new MoveCommand(tick, Faction, new[] { u.Id }, bay, false));
            }
            near.RemoveAll(u => !soldiers.Contains(u));
        }
        if (threat == null) return;

        // not past its own cover
        var line = Toward(home, WayOut(m, home), 10);
        var out_ = near.Where(u => u.TargetId != EntityId.None && !u.AttackMoving && (u.Position - line).Length > LineCells
            && !mine.Any(b => b.Building != null && b.Damage.Raw > 0 && (b.Position - u.Position).Length <= b.Range)).ToList();
        if (out_.Count > 0)
        {
            cmds.Add(new MoveCommand(tick, Faction, out_.Select(u => u.Id).ToArray(), line, false));
            soldiers.RemoveAll(out_.Contains);
            near.RemoveAll(out_.Contains);
        }

        // one target at a time: the enemy most of them can kill soonest
        Unit? best = null;
        var bestGuns = new List<Unit>();
        foreach (var e in m.Units.Units)
        {
            if (!Enemy(e) || e.Building != null || e.Inside != EntityId.None || !Support.CanSee(Faction, e, tick)) continue;
            var guns = near.Where(u => InRange(u, e)).ToList();
            if (guns.Count < 3 || !Kills(guns, e, HuntTicks)) continue;
            if (best == null || guns.Count > bestGuns.Count || (guns.Count == bestGuns.Count && e.Hp < best.Hp)) { best = e; bestGuns = guns; }
        }
        if (best == null) return;
        Aimed(tick, bestGuns, best, cmds);
        soldiers.RemoveAll(bestGuns.Contains);
    }
}
