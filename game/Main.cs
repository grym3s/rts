using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Rts.Game.Net;
using Rts.Game.Ui;
using Rts.Game.World;
using Rts.Sim.Core;
using Rts.Sim.Economy;
using Rts.Sim.Match;
using Rts.Sim.Orders;
using Rts.Sim.Power;
using Rts.Sim.Setup;
using Rts.Sim.Units;
using Rts.Sim.World;

namespace Rts.Game;

/// <summary>Root scene: owns the SimWorld, steps it at a fixed rate, drives render/overlay.
/// Input → Commands only (rule 2); sim state is read-only here. Boots from a scenario
/// (default content/scenarios/tri-point-skirmish.json, RTS_SCENARIO env override) and wires
/// every sim system through sim/setup MatchWorld — the one canonical tick order. M4 integration:
/// HUD (HudBridge), audio (RtsAudioController), fog of war and combat feedback (UnitRenderer
/// fed by SimWorld.Events), debug overlays (F1 selection, F4 stats + world paths/targets/labels),
/// and the `--fps-test <seconds>` frame-time measurement.</summary>
public partial class Main : Node3D
{
    /// <summary>Interpolation alpha for UnitRenderer, refreshed every frame.</summary>
    public static double DrawAlpha;

    private SimWorld _sim = null!;
    private UnitStore _units = null!;
    private GameMap _map = null!;
    private EconomyStore _econ = null!;
    private BridgeStore _bridges = null!;
    private MatchState _match = null!;
    private PowerStore _power = null!;
    private readonly Dictionary<EntityId, MoveOrder> _orders = new();
    private ITurnDriver _driver = null!;
    private double _accumulator;
    private double _simMs; // ms spent in the last step (smoothed)
    private double _stepMs; // ms spent in sim Step only (smoothed)
    private double _snapMs; // ms spent in CaptureSnapshot only (smoothed)
    private double _fps = 60;

    private UnitRenderer _renderer = null!;
    private OrdersInput _input = null!;
    private DebugOverlay _overlay = null!;
    private DebugWorld _debugWorld = null!;
    private SelectionOverlay _selectionOverlay = null!;
    private RtsCamera _camera = null!;
    private TerrainBuilder _terrain = null!;
    private Terrain3DBuilder _terrain3d = null!;
    private VeinVisuals _veins = null!;
    private BridgeVisuals _bridgeVisuals = null!;
    private OilRigVisuals _oilRigs = null!;
    private RtsAudioController _audio = null!;
    private HudBridge _bridge = null!;
    /// <summary>The player's HUD in a match from the menu; null in scenario runs, which keep the plain one.</summary>
    private BastionHud? _bastion;
    private double _speed = 1;

    // audio diff state (no sim events exist for these completions)
    private int _localFaction;
    private int _underConstruction;
    private int _queueTotal;
    private bool _lowPower;

    // --fps-test <seconds> frame measurement
    private const double MaxFrameDelta = 0.1;
    private const int MaxSimStepsPerFrame = 3;
    private double _fpsTestRemaining = -1;
    private double _warmup;
    private readonly List<double> _frameMs = new();
    private string _scenarioId = "";
    private bool _lineup;
    private MatchWorld _world = null!;
    /// <summary>A person is playing: the match waits for their side, then every other side gets a computer player.</summary>
    private bool _skirmish;
    private bool _shotsEnabled;

