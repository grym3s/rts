using Rts.Sim.Core;
using Rts.Sim.Navigation;
using Rts.Sim.Production;
using Rts.Sim.Setup;
using Rts.Sim.Superweapons;
using Rts.Sim.Units;
using Rts.Sim.World;

namespace Rts.Sim.Ai;

/// <summary>The computer opponents of one match: one `AiBrain` per faction in the scenario's
/// `ai` list (see CONTEXT.md). `Think` is a `SimWorld.InputSources` hook.</summary>
public sealed class AiPlayers
{
    private readonly List<AiBrain> _brains = new();
    public IReadOnlyList<int> Factions => _brains.Select(b => b.Faction).ToList();
    /// <summary>Attack waves sent so far, all computer players together.</summary>
    public int Waves => _brains.Sum(b => b.Waves);

    public void Add(int faction)
    {
        if (_brains.All(b => b.Faction != faction)) _brains.Add(new AiBrain(faction));
    }

    public IEnumerable<Command> Think(SimWorld w, MatchWorld m)
    {
        if (_brains.Count == 0 || m.Match.Over) return Array.Empty<Command>();
        var cmds = new List<Command>();
        foreach (var b in _brains)
            if (w.Tick % AiBrain.ThinkTicks == b.Phase) b.Think(w.Tick, m, cmds);
        return cmds;
    }

    /// <summary>Makes a side play a given plan instead of drawing one (call before the match starts).</summary>
    public void SetPlan(int faction, AiPlan plan)
    {
        foreach (var b in _brains)
            if (b.Faction == faction) b.Plan = plan;
    }

    /// <summary>The plan a side drew ("" before it first thinks, or without a computer player).</summary>
    public string PlanOf(int faction) => _brains.FirstOrDefault(b => b.Faction == faction)?.Plan?.Name ?? "";

    /// <summary>The brains' memory (waves sent, plan, how long it has been under attack) is state that decides commands: hash it.</summary>
    public ulong Hash(ulong h)
    {
        foreach (var b in _brains) h = (h ^ b.Memory ^ 0xA1UL) * 1099511628211UL;
        return h;
    }
}

/// <summary>One computer side. Once a second it: deploys its MCV; places the next building of
/// its plan's build order (AiPlan) (power first whenever the next one would sink it) on a lattice
/// around its yard; keeps every production building training (the least-fielded armed unit it
/// can afford) and its refineries at two harvesters; gathers idle army at a rally point toward
/// its way out and, once the wave is big enough, attack-moves it at the nearest enemy
/// building; pulls the army home when enemies come near its base; fires a charged superweapon
/// at the costliest enemy building. Integer maths and store order only.</summary>
public sealed partial class AiBrain
{
    public const int ThinkTicks = SimWorld.TicksPerSecond;
    public int Faction { get; }
    public int Phase { get; }
    public int Waves { get; private set; }
    private int _deployTries;
    private (FixVec2 Home, FixVec2 Front)? _wayOut;
    private List<FixVec2> _gate = new();

    public AiBrain(int faction)
    {
        Faction = faction;
        Phase = (faction * 7 + 3) % ThinkTicks;
    }

    /// <summary>How it plays this match (AiPlan), settled the first time it thinks.</summary>
    public AiPlan? Plan { get; internal set; }
    /// <summary>Units the army waits for before an attack: the plan's first wave, 3 more each time, up to 24.</summary>
    public int WaveSize => Math.Min(24, (Plan?.FirstWave ?? 6) + 3 * Waves);
    /// <summary>Enemies this close to any of its buildings pull the army home.</summary>
    public static readonly Fix64 DefendRadius = Fix64.FromInt(16);

