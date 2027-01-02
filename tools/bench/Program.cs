using System.Diagnostics;
using Rts.Sim.Core;
using Rts.Sim.Navigation;
using Rts.Sim.Orders;
using Rts.Sim.Units;
using Rts.Sim.World;

// Scale bench: N units crossing an open field with obstacles, M ticks. Reports ms/tick.
// Usage: dotnet run --project tools/bench -- [units] [ticks]  (positional ints; defaults 500 / 1000)

var n = args.Length > 0 ? int.Parse(args[0]) : 500;
var ticks = args.Length > 1 ? int.Parse(args[1]) : 1000;

var repoRoot = FindRepoRoot();
var map = new GameMap(64, 64);
for (var i = 0; i < 30; i++) // scattered 2x2 obstacles, deterministic
{
    var x = (i * 7 + 3) % 60;
    var y = (i * 11 + 5) % 60;
    map.BlockRect(x, y, x + 1, y + 1);
}

var catalog = UnitCatalog.LoadFromDirectory(Path.Combine(repoRoot, "content", "units"));
var rifleman = catalog.Get("rifleman");
var (speed, radius) = (rifleman.Speed, rifleman.Radius);
var world = new SimWorld(1);
var units = new UnitStore();
var rng = new Rng(1234);

// deterministic scatter inside free cells
bool Free(int x, int y) => map.IsWalkable(x, y);
var sampleCount = Math.Max(1, n / 2);
var starts = new List<(int x, int y)>();
for (var x = 1; x < 32 && starts.Count < sampleCount; x++)
    for (var y = 1; y < 63 && starts.Count < sampleCount; y++)
        if (Free(x, y)) starts.Add((x, y));
var goals = new List<(int x, int y)>();
for (var x = 33; x < 63 && goals.Count < sampleCount; x++)
    for (var y = 1; y < 63 && goals.Count < sampleCount; y++)
        if (Free(x, y)) goals.Add((x, y));

for (var i = 0; i < n; i++)
{
    var s = starts[i % starts.Count];
    units.Spawn(world.Ids.Next(), GameMap.CellCenter(s.x, s.y), speed, radius);
}

var initialPositions = units.Units.ToDictionary(u => u.Id, u => u.Position);
var targets = new Dictionary<EntityId, FixVec2>();
var orders = new Dictionary<EntityId, MoveOrder>();
var commanded = 0;
world.Systems.Add((w, due) =>
{
    OrderSystem.ApplyCommands(orders, due);
    commanded += due.OfType<MoveCommand>().Sum(c => c.Units.Length);
});
world.Systems.Add((w, due) => NavigationSystem.Step(map, units, orders));
world.HashMixers.Add(units.Hash);

var commands = new List<Command>();
for (var i = 0; i < n; i += 10) // groups of 10 per command
{
    var g = goals[(i / 10) % goals.Count];
    var ids = Enumerable.Range(i, Math.Min(10, n - i)).Select(k => units.Units[k].Id).ToArray();
    var target = GameMap.CellCenter(g.x, g.y);
    foreach (var id in ids) targets[id] = target;
    commands.Add(new MoveCommand(0, 0, ids, target, false));
}

var none = Array.Empty<Command>();
var sw = Stopwatch.StartNew();
for (var t = 0; t < ticks; t++) world.Step(t == 0 ? commands : none);
sw.Stop();

// Missing orders can also mean unissued or unreachable, not arrived.
var arrived = units.Units.Count(u => !orders.ContainsKey(u.Id) &&
    (u.Position - targets[u.Id]).Length <= Fix64.Ratio(1, 4));
var moved = units.Units.Count(u => u.Position != initialPositions[u.Id]);
var averageMs = ticks > 0 ? sw.Elapsed.TotalMilliseconds / ticks : 0;
Console.WriteLine($"units={n} ticks={ticks} ms/avg={averageMs:F3} arrived={arrived}/{n} hash={world.StateHash():x16} commanded={commanded} moved={moved}");

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "RTS.sln"))) dir = dir.Parent;
    return dir?.FullName ?? throw new InvalidOperationException("RTS.sln not found above bench");
}
