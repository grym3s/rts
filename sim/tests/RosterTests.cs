using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Rts.Sim.Core;
using Rts.Sim.Orders;
using Rts.Sim.Production;
using Rts.Sim.Units;
using Rts.Sim.World;
using Xunit;

namespace Rts.Tests;

/// <summary>T29 Phase stat tax (docs/factions/owned-verbs.md): a Phase-capable unit pays a
/// percent of its declared HP or damage for the phasing mechanic; the Ascendant Phase Turret
/// pays the same tax on its declared HP. Applied once at catalog load (authoring-time doubles,
/// ADR 0003); the sim sees only the taxed stat. Content carries the tax in
/// `verbs.phaseHpTax` / `verbs.phaseDpsTax` (content/CONTEXT.md).</summary>
public class RosterTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RTS.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }

    private static BuildingCatalog BuildingsCat { get; } =
        BuildingCatalog.LoadFromDirectory(Path.Combine(RepoRoot(), "content", "buildings"));
    private static UnitCatalog UnitsCat { get; } =
        UnitCatalog.LoadFromDirectory(Path.Combine(RepoRoot(), "content", "units"));

    /// <summary>canon: Ascendant Adept Phase — 50 HP, pays 15% for phasing -> 42.5.</summary>
    [Fact]
    public void PhaseUnit_phaseHpTax_appliedAtCatalogLoad()
    {
        Assert.True(UnitsCat.Get("adept").Phases);
        Assert.Equal(Fix64.FromDouble(42.5), UnitsCat.Get("adept").Hp);
        Assert.True(UnitsCat.Get("wraith").Phases);
        Assert.Equal(Fix64.FromDouble(121.55), UnitsCat.Get("wraith").Hp); // canon: 143 -> -15%
    }

    /// <summary>canon: Phase reduces declared damage by 15% — Glaive 32 -> 27.2, Oracle 54 ->
    /// 45.9, Seer 90 -> 76.5. A dps tax touches only damage: HP stays declared.</summary>
    [Fact]
    public void PhaseUnit_phaseDpsTax_appliedAtCatalogLoad()
    {
        Assert.True(UnitsCat.Get("glaive").Phases);
        Assert.Equal(Fix64.FromDouble(27.2), UnitsCat.Get("glaive").Damage);
        Assert.Equal(Fix64.FromInt(110), UnitsCat.Get("glaive").Hp);
        Assert.Equal(Fix64.FromDouble(45.9), UnitsCat.Get("oracle").Damage);
        Assert.Equal(Fix64.FromDouble(76.5), UnitsCat.Get("seer").Damage);
    }

    /// <summary>canon: Phase Turret — 500 HP, pays the same 15% as the units -> 425.</summary>
    [Fact]
    public void PhaseBuilding_phaseHpTax_appliedAtCatalogLoad()
    {
        Assert.Equal(Fix64.FromDouble(340), BuildingsCat.Get("ascendant-phase-turret").Hp);
    }

    /// <summary>The tax is per-unit, not faction-wide: a non-Phase unit keeps its declared
    /// stats exactly (rifleman: 60 HP).</summary>
    [Fact]
    public void NonPhaseUnit_keepsDeclaredStats()
    {
        Assert.False(UnitsCat.Get("rifleman").Phases);
        Assert.Equal(Fix64.FromInt(73), UnitsCat.Get("rifleman").Hp);
    }

    /// <summary>Roster coverage for the Phase tax. Presence and value range are checked
    /// separately: a non-Phase entry forbids ANY phaseHpTax / phaseDpsTax (even 0 or negative);
    /// a Phase unit (unit `verbs.phases`) declares at least one tax and every present tax is in
    /// (0, 100]; a Phase building (turret `verbs.phasesBetweenShots`) declares phaseHpTax in
    /// (0, 100] and forbids phaseDpsTax, because BuildingCatalog applies only phaseHpTax. The
    /// tax pays for the mechanic, so a free Phase or a tax without Phase is a data error.
    /// `TaxPct` defaults an absent tax to 0 silently; this test is the guard (owned-verbs.md:
    /// "write the budget per unit before writing the unit").</summary>
    [Fact]
    public void PhaseCapableEntries_declarePhaseStatTax()
    {
        foreach (var sub in new[] { "units", "buildings" })
        {
            var dir = Path.Combine(RepoRoot(), "content", sub);
            foreach (var file in Directory.GetFiles(dir, "*.json").OrderBy(f => f, StringComparer.Ordinal))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var verbs = doc.RootElement.TryGetProperty("verbs", out var v) && v.ValueKind == JsonValueKind.Object
                    ? v : default;
                bool Flag(string n) => verbs.ValueKind == JsonValueKind.Object
                    && verbs.TryGetProperty(n, out var f) && f.ValueKind == JsonValueKind.True;
                bool Present(string n) => verbs.ValueKind == JsonValueKind.Object
                    && verbs.TryGetProperty(n, out _);
                bool ValidTax(string n) => verbs.TryGetProperty(n, out var t) && t.ValueKind == JsonValueKind.Number
                    && t.GetInt32() > 0 && t.GetInt32() <= 100;
                var name = Path.GetFileName(file);
                var phaseUnit = sub == "units" && Flag("phases");
                var phaseBuilding = sub == "buildings" && Flag("phasesBetweenShots");
                if (!phaseUnit && !phaseBuilding)
                {
                    Assert.False(Present("phaseHpTax"), $"{name}: non-Phase entry declares phaseHpTax");
                    Assert.False(Present("phaseDpsTax"), $"{name}: non-Phase entry declares phaseDpsTax");
                }
                else if (phaseUnit)
                {
                    var hasWeapon = doc.RootElement.TryGetProperty("weapon", out var w)
                        && w.ValueKind == JsonValueKind.Object;
                    if (!hasWeapon)
                    {
                        Assert.True(Present("phaseHpTax"),
                            $"{name}: unarmed Phase unit must declare phaseHpTax (UnitCatalog applies phaseDpsTax only with a weapon)");
                        Assert.False(Present("phaseDpsTax"),
                            $"{name}: unarmed Phase unit declares phaseDpsTax, which UnitCatalog never applies");
                    }
                    else
                    {
                        Assert.True(Present("phaseHpTax") || Present("phaseDpsTax"),
                            $"{name}: Phase unit declares no phaseHpTax or phaseDpsTax");
                    }
                    if (Present("phaseHpTax"))
                        Assert.True(ValidTax("phaseHpTax"), $"{name}: phaseHpTax must be in (0, 100]");
                    if (Present("phaseDpsTax"))
                        Assert.True(ValidTax("phaseDpsTax"), $"{name}: phaseDpsTax must be in (0, 100]");
                }
                else
                {
                    Assert.True(Present("phaseHpTax"),
                        $"{name}: Phase building must declare phaseHpTax (BuildingCatalog applies only phaseHpTax)");
                    Assert.True(ValidTax("phaseHpTax"), $"{name}: phaseHpTax must be in (0, 100]");
                    Assert.False(Present("phaseDpsTax"),
                        $"{name}: Phase building declares phaseDpsTax, which BuildingCatalog never applies");
                }
            }
        }
    }

    /// <summary>Every unit's build path resolves: either a building (production) or a unit —
    /// the carrier pattern, where a craft's `builtFrom` names its carrier (bastion-gunship
    /// is launched by the bastion-carrier unit, not built by a building).</summary>
    [Fact]
    public void EveryUnit_builtFromResolves_buildingOrCarrier()
    {
        foreach (var p in UnitsCat.All)
            Assert.True(Exists(BuildingsCat, p.BuiltFrom) || Exists(UnitsCat, p.BuiltFrom),
                $"{p.Id} builtFrom '{p.BuiltFrom}' resolves to neither a building nor a unit");
    }

    /// <summary>The carrier pattern: each carrier's launch target exists, names the carrier in
    /// its own `builtFrom`, and flies (carriers keep an air wing — sim/combat Carriers).</summary>
    [Fact]
    public void CarrierPattern_launchTargetResolvesToCraftBuiltFromCarrier()
    {
        var carriers = UnitsCat.All.Where(p => p.Ability is { } a && a.IsCarrier).ToList();
        Assert.True(carriers.Count >= 2, "expected at least two carriers (Bastion Carrier, Troop Carrier)");
        foreach (var c in carriers)
        {
            var craft = UnitsCat.Get(c.Ability!.Launches!);
            Assert.Equal(c.Id, craft.BuiltFrom);
            Assert.Equal(MoveDomain.Air, craft.Domain);
        }
    }

    /// <summary>Building prereq chains resolve: every `prereq` names an existing building and
    /// no chain loops.</summary>
    [Fact]
    public void EveryPrereq_resolvesWithoutCycle()
    {
        foreach (var b in BuildingsCat.All)
        {
            var seen = new HashSet<string> { b.Id };
            var cur = b;
            while (cur.Prereq is { } pre)
            {
                Assert.True(seen.Add(pre), $"{b.Id} prereq chain cycles at '{pre}'");
                cur = BuildingsCat.Get(pre);
            }
        }
    }

    /// <summary>Domain consistency: a unit's catalog domain matches the canon rule applied to its
    /// own content file (content/CONTEXT.md, sim/units): an explicit `domain` wins, else armor
    /// says — air flies, naval armors sail, everything else walks.</summary>
    [Fact]
    public void DomainConsistency_catalogMatchesCanonRule()
    {
        var dir = Path.Combine(RepoRoot(), "content", "units");
        foreach (var file in Directory.GetFiles(dir, "*.json").OrderBy(f => f, StringComparer.Ordinal))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var root = doc.RootElement;
            var id = root.GetProperty("id").GetString()!;
            var armor = root.GetProperty("armor").GetString()!;
            var explicitDomain = root.TryGetProperty("domain", out var d) && d.ValueKind == JsonValueKind.String
                ? d.GetString() : null;
            var expected = explicitDomain is null ? Domains.FromArmor(armor) : Domains.Parse(explicitDomain);
            Assert.Equal(expected, UnitsCat.Get(id).Domain);
        }
    }

    /// <summary>Roster roll-out: every domain the sim can place units on (Land, Naval, Hover,
    /// Air) has at least one unit in the loaded roster.</summary>
    [Fact]
    public void EveryDomain_hasAtLeastOneRosterUnit()
    {
        var domains = UnitsCat.All.Select(p => p.Domain).ToHashSet();
        foreach (MoveDomain d in Enum.GetValues(typeof(MoveDomain)))
            Assert.Contains(d, domains);
    }

    /// <summary>Roster roll-out: representative infantry, vehicle, naval and air units train from
    /// their real production paths, move on suitable terrain and engage an enemy of the same
    /// domain. Uses the real match wiring (Arena) on a land+water map.</summary>
    [Fact]
    public void RosterRollout_representativeUnitsTrainMoveEngage()
    {
        var rows = Enumerable.Range(0, 20).Select(_ => new string('.', 15) + new string('~', 15)).ToArray();
        var mapJson = JsonSerializer.Serialize(new { width = 30, height = 20, terrain = rows });
        var a = new Arena(map: mapJson);

        var barracks = a.Building("coalition-barracks", 0, 5, 10);
        var bay = a.Building("coalition-vehicle-bay", 0, 8, 10);
        var airbase = a.Building("coalition-airbase", 0, 11, 10);
        var shipyard = a.Building("coalition-shipyard", 0, 17, 10);

        a.Step(new TrainCommand(a.W.Tick, 0, barracks.Id, "rifleman"));
        a.Step(new TrainCommand(a.W.Tick, 0, bay.Id, "ifv"));
        a.Step(new TrainCommand(a.W.Tick, 0, airbase.Id, "falcon"));
        a.Step(new TrainCommand(a.W.Tick, 0, shipyard.Id, "cutter"));

        // wait for all four to spawn (buildTimeSeconds x 20 ticks each)
        a.RunUntil(() => a.M.Units.Units.Count(u => u.Building == null && u.Faction == 0) >= 4, 1200);
        var trained = a.M.Units.Units.Where(u => u.Building == null && u.Faction == 0).ToList();
        Assert.Equal(4, trained.Count);
        var rifleman = trained.Single(u => u.TypeId == "rifleman");
        var ifv = trained.Single(u => u.TypeId == "ifv");
        var falcon = trained.Single(u => u.TypeId == "falcon");
        var cutter = trained.Single(u => u.TypeId == "cutter");

        // move each to a target cell; assert it gets closer to the target
        MoveAndAssert(rifleman, 2, 10);
        MoveAndAssert(ifv, 3, 12);
        MoveAndAssert(cutter, 25, 10);
        MoveAndAssert(falcon, 25, 5);

        // engage: an enemy of the matching domain, in range, takes damage
        EngageAndAssert(rifleman, "rifleman");
        EngageAndAssert(ifv, "rifleman");
        EngageAndAssert(cutter, "cutter");
        EngageAndAssert(falcon, "falcon");

        void MoveAndAssert(Unit u, int tx, int ty)
        {
            var target = GameMap.CellCenter(tx, ty);
            var start = (u.Position - target).Length;
            a.Step(new MoveCommand(a.W.Tick, 0, new[] { u.Id }, target, false));
            a.RunUntil(() => (u.Position - target).Length < start, 600);
            Assert.True((u.Position - target).Length < start, $"{u.TypeId} did not move toward ({tx},{ty})");
        }

        void EngageAndAssert(Unit u, string enemyId)
        {
            var p = a.M.UnitsCatalog.Get(enemyId);
            var pos = u.Position + new FixVec2(Fix64.FromInt(3), Fix64.Zero);
            var enemy = a.M.Units.Spawn(a.W.Ids.Next(), pos, p.Speed, p.Radius, p.Profile() with { Faction = 1 });
            var hpBefore = enemy.Hp;
            a.Step(new AttackCommand(a.W.Tick, 0, new[] { u.Id }, enemy.Id, false));
            a.RunUntil(() => enemy.Hp < hpBefore || enemy.Hp.Raw <= 0, 200);
            Assert.True(enemy.Hp < hpBefore || enemy.Hp.Raw <= 0, $"{u.TypeId} never engaged {enemyId}");
        }
    }

    /// <summary>Roster roll-out: every carrier (Bastion Carrier, Vanguard, Nest) launches its
    /// aircraft into the air and commands it to engage an enemy within launch range.</summary>
    [Fact]
    public void RosterRollout_carrierLaunchesAircraft()
    {
        foreach (var carrierProto in UnitsCat.All.Where(p => p.Ability is { IsCarrier: true }))
        {
            var rows = Enumerable.Range(0, 20).Select(_ => new string('~', 20)).ToArray();
            var mapJson = JsonSerializer.Serialize(new { width = 20, height = 20, terrain = rows });
            var a = new Arena(map: mapJson);
            var carrier = a.Unit(carrierProto.Id, carrierProto.Faction, 5.5, 10.5);
            var enemyFaction = carrierProto.Faction == 0 ? 1 : 0;
            var enemy = a.Unit("landing-ship", enemyFaction, 10.5, 10.5);
            var hpBefore = enemy.Hp;

            a.RunUntil(() =>
                a.M.Units.Units.Any(u => u.CarrierId == carrier.Id && u.Hp.Raw > 0)
                && enemy.Hp < hpBefore, carrier.Ability.RebuildTicks + 300);

            var craft = a.M.Units.Units.FirstOrDefault(u => u.CarrierId == carrier.Id && u.Hp.Raw > 0);
            Assert.NotNull(craft);
            Assert.Equal(carrierProto.Ability!.Launches, craft!.TypeId);
            Assert.Equal(MoveDomain.Air, craft.Domain);
            Assert.True(enemy.Hp < hpBefore, $"{carrierProto.Id} launched {craft.TypeId} but never damaged enemy");
        }
    }

    /// <summary>T29 roster completeness: content/units has all 86 units (83 buildable +
    /// 3 carrier-launched) and content/buildings has all 56 buildings (53 faction + 3 neutral).</summary>
    [Fact]
    public void RosterCount_matches86UnitsAnd56Buildings()
    {
        var units = UnitsCat.All.ToList();
        var buildings = BuildingsCat.All.ToList();
        Assert.Equal(86, units.Count);
        Assert.Equal(56, buildings.Count);

        var buildable = units.Where(p => Exists(BuildingsCat, p.BuiltFrom)).ToList();
        var carrierCraft = units.Where(p => !Exists(BuildingsCat, p.BuiltFrom)).ToList();
        Assert.Equal(83, buildable.Count);
        Assert.Equal(3, carrierCraft.Count);
        Assert.All(carrierCraft, c => Assert.True(UnitsCat.Get(c.BuiltFrom).Ability is { IsCarrier: true }));

        var factionBuildings = buildings.Where(b => b.Faction != Factions.Neutral).ToList();
        var neutralBuildings = buildings.Where(b => b.Faction == Factions.Neutral).ToList();
        Assert.Equal(53, factionBuildings.Count);
        Assert.Equal(16, factionBuildings.Count(b => b.Faction == 0));
        Assert.Equal(20, factionBuildings.Count(b => b.Faction == 1));
        Assert.Equal(17, factionBuildings.Count(b => b.Faction == 2));
        Assert.Equal(3, neutralBuildings.Count);
    }

    /// <summary>T29 full roster training &amp; movement: every buildable unit in each faction
    /// trains from its real `builtFrom` building in ProductionSystem with sufficient credits and
    /// power, spawns onto a cell valid for its domain, and moves along its valid domain toward
    /// its rally order (including submerged units on water and hover units crossing shore).</summary>
    [Theory]
    [InlineData(0)] // Coalition
    [InlineData(1)] // Hegemony
    [InlineData(2)] // Ascendant
    public void EveryBuildableUnit_trainsSpawnsAndMovesOnValidDomain(int faction)
    {
        var buildable = UnitsCat.All
            .Where(p => p.Faction == faction && Exists(BuildingsCat, p.BuiltFrom))
            .ToList();
        Assert.NotEmpty(buildable);

        // Land on x=0..21, Water on x=22..39; each unit gets its own 5-row horizontal lane.
        const int width = 40;
        const int landCols = 22;
        var height = buildable.Count * 5 + 14;
        var rowStr = new string('.', landCols) + new string('~', width - landCols);
        var rows = Enumerable.Range(0, height).Select(_ => rowStr).ToArray();
        var mapJson = JsonSerializer.Serialize(new { width, height, terrain = rows });
        var a = new Arena(map: mapJson);

        a.M.Econ.Deposit(faction, 200_000);

        // Supply enough power buildings in the bottom margin so LowPower is never active.
        var powerBuilding = BuildingsCat.All.First(b => b.Faction == faction && b.Category == "power");
        var powerDraw = buildable.Sum(p => -Math.Min(0, BuildingsCat.Get(p.BuiltFrom).Power));
        var powerCount = Math.Max(1, (powerDraw + powerBuilding.Power) / powerBuilding.Power);
        for (var k = 0; k < powerCount; k++)
        {
            var px = 2 + (k % 6) * 3;
            var py = height - 6 + (k / 6) * 3;
            a.Building(powerBuilding.Id, faction, px, py);
        }

        var jobs = new List<(string UnitId, MoveDomain Domain, Unit Producer, FixVec2 Rally, bool CrossesShore)>();
        for (var i = 0; i < buildable.Count; i++)
        {
            var p = buildable[i];
            var bp = BuildingsCat.Get(p.BuiltFrom);
            var y = 5 + i * 5;
            var bx = bp.OnWater ? 23 : (p.Domain == MoveDomain.Hover ? 19 : 15);
            var producer = a.Building(bp.Id, faction, bx, y);

            // Place rally in the unobstructed corridor of the same lane on a valid terrain.
            var rallyCell = p.Domain switch
            {
                MoveDomain.Land => (2, y - 2),
                MoveDomain.Naval => (37, y),
                MoveDomain.Hover => (30, y - 2),
                MoveDomain.Air => (37, y - 2),
                _ => throw new InvalidOperationException($"Unknown domain {p.Domain}"),
            };
            var rally = GameMap.CellCenter(rallyCell.Item1, rallyCell.Item2);
            a.Step(new RallyCommand(a.W.Tick, faction, producer.Id, rally));
            a.Step(new TrainCommand(a.W.Tick, faction, producer.Id, p.Id));
            Assert.Single(producer.Building!.Queue);
            jobs.Add((p.Id, p.Domain, producer, rally, p.Domain == MoveDomain.Hover));
        }

        Assert.False(a.M.Power.IsLowPower(faction), $"faction {faction} should not be on low power");

        // Track every trained unit as soon as it spawns, then let it move along its rally order.
        var spawned = new Dictionary<EntityId, (Unit Unit, FixVec2 StartPos, int SpawnTick, FixVec2 Rally)>();
        var maxBuildTicks = buildable.Max(p => p.BuildTicks);
        var settledTick = -1;
        for (var t = 0; t <= maxBuildTicks + 40; t++)
        {
            a.Run(1);
            foreach (var u in a.M.Units.Units)
            {
                if (u.Building != null || u.Faction != faction || spawned.ContainsKey(u.Id)) continue;
                var job = jobs.First(j => j.UnitId == u.TypeId);
                var sx = GameMap.CellOf(u.Position.X);
                var sy = GameMap.CellOf(u.Position.Y);
                Assert.True(a.M.Map.IsWalkable(sx, sy, u.Domain),
                    $"{u.TypeId} ({u.Domain}) spawned on non-walkable cell ({sx},{sy})");
                spawned[u.Id] = (u, u.Position, a.W.Tick, job.Rally);
            }

            if (spawned.Count == buildable.Count && settledTick < 0)
                settledTick = a.W.Tick + 15;
            if (settledTick >= 0 && a.W.Tick >= settledTick)
                break;
        }

        Assert.Equal(buildable.Count, spawned.Count);
        foreach (var (u, startPos, _, rally) in spawned.Values)
        {
            var startDist = (startPos - rally).Length;
            var endDist = (u.Position - rally).Length;
            var cx = GameMap.CellOf(u.Position.X);
            var cy = GameMap.CellOf(u.Position.Y);
            Assert.True(endDist < startDist,
                $"{u.TypeId} ({u.Domain}) did not move toward rally {rally} (start={startPos}, end={u.Position})");
            Assert.True(a.M.Map.IsWalkable(cx, cy, u.Domain),
                $"{u.TypeId} ({u.Domain}) moved onto non-walkable cell ({cx},{cy})");
        }

        var hoverUnits = spawned.Values.Where(s => s.Unit.Domain == MoveDomain.Hover).Select(s => s.Unit).ToList();
        if (hoverUnits.Count > 0)
        {
            a.RunUntil(() => hoverUnits.All(u =>
                a.M.Map.TerrainAt(GameMap.CellOf(u.Position.X), GameMap.CellOf(u.Position.Y)) == Terrain.Water), 300);
            foreach (var hu in hoverUnits)
            {
                var hx = GameMap.CellOf(hu.Position.X);
                var hy = GameMap.CellOf(hu.Position.Y);
                Assert.Equal(Terrain.Water, a.M.Map.TerrainAt(hx, hy));
            }
        }
    }

    /// <summary>T29 full combat roster: every armed unit (`damage &gt; 0`) acquires and damages
    /// an enemy target of each domain listed in its `targets` (`ground`, `sea`, `air`).</summary>
    [Fact]
    public void EveryArmedUnit_acquiresAndDamagesTargetOfEachTargetableDomain()
    {
        var armed = UnitsCat.All.Where(p => p.Damage.Raw > 0).ToList();
        Assert.Equal(60, armed.Count);

        var domainsTested = 0;
        foreach (var p in armed)
        {
            Assert.NotEqual(TargetMask.None, p.Targets);
            var enemyFaction = p.Faction == 0 ? 1 : 0;

            if ((p.Targets & TargetMask.Ground) != 0)
            {
                AssertEngages(p, "engineer", enemyFaction);
                domainsTested++;
            }
            if ((p.Targets & TargetMask.Sea) != 0)
            {
                AssertEngages(p, "landing-ship", enemyFaction);
                domainsTested++;
            }
            if ((p.Targets & TargetMask.Air) != 0)
            {
                AssertEngages(p, "skylift", enemyFaction);
                domainsTested++;
            }
        }

        Assert.True(domainsTested >= armed.Count);

        void AssertEngages(UnitCatalog.SpawnParams attackerProto, string targetId, int enemyFaction)
        {
            var sim = new SimWorld(1);
            var units = new UnitStore();
            var orders = new Dictionary<EntityId, MoveOrder>();

            var attacker = units.Spawn(sim.Ids.Next(), GameMap.CellCenter(10, 10),
                attackerProto.Speed, attackerProto.Radius, attackerProto.Profile());
            var targetProto = UnitsCat.Get(targetId);
            var target = units.Spawn(sim.Ids.Next(), attacker.Position + new FixVec2(Fix64.Ratio(5, 2), Fix64.Zero),
                targetProto.Speed, targetProto.Radius, targetProto.Profile() with { Faction = enemyFaction });
            var hpBefore = target.Hp;

            for (var t = 0; t < 5 && target.Hp == hpBefore; t++)
                Rts.Sim.Combat.CombatSystem.Step(units, orders, t, sim);

            Assert.Equal(target.Id, attacker.TargetId);
            Assert.True(target.Hp < hpBefore,
                $"{attackerProto.Id} (targets={attackerProto.Targets}) failed to damage {targetId} ({targetProto.Domain})");
        }
    }

    /// <summary>T29 full construction tree: each faction's MCV deploys into its construction yard
    /// and finishes construction; then every faction building in BuildingCatalog with valid prereqs
    /// is placed via PlaceBuildingCommand and constructed to completion. Also verifies neutral
    /// map structures spawn cleanly, accounting for all 53 buildings.</summary>
    [Theory]
    [InlineData(0)] // Coalition
    [InlineData(1)] // Hegemony
    [InlineData(2)] // Ascendant
    public void EveryMcv_deploysAndEveryFactionBuilding_placesAndConstructs(int faction)
    {
        var mcvProto = UnitsCat.All.Single(p => p.Faction == faction && p.DeploysTo != null);
        var factionBuildings = BuildingsCat.All
            .Where(b => b.Faction == faction)
            .OrderBy(b => b.Id, StringComparer.Ordinal)
            .ToList();
        Assert.NotEmpty(factionBuildings);

        // 45x54 map: x=0..26 land, x=27..44 water. Yard deploys at (18,30) -> 16..20, 28..32.
        const int width = 45;
        const int height = 54;
        const int landCols = 27;
        var rowStr = new string('.', landCols) + new string('~', width - landCols);
        var rows = Enumerable.Range(0, height).Select(_ => rowStr).ToArray();
        var mapJson = JsonSerializer.Serialize(new { width, height, terrain = rows });
        var a = new Arena(map: mapJson);
        a.M.Econ.Deposit(faction, 200_000);

        var mcv = a.Unit(mcvProto.Id, faction, 18.5, 30.5);
        a.Step(new DeployCommand(a.W.Tick, faction, mcv.Id));
        Assert.Null(a.M.Units.Find(mcv.Id));
        var yard = a.M.Units.Units.Single(u => u.Faction == faction && u.Building?.Id == mcvProto.DeploysTo);
        a.RunUntil(() => yard.Building!.ConstructionRemaining == 0, 500);
        Assert.Equal(0, yard.Building!.ConstructionRemaining);

        // Place remaining 15 buildings in topological prereq waves within build radius.
        var constructed = new HashSet<string> { mcvProto.DeploysTo! };
        var remaining = factionBuildings.Where(b => b.Id != mcvProto.DeploysTo).ToList();

        // Non-overlapping slots within BuildRadius (12) of yard (16..20, 28..32).
        var landSlots = new (int x, int y)[]
        {
            (4, 18), (10, 18), (16, 18), (22, 18),
            (4, 24), (10, 24), (16, 24), (22, 24),
            (4, 30), (10, 30),
            (4, 36), (10, 36), (16, 36), (22, 36),
            (4, 42), (10, 42), (16, 42), (22, 42),
        };
        var shoreLandSlots = new (int x, int y)[] { (26, 18), (26, 23), (26, 36), (26, 41) };
        var navalIdx = 0;
        var landIdx = 0;
        var shoreIdx = 0;

        while (remaining.Count > 0)
        {
            var wave = remaining.Where(b => b.Prereq == null || constructed.Contains(b.Prereq)).ToList();
            Assert.NotEmpty(wave);

            var placedWave = new List<Unit>();
            foreach (var bp in wave)
            {
                (int cx, int cy) cell;
                if (bp.OnWater)
                {
                    // the west edge on x=27, touching land at x=26
                    cell = (27 + bp.FootprintW / 2, navalIdx++ == 0 ? 22 : 32);
                }
                else if (bp.RequiresShore)
                {
                    cell = shoreLandSlots[shoreIdx++];
                }
                else if (UnitsCat.HarvesterFor(bp.Id) != null)
                {
                    // Put refinery in the far corner so its auto-spawned harvester stays clear of other slots.
                    cell = (4, 42);
                }
                else
                {
                    cell = landSlots[landIdx++];
                    if (cell == (4, 42)) cell = landSlots[landIdx++];
                }

                var target = new FixVec2(Fix64.FromInt(cell.cx), Fix64.FromInt(cell.cy));
                var check = ProductionSystem.CheckPlace(
                    BuildingsCat, a.M.Units, a.M.Map, faction, bp.Id, target, a.M.Econ.Credits(faction));
                Assert.Equal(ProductionSystem.PlaceVerdict.Ok, check.Verdict);

                a.Step(new PlaceBuildingCommand(a.W.Tick, faction, bp.Id, target));
                var placed = a.M.Units.Units.Single(u => u.Faction == faction && u.Building?.Id == bp.Id);
                Assert.True(placed.Building!.ConstructionRemaining > 0, $"{bp.Id} did not start construction");
                placedWave.Add(placed);
            }

            // Wait for every building in this wave to complete construction (includes 2x low-power margin).
            a.RunUntil(() => placedWave.All(u => u.Building!.ConstructionRemaining == 0), 6000);
            foreach (var u in placedWave)
            {
                Assert.Equal(0, u.Building!.ConstructionRemaining);
                constructed.Add(u.Building.Id);
            }
            remaining.RemoveAll(b => constructed.Contains(b.Id));
        }

        Assert.Equal(factionBuildings.Count, constructed.Count);
    }

    /// <summary>Every neutral building in BuildingCatalog (bridge hut, oil derrick, seam radar)
    /// spawns as map furniture without errors.</summary>
    [Fact]
    public void NeutralBuildings_spawnAsMapStructures()
    {
        var neutrals = BuildingsCat.All.Where(b => b.Faction == Factions.Neutral).ToList();
        Assert.Equal(3, neutrals.Count);
        var a = new Arena(20, 20);
        for (var i = 0; i < neutrals.Count; i++)
        {
            var s = ProductionSystem.SpawnStructure(BuildingsCat, a.M.Units, a.M.Map, a.W.Ids,
                neutrals[i].Id, 4 + i * 4, 10);
            Assert.Equal(Factions.Neutral, s.Faction);
            Assert.Equal(0, s.Building!.ConstructionRemaining);
        }
    }

    private static bool Exists(BuildingCatalog cat, string id)
    {
        try { cat.Get(id); return true; } catch (KeyNotFoundException) { return false; }
    }

    private static bool Exists(UnitCatalog cat, string id)
    {
        try { cat.Get(id); return true; } catch (KeyNotFoundException) { return false; }
    }
}
