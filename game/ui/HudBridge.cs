using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Rts.Sim.Core;
using Rts.Sim.Economy;
using Rts.Sim.Power;
using Rts.Sim.Production;
using Rts.Sim.Superweapons;
using Rts.Sim.Units;
using Rts.Sim.World;

namespace Rts.Game.Ui;

/// <summary>M4 integration layer between the live sim and <see cref="HudRoot"/>. Builds
/// <see cref="HudSnapshot"/>s from sim stores four times a second and turns HudViewModel intents
/// back into sim Commands (rule 2: presentation changes sim state only through Commands).
/// Owns build-placement mode: choosing a building arms a ghost; a left click places it where
/// <see cref="ProductionSystem.CheckPlace"/> says Ok. Reads sim state; writes Commands only.</summary>
public partial class HudBridge : Node
{
    public int PlayerFaction { get; private set; } = 0;

    // Set by Main before AddChild.
    public SimWorld World = null!;
    public UnitStore Units = null!;
    public EconomyStore Econ = null!;
    public PowerStore Power = null!;
    public GameMap Map = null!;
    public Rts.Sim.Match.MatchState Match = null!;
    public BuildingCatalog Buildings = null!;
    public UnitCatalog UnitCatalog = null!;
    public RtsCamera Camera = null!;
    public RenderVisibility? Visibility;
    public Func<IReadOnlyCollection<int>> SelectedIds = () => Array.Empty<int>();
    public Action<Command> Emit = _ => { };
    /// <summary>Notifies Main when the player picks a faction in FactionPicker.</summary>
    public Action<int>? LocalFactionChanged;
    /// <summary>UI sound hook ("placed", "train", "ability"); Main wires it to the audio controller.</summary>
    public Action<string>? UiSound;

    public HudViewModel Model { get; } = new();

    /// <summary>The faction picker is still up: nobody has a side yet.</summary>
    public bool WaitingForFaction => !_factionChosen;

    /// <summary>The building waiting for a place on the map, and its outline on screen.</summary>
    public string? Placing => _placing;
    public (Rect2 Bounds, bool Valid) Ghost
    {
        get { UpdateGhost(); return (_placementBounds, _placementValid); }
    }
    /// <summary>A click tried to place a building where it can't stand.</summary>
    public Action<ProductionSystem.PlaceVerdict>? PlaceRefused;

    public void CancelPlacing()
    {
        _placing = null;
        _catcher.Visible = false;
    }

    /// <summary>Publish on the next frame instead of waiting out the half second.</summary>
    public void Refresh() => _sincePublish = PublishInterval;

    private const double PublishInterval = 0.5;
    private double _sincePublish;
    private bool _factionChosen;
    private HudFaction _selectedFaction = HudFaction.Coalition;
    private string? _placing;
    private Vector2 _mouse;
    private bool _placementValid;
    private Rect2 _placementBounds;
    private Control _catcher = null!;
    private Vector2I _cellGrid = Vector2I.One;
    private int _lastCredits;
    private double _lastCreditsAge = 1.0;
    private double _creditsPerSecond;

