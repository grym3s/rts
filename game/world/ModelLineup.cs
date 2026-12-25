using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Rts.Sim.Units;

namespace Rts.Game.World;

/// <summary>Builds the `--lineup [coalition|hegemony|ascendant]` scenario from the live catalogs: every
/// unit and building of that side (all sides without a name, which needs far more memory) in rows (infantry, vehicles, aircraft, ships, defences, buildings) with room between
/// them, on flat ground. Main draws it without stepping the sim, so nothing fights.</summary>
public static class ModelLineup
{
    public const int Width = 150;

    private static readonly string[] Sides = { "coalition", "hegemony", "ascendant" };

    public static ScenarioLoader.LoadedScenario Build(string repoRoot, string side)
    {
        var only = System.Array.IndexOf(Sides, side.ToLowerInvariant());
        var units = UnitCatalog.LoadFromDirectory(Path.Combine(repoRoot, "content", "units")).All.ToList();
        var buildings = BuildingCatalog.LoadFromDirectory(Path.Combine(repoRoot, "content", "buildings")).All.ToList();
        var placedUnits = new List<object>();
        var placedBuildings = new List<object>();
        var y = 14;

        void Row(IEnumerable<(string Id, bool Building)> items, int step, int depth)
        {
            var x = 10;
            var any = false;
            foreach (var (id, isBuilding) in items)
            {
                if (x > Width - 10) { x = 10; y += depth; }
                if (isBuilding) placedBuildings.Add(new { building = id, at = new[] { x, y } });
                else placedUnits.Add(new { unit = id, at = new[] { x + 0.5, y + 0.5 } });
                x += step;
                any = true;
            }
            if (any) y += depth;
        }

        for (var faction = 0; faction < 3; faction++)
        {
            if (only >= 0 && faction != only) continue;
            var f = faction;
            var mine = units.Where(u => u.Faction == f).ToList();
            IEnumerable<(string, bool)> Kind(System.Func<string, bool> armor) =>
                mine.Where(u => armor(u.Armor.ToString())).Select(u => (u.Id, false));
            Row(Kind(a => a == "Infantry"), 6, 8);
            Row(Kind(a => a is "Light" or "Heavy"), 10, 11);
            Row(Kind(a => a == "Air"), 19, 18);
            Row(Kind(a => a is "LightNaval" or "HeavyNaval" or "Submerged"), 15, 27);
            Row(buildings.Where(b => b.Faction == f && b.Category == "defense").Select(b => (b.Id, true)), 8, 9);
            Row(buildings.Where(b => b.Faction == f && b.Category != "defense").Select(b => (b.Id, true)), 10, 11);
            y += 10;
        }

        var json = JsonSerializer.SerializeToElement(new
        {
            schemaVersion = 2,
            seed = 1,
            map = new { width = Width, height = y },
            units = placedUnits,
            structures = placedBuildings,
        });
        return new ScenarioLoader.LoadedScenario("model-lineup", "", json, repoRoot);
    }
}
