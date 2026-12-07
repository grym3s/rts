using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace Rts.Game.World;

/// <summary>Typed loader for content/scenarios and content/maps. Reads only; no rules.
/// The sim world itself is built by sim/setup MatchWorld — this loader only pins the file
/// shape and the repo paths so the game can boot from a scenario without guessing.</summary>
public static class ScenarioLoader
{
    public const string DefaultScenarioId = "tri-point-skirmish";

    /// <summary>A loaded scenario plus its repo root (the parent of content/).</summary>
    public sealed record LoadedScenario(string Id, string Path, JsonElement Scenario, string RepoRoot);

    /// <summary>The repo root: the parent of content/ (res:// is &lt;repo&gt;/game). Exported
    /// builds have no filesystem res://, so fall back to the current directory there.</summary>
    public static string RepoRoot()
    {
        var res = ProjectSettings.GlobalizePath("res://");
        if (string.IsNullOrEmpty(res) || res.StartsWith("res://", StringComparison.Ordinal))
            return Directory.GetCurrentDirectory();
        return Path.GetDirectoryName(res.TrimEnd('/'))!;
    }

    /// <summary>Resolve a scenario id (or path) to an absolute scenario JSON. In the editor the
    /// scenarios sit next to the project (repo/content/scenarios); an exported build runs from a
    /// temp res://, so a content/scenarios directory under the current directory is the fallback.</summary>
    public static string ResolveScenarioPath(string? scenarioId)
    {
        var id = string.IsNullOrWhiteSpace(scenarioId) ? DefaultScenarioId : scenarioId.Trim();
        if (id.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) id = id[..^5];
        foreach (var root in new[] { RepoRoot(), Directory.GetCurrentDirectory() })
        {
            var path = Path.Combine(root, "content", "scenarios", id + ".json");
            if (File.Exists(path)) return path;
        }
        throw new FileNotFoundException($"scenario '{id}' not found under {RepoRoot()} or the current directory");
    }

    /// <summary>Load a scenario JSON file into a typed record. Validates schemaVersion == 2.</summary>
    public static LoadedScenario Load(string? scenarioId)
    {
        var path = ResolveScenarioPath(scenarioId);
        var doc = JsonDocument.Parse(File.ReadAllText(path));
        var schema = doc.RootElement.GetProperty("schemaVersion").GetInt32();
        if (schema != 2)
            throw new InvalidDataException($"unsupported scenario schema {schema} in {path} (expects 2)");
        var repoRoot = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", ".."));
        return new LoadedScenario(Path.GetFileNameWithoutExtension(path), path, doc.RootElement.Clone(), repoRoot);
    }

    /// <summary>One authored map feature (content/maps `features`): a base, harbour, causeway,
    /// seam or rig marker. Presentation only (roads, tree exclusion); the sim never reads these.</summary>
    public sealed record MapFeature(string Type, string? Player, Vector2? At, Vector2? From, Vector2? To);

    /// <summary>Features of the content/maps file whose terrain rows match the scenario's
    /// `map.terrain` (scenarios embed the rows, not the map id). Empty when no map file matches.</summary>
    public static List<MapFeature> FindMapFeatures(JsonElement scenarioMap)
    {
        var result = new List<MapFeature>();
        if (!scenarioMap.TryGetProperty("terrain", out var terrain) || terrain.ValueKind != JsonValueKind.Array) return result;
        var rows = new List<string>();
        foreach (var r in terrain.EnumerateArray()) rows.Add(r.GetString() ?? "");
        var dir = Path.Combine(RepoRoot(), "content", "maps");
        if (!Directory.Exists(dir)) return result;
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var root = doc.RootElement;
                if (!root.TryGetProperty("rows", out var mapRows) || mapRows.GetArrayLength() != rows.Count) continue;
                var i = 0;
                var same = true;
                foreach (var r in mapRows.EnumerateArray())
                    if (r.GetString() != rows[i++]) { same = false; break; }
                if (!same || !root.TryGetProperty("features", out var features)) continue;
                foreach (var f in features.EnumerateArray())
                {
                    var type = f.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
                    var player = f.TryGetProperty("player", out var p) ? p.GetString() : null;
                    result.Add(new MapFeature(type, player, Point(f, "at"), Point(f, "from"), Point(f, "to")));
                }
                return result;
            }
            catch (JsonException)
            {
                // not a typed map file; skip
            }
        }
        return result;
    }

    private static Vector2? Point(JsonElement f, string name) =>
        f.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array && v.GetArrayLength() >= 2
            ? new Vector2((float)v[0].GetDouble(), (float)v[1].GetDouble())
            : null;

    /// <summary>Typed map data from content/maps/<mapId>.json: width, height, rows of '.~#='.</summary>
    public sealed record MapData(int Width, int Height, string[] Rows);

    /// <summary>Load a typed map file from content/maps/<mapId>.json.</summary>
    public static MapData LoadMap(string mapId)
    {
        var repoRoot = RepoRoot();
        var path = Path.Combine(repoRoot, "content", "maps", mapId + ".json");
        if (!File.Exists(path)) throw new FileNotFoundException($"map '{mapId}' not found: {path}");
        var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        var width = root.GetProperty("width").GetInt32();
        var height = root.GetProperty("height").GetInt32();
        var rows = new string[height];
        var y = 0;
        foreach (var row in root.GetProperty("rows").EnumerateArray())
        {
            var line = row.GetString()!;
            if (line.Length != width || y >= height)
                throw new InvalidDataException($"map row {y} is {line.Length} wide, map is {width}x{height}");
            rows[y++] = line;
        }
        if (y != height) throw new InvalidDataException($"map has {y} rows, map is {height} high");
        return new MapData(width, height, rows);
    }
}
