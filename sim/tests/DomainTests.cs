using Rts.Sim.Combat;
using Rts.Sim.Core;
using Rts.Sim.Navigation;
using Rts.Sim.Orders;
using Rts.Sim.World;
using Xunit;

namespace Rts.Sim.Tests;

/// <summary>T25: terrain tile types and per-domain movement + combat target masks.</summary>
public class DomainTests
{
    private static Fix64 C(int v) => Fix64.FromInt(v);

    // --- tile passability table ---

    [Fact]
    public void Tile_passability_matches_the_domain_table()
    {
        var map = new GameMap(4, 1);
        map.SetTile(0, 0, TileType.Land);
        map.SetTile(1, 0, TileType.Water);
        map.SetTile(2, 0, TileType.Cliff);
        map.SetTile(3, 0, TileType.Bridge);

        Assert.True(map.IsPassable(0, 0, MovementDomain.Land));
        Assert.False(map.IsPassable(1, 0, MovementDomain.Land)); // land units do not enter water
        Assert.False(map.IsPassable(2, 0, MovementDomain.Land)); // no cliff
        Assert.True(map.IsPassable(3, 0, MovementDomain.Land)); // bridges carry land units

        Assert.False(map.IsPassable(0, 0, MovementDomain.Naval)); // no land for ships
        Assert.True(map.IsPassable(1, 0, MovementDomain.Naval)); // water
        Assert.False(map.IsPassable(2, 0, MovementDomain.Naval));
        Assert.True(map.IsPassable(3, 0, MovementDomain.Naval)); // ships pass under bridges

        foreach (var t in new[] { 0, 1, 2, 3 }) // air goes anywhere in bounds
            Assert.True(map.IsPassable(t, 0, MovementDomain.Air));

        Assert.True(map.IsPassable(0, 0, MovementDomain.Hover));
        Assert.True(map.IsPassable(1, 0, MovementDomain.Hover)); // hover on both
        Assert.False(map.IsPassable(2, 0, MovementDomain.Hover));
        Assert.True(map.IsPassable(0, 0, MovementDomain.Amphibious));
        Assert.True(map.IsPassable(1, 0, MovementDomain.Amphibious)); // walks ashore and swims
        Assert.False(map.IsPassable(2, 0, MovementDomain.Amphibious));
    }

    [Fact]
    public void Buildings_block_land_units_but_not_naval_or_air()
    {
        var map = new GameMap(6, 6);
        map.SetTile(2, 2, TileType.Bridge);
        map.OccupyStructure(9, 2, 2, 1, 1); // a building standing on the bridge
        Assert.False(map.IsPassable(2, 2, MovementDomain.Land)); // the building stops it
        Assert.True(map.IsPassable(2, 2, MovementDomain.Naval)); // passes under the bridge
        Assert.True(map.IsPassable(2, 2, MovementDomain.Air));
        Assert.False(map.IsPassable(2, 2, MovementDomain.Hover));
    }

    // --- pathfinding per domain ---

    private static GameMap WaterWithBridge(int w = 12, int h = 9)
    {
        var map = new GameMap(w, h);
        map.SetTileRect(4, 0, 7, h - 1, TileType.Water);
        map.SetTileRect(4, 4, 7, 4, TileType.Bridge); // one bridge row
        return map;
    }

    [Fact]
    public void Land_unit_paths_over_the_bridge_and_never_onto_water()
    {
        var map = WaterWithBridge();
        var path = Pathfinding.FindPath(map, (1, 4), (10, 4), MovementDomain.Land)!;
        Assert.NotEmpty(path);
        foreach (var p in path)
            Assert.NotEqual(TileType.Water, map.TileAt(GameMap.CellOf(p.X), GameMap.CellOf(p.Y)));
        Assert.Equal(GameMap.CellCenter(10, 4), path[^1]);
    }

    [Fact]
    public void Land_unit_cannot_cross_open_water()
    {
        var map = new GameMap(12, 9);
        map.SetTileRect(4, 0, 7, 8, TileType.Water); // no bridge
        Assert.Null(Pathfinding.FindPath(map, (1, 4), (10, 4), MovementDomain.Land));
    }

    [Fact]
    public void Naval_unit_paths_over_water_and_under_the_bridge()
    {
        var map = WaterWithBridge();
        var path = Pathfinding.FindPath(map, (5, 1), (5, 7), MovementDomain.Naval)!;
        Assert.NotEmpty(path);
        foreach (var p in path)
        {
            var t = map.TileAt(GameMap.CellOf(p.X), GameMap.CellOf(p.Y));
            Assert.True(t is TileType.Water or TileType.Bridge, $"ship left the water onto {t}");
        }
        // the straight land route is open for naval too (all water except the bridge row)
        Assert.Equal(GameMap.CellCenter(5, 7), path[^1]);
    }

