using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Rts.Sim.Combat;
using Rts.Sim.Core;
using Rts.Sim.Production;
using Rts.Sim.Units;
using Rts.Sim.World;
using GArray = Godot.Collections.Array;
using GDict = Godot.Collections.Dictionary;

namespace Rts.Game.Ui;

/// <summary>Runs the Bastion HUD (GDScript, `ui/bastion/hud/hud.gd`) in a real match. Pushes state into its
/// `set_*` functions from the sim and <see cref="HudBridge"/>'s snapshots, and turns its signals into the same
/// intents and orders the plain HUD and the keyboard use. Look and layout stay in the GDScript.</summary>
public partial class BastionHud : Node
{
    public required HudBridge Bridge;
    public required OrdersInput Orders;
    public required SelectionController Selection;
    public required Action<Vector3> Fire;
    public required int Player;

    private const string Folder = "res://ui/bastion/";
    private static readonly string[] SideNames = { "Coalition", "Hegemony", "Ascendant" };

    // Name on the button, key, and the icon to borrow from the design. Only orders the sim has.
    private const string Move = "Move", Stop = "Stop", AttackMove = "Attack move", Queue = "Queue orders", SameType = "Select all of type",
        Deploy = "Deploy", Unload = "Unload", Teleport = "Teleport", Phase = "Phase", Conscript = "Conscript", Strike = "Superweapon", RepairMode = "Repair or shoot";
    private static readonly (string Name, string Key, string Icon)[] CommandList =
    {
        (Move, "M", "Move"), (Stop, "X", "Stop"), (AttackMove, "F", "Attack move"), (Queue, "Z", "Waypoint mode"),
        (SameType, "V", "Select all of type"), (Deploy, "E", "Deploy"),
        (Unload, "U", "M12 15V3M7 8l5-5 5 5M4 21h16"), (Teleport, "T", "M8 4v16M4 8l4-4 4 4M16 20V4M12 16l4 4 4-4"),
        (Phase, "Q", "Guard"), (Conscript, "C", "M12 7a2.5 2.5 0 1 0 0-5a2.5 2.5 0 1 0 0 5M5 21v-7l4-4h6l4 4v7M9 16h6M12 13v6"),
        (Strike, "G", "Force fire"), (RepairMode, "R", "M14.7 6.3a4 4 0 0 0 5 5L12 19a2.1 2.1 0 0 1-3-3z"),
    };

    private static readonly (HudAbility Ability, string Command)[] AbilityCommands =
    {
        (HudAbility.Deploy, Deploy), (HudAbility.Unload, Unload), (HudAbility.Teleport, Teleport), (HudAbility.Phase, Phase),
        (HudAbility.Conscript, Conscript), (HudAbility.Superweapon, Strike), (HudAbility.RepairMode, RepairMode),
    };

    /// <summary>One tile of the build menu: a building to place or a unit to train.</summary>
    private sealed record Item(string Id, string Name, string Tab, string Icon, int Cost, int Ticks, string Note, bool IsUnit, string? Needs);

    /// <summary>What the HUD last knew about one of the player's units, to tell what changed.</summary>
    private readonly record struct Known(string Name, bool IsBuilding, bool Done, bool Selling);

    private CanvasLayer _hud = null!;
    private CanvasLayer _screens = null!;
    private PlacementGhostControl _ghost = null!;
    private List<Item> _items = new();
    private readonly Dictionary<string, string> _icons = new(); // design item name -> svg path
    private Dictionary<int, Known>? _known;
    private readonly HashSet<int> _outAnnounced = new();
    private readonly HashSet<int> _countdownAnnounced = new();
    private readonly HashSet<int> _soldIds = new();
    private List<int> _shownIds = new();
    private EntityId _garrisonHolderId = EntityId.None;
    private EntityId _buildHolderId = EntityId.None;
    private Image? _mapImage;
    private ImageTexture? _mapTexture;
    private byte[]? _mapPixels;
    private Vector2I _mapRasterSize = Vector2I.Zero;
    private int _mapUploadedVersion = -1;
    private string _armedShown = "?";
    private string _sidebarModeShown = "?";
    private string _disabledShown = "?";
    private double _alertLeft;
    private bool _strikeReady;
    private bool _resultShown;
    private int _selectionShown;

    private SimWorld World => Bridge.World;
    private IEnumerable<Unit> Own => Bridge.Units.Units.Where(u => u.Faction == Player && u.Hp.Raw > 0);

    public override void _Ready()
    {
        GD.Load<GDScript>(Folder + "ui_style.gd").Call("apply_design_scale", this);
        _hud = GD.Load<PackedScene>(Folder + "hud/hud.tscn").Instantiate<CanvasLayer>();
        ReadIcons();
        _items = BuildItems(Player);
        _hud.Set("COMMANDS", new GArray(CommandList.Select(c => (Variant)new GArray { c.Name, c.Key, _icons.GetValueOrDefault(c.Icon, c.Icon) })));
        _hud.Set("BUILD_TABS", TabsFor(_items));
        AddChild(_hud);
        _hud.Call("set_faction", SideNames[Player]);
        _hud.Call("select_tab", "structures");

        var ghostLayer = new CanvasLayer { Name = "Ghost" };
        _ghost = new PlacementGhostControl { AnchorRight = 1, AnchorBottom = 1, MouseFilter = Godot.Control.MouseFilterEnum.Ignore };
        ghostLayer.AddChild(_ghost);
        AddChild(ghostLayer);
        _screens = new CanvasLayer { Name = "MatchScreens" };
        var id = _screens.GetInstanceId(); // SetScript replaces the C# wrapper
        _screens.SetScript(GD.Load<GDScript>(Folder + "match/match_screens.gd"));
        _screens = (CanvasLayer)InstanceFromId(id)!;
        AddChild(_screens);

        On(_hud, "build_requested", Callable.From<string>(Build));
        On(_hud, "build_cancelled", Callable.From<string>(name => { if (Find(name) is { IsUnit: true } unit) Bridge.CancelUnit(unit.Id); }));
        On(_hud, "command_selected", Callable.From<string>(Run));
        On(_hud, "control_group_selected", Callable.From<int>(n => Orders.RecallGroup(n - 1, Input.IsKeyPressed(Key.Shift))));
        On(_hud, "minimap_clicked", Callable.From<Vector2>(p => Bridge.Model.PanFromMinimap(p)));
        On(_hud, "minimap_ordered", Callable.From<Vector2>(p => Bridge.Model.OrderFromMinimap(p, Orders.Armed == ArmedOrder.AttackMove ? HudOrderKind.Attack : HudOrderKind.Move)));
        On(_hud, "selected_unit_pressed", Callable.From<int>(i => { if (i < _shownIds.Count) Selection.SelectAll(new[] { _shownIds[i] }); }));
        On(_hud, "garrison_slot_pressed", Callable.From<int>(pid => { if (_garrisonHolderId != EntityId.None) Bridge.UnloadPassenger(_garrisonHolderId, new EntityId(pid)); }));
        On(_hud, "unload_all_pressed", Callable.From(() => { if (_garrisonHolderId != EntityId.None) Bridge.UnloadHolder(_garrisonHolderId); }));
        On(_hud, "stance_selected", Callable.From<int>(s => Bridge.SetStance((UnitStance)s)));
        On(_hud, "spacing_selected", Callable.From<int>(s => Bridge.SetSpacing((UnitSpacing)s)));
        On(_hud, "selection_build_requested", Callable.From<string, bool, bool>(BuildFromSelection));
        On(_hud, "selection_build_cancelled", Callable.From<string, bool>(CancelFromSelection));
        On(_hud, "superweapon_pressed", Callable.From(TriggerSuperweapon));
        On(_hud, "jump_requested", Callable.From<Vector3>(pos => Bridge.Camera.JumpTo(pos)));
        On(_hud, "objectives_pressed", Callable.From(() => Say("Destroy every enemy building and every vehicle that can set up a new base")));
        On(_hud, "menu_pressed", Callable.From(MenuPressed));
        On(_hud, "repair_pressed", Callable.From(Repair));
        On(_hud, "sell_pressed", Callable.From(() => ForBuildings(HudAbility.Sell)));
        On(_hud, "power_toggle_pressed", Callable.From(() => ForBuildings(HudAbility.Power)));
        On(_screens, "resumed", Callable.From(() => Pause(false)));
        On(_screens, "restart_pressed", Callable.From(() => { GetTree().Paused = false; Bridge.Model.PlayAgain(); }));
        On(_screens, "leave_pressed", Callable.From(() => { GetTree().Paused = false; GetTree().ChangeSceneToFile(Boot.MenuScene); }));
        On(_screens, "quit_pressed", Callable.From(() => Bridge.Model.Quit()));

        Orders.Strike = Fire;
        Orders.RepairTarget = OnRepairClicked;
        Orders.SellTarget = OnSellClicked;
        Orders.PowerTarget = OnPowerClicked;
        Bridge.PlaceRefused = verdict => Say(Refusal(verdict), "danger");
        Bridge.Model.Changed += Apply;
    }

