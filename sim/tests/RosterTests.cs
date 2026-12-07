using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Rts.Sim.Core;
using Rts.Sim.Orders;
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

    /// <summary>canon: Phase reduces declared damage by 15% — Glaive 18 -> 15.3, Oracle 30 ->
    /// 25.5, Seer 50 -> 42.5. A dps tax touches only damage: HP stays declared.</summary>
    [Fact]
    public void PhaseUnit_phaseDpsTax_appliedAtCatalogLoad()
    {
        Assert.True(UnitsCat.Get("glaive").Phases);
        Assert.Equal(Fix64.FromDouble(15.3), UnitsCat.Get("glaive").Damage);
        Assert.Equal(Fix64.FromInt(110), UnitsCat.Get("glaive").Hp);
        Assert.Equal(Fix64.FromDouble(25.5), UnitsCat.Get("oracle").Damage);
        Assert.Equal(Fix64.FromDouble(42.5), UnitsCat.Get("seer").Damage);
    }

    /// <summary>canon: Phase Turret — 500 HP, pays the same 15% as the units -> 425.</summary>
    [Fact]
    public void PhaseBuilding_phaseHpTax_appliedAtCatalogLoad()
    {
        Assert.Equal(Fix64.FromDouble(425), BuildingsCat.Get("ascendant-phase-turret").Hp);
    }

    /// <summary>The tax is per-unit, not faction-wide: a non-Phase unit keeps its declared
    /// stats exactly (rifleman: 60 HP).</summary>
    [Fact]
    public void NonPhaseUnit_keepsDeclaredStats()
    {
        Assert.False(UnitsCat.Get("rifleman").Phases);
        Assert.Equal(Fix64.FromInt(60), UnitsCat.Get("rifleman").Hp);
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

    /// <summary>Roster roll-out: a carrier launches its aircraft into the air (the carrier pattern,
    /// sim/combat Carriers). The gunship appears with the carrier as its owner.</summary>
    [Fact]
    public void RosterRollout_carrierLaunchesAircraft()
    {
        var a = new Arena();
        var carrier = a.Unit("bastion-carrier", 1, 20, 20);
        a.Run(200); // wing 3, rebuild 8s = 160t: first craft spawns within this window
        var craft = a.M.Units.Units.FirstOrDefault(u => u.CarrierId == carrier.Id && u.Hp.Raw > 0);
        Assert.NotNull(craft);
        Assert.Equal("bastion-gunship", craft!.TypeId);
        Assert.Equal(MoveDomain.Air, craft.Domain);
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
