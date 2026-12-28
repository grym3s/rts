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
    private readonly byte[] _levels;

    public int Width { get; }
    public int Height { get; }
    public int LocalFaction { get; set; }

    /// <summary>Packed R8 fog levels (0 unseen, 128 seen, 255 visible) ready for bulk GPU upload.</summary>
    public byte[] LevelsBuffer => _levels;

    /// <summary>Monotonically increments whenever at least one cell's visibility/seen byte changes.</summary>
    public int Version { get; private set; } = 1;

    public RenderVisibility(int width, int height)
    {
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        var count = Width * Height;
        _seen = new bool[count];
        _visible = new bool[count];
        _levels = new byte[count];
    }

    public bool CellSeen(int x, int y) =>
        x >= 0 && y >= 0 && x < Width && y < Height && _seen[y * Width + x];

    public bool CellVisible(int x, int y) =>
        x >= 0 && y >= 0 && x < Width && y < Height && _visible[y * Width + x];

    /// <summary>Recompute the visible ring from friendly sight and Seam Radar; merge it into seen
    /// and update the packed R8 buffer. Bumps <see cref="Version"/> only when any cell changes.</summary>
    public void Rebuild(UnitStore units)
    {
        Array.Clear(_visible, 0, _visible.Length);
        var list = units.Units;
        for (var i = 0; i < list.Count; i++)
        {
            var u = list[i];
            if (u.Faction != LocalFaction || u.Inside != EntityId.None || u.Hp.Raw <= 0) continue;
            Stamp(u.Position, u.Sight);
            Stamp(u.Position, u.Ability.RadarRadius);
        }

        var changed = false;
        for (var i = 0; i < _levels.Length; i++)
        {
            byte level;
            if (_visible[i])
            {
                _seen[i] = true;
                level = 255;
            }
            else
            {
                level = _seen[i] ? (byte)128 : (byte)0;
            }
            if (_levels[i] != level)
            {
                _levels[i] = level;
                changed = true;
            }
        }
        if (changed) Version++;
    }

    /// <summary>Can the local faction see this unit right now? Own units always; enemies need
    /// marking, detection, a recent shot through their cloak, or plain vision of their cell.</summary>
    public bool IsUnitVisible(Unit u, int tick)
    {
        if (u.Inside != EntityId.None) return false;
        if (u.Faction == LocalFaction) return true;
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
        var y0 = Math.Max(0, (int)Math.Floor(cy - r));
        var y1 = Math.Min(Height - 1, (int)Math.Ceiling(cy + r));
        var r2 = (double)r * r;
        for (var y = y0; y <= y1; y++)
        {
            var dy = y + 0.5 - cy;
            var rem = r2 - dy * dy;
            if (rem < 0.0) continue;
            var half = Math.Sqrt(rem);
            var x0 = Math.Max(0, (int)Math.Ceiling(cx - 0.5 - half));
            var x1 = Math.Min(Width - 1, (int)Math.Floor(cx - 0.5 + half));
            if (x0 <= x1)
                Array.Fill(_visible, true, y * Width + x0, x1 - x0 + 1);
        }
    }
}
