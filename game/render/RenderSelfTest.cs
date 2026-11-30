using System.Collections.Generic;
using Godot;
using Rts.Sim.Core;
using Rts.Sim.World;

namespace Rts.Game;

/// <summary>Headless self-test for the render layer (godot --path game --headless
/// res://render/selftest.tscn). Builds a small fake world, drives the renderer through the same
/// CaptureSnapshot / _Process path Main uses, and asserts fog levels, cloaked / marked
/// visibility, event-driven cues and batch population. Prints RENDER_CHECK PASS and exits 0,
/// or prints each failure and exits 1.</summary>
public partial class RenderSelfTest : Node3D
{
    private UnitStore _units = null!;
    private UnitRenderer _renderer = null!;
    private readonly List<SimEvent> _events = new();
    private readonly List<string> _failures = new();

    public override void _Ready()
    {
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, -30, 0) });
        var camera = new Camera3D { Current = true, Position = new Vector3(6, 12, 12) };
        camera.LookAt(new Vector3(6, 0, 6), Vector3.Up);
        AddChild(camera);

        _units = new UnitStore();
        _units.Spawn(new EntityId(1), new FixVec2(Fix64.FromInt(5), Fix64.FromInt(5)),
            Fix64.One, Fix64.FromDouble(0.4), new UnitProfile(0, Fix64.FromInt(100), Fix64.FromInt(6), Fix64.One, Fix64.FromInt(4), 10));
        var enemy = _units.Spawn(new EntityId(2), new FixVec2(Fix64.FromInt(8), Fix64.FromInt(5)),
            Fix64.One, Fix64.FromDouble(0.4), new UnitProfile(1, Fix64.FromInt(100), Fix64.Zero, Fix64.Zero, Fix64.Zero, 0));
        var cloaked = _units.Spawn(new EntityId(3), new FixVec2(Fix64.FromInt(6), Fix64.FromInt(6)),
            Fix64.One, Fix64.FromDouble(0.4), new UnitProfile(1, Fix64.FromInt(100), Fix64.Zero, Fix64.Zero, Fix64.Zero, 0));
        cloaked.Cloaked = true;
        var marked = _units.Spawn(new EntityId(4), new FixVec2(Fix64.FromInt(40), Fix64.FromInt(5)),
            Fix64.One, Fix64.FromDouble(0.4), new UnitProfile(1, Fix64.FromInt(100), Fix64.Zero, Fix64.Zero, Fix64.Zero, 0));
        marked.MarkedUntilTick = 1000;
        marked.MarkedBy = 0;
        var building = _units.Spawn(new EntityId(5), new FixVec2(Fix64.FromInt(4), Fix64.FromInt(4)),
            Fix64.Zero, Fix64.FromDouble(1.5), new UnitProfile(0, Fix64.FromInt(500), Fix64.Zero, Fix64.Zero, Fix64.Zero, 0));
        building.Building = new Rts.Sim.Production.BuildingState { Id = "coalition-barracks", ConstructionRemaining = 20 };

        _renderer = new UnitRenderer
        {
            Units = _units,
            Events = () => _events,
            LocalFaction = 0,
            MapCells = new Vector2I(48, 32),
        };
        AddChild(_renderer);

        // Tick 1: friendly sight (6) around (5,5) makes nearby cells visible, far cells unseen.
        _renderer.CaptureSnapshot(1);
        Check(_renderer.Visibility.CellVisible(5, 5), "friendly cell visible");
        Check(!_renderer.Visibility.CellVisible(40, 5), "far enemy cell not visible");
        Check(_renderer.Fog.FogEnabled, "fog starts enabled");

        var fog = _renderer.GetNode<FogOfWarOverlay>("FogOfWar");
        _renderer._UnhandledKeyInput(new InputEventKey { Pressed = true, Keycode = Key.F6 });
        Check(!fog.FogEnabled, "F6 hides fog");
        _renderer._UnhandledKeyInput(new InputEventKey { Pressed = true, Keycode = Key.F6 });
        Check(fog.FogEnabled, "F6 shows fog again");

        // Tick 2: a Shot event drives tracer / flash / spark; the HP drop must not double-spark.
        _events.Add(new SimEvent(2, SimEventKind.Shot, new EntityId(1), new EntityId(2), Fix64.One, 0));
        enemy.Hp -= Fix64.FromInt(30);
        _renderer.CaptureSnapshot(2);
        _renderer._Process(0.05);
        Check(_renderer.Visibility.CellVisible(8, 5), "enemy cell inside sight is visible");

        // Tick 3: the enemy dies and disappears; the death cue must not throw.
        _events.Clear();
        _events.Add(new SimEvent(3, SimEventKind.Death, new EntityId(2), new EntityId(1), Fix64.Zero, 1));
        enemy.Hp = Fix64.Zero;
        _units.DespawnDead();
        _renderer.CaptureSnapshot(3);
        _renderer._Process(0.05);

        // Tick 4: cloaked enemy inside sight stays hidden; marked far enemy is visible.
        _events.Clear();
        cloaked.RevealedUntilTick = 0;
        _renderer.CaptureSnapshot(4);
        Check(!_renderer.Visibility.IsUnitVisible(cloaked, 4), "cloaked enemy hidden without detector");
        Check(_renderer.Visibility.IsUnitVisible(marked, 4), "marked enemy visible through fog");
        _renderer._Process(0.05);

        // 500-unit stress: batched hulls cover every visible non-animated unit in one draw.
        for (var i = 100; i < 600; i++)
            _units.Spawn(new EntityId(i), new FixVec2(Fix64.FromInt(2 + i % 40), Fix64.FromInt(2 + i % 20)),
                Fix64.One, Fix64.FromDouble(1.2), new UnitProfile(0, Fix64.FromInt(100), Fix64.Zero, Fix64.Zero, Fix64.Zero, 0));
        _renderer.CaptureSnapshot(5);
        _renderer._Process(0.05);
        var hulls = HullCount();
        Check(hulls > 400, $"500-unit batch drew {hulls} hulls");

        if (_failures.Count == 0)
        {
            GD.Print("RENDER_CHECK PASS");
            GetTree().Quit(0);
        }
        else
        {
            foreach (var f in _failures) GD.PrintErr($"RENDER_CHECK FAIL: {f}");
            GetTree().Quit(1);
        }
    }

    private void Check(bool ok, string what)
    {
        if (!ok) _failures.Add(what);
    }

    private int HullCount() =>
        _renderer.GetNode<MultiMeshInstance3D>("BatchHulls").Multimesh?.InstanceCount ?? -1;
}
