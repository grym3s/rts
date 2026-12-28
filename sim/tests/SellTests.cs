using Rts.Sim.Core;
using Rts.Sim.Production;
using Rts.Sim.World;
using Xunit;

namespace Rts.Tests;

/// <summary>Selling buildings and switching them off (sim/production).</summary>
public class SellTests
{
    private static int Price(Arena a, string id) => a.M.BuildingsCatalog.Get(id).Cost;
    private static SellCommand Sell(Arena a, Unit b, int faction) => new(a.W.Tick, faction, b.Id);
    private static SwitchCommand Switch(Arena a, Unit b, int faction, bool on) => new(a.W.Tick, faction, b.Id, on);

    [Fact]
    public void A_sold_building_pays_half_goes_in_three_seconds_and_frees_its_ground()
    {
        var a = new Arena();
        a.Building("coalition-reactor", 0, 30, 30);
        var b = a.Building("coalition-refinery", 0, 20, 20);
        var before = a.M.Econ.Credits(0);
        a.Step(Sell(a, b, 0));
        a.Run(ProductionSystem.SellTicks - 2);
        Assert.NotNull(a.M.Units.Find(b.Id));
        Assert.Equal(before, a.M.Econ.Credits(0));
        Assert.False(a.M.Map.IsWalkable(20, 20));
        a.Run(3);
        Assert.Null(a.M.Units.Find(b.Id));
        Assert.Equal(before + Price(a, "coalition-refinery") / 2, a.M.Econ.Credits(0));
        Assert.True(a.M.Map.IsWalkable(20, 20));
        Assert.Contains(a.Seen, e => e.Kind == SimEventKind.Sold && e.Subject == b.Id && e.Faction == 0);
        Assert.DoesNotContain(a.Seen, e => e.Kind == SimEventKind.Death);
    }

    [Fact]
    public void A_damaged_building_pays_less_and_one_shot_down_first_pays_nothing()
    {
        var a = new Arena();
        a.Building("coalition-reactor", 0, 30, 30);
        var half = a.Building("coalition-barracks", 0, 20, 20);
        half.Hp = half.MaxHp / Fix64.FromInt(2);
        var lost = a.Building("coalition-barracks", 0, 10, 10);
        var before = a.M.Econ.Credits(0);
        a.Step(Sell(a, half, 0), Sell(a, lost, 0));
        a.Run(20);
        lost.Hp = Fix64.Zero;
        a.Run(ProductionSystem.SellTicks);
        Assert.Equal(before + Price(a, "coalition-barracks") / 4, a.M.Econ.Credits(0));
    }

    [Fact]
    public void Only_your_own_finished_buildings_can_be_sold_or_switched_and_only_once()
    {
        var a = new Arena();
        var theirs = a.Building("hegemony-furnace", 1, 20, 20);
        var site = a.Building("coalition-reactor", 0, 30, 30);
        site.Building!.ConstructionRemaining = 5000;
        var rig = a.Building("neutral-oil-derrick", 0, 10, 10); // captured map furniture
        a.Step(Sell(a, theirs, 0), Sell(a, site, 0), Sell(a, rig, 0), Switch(a, theirs, 0, false), Switch(a, rig, 0, false));
        foreach (var u in new[] { theirs, site, rig })
        {
            Assert.Equal(0, u.Building!.SellLeft);
            Assert.False(u.Building.Off);
        }
        a.Step(Sell(a, theirs, 1));
        a.Run(10);
        var left = theirs.Building!.SellLeft;
        a.Step(Sell(a, theirs, 1));
        Assert.Equal(left - 1, theirs.Building.SellLeft);
    }

    [Fact]
    public void Selling_gives_back_the_queue_and_lets_the_crew_out()
    {
        var a = new Arena();
        a.M.Econ.Deposit(1, 5000);
        for (var i = 0; i < 3; i++) a.Building("hegemony-furnace", 1, 6 + 5 * i, 40);
        var hall = a.Building("hegemony-conscription-hall", 1, 20, 20);
        var bunker = a.Building("hegemony-bunker", 1, 30, 20);
        var man = a.Unit("conscript", 1, 32.5, 20.5);
        a.Step(new LoadCommand(a.W.Tick, 1, new[] { man.Id }, bunker.Id));
        a.RunUntil(() => man.Inside == bunker.Id, 200);
        Assert.Equal(bunker.Id, man.Inside);
        var before = a.M.Econ.Credits(1);
        a.Step(new TrainCommand(a.W.Tick, 1, hall.Id, "conscript"), new TrainCommand(a.W.Tick, 1, hall.Id, "conscript"));
        Assert.True(a.M.Econ.Credits(1) < before);
        a.Step(Sell(a, hall, 1), Sell(a, bunker, 1));
        Assert.Equal(before, a.M.Econ.Credits(1));
        Assert.Equal(EntityId.None, man.Inside);
        a.Step(new LoadCommand(a.W.Tick, 1, new[] { man.Id }, bunker.Id)); // too late to get back in
        a.Run(ProductionSystem.SellTicks + 2);
        Assert.True(man.Hp.Raw > 0);
        Assert.Equal(EntityId.None, man.Inside);
        Assert.Null(a.M.Units.Find(hall.Id));
    }

