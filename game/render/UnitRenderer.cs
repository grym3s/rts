using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Rts.Sim.Combat;
using Rts.Sim.Core;
using Rts.Sim.World;

namespace Rts.Game;

/// <summary>Smoothed per-frame ms of the render-side hot spots, read by Main's FPS_TEST line.
/// EMA (0.9/0.1) like Main's own sim probes; zero when the probe did not run.</summary>
internal static class RenderProbe
{
    public static double RendererMs;
    public static double FxMs;
    public static double PostMs;
    public static double AudioMs;
    public static double DiffsMs;
    public static double WorldMs;
    public static double PruneMs;
    public static double TerrainMs;
    public static double VeinsMs;
    public static double HudMs;

    internal static void Ema(ref double field, double ms) => field = field * 0.9 + ms * 0.1;
}

/// <summary>Creates 3D views from sim state. Reads only; map X/Y maps to world X/Z.
/// Batched MultiMesh layers draw hulls, selection rings, health bars, cargo, buildings without a
/// resolved model, and state indicators — one draw call per layer at 500+ units. A capped pool of
/// GLB views (resolved per unit through ModelRegistry: TypeId / building Id with archetype fallback) plays
/// idle/move/fire for the units nearest the camera; the rest use batched hulls. Views track
/// smoothly along movement velocity and drive presentation-only motion: independent turret aim
/// at the attack target with barrel recoil on shots, rotor spin, hover bob, air banking,
/// vehicle pitch tilt on start/stop, and smooth construction rise.
/// Combat feedback (faction-coloured tracers, explosions, death topples) comes from SimEvents
/// when the host wires Events, and from snapshot diffs otherwise. FogOfWarOverlay hides unseen
/// cells and cloaked or hidden enemies (F6 toggles the overlay). Interpolation uses
/// double-buffered per-tick snapshots and Main.DrawAlpha. It never mutates sim state.</summary>
public partial class UnitRenderer : Node3D
{
    public UnitStore Units = null!;
    public IReadOnlyDictionary<EntityId, Rts.Sim.Orders.MoveOrder>? Orders;
    public Func<IReadOnlyCollection<int>>? SelectedIds;
    public Func<int, Vector3?>? TargetPos;
    /// <summary>Optional event source (wire to SimWorld.Events after each step). Null = infer
    /// fire / hit / death from snapshot diffs, per docs/slice-5-vfx-spec.md.</summary>
    public Func<IReadOnlyList<SimEvent>>? Events;
    /// <summary>The faction whose eyes the renderer uses: fog, and hiding unseen enemies.</summary>
    public int LocalFaction = 0;
    /// <summary>Map size in cells; sizes the fog grid and overlay.</summary>
    public Vector2I MapCells = new(48, 32);
    /// <summary>Optional map reference so amphibious/hovercraft smoothly match water vs land elevation.</summary>
    public GameMap? Map;
    /// <summary>Footprint in cells of a building id, for sizing its model. Null = 1x1.</summary>
    public Func<string, Vector2I>? FootprintOf;
    /// <summary>`--lineup`: draw everything (no fog, no model limit), label each model and play its
    /// clips in turn.</summary>
    public bool Lineup;

    private const int AnimatedPoolCap = 160;
    private const float OffscreenPoolPenalty = 1_000_000f;
    private const float PoolHysteresisFactor = 0.72f; // ~15% radius bonus for already-pooled views
    private const float AirAltitude = 2.2f;
    private const float InfantryRadius = 0.6f;
    private const float RotorSpinRadPerSec = 14f;
    /// <summary>TODO-04: crossfade seconds between locomotion-style clips (idle/move/harvest/work).</summary>
    private const float ClipFadeSeconds = 0.12f;
    /// <summary>TODO-04: hard ceiling for a lingering death view, even if its clip misbehaves.</summary>
    private const float DeathViewMaxLife = 3f;

    private readonly Dictionary<int, Vector3>[] _snapshots = { new(), new() };
    private readonly Dictionary<int, UnitView> _views = new();
    private readonly Dictionary<(PackedScene Scene, int Faction, string SizingKey), Stack<UnitView>> _recycledViews = new();
    private int _recycledCount;
    private readonly Dictionary<int, int> _lastCooldown = new();
    private readonly Dictionary<int, Fix64> _lastHp = new();
    private readonly Dictionary<int, int> _lastPulses = new();
    private readonly Dictionary<int, int> _buildTotal = new();
    private readonly Dictionary<int, float> _buildRise = new();
    private readonly Dictionary<int, float> _repairFxUntil = new();
    private readonly Dictionary<int, float> _surfaceY = new();
    private readonly Dictionary<int, Vector3> _lastPos = new();
    private readonly Dictionary<int, float> _lastYaw = new();
    private readonly Dictionary<int, Look> _lastLook = new();
    private readonly List<(Unit Unit, Vector3 Position, PackedScene? Scene)> _visibleUnits = new();
    private readonly List<(int Id, float Dist)> _animCandidates = new();
    private readonly List<int> _scratchIds = new();
    private readonly HashSet<int> _animSet = new();
    private readonly HashSet<int> _liveIds = new();
    private readonly HashSet<int> _shotCued = new();
    private readonly HashSet<int> _shotTargets = new();
    private readonly HashSet<int> _deathCued = new();
    private readonly HashSet<int> _deployPlayed = new();
    private readonly HashSet<int> _deadIds = new();
    private readonly HashSet<int> _wasDeadIds = new();
    private readonly Dictionary<int, UnitView> _deadViews = new();
    private LineBatch _targetLines = null!, _channelBeams = null!, _waypointLines = null!;
    private Batch _hulls = null!, _rings = null!, _hpBack = null!, _hpFill = null!, _cargo = null!,
        _pips = null!, _phaseRings = null!, _cloakRings = null!, _buildings = null!, _footprints = null!, _waypointMarkers = null!;
    private RenderVisibility _fog = null!;
    private FogOfWarOverlay _fogOverlay = null!;
    private CombatFeedback _fx = null!;
    private int _lastTick = -1;
    private int _tick;
    private float _time;

    public FogOfWarOverlay Fog => _fogOverlay;
    /// <summary>Read-only view of the fog / visibility grid for HUDs and tests.</summary>
    public RenderVisibility Visibility => _fog;
    internal Batch HullsForTest => _hulls;
    internal Batch BuildingsForTest => _buildings;
    internal CombatFeedback FxForTest => _fx;
    internal UnitView? ViewForTest(int id) => _views.GetValueOrDefault(id) ?? _deadViews.GetValueOrDefault(id);

    private readonly record struct Look(float Radius, int Faction, bool Building, bool Air);

    /// <summary>Skeleton3D bone binding captured from rest pose so turret yaw, barrel recoil,
    /// and rotor spin work in any Blender/glTF bone axis convention.</summary>
    internal sealed class BoneHook
    {
        public required Skeleton3D Skeleton { get; init; }
        public required int BoneIndex { get; init; }
        public required Transform3D Rest { get; init; }
        public required Quaternion RestRotation { get; init; }
        public required Vector3 UpInParent { get; init; }
        public required Vector3 BackInParent { get; init; }
    }

    /// <summary>Applies procedural turret/barrel/rotor bone poses right after AnimationPlayer
    /// writes keyframes to Skeleton3D in live SceneTree frames.</summary>
    private sealed partial class SkeletonHookModifier : SkeletonModifier3D
    {
        public UnitView? View;
        public override void _ProcessModificationWithDelta(double delta)
        {
            if (View != null) ApplyBoneHooks(View);
        }
    }

