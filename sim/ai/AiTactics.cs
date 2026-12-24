using Rts.Sim.Core;
using Rts.Sim.Navigation;
using Rts.Sim.Production;
using Rts.Sim.Setup;
using Rts.Sim.Transport;
using Rts.Sim.Units;
using Rts.Sim.World;

namespace Rts.Sim.Ai;

/// <summary>What a computer side does because of its plan or because of what it faces: breaking a
/// wall of turrets, answering a navy, sending its own fleet and air raids, and playing a fortress
/// (bunker crews, sorties, a late finishing push). Integer maths and store order only.</summary>
public sealed partial class AiBrain
{
    /// <summary>Armed enemy buildings from which a side turns to siege weapons.</summary>
    private const int SiegeTurrets = 5;
    /// <summary>Siege units gathered before a wave goes at such a wall (or this many of anything).</summary>
    private const int SiegeWave = 6, SiegeCrowd = 40;
    /// <summary>Enemy ships from which a side turns its money to what can sink them. Lower and one
    /// shipyard is enough to be buried by the rival's best units (navy then won 1 in 3).</summary>
    private const int NavyShips = 6;
    private const int CoastGuns = 1, Carriers = 1, SortiePool = 15, SortieParty = 5;
    /// <summary>With this much in the bank a side trains anything, whatever its focus.</summary>
    private const int FreeSpending = 3000;
    /// <summary>Dearest infantry worth sitting in a bunker, and dearest worth throwing away on a sortie.</summary>
    private const int CrewCost = 300, SortieCost = 100;
    private const int LateTicks = 9 * 60 * SimWorld.TicksPerSecond;

    private int _attacked, _fleetWaves, _airWaves;

    /// <summary>Everything this brain remembers that decides its commands, for the world hash.</summary>
    internal ulong Memory => (ulong)(uint)(Faction * 1000 + Waves + 100_000 * (Array.IndexOf(AiPlan.Of(Faction), Plan) + 1))
        ^ ((ulong)(uint)Math.Min(_attacked, 255) << 32) ^ ((ulong)(uint)_fleetWaves << 40) ^ ((ulong)(uint)_airWaves << 52);

    /// <summary>What the side's money and waves are bent toward right now.</summary>
    private readonly record struct Aim(bool Late, bool Siege, bool Ships, bool Planes);

    private Aim Focus(int tick, MatchWorld m, FixVec2 home, bool oreGone)
    {
        var rival = Target(m, home)?.Faction ?? -1;
        int turrets = 0, ships = 0, planes = 0;
        foreach (var u in m.Units.Units)
        {
            if (!Enemy(u)) continue;
            if (u.Building != null) { if (u.Faction == rival && u.Damage.Raw > 0) turrets++; }
            else if (u.Domain == MoveDomain.Naval) ships++;
            else if (u.Domain == MoveDomain.Air && u.Damage.Raw > 0) planes++;
        }
        var patient = Plan is { LatePush: > 0 };
        return new(patient && tick >= LateTicks && !oreGone, !patient && turrets >= SiegeTurrets, ships >= NavyShips, planes > 0);
    }

    private bool Enemy(Unit u) => u.Faction != Faction && u.Faction != Factions.Neutral && u.Hp.Raw > 0;

    /// <summary>Building sites at once: two when rich; a fortress gets there sooner and goes to three.</summary>
    private int Sites(int credits) => Plan is { Fortress: true }
        ? credits >= 2 * TwoSitesCredits ? 3 : credits >= FreeSpending ? 2 : 1
        : credits >= TwoSitesCredits ? 2 : 1;

