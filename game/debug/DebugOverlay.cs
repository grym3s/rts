using System.Collections.Generic;
using System.Linq;
using Godot;
using Rts.Sim.Core;
using Rts.Sim.Orders;
using Rts.Sim.World;

namespace Rts.Game;

/// <summary>F1 toggles: tick, sim ms/tick, selected count + ids, and paths of selected units
/// (drawn by Main from sim orders). F4 toggles the perf/stats layer: tick, smoothed sim ms,
/// FPS, per-faction unit counts, plus world-space active paths, target lines and #id/state
/// labels drawn by <see cref="DebugWorld"/>. Pure read overlay.</summary>
public partial class DebugOverlay : CanvasLayer
{
    private readonly Label _label = new();
    private readonly Label _stats = new();
    public bool Enabled { get; private set; }
    /// <summary>The Bastion HUD builds with F1 to F9, so the overlays move to Ctrl+F1 and Ctrl+F4.</summary>
    public bool NeedsCtrl { get; set; }
    public bool StatsEnabled { get; private set; }

    public override void _Ready()
    {
        _label.Position = new Vector2(8, 8);
        _label.AddThemeColorOverride("font_color", Colors.Yellow);
        _label.AddThemeConstantOverride("font_size", 12);
        AddChild(_label);
        _stats.Position = new Vector2(8, 260);
        _stats.AddThemeColorOverride("font_color", Colors.Cyan);
        _stats.AddThemeConstantOverride("font_size", 13);
        _stats.Visible = false;
        AddChild(_stats);
    }

    public override void _UnhandledKeyInput(Godot.InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true, Echo: false } key || (NeedsCtrl && !key.CtrlPressed)) return;
        if (key.Keycode == Key.F1)
        {
            Enabled = !Enabled;
            _label.Visible = Enabled;
        }
        else if (key.Keycode == Key.F4)
        {
            StatsEnabled = !StatsEnabled;
            _stats.Visible = StatsEnabled;
        }
    }

    public void SetText(string text)
    {
        if (Enabled) _label.Text = text;
    }

    public void SetStats(string text)
    {
        if (StatsEnabled) _stats.Text = text;
    }
}

/// <summary>World-space debug drawing for the F4 layer: active path polylines, target lines and
/// #id/state labels near the camera, all capped so a 500-unit battle stays cheap. Reads sim
/// state only; Main feeds it each frame while F4 is on.</summary>
public partial class DebugWorld : Node3D
{
    private const int MaxPathUnits = 120;
    private const int MaxTargetLines = 200;
    private const int MaxLabels = 40;
    private const float LabelRadius = 45f;

    private LineBatch _paths = null!, _targets = null!;
    private readonly List<Label3D> _labels = new();
    private int _labelAt;

    public override void _Ready()
    {
        _paths = new LineBatch(this, RenderMaterials.Tinted(true));
        _targets = new LineBatch(this, RenderMaterials.Tinted(true));
        for (var i = 0; i < MaxLabels; i++)
        {
            var l = new Label3D
            {
                FontSize = 40,
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                NoDepthTest = true,
                PixelSize = 0.01f,
                OutlineSize = 6,
                Modulate = Colors.Yellow,
                Visible = false,
            };
            AddChild(l);
            _labels.Add(l);
        }
    }

    /// <summary>Redraw one frame. Null orders / empty selection just clears that layer.</summary>
    public void DrawFrame(UnitStore units, Dictionary<EntityId, MoveOrder> orders, IReadOnlyCollection<int> selected, Vector3 focus)
    {
        _paths.Begin();
        var paths = 0;
        foreach (var unit in units.Units)
        {
            if (paths >= MaxPathUnits) break;
            if (unit.Building != null) continue;
            if (!orders.TryGetValue(unit.Id, out var order) || order.Waypoint >= order.Path.Count) continue;
            var prev = UnitRenderer.ToWorld(unit.Position.X, unit.Position.Y) + Vector3.Up * 0.08f;
            var color = selected.Contains(unit.Id.Value) ? Colors.Yellow : new Color(0.35f, 0.8f, 1f, 0.6f);
            foreach (var node in order.Path.Skip(order.Waypoint))
            {
                var next = UnitRenderer.ToWorld(node.X, node.Y) + Vector3.Up * 0.08f;
                _paths.Add(prev, next, color);
                prev = next;
            }
            paths++;
        }
        _paths.End();

        _targets.Begin();
        var lastPos = new Dictionary<int, Vector3>();
        foreach (var unit in units.Units)
            lastPos[unit.Id.Value] = UnitRenderer.ToWorld(unit.Position.X, unit.Position.Y);
        var lines = 0;
        foreach (var unit in units.Units)
        {
            if (unit.TargetId == EntityId.None || lines >= MaxTargetLines) continue;
            if (lastPos.TryGetValue(unit.TargetId.Value, out var target))
            {
                _targets.Add(lastPos[unit.Id.Value] + Vector3.Up * 0.2f, target + Vector3.Up * 0.2f,
                    new Color(1f, 0.35f, 0.3f, 0.7f));
                lines++;
            }
        }
        _targets.End();

        foreach (var l in _labels) l.Visible = false;
        var labels = 0;
        foreach (var unit in units.Units)
        {
            if (labels >= MaxLabels) break;
            var pos = UnitRenderer.ToWorld(unit.Position.X, unit.Position.Y);
            if (pos.DistanceSquaredTo(focus) > LabelRadius * LabelRadius) continue;
            var l = _labels[_labelAt];
            _labelAt = (_labelAt + 1) % MaxLabels;
            l.Text = $"#{unit.Id.Value} {StateOf(unit)}";
            l.GlobalPosition = pos + Vector3.Up * 2.1f;
            l.Visible = true;
            labels++;
        }
    }

    private static string StateOf(Unit unit)
    {
        if (unit.Building is { ConstructionRemaining: > 0 }) return "building";
        if (unit.TargetId != EntityId.None) return "fighting";
        if (unit.Harvest) return "harvesting";
        if (unit.Velocity.X.Raw != 0 || unit.Velocity.Y.Raw != 0) return "moving";
        return "idle";
    }
}