    public void Think(int tick, MatchWorld m, List<Command> cmds)
    {
        var units = m.Units;
        // the rig is never part of the base: nobody defends it like one or builds around it (AiRig)
        var mine = units.Units.Where(u => u.Faction == Faction && u.Hp.Raw > 0 && !u.Ability.HoldCapture).ToList();
        if (mine.Count == 0) return;
        Plan ??= AiPlan.For(Faction, m.World.Rng);
        if (Plan is { Fortress: true, MarchAt: > 0 } && tick >= Plan.MarchAt * 60 * SimWorld.TicksPerSecond) Plan = Plan.Marching();
        var yard = mine.FirstOrDefault(u => u.Building is { } b && m.BuildingsCatalog.Get(b.Id).Category == "construction-yard");
        var credits = m.Econ.Credits(Faction);

        // 1. no base yet: deploy (move off a blocked spot after a few tries)
        if (yard == null)
        {
            var mcv = mine.FirstOrDefault(u => u.Building == null && u.DeploysTo != null && u.Inside == EntityId.None);
            if (mcv != null)
            {
                if (++_deployTries % 4 == 0)
                    cmds.Add(new MoveCommand(tick, Faction, new[] { mcv.Id }, Toward(mcv.Position, Centre(m), 4), false));
                else cmds.Add(new DeployCommand(tick, Faction, mcv.Id));
                return;
            }
        }
        var home = yard?.Position ?? mine.FirstOrDefault(u => u.Building != null)?.Position ?? mine[0].Position;

        // 2a. expansion: send a second MCV to fresh ore before home runs dry
        var outpost = Expand(tick, m, mine, home, cmds, ref credits);

        var oreGone = m.Econ.Veins.Sum(v => (long)v.Pool) < NoOre;
        var focus = Focus(tick, m, home);

        // 2. build: one at a time (two when rich), power first when the next building would sink it
        if (yard != null && mine.Count(u => u.Building is { ConstructionRemaining: > 0 }) < Sites(credits))
            if (outpost is { } ore && RefineryId(m) is { } rid && m.Power.Net(Faction) + m.BuildingsCatalog.Get(rid).Power >= 0)
            {
                var cost = m.BuildingsCatalog.Get(rid).Cost;
                if (credits >= cost && Spot(m, rid, ore, false) is { } at) cmds.Add(new PlaceBuildingCommand(tick, Faction, rid, at));
                credits -= cost; // saved for it until it stands
            }
            else if (OutpostGuard(m, mine, home) is { } post && m.Power.Net(Faction) >= 50)
            {
                var (gun, gunAt) = post;
                var cost = m.BuildingsCatalog.Get(gun).Cost;
                if (credits >= cost && Spot(m, gun, gunAt, true) is { } at) { cmds.Add(new PlaceBuildingCommand(tick, Faction, gun, at)); credits -= cost; }
            }
            else if (AirGuard(m, mine, focus) is { } flak)
            {
                var cost = m.BuildingsCatalog.Get(flak.Gun).Cost;
                if (credits >= cost && Spot(m, flak.Gun, flak.At, false) is { } at) { cmds.Add(new PlaceBuildingCommand(tick, Faction, flak.Gun, at)); credits -= cost; }
            }
            else if (NextBuilding(m, mine) is { } next)
            {
                var bp = m.BuildingsCatalog.Get(next);
                var near = m.UnitsCatalog.IsRefinery(next) && NearestVein(m, home) is { } v && (v.Position - home).Length <= Fix64.FromInt(48)
                    ? v.Position : (FixVec2?)null;
                if (credits >= bp.Cost && Spot(m, next, near ?? home, near == null && bp.Category == "defense") is { } at)
                {
                    cmds.Add(new PlaceBuildingCommand(tick, Faction, next, at));
                    credits -= bp.Cost;
                }
            }

        // 3. idle harvesters with nothing in reach go to the nearest live field
        foreach (var hv in mine)
        {
            if (!hv.Harvest || hv.Building != null || hv.Carrying || m.Orders.ContainsKey(hv.Id)) continue;
            if (NearestVein(m, hv.Position) is { } v && (v.Position - hv.Position).Length > Fix64.FromInt(2))
                cmds.Add(new HarvestCommand(tick, Faction, new[] { hv.Id }, v.Id));
        }

        // 4. train: harvesters up to two per refinery, then the army (deeper queues when rich)
        var depth = credits >= 3000 ? 4 : 2;
        var harvesters = mine.Count(u => u.Harvest && u.Building == null);
        var refineries = mine.Count(u => u.Building != null && m.UnitsCatalog.IsRefinery(u.Building.Id));
        // never spend the price of the next harvester on the army: a side without one is out of the game
        var spare = refineries > 0 && !oreGone ? m.UnitsCatalog.All.Where(p => p.Harvest && p.Faction == Faction).Select(p => p.Cost).DefaultIfEmpty(0).Min() : 0;
        // an air or navy plan under attack puts its money into ground troops first
        var raided = _attacked > 0 && SmallArmy;
        var saving = !raided && Plan is { InfantryReserve: > 0, Favoured: { } fav } && mine.Any(u => u.Building is { ConstructionRemaining: 0 } f && f.Id == fav);
        foreach (var b in mine.OrderBy(u => u.Building != null && u.Building.Id == Plan?.Favoured ? raided ? 2 : 0 : 1)) // stable: roster order after it
        {
            if (b.Building is not { ConstructionRemaining: 0 } bs || bs.Queue.Count >= depth) continue;
            var options = m.UnitsCatalog.All.Where(p => p.BuiltFrom == bs.Id).ToList();
            if (options.Count == 0) continue;
            if (options.FirstOrDefault(p => p.Harvest) is { } hv)
            {
                if (harvesters < Math.Max(refineries * 2, refineries > 0 ? Plan?.Harvesters ?? 0 : 0) && credits >= hv.Cost + (harvesters < 2 ? 0 : 300))
                {
                    cmds.Add(new TrainCommand(tick, Faction, b.Id, hv.Id));
                    credits -= hv.Cost;
                    harvesters++;
                }
                continue;
            }
            if ((Lookout(m, mine, options) ?? SiegeScout(m, mine, options, focus) ?? Repairer(mine, options) ?? Saboteur(mine, options, focus) ?? Spotter(mine, options, focus) ?? RigEngineer(m, mine, options)) is { } eye && eye.Cost + spare <= credits)
            {
                cmds.Add(new TrainCommand(tick, Faction, b.Id, eye.Id));
                credits -= eye.Cost;
                continue;
            }
            var army = options.Where(p => (p.Damage.Raw > 0 || p.Ability is { IsCarrier: true } || p.Ability is { ShieldPercent: > 0 } || p.MarkRadius.Raw > 0)
                && !p.Engineer && p.DeploysTo == null && !p.Harvest && p.Cost > 0 && p.Cost + spare <= credits
                && !(saving && p.Armor == ArmorClass.Infantry && credits < p.Cost + spare + Plan!.InfantryReserve) && !TooManyMarkers(mine, p)).ToList();
            if (!Narrow(m, mine, b, options, army, focus, credits, spare)) continue; // saving for something bigger
            if (army.Count == 0) continue;
            var pick = army.OrderBy(p => mine.Count(u => u.TypeId == p.Id) * 12 / Share(p, focus)).ThenBy(p => p.Id, StringComparer.Ordinal).First();
            cmds.Add(new TrainCommand(tick, Faction, b.Id, pick.Id));
            credits -= pick.Cost;
        }

        // 5. army: defend, else gather and send waves
        var soldiers = mine.Where(u => u.Building == null && u.Inside == EntityId.None && u.CarrierId == EntityId.None
            && (u.Damage.Raw > 0 || u.Ability.IsCarrier || u.Ability.ShieldPercent > 0 || u.MarkRadius.Raw > 0 || u.Ability.DetectRadius.Raw > 0) && !u.Harvest && u.DeploysTo == null).ToList();
        Watch(tick, m, mine, soldiers, cmds);
        Scout(tick, m, mine, soldiers, cmds);
        Repairers(tick, m, mine, home, soldiers, cmds);
        // ships and an air plan's strike aircraft fight as groups of their own
        var threat = Threat(m, mine);
        Rig(tick, m, threat != null, soldiers, cmds);
        Fleet(tick, m, threat != null, soldiers, cmds);
        Wing(tick, m, home, threat != null, soldiers, cmds);
        Spies(tick, m, mine, home, soldiers, cmds);
        HuntRepairers(tick, m, soldiers, cmds);
        Micro(tick, m, mine, home, threat, soldiers, cmds);
        if (Plan is { Fortress: true })
        {
            CrewBunkers(tick, m, mine, soldiers, oreGone && credits < 1000 && threat == null && !mine.Any(u => u.Building is { Queue.Count: > 0 }), cmds);
            Sortie(tick, m, mine, home, soldiers, cmds);
        }
        if (_sold) CrewBunkers(tick, m, mine, soldiers, true, cmds); // everyone out for the last push
        SellWalls(tick, m, mine, home, threat != null, oreGone, m.Econ.Credits(Faction), cmds);
        _attacked = threat != null ? _attacked + 1 : 0;
        if (threat != null)
        {
            var line = Toward(home, WayOut(m, home), 10);
            var hold = Plan is { Fortress: true } && (threat.Position - line).Length > Fix64.FromInt(14) && (threat.Position - home).Length <= HomeOre;
            var idle = soldiers.Where(u => !u.AttackMoving && u.TargetId == EntityId.None && !(hold && (u.Position - line).Length <= Fix64.FromInt(6))).Select(u => u.Id).ToArray();
            if (idle.Length > 0) cmds.Add(new AttackMoveCommand(tick, Faction, idle, hold ? line : threat.Position, false));
        }
        else
        {
            var rally = Post(m, mine, home) ?? Toward(home, WayOut(m, home), 10);
            var idle = soldiers.Where(u => !m.Orders.ContainsKey(u.Id) && u.TargetId == EntityId.None && !u.Guarding).ToList();
            var away = idle.Where(u => (u.Position - rally).Length > Fix64.FromInt(6)).Select(u => u.Id).ToArray();
            // with its walls sold there is nothing to go home to: whoever is out there goes on to the next target
            if (_sold && Target(m, home) is { } goal)
            {
                var onward = idle.Where(u => (u.Position - home).Length > HomeOre).Select(u => u.Id).ToArray();
                if (onward.Length > 0) cmds.Add(new AttackMoveCommand(tick, Faction, onward, goal.Position, false));
                away = away.Except(onward).ToArray();
            }
            if (away.Length > 0) cmds.Add(new MoveCommand(tick, Faction, away, rally, false));
            var gathered = soldiers.Count(u => (u.Position - rally).Length <= Fix64.FromInt(8));
            // no more money is coming: waiting for a full wave would be waiting for ever. With the rig's
            // trickle it saves up a squad each time, or one by one they die at the turrets
            var lastPush = gathered >= (HoldsRig(m) ? RigSquad : 1) && oreGone && credits < 1000 && !mine.Any(u => u.Building is { Queue.Count: > 0 } or { SellLeft: > 0 });
            var full = WaveReady(m, mine, soldiers, rally, gathered, focus);
            if ((full || lastPush) && Target(m, home) is { } target)
            {
                cmds.Add(new AttackMoveCommand(tick, Faction, soldiers.Select(u => u.Id).ToArray(), target.Position, false));
                Waves++;
            }
        }

        // 6. superweapons
        foreach (var sw in mine)
            if (SuperweaponSystem.Ready(sw, tick) && Costliest(m) is { } t)
                cmds.Add(new FireCommand(tick, Faction, sw.Id, t.Position));
    }