    /// <summary>One pooled GLB view plus its presentation-only motion state.</summary>
    public sealed class UnitView
    {
        public required Node3D Root { get; init; }
        public required Node3D Model { get; init; }
        internal PackedScene? SourceScene { get; init; }
        internal int Faction { get; init; }
        internal string SizingKey { get; init; } = "";
        public AnimationPlayer? Animator { get; init; }
        public Node3D? Turret { get; set; }
        public Node3D? Barrel { get; set; }
        public Node3D? Rotor { get; set; }
        internal BoneHook? TurretBone { get; set; }
        internal BoneHook? BarrelBone { get; set; }
        internal List<BoneHook> RotorBones { get; } = new();
        /// <summary>Procedural active-building parts: Radar / Dish nodes spin slowly on Y;
        /// Core / Crystal nodes hover gently and spin (TODO-04).</summary>
        internal List<Node3D> ActiveSpin { get; } = new();
        internal List<Node3D> ActiveHover { get; } = new();
        public Vector3 BarrelRest { get; set; }
        /// <summary>Unit barrel-back direction (+bore reversed) in the barrel's PARENT frame,
        /// captured at creation. The barrel may be nested under the turret, so the recoil offset
        /// must be parent-local, not hull-space (GRY-931).</summary>
        public Vector3 BarrelBack { get; set; } = Vector3.Back;
        public Vector3 ModelRest { get; init; }
        public bool Dark { get; set; }
        public float Yaw { get; set; }
        public float PrevYaw { get; set; }
        public float TurretYaw { get; set; }
        public float RotorYaw { get; set; }
        public float Recoil { get; set; }
        public float Bank { get; set; }
        public float Pitch { get; set; }
        public float PrevSpeed { get; set; }
        internal float SmoothedSpeed { get; set; }
        public float Rise { get; set; } = 1f;
        public float BobPhase { get; set; }
        /// <summary>Renderer _time when the unit died; the view lives on until the optional
        /// one-shot death clip finishes (TODO-04). 0 = alive.</summary>
        internal float DeathAt { get; set; }
    }

    public static Vector3 ToWorld(Fix64 mapX, Fix64 mapY) =>
        new((float)mapX.ToDouble(), 0, (float)mapY.ToDouble());

    /// <summary>Presentation surface Y for a unit: ships float at ocean WaterLevel (passing cleanly
    /// beneath high-clearance bridges), submerged subs ride just under WaterLevel, hovercraft match
    /// land or water surface, and land/buildings sit flush at y=0.</summary>
    public static float SurfaceY(Unit unit, GameMap? map = null)
    {
        if (unit.Domain == MoveDomain.Naval)
            return unit.Armor == ArmorClass.Submerged
                ? Rts.Game.World.TerrainBuilder.WaterLevel - 0.35f
                : Rts.Game.World.TerrainBuilder.WaterLevel;
        if (map != null && (unit.Domain == MoveDomain.Hover || unit.Building != null))
        {
            var cx = GameMap.CellOf(unit.Position.X);
            var cy = GameMap.CellOf(unit.Position.Y);
            if (map.InBounds(cx, cy) && map.TerrainAt(cx, cy) == Terrain.Water)
                return unit.Domain == MoveDomain.Hover
                    ? Rts.Game.World.TerrainBuilder.WaterLevel + 0.16f
                    : Rts.Game.World.TerrainBuilder.WaterLevel;
        }
        return 0f;
    }

    public static Vector3 ToWorld(Unit unit, GameMap? map = null)
    {
        var y = SurfaceY(unit, map) + (unit.Domain == MoveDomain.Air ? AirAltitude : 0f);
        return new Vector3((float)unit.Position.X.ToDouble(), y, (float)unit.Position.Y.ToDouble());
    }

