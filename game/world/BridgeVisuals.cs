using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Rts.Sim.World;

namespace Rts.Game.World;

/// <summary>Bridge HP / collapsed visual state and detailed industrial bridge control kiosks at
/// each bridge landing (where the sim spawns neutral-bridge-hut units). Reads BridgeStore only;
/// no rules.</summary>
public partial class BridgeVisuals : Node3D
{
    private readonly Dictionary<int, MeshInstance3D> _bars = new();
    private readonly Dictionary<int, StandardMaterial3D> _barMats = new();
    private readonly Dictionary<int, List<Node3D>> _hutMarkers = new();
    private readonly Dictionary<int, List<(int X, int Y)>> _landings = new();
    private readonly Dictionary<int, bool> _brokenSeen = new();
    private int _structureEpoch = -1;
    private readonly HashSet<int> _live = new();
    private readonly List<int> _stale = new();

    private static StandardMaterial3D? _plinthMat;
    private static StandardMaterial3D? _cabinMat;
    private static StandardMaterial3D? _roofMat;
    private static StandardMaterial3D? _visorMat;
    private static StandardMaterial3D? _beaconMat;

    /// <summary>Update bridge HP bars and bridge control kiosks from the live bridge list.</summary>
    public void Update(BridgeStore? bridges, GameMap map)
    {
        if (bridges == null) return;
        EnsureMaterials();

        var epochChanged = map.StructureEpoch != _structureEpoch;
        _structureEpoch = map.StructureEpoch;
        _live.Clear();
        foreach (var b in bridges.Bridges)
        {
            _live.Add(b.Id);
            if (!_bars.TryGetValue(b.Id, out var bar))
            {
                bar = new MeshInstance3D
                {
                    Name = $"BridgeBar{b.Id}",
                    Mesh = new BoxMesh { Size = new Vector3(1f, 0.08f, 1f) },
                    MaterialOverride = MakeBarMaterial(1f),
                };
                var bounds = Bounds(b);
                bar.Position = new Vector3((bounds.MinX + bounds.MaxX + 1) * 0.5f, 0.34f,
                    (bounds.MinY + bounds.MaxY + 1) * 0.5f);
                bar.Scale = new Vector3((bounds.MaxX - bounds.MinX + 1) * 0.9f, 1f,
                    (bounds.MaxY - bounds.MinY + 1) * 0.9f);
                AddChild(bar);
                _bars[b.Id] = bar;
                _barMats[b.Id] = (StandardMaterial3D)bar.MaterialOverride;
            }
            var hpFraction = b.MaxHp.Raw <= 0 ? 1.0f : Mathf.Clamp((float)(b.Hp.ToDouble() / b.MaxHp.ToDouble()), 0.0f, 1.0f);
            bar.Visible = !b.Broken && hpFraction < 0.999f;
            _barMats[b.Id].AlbedoColor = new Color(0.95f, 0.55f * Math.Max(hpFraction, 0.2f), 0.12f);

            var cached = _landings.TryGetValue(b.Id, out var old) ? old : null;
            var stale = cached == null || epochChanged
                || !_brokenSeen.TryGetValue(b.Id, out var wasBroken) || wasBroken != b.Broken;
            _brokenSeen[b.Id] = b.Broken;
            if (stale)
            {
                var fresh = b.Landings(map);
                if (cached == null || !SameLanding(cached, fresh))
                {
                    if (cached != null && _hutMarkers.TryGetValue(b.Id, out var doomed))
                        foreach (var m in doomed) m.QueueFree();
                    var markers = new List<Node3D>();
                    foreach (var (lx, ly) in fresh)
                    {
                        var booth = CreateControlBooth($"HutMarker{b.Id}_{lx}_{ly}", new Vector3(lx + 0.5f, 0f, ly + 0.5f));
                        AddChild(booth);
                        markers.Add(booth);
                    }
                    _hutMarkers[b.Id] = markers;
                }
                _landings[b.Id] = fresh;
            }
        }

        _stale.Clear();
        foreach (var id in _bars.Keys)
            if (!_live.Contains(id)) _stale.Add(id);
        foreach (var id in _stale)
        {
            _bars[id].QueueFree();
            _bars.Remove(id);
            _barMats.Remove(id);
            _landings.Remove(id);
            _brokenSeen.Remove(id);
        }
        _stale.Clear();
        foreach (var id in _hutMarkers.Keys)
            if (!_live.Contains(id)) _stale.Add(id);
        foreach (var id in _stale)
        {
            foreach (var m in _hutMarkers[id]) m.QueueFree();
            _hutMarkers.Remove(id);
        }
    }