    /// <summary>Credits at which it builds three buildings at once: the opening income outruns one site
    /// at a time, and 15,000 to 20,000 credits used to lie idle at 4 minutes.</summary>
    public const int ManySitesCredits = 2500;
    public const int ManySites = 3;
    /// <summary>Ore on the whole map under which it counts as gone.</summary>
    public const int NoOre = 3000;
    /// <summary>Ore within HomeOre of its yards under which it looks for a new field: soon enough that
    /// the outpost earns before the home fields (80,000 on Tri-Point) are empty.</summary>
    public const int LowOre = 42_000;
    /// <summary>What a field must still hold to be worth an MCV and a refinery.</summary>
    public const int WorthOre = 12_000;
    public const int MaxYards = 3;
    private static readonly Fix64 HomeOre = Fix64.FromInt(48);
    private static readonly Fix64 OutpostOre = Fix64.FromInt(16);
    /// <summary>A yard further than this from the first one is an outpost.</summary>
    private static readonly Fix64 OutpostFrom = Fix64.FromInt(24);

    /// <summary>A plan whose money goes to planes or ships, so it keeps few ground troops.</summary>
    private bool SmallArmy => Plan is { AirWave: > 0 } or { FleetWave: > 0 };

    /// <summary>Where the ground army gathers once there is an outpost: in front of the newest one, or it and
    /// its harvesters are lost to every small raid. A fortress stays home; a turret guards its outposts.</summary>
    private FixVec2? Post(MatchWorld m, List<Unit> mine, FixVec2 home) =>
        Plan is { Fortress: false }
            && mine.LastOrDefault(u => u.Building is { } b && m.BuildingsCatalog.Get(b.Id).Category == "construction-yard" && (u.Position - home).Length > OutpostFrom) is { } outpost
            ? Toward(outpost.Position, Centre(m), 7) : null;

