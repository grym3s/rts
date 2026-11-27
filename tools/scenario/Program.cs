using System.Text.Json;
using Rts.Sim.Combat;
using Rts.Sim.Core;
using Rts.Sim.Navigation;
using Rts.Sim.Orders;
using Rts.Sim.Power;
using Rts.Sim.Units;
using Rts.Sim.World;

// Headless scenario runner (schema v2): build a world, step N ticks, verify asserts, print the state hash.
// Usage: dotnet run --project tools/scenario -- content/scenarios/<name>.json [--expect <hash>]

if (args.Length == 0)
{
    Console.Error.WriteLine("usage: scenario <path.json> [--expect <hash>]");
    return 2;
}

var scenarioPath = Path.GetFullPath(args[0]);
var repoRoot = FindRepoRoot(scenarioPath);
var doc = JsonDocument.Parse(File.ReadAllText(scenarioPath)).RootElement;
var schema = doc.GetProperty("schemaVersion").GetInt32();
if (schema != 2)
{
    Console.Error.WriteLine($"schemaVersion {schema} not supported by this runner (expects 2)");
    return 2;
}

var seed = doc.GetProperty("seed").GetUInt64();
var ticks = doc.GetProperty("ticks").GetInt32();

// --- map ---
var mapEl = doc.GetProperty("map");
var map = new GameMap(mapEl.GetProperty("width").GetInt32(), mapEl.GetProperty("height").GetInt32());
foreach (var r in mapEl.GetProperty("blocked").EnumerateArray())
    map.BlockRect(r[0].GetInt32(), r[1].GetInt32(), r[2].GetInt32(), r[3].GetInt32());
// T25: typed tiles embedded as derived rects (same [x0,y0,x1,y1] shape as `blocked`).
LoadTypedTiles(map, mapEl);

// --- units (spawn order == EntityId order) ---
var catalog = UnitCatalog.LoadFromDirectory(Path.Combine(repoRoot, "content", "units"));
var world = new SimWorld(seed);
var units = new UnitStore();
if (doc.TryGetProperty("units", out var unitEls))
    foreach (var u in unitEls.EnumerateArray())
    {
        var p = catalog.Get(u.GetProperty("unit").GetString()!);
        units.Spawn(world.Ids.Next(),
            new FixVec2(Fix64.FromDouble(u.GetProperty("at")[0].GetDouble()), Fix64.FromDouble(u.GetProperty("at")[1].GetDouble())),
            p.Speed, p.Radius,
            new UnitProfile(p.Faction, p.Hp, p.Sight, p.Damage, p.Range, p.CooldownTicks, p.Armor, p.DamageType, p.Harvest, p.DeploysTo, p.Domain, p.Targets));
    }

// --- orders + economy + production + navigation wired to the tick (steps 1-4 of sim/CONTEXT.md) ---
var orders = new Dictionary<EntityId, MoveOrder>();
var econ = new Rts.Sim.Economy.EconomyStore();
var buildingsCat = BuildingCatalog.LoadFromDirectory(Path.Combine(repoRoot, "content", "buildings"));
if (doc.TryGetProperty("veins", out var veinsEl))
    foreach (var v in veinsEl.EnumerateArray())
    {
        econ.AddVein(new FixVec2(Fix64.FromDouble(v.GetProperty("at")[0].GetDouble()), Fix64.FromDouble(v.GetProperty("at")[1].GetDouble())),
            v.TryGetProperty("pool", out var pool) ? pool.GetInt32() : Rts.Sim.Economy.EconomyStore.FieldPool);
        map.MarkResource(GameMap.CellOf(econ.Veins[^1].Position.X), GameMap.CellOf(econ.Veins[^1].Position.Y)); // T33: no building on ore
    }
if (doc.TryGetProperty("refineries", out var refsEl))
    foreach (var r in refsEl.EnumerateArray())
        econ.Refineries.Add(new Rts.Sim.Economy.EconomyStore.Refinery(
            r.GetProperty("faction").GetInt32(),
            new FixVec2(Fix64.FromDouble(r.GetProperty("at")[0].GetDouble()), Fix64.FromDouble(r.GetProperty("at")[1].GetDouble()))));
