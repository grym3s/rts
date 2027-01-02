using Rts.Sim.Combat;
using Rts.Sim.Core;
using Rts.Sim.Match;
using Rts.Sim.Orders;
using Rts.Sim.World;
using Xunit;

namespace Rts.Tests;

public class MatchTests
{
    private static UnitProfile Profile(int faction, int hp = 60, int dmg = 10, int cd = 12)
        => new(faction, Fix64.FromInt(hp), Fix64.FromInt(8), Fix64.FromInt(dmg), Fix64.FromInt(4), cd,
            ArmorClass.Infantry, DamageType.Energy);

    private static (SimWorld w, UnitStore u, MatchState m) World()
    {
        var w = new SimWorld(1);
        var u = new UnitStore();
        var o = new Dictionary<EntityId, MoveOrder>();
        var m = new MatchState();
        var map = new GameMap(24, 24);
        w.Systems.Add((_, due) => OrderSystem.ApplyCommands(o, due, u.Find));
        w.Systems.Add((_, due) => Rts.Sim.Navigation.NavigationSystem.Step(map, u, o));
        w.Systems.Add((sw, due) => CombatSystem.Step(u, o, sw.Tick, sw));
        w.Systems.Add((_, due) => u.DespawnDead());
        w.Systems.Add((sw, due) => MatchSystem.Step(sw, u, m));
        return (w, u, m);
    }

    private static FixVec2 At(int x, int y) => new(Fix64.FromInt(x), Fix64.FromInt(y));

    [Fact]
    public void LastFactionStandingWinsAndOneEventIsEmitted()
    {
        var (w, units, m) = World();
        units.Spawn(w.Ids.Next(), At(2, 2), Fix64.One, Fix64.FromInt(1), Profile(0, dmg: 30));
        units.Spawn(w.Ids.Next(), At(5, 2), Fix64.One, Fix64.FromInt(1), Profile(1, hp: 30, dmg: 0));

        w.Step(Array.Empty<Command>()); // guard fires, one shot kills
        Assert.True(m.Over);
        Assert.Equal(0, m.Winner);
        Assert.Equal(0, m.EndTick);
        Assert.Contains(w.Events, e => e.Kind == SimEventKind.MatchEnded && e.Faction == 0);

        w.Step(Array.Empty<Command>());
        Assert.DoesNotContain(w.Events, e => e.Kind == SimEventKind.MatchEnded); // emitted once
        Assert.True(m.Over);
    }

    [Fact]
    public void LosingYourLastUnitLosesTheMatch()
    {
        var (w, units, m) = World();
        units.Spawn(w.Ids.Next(), At(2, 2), Fix64.One, Fix64.FromInt(1), Profile(0, hp: 10, dmg: 0));
        units.Spawn(w.Ids.Next(), At(5, 2), Fix64.One, Fix64.FromInt(1), Profile(1, dmg: 10));
        w.Step(Array.Empty<Command>());
        Assert.True(m.Over);
        Assert.Equal(1, m.Winner);
    }

    [Fact]
    public void StoreOrderDecidesAnEvenTradeAndPresetDeadDoNotCount()
    {
        var (w, units, m) = World();
        units.Spawn(w.Ids.Next(), At(2, 2), Fix64.One, Fix64.FromInt(1), Profile(0, hp: 10, dmg: 10));
        units.Spawn(w.Ids.Next(), At(5, 2), Fix64.One, Fix64.FromInt(1), Profile(1, hp: 10, dmg: 10));
        w.Step(Array.Empty<Command>());
        // unit 0 fires first and kills 1 before it can answer: not a draw under store order
        Assert.True(m.Over);
        Assert.Equal(0, m.Winner);

        var (w2, units2, m2) = World();
        units2.Spawn(w2.Ids.Next(), At(2, 2), Fix64.One, Fix64.FromInt(1), Profile(0, hp: 10, dmg: 0));
        units2.Spawn(w2.Ids.Next(), At(5, 2), Fix64.One, Fix64.FromInt(1), Profile(1, hp: 10, dmg: 0));
        units2.Units[0].Hp = Fix64.Zero; // both sides wiped in the same tick
        units2.Units[1].Hp = Fix64.Zero;
        w2.Step(Array.Empty<Command>());
        Assert.False(m2.Over); // nobody was ever seen alive: not a match yet
    }

