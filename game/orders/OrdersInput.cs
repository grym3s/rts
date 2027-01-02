using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Rts.Sim.Core;
using Rts.Sim.World;

namespace Rts.Game;

/// <summary>An order waiting for a left click on the ground or a building.</summary>
public enum ArmedOrder { None, Move, AttackMove, Strike, Repair, Sell, Power }

/// <summary>Mouse/keyboard intent for the 3D battlefield. Emits Commands only; never changes sim state.
/// Right-click builds the context order (move / attack / attack-move / harvest / capture / repair /
/// load / rally / bridge) via the pure <see cref="OrderIntent"/> mapping; F arms attack-move mode,
/// X stops, E deploys MCVs, 1-6 recall groups (double-tap focuses the camera), Ctrl+A selects all
/// movable units. Every issued order shows a 1-frame acknowledgement ping (see <see cref="OrderFeedback"/>).</summary>
public partial class OrdersInput : Node
{
    public required Func<IReadOnlyCollection<int>> SelectedIds;
    public required SelectionController Selection;
    public required UnitStore Units;
    public required RtsCamera Camera;
    public required Action<Command> Emit;
    public required Func<int> CurrentTick;
    public required Func<int, bool> EnemiesOf;
    public int Faction { get; set; } = 0;

    /// <summary>Optional world lookups (null = that order kind is inert on this map).</summary>
    public Func<FixVec2, int?>? VeinAt;    // resource vein id under a world point
    public Func<FixVec2, int?>? BridgeAt;  // bridge/causeway id under a world point
    public Func<int, bool>? BridgeNeedsRepair; // true when bridge id is damaged or broken
    public GameMap? Map;                   // optional terrain map for hover/naval elevation picking

    private Vector2 _dragStart;
    private bool _dragging;
    private bool _pressed;
    /// <summary>The order the next left click gives, set by a key or a HUD button.</summary>
    public ArmedOrder Armed { get; private set; }
    /// <summary>Every order joins the end of the queue, as with Shift held.</summary>
    public bool QueueOrders { get; set; }
    /// <summary>What a click does while a superweapon strike, repair mode, sell mode, or power mode is armed.</summary>
    public Action<Vector3>? Strike;
    public Action<Unit?>? RepairTarget;
    public Action<Unit?>? SellTarget;
    public Action<Unit?>? PowerTarget;
    private OrderFeedback? _feedback;
    public Action<Vector2, Vector2>? DragBoxChanged; // screen-space rectangle for the HUD overlay