    [Fact]
    public void A_captured_building_is_no_longer_for_sale()
    {
        var a = new Arena();
        var b = a.Building("hegemony-furnace", 1, 20, 20);
        a.Building("hegemony-furnace", 1, 40, 40);
        var eng = a.Unit("engineer", 0, 23.5, 20.5);
        a.Step(Switch(a, b, 1, false));
        a.Step(new CaptureCommand(a.W.Tick, 0, new[] { eng.Id }, b.Id));
        a.Step(Sell(a, b, 1));
        a.RunUntil(() => b.Faction == 0, ProductionSystem.SellTicks);
        Assert.Equal(0, b.Faction);
        a.Run(ProductionSystem.SellTicks * 2);
        Assert.NotNull(a.M.Units.Find(b.Id));
        Assert.True(b.Building!.Working);
    }

    [Fact]
    public void Switching_off_frees_power_for_the_rest()
    {
        var a = new Arena();
        var plant = a.Building("coalition-reactor", 0, 10, 10);
        var turret = a.Building("coalition-guard-turret", 0, 20, 20);
        var other = a.Building("coalition-guard-turret", 0, 26, 20);
        a.Step();
        var (supply, draw) = (a.M.Power.Supply(0), a.M.Power.Draw(0));
        a.Step(Switch(a, other, 0, false));
        a.Step();
        Assert.Equal((supply, draw / 2), (a.M.Power.Supply(0), a.M.Power.Draw(0)));
        a.Step(Switch(a, plant, 0, false));
        a.Step();
        Assert.Equal(0, a.M.Power.Supply(0));
        a.Step(Switch(a, plant, 0, true), Switch(a, other, 0, true));
        a.Step();
        Assert.Equal((supply, draw), (a.M.Power.Supply(0), a.M.Power.Draw(0)));
        Assert.True(turret.Building!.Working);
    }

    [Fact]
    public void A_turret_that_is_off_does_not_shoot_until_it_is_on_again()
    {
        var a = new Arena();
        a.Building("coalition-reactor", 0, 10, 10);
        var turret = a.Building("coalition-guard-turret", 0, 20, 20);
        a.Step(Switch(a, turret, 0, false));
        var target = a.Unit("engineer", 1, 26.5, 20.5);
        target.Hp = Fix64.FromInt(5000);
        var hp = target.Hp;
        a.Run(60);
        Assert.Equal(hp, target.Hp);
        a.Step(Switch(a, turret, 0, true));
        a.Run(60);
        Assert.True(target.Hp < hp);
    }

    [Fact]
    public void A_factory_that_is_off_stands_still_and_takes_no_orders()
    {
        var a = new Arena();
        a.M.Econ.Deposit(0, 5000);
        a.Building("coalition-reactor", 0, 10, 10);
        var barracks = a.Building("coalition-barracks", 0, 20, 20);
        a.Step(new TrainCommand(a.W.Tick, 0, barracks.Id, "rifleman"));
        a.Step(Switch(a, barracks, 0, false));
        var left = barracks.Building!.QueueHeadRemaining;
        a.Step(new TrainCommand(a.W.Tick, 0, barracks.Id, "rifleman"));
        a.Run(40);
        Assert.Equal(left, barracks.Building.QueueHeadRemaining);
        Assert.Single(barracks.Building.Queue);
        a.Step(Switch(a, barracks, 0, true));
        a.Run(10);
        Assert.True(barracks.Building.QueueHeadRemaining < left);
    }

    [Fact]
    public void Harvesters_wait_for_a_refinery_that_is_off()
    {
        var a = new Arena();
        a.Building("coalition-reactor", 0, 10, 10);
        var refinery = a.Building("coalition-refinery", 0, 20, 20);
        a.Step(Switch(a, refinery, 0, false));
        var truck = a.Unit("collector", 0, 24.5, 20.5);
        truck.Load = 500;
        truck.Carrying = true;
        var before = a.M.Econ.Credits(0);
        a.Run(100);
        Assert.Equal(before, a.M.Econ.Credits(0));
        a.Step(Switch(a, refinery, 0, true));
        a.RunUntil(() => !truck.Carrying, 200);
        Assert.Equal(before + 500, a.M.Econ.Credits(0));
    }

    [Fact]
    public void Both_states_are_part_of_the_world_hash()
    {
        ulong Hash(Func<Arena, Unit, Command>? order)
        {
            var a = new Arena();
            var b = a.Building("coalition-reactor", 0, 20, 20);
            if (order == null) a.Step(); else a.Step(order(a, b));
            return a.W.StateHash();
        }
        var (plain, off, sold) = (Hash(null), Hash((a, b) => Switch(a, b, 0, false)), Hash((a, b) => Sell(a, b, 0)));
        Assert.Equal(3, new[] { plain, off, sold }.Distinct().Count());
    }

    [Fact]
    public void Selling_a_building_reduces_power_immediately_and_refunds_half_cost_for_any_faction()
    {
        var a = new Arena();
        var conduit = a.Building("ascendant-conduit", 2, 10, 10); // +100 power
        var rift = a.Building("ascendant-rift", 2, 20, 20);       // -150 power, cost 3000
        a.Step();
        Assert.Equal(100, a.M.Power.Supply(2));
        Assert.Equal(150, a.M.Power.Draw(2));

        var creditsBefore = a.M.Econ.Credits(2);
        a.Step(Sell(a, rift, 2));
        a.Step(); // power drops immediately while selling
        Assert.Equal(0, a.M.Power.Draw(2));
        Assert.Equal(100, a.M.Power.Supply(2));
        a.Run(ProductionSystem.SellTicks);
        Assert.Equal(creditsBefore + 1500, a.M.Econ.Credits(2));

        // Selling Ascendant's last power building drops Supply back to 0 (not stuck at 100)
        a.Step(Sell(a, conduit, 2));
        a.Step();
        Assert.Equal(0, a.M.Power.Supply(2));
        Assert.Equal(0, a.M.Power.Draw(2));
    }
}