    /// <summary>The base vehicle starts selected: it is the first thing to use.</summary>
    public void Begin()
    {
        if (Own.FirstOrDefault(u => u.DeploysTo != null) is { } mcv)
        {
            Selection.SelectAll(new[] { mcv.Id.Value });
            Say("Press E to set up your base", "good");
        }
    }

    public override void _ExitTree() => Bridge.Model.Changed -= Apply;

    private static void On(GodotObject from, string signal, Callable to) => from.Connect(signal, to);

    private void Say(string text, string kind = "info", Vector3? jumpTo = null)
    {
        if (jumpTo.HasValue) _hud.Call("add_event", text, kind, jumpTo.Value);
        else _hud.Call("add_event", text, kind);
    }

    /// <summary>Public hook for Main to push a HUD event-feed banner — e.g. the multiplayer desync
    /// warning. Routes to the GDScript HUD's add_event toast.</summary>
    public void Notify(string text, string kind = "info") => Say(text, kind);

    // --- every frame ---

    public override void _Process(double delta)
    {
        _hud.Call("set_clock", (double)World.Tick / SimWorld.TicksPerSecond);
        if (Bridge.Placing != null)
        {
            var (bounds, valid) = Bridge.Ghost;
            _ghost.SetPlacement(bounds, valid, true);
        }
        else _ghost.Visible = false;
        var selected = new HashCode();
        foreach (var id in Selection.Selected) selected.Add(id);
        if (selected.ToHashCode() is var shown && shown != _selectionShown)
        {
            _selectionShown = shown;
            Bridge.Refresh();
        }
        ShowArmed();
        if (_alertLeft > 0 && (_alertLeft -= delta) <= 0) _hud.Call("set_alert", "");
    }

    private void ShowArmed()
    {
        var armed = Orders.Armed switch
        {
            ArmedOrder.Move => Move,
            ArmedOrder.AttackMove => AttackMove,
            ArmedOrder.Strike => Strike,
            _ => Orders.QueueOrders ? Queue : "",
        };
        if (armed != _armedShown)
        {
            _armedShown = armed;
            _hud.Call("set_active_command", armed);
            ShowSuperweapon();
        }
        var sidebarMode = Orders.Armed switch
        {
            ArmedOrder.Repair => "repair",
            ArmedOrder.Sell => "sell",
            ArmedOrder.Power => "power",
            _ => "",
        };
        var ownSel = SelectedOwn();
        var eligible = BuildingOrders.Eligible(ownSel, Player);
        var repairableSel = ownSel.Where(u => ProductionSystem.CanSelfRepair(u, Player) || u.Building is { SelfRepairing: true }).ToList();
        var repairTip = sidebarMode == "repair"
            ? "Repair mode active: left-click a damaged building to start/stop repairing (Right-click / Esc to cancel)"
            : ownSel.Any(RepairSystem.Switches)
                ? "Switch selected Repair Tower between repairing and shooting (R)"
                : repairableSel.Count > 0
                    ? (repairableSel.Any(u => u.Building!.SelfRepairing) ? "Stop repairing selected building" : "Repair selected building (spends credits over time)")
                    : "Repair a building (click a damaged building after pressing, or select one first)";
        var sellTip = sidebarMode == "sell"
            ? "Sell mode active: left-click a finished building to sell (Right-click / Esc to cancel)"
            : eligible.Count > 0
                ? $"Sell selected building (+{eligible.Sum(u => ProductionSystem.SellRefund(Bridge.Buildings, u)):N0} credits, Del)"
                : "Sell a building (click a building after pressing, or select one first)";
        var powerTip = sidebarMode == "power"
            ? "Power mode active: left-click a finished building to switch off/on (Right-click / Esc to cancel)"
            : eligible.Count > 0
                ? (BuildingOrders.SwitchesOn(eligible) ? "Switch selected building back on (P)" : "Switch selected building off (P)")
                : "Switch building power off/on (click a building after pressing, or select one first)";
        var sidebarKey = $"{sidebarMode}|{repairTip}|{sellTip}|{powerTip}";
        if (sidebarKey != _sidebarModeShown)
        {
            _sidebarModeShown = sidebarKey;
            _hud.Call("set_sidebar_mode", sidebarMode, sellTip, powerTip, repairTip);
        }
    }

    // --- the player's clicks ---

    private Item? Find(string name) => _items.Find(i => i.Name == name);

    private void Build(string name)
    {
        if (Find(name) is not { } item) return;
        var credits = Bridge.Econ.Credits(Player);
        if (!item.IsUnit && Bridge.Buildings.Get(item.Id).Category == "superweapon" && HasSuperweapon())
        {
            Say("You can only build one superweapon at a time", "danger");
            return;
        }
        if (credits < item.Cost) { Say($"Not enough credits for {item.Name}", "danger"); return; }
        if (!item.IsUnit) { Bridge.Model.ChooseBuilding(item.Id); return; }
        if (Builders(item).All(b => b.Building!.Queue.Count >= ProductionStore.MaxQueue)) { Say("That queue is full", "danger"); return; }
        Bridge.Model.RequestTrain(item.Id, Input.IsKeyPressed(Key.Shift) ? 5 : 1);
    }

