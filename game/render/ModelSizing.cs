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
    public const float BuildingOverhang = 1.3f;
    /// <summary>Towers stand on one cell and need more, or they are no taller than a soldier.</summary>
    public const float DefenceOverhang = 2f;

    /// <summary>Soldier models used by units that are not infantry, or whose pose needs its own height.</summary>
    private static readonly Dictionary<string, float> Heights = new()
    {
        ["lance-platform"] = 1.72f, // a light vehicle in the rules, a soldier in the model
        ["disruptor"] = 1.72f,
    };

    /// <summary>Real-scale exports that are still out of scale with the rest.</summary>
    private static readonly HashSet<string> Rescaled = new() { "bastion-gunship", "seed-core" };

    /// <summary>Length in cells (longest ground side) of vehicles, aircraft and ships whose export
    /// is normalised or clearly out of scale with the rest.</summary>
    private static readonly Dictionary<string, float> Lengths = new()
    {
        ["bastion-gunship"] = 7f, // exported 17 wide: wider than a destroyer is long
        ["eye"] = 2.4f,
        ["singularity"] = 7f,
        ["seed-core"] = 4.6f, // exported 6 wide and 6 tall
        ["anchor"] = 3.4f,
        ["rift-lance"] = 5f,
        ["wraith"] = 4.6f,
        ["glaive"] = 3.5f,
        ["warden"] = 14f,
        ["sever"] = 13f,
        ["ripple"] = 11f,
        ["rift-hull"] = 17f,
        ["nest"] = 22f,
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
        if (!normalised && !standIn && !Rescaled.Contains(id))
        {
            if (unit.Building != null) sized.Scale = Vector3.One * BuildingOverhang;
            return holder;
        }

        var scale = ScaleFor(unit, id, box.Size, footprint);
        sized.Scale = Vector3.One * scale;
        var centre = box.GetCenter();
        model.Position += new Vector3(-centre.X, -box.Position.Y, -centre.Z);
        return holder;
    }

    /// <summary>How much larger than its cells a building of this footprint is drawn.</summary>
    public static float OverhangFor(Vector2I footprint) => footprint is { X: 1, Y: 1 } ? DefenceOverhang : BuildingOverhang;

    private static float ScaleFor(Unit unit, string id, Vector3 size, Vector2I footprint)
    {
        if (unit.Building != null)
        {
            var fit = Mathf.Min(footprint.X / size.X, footprint.Y / size.Z);
            return fit * OverhangFor(footprint);
        }
        if (Heights.TryGetValue(id, out var height)) return height / size.Y;
        if (unit.Armor == ArmorClass.Infantry) return InfantryHeight / size.Y;
        if (unit.TypeId != id || !Lengths.TryGetValue(id, out var length))
            length = unit.Domain == MoveDomain.Air ? 4f : unit.Armor switch
            {
                ArmorClass.Heavy => 4.5f,
                ArmorClass.LightNaval => 6f,
                ArmorClass.HeavyNaval => 12f,
                ArmorClass.Submerged => 9f,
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
