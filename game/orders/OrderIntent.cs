namespace Rts.Game;

/// <summary>What a right-click landed on, already resolved by the caller (hit-test + world lookups).</summary>
public enum OrderTargetKind
{
    None,
    /// <summary>Enemy unit or structure under the cursor.</summary>
    EnemyUnit,
    /// <summary>Own undamaged transport / bunker / tunnel.</summary>
    OwnHolder,
    /// <summary>Enemy or neutral structure an engineer or Mindbender can take over.</summary>
    CaptureTarget,
    /// <summary>Own damaged structure or vehicle a Weaver or Fixer can repair.</summary>
    RepairTarget,
    /// <summary>Resource vein.</summary>
    Vein,
    /// <summary>Bridge or causeway (engineers repair it, others attack it).</summary>
    Bridge,
}

/// <summary>The command class a context click resolves to. None = ignore the click.</summary>
public enum OrderKind
{
    None,
    Move,
    AttackMove,
    Attack,
    Harvest,
    Capture,
    Load,
    Rally,
    Bridge,
}

/// <summary>Visual order acknowledgement kinds (1-frame pings drawn by <see cref="OrderFeedback"/>).</summary>
public enum OrderPingKind
{
    Move,
    AttackMove,
    Attack,
    Stop,
}

/// <summary>Pure right-click context resolution for the RTS order builders. No Godot or sim
/// types: the caller maps the world under the cursor to an <see cref="OrderTargetKind"/> and
/// reports selection capabilities as plain booleans, so this mapping is headless-testable.</summary>
public static class OrderIntent
{
    /// <summary>Resolve one context click to a command kind. Priority: bridge (Ctrl+RMB attack /
    /// engineer repair), enemy target, harvest (all harvesters on a vein), capture/repair,
    /// load (own holder), rally (own production buildings selected), attack-move mode, move.</summary>
    public static OrderKind Resolve(
        bool ctrlHeld,
        bool attackMoveMode,
        bool allSelectedHarvest,
        bool anyCapturer,
        bool anyRepairer,
        bool ownProductionSelected,
        OrderTargetKind target) => target switch
    {
        OrderTargetKind.Bridge => OrderKind.Bridge,
        OrderTargetKind.EnemyUnit => OrderKind.Attack,
        OrderTargetKind.Vein => allSelectedHarvest ? OrderKind.Harvest : OrderKind.Move,
        OrderTargetKind.CaptureTarget => anyCapturer ? OrderKind.Capture : OrderKind.Attack,
        OrderTargetKind.RepairTarget => anyRepairer ? OrderKind.Capture : OrderKind.None,
        OrderTargetKind.OwnHolder => OrderKind.Load,
        _ => ownProductionSelected ? OrderKind.Rally
           : attackMoveMode ? OrderKind.AttackMove
           : ctrlHeld ? OrderKind.None // Ctrl+RMB on bare ground is bridge-attack only
           : OrderKind.Move,
    };

    /// <summary>Self-check for the pure mapping table (run by the scratch harness; see GATES.md).</summary>
    public static string SelfCheck()
    {
        // bridge: Ctrl+RMB attack or engineer repair both map to the bridge command
        Assert(Resolve(true, false, false, false, false, false, OrderTargetKind.Bridge) == OrderKind.Bridge, "bridge-attack");
        Assert(Resolve(false, false, false, true, false, false, OrderTargetKind.Bridge) == OrderKind.Bridge, "bridge-repair");
        Assert(Resolve(false, false, false, false, false, false, OrderTargetKind.EnemyUnit) == OrderKind.Attack, "attack");
        // harvest only when every selected unit harvests; mixed selections fall back to move
        Assert(Resolve(false, false, true, false, false, false, OrderTargetKind.Vein) == OrderKind.Harvest, "harvest");
        Assert(Resolve(false, false, false, false, false, false, OrderTargetKind.Vein) == OrderKind.Move, "vein-mixed-move");
        Assert(Resolve(false, false, false, true, false, false, OrderTargetKind.CaptureTarget) == OrderKind.Capture, "capture");
        Assert(Resolve(false, false, false, false, false, false, OrderTargetKind.CaptureTarget) == OrderKind.Attack, "capture-fallback-attack");
        Assert(Resolve(false, false, false, false, true, false, OrderTargetKind.RepairTarget) == OrderKind.Capture, "repair");
        Assert(Resolve(false, false, false, false, false, false, OrderTargetKind.RepairTarget) == OrderKind.None, "repair-no-repairer");
        Assert(Resolve(false, false, false, false, false, false, OrderTargetKind.OwnHolder) == OrderKind.Load, "load");
        // ground clicks: rally > attack-move > ctrl-guard > move
        Assert(Resolve(false, false, false, false, false, true, OrderTargetKind.None) == OrderKind.Rally, "rally");
        Assert(Resolve(false, true, false, false, false, false, OrderTargetKind.None) == OrderKind.AttackMove, "attack-move");
        Assert(Resolve(true, false, false, false, false, false, OrderTargetKind.None) == OrderKind.None, "ctrl-ground");
        Assert(Resolve(false, false, false, false, false, false, OrderTargetKind.None) == OrderKind.Move, "move");
        return "OK";
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new System.Exception($"order mapping failed: {name}");
    }
}
