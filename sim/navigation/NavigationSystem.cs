using Rts.Sim.Core;
using Rts.Sim.Orders;
using Rts.Sim.World;

namespace Rts.Sim.Navigation;

/// <summary>Grid A* (8-dir, integer octile heuristic). Deterministic: fixed neighbour order, no floats.</summary>
public static class Pathfinding
{
    private static readonly int[] Dx = { 1, 1, 0, -1, -1, -1, 0, 1 };
    private static readonly int[] Dy = { 0, 1, 1, 1, 0, -1, -1, -1 };

    /// <summary>Cell centres from start (exclusive) to goal (inclusive); null when unreachable.
    /// The start cell is treated as walkable even if blocked (unit standing on a blocked cell must still move out).
    /// T25: walkability is the unit's domain's (land on land/bridges, naval on water/under bridges,
    /// hover on both, air anywhere).</summary>
    public static List<FixVec2>? FindPath(GameMap map, (int x, int y) start, (int x, int y) goal, MoveDomain domain = MoveDomain.Land)
    {
        if (!map.InBounds(goal.x, goal.y) || (domain != MoveDomain.Air && map.IsBlocked(goal.x, goal.y))) return null;
        // T31: a goal inside a building footprint (attack it, walk up to it) means "next to it":
        // the open cell around the footprint nearest the start, ties by ring scan order.
        // T25: the same for a goal on terrain the domain can't stand on (a ship attacking a tank
        // on the beach, a tank sent onto water): the nearest cell it can reach.
        if (!map.IsWalkable(goal.x, goal.y, domain)) goal = NearestOpenCell(map, goal, start, domain);
        if (start == goal) return new List<FixVec2>();

        var w = map.Width;
        var size = w * map.Height;
        var g = new int[size];       // cost << 10, fixed point
        var cameFrom = new int[size];
        var closed = new bool[size];
        for (var i = 0; i < size; i++) { g[i] = int.MaxValue; cameFrom[i] = -1; }

        // simple binary heap on (f, cell); ties broken by cell id => fully deterministic
        var heap = new Heap(size);
        var si = start.y * w + start.x;
        var gi = goal.y * w + goal.x;
        g[si] = 0;
        heap.Push(Guess(start, goal), si);

        while (heap.Count > 0)
        {
            var (_, ci) = heap.Pop();
            if (closed[ci]) continue;
            closed[ci] = true;
            if (ci == gi) return Reconstruct(map, cameFrom, ci, w, start);

            var cx = ci % w;
            var cy = ci / w;
            for (var n = 0; n < 8; n++)
            {
                var nx = cx + Dx[n];
                var ny = cy + Dy[n];
                var isStart = nx == start.x && ny == start.y;
                if (!map.IsWalkable(nx, ny, domain) && !isStart) continue;
                // no corner cutting: a diagonal needs both shared side cells open (start cell exempt)
                if ((n & 1) == 1)
                {
                    var sideOpenX = map.IsWalkable(cx + Dx[n], cy, domain) || (cx + Dx[n] == start.x && cy == start.y);
                    var sideOpenY = map.IsWalkable(cx, cy + Dy[n], domain) || (cx == start.x && cy + Dy[n] == start.y);
                    if (!sideOpenX || !sideOpenY) continue;
                }

                var ni = ny * w + nx;
                if (closed[ni]) continue;
                var step = (n & 1) == 1 ? 1448 : 1024; // √2<<10 vs 1<<10
                var ng = g[ci] + step;
                if (ng < g[ni])
                {
                    g[ni] = ng;
                    cameFrom[ni] = ci;
                    heap.Push(ng + Guess((nx, ny), goal), ni);
                }
            }
        }
        return null;
    }

    private static List<FixVec2> Reconstruct(GameMap map, int[] cameFrom, int goalIdx, int w, (int x, int y) start)
    {
        var cells = new List<(int x, int y)>();
        for (var ci = goalIdx; ci != -1 && !(ci / w == start.y && ci % w == start.x); ci = cameFrom[ci])
            cells.Add((ci % w, ci / w));
        cells.Reverse();
        var path = new List<FixVec2>(cells.Count);
        foreach (var (x, y) in cells) path.Add(GameMap.CellCenter(x, y));
        return path;
    }

