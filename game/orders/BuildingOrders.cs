using System.Collections.Generic;
using System.Linq;
using Rts.Sim.Core;
using Rts.Sim.Production;
using Rts.Sim.World;

namespace Rts.Game;

/// <summary>Sell and switch orders for the selected buildings, shared by the HUD buttons and the hotkeys.
/// Which buildings qualify is the sim's rule (`ProductionSystem.CanSell`).</summary>
public static class BuildingOrders
{
    public static List<Unit> Eligible(IEnumerable<Unit> selected, int faction) =>
        selected.Where(u => ProductionSystem.CanSell(u, faction)).ToList();

    public static IEnumerable<Command> Sell(IEnumerable<Unit> selected, int faction, int tick) =>
        Eligible(selected, faction).Select(u => (Command)new SellCommand(tick, faction, u.Id));

    /// <summary>A mixed selection all goes off first.</summary>
    public static bool SwitchesOn(List<Unit> eligible) => eligible.Count > 0 && eligible.All(u => u.Building!.Off);

    public static IEnumerable<Command> Switch(IEnumerable<Unit> selected, int faction, int tick)
    {
        var those = Eligible(selected, faction);
        var on = SwitchesOn(those);
        return those.Select(u => (Command)new SwitchCommand(tick, faction, u.Id, on));
    }
}
