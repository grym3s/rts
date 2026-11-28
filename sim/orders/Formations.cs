using Rts.Sim.Core;
using Rts.Sim.World;

namespace Rts.Sim.Orders;

/// <summary>T40: slots for a group move. The group faces from its centroid toward the target; the
/// front rank sits nearest the target and the whole layout is centred on it. Units are dealt to
/// ranks by how far forward they already are and to files by how far left, so paths rarely cross.
/// Pure and deterministic (fixed point, ties broken by id).</summary>
public static class Formations
{
    /// <summary>Gap between neighbours on top of the widest unit's diameter, in cells.</summary>
    public static readonly Fix64 TightGap = Fix64.Ratio(1, 4);
    public static readonly Fix64 LooseGap = Fix64.Ratio(5, 4);
    /// <summary>A line wider than this many units wraps into a second rank.</summary>
    public const int MaxLineWidth = 10;

    /// <summary>Unit id → its slot, or null when the formation is inactive or the group has
    /// fewer than two units (a lone unit just walks to the target). `map` clamps slots into bounds.</summary>
    public static Dictionary<EntityId, FixVec2>? Slots(Formation? f, IReadOnlyList<Unit> group, FixVec2 target, GameMap? map = null)
    {
        if (f is not { Active: true } || group.Count < 2) return null;
        var centroid = FixVec2.Zero;
        var widest = Fix64.Zero;
        foreach (var u in group)
        {
            centroid += u.Position;
            widest = Fix64.Max(widest, u.Radius);
        }
        centroid = new FixVec2(centroid.X / group.Count, centroid.Y / group.Count);
        var fwd = (target - centroid).Normalized();
        if (fwd == FixVec2.Zero) fwd = new FixVec2(Fix64.Zero, Fix64.One);
        var right = new FixVec2(fwd.Y, -fwd.X);
        var spacing = widest * 2 + (f.Loose ? LooseGap : TightGap);
        var shape = f.Shape == FormationShape.None ? FormationShape.Box : f.Shape;

        // ranks by kind: the leading kind fills the front ranks, the other starts a fresh rank behind
        var groups = new List<List<Unit>>();
        if (f.Order == FormationOrder.None) groups.Add(group.ToList());
        else
        {
            var infantryFirst = f.Order == FormationOrder.InfantryFront;
            var lead = group.Where(u => (u.Armor == ArmorClass.Infantry) == infantryFirst).ToList();
            var rest = group.Where(u => (u.Armor == ArmorClass.Infantry) != infantryFirst).ToList();
            if (lead.Count > 0) groups.Add(lead);
            if (rest.Count > 0) groups.Add(rest);
        }

        var placed = new List<(Unit U, Fix64 Lat, int Rank)>();
        var rankBase = 0;
        foreach (var g in groups)
        {
            var ranks = Ranks(g.Count, shape);
            // front-most units take the front ranks; within a rank, left to right
            var byForward = g.OrderByDescending(u => u.Position.Dot(fwd).Raw).ThenBy(u => u.Id.Value).ToList();
            var next = 0;
            for (var r = 0; r < ranks.Count; r++)
            {
                var inRank = byForward.Skip(next).Take(ranks[r]).OrderBy(u => u.Position.Dot(right).Raw).ThenBy(u => u.Id.Value).ToList();
                next += ranks[r];
                for (var i = 0; i < inRank.Count; i++)
                {
                    // centred file offset: i - (n-1)/2 ; a wedge staggers nothing else (rank r is 2r+1 wide)
                    var lat = Fix64.Ratio(2 * i - (inRank.Count - 1), 2);
                    placed.Add((inRank[i], lat, rankBase + r));
                }
            }
            rankBase += ranks.Count;
        }

        var depth = Fix64.Ratio(rankBase - 1, 2); // centre the block on the target
        var slots = new Dictionary<EntityId, FixVec2>();
        foreach (var (u, lat, rank) in placed)
        {
            var back = Fix64.FromInt(rank) - depth;
            var p = target + right * (lat * spacing) - fwd * (back * spacing);
            slots[u.Id] = map == null ? p : Clamp(p, map);
        }
        return slots;
    }

    /// <summary>The group's speed: its slowest mover (speed-0 members don't count).</summary>
    public static Fix64 SlowestSpeed(IReadOnlyList<Unit> group)
    {
        var s = Fix64.Zero;
        foreach (var u in group)
            if (u.Speed.Raw > 0 && (s.Raw == 0 || u.Speed < s)) s = u.Speed;
        return s;
    }

    /// <summary>How many units stand in each rank, front first.</summary>
    public static List<int> Ranks(int n, FormationShape shape)
    {
        var ranks = new List<int>();
        if (shape == FormationShape.Wedge)
        {
            for (var w = 1; n > 0; w += 2) { ranks.Add(Math.Min(w, n)); n -= w; }
            return ranks;
        }
        var width = shape switch
        {
            FormationShape.Line => Math.Min(n, MaxLineWidth),
            FormationShape.Column => Math.Min(n, 2),
            _ => CeilSqrt(n),
        };
        for (; n > 0; n -= width) ranks.Add(Math.Min(width, n));
        return ranks;
    }

    private static int CeilSqrt(int n)
    {
        var w = 1;
        while (w * w < n) w++;
        return w;
    }

    private static FixVec2 Clamp(FixVec2 p, GameMap map)
    {
        var lo = Fix64.Half;
        var hiX = Fix64.FromInt(map.Width) - Fix64.Half;
        var hiY = Fix64.FromInt(map.Height) - Fix64.Half;
        return new FixVec2(Fix64.Min(hiX, Fix64.Max(lo, p.X)), Fix64.Min(hiY, Fix64.Max(lo, p.Y)));
    }
}