    /// <summary>Closest walkable cell to `from` on the nearest ring around `goal` that has one
    /// (rings up to 8). Falls back to the goal itself (A* then reports unreachable).
    /// GRY-924 review fix: `reserved` cells (already claimed by another formation slot on the
    /// same movement layer) are skipped when space permits, so two blocked slots never collapse
    /// onto the same protruding cell.</summary>
    public static (int x, int y) NearestOpenCell(GameMap map, (int x, int y) goal, (int x, int y) from, MoveDomain domain,
        ISet<(int x, int y)>? reserved = null)
    {
        var fallback = goal;
        var haveFallback = false;
        for (var r = 1; r <= 8; r++)
        {
            var best = goal;
            var bestCost = int.MaxValue;
            var free = goal;
            var freeCost = int.MaxValue;
            for (var dy = -r; dy <= r; dy++)
                for (var dx = -r; dx <= r; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                    var c = (goal.x + dx, goal.y + dy);
                    if (!map.IsWalkable(c.Item1, c.Item2, domain)) continue;
                    var cost = Guess(from, c);
                    if (cost < bestCost) { bestCost = cost; best = c; }
                    if (reserved != null && !reserved.Contains(c) && cost < freeCost) { freeCost = cost; free = c; }
                }
            if (reserved == null) { if (bestCost != int.MaxValue) return best; continue; }
            if (freeCost != int.MaxValue) return free;
            if (bestCost != int.MaxValue && !haveFallback) { haveFallback = true; fallback = best; }
        }
        return fallback;
    }

    private static int Guess((int x, int y) a, (int x, int y) b)
    {
        var dx = Math.Abs(a.x - b.x);
        var dy = Math.Abs(a.y - b.y);
        return 1024 * (dx + dy) + 424 * Math.Min(dx, dy); // (√2−1)<<10 ≈ 0.4142<<10
    }

    /// <summary>Min-heap keyed by (f, cell). Deterministic pop order.</summary>
    private sealed class Heap
    {
        private (int f, int cell)[] _a;
        private int _n;
        public Heap(int cap) => _a = new (int, int)[cap + 1];
        public int Count => _n;

        public void Push(int f, int cell)
        {
            if (_n + 1 == _a.Length) Array.Resize(ref _a, _a.Length * 2); // duplicate pushes can exceed cell count
            var i = ++_n;
            while (i > 1 && Greater((_a[i / 2]), (f, cell))) { _a[i] = _a[i / 2]; i /= 2; }
            _a[i] = (f, cell);
        }

        public (int f, int cell) Pop()
        {
            var top = _a[1];
            var last = _a[_n--];
            if (_n > 0)
            {
                var i = 1;
                while (true)
                {
                    var c = i * 2;
                    if (c > _n) break;
                    if (c + 1 <= _n && Greater(_a[c], _a[c + 1])) c++;
                    if (!Greater(last, _a[c])) break;
                    _a[i] = _a[c];
                    i = c;
                }
                _a[i] = last;
            }
            return top;
        }

        private static bool Greater((int f, int cell) x, (int f, int cell) y) =>
            x.f != y.f ? x.f > y.f : x.cell > y.cell;
    }
}

/// <summary>Tick step 3 (see ../../CONTEXT.md): plan missing paths, steer along them, separate, integrate.</summary>
public static class NavigationSystem
{
    public const int PlanBudgetPerTick = 25; // cells explored? no: full A* runs per tick, round-robin; bench will tell