    private static long OreAround(MatchWorld m, FixVec2 at, Fix64 reach) =>
        m.Econ.Veins.Where(v => (v.Position - at).Length <= reach).Sum(v => (long)v.Pool);

    private string? RefineryId(MatchWorld m) => Plan?.BuildOrder.FirstOrDefault(m.UnitsCatalog.IsRefinery);

    /// <summary>Expansion, one step a think: train an MCV when the ore near its yards runs low, walk it
    /// to the nearest free field and deploy it there. Returns the ore an outpost yard still needs a
    /// refinery for. A side whose fields never run dry stays home.</summary>
    private FixVec2? Expand(int tick, MatchWorld m, List<Unit> mine, FixVec2 home, List<Command> cmds, ref int credits)
    {
        if (m.UnitsCatalog.All.Any(p => p.Harvest && p.Faction == Faction && p.Ability is { NeverDepletes: true })) return null;
        var yards = mine.Where(u => u.Building is { } b && m.BuildingsCatalog.Get(b.Id).Category == "construction-yard").ToList();
        if (yards.Count == 0) return null;
        foreach (var y in yards)
        {
            if (y.Building!.ConstructionRemaining > 0 || NearestVein(m, y.Position) is not { } v || (v.Position - y.Position).Length > OutpostOre) continue;
            if (!mine.Any(u => u.Building is { } b && m.UnitsCatalog.IsRefinery(b.Id) && (u.Position - v.Position).Length <= OutpostOre)) return v.Position;
        }
        var mcvOut = mine.FirstOrDefault(u => u.Building == null && u.DeploysTo != null && u.Inside == EntityId.None);
        FixVec2? field = null;
        var bestD = Fix64.Zero;
        foreach (var v in m.Econ.Veins)
        {
            if (v.Pool <= 1000 || yards.Any(y => (y.Position - v.Position).Length <= HomeOre)) continue;
            if (m.Units.Units.Any(e => e.Building != null && e.Hp.Raw > 0 && e.Faction != Faction && e.Faction != Factions.Neutral
                && (e.Position - v.Position).Length <= HomeOre)) continue;
            if (mcvOut == null && OreAround(m, v.Position, OutpostOre) < WorthOre) continue; // not worth an MCV any more
            var d = (v.Position - home).LengthSquared;
            if (field == null || d < bestD) { field = v.Position; bestD = d; }
        }
        if (mcvOut is { } mcv)
        {
            if (field is not { } to) return null;
            var stand = Toward(to, home, 7);
            if ((mcv.Position - stand).Length <= Fix64.FromInt(4))
            {
                if (++_deployTries % 4 == 0) cmds.Add(new MoveCommand(tick, Faction, new[] { mcv.Id }, Toward(stand, Centre(m), 3), false));
                else cmds.Add(new DeployCommand(tick, Faction, mcv.Id));
            }
            else if (!m.Orders.ContainsKey(mcv.Id)) cmds.Add(new MoveCommand(tick, Faction, new[] { mcv.Id }, stand, false));
            return null;
        }
        long ore = 0;
        foreach (var v in m.Econ.Veins) if (yards.Any(y => (y.Position - v.Position).Length <= HomeOre)) ore += v.Pool;
        if (field == null || ore >= (Plan?.ExpandAt ?? LowOre) || yards.Count >= MaxYards) return null;
        if (mine.Count(u => u.Harvest && u.Building == null) < 2) return null; // harvesters first: saving for an MCV with nothing earning never ends
        if (m.UnitsCatalog.All.FirstOrDefault(p => p.DeploysTo != null && p.Faction == Faction) is not { } kind) return null;
        if (mine.Any(u => u.Building is { } b && b.Queue.Contains(kind.Id))) return null;
        var factory = mine.FirstOrDefault(u => u.Building is { ConstructionRemaining: 0 } b && b.Id == kind.BuiltFrom);
        if (factory == null) return null;
        if (credits >= kind.Cost) cmds.Add(new TrainCommand(tick, Faction, factory.Id, kind.Id));
        credits -= kind.Cost; // saved for it until it is paid
        return null;
    }

