using System;
using System.Collections.Generic;
using Godot;

namespace Rts.Game;

/// <summary>Data-driven model resolution: unit TypeId / building Id -> res://assets/&lt;id&gt;/&lt;id&gt;.glb,
/// cached (missing ids are negative-cached so a frame never re-stats the filesystem). Unknown ids
/// fall back to a role archetype (infantry -> rifleman, tanks -> lancer-mbt/bulwark, and so on);
/// a GLB dropped into game/assets/ with a catalog id therefore renders with zero code edits, and
/// an id with no GLB at all resolves to null so the renderer keeps its batched proxy mesh.
/// Also owns faction tinting of neutral assets: materials named team_accent or
/// coalition_plate / coalition_armor / coalition_fabric get a per-instance albedo override; a
/// model with no tint slots falls back to tinting every surface (legacy rifleman proxy).
/// Part detection (Turret / Barrel / Rotor nodes) lives here so the renderer stays motion-only.</summary>
internal static class ModelRegistry
{
    private const string Root = "res://assets/";

    /// <summary>Material-slot names authored neutral; runtime faction colour lands on these.</summary>
    private static readonly string[] TintSlots = { "team_accent", "coalition_plate", "coalition_armor", "coalition_fabric" };

    /// <summary>Ordered archetype fallbacks: keyword in the id -> candidate asset ids, first hit wins.
    /// Only consulted when the exact id has no GLB installed. Ordered longest key first so a short
    /// key can never shadow a longer one that contains it ("ship" matched before "gunship",
    /// GRY-931); the bare "air" key was dropped because it matched "field-repair".</summary>
    internal static readonly (string Key, string[] Archetypes)[] Fallbacks =
    {
        ("mobile-command", new[] { "mobile-command", "foundry-crawler", "seed-core" }),
        ("construction", new[] { "coalition-construction-yard" }),
        ("cultivator", new[] { "collector" }),
        ("harvester", new[] { "collector" }),
        ("collector", new[] { "collector" }),
        ("seed-core", new[] { "seed-core", "mobile-command", "foundry-crawler" }),
        ("rifleman", new[] { "rifleman" }),
        ("infantry", new[] { "rifleman" }),
        ("engineer", new[] { "rifleman" }),
        ("barracks", new[] { "coalition-construction-yard" }),
        ("refinery", new[] { "coalition-refinery", "refinery" }),
        ("bulwark", new[] { "bulwark" }),
        ("foundry", new[] { "foundry-crawler", "mobile-command", "seed-core" }),
        ("gunboat", new[] { "gunboat" }),
        ("gunship", new[] { "bastion-gunship" }),
        ("fighter", new[] { "bastion-gunship" }),
        ("derrick", new[] { "coalition-refinery", "refinery" }),
        ("lancer", new[] { "lancer-mbt" }),
        ("bomber", new[] { "bastion-gunship" }),
        ("turret", new[] { "coalition-guard-turret" }),
        ("miner", new[] { "collector" }),
        ("naval", new[] { "gunboat" }),
        ("siege", new[] { "lancer-mbt", "bulwark" }),
        ("plane", new[] { "bastion-gunship" }),
        ("tank", new[] { "lancer-mbt", "bulwark" }),
        ("ship", new[] { "gunboat" }),
        ("boat", new[] { "gunboat" }),
        ("heli", new[] { "bastion-gunship" }),
        ("yard", new[] { "coalition-construction-yard" }),
        ("mbt", new[] { "lancer-mbt", "bulwark" }),
        ("mcv", new[] { "mobile-command", "foundry-crawler", "seed-core" }),
        ("oil", new[] { "coalition-refinery", "refinery" }),
    };

    private static readonly Dictionary<string, PackedScene?> Cache = new();

    /// <summary>Exact-id load with positive and negative caching.</summary>
    public static PackedScene? SceneFor(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        if (!Cache.TryGetValue(id, out var scene))
        {
            var path = $"{Root}{id}/{id}.glb";
            scene = ResourceLoader.Exists(path) ? ResourceLoader.Load<PackedScene>(path) : null;
            Cache[id] = scene;
        }
        return scene;
    }

    /// <summary>Resolve a catalog id to a scene: exact id first, then archetype fallbacks.
    /// Null means "no GLB exists" — caller draws the batched proxy.</summary>
    public static PackedScene? Resolve(string? id)
    {
        var exact = SceneFor(id);
        if (exact != null || string.IsNullOrEmpty(id)) return exact;
        foreach (var (key, archetypes) in Fallbacks)
        {
            if (!id!.Contains(key, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var candidate in archetypes)
                if (SceneFor(candidate) is { } scene) return scene;
        }
        return null;
    }

    /// <summary>Clear the cache (tests / hot asset reload).</summary>
    public static void Reset() => Cache.Clear();

    /// <summary>First node whose name contains the fragment (depth-first). Used for Turret /
    /// Barrel / Rotor parts; assets without them simply return null and the motion is skipped.</summary>
    public static Node3D? FindPart(Node parent, string nameFragment)
    {
        foreach (var child in parent.GetChildren())
        {
            if (child is Node3D node3 && child.Name.ToString().Contains(nameFragment, StringComparison.OrdinalIgnoreCase))
                return node3;
            if (FindPart(child, nameFragment) is { } found) return found;
        }
        return null;
    }

    /// <summary>Faction colour on an instantiated model. Tints only the neutral-authored slots
    /// (team_accent / coalition_*); if the model has none of those slots, every surface is tinted
    /// so primitive proxies still show team colour. Returns true when named slots were tinted.</summary>
    public static bool ApplyFactionTint(Node model, Color tint)
    {
        if (TintNamedSlots(model, tint)) return true;
        TintAll(model, tint);
        return false;
    }

    private static bool TintNamedSlots(Node node, Color tint)
    {
        var found = false;
        foreach (var child in node.GetChildren())
        {
            if (child is MeshInstance3D mesh && mesh.Mesh != null)
                for (var i = 0; i < mesh.Mesh.GetSurfaceCount(); i++)
                {
                    var material = mesh.GetActiveMaterial(i);
                    if (material == null || !IsTintSlot(material)) continue;
                    var overrideMaterial = material is StandardMaterial3D standard
                        ? (StandardMaterial3D)standard.Duplicate()
                        : new StandardMaterial3D();
                    overrideMaterial.AlbedoColor = tint;
                    mesh.SetSurfaceOverrideMaterial(i, overrideMaterial);
                    found = true;
                }
            if (TintNamedSlots(child, tint)) found = true;
        }
        return found;
    }

    private static bool IsTintSlot(Material material)
    {
        var name = material.ResourceName.ToString();
        if (name.Length == 0) name = material.ResourcePath;
        foreach (var slot in TintSlots)
            if (name.Contains(slot, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Per-instance override on every mesh: tinting one faction never touches another's
    /// shared import material.</summary>
    private static void TintAll(Node node, Color tint)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is MeshInstance3D mesh)
                mesh.MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = tint,
                    Metallic = 0.1f,
                    Roughness = 0.75f,
                };
            TintAll(child, tint);
        }
    }
}