    [Fact]
    public void BothSidesGoneAfterBeingSeenIsADraw()
    {
        var (w, units, m) = World();
        var a = units.Spawn(w.Ids.Next(), At(2, 2), Fix64.One, Fix64.FromInt(1), Profile(0, dmg: 0));
        var b = units.Spawn(w.Ids.Next(), At(20, 20), Fix64.One, Fix64.FromInt(1), Profile(1, dmg: 0));
        w.Step(Array.Empty<Command>());
        Assert.False(m.Over);
        a.Hp = Fix64.Zero;
        b.Hp = Fix64.Zero;
        w.Step(Array.Empty<Command>());
        Assert.True(m.Over);
        Assert.Equal(-1, m.Winner);
    }

    private static Unit Building(SimWorld w, UnitStore units, int faction, string id, int x)
    {
        var u = units.Spawn(w.Ids.Next(), At(x, 20), Fix64.Zero, Fix64.FromInt(1), Profile(faction, dmg: 0));
        u.Building = new Rts.Sim.Production.BuildingState { Id = id };
        return u;
    }

    [Theory]
    [InlineData("nothing", true)]       // a hidden straggler does not keep a side in
    [InlineData("oil rig", true)]       // nor does a captured rig
    [InlineData("other building", false)]
    [InlineData("building site", false)]
    [InlineData("mcv", false)]
    public void A_side_that_has_lost_its_base_is_out_even_with_units_left(string left, bool over)
    {
        var (w, units, m) = World();
        Building(w, units, 0, "coalition-construction-yard", 2);
        var yard = Building(w, units, 1, "hegemony-construction-yard", 20);
        units.Spawn(w.Ids.Next(), At(20, 2), Fix64.One, Fix64.FromInt(1), Profile(1, dmg: 0));
        if (left == "oil rig") Building(w, units, 1, "neutral-oil-derrick", 12);
        if (left == "other building") Building(w, units, 1, "hegemony-furnace", 12);
        if (left == "building site") Building(w, units, 1, "hegemony-furnace", 12).Building!.ConstructionRemaining = 100;
        if (left == "mcv") units.Spawn(w.Ids.Next(), At(12, 12), Fix64.One, Fix64.FromInt(1), Profile(1, dmg: 0) with { DeploysTo = "hegemony-construction-yard" });
        w.Step(Array.Empty<Command>());
        Assert.False(m.Over);
        yard.Hp = Fix64.Zero;
        w.Step(Array.Empty<Command>());
        Assert.Equal(over, m.Over);
        if (over) Assert.Equal(0, m.Winner);
    }

    [Fact]
    public void Losing_the_mcv_before_it_deploys_loses_the_match()
    {
        var (w, units, m) = World();
        Building(w, units, 0, "coalition-construction-yard", 2);
        var mcv = units.Spawn(w.Ids.Next(), At(12, 12), Fix64.One, Fix64.FromInt(1), Profile(1, dmg: 0) with { DeploysTo = "hegemony-construction-yard" });
        units.Spawn(w.Ids.Next(), At(20, 2), Fix64.One, Fix64.FromInt(1), Profile(1, dmg: 0));
        w.Step(Array.Empty<Command>());
        mcv.Hp = Fix64.Zero;
        w.Step(Array.Empty<Command>());
        Assert.True(m.Over);
        Assert.Equal(0, m.Winner);
    }