    /// <summary>The plan's limit on unarmed Marking units (Comms Rig, Spotter Drone) is reached.</summary>
    private bool TooManyMarkers(List<Unit> mine, Rts.Sim.Units.UnitCatalog.SpawnParams p)
    {
        if (Plan is not { ArmyPerMarker: > 0 } plan || p.Damage.Raw != 0 || p.MarkRadius.Raw <= 0) return false;
        var army = mine.Where(u => u.Building == null && !u.Harvest && u.DeploysTo == null && u.TypeId != null).ToList();
        return plan.ArmyPerMarker * army.Count(u => u.Damage.Raw == 0 && u.MarkRadius.Raw > 0) >= army.Count;
    }

    /// <summary>The live vein nearest `at` (list order breaks ties).</summary>
    private static Rts.Sim.Economy.EconomyStore.Vein? NearestVein(MatchWorld m, FixVec2 at)
    {
        Rts.Sim.Economy.EconomyStore.Vein? best = null;
        var bestD = Fix64.Zero;
        foreach (var v in m.Econ.Veins)
        {
            if (v.Pool <= 0) continue;
            var d = (v.Position - at).LengthSquared;
            if (best == null || d < bestD) { best = v; bestD = d; }
        }
        return best;
    }

    /// <summary>Production buildings it adds once the build order is done and money piles up.</summary>
    public const int RichCredits = 3000;
    public const int MaxExtraFactories = 4;

