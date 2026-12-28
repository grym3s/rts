using System;
using System.Collections.Generic;
using Godot;
using Rts.Sim.Economy;

namespace Rts.Game.World;

/// <summary>Faceted glowing amber-gold crystal clusters per resource vein, anchored in a dark
/// mineral rock mound. Each cluster scales smoothly with the fraction of its pool remaining and
/// vanishes when dry. Reads EconomyStore only; no rules.</summary>
public partial class VeinVisuals : Node3D
{
    private readonly Dictionary<int, int> _maxPool = new();
    private readonly Dictionary<int, int> _lastPool = new();
    private readonly Dictionary<int, MeshInstance3D> _crystals = new();
    private readonly HashSet<int> _live = new();
    private readonly List<int> _stale = new();
    private ArrayMesh? _sharedMesh;

    public override void _Ready()
    {
        _sharedMesh = BuildCrystalClusterMesh();
    }

    /// <summary>Update the crystal clusters from the live vein list. Call after sim ticks.</summary>
    public void Update(IReadOnlyList<EconomyStore.Vein> veins)
    {
        _sharedMesh ??= BuildCrystalClusterMesh();
        _live.Clear();
        for (var i = 0; i < veins.Count; i++)
        {
            var v = veins[i];
            _live.Add(v.Id);
            if (!_maxPool.TryGetValue(v.Id, out var max) || v.Pool > max) _maxPool[v.Id] = Math.Max(v.Pool, 1);
            var created = !_crystals.TryGetValue(v.Id, out var crystal);
            if (!created && _lastPool.TryGetValue(v.Id, out var prevPool) && prevPool == v.Pool)
                continue;
            _lastPool[v.Id] = v.Pool;

            var maxSeen = _maxPool[v.Id];
            var fraction = maxSeen <= 0 ? 0.0f : Mathf.Clamp((float)v.Pool / maxSeen, 0.0f, 1.0f);
            var pos = new Vector3((float)v.Position.X.ToDouble(), 0, (float)v.Position.Y.ToDouble());
            if (created)
            {
                crystal = new MeshInstance3D
                {
                    Name = $"Vein{v.Id}",
                    Mesh = _sharedMesh,
                    Rotation = new Vector3(0f, (v.Id * 2.39996f) % Mathf.Tau, 0f),
                };
                AddChild(crystal);
                _crystals[v.Id] = crystal;
            }
            var xzScale = 0.65f + 0.45f * fraction;
            var yScale = 0.25f + 0.85f * fraction;
            crystal!.Position = new Vector3(pos.X, 0.0f, pos.Z);
            crystal.Scale = new Vector3(xzScale, yScale, xzScale);
            crystal.Visible = fraction > 0.001f;
        }

        // Remove clusters whose vein is gone.
        _stale.Clear();
        foreach (var id in _crystals.Keys)
            if (!_live.Contains(id)) _stale.Add(id);
        for (var i = 0; i < _stale.Count; i++)
        {
            var id = _stale[i];
            _crystals[id].QueueFree();
            _crystals.Remove(id);
            _maxPool.Remove(id);
            _lastPool.Remove(id);
        }
    }

