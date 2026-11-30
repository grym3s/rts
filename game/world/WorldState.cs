using System;
using System.Collections.Generic;
using Rts.Sim.Ai;
using Rts.Sim.Core;
using Rts.Sim.Orders;
using Rts.Sim.Economy;
using Rts.Sim.Match;
using Rts.Sim.Power;
using Rts.Sim.Setup;
using Rts.Sim.Units;
using Rts.Sim.World;

namespace Rts.Game.World;

/// <summary>Read-only view of the live SimWorld for game/orders/, game/render/ and game/ui/.
/// Owns nothing; every accessor returns the sim's own objects (read-only use).</summary>
public sealed class WorldState
{
    public required MatchWorld Setup { get; init; }

    public SimWorld World => Setup.World;
    public UnitStore Units => Setup.Units;
    public EconomyStore Econ => Setup.Econ;
    public GameMap Map => Setup.Map;
    public MatchState Match => Setup.Match;
    public Dictionary<EntityId, MoveOrder> Orders => Setup.Orders;
    public UnitCatalog UnitsCatalog => Setup.UnitsCatalog;
    public BuildingCatalog BuildingsCatalog => Setup.BuildingsCatalog;
    public PowerStore Power => Setup.Power;
    public BridgeStore Bridges => Setup.Bridges;
    public AiPlayers Ai => Setup.Ai;

    public int Tick => World.Tick;
    public bool MatchOver => Match.Over;
    public int MatchWinner => Match.Winner;
    public int MatchEndTick => Match.EndTick;
    public int FactionCount => EconomyStore.FactionCount;
    public int Credits(int faction) => Econ.Credits(faction);
    public IReadOnlyList<EconomyStore.Vein> Veins => Econ.Veins;
    public IReadOnlyList<Bridge> BridgesList => Bridges.Bridges;
    public IReadOnlyList<EconomyStore.Refinery> Refineries => Econ.Refineries;
}
