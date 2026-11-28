using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Rts.Sim.Combat;
using Rts.Sim.Core;
using Rts.Sim.Economy;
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

    /// <summary>Per-domain sim pass: a representative unit of each domain spawns, 100 ticks step
    /// cleanly and it survives (idle roster units take no damage).</summary>
    [Fact]
    public void PerDomainSimPass_representativeUnitSurvives()
    {
        (MoveDomain Domain, string UnitId)[] reps =
        {
            (MoveDomain.Land, "rifleman"),
            (MoveDomain.Naval, "cutter"),
            (MoveDomain.Hover, "ripple"),
            (MoveDomain.Air, "falcon"),
        };
        var x = World();
        var spawned = new List<Unit>();
        var i = 0.0;
        foreach (var (domain, id) in reps)
        {
            var p = UnitsCat.Get(id);
            Assert.Equal(domain, p.Domain);
            spawned.Add(x.Units.Spawn(x.Sim.Ids.Next(),
                new FixVec2(Fix64.FromDouble(20 + i * 2), Fix64.FromDouble(24)), p.Speed, p.Radius,
                p.Profile() with { Faction = 0 }));
            i++;
        }
        x.Run(100);
        Assert.Equal(100, x.Sim.Tick);
        foreach (var u in spawned) Assert.True(u.Hp.Raw > 0, $"{u.Id} died during the sim pass");
    }

    private static bool Exists(BuildingCatalog cat, string id)
    {
        try { cat.Get(id); return true; } catch (KeyNotFoundException) { return false; }
    }

    private static bool Exists(UnitCatalog cat, string id)
    {
        try { cat.Get(id); return true; } catch (KeyNotFoundException) { return false; }
    }

    private sealed class W
    {
        public SimWorld Sim = null!;
        public UnitStore Units = null!;
        public Dictionary<EntityId, MoveOrder> Orders = null!;
        public EconomyStore Econ = null!;
        public void Step(params Command[] cmds)
        {
            Sim.Step(cmds);
        }
        public void Run(int n) { for (var i = 0; i < n; i++) Step(); }
    }

    private static W World()
    {
        var x = new W { Sim = new SimWorld(1), Units = new UnitStore(), Orders = new(), Econ = new EconomyStore() };
        var map = new GameMap(48, 48);
        x.Sim.Systems.Add((_, due) => OrderSystem.ApplyCommands(x.Orders, due, x.Units.Find));
        x.Sim.Systems.Add((sw, due) => ProductionSystem.Step(BuildingsCat, UnitsCat, x.Units, map, sw.Ids, due,
            (f, a) => x.Econ.TrySpend(f, a), (f, a) => { x.Econ.Deposit(f, a); return true; }, null, sw.Tick, null, sw));
        x.Sim.Systems.Add((sw, due) => CombatSystem.Step(x.Units, x.Orders, sw.Tick, sw));
        x.Sim.Systems.Add((_, due) => x.Units.DespawnDead());
        return x;
    }
}
