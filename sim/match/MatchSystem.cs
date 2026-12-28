using Rts.Sim.Core;
using Rts.Sim.Production;
using Rts.Sim.Units;
using Rts.Sim.World;

namespace Rts.Sim.Match;

/// <summary>Match outcome (T06). Derived from the unit store, so it never enters the state hash.</summary>
public sealed class MatchState
{
    /// <summary>True once one faction (or none) is left standing.</summary>
    public bool Over { get; internal set; }
    /// <summary>Winning faction, or -1 for a draw (the last units of every faction died the same tick).</summary>
    public int Winner { get; internal set; } = -1;
    /// <summary>Tick on which the match ended; -1 while it runs.</summary>
    public int EndTick { get; internal set; } = -1;
    /// <summary>Factions that have had a living unit at some point this match.</summary>
    public IReadOnlyCollection<int> Factions => _factions;

    /// <summary>Tick on which a side dropped out while others fight on (or at the end); -1 while it is still in.
    /// A side that wins a base back (a captured building) is in again.</summary>
    public int OutAt(int faction) => _outAt.GetValueOrDefault(faction, -1);

    /// <summary>Ticks left on a side's 5-minute no-construction-yard defeat countdown, or -1 when not counting down.</summary>
    public int YardCountdownLeft(int faction, int currentTick) =>
        _yardDeadline.TryGetValue(faction, out var endTick) ? Math.Max(0, endTick - currentTick) : -1;

    /// <summary>Active no-yard deadlines by faction (faction -> elimination tick).</summary>
    public IReadOnlyDictionary<int, int> YardDeadlines => _yardDeadline;

    internal readonly SortedDictionary<int, int> _outAt = new();
    internal readonly SortedDictionary<int, int> _yardDeadline = new();
    internal readonly SortedSet<int> _factions = new();
    /// <summary>Factions that have had a base at some point: they need one to stay in the match.</summary>
    internal readonly SortedSet<int> _based = new();
}

/// <summary>Tick step 9 (after cleanup): a match between two or more factions ends when at most one
/// of them is still in it. A side that has had a base stays in while it has a building or a vehicle that
/// deploys into one (ADR 0008); a side that loses its construction yard AND has no MCV or vehicle factory
/// able to build another starts a 5-minute countdown, after which it is eliminated and all of its remaining
/// units and buildings are removed from the game. A side that never had a base, in a fight of units only,
/// stays in while it has a living unit. A world that has only ever had one faction (economy or production
/// sandboxes) never ends. Emits one MatchEnded event, then does nothing more; the world keeps
/// stepping so replays and hashes are unaffected.</summary>
public static class MatchSystem
{
    /// <summary>5 minutes at 20 ticks/second = 6,000 ticks before a side with no yard and no way to build one loses.</summary>
    public const int NoYardCountdownTicks = 5 * 60 * SimWorld.TicksPerSecond;

    public static void Step(SimWorld world, UnitStore units, MatchState match,
        UnitCatalog? unitsCatalog = null, BuildingCatalog? buildings = null, GameMap? map = null)
    {
        if (match.Over) return;

        var alive = new SortedSet<int>();
        var based = new SortedSet<int>();
        var canRebuildYard = new SortedSet<int>();
        foreach (var u in units.Units)
        {
            if (u.Hp.Raw <= 0 || u.Faction == Factions.Neutral) continue; // T28: neutrals aren't a side
            alive.Add(u.Faction);
            if (IsBase(u)) based.Add(u.Faction);
            if (ProvidesOrBuildsYard(u, unitsCatalog, buildings)) canRebuildYard.Add(u.Faction);
        }
        match._factions.UnionWith(alive);
        match._based.UnionWith(based);
        alive.RemoveWhere(f => match._based.Contains(f) && !based.Contains(f));
        // a side wiped out this tick is already despawned: its Death events still count it in
        foreach (var e in world.Events)
            if (e.Kind == SimEventKind.Death && e.Faction != Factions.Neutral) match._factions.Add(e.Faction);

        // 5-minute countdown for any active multi-faction side that has lost its Construction Yard
        // and has neither an MCV nor a factory capable of building another MCV.
        var removedAny = false;
        if (match._factions.Count >= 2)
        {
            foreach (var f in match._factions)
            {
                if (!alive.Contains(f) || !match._based.Contains(f) || canRebuildYard.Contains(f))
                {
                    match._yardDeadline.Remove(f);
                    continue;
                }
                if (!match._yardDeadline.TryGetValue(f, out var deadline))
                {
                    match._yardDeadline[f] = world.Tick + NoYardCountdownTicks;
                    continue;
                }
                if (world.Tick >= deadline)
                {
                    match._yardDeadline.Remove(f);
                    alive.Remove(f);
                    EliminateFactionAssets(units, f, map);
                    removedAny = true;
                }
            }
        }
        if (removedAny) units.DespawnDead();

        foreach (var f in match._factions)
            if (alive.Contains(f)) match._outAt.Remove(f);
            else match._outAt.TryAdd(f, world.Tick);

        if (match._factions.Count < 2 || alive.Count > 1) return;

        match.Over = true;
        match.Winner = alive.Count == 1 ? alive.Min : -1;
        match.EndTick = world.Tick;
        match._yardDeadline.Clear();
        world.Emit(SimEventKind.MatchEnded, EntityId.None, EntityId.None, faction: match.Winner);
    }

    private static void EliminateFactionAssets(UnitStore units, int faction, GameMap? map)
    {
        foreach (var u in units.Units)
        {
            if (u.Faction != faction || u.Hp.Raw <= 0) continue;
            // Neutral map landmarks (oil derrick, seam radar) return to Neutral instead of vanishing.
            if (u.Building is { } b && b.Id.StartsWith("neutral-", StringComparison.Ordinal))
            {
                u.Faction = Factions.Neutral;
                u.HoldFaction = Factions.Neutral;
                u.HoldProgress = 0;
                continue;
            }
            u.Hp = Fix64.Zero;
        }
        map?.ReleaseStructures(owner => units.Find(new EntityId(owner)) is not { } bu || bu.Hp.Raw <= 0);
    }

    /// <summary>A building of its own, or a vehicle that deploys into one. A captured oil rig or radar is no base.</summary>
    private static bool IsBase(Unit u) =>
        u.DeploysTo != null || (u.Building is { } b && !b.Id.StartsWith("neutral-", StringComparison.Ordinal));

    /// <summary>True if `u` is a Construction Yard, an MCV that deploys into one, or a factory capable
    /// of building an MCV (War Factory / Vehicle Bay / Forge).</summary>
    public static bool ProvidesOrBuildsYard(Unit u, UnitCatalog? unitsCatalog = null, BuildingCatalog? buildings = null)
    {
        if (u.DeploysTo != null) return true;
        if (u.Building is not { SellLeft: 0 } b) return false;
        if (buildings != null)
        {
            if (buildings.Get(b.Id).Category == "construction-yard") return true;
        }
        else if (b.Id.EndsWith("-construction-yard", StringComparison.Ordinal))
        {
            return true;
        }
        if (unitsCatalog != null)
        {
            foreach (var p in unitsCatalog.All)
                if (p.DeploysTo != null && unitsCatalog.Builds(b.Id, p.Id)) return true;
            return false;
        }
        return b.Id is "coalition-vehicle-bay" or "hegemony-war-factory" or "ascendant-forge";
    }
}
