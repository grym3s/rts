using Rts.Sim.Core;
using Rts.Sim.Navigation;
using Rts.Sim.Orders;
using Rts.Sim.World;
using Xunit;

namespace Rts.Sim.Tests;

public class NavigationTests
{
    private static GameMap EmptyMap(int w = 12, int h = 12) => new(w, h);
    private static Fix64 C(int v) => Fix64.FromInt(v);

    [Fact]
    public void Straight_path_on_empty_map_hits_goal_centre()
    {
        var map = EmptyMap();
        var path = Pathfinding.FindPath(map, (1, 1), (5, 1))!;
        Assert.NotEmpty(path);
        Assert.Equal(GameMap.CellCenter(5, 1), path[^1]);
    }

    [Fact]
    public void Path_goes_around_a_wall_and_never_crosses_it()
    {
        var map = EmptyMap();
        map.BlockRect(4, 0, 4, 3); // wall with a gap at rows 4-11
        var path = Pathfinding.FindPath(map, (1, 1), (8, 1))!;
        foreach (var p in path)
            Assert.False(map.IsBlocked(GameMap.CellOf(p.X), GameMap.CellOf(p.Y)));
        Assert.Equal(GameMap.CellCenter(8, 1), path[^1]);
    }

    [Fact]
    public void Unreachable_goal_returns_null()
    {
        var map = EmptyMap();
        map.BlockRect(4, 0, 4, 11); // full-height wall
        Assert.Null(Pathfinding.FindPath(map, (1, 1), (8, 1)));
    }

    [Fact]
    public void Unit_moves_to_target_and_clears_its_order()
    {
        var (world, units, orders, _) = Build(EmptyMap());
        var u = units.Spawn(world.Ids.Next(), new FixVec2(C(1), C(1)), C(4), Fix64.Ratio(3, 10));
        var cmd = new[] { new MoveCommand(0, 0, new[] { u.Id }, new FixVec2(C(9), C(9)), false) };
        for (var t = 0; t < 120; t++) world.Step(cmd.Where(_ => t == 0).ToArray());
        var d = (u.Position - new FixVec2(C(9), C(9))).Length;
        Assert.True(d <= Fix64.One, $"unit stopped {d} short");
        Assert.False(orders.ContainsKey(u.Id));
    }

    [Fact]
    public void A_unit_sent_right_up_against_a_wall_arrives_as_near_as_its_body_fits()
    {
        var map = EmptyMap();
        map.BlockRect(4, 6, 8, 7);
        var (world, units, orders, _) = Build(map);
        var u = units.Spawn(world.Ids.Next(), new FixVec2(Fix64.Ratio(11, 2), C(1)), C(4), Fix64.Ratio(3, 5));
        var spot = new FixVec2(Fix64.Ratio(11, 2), Fix64.Ratio(59, 10)); // a tenth of a cell from the wall
        for (var t = 0; t < 120; t++) world.Step(t == 0 ? new Command[] { new MoveCommand(0, 0, new[] { u.Id }, spot, false) } : Array.Empty<Command>());
        Assert.False(orders.ContainsKey(u.Id));
        Assert.True((u.Position - spot).Length <= Fix64.One);
    }

    [Fact]
    public void Two_units_head_on_never_end_overlapping()
    {
        var map = EmptyMap();
        var (world, units, _, _) = Build(map);
        var a = units.Spawn(world.Ids.Next(), new FixVec2(C(1), C(1)), C(3), Fix64.Ratio(3, 10));
        var b = units.Spawn(world.Ids.Next(), new FixVec2(C(10), C(1)), C(3), Fix64.Ratio(3, 10));
        var cmds = new Command[]
        {
            new MoveCommand(0, 0, new[] { a.Id }, new FixVec2(C(10), C(1)), false),
            new MoveCommand(0, 0, new[] { b.Id }, new FixVec2(C(1), C(1)), false),
        };
        for (var t = 0; t < 100; t++) world.Step(cmds.Where(_ => t == 0).ToArray());
        Assert.True((a.Position - b.Position).Length >= a.Radius + b.Radius - Fix64.Ratio(1, 20));
    }

