using System;
using Rts.Sim.Core;
using Rts.Sim.World;

namespace Rts.Game;

/// <summary>Read-only view model of what the local faction can see: per-unit visibility and the
/// unseen / seen / visible cell grid the fog overlay draws. Friendly sight rings and Seam Radar
/// radii make cells visible; seen is sticky. Cloaked enemies need a detector or a recent shot;
/// marked enemies are always shown; passengers ride hidden inside their holder.</summary>
public sealed class RenderVisibility
{
    private readonly bool[] _seen;
    private readonly bool[] _visible;

    public int Width { get; }
    public int Height { get; }
    public int LocalFaction { get; set; }

    public RenderVisibility(int width, int height)
    {
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        _seen = new bool[Width * Height];
        _visible = new bool[Width * Height];
    }

    public bool CellSeen(int x, int y) =>
        x >= 0 && y >= 0 && x < Width && y < Height && _seen[y * Width + x];

    public bool CellVisible(int x, int y) =>
        x >= 0 && y >= 0 && x < Width && y < Height && _visible[y * Width + x];

    /// <summary>Recompute the visible ring from friendly sight and Seam Radar; merge it into seen.</summary>
    public void Rebuild(UnitStore units)
    {
        Array.Clear(_visible, 0, _visible.Length);
        foreach (var u in units.Units)
        {
            if (u.Faction != LocalFaction || u.Inside != EntityId.None) continue;
            Stamp(u.Position, u.Sight);
            Stamp(u.Position, u.Ability.RadarRadius);
        }
        for (var i = 0; i < _seen.Length; i++)
            if (_visible[i]) _seen[i] = true;
    }

    /// <summary>Can the local faction see this unit right now? Own units always; enemies need
    /// marking, detection, a recent shot through their cloak, or plain vision of their cell.</summary>
    public bool IsUnitVisible(Unit u, int tick)
    {
        if (u.Faction == LocalFaction) return true;
        if (u.Inside != EntityId.None) return false;
        if (u.IsMarked(tick) && u.MarkedBy == LocalFaction) return true;
        uint detectorBit = 1u << Math.Clamp(LocalFaction, 0, 31);
        if ((u.DetectedMask & detectorBit) != 0) return true;
        if (u.Cloaked && tick >= u.RevealedUntilTick) return false;
        return CellVisible(CellOf(u.Position.X), CellOf(u.Position.Y));
    }

    private static int CellOf(Fix64 v) => (int)Math.Floor(v.ToDouble());

    private void Stamp(FixVec2 center, Fix64 radius)
    {
        var r = (int)Math.Ceiling(radius.ToDouble());
        if (r <= 0) return;
        var cx = center.X.ToDouble();
        var cy = center.Y.ToDouble();
        var x0 = Math.Max(0, (int)Math.Floor(cx - r));
        var x1 = Math.Min(Width - 1, (int)Math.Ceiling(cx + r));
        var y0 = Math.Max(0, (int)Math.Floor(cy - r));
        var y1 = Math.Min(Height - 1, (int)Math.Ceiling(cy + r));
        var r2 = (double)r * r;
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                var dx = x + 0.5 - cx;
                var dy = y + 0.5 - cy;
                if (dx * dx + dy * dy <= r2) _visible[y * Width + x] = true;
            }
    }
}
