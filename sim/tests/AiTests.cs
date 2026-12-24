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
    private static MatchWorld Skirmish(params int[] ai)
    {
        var path = Path.Combine(Arena.RepoRoot(), "content", "scenarios", "tri-point-skirmish.json");
        var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        root["commands"] = new JsonArray();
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
            var yard = mine.Single(b => b.Category == "construction-yard").Position;
            var front = AiBrain.FindWayOut(m, yard);
            var toYard = (yard - front).Length;
            var defenses = mine.Where(b => b.Category == "defense").ToList();
            Assert.NotEmpty(defenses);
            Assert.All(defenses, b => Assert.True((b.Position - front).Length < toYard, $"faction {f}: defense at {b.Position}"));
            var behind = mine.Count(b => b.Category is "power" or "economy" or "production" or "tech" && (b.Position - front).Length > toYard);
            Assert.True(behind >= 3, $"faction {f}: {behind} buildings behind the yard");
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