    /// <summary>Advance orders → movement for one tick. Deterministic: units iterated in store order (spawn order).</summary>
    public static void Step(GameMap map, UnitStore units, Dictionary<EntityId, MoveOrder> orders, int planBudget = PlanBudgetPerTick)
    {
        // 0. (T31) a building was placed since a path was planned: a path that now crosses a
        // footprint is dropped so step 1 re-plans it. Paths that stay clear are kept (no
        // re-plan cost when a building goes up elsewhere, or when one is destroyed).
        foreach (var u in units.Units)
        {
            if (!orders.TryGetValue(u.Id, out var o) || o.Path.Count == 0 || o.PlannedEpoch == map.StructureEpoch) continue;
            o.PlannedEpoch = map.StructureEpoch;
            for (var i = o.Waypoint; i < o.Path.Count; i++)
            {
                var (cx, cy) = (GameMap.CellOf(o.Path[i].X), GameMap.CellOf(o.Path[i].Y));
                if (map.IsWalkable(cx, cy, u.Domain)) continue;
                o.Path = new List<FixVec2>();
                o.Waypoint = 0;
                break;
            }
        }

        // 1. plan: every unit whose order has no path yet (ordered => deterministic budget)
        var budget = planBudget;
        foreach (var u in units.Units)
        {
            if (budget <= 0) break;
            if (orders.TryGetValue(u.Id, out var o) && o.Path.Count == 0)
            {
                var goalCell = (GameMap.CellOf(o.Target.X), GameMap.CellOf(o.Target.Y));
                var startCell = (GameMap.CellOf(u.Position.X), GameMap.CellOf(u.Position.Y));
                var path = Pathfinding.FindPath(map, startCell, goalCell, u.Domain);
                if (path == null) { Console.Error.WriteLine($"UNREACHABLE u={u.Id.Value}"); orders.Remove(u.Id); continue; }
                if (path.Count == 0) { orders.Remove(u.Id); continue; } // already at target
                // goal cell reached means the raw target point, not its centre: append exact target
                // (unless the target is inside a building: then the path ends beside it, T31)
                if (map.IsWalkable(goalCell.Item1, goalCell.Item2, u.Domain)) path[path.Count - 1] = o.Target;
                o.Path = path;
                o.Waypoint = 0;
                o.PlannedEpoch = map.StructureEpoch;
                budget--;
            }
        }

        // 2. desired velocities toward current waypoint, with smooth arrival damping and a
        // deterministic turn rate: infantry snap, heavy tanks and ships turn with weight.
        foreach (var u in units.Units)
        {
            u.Velocity = FixVec2.Zero;
            if (!orders.TryGetValue(u.Id, out var o)) continue;
            if (o.Path.Count == 0) continue; // awaiting path (plan budget); not an arrival
            var wp = o.CurrentWaypoint;
            if (wp == null) { orders.Remove(u.Id); continue; }

            var delta = wp.Value - u.Position;
            var dist = delta.Length;
            var arrive = Fix64.Ratio(1, 4); // stop within 0.25 of a waypoint/target
            if (dist <= arrive)
            {
                o.Waypoint++;
                if (o.Waypoint >= o.Path.Count) orders.Remove(u.Id); // arrived
                continue;
            }
            // distance-aware arrival cap (GRY-924 review fix): a fast unit must slow inside
            // one tick's travel of its waypoint, never overshoot and accept the overshoot as arrival
            var stepSpeed = Fix64.Min(u.Speed, dist * Fix64.FromInt(SimWorld.TicksPerSecond));
            // deterministic turn-rate facing-angle tracking: rotate FacingAngle toward the
            // desired heading at most TurnRate per tick. Velocity still goes straight at the
            // waypoint; the heading is the observable facing state for the presentation layer.
            var desired = delta.Angle();
            var diff = AngleDiff(desired, u.FacingAngle);
            var clamped = Fix64.Clamp(diff, -u.TurnRate, u.TurnRate);
            u.FacingAngle = NormalizeAngle(u.FacingAngle + clamped);
            u.Velocity = delta.Normalized() * stepSpeed;
        }

        // 3. separation: push overlapping pairs apart along the contact normal (each pair once).
        // A pushed unit must land in open space: if one side's slot is blocked, the other takes the full push.
        var list = units.Units;
        for (var i = 0; i < list.Count; i++)
        {
            for (var j = i + 1; j < list.Count; j++)
            {
                var a = list[i];
                var b = list[j];
                // T25: aircraft fly over surface units; only like layers push each other
                if ((a.Domain == MoveDomain.Air) != (b.Domain == MoveDomain.Air)) continue;
                // T28: structures never move. A footprint keeps units out of a building anyway. A
                // bridge hut marks none: it is a marker units walk over (paths run through its
                // cell, so pushing them off it would stall them there), and it never moves.
                if (a.Building is { BridgeId: >= 0 } || b.Building is { BridgeId: >= 0 }) continue;
                if (a.Inside != EntityId.None || b.Inside != EntityId.None) continue; // passengers ride (sim/transport)
                var aFixed = a.Building != null;
                var bFixed = b.Building != null;
                if (aFixed && bFixed) continue;
                var delta = b.Position - a.Position;
                var minDist = a.Radius + b.Radius;
                var min2 = minDist * minDist;
                var d2 = delta.LengthSquared;
                if (d2.Raw == 0)
                {
                    // perfectly coincident (rare): deterministic kick along +X to whichever side is open
                    if (!aFixed && IsPointWalkable(map, a.Position + new FixVec2(Fix64.Ratio(1, 16), Fix64.Zero), a.Radius, a.Domain))
                        a.Position += new FixVec2(Fix64.Ratio(1, 16), Fix64.Zero);
                    if (!bFixed && IsPointWalkable(map, b.Position + new FixVec2(Fix64.Ratio(1, 16), Fix64.Zero), b.Radius, b.Domain))
                        b.Position += new FixVec2(Fix64.Ratio(1, 16), Fix64.Zero);
                    continue;
                }
                // chokepoint anti-jitter (GRY-924 review fix): closing-rate damping. A pair
                // driving toward each other sheds its closing velocity along the contact
                // normal once contact is due within this tick, so it settles at contact
                // instead of grinding (penetrate, push back, penetrate every tick). The
                // position push still resolves exactly the actual overlap. Pure Fix64 math.
                var closingDot = (a.Velocity - b.Velocity).Dot(delta); // sign only before normalizing
                if (d2 >= min2 && closingDot <= Fix64.Zero) continue;
                var d = Fix64.Sqrt(d2);
                var dir = delta.Normalized();
                var overlap = minDist - d;
                var closing = closingDot / d; // closing rate along the contact normal
                if (closing > Fix64.Zero)
                {
                    // The damping applies to a true head-on pair: opposing travel (velocity dot
                    // < 0) and each unit's order target on the far side of the other, so they
                    // must pass through each other's line. Same-direction squads converging on
                    // a shared waypoint keep the plain push and squeeze past.
                    var headOn = a.Velocity.Dot(b.Velocity) < Fix64.Zero
                        && orders.TryGetValue(a.Id, out var oa) && orders.TryGetValue(b.Id, out var ob)
                        && (oa.Target - b.Position).Dot(dir) > Fix64.Zero
                        && (ob.Target - a.Position).Dot(dir) < Fix64.Zero;
                    if (headOn && overlap + closing * Fix64.Ratio(1, SimWorld.TicksPerSecond) > Fix64.Zero)
                    {
                        // shed the closing component so integration cannot drive the pair into overlap
                        var share = closing * Fix64.Half;
                        a.Velocity -= dir * share;
                        b.Velocity += dir * share;
                        // slide past: nudge the pair sideways (lower store index north-side) so
                        // they pass instead of freezing when room exists; walls drop the nudge
                        var perp = new FixVec2(-dir.Y, dir.X);
                        var slip = closing * Fix64.Quarter;
                        a.Velocity += perp * slip;
                        b.Velocity -= perp * slip;
                    }
                    if (overlap <= Fix64.Zero) continue;
                }
                if (overlap <= Fix64.Zero) continue;
                if (aFixed || bFixed)
                {
                    var mover = aFixed ? b : a;
                    var away = aFixed ? dir : FixVec2.Zero - dir;
                    var moved = mover.Position + away * overlap;
                    if (IsPointWalkable(map, moved, mover.Radius, mover.Domain)) mover.Position = moved;
                    continue;
                }
                var push = overlap * Fix64.Half;
                var aNext = a.Position - dir * push;
                var bNext = b.Position + dir * push;
                var aOk = IsPointWalkable(map, aNext, a.Radius, a.Domain);
                var bOk = IsPointWalkable(map, bNext, b.Radius, b.Domain);
                if (aOk) a.Position = aNext; else push *= 2; // wall absorbs a's share
                if (bOk) b.Position = bNext;
            }
        }

        // 4. integrate + wall slide
        foreach (var u in units.Units)
        {
            if (u.Velocity == FixVec2.Zero) continue;
            var dt = Fix64.Ratio(1, SimWorld.TicksPerSecond);
            var next = u.Position + u.Velocity * dt;
            // slide: reject per axis against blocked cells (a unit's point must stay in walkable cells)
            if (IsPointWalkable(map, next, u.Radius, u.Domain)) u.Position = next;
            else
            {
                var nextX = new FixVec2(next.X, u.Position.Y);
                if (IsPointWalkable(map, nextX, u.Radius, u.Domain)) { u.Position = nextX; u.Velocity = new FixVec2(u.Velocity.X, Fix64.Zero); }
                else
                {
                    var nextY = new FixVec2(u.Position.X, next.Y);
                    if (IsPointWalkable(map, nextY, u.Radius, u.Domain)) { u.Position = nextY; u.Velocity = new FixVec2(Fix64.Zero, u.Velocity.Y); }
                }
            }
        }
    }

