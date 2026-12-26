using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Rts.Sim.Core;
using Rts.Sim.World;

namespace Rts.Game;

/// <summary>Mouse/keyboard intent for the 3D battlefield. Emits Commands only; never changes sim state.
/// Right-click builds the context order (move / attack / attack-move / harvest / capture / repair /
/// load / rally / bridge) via the pure <see cref="OrderIntent"/> mapping; F arms attack-move mode,
/// X stops, E deploys MCVs, 1-3 recall groups (double-tap focuses the camera), Ctrl+A selects all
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

    private Vector2 _dragStart;
    private bool _dragging;
    private bool _attackMoveMode;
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
    }

    private void OnSelectRelease(Vector2 screen, bool shift)
    {
        // F-armed attack-move: a click issues the order and disarms the mode.
        if (_attackMoveMode && !shift && Camera.GroundPointAt(screen) is { } ground)
        {
            IssueMoveOrder(ground, OrderKind.AttackMove, shift);
            _attackMoveMode = false;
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
            // Box select takes movable units only; buildings are click-selected.
            var ids = Units.Units
                .Where(unit => unit.Building == null && unit.Faction == Faction && rect.HasPoint(UnitScreenPosition(unit)))
                .Select(unit => unit.Id.Value);
            Selection.BoxSelect(ids, shift);
        }
        DragBoxChanged?.Invoke(screen, screen);
    }

    public override void _Process(double delta)
    {
        if (!Input.IsMouseButtonPressed(MouseButton.Left)) return;
        var screen = GetViewport().GetMousePosition();
        if (!_dragging && screen.DistanceTo(_dragStart) > SelectionController.BoxDragThreshold)
            _dragging = true;
        if (_dragging) DragBoxChanged?.Invoke(_dragStart, screen);
    }

    private void OnOrderPress(Vector2 screen, bool ctrl, bool shiftQueue)
    {
        if (SelectedIds().Count == 0 || Camera.GroundPointAt(screen) is not { } ground) return;
        var selected = SelectedIds().Select(id => Units.Find(new EntityId(id))).Where(u => u != null)
            .Select(u => u!).ToArray();
        if (selected.Length == 0) return;
        var tick = CurrentTick();
        var dest = new FixVec2(Fix64.FromDouble(ground.X), Fix64.FromDouble(ground.Z));

        var target = ResolveTarget(dest, screen, selected.Any(u => u.RepairsStructures));
        var kind = OrderIntent.Resolve(
            ctrl, _attackMoveMode,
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
        _attackMoveMode = false;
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

    /// <summary>Classify what the right-click landed on: bridge first (ground feature), then a
    /// hit unit (enemy / holder / capture / repair), then a vein, else bare ground.</summary>
    private (OrderTargetKind Kind, int? UnitId, int? VeinId, int? BridgeId) ResolveTarget(FixVec2 ground, Vector2 screen, bool repairer)
    {
        if (BridgeAt is { } bridgeAt && bridgeAt(ground) is { } bridge)
            return (OrderTargetKind.Bridge, null, null, bridge);
        if (HitTest(screen) is { } hitId)
        {
            var hit = Units.Find(new EntityId(hitId));
            if (hit != null)
            {
                // An enemy/neutral structure is a capture target; the pure mapper falls back
                // to Attack when the selection holds no engineer or Mindbender.
                if (EnemiesOf(hitId))
                    return (hit.Building != null ? OrderTargetKind.CaptureTarget : OrderTargetKind.EnemyUnit, hitId, null, null);
                if (repairer && hit.Building == null && Rts.Sim.Combat.RepairSystem.Mendable(hit))
                    return (OrderTargetKind.RepairTarget, hitId, null, null);
                if (hit.Ability.Holds && hit.Building == null && hit.Hp == hit.MaxHp)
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
        if (key >= (Key)'1' && key <= (Key)'3')
        {
            var group = (int)key - (int)'1';
            if (ctrl) Selection.AssignGroup(group);
            else if (Selection.RecallGroup(group, shift, Time.GetTicksMsec() / 1000.0))
                FocusCameraOnGroup(group);
            return;
        }

        // Camera skips pan-A while Ctrl is held, so Ctrl+A selects without panning.
        if (ctrl && key == Key.A)
        {
            Selection.SelectAll(Units.Units
                .Where(u => u.Faction == Faction && u.Building == null)
                .Select(u => u.Id.Value));
            return;
        }

        switch (key)
        {
            case Key.X:
                var selected = SelectedIds();
                if (selected.Count > 0)
                {
                    Emit(new StopCommand(CurrentTick(), Faction, selected.Select(id => new EntityId(id)).ToArray()));
                    PingSelection(OrderPingKind.Stop);
                }
                break;
            case Key.F:
                _attackMoveMode = !_attackMoveMode;
                break;
            case Key.P:
                foreach (var c in BuildingOrders.Switch(SelectedUnits(), Faction, CurrentTick())) Emit(c);
                break;
            case Key.Delete:
                foreach (var c in BuildingOrders.Sell(SelectedUnits(), Faction, CurrentTick())) Emit(c);
                break;
            case Key.E:
                foreach (var id in SelectedIds().Select(id => new EntityId(id)))
                    if (Units.Find(id) is { DeploysTo: not null } u && u.Faction == Faction)
                        Emit(new DeployCommand(CurrentTick(), Faction, id));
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

    private int? HitTest(Vector2 screen)
    {
        for (var i = Units.Units.Count - 1; i >= 0; i--)
        {
            var unit = Units.Units[i];
            var center = UnitScreenPosition(unit);
            var world = UnitRenderer.ToWorld(unit.Position.X, unit.Position.Y) + Vector3.Up * 0.75f;
            var edge = Camera.UnprojectPosition(world + Camera.GlobalBasis.X * Mathf.Max(0.32f, (float)unit.Radius.ToDouble()));
            var pickRadius = Mathf.Max(9.0f, center.DistanceTo(edge) + 4.0f);
            if (screen.DistanceTo(center) <= pickRadius) return unit.Id.Value;
        }
        return null;
    }

    private Vector2 UnitScreenPosition(Rts.Sim.World.Unit unit)
    {
        var world = UnitRenderer.ToWorld(unit.Position.X, unit.Position.Y) + Vector3.Up * 0.75f;
        return Camera.UnprojectPosition(world);
    }

    private static Rect2 MakeRect(Vector2 a, Vector2 b) =>
        new(new Vector2(Mathf.Min(a.X, b.X), Mathf.Min(a.Y, b.Y)),
            new Vector2(Mathf.Abs(b.X - a.X), Mathf.Abs(b.Y - a.Y)));
}
