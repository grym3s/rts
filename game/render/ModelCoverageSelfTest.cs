using System.Collections.Generic;
using System.IO;
using Godot;

namespace Rts.Game;

/// <summary>Headless coverage check for the model catalog (godot --path game --headless
/// res://render/model-coverage.tscn, after an import run). Reads every unit JSON in
/// content/units/, classifies each id through the real ModelRegistry (exact GLB, archetype
/// fallback, or proxy-null), and fails when an id whose name contains a fallback key does
/// NOT resolve — that means a key's archetype GLB is missing, i.e. the Drive assets are out
/// of sync (run `make asset-sync`). Ids with no key match resolve to null by design and keep
/// the renderer's batched proxy. Prints a summary plus MODEL_COVERAGE PASS and exits 0, or
/// each failure and exits 1.</summary>
public partial class ModelCoverageSelfTest : Node
{
    private readonly List<string> _failures = new();

    public override void _Ready()
    {
        string unitsDir = ProjectSettings.GlobalizePath("res://") + "../content/units";
        if (!Directory.Exists(unitsDir))
        {
            GD.PrintErr($"MODEL_COVERAGE FAIL: content/units not found at {unitsDir} (run inside a repo checkout)");
            GetTree().Quit(1);
            return;
        }

        var ids = new List<string>();
        foreach (string file in Directory.GetFiles(unitsDir, "*.json"))
        {
            var json = new Json();
            if (json.Parse(File.ReadAllText(file)) != Error.Ok)
            {
                _failures.Add($"{Path.GetFileName(file)}: invalid JSON");
                continue;
            }
            var data = json.Data;
            if (data.VariantType == Variant.Dictionary
                && data.AsGodotDictionary() is { } dict
                && dict.TryGetValue("id", out Variant idValue)
                && idValue.VariantType == Variant.String)
                ids.Add(idValue.AsString());
            else
                _failures.Add($"{Path.GetFileName(file)}: no string \"id\" field");
        }
        ids.Sort();

        int exact = 0, fallback = 0, proxy = 0;
        foreach (string id in ids)
        {
            if (ModelRegistry.SceneFor(id) != null) { exact++; continue; }

            string? matchedKey = null;
            string? matchedArchetype = null;
            foreach (var (key, archetypes) in ModelRegistry.Fallbacks)
            {
                if (!id.Contains(key, System.StringComparison.OrdinalIgnoreCase)) continue;
                matchedKey ??= key;
                foreach (string candidate in archetypes)
                    if (ModelRegistry.SceneFor(candidate) != null) { matchedArchetype = candidate; break; }
                if (matchedArchetype != null) break;
            }

            if (matchedArchetype != null) { fallback++; continue; }
            if (matchedKey != null)
            {
                _failures.Add($"{id}: fallback key '{matchedKey}' matched but no installed archetype GLB"
                    + " (assets out of sync — run `make asset-sync`)");
                continue;
            }
            proxy++;
        }

        GD.Print($"MODEL_COVERAGE: {ids.Count} unit ids — {exact} exact, {fallback} fallback, {proxy} proxy (no GLB by design)");
        if (_failures.Count == 0)
        {
            GD.Print("MODEL_COVERAGE PASS");
            GetTree().Quit(0);
        }
        else
        {
            foreach (string f in _failures) GD.PrintErr($"MODEL_COVERAGE FAIL: {f}");
            GetTree().Quit(1);
        }
    }
}