    private string? NextBuilding(MatchWorld m, List<Unit> mine)
    {
        if (CoastBuilding(m, mine) is { } coast) return coast;
        var next = OrderedBuilding(m, mine);
        if (next != null || m.Econ.Credits(Faction) < RichCredits || Plan?.BuildOrder is not { } order) return next;
        // past the order and rich: another unit-producing building (the cheapest kind it has fewest of)
        var factories = order.Distinct().Where(id => m.UnitsCatalog.All.Any(p => p.BuiltFrom == id && !p.Harvest && p.Cost > 0)).ToList();
        var extra = mine.Count(u => u.Building is { } b && factories.Contains(b.Id)) - factories.Sum(id => order.Count(o => o == id));
        if (extra >= MaxExtraFactories) return null;
        var pick = factories.OrderBy(id => mine.Count(u => u.Building?.Id == id)).ThenBy(id => id, StringComparer.Ordinal).FirstOrDefault();
        if (pick == null) return null;
        var bp = m.BuildingsCatalog.Get(pick);
        return bp.Power < 0 && m.Power.Net(Faction) + bp.Power < 0 ? order.FirstOrDefault(o => m.BuildingsCatalog.Get(o).Power > 0) : pick;
    }

    private string? OrderedBuilding(MatchWorld m, List<Unit> mine)
    {
        if (Plan?.BuildOrder is not { } order) return null;
        var have = new Dictionary<string, int>();
        foreach (var u in mine)
            if (u.Building is { } b) have[b.Id] = have.GetValueOrDefault(b.Id) + 1;
        var seen = new Dictionary<string, int>();
        foreach (var id in order)
        {
            seen[id] = seen.GetValueOrDefault(id) + 1;
            if (have.GetValueOrDefault(id) >= seen[id]) continue;
            if (!ProductionRules.PrereqSatisfied(m.BuildingsCatalog, id, req => have.ContainsKey(req))) continue;
            var bp = m.BuildingsCatalog.Get(id);
            if (_sold && bp.Category == "defense") continue; // it just sold those
            if (bp.Power < 0 && m.Power.Net(Faction) + bp.Power < 0)
                return order.FirstOrDefault(o => m.BuildingsCatalog.Get(o).Power > 0);
            return id;
        }
        return null;
    }

    /// <summary>The nearest ring of a 4-cell lattice around `home` with a cell where the placement
    /// rules say yes: on it, the cell farthest from the base's way out (the safe back), or for a
    /// defense the nearest to it. Never plain scan order: that favoured whoever starts at the top
    /// of the map.</summary>
    private FixVec2? Spot(MatchWorld m, string id, FixVec2 home, bool forward)
    {
        var centre = forward ? Toward(home, WayOut(m, home), 8) : home;
        var cx = GameMap.CellOf(centre.X);
        var cy = GameMap.CellOf(centre.Y);
        var front = WayOut(m, home);
        var bp = m.BuildingsCatalog.Get(id);
        var reach = bp.OnWater ? 18 : 13; // in steps of two cells; the shore can be a walk from the yard
        for (var r = 1; r <= reach; r++)
        {
            FixVec2? best = null;
            var bestD = Fix64.Zero;
            for (var dy = -r; dy <= r; dy++)
                for (var dx = -r; dx <= r; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                    var (x, y) = (cx + dx * 2, cy + dy * 2);
                    var (ox, oy) = BuildingCatalog.FootprintOrigin(x, y, bp.FootprintW, bp.FootprintH);
                    if (!m.Map.CanOccupy(ox, oy, bp.FootprintW, bp.FootprintH, bp.OnWater) || Crowds(m.Map, ox, oy, bp.FootprintW, bp.FootprintH)
                        || (!bp.OnWater && BlocksGate(ox, oy, bp.FootprintW, bp.FootprintH, bp.Category == "defense"))) continue;
                    var at = GameMap.CellCenter(x, y);
                    var d = (at - front).LengthSquared;
                    if (best != null && (forward ? d >= bestD : d <= bestD)) continue;
                    var v = ProductionSystem.CheckPlace(m.BuildingsCatalog, m.Units, m.Map, Faction, id, at, int.MaxValue);
                    if (v.Verdict == ProductionSystem.PlaceVerdict.Ok && (bp.OnWater || !Cuts(m.Map, ox, oy, bp.FootprintW, bp.FootprintH))) { best = at; bestD = d; }
                }
            if (best != null) return best;
        }
        return null;
    }