    /// <summary>Signed angle difference in [-π, π].</summary>
    private static Fix64 AngleDiff(Fix64 target, Fix64 current)
    {
        var diff = target - current;
        while (diff > Fix64.Pi) diff -= Fix64.Pi * 2;
        while (diff < -Fix64.Pi) diff += Fix64.Pi * 2;
        return diff;
    }

    /// <summary>Wrap an angle into [-π, π].</summary>
    private static Fix64 NormalizeAngle(Fix64 a)
    {
        while (a > Fix64.Pi) a -= Fix64.Pi * 2;
        while (a < -Fix64.Pi) a += Fix64.Pi * 2;
        return a;
    }

    private static bool IsPointWalkable(GameMap map, FixVec2 p, Fix64 radius, MoveDomain d)
    {
        // conservative: check the four corners of the unit's bounding box
        var r = radius;
        return map.IsWalkable(GameMap.CellOf(p.X - r), GameMap.CellOf(p.Y - r), d) &&
               map.IsWalkable(GameMap.CellOf(p.X + r), GameMap.CellOf(p.Y - r), d) &&
               map.IsWalkable(GameMap.CellOf(p.X - r), GameMap.CellOf(p.Y + r), d) &&
               map.IsWalkable(GameMap.CellOf(p.X + r), GameMap.CellOf(p.Y + r), d);
    }
}