    private static (SimWorld, UnitStore, Dictionary<EntityId, MoveOrder>, GameMap) Build(GameMap map)
    {
        var world = new SimWorld(1);
        var units = new UnitStore();
        var orders = new Dictionary<EntityId, MoveOrder>();
        world.Systems.Add((w, due) => OrderSystem.ApplyCommands(orders, due));
        world.Systems.Add((w, due) => NavigationSystem.Step(map, units, orders));
        world.HashMixers.Add(units.Hash);
        return (world, units, orders, map);
    }

    [Fact]
    public void Squad_move_arrives_in_distinct_formation_slots_without_clumping()
    {
        var map = new GameMap(40, 40);
        var (world, units, orders, _) = Build(map);
        var ids = new[] { new EntityId(1), new EntityId(2), new EntityId(3), new EntityId(4) };
        var spawn = new FixVec2[] { new(C(10), C(10)), new(C(12), C(10)), new(C(10), C(12)), new(C(12), C(12)) };
        for (var i = 0; i < ids.Length; i++) units.Spawn(ids[i], spawn[i], Fix64.FromInt(3), Fix64.Ratio(3, 4));
        var target = new FixVec2(C(30), C(30));
        OrderSystem.ApplyCommands(orders, new Command[] { new MoveCommand(1, 0, ids, target, false) }, units.Find, null, map);
        var slots = ids.Select(id => orders[id].Target).ToList();
        var slotD = new List<long>();
        for (var i = 0; i < slots.Count; i++)
            for (var j = i + 1; j < slots.Count; j++)
                slotD.Add((slots[i] - slots[j]).Length.Raw);
        Assert.True(slotD.Min() >= (Fix64.FromInt(2) - Fix64.Ratio(1, 32)).Raw, $"formation slots too close: {slotD.Min()}");
        for (var t = 0; t < 600 && orders.Count > 0; t++) world.Step(Array.Empty<Command>());
        Assert.Empty(orders); // every unit reached its own slot
        var pos = ids.Select(id => units.Find(id)!.Position).ToList();
        for (var i = 0; i < pos.Count; i++)
            Assert.True((pos[i] - slots[i]).Length <= Fix64.Ratio(1, 2), $"unit {i + 1} missed its slot");
        var pairD = new List<long>();
        for (var i = 0; i < pos.Count; i++)
            for (var j = i + 1; j < pos.Count; j++)
                pairD.Add((pos[i] - pos[j]).Length.Raw);
        Assert.True(pairD.Min() >= Fix64.FromInt(1).Raw, $"squad clumped: min pair distance {pairD.Min()}");
    }