    private void BuildFromSelection(string itemId, bool isUnit, bool shift)
    {
        var credits = Bridge.Econ.Credits(Player);
        if (isUnit)
        {
            if (_buildHolderId == EntityId.None || Bridge.Units.Find(_buildHolderId) is not { Building: { } b } holder) return;
            var p = Bridge.UnitCatalog.Get(itemId);
            if (b.Off) { Say($"{NameOf(holder)} is switched off", "danger"); return; }
            if (credits < p.Cost) { Say($"Not enough credits for {p.Name}", "danger"); return; }
            if (b.Queue.Count >= ProductionStore.MaxQueue) { Say("That queue is full", "danger"); return; }
            Bridge.TrainAt(_buildHolderId, itemId, shift ? 5 : 1);
            return;
        }
        var bp = Bridge.Buildings.Get(itemId);
        if (bp.Category == "superweapon" && HasSuperweapon())
        {
            Say("You can only build one superweapon at a time", "danger");
            return;
        }
        if (bp.Prereq != null && Own.All(u => u.Building?.Id != bp.Prereq))
        {
            Say($"Needs {Bridge.Buildings.Get(bp.Prereq).Name}", "danger");
            return;
        }
        if (credits < bp.Cost) { Say($"Not enough credits for {bp.Name}", "danger"); return; }
        Bridge.Model.ChooseBuilding(itemId);
    }

    private bool HasSuperweapon() =>
        Own.Any(u => u.Building is { } ob && Bridge.Buildings.Get(ob.Id).Category == "superweapon");

    private void TriggerSuperweapon()
    {
        if (Bridge.Placing != null) Bridge.CancelPlacing();
        var readySw = Own.FirstOrDefault(u => Rts.Sim.Superweapons.SuperweaponSystem.Ready(u, World.Tick));
        if (readySw != null)
        {
            Orders.Arm(ArmedOrder.Strike);
            Say(Orders.Armed == ArmedOrder.Strike
                ? $"{NameOf(readySw)} armed — left-click anywhere on the map to fire (Right-click or Esc to cancel)"
                : "Superweapon targeting cancelled", Orders.Armed == ArmedOrder.Strike ? "good" : "info");
            return;
        }
        var sw = Own.FirstOrDefault(u => u.Ability.IsSuperweapon);
        if (sw == null) { Say("Build a superweapon first"); return; }
        if (sw.Building is { ConstructionRemaining: > 0 } b)
        {
            var total = Math.Max(1, Bridge.Buildings.Get(b.Id).BuildTicks);
            Say($"{NameOf(sw)} is still under construction ({(int)(Done(b.ConstructionRemaining, total) * 100)}%)");
            return;
        }
        if (sw.StrikeTick > 0)
        {
            Say($"{NameOf(sw)} strike inbound!");
            return;
        }
        if (sw.Building is { Off: true })
        {
            Say($"{NameOf(sw)} is switched off — restore power to charge", "danger");
            return;
        }
        if (Bridge.Power.IsLowPower(Player))
        {
            Say($"{NameOf(sw)} charging paused — restore power ({Bridge.Power.Draw(Player)}/{Bridge.Power.Supply(Player)})", "danger");
            return;
        }
        Say($"{NameOf(sw)} charging: {FormatCountdown(sw.ChargeLeft)} remaining");
    }

    private static string FormatCountdown(int ticks)
    {
        var secs = Math.Max(0, (ticks + SimWorld.TicksPerSecond - 1) / SimWorld.TicksPerSecond);
        return $"{secs / 60}:{secs % 60:00}";
    }

    private void CancelFromSelection(string itemId, bool isUnit)
    {
        if (!isUnit || _buildHolderId == EntityId.None) return;
        Bridge.CancelAt(_buildHolderId, itemId);
    }

    private void Run(string command)
    {
        _armedShown = "?"; // the HUD lit the button itself: show what is really armed
        switch (command)
        {
            case Move: Orders.Arm(ArmedOrder.Move); break;
            case AttackMove: Orders.Arm(ArmedOrder.AttackMove); break;
            case Strike: TriggerSuperweapon(); break;
            case Queue: Orders.QueueOrders = !Orders.QueueOrders; break;
            case Stop: Orders.StopSelected(); break;
            case SameType: Orders.SelectSameType(); break;
            case Deploy: Orders.DeploySelected(); break;
            default:
                Bridge.Model.UseAbility(AbilityCommands.First(a => a.Command == command).Ability);
                break;
        }
    }

    private void MenuPressed()
    {
        if (Bridge.Placing != null) Bridge.CancelPlacing();
        else if (Orders.Armed != ArmedOrder.None) Orders.Arm(Orders.Armed);
        else if (!_resultShown) Pause(true);
    }

    private void Pause(bool on)
    {
        GetTree().Paused = on;
        _screens.Call("show_pause", on);
    }

    private List<Unit> SelectedOwn() => Selection.Selected.Select(id => Bridge.Units.Find(new EntityId(id)))
        .Where(u => u != null && u.Faction == Player).Select(u => u!).ToList();

    private void ForBuildings(HudAbility what)
    {
        if (Bridge.Placing != null) Bridge.CancelPlacing();
        var ownSel = SelectedOwn();
        var eligible = BuildingOrders.Eligible(ownSel, Player);
        if (eligible.Count > 0)
        {
            if (what == HudAbility.Sell)
            {
                Bridge.Model.UseAbility(HudAbility.Sell);
            }
            else if (what == HudAbility.Power)
            {
                var turningOn = BuildingOrders.SwitchesOn(eligible);
                var label = eligible.Count == 1 ? NameOf(eligible[0]) : $"{eligible.Count} buildings";
                Bridge.Model.UseAbility(HudAbility.Power);
                Say(turningOn ? $"{label} switched on" : $"{label} switched off");
            }
            else
            {
                Bridge.Model.UseAbility(what);
            }
            return;
        }
        if (ownSel.FirstOrDefault(u => u.Building is { ConstructionRemaining: > 0 }) is { } buildingSite)
        {
            Say($"Wait for {NameOf(buildingSite)} to finish building first");
            return;
        }
        if (what == HudAbility.Sell)
        {
            Orders.Arm(ArmedOrder.Sell);
            Say(Orders.Armed == ArmedOrder.Sell
                ? "Sell mode: click one of your finished buildings to sell (Right-click or Esc to cancel)"
                : "Sell mode cancelled");
        }
        else if (what == HudAbility.Power)
        {
            Orders.Arm(ArmedOrder.Power);
            Say(Orders.Armed == ArmedOrder.Power
                ? "Power mode: click one of your finished buildings to switch off/on (Right-click or Esc to cancel)"
                : "Power mode cancelled");
        }
    }

    private void OnSellClicked(Unit? target)
    {
        if (target == null || target.Building == null || target.Faction != Player)
        {
            Say("Click one of your own finished buildings to sell", "danger");
            return;
        }
        if (target.Building.ConstructionRemaining > 0)
        {
            Say($"Wait for {NameOf(target)} to finish building before selling");
            return;
        }
        if (target.Building.SellLeft > 0) return;
        if (!Bridge.SellBuilding(target))
            Say($"{NameOf(target)} cannot be sold", "danger");
    }

    private void OnPowerClicked(Unit? target)
    {
        if (target == null || target.Building == null || target.Faction != Player)
        {
            Say("Click one of your own finished buildings to toggle power", "danger");
            return;
        }
        if (Bridge.ToggleBuildingPower(target, out var on))
            Say(on ? $"{NameOf(target)} switched on" : $"{NameOf(target)} switched off");
        else
            Say($"{NameOf(target)} power cannot be toggled right now", "danger");
    }

