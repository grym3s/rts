using System.Text.Json;
using Rts.Sim.Combat;
using Rts.Sim.Core;

namespace Rts.Sim.Units;

/// <summary>Loads content/buildings/*.json (schema v1) into placement parameters.
/// Building ids are faction-namespaced (`coalition-barracks`) — content/CONTEXT.md.
/// Category is the raw canon string; ProductionRules interprets what it can produce.</summary>
public sealed class BuildingCatalog
{
    public record PlacementParams(string Id, int Faction, string Category, int Cost, int BuildTicks, Fix64 Hp, string? Prereq, int Power,
        int FootprintW = 1, int FootprintH = 1, string Name = "", bool RequiresShore = false,
        Fix64 MarkRadius = default, bool ConscriptionHall = false, int OilIncome = 0, bool Restorable = false,
        string Description = "", Weapon? Gun = null, Rts.Sim.World.Abilities? Ability = null, Fix64? OwnSight = null)
    {
        /// <summary>A defense sees as far as it shoots unless `stats.sight` says otherwise (coastal guns see less);
        /// unarmed buildings still provide baseline line of sight around their footprint.</summary>
        public Fix64 Sight => OwnSight ?? Gun?.Range ?? DefaultSight(Category);
        /// <summary>T25: naval and offshore buildings stand on water (shipyards, sea platforms).</summary>
        public bool OnWater => Category is "naval" or "offshore";
    }

    /// <summary>Baseline fog-of-war sight radius (cells) for buildings that declare neither `stats.sight`
    /// nor a weapon range.</summary>
    public static Fix64 DefaultSight(string category) => Fix64.FromInt(category switch
    {
        "construction-yard" => 12,
        "tech" => 11,
        "production" or "air" or "naval" or "superweapon" => 10,
        "economy" or "offshore" => 9,
        _ => 8,
    });

    /// <summary>A defense's gun (content `weapon`, same shape as a unit's). Buildings without
    /// one never fire.</summary>
    public sealed record Weapon(Fix64 Damage, Fix64 Range, int CooldownTicks, DamageType DamageType,
        Rts.Sim.World.TargetMask Targets, bool MarksOnHit);

    /// <summary>T31 footprint in cells when a file has no `footprint: [w, h]`. Tuning, not canon
    /// (canon gives no sizes): big production/economy 3x3, support 2x2, defences 1x1.</summary>
    public static (int W, int H) DefaultFootprint(string category) => category switch
    {
        "construction-yard" or "production" or "economy" or "naval" or "air" or "superweapon" => (5, 5),
        "power" or "tech" or "logistics" or "offshore" => (3, 3),
        _ => (2, 2), // defense and anything new
    };

    /// <summary>Bottom-left cell of a w x h footprint placed at `at`: the footprint is centred
    /// on at's cell (odd sizes) or on its lower-left corner point (even sizes).</summary>
    public static (int X, int Y) FootprintOrigin(int atCellX, int atCellY, int w, int h) => (atCellX - w / 2, atCellY - h / 2);

    private readonly Dictionary<string, PlacementParams> _byId = new();

    public static BuildingCatalog LoadFromDirectory(string path)
    {
        var cat = new BuildingCatalog();
        foreach (var file in Directory.GetFiles(path, "*.json").OrderBy(f => f, StringComparer.Ordinal))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var root = doc.RootElement;
            var factionStr = root.GetProperty("faction").GetString();
            // same mapping as UnitCatalog: coalition 0, hegemony 1, ascendant 2 (not playable yet, but it
            // must never count as coalition: that put Ascendant buildings in the Coalition build menu)
            var faction = UnitCatalog.FactionIndex(factionStr);
            var category = root.GetProperty("category").GetString()!;
            var (fpW, fpH) = root.TryGetProperty("footprint", out var fpEl)
                ? (fpEl[0].GetInt32(), fpEl[1].GetInt32())
                : DefaultFootprint(category);
            cat._byId[root.GetProperty("id").GetString()!] = new(
                root.GetProperty("id").GetString()!,
                faction,
                root.GetProperty("category").GetString()!,
                root.GetProperty("cost").GetInt32(),
                root.GetProperty("buildTimeSeconds").GetInt32() * SimWorld.TicksPerSecond,
                // T29: Phase Turret's tax on declared HP (same canon as the Phase units)
                Fix64.FromDouble(root.GetProperty("stats").GetProperty("hp").GetDouble() *
                    (100 - UnitCatalog.TaxPct(root, "phaseHpTax")) / 100),
                root.GetProperty("prereq").ValueKind == JsonValueKind.Null ? null : root.GetProperty("prereq").GetString(),
                root.TryGetProperty("power", out var powerEl) ? powerEl.GetInt32() : 0,
                fpW, fpH,
                root.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? "" : "",
                root.TryGetProperty("requiresShore", out var shoreEl) && shoreEl.GetBoolean(),
                // T29: Sensor Command's mark aura (and network gate); a hall's full-refund zone
                root.TryGetProperty("verbs", out var vb) && vb.TryGetProperty("markRadius", out var mr) ? Fix64.FromDouble(mr.GetDouble()) : Fix64.Zero,
                UnitCatalog.Verb(root, "conscriptionHall"),
                // T28: an owned oil derrick drips this many credits per second to its owner
                root.TryGetProperty("verbs", out var vb3) && vb3.TryGetProperty("oilIncome", out var oi) ? oi.GetInt32() : 0,
                UnitCatalog.Verb(root, "restoredByEngineer"), // T28: destroyed = a wreck an engineer restores
                UnitCatalog.Text(root, "description"),
                root.TryGetProperty("weapon", out var wp)
                    ? new Weapon(Fix64.FromDouble(wp.GetProperty("damage").GetDouble()), Fix64.FromDouble(wp.GetProperty("range").GetDouble()),
                        wp.GetProperty("cooldownTicks").GetInt32(), DamageMatrix.ParseDamageType(wp.GetProperty("damageType").GetString()!),
                        wp.TryGetProperty("targets", out var tg) ? Rts.Sim.World.Domains.ParseTargets(tg) : Rts.Sim.World.TargetMask.Ground,
                        UnitCatalog.Verb(root, "marksOnHit"))
                    : null,
                UnitCatalog.ParseAbilities(root),
                root.GetProperty("stats").TryGetProperty("sight", out var st) ? Fix64.FromDouble(st.GetDouble()) : null);
        }
        return cat;
    }

    public IEnumerable<PlacementParams> All => _byId.Values;

    public PlacementParams Get(string id) =>
        _byId.TryGetValue(id, out var p) ? p : throw new KeyNotFoundException($"building '{id}' not in catalog");
}