    /// <summary>Another building touches this footprint: the lane between them would be closed.</summary>
    private static bool Crowds(GameMap map, int ox, int oy, int w, int h)
    {
        for (var y = oy - 1; y <= oy + h; y++)
            for (var x = ox - 1; x <= ox + w; x++)
                if (map.StructureAt(x, y) >= 0) return true;
        return false;
    }

    /// <summary>How far around a building ground units may have to walk to get past it.</summary>
    private const int DetourCells = 10;

    /// <summary>With this footprint filled, some open ground beside it could no longer be reached from the rest
    /// without a detour of more than DetourCells: the building would plug a passage. Sides used to wall
    /// themselves in at the map's narrow strips, and then no army ever got out again.</summary>
    public static bool Cuts(GameMap map, int ox, int oy, int w, int h)
    {
        var (x0, y0, x1, y1) = (ox - DetourCells, oy - DetourCells, ox + w + DetourCells, oy + h + DetourCells);
        bool Free(int x, int y) => x >= x0 && y >= y0 && x < x1 && y < y1
            && !(x >= ox && x < ox + w && y >= oy && y < oy + h) && map.IsWalkable(x, y, MoveDomain.Land);
        var beside = new List<(int X, int Y)>();
        for (var y = oy - 1; y <= oy + h; y++)
            for (var x = ox - 1; x <= ox + w; x++)
                if (Free(x, y)) beside.Add((x, y));
        if (beside.Count == 0) return false;
        var seen = new HashSet<(int, int)> { beside[0] };
        var next = new Queue<(int X, int Y)>();
        next.Enqueue(beside[0]);
        while (next.Count > 0)
        {
            var (x, y) = next.Dequeue();
            foreach (var c in new[] { (x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1) })
                if (Free(c.Item1, c.Item2) && seen.Add(c)) next.Enqueue(c);
        }
        return !beside.All(c => seen.Contains(c));
    }

    private Unit? Threat(MatchWorld m, List<Unit> mine)
    {
        var r2 = DefendRadius * DefendRadius;
        foreach (var e in m.Units.Units)
        {
            if (e.Faction == Faction || e.Faction == Factions.Neutral || e.Hp.Raw <= 0 || e.Building != null || e.Inside != EntityId.None) continue;
            if (e.Damage.Raw <= 0 && !e.Ability.IsCarrier) continue; // a stray harvester is no attack
            if (!Rts.Sim.Combat.Support.CanSee(Faction, e, m.World.Tick)) continue;
            foreach (var b in mine)
                if (b.Building != null && (e.Position - b.Position).LengthSquared <= r2) return e;
        }
        return null;
    }

    /// <summary>With two or more rivals that have a building: the nearest building of the one whose turn it is. Null otherwise.</summary>
    private Unit? RivalInTurn(MatchWorld m, FixVec2 from)
    {
        var nearest = new SortedDictionary<int, (Unit Building, Fix64 D)>();
        foreach (var e in m.Units.Units)
        {
            if (!Enemy(e) || e.Building == null || e.Ability.HoldCapture) continue;
            var d = (e.Position - from).LengthSquared;
            if (!nearest.TryGetValue(e.Faction, out var b) || d < b.D) nearest[e.Faction] = (e, d);
        }
        if (nearest.Count < 2) return null;
        return nearest.Values.OrderBy(b => b.D).ElementAt(Waves % nearest.Count).Building;
    }