    private void Repair()
    {
        if (Bridge.Placing != null) Bridge.CancelPlacing();
        var ownSel = SelectedOwn();
        if (ownSel.Any(RepairSystem.Switches))
        {
            Bridge.Model.UseAbility(HudAbility.RepairMode);
            var turningOn = ownSel.Where(RepairSystem.Switches).Any(u => !u.Repairing);
            Say(turningOn ? "Repair Tower switched to repairing" : "Repair Tower switched to weapons");
            return;
        }
        var repairable = ownSel.Where(u => ProductionSystem.CanSelfRepair(u, Player) || u.Building is { SelfRepairing: true }).ToList();
        if (repairable.Count > 0)
        {
            var start = repairable.Any(u => !u.Building!.SelfRepairing);
            foreach (var b in repairable)
            {
                if (b.Building!.SelfRepairing != start)
                    Bridge.ToggleBuildingRepair(b, out _);
            }
            var label = repairable.Count == 1 ? NameOf(repairable[0]) : $"{repairable.Count} buildings";
            Say(start ? $"Repairing {label}..." : $"Stopped repairing {label}", start ? "good" : "info");
            return;
        }
        Orders.Arm(ArmedOrder.Repair);
        Say(Orders.Armed == ArmedOrder.Repair
            ? "Repair mode: click one of your damaged buildings to repair (Right-click or Esc to cancel)"
            : "Repair mode cancelled");
    }

    private void OnRepairClicked(Unit? target)
    {
        if (target == null || target.Building == null || target.Faction != Player)
        {
            Say("Click one of your own damaged buildings to repair", "danger");
            return;
        }
        if (target.Building.ConstructionRemaining > 0)
        {
            Say($"Wait for {NameOf(target)} to finish building first");
            return;
        }
        if (target.Hp >= target.MaxHp && !target.Building.SelfRepairing)
        {
            Say($"{NameOf(target)} is already at full health");
            return;
        }
        if (Bridge.ToggleBuildingRepair(target, out var repairing))
            Say(repairing ? $"Repairing {NameOf(target)}..." : $"Stopped repairing {NameOf(target)}", repairing ? "good" : "info");
        else
            Say($"{NameOf(target)} cannot be repaired right now", "danger");
    }

    private static string Refusal(ProductionSystem.PlaceVerdict verdict) => verdict switch
    {
        ProductionSystem.PlaceVerdict.Radius => "Too far from your base",
        ProductionSystem.PlaceVerdict.Credits => "Not enough credits",
        ProductionSystem.PlaceVerdict.Water => "This has to stand on water",
        ProductionSystem.PlaceVerdict.Shore => "This has to touch the shore",
        ProductionSystem.PlaceVerdict.Occupied => "Units are in the way",
        ProductionSystem.PlaceVerdict.Prereq => "You no longer have the building it needs",
        ProductionSystem.PlaceVerdict.Limit => "You can only build one superweapon at a time",
        _ => "Can't build here",
    };

    // --- twice a second: state from the bridge's snapshot ---

    private void Apply(HudSnapshot data)
    {
        _hud.Call("set_credits", data.Credits);
        _hud.Call("set_power", data.PowerDraw, data.PowerSupply);
        var low = data.PowerDraw > data.PowerSupply;
        _hud.Call("set_status", low ? "Low power" : "Radar online", !low);
        ShowItems();
        ShowAbilities(data);
        ShowSuperweapon();
        ShowCountdowns();
        ShowSelection();
        for (var g = 0; g < SelectionController.ControlGroupCount; g++)
            _hud.Call("set_control_group", g + 1, Selection.GetGroup(g).Count(id => Bridge.Units.Find(new EntityId(id)) != null));
        ShowMap(data);
        TellWhatChanged();
        if (data.ResultVisible && !_resultShown)
        {
            _resultShown = true;
            var won = data.ResultTitle == "VICTORY";
            _screens.Call("show_result", data.ResultTitle, $"{data.MatchDuration}\n{data.LossSummary}", new Color(won ? "#4CC38A" : "#FF6B61"));
        }
    }

    private IEnumerable<Unit> Builders(Item unit) => Own.Where(u => u.Building is { Working: true } b && Bridge.UnitCatalog.Builds(b.Id, unit.Id));

    private void ShowCountdowns()
    {
        var entries = new GArray();
        var active = new HashSet<int>();
        foreach (var (faction, deadline) in Bridge.Match.YardDeadlines)
        {
            var left = Math.Max(0, deadline - World.Tick);
            active.Add(faction);
            var isOwn = faction == Player;
            if (_countdownAnnounced.Add(faction))
            {
                Say(isOwn
                    ? "Warning: no Construction Yard or MCV factory! 5:00 until defeat"
                    : $"{SideNames[faction]} lost their base builder — 5:00 elimination countdown started",
                    isOwn ? "danger" : "good");
            }
            entries.Add(new GDict
            {
                ["label"] = isOwn
                    ? "NO CONSTRUCTION YARD · DEFEAT COUNTDOWN"
                    : $"{SideNames[faction].ToUpperInvariant()} · NO BASE BUILDER",
                ["subtext"] = isOwn
                    ? "Capture a Construction Yard or Vehicle Factory before time runs out"
                    : "All remaining forces eliminated when timer hits 0:00",
                ["time"] = FormatCountdown(left),
                ["own"] = isOwn,
            });
        }
        foreach (var prev in _countdownAnnounced.ToList())
        {
            if (active.Contains(prev)) continue;
            _countdownAnnounced.Remove(prev);
            if (Bridge.Match.OutAt(prev) < 0 && !Bridge.Match.Over)
            {
                Say(prev == Player
                    ? "Construction capability restored — defeat countdown cancelled"
                    : $"{SideNames[prev]} restored base construction capability",
                    prev == Player ? "good" : "info");
            }
        }
        _hud.Call("set_countdowns", entries);
    }