// Canonical tick order (see Wiki/Projects/rts-development.md, 2026-11-02): Power(1)
// Income(2) Order(3) Production(4) Navigation(5) Deposit(6) Combat(7) Despawn(8) Match(9).
// Economy is split: IncomeStep credits this tick's harvest before OrderSystem/Production
// spend; DepositStep credits arrivals after NavigationSystem has moved units, so refinery
// proximity reads post-move positions.
var power = new PowerStore();
world.Systems.Add((w, due) => PowerSystem.Step(power, buildingsCat, units));
world.Systems.Add((w, due) => Rts.Sim.Economy.EconomySystem.IncomeStep(econ, units, orders, w.Tick, map, catalog.IsRefinery, due));
world.Systems.Add((w, due) => OrderSystem.ApplyCommands(orders, due, units.Find, (f, a) => econ.TrySpend(f, a)));
world.Systems.Add((w, due) => Rts.Sim.Production.ProductionSystem.Step(
    buildingsCat, catalog, units, map, w.Ids, due,
    (f, a) => econ.TrySpend(f, a),
    (f, a) => { econ.Deposit(f, a); return true; }, power, w.Tick,
            (id, at) => orders[id] = new MoveOrder(at, new List<FixVec2>(), w.Tick)));
world.Systems.Add((w, due) => NavigationSystem.Step(map, units, orders));
world.Systems.Add((w, due) => Rts.Sim.Economy.EconomySystem.DepositStep(econ, units, orders, w.Tick, map, catalog.IsRefinery));
world.Systems.Add((w, due) => CombatSystem.Step(units, orders, w.Tick, w));
world.Systems.Add((w, due) => units.DespawnDead());
var match = new Rts.Sim.Match.MatchState();
world.Systems.Add((w, due) => Rts.Sim.Match.MatchSystem.Step(w, units, match));
world.HashMixers.Add(units.Hash);
world.HashMixers.Add(econ.Hash);
world.HashMixers.Add(h => Rts.Sim.Production.ProductionStore.Hash(units, h));
world.HashMixers.Add(power.Hash);

// --- commands ---
var commands = new List<Command>();
if (doc.TryGetProperty("commands", out var cmds))
{
    var allUnits = new EntityId[units.Units.Count];
    for (var i = 0; i < units.Units.Count; i++) allUnits[i] = units.Units[i].Id;
    foreach (var c in cmds.EnumerateArray())
    {
        var tick = c.GetProperty("tick").GetInt32();
        var faction = c.GetProperty("faction").GetInt32();
        var unitIds = c.TryGetProperty("units", out var sel)
            ? sel.EnumerateArray().Select(i => new EntityId(i.GetInt32())).ToArray()
            : allUnits;
        var hasTgt = c.TryGetProperty("target", out var target);
        var tgt = hasTgt ? new FixVec2(Fix64.FromDouble(target[0].GetDouble()), Fix64.FromDouble(target[1].GetDouble())) : FixVec2.Zero;
        commands.Add(c.GetProperty("type").GetString() switch
        {
            "move" => new MoveCommand(tick, faction, unitIds, tgt, false),
            "attack-move" => new AttackMoveCommand(tick, faction, unitIds, tgt, false),
            "stop" => new StopCommand(tick, faction, unitIds),
            "spend" => new SpendCommand(tick, faction, c.GetProperty("amount").GetInt32()),
            "place" => new PlaceBuildingCommand(tick, faction, c.GetProperty("building").GetString()!,
                new FixVec2(Fix64.FromDouble(c.GetProperty("at")[0].GetDouble()), Fix64.FromDouble(c.GetProperty("at")[1].GetDouble()))),
            "train" => new TrainCommand(tick, faction, new EntityId(c.GetProperty("building").GetInt32()), c.GetProperty("unit").GetString()!),
            "deploy" => new DeployCommand(tick, faction, new EntityId(c.GetProperty("unit").GetInt32())),
            "cancel" => new CancelProductionCommand(tick, faction, new EntityId(c.GetProperty("building").GetInt32()), c.GetProperty("index").GetInt32()),
            "harvest" => new HarvestCommand(tick, faction, unitIds, c.GetProperty("vein").GetInt32()),
            "rally" => new RallyCommand(tick, faction, new EntityId(c.GetProperty("building").GetInt32()),
                new FixVec2(Fix64.FromDouble(c.GetProperty("at")[0].GetDouble()), Fix64.FromDouble(c.GetProperty("at")[1].GetDouble()))),
            var t => throw new InvalidDataException($"unknown command type '{t}'")
        });
    }
}