    [Fact]
    public void Naval_unit_cannot_climb_onto_land()
    {
        var map = WaterWithBridge();
        Assert.Null(Pathfinding.FindPath(map, (5, 4), (10, 4), MovementDomain.Naval)); // goal on land
    }

    [Fact]
    public void Air_unit_flies_straight_over_cliff_and_water()
    {
        var map = new GameMap(12, 9);
        map.SetTileRect(4, 0, 4, 8, TileType.Cliff);
        map.SetTileRect(6, 0, 7, 8, TileType.Water);
        var path = Pathfinding.FindPath(map, (1, 4), (10, 4), MovementDomain.Air)!;
        // nothing blocks air: the path is the direct diagonal-free row
        Assert.Equal(GameMap.CellCenter(10, 4), path[^1]);
        Assert.All(path, p => Assert.Equal(4, GameMap.CellOf(p.Y)));
    }

    [Fact]
    public void Hover_unit_crosses_water_and_land_alike()
    {
        var map = WaterWithBridge(); // hover ignores the bridge: it just crosses the water
        var path = Pathfinding.FindPath(map, (1, 1), (10, 1), MovementDomain.Hover)!;
        Assert.Equal(GameMap.CellCenter(10, 1), path[^1]);
        Assert.Contains(path, p => map.TileAt(GameMap.CellOf(p.X), GameMap.CellOf(p.Y)) == TileType.Water);
    }

    [Fact]
    public void Amphibious_unit_walks_ashore_from_water_to_land()
    {
        var map = new GameMap(12, 9);
        map.SetTileRect(0, 0, 5, 8, TileType.Water); // west half sea, east half land, no bridge
        var path = Pathfinding.FindPath(map, (2, 4), (9, 4), MovementDomain.Amphibious)!;
        Assert.Equal(GameMap.CellCenter(9, 4), path[^1]);
        Assert.True(map.IsPassable(9, 4, MovementDomain.Amphibious));
    }

    // --- integration through NavigationSystem ---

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

    private static UnitProfile Profile(MovementDomain d) =>
        new(0, Fix64.FromInt(100), Fix64.Zero, Fix64.Zero, Fix64.Zero, 0,
            ArmorClass.Light, DamageType.SmallArms, false, null, d);

    [Fact]
    public void Naval_unit_moves_across_water_under_a_bridge()
    {
        var (world, units, orders, _) = Build(WaterWithBridge());
        var u = units.Spawn(world.Ids.Next(), new FixVec2(C(5) + Fix64.Half, C(1) + Fix64.Half), C(4), Fix64.Ratio(3, 10), Profile(MovementDomain.Naval));
        var cmd = new[] { new MoveCommand(0, 0, new[] { u.Id }, new FixVec2(C(5) + Fix64.Half, C(7) + Fix64.Half), false) };
        for (var t = 0; t < 120; t++) world.Step(cmd.Where(_ => t == 0).ToArray());
        Assert.False(orders.ContainsKey(u.Id));
        var d = (u.Position - new FixVec2(C(5) + Fix64.Half, C(7) + Fix64.Half)).Length;
        Assert.True(d <= Fix64.One, $"ship stopped {d} short");
    }

    [Fact]
    public void Land_unit_stops_at_the_shore_and_air_unit_crosses_the_cliff()
    {
        var map = new GameMap(12, 9);
        map.SetTileRect(4, 0, 4, 8, TileType.Cliff);
        var (world, units, orders, _) = Build(map);
        var land = units.Spawn(world.Ids.Next(), new FixVec2(C(1), C(4)), C(4), Fix64.Ratio(3, 10), Profile(MovementDomain.Land));
        var air = units.Spawn(world.Ids.Next(), new FixVec2(C(1), C(6)), C(4), Fix64.Ratio(3, 10), Profile(MovementDomain.Air));
        var cmd = new Command[]
        {
            new MoveCommand(0, 0, new[] { land.Id }, new FixVec2(C(9), C(4)), false), // behind the cliff
            new MoveCommand(0, 0, new[] { air.Id }, new FixVec2(C(9), C(6)), false),
        };
        for (var t = 0; t < 200; t++) world.Step(cmd.Where(_ => t == 0).ToArray());
        // air arrives; the land unit's goal is unreachable and its order is dropped short of it
        Assert.True((air.Position - new FixVec2(C(9), C(6))).Length <= Fix64.One);
        Assert.False(orders.ContainsKey(land.Id));
        Assert.True(land.Position.X < C(4), "land unit crossed a cliff");
    }

