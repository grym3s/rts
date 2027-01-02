using Rts.Sim.Core;
using Rts.Sim.Production;
using Rts.Sim.Setup;
using Rts.Sim.Units;
using Rts.Sim.World;

namespace Rts.Sim.Ai;

/// <summary>A turtle's last push (AiBrain, partial): once its enemies are drained, walls are worth more as tanks.
/// It judges that by what stands on the map, never by a rival's bank balance. Integer maths and store order only.</summary>
public sealed partial class AiBrain
{
    /// <summary>Turrets it keeps against a raid: the ones nearest its way out.</summary>
    private const int KeepTurrets = 3;
    /// <summary>Below this it is short of money for tanks.</summary>
    private const int ShortOfCash = 1000;
    /// <summary>A rival army worth no more than this (credits) is as good as gone.</summary>
    private const int SpentArmy = 3000;

    /// <summary>It has sold its walls: it builds no new ones.</summary>
    private bool _sold;

    /// <summary>Sells all but the last few turrets once every rival is drained, nobody attacks and it needs the
    /// money. All at once, so that the tanks they pay for leave together.</summary>
    private void SellWalls(int tick, MatchWorld m, List<Unit> mine, FixVec2 home, bool attacked, bool oreGone, int credits, List<Command> cmds)
    {
        if (Plan is not { SellsWalls: true } || attacked || credits >= ShortOfCash) return;
        if (!mine.Any(u => u.Building is { Working: true } b && b.Id == Plan.Favoured)) return;
        var turrets = mine.Where(u => ProductionSystem.CanSell(u, Faction) && m.BuildingsCatalog.Get(u.Building!.Id).Category == "defense").ToList();
        if (turrets.Count <= KeepTurrets || !RivalsDrained(m, oreGone)) return;
        var front = WayOut(m, home);
        foreach (var t in turrets.OrderBy(u => (u.Position - front).LengthSquared).Skip(KeepTurrets))
            cmds.Add(new SellCommand(tick, Faction, t.Id));
        _sold = true;
    }

    /// <summary>No rival has an army worth the name, nor ore coming in (none left, or nobody or nowhere to bring it).</summary>
    private bool RivalsDrained(MatchWorld m, bool oreGone)
    {
        var army = 0;
        var (trucks, refineries) = (new HashSet<int>(), new HashSet<int>());
        foreach (var u in m.Units.Units)
        {
            if (!Enemy(u) || u.TypeId == null) continue;
            if (u.Building is { } b) { if (m.UnitsCatalog.IsRefinery(b.Id)) refineries.Add(u.Faction); }
            else if (u.Harvest) trucks.Add(u.Faction);
            else if (u.Damage.Raw > 0 && u.CarrierId == EntityId.None) army += m.UnitsCatalog.Get(u.TypeId).Cost;
        }
        trucks.IntersectWith(refineries);
        return army <= SpentArmy && (oreGone || trucks.Count == 0);
    }
}