    public override void _Ready()
    {
        LoadModelPack();
        var userArgs = OS.GetCmdlineUserArgs().ToList();
        var lineupAt = userArgs.IndexOf("--lineup");
        _lineup = lineupAt >= 0;

        // --- sim: boot from a scenario through the canonical wiring ---
        var scenarioId = OS.GetEnvironment("RTS_SCENARIO");
        var setup = _lineup || !string.IsNullOrEmpty(scenarioId) ? null : MatchSetup.FromMenu(anyway: userArgs.Contains("--smoke"));
        var targetScenario = !string.IsNullOrEmpty(scenarioId) ? scenarioId : setup?.MapId;
        var loaded = ScenarioLoader.Load(string.IsNullOrEmpty(targetScenario) ? null : targetScenario);
        if (_lineup) loaded = ModelLineup.Build(loaded.RepoRoot, userArgs.ElementAtOrDefault(lineupAt + 1) ?? "");
        _skirmish = !_lineup && !userArgs.Any(a => a is "--shots" or "--fps-test" or "--smoke");
        if (_skirmish)
        {
            // a new seed each match, or each computer player plays the same plan every time; RTS_SEED repeats one
            if (!ulong.TryParse(OS.GetEnvironment("RTS_SEED"), out var seed)) seed = (ulong)System.Random.Shared.NextInt64(1, long.MaxValue);
            loaded = ScenarioLoader.WithSeed(loaded, seed);
            GD.Print($"match seed: {seed}");
        }
        if (setup != null)
        {
            loaded = setup.ApplyTo(loaded);
            _speed = setup.Speed;
        }
        _scenarioId = loaded.Id;
        var match = _world = MatchWorld.FromScenario(loaded.Scenario, loaded.RepoRoot);
        _sim = match.World;
        _units = match.Units;
        _map = match.Map;
        _econ = match.Econ;
        _bridges = match.Bridges;
        _match = match.Match;
        _power = match.Power;
        foreach (var kv in match.Orders) _orders[kv.Key] = kv.Value;

        // Single-player turn driver. A multiplayer match replaces this with a LockstepSession
        // via NetLobby.MatchStarted before the first step (see OnMatchStarted below).
        _driver = new LocalTurnDriver();
        // A multiplayer match created its LockstepSession in the NetLobby autoload before this
        // scene loaded; adopt it as the turn driver and wire desync / peer-drop handling.
        if (GetNodeOrNull<NetLobby>("/root/NetLobby") is { Session: { } mp }) HookLockstep(mp);

        var landmarks = new List<Vector2>();
        if (!_lineup)
            foreach (var u in _units.Units)
                if (u.Faction >= 0 || u.Building != null)
                    landmarks.Add(new Vector2((float)u.Position.X.ToDouble(), (float)u.Position.Y.ToDouble()));

        // --- 3D presentation ---
        _terrain = new TerrainBuilder { Name = "Terrain" };
        AddChild(_terrain);
        _terrain.Build(_map, _bridges, landmarks);

        _terrain3d = new Terrain3DBuilder { Name = "Terrain3D" };
        AddChild(_terrain3d);
        _terrain3d.Build(_map, _bridges, landmarks);

        if (!_lineup)
        {
            var propExclusions = new List<Vector2>(landmarks);
            foreach (var r in TerrainBuilder.FindLandingRamps(_map, _bridges, landmarks))
                propExclusions.Add(r.Origin - r.SeaDir * 1.5f);
            var props = new WorldPropsBuilder { Name = "WorldProps" };
            AddChild(props);
            props.Build(_map, propExclusions);
        }

        _veins = new VeinVisuals { Name = "Veins" };
        AddChild(_veins);

        _bridgeVisuals = new BridgeVisuals { Name = "Bridges" };
        AddChild(_bridgeVisuals);

        _oilRigs = new OilRigVisuals { Name = "OilRigs" };
        AddChild(_oilRigs);

        var camera = new RtsCamera();
        AddChild(camera);
        camera.Configure(new Vector3(_map.Width * 0.5f, 0, _map.Height * 0.5f), new Vector2(_map.Width, _map.Height));
        camera.Current = true;
        _camera = camera;

        _renderer = new UnitRenderer
        {
            Units = _units,
            Orders = _orders,
            SelectedIds = () => _selection.Selected,
            MapCells = new Vector2I(_map.Width, _map.Height),
            Map = _map,
            Events = () => _sim.Events,
            Lineup = _lineup,
            FootprintOf = id => match.BuildingsCatalog.Get(id) is { } b ? new Vector2I(b.FootprintW, b.FootprintH) : Vector2I.One,
            TargetPos = id =>
            {
                var t = _units.Find(new EntityId(id));
                return t == null ? null : UnitRenderer.ToWorld(t, _map);
            },
        };
        AddChild(_renderer);
        // Seed initial snapshot so frame 0 renders immediately and tick 1 interpolates cleanly.
        _renderer.CaptureSnapshot(_sim.Tick);
        _terrain.UpdateBridges(_bridges);
        _veins.Update(_econ.Veins);
        _bridgeVisuals.Update(_bridges, _map);
        _oilRigs.Update(_units, 0f);

        _audio = new RtsAudioController { Name = "Audio" };
        AddChild(_audio);

        _input = new OrdersInput
        {
            SelectedIds = () => _selection.Selected,
            Selection = _selection,
            Units = _units,
            Camera = camera,
            Emit = IssueOrder,
            CurrentTick = () => _sim.Tick,
            EnemiesOf = id => _units.Find(new EntityId(id)) is { } u && u.Faction != _localFaction,
            Faction = _localFaction,
        };
        _input.VeinAt = FindVeinUnder;
        _input.BridgeAt = p => _bridges.At(GameMap.CellOf(p.X), GameMap.CellOf(p.Y))?.Id;
        _input.BridgeNeedsRepair = id => _bridges.Bridges.FirstOrDefault(b => b.Id == id) is { } br && (br.Broken || br.Hp < br.MaxHp);
        _input.Map = _map;
        var selectionLayer = new CanvasLayer { Name = "SelectionHud" };
        AddChild(selectionLayer);
        _selectionOverlay = new SelectionOverlay
        {
            Name = "DragSelection",
            AnchorRight = 1,
            AnchorBottom = 1,
            MouseFilter = Godot.Control.MouseFilterEnum.Ignore,
        };
        selectionLayer.AddChild(_selectionOverlay);
        _input.DragBoxChanged = (a, b) =>
        {
            if (a == b) _selectionOverlay.Box = null;
            else
            {
                var left = Mathf.Min(a.X, b.X);
                var top = Mathf.Min(a.Y, b.Y);
                _selectionOverlay.Box = new Rect2(left, top, Mathf.Abs(b.X - a.X), Mathf.Abs(b.Y - a.Y));
            }
        };
        AddChild(_input);

        _overlay = new DebugOverlay();
        AddChild(_overlay);
        _debugWorld = new DebugWorld { Name = "DebugWorld", Visible = false };
        AddChild(_debugWorld);

        // --- HUD: hud.tscn bound through HudBridge (snapshot out, Commands back) ---
        var hudLayer = new CanvasLayer { Name = "Hud" };
        AddChild(hudLayer);
        _bridge = new HudBridge
        {
            Name = "HudBridge",
            World = _sim,
            Units = _units,
            Econ = _econ,
            Power = _power,
            Map = _map,
            Match = _match,
            Buildings = match.BuildingsCatalog,
            UnitCatalog = match.UnitsCatalog,
            Camera = camera,
            Visibility = _renderer.Visibility,
            SelectedIds = () => _selection.Selected,
            Emit = c => _driver.Submit(c),
            LocalFactionChanged = OnLocalFactionChanged,
            UiSound = PlayHudSound,
        };
        AddChild(_bridge);
        if (setup != null)
        {
            _overlay.NeedsCtrl = true;
            _bastion = new BastionHud { Name = "BastionHud", Bridge = _bridge, Orders = _input, Selection = _selection, Fire = _bridge.FireAt, Player = setup.Player };
            AddChild(_bastion);
            _bridge.Model.ChooseFaction((HudFaction)setup.Player);
            _bastion.Begin();
        }
        else
        {
            var hud = GD.Load<PackedScene>("res://ui/hud.tscn").Instantiate<HudRoot>();
            hudLayer.AddChild(hud);
            hud.Bind(_bridge.Model);
        }

        AddEnvironment();
        if (_lineup) StartLineup(hudLayer);

        GD.Print($"sim ready: {loaded.Id} ({_map.Width}x{_map.Height}), {_units.Units.Count} units, {_econ.Veins.Count} veins, {_bridges.Bridges.Count} bridges");

        var args = OS.GetCmdlineUserArgs();
        if (args.Any(a => a == "--smoke")) RunSmoke();
        if (args.Any(a => a == "--shots")) { _shotsEnabled = true; StartShots(); }
        var fpsAt = args.ToList();
        var at = fpsAt.IndexOf("--fps-test");
        if (at >= 0 && at + 1 < fpsAt.Count && double.TryParse(fpsAt[at + 1], out var seconds))
        {
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            _fpsTestRemaining = seconds;
            _warmup = 1.0;
        }
    }

