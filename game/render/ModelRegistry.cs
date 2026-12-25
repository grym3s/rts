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
/// textured model with no tint slots keeps its texture, and an untextured one is tinted all over.
/// Part detection (Turret / Barrel / Rotor nodes) lives here so the renderer stays motion-only.</summary>
internal static class ModelRegistry
{
    private const string Root = "res://assets/";

    /// <summary>Material-slot names authored neutral; runtime faction colour lands on these.</summary>
    private static readonly string[] TintSlots = { "team_accent", "coalition_plate", "coalition_armor", "coalition_fabric" };

    /// <summary>Ordered archetype fallbacks for mobile units: keyword in the id -> candidate asset
    /// ids, first hit wins. Only consulted when the exact id has no GLB installed. Ordered
    /// longest key first so a short key can never shadow a longer one that contains it ("ship"
    /// matched before "gunship", GRY-931; "lancer" matched after "lancer-mbt"); the bare "air"
    /// key was dropped because it matched "field-repair".</summary>
    internal static readonly (string Key, string[] Archetypes)[] Fallbacks =
    {
        ("bastion-gunship", new[] { "bastion-gunship" }),
        ("bastion-carrier", new[] { "gunboat" }),
        ("foundry-crawler", new[] { "foundry-crawler", "mobile-command", "seed-core" }),
        ("mobile-command", new[] { "mobile-command", "foundry-crawler", "seed-core" }),
        ("shock-trooper", new[] { "conscript", "rifleman" }),
        ("sharpshooter", new[] { "conscript", "rifleman" }),
        ("siege-barge", new[] { "gunboat" }),
        ("cultivator", new[] { "collector" }),
        ("flak-barge", new[] { "gunboat" }),
        ("flak-squad", new[] { "conscript", "rifleman" }),
        ("incendiary", new[] { "conscript", "rifleman" }),
        ("lancer-mbt", new[] { "lancer-mbt" }),
        ("mindbender", new[] { "adept", "rifleman" }),
        ("collector", new[] { "collector" }),
        ("conscript", new[] { "conscript", "rifleman" }),
        ("disruptor", new[] { "adept", "rifleman" }),
        ("grenadier", new[] { "rifleman" }),
        ("harvester", new[] { "collector" }),
        ("operative", new[] { "rifleman" }),
        ("resonator", new[] { "adept", "rifleman" }),
        ("seed-core", new[] { "seed-core", "mobile-command", "foundry-crawler" }),
        ("at-squad", new[] { "conscript", "rifleman" }),
        ("breacher", new[] { "rifleman" }),
        ("champion", new[] { "conscript", "rifleman" }),
        ("colossus", new[] { "bulwark", "lancer-mbt" }),
        ("engineer", new[] { "engineer", "rifleman" }),
        ("hijacker", new[] { "conscript", "rifleman" }),
        ("infantry", new[] { "rifleman" }),
        ("marksman", new[] { "rifleman" }),
        ("monolith", new[] { "lancer-mbt", "bulwark" }),
        ("rifleman", new[] { "rifleman" }),
        ("bastion", new[] { "gunboat" }),
        ("bulwark", new[] { "bulwark", "lancer-mbt" }),
        ("fighter", new[] { "bastion-gunship" }),
        ("foundry", new[] { "foundry-crawler", "mobile-command", "seed-core" }),
        ("gunboat", new[] { "gunboat" }),
        ("gunship", new[] { "bastion-gunship" }),
        ("skyward", new[] { "adept", "rifleman" }),
        ("bomber", new[] { "bastion-gunship" }),
        ("cutter", new[] { "gunboat" }),
        ("glaive", new[] { "lancer-mbt", "bulwark" }),
        ("lancer", new[] { "rifleman" }),
        ("oracle", new[] { "adept", "rifleman" }),
        ("sapper", new[] { "conscript", "engineer" }),
        ("weaver", new[] { "adept", "engineer" }),
        ("adept", new[] { "adept", "rifleman" }),
        ("barge", new[] { "gunboat" }),
        ("ghost", new[] { "rifleman" }),
        ("miner", new[] { "collector" }),
        ("naval", new[] { "gunboat" }),
        ("plane", new[] { "bastion-gunship" }),
        ("siege", new[] { "lancer-mbt", "bulwark" }),
        ("boat", new[] { "gunboat" }),
        ("heli", new[] { "bastion-gunship" }),
        ("seer", new[] { "adept", "rifleman" }),
        ("ship", new[] { "gunboat" }),
        ("tank", new[] { "lancer-mbt", "bulwark" }),
        ("mbt", new[] { "lancer-mbt", "bulwark" }),
        ("mcv", new[] { "mobile-command", "foundry-crawler", "seed-core" }),
    };