    [Fact]
    public void Chokepoint_traversal_finishes_without_jitter()
    {
        var map = new GameMap(41, 41);
        for (var y = 0; y < 41; y++) { if (y is < 18 or > 22) { map.Block(20, y); map.Block(21, y); } } // 2-wide, 5-row gap
        var (world, units, orders, _) = Build(map);
        var aId = new EntityId(1); var bId = new EntityId(2);
        units.Spawn(aId, new FixVec2(C(5), C(20)), Fix64.FromInt(3), Fix64.Ratio(3, 4));
        units.Spawn(bId, new FixVec2(C(6), C(20)), Fix64.FromInt(3), Fix64.Ratio(3, 4));
        OrderSystem.ApplyCommands(orders, new Command[] { new MoveCommand(1, 0, new[] { aId, bId }, new FixVec2(C(36), C(20)), false) }, units.Find, null, map);
        var xs = new List<List<long>> { new(), new() };
        for (var t = 0; t < 500 && orders.Count > 0; t++)
        {
            world.Step(Array.Empty<Command>());
            xs[0].Add(units.Find(aId)!.Position.X.Raw);
            xs[1].Add(units.Find(bId)!.Position.X.Raw);
        }
        Assert.Empty(orders); // both crossed and reached the target, no stall
        Assert.True(units.Find(aId)!.Position.X >= Fix64.FromInt(36) - Fix64.Ratio(1, 4));
        Assert.True(units.Find(bId)!.Position.X >= Fix64.FromInt(36) - Fix64.Ratio(1, 4));
        // jitter = x direction reversals (steps bigger than 1/64); a straight run must stay smooth
        for (var u = 0; u < 2; u++)
        {
            var flips = 0;
            for (var t = 1; t < xs[u].Count; t++)
            {
                var d = xs[u][t] - xs[u][t - 1];
                if (Math.Abs(d) <= Fix64.Ratio(1, 64).Raw) continue;
                if (t > 1 && Math.Abs(xs[u][t - 1] - xs[u][t - 2]) > Fix64.Ratio(1, 64).Raw)
                {
                    var dPrev = xs[u][t - 1] - xs[u][t - 2];
                    if (d > 0 && dPrev < 0 || d < 0 && dPrev > 0) flips++;
                }
            }
            Assert.True(flips <= 10, $"unit {u + 1} jittered: {flips} direction reversals");
        }
    }

    // GRY-924 review corrections (GRY-936/GRY-937): red-first regressions.

    [Fact]
    public void Fast_unit_near_target_slows_and_never_overshoots()
    {
        // Falcon-speed unit (8) from X=1.9 to X=2.2: the distance-aware arrival cap must
        // land it on 2.2. The rejected revision f62e53d clears the order at X≈2.30; both
        // bounds below reject that overshoot (GRY-940 tightened them from 2.30 / 0.25).
        var (world, units, orders, _) = Build(EmptyMap());
        var start = new FixVec2(Fix64.Ratio(19, 10), C(1));
        var target = new FixVec2(Fix64.Ratio(22, 10), C(1));
        var u = units.Spawn(world.Ids.Next(), start, C(8), Fix64.Ratio(3, 10));
        var cmd = new[] { new MoveCommand(0, 0, new[] { u.Id }, target, false) };
        var maxX = start.X;
        for (var t = 0; t < 60; t++)
        {
            world.Step(cmd.Where(_ => t == 0).ToArray());
            maxX = Fix64.Max(maxX, u.Position.X);
        }
        Assert.False(orders.ContainsKey(u.Id)); // order cleared by arrival
        Assert.True(maxX <= target.X + Fix64.Ratio(1, 50), $"overshot to X={maxX}");
        Assert.True(Fix64.Abs(u.Position.X - target.X) <= Fix64.Ratio(1, 100), $"final X={u.Position.X}");
    }

