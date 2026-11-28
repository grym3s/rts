using Rts.Sim.Core;
using Rts.Sim.Orders;
using Rts.Sim.World;
using Xunit;

namespace Rts.Tests;

/// <summary>T40: stances (Guard / Pursue / Flee) and group formations with a shared pace.</summary>
public class StanceFormationTests
{
    private static FixVec2 P(double x, double y) => new(Fix64.FromDouble(x), Fix64.FromDouble(y));

    [Fact]
    public void Armed_units_start_on_guard_and_unarmed_on_flee()
    {
        var a = new Arena();
        Assert.Equal(Stance.Guard, a.Unit("rifleman", 0, 5.5, 5.5).Stance);
        Assert.Equal(Stance.Flee, a.Unit("engineer", 0, 7.5, 5.5).Stance);
    }

    [Fact]
    public void Guard_holds_its_spot_and_only_shoots_what_comes_into_reach()
    {
        var a = new Arena();
        var g = a.Unit("rifleman", 0, 10.5, 10.5);
        var foe = a.Unit("rifleman", 1, 16.5, 10.5); // in sight (8), out of reach (4 + radii)
        foe.Hp = Fix64.FromInt(10000);
        var at = g.Position;
        a.Run(60);
        Assert.Equal(at, g.Position);
        Assert.False(a.M.Orders.ContainsKey(g.Id));
        Assert.DoesNotContain(a.Seen, e => e.Kind == SimEventKind.Shot && e.Subject == g.Id);

        a.Step(new MoveCommand(a.W.Tick, 1, new[] { foe.Id }, P(13.5, 10.5), false)); // walks into reach
        a.RunUntil(() => a.Seen.Any(e => e.Kind == SimEventKind.Shot && e.Subject == g.Id), 200);
        Assert.Contains(a.Seen, e => e.Kind == SimEventKind.Shot && e.Subject == g.Id);
        Assert.True((g.Position - at).Length < Fix64.One); // fired from where it stood
    }

    [Fact]
    public void Pursue_walks_up_to_what_it_sees()
    {
        var a = new Arena();
        var g = a.Unit("rifleman", 0, 10.5, 10.5);
        g.Stance = Stance.Pursue;
        var foe = a.Unit("rifleman", 1, 16.5, 10.5);
        foe.Hp = Fix64.FromInt(10000);
        a.Run(10);
        Assert.True(g.Guarding);
        Assert.True(g.Position.X > Fix64.FromDouble(10.6));
    }

    [Fact]
    public void A_stance_command_sets_own_units_only_and_calls_off_an_automatic_chase()
    {
        var a = new Arena();
        var g = a.Unit("rifleman", 0, 10.5, 10.5);
        var theirs = a.Unit("rifleman", 1, 30.5, 30.5);
        a.Step(new StanceCommand(a.W.Tick, 0, new[] { g.Id, theirs.Id }, Stance.Pursue));
        Assert.Equal(Stance.Pursue, g.Stance);
        Assert.Equal(Stance.Guard, theirs.Stance);

        var foe = a.Unit("rifleman", 1, 16.5, 10.5);
        foe.Hp = Fix64.FromInt(10000);
        a.Run(5);
        Assert.True(a.M.Orders.ContainsKey(g.Id)); // chasing
        a.Step(new StanceCommand(a.W.Tick, 0, new[] { g.Id }, Stance.Guard));
        Assert.False(a.M.Orders.ContainsKey(g.Id));
        var at = g.Position;
        a.Run(30);
        Assert.True((g.Position - at).Length < Fix64.Ratio(1, 2));
    }

    [Fact]
    public void A_fleeing_unit_runs_to_the_nearest_friend_away_from_its_attacker()
    {
        var a = new Arena();
        var eng = a.Unit("engineer", 0, 12.5, 10.5);
        eng.Hp = Fix64.FromInt(10000); // the rifleman is faster: this is about where it runs, not whether it lives
        var friend = a.Unit("rifleman", 0, 22.5, 10.5);
        var foe = a.Unit("rifleman", 1, 9.5, 10.5);
        a.Unit("rifleman", 0, 4.5, 10.5).Stance = Stance.Guard; // nearer, but on the attacker's side
        a.Step(new AttackCommand(a.W.Tick, 1, new[] { foe.Id }, eng.Id, false));
        a.Run(2);
        Assert.True(eng.Fleeing, "not fleeing");
        a.RunUntil(() => !eng.Fleeing || eng.Hp.Raw <= 0, 400);
        Assert.True(eng.Hp.Raw > 0, "the engineer died before it got away");
        Assert.True((eng.Position - friend.Position).Length < Fix64.FromInt(3), $"eng {eng.Position.X.ToDouble()},{eng.Position.Y.ToDouble()} fleeing={eng.Fleeing} tick={a.W.Tick}");
    }