    /// <summary>Cuts what a building may train down to what the focus needs. False: train nothing, it is saving.</summary>
    private bool Narrow(MatchWorld m, List<Unit> mine, Unit factory, List<UnitCatalog.SpawnParams> options,
        List<UnitCatalog.SpawnParams> army, Aim aim, int credits, int spare)
    {
        int Have(UnitCatalog.SpawnParams p) => mine.Count(u => u.TypeId == p.Id && u.Inside == EntityId.None);
        if (Plan is { FleetWave: > 0 } && options.FirstOrDefault(p => p.Ability is { IsCarrier: true }) is { } carrier
            && Have(carrier) < Carriers && mine.Count(u => u.Domain == MoveDomain.Naval && u.Building == null) >= 4)
        {
            if (carrier.Cost + spare > credits) return false;
            army.RemoveAll(p => p.Id != carrier.Id);
            return true;
        }
        if (credits >= FreeSpending) return true;
        if (aim.Late) // everything into the finishing push, bar aircraft and a handful for sorties
            army.RemoveAll(p => p.Armor != ArmorClass.Heavy && m.BuildingsCatalog.Get(factory.Building!.Id).Category != "air"
                && !(p.Cost <= SortieCost && Have(p) < SortiePool));
        if (aim.Siege)
        {
            if (army.Any(Breaks)) army.RemoveAll(p => !Breaks(p) && !(p.Damage.Raw == 0 && p.MarkRadius.Raw > 0));
            else army.RemoveAll(p => credits < p.Cost + spare + 1000); // the money goes to what gets through
        }
        else if (aim.Ships && Plan is { FleetWave: 0 } && options.Any(SinksShips)
            && mine.Count(u => u.Building == null && u.Damage.Raw > 0 && !u.Harvest) >= 6)
        {
            if (army.Any(SinksShips)) army.RemoveAll(p => !SinksShips(p) && !(p.Damage.Raw == 0 && p.Domain == MoveDomain.Air && Have(p) < 2)); // and a pair of eyes
            else army.RemoveAll(p => credits < p.Cost + spare + 1000);
        }
        return true;
    }

    /// <summary>How many of a unit it wants for each one of an ordinary type.</summary>
    private int Share(UnitCatalog.SpawnParams p, Aim aim) =>
        (p.Armor == ArmorClass.Heavy ? Plan?.HeavyShare ?? 1 : 1) * (aim.Siege && Breaks(p) ? 6 : 1)
        * (aim.Planes && Plan is { FleetWave: > 0 } && p.Domain == MoveDomain.Naval && p.Targets == TargetMask.Air ? 4 : 1);

    /// <summary>What gets through a wall of turrets: guns that outrange them and strike aircraft.</summary>
    private static bool Breaks(UnitCatalog.SpawnParams p) =>
        p.Range >= Fix64.FromInt(14) || (p.Domain == MoveDomain.Air && (p.Targets & TargetMask.Ground) != 0 && p.Damage.Raw > 0);

    private static bool SinksShips(UnitCatalog.SpawnParams p) =>
        p.Damage.Raw > 0 && (p.Targets & TargetMask.Sea) != 0 && p.Domain != MoveDomain.Naval;

    /// <summary>Whether the gathered army should go now.</summary>
    private bool WaveReady(MatchWorld m, List<Unit> mine, List<Unit> soldiers, FixVec2 rally, int gathered, Aim aim)
    {
        if (aim.Late)
        {
            // a minute from its shot the army waits and goes in behind it (section 6)
            var gun = mine.FirstOrDefault(u => u.Ability.IsSuperweapon && u.Building is { ConstructionRemaining: 0 });
            return (gun == null || gun.ChargeLeft > 60 * SimWorld.TicksPerSecond)
                && soldiers.Count(u => u.Armor == ArmorClass.Heavy && (u.Position - rally).Length <= Fix64.FromInt(8)) >= Plan!.LatePush;
        }
        if (gathered < WaveSize) return false;
        return !aim.Siege || gathered >= SiegeCrowd
            || soldiers.Count(u => Breaks(m.UnitsCatalog.Get(u.TypeId!)) && (u.Position - rally).Length <= Fix64.FromInt(10)) >= SiegeWave;
    }

    /// <summary>Cheap infantry near a bunker with room gets in; when the side is broke they all come out for the last push.</summary>
    private void CrewBunkers(int tick, MatchWorld m, List<Unit> mine, List<Unit> soldiers, bool broke, List<Command> cmds)
    {
        foreach (var h in mine)
        {
            if (!h.Ability.Garrison || h.Building is not { ConstructionRemaining: 0 }) continue;
            var used = TransportSystem.Used(h, m.Units);
            if (broke)
            {
                if (used > 0) cmds.Add(new UnloadCommand(tick, Faction, h.Id));
                continue;
            }
            var room = h.Ability.Capacity - used - soldiers.Count(u => u.BoardTarget == h.Id);
            if (room <= 0) continue;
            var crew = soldiers.Where(u => u.Armor == ArmorClass.Infantry && u.Damage.Raw > 0 && m.UnitsCatalog.Get(u.TypeId!).Cost <= CrewCost
                    && u.BoardTarget == EntityId.None && u.TargetId == EntityId.None && !u.AttackMoving && (u.Position - h.Position).Length <= Fix64.FromInt(30))
                .OrderBy(u => m.UnitsCatalog.Get(u.TypeId!).Cost).Take(room).ToList();
            if (crew.Count > 0) cmds.Add(new LoadCommand(tick, Faction, crew.Select(u => u.Id).ToArray(), h.Id));
            soldiers.RemoveAll(crew.Contains);
        }
        soldiers.RemoveAll(u => u.BoardTarget != EntityId.None);
    }