    private static Node3D CreateControlBooth(string name, Vector3 pos)
    {
        // Compact armored military bridge-control booth matching the Oil Rig & bridge aesthetic.
        var root = new Node3D { Name = name, Position = pos };
        AddPart(root, new Vector3(0f, 0.11f, 0f), new Vector3(0.68f, 0.22f, 0.68f), _plinthMat!);
        AddPart(root, new Vector3(0f, 0.48f, 0f), new Vector3(0.56f, 0.54f, 0.56f), _cabinMat!);
        AddPart(root, new Vector3(0f, 0.58f, 0f), new Vector3(0.59f, 0.16f, 0.59f), _visorMat!);
        AddPart(root, new Vector3(0f, 0.80f, 0f), new Vector3(0.66f, 0.10f, 0.66f), _roofMat!);
        AddPart(root, new Vector3(0.18f, 0.92f, -0.18f), new Vector3(0.10f, 0.14f, 0.10f), _beaconMat!, castShadow: false);
        return root;
    }

    private static void AddPart(Node3D parent, Vector3 pos, Vector3 size, Material mat, bool castShadow = true)
    {
        parent.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = size },
            MaterialOverride = mat,
            Position = pos,
            CastShadow = castShadow
                ? GeometryInstance3D.ShadowCastingSetting.On
                : GeometryInstance3D.ShadowCastingSetting.Off,
        });
    }

    private static void EnsureMaterials()
    {
        if (_plinthMat != null) return;
        _plinthMat = new StandardMaterial3D { AlbedoColor = new Color(0.32f, 0.33f, 0.32f), Roughness = 0.86f, Metallic = 0.12f };
        _cabinMat = new StandardMaterial3D { AlbedoColor = new Color(0.42f, 0.44f, 0.39f), Roughness = 0.68f, Metallic = 0.34f };
        _roofMat = new StandardMaterial3D { AlbedoColor = new Color(0.24f, 0.26f, 0.27f), Roughness = 0.60f, Metallic = 0.48f };
        _visorMat = new StandardMaterial3D { AlbedoColor = new Color(0.14f, 0.22f, 0.28f), Roughness = 0.20f, Metallic = 0.50f };
        _beaconMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.95f, 0.72f, 0.22f),
            EmissionEnabled = true,
            Emission = new Color(0.95f, 0.66f, 0.16f),
            EmissionEnergyMultiplier = 2.0f,
            Roughness = 0.25f,
        };
    }

    private static bool SameLanding(List<(int X, int Y)> a, List<(int X, int Y)> b)
        => a.Count == b.Count && a.SequenceEqual(b);

    private static (int MinX, int MaxX, int MinY, int MaxY) Bounds(Bridge b)
    {
        var minX = int.MaxValue; var maxX = int.MinValue;
        var minY = int.MaxValue; var maxY = int.MinValue;
        foreach (var c in b.Cells)
        {
            minX = Math.Min(minX, c.X); maxX = Math.Max(maxX, c.X);
            minY = Math.Min(minY, c.Y); maxY = Math.Max(maxY, c.Y);
        }
        return (minX, maxX, minY, maxY);
    }

    private static StandardMaterial3D MakeBarMaterial(float fraction) => new()
    {
        AlbedoColor = new Color(0.95f, 0.55f * Math.Max(fraction, 0.2f), 0.12f),
        Roughness = 0.8f,
    };
}