// --- asserts ---
var assert = doc.TryGetProperty("assert", out var a) ? a : default;
var arriveBy = assert.ValueKind != JsonValueKind.Undefined && assert.TryGetProperty("arriveByTick", out var abEl) ? abEl.GetInt32() : 0;
Fix64 arriveR = assert.ValueKind != JsonValueKind.Undefined && assert.TryGetProperty("arriveWithin", out var awEl) ? Fix64.FromDouble(awEl.GetDouble()) : Fix64.One;
FixVec2 arriveTarget = assert.ValueKind != JsonValueKind.Undefined && assert.TryGetProperty("arriveTarget", out var atEl)
    ? new FixVec2(Fix64.FromDouble(atEl[0].GetDouble()), Fix64.FromDouble(atEl[1].GetDouble()))
    : FixVec2.Zero;
Fix64 maxOverlapDepth = assert.ValueKind != JsonValueKind.Undefined && assert.TryGetProperty("maxOverlapDepth", out var moEl) ? Fix64.FromDouble(moEl.GetDouble()) : Fix64.MaxValue;
var creditIsFaction = -1;
var creditIsValue = 0;
if (assert.ValueKind != JsonValueKind.Undefined && assert.TryGetProperty("creditIs", out var credEl))
{
    creditIsFaction = credEl.GetProperty("faction").GetInt32();
    creditIsValue = credEl.GetProperty("value").GetInt32();
}

// T25: per-unit checks evaluated at a given tick: {byTick, unit, at?, within?, hpAtLeast?, hpAtMost?}
var unitChecks = new List<(int ByTick, int Unit, FixVec2 At, bool HasAt, Fix64 Within, Fix64 HpMin, Fix64 HpMax)>();
if (assert.ValueKind != JsonValueKind.Undefined && assert.TryGetProperty("unitChecks", out var ucEl))
    foreach (var c in ucEl.EnumerateArray())
    {
        var hasAt = c.TryGetProperty("at", out var ucAt);
        unitChecks.Add((
            c.GetProperty("byTick").GetInt32(),
            c.GetProperty("unit").GetInt32(),
            hasAt ? new FixVec2(Fix64.FromDouble(ucAt![0].GetDouble()), Fix64.FromDouble(ucAt[1].GetDouble())) : FixVec2.Zero,
            hasAt,
            c.TryGetProperty("within", out var wi) ? Fix64.FromDouble(wi.GetDouble()) : Fix64.One,
            c.TryGetProperty("hpAtLeast", out var lo) ? Fix64.FromInt(lo.GetInt32()) : Fix64.MinValue,
            c.TryGetProperty("hpAtMost", out var hi) ? Fix64.FromInt(hi.GetInt32()) : Fix64.MaxValue));
    }

// --- run ---
var none = Array.Empty<Command>();
for (var t = 0; t < ticks; t++)
{
    var dueNow = commands.FindAll(c => c.Tick == t);
    world.Step(dueNow.Count > 0 ? dueNow : none);

    foreach (var ck in unitChecks) // T25
    {
        if (ck.ByTick != t + 1) continue;
        var u = units.Find(new EntityId(ck.Unit));
        if (u == null)
        {
            Console.Error.WriteLine($"ASSERT FAIL tick {world.Tick}: unit {ck.Unit} does not exist");
            return 1;
        }
        if (ck.HasAt)
        {
            var d = (u.Position - ck.At).Length;
            if (d > ck.Within)
            {
                Console.Error.WriteLine($"ASSERT FAIL tick {world.Tick}: unit {ck.Unit} at {u.Position} is {d} from {ck.At} (limit {ck.Within})");
                return 1;
            }
        }
        if (u.Hp < ck.HpMin || u.Hp > ck.HpMax)
        {
            Console.Error.WriteLine($"ASSERT FAIL tick {world.Tick}: unit {ck.Unit} hp {u.Hp} not in [{ck.HpMin}, {ck.HpMax}]");
            return 1;
        }
    }

    if (arriveBy > 0 && t + 1 == arriveBy)
    {
        foreach (var u in units.Units)
        {
            var d = (u.Position - arriveTarget).Length;
            if (d > arriveR)
            {
                Console.Error.WriteLine($"ASSERT FAIL tick {world.Tick}: unit {u.Id.Value} at {u.Position} is {d} from target (limit {arriveR})");
                return 1;
            }
        }
    }
}