    /// <summary>OrdersInput orders: queue the Command and acknowledge it audibly.</summary>
    private void IssueOrder(Command c)
    {
        _driver.Submit(c);
        if (c is AttackCommand or AttackMoveCommand) _audio.PlayAttackConfirm();
        else _audio.PlayOrderAck();
    }

    /// <summary>Adopt a multiplayer LockstepSession as the turn driver and subscribe to its
    /// desync and peer-drop events. Called from _Ready when the NetLobby autoload already holds a
    /// session (the lobby started the match before this scene loaded).</summary>
    private void HookLockstep(LockstepSession session)
    {
        _driver = session;
        session.Event += OnLockstepEvent;
        GD.Print($"Main: lockstep multiplayer driver adopted ({session.PeerCount} peers)");
    }

    private void OnLockstepEvent(LockstepEvent e)
    {
        switch (e.Kind)
        {
            case LockstepEventKind.Desync:
                GD.PrintErr($"DESYNC tick {e.Tick}: {e.Detail}");
                WriteDesyncDump(e);
                _bastion?.Notify($"⚠ DESYNC at tick {e.Tick} — peers disagree on the state hash (user://desync_{e.Tick}.json)", "danger");
                break;
            case LockstepEventKind.PeerDropped when _driver is LockstepSession ls:
                // The dropped peer's timeout expired: hand its side to the computer player.
                var faction = ls.FactionOf(e.PeerId);
                _world.Ai.Add(faction);
                GD.Print($"peer {e.PeerId} timed out — AI takes over faction {faction}");
                break;
        }
    }

