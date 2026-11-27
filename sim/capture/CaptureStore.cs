using Rts.Sim.Core;

namespace Rts.Sim.Capture;

/// <summary>What a capture point is. Radar: Seam radar, engineer-touch capture only.
/// Rig: central oil rig, engineer touch or sustained weighted hold.</summary>
public enum CaptureKind { Radar, Rig }

/// <summary>Control state of a capture point, derived every capture step (never stored
/// independently of its inputs). See CONTEXT.md for the rule reading.</summary>
public enum CaptureState { Neutral, Occupied, Contested, Held, Fortified }

/// <summary>One capturable map feature. Owner is a faction index, or -1 while neutral.
/// HoldFaction/HoldTicks track rig hold-capture progress between ticks.</summary>
public sealed class CapturePoint
{
    public int Id { get; internal set; }
    public CaptureKind Kind { get; }
    public FixVec2 Position { get; }
    public int Owner { get; internal set; } = -1;
    public CaptureState State { get; internal set; } = CaptureState.Neutral;
    internal int HoldFaction = -1;
    internal int HoldTicks;

    public CapturePoint(CaptureKind kind, FixVec2 position)
    {
        Kind = kind;
        Position = position;
    }
}

/// <summary>State of all capture points on the map. Loaded from scenario `captures`
/// (mapgen writes it from the map's radar/rig features). Determinism: list order.</summary>
public sealed class CaptureStore
{
    public List<CapturePoint> Points { get; } = new();

    public CapturePoint Add(CaptureKind kind, FixVec2 at)
    {
        var p = new CapturePoint(kind, at) { Id = Points.Count };
        Points.Add(p);
        return p;
    }

    /// <summary>Mix into SimWorld.StateHash. An empty store (no capture points in the
    /// scenario) mixes nothing, so pre-capture golden hashes stay byte-identical —
    /// same pattern as EconomyStore.Hash.</summary>
    public ulong Hash(ulong h)
    {
        if (Points.Count == 0) return h;
        h = (h ^ (uint)Points.Count) * 1099511628211UL;
        foreach (var p in Points)
        {
            h = (h ^ (ulong)(uint)p.Id) * 1099511628211UL;
            h = (h ^ (ulong)(uint)p.Owner) * 1099511628211UL;
            h = (h ^ (ulong)(uint)p.HoldFaction) * 1099511628211UL;
            h = (h ^ (ulong)(uint)p.HoldTicks) * 1099511628211UL;
            h = (h ^ (ulong)(uint)p.State) * 1099511628211UL;
        }
        return h;
    }
}