// final overlap: deepest pairwise overlap = max(0, rA+rB-dist)
Fix64 worst = Fix64.Zero;
for (var i = 0; i < units.Units.Count; i++)
    for (var j = i + 1; j < units.Units.Count; j++)
    {
        var ua = units.Units[i]; var ub = units.Units[j];
        var minDist = ua.Radius + ub.Radius;
        var d = (ub.Position - ua.Position).Length;
        if (d < minDist) worst = Fix64.Max(worst, minDist - d);
    }
if (worst > maxOverlapDepth)
{
    Console.Error.WriteLine($"ASSERT FAIL: worst overlap {worst} exceeds {maxOverlapDepth}");
    return 1;
}
if (creditIsFaction >= 0 && econ.Credits(creditIsFaction) != creditIsValue)
{
    Console.Error.WriteLine($"ASSERT FAIL: faction {creditIsFaction} credits {econ.Credits(creditIsFaction)} != {creditIsValue}");
    return 1;
}
if (assert.ValueKind != JsonValueKind.Undefined && assert.TryGetProperty("buildingCountIs", out var bcEl))
{
    var want = bcEl.GetProperty("count").GetInt32();
    var alive = units.Units.Count(u => u.Building != null && u.Hp.Raw > 0);
    var constructing = units.Units.Count(u => u.Building is { ConstructionRemaining: > 0 });
    if (alive != want)
    {
        Console.Error.WriteLine($"ASSERT FAIL: buildings alive {alive} (constructing {constructing}) != {want}");
        return 1;
    }
}
if (assert.ValueKind != JsonValueKind.Undefined && assert.TryGetProperty("nonBuildingUnitCountIs", out var utEl))
{
    var faction = utEl.GetProperty("faction").GetInt32();
    var want = utEl.GetProperty("count").GetInt32();
    var alive = units.Units.Count(u => u.Faction == faction && u.Building == null && u.Hp.Raw > 0);
    if (alive != want)
    {
        Console.Error.WriteLine($"ASSERT FAIL: faction {faction} non-building units {alive} != {want}");
        return 1;
    }
}

if (assert.ValueKind != JsonValueKind.Undefined && assert.TryGetProperty("matchWinner", out var mwEl))
{
    // T06: the match must be decided by the end of the run, for this faction (-1 = draw)
    var want = mwEl.GetInt32();
    if (!match.Over || match.Winner != want)
    {
        Console.Error.WriteLine($"ASSERT FAIL: match over={match.Over} winner={match.Winner} (want winner {want})");
        return 1;
    }
    Console.WriteLine($"match: winner={match.Winner} endTick={match.EndTick}");
}

var hash = world.StateHash();
Console.WriteLine($"{Path.GetFileName(args[0])}: tick={world.Tick} units={units.Units.Count} hash={hash:x16}");

var expectIdx = Array.IndexOf(args, "--expect");
if (expectIdx >= 0 && expectIdx + 1 < args.Length)
{
    var expected = Convert.ToUInt64(args[expectIdx + 1], 16);
    if (expected != hash) { Console.Error.WriteLine($"MISMATCH expected {expected:x16}"); return 1; }
    Console.WriteLine("hash matches");
}
return 0;

static string FindRepoRoot(string start)
{
    var dir = new DirectoryInfo(Path.GetDirectoryName(start)!);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "RTS.sln"))) dir = dir.Parent;
    return dir?.FullName ?? throw new InvalidDataException("RTS.sln not found above the scenario file");
}

// T25: optional typed-tile rects on the scenario map object (parity with tools/sim-host).
static void LoadTypedTiles(GameMap map, JsonElement mapEl)
{
    foreach (var (name, type) in new[]
             { ("cliff", TileType.Cliff), ("water", TileType.Water), ("bridge", TileType.Bridge) })
        if (mapEl.TryGetProperty(name, out var rects))
            foreach (var r in rects.EnumerateArray())
                map.SetTileRect(r[0].GetInt32(), r[1].GetInt32(), r[2].GetInt32(), r[3].GetInt32(), type);
}