    [Fact]
    public void With_no_friend_near_it_runs_straight_away()
    {
        var a = new Arena();
        var eng = a.Unit("engineer", 0, 12.5, 10.5);
        var foe = a.Unit("rifleman", 1, 9.5, 10.5);
        a.Step(new AttackCommand(a.W.Tick, 1, new[] { foe.Id }, eng.Id, false));
        a.Run(2);
        Assert.True(eng.Fleeing, "not fleeing");
        Assert.True(a.M.Orders[eng.Id].Target.X > Fix64.FromInt(17)); // about 6 cells further from the foe
    }

    [Fact]
    public void A_unit_under_an_order_does_not_flee()
    {
        var a = new Arena();
        var eng = a.Unit("engineer", 0, 12.5, 10.5);
        var foe = a.Unit("rifleman", 1, 9.5, 10.5);
        foe.Hp = Fix64.FromInt(10000);
        a.Step(new MoveCommand(a.W.Tick, 0, new[] { eng.Id }, P(12.5, 30.5), false),
            new AttackCommand(a.W.Tick, 1, new[] { foe.Id }, eng.Id, false));
        a.Run(3);
        Assert.False(eng.Fleeing);
        Assert.Equal(P(12.5, 30.5), a.M.Orders[eng.Id].Target);
    }

    [Theory]
    [InlineData(FormationShape.Wedge, 5, new[] { 1, 3, 1 })]
    [InlineData(FormationShape.Line, 12, new[] { 10, 2 })]
    [InlineData(FormationShape.Column, 5, new[] { 2, 2, 1 })]
    [InlineData(FormationShape.Box, 5, new[] { 3, 2 })]
    public void Shapes_deal_units_into_ranks(FormationShape shape, int n, int[] ranks) =>
        Assert.Equal(ranks, Formations.Ranks(n, shape));

    private static (Arena A, List<Unit> Inf, List<Unit> Veh) MixedGroup()
    {
        var a = new Arena();
        var inf = Enumerable.Range(0, 3).Select(i => a.Unit("rifleman", 0, 6.5, 18.5 + 2 * i)).ToList();
        var veh = Enumerable.Range(0, 3).Select(i => a.Unit("lancer-mbt", 0, 9.5, 18.5 + 2 * i)).ToList();
        return (a, inf, veh);
    }

    [Theory]
    [InlineData(FormationOrder.VehiclesFront)]
    [InlineData(FormationOrder.InfantryFront)]
    public void The_leading_kind_takes_the_ranks_nearest_the_target(FormationOrder order)
    {
        var (a, inf, veh) = MixedGroup();
        var ids = inf.Concat(veh).Select(u => u.Id).ToArray();
        a.Step(new MoveCommand(a.W.Tick, 0, ids, P(36.5, 20.5), false, new Formation(order, FormationShape.Line, false)));
        var o = a.M.Orders;
        var front = order == FormationOrder.VehiclesFront ? veh : inf;
        var back = order == FormationOrder.VehiclesFront ? inf : veh;
        // heading +x: every leader's slot is further along than every follower's
        Assert.True(front.Min(u => o[u.Id].Target.X.Raw) > back.Max(u => o[u.Id].Target.X.Raw));
        Assert.Equal(ids.Length, ids.Select(id => o[id].Target).Distinct().Count());
    }

    [Fact]
    public void A_formation_moves_at_its_slowest_members_pace()
    {
        var a = new Arena();
        var slow = a.Unit("rifleman", 0, 6.5, 20.5);
        var fast = a.Unit("recon-buggy", 0, 6.5, 22.5);
        var start = fast.Position;
        a.Step(new MoveCommand(a.W.Tick, 0, new[] { slow.Id, fast.Id }, P(40.5, 21.5), false,
            new Formation(FormationOrder.None, FormationShape.Line, false)));
        Assert.Equal(slow.Speed, a.M.Orders[fast.Id].SpeedCap);
        a.Run(40); // 2 s
        var maxRun = slow.Speed * 2 + Fix64.One;
        Assert.True((fast.Position - start).Length <= maxRun, "the buggy outran the rifleman");
    }

    [Fact]
    public void No_formation_is_the_old_plain_move()
    {
        var (a, inf, veh) = MixedGroup();
        var ids = inf.Concat(veh).Select(u => u.Id).ToArray();
        a.Step(new MoveCommand(a.W.Tick, 0, ids, P(36.5, 20.5), false, Formation.None));
        Assert.All(ids, id => Assert.Equal(P(36.5, 20.5), a.M.Orders[id].Target));
        Assert.All(ids, id => Assert.Null(a.M.Orders[id].SpeedCap));
    }

    [Fact]
    public void Slots_near_the_edge_stay_on_the_map()
    {
        var (a, inf, veh) = MixedGroup();
        var ids = inf.Concat(veh).Select(u => u.Id).ToArray();
        a.Step(new MoveCommand(a.W.Tick, 0, ids, P(47.5, 47.5), false, new Formation(FormationOrder.None, FormationShape.Box, true)));
        foreach (var id in ids)
        {
            var t = a.M.Orders[id].Target;
            Assert.True(t.X < Fix64.FromInt(48) && t.Y < Fix64.FromInt(48) && t.X.Raw > 0 && t.Y.Raw > 0);
        }
    }
}
