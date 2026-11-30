using System;
using System.Collections.Generic;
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
    private readonly Dictionary<int, List<MeshInstance3D>> _hutMarkers = new();

    /// <summary>Update bridge HP bars and hut markers from the live bridge list. Call every frame.</summary>
    public void Update(BridgeStore? bridges, GameMap map)
    {
        if (bridges == null) return;
        var live = new HashSet<int>();
        foreach (var b in bridges.Bridges)
        {
            live.Add(b.Id);
            // HP bar: a thin box spanning the bridge's bounding box, scaled by HP fraction.
            if (!_bars.TryGetValue(b.Id, out var bar))
            {
                bar = new MeshInstance3D
                {
                    Name = $"BridgeBar{b.Id}",
                    Mesh = new BoxMesh { Size = new Vector3(1f, 0.08f, 1f) },
                };
                AddChild(bar);
                _bars[b.Id] = bar;
            }
            var minX = int.MaxValue; var maxX = int.MinValue;
            var minY = int.MaxValue; var maxY = int.MinValue;
            foreach (var c in b.Cells)
            {
                minX = Math.Min(minX, c.X); maxX = Math.Max(maxX, c.X);
                minY = Math.Min(minY, c.Y); maxY = Math.Max(maxY, c.Y);
            }
            var width = maxX - minX + 1;
            var height = maxY - minY + 1;
            var cx = (minX + maxX + 1) * 0.5f;
            var cz = (minY + maxY + 1) * 0.5f;
            var hpFraction = b.MaxHp.Raw <= 0 ? 1.0f : Mathf.Clamp((float)(b.Hp.ToDouble() / b.MaxHp.ToDouble()), 0.0f, 1.0f);
            bar.Position = new Vector3(cx, 0.34f, cz);
            bar.Scale = new Vector3(width * 0.9f, 1f, height * 0.9f);
            bar.Visible = !b.Broken && hpFraction < 0.999f;
            bar.MaterialOverride = MakeBarMaterial(hpFraction);

            // Hut markers at each landing cell.
            var landings = b.Landings(map);
            if (!_hutMarkers.TryGetValue(b.Id, out var markers) || markers.Count != landings.Count)
            {
                if (markers != null)
                    foreach (var m in markers) m.QueueFree();
                markers = new List<MeshInstance3D>();
                foreach (var (lx, ly) in landings)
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
        }
        // remove stale bars and hut markers
        foreach (var id in new List<int>(_bars.Keys))
        {
            if (live.Contains(id)) continue;
            _bars[id].QueueFree();
            _bars.Remove(id);
        }
        foreach (var id in new List<int>(_hutMarkers.Keys))
        {
            if (live.Contains(id)) continue;
            foreach (var m in _hutMarkers[id]) m.QueueFree();
            _hutMarkers.Remove(id);
        }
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