    /// <summary>Dump the disagreeing hashes to user://desync_&lt;tick&gt;.json for post-mortem.</summary>
    private void WriteDesyncDump(LockstepEvent e)
    {
        var path = $"user://desync_{e.Tick}.json";
        using var f = FileAccess.Open(path, FileAccess.ModeFlags.Write);
        f?.StoreString($"{{\"tick\": {e.Tick}, \"peer\": {e.PeerId}, \"hashes\": \"{e.Detail}\"}}\n");
        GD.Print($"desync dump: {path}");
    }

    private void PlayHudSound(string kind)
    {
        switch (kind)
        {
            case "placed": _audio.PlayBuildingPlaced(); break;
            default: _audio.PlayOrderAck(); break;
        }
    }

    private int? FindVeinUnder(FixVec2 p)
    {
        int? best = null;
        var bestDist = 4.0; // within 2 cells
        foreach (var v in _econ.Veins)
        {
            var dx = (v.Position.X - p.X).ToDouble();
            var dy = (v.Position.Y - p.Y).ToDouble();
            var d = dx * dx + dy * dy;
            if (d < bestDist) { bestDist = d; best = v.Id; }
        }
        return best;
    }

    /// <summary>Gives every other side that has, or can deploy, a base a computer player (sim/ai). Sides without
    /// one, in scenarios that are only a fight between units, stay as the scenario left them.</summary>
    private void AddOpponents(int player)
    {
        foreach (var u in _units.Units)
            if (u.Faction >= 0 && u.Faction != player && u.Hp.Raw > 0 && (u.DeploysTo != null || u.Building != null))
                _world.Ai.Add(u.Faction);
        GD.Print($"computer players: {string.Join(", ", _world.Ai.Factions)}");
    }

    private void OnLocalFactionChanged(int faction)
    {
        AddOpponents(faction);
        _localFaction = faction;
        _renderer.LocalFaction = faction;
        _input.Faction = faction;
        _selection.BoxSelect(System.Array.Empty<int>(), false);
        _renderer.CaptureSnapshot(_sim.Tick);
        _underConstruction = 0;
        _queueTotal = 0;
        foreach (var u in _units.Units)
            if (u.Faction == _localFaction && u.Building is { } b)
            {
                if (b.ConstructionRemaining > 0) _underConstruction++;
                _queueTotal += b.Queue.Count;
            }
        _lowPower = _power.IsLowPower(_localFaction);
    }

    /// <summary>Completion sounds the sim does not emit events for: construction done, a
    /// trained unit left the queue, and the low-power alarm on its rising edge.</summary>
    private void AudioDiffs()
    {
        var under = 0;
        var queueTotal = 0;
        foreach (var u in _units.Units)
            if (u.Faction == _localFaction && u.Building is { } b)
            {
                if (b.ConstructionRemaining > 0) under++;
                queueTotal += b.Queue.Count;
            }
        if (under < _underConstruction) _audio.PlayConstructionComplete();
        if (queueTotal < _queueTotal) _audio.PlayUnitReady();
        _underConstruction = under;
        _queueTotal = queueTotal;
        var low = _power.IsLowPower(_localFaction);
        if (low && !_lowPower) _audio.PlayLowPowerAlarm();
        _lowPower = low;
    }

    /// <summary>`--fps-test <seconds>`: sample every frame time, print one FPS_TEST line and quit.
    /// Run on a real display with RTS_SCENARIO=perf-500 for the 500-unit framerate check.</summary>
    private void FpsTestStep(double delta)
    {
        _fpsTestRemaining -= delta;
        // Skip the first second: shader compilation and first-frame spikes are not steady state.
        if (_warmup > 0) { _warmup -= delta; return; }
        _frameMs.Add(delta * 1000.0);
        if (_fpsTestRemaining > 0) return;
        var sorted = new List<double>(_frameMs);
        sorted.Sort();
        var avg = _frameMs.Average();
        var p95 = sorted[System.Math.Min(sorted.Count - 1, (int)(sorted.Count * 0.95))];
        var p99 = sorted[System.Math.Min(sorted.Count - 1, (int)(sorted.Count * 0.99))];
        var max = sorted[^1];
        GD.Print($"FPS_TEST scenario={_scenarioId} units={_units.Units.Count} frames={_frameMs.Count} " +
            $"fps_avg={1000.0 / avg:F1} fps_min={1000.0 / max:F1} frame_ms_avg={avg:F2} " +
            $"frame_ms_p95={p95:F2} frame_ms_p99={p99:F2} frame_ms_max={max:F2} sim_ms_step={_simMs:F2} sim_step_ms={_stepMs:F2} snapshot_ms={_snapMs:F2} " +
            $"post_ms={RenderProbe.PostMs:F2} audio_ms={RenderProbe.AudioMs:F2} diffs_ms={RenderProbe.DiffsMs:F2} " +
            $"prune_ms={RenderProbe.PruneMs:F2} terrain_ms={RenderProbe.TerrainMs:F2} veins_ms={RenderProbe.VeinsMs:F2} " +
            $"bridges_ms={RenderProbe.WorldMs:F2} renderer_ms={RenderProbe.RendererMs:F2} fx_ms={RenderProbe.FxMs:F2} hud_ms={RenderProbe.HudMs:F2} tick={_sim.Tick}");
        GetTree().Quit();
    }