    private void ShowSuperweapon()
    {
        var sw = Own.FirstOrDefault(u => Rts.Sim.Superweapons.SuperweaponSystem.Ready(u, World.Tick))
            ?? Own.FirstOrDefault(u => u.Ability.IsSuperweapon);
        if (sw == null || sw.Building is not { } b)
        {
            _hud.Call("set_superweapon", new GDict());
            return;
        }
        var name = NameOf(sw);
        var ready = Rts.Sim.Superweapons.SuperweaponSystem.Ready(sw, World.Tick);
        var armed = ready && Orders.Armed == ArmedOrder.Strike;
        string status;
        string buttonText;
        string state;
        double progress;
        if (b.ConstructionRemaining > 0)
        {
            var total = Math.Max(1, Bridge.Buildings.Get(b.Id).BuildTicks);
            progress = Done(b.ConstructionRemaining, total);
            status = $"BUILDING {(int)(progress * 100)}%";
            buttonText = "Under construction";
            state = "charging";
        }
        else if (sw.StrikeTick > 0)
        {
            progress = 1.0;
            var left = Math.Max(0, sw.StrikeTick - World.Tick);
            status = $"STRIKE IN {FormatCountdown(left)}";
            buttonText = "Strike inbound!";
            state = "danger";
        }
        else if (ready)
        {
            progress = 1.0;
            status = armed ? "TARGETING" : "READY";
            buttonText = armed ? "CLICK TARGET ON MAP (ESC)" : "FIRE SUPERWEAPON (G)";
            state = armed ? "armed" : "ready";
        }
        else if (b.Off || Bridge.Power.IsLowPower(Player) || sw.IsSabotaged(World.Tick))
        {
            var total = Math.Max(1, sw.Ability.ChargeTicks);
            progress = Done(sw.ChargeLeft, total);
            status = b.Off ? "SWITCHED OFF" : "PAUSED · LOW POWER";
            buttonText = $"Paused ({FormatCountdown(sw.ChargeLeft)})";
            state = "danger";
        }
        else
        {
            var total = Math.Max(1, sw.Ability.ChargeTicks);
            progress = Done(sw.ChargeLeft, total);
            status = FormatCountdown(sw.ChargeLeft);
            buttonText = $"Charging · {FormatCountdown(sw.ChargeLeft)}";
            state = "charging";
        }
        _hud.Call("set_superweapon", new GDict
        {
            ["name"] = name,
            ["status"] = status,
            ["button"] = buttonText,
            ["state"] = state,
            ["progress"] = progress,
            ["ready"] = ready,
        });
    }

    private void ShowItems()
    {
        var states = new GDict();
        var hasSw = HasSuperweapon();
        foreach (var item in _items)
        {
            var count = 0;
            var progress = -1.0;
            foreach (var u in Own)
            {
                if (u.Building is not { } b) continue;
                if (!item.IsUnit)
                {
                    if (b.Id != item.Id || b.ConstructionRemaining <= 0) continue;
                    count++;
                    progress = Math.Max(progress, Done(b.ConstructionRemaining, item.Ticks));
                }
                else if (b.Queue.Count > 0)
                {
                    count += b.Queue.Count(q => q == item.Id);
                    if (b.Queue[0] == item.Id) progress = Math.Max(progress, Done(b.QueueHeadRemaining, item.Ticks));
                }
            }
            var limitLocked = !item.IsUnit && hasSw && Bridge.Buildings.Get(item.Id).Category == "superweapon";
            var prereqLocked = item.IsUnit ? !Builders(item).Any() : item.Needs != null && Own.All(u => u.Building?.Id != item.Needs);
            states[item.Name] = new GDict
            {
                ["lock"] = limitLocked ? "Limit 1" : prereqLocked ? $"Needs {Bridge.Buildings.Get(item.Needs!).Name}" : "",
                ["count"] = count,
                ["progress"] = progress,
                ["cost"] = item.Cost,
                ["seconds"] = item.Ticks / SimWorld.TicksPerSecond,
                ["note"] = item.Note,
            };
        }
        _hud.Call("set_items", states);
    }

    private static double Done(int left, int total) => 1.0 - Math.Clamp((double)left / Math.Max(1, total), 0, 1);

    private void ShowAbilities(HudSnapshot data)
    {
        var off = AbilityCommands.Where(a => data.Abilities.FirstOrDefault(s => s.Ability == a.Ability) is not { Available: true })
            .Select(a => a.Command).ToList();
        if (!SelectedOwn().Any(u => u.Building == null)) off.AddRange(new[] { Move, Stop, AttackMove, SameType });
        var key = string.Join(",", off);
        if (key != _disabledShown)
        {
            _disabledShown = key;
            _hud.Call("set_disabled_commands", new GArray(off.Select(o => (Variant)o)));
        }
        var ready = !off.Contains(Strike);
        if (ready && !_strikeReady) Say("Superweapon ready. Press G, then click the target", "good");
        _strikeReady = ready;
    }

    private void ShowSelection()
    {
        var units = Selection.Selected.Select(id => Bridge.Units.Find(new EntityId(id)))
            .Where(u => u != null && u.Hp.Raw > 0 && u.Inside == EntityId.None)
            .Select(u => u!).OrderBy(u => u.TypeId, StringComparer.Ordinal).ThenBy(u => u.Id.Value).ToList();
        _shownIds = units.Select(u => u.Id.Value).ToList();
        if (units.Count == 0)
        {
            _garrisonHolderId = EntityId.None;
            _buildHolderId = EntityId.None;
            _hud.Call("clear_selection");
            return;
        }
        var lead = units.GroupBy(u => u.TypeId).MaxBy(g => g.Count())!.First();
        var types = units.Select(u => u.TypeId).Distinct().Count();
        var repairingSel = lead.Faction == Player && lead.Building is { SelfRepairing: true };
        var info = new GDict
        {
            ["name"] = types == 1 ? NameOf(lead) : $"{NameOf(lead)} + {types - 1} more",
            ["kind"] = types == 1 ? (repairingSel ? $"{KindOf(lead)} · REPAIRING" : KindOf(lead)) : "Mixed group",
            ["healths"] = new GArray(units.Select(u => (Variant)Math.Clamp(100.0 * u.Hp.ToDouble() / Math.Max(1, u.MaxHp.ToDouble()), 0, 100))),
            ["icon"] = IconOf(lead),
            ["note"] = lead.Faction == Player ? (repairingSel ? "REPAIRING" : "") : lead.Faction < 0 ? "Neutral" : SideNames[lead.Faction],
            ["stats"] = new GDict
            {
                ["Armour"] = ArmourName(lead.Armor),
                ["Damage"] = lead.Damage.Raw > 0 ? DamageName(lead.DamageType) : "Unarmed",
                ["Strong vs"] = StrongAgainst(lead),
                ["Weak vs"] = WeakTo(lead.Armor),
            },
            ["rank"] = 0,
        };
        if (units.Count == 1 && lead.Faction == Player && lead.Ability.Holds
            && lead.Building is not { ConstructionRemaining: > 0 })
        {
            _garrisonHolderId = lead.Id;
            var passengers = Rts.Sim.Transport.TransportSystem.Passengers(lead, Bridge.Units);
            var used = Rts.Sim.Transport.TransportSystem.Used(lead, Bridge.Units);
            var list = new GArray();
            foreach (var p in passengers)
            {
                list.Add(new GDict
                {
                    ["id"] = p.Id.Value,
                    ["name"] = NameOf(p),
                    ["icon"] = IconOf(p),
                    ["hp"] = Math.Clamp(100.0 * p.Hp.ToDouble() / Math.Max(1, p.MaxHp.ToDouble()), 0, 100),
                    ["slots"] = Rts.Sim.Transport.TransportSystem.Slots(p),
                });
            }
            info["garrison"] = new GDict
            {
                ["holder_id"] = lead.Id.Value,
                ["title"] = lead.Ability.Tunnel ? "TUNNEL NETWORK" : lead.Ability.Garrison ? "GARRISON" : "CARGO",
                ["capacity"] = lead.Ability.Capacity,
                ["used"] = used,
                ["hint"] = lead.Ability.Carries == "ground"
                    ? "Click a slot to unload · Right-click with units to load"
                    : "Click a slot to unload · Right-click with infantry to load",
                ["passengers"] = list,
            };
        }
        else
        {
            _garrisonHolderId = EntityId.None;
        }
        if (units.Count == 1 && lead.Faction == Player && !lead.Ability.Holds
            && lead.Building is { ConstructionRemaining: 0, SellLeft: 0 } lb)
        {
            var buildPanel = BuildSelectionProduction(lead, lb);
            if (buildPanel != null)
            {
                _buildHolderId = lead.Id;
                info["buildables"] = buildPanel;
            }
            else _buildHolderId = EntityId.None;
        }
        else
        {
            _buildHolderId = EntityId.None;
        }
        var ownMobile = units.Where(u => u.Faction == Player && u.Building == null).ToList();
        if (ownMobile.Count > 0)
        {
            var firstStance = ownMobile[0].Stance;
            var stance = ownMobile.All(u => u.Stance == firstStance) ? (int)firstStance : -1;
            var firstSpacing = ownMobile[0].Spacing;
            var spacing = ownMobile.All(u => u.Spacing == firstSpacing) ? (int)firstSpacing : -1;
            info["tactics"] = new GDict
            {
                ["stance"] = stance,
                ["spacing"] = spacing,
            };
        }
        _hud.Call("set_selection", info);
    }