    [Fact]
    public void A_side_knocked_out_of_a_three_way_match_is_out_while_the_others_fight_on()
    {
        var (w, units, m) = World();
        Building(w, units, 0, "coalition-construction-yard", 2);
        Building(w, units, 1, "hegemony-construction-yard", 12);
        var mcv = units.Spawn(w.Ids.Next(), At(20, 20), Fix64.One, Fix64.FromInt(1), Profile(2, dmg: 0) with { DeploysTo = "ascendant-construction-yard" });
        w.Step(Array.Empty<Command>());
        Assert.Equal(-1, m.OutAt(2));
        mcv.Hp = Fix64.Zero;
        w.Step(Array.Empty<Command>());
        Assert.False(m.Over);
        Assert.Equal(1, m.OutAt(2));
        Assert.Equal(-1, m.OutAt(0));
        w.Step(Array.Empty<Command>());
        Assert.Equal(1, m.OutAt(2)); // the tick it happened, not the latest one

        Building(w, units, 2, "ascendant-conduit", 20);
        w.Step(Array.Empty<Command>());
        Assert.Equal(-1, m.OutAt(2)); // a base again: back in
    }

    [Fact]
    public void SingleFactionWorldNeverEnds()
    {
        var (w, units, m) = World();
        units.Spawn(w.Ids.Next(), At(2, 2), Fix64.One, Fix64.FromInt(1), Profile(0));
        for (var i = 0; i < 5; i++) w.Step(Array.Empty<Command>());
        Assert.False(m.Over);
    }

    [Fact]
    public void CombatEmitsShotWithAmountAndDeathWithKiller()
    {
        var (w, units, _) = World();
        var a = units.Spawn(w.Ids.Next(), At(2, 2), Fix64.One, Fix64.FromInt(1), Profile(0, dmg: 25, cd: 1));
        var b = units.Spawn(w.Ids.Next(), At(5, 2), Fix64.One, Fix64.FromInt(1), Profile(1, hp: 40, dmg: 0));

        w.Step(Array.Empty<Command>());
        var shot = Assert.Single(w.Events, e => e.Kind == SimEventKind.Shot);
        Assert.Equal(a.Id, shot.Subject);
        Assert.Equal(b.Id, shot.Target);
        Assert.Equal(Fix64.FromInt(25), shot.Amount);
        Assert.DoesNotContain(w.Events, e => e.Kind == SimEventKind.Death);

        w.Step(Array.Empty<Command>()); // cooldown 1: fires again next tick, 15 hp left -> dead
        var death = Assert.Single(w.Events, e => e.Kind == SimEventKind.Death);
        Assert.Equal(b.Id, death.Subject);
        Assert.Equal(a.Id, death.Target);
        Assert.Equal(1, death.Faction);
    }

    [Fact]
    public void Losing_yard_without_builder_starts_5min_countdown_and_removes_forces_on_expiry()
    {
        var (w, units, m) = World();
        Building(w, units, 0, "coalition-construction-yard", 2);
        var yard = Building(w, units, 1, "hegemony-construction-yard", 20);
        var furnace = Building(w, units, 1, "hegemony-furnace", 16);
        var rig = Building(w, units, 1, "neutral-oil-derrick", 12);
        var tank = units.Spawn(w.Ids.Next(), At(18, 2), Fix64.One, Fix64.FromInt(1), Profile(1, dmg: 0));
        w.Step(Array.Empty<Command>());
        Assert.Equal(-1, m.YardCountdownLeft(1, w.Tick));

        // Destroy yard: faction 1 still has a furnace + tank + captured oil rig, but no yard/MCV/war factory.
        yard.Hp = Fix64.Zero;
        w.Step(Array.Empty<Command>());
        Assert.False(m.Over);
        Assert.True(m.YardCountdownLeft(1, w.Tick) > 0);

        // Step through the 5-minute countdown (6000 ticks)
        for (var i = 0; i < MatchSystem.NoYardCountdownTicks; i++)
            w.Step(Array.Empty<Command>());

        Assert.True(m.Over);
        Assert.Equal(0, m.Winner);
        Assert.DoesNotContain(units.Units, u => u.Faction == 1);
        Assert.Null(units.Find(furnace.Id));
        Assert.Null(units.Find(tank.Id));
        // Captured neutral oil rig reverts to Neutral rather than disappearing
        Assert.Equal(Factions.Neutral, units.Find(rig.Id)!.Faction);
    }