    private void ShorelineSquadGetsDistinctSlots(bool attackMove)
    {
        // Reviewer repro: 26x21 map, water for x>=12 except cell (12,10). Two land units at
        // (5.5,9.5) and (5.5,11.5) click (14.5,10.5) in the water. Both formation slots snap
        // toward the one protruding land cell (12,10); each unit must still get its own
        // distinct reachable cell instead of collapsing onto that one cell.
        var map = new GameMap(26, 21);
        for (var x = 12; x < 26; x++)
            for (var y = 0; y < 21; y++)
                if (!(x == 12 && y == 10)) map.Block(x, y);
        var (world, units, orders, _) = Build(map);
        var a = new EntityId(1);
        var b = new EntityId(2);
        // radius 0.2: small enough to stand on the single protruding cell under the
        // conservative bounding-box walkability check (a 0.75-radius unit could not)
        units.Spawn(a, new FixVec2(Fix64.Ratio(11, 2), Fix64.Ratio(19, 2)), C(3), Fix64.Ratio(1, 5));
        units.Spawn(b, new FixVec2(Fix64.Ratio(11, 2), Fix64.Ratio(23, 2)), C(3), Fix64.Ratio(1, 5));
        var ids = new[] { a, b };
        var target = new FixVec2(Fix64.Ratio(29, 2), Fix64.Ratio(21, 2));
        Command cmd = attackMove
            ? new AttackMoveCommand(1, 0, ids, target, false)
            : new MoveCommand(1, 0, ids, target, false);
        OrderSystem.ApplyCommands(orders, new[] { cmd }, units.Find, null, map);
        var slotA = orders[a].Target;
        var slotB = orders[b].Target;
        Assert.True(map.IsWalkable(GameMap.CellOf(slotA.X), GameMap.CellOf(slotA.Y), MoveDomain.Land));
        Assert.True(map.IsWalkable(GameMap.CellOf(slotB.X), GameMap.CellOf(slotB.Y), MoveDomain.Land));
        Assert.NotEqual(slotA, slotB); // distinct slots: no collapse onto (12,10)
        for (var t = 0; t < 600 && orders.Count > 0; t++) world.Step(Array.Empty<Command>());
        Assert.Empty(orders); // both reached their own cell, no clump, no stall
        var pa = units.Find(a)!.Position;
        var pb = units.Find(b)!.Position;
        Assert.True((pa - slotA).Length <= Fix64.Ratio(1, 2), $"unit a missed its slot by {(pa - slotA).Length}");
        Assert.True((pb - slotB).Length <= Fix64.Ratio(1, 2), $"unit b missed its slot by {(pb - slotB).Length}");
        Assert.True((pa - pb).Length >= Fix64.Ratio(1, 2), $"units clumped at {(pa - pb).Length} apart");
    }

    [Fact]
    public void Shoreline_squad_move_gives_each_unit_a_distinct_reachable_slot()
        => ShorelineSquadGetsDistinctSlots(attackMove: false);

    [Fact]
    public void Shoreline_squad_attack_move_gives_each_unit_a_distinct_reachable_slot()
        => ShorelineSquadGetsDistinctSlots(attackMove: true);

    [Fact]
    public void Head_on_pair_in_one_cell_corridor_settles_without_oscillation()
    {
        // Two units push head-on through a 1-cell corridor with unchanged targets. Without
        // closing-rate damping the pair re-drives into each other every tick: X reverses
        // sign many times. With damping they settle at contact and keep pressing.
        var map = new GameMap(21, 21);
        for (var y = 0; y < 21; y++)
            if (y != 10)
                for (var x = 0; x < 21; x++) map.Block(x, y);
        var (world, units, orders, _) = Build(map);
        var a = new EntityId(1);
        var b = new EntityId(2);
        units.Spawn(a, new FixVec2(C(3), C(10) + Fix64.Half), C(3), Fix64.Ratio(3, 10));
        units.Spawn(b, new FixVec2(C(17), C(10) + Fix64.Half), C(3), Fix64.Ratio(3, 10));
        OrderSystem.ApplyCommands(orders, new Command[]
        {
            new MoveCommand(1, 0, new[] { a }, new FixVec2(C(18), C(10) + Fix64.Half), false),
            new MoveCommand(1, 0, new[] { b }, new FixVec2(C(2), C(10) + Fix64.Half), false),
        }, units.Find, null, map);
        var xs = new List<List<long>> { new(), new() };
        var grind = 0;
        for (var t = 0; t < 400; t++)
        {
            world.Step(Array.Empty<Command>());
            xs[0].Add(units.Find(a)!.Position.X.Raw);
            xs[1].Add(units.Find(b)!.Position.X.Raw);
            // grinding = the pair penetrates deeper than a quarter of their contact distance
            var gap = (units.Find(b)!.Position - units.Find(a)!.Position).Length;
            if (gap < Fix64.Ratio(6, 10) * Fix64.Ratio(3, 4)) grind++; // contact distance 0.6
        }
        // red on the base separation: without closing-rate damping the pair alternates
        // penetration and push-back every tick for hundreds of ticks
        Assert.True(grind <= 4, $"pair ground against each other on {grind} ticks");
        for (var u = 0; u < 2; u++)
        {
            var flips = 0;
            for (var t = 2; t < xs[u].Count; t++)
            {
                var d = xs[u][t] - xs[u][t - 1];
                var dPrev = xs[u][t - 1] - xs[u][t - 2];
                if (Math.Abs(d) <= Fix64.Ratio(1, 64).Raw || Math.Abs(dPrev) <= Fix64.Ratio(1, 64).Raw) continue;
                if (d > 0 && dPrev < 0 || d < 0 && dPrev > 0) flips++;
            }
            Assert.True(flips <= 3, $"unit {u + 1} oscillated: {flips} X reversals");
        }
        // still pressing: a keeps moving toward its target side (never bounced back)
        Assert.True(units.Find(a)!.Position.X > C(9));
        Assert.True(units.Find(b)!.Position.X < C(12));
    }