    private static bool _packsLoaded;

    /// <summary>Models are not in git or in the exported game (docs/asset-storage.md). `models-local.pck`
    /// and/or `models.pck` beside the game, or named by RTS_MODELS, add res://assets/ at start-up.</summary>
    private static void LoadModelPack()
    {
        if (_packsLoaded) return;
        _packsLoaded = true;
        var envPath = OS.GetEnvironment("RTS_MODELS");
        var baseDir = OS.GetExecutablePath().GetBaseDir();
        var paths = string.IsNullOrEmpty(envPath)
            ? new[] { baseDir.PathJoin("models-local.pck"), baseDir.PathJoin("models.pck") }
            : new[] { envPath };
        foreach (var path in paths)
        {
            if (!FileAccess.FileExists(path)) continue;
            // Allow models-local.pck to override any low-poly placeholder bundled in the executable,
            // while models.pck fills in remaining assets without overwriting models-local.pck.
            var replace = path.EndsWith("models-local.pck", System.StringComparison.OrdinalIgnoreCase);
            GD.Print(ProjectSettings.LoadResourcePack(path, replaceFiles: replace) ? $"models: {path}" : $"models: could not load {path}");
        }
    }

    /// <summary>`--lineup [side]`: every unit and building side by side, named, with fog and HUD off.</summary>
    private void StartLineup(CanvasLayer hudLayer)
    {
        hudLayer.Visible = false;
        _renderer.Fog.FogEnabled = false;
        _renderer.CaptureSnapshot(_sim.Tick);
        foreach (var u in _units.Units)
        {
            var id = u.Building?.Id ?? u.TypeId;
            var drawn = UnitRenderer.SceneForUnit(u)?.ResourcePath.GetFile().GetBaseName();
            AddChild(new Label3D
            {
                Text = drawn == id ? id : drawn == null ? $"{id}\n(no model)" : $"{id}\n(using {drawn})",
                Modulate = drawn == id ? Colors.White : new Color(1f, 0.75f, 0.35f),
                FontSize = 48,
                PixelSize = 0.012f,
                OutlineSize = 12,
                NoDepthTest = true,
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                Position = UnitRenderer.ToWorld(u.Position.X, u.Position.Y) + new Vector3(0, 0.3f, u.Building != null ? 3f : 2.2f),
            });
        }
    }