    public override void _Ready()
    {
        var hud = new CanvasLayer { Name = "OrderFeedbackHud" };
        _feedback = new OrderFeedback
        {
            Name = "OrderPings",
            AnchorRight = 1,
            AnchorBottom = 1,
        };
        hud.AddChild(_feedback);
        AddChild(hud);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } left:
                if (left.Pressed) OnSelectPress(left.Position);
                else OnSelectRelease(left.Position, left.ShiftPressed);
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } right:
                OnOrderPress(right.Position, right.CtrlPressed, right.ShiftPressed);
                break;
            case InputEventKey { Pressed: true } key:
                OnKey(key.Keycode, key.CtrlPressed, key.ShiftPressed);
                break;
        }
    }

    private void OnSelectPress(Vector2 screen)
    {
        _dragStart = screen;
        _dragging = false;
        _pressed = true;
    }

    private void OnSelectRelease(Vector2 screen, bool shift)
    {
        if (!_pressed) return; // that press was for a HUD panel
        _pressed = false;
        // repair / sell / power sidebar tool mode: left-click a building directly (Shift keeps tool armed)
        if (Armed is ArmedOrder.Repair or ArmedOrder.Sell or ArmedOrder.Power)
        {
            var hitUnit = HitTest(screen) is { } hid ? Units.Find(new EntityId(hid)) : null;
            if (Armed == ArmedOrder.Repair) RepairTarget?.Invoke(hitUnit);
            else if (Armed == ArmedOrder.Sell) SellTarget?.Invoke(hitUnit);
            else PowerTarget?.Invoke(hitUnit);
            if (!shift) Armed = ArmedOrder.None;
            DragBoxChanged?.Invoke(screen, screen);
            return;
        }
        // superweapon strike targeting: left-click anywhere on the map to fire
        if (Armed == ArmedOrder.Strike && Camera.GroundPointAt(screen) is { } strikeGround)
        {
            Strike?.Invoke(strikeGround);
            Armed = ArmedOrder.None;
            DragBoxChanged?.Invoke(screen, screen);
            return;
        }
        // an armed ground order: a click issues it and disarms
        if (Armed != ArmedOrder.None && !shift && OrderGroundPoint(screen) is { } ground)
        {
            IssueMoveOrder(ground, Armed == ArmedOrder.AttackMove ? OrderKind.AttackMove : OrderKind.Move, QueueOrders);
            Armed = ArmedOrder.None;
            DragBoxChanged?.Invoke(screen, screen);
            return;
        }
        if (!_dragging && screen.DistanceTo(_dragStart) <= SelectionController.BoxDragThreshold)
        {
            var hit = HitTest(screen);
            if (hit.HasValue) Selection.BeginClick(hit.Value, shift);
            else if (Camera.GroundPointAt(screen).HasValue && !shift)
                Selection.BoxSelect(Array.Empty<int>(), false);
        }
        else
        {
            var rect = MakeRect(_dragStart, screen);
            // Box select takes movable units only; buildings and garrisoned passengers are skipped.
            var ids = Units.Units
                .Where(unit => unit.Building == null && unit.Faction == Faction && unit.Hp.Raw > 0 && unit.Inside == EntityId.None && rect.HasPoint(UnitScreenPosition(unit)))
                .Select(unit => unit.Id.Value);
            Selection.BoxSelect(ids, shift);
        }
        DragBoxChanged?.Invoke(screen, screen);
    }

    public override void _Process(double delta)
    {
        if (!_pressed) return; // a press on a HUD panel never starts a box
        var screen = GetViewport().GetMousePosition();
        if (!_dragging && screen.DistanceTo(_dragStart) > SelectionController.BoxDragThreshold)
            _dragging = true;
        if (_dragging) DragBoxChanged?.Invoke(_dragStart, screen);
    }

    private void OnOrderPress(Vector2 screen, bool ctrl, bool shiftQueue)
    {
        if (Armed is ArmedOrder.Strike or ArmedOrder.Repair or ArmedOrder.Sell or ArmedOrder.Power) { Armed = ArmedOrder.None; return; }
        shiftQueue |= QueueOrders;
        if (SelectedIds().Count == 0) return;
        var selected = SelectedIds().Select(id => Units.Find(new EntityId(id))).Where(u => u != null)
            .Select(u => u!).ToArray();
        if (selected.Length == 0) return;
        var allNaval = selected.All(u => u.Domain == MoveDomain.Naval
            || (u.Building != null && Map != null && Map.InBounds(GameMap.CellOf(u.Position.X), GameMap.CellOf(u.Position.Y))
                && Map.TerrainAt(GameMap.CellOf(u.Position.X), GameMap.CellOf(u.Position.Y)) == Terrain.Water));
        var groundOpt = allNaval ? Camera.PlanePointAt(screen, Rts.Game.World.TerrainBuilder.WaterLevel) ?? Camera.GroundPointAt(screen)
                                 : Camera.GroundPointAt(screen);
        if (groundOpt is not { } ground) return;
        var tick = CurrentTick();
        var dest = new FixVec2(Fix64.FromDouble(ground.X), Fix64.FromDouble(ground.Z));

        var target = ResolveTarget(dest, screen, selected, ctrl);
        var kind = OrderIntent.Resolve(
            ctrl, Armed == ArmedOrder.AttackMove,
            allSelectedHarvest: selected.All(u => u.Harvest),
            anyCapturer: selected.Any(u => (u.Engineer || u.MindControl) && !u.CannotCapture),
            anyRepairer: selected.Any(u => u.RepairsStructures),
            ownProductionSelected: selected.All(IsOwnProductionBuilding),
            target.Kind);
        if (kind == OrderKind.None) return;

        var ids = selected.Select(u => u.Id).ToArray();
        switch (kind)
        {
            case OrderKind.Bridge:
                Emit(new BridgeCommand(tick, Faction, ids, target.BridgeId!.Value));
                Ping(ground, OrderPingKind.Move);
                break;
            case OrderKind.Attack:
                Emit(new AttackCommand(tick, Faction, ids, new EntityId(target.UnitId!.Value), shiftQueue));
                Ping(ground, OrderPingKind.Attack);
                break;
            case OrderKind.Harvest:
                Emit(new HarvestCommand(tick, Faction, ids, target.VeinId!.Value));
                Ping(ground, OrderPingKind.Move);
                break;
            case OrderKind.Capture:
                Emit(new CaptureCommand(tick, Faction, ids, new EntityId(target.UnitId!.Value)));
                Ping(ground, OrderPingKind.Move);
                break;
            case OrderKind.Load:
                Emit(new LoadCommand(tick, Faction, ids, new EntityId(target.UnitId!.Value)));
                Ping(ground, OrderPingKind.Move);
                break;
            case OrderKind.Rally:
                foreach (var building in selected)
                    Emit(new RallyCommand(tick, Faction, building.Id, dest));
                Ping(ground, OrderPingKind.Move);
                break;
            default: // Move / AttackMove (the pure mapper never returns None here)
                IssueMoveOrder(ground, kind, shiftQueue);
                break;
        }
        Armed = ArmedOrder.None;
    }

    /// <summary>Arms an order for the next left click; arming it again calls it off.</summary>
    public void Arm(ArmedOrder order) => Armed = Armed == order ? ArmedOrder.None : order;

    public void StopSelected()
    {
        var selected = SelectedIds();
        if (selected.Count == 0) return;
        Emit(new StopCommand(CurrentTick(), Faction, selected.Select(id => new EntityId(id)).ToArray()));
        PingSelection(OrderPingKind.Stop);
    }

    public void DeploySelected()
    {
        foreach (var u in SelectedUnits())
            if (u.DeploysTo != null && u.Faction == Faction)
                Emit(new DeployCommand(CurrentTick(), Faction, u.Id));
    }

    /// <summary>Selects every own unit of the kinds already selected, across the map.</summary>
    public void SelectSameType()
    {
        var types = SelectedUnits().Where(u => u.Faction == Faction && u.Building == null && u.Hp.Raw > 0 && u.Inside == EntityId.None).Select(u => u.TypeId).ToHashSet();
        if (types.Count > 0)
            Selection.SelectAll(Units.Units.Where(u => u.Faction == Faction && u.Building == null && u.Hp.Raw > 0 && u.Inside == EntityId.None && types.Contains(u.TypeId)).Select(u => u.Id.Value));
    }

    /// <summary>Recalls control group 0 to 5; twice in a row also moves the camera there.</summary>
    public void RecallGroup(int group, bool add)
    {
        if (Selection.RecallGroup(group, add, Time.GetTicksMsec() / 1000.0)) FocusCameraOnGroup(group);
    }

    private void IssueMoveOrder(Vector3 ground, OrderKind kind, bool shiftQueue)
    {
        var ids = SelectedIds().Select(id => new EntityId(id)).ToArray();
        if (ids.Length == 0) return;
        var tick = CurrentTick();
        var dest = new FixVec2(Fix64.FromDouble(ground.X), Fix64.FromDouble(ground.Z));
        Emit(kind == OrderKind.AttackMove
            ? new AttackMoveCommand(tick, Faction, ids, dest, shiftQueue)
            : new MoveCommand(tick, Faction, ids, dest, shiftQueue));
        Ping(ground, kind == OrderKind.AttackMove ? OrderPingKind.AttackMove : OrderPingKind.Move);
    }

    /// <summary>Classify what the right-click landed on: bridge (Ctrl+RMB force-attack or engineer
    /// repairing a damaged/broken bridge), then a hit unit (enemy / holder / capture / repair),
    /// then a vein, else bare ground (plain RMB on an intact bridge moves across it).</summary>
    private (OrderTargetKind Kind, int? UnitId, int? VeinId, int? BridgeId) ResolveTarget(FixVec2 ground, Vector2 screen, Unit[] selected, bool ctrl)
    {
        if (BridgeAt is { } bridgeAt && bridgeAt(ground) is { } bridge)
        {
            var engineerRepair = selected.Any(u => u.Engineer) && BridgeNeedsRepair?.Invoke(bridge) == true;
            if (ctrl || engineerRepair)
                return (OrderTargetKind.Bridge, null, null, bridge);
        }
        if (HitTest(screen) is { } hitId)
        {
            var hit = Units.Find(new EntityId(hitId));
            if (hit != null)
            {
                // An enemy/neutral structure is a capture target; the pure mapper falls back
                // to Attack when the selection holds no engineer or Mindbender.
                if (EnemiesOf(hitId))
                    return (hit.Building != null ? OrderTargetKind.CaptureTarget : OrderTargetKind.EnemyUnit, hitId, null, null);
                var repairer = selected.Any(u => u.RepairsStructures);
                if (repairer && hit.Building == null && Rts.Sim.Combat.RepairSystem.Mendable(hit))
                    return (OrderTargetKind.RepairTarget, hitId, null, null);
                if (repairer && hit.Building is { Wrecked: false } && hit.Hp < hit.MaxHp)
                    return (OrderTargetKind.RepairTarget, hitId, null, null);
                if (hit.Ability.Holds && selected.Any(u => Rts.Sim.Transport.TransportSystem.Accepts(hit, u)))
                    return (OrderTargetKind.OwnHolder, hitId, null, null);
                if (hit.Building is { } state && !state.Wrecked && hit.Hp < hit.MaxHp)
                    return (OrderTargetKind.RepairTarget, hitId, null, null);
                return (OrderTargetKind.None, hitId, null, null);
            }
        }
        if (VeinAt is { } veinAt && veinAt(ground) is { } vein)
            return (OrderTargetKind.Vein, null, vein, null);
        return (OrderTargetKind.None, null, null, null);
    }

    private bool IsOwnProductionBuilding(Unit u) =>
        u.Building is { ConstructionRemaining: 0 } && u.Faction == Faction;

    private void Ping(Vector3 world, OrderPingKind kind) =>
        _feedback?.ShowPing(Camera.UnprojectPosition(world), kind);

    private void OnKey(Key key, bool ctrl, bool shift)
    {
        if (key >= (Key)'1' && key <= (Key)('0' + SelectionController.ControlGroupCount))
        {
            var group = (int)key - (int)'1';
            if (ctrl) Selection.AssignGroup(group);
            else RecallGroup(group, shift);
            return;
        }

        // Camera skips pan-A while Ctrl is held, so Ctrl+A selects without panning.
        if (ctrl && key == Key.A)
        {
            Selection.SelectAll(Units.Units
                .Where(u => u.Faction == Faction && u.Building == null && u.Hp.Raw > 0 && u.Inside == EntityId.None)
                .Select(u => u.Id.Value));
            return;
        }

        switch (key)
        {
            case Key.X:
                StopSelected();
                break;
            case Key.F:
                Arm(ArmedOrder.AttackMove);
                break;
            case Key.P:
                foreach (var c in BuildingOrders.Switch(SelectedUnits(), Faction, CurrentTick())) Emit(c);
                break;
            case Key.Delete:
                foreach (var c in BuildingOrders.Sell(SelectedUnits(), Faction, CurrentTick())) Emit(c);
                break;
            case Key.E:
                DeploySelected();
                break;
        }
    }

    private List<Unit> SelectedUnits() =>
        SelectedIds().Select(id => Units.Find(new EntityId(id))).Where(u => u != null).Select(u => u!).ToList();

    private void FocusCameraOnGroup(int group)
    {
        var positions = Selection.GetGroup(group)
            .Select(id => Units.Find(new EntityId(id)))
            .Where(u => u != null)
            .Select(u => UnitRenderer.ToWorld(u!.Position.X, u.Position.Y))
            .ToArray();
        if (positions.Length > 0)
            Camera.JumpTo(positions.Aggregate(Vector3.Zero, (a, p) => a + p) / positions.Length);
    }

    private void PingSelection(OrderPingKind kind)
    {
        foreach (var id in SelectedIds())
            if (Units.Find(new EntityId(id)) is { } u)
                Ping(UnitRenderer.ToWorld(u.Position.X, u.Position.Y), kind);
    }

    private Vector3? OrderGroundPoint(Vector2 screen)
    {
        var sel = SelectedUnits();
        if (sel.Count > 0 && sel.All(u => u.Domain == MoveDomain.Naval))
            return Camera.PlanePointAt(screen, Rts.Game.World.TerrainBuilder.WaterLevel) ?? Camera.GroundPointAt(screen);
        return Camera.GroundPointAt(screen);
    }

    /// <summary>The unit under the cursor. A small unit is as easy to hit as this many pixels around it, units come
    /// before the building behind them, and of several the one the cursor is closest to the middle of.</summary>
    private int? HitTest(Vector2 screen)
    {
        (bool Building, float Off, int Id)? best = null;
        foreach (var unit in Units.Units)
        {
            if (unit.Hp.Raw <= 0 || unit.Inside != EntityId.None) continue;
            var center = UnitScreenPosition(unit);
            var world = UnitRenderer.ToWorld(unit, Map) + Vector3.Up * 0.75f;
            var pickRadius = unit.Building != null
                ? Mathf.Max((float)unit.Building.Extent.ToDouble() + 0.65f, (float)unit.Radius.ToDouble())
                : Mathf.Max(0.32f, (float)unit.Radius.ToDouble());
            var edge = Camera.UnprojectPosition(world + Camera.GlobalBasis.X * pickRadius);
            var off = screen.DistanceTo(center) / Mathf.Max(MinPickPixels, center.DistanceTo(edge) + 4.0f);
            if (off > 1) continue;
            var found = (unit.Building != null, off, unit.Id.Value);
            if (best is not { } b || found.CompareTo(b) < 0) best = found;
        }
        return best?.Id;
    }

    private const float MinPickPixels = 16;

    private Vector2 UnitScreenPosition(Rts.Sim.World.Unit unit)
    {
        var world = UnitRenderer.ToWorld(unit, Map) + Vector3.Up * 0.75f;
        return Camera.UnprojectPosition(world);
    }

    private static Rect2 MakeRect(Vector2 a, Vector2 b) =>
        new(new Vector2(Mathf.Min(a.X, b.X), Mathf.Min(a.Y, b.Y)),
            new Vector2(Mathf.Abs(b.X - a.X), Mathf.Abs(b.Y - a.Y)));
}