    public override void _Ready()
    {
        _fog = new RenderVisibility(MapCells.X, MapCells.Y);
        _fogOverlay = new FogOfWarOverlay { Name = "FogOfWar" };
        AddChild(_fogOverlay);
        _fogOverlay.Configure(_fog);
        _fx = new CombatFeedback(this);

        var tinted = RenderMaterials.Tinted(true);
        var lit = RenderMaterials.Lit();
        _hulls = new Batch(this, new CapsuleMesh { Radius = 0.28f, Height = 1.35f }, lit, 128, name: "BatchHulls");
        _rings = new Batch(this, new TorusMesh { InnerRadius = 0.32f, OuterRadius = 0.38f, Rings = 32, RingSegments = 6 }, tinted, 32, shadows: false);
        _hpBack = new Batch(this, new BoxMesh { Size = new Vector3(0.74f, 0.090f, 0.024f) }, tinted, 64, shadows: false);
        _hpFill = new Batch(this, new BoxMesh { Size = new Vector3(0.70f, 0.062f, 0.044f) }, tinted, 64, shadows: false);
        _cargo = new Batch(this, new BoxMesh { Size = new Vector3(0.26f, 0.26f, 0.26f) }, lit, 32, shadows: false);
        _pips = new Batch(this, new BoxMesh { Size = new Vector3(0.13f, 0.13f, 0.13f) }, tinted, 32, shadows: false);
        _phaseRings = new Batch(this, new TorusMesh { InnerRadius = 0.34f, OuterRadius = 0.40f, Rings = 24, RingSegments = 6 }, tinted, 16, shadows: false);
        _cloakRings = new Batch(this, new TorusMesh { InnerRadius = 0.36f, OuterRadius = 0.44f, Rings = 24, RingSegments = 6 }, tinted, 16, shadows: false);
        _buildings = new Batch(this, new BoxMesh { Size = Vector3.One }, lit, 16);
        _footprints = new Batch(this, new PlaneMesh { Size = Vector2.One }, tinted, 16, shadows: false);
        _targetLines = new LineBatch(this, RenderMaterials.Tinted(true));
        _channelBeams = new LineBatch(this, RenderMaterials.Tinted(true));
        _waypointLines = new LineBatch(this, RenderMaterials.Tinted(true));
        _waypointMarkers = new Batch(this, new TorusMesh { InnerRadius = 0.24f, OuterRadius = 0.34f, Rings = 24, RingSegments = 6 }, tinted, 32, shadows: false);
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F6 })
            _fogOverlay.Toggle();
    }

    /// <summary>Capture one completed fixed-step snapshot for render interpolation, optionally
    /// refresh fog, and turn this tick's events / state diffs into combat feedback.</summary>
    public void CaptureSnapshot(int tick, bool refreshFog = true)
    {
        var buffer = _snapshots[tick % 2];
        buffer.Clear();
        var list = Units.Units;
        for (var i = 0; i < list.Count; i++)
        {
            var unit = list[i];
            var pos = new Vector3((float)unit.Position.X.ToDouble(), SurfaceY(unit, Map), (float)unit.Position.Y.ToDouble());
            buffer[unit.Id.Value] = pos;
            _lastPos[unit.Id.Value] = pos;
            _lastLook[unit.Id.Value] = new Look((float)unit.Radius.ToDouble(), unit.Faction,
                unit.Building != null, unit.Domain == MoveDomain.Air);
        }
        _lastTick = tick;
        _tick = tick;
        if (refreshFog)
        {
            _fog.LocalFaction = LocalFaction;
            _fog.Rebuild(Units);
            _fogOverlay.Refresh();
        }
        IngestEvents();
        IngestDiffs();
    }

    private readonly List<SimEvent> _noticed = new();
    /// <summary>This tick's events the player may know about: shots and deaths only where they can see
    /// them, everything else as it is. The sound follows this list.</summary>
    public IReadOnlyList<SimEvent> NoticedEvents => _noticed;

    private bool CanSee(Vector3 pos) => _fog.CellVisible((int)Math.Floor(pos.X), (int)Math.Floor(pos.Z));

    private Vector3 VisualPos(int id, Vector3 ground) =>
        _lastLook.TryGetValue(id, out var look) && look.Air ? ground + Vector3.Up * AirAltitude : ground;

    private void IngestEvents()
    {
        _shotCued.Clear(); _shotTargets.Clear(); _deathCued.Clear(); _noticed.Clear();
        var evs = Events?.Invoke();
        if (evs == null) return;
        foreach (var e in evs)
        {
            switch (e.Kind)
            {
                case SimEventKind.Shot:
                    _shotCued.Add(e.Subject.Value);
                    if (_lastPos.TryGetValue(e.Subject.Value, out var from) && _lastPos.TryGetValue(e.Target.Value, out var to))
                    {
                        _shotTargets.Add(e.Target.Value);
                        if (!CanSee(from) && !CanSee(to)) break; // a fight in the fog stays there
                        _noticed.Add(e);
                        var a = VisualPos(e.Subject.Value, from) + Vector3.Up * 1.0f;
                        var b = VisualPos(e.Target.Value, to) + Vector3.Up * 0.9f;
                        _fx.Tracer(a, b, RenderPalette.TracerFor(ShooterFaction(e)));
                        _fx.MuzzleFlash(a, (b - a).Normalized());
                        _fx.HitSpark(b);
                    }
                    break;
                case SimEventKind.Death:
                    _deathCued.Add(e.Subject.Value);
                    if (DeathCue(e.Subject.Value)) _noticed.Add(e);
                    break;
                default:
                    _noticed.Add(e);
                    break;
            }
        }
    }

    /// <summary>Tracer hue follows the shooter: the event's faction when set, else the shooter
    /// unit's faction (read-only lookup).</summary>
    private int ShooterFaction(SimEvent e) =>
        e.Faction >= 0 ? e.Faction : Units.Find(e.Subject)?.Faction ?? -1;

    private void IngestDiffs()
    {
        _liveIds.Clear();
        _wasDeadIds.Clear(); // last tick's corpses, for spotting the ones that vanish this tick
        foreach (var id in _deadIds) _wasDeadIds.Add(id);
        _deadIds.Clear();
        foreach (var unit in Units.Units)
        {
            var id = unit.Id.Value;
            _liveIds.Add(id);
            // TODO-04: finished construction disarms the deploy one-shot, so a recycled
            // entity id (new match on a live renderer) can play it again when fresh.
            if (unit.Building is { ConstructionRemaining: 0 }) _deployPlayed.Remove(id);
            var pos = _lastPos[id];
            if (unit.Hp <= Fix64.Zero) _deadIds.Add(id); // death-clip candidate for the draw pass

            if (_lastHp.TryGetValue(id, out var oldHp))
            {
                if (unit.Hp < oldHp && !_shotTargets.Contains(id) && CanSee(pos))
                    _fx.HitSpark(VisualPos(id, pos) + Vector3.Up * 0.9f);
                else if (unit.Hp > oldHp && unit.Building is { ConstructionRemaining: 0 })
                    _repairFxUntil[id] = _time + 0.65f;
            }
            _lastHp[id] = unit.Hp;

            var oldCd = _lastCooldown.GetValueOrDefault(id, 0);
            // A shot resets the cooldown upward. CombatSystem decrements and resets in the same
            // tick, so a repeat shot reads as positive-to-positive (e.g. 1 → 10); any increase
            // is a reset. The _shotCued guard keeps an explicit Shot event from cueing twice.
            if (unit.CooldownRemaining > oldCd && !_shotCued.Contains(id))
            {
                _shotCued.Add(id); // cue the fire clip too; _lastCooldown is overwritten below
                var from = VisualPos(id, pos) + Vector3.Up * 1.0f;
                if (CanSee(pos)) _fx.MuzzleFlash(from, Vector3.Zero);
                if (CanSee(pos) && unit.TargetId != EntityId.None && _lastPos.TryGetValue(unit.TargetId.Value, out var target))
                    _fx.Tracer(from, VisualPos(unit.TargetId.Value, target) + Vector3.Up * 0.9f, RenderPalette.TracerFor(unit.Faction));
            }
            _lastCooldown[id] = unit.CooldownRemaining;

            var pulses = unit.PulsesLeft;
            if (_lastPulses.TryGetValue(id, out var lastPulses) && pulses < lastPulses)
            {
                var radius = (float)unit.Ability.StrikeRadius.ToDouble();
                _fx.Explosion(ToWorld(unit.StrikeAt.X, unit.StrikeAt.Y) + Vector3.Up * 0.3f, radius > 0.5f ? radius : 2.5f);
            }
            _lastPulses[id] = pulses;
        }

        foreach (var id in _lastHp.Keys)
            if (!_liveIds.Contains(id) && !_deathCued.Contains(id))
                DeathCue(id);

        PruneStale(_lastHp, _liveIds);
        PruneStale(_lastCooldown, _liveIds);
        PruneStale(_lastPulses, _liveIds);
        PruneStale(_lastLook, _liveIds);
        PruneStale(_lastPos, _liveIds);
        PruneStale(_lastYaw, _liveIds);
        PruneStale(_buildRise, _liveIds);
        PruneStale(_repairFxUntil, _liveIds);
        PruneStale(_surfaceY, _liveIds);
    }

    private void PruneStale<T>(Dictionary<int, T> dict, HashSet<int> keep)
    {
        if (dict.Count == 0) return;
        _scratchIds.Clear();
        foreach (var id in dict.Keys)
            if (!keep.Contains(id)) _scratchIds.Add(id);
        for (var i = 0; i < _scratchIds.Count; i++)
            dict.Remove(_scratchIds[i]);
    }

    /// <summary>Infantry fall; vehicles, buildings and superweapon strikes explode; a destroyed
    /// building also sinks into rubble (TODO-04 BuildingCollapse). Only plays where the local
    /// faction could see the death; false when it could not.</summary>
    private bool DeathCue(int id)
    {
        if (!_lastLook.TryGetValue(id, out var look) || !_lastPos.TryGetValue(id, out var pos)) return false;
        if (look.Faction != LocalFaction && !CanSee(pos)) return false;
        var vpos = look.Air ? pos + Vector3.Up * AirAltitude : pos;
        if (look.Building)
        {
            _fx.Explosion(vpos + Vector3.Up * 0.3f, Mathf.Max(0.8f, look.Radius * 2.2f));
            _fx.BuildingCollapse(vpos, Mathf.Max(1f, look.Radius * 2f));
        }
        else if (look.Radius >= InfantryRadius || look.Air)
            _fx.Explosion(vpos + Vector3.Up * 0.3f, Mathf.Max(0.8f, look.Radius * 2.2f));
        else
            _fx.DeathTopple(vpos, 0f, RenderPalette.Faction(look.Faction));
        return true;
    }

    public Vector2 ScreenPosition(Vector2 screenPoint, RtsCamera camera)
    {
        var ground = camera.GroundPointAt(screenPoint);
        return ground.HasValue ? new Vector2(ground.Value.X, ground.Value.Z) : Vector2.Zero;
    }

    public override void _Process(double delta)
    {
        if (Units == null || _lastTick < 0) return;
        var probe = Stopwatch.StartNew();
        var dt = Mathf.Min((float)delta, 0.1f);
        _time += dt;
        var blend = Mathf.Clamp((float)Main.DrawAlpha, 0f, 1f);
        var previous = _snapshots[(_lastTick + 1) % 2];
        var current = _snapshots[_lastTick % 2];
        var selected = SelectedIds?.Invoke();
        var camera = GetViewport()?.GetCamera3D();
        var camPos = camera?.GlobalPosition ?? Vector3.Zero;

        _scratchIds.Clear();
        foreach (var id in _views.Keys)
        {
            var unit = Units.Find(new EntityId(id));
            // TODO-04: a vanished unit with a death clip keeps its view for the death playback.
            if (unit == null || !IsShown(unit))
            {
                if ((_deadIds.Contains(id) || _wasDeadIds.Contains(id))
                    && _views[id].Animator?.HasAnimation("death") == true)
                    _views[id].DeathAt = _time;
                else
                    _scratchIds.Add(id);
            }
        }
        for (var i = 0; i < _scratchIds.Count; i++) RemoveView(_scratchIds[i]);

        // TODO-04: retire death views once their one-shot death clip has finished.
        if (_deadViews.Count > 0)
        {
            _scratchIds.Clear();
            foreach (var (id, view) in _deadViews)
                if (view.Animator is { } ap && (!ap.IsPlaying() || _time - view.DeathAt > DeathViewMaxLife))
                    _scratchIds.Add(id);
            foreach (var id in _scratchIds)
            {
                var dead = _deadViews[id];
                _deadViews.Remove(id);
                dead.DeathAt = 0f;
                dead.Root.QueueFree();
            }
        }

        // Pass 1: single visibility + interpolation + SceneForUnit pass. Every visible building with
        // a resolved GLB always keeps its model (never evicted into a fallback cube by nearby units);
        // mobile units share the frustum-prioritized pool with distance hysteresis.
        _visibleUnits.Clear();
        _animCandidates.Clear();
        _animSet.Clear();
        var unitList = Units.Units;
        for (var i = 0; i < unitList.Count; i++)
        {
            var unit = unitList[i];
            var id = unit.Id.Value;
            if (!current.TryGetValue(id, out var position)) continue;
            if (!IsShown(unit)) continue;
            if (previous.TryGetValue(id, out var oldPosition))
                position = oldPosition.Lerp(position, blend);
            if (unit.Domain == MoveDomain.Hover)
            {
                var targetSy = SurfaceY(unit, Map);
                if (!_surfaceY.TryGetValue(id, out var curSy)) curSy = targetSy;
                curSy = Mathf.Lerp(curSy, targetSy, 1f - Mathf.Exp(-7f * dt));
                _surfaceY[id] = curSy;
                position.Y = curSy;
            }
            _lastPos[id] = position;

            var scene = SceneForUnit(unit);
            _visibleUnits.Add((unit, position, scene));
            if (scene != null)
            {
                if (unit.Building != null)
                {
                    if (Lineup || !Rts.Game.World.OilRigVisuals.HandlesUnit(unit))
                        _animSet.Add(id);
                }
                else
                {
                    var distSq = camPos.DistanceSquaredTo(position);
                    if (_views.ContainsKey(id)) distSq *= PoolHysteresisFactor;
                    if (camera != null && !camera.IsPositionInFrustum(position)) distSq += OffscreenPoolPenalty;
                    _animCandidates.Add((id, distSq));
                }
            }
        }
        _animCandidates.Sort((a, b) => a.Dist.CompareTo(b.Dist));
        var poolCount = Math.Min(Lineup ? int.MaxValue : AnimatedPoolCap, _animCandidates.Count);
        for (var i = 0; i < poolCount; i++)
            _animSet.Add(_animCandidates[i].Id);
        _scratchIds.Clear();
        foreach (var viewId in _views.Keys)
            if (!_animSet.Contains(viewId)) _scratchIds.Add(viewId);
        for (var i = 0; i < _scratchIds.Count; i++) RemoveView(_scratchIds[i]);

        // Pass 2: draw every visible unit from the cached pass-1 list into its layer.
        _hulls.Begin(); _rings.Begin(); _hpBack.Begin(); _hpFill.Begin(); _cargo.Begin();
        _pips.Begin(); _phaseRings.Begin(); _cloakRings.Begin(); _buildings.Begin(); _footprints.Begin();
        _targetLines.Begin(); _channelBeams.Begin(); _waypointLines.Begin(); _waypointMarkers.Begin();

        for (var i = 0; i < _visibleUnits.Count; i++)
        {
            var (unit, ground, scene) = _visibleUnits[i];
            var id = unit.Id.Value;
            var altitude = unit.Domain == MoveDomain.Air ? AirAltitude : 0f;
            var position = ground + Vector3.Up * altitude;

            var vx = (float)unit.Velocity.X.ToDouble();
            var vy = (float)unit.Velocity.Y.ToDouble();
            var moving = vx * vx + vy * vy > 0.0001f;
            var yaw = moving ? Mathf.Atan2(-vx, -vy) : _lastYaw.GetValueOrDefault(id, 0f);
            if (moving) _lastYaw[id] = yaw;
            var isSelected = selected?.Contains(id) == true;
            var fraction = unit.MaxHp.Raw <= 0 ? 1.0f : Mathf.Clamp((float)(unit.Hp.ToDouble() / unit.MaxHp.ToDouble()), 0f, 1f);
            var damaged = fraction < 0.999f;

            if (unit.Building is { } building)
            {
                if (!Lineup && Rts.Game.World.OilRigVisuals.HandlesUnit(unit))
                {
                    // Drawn by dedicated 3D OilRigVisuals (with capture ring & animated derrick);
                    // still let UnitRenderer draw selection ring and HP bar below.
                    if (_views.ContainsKey(id)) RemoveView(id);
                }
                else
                {
                    var cells = FootprintOf?.Invoke(building.Id) ?? Vector2I.One;
                    const float size = 2.4f; // a box stand-in is about two cells high whatever its footprint
                    if (!_buildTotal.TryGetValue(id, out var total) || building.ConstructionRemaining > total)
                        _buildTotal[id] = Math.Max(1, building.ConstructionRemaining);
                    total = _buildTotal[id];
                    // a building being sold sinks the way it rose
                    var progress = building.SellLeft > 0 ? (float)building.SellLeft / Rts.Sim.Production.ProductionSystem.SellTicks
                        : 1f - Mathf.Clamp((float)building.ConstructionRemaining / total, 0f, 1f);
                    // Smooth rise: the sim progress is a coarse tick countdown; ease the drawn height.
                    if (!_buildRise.TryGetValue(id, out var rise)) rise = progress;
                    rise = Mathf.Lerp(rise, progress, 1f - Mathf.Exp(-3f * dt));
                    _buildRise[id] = rise;
                    var height = building.Wrecked ? 0.35f : Mathf.Lerp(0.15f, size * 0.8f, rise);
                    if (_animSet.Contains(id))
                    {
                        // GRY-931: the building id resolved to a GLB — draw the model view and use
                        // the eased rise as a Y scale instead of always drawing the batched box.
                        if (!_views.TryGetValue(id, out var view))
                        {
                            view = AcquireView(unit, 0f, scene);
                            _views.Add(id, view);
                        }
                        view.Root.Position = ground;
                        SetDark(view, building.Off);
                        view.Model.Scale = new Vector3(1f, Mathf.Max(0.05f, height / (size * 0.8f)), 1f);
                        UpdateView(view, unit, ground, 0f, false, dt);
                        UpdateAnimation(view.Animator, unit, false);
                        // TODO-04: Radar/Dish spin and Core/Crystal hover run only while working.
                        UpdateActiveParts(view, !unit.IsDown(_tick) && building.ConstructionRemaining == 0, dt);
                    }
                    else
                    {
                        var color = building.Wrecked ? new Color(0.4f, 0.38f, 0.36f) : RenderPalette.Faction(unit.Faction);
                        if (building.Off) color = color.Darkened(0.65f);
                        _buildings.Add(new Transform3D(Basis.FromScale(new Vector3(cells.X * 0.92f, height, cells.Y * 0.92f)), ground + Vector3.Up * (height / 2f)), color);
                    }
                    if (building.ConstructionRemaining > 0)
                        _footprints.Add(new Transform3D(Basis.FromScale(new Vector3(cells.X + 0.6f, 1f, cells.Y + 0.6f)), ground + Vector3.Up * 0.03f),
                            RenderPalette.PhaseRing with { A = 0.5f });
                }
            }
            else if (_animSet.Contains(id) || _deadViews.ContainsKey(id))
            {
                if (!_views.TryGetValue(id, out var view))
                {
                    if (!_deadViews.TryGetValue(id, out view))
                    {
                        view = AcquireView(unit, yaw, scene);
                        _views.Add(id, view);
                    }
                }
                view.Root.Position = position;
                UpdateView(view, unit, position, yaw, moving, dt);
                UpdateAnimation(view.Animator, unit, moving);
            }
            else
            {
                _hulls.Add(new Transform3D(new Basis(Quaternion.FromEuler(new Vector3(0, yaw, 0))), position + Vector3.Up * 0.68f),
                    RenderPalette.Faction(unit.Faction));
            }

            if (isSelected)
                _rings.Add(new Transform3D(Basis.Identity, ground + Vector3.Up * 0.035f), RenderPalette.Selection(unit.Faction));
            var barCells = unit.Building is { } bar && FootprintOf != null ? FootprintOf(bar.Id) : Vector2I.One;
            var barHeight = altitude + ModelSizing.BarHeight(unit, barCells);
            var isRepairing = unit.Building is { ConstructionRemaining: 0 } rb
                && (rb.SelfRepairing || (_repairFxUntil.TryGetValue(id, out var repUntil) && _time <= repUntil));
            if (damaged || isSelected || isRepairing)
            {
                var barScale = unit.Building != null ? Mathf.Clamp(Mathf.Max(barCells.X, barCells.Y) * 0.55f, 1.0f, 2.6f) : 1.0f;
                var barPos = ground + Vector3.Up * barHeight;
                _hpBack.Add(new Transform3D(Basis.FromScale(new Vector3(barScale, 1f, 1f)), barPos), new Color(0.06f, 0.07f, 0.08f, 0.92f));
                if (fraction > 0.001f)
                {
                    _hpFill.Add(
                        new Transform3D(Basis.FromScale(new Vector3(fraction * barScale, 1f, 1f)), barPos + new Vector3(-0.35f * barScale * (1f - fraction), 0, 0)),
                        RenderPalette.Health(fraction));
                }
            }
            if (isRepairing)
                DrawRepairIndicator(ground, barHeight, barCells);
            if (unit.Carrying && unit.Load > 0)
                _cargo.Add(new Transform3D(Basis.Identity, position + Vector3.Up * 1.15f), RenderPalette.Cargo);
            if (unit.IsMarked(_tick) && unit.MarkedBy == LocalFaction)
                _pips.Add(new Transform3D(Basis.FromScale(new Vector3(1f, 1.6f, 1f)), position + Vector3.Up * 2.35f), RenderPalette.MarkPip);
            if (unit.Phases && unit.IsPhased(_tick))
                _phaseRings.Add(new Transform3D(Basis.Identity, ground + Vector3.Up * 0.05f), RenderPalette.PhaseRing);
            if (unit.Cloaked && unit.Faction != LocalFaction)
                _cloakRings.Add(new Transform3D(Basis.Identity, ground + Vector3.Up * 0.045f), RenderPalette.CloakRing);
            if (unit.ChannelTicks > 0 && unit.ChannelNeed > 0 &&
                unit.TargetId != EntityId.None && _lastPos.TryGetValue(unit.TargetId.Value, out var beam))
                _channelBeams.Add(position + Vector3.Up * 1.4f, beam + Vector3.Up * 0.6f, RenderPalette.ChannelBeam);
            if (unit.TargetId.Value >= 0)
            {
                Vector3? target = _lastPos.TryGetValue(unit.TargetId.Value, out var interpTarget)
                    ? VisualPos(unit.TargetId.Value, interpTarget)
                    : TargetPos?.Invoke(unit.TargetId.Value);
                if (target.HasValue)
                    _targetLines.Add(position + Vector3.Up * 0.18f, target.Value + Vector3.Up * 0.18f, RenderPalette.TargetLine);
            }
            if (isSelected && unit.Faction == LocalFaction)
                DrawSelectedOrder(unit, position);
        }

        // Draw active superweapon strike warning rings even when the enemy silo itself is in fog.
        for (var i = 0; i < unitList.Count; i++)
        {
            var sw = unitList[i];
            if (sw.Hp.Raw > 0 && sw.StrikeTick > 0 && sw.Ability.IsSuperweapon)
                DrawStrikeTarget(sw);
        }

        _hulls.End(); _rings.End(); _hpBack.End(); _hpFill.End(); _cargo.End();
        _pips.End(); _phaseRings.End(); _cloakRings.End(); _buildings.End(); _footprints.End();
        _targetLines.End(); _channelBeams.End(); _waypointLines.End(); _waypointMarkers.End();
        var fxSw = Stopwatch.StartNew();
        _fx.Advance(delta);
        fxSw.Stop();
        RenderProbe.Ema(ref RenderProbe.RendererMs, probe.Elapsed.TotalMilliseconds);
        RenderProbe.Ema(ref RenderProbe.FxMs, fxSw.Elapsed.TotalMilliseconds);
    }

    private static readonly Color WaypointMoveColor = new(0.30f, 0.90f, 0.72f, 0.95f);
    private static readonly Color WaypointAttackColor = new(1.00f, 0.42f, 0.32f, 0.95f);
    private static readonly Color WaypointTaskColor = new(0.96f, 0.78f, 0.30f, 0.95f);
    private static readonly Color RallyLineColor = new(0.35f, 0.72f, 1.00f, 0.95f);

    private float WaypointY(FixVec2 pt, MoveDomain domain)
    {
        if (domain == MoveDomain.Air) return AirAltitude + 0.22f;
        if (domain == MoveDomain.Naval) return Rts.Game.World.TerrainBuilder.WaterLevel + 0.24f;
        if (domain == MoveDomain.Hover && Map != null)
        {
            var cx = GameMap.CellOf(pt.X);
            var cy = GameMap.CellOf(pt.Y);
            if (Map.InBounds(cx, cy) && Map.TerrainAt(cx, cy) == Terrain.Water)
                return Rts.Game.World.TerrainBuilder.WaterLevel + 0.32f;
        }
        return 0.22f;
    }

    private void DrawSelectedOrder(Unit unit, Vector3 position)
    {
        if (unit.Building is { Rally: { } rally })
        {
            var ry = Map != null && Map.InBounds(GameMap.CellOf(rally.X), GameMap.CellOf(rally.Y))
                && Map.TerrainAt(GameMap.CellOf(rally.X), GameMap.CellOf(rally.Y)) == Terrain.Water
                ? Rts.Game.World.TerrainBuilder.WaterLevel + 0.26f
                : 0.24f;
            var start = position + Vector3.Up * 0.45f;
            var end = new Vector3((float)rally.X.ToDouble(), ry, (float)rally.Y.ToDouble());
            _waypointLines.Add(start, end, RallyLineColor);
            // Vertical rally beacon pin + base ring at the rally point
            _waypointLines.Add(end, end + Vector3.Up * 1.4f, RallyLineColor);
            _waypointMarkers.Add(new Transform3D(Basis.Identity, end), RallyLineColor);
            return;
        }
        if (unit.Building != null) return;

        if (Orders != null && Orders.TryGetValue(unit.Id, out var o))
        {
            var col = unit.AttackMoving
                ? WaypointAttackColor
                : (unit.BoardTarget != EntityId.None || unit.CaptureTarget != EntityId.None || unit.Harvest)
                    ? WaypointTaskColor
                    : WaypointMoveColor;
            var prev = position + Vector3.Up * 0.22f;
            if (o.Path.Count > 0 && o.Waypoint < o.Path.Count)
            {
                for (var i = o.Waypoint; i < o.Path.Count; i++)
                {
                    var node = o.Path[i];
                    var next = new Vector3((float)node.X.ToDouble(), WaypointY(node, unit.Domain), (float)node.Y.ToDouble());
                    _waypointLines.Add(prev, next, col);
                    prev = next;
                }
            }
            else
            {
                var next = new Vector3((float)o.Target.X.ToDouble(), WaypointY(o.Target, unit.Domain), (float)o.Target.Y.ToDouble());
                _waypointLines.Add(prev, next, col);
                prev = next;
            }
            _waypointMarkers.Add(new Transform3D(Basis.Identity, prev), col);
        }
        else if (unit.TargetId != EntityId.None && _lastPos.TryGetValue(unit.TargetId.Value, out var targetPos))
        {
            var end = VisualPos(unit.TargetId.Value, targetPos) + Vector3.Up * 0.22f;
            _waypointLines.Add(position + Vector3.Up * 0.22f, end, WaypointAttackColor);
            _waypointMarkers.Add(new Transform3D(Basis.Identity, end), WaypointAttackColor);
        }
    }

    private void DrawRepairIndicator(Vector3 ground, float barHeight, Vector2I cells)
    {
        var pulse = 0.65f + 0.35f * Mathf.Sin(_time * 7.5f);
        var ringCol = new Color(0.22f, 0.98f, 0.54f, 0.95f);
        var crossCol = new Color(0.32f, 1.00f, 0.62f, 0.98f);
        var rx = cells.X * 0.52f + 0.22f + 0.08f * pulse;
        var rz = cells.Y * 0.52f + 0.22f + 0.08f * pulse;
        const int segs = 20;
        for (var i = 0; i < segs; i++)
        {
            var a0 = Mathf.Tau * i / segs + _time * 0.9f;
            var a1 = Mathf.Tau * (i + 1) / segs + _time * 0.9f;
            var p0 = ground + new Vector3(Mathf.Cos(a0) * rx, 0.16f, Mathf.Sin(a0) * rz);
            var p1 = ground + new Vector3(Mathf.Cos(a1) * rx, 0.16f, Mathf.Sin(a1) * rz);
            _waypointLines.Add(p0, p1, ringCol);
        }

        // Bobbing & slowly spinning 3D repair cross (+) directly above the structure health bar
        var bob = 0.12f * Mathf.Sin(_time * 4.8f);
        var center = ground + Vector3.Up * (barHeight + 0.52f + bob);
        var arm = 0.30f;
        var ang = _time * 2.2f;
        var right = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * arm;
        var up = Vector3.Up * arm;
        // Draw crisp double-thickness plus sign so it reads cleanly from top-down RTS angles
        for (var o = -1; o <= 1; o++)
        {
            var offV = Vector3.Up * (o * 0.03f);
            var offH = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * (o * 0.03f);
            _waypointLines.Add(center - right + offV, center + right + offV, crossCol);
            _waypointLines.Add(center - up + offH, center + up + offH, crossCol);
        }
        // Small rising repair spark beacon ring
        var ringY = 0.20f + ((_time * 1.1f) % 1.0f) * Mathf.Max(1.0f, barHeight * 0.75f);
        _waypointMarkers.Add(new Transform3D(Basis.FromScale(new Vector3(rx * 0.75f, 1f, rz * 0.75f)), ground + Vector3.Up * ringY), ringCol);
    }

    private void DrawStrikeTarget(Unit sw)
    {
        var center = new Vector3((float)sw.StrikeAt.X.ToDouble(), 0.28f, (float)sw.StrikeAt.Y.ToDouble());
        var radius = Mathf.Max(2.0f, (float)sw.Ability.StrikeRadius.ToDouble());
        var pulse = 0.72f + 0.28f * Mathf.Sin(_time * 10f);
        var col = new Color(1.0f, 0.32f * pulse, 0.22f, 0.98f);
        const int segs = 24;
        for (var i = 0; i < segs; i++)
        {
            var a0 = Mathf.Tau * i / segs;
            var a1 = Mathf.Tau * (i + 1) / segs;
            var p0 = center + new Vector3(Mathf.Cos(a0) * radius, 0f, Mathf.Sin(a0) * radius);
            var p1 = center + new Vector3(Mathf.Cos(a1) * radius, 0f, Mathf.Sin(a1) * radius);
            _waypointLines.Add(p0, p1, col);
        }
        _waypointLines.Add(center + new Vector3(-radius * 0.4f, 0f, 0f), center + new Vector3(radius * 0.4f, 0f, 0f), col);
        _waypointLines.Add(center + new Vector3(0f, 0f, -radius * 0.4f), center + new Vector3(0f, 0f, radius * 0.4f), col);
        _waypointLines.Add(center, center + Vector3.Up * (6f + 2f * pulse), col);
        _waypointMarkers.Add(new Transform3D(Basis.Identity, center), col);
    }

    private bool IsShown(Unit unit) =>
        unit.Inside == EntityId.None
        && (Lineup
            || (unit.Building != null && unit.Ability.HoldCapture)
            || (!_fogOverlay.FogEnabled && unit.Building?.Id != "neutral-bridge-hut")
            || _fog.IsUnitVisible(unit, _tick));

    /// <summary>The GLB for a unit: buildings resolve through building-only fallbacks;
    /// mobile units resolve through ModelRegistry, then armor/domain archetypes without ever
    /// placing infantry GLBs on vehicles, hovercraft, naval vessels, submarines, or aircraft.
    /// Null = batched proxy hull.</summary>
    internal static PackedScene? SceneForUnit(Unit unit)
    {
        if (unit.Building is { } building) return ModelRegistry.ResolveBuilding(building.Id);
        var scene = ModelRegistry.Resolve(unit.TypeId);
        if (scene != null) return scene;
        var radius = (float)unit.Radius.ToDouble();
        if (unit.Armor == ArmorClass.Infantry && unit.Domain == MoveDomain.Land && radius < InfantryRadius)
            return InfantrySceneForFaction(unit.Faction);
        if (string.IsNullOrEmpty(unit.TypeId)) return null;
        if (unit.Domain == MoveDomain.Air) return ModelRegistry.SceneFor("bastion-gunship");
        if (unit.Domain == MoveDomain.Naval)
            return unit.Armor == ArmorClass.Submerged ? null : ModelRegistry.SceneFor("gunboat");
        if (unit.Domain == MoveDomain.Land && unit.Armor == ArmorClass.Heavy)
            return ModelRegistry.SceneFor(unit.Faction == 1 ? "bulwark" : "lancer-mbt");
        return null;
    }

    private static PackedScene? InfantrySceneForFaction(int faction) => faction switch
    {
        1 => ModelRegistry.SceneFor("conscript") ?? ModelRegistry.SceneFor("rifleman"),
        2 => ModelRegistry.SceneFor("adept") ?? ModelRegistry.SceneFor("rifleman"),
        _ => ModelRegistry.SceneFor("rifleman"),
    };

    /// <summary>Per-frame presentation motion on one GLB view: smooth hull yaw, independent
    /// turret aim at the attack target, barrel recoil on shot cues, rotor spin, hover bob,
    /// air banking from yaw rate, and vehicle pitch tilt on start / stop.</summary>
    private static readonly StandardMaterial3D OffOverlay = new()
    {
        AlbedoColor = new Color(0.01f, 0.012f, 0.02f, 0.72f),
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
    };

    /// <summary>Switched off: a dark film over the whole model, which also covers its lit parts.</summary>
    private static void SetDark(UnitView view, bool dark)
    {
        if (view.Dark == dark) return;
        view.Dark = dark;
        foreach (var node in view.Model.FindChildren("*", nameof(GeometryInstance3D), true, false).Prepend(view.Model))
            if (node is GeometryInstance3D mesh) mesh.MaterialOverlay = dark ? OffOverlay : null;
    }

    private void UpdateView(UnitView view, Unit unit, Vector3 position, float targetYaw, bool moving, float dt)
    {
        var speed = moving ? (float)Math.Sqrt((double)(unit.Velocity.X * unit.Velocity.X + unit.Velocity.Y * unit.Velocity.Y).ToDouble()) : 0f;

        if (moving) view.Yaw = Mathf.LerpAngle(view.Yaw, targetYaw, 1f - Mathf.Exp(-10f * dt));
        view.Root.Rotation = new Vector3(view.Pitch, view.Yaw, view.Bank);

        if (unit.Domain == MoveDomain.Land)
        {
            // Derive pitch tilt from smoothed velocity lag instead of raw 20 Hz finite differences
            // so start/stop tilt stays fluid across 60–144 FPS frames without tick-edge twitch.
            var smoothAlpha = 1f - Mathf.Exp(-10f * dt);
            view.SmoothedSpeed = Mathf.Lerp(view.SmoothedSpeed, speed, smoothAlpha);
            var pitchTarget = Mathf.Clamp(-(speed - view.SmoothedSpeed) * 0.08f, -0.12f, 0.12f);
            view.Pitch = Mathf.Lerp(view.Pitch, pitchTarget, 1f - Mathf.Exp(-8f * dt));
        }
        view.PrevSpeed = speed;

        if (unit.Domain == MoveDomain.Air)
        {
            var yawRate = moving ? WrapAngle(view.Yaw - view.PrevYaw) / Math.Max(dt, 1e-4f) : 0f;
            view.Bank = Mathf.Lerp(view.Bank, Mathf.Clamp(-yawRate * 0.25f, -0.5f, 0.5f), 1f - Mathf.Exp(-8f * dt));
        }
        view.PrevYaw = view.Yaw;

        if (unit.Domain == MoveDomain.Hover)
            view.Model.Position = view.ModelRest + Vector3.Up * (0.08f * Mathf.Sin(_time * 3f + view.BobPhase));

        if (view.Turret != null || view.TurretBone != null)
        {
            var aim = view.TurretYaw;
            // Model forward is -Z (docs/asset-pipeline.md): the turret's local -Z must point at
            // the target, so the hull-relative aim is atan2 of the negated delta (GRY-931).
            if (unit.TargetId != EntityId.None && _lastPos.TryGetValue(unit.TargetId.Value, out var targetPos))
                aim = WrapAngle(Mathf.Atan2(position.X - targetPos.X, position.Z - targetPos.Z) - view.Yaw);
            view.TurretYaw = Mathf.LerpAngle(view.TurretYaw, aim, 1f - Mathf.Exp(-8f * dt));
            if (view.Turret != null) view.Turret.Rotation = new Vector3(0, view.TurretYaw, 0);
        }
        if (view.Barrel != null || view.BarrelBone != null)
        {
            if (_shotCued.Contains(unit.Id.Value)) view.Recoil = 1f;
            // Recoil slides the barrel back along its bore in the barrel's own parent frame
            // (BarrelBack is parent-local, so nesting under the turret stays correct).
            if (view.Barrel != null)
                view.Barrel.Position = view.BarrelRest + view.BarrelBack * (0.18f * view.Recoil);
        }
        if (view.Recoil > 0f) view.Recoil = Math.Max(0f, view.Recoil - dt * 4f);
        if (view.Rotor != null) view.Rotor.Rotation += new Vector3(0, RotorSpinRadPerSec * dt, 0);
        if (view.RotorBones.Count > 0) view.RotorYaw = WrapAngle(view.RotorYaw + RotorSpinRadPerSec * dt);
        ApplyBoneHooks(view);
    }

    internal static void ApplyBoneHooks(UnitView view)
    {
        if (view.Turret == null && view.TurretBone is { } tb)
            tb.Skeleton.SetBonePoseRotation(tb.BoneIndex,
                new Quaternion(tb.UpInParent, view.TurretYaw) * tb.RestRotation);
        if (view.Barrel == null && view.BarrelBone is { } bb)
            bb.Skeleton.SetBonePosePosition(bb.BoneIndex,
                bb.Rest.Origin + bb.BackInParent * (0.18f * view.Recoil));
        if (view.Rotor == null && view.RotorBones.Count > 0)
            foreach (var rb in view.RotorBones)
                rb.Skeleton.SetBonePoseRotation(rb.BoneIndex,
                    new Quaternion(rb.UpInParent, view.RotorYaw) * rb.RestRotation);
    }

    /// <summary>TODO-04: procedural life on active buildings — Radar/Dish nodes turn slowly on Y,
    /// Core/Crystal nodes hover gently and spin. Idle buildings hold their rest pose.</summary>
    private void UpdateActiveParts(UnitView view, bool active, float dt)
    {
        foreach (var part in view.ActiveSpin)
            if (active) part.Rotation += new Vector3(0, 0.9f * dt, 0);
        foreach (var part in view.ActiveHover)
        {
            if (!active) { part.Position = Vector3.Zero; continue; }
            part.Position = new Vector3(0, 0.06f + 0.05f * Mathf.Sin(_time * 1.6f + view.BobPhase), 0);
            part.Rotation += new Vector3(0, 0.5f * dt, 0);
        }
    }

    private static float WrapAngle(float angle)
    {
        angle += Mathf.Pi;
        angle -= Mathf.Tau * Mathf.Floor(angle / Mathf.Tau);
        return angle - Mathf.Pi;
    }

    private void RemoveView(int id)
    {
        var view = _views[id];
        _views.Remove(id);
        _lastCooldown.Remove(id);

        // TODO-04: a unit that died with a death clip keeps its view until the one-shot finishes.
        if (view.DeathAt > 0f && view.Animator != null && view.Animator.HasAnimation("death")
            && _deadViews.Count < AnimatedPoolCap)
        {
            _deadViews[id] = view;
            return;
        }
        view.DeathAt = 0f;

        if (view.SourceScene != null && _recycledCount < AnimatedPoolCap)
        {
            SetDark(view, false);
            view.Root.Visible = false;
            view.Root.Name = "PooledView";
            view.Animator?.Stop();
            view.Model.Scale = Vector3.One;
            view.Model.Position = view.ModelRest;
            view.Recoil = 0f;
            view.Bank = 0f;
            view.Pitch = 0f;
            view.PrevSpeed = 0f;
            view.SmoothedSpeed = 0f;
            view.TurretYaw = 0f;
            view.Rise = 1f;
            if (view.Turret != null) view.Turret.Rotation = Vector3.Zero;
            if (view.Barrel != null) view.Barrel.Position = view.BarrelRest;
            var key = (view.SourceScene, view.Faction, view.SizingKey);
            if (!_recycledViews.TryGetValue(key, out var stack))
                _recycledViews[key] = stack = new Stack<UnitView>();
            stack.Push(view);
            _recycledCount++;
            return;
        }

        view.Root.QueueFree();
    }

    private static string SizingKeyFor(Unit unit) => unit.Building?.Id ?? unit.TypeId ?? "";

    private UnitView AcquireView(Unit unit, float yaw, PackedScene? scene)
    {
        var sizingKey = SizingKeyFor(unit);
        if (scene != null && _recycledViews.TryGetValue((scene, unit.Faction, sizingKey), out var stack) && stack.Count > 0)
        {
            var recycled = stack.Pop();
            _recycledCount--;
            recycled.Root.Name = $"Unit_{unit.Id.Value}";
            recycled.Root.Visible = true;
            recycled.Yaw = yaw;
            recycled.PrevYaw = yaw;
            recycled.BobPhase = unit.Id.Value * 0.7f;
            return recycled;
        }
        return CreateView(unit, yaw, scene);
    }

    private UnitView CreateView(Unit unit, float yaw, PackedScene? scene)
    {
        var root = new Node3D { Name = $"Unit_{unit.Id.Value}" };
        AddChild(root);
        var factionColor = RenderPalette.Faction(unit.Faction);
        Node3D model;
        Node3D? parts = null; // where Turret / Barrel / Rotor are looked for: inside the asset, not its wrapper
        PackedScene? sourceScene = null;
        if (scene != null && scene.Instantiate<Node3D>() is { } instanced)
        {
            ModelRegistry.ApplyFactionTint(instanced, factionColor);
            parts = instanced;
            sourceScene = scene;
            model = ModelSizing.Fit(instanced, scene, unit,
                unit.Building is { } b && FootprintOf != null ? FootprintOf(b.Id) : Vector2I.One);
        }
        else
        {
            model = new MeshInstance3D
            {
                Mesh = new CapsuleMesh { Radius = 0.28f, Height = 1.35f },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = factionColor, Roughness = 0.8f },
                Position = new Vector3(0, 0.68f, 0),
            };
        }
        root.AddChild(model);
        parts ??= model;
        var turret = ModelRegistry.FindPart(parts, "Turret");
        var barrel = ModelRegistry.FindPart(parts, "Barrel");
        var rotor = ModelRegistry.FindPart(parts, "Rotor");
        var animator = FindAnimationPlayer(model);
        ConfigureClipLoopModes(animator);

        var view = new UnitView
        {
            Root = root,
            Model = model,
            SourceScene = sourceScene,
            Faction = unit.Faction,
            SizingKey = SizingKeyFor(unit),
            Animator = animator,
            Turret = turret,
            Barrel = barrel,
            Rotor = rotor,
            TurretBone = turret == null && ModelRegistry.FindSkeletonAndBone(model, "turret") is { } tb
                ? CreateBoneHook(tb.Skeleton, tb.BoneIndex, model) : null,
            BarrelBone = barrel == null && ModelRegistry.FindSkeletonAndBone(model, "barrel") is { } bb
                ? CreateBoneHook(bb.Skeleton, bb.BoneIndex, model) : null,
            BarrelRest = barrel?.Position ?? Vector3.Zero,
            // Back along the bore in the barrel's parent frame: -(local forward -Z).
            BarrelBack = barrel?.Basis * Vector3.Back ?? Vector3.Back,
            ModelRest = model.Position,
            Yaw = yaw,
            PrevYaw = yaw,
            BobPhase = unit.Id.Value * 0.7f,
        };
        if (rotor == null)
            foreach (var (skel, idx) in ModelRegistry.FindSkeletonBones(model, "rotor"))
                view.RotorBones.Add(CreateBoneHook(skel, idx, model));

        // TODO-04: procedural active-building parts, matched on the documented part-node names.
        if (unit.Building != null)
            foreach (var name in new[] { "Radar", "Dish", "Core", "Crystal" })
            {
                var part = ModelRegistry.FindPart(parts, name);
                if (part == null) continue;
                if (name is "Core" or "Crystal") view.ActiveHover.Add(part);
                else view.ActiveSpin.Add(part);
            }

        var skeletons = new HashSet<Skeleton3D>();
        if (view.TurretBone != null) skeletons.Add(view.TurretBone.Skeleton);
        if (view.BarrelBone != null) skeletons.Add(view.BarrelBone.Skeleton);
        foreach (var rb in view.RotorBones) skeletons.Add(rb.Skeleton);
        foreach (var skel in skeletons)
            skel.AddChild(new SkeletonHookModifier { Name = "BoneHooks", View = view });

        return view;
    }

    private static BoneHook CreateBoneHook(Skeleton3D skel, int boneIdx, Node3D model)
    {
        var skelToModel = BasisToAncestor(skel, model);
        var modelUpInSkel = (skelToModel.Inverse() * Vector3.Up).Normalized();
        var modelBackInSkel = (skelToModel.Inverse() * Vector3.Back).Normalized();
        var parentIdx = skel.GetBoneParent(boneIdx);
        var parentGlobalRest = parentIdx >= 0 ? skel.GetBoneGlobalRest(parentIdx).Basis : Basis.Identity;
        var rest = skel.GetBoneRest(boneIdx);
        return new BoneHook
        {
            Skeleton = skel,
            BoneIndex = boneIdx,
            Rest = rest,
            RestRotation = rest.Basis.Orthonormalized().GetRotationQuaternion(),
            UpInParent = (parentGlobalRest.Inverse() * modelUpInSkel).Normalized(),
            BackInParent = (parentGlobalRest.Inverse() * modelBackInSkel).Normalized(),
        };
    }

    private static Basis BasisToAncestor(Node3D node, Node3D ancestor)
    {
        var b = Basis.Identity;
        Node? cur = node;
        while (cur != null && cur != ancestor)
        {
            if (cur is Node3D n3) b = n3.Basis * b;
            cur = cur.GetParent();
        }
        return b;
    }

    private void UpdateAnimation(AnimationPlayer? animator, Unit unit, bool moving)
    {
        if (animator == null) return;
        if (Lineup)
        {
            var clips = animator.GetAnimationList();
            if (clips.Length == 0) return;
            var clip = clips[(int)(_time / 4f) % clips.Length];
            if (animator.CurrentAnimation != clip) animator.Play(clip);
            return;
        }
        // TODO-04: a corpse whose view lingers plays its one-shot death clip and nothing else.
        if (_deadIds.Contains(unit.Id.Value) && HasClip(animator, "death"))
        {
            if (animator.CurrentAnimation != "death") CrossFade(animator, "death");
            return;
        }
        // TODO-04: a freshly deployed building plays its optional deploy clip exactly once.
        // HashSet.Add gates the restart to the first frame the clip is available; the loop
        // mode is forced to None at the single play site so imported or runtime-added clips
        // are one-shots alike. ConstructionRemaining > 0 marks the freshly-deployed window.
        if (unit.Building is { ConstructionRemaining: > 0 } && HasClip(animator, "deploy")
            && _deployPlayed.Add(unit.Id.Value))
        {
            animator.Stop();
            animator.GetAnimation("deploy").LoopMode = Animation.LoopModeEnum.None;
            animator.Play("deploy", 0f);
            return;
        }
        if (animator.IsPlaying() && animator.CurrentAnimation == "deploy") return;
        // Read the shot cue captured this tick; the cooldown edge is already consumed in IngestDiffs.
        var fired = _shotCued.Contains(unit.Id.Value) && HasClip(animator, "fire");

        if (fired)
        {
            // Consume the cue so the restart happens once per shot, not once per render frame.
            // Stop() first: Play() on the already-active clip does not rewind it. The zero
            // crossfade keeps the shot crisp — no blend into or out of the fire rewind.
            _shotCued.Remove(unit.Id.Value);
            animator.Stop();
            animator.Play("fire", 0f);
            return;
        }
        if (animator.IsPlaying() && animator.CurrentAnimation == "fire") return;
        var locomotion = DesiredClip(animator, unit, moving);
        if (locomotion.Length > 0 && animator.CurrentAnimation != locomotion)
            CrossFade(animator, locomotion);
    }

    /// <summary>The looping clip that fits what the unit is doing. Optional harvest / work clips
    /// win over idle when the asset has them; assets without them keep plain idle (TODO-04).</summary>
    private static string DesiredClip(AnimationPlayer animator, Unit unit, bool moving)
    {
        if (!moving && unit.Harvest && unit.Load > 0 && !unit.Carrying && HasClip(animator, "harvest"))
            return "harvest";
        if (!moving && unit.Repairing && HasClip(animator, "work")) return "work";
        if (moving && HasClip(animator, "move")) return "move";
        return HasClip(animator, "idle") ? "idle" : "";
    }

    /// <summary>Play the next clip with a short crossfade from whatever is running (TODO-04):
    /// Play's customBlend ramps the outgoing clip to silence over ClipFadeSeconds while the new
    /// clip fades in. fire and death stay crisp because they are played with blend 0.</summary>
    private static void CrossFade(AnimationPlayer animator, string clip) =>
        animator.Play(clip, ClipFadeSeconds);

    private static bool HasClip(AnimationPlayer player, string name) =>
        player.HasAnimation(name);

    /// <summary>Godot's glTF import gives every clip LOOP_NONE (rts-61w headless probe):
    /// make idle/move wrap and keep fire one-shot, so UpdateAnimation can resume
    /// locomotion after the shot clip finishes. Idempotent — pooled views share the
    /// imported Animation resources.</summary>
    private static void ConfigureClipLoopModes(AnimationPlayer? animator)
    {
        if (animator == null) return;
        foreach (var clip in animator.GetAnimationList())
            animator.GetAnimation(clip).LoopMode =
                clip == "fire" ? Animation.LoopModeEnum.None : Animation.LoopModeEnum.Linear;
    }

    private static AnimationPlayer? FindAnimationPlayer(Node node)
    {
        if (node is AnimationPlayer player) return player;
        foreach (var child in node.GetChildren())
            if (FindAnimationPlayer(child) is { } found) return found;
        return null;
    }
}
