using System;
using System.Collections.Generic;
using Godot;
using Rts.Sim.Core;
using Rts.Sim.World;

namespace Rts.Game;

/// <summary>Draws every model at the game's scale (1 world unit = 1 cell). Models exported at
/// real scale are left alone. Models exported normalised (longest side about 1 unit, any pivot)
/// are scaled, centred and stood on the ground: infantry by height, buildings to their
/// footprint, everything else to a length from the table below or from its armour class.
/// Stand-ins for buildings and aircraft are always fitted to what they stand for.
/// Presentation only: nothing here changes what the sim hits or blocks.</summary>
internal static class ModelSizing
{
    /// <summary>A model whose longest side is at most this was exported normalised.</summary>
    private const float NormalisedMax = 1.2f;
    /// <summary>The detailed soldiers are bulkier than the slim low-poly ones (1.95 tall), so they
    /// stand a little shorter for their bodies to look the same size.</summary>
    private const float InfantryHeight = 1.8f;
    /// <summary>Buildings are drawn larger than the cells they block, or a refinery is no bigger than
    /// a tank. Drawing only: placement, pathing and hits still use the footprint.</summary>
    public const float BuildingOverhang = 1.7f;
    /// <summary>Towers stand on one cell and need more, or they are no taller than a soldier.</summary>
    public const float DefenceOverhang = 2.4f;

    /// <summary>Soldier models used by units that are not infantry, or whose pose needs its own height.</summary>
    private static readonly Dictionary<string, float> Heights = new()
    {
        ["lance-platform"] = 1.72f, // a light vehicle in the rules, a soldier in the model
        ["disruptor"] = 1.72f,
    };

    /// <summary>Length in cells (longest ground side) by unit id, whatever model stands for it. The
    /// ladder: buildings, then superheavies at building size (the biggest units on land), command
    /// vehicles, tanks, light vehicles, soldiers. Ships are longer than any vehicle but slim. A
    /// unit not listed keeps its export when that is real-scale.</summary>
    private static readonly Dictionary<string, float> Lengths = new()
    {
        // superheavies
        ["colossus"] = 6f,
        ["monolith"] = 6f,
        // command vehicles and the big wheeled and tracked ones
        ["foundry-crawler"] = 4.8f,
        ["seed-core"] = 4.4f,
        ["miner"] = 4.4f,
        ["precision-battery"] = 4.4f,
        ["rift-lance"] = 4.4f,
        ["glaive"] = 3.5f,
        ["anchor"] = 3.4f,
        ["scout-halftrack"] = 3.2f,
        // aircraft
        ["singularity"] = 5.5f,
        ["vulture"] = 5.5f,
        ["heavy-bomber"] = 5.5f,
        ["bastion-gunship"] = 4.8f,
        ["wraith"] = 4.4f,
        ["hawk"] = 4.2f,
        ["eye"] = 2.4f,
        ["spotter-drone"] = 2f,
        ["nest-drone"] = 2f,
        // carriers
        ["vanguard"] = 15f,
        ["bastion-carrier"] = 15f,
        ["nest"] = 14.5f,
        // big ships
        ["longbow"] = 11f,
        ["siege-barge"] = 11f,
        ["rift-hull"] = 11f,
        ["landing-ship"] = 10f,
        ["heavy-lander"] = 10f,
        ["aegis"] = 9.5f,
        ["flak-barge"] = 9.5f,
        ["warden"] = 9.5f,
        ["bastion"] = 9f,
        ["sentinel"] = 9f,
        // small ships and submarines
        ["sever"] = 8.5f,
        ["gunboat"] = 8f,
        ["cutter"] = 8f,
        ["silent"] = 8f,
        ["pike"] = 8f,
        ["ripple"] = 7.5f,
    };

    /// <summary>Turn (degrees about up) for models not authored facing -Z.</summary>
    private static readonly Dictionary<string, float> Turns = new()
    {
        // face +Z
        ["disruptor"] = 180,
        ["mindbender"] = 180,
        ["oracle"] = 180,
        ["seer"] = 180,
        ["skyward"] = 180,
        ["weaver"] = 180,
        ["lance-platform"] = 180,
        ["glaive"] = 180,
        ["eye"] = 180,
        ["singularity"] = 180,
        ["wraith"] = 180,
        ["nest"] = 180,
        ["rift-hull"] = 180,
        // face +X
        ["ripple"] = 90,
        ["sever"] = 90,
        ["warden"] = 90,
        // face -X (the anchor's front is a guess from its lights)
        ["rift-lance"] = -90,
        ["anchor"] = -90,
    };

    private static readonly Dictionary<PackedScene, Aabb> Bounds = new();