    /// <summary>Guns that outrange the turrets and have set up within reach of the base get rushed by the cheapest infantry there is.</summary>
    private void Sortie(int tick, MatchWorld m, List<Unit> mine, FixVec2 home, List<Unit> soldiers, List<Command> cmds)
    {
        var cheap = soldiers.Where(u => u.Armor == ArmorClass.Infantry && m.UnitsCatalog.Get(u.TypeId!).Cost <= SortieCost
            && (u.Position - home).Length <= HomeOre).ToList();
        foreach (var g in m.Units.Units)
        {
            if (!Enemy(g) || g.Building != null || g.Range <= g.Sight || g.Damage.Raw <= 0 || g.Domain == MoveDomain.Air) continue;
            if (!mine.Any(b => b.Building != null && (b.Position - g.Position).Length <= g.Range + Fix64.FromInt(3))) continue;
            var need = SortieParty - cheap.RemoveAll(u => u.TargetId == g.Id && soldiers.Remove(u));
            var party = cheap.OrderBy(u => (u.Position - g.Position).LengthSquared).Take(Math.Max(0, need)).ToList();
            if (party.Count > 0) cmds.Add(new AttackCommand(tick, Faction, party.Select(u => u.Id).ToArray(), g.Id, false));
            soldiers.RemoveAll(party.Contains);
            cheap.RemoveAll(party.Contains);
        }
    }

    /// <summary>Takes the ships out of the army. They guard the coast by their yard and, at strength,
    /// sail to the water nearest the enemy's nearest building.</summary>
    private void Fleet(int tick, MatchWorld m, List<Unit> soldiers, List<Command> cmds)
    {
        var fleet = soldiers.Where(u => u.Domain == MoveDomain.Naval).ToList();
        if (fleet.Count == 0) return;
        soldiers.RemoveAll(fleet.Contains);
        var idle = fleet.Where(u => Idle(m, u)).ToList();
        if (idle.Count < Math.Clamp((Plan?.FleetWave ?? 0) + _fleetWaves, 4, 12) || Target(m, idle[0].Position) is not { } t) return;
        if (WaterNear(m, t.Position, idle[0].Position) is not { } sea) return;
        if ((sea - idle[0].Position).Length <= Fix64.FromInt(3)) return; // there already: the long guns are at work
        cmds.Add(new AttackMoveCommand(tick, Faction, idle.Select(u => u.Id).ToArray(), sea, false));
        _fleetWaves++;
    }

    private static bool Idle(MatchWorld m, Unit u) => !m.Orders.ContainsKey(u.Id) && u.TargetId == EntityId.None && !u.Guarding;

