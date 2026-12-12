using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Rts.Sim.World;

namespace Rts.Game.World;

/// <summary>Bridge HP / collapsed visual state and bridge hut markers. Reads BridgeStore only;
/// no rules. The bridge mesh itself is drawn by TerrainBuilder; this node adds a thin HP bar
/// over each standing bridge and small markers at each bridge landing (where the sim spawns
/// neutral-bridge-hut units).</summary>
public partial class BridgeVisuals : Node3D
{
    private readonly Dictionary<int, MeshInstance3D> _bars = new();
    private readonly Dictionary<int, StandardMaterial3D> _barMats = new();
    private readonly Dictionary<int, List<MeshInstance3D>> _hutMarkers = new();
    // Landings() reads live terrain and walkability, so the cache is keyed on the map's
    // StructureEpoch and each bridge's Broken state, not just the bridge id.
    // (ponytail: per-frame Landings() was ~6.8 ms/frame at 10 bridges.)
    private readonly Dictionary<int, List<(int X, int Y)>> _landings = new();
    private readonly Dictionary<int, bool> _brokenSeen = new();
    private int _structureEpoch = -1;
    private readonly HashSet<int> _live = new();
    private readonly List<int> _stale = new();

    /// <summary>Update bridge HP bars and hut markers from the live bridge list. Call every frame.</summary>
    public void Update(BridgeStore? bridges, GameMap map)
    {
        if (bridges == null) return;
        var epochChanged = map.StructureEpoch != _structureEpoch;
        _structureEpoch = map.StructureEpoch;
        _live.Clear();
        foreach (var b in bridges.Bridges)
        {
            _live.Add(b.Id);
            // HP bar: a thin box spanning the bridge's bounding box, scaled by HP fraction.
            // Geometry is static; only visibility and the health colour change per frame.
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
            _barMats[b.Id].AlbedoColor = new Color(0.95f, 0.55f * Mathf.Max(hpFraction, 0.2f), 0.12f);

            // Hut markers at each landing cell. Landings() reads live terrain and walkability,
            // so the cache goes stale when buildings are placed or removed or an adjacent
            // causeway falls or repairs: recompute when StructureEpoch moves or this bridge's
            // Broken state flips, and rebuild markers only when the landing cells actually differ.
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
                    var markers = new List<MeshInstance3D>();
                    foreach (var (lx, ly) in fresh)
                    {
                        var marker = new MeshInstance3D
                        {
                            Name = $"HutMarker{b.Id}_{lx}_{ly}",
                            Mesh = new BoxMesh { Size = new Vector3(0.5f, 0.9f, 0.5f) },
                            MaterialOverride = MakeHutMaterial(),
                            Position = new Vector3(lx + 0.5f, 0.45f, ly + 0.5f),
                        };
                        AddChild(marker);
                        markers.Add(marker);
                    }
                    _hutMarkers[b.Id] = markers;
                }
                _landings[b.Id] = fresh;
            }
        }
        // remove stale bars and hut markers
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
        AlbedoColor = new Color(0.95f, 0.55f * Mathf.Max(fraction, 0.2f), 0.12f),
        Roughness = 0.8f,
    };

    private static StandardMaterial3D MakeHutMaterial() => new()
    {
        AlbedoColor = new Color(0.62f, 0.50f, 0.30f),
        Roughness = 0.9f,
    };
}
