using System;
using System.Collections.Generic;
using Godot;

namespace Rts.Game;

/// <summary>Shared presentation palette. Team hues stay reserved for team identity (readability
/// contract); weapon FX and state indicators use distinct hues and shapes.</summary>
internal static class RenderPalette
{
    public static Color Faction(int faction) => faction switch
    {
        0 => new Color(0.20f, 0.52f, 0.78f),
        1 => new Color(0.72f, 0.25f, 0.20f),
        2 => new Color(0.55f, 0.35f, 0.75f),
        _ => new Color(0.55f, 0.55f, 0.55f),
    };

    public static Color Selection(int faction) => faction switch
    {
        0 => new Color(0.18f, 0.78f, 1.00f),
        1 => new Color(1.00f, 0.28f, 0.20f),
        2 => new Color(0.78f, 0.55f, 1.00f),
        _ => new Color(0.85f, 0.85f, 0.85f),
    };

    /// <summary>Health bar green → yellow → red by fraction.</summary>
    public static Color Health(float fraction) =>
        fraction > 0.5f
            ? new Color(1.0f - (fraction - 0.5f) * 1.6f, 0.9f, 0.2f).Lerp(new Color(0.2f, 0.9f, 0.28f), (fraction - 0.5f) * 2f)
            : new Color(0.9f, 0.2f, 0.16f).Lerp(new Color(1.0f, 0.85f, 0.2f), fraction * 2f);

    /// <summary>readability.md §5: weapon FX colour is faction identity — Coalition blue,
    /// Hegemony red/amber, Ascendant violet/teal, Neutral grey. Distinct from the reserved
    /// team-hull hues so a tracer reads as "who is shooting" at a glance.</summary>
    public static Color TracerFor(int faction) => faction switch
    {
        0 => new Color(0.45f, 0.80f, 1.00f),
        1 => new Color(1.00f, 0.45f, 0.15f),
        2 => new Color(0.75f, 0.45f, 1.00f),
        _ => new Color(0.80f, 0.80f, 0.80f),
    };

    public static readonly Color Cargo = new(0.85f, 0.65f, 0.20f);
    public static readonly Color MarkPip = new(0.95f, 0.95f, 0.95f);
    public static readonly Color PhaseRing = new(0.30f, 0.90f, 0.90f, 0.55f);
    public static readonly Color CloakRing = new(0.80f, 0.85f, 0.90f, 0.22f);
    public static readonly Color Tracer = new(1.0f, 0.88f, 0.55f);
    public static readonly Color Muzzle = new(1.0f, 0.95f, 0.75f);
    public static readonly Color Spark = new(1.0f, 0.62f, 0.25f);
    public static readonly Color TargetLine = new(1.0f, 0.18f, 0.12f, 0.72f);
    public static readonly Color ChannelBeam = new(0.55f, 0.85f, 1.0f, 0.8f);
}

/// <summary>One MultiMesh batch: Begin/Add/End per frame. Instances carry per-unit color, so a
/// batch is one draw call regardless of unit count. Grows its buffer when a frame overflows.</summary>
internal sealed class Batch
{
    private readonly MultiMeshInstance3D _node;
    private readonly Mesh _mesh;
    private readonly Material _material;
    private readonly List<Transform3D> _frameXforms = new();
    private int _capacity;
    private int _count;

    public int Capacity => _capacity;
    public int DrawnCount => _count;
    public MultiMesh Resource => _node.Multimesh;
    public Transform3D FrameTransformAt(int i) => _frameXforms[i];

    public Batch(Node3D parent, Mesh mesh, Material material, int capacity, bool shadows = true, string name = "Batch")
    {
        _mesh = mesh;
        _material = material;
        _node = new MultiMeshInstance3D
        {
            Name = name,
            MaterialOverride = material,
            CastShadow = shadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
        };
        parent.AddChild(_node);
        Alloc(capacity);
    }

    private void Alloc(int capacity)
    {
        var previous = _node.Multimesh;
        _capacity = Mathf.Max(1, capacity);
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            InstanceCount = _capacity,
            Mesh = _mesh,
        };
        if (previous != null)
            for (var i = 0; i < Math.Min(_count, previous.InstanceCount); i++)
            {
                mm.SetInstanceTransform(i, previous.GetInstanceTransform(i));
                mm.SetInstanceColor(i, previous.GetInstanceColor(i));
            }
        _node.Multimesh = mm;
    }

    // End() limits drawing with VisibleInstanceCount instead of shrinking InstanceCount, which
    // would reallocate the server buffer and erase transforms/colors (erasure is invisible in
    // headless: the dummy RenderingServer does not store instance data, so getters read zeros).
    public void Begin() { _count = 0; _frameXforms.Clear(); }

    public void Add(Transform3D xform, Color color)
    {
        if (_count == _capacity) Alloc(_capacity * 2);
        _node.Multimesh.SetInstanceTransform(_count, xform);
        _node.Multimesh.SetInstanceColor(_count, color);
        _frameXforms.Add(xform);
        _count++;
    }

    public void End()
    {
        // VisibleInstanceCount 0 means "show all", so hide the node when a frame draws nothing.
        _node.Visible = _count > 0;
        _node.Multimesh.VisibleInstanceCount = _count;
    }
}

/// <summary>Unshaded, vertex-color-as-albedo material so MultiMesh instance colors tint every copy.</summary>
internal static class RenderMaterials
{
    public static StandardMaterial3D Tinted(bool alpha) => new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        VertexColorUseAsAlbedo = true,
        Transparency = alpha ? BaseMaterial3D.TransparencyEnum.Alpha : BaseMaterial3D.TransparencyEnum.Disabled,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };

    public static StandardMaterial3D Lit() => new() { VertexColorUseAsAlbedo = true };
}

/// <summary>Line segments rebuilt each frame (target lines, channel beams, tracers) as one
/// ImmediateMesh; each segment carries its own vertex color so one material serves all hues.</summary>
internal sealed class LineBatch
{
    private readonly ImmediateMesh _mesh = new();
    private int _pairs;

    public LineBatch(Node3D parent, Material material)
    {
        parent.AddChild(new MeshInstance3D { Mesh = _mesh, MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
    }

    public void Begin() { _mesh.ClearSurfaces(); _pairs = 0; }

    public void Add(Vector3 a, Vector3 b, Color color)
    {
        if (_pairs == 0) _mesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        _mesh.SurfaceSetColor(color); _mesh.SurfaceAddVertex(a);
        _mesh.SurfaceSetColor(color); _mesh.SurfaceAddVertex(b);
        _pairs++;
    }

    public void End() { if (_pairs > 0) _mesh.SurfaceEnd(); }
}