    /// <summary>Open water nearest `at` that a ship at `from` can reach, within 40 cells.</summary>
    private static FixVec2? WaterNear(MatchWorld m, FixVec2 at, FixVec2 from)
    {
        var start = (GameMap.CellOf(from.X), GameMap.CellOf(from.Y));
        var (cx, cy) = (GameMap.CellOf(at.X), GameMap.CellOf(at.Y));
        for (var r = 4; r <= 40; r += 2)
        {
            (int X, int Y)? best = null;
            var bestD = Fix64.Zero;
            for (var dy = -r; dy <= r; dy += 2)
                for (var dx = -r; dx <= r; dx += 2)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) < r - 1) continue;
                    var (x, y) = (cx + dx, cy + dy);
                    if (x < 3 || y < 3 || x >= m.Map.Width - 3 || y >= m.Map.Height - 3 || !m.Map.AllTerrain(x - 2, y - 2, 5, 5, Terrain.Water)) continue;
                    var d = (GameMap.CellCenter(x, y) - from).LengthSquared;
                    if (best == null || d < bestD) { best = (x, y); bestD = d; }
                }
            if (best is { } b && Pathfinding.FindPath(m.Map, start, b, MoveDomain.Naval) != null) return GameMap.CellCenter(b.X, b.Y);
        }
        return null;
    }

    /// <summary>Takes an air plan's strike aircraft out of the army. They gather over the base and raid
    /// the building with the least anti-air around it: refineries first, then power, then factories.</summary>
    private void Wing(int tick, MatchWorld m, FixVec2 home, List<Unit> soldiers, List<Command> cmds)
    {
        if (Plan is not { AirWave: > 0 } plan) return;
        var wing = soldiers.Where(u => u.Domain == MoveDomain.Air).ToList();
        soldiers.RemoveAll(wing.Contains);
        var idle = wing.Where(u => Idle(m, u)).ToList();
        var away = idle.Where(u => (u.Position - home).Length > Fix64.FromInt(8)).Select(u => u.Id).ToArray();
        if (away.Length > 0) cmds.Add(new MoveCommand(tick, Faction, away, home, false));
        var ready = idle.Where(u => (u.Position - home).Length <= Fix64.FromInt(12)).ToList();
        if (ready.Count < Math.Min(20, plan.AirWave + 2 * _airWaves)) return;

        var flak = m.Units.Units.Where(e => Enemy(e) && e.Damage.Raw > 0 && (e.Targets & TargetMask.Air) != 0).ToList();
        Unit? best = null;
        var bestScore = 0;
        foreach (var e in m.Units.Units)
        {
            if (e.Building == null || !Enemy(e)) continue;
            var worth = m.BuildingsCatalog.Get(e.Building.Id).Category switch { "economy" => 60, "power" => 40, "production" => 30, _ => 0 };
            var score = 40 * flak.Count(g => (g.Position - e.Position).Length <= g.Range + Fix64.FromInt(3))
                + (e.Position - home).Length.ToIntFloor() / 4 - worth;
            if (best == null || score < bestScore) { best = e; bestScore = score; }
        }
        if (best == null) return;
        cmds.Add(new AttackMoveCommand(tick, Faction, ready.Select(u => u.Id).ToArray(), best.Position, false));
        _airWaves++;
    }

    /// <summary>A fortress puts a turret beside each outpost yard that has none: which one, and where.</summary>
    private (string Gun, FixVec2 At)? OutpostGuard(MatchWorld m, List<Unit> mine, FixVec2 home)
    {
        if (Plan is not { Fortress: true } plan) return null;
        string? gun = null;
        foreach (var id in new[] { "hegemony-cannon-tower", "hegemony-bunker" })
            if (gun == null && plan.BuildOrder.Contains(id) && ProductionRules.PrereqSatisfied(m.BuildingsCatalog, id, req => mine.Any(u => u.Building?.Id == req))) gun = id;
        if (gun == null) return null;
        foreach (var y in mine)
            if (y.Building is { ConstructionRemaining: 0 } b && m.BuildingsCatalog.Get(b.Id).Category == "construction-yard" && (y.Position - home).Length > Fix64.FromInt(24)
                && !mine.Any(u => u.Building != null && m.BuildingsCatalog.Get(u.Building.Id).Category == "defense" && (u.Position - y.Position).Length <= Fix64.FromInt(20)))
                return (gun, y.Position);
        return null;
    }

    /// <summary>Against a navy: a yard of its own (the gun needs one), then a coastal gun that outranges the ships.</summary>
    private string? CoastBuilding(MatchWorld m, List<Unit> mine)
    {
        if (Plan is null or { FleetWave: > 0 } || mine.Count(u => u.Building != null && m.UnitsCatalog.IsRefinery(u.Building.Id)) < 2) return null;
        if (!m.Units.Units.Any(u => Enemy(u) && (u.Building is { } b ? m.BuildingsCatalog.Get(b.Id).Category == "naval" : u.Domain == MoveDomain.Naval))) return null;
        var gun = m.BuildingsCatalog.All.FirstOrDefault(b => b.Faction == Faction && b.Category == "defense" && b.Gun is { } g && (g.Targets & TargetMask.Sea) != 0);
        if (gun?.Prereq == null || mine.Count(u => u.Building?.Id == gun.Id) >= CoastGuns) return null;
        var want = mine.Any(u => u.Building?.Id == gun.Prereq) ? gun : m.BuildingsCatalog.Get(gun.Prereq);
        return want.Power < 0 && m.Power.Net(Faction) + want.Power < 0
            ? Plan.BuildOrder.FirstOrDefault(o => m.BuildingsCatalog.Get(o).Power > 0) : want.Id;
    }
}