    /// <summary>The nearest enemy building (not neutral), else the nearest enemy unit, else the rig: a party
    /// takes that one, shooting it only wrecks it. With two rivals left it takes them in turn, wave by wave
    /// (nearest first), or the two nearest bases would only ever fight each other.</summary>
    private Unit? Target(MatchWorld m, FixVec2 from)
    {
        if (RivalInTurn(m, from) is { } next) return next;
        foreach (var pass in new[] { 0, 1, 2 }) // buildings, units, the rig
        {
            Unit? best = null;
            var bestD = Fix64.Zero;
            foreach (var e in m.Units.Units)
            {
                if (e.Faction == Faction || e.Faction == Factions.Neutral || e.Hp.Raw <= 0 || e.Inside != EntityId.None) continue;
                if ((e.Ability.HoldCapture ? 2 : e.Building != null ? 0 : 1) != pass) continue;
                var d = (e.Position - from).LengthSquared;
                if (best == null || d < bestD) { best = e; bestD = d; }
            }
            if (best != null) return best;
        }
        return null;
    }

    private Unit? Costliest(MatchWorld m)
    {
        Unit? best = null;
        var bestCost = -1;
        foreach (var e in m.Units.Units)
        {
            if (e.Faction == Faction || e.Faction == Factions.Neutral || e.Hp.Raw <= 0 || e.Building is not { } b) continue;
            var cost = m.BuildingsCatalog.Get(b.Id).Cost;
            if (cost > bestCost) { best = e; bestCost = cost; }
        }
        return best;
    }

    /// <summary>Steps along the road out of a base to the point it treats as its front.</summary>
    public const int WayOutSteps = 18;

    /// <summary>Where the road from the map centre comes into the base at `home`: the front, which can
    /// be well off the straight line to the centre when cliffs ring the base. No road: the centre.</summary>
    public static FixVec2 FindWayOut(MatchWorld m, FixVec2 home) =>
        Road(m, home) is { Count: > WayOutSteps } road ? road[^WayOutSteps] : Centre(m);

    private static List<FixVec2>? Road(MatchWorld m, FixVec2 home)
    {
        var centre = Centre(m);
        var from = (GameMap.CellOf(centre.X), GameMap.CellOf(centre.Y));
        var to = (GameMap.CellOf(home.X), GameMap.CellOf(home.Y));
        if (!m.Map.IsWalkable(from.Item1, from.Item2, MoveDomain.Land)) from = Pathfinding.NearestOpenCell(m.Map, from, to, MoveDomain.Land);
        return Pathfinding.FindPath(m.Map, from, to);
    }

    /// <summary>FindWayOut, kept until the base moves (it is a search over the whole map), with the
    /// stretch of road through the gap that must stay open.</summary>
    private FixVec2 WayOut(MatchWorld m, FixVec2 home)
    {
        if (_wayOut is { } known && known.Home == home) return known.Front;
        var front = FindWayOut(m, home);
        _wayOut = (home, front);
        _gate = Road(m, home) is { Count: > WayOutSteps } road
            ? road.GetRange(Math.Max(0, road.Count - WayOutSteps - 12), Math.Min(20, road.Count - 8)) : new List<FixVec2>();
        return front;
    }

    /// <summary>The road out, from inside the base to past the gap in the cliffs: armies and harvesters all
    /// use it, so nothing is built on it. Defenses may stand closer than the rest.</summary>
    private bool BlocksGate(int ox, int oy, int w, int h, bool defense)
    {
        var clear = defense ? 1 : 3; // free cells between the road and the building
        foreach (var p in _gate)
        {
            var (x, y) = (GameMap.CellOf(p.X), GameMap.CellOf(p.Y));
            if (x >= ox - clear && x < ox + w + clear && y >= oy - clear && y < oy + h + clear) return true;
        }
        return false;
    }

    private static FixVec2 Centre(MatchWorld m) => new(Fix64.FromInt(m.Map.Width / 2), Fix64.FromInt(m.Map.Height / 2));

    private static FixVec2 Toward(FixVec2 from, FixVec2 to, int cells)
    {
        var d = to - from;
        var len = d.Length;
        if (len.Raw == 0) return from;
        var step = Fix64.Min(Fix64.FromInt(cells), len);
        return new FixVec2(from.X + d.X * step / len, from.Y + d.Y * step / len);
    }
}