    /// <summary>Ordered archetype fallbacks for buildings ONLY: never resolves to mobile unit
    /// GLBs (gunboat, bastion-gunship, lancer-mbt). Unmatched buildings (shipyard, helipad,
    /// siege-cannon, etc.) return null so the renderer draws the footprint-sized box proxy.</summary>
    internal static readonly (string Key, string[] Archetypes)[] BuildingFallbacks =
    {
        ("construction-yard", new[] { "coalition-construction-yard" }),
        ("construction", new[] { "coalition-construction-yard" }),
        ("wellspring", new[] { "coalition-refinery", "refinery" }),
        ("barracks", new[] { "coalition-construction-yard" }),
        ("refinery", new[] { "coalition-refinery", "refinery" }),
        ("derrick", new[] { "coalition-refinery", "refinery" }),
        ("turret", new[] { "coalition-guard-turret" }),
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

    /// <summary>Resolve a mobile unit catalog id to a scene: exact id first, then unit
    /// archetype fallbacks. Null means "no GLB exists" — caller draws the batched proxy.</summary>
    public static PackedScene? Resolve(string? id) => ResolveFrom(id, Fallbacks);

    /// <summary>Resolve a building catalog id to a scene: exact id first, then building-only
    /// archetype fallbacks so buildings never resolve to ships/aircraft/vehicles.</summary>
    public static PackedScene? ResolveBuilding(string? id) => ResolveFrom(id, BuildingFallbacks);

    private static PackedScene? ResolveFrom(string? id, (string Key, string[] Archetypes)[] fallbacks)
    {
        var exact = SceneFor(id);
        if (exact != null || string.IsNullOrEmpty(id)) return exact;
        foreach (var (key, archetypes) in fallbacks)
        {
            if (!id!.Contains(key, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var candidate in archetypes)
                if (SceneFor(candidate) is { } scene) return scene;
        }
        return null;
    }

    /// <summary>Clear the cache (tests / hot asset reload).</summary>
    public static void Reset() => Cache.Clear();

    /// <summary>First unskinned Node3D whose name contains the fragment (depth-first). Skinned
    /// meshes (e.g. CoalitionGuardTurret) are skipped so Skeleton3D bones drive those parts.</summary>
    public static Node3D? FindPart(Node parent, string nameFragment)
    {
        foreach (var child in parent.GetChildren())
        {
            if (child is Node3D node3 &&
                child.Name.ToString().Contains(nameFragment, StringComparison.OrdinalIgnoreCase) &&
                !(child is MeshInstance3D mesh && (mesh.Skin != null || mesh.GetParent() is Skeleton3D)))
                return node3;
            if (FindPart(child, nameFragment) is { } found) return found;
        }
        return null;
    }

    /// <summary>All Skeleton3D bones whose name contains the fragment (e.g. "turret", "barrel",
    /// "rotor" matching rotor_l / rotor_r / main_rotor).</summary>
    public static List<(Skeleton3D Skeleton, int BoneIndex)> FindSkeletonBones(Node parent, string nameFragment)
    {
        var results = new List<(Skeleton3D, int)>();
        CollectSkeletonBones(parent, nameFragment, results);
        return results;
    }

    /// <summary>First Skeleton3D bone whose name contains the fragment, or null.</summary>
    public static (Skeleton3D Skeleton, int BoneIndex)? FindSkeletonAndBone(Node parent, string nameFragment)
    {
        var all = FindSkeletonBones(parent, nameFragment);
        return all.Count > 0 ? all[0] : null;
    }

    private static void CollectSkeletonBones(Node node, string nameFragment, List<(Skeleton3D, int)> results)
    {
        if (node is Skeleton3D skel)
        {
            for (var i = 0; i < skel.GetBoneCount(); i++)
                if (skel.GetBoneName(i).Contains(nameFragment, StringComparison.OrdinalIgnoreCase))
                    results.Add((skel, i));
        }
        foreach (var child in node.GetChildren())
            CollectSkeletonBones(child, nameFragment, results);
    }

    /// <summary>Faction colour on an instantiated model. Tints only the neutral-authored slots
    /// (team_accent / coalition_*); a textured model without slots keeps its own paint; any other
    /// model has every surface tinted so primitive proxies still show team colour. Returns true when named slots were tinted.</summary>
    public static bool ApplyFactionTint(Node model, Color tint)
    {
        if (TintNamedSlots(model, tint)) return true;
        if (HasTexture(model)) return false; // painted model: a flat colour would hide its texture
        TintAll(model, tint);
        return false;
    }

    private static bool HasTexture(Node node)
    {
        if (node is MeshInstance3D { Mesh: not null } mesh)
            for (var i = 0; i < mesh.Mesh.GetSurfaceCount(); i++)
                if (mesh.GetActiveMaterial(i) is BaseMaterial3D { AlbedoTexture: not null }) return true;
        foreach (var child in node.GetChildren())
            if (HasTexture(child)) return true;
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