    private void AddEnvironment()
    {
        var skyMaterial = new ProceduralSkyMaterial
        {
            SkyTopColor = new Color(0.18f, 0.33f, 0.54f),
            SkyHorizonColor = new Color(0.54f, 0.65f, 0.76f),
            SkyCurve = 0.20f,
            GroundBottomColor = new Color(0.08f, 0.12f, 0.16f),
            GroundHorizonColor = new Color(0.28f, 0.34f, 0.38f),
            SunAngleMax = 24.0f,
            SunCurve = 0.12f,
        };
        var environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = skyMaterial },
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            AmbientLightSkyContribution = 0.62f,
            AmbientLightColor = new Color(0.68f, 0.77f, 0.88f),
            AmbientLightEnergy = 0.56f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Aces,
            TonemapExposure = 1.08f,
            TonemapWhite = 6.0f,
            SsaoEnabled = true,
            SsaoRadius = 1.6f,
            SsaoIntensity = 1.00f,
            SsaoPower = 1.45f,
            GlowEnabled = true,
            GlowIntensity = 0.28f,
            GlowStrength = 0.60f,
            GlowHdrThreshold = 1.20f,
            GlowBlendMode = Godot.Environment.GlowBlendModeEnum.Softlight,
            FogEnabled = true,
            FogLightColor = new Color(0.42f, 0.54f, 0.66f),
            FogLightEnergy = 0.72f,
            FogDensity = 0.00085f,
            FogAerialPerspective = 0.25f,
        };
        AddChild(new WorldEnvironment { Environment = environment });
        AddChild(new DirectionalLight3D
        {
            Name = "KeyLight",
            RotationDegrees = new Vector3(-44, -38, 0),
            LightColor = new Color(1.0f, 0.94f, 0.84f),
            LightEnergy = 1.58f,
            ShadowEnabled = true,
            ShadowBias = 0.08f,
            ShadowNormalBias = 1.4f,
            // 2-split PSSM capped to RTS camera range halves shadow-pass GPU cost on mid-range GPUs.
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel2Splits,
            DirectionalShadowMaxDistance = 160.0f,
        });
        AddChild(new DirectionalLight3D
        {
            Name = "SkyFillLight",
            RotationDegrees = new Vector3(-30, 142, 0),
            LightColor = new Color(0.62f, 0.78f, 0.96f),
            LightEnergy = 0.42f,
            ShadowEnabled = false,
        });
    }

    // --- scripted screenshot capture (--shots): proves the live 3D presentation
    // renders the scenario terrain, veins and units, using the actual game loop.
    private static readonly (int Tick, string Name, Vector3 Target, float Distance)[] ShotList =
    {
        (5, "01_idle", new Vector3(130, 0, 30), 60f),
        (150, "02_march", new Vector3(130, 0, 120), 80f),
        (430, "03_engage", new Vector3(130, 0, 180), 90f),
    };

    private SubViewport? _shotViewport;
    private Camera3D? _shotCamera;
    private string? _pendingGrab;
    private readonly HashSet<int> _aimedTicks = new();
    private int _shotFrame;

    private void StartShots()
    {
        if (OS.GetEnvironment("RTS_NO_FOG") == "1") _renderer.Fog.FogEnabled = false;
        var shotViewport = new SubViewport
        {
            Size = new Vector2I(1280, 720),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        _shotViewport = shotViewport;
        GetViewport().Disable3D = true; // only the shot camera needs drawing
        AddChild(_shotViewport);
        _shotCamera = new Camera3D { Fov = 45.0f, Near = 0.05f, Far = 300.0f };
        _shotViewport.AddChild(_shotCamera);
        _shotViewport.World3D = _camera.GetWorld3D(); // share the live game world
        _shotFrame = 0;
    }

    private void AimShotCamera(Vector3 target, float distance)
    {
        var pitch = Mathf.DegToRad(_lineup ? 38.0f : 52.0f);
        var offset = new Vector3(0, Mathf.Sin(pitch), Mathf.Cos(pitch)) * distance;
        _shotCamera!.GlobalPosition = target + offset;
        _shotCamera.LookAt(target, Vector3.Up);
    }

    /// <summary>`--lineup --shots`: walk the rows, one picture per stretch of models.
    /// With RTS_SHOTS_CLOSE set, one picture per unit or building instead.</summary>
    private IEnumerable<(string Name, Vector3 Target, float Distance)> LineupStops()
    {
        if (OS.GetEnvironment("RTS_SHOTS_CLOSE").Length > 0)
        {
            foreach (var u in _units.Units)
                yield return (u.Building?.Id ?? u.TypeId ?? string.Empty, UnitRenderer.ToWorld(u.Position.X, u.Position.Y) + Vector3.Up,
                    u.Armor is ArmorClass.Infantry ? 6f : u.Armor is ArmorClass.HeavyNaval ? 26f : u.Armor is ArmorClass.Air or ArmorClass.LightNaval ? 14f : 10f);
            yield break;
        }
        foreach (var row in _units.Units.GroupBy(u => u.Position.Y.ToDouble()).OrderBy(g => g.Key))
        {
            var big = row.Any(u => u.Armor is ArmorClass.Air or ArmorClass.HeavyNaval or ArmorClass.LightNaval);
            var span = big ? 60.0 : 36.0;
            foreach (var stretch in row.GroupBy(u => (int)(u.Position.X.ToDouble() / span)))
            {
                var ids = stretch.OrderBy(u => u.Position.X.ToDouble()).ToList();
                var x = (float)((ids[0].Position.X.ToDouble() + ids[^1].Position.X.ToDouble()) / 2);
                yield return ($"{ids[0].Faction}_{ids[0].Building?.Id ?? ids[0].TypeId}", new Vector3(x, 0, (float)row.Key), big ? 62f : 33f);
            }
        }
    }

    private Queue<(string Name, Vector3 Target, float Distance)>? _stops;

    private void ShotStep()
    {
        _shotFrame++;
        if (_lineup)
        {
            // RTS_SHOTS_ONLY: comma-separated picture names, for a quick look at a few rows
            var only = OS.GetEnvironment("RTS_SHOTS_ONLY").Split(',', System.StringSplitOptions.RemoveEmptyEntries);
            _stops ??= new(LineupStops().Where(s => only.Length == 0 || only.Contains(s.Name)));
            if (_shotFrame % 4 == 0) SavePendingShot();
            if (_shotFrame % 4 != 1) return;
            if (_stops.Count == 0) { GetTree().Quit(); return; }
            var stop = _stops.Dequeue();
            AimShotCamera(stop.Target, stop.Distance);
            _pendingGrab = stop.Name;
            return;
        }
        SavePendingShot(); // last frame's rendered image, before it changes
        var first = ShotList[0];
        if (_shotFrame == 1) AimShotCamera(first.Target, first.Distance);
        foreach (var (tick, name, target, distance) in ShotList)
        {
            if (_sim.Tick < tick || _aimedTicks.Contains(tick)) continue;
            _aimedTicks.Add(tick);
            AimShotCamera(target, distance);
            _pendingGrab = name; // saved on the next frame, after rendering
            break;
        }
        if (_aimedTicks.Count >= ShotList.Length && _pendingGrab == null)
            GetTree().Quit();
    }

    private void SavePendingShot()
    {
        if (_pendingGrab == null) return;
        var dir = OS.GetEnvironment("RTS_SHOTS_DIR");
        if (string.IsNullOrEmpty(dir)) dir = "/tmp/rts-shots";
        DirAccess.MakeDirRecursiveAbsolute(dir);
        var path = dir + $"/{_pendingGrab}.png";
        var err = _shotViewport!.GetTexture().GetImage().SavePng(path);
        GD.Print($"SHOT_SAVED {_pendingGrab} tick={_sim.Tick} {path} err={err}");
        _pendingGrab = null;
    }

    /// <summary>Headless self-check (godot --path game --headless -- --smoke): loads the scenario
    /// through the canonical wiring, steps the world cleanly and asserts the sim reacts.</summary>
    private void RunSmoke()
    {
        if (_bastion == null) _bridge.Model.ChooseFaction(HudFaction.Coalition);
        var startTick = _sim.Tick;
        var startUnits = _units.Units.Count;
        var startVeins = _econ.Veins.Count;
        for (var i = 0; i < 900; i++)
        {
            var due = _driver.CommandsDue(_sim.Tick);
            _sim.Step(due);
            _driver.AfterStep(_sim.Tick, _sim.StateHash());
        }
        var tickAdvanced = _sim.Tick > startTick;
        // every computer side has unpacked its base and started building
        var opponents = _world.Ai.Factions.All(f => _units.Units.Count(u => u.Faction == f && u.Building != null) >= 2);
        var hudFault = _bastion == null ? "no Bastion HUD" : _bastion.SelfCheck();
        var ok = hudFault == null && tickAdvanced && _units.Units.Count > 0 && _econ.Veins.Count == startVeins && opponents;
        if (ok)
            GD.Print($"SMOKE PASS tick {startTick}->{_sim.Tick}, {_units.Units.Count} units, {_econ.Veins.Count} veins, {_world.Ai.Factions.Count} computer players");
        else
            GD.PrintErr($"SMOKE FAIL tick {startTick}->{_sim.Tick}, units {_units.Units.Count}, veins {_econ.Veins.Count}, computer players building: {opponents}, hud: {hudFault ?? "ok"}");
        GetTree().Quit();
    }

    private readonly SelectionController _selection = new();

    public override void _Process(double delta)
    {
        if (_shotsEnabled) ShotStep();
        _oilRigs?.Update(_units, (float)delta);
        var sw = Stopwatch.StartNew();
        var stepSw = new Stopwatch();
        var snapSw = new Stopwatch();
        var audioSw = new Stopwatch();
        const double step = 1.0 / SimWorld.TicksPerSecond;
        // Clamp frame delta and cap fixed sub-steps per frame so a transient spike cannot snowball
        // into a multi-tick catch-up hitch.
        _accumulator += System.Math.Min(delta, MaxFrameDelta) * _speed;
        if (_lineup) _accumulator = 0; // a display stand: the sim never steps, so nothing fights
        if (_skirmish && _bridge.WaitingForFaction) _accumulator = 0; // the match starts when the player has a side
        var steps = 0;
        while (_accumulator >= step && steps < MaxSimStepsPerFrame)
        {
            // Lockstep gate: in multiplayer the sim only steps once every peer's bundle for this
            // tick has arrived. Locally ReadyFor is always true, so single-player is unchanged.
            if (!_driver.ReadyFor(_sim.Tick)) break;
            steps++;
            _accumulator -= step;
            var isLastStep = _accumulator < step || steps == MaxSimStepsPerFrame;
            stepSw.Start();
            var due = _driver.CommandsDue(_sim.Tick);
            _sim.Step(due);
            _driver.AfterStep(_sim.Tick, _sim.StateHash());
            stepSw.Stop();

            snapSw.Start();
            _renderer.CaptureSnapshot(_sim.Tick, refreshFog: isLastStep);
            snapSw.Stop();

            audioSw.Start();
            _audio.OnSimEvents(_renderer.NoticedEvents); // once a step: a frame may show the same step again
            _bastion?.OnSimEvents(_renderer.NoticedEvents);
            audioSw.Stop();
        }
        if (_accumulator >= step) _accumulator %= step;

        _stepMs = _stepMs * 0.9 + stepSw.Elapsed.TotalMilliseconds * 0.1;
        _snapMs = _snapMs * 0.9 + snapSw.Elapsed.TotalMilliseconds * 0.1;
        RenderProbe.Ema(ref RenderProbe.AudioMs, audioSw.Elapsed.TotalMilliseconds);

        // Sim-driven world/UI diffs only change on ticks (20 Hz), never between render frames.
        if (steps > 0)
        {
            var seg = Stopwatch.StartNew();
            AudioDiffs();
            RenderProbe.Ema(ref RenderProbe.DiffsMs, seg.Elapsed.TotalMilliseconds);
            seg.Restart();
            _selection.Prune(id => _units.Find(new EntityId(id)) is { Hp.Raw: > 0 } u && u.Inside == EntityId.None);
            RenderProbe.Ema(ref RenderProbe.PruneMs, seg.Elapsed.TotalMilliseconds);
            seg.Restart();
            _terrain.UpdateBridges(_bridges);
            RenderProbe.Ema(ref RenderProbe.TerrainMs, seg.Elapsed.TotalMilliseconds);
            seg.Restart();
            _veins.Update(_econ.Veins);
            RenderProbe.Ema(ref RenderProbe.VeinsMs, seg.Elapsed.TotalMilliseconds);
            seg.Restart();
            _bridgeVisuals.Update(_bridges, _map);
            RenderProbe.Ema(ref RenderProbe.WorldMs, seg.Elapsed.TotalMilliseconds);
            seg.Stop();
            RenderProbe.Ema(ref RenderProbe.PostMs,
                RenderProbe.AudioMs + RenderProbe.DiffsMs + RenderProbe.PruneMs
                + RenderProbe.TerrainMs + RenderProbe.VeinsMs + RenderProbe.WorldMs);
        }
        sw.Stop();
        _simMs = _simMs * 0.9 + sw.Elapsed.TotalMilliseconds * 0.1;
        DrawAlpha = System.Math.Clamp(_accumulator / step, 0.0, 1.0);
        if (delta > 0) _fps = _fps * 0.9 + (1.0 / delta) * 0.1;

        if (_overlay.StatsEnabled)
        {
            _debugWorld.Visible = true;
            _debugWorld.DrawFrame(_units, _orders, _selection.Selected, _camera.GlobalPosition);
            var counts = new int[3];
            foreach (var u in _units.Units)
                if (u.Hp.Raw > 0 && u.Faction >= 0 && u.Faction < counts.Length) counts[u.Faction]++;
            _overlay.SetStats($"tick {_sim.Tick}  sim {_simMs:F2} ms/step  fps {_fps:F0}\n" +
                $"units: coalition {counts[0]}  hegemony {counts[1]}  ascendant {counts[2]}");
        }
        else _debugWorld.Visible = false;

        if (_fpsTestRemaining >= 0) FpsTestStep(delta);

        if (_overlay.Enabled)
        {
            var sel = _selection.Selected.OrderBy(i => i).ToList();
            var sb = new System.Text.StringBuilder();
            sb.Append($"tick {_sim.Tick}  sim {_simMs:F2} ms/step  sel {sel.Count} [{string.Join(",", sel.Take(8))}]");
            foreach (var id in sel.Take(4))
            {
                var u = _units.Find(new EntityId(id));
                if (u == null) continue;
                // counter matrix visible to the player (counter-matrix.md: hidden matrices are a complaint engine)
                if (u.Damage.Raw > 0)
                {
                    var t = u.TargetId != EntityId.None ? _units.Find(u.TargetId) : null;
                    if (t != null)
                    {
                        var mult = Rts.Sim.Combat.DamageMatrix.Get(u.DamageType, t.Armor);
                        sb.Append($"\nu{id} {u.Damage.ToIntFloor()} {u.DamageType} -> u{t.Id.Value} {t.Armor} x{mult.ToDouble():F2} = {u.Damage.ToIntFloor() * mult.ToDouble():F1}");
                    }
                    else
                        sb.Append($"\nu{id} {u.Damage.ToIntFloor()} {u.DamageType} armor {u.Armor}");
                }
                if (_orders.TryGetValue(new EntityId(id), out var o) && o.Waypoint < o.Path.Count)
                {
                    sb.Append($" path {o.Path.Count - o.Waypoint}: ");
                    sb.Append(string.Join(" ", o.Path.Skip(o.Waypoint).Take(4)
                        .Select(p => $"({p.X.ToDouble():F1},{p.Y.ToDouble():F1})")));
                }
            }
            _overlay.SetText(sb.ToString());
        }
    }
}