    private static ArrayMesh BuildCrystalClusterMesh()
    {
        var rockMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.15f, 0.14f, 0.13f),
            Roughness = 0.92f,
            Metallic = 0.05f,
        };
        var crystalMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.96f, 0.72f, 0.16f),
            Metallic = 0.48f,
            Roughness = 0.22f,
            EmissionEnabled = true,
            Emission = new Color(0.85f, 0.52f, 0.08f),
            EmissionEnergyMultiplier = 0.55f,
        };

        var rock = new SurfaceTool();
        rock.Begin(Mesh.PrimitiveType.Triangles);
        AddRockMound(rock, radius: 0.48f, height: 0.16f, sides: 7);
        rock.GenerateNormals();
        rock.SetMaterial(rockMat);

        var shards = new SurfaceTool();
        shards.Begin(Mesh.PrimitiveType.Triangles);
        // Central tall spire + 5 angled companion crystal shards.
        AddCrystalSpire(shards, new Vector3(0.00f, 0.04f, 0.00f), new Vector3(0.06f, 0.95f, -0.04f), 0.16f, 0.88f, 6);
        AddCrystalSpire(shards, new Vector3(0.18f, 0.02f, 0.11f), new Vector3(0.42f, 0.86f, 0.28f), 0.13f, 0.68f, 5);
        AddCrystalSpire(shards, new Vector3(-0.19f, 0.02f, 0.08f), new Vector3(-0.46f, 0.85f, 0.24f), 0.12f, 0.64f, 5);
        AddCrystalSpire(shards, new Vector3(0.04f, 0.02f, -0.20f), new Vector3(0.15f, 0.84f, -0.52f), 0.13f, 0.72f, 6);
        AddCrystalSpire(shards, new Vector3(-0.14f, 0.01f, -0.15f), new Vector3(-0.36f, 0.82f, -0.44f), 0.10f, 0.52f, 5);
        AddCrystalSpire(shards, new Vector3(0.22f, 0.01f, -0.10f), new Vector3(0.55f, 0.78f, -0.28f), 0.09f, 0.46f, 5);
        shards.GenerateNormals();
        shards.SetMaterial(crystalMat);

        var mesh = new ArrayMesh();
        rock.Commit(mesh);
        shards.Commit(mesh);
        return mesh;
    }

    private static void AddRockMound(SurfaceTool st, float radius, float height, int sides)
    {
        var topCenter = new Vector3(0f, height, 0f);
        for (var i = 0; i < sides; i++)
        {
            var a0 = i * Mathf.Tau / sides;
            var a1 = (i + 1) * Mathf.Tau / sides;
            var r0 = radius * (0.85f + 0.25f * ((i * 37 % 10) / 10f));
            var r1 = radius * (0.85f + 0.25f * (((i + 1) * 37 % 10) / 10f));
            var b0 = new Vector3(Mathf.Cos(a0) * r0, -0.02f, Mathf.Sin(a0) * r0);
            var b1 = new Vector3(Mathf.Cos(a1) * r1, -0.02f, Mathf.Sin(a1) * r1);
            var m0 = new Vector3(Mathf.Cos(a0) * r0 * 0.58f, height * 0.75f, Mathf.Sin(a0) * r0 * 0.58f);
            var m1 = new Vector3(Mathf.Cos(a1) * r1 * 0.58f, height * 0.75f, Mathf.Sin(a1) * r1 * 0.58f);
            // Outer slope face (CW from outside for Godot front-face culling)
            Tri(st, b1, m1, m0);
            Tri(st, b1, m0, b0);
            // Top cap face (CW from +Y)
            Tri(st, topCenter, m0, m1);
        }
    }

    private static void AddCrystalSpire(SurfaceTool st, Vector3 origin, Vector3 axisDir, float baseRadius, float length, int sides)
    {
        var up = axisDir.Normalized();
        var refVec = Mathf.Abs(up.Y) < 0.9f ? Vector3.Up : Vector3.Right;
        var right = up.Cross(refVec).Normalized();
        var fwd = right.Cross(up).Normalized();

        var shoulderH = length * 0.72f;
        var shoulderRadius = baseRadius * 0.76f;
        var tip = origin + up * length;

        for (var i = 0; i < sides; i++)
        {
            var a0 = i * Mathf.Tau / sides;
            var a1 = (i + 1) * Mathf.Tau / sides;
            var d0 = right * Mathf.Cos(a0) + fwd * Mathf.Sin(a0);
            var d1 = right * Mathf.Cos(a1) + fwd * Mathf.Sin(a1);
            var b0 = origin + d0 * baseRadius;
            var b1 = origin + d1 * baseRadius;
            var s0 = origin + up * shoulderH + d0 * shoulderRadius;
            var s1 = origin + up * shoulderH + d1 * shoulderRadius;
            // Shaft side facet (CW from outside)
            Tri(st, b1, s1, s0);
            Tri(st, b1, s0, b0);
            // Pyramid tip facet (CW from outside)
            Tri(st, s1, tip, s0);
        }
    }

    private static void Tri(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c)
    {
        st.AddVertex(a);
        st.AddVertex(b);
        st.AddVertex(c);
    }
}
