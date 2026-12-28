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

    /// <summary>Publish on the next frame instead of waiting out the interval.</summary>
    public void Refresh() => _sincePublish = PublishInterval;

    private const double PublishInterval = 0.2;
    private const int MinimapDownsample = 2;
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

    // Reusable buffers to avoid per-publish GC allocations on the 5 Hz HUD tick.
    private readonly List<Unit> _selectedScratch = new();
    private readonly List<Unit> _ownScratch = new();
    private readonly List<Unit> _ownSelectedScratch = new();
    private readonly HashSet<int> _selectedIdScratch = new();
    private readonly Vector2[] _viewportCorners = new Vector2[4];
    private byte[]? _minimapBaseRgba;
    private byte[]? _minimapRgba;
    private int _minimapBaseEpoch = -1;
    private int _minimapFogVersion = -1;
    private int _minimapVersion;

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
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Model.Publish(BuildSnapshot(dt));
        sw.Stop();
        RenderProbe.Ema(ref RenderProbe.HudMs, sw.Elapsed.TotalMilliseconds);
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

        _selectedScratch.Clear();
        _ownSelectedScratch.Clear();
        _selectedIdScratch.Clear();
        foreach (var id in SelectedIds())
        {
            _selectedIdScratch.Add(id);
            var u = Units.Find(new EntityId(id));
            if (u == null) continue;
            _selectedScratch.Add(u);
            if (u.Faction == PlayerFaction) _ownSelectedScratch.Add(u);
        }

        _ownScratch.Clear();
        var survivingUnits = 0;
        var survivingBuildings = 0;
        var allUnits = Units.Units;
        for (var i = 0; i < allUnits.Count; i++)
        {
            var u = allUnits[i];
            if (u.Faction != PlayerFaction || u.Hp.Raw <= 0) continue;
            _ownScratch.Add(u);
            if (u.Building == null) survivingUnits++;
            else survivingBuildings++;
        }

        var buildings = new List<HudBuildOption>();
        foreach (var bp in Buildings.All.Where(b => b.Faction == PlayerFaction).OrderBy(b => b.Cost))
        {
            var prereqOk = bp.Prereq == null;
            if (!prereqOk)
                for (var i = 0; i < _ownScratch.Count; i++)
                    if (_ownScratch[i].Building?.Id == bp.Prereq) { prereqOk = true; break; }
            buildings.Add(new HudBuildOption(bp.Id, bp.Name.Length > 0 ? bp.Name : bp.Id, bp.Description,
                bp.Cost, prereqOk && credits >= bp.Cost, Power.IsLowPower(PlayerFaction) && bp.Power < 0));
        }

        Unit? queueBuilding = null;
        for (var i = 0; i < _selectedScratch.Count; i++)
            if (_selectedScratch[i].Faction == PlayerFaction && _selectedScratch[i].Building is { Queue.Count: > 0 })
            { queueBuilding = _selectedScratch[i]; break; }
        if (queueBuilding == null)
            for (var i = 0; i < _ownScratch.Count; i++)
                if (_ownScratch[i].Building is { Queue.Count: > 0 })
                { queueBuilding = _ownScratch[i]; break; }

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

        Unit? trainBuilding = null;
        for (var i = 0; i < _selectedScratch.Count; i++)
            if (CanTrain(_selectedScratch[i])) { trainBuilding = _selectedScratch[i]; break; }
        if (trainBuilding == null)
            for (var i = 0; i < _ownScratch.Count; i++)
                if (CanTrain(_ownScratch[i])) { trainBuilding = _ownScratch[i]; break; }

        var trainable = new List<HudTrainOption>();
        if (trainBuilding?.Building is { } tb)
            foreach (var p in UnitCatalog.All)
                if (UnitCatalog.Builds(tb.Id, p.Id))
                    trainable.Add(new HudTrainOption(p.Id, p.Name.Length > 0 ? p.Name : p.Id, p.Cost, p.Description));

        var abilities = BuildAbilities(_ownSelectedScratch, _ownScratch);
        if (_placing != null) UpdateGhost();
        // knocked out of a three-way match: the player has lost even while the others fight on
        var outAt = _factionChosen ? Match.OutAt(PlayerFaction) : -1;
        UpdateMinimapRaster();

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
            MinimapRgba = _minimapRgba,
            MinimapVersion = _minimapVersion,
            CellGrid = _cellGrid,
            MapUnits = BuildMapUnits(),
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
        _minimapFogVersion = -1;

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
        var states = new List<HudAbilityState>(6)
        {
            new(HudAbility.Phase, selected.Any(u => u.Phases)),
            new(HudAbility.Conscript, selected.Any(u => u.Conscriptable)),
            new(HudAbility.Unload, selected.Any(u => u.Ability.Holds && Rts.Sim.Transport.TransportSystem.Used(u, Units) > 0)),
            new(HudAbility.Teleport, selected.Count > 0 && own.Any(u => u.Ability.Teleport)),
            new(HudAbility.Deploy, selected.Any(u => u.DeploysTo != null)),
            new(HudAbility.RepairMode, selected.Any(Rts.Sim.Combat.RepairSystem.Switches)),
        };
        var forSale = BuildingOrders.Eligible(selected, PlayerFaction);
        states.Add(new(HudAbility.Power, forSale.Count > 0, Label: BuildingOrders.SwitchesOn(forSale) ? "P SWITCH ON" : null));
        states.Add(new(HudAbility.Sell, forSale.Count > 0,
            Label: forSale.Count > 0 ? $"DEL SELL  +{forSale.Sum(u => ProductionSystem.SellRefund(Buildings, u)):N0}" : null));
        var sw = own.FirstOrDefault(u => SuperweaponSystem.Ready(u, World.Tick))
            ?? own.FirstOrDefault(u => u.Ability.IsSuperweapon && u.Building is { ConstructionRemaining: 0 });
        if (sw != null)
            states.Add(new HudAbilityState(HudAbility.Superweapon, SuperweaponSystem.Ready(sw, World.Tick),
                ChargeTicks: sw.ChargeLeft,
                IncomingStrikeTicks: Math.Max(0, sw.StrikeTick - World.Tick),
                BlastRadius: (float)sw.Ability.StrikeRadius.ToDouble()));
        else
            states.Add(new HudAbilityState(HudAbility.Superweapon, false));
        return states;
    }

    /// <summary>Rasterizes the 2x2-downsampled terrain + ore + fog into a reusable RGBA8 byte
    /// buffer, recomputing base terrain only when StructureEpoch changes and compositing fog only
    /// when RenderVisibility.Version changes.</summary>
    private void UpdateMinimapRaster()
    {
        var grid = new Vector2I((Map.Width + MinimapDownsample - 1) / MinimapDownsample,
            (Map.Height + MinimapDownsample - 1) / MinimapDownsample);
        var byteCount = grid.X * grid.Y * 4;
        var baseDirty = _minimapBaseRgba == null || _minimapBaseRgba.Length != byteCount || _minimapBaseEpoch != Map.StructureEpoch;
        if (baseDirty)
        {
            _cellGrid = grid;
            _minimapBaseRgba = new byte[byteCount];
            _minimapRgba = new byte[byteCount];
            _minimapBaseEpoch = Map.StructureEpoch;
            var p = 0;
            for (var gy = 0; gy < grid.Y; gy++)
            {
                var y = gy * MinimapDownsample;
                for (var gx = 0; gx < grid.X; gx++)
                {
                    var x = gx * MinimapDownsample;
                    var ore = false;
                    for (var dy = 0; dy < MinimapDownsample && !ore; dy++)
                        for (var dx = 0; dx < MinimapDownsample && !ore; dx++)
                            if (Map.InBounds(x + dx, y + dy) && Map.IsResource(x + dx, y + dy))
                                ore = true;

                    byte r, g, b;
                    if (ore)
                    {
                        r = 240; g = 173; b = 54;
                    }
                    else
                    {
                        (r, g, b) = Map.TerrainAt(x, y) switch
                        {
                            Terrain.Water => ((byte)26, (byte)46, (byte)77),
                            Terrain.Cliff => ((byte)77, (byte)71, (byte)66),
                            Terrain.Bridge => ((byte)115, (byte)89, (byte)56),
                            _ => ((byte)64, (byte)89, (byte)56),
                        };
                    }
                    _minimapBaseRgba[p++] = r;
                    _minimapBaseRgba[p++] = g;
                    _minimapBaseRgba[p++] = b;
                    _minimapBaseRgba[p++] = 255;
                }
            }
        }

        var fogVersion = Visibility?.Version ?? 0;
        if (!baseDirty && fogVersion == _minimapFogVersion) return;
        _minimapFogVersion = fogVersion;
        _minimapVersion++;

        var baseBuf = _minimapBaseRgba!;
        var outBuf = _minimapRgba!;
        if (Visibility == null)
        {
            Buffer.BlockCopy(baseBuf, 0, outBuf, 0, byteCount);
            return;
        }

        // Alpha-blend dark fog tint (4, 5, 6) over base pixels directly in integer math:
        // visible -> alpha 0, seen -> alpha 115 (~0.45), unseen -> alpha 217 (~0.85).
        var fogLevels = Visibility.LevelsBuffer;
        var visW = Visibility.Width;
        var visH = Visibility.Height;
        var idx = 0;
        for (var gy = 0; gy < grid.Y; gy++)
        {
            var y0 = gy * MinimapDownsample;
            var y1 = Math.Min(y0 + MinimapDownsample, visH);
            for (var gx = 0; gx < grid.X; gx++)
            {
                var x0 = gx * MinimapDownsample;
                var x1 = Math.Min(x0 + MinimapDownsample, visW);
                byte minLevel = 255;
                for (var cy = y0; cy < y1; cy++)
                {
                    var row = cy * visW;
                    for (var cx = x0; cx < x1; cx++)
                    {
                        var lvl = fogLevels[row + cx];
                        if (lvl < minLevel) minLevel = lvl;
                    }
                }
                if (minLevel == 255)
                {
                    outBuf[idx] = baseBuf[idx];
                    outBuf[idx + 1] = baseBuf[idx + 1];
                    outBuf[idx + 2] = baseBuf[idx + 2];
                    outBuf[idx + 3] = 255;
                }
                else
                {
                    var inv = minLevel == 128 ? 140 : 38; // 255 - 115 or 255 - 217
                    var a = 255 - inv;
                    outBuf[idx] = (byte)((baseBuf[idx] * inv + 4 * a) >> 8);
                    outBuf[idx + 1] = (byte)((baseBuf[idx + 1] * inv + 5 * a) >> 8);
                    outBuf[idx + 2] = (byte)((baseBuf[idx + 2] * inv + 6 * a) >> 8);
                    outBuf[idx + 3] = 255;
                }
                idx += 4;
            }
        }
    }

    private List<HudMapUnit> BuildMapUnits()
    {
        var units = Units.Units;
        var list = new List<HudMapUnit>(units.Count);
        for (var i = 0; i < units.Count; i++)
        {
            var u = units[i];
            if (u.Hp.Raw <= 0) continue;
            if (u.Faction != PlayerFaction && (Visibility?.IsUnitVisible(u, World.Tick) ?? true) == false) continue;
            list.Add(new HudMapUnit(
                new Vector2((float)u.Position.X.ToDouble(), (float)u.Position.Y.ToDouble()),
                RenderPalette.Faction(u.Faction), _selectedIdScratch.Contains(u.Id.Value)));
        }
        return list;
    }

    private Rect2 CameraGroundRect()
    {
        var size = GetViewport().GetVisibleRect().Size;
        _viewportCorners[0] = Vector2.Zero;
        _viewportCorners[1] = new Vector2(size.X, 0);
        _viewportCorners[2] = new Vector2(0, size.Y);
        _viewportCorners[3] = size;
        var min = new Vector2(float.MaxValue, float.MaxValue);
        var max = new Vector2(float.MinValue, float.MinValue);
        for (var i = 0; i < 4; i++)
            if (Camera.GroundPointAt(_viewportCorners[i]) is { } g)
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

    /// <summary>Queues `count` of `unitId` directly at a specific own working production building.</summary>
    public bool TrainAt(EntityId buildingId, string unitId, int count)
    {
        if (Units.Find(buildingId) is not { Building: { Working: true } b } u
            || u.Faction != PlayerFaction || u.Hp.Raw <= 0 || !UnitCatalog.Builds(b.Id, unitId))
            return false;
        var room = ProductionStore.MaxQueue - b.Queue.Count;
        var n = Math.Min(count, room);
        if (n <= 0) return false;
        for (var i = 0; i < n; i++)
            Emit(new TrainCommand(World.Tick, PlayerFaction, buildingId, unitId));
        UiSound?.Invoke("train");
        Refresh();
        return true;
    }

    /// <summary>Cancels the last queued `unitId` at a specific own production building.</summary>
    public bool CancelAt(EntityId buildingId, string unitId)
    {
        if (Units.Find(buildingId) is not { Building: { } b } u || u.Faction != PlayerFaction)
            return false;
        var idx = b.Queue.LastIndexOf(unitId);
        if (idx < 0) return false;
        Emit(new CancelProductionCommand(World.Tick, PlayerFaction, buildingId, idx));
        UiSound?.Invoke("ability");
        Refresh();
        return true;
    }

    /// <summary>Fires the player's ready superweapon at a point on the ground.</summary>
    public void FireAt(Vector3 ground)
    {
        var sw = Units.Units.FirstOrDefault(u => u.Faction == PlayerFaction && SuperweaponSystem.Ready(u, World.Tick));
        if (sw == null) return;
        Emit(new FireCommand(World.Tick, PlayerFaction, sw.Id, new FixVec2(Fix64.FromDouble(ground.X), Fix64.FromDouble(ground.Z))));
        UiSound?.Invoke("ability");
        Refresh();
    }

    /// <summary>Unloads a single passenger from a friendly holder (bunker, tunnel, transport).</summary>
    public void UnloadPassenger(EntityId holderId, EntityId passengerId)
    {
        if (Units.Find(holderId) is not { } h || h.Faction != PlayerFaction || !h.Ability.Holds) return;
        Emit(new UnloadCommand(World.Tick, PlayerFaction, holderId, passengerId));
        UiSound?.Invoke("ability");
        Refresh();
    }

    /// <summary>Unloads every passenger from a friendly holder (bunker, tunnel, transport).</summary>
    public void UnloadHolder(EntityId holderId)
    {
        if (Units.Find(holderId) is not { } h || h.Faction != PlayerFaction || !h.Ability.Holds) return;
        Emit(new UnloadCommand(World.Tick, PlayerFaction, holderId));
        UiSound?.Invoke("ability");
        Refresh();
    }

    /// <summary>Sets engagement stance for all selected own mobile units.</summary>
    public void SetStance(UnitStance stance)
    {
        var ids = SelectedIds().Select(id => Units.Find(new EntityId(id)))
            .Where(u => u != null && u.Faction == PlayerFaction && u.Hp.Raw > 0 && u.Building == null && u.Inside == EntityId.None)
            .Select(u => u!.Id).ToArray();
        if (ids.Length == 0) return;
        Emit(new StanceCommand(World.Tick, PlayerFaction, ids, stance));
        UiSound?.Invoke("order");
        Refresh();
    }

    /// <summary>Sets formation spacing for all selected own mobile units (and reforms multi-unit groups).</summary>
    public void SetSpacing(UnitSpacing spacing)
    {
        var ids = SelectedIds().Select(id => Units.Find(new EntityId(id)))
            .Where(u => u != null && u.Faction == PlayerFaction && u.Hp.Raw > 0 && u.Building == null && u.Inside == EntityId.None)
            .Select(u => u!.Id).ToArray();
        if (ids.Length == 0) return;
        Emit(new SpacingCommand(World.Tick, PlayerFaction, ids, spacing));
        UiSound?.Invoke("order");
        Refresh();
    }

    /// <summary>Toggles paid self-repair on a specific finished own building (used by Repair mode).</summary>
    public bool ToggleBuildingRepair(Unit building, out bool repairing)
    {
        repairing = false;
        if (building.Faction != PlayerFaction || building.Hp.Raw <= 0
            || building.Building is not { ConstructionRemaining: 0, SellLeft: 0, Wrecked: false, BridgeId: < 0 } b)
            return false;
        if (!b.SelfRepairing && building.Hp >= building.MaxHp) return false;
        repairing = !b.SelfRepairing;
        Emit(new RepairBuildingCommand(World.Tick, PlayerFaction, building.Id, repairing));
        UiSound?.Invoke("ability");
        Refresh();
        return true;
    }

    /// <summary>Sells a specific eligible own building immediately (used by Sell mode).</summary>
    public bool SellBuilding(Unit building)
    {
        if (!ProductionSystem.CanSell(building, PlayerFaction)) return false;
        Emit(new SellCommand(World.Tick, PlayerFaction, building.Id));
        UiSound?.Invoke("ability");
        Refresh();
        return true;
    }

    /// <summary>Switches a specific eligible own building off or on (used by Power mode).</summary>
    public bool ToggleBuildingPower(Unit building, out bool turnedOn)
    {
        turnedOn = false;
        if (!ProductionSystem.CanSell(building, PlayerFaction)) return false;
        turnedOn = building.Building!.Off;
        Emit(new SwitchCommand(World.Tick, PlayerFaction, building.Id, turnedOn));
        UiSound?.Invoke("ability");
        Refresh();
        return true;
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

    private Vector3? PlacementPoint(out float planeY)
    {
        var onWater = _placing != null && Buildings.Get(_placing).OnWater;
        planeY = onWater ? Rts.Game.World.TerrainBuilder.WaterLevel : 0f;
        return onWater
            ? Camera.PlanePointAt(_mouse, planeY) ?? Camera.GroundPointAt(_mouse)
            : Camera.GroundPointAt(_mouse);
    }

    private void TryPlace()
    {
        if (_placing == null || PlacementPoint(out _) is not { } ground) return;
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
        if (_placing == null || PlacementPoint(out var planeY) is not { } ground) return;
        var at = new FixVec2(Fix64.FromDouble(ground.X), Fix64.FromDouble(ground.Z));
        var (verdict, x, y, w, h) = ProductionSystem.CheckPlace(Buildings, Units, Map, PlayerFaction,
            _placing, at, Econ.Credits(PlayerFaction));
        _placementValid = verdict == ProductionSystem.PlaceVerdict.Ok;
        // Project the footprint corners to screen space for the HUD ghost rectangle.
        var min = new Vector2(float.MaxValue, float.MaxValue);
        var max = new Vector2(float.MinValue, float.MinValue);
        foreach (var (cx, cy) in new[] { (x, y), (x + w, y), (x, y + h), (x + w, y + h) })
        {
            var p = Camera.UnprojectPosition(new Vector3(cx, planeY, cy));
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