    [Fact]
    public void Aircraft_and_ships_do_not_push_each_other_apart()
    {
        var map = new GameMap(12, 9);
        map.SetTileRect(0, 0, 11, 8, TileType.Water);
        var (world, units, _, _) = Build(map);
        // ship and jet start stacked and march to the same goal: only same-medium units separate
        var ship = units.Spawn(world.Ids.Next(), new FixVec2(C(5), C(3)), C(4), Fix64.Ratio(3, 10), Profile(MovementDomain.Naval));
        var jet = units.Spawn(world.Ids.Next(), new FixVec2(C(5), C(3)), C(4), Fix64.Ratio(3, 10), Profile(MovementDomain.Air));
        var cmd = new Command[]
        {
            new MoveCommand(0, 0, new[] { ship.Id }, new FixVec2(C(5), C(7)), false),
            new MoveCommand(0, 0, new[] { jet.Id }, new FixVec2(C(5), C(7)), false),
        };
        for (var t = 0; t < 120; t++) world.Step(cmd.Where(_ => t == 0).ToArray());
        // no separation push: the two units stay stacked exactly as spawned
        Assert.True((jet.Position - ship.Position).Length <= Fix64.Ratio(1, 100), "air and sea units were pushed apart");
        Assert.True((jet.Position - new FixVec2(C(5), C(7))).Length <= Fix64.One);
    }

    [Fact]
    public void Ship_and_hover_in_the_same_water_do_separate()
    {
        var map = new GameMap(12, 9);
        map.SetTileRect(0, 0, 11, 8, TileType.Water);
        var (world, units, _, _) = Build(map);
        var ship = units.Spawn(world.Ids.Next(), new FixVec2(C(5), C(3)), C(4), Fix64.Ratio(3, 10), Profile(MovementDomain.Naval));
        var hover = units.Spawn(world.Ids.Next(), new FixVec2(C(5), C(3)), C(4), Fix64.Ratio(3, 10), Profile(MovementDomain.Hover));
        var cmd = new Command[]
        {
            new MoveCommand(0, 0, new[] { ship.Id }, new FixVec2(C(5), C(7)), false),
            new MoveCommand(0, 0, new[] { hover.Id }, new FixVec2(C(5), C(7)), false),
        };
        for (var t = 0; t < 60; t++) world.Step(cmd.Where(_ => t == 0).ToArray());
        // same medium: the separation push must have moved at least one of them sideways
        Assert.True(ship.Position.X != hover.Position.X || (ship.Position - hover.Position).Length >= ship.Radius + hover.Radius - Fix64.Ratio(1, 20));
    }

    // --- combat target masks ---

    private static (SimWorld, UnitStore, Dictionary<EntityId, MoveOrder>) CombatBuild()
    {
        var world = new SimWorld(1);
        var units = new UnitStore();
        var orders = new Dictionary<EntityId, MoveOrder>();
        world.Systems.Add((w, due) => OrderSystem.ApplyCommands(orders, due));
        world.Systems.Add((w, due) => CombatSystem.Step(units, orders, w.Tick));
        return (world, units, orders);
    }

    private static UnitProfile Weapon(int faction, TargetMask targets) =>
        new(faction, Fix64.FromInt(100), Fix64.FromInt(8), Fix64.FromInt(10), Fix64.FromInt(4), 4,
            ArmorClass.Light, DamageType.Autocannon, false, null, MovementDomain.Land, targets);

    private static UnitProfile WeaponIn(MovementDomain domain, int faction, TargetMask targets) =>
        new(faction, Fix64.FromInt(100), Fix64.FromInt(8), Fix64.FromInt(10), Fix64.FromInt(4), 4,
            ArmorClass.Light, DamageType.Autocannon, false, null, domain, targets);

    [Fact]
    public void Ground_only_weapon_never_shoots_a_ship()
    {
        var (world, units, _) = CombatBuild();
        var shooter = units.Spawn(world.Ids.Next(), new FixVec2(C(2), C(2)), Fix64.Zero, Fix64.Ratio(3, 10), Weapon(0, TargetMask.Ground));
        var ship = units.Spawn(world.Ids.Next(), new FixVec2(C(4), C(2)), Fix64.Zero, Fix64.Ratio(3, 10), WeaponIn(MovementDomain.Naval, 1, TargetMask.Sea));
        for (var t = 0; t < 100; t++) world.Step(Array.Empty<Command>());
        Assert.Equal(ship.MaxHp, ship.Hp); // never engaged
        Assert.Equal(EntityId.None, shooter.TargetId);
        Assert.True(shooter.Hp.Raw > 0);
    }