    private GDict? BuildSelectionProduction(Unit building, BuildingState b)
    {
        var credits = Bridge.Econ.Credits(Player);
        var items = new GArray();

        // 1. Unit-producing buildings (Barracks, Conscription Hall, War Factory, Shipyard, Helipad, Refinery, etc.)
        var trainable = Bridge.UnitCatalog.All
            .Where(u => u.Cost > 0 && Bridge.UnitCatalog.Builds(b.Id, u.Id))
            .OrderBy(u => u.Cost)
            .ThenBy(u => u.Name, StringComparer.Ordinal)
            .ToList();
        if (trainable.Count > 0)
        {
            foreach (var u in trainable)
            {
                var queued = b.Queue.Count(q => q == u.Id);
                var progress = b.Queue.Count > 0 && b.Queue[0] == u.Id
                    ? Done(b.QueueHeadRemaining, u.BuildTicks)
                    : -1.0;
                items.Add(new GDict
                {
                    ["id"] = u.Id,
                    ["name"] = u.Name.Length > 0 ? u.Name : u.Id,
                    ["icon"] = UnitIcon(u),
                    ["cost"] = u.Cost,
                    ["seconds"] = u.BuildTicks / SimWorld.TicksPerSecond,
                    ["note"] = u.Description,
                    ["is_unit"] = true,
                    ["count"] = queued,
                    ["progress"] = progress,
                    ["lock"] = b.Off ? "Switched off" : "",
                    ["affordable"] = credits >= u.Cost,
                });
            }
            return new GDict
            {
                ["holder_id"] = building.Id.Value,
                ["title"] = "BUILD UNITS",
                ["status"] = b.Off ? "Powered off" : b.Queue.Count > 0 ? $"{b.Queue.Count} in queue" : "Ready",
                ["hint"] = "LMB: train · Shift+LMB: ×5 · RMB: cancel",
                ["items"] = items,
            };
        }

        // 2. Construction Yard (all faction structures & defenses) or Tech buildings (structures they unlock)
        var bpSelf = Bridge.Buildings.Get(b.Id);
        var constructible = bpSelf.Category == "construction-yard"
            ? Bridge.Buildings.All.Where(x => x.Faction == bpSelf.Faction && x.Category != "construction-yard")
                .OrderBy(x => x.Category == "defense" ? 1 : 0).ThenBy(x => x.Cost).ThenBy(x => x.Name, StringComparer.Ordinal).ToList()
            : Bridge.Buildings.All.Where(x => x.Prereq == b.Id)
                .OrderBy(x => x.Cost).ThenBy(x => x.Name, StringComparer.Ordinal).ToList();
        if (constructible.Count == 0) return null;

        var activeBuilds = 0;
        foreach (var bp in constructible)
        {
            var count = 0;
            var progress = -1.0;
            foreach (var u in Own)
            {
                if (u.Building is not { } ob || ob.Id != bp.Id || ob.ConstructionRemaining <= 0) continue;
                count++;
                activeBuilds++;
                progress = Math.Max(progress, Done(ob.ConstructionRemaining, bp.BuildTicks));
            }
            var limitLocked = bp.Category == "superweapon" && HasSuperweapon();
            var locked = bp.Prereq != null && Own.All(u => u.Building?.Id != bp.Prereq);
            items.Add(new GDict
            {
                ["id"] = bp.Id,
                ["name"] = bp.Name.Length > 0 ? bp.Name : bp.Id,
                ["icon"] = BuildingIcon(bp),
                ["cost"] = bp.Cost,
                ["seconds"] = bp.BuildTicks / SimWorld.TicksPerSecond,
                ["note"] = bp.Description,
                ["is_unit"] = false,
                ["count"] = count,
                ["progress"] = progress,
                ["lock"] = limitLocked ? "Limit 1" : locked ? $"Needs {Bridge.Buildings.Get(bp.Prereq!).Name}" : "",
                ["affordable"] = credits >= bp.Cost,
            });
        }
        var isYard = bpSelf.Category == "construction-yard";
        return new GDict
        {
            ["holder_id"] = building.Id.Value,
            ["title"] = isYard ? "CONSTRUCT" : "UNLOCKED STRUCTURES",
            ["status"] = activeBuilds > 0 ? $"{activeBuilds} building" : $"{constructible.Count} available",
            ["hint"] = "LMB: select structure, then click map to place",
            ["items"] = items,
        };
    }