    public override void _Ready()
    {
        Model.FactionChosen += OnFactionChosen;
        Model.BuildingChosen += id => { _placing = id; _catcher.Visible = true; _mouse = GetViewport().GetMousePosition(); };
        Model.TrainRequested += Train;
        Model.QueueCancelRequested += CancelQueue;
        Model.AbilityRequested += UseAbility;
        Model.MinimapPanRequested += p => Camera.JumpTo(MapPoint(p));
        Model.MinimapOrderRequested += MinimapOrder;
        Model.PlayAgainRequested += () => GetTree().ReloadCurrentScene();
        Model.QuitRequested += () => GetTree().Quit();

        // Full-screen click catcher, armed only while placing so battlefield input is untouched.
        _catcher = new Control
        {
            Name = "PlacementCatcher",
            AnchorRight = 1,
            AnchorBottom = 1,
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        _catcher.GuiInput += OnPlacementInput;
        var layer = new CanvasLayer { Name = "PlacementLayer" };
        layer.AddChild(_catcher);
        AddChild(layer);
    }

    public override void _Process(double delta)
    {
        _lastCreditsAge += delta;
        _sincePublish += delta;
        if (_sincePublish < PublishInterval) return;
        var dt = _sincePublish;
        _sincePublish = 0;
        Model.Publish(BuildSnapshot(dt));
    }

    // --- snapshot building ---

    private HudSnapshot BuildSnapshot(double dt)
    {
        var credits = Econ.Credits(PlayerFaction);
        if (_lastCreditsAge > 0.4)
        {
            _creditsPerSecond = (credits - _lastCredits) / Math.Max(0.5, _lastCreditsAge);
            _lastCredits = credits;
            _lastCreditsAge = 0;
        }
        var selected = SelectedIds().Select(id => Units.Find(new EntityId(id)))
            .Where(u => u != null).Select(u => u!).ToList();
        var own = Units.Units.Where(u => u.Faction == PlayerFaction && u.Hp.Raw > 0).ToList();

        var buildings = new List<HudBuildOption>();
        foreach (var bp in Buildings.All.Where(b => b.Faction == PlayerFaction).OrderBy(b => b.Cost))
        {
            var prereqOk = bp.Prereq == null || own.Any(u => u.Building?.Id == bp.Prereq);
            buildings.Add(new HudBuildOption(bp.Id, bp.Name.Length > 0 ? bp.Name : bp.Id, bp.Description,
                bp.Cost, prereqOk && credits >= bp.Cost, Power.IsLowPower(PlayerFaction) && bp.Power < 0));
        }

        var queueBuilding = selected.FirstOrDefault(u => u.Faction == PlayerFaction && u.Building is { Queue.Count: > 0 })
            ?? own.FirstOrDefault(u => u.Building is { Queue.Count: > 0 });
        var queue = new List<HudQueueItem>();
        if (queueBuilding?.Building is { } qb)
            for (var i = 0; i < qb.Queue.Count; i++)
            {
                var p = UnitCatalog.Get(qb.Queue[i]);
                var total = Math.Max(1, p.BuildTicks);
                var progress = i == 0 && qb.QueueEnqueuedAtTick != World.Tick
                    ? 1.0 - Math.Clamp((double)qb.QueueHeadRemaining / total, 0, 1) : 0.0;
                queue.Add(new HudQueueItem(p.Name.Length > 0 ? p.Name : p.Id, progress));
            }

        var trainBuilding = selected.FirstOrDefault(CanTrain) ?? own.FirstOrDefault(CanTrain);
        var trainable = trainBuilding?.Building is { } tb
            ? UnitCatalog.All.Where(p => UnitCatalog.Builds(tb.Id, p.Id))
                .Select(p => new HudTrainOption(
                    p.Id,
                    p.Name.Length > 0 ? p.Name : p.Id,
                    p.Cost,
                    p.Description))
                .ToList()
            : new List<HudTrainOption>();

        var ownSelected = selected.Where(u => u.Faction == PlayerFaction).ToList();
        var abilities = BuildAbilities(ownSelected, own);
        if (_placing != null) UpdateGhost();

        // knocked out of a three-way match: the player has lost even while the others fight on
        var outAt = _factionChosen ? Match.OutAt(PlayerFaction) : -1;
        var survivingUnits = own.Count(u => u.Building == null);
        var survivingBuildings = own.Count(u => u.Building != null);

        return new HudSnapshot
        {
            SelectedFaction = _factionChosen ? _selectedFaction : null,
            Credits = credits,
            CreditDelta = (int)Math.Round(_creditsPerSecond),
            PowerSupply = Power.Supply(PlayerFaction),
            PowerDraw = Power.Draw(PlayerFaction),
            Buildings = buildings,
            Queue = queue,
            TrainableUnits = trainable,
            Abilities = abilities,
            MapCells = BuildMapCells(),
            CellGrid = _cellGrid,
            MapUnits = BuildMapUnits(selected),
            MapSize = new Vector2I(Map.Width, Map.Height),
            CameraBounds = CameraGroundRect(),
            FactionPickerVisible = !_factionChosen,
            ResultVisible = Match.Over || outAt >= 0,
            ResultTitle = !Match.Over ? "DEFEAT" : Match.Winner == PlayerFaction ? "VICTORY" : Match.Winner == -1 ? "DRAW" : "DEFEAT",
            MatchDuration = FormatDuration(outAt >= 0 ? outAt : Match.EndTick),
            LossSummary = $"Surviving: {survivingUnits} units, {survivingBuildings} buildings",
            PlacementActive = _placing != null,
            PlacementValid = _placementValid,
            PlacementBounds = _placementBounds,
        };
    }

    private void OnFactionChosen(HudFaction faction)
    {
        _factionChosen = true;
        _selectedFaction = faction;
        PlayerFaction = (int)faction;
        _placing = null;
        _catcher.Visible = false;
        _lastCredits = Econ.Credits(PlayerFaction);
        _lastCreditsAge = 0;
        _creditsPerSecond = 0;

        var focus = Units.Units.FirstOrDefault(u => u.Faction == PlayerFaction && u.Hp.Raw > 0 && u.DeploysTo != null)
            ?? Units.Units.FirstOrDefault(u => u.Faction == PlayerFaction && u.Hp.Raw > 0 && u.Building != null)
            ?? Units.Units.FirstOrDefault(u => u.Faction == PlayerFaction && u.Hp.Raw > 0);
        if (focus != null)
            Camera.JumpTo(UnitRenderer.ToWorld(focus.Position.X, focus.Position.Y));

        LocalFactionChanged?.Invoke(PlayerFaction);
        _sincePublish = 0;
        Model.Publish(BuildSnapshot(0));
    }

    private List<HudAbilityState> BuildAbilities(List<Unit> selected, List<Unit> own)
    {
        var states = new List<HudAbilityState>
        {
            new(HudAbility.Phase, selected.Any(u => u.Phases)),
            new(HudAbility.Conscript, selected.Any(u => u.Conscriptable)),
            new(HudAbility.Unload, selected.Any(u => u.Ability.Holds)),
            new(HudAbility.Teleport, selected.Count > 0 && own.Any(u => u.Ability.Teleport)),
            new(HudAbility.Deploy, selected.Any(u => u.DeploysTo != null)),
            new(HudAbility.RepairMode, selected.Any(Rts.Sim.Combat.RepairSystem.Switches)),
        };
        var forSale = BuildingOrders.Eligible(selected, PlayerFaction);
        states.Add(new(HudAbility.Power, forSale.Count > 0, Label: BuildingOrders.SwitchesOn(forSale) ? "P SWITCH ON" : null));
        states.Add(new(HudAbility.Sell, forSale.Count > 0,
            Label: forSale.Count > 0 ? $"DEL SELL  +{forSale.Sum(u => ProductionSystem.SellRefund(Buildings, u)):N0}" : null));
        var sw = own.FirstOrDefault(u => u.Ability.IsSuperweapon && u.Building is { ConstructionRemaining: 0 });
        if (sw != null)
            states.Add(new HudAbilityState(HudAbility.Superweapon, SuperweaponSystem.Ready(sw, World.Tick),
                ChargeTicks: sw.ChargeLeft,
                IncomingStrikeTicks: Math.Max(0, sw.StrikeTick - World.Tick),
                BlastRadius: (float)sw.Ability.StrikeRadius.ToDouble()));
        else
            states.Add(new HudAbilityState(HudAbility.Superweapon, false));
        return states;
    }

    private List<HudMapCell> BuildMapCells()
    {
        // 2x2 downsample: a 260x232 map is 60k cells; the minimap is 190 px wide, so half
        // resolution is visually identical and 4x cheaper to build and draw.
        const int Step = 2;
        var grid = new Vector2I((Map.Width + Step - 1) / Step, (Map.Height + Step - 1) / Step);
        var cells = new List<HudMapCell>(grid.X * grid.Y);
        for (var gy = 0; gy < grid.Y; gy++)
            for (var gx = 0; gx < grid.X; gx++)
            {
                var x = gx * Step;
                var y = gy * Step;
                var color = Map.TerrainAt(x, y) switch
                {
                    Terrain.Water => new Color(0.10f, 0.18f, 0.30f),
                    Terrain.Cliff => new Color(0.30f, 0.28f, 0.26f),
                    Terrain.Bridge => new Color(0.45f, 0.35f, 0.22f),
                    _ => new Color(0.25f, 0.35f, 0.22f),
                };
                var ore = false;
                var fog = 0f;
                for (var dy = 0; dy < Step; dy++)
                    for (var dx = 0; dx < Step; dx++)
                    {
                        var cx = x + dx;
                        var cy = y + dy;
                        if (!Map.InBounds(cx, cy)) continue;
                        ore |= Map.IsResource(cx, cy);
                        var f = Visibility == null ? 0f
                            : Visibility.CellVisible(cx, cy) ? 0f
                            : Visibility.CellSeen(cx, cy) ? 0.45f : 0.85f;
                        fog = Math.Max(fog, f);
                    }
                cells.Add(new HudMapCell(new Vector2I(gx, gy), color, fog, ore));
            }
        _cellGrid = grid;
        return cells;
    }

    private List<HudMapUnit> BuildMapUnits(List<Unit> selected)
    {
        var selectedIds = new HashSet<int>(selected.Select(u => u.Id.Value));
        var list = new List<HudMapUnit>();
        foreach (var u in Units.Units)
        {
            if (u.Hp.Raw <= 0) continue;
            if (u.Faction != PlayerFaction && (Visibility?.IsUnitVisible(u, World.Tick) ?? true) == false) continue;
            list.Add(new HudMapUnit(
                new Vector2((float)u.Position.X.ToDouble(), (float)u.Position.Y.ToDouble()),
                RenderPalette.Faction(u.Faction), selectedIds.Contains(u.Id.Value)));
        }
        return list;
    }

    private Rect2 CameraGroundRect()
    {
        var size = GetViewport().GetVisibleRect().Size;
        var min = new Vector2(float.MaxValue, float.MaxValue);
        var max = new Vector2(float.MinValue, float.MinValue);
        foreach (var corner in new[] { Vector2.Zero, new Vector2(size.X, 0), new Vector2(0, size.Y), size })
            if (Camera.GroundPointAt(corner) is { } g)
            {
                min = new Vector2(Mathf.Min(min.X, g.X), Mathf.Min(min.Y, g.Z));
                max = new Vector2(Mathf.Max(max.X, g.X), Mathf.Max(max.Y, g.Z));
            }
        if (min.X > max.X) return new Rect2(0, 0, Map.Width, Map.Height);
        return new Rect2(min, max - min);
    }

    // --- intents → Commands ---

    private bool IsOwnProduction(Unit u) =>
        u.Faction == PlayerFaction && u.Building is { Working: true } && u.Hp.Raw > 0;

    private bool CanTrain(Unit u) =>
        IsOwnProduction(u) && UnitCatalog.All.Any(p => UnitCatalog.Builds(u.Building!.Id, p.Id));

    private void Train(string unitId, int count)
    {
        var sel = SelectedIds().Select(id => Units.Find(new EntityId(id)))
            .Where(u => u is { Building: not null } && IsOwnProduction(u!)).Select(u => u!);
        var building = sel.FirstOrDefault(u => UnitCatalog.Builds(u.Building!.Id, unitId))
            ?? Units.Units.Where(u => u.Building != null && IsOwnProduction(u) && UnitCatalog.Builds(u.Building!.Id, unitId))
                .MinBy(u => u.Building!.Queue.Count); // the shortest queue
        if (building == null) return;
        for (var i = 0; i < count; i++)
            Emit(new TrainCommand(World.Tick, PlayerFaction, building.Id, unitId));
        UiSound?.Invoke("train");
    }

    private void CancelQueue(int index)
    {
        var building = SelectedIds().Select(id => Units.Find(new EntityId(id)))
            .FirstOrDefault(u => u is { Building: not null } && IsOwnProduction(u!) && u!.Building.Queue.Count > 0);
        if (building?.Building is { } b && index < b.Queue.Count)
            Emit(new CancelProductionCommand(World.Tick, PlayerFaction, building.Id, index));
    }

    /// <summary>Takes the last unit of this type out of a queue, wherever it is; the sim pays it back.</summary>
    public void CancelUnit(string unitId)
    {
        var building = Units.Units.Where(u => u.Faction == PlayerFaction && u.Building?.Queue.Contains(unitId) == true)
            .MaxBy(u => u.Building!.Queue.LastIndexOf(unitId));
        if (building != null)
            Emit(new CancelProductionCommand(World.Tick, PlayerFaction, building.Id, building.Building!.Queue.LastIndexOf(unitId)));
    }

    /// <summary>Fires the player's ready superweapon at a point on the ground.</summary>
    public void FireAt(Vector3 ground)
    {
        var sw = Units.Units.FirstOrDefault(u => u.Faction == PlayerFaction && SuperweaponSystem.Ready(u, World.Tick));
        if (sw != null)
            Emit(new FireCommand(World.Tick, PlayerFaction, sw.Id, new FixVec2(Fix64.FromDouble(ground.X), Fix64.FromDouble(ground.Z))));
    }

    private void UseAbility(HudAbility ability)
    {
        var sel = SelectedIds().Select(id => Units.Find(new EntityId(id)))
            .Where(u => u != null && u.Faction == PlayerFaction).Select(u => u!).ToList();
        var tick = World.Tick;
        switch (ability)
        {
            case HudAbility.Phase when sel.Any(u => u.Phases):
                Emit(new PhaseCommand(tick, PlayerFaction, sel.Where(u => u.Phases).Select(u => u.Id).ToArray()));
                break;
            case HudAbility.Conscript when sel.Any(u => u.Conscriptable):
                Emit(new ConscriptCommand(tick, PlayerFaction, sel.Where(u => u.Conscriptable).Select(u => u.Id).ToArray()));
                break;
            case HudAbility.Unload:
                foreach (var holder in sel.Where(u => u.Ability.Holds))
                    Emit(new UnloadCommand(tick, PlayerFaction, holder.Id));
                break;
            case HudAbility.Teleport when sel.Count > 0:
                var node = NearestTeleportNode(sel[0]);
                if (node != null)
                    Emit(new TeleportCommand(tick, PlayerFaction, sel.Select(u => u.Id).ToArray(), node.Id));
                break;
            case HudAbility.Superweapon:
                if (Camera.GroundPointAt(GetViewport().GetVisibleRect().Size / 2f) is { } ground) FireAt(ground);
                break;
            case HudAbility.RepairMode:
                var towers = sel.Where(Rts.Sim.Combat.RepairSystem.Switches).ToList();
                var on = towers.Any(u => !u.Repairing); // a mixed selection all goes to repairing
                foreach (var tower in towers)
                    Emit(new RepairModeCommand(tick, PlayerFaction, tower.Id, on));
                break;
            case HudAbility.Power:
                foreach (var c in BuildingOrders.Switch(sel, PlayerFaction, tick)) Emit(c);
                break;
            case HudAbility.Sell:
                foreach (var c in BuildingOrders.Sell(sel, PlayerFaction, tick)) Emit(c);
                break;
            case HudAbility.Deploy:
                foreach (var mcv in sel.Where(u => u.DeploysTo != null))
                    Emit(new DeployCommand(tick, PlayerFaction, mcv.Id));
                break;
        }
        UiSound?.Invoke("ability");
    }

    private Unit? NearestTeleportNode(Unit from)
    {
        Unit? best = null;
        var bestDist = float.MaxValue;
        foreach (var u in Units.Units)
        {
            if (u.Faction != PlayerFaction || !u.Ability.Teleport || u.Hp.Raw <= 0) continue;
            var d = Math.Abs((float)(u.Position.X - from.Position.X).Raw) + Math.Abs((float)(u.Position.Y - from.Position.Y).Raw);
            if (d < bestDist) { bestDist = d; best = u; }
        }
        return best;
    }

    private Vector3 MapPoint(Vector2 normalized) =>
        new(normalized.X * Map.Width, 0, normalized.Y * Map.Height);

    private void MinimapOrder(Vector2 normalized, HudOrderKind kind)
    {
        var ids = SelectedIds();
        if (ids.Count == 0)
        {
            Camera.JumpTo(MapPoint(normalized));
            return;
        }
        var dest = new FixVec2(Fix64.FromDouble((double)normalized.X * Map.Width),
            Fix64.FromDouble((double)normalized.Y * Map.Height));
        Command command = kind == HudOrderKind.Attack
            ? new AttackMoveCommand(World.Tick, PlayerFaction, ids.Select(id => new EntityId(id)).ToArray(), dest, false)
            : new MoveCommand(World.Tick, PlayerFaction, ids.Select(id => new EntityId(id)).ToArray(), dest, false);
        Emit(command);
        UiSound?.Invoke("order");
    }

    // --- build placement ---

    private void OnPlacementInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseMotion motion:
                _mouse = motion.Position;
                UpdateGhost();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } left:
                _mouse = left.Position;
                TryPlace();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true }:
                CancelPlacing();
                break;
        }
    }

    private void TryPlace()
    {
        if (_placing == null || Camera.GroundPointAt(_mouse) is not { } ground) return;
        var at = new FixVec2(Fix64.FromDouble(ground.X), Fix64.FromDouble(ground.Z));
        var (verdict, _, _, _, _) = ProductionSystem.CheckPlace(Buildings, Units, Map, PlayerFaction,
            _placing, at, Econ.Credits(PlayerFaction));
        if (verdict != ProductionSystem.PlaceVerdict.Ok) { PlaceRefused?.Invoke(verdict); return; }
        Emit(new PlaceBuildingCommand(World.Tick, PlayerFaction, _placing, at));
        CancelPlacing();
        UiSound?.Invoke("placed");
    }

    private void UpdateGhost()
    {
        if (_placing == null || Camera.GroundPointAt(_mouse) is not { } ground) return;
        var at = new FixVec2(Fix64.FromDouble(ground.X), Fix64.FromDouble(ground.Z));
        var (verdict, x, y, w, h) = ProductionSystem.CheckPlace(Buildings, Units, Map, PlayerFaction,
            _placing, at, Econ.Credits(PlayerFaction));
        _placementValid = verdict == ProductionSystem.PlaceVerdict.Ok;
        // Project the footprint corners to screen space for the HUD ghost rectangle.
        var min = new Vector2(float.MaxValue, float.MaxValue);
        var max = new Vector2(float.MinValue, float.MinValue);
        foreach (var (cx, cy) in new[] { (x, y), (x + w, y), (x, y + h), (x + w, y + h) })
        {
            var p = Camera.UnprojectPosition(new Vector3(cx, 0, cy));
            min = new Vector2(Mathf.Min(min.X, p.X), Mathf.Min(min.Y, p.Y));
            max = new Vector2(Mathf.Max(max.X, p.X), Mathf.Max(max.Y, p.Y));
        }
        _placementBounds = new Rect2(min, max - min);
    }

    private static string FormatDuration(int endTick)
    {
        if (endTick < 0) return "";
        var seconds = endTick / SimWorld.TicksPerSecond;
        return $"Match time: {seconds / 60}:{seconds % 60:00}";
    }
}
