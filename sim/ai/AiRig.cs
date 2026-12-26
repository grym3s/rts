using Rts.Sim.Combat;
using Rts.Sim.Core;
using Rts.Sim.Navigation;
using Rts.Sim.Setup;
using Rts.Sim.Units;
using Rts.Sim.World;

namespace Rts.Sim.Ai;

/// <summary>The oil rig at the map's centre (AiBrain, partial): its income never runs dry, so once the ore
/// is gone the side that holds it is the only one that can still build. Every plan sends a few soldiers to
/// stand by it (`Control`), except a fortress before it marches. Integer maths and store order only.</summary>
public sealed partial class AiBrain
{
    /// <summary>Soldiers sent to take the rig, and left there once it is taken.</summary>
    private const int RigParty = 4, RigGuard = 2;
    /// <summary>Soldiers a side has before it can spare a party.</summary>
    private const int RigFrom = 8;
    /// <summary>A party stands this close to the rig; enemies this close to it are fought for it.</summary>
    private static readonly Fix64 RigStand = Fix64.FromInt(5), RigFight = Fix64.FromInt(12);

    private Unit? RigOf(MatchWorld m) => Plan is { Fortress: true } ? null : m.Units.Units.FirstOrDefault(u => u.Ability.HoldCapture && u.Hp.Raw > 0);

    /// <summary>What a side living off the rig alone gathers before it attacks again.</summary>
    private const int RigSquad = 8;

    private bool HoldsRig(MatchWorld m) => m.Units.Units.Any(u => u.Ability.HoldCapture && u.Faction == Faction && u.Hp.Raw > 0);

    private static bool Marches(Unit u) => u.Domain is MoveDomain.Land or MoveDomain.Hover && u.Damage.Raw > 0;

    /// <summary>Keeps a party at the rig: takes it out of the army and sends it on its way. More go when
    /// enemies stand there, but never more than half the army, and none while the base is under attack.</summary>
    private void Rig(int tick, MatchWorld m, bool attacked, List<Unit> soldiers, List<Command> cmds)
    {
        if (RigOf(m) is not { } rig) return;
        foreach (var e in m.Units.Units)
            if (rig.Building is { Wrecked: true } && e.Faction == Faction && e.Engineer && !e.CannotCapture && e.CaptureTarget == EntityId.None && e.Hp.Raw > 0)
                cmds.Add(new CaptureCommand(tick, Faction, new[] { e.Id }, rig.Id));
        if (rig.Building is { Wrecked: true }) return; // nothing to hold until an engineer has restored it

        var party = soldiers.Where(u => Marches(u) && (Near(u.Position) || (m.Orders.TryGetValue(u.Id, out var o) && Near(o.Target)))).ToList();
        var foes = m.Units.Units.Count(e => Enemy(e) && e.Building == null && e.Inside == EntityId.None && e.Domain != MoveDomain.Air
            && e.Damage.Raw > 0 && (e.Position - rig.Position).Length <= RigFight);
        var want = rig.Faction == Faction && foes == 0 ? RigGuard : Math.Max(RigParty, foes + 2);
        var more = want - party.Count;
        if (more > 0 && !attacked && soldiers.Count >= RigFrom && want * 2 <= soldiers.Count)
        {
            var spare = soldiers.Where(u => Marches(u) && !party.Contains(u) && !u.AttackMoving && u.TargetId == EntityId.None && u.TypeId != null && !Breaks(m.UnitsCatalog.Get(u.TypeId)))
                .OrderBy(u => m.UnitsCatalog.Get(u.TypeId!).Cost).ThenBy(u => (u.Position - rig.Position).LengthSquared).Take(more).ToList();
            if (spare.Count > 0 && RigSpot(m, rig, spare[0]) is { } spot)
            {
                var ids = spare.Select(u => u.Id).ToArray();
                cmds.Add(foes > 0 ? new AttackMoveCommand(tick, Faction, ids, spot, false) : new MoveCommand(tick, Faction, ids, spot, false));
                party.AddRange(spare);
            }
        }
        soldiers.RemoveAll(party.Contains);

        bool Near(FixVec2 p) => (p - rig.Position).Length <= rig.Ability.HoldRadius;
    }

    /// <summary>Open ground within RigStand of the rig that `lead` can walk to, nearest to it (each side has its own causeway).</summary>
    private static FixVec2? RigSpot(MatchWorld m, Unit rig, Unit lead)
    {
        var (cx, cy) = (GameMap.CellOf(rig.Position.X), GameMap.CellOf(rig.Position.Y));
        var from = (GameMap.CellOf(lead.Position.X), GameMap.CellOf(lead.Position.Y));
        var r = RigStand.ToIntFloor();
        var spots = new List<(int X, int Y)>();
        for (var y = cy - r; y <= cy + r; y++)
            for (var x = cx - r; x <= cx + r; x++)
                if (m.Map.IsWalkable(x, y, lead.Domain) && (GameMap.CellCenter(x, y) - rig.Position).Length <= RigStand) spots.Add((x, y));
        foreach (var s in spots.OrderBy(s => (GameMap.CellCenter(s.X, s.Y) - lead.Position).LengthSquared).Take(6))
            if (Pathfinding.FindPath(m.Map, from, s, lead.Domain) != null) return GameMap.CellCenter(s.X, s.Y);
        return null;
    }

    /// <summary>The rig is a wreck: one engineer to restore it, if this factory makes one that can.</summary>
    private UnitCatalog.SpawnParams? RigEngineer(MatchWorld m, List<Unit> mine, List<UnitCatalog.SpawnParams> options) =>
        RigOf(m) is { Building.Wrecked: true } rig && mine.Count(u => u.Building == null && u.Damage.Raw > 0) >= RigFrom
            && options.FirstOrDefault(p => p.Engineer && !p.RepairsStructures) is { } eng
            && !m.Units.Units.Any(e => Enemy(e) && e.Building == null && e.Damage.Raw > 0 && (e.Position - rig.Position).Length <= RigFight)
            && !mine.Any(u => u.TypeId == eng.Id || u.Building?.Queue.Contains(eng.Id) == true) ? eng : null;
}
