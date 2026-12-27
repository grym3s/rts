using System.Text.Json;
using System.Text.Json.Nodes;
using Rts.Sim.Ai;
using Rts.Sim.Core;
using Rts.Sim.Navigation;
using Rts.Sim.Setup;
using Rts.Sim.World;
using Xunit;

namespace Rts.Tests;

/// <summary>sim/ai: computer players on the real Tri-Point skirmish, scripted commands removed.</summary>
public class AiTests
{
    private static MatchWorld Skirmish(params int[] ai) => Skirmish(5, ai);

    private static MatchWorld Skirmish(ulong seed, params int[] ai)
    {
        var path = Path.Combine(Arena.RepoRoot(), "content", "scenarios", "tri-point-skirmish.json");
        var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        root["commands"] = new JsonArray();
        root["seed"] = seed;
        root["ai"] = new JsonArray(ai.Select(f => (JsonNode)f).ToArray());
        return MatchWorld.FromScenario(JsonDocument.Parse(root.ToJsonString()).RootElement, Arena.RepoRoot());
    }

    private static void Run(MatchWorld m, int ticks)
    {
        for (var i = 0; i < ticks && !m.Match.Over; i++) m.World.Step(Array.Empty<Command>());
    }

    [Fact]
    public void A_scenario_can_set_the_money_every_side_starts_with()
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(Arena.RepoRoot(), "content", "scenarios", "tri-point-skirmish.json")))!.AsObject();
        root["startingCredits"] = 2500;
        var m = MatchWorld.FromScenario(JsonDocument.Parse(root.ToJsonString()).RootElement, Arena.RepoRoot());
        foreach (var f in new[] { 0, 1, 2 }) Assert.Equal(2500, m.Econ.Credits(f));
        Assert.Equal(5000, Skirmish().Econ.Credits(0));
    }

    [Fact]
    public void Computer_players_deploy_build_a_base_train_an_army_and_attack()
    {
        var m = Skirmish(0, 1, 2);
        Run(m, 8 * 60 * SimWorld.TicksPerSecond);
        foreach (var f in new[] { 0, 1, 2 })
        {
            var mine = m.Units.Units.Where(u => u.Faction == f && u.Hp.Raw > 0).ToList();
            var buildings = mine.Where(u => u.Building != null).Select(u => m.BuildingsCatalog.Get(u.Building!.Id)).ToList();
            Assert.Contains(buildings, b => b.Category == "construction-yard");
            Assert.Contains(buildings, b => b.Power > 0);
            Assert.Contains(buildings, b => m.UnitsCatalog.IsRefinery(b.Id));
            Assert.True(buildings.Count >= 5, $"faction {f}: {buildings.Count} buildings");
            Assert.Contains(mine, u => u.Building == null && u.Harvest);
        }
        Assert.True(m.Ai.Waves > 0, "no attack wave was sent");
    }

    [Fact]
    public void Every_start_faces_its_own_way_out_with_defenses_in_front_and_the_rest_behind()
    {
        // the three Tri-Point bases, and the gap in the cliffs each one leaves by
        var starts = new[] { (At(33.5, 198.5), At(51, 190)), (At(226.5, 198.5), At(208, 190)), (At(130.5, 30.5), At(130, 48)) };
        var fresh = Skirmish();
        foreach (var (home, gap) in starts)
            Assert.True((AiBrain.FindWayOut(fresh, home) - gap).Length < Fix64.FromInt(6), $"{home}: {AiBrain.FindWayOut(fresh, home)}");

        var m = Skirmish(0, 1, 2);
        Run(m, 8 * 60 * SimWorld.TicksPerSecond);
        foreach (var f in new[] { 0, 1, 2 })
        {
            // coastal guns belong on the shore and anti-air by what gets raided, not on the road
            var mine = m.Units.Units.Where(u => u.Faction == f && u.Hp.Raw > 0 && u.Building != null && (u.Damage.Raw <= 0 || u.Targets == TargetMask.Ground))
                .Select(u => (u.Position, m.BuildingsCatalog.Get(u.Building!.Id).Category)).ToList();
            var yard = mine.First(b => b.Category == "construction-yard").Position; // the first base; an outpost may stand by now
            mine.RemoveAll(b => (b.Position - yard).Length > Fix64.FromInt(40));
            var front = AiBrain.FindWayOut(m, yard);
            var toYard = (yard - front).Length;
            var defenses = mine.Where(b => b.Category == "defense").ToList();
            Assert.NotEmpty(defenses);
            Assert.All(defenses, b => Assert.True((b.Position - front).Length < toYard, $"faction {f}: defense at {b.Position}"));
            var behind = mine.Count(b => b.Category is "power" or "economy" or "production" or "tech" && (b.Position - front).Length > toYard);
            Assert.True(behind >= 3, $"faction {f}: {behind} buildings behind the yard");
        }
    }

    [Fact]
    public void A_side_whose_home_ore_runs_low_founds_an_outpost_with_a_refinery_at_a_fresh_field()
    {
        var m = Skirmish(0);
        Run(m, SimWorld.TicksPerSecond * 60);
        var home = m.Units.Units.First(u => u.Faction == 0 && u.Building?.Id == "coalition-construction-yard").Position;
        Assert.Equal(1, Yards(m)); // plenty of ore at home: it stays
        foreach (var v in m.Econ.Veins) if ((v.Position - home).Length <= Fix64.FromInt(48)) v.Pool = Math.Min(v.Pool, 700);
        m.Econ.Deposit(0, 20_000);
        for (var i = 0; i < 10 * 60 && Outpost(m, home) == null; i++) Run(m, SimWorld.TicksPerSecond);
        Assert.NotNull(Outpost(m, home));
        Assert.True(Yards(m) >= 2);

        static int Yards(MatchWorld m) => m.Units.Units.Count(u => u.Faction == 0 && u.Building?.Id == "coalition-construction-yard");
        static Unit? Outpost(MatchWorld m, FixVec2 home) => m.Units.Units.FirstOrDefault(u => u.Faction == 0 && u.Building != null
            && m.UnitsCatalog.IsRefinery(u.Building.Id) && (u.Position - home).Length > Fix64.FromInt(48));
    }

    [Fact]
    public void Each_side_draws_one_of_its_own_plans_from_the_seed()
    {
        string[] Draw(ulong seed)
        {
            var m = Skirmish(seed, 0, 1, 2);
            Run(m, SimWorld.TicksPerSecond);
            return new[] { m.Ai.PlanOf(0), m.Ai.PlanOf(1), m.Ai.PlanOf(2) };
        }
        var drawn = Enumerable.Range(1, 40).Select(i => Draw((ulong)i * 1_000_003)).ToList();
        for (var f = 0; f < 3; f++)
            Assert.Equal(AiPlan.Of(f).Select(p => p.Name).Order(), drawn.Select(d => d[f]).Distinct().Order()); // all of them turn up
        Assert.Equal(drawn[0], Draw(1_000_003)); // same seed, same plans
    }

    [Fact]
    public void A_side_without_harvesters_buys_one_before_saving_for_an_outpost()
    {
        var m = Playing(0, AiPlan.Coalition);
        Run(m, SimWorld.TicksPerSecond * 120);
        var home = Home(m, 0);
        foreach (var v in m.Econ.Veins) if ((v.Position - home).Length <= Fix64.FromInt(48)) v.Pool = Math.Min(v.Pool, 5000); // low: it wants to move
        foreach (var u in m.Units.Units) if (u.Faction == 0 && u.Harvest && u.Building == null) u.Hp = Fix64.Zero;
        m.Econ.Deposit(0, Math.Max(0, 1200 - m.Econ.Credits(0))); // enough for a harvester, not for an MCV
        Run(m, SimWorld.TicksPerSecond * 60);
        Assert.Contains(m.Units.Units, u => u.Faction == 0 && u.Harvest && u.Building == null);
    }

    [Fact]
    public void A_turtle_crews_its_bunkers_and_rushes_artillery_that_sets_up_outside()
    {
        var m = Playing(1, AiPlan.HegemonyTurtle);
        m.Econ.Deposit(1, 10_000);
        Unit? Bunker() => m.Units.Units.FirstOrDefault(u => u.Faction == 1 && u.Building is { ConstructionRemaining: 0 } && u.Ability.Garrison);
        for (var i = 0; i < 6 * 60 && !(Bunker() is { } b && Rts.Sim.Transport.TransportSystem.Used(b, m.Units) > 0); i++) Run(m, SimWorld.TicksPerSecond);
        Assert.True(Bunker() is { } manned && Rts.Sim.Transport.TransportSystem.Used(manned, m.Units) > 0, "no bunker was crewed");

        for (var i = 0; i < 9; i++) Spawn(m, 1, "conscript", Home(m, 1) + new FixVec2(Fix64.FromInt(3 + i % 3), Fix64.FromInt(3 + i / 3))); // enough to fill the bunker and have some left
        var tower = Bunker()!;
        var gun = Spawn(m, 0, "precision-battery", tower.Position + (AiBrain.FindWayOut(m, Home(m, 1)) - Home(m, 1)).Normalized() * Fix64.FromInt(15));
        var rushed = false;
        for (var i = 0; i < 30 * SimWorld.TicksPerSecond && !rushed; i++)
        {
            Run(m, 1);
            rushed = m.Units.Units.Any(u => u.Faction == 1 && u.TypeId == "conscript" && u.TargetId == gun.Id && (u.Position - gun.Position).Length > u.Sight);
        }
        Assert.True(rushed, "nobody was sent at the gun");
    }

    [Theory]
    [InlineData(1, "hegemony-shore-gun")]
    [InlineData(2, "ascendant-anchor-spire")]
    public void A_rival_that_faces_a_shipyard_builds_a_coastal_gun(int faction, string gun)
    {
        var m = Skirmish(0, faction);
        m.Ai.SetPlan(0, AiPlan.CoalitionNavy);
        m.Ai.SetPlan(faction, AiPlan.Of(faction)[0]);
        m.Econ.Deposit(0, 5000);
        m.Econ.Deposit(faction, 10_000);
        bool Has(int f, string id) => m.Units.Units.Any(u => u.Faction == f && u.Building?.Id == id);
        for (var i = 0; i < 8 * 60 && !Has(faction, gun); i++) Run(m, SimWorld.TicksPerSecond);
        Assert.True(Has(0, "coalition-shipyard"));
        Assert.True(Has(faction, gun), "no coastal gun");
    }

    [Theory]
    [InlineData(0, "coalition-sam-site")]
    [InlineData(1, "hegemony-flak-cannon")]
    [InlineData(2, "ascendant-skyward-spire")]
    public void A_side_that_faces_massed_aircraft_trains_anti_air_and_puts_a_turret_by_a_refinery(int faction, string gun)
    {
        var m = Skirmish(faction);
        m.Ai.SetPlan(faction, AiPlan.Of(faction)[0]);
        m.Econ.Deposit(faction, 8000);
        Run(m, 4 * 60 * SimWorld.TicksPerSecond);
        int AntiAir() => m.Units.Units.Count(u => u.Faction == faction && u.Building == null && u.Damage.Raw > 0 && (u.Targets & TargetMask.Air) != 0);
        foreach (var u in m.Units.Units.Where(u => u.Faction == faction && u.Building == null && u.Damage.Raw > 0).ToList()) u.Hp = Fix64.Zero;
        var foe = faction == 0 ? 1 : 0;
        for (var i = 0; i < 10; i++) Spawn(m, foe, foe == 0 ? "hawk" : "hind", new FixVec2(Fix64.FromInt(5 + 3 * i), Fix64.FromInt(5))); // far off, parked
        m.Econ.Deposit(faction, 10_000);
        var ok = false;
        for (var i = 0; i < 4 * 60 && !ok; i++)
        {
            Run(m, SimWorld.TicksPerSecond);
            ok = (faction == 1 || AntiAir() >= 4) && // Hegemony's flak hits nothing else: it answers with turrets
                 m.Units.Units.Any(g => g.Faction == faction && g.Building?.Id == gun
                && m.Units.Units.Any(r => r.Faction == faction && r.Building != null && m.UnitsCatalog.IsRefinery(r.Building.Id) && (r.Position - g.Position).Length <= Fix64.FromInt(20)));
        }
        Assert.True(ok, $"{AntiAir()} anti-air units");
    }

    [Fact]
    public void Facing_hidden_snipers_ascendant_brings_a_detector_and_stops_training_dear_foot_soldiers()
    {
        var m = Playing(2, AiPlan.Ascendant.First(p => p.Name == "air"));
        m.Econ.Deposit(2, 8000);
        Run(m, 5 * 60 * SimWorld.TicksPerSecond);
        foreach (var u in m.Units.Units) if (u.Faction == 2 && u.Ability.DetectRadius.Raw > 0) u.Hp = Fix64.Zero;
        for (var i = 0; i < 4; i++) Spawn(m, 0, "marksman", new FixVec2(Fix64.FromInt(125 + 3 * i), Fix64.FromInt(120))); // far from its base
        Run(m, 30 * SimWorld.TicksPerSecond); // what was queued comes out
        var before = m.Units.Units.Select(u => u.Id).ToHashSet();
        m.Econ.Deposit(2, 2000);
        var detector = false;
        for (var i = 0; i < 60; i++)
        {
            Run(m, SimWorld.TicksPerSecond);
            detector |= m.Units.Units.Any(u => u.Faction == 2 && u.Building == null && u.Ability.DetectRadius.Raw > 0);
        }
        Assert.True(detector, "no detector");
        Assert.DoesNotContain(m.Units.Units, u => u.Faction == 2 && !before.Contains(u.Id) && u.TypeId is "disruptor" or "resonator" && !before.Contains(u.Id));
    }

    [Fact]
    public void Against_a_wall_coalition_buys_artillery_not_snipers_and_sends_its_spy_in_with_the_army()
    {
        var m = Skirmish(0, 1);
        m.Ai.SetPlan(0, AiPlan.Coalition);
        m.Ai.SetPlan(1, AiPlan.HegemonyTurtle);
        var seen = new HashSet<EntityId>();
        int guns = 0, snipers = 0;
        for (var i = 0; i < 9 * 60; i++)
        {
            Run(m, SimWorld.TicksPerSecond);
            var walled = m.Units.Units.Count(u => u.Faction == 1 && u.Building != null && u.Damage.Raw > 0) >= 6;
            foreach (var u in m.Units.Units)
                if (u.Faction == 0 && u.Building == null && seen.Add(u.Id) && walled && m.Econ.Credits(0) < 3000)
                {
                    if (u.TypeId == "precision-battery") guns++;
                    if (u.TypeId == "marksman") snipers++;
                }
        }
        Assert.True(guns > snipers, $"{guns} guns, {snipers} snipers");

        // the army goes for the building nearest its own base, by now an outpost: put it there
        var goal = m.Units.Units.Where(u => u.Faction == 1 && u.Building != null).OrderBy(u => (u.Position - Home(m, 0)).LengthSquared).First().Position;
        var from = Home(m, 0);
        var road = Pathfinding.FindPath(m.Map, Pathfinding.NearestOpenCell(m.Map, Cell(from), Cell(goal), MoveDomain.Land), Pathfinding.NearestOpenCell(m.Map, Cell(goal), Cell(from), MoveDomain.Land))!;
        var at = road[^Math.Min(road.Count, 10)];
        for (var i = 0; i < 8; i++) Spawn(m, 0, "lancer-mbt", at + new FixVec2(Fix64.FromInt(i % 4), Fix64.FromInt(i / 4))).Hp = Fix64.FromInt(20_000);
        var spy = Spawn(m, 0, "operative", at);
        spy.Hp = Fix64.FromInt(20_000);
        var struck = false;
        for (var t = 0; t < 120 * SimWorld.TicksPerSecond && !struck; t++)
        {
            Run(m, 1);
            struck = m.World.Events.Any(e => e.Kind == SimEventKind.Sabotaged && e.Target == spy.Id && m.Units.Find(e.Subject)?.Faction == 1);
        }
        Assert.True(struck, "the spy shut nothing down");
    }

    [Fact]
    public void Against_a_carrier_hegemony_posts_a_pike_as_lookout_and_puts_flak_by_its_power()
    {
        var m = Skirmish(0, 1);
        m.Ai.SetPlan(0, AiPlan.CoalitionNavy);
        m.Ai.SetPlan(1, AiPlan.HegemonyTurtle);
        m.Econ.Deposit(0, 15_000);
        m.Econ.Deposit(1, 15_000);
        bool pike = false, flak = false;
        for (var i = 0; i < 14 * 60 && !(pike && flak) && !m.Match.Over; i++)
        {
            Run(m, SimWorld.TicksPerSecond);
            pike |= m.Units.Units.Any(u => u.Faction == 1 && u.TypeId == "pike");
            flak |= m.Units.Units.Count(u => u.Faction == 1 && u.Building?.Id == "hegemony-flak-cannon") >= 3; // its build order has two
        }
        Assert.True(pike, "no lookout");
        Assert.True(flak, "no extra flak");
    }

    [Fact]
    public void Planes_waiting_for_a_raid_defend_their_own_base()
    {
        var m = Playing(0, AiPlan.CoalitionAir);
        Run(m, 60 * SimWorld.TicksPerSecond);
        var home = Home(m, 0);
        var hawk = Spawn(m, 0, "hawk", home);
        Run(m, 5 * SimWorld.TicksPerSecond);
        Assert.Equal(EntityId.None, hawk.TargetId); // too few to raid: it waits
        var raider = Spawn(m, 1, "bulwark", home + new FixVec2(Fix64.FromInt(18), Fix64.Zero));
        raider.Hp = Fix64.FromInt(20_000);
        var fought = false;
        for (var i = 0; i < 20 * SimWorld.TicksPerSecond && !fought; i++)
        {
            Run(m, 1);
            fought = m.World.Events.Any(e => e.Kind == SimEventKind.Shot && e.Subject == hawk.Id && e.Target == raider.Id);
        }
        Assert.True(fought, "the plane sat the attack out");
    }

    [Fact]
    public void Waiting_ships_defend_their_own_base()
    {
        var m = Playing(0, AiPlan.CoalitionNavy);
        Run(m, 60 * SimWorld.TicksPerSecond);
        var home = Home(m, 0);
        var sea = Enumerable.Range(0, m.Map.Width * m.Map.Height).Select(i => (X: i % m.Map.Width, Y: i / m.Map.Width))
            .Where(c => m.Map.IsWalkable(c.X, c.Y, MoveDomain.Naval)).OrderBy(c => (GameMap.CellCenter(c.X, c.Y) - home).LengthSquared).First();
        var ship = Spawn(m, 0, "cutter", GameMap.CellCenter(sea.X, sea.Y));
        Assert.Equal(MoveDomain.Naval, ship.Domain);
        for (var i = 0; i < 60 && (i < 3 || m.Orders.ContainsKey(ship.Id)); i++) Run(m, SimWorld.TicksPerSecond); // it sails to where the fleet gathers
        Assert.False(ship.AttackMoving); // one ship is no fleet: it waits
        // on the far side of the base, out of the ship's sight: only an order brings it over
        var away = home - ship.Position;
        var raider = Spawn(m, 1, "bulwark", home + away * (Fix64.FromInt(12) / away.Length));
        raider.Hp = Fix64.FromInt(20_000);
        Assert.True((raider.Position - ship.Position).Length > ship.Sight + Fix64.FromInt(2), $"{(raider.Position - ship.Position).Length.ToDouble()} sight {ship.Sight.ToDouble()} sea {away.Length.ToDouble()}");
        var answered = false;
        for (var i = 0; i < 5 * SimWorld.TicksPerSecond && !answered; i++)
        {
            Run(m, 1);
            answered = ship.AttackMoving;
        }
        Assert.True(answered, "the ship sat the attack out");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Only_a_fortress_leaves_its_outpost_to_turrets(bool fortress)
    {
        var (faction, tank, yard) = (1, "bulwark", "hegemony-construction-yard");
        var m = Playing(faction, fortress ? AiPlan.HegemonyTurtle : AiPlan.Hegemony);
        Run(m, 60 * SimWorld.TicksPerSecond);
        var home = Home(m, faction);
        var vein = m.Econ.Veins.Where(v => (v.Position - home).Length > Fix64.FromInt(48)).OrderBy(v => (v.Position - home).LengthSquared).First();
        var outpost = PutBuilding(m, yard, vein.Position + new FixVec2(Fix64.FromInt(6), Fix64.FromInt(6)));
        var unit = Spawn(m, faction, tank, AiBrain.FindWayOut(m, home));
        var start = (unit.Position - outpost.Position).Length;
        Run(m, 15 * SimWorld.TicksPerSecond);
        var went = start - (unit.Position - outpost.Position).Length > Fix64.FromInt(8);
        Assert.Equal(!fortress, went);
    }

    [Fact]
    public void A_siege_gun_gets_a_scout_that_sees_the_wall_for_it()
    {
        var m = Playing(2, AiPlan.Ascendant[0]);
        Run(m, 60 * SimWorld.TicksPerSecond);
        var wall = AiBrain.FindWayOut(m, Home(m, 2));
        var towers = Enumerable.Range(0, 5).Select(i => PutBuilding(m, "hegemony-cannon-tower", Home(m, 2) + (wall - Home(m, 2)) * Fix64.FromInt(2) + new FixVec2(Fix64.FromInt(3 * i), Fix64.Zero))).ToList();
        for (var i = 0; i < 4; i++) Spawn(m, 2, "rift-lance", Home(m, 2) + new FixVec2(Fix64.FromInt(i), Fix64.FromInt(6)));
        m.Econ.Deposit(2, 5000);
        var eye = false;
        PutBuilding(m, "ascendant-aerie", Home(m, 2) + new FixVec2(Fix64.FromInt(6), Fix64.Zero));
        for (var i = 0; i < 120 && !eye; i++)
        {
            Run(m, SimWorld.TicksPerSecond);
            eye = m.Units.Units.Any(u => u.Faction == 2 && u.TypeId == "eye" && towers.Any(t => (t.Position - u.Position).Length <= u.Sight));
        }
        Assert.True(eye, "nobody looks at the wall for the guns");
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(0, false)]
    public void A_turtle_attacks_with_a_dozen_tanks_only_once_it_marches(int marchAt, bool goes)
    {
        Assert.Equal(9, AiPlan.HegemonyTurtle.MarchAt);
        var m = Playing(1, AiPlan.HegemonyTurtle with { MarchAt = marchAt });
        Run(m, 2 * 60 * SimWorld.TicksPerSecond);
        // on the open ground where the army gathers, 10 cells toward the way out
        var home = Home(m, 1);
        var way = AiBrain.FindWayOut(m, home) - home;
        var rally = home + way * (Fix64.FromInt(10) / way.Length);
        var open = Enumerable.Range(0, m.Map.Width * m.Map.Height).Select(i => (X: i % m.Map.Width, Y: i / m.Map.Width))
            .Where(c => m.Map.IsWalkable(c.X, c.Y, MoveDomain.Land)).OrderBy(c => (GameMap.CellCenter(c.X, c.Y) - rally).LengthSquared).Take(18).ToList(); // four of them go to the oil rig
        foreach (var c in open) Spawn(m, 1, "bulwark", GameMap.CellCenter(c.X, c.Y));
        Run(m, 30 * SimWorld.TicksPerSecond);
        Assert.Equal(goes, m.Ai.Waves > 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_turtle_goes_for_new_ore_while_a_tank_plan_still_waits(bool turtle)
    {
        var m = Playing(1, turtle ? AiPlan.HegemonyTurtle : AiPlan.Hegemony);
        Run(m, 60 * SimWorld.TicksPerSecond);
        var home = Home(m, 1);
        m.Econ.Deposit(1, 20_000);
        var went = false;
        for (var i = 0; i < 6 * 60 && !went; i++)
        {
            var near = m.Econ.Veins.Where(v => (v.Position - home).Length <= Fix64.FromInt(48)).ToList();
            foreach (var v in near) v.Pool = 55_000 / near.Count; // neither rich nor low
            Run(m, SimWorld.TicksPerSecond);
            went = m.Units.Units.Any(u => u.Faction == 1 && u.Building?.Queue.Contains("foundry-crawler") == true);
        }
        Assert.Equal(turtle, went);
    }

    [Theory]
    [InlineData(22, 4, false)] // a free lane on both sides
    [InlineData(20, 4, false)] // against one wall: the other side is open
    [InlineData(20, 7, true)]  // wall to wall
    [InlineData(40, 5, false)] // open ground
    public void A_building_may_not_plug_a_passage(int y, int size, bool cuts)
    {
        // open ground left and right, joined by a passage 7 cells high (rows 20 to 26) and 12 long
        var rows = Enumerable.Range(0, 48).Select(r => r is >= 20 and <= 26 || r >= 38 ? new string('.', 48) : new string('.', 18) + new string('#', 12) + new string('.', 18));
        var m = new Arena(map: $$"""{"width":48,"height":48,"terrain":["{{string.Join("\",\"", rows)}}"]}""").M;
        Assert.Equal(cuts, AiBrain.Cuts(m.Map, 22, y, size, size));
    }

    [Fact]
    public void A_second_building_may_not_close_the_lane_the_first_one_left()
    {
        var rows = Enumerable.Range(0, 48).Select(r => r is >= 20 and <= 26 ? new string('.', 48) : new string('.', 18) + new string('#', 12) + new string('.', 18));
        var m = new Arena(map: $$"""{"width":48,"height":48,"terrain":["{{string.Join("\",\"", rows)}}"]}""").M;
        PutBuilding(m, "hegemony-furnace", At(23, 21)); // 3x3 on rows 20 to 22
        Assert.False(m.Map.IsWalkable(23, 20));
        Assert.True(AiBrain.Cuts(m.Map, 25, 23, 4, 4));
        Assert.False(AiBrain.Cuts(m.Map, 25, 24, 2, 2));
    }

    /// <summary>A marched turtle with a yard, power, a war factory and six turrets, no ore on the map, and a rival (side 2)
    /// with a yard and `army` tanks.</summary>
    private static MatchWorld BrokeTurtle(int army, int credits, int marchAt = 1)
    {
        var m = Skirmish(1);
        m.Ai.SetPlan(1, AiPlan.HegemonyTurtle with { MarchAt = marchAt });
        Run(m, 60 * SimWorld.TicksPerSecond);
        foreach (var v in m.Econ.Veins) v.Pool = 0;
        m.Econ.TrySpend(1, m.Econ.Credits(1));
        m.Econ.Deposit(1, credits);
        var home = Home(m, 1);
        foreach (var (id, count) in new[] { ("hegemony-furnace", 5), ("hegemony-war-factory", 1), ("hegemony-cannon-tower", 6) })
            for (var i = 0; i < count; i++)
            {
                var at = Enumerable.Range(0, 60 * 60).Select(k => home + new FixVec2(Fix64.FromInt(k % 60 - 30), Fix64.FromInt(k / 60 - 30)))
                    .Where(p => m.Map.CanOccupy(p.X.ToIntFloor() - 3, p.Y.ToIntFloor() - 3, 7, 7)).OrderBy(p => (p - home).LengthSquared).First();
                PutBuilding(m, id, at);
            }
        var far = new FixVec2(Fix64.FromInt(130), Fix64.FromInt(30));
        PutBuilding(m, "ascendant-construction-yard", far);
        for (var i = 0; i < army; i++) Spawn(m, 2, "glaive", far + new FixVec2(Fix64.FromInt(5), Fix64.FromInt(i - 5)));
        return m;
    }

    private static int Walls(MatchWorld m) => m.Units.Units.Count(u => u.Faction == 1 && u.Building?.Id == "hegemony-cannon-tower");

    [Theory]
    [InlineData(0, 200, 1, true)]   // the rival is spent
    [InlineData(12, 200, 1, false)] // it still has an army
    [InlineData(0, 5000, 1, false)] // the turtle has money for tanks anyway
    [InlineData(0, 200, 20, false)] // not marching yet
    public void A_turtle_sells_walls_for_tanks_once_its_enemy_is_drained(int army, int credits, int marchAt, bool sells)
    {
        var m = BrokeTurtle(army, credits, marchAt);
        Assert.Equal(6, Walls(m));
        Run(m, 6 * SimWorld.TicksPerSecond);
        if (!sells) { Assert.Equal(6, Walls(m)); return; }
        Assert.Equal(3, Walls(m)); // it keeps a few against a raid
        // whoever is already out goes on instead of walking home
        var scout = Spawn(m, 1, "bulwark", new FixVec2(Fix64.FromInt(130), Fix64.FromInt(120)));
        Run(m, 2 * SimWorld.TicksPerSecond);
        Assert.True(scout.AttackMoving);
        Run(m, 60 * SimWorld.TicksPerSecond);
        Assert.Equal(3, Walls(m)); // and builds no new ones
        Assert.Contains(m.Units.Units, u => u.Faction == 1 && u.Building == null && u.Armor == ArmorClass.Heavy && u.Damage.Raw > 0);
    }

    private static Unit TheRig(MatchWorld m) => m.Units.Units.Single(u => u.Ability.HoldCapture);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void A_side_takes_the_oil_rig_with_part_of_its_army_and_leaves_a_guard(int faction)
    {
        var m = Playing(faction, AiPlan.Of(faction)[0]);
        Run(m, 60 * SimWorld.TicksPerSecond);
        var spot = Home(m, faction);
        for (var i = 0; i < 10; i++) Spawn(m, faction, faction switch { 0 => "rifleman", 1 => "conscript", _ => "adept" }, AiBrain.FindWayOut(m, spot));
        for (var i = 0; i < 4 * 60 && TheRig(m).Faction != faction; i++) Run(m, SimWorld.TicksPerSecond);
        Assert.Equal(faction, TheRig(m).Faction);
        Run(m, 30 * SimWorld.TicksPerSecond);
        Assert.InRange(m.Units.Units.Count(u => u.Faction == faction && u.Building == null && (u.Position - TheRig(m).Position).Length <= Fix64.FromInt(8)), 1, 8);
    }

    [Fact]
    public void A_turtle_leaves_the_oil_rig_alone_until_it_marches()
    {
        var m = Playing(1, AiPlan.HegemonyTurtle with { MarchAt = 5 });
        Run(m, 60 * SimWorld.TicksPerSecond);
        for (var i = 0; i < 10; i++) Spawn(m, 1, "conscript", AiBrain.FindWayOut(m, Home(m, 1)));
        Run(m, 4 * 60 * SimWorld.TicksPerSecond - 1);
        Assert.Equal(Factions.Neutral, TheRig(m).Faction);
        for (var i = 0; i < 4 * 60 && TheRig(m).Faction != 1; i++) Run(m, SimWorld.TicksPerSecond);
        Assert.Equal(1, TheRig(m).Faction);
    }

    [Fact]
    public void A_wrecked_rig_gets_an_engineer()
    {
        var m = Playing(1, AiPlan.Hegemony);
        Run(m, 60 * SimWorld.TicksPerSecond);
        TheRig(m).Hp = Fix64.Zero;
        for (var i = 0; i < 10; i++) Spawn(m, 1, "conscript", AiBrain.FindWayOut(m, Home(m, 1)));
        for (var i = 0; i < 6 * 60 && TheRig(m).Faction != 1; i++) Run(m, SimWorld.TicksPerSecond);
        Assert.Equal(1, TheRig(m).Faction);
        Assert.False(TheRig(m).Building!.Wrecked);
    }

    [Fact]
    public void The_rush_runs_three_harvesters_on_one_refinery_and_builds_its_second_late()
    {
        var rush = AiPlan.Ascendant.Single(p => p.Name == "rush");
        var second = rush.BuildOrder.ToList().LastIndexOf("ascendant-wellspring");
        Assert.All(AiPlan.Ascendant.Where(p => p.Name != "rush"), p => Assert.True(p.BuildOrder.ToList().LastIndexOf("ascendant-wellspring") < second));
        var m = Playing(2, rush);
        var three = false;
        for (var i = 0; i < 6 * 60 && !three; i++)
        {
            Run(m, SimWorld.TicksPerSecond);
            three = m.Units.Units.Count(u => u.Faction == 2 && u.Harvest && u.Building == null) >= 3
                && m.Units.Units.Count(u => u.Faction == 2 && u.Building?.Id == "ascendant-wellspring") == 1;
        }
        Assert.True(three, "no third harvester on the first refinery");
    }

    [Fact]
    public void A_navy_launches_a_fleet_with_a_carrier_that_sails_for_the_enemy()
    {
        var m = Skirmish(0, 1);
        m.Ai.SetPlan(0, AiPlan.CoalitionNavy);
        m.Ai.SetPlan(1, AiPlan.Hegemony);
        m.Econ.Deposit(0, 30_000);
        var yard = FixVec2.Zero;
        bool carrier = false, sailed = false;
        for (var i = 0; i < 12 * 60 && !(carrier && sailed) && !m.Match.Over; i++)
        {
            Run(m, SimWorld.TicksPerSecond);
            if (yard == FixVec2.Zero && m.Units.Units.FirstOrDefault(u => u.Building?.Id == "coalition-shipyard") is { } s) yard = s.Position;
            var ships = m.Units.Units.Where(u => u.Faction == 0 && u.Building == null && u.Domain == MoveDomain.Naval).ToList();
            carrier |= ships.Any(u => u.Ability.IsCarrier);
            sailed |= ships.Any(u => u.AttackMoving && (u.Position - yard).Length > Fix64.FromInt(20));
        }
        Assert.True(carrier, "no carrier");
        Assert.True(sailed, "the fleet stayed home");
    }

    private static MatchWorld Playing(int faction, AiPlan plan)
    {
        var m = Skirmish(faction);
        m.Ai.SetPlan(faction, plan);
        return m;
    }

    private static (int, int) Cell(FixVec2 p) => (GameMap.CellOf(p.X), GameMap.CellOf(p.Y));

    private static FixVec2 Home(MatchWorld m, int faction) =>
        m.Units.Units.First(u => u.Faction == faction && u.Building != null && m.BuildingsCatalog.Get(u.Building.Id).Category == "construction-yard").Position;

    private static Unit Spawn(MatchWorld m, int faction, string type, FixVec2 at)
    {
        var p = m.UnitsCatalog.Get(type);
        return m.Units.Spawn(m.World.Ids.Next(), at, p.Speed, p.Radius, p.Profile() with { Faction = faction });
    }

    [Fact]
    public void Every_plan_builds_only_its_own_sides_buildings_and_starts_with_power_and_a_refinery()
    {
        var m = Skirmish();
        foreach (var (plan, faction) in Enumerable.Range(0, 3).SelectMany(f => AiPlan.Of(f).Select(p => (p, f))))
        {
            Assert.All(plan.BuildOrder, id => Assert.Equal(faction, m.BuildingsCatalog.Get(id).Faction));
            Assert.True(m.BuildingsCatalog.Get(plan.BuildOrder[0]).Power > 0);
            Assert.True(m.UnitsCatalog.IsRefinery(plan.BuildOrder[1]));
            if (plan.Favoured is { } f) Assert.Contains(f, plan.BuildOrder);
        }
    }

    private static FixVec2 At(double x, double y) => new(Fix64.FromDouble(x), Fix64.FromDouble(y));

    private static Unit PutBuilding(MatchWorld m, string building, FixVec2 at) =>
        Rts.Sim.Production.ProductionSystem.SpawnStructure(m.BuildingsCatalog, m.Units, m.Map, m.World.Ids, building, at.X.ToIntFloor(), at.Y.ToIntFloor());

    /// <summary>A Hegemony turtle with its yard, and a finished repair tower 8 cells toward its way out.</summary>
    private static (MatchWorld M, FixVec2 Home, Unit Tower) TurtleWithTower()
    {
        var m = Skirmish(1);
        m.Ai.SetPlan(1, AiPlan.HegemonyTurtle);
        Run(m, 300);
        var home = m.Units.Units.First(u => u.Faction == 1 && u.Building != null).Position;
        for (var i = 0; i < 2; i++) PutBuilding(m, "hegemony-furnace", home + new FixVec2(Fix64.FromInt(5), Fix64.FromInt(4 * i)));
        var tower = PutBuilding(m, "hegemony-repair-tower", home + new FixVec2(Fix64.FromInt(-8), Fix64.FromInt(-4)));
        return (m, home, tower);
    }

    [Fact]
    public void A_turtle_switches_its_tower_to_repair_and_back_when_an_enemy_comes_in_range()
    {
        var (m, _, tower) = TurtleWithTower();
        var tank = Spawn(m, 1, "bulwark", tower.Position + new FixVec2(Fix64.FromInt(-3), Fix64.Zero));
        tank.Hp = tank.MaxHp / Fix64.FromInt(2);
        Run(m, 60);
        Assert.True(tower.Repairing);
        Assert.True(tank.Hp > tank.MaxHp / Fix64.FromInt(2));
        Spawn(m, 0, "lancer-mbt", tower.Position + new FixVec2(Fix64.FromInt(-6), Fix64.Zero));
        Run(m, 40);
        Assert.False(tower.Repairing);
    }

    [Fact]
    public void A_turtles_hurt_tank_pulls_back_to_the_repair_tower_until_it_is_fit()
    {
        var (m, _, tower) = TurtleWithTower();
        var tank = Spawn(m, 1, "bulwark", AiBrain.FindWayOut(m, Home(m, 1)));
        tank.Hp = tank.MaxHp / Fix64.FromInt(5);
        Run(m, 30 * SimWorld.TicksPerSecond);
        Assert.True((tank.Position - tower.Position).Length < Fix64.FromInt(9), $"still {(tank.Position - tower.Position).Length.ToDouble():F1} away");
        Assert.True(tank.Hp > tank.MaxHp * Fix64.Ratio(1, 2), $"{tank.Hp.ToDouble():F0} of {tank.MaxHp.ToDouble():F0}");
    }

    [Fact]
    public void Soldiers_shoot_a_repairer_already_in_reach_but_nobody_walks_to_one()
    {
        foreach (var (cells, shot) in new[] { (3, true), (12, false) })
        {
            var m = Skirmish(1);
            Run(m, 300);
            var home = m.Units.Units.First(u => u.Faction == 1 && u.Building != null).Position;
            var spot = home + new FixVec2(Fix64.FromInt(-10), Fix64.FromInt(-4));
            var squad = Enumerable.Range(0, 10).Select(i => Spawn(m, 1, "conscript", spot + new FixVec2(Fix64.Zero, Fix64.Ratio(i, 2)))).ToList();
            var bait = Spawn(m, 2, "adept", spot + new FixVec2(Fix64.Ratio(-3, 2), Fix64.FromInt(2)));
            bait.Hp = Fix64.FromInt(20_000); // outlasts the test, so only an order moves their fire
            var weaver = Spawn(m, 2, "weaver", spot + new FixVec2(Fix64.FromInt(-cells), Fix64.FromInt(2)));
            var start = weaver.Hp;
            Run(m, 60);
            Assert.Equal(shot, weaver.Hp < start);
            if (!shot) Assert.All(squad, u => Assert.NotEqual(weaver.Id, u.TargetId));
        }
    }

    [Fact]
    public void A_computer_match_is_deterministic()
    {
        var a = Skirmish(0, 1, 2);
        var b = Skirmish(0, 1, 2);
        Run(a, 3 * 60 * SimWorld.TicksPerSecond);
        Run(b, 3 * 60 * SimWorld.TicksPerSecond);
        Assert.Equal(a.World.StateHash(), b.World.StateHash());
    }

    [Fact]
    public void Without_computer_players_nothing_is_sent()
    {
        var m = Skirmish();
        Run(m, 200);
        Assert.Contains(m.Units.Units, u => u.DeploysTo != null); // the MCVs never deployed
    }

    [Fact]
    public void With_two_rivals_a_side_sends_its_waves_at_each_in_turn()
    {
        var m = Skirmish(0, 1, 2);
        m.Ai.SetPlan(1, AiPlan.Hegemony);
        var goals = new HashSet<int>();
        m.World.Systems.Add((_, due) =>
        {
            foreach (var c in due.OfType<AttackMoveCommand>().Where(c => c.Faction == 1 && c.Units.Length >= 6))
                if (m.Units.Units.FirstOrDefault(u => u.Building != null && u.Faction is 0 or 2 && u.Position == c.Target) is { } goal)
                    goals.Add(goal.Faction);
        });
        for (var i = 0; i < 14 * 60 && goals.Count < 2; i++) Run(m, SimWorld.TicksPerSecond);
        Assert.Equal(new[] { 0, 2 }, goals.OrderBy(f => f));
    }
}
