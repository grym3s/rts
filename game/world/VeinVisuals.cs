using System;
using System.Collections.Generic;
using Godot;
using Rts.Sim.Economy;

namespace Rts.Game.World;

/// <summary>Gold crystal blocks per resource vein. Each block scales with the fraction of its
/// pool remaining (fraction of the largest pool seen for that vein) and vanishes when dry.
/// Reads EconomyStore only; no rules.</summary>
public partial class VeinVisuals : Node3D
{
    private readonly Dictionary<int, int> _maxPool = new();
    private readonly Dictionary<int, int> _lastPool = new();
    private readonly Dictionary<int, MeshInstance3D> _crystals = new();
    private readonly HashSet<int> _live = new();
    private readonly List<int> _stale = new();
    private BoxMesh? _sharedMesh;
    private StandardMaterial3D? _sharedMaterial;

    public override void _Ready()
    {
        _sharedMesh = new BoxMesh { Size = new Vector3(0.7f, 0.7f, 0.7f) };
        _sharedMaterial = MakeMaterial();
    }

    /// <summary>Update the crystal blocks from the live vein list. Call after sim ticks.</summary>
    public void Update(IReadOnlyList<EconomyStore.Vein> veins)
    {
        _sharedMesh ??= new BoxMesh { Size = new Vector3(0.7f, 0.7f, 0.7f) };
        _sharedMaterial ??= MakeMaterial();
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
                    MaterialOverride = _sharedMaterial,
                };
                AddChild(crystal);
                _crystals[v.Id] = crystal;
            }
            crystal!.Position = new Vector3(pos.X, 0.35f * fraction + 0.05f, pos.Z);
            crystal.Scale = new Vector3(0.6f + 0.4f * fraction, Mathf.Max(0.05f, fraction), 0.6f + 0.4f * fraction);
            crystal.Visible = fraction > 0.001f;
        }
        // remove crystals whose vein is gone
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

    private static StandardMaterial3D MakeMaterial() => new()
    {
        AlbedoColor = new Color(0.95f, 0.78f, 0.22f),
        Metallic = 0.6f,
        Roughness = 0.35f,
    };
}