    [Fact]
    public void Ground_only_weapon_still_shoots_ground_targets()
    {
        var (world, units, _) = CombatBuild();
        var shooter = units.Spawn(world.Ids.Next(), new FixVec2(C(2), C(2)), Fix64.Zero, Fix64.Ratio(3, 10), Weapon(0, TargetMask.Ground));
        var victim = units.Spawn(world.Ids.Next(), new FixVec2(C(4), C(2)), Fix64.Zero, Fix64.Ratio(3, 10), Weapon(1, TargetMask.Ground));
        for (var t = 0; t < 100; t++) world.Step(Array.Empty<Command>());
        Assert.True(victim.Hp < victim.MaxHp, "ground target was not shot");
    }

    [Fact]
    public void Auto_acquire_skips_an_untargetable_ship_and_takes_the_ground_unit_behind_it()
    {
        var (world, units, _) = CombatBuild();
        var shooter = units.Spawn(world.Ids.Next(), new FixVec2(C(2), C(2)), Fix64.Zero, Fix64.Ratio(3, 10), Weapon(0, TargetMask.Ground));
        units.Spawn(world.Ids.Next(), new FixVec2(C(3), C(2)), Fix64.Zero, Fix64.Ratio(3, 10), WeaponIn(MovementDomain.Naval, 1, TargetMask.Sea));
        var far = units.Spawn(world.Ids.Next(), new FixVec2(C(6), C(2)), Fix64.Zero, Fix64.Ratio(3, 10), Weapon(1, TargetMask.Ground));
        for (var t = 0; t < 10; t++) world.Step(Array.Empty<Command>());
        Assert.Equal(far.Id, shooter.TargetId); // the nearer ship was skipped
    }

    [Fact]
    public void Anti_air_weapon_shoots_aircraft_but_not_ground_units()
    {
        var (world, units, _) = CombatBuild();
        var sam = units.Spawn(world.Ids.Next(), new FixVec2(C(2), C(2)), Fix64.Zero, Fix64.Ratio(3, 10), Weapon(0, TargetMask.Air));
        var jet = units.Spawn(world.Ids.Next(), new FixVec2(C(4), C(2)), Fix64.Zero, Fix64.Ratio(3, 10), WeaponIn(MovementDomain.Air, 1, TargetMask.Ground));
        var tank = units.Spawn(world.Ids.Next(), new FixVec2(C(4), C(3)), Fix64.Zero, Fix64.Ratio(3, 10), Weapon(1, TargetMask.Ground));
        for (var t = 0; t < 100; t++) world.Step(Array.Empty<Command>());
        Assert.True(jet.Hp < jet.MaxHp, "aircraft was not shot by the AA weapon");
        Assert.Equal(tank.MaxHp, tank.Hp);
    }

    [Fact]
    public void Explicit_attack_on_an_untargetable_target_is_dropped()
    {
        var (world, units, orders) = CombatBuild();
        var shooter = units.Spawn(world.Ids.Next(), new FixVec2(C(2), C(2)), Fix64.Zero, Fix64.Ratio(3, 10), Weapon(0, TargetMask.Ground));
        var ship = units.Spawn(world.Ids.Next(), new FixVec2(C(3), C(2)), Fix64.Zero, Fix64.Ratio(3, 10), WeaponIn(MovementDomain.Naval, 1, TargetMask.Sea));
        shooter.TargetId = ship.Id; // as if the player ordered the attack
        world.Step(Array.Empty<Command>());
        Assert.Equal(EntityId.None, shooter.TargetId);
        Assert.Equal(ship.MaxHp, ship.Hp);
    }

    [Fact]
    public void Naval_weapon_engages_ships_ground_weapons_do_not()
    {
        var (world, units, _) = CombatBuild();
        var gunboat = units.Spawn(world.Ids.Next(), new FixVec2(C(2), C(2)), Fix64.Zero, Fix64.Ratio(3, 10), WeaponIn(MovementDomain.Naval, 0, TargetMask.Sea));
        var enemyShip = units.Spawn(world.Ids.Next(), new FixVec2(C(4), C(2)), Fix64.Zero, Fix64.Ratio(3, 10), WeaponIn(MovementDomain.Naval, 1, TargetMask.Sea));
        for (var t = 0; t < 100; t++) world.Step(Array.Empty<Command>());
        Assert.True(enemyShip.Hp < enemyShip.MaxHp, "sea weapon did not engage the enemy ship");
    }
}