    /// <summary>The ground, as far as the player has explored it, with a border so the map keeps its shape.</summary>
    private void ShowMap(HudSnapshot data)
    {
        var grid = data.CellGrid;
        if (grid.X > 0 && grid.Y > 0)
        {
            var width = Math.Max(grid.X, (int)Math.Round(grid.Y * 352.0 / 274.0)); // the panel's shape
            var left = (width - grid.X) / 2;
            var hasRaster = data.MinimapRgba != null && data.MinimapRgba.Length == grid.X * grid.Y * 4;
            var sizeChanged = _mapImage == null || _mapRasterSize.X != width || _mapRasterSize.Y != grid.Y;
            if (sizeChanged || !hasRaster || _mapUploadedVersion != data.MinimapVersion)
            {
                var needed = width * grid.Y * 3;
                if (_mapPixels == null || _mapPixels.Length != needed)
                {
                    _mapPixels = new byte[needed];
                    var unseen = new Color(0.03f, 0.05f, 0.08f);
                    for (var i = 0; i < _mapPixels.Length; i += 3) Paint(_mapPixels, i, unseen);
                }
                if (hasRaster)
                {
                    var rgba = data.MinimapRgba!;
                    for (var gy = 0; gy < grid.Y; gy++)
                    {
                        var srcRow = gy * grid.X * 4;
                        var dstRow = (gy * width + left) * 3;
                        for (var gx = 0; gx < grid.X; gx++)
                        {
                            var s = srcRow + gx * 4;
                            var d = dstRow + gx * 3;
                            _mapPixels[d] = rgba[s];
                            _mapPixels[d + 1] = rgba[s + 1];
                            _mapPixels[d + 2] = rgba[s + 2];
                        }
                    }
                    _mapUploadedVersion = data.MinimapVersion;
                }
                else
                {
                    var unseen = new Color(0.03f, 0.05f, 0.08f);
                    for (var i = 0; i < _mapPixels.Length; i += 3) Paint(_mapPixels, i, unseen);
                    foreach (var cell in data.MapCells)
                        Paint(_mapPixels, (cell.Cell.Y * width + cell.Cell.X + left) * 3, (cell.Ore ? new Color(0.85f, 0.66f, 0.25f) : cell.TerrainColor).Lerp(unseen, cell.FogAlpha * 0.7f));
                }

                if (sizeChanged)
                {
                    _mapRasterSize = new Vector2I(width, grid.Y);
                    _mapImage = Image.CreateFromData(width, grid.Y, false, Image.Format.Rgb8, _mapPixels);
                    _mapTexture = ImageTexture.CreateFromImage(_mapImage);
                    _hud.Call("set_minimap_live", _mapTexture, new Rect2((float)left / width, 0, (float)grid.X / width, 1));
                }
                else
                {
                    _mapImage!.SetData(width, grid.Y, false, Image.Format.Rgb8, _mapPixels);
                    _mapTexture!.Update(_mapImage);
                }
            }
        }

        var size = new Vector2(data.MapSize.X, data.MapSize.Y);
        Vector2 At(Unit u) => new Vector2((float)u.Position.X.ToDouble(), (float)u.Position.Y.ToDouble()) / size;
        var own = new GArray();
        var enemies = new GArray();
        var enemyBases = new GArray();
        var map = new GDict { ["own_units"] = own, ["enemy_units"] = enemies, ["enemy_bases"] = enemyBases, ["camera"] = new Rect2(data.CameraBounds.Position / size, data.CameraBounds.Size / size) };
        foreach (var u in Bridge.Units.Units)
        {
            if (u.Hp.Raw <= 0 || u.Faction < 0 || u.Inside != EntityId.None) continue;
            var yard = u.Building != null && Bridge.Buildings.Get(u.Building.Id).Category == "construction-yard";
            if (u.Faction == Player)
            {
                if (yard) map["own_base"] = At(u); else own.Add(At(u));
            }
            else if (Bridge.Visibility?.IsUnitVisible(u, World.Tick) ?? true) (yard ? enemyBases : enemies).Add(At(u));
        }
        _hud.Call("set_minimap", map);
    }

    private static void Paint(byte[] pixels, int at, Color c) => (pixels[at], pixels[at + 1], pixels[at + 2]) = ((byte)c.R8, (byte)c.G8, (byte)c.B8);

    /// <summary>The event list: what was finished, lost or captured since the last look.</summary>
    private void TellWhatChanged()
    {
        var now = Own.Where(u => u.CarrierId == EntityId.None)
            .ToDictionary(u => u.Id.Value, u => new Known(NameOf(u), u.Building != null, u.Building is not { ConstructionRemaining: > 0 }, u.Building is { SellLeft: > 0 }));
        if (_known != null)
        {
            foreach (var (id, k) in now)
            {
                var before = _known.TryGetValue(id, out var b);
                if (k.IsBuilding && k.Done && before && !b.Done) Say($"{k.Name} built", "good");
                else if (!before && k.Done) Say(k.IsBuilding ? $"{k.Name} captured" : $"{k.Name} ready", "good");
            }
            foreach (var (id, k) in _known)
                if (k.IsBuilding && !now.ContainsKey(id) && !_soldIds.Remove(id))
                    Say(k.Selling ? $"{k.Name} sold" : $"{k.Name} lost", k.Selling ? "info" : "danger");
        }
        _known = now;
        foreach (var f in Bridge.Match.Factions)
            if (f != Player && Bridge.Match.OutAt(f) >= 0 && _outAnnounced.Add(f)) Say($"{SideNames[f]} is out of the match", "good");
    }

    /// <summary>Called once a sim step with what the player may notice.</summary>
    public void OnSimEvents(IReadOnlyList<SimEvent> events)
    {
        foreach (var e in events)
        {
            if (e.Kind == SimEventKind.Sold && e.Faction == Player)
            {
                _soldIds.Add(e.Subject.Value);
                var label = _known != null && _known.TryGetValue(e.Subject.Value, out var soldKnown) ? soldKnown.Name : "Building";
                Say($"{label} sold (+{e.Amount.ToIntFloor():N0} credits)", "good");
                Bridge.Refresh();
                continue;
            }
            if (e.Kind == SimEventKind.SuperweaponFired)
            {
                var delaySecs = Math.Max(1, (int)Math.Ceiling(e.Amount.ToDouble() / SimWorld.TicksPerSecond));
                var sw = Bridge.Units.Find(e.Subject);
                Vector3? strikePos = sw != null ? UnitRenderer.ToWorld(sw.StrikeAt.X, sw.StrikeAt.Y) : null;
                if (e.Faction == Player)
                {
                    Say($"{(sw != null ? NameOf(sw) : "Superweapon")} fired! Impact in {delaySecs}s", "good", strikePos);
                }
                else
                {
                    var attacker = e.Faction >= 0 && e.Faction < SideNames.Length ? SideNames[e.Faction] : "Enemy";
                    var alertText = $"{attacker} superweapon launch detected! ({delaySecs}s)";
                    if (strikePos.HasValue) _hud.Call("set_alert", alertText, strikePos.Value);
                    else _hud.Call("set_alert", alertText);
                    _alertLeft = Math.Max(8, delaySecs + 2);
                    Say($"Warning: {attacker} superweapon incoming! ({delaySecs}s)", "danger", strikePos);
                }
                Bridge.Refresh();
                continue;
            }
            if (e.Kind != SimEventKind.Shot || Bridge.Units.Find(e.Target) is not { } hit || hit.Faction != Player) continue;
            if (Bridge.Units.Find(e.Subject)?.Faction == Player) continue;
            var text = hit.Building != null ? "Your base is under attack" : "Your units are under attack";
            if (_alertLeft > 0 && hit.Building == null) { _alertLeft = 5; continue; }
            _hud.Call("set_alert", text, UnitRenderer.ToWorld(hit.Position.X, hit.Position.Y));
            _alertLeft = 5;
        }
    }

    // --- the build menu, from the catalogs ---

    private List<Item> BuildItems(int faction)
    {
        var items = new List<Item>();
        foreach (var b in Bridge.Buildings.All.Where(b => b.Faction == faction && b.Category != "construction-yard").OrderBy(b => b.Cost))
            items.Add(new(b.Id, b.Name, b.Category == "defense" ? "defence" : "structures", BuildingIcon(b), b.Cost, b.BuildTicks, b.Description, false, b.Prereq));
        foreach (var u in Bridge.UnitCatalog.All.Where(u => u.Faction == faction && u.Cost > 0).OrderBy(u => u.Cost))
            items.Add(new(u.Id, u.Name, TabOf(u.Armor), UnitIcon(u), u.Cost, u.BuildTicks, u.Description, true, u.BuiltFrom));
        return items;
    }

    private static readonly (string Id, string Title)[] Tabs =
    {
        ("structures", "Structures"), ("defence", "Defence"), ("infantry", "Infantry"), ("vehicles", "Vehicles"), ("aircraft", "Aircraft"), ("naval", "Naval"),
    };

