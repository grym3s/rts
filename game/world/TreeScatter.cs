using System;
using System.Collections.Generic;
using Godot;
using Rts.Sim.World;

namespace Rts.Game.World;

/// <summary>Decorative tree clumps: one MultiMesh of low-poly canopies (a single draw call),
/// scattered with a fixed seed on dry land away from shores, cliffs, roads, veins and base /
/// expansion / harbour sites. Purely cosmetic: trees never block anything in the sim. A tree
/// under a building footprint is hidden (zero scale) when footprints change.</summary>
public partial class TreeScatter : MultiMeshInstance3D
{
    private const int Seed = 0x7A11;
    private Vector3[] _positions = Array.Empty<Vector3>();
    private Transform3D[] _transforms = Array.Empty<Transform3D>();
    private bool[] _hidden = Array.Empty<bool>();

    /// <summary>Exclusion radius (cells) around authored features, so build space stays open.</summary>
    private static float Clearance(string type) => type switch
    {
        "main" => 17f,
        "natural" => 9f,
        "harbour" => 7f,
        "seam" or "radar" or "rig" => 6f,
        _ => 0f,
    };

    public void Build(GameMap map, float[] shore, byte[] data, List<Vector4> roads,
        IReadOnlyList<ScenarioLoader.MapFeature> features, Material material)
    {
        var rng = new RandomNumberGenerator { Seed = Seed };
        var forest = new FastNoiseLite { Seed = Seed, Frequency = 0.045f, NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex };
        var positions = new List<Vector3>();
        var scales = new List<float>();
        var colours = new List<Color>();

        bool Allowed(float x, float z)
        {
            var cx = (int)Mathf.Floor(x);
            var cy = (int)Mathf.Floor(z);
            if (!map.InBounds(cx, cy) || map.TerrainAt(cx, cy) != Terrain.Land) return false;
            var i = cy * map.Width + cx;
            if (shore[i] < 1.1f) return false;               // keep beaches clear
            if (data[i * 4 + 2] > 40) return false;          // near a cliff
            if (map.IsResource(cx, cy)) return false;        // veins / causeway no-build cells
            foreach (var f in features)
            {
                var r = Clearance(f.Type);
                if (r > 0 && f.At is { } at && (at - new Vector2(x, z)).LengthSquared() < r * r) return false;
            }
            foreach (var s in roads)
            {
                var a = new Vector2(s.X, s.Y);
                var b = new Vector2(s.Z, s.W);
                var p = new Vector2(x, z);
                var ab = b - a;
                var t = Mathf.Clamp((p - a).Dot(ab) / Mathf.Max(ab.LengthSquared(), 1e-4f), 0f, 1f);
                if ((p - (a + ab * t)).LengthSquared() < 2.1f * 2.1f) return false;
            }
            return true;
        }

        for (var y = 0; y < map.Height; y += 2)
            for (var x = 0; x < map.Width; x += 2)
            {
                var density = forest.GetNoise2D(x, y) * 0.5f + 0.5f;     // 0..1 forest patches
                var chance = density < 0.4f ? 0.04f : 0.12f + (density - 0.4f) * 0.9f;
                if (rng.Randf() > chance) continue;
                var cxF = x + rng.Randf() * 2f;
                var czF = y + rng.Randf() * 2f;
                if (!Allowed(cxF, czF)) continue;
                var count = rng.RandiRange(5, 16);
                var spread = 0.9f + count * 0.12f;
                for (var k = 0; k < count; k++)
                {
                    var tx = cxF + rng.Randfn(0f, spread * 0.55f);
                    var tz = czF + rng.Randfn(0f, spread * 0.55f);
                    if (!Allowed(tx, tz)) continue;
                    var r = rng.RandfRange(0.36f, 0.62f);
                    positions.Add(new Vector3(tx, r * 0.55f, tz));
                    scales.Add(r);
                    var g = rng.RandfRange(0f, 1f);
                    colours.Add(new Color(0.09f + 0.06f * g, 0.20f + 0.10f * g, 0.08f + 0.04f * g));
                }
            }

        var mesh = new SphereMesh { Radius = 1f, Height = 1.7f, RadialSegments = 9, Rings = 5 };
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = mesh,
            InstanceCount = positions.Count,
        };
        _positions = positions.ToArray();
        _transforms = new Transform3D[positions.Count];
        _hidden = new bool[positions.Count];
        for (var i = 0; i < positions.Count; i++)
        {
            var s = scales[i];
            var basis = Basis.Identity.Scaled(new Vector3(s, s, s)).Rotated(Vector3.Up, rng.Randf() * Mathf.Tau);
            _transforms[i] = new Transform3D(basis, positions[i]);
            mm.SetInstanceTransform(i, _transforms[i]);
            mm.SetInstanceColor(i, colours[i]);
        }
        Multimesh = mm;
        MaterialOverride = material;
        CastShadow = ShadowCastingSetting.On;
        GD.Print($"trees: {positions.Count} instances");
        HideUnderStructures(map);
    }

    /// <summary>Hide trees standing on a building footprint; show them again when it clears.</summary>
    public void HideUnderStructures(GameMap map)
    {
        var mm = Multimesh;
        if (mm == null) return;
        var zero = new Transform3D(new Basis(Vector3.Zero, Vector3.Zero, Vector3.Zero), Vector3.Zero);
        for (var i = 0; i < _positions.Length; i++)
        {
            var p = _positions[i];
            var covered = map.StructureAt((int)Mathf.Floor(p.X), (int)Mathf.Floor(p.Z)) >= 0;
            if (covered == _hidden[i]) continue;
            _hidden[i] = covered;
            mm.SetInstanceTransform(i, covered ? zero : _transforms[i]);
        }
    }
}