    [Fact]
    public void Movement_is_deterministic_across_identical_runs()
    {
        (SimWorld, List<ulong>) Run()
        {
            var map = new GameMap(41, 41);
            for (var y = 0; y < 41; y++) { if (y is < 18 or > 22) { map.Block(20, y); map.Block(21, y); } }
            var (world, units, orders, _) = Build(map);
            var ids = new[] { new EntityId(1), new EntityId(2), new EntityId(3) };
            foreach (var id in ids) units.Spawn(id, new FixVec2(C(5 + ids.IndexOf(id)), C(20)), Fix64.FromInt(3), Fix64.Ratio(3, 4));
            OrderSystem.ApplyCommands(orders, new Command[] { new MoveCommand(1, 0, ids, new FixVec2(C(36), C(20)), false) }, units.Find, null, map);
            var hashes = new List<ulong>();
            for (var t = 0; t < 500 && orders.Count > 0; t++)
            {
                world.Step(Array.Empty<Command>());
                if (world.Tick is 50 or 200 or 400) hashes.Add(world.StateHash());
            }
            hashes.Add(world.StateHash());
            return (world, hashes);
        }
        ;
        var (wa, ha) = Run();
        var (wb, hb) = Run();
        Assert.Equal(ha.Count, hb.Count);
        for (var i = 0; i < ha.Count; i++) Assert.Equal(ha[i], hb[i]);
        Assert.Equal(wa.Tick, wb.Tick);
    }

    [Fact]
    public void CanReach_tracks_walls_bridges_and_domains()
    {
        var map = new GameMap(12, 12);
        // Split land with a vertical river at x=5 and a single bridge at (5,5)
        for (var y = 0; y < 12; y++)
            map.SetTerrain(5, y, y == 5 ? Terrain.Bridge : Terrain.Water);

        Assert.True(map.CanReach(1, 5, 9, 5, MoveDomain.Land));
        Assert.NotNull(Pathfinding.FindPath(map, (1, 5), (9, 5), MoveDomain.Land));

        // Collapse bridge -> land regions split immediately; naval & hover & air still pass
        var bridge = new[] { (5, 5) };
        map.SetBridgeIntact(bridge, intact: false);
        Assert.False(map.CanReach(1, 5, 9, 5, MoveDomain.Land));
        Assert.Null(Pathfinding.FindPath(map, (1, 5), (9, 5), MoveDomain.Land));
        Assert.True(map.CanReach(5, 1, 5, 9, MoveDomain.Naval));
        Assert.True(map.CanReach(1, 5, 9, 5, MoveDomain.Hover));
        Assert.True(map.CanReach(1, 5, 9, 5, MoveDomain.Air));

        // Repair bridge -> land reconnects immediately
        map.SetBridgeIntact(bridge, intact: true);
        Assert.True(map.CanReach(1, 5, 9, 5, MoveDomain.Land));
        Assert.NotNull(Pathfinding.FindPath(map, (1, 5), (9, 5), MoveDomain.Land));
    }
}
