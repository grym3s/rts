using System.Text.Json;
using System.Text.Json.Nodes;
using Rts.Sim.Ai;
using Rts.Sim.Core;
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
            var mine = m.Units.Units.Where(u => u.Faction == f && u.Hp.Raw > 0 && u.Building != null)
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
    public void Each_side_plays_its_own_plan_and_ascendant_draws_one_from_the_seed()
    {
        string Draw(ulong seed)
        {
            var m = Skirmish(seed, 0, 1, 2);
            Run(m, SimWorld.TicksPerSecond);
            Assert.Equal("balanced", m.Ai.PlanOf(0));
            Assert.Equal("tanks", m.Ai.PlanOf(1));
            return m.Ai.PlanOf(2);
        }
        var drawn = Enumerable.Range(1, 40).Select(i => Draw((ulong)i * 1_000_003)).ToList();
        Assert.Equal(AiPlan.Ascendant.Select(p => p.Name).Order(), drawn.Distinct().Order()); // all four turn up
        Assert.Equal(drawn[0], Draw(1_000_003)); // same seed, same plan
    }

    [Fact]
    public void Every_plan_builds_only_its_own_sides_buildings_and_starts_with_power_and_a_refinery()
    {
        var m = Skirmish();
        foreach (var (plan, faction) in AiPlan.Ascendant.Select(p => (p, 2)).Append((AiPlan.Coalition, 0)).Append((AiPlan.Hegemony, 1)))
        {
            Assert.All(plan.BuildOrder, id => Assert.Equal(faction, m.BuildingsCatalog.Get(id).Faction));
            Assert.True(m.BuildingsCatalog.Get(plan.BuildOrder[0]).Power > 0);
            Assert.True(m.UnitsCatalog.IsRefinery(plan.BuildOrder[1]));
            if (plan.Favoured is { } f) Assert.Contains(f, plan.BuildOrder);
        }
    }

    private static FixVec2 At(double x, double y) => new(Fix64.FromDouble(x), Fix64.FromDouble(y));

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
}