    [Fact]
    public void War_factory_or_mcv_prevents_no_yard_countdown()
    {
        var (w, units, m) = World();
        Building(w, units, 0, "coalition-construction-yard", 2);
        var yard = Building(w, units, 1, "hegemony-construction-yard", 20);
        Building(w, units, 1, "hegemony-war-factory", 16);
        w.Step(Array.Empty<Command>());

        yard.Hp = Fix64.Zero;
        w.Step(Array.Empty<Command>());
        Assert.Equal(-1, m.YardCountdownLeft(1, w.Tick));
    }

    [Fact]
    public void Paid_building_self_repair_heals_and_spends_credits()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var bcat = Rts.Sim.Units.BuildingCatalog.LoadFromDirectory(Path.Combine(repoRoot, "content", "buildings"));
        var ucat = Rts.Sim.Units.UnitCatalog.LoadFromDirectory(Path.Combine(repoRoot, "content", "units"));
        var w = new SimWorld(1);
        var units = new UnitStore();
        var map = new GameMap(32, 32);
        var econ = new Rts.Sim.Economy.EconomyStore(2000);
        var power = new Rts.Sim.Power.PowerStore();
        w.Systems.Add((sw, due) => Rts.Sim.Production.ProductionSystem.Step(bcat, ucat, units, map, sw.Ids, due,
            (f, a) => econ.TrySpend(f, a), (f, a) => { econ.Deposit(f, a); return true; }, power, sw.Tick, events: sw));

        var yard = Rts.Sim.Production.ProductionSystem.SpawnStructure(bcat, units, map, w.Ids, "hegemony-construction-yard", 10, 10);
        yard.Faction = 1;
        yard.Hp = yard.MaxHp / Fix64.FromInt(2);
        var startHp = yard.Hp;
        var startCredits = econ.Credits(1);

        w.Step(new Command[] { new RepairBuildingCommand(w.Tick, 1, yard.Id, true) });
        Assert.True(yard.Building!.SelfRepairing);

        for (var i = 0; i < 400; i++)
            w.Step(Array.Empty<Command>());

        Assert.Equal(yard.MaxHp, yard.Hp);
        Assert.False(yard.Building.SelfRepairing);
        Assert.True(econ.Credits(1) < startCredits);
        Assert.True(yard.Hp > startHp);
    }

    [Fact]
    public void Lookout_towers_have_radar_sight_and_low_target_priority()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var bcat = Rts.Sim.Units.BuildingCatalog.LoadFromDirectory(Path.Combine(repoRoot, "content", "buildings"));
        foreach (var id in new[] { "hegemony-watchtower", "coalition-spotter-post", "ascendant-sensor-tower" })
        {
            var bp = bcat.Get(id);
            Assert.Equal(Fix64.FromInt(22), bp.Sight);
            Assert.Equal(Fix64.FromInt(22), bp.Ability!.RadarRadius);
            Assert.True(bp.Ability.LowPriority);
            Assert.Null(bp.Gun);
            Assert.True(bp.Cost <= 200);
        }

        // LowPriority test: shooter prefers a farther normal target over a closer lookout tower,
        // and still destroys the lookout tower once no normal target remains.
        var (w, units, _) = World();
        var shooter = units.Spawn(w.Ids.Next(), At(2, 2), Fix64.Zero, Fix64.FromInt(1), Profile(0, dmg: 30, cd: 1) with { Range = Fix64.FromInt(8) });
        var tower = units.Spawn(w.Ids.Next(), At(4, 2), Fix64.Zero, Fix64.FromInt(1),
            Profile(1, hp: 30, dmg: 0) with { Ability = new Abilities { RadarRadius = Fix64.FromInt(22), LowPriority = true } });
        var soldier = units.Spawn(w.Ids.Next(), At(7, 2), Fix64.Zero, Fix64.FromInt(1), Profile(1, hp: 30, dmg: 0));

        w.Step(Array.Empty<Command>());
        Assert.Null(units.Find(soldier.Id));   // shot normal target first despite tower being closer
        Assert.NotNull(units.Find(tower.Id));

        w.Step(Array.Empty<Command>());
        Assert.Null(units.Find(tower.Id));     // now shoots the lookout tower since it's the only target left
    }
}
