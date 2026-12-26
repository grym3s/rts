using Rts.Sim.Combat;
using Rts.Sim.Core;
using Rts.Sim.Navigation;
using Rts.Sim.Production;
using Rts.Sim.Setup;
using Rts.Sim.Transport;
using Rts.Sim.Units;
using Rts.Sim.World;

namespace Rts.Sim.Ai;

/// <summary>What a computer side does because of its plan or because of what it faces: breaking a
/// wall of turrets, answering a navy or massed aircraft, sending its own fleet and air raids, and playing a fortress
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
    private const int CoastGuns = 2, Lookouts = 2, Carriers = 1, SortiePool = 15, SortieParty = 5;
    /// <summary>Strike aircraft from which a side adds anti-air turrets, and how many at most.</summary>
    private const int RaidStart = 3, FlakTurrets = 2;
    /// <summary>Aircraft are massed when they make up this share (percent) of the enemy's army by cost: an
    /// air plan runs near 60, the others at 20 to 35. Counting planes alone, a few helicopters set
    /// Ascendant to massing Skywards and it beat Hegemony 46 to 2. FlakPer100 is
    /// how many mobile anti-air units a side then wants per 100 strike aircraft: at 40 the aircraft
    /// still beat Ascendant two to one, at 120 an air plan stops working.</summary>
    private const int MassedShare = 50, FlakPer100 = 80;
    /// <summary>Enemy snipers (infantry that shoots at least SniperRange) from which a side stops
    /// training the foot soldiers they are worth using on: those that cost DearFoot and die to one shot.</summary>
    private const int Snipers = 3, DearFoot = 300, OneShotHp = 75;
    private static readonly Fix64 SniperRange = Fix64.FromInt(12);
    /// <summary>Against a wall: with EscortFrom siege units and EscortStart enemy aircraft it wants an
    /// anti-air unit per armed enemy aircraft; and it keeps this many saboteurs.</summary>
    private const int EscortStart = 3, EscortFrom = 4, Saboteurs = 2;
    /// <summary>Saboteurs wait hidden SpyStand short of the target and go in once SpyParty of the army are within SpyReach of it.</summary>
    private const int SpyParty = 6, SpyStand = 28;
    private static readonly Fix64 SpyReach = Fix64.FromInt(26);
    /// <summary>Against a carrier, for a plan with Flak: flak units per 100 raiders, and the most flak turrets.</summary>
    private const int CarrierFlakPer100 = 50, CarrierFlakTurrets = 5;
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
    private readonly record struct Aim(bool Late, bool Siege, bool Ships, bool Planes, int Raiders, bool Massed, bool Sniped, bool Stalked, int Flyers, bool Carrier);

    private Aim Focus(int tick, MatchWorld m, FixVec2 home, bool oreGone)
    {
        var rival = Target(m, home)?.Faction ?? -1;
        int turrets = 0, ships = 0, planes = 0, raiders = 0, flyers = 0, carriers = 0; // raiders: aircraft that hit the ground; flyers: any armed aircraft
        long army = 0, air = 0;
        var snipers = 0;
        var hidden = false;
        foreach (var u in m.Units.Units)
        {
            if (!Enemy(u)) continue;
            if (u.Building == null && u.Damage.Raw > 0 && u.CarrierId == EntityId.None && u.TypeId != null)
            {
                var cost = m.UnitsCatalog.Get(u.TypeId).Cost;
                army += cost;
                if (u.Domain == MoveDomain.Air) air += cost;
                if (u.Armor == ArmorClass.Infantry && u.Range >= SniperRange)
                {
                    snipers++;
                    hidden |= u.Ability.Stealth;
                }
            }
            if (u.Domain == MoveDomain.Air && u.Damage.Raw > 0) flyers++;
            if (u.Building != null) { if (u.Faction == rival && u.Damage.Raw > 0) turrets++; }
            else if (u.Domain == MoveDomain.Naval)
            {
                ships++;
                if (u.Ability.IsCarrier) carriers++;
            }
            else if (u.Domain == MoveDomain.Air && u.Damage.Raw > 0)
            {
                planes++;
                if ((u.Targets & TargetMask.Ground) != 0) raiders++;
            }
        }
        var patient = Plan is { LatePush: > 0 };
        return new(patient && tick >= LateTicks && !oreGone, !patient && turrets >= SiegeTurrets, ships >= NavyShips, planes > 0, raiders,
            raiders >= RaidStart && air * 100 >= army * MassedShare,
            snipers >= Snipers, snipers >= Snipers && hidden, flyers, carriers > 0);
    }

    private bool Enemy(Unit u) => u.Faction != Faction && u.Faction != Factions.Neutral && u.Hp.Raw > 0;

    /// <summary>Building sites at once.</summary>
    private static int Sites(int credits) => credits >= ManySitesCredits ? ManySites : 1;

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
        if (aim.Massed && army.Any(HitsAircraft)
            && AntiAir(mine) * 100 < aim.Raiders * FlakPer100)
        {
            army.RemoveAll(p => !HitsAircraft(p));
            return true;
        }
        // its anti-air stays: without it the enemy's aircraft win instead
        if (aim.Sniped && mine.Any(u => u.Building is { ConstructionRemaining: 0 } b && b.Id != factory.Building!.Id
                && m.UnitsCatalog.All.Any(p => p.BuiltFrom == b.Id && p.Armor != ArmorClass.Infantry && p.Damage.Raw > 0)))
            army.RemoveAll(p => p.Armor == ArmorClass.Infantry && p.Cost >= DearFoot && p.Hp <= Fix64.FromInt(OneShotHp) && p.Range < SniperRange && !HitsAircraft(p));
        if (credits >= FreeSpending) return true;
        if (aim.Late) // everything into the finishing push, bar aircraft and a handful for sorties
            army.RemoveAll(p => p.Armor != ArmorClass.Heavy && m.BuildingsCatalog.Get(factory.Building!.Id).Category != "air"
                && !(p.Cost <= SortieCost && Have(p) < SortiePool));
        if (aim.Siege)
        {
            if (Plan is { Escort: true } && aim.Flyers >= EscortStart && army.Any(HitsAircraft) && AntiAir(mine) < aim.Flyers
                && mine.Count(u => u.Building == null && u.TypeId != null && Breaks(m.UnitsCatalog.Get(u.TypeId))) >= EscortFrom)
                army.RemoveAll(p => !HitsAircraft(p));
            else if (army.Any(Breaks)) army.RemoveAll(p => !Breaks(p) && !(p.Damage.Raw == 0 && p.MarkRadius.Raw > 0));
            else army.RemoveAll(p => credits < p.Cost + spare + 1000); // the money goes to what gets through
        }
        else if (aim.Carrier && Plan is { Flak: true } && aim.Raiders >= RaidStart && army.Any(Flak) && AntiAir(mine) * 100 < aim.Raiders * CarrierFlakPer100)
            army.RemoveAll(p => !Flak(p));
        else if (aim.Ships && Plan is { FleetWave: 0 } && options.Any(SinksShips)
            && mine.Count(u => u.Building == null && u.Damage.Raw > 0 && !u.Harvest) >= 6)
        {
            if (army.Any(SinksShips)) army.RemoveAll(p => !SinksShips(p) && !(p.Damage.Raw == 0 && p.Domain == MoveDomain.Air && Have(p) < 2)); // and a pair of eyes
            else army.RemoveAll(p => credits < p.Cost + spare + 1000);
        }
        return true;
    }

    /// <summary>Against hidden snipers: the cheapest detector this factory makes, if the side has none on the move.</summary>
    private static UnitCatalog.SpawnParams? Spotter(List<Unit> mine, List<UnitCatalog.SpawnParams> options, Aim aim) =>
        aim.Stalked && !mine.Any(u => u.Building == null && u.Ability.DetectRadius.Raw > 0)
            ? options.Where(p => p.Ability is { DetectRadius.Raw: > 0 } && p.Domain != MoveDomain.Naval).OrderBy(p => p.Cost).FirstOrDefault() : null;

    /// <summary>How many of a unit it wants for each one of an ordinary type.</summary>
    private int Share(UnitCatalog.SpawnParams p, Aim aim) =>
        (p.Armor == ArmorClass.Heavy ? Plan?.HeavyShare ?? 1 : 1) * (aim.Siege && Breaks(p) ? 6 : 1)
        * (aim.Planes && Plan is { FleetWave: > 0 } && p.Domain == MoveDomain.Naval && p.Targets == TargetMask.Air ? 4 : 1);

    private static int AntiAir(List<Unit> mine) =>
        mine.Count(u => u.Building == null && u.Domain != MoveDomain.Naval && u.Damage.Raw > 0 && (u.Targets & TargetMask.Air) != 0);

    /// <summary>What gets through a wall of turrets: guns that outrange them and hurt buildings (not a
    /// sniper's rifle) and strike aircraft.</summary>
    private static bool Breaks(UnitCatalog.SpawnParams p) =>
        (p.Range >= Fix64.FromInt(14) && DamageMatrix.Get(p.DamageType, ArmorClass.Structure) > Fix64.Half) || (p.Domain == MoveDomain.Air && (p.Targets & TargetMask.Ground) != 0 && p.Damage.Raw > 0);

    /// <summary>Anti-air that can also fight on the ground. Units that hit nothing but aircraft are left out:
    /// buying those in number lost Hegemony its ground war (2 wins in 23 against Ascendant); it relies on turrets.</summary>
    private static bool HitsAircraft(UnitCatalog.SpawnParams p) =>
        p.Damage.Raw > 0 && (p.Targets & TargetMask.Air) != 0 && (p.Targets & TargetMask.Ground) != 0 && p.Domain != MoveDomain.Naval;

    private static bool Flak(UnitCatalog.SpawnParams p) =>
        p.Damage.Raw > 0 && (p.Targets & TargetMask.Air) != 0 && p.Domain != MoveDomain.Naval;

    private static bool SinksShips(UnitCatalog.SpawnParams p) =>
        p.Damage.Raw > 0 && (p.Targets & TargetMask.Sea) != 0 && p.Domain != MoveDomain.Naval;

    /// <summary>What spots ships for the coastal gun, which shoots much further than it sees: the
    /// cheapest unarmed scout aircraft, else the cheapest hidden vessel (Hegemony's Pike).</summary>
    private UnitCatalog.SpawnParams? LookoutKind(MatchWorld m) =>
        m.UnitsCatalog.All.Where(p => p.Faction == Faction && p.Cost > 0 && p.Damage.Raw == 0 && p.Domain == MoveDomain.Air && p.Sight >= Fix64.FromInt(12)).OrderBy(p => p.Cost).FirstOrDefault()
        ?? m.UnitsCatalog.All.Where(p => p.Faction == Faction && p.Cost > 0 && p.Domain == MoveDomain.Naval && p.Ability is { Stealth: true }).OrderBy(p => p.Cost).FirstOrDefault();

    private static Unit? CoastGun(List<Unit> mine) =>
        mine.FirstOrDefault(u => u.Building is { ConstructionRemaining: 0 } && u.Damage.Raw > 0 && (u.Targets & TargetMask.Sea) != 0);

    private bool EnemyShip(Unit u) => Enemy(u) && u.Building == null && u.Domain == MoveDomain.Naval;

    /// <summary>With a coastal gun and enemy ships about: a lookout, if this factory makes it and the side has too few.</summary>
    private UnitCatalog.SpawnParams? Lookout(MatchWorld m, List<Unit> mine, List<UnitCatalog.SpawnParams> options)
    {
        if (CoastGun(mine) == null || !m.Units.Units.Any(EnemyShip) || LookoutKind(m) is not { } kind) return null;
        return mine.Count(u => u.TypeId == kind.Id) + mine.Sum(u => u.Building?.Queue.Count(q => q == kind.Id) ?? 0) >= Lookouts ? null : options.FirstOrDefault(p => p.Id == kind.Id);
    }

    /// <summary>Takes the lookouts out of the army. Each keeps one of the ships nearest the coastal gun and in
    /// its reach (a carrier counts as 12 nearer) just inside its sight, and waits by the gun when there is none.</summary>
    private void Watch(int tick, MatchWorld m, List<Unit> mine, List<Unit> soldiers, List<Command> cmds)
    {
        if (CoastGun(mine) is not { } gun || !m.Units.Units.Any(EnemyShip) || LookoutKind(m) is not { } kind) return;
        var eyes = mine.Where(u => u.Building == null && u.TypeId == kind.Id).Take(Lookouts).ToList();
        soldiers.RemoveAll(eyes.Contains);
        var ships = m.Units.Units.Where(e => EnemyShip(e) && (e.Position - gun.Position).Length <= gun.Range)
            .OrderBy(e => (e.Position - gun.Position).Length - (e.Ability.IsCarrier ? Fix64.FromInt(12) : Fix64.Zero)).ToList();
        for (var i = 0; i < eyes.Count; i++)
        {
            var post = ships.Count == 0 ? gun.Position
                : Toward(ships[Math.Min(i, ships.Count - 1)].Position, gun.Position, eyes[i].Sight.ToIntFloor() - 1);
            if ((eyes[i].Position - post).Length > Fix64.FromInt(3)) cmds.Add(new MoveCommand(tick, Faction, new[] { eyes[i].Id }, post, false));
        }
    }

    /// <summary>Against a wall: a saboteur (Operative), if this factory makes one and the side has too few.</summary>
    private static UnitCatalog.SpawnParams? Saboteur(List<Unit> mine, List<UnitCatalog.SpawnParams> options, Aim aim) =>
        aim.Siege && options.FirstOrDefault(p => p.Ability is { Sabotages: true }) is { } spy
            && mine.Count(u => u.Ability.Sabotages) + mine.Sum(u => u.Building?.Queue.Count(q => q == spy.Id) ?? 0) < Saboteurs ? spy : null;

    /// <summary>Saboteurs follow the army hidden, wait outside the base and slip in when the fight starts.
    /// First choice is a power plant the enemy can't spare: without power every turret stops. Else the
    /// nearest plant or turret.</summary>
    private void Spies(int tick, MatchWorld m, List<Unit> mine, FixVec2 home, List<Unit> soldiers, List<Command> cmds)
    {
        var spies = mine.Where(u => u.Ability.Sabotages).ToList();
        if (spies.Count == 0 || Target(m, home) is not { } goal) return;
        var fighting = soldiers.Count(u => (u.Position - goal.Position).Length <= SpyReach) >= SpyParty;
        var marching = soldiers.Count(u => u.AttackMoving) >= SpyParty;
        var taken = spies.Select(u => u.CaptureTarget).ToHashSet();
        foreach (var s in spies)
        {
            if (s.CaptureTarget != EntityId.None) continue;
            if (fighting)
            {
                int Power(Unit e) => m.BuildingsCatalog.Get(e.Building!.Id).Power;
                var way = m.Units.Units.Where(e => e.Building is { ConstructionRemaining: 0 } && e.Faction == goal.Faction && e.Hp.Raw > 0
                        && !e.IsSabotaged(tick) && !taken.Contains(e.Id) && (Power(e) > 0 || (e.Damage.Raw > 0 && e.Range > Fix64.FromInt(8))))
                    .OrderBy(e => Power(e) > m.Power.Net(goal.Faction) ? 0 : 1).ThenBy(e => (e.Position - s.Position).LengthSquared).FirstOrDefault();
                if (way == null) continue;
                cmds.Add(new CaptureCommand(tick, Faction, new[] { s.Id }, way.Id));
                taken.Add(way.Id);
            }
            else if (marching && !m.Orders.ContainsKey(s.Id) && (s.Position - goal.Position).Length > Fix64.FromInt(SpyStand + 4))
                cmds.Add(new MoveCommand(tick, Faction, new[] { s.Id }, Toward(goal.Position, s.Position, SpyStand), false));
        }
    }

    /// <summary>Fewest units in a finishing push.</summary>
    private const int PushParty = 10;

    /// <summary>Its army is worth at least LatePush percent of the rival's army and ground turrets.</summary>
    private bool Upper(MatchWorld m, List<Unit> soldiers)
    {
        long own = 0, foe = 0;
        foreach (var u in soldiers) own += m.UnitsCatalog.Get(u.TypeId!).Cost;
        var rival = Target(m, soldiers[0].Position)?.Faction ?? -1;
        foreach (var u in m.Units.Units)
        {
            if (u.Faction != rival || u.Hp.Raw <= 0 || u.TypeId == null || u.Damage.Raw <= 0 || u.CarrierId != EntityId.None) continue;
            if (u.Building == null) foe += m.UnitsCatalog.Get(u.TypeId).Cost;
            else if ((u.Targets & TargetMask.Ground) != 0) foe += m.BuildingsCatalog.Get(u.Building.Id).Cost;
        }
        return own * 100 >= foe * Plan!.LatePush;
    }

    /// <summary>Whether the gathered army should go now.</summary>
    private bool WaveReady(MatchWorld m, List<Unit> mine, List<Unit> soldiers, FixVec2 rally, int gathered, Aim aim)
    {
        if (aim.Late) return soldiers.Count(u => (u.Position - rally).Length <= Fix64.FromInt(12)) >= PushParty && Upper(m, soldiers);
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

    private const int OutpostTurrets = 2;

    /// <summary>Siege guns that shoot further than they see (Rift Lance): they fire at whatever a friend sees.</summary>
    private static bool Blind(MatchWorld m, Unit u) =>
        u.Building == null && u.TypeId != null && u.Range > u.Sight && u.Domain != MoveDomain.Naval && Breaks(m.UnitsCatalog.Get(u.TypeId));

    /// <summary>An unarmed scout aircraft without a Marking aura (the Eye; the Spotter Drone goes with its army anyway).</summary>
    private static bool Scouting(Unit u) =>
        u.Building == null && u.Domain == MoveDomain.Air && u.Damage.Raw == 0 && u.MarkRadius.Raw == 0 && u.Sight >= ScoutSight && !u.Harvest && !u.Ability.IsCarrier;

    private static readonly Fix64 ScoutSight = Fix64.FromInt(12);
    private static readonly Fix64 WallReach = Fix64.FromInt(30);
    private const int SiegeScoutFrom = 3;

    /// <summary>Against a wall, with siege guns: one scout, if this factory makes it. Without it Rift Lances
    /// walk into the turrets before they see them.</summary>
    private static UnitCatalog.SpawnParams? SiegeScout(MatchWorld m, List<Unit> mine, List<UnitCatalog.SpawnParams> options, Aim aim) =>
        aim.Siege && mine.Count(u => Blind(m, u)) >= SiegeScoutFrom
            && options.FirstOrDefault(p => p.Domain == MoveDomain.Air && p.Damage.Raw == 0 && p.MarkRadius.Raw == 0 && p.Sight >= ScoutSight && p.Cost > 0) is { } eye
            && !mine.Any(Scouting) && !mine.Any(u => u.Building?.Queue.Contains(eye.Id) == true) ? eye : null;

    /// <summary>Takes the scouts out of the army: each hangs just inside its sight of the turret nearest the
    /// siege guns, on their side of it, or over the guns.</summary>
    private void Scout(int tick, MatchWorld m, List<Unit> mine, List<Unit> soldiers, List<Command> cmds)
    {
        var eyes = soldiers.Where(Scouting).ToList();
        if (eyes.Count == 0) return;
        soldiers.RemoveAll(eyes.Contains);
        var guns = mine.Where(u => Blind(m, u)).ToList();
        if (guns.Count == 0) return;
        Unit? wall = null, lead = null;
        var bestD = WallReach * WallReach;
        foreach (var e in m.Units.Units)
        {
            if (!Enemy(e) || e.Building == null || e.Damage.Raw <= 0 || (e.Targets & TargetMask.Ground) == 0) continue;
            foreach (var g in guns)
            {
                var d = (g.Position - e.Position).LengthSquared;
                if (d < bestD) { bestD = d; wall = e; lead = g; }
            }
        }
        foreach (var eye in eyes)
        {
            var post = wall != null ? Toward(wall.Position, lead!.Position, eye.Sight.ToIntFloor() - 1) : guns[0].Position;
            if ((eye.Position - post).Length > Fix64.FromInt(2)) cmds.Add(new MoveCommand(tick, Faction, new[] { eye.Id }, post, false));
        }
    }

    /// <summary>Takes the ships out of the army. They guard the coast by their yard and, at strength,
    /// sail to the water nearest the enemy's nearest building. While the side is under attack the waiting
    /// ones stay in the army and help defend.</summary>
    private void Fleet(int tick, MatchWorld m, bool attacked, List<Unit> soldiers, List<Command> cmds)
    {
        if (attacked)
        {
            soldiers.RemoveAll(u => u.Domain == MoveDomain.Naval && !Idle(m, u));
            return;
        }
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
    /// the building with the least anti-air around it: refineries first, then power, then factories.
    /// While the side is under attack the waiting ones stay in the army and help defend: when they sat it
    /// out this plan lost 33 of 40 to Ascendant.</summary>
    private void Wing(int tick, MatchWorld m, FixVec2 home, bool attacked, List<Unit> soldiers, List<Command> cmds)
    {
        if (Plan is not { AirWave: > 0 } plan) return;
        if (attacked)
        {
            soldiers.RemoveAll(u => u.Domain == MoveDomain.Air && !Idle(m, u));
            return;
        }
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

    /// <summary>A fortress puts up to two turrets beside each outpost yard, artillery first (what comes for
    /// an outpost outranges the rest): which one, and where.</summary>
    private (string Gun, FixVec2 At)? OutpostGuard(MatchWorld m, List<Unit> mine, FixVec2 home)
    {
        if (Plan is not { Fortress: true } plan) return null;
        string? gun = null;
        foreach (var id in new[] { "hegemony-artillery-tower", "hegemony-cannon-tower", "hegemony-bunker" })
            if (gun == null && plan.BuildOrder.Contains(id) && ProductionRules.PrereqSatisfied(m.BuildingsCatalog, id, req => mine.Any(u => u.Building?.Id == req))) gun = id;
        if (gun == null) return null;
        foreach (var y in mine)
            if (y.Building is { ConstructionRemaining: 0 } b && m.BuildingsCatalog.Get(b.Id).Category == "construction-yard" && (y.Position - home).Length > Fix64.FromInt(24)
                && mine.Count(u => u.Building != null && m.BuildingsCatalog.Get(u.Building.Id).Category == "defense" && (u.Position - y.Position).Length <= Fix64.FromInt(20)) < OutpostTurrets)
                return (gun, y.Position);
        return null;
    }

    /// <summary>Against massed aircraft: an anti-air turret by the refinery that has none near it
    /// (raids go for the refineries), a second one once there are more raiders.</summary>
    private (string Gun, FixVec2 At)? AirGuard(MatchWorld m, List<Unit> mine, Aim aim)
    {
        if (aim.Raiders < RaidStart) return null;
        var carrier = aim.Carrier && Plan is { Flak: true };
        var most = carrier ? Math.Min(CarrierFlakTurrets, 1 + aim.Raiders / 3) : Math.Min(FlakTurrets, 1 + aim.Raiders / 6);
        var gun = m.BuildingsCatalog.All.FirstOrDefault(b => b.Faction == Faction && b.Category == "defense" && b.Gun is { } g && (g.Targets & TargetMask.Air) != 0);
        if (gun == null || mine.Count(u => u.Building?.Id == gun.Id) >= most) return null;
        if (!ProductionRules.PrereqSatisfied(m.BuildingsCatalog, gun.Id, req => mine.Any(u => u.Building?.Id == req)) || m.Power.Net(Faction) + gun.Power < 0) return null;
        Unit? best = null;
        var bestD = Fix64.Zero;
        foreach (var r in mine)
        {
            if (r.Building == null || !(m.UnitsCatalog.IsRefinery(r.Building.Id) || (carrier && m.BuildingsCatalog.Get(r.Building.Id).Power > 0))) continue;
            var d = Fix64.FromInt(100);
            foreach (var g in mine)
                if (g.Building?.Id == gun.Id) d = Fix64.Min(d, (g.Position - r.Position).Length);
            if (best == null || d > bestD) { best = r; bestD = d; }
        }
        return best == null ? null : (gun.Id, best.Position);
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