    private static GArray TabsFor(List<Item> items) => new(Tabs.Select(t => (Variant)new GArray
    {
        t.Id, t.Title, new GArray(items.Where(i => i.Tab == t.Id).Select(i => (Variant)new GArray { i.Name, i.Icon, "" })),
    }));

    private static string TabOf(ArmorClass armour) => armour switch
    {
        ArmorClass.Infantry => "infantry",
        ArmorClass.Air => "aircraft",
        ArmorClass.LightNaval or ArmorClass.HeavyNaval or ArmorClass.Submerged => "naval",
        _ => "vehicles",
    };

    /// <summary>The design's own icons, by the name it gave them.</summary>
    private void ReadIcons()
    {
        foreach (var tab in _hud.Get("BUILD_TABS").AsGodotArray())
            foreach (var item in tab.AsGodotArray()[2].AsGodotArray())
                _icons[item.AsGodotArray()[0].AsString()] = item.AsGodotArray()[1].AsString();
        foreach (var command in _hud.Get("COMMANDS").AsGodotArray())
            _icons[command.AsGodotArray()[0].AsString()] = command.AsGodotArray()[2].AsString();
    }

    private string Icon(string designName) => _icons.GetValueOrDefault(designName, designName);

    private string BuildingIcon(BuildingCatalog.PlacementParams b) => Icon(b.Category switch
    {
        "construction-yard" => "Command Centre",
        "power" => "Power Plant",
        "economy" => "Refinery",
        "air" => "Airfield",
        "naval" => "Shipyard",
        "superweapon" => "Force fire",
        "logistics" => "Gate",
        "offshore" => "rig",
        "recon" => "Radar",
        "tech" => b.Cost >= 2000 ? "Tech Centre" : "Radar",
        "production" => Bridge.UnitCatalog.All.Any(u => u.Armor == ArmorClass.Infantry && u.BuiltFrom == b.Id) ? "Barracks" : "War Factory",
        _ => b.RequiresShore ? "Coastal Gun"
            : b.Ability is { Holds: true } || b.Gun is { DamageType: DamageType.SmallArms } ? "MG Nest"
            : b.Gun is { Targets: TargetMask.Air } ? "AA Battery" : "Anti-Tank Gun",
    });

    private string UnitIcon(UnitCatalog.SpawnParams u)
    {
        var can = u.Ability ?? Abilities.None;
        var repairs = u.RepairsStructures || can.HealRadius.Raw > 0;
        return Icon(TabOf(u.Armor) switch
        {
            "infantry" => u.Engineer ? "Engineer" : repairs ? "Medic" : can.Stealth ? "Sniper" : u.Cost >= 1000 ? "Commando"
                : u.DamageType == DamageType.Missile ? "Rocket Team" : "Rifle Squad",
            "aircraft" => can.Holds ? "Transport" : u.Damage.Raw == 0 ? "Scout Drone" : u.Targets == TargetMask.Air ? "Fighter" : u.Cost >= 1250 ? "Bomber" : "Gunship",
            "naval" => u.Armor == ArmorClass.Submerged ? "Submarine" : can.IsCarrier ? "Carrier" : can.Holds ? "Sea Transport"
                : u.Domain == MoveDomain.Hover ? "Amphibious Walker" : u.Armor == ArmorClass.LightNaval ? "Patrol Boat" : "Destroyer",
            _ => u.DeploysTo != null ? "Command Centre" : u.Harvest ? "credits" : repairs ? "Engineer" : can.Holds ? "APC" : u.Cost >= 2000 ? "Superheavy"
                : u.Targets == TargetMask.Air ? "AA Track" : u.DamageType == DamageType.Explosive ? "Artillery"
                : u.Armor == ArmorClass.Heavy ? "Main Battle Tank" : "Scout Buggy",
        });
    }

    // --- names ---

    private string NameOf(Unit u) => u.Building is { } b ? Bridge.Buildings.Get(b.Id).Name : u.TypeId is { } id ? Bridge.UnitCatalog.Get(id).Name : "Unit";

    private string IconOf(Unit u) => u.Building is { } b ? BuildingIcon(Bridge.Buildings.Get(b.Id)) : u.TypeId is { } id ? UnitIcon(Bridge.UnitCatalog.Get(id)) : "tank_small";

    private static string KindOf(Unit u) => u.Building != null ? "Building" : TabOf(u.Armor) switch
    {
        "infantry" => "Infantry",
        "aircraft" => "Aircraft",
        "naval" => "Ship",
        _ => "Vehicle",
    };

    private static string ArmourName(ArmorClass a) => a switch
    {
        ArmorClass.LightNaval => "Light ship",
        ArmorClass.HeavyNaval => "Heavy ship",
        ArmorClass.Air => "Aircraft",
        _ => a.ToString(),
    };

    private static string DamageName(DamageType d) => d switch
    {
        DamageType.SmallArms => "Small arms",
        DamageType.Ap => "Tank shells",
        DamageType.Explosive => "Explosives",
        DamageType.Missile => "Missiles",
        DamageType.NavalGun => "Naval guns",
        DamageType.Torpedo => "Torpedoes",
        DamageType.Autocannon => "Autocannon",
        _ => d.ToString(),
    };

    private static readonly Fix64 Strong = Fix64.Ratio(5, 4);

    /// <summary>The two armours this weapon hurts most (a quarter more than usual at least), of those it can aim at.</summary>
    private static string StrongAgainst(Unit u)
    {
        if (u.Damage.Raw <= 0) return "–";
        var best = Enum.GetValues<ArmorClass>()
            .Where(a => (u.Targets & (a switch { ArmorClass.Air => TargetMask.Air, ArmorClass.LightNaval or ArmorClass.HeavyNaval or ArmorClass.Submerged => TargetMask.Sea, _ => TargetMask.Ground })) != 0)
            .Where(a => DamageMatrix.Get(u.DamageType, a) >= Strong)
            .OrderByDescending(a => DamageMatrix.Get(u.DamageType, a)).Take(2).Select(ArmourName).ToList();
        return best.Count == 0 ? "–" : string.Join(", ", best);
    }

    private static string WeakTo(ArmorClass armour)
    {
        var worst = Enum.GetValues<DamageType>().Where(d => DamageMatrix.Get(d, armour) >= Strong)
            .OrderByDescending(d => DamageMatrix.Get(d, armour)).Take(2).Select(DamageName).ToList();
        return worst.Count == 0 ? "–" : string.Join(", ", worst);
    }

    /// <summary>For the smoke test: null when every side has a full build menu with names that tell its items apart.</summary>
    public string? SelfCheck()
    {
        for (var f = 0; f < SideNames.Length; f++)
        {
            var items = BuildItems(f);
            foreach (var (id, _) in Tabs)
                if (items.All(i => i.Tab != id)) return $"{SideNames[f]} has nothing to build under {id}";
            if (items.GroupBy(i => i.Name).FirstOrDefault(g => g.Count() > 1) is { } twice) return $"{SideNames[f]} has two items called {twice.Key}";
        }
        var tiles = _hud.Get("_item_grid").As<Node>()?.GetChildCount() ?? 0;
        return tiles == _items.Count(i => i.Tab == "structures") ? null : $"the build menu shows {tiles} tiles";
    }
}