    /// <summary>Parent <paramref name="model"/> under a node that carries its size and centring, so
    /// callers can still animate (bob, construction rise) the returned node freely.</summary>
    public static Node3D Fit(Node3D model, PackedScene scene, Unit unit, Vector2I footprint)
    {
        var holder = new Node3D { Name = "Model" };
        var sized = new Node3D { Name = "Sized" };
        holder.AddChild(sized);
        sized.AddChild(model);
        if (!Bounds.TryGetValue(scene, out var box))
            Bounds[scene] = box = Measure(model);
        var longest = Mathf.Max(box.Size.X, Mathf.Max(box.Size.Y, box.Size.Z));
        if (longest <= 0.0001f) return holder;

        var id = scene.ResourcePath.GetFile().GetBaseName();
        var normalised = longest <= NormalisedMax;
        // a real-scale model under one of these names is an older one that already faces -Z
        if (normalised && Turns.TryGetValue(id, out var turn)) sized.RotationDegrees = new Vector3(0, turn, 0);
        // a stand-in takes the size of what it stands for: a building's footprint, a small aircraft
        var standIn = unit.Building is { } b ? b.Id != id : unit.Domain == MoveDomain.Air && unit.TypeId != id;
        var listed = unit.Building == null && unit.TypeId is { } type && Lengths.ContainsKey(type);
        if (!normalised && !standIn && !listed)
        {
            if (unit.Building != null) sized.Scale = Vector3.One * BuildingOverhang;
            return holder;
        }

        var scale = ScaleFor(unit, id, box.Size, footprint);
        sized.Scale = Vector3.One * scale;
        // a real-scale export already stands on its origin (a ship's is its waterline)
        if (!normalised && !standIn) return holder;
        var centre = box.GetCenter();
        model.Position += new Vector3(-centre.X, -box.Position.Y, -centre.Z);
        return holder;
    }

    /// <summary>How much larger than its cells a building of this footprint is drawn.</summary>
    public static float OverhangFor(Vector2I footprint) => footprint is { X: 1, Y: 1 } ? DefenceOverhang : BuildingOverhang;

    /// <summary>How high above the ground a unit's health bar floats, clear of its drawn model.</summary>
    public static float BarHeight(Unit unit) => Mathf.Max(1.95f,
        unit.Building != null ? (float)unit.Radius.ToDouble() * 2f * 0.95f * BuildingOverhang
        : unit.Domain != MoveDomain.Air && unit.TypeId is { } type && Lengths.TryGetValue(type, out var length) ? length * 0.5f : 0f);

    private static float ScaleFor(Unit unit, string id, Vector3 size, Vector2I footprint)
    {
        if (unit.Building != null)
        {
            var fit = Mathf.Min(footprint.X / size.X, footprint.Y / size.Z);
            return fit * OverhangFor(footprint);
        }
        if (Heights.TryGetValue(id, out var height)) return height / size.Y;
        if (unit.Armor == ArmorClass.Infantry) return InfantryHeight / size.Y;
        if (unit.TypeId is not { } type || !Lengths.TryGetValue(type, out var length))
            length = unit.Domain == MoveDomain.Air ? 4f : unit.Armor switch
            {
                ArmorClass.Heavy => 4f,
                ArmorClass.LightNaval => 8f,
                ArmorClass.HeavyNaval => 10f,
                ArmorClass.Submerged => 8f,
                _ => 3f,
            };
        return length / Mathf.Max(size.X, size.Z);
    }

    private static Transform3D Bound(Skin skin, Skeleton3D bones)
    {
        var bone = skin.GetBindBone(0);
        if (bone < 0) bone = bones.FindBone(skin.GetBindName(0));
        return bone < 0 ? Transform3D.Identity : bones.GetBoneGlobalRest(bone) * skin.GetBindPose(0);
    }

    /// <summary>Bounds of every mesh below the node, in the node's parent frame.</summary>
    internal static Aabb Measure(Node3D root)
    {
        Aabb? total = null;
        Walk(root, root.Transform);
        return total ?? default;

        void Walk(Node node, Transform3D at)
        {
            if (node is MeshInstance3D { Mesh: not null } mesh)
            {
                // a skinned mesh is drawn where its bones put it, not where its node is
                var place = mesh.Skin is { } skin && mesh.GetNodeOrNull(mesh.Skeleton) is Skeleton3D bones && skin.GetBindCount() > 0
                    ? at * mesh.Transform.AffineInverse() * Bound(skin, bones)
                    : at;
                var box = place * mesh.Mesh.GetAabb();
                total = total is { } t ? t.Merge(box) : box;
            }
            foreach (var child in node.GetChildren())
                Walk(child, child is Node3D n ? at * n.Transform : at);
        }
    }
}
