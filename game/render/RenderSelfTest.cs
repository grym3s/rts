using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Rts.Sim.Combat;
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
        AddChild(camera);
        camera.LookAt(new Vector3(6, 0, 6), Vector3.Up);

        _units = new UnitStore();
        var shooter = _units.Spawn(new EntityId(1), new FixVec2(Fix64.FromInt(5), Fix64.FromInt(5)),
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
        building.Building = new Rts.Sim.Production.BuildingState { Id = "unknown-fixture-building", ConstructionRemaining = 20 };
        var passenger = _units.Spawn(new EntityId(6), new FixVec2(Fix64.FromInt(5), Fix64.FromInt(6)),
            Fix64.One, Fix64.FromDouble(0.4), new UnitProfile(0, Fix64.FromInt(100), Fix64.Zero, Fix64.Zero, Fix64.Zero, 0));
        passenger.Inside = new EntityId(1);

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
        var visW = _renderer.Visibility.Width;
        Check(_renderer.Visibility.LevelsBuffer[5 * visW + 5] == 255, "packed fog byte is 255 for visible cell");
        Check(_renderer.Visibility.LevelsBuffer[5 * visW + 40] == 0, "packed fog byte is 0 for unseen cell");
        var verBefore = _renderer.Visibility.Version;
        _renderer.Visibility.Rebuild(_units);
        Check(_renderer.Visibility.Version == verBefore, "fog Version stays unchanged when visibility did not change");
        Check(_renderer.Fog.FogEnabled, "fog starts enabled");
        Check(!_renderer.Visibility.IsUnitVisible(passenger, 1), "loaded friendly passenger hidden");
        // Review regression (GRY-910): alpha must be clear for visible (0.0), dim for explored
        // (0.38), darkest for unseen (0.78). The first mapping pass had visible and unseen swapped.
        Check(FogOfWarOverlay.ShaderSource.Contains("mix(mix(0.78, 0.38, step(0.5, lvl)), 0.0, step(1.5, lvl))"),
            "fog alpha maps unseen=0.78, explored=0.38, visible=0.0");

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
        Check(_renderer.NoticedEvents.Count == 1, "a shot in sight is noticed");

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
        _events.Add(new SimEvent(4, SimEventKind.Shot, new EntityId(4), new EntityId(4), Fix64.One, 1)); // far off in the fog
        _renderer.CaptureSnapshot(4);
        Check(!_renderer.Visibility.IsUnitVisible(cloaked, 4), "cloaked enemy hidden without detector");
        Check(_renderer.Visibility.IsUnitVisible(marked, 4), "marked enemy visible through fog");
        Check(_renderer.NoticedEvents.Count == 0, "a shot in the fog is neither drawn nor heard");
        _events.Clear();
        _renderer._Process(0.05);

        // Low frame with real hulls: vehicle-radius units are batched, not animated.
        _units.Spawn(new EntityId(700), new FixVec2(Fix64.FromInt(5), Fix64.FromInt(7)),
            Fix64.One, Fix64.FromDouble(0.8), new UnitProfile(0, Fix64.FromInt(100), Fix64.Zero, Fix64.Zero, Fix64.Zero, 0));
        _units.Spawn(new EntityId(701), new FixVec2(Fix64.FromInt(6), Fix64.FromInt(7)),
            Fix64.One, Fix64.FromDouble(0.8), new UnitProfile(0, Fix64.FromInt(100), Fix64.Zero, Fix64.Zero, Fix64.Zero, 0));
        _renderer.CaptureSnapshot(5);
        _renderer._Process(0.05);
        var hullBatch = _renderer.HullsForTest;
        var lowCount = hullBatch.DrawnCount;
        var lowXform = hullBatch.FrameTransformAt(0);
        Check(lowCount == 2 && lowXform.Origin != Vector3.Zero && hullBatch.Resource.InstanceCount > lowCount,
            $"low frame drew {lowCount} placed hulls with capacity {hullBatch.Resource.InstanceCount} kept");

        // Review regression (GRY-910): a shot cue must play the fire clip on the animated view,
        // including back-to-back shots. Scripted player makes this independent of the GLB import.
        var animator = FindViewAnimator(1);
        if (animator == null) Check(false, "animated view with AnimationPlayer exists for shooter");
        else
        {
            Check(animator.GetAnimationList().Contains("fire"), "rifleman.glb fire clip available");
            // rts-61w: the glTF import gives every clip LOOP_NONE; the renderer must
            // make idle/move wrap (LOOP_LINEAR) and keep fire one-shot (LOOP_NONE)
            // so UpdateAnimation can resume locomotion after the shot clip.
            Check(animator.GetAnimation("idle").LoopMode == Animation.LoopModeEnum.Linear, "idle clip loops (LOOP_LINEAR) after renderer configuration");
            Check(animator.GetAnimation("move").LoopMode == Animation.LoopModeEnum.Linear, "move clip loops (LOOP_LINEAR) after renderer configuration");
            Check(animator.GetAnimation("fire").LoopMode == Animation.LoopModeEnum.None, "fire clip stays one-shot (LOOP_NONE)");
            if (!animator.HasAnimationLibrary(""))
                animator.AddAnimationLibrary("", new AnimationLibrary());
            var lib = animator.GetAnimationLibrary("");
            if (!lib.HasAnimation("fire"))
                lib.AddAnimation("fire", new Animation { Length = 0.4 });
            animator.Play("idle");
            shooter.CooldownRemaining = 5;
            _renderer.CaptureSnapshot(6);
            _renderer._Process(0.05);
            Check(animator.CurrentAnimation == "fire", "cooldown edge plays fire clip");
            // Review regression (GRY-904 re-review): a repeat shot must rewind the clip.
            // Play() on the active clip does not rewind, so assert position, not just name.
            animator.Advance(0.2);
            Check(animator.CurrentAnimationPosition > 0.1f, "fire clip advances after the first shot");
            shooter.CooldownRemaining = 0;
            _renderer.CaptureSnapshot(7);
            _renderer._Process(0.05);
            shooter.CooldownRemaining = 5;
            _renderer.CaptureSnapshot(8);
            _renderer._Process(0.05);
            Check(animator.CurrentAnimation == "fire", "back-to-back shot re-plays fire clip");
            Check(animator.CurrentAnimationPosition < 0.05f, $"repeat shot rewinds fire clip (position {animator.CurrentAnimationPosition})");
            // Review regression (GRY-904 re-review): CombatSystem decrements and resets the
            // cooldown in one tick, so a real repeat shot reads as positive-to-positive
            // (1 → 10) with no Shot event. The fallback must still cue fire.
            animator.Advance(0.15); // let the replayed clip play partway
            shooter.CooldownRemaining = 1;
            _renderer.CaptureSnapshot(9);
            _renderer._Process(0.05);
            Check(animator.CurrentAnimationPosition > 0.1f, "cooldown decay alone does not re-cue fire");
            shooter.CooldownRemaining = 10;
            _renderer.CaptureSnapshot(10);
            _renderer._Process(0.05);
            Check(animator.CurrentAnimation == "fire" && animator.CurrentAnimationPosition < 0.05f,
                "positive-to-positive cooldown reset cues a rewound fire clip");
            // A Shot event and the diff must not double-cue: the event cue restarts once.
            _events.Add(new SimEvent(11, SimEventKind.Shot, new EntityId(1), new EntityId(4), Fix64.One, 0));
            shooter.CooldownRemaining = 0;
            _renderer.CaptureSnapshot(11);
            _renderer._Process(0.05);
            Check(animator.CurrentAnimation == "fire" && animator.CurrentAnimationPosition < 0.05f,
                "Shot event cues one rewound fire restart without a double cue");
            _events.Clear();
            shooter.CooldownRemaining = 0;
        }

        // TODO-04: idle <-> move switches with the 0.12 s crossfade, not a hard cut.
        var turretBuilding = _units.Spawn(new EntityId(11), new FixVec2(Fix64.FromInt(8), Fix64.FromInt(4)),
            Fix64.Zero, Fix64.FromDouble(0.8),
            new UnitProfile(0, Fix64.FromInt(300), Fix64.FromInt(7), Fix64.FromInt(20), Fix64.FromInt(6), 8,
                ArmorClass.Structure, Domain: MoveDomain.Land, TypeId: "coalition-guard-turret"));
        turretBuilding.Building = new Rts.Sim.Production.BuildingState { Id = "coalition-guard-turret", ConstructionRemaining = 0 };
        if (FindViewAnimator(1) is { } xfade)
        {
            var lib = xfade.GetAnimationLibrary("");
            if (!lib.HasAnimation("move")) lib.AddAnimation("move", new Animation { Length = 0.5 });
            xfade.Stop();
            xfade.Play("idle");
            shooter.Velocity = new FixVec2(Fix64.One, Fix64.Zero);
            _renderer.CaptureSnapshot(20);
            _renderer._Process(0.05);
            Check(xfade.CurrentAnimation == "move", "moving unit crossfades to the move clip");
            Check(xfade.CurrentAnimationPosition < 0.05f,
                $"move restarts from its head and fades in over 0.12 s (position {xfade.CurrentAnimationPosition:F2})");
            shooter.Velocity = FixVec2.Zero;
            _renderer.CaptureSnapshot(21);
            _renderer._Process(0.05);
            Check(xfade.CurrentAnimation == "idle", "stopping crossfades back to idle");
        }

        // TODO-04: optional harvest clip wins over idle for a stationary harvester mid-dig.
        var minerUnit = _units.Spawn(new EntityId(12), new FixVec2(Fix64.FromInt(6), Fix64.FromInt(8)),
            Fix64.One, Fix64.FromDouble(0.4), new UnitProfile(0, Fix64.FromInt(100), Fix64.Zero, Fix64.Zero,
                Fix64.Zero, 0, Harvest: true, TypeId: "rifleman"));
        _renderer.CaptureSnapshot(22);
        _renderer._Process(0.05);
        if (_renderer.ViewForTest(12)?.Animator is { } harv)
        {
            if (!harv.HasAnimation("harvest"))
            {
                if (!harv.HasAnimationLibrary(""))
                    harv.AddAnimationLibrary("", new AnimationLibrary());
                harv.GetAnimationLibrary("").AddAnimation("harvest", new Animation { Length = 1.0 });
            }
            minerUnit.Load = 5;
            _renderer.CaptureSnapshot(23);
            _renderer._Process(0.05);
            Check(harv.CurrentAnimation == "harvest", "stationary harvester mid-dig plays the harvest clip");
        }
        else Check(false, "animated view exists for the harvester");

        // TODO-04: a death with a death clip keeps the view and plays the one-shot.
        var corpse = _units.Spawn(new EntityId(13), new FixVec2(Fix64.FromInt(7), Fix64.FromInt(8)),
            Fix64.One, Fix64.FromDouble(0.4), new UnitProfile(0, Fix64.FromInt(100), Fix64.Zero, Fix64.Zero, Fix64.Zero, 0));
        _renderer.CaptureSnapshot(24);
        _renderer._Process(0.05);
        if (_renderer.ViewForTest(13)?.Animator is { } dying)
        {
            if (!dying.HasAnimation("death"))
                dying.GetAnimationLibrary("").AddAnimation("death", new Animation { Length = 0.9 });
            corpse.Hp = Fix64.Zero;
            _renderer.CaptureSnapshot(25); // renderer must see the corpse at 0 HP first, as in play
            _renderer._Process(0.05);
            _units.DespawnDead();
            _renderer.CaptureSnapshot(26);
            _renderer._Process(0.05);
            Check(_renderer.ViewForTest(13) != null && dying.CurrentAnimation == "death",
                "death clip plays on the kept view after despawn");
            dying.Advance(1.2); // finish the one-shot
            _renderer._Process(0.05);
            Check(_renderer.ViewForTest(13) == null, "death view retires once the clip has finished");
        }
        else Check(false, "animated view exists for the dying unit");

        // TODO-04: a freshly deployed building plays its optional deploy clip exactly once.
        var deploySite = _units.Spawn(new EntityId(15), new FixVec2(Fix64.FromInt(10), Fix64.FromInt(6)),
            Fix64.Zero, Fix64.FromDouble(0.5),
            new UnitProfile(0, Fix64.FromInt(300), Fix64.Zero, Fix64.Zero, Fix64.Zero, 0,
                ArmorClass.Structure, Domain: MoveDomain.Land, TypeId: "coalition-guard-turret"));
        deploySite.Building = new Rts.Sim.Production.BuildingState { Id = "coalition-guard-turret", ConstructionRemaining = 40 };
        _renderer.CaptureSnapshot(28);
        _renderer._Process(0.05);
        if (_renderer.ViewForTest(15)?.Animator is { } deployAp)
        {
            if (!deployAp.HasAnimation("deploy"))
                deployAp.GetAnimationLibrary("").AddAnimation("deploy", new Animation { Length = 0.8 });
            deployAp.GetAnimation("deploy").LoopMode = Animation.LoopModeEnum.Linear; // play must force one-shot
            _renderer.CaptureSnapshot(29);
            _renderer._Process(0.05);
            Check(deployAp.CurrentAnimation == "deploy" && deployAp.IsPlaying(),
                "freshly deployed building plays the deploy clip");
            Check(deployAp.GetAnimation("deploy").LoopMode == Animation.LoopModeEnum.None,
                "deploy clip is forced to one-shot loop mode at the play site");
            deployAp.Advance(1.0); // finish the one-shot
            _renderer._Process(0.05);
            Check(deployAp.CurrentAnimation == "idle", "deploy one-shot does not replay; idle resumes");
        }
        else Check(false, "animated view exists for the deploying building");

        // TODO-04: pooled building-collapse feedback: one per destroyed building, capped at 12.
        var doomed = _units.Spawn(new EntityId(14), new FixVec2(Fix64.FromInt(9), Fix64.FromInt(9)),
            Fix64.Zero, Fix64.FromDouble(1.5), new UnitProfile(0, Fix64.FromInt(300), Fix64.Zero, Fix64.Zero, Fix64.Zero, 0));
        doomed.Building = new Rts.Sim.Production.BuildingState { Id = "unknown-fixture-building", ConstructionRemaining = 0 };
        _renderer.CaptureSnapshot(26);
        doomed.Hp = Fix64.Zero;
        _units.DespawnDead();
        _renderer.CaptureSnapshot(27);
        _renderer._Process(0.05);
        Check(_renderer.FxForTest.LiveCollapses == 1, "a destroyed building queues one collapse");
        for (var i = 20; i < 40; i++)
        {
            var b = _units.Spawn(new EntityId(i), new FixVec2(Fix64.FromInt(3 + i % 30), Fix64.FromInt(3 + i % 20)),
                Fix64.Zero, Fix64.FromDouble(1.5), new UnitProfile(0, Fix64.FromInt(300), Fix64.Zero, Fix64.Zero, Fix64.Zero, 0));
            b.Building = new Rts.Sim.Production.BuildingState { Id = "unknown-fixture-building", ConstructionRemaining = 0 };
            _renderer.CaptureSnapshot(30 + i);
            b.Hp = Fix64.Zero;
            _units.DespawnDead();
        }
        _renderer.CaptureSnapshot(60);
        _renderer._Process(0.05);
        Check(_renderer.FxForTest.LiveCollapses == 12, $"collapses cap at 12 live (got {_renderer.FxForTest.LiveCollapses})");
        for (var i = 0; i < 40; i++) _renderer._Process(0.05); // 2 s > the 1.4 s lifetime
        Check(_renderer.FxForTest.LiveCollapses == 0, "collapses retire after their ~1.4 s lifetime");

        // TODO-04: procedural active-building hooks — Radar spins while working, stops when off.
        if (_renderer.ViewForTest(11) is { } turretView)
        {
            var radar = new Node3D { Name = "Radar" };
            turretView.Model.AddChild(radar);
            turretView.ActiveSpin.Add(radar);
            _renderer.CaptureSnapshot(70);
            _renderer._Process(0.05);
            _renderer._Process(0.05);
            Check(radar.Rotation.Y > 0f, $"working building spins its Radar part (yaw {radar.Rotation.Y:F3})");
            turretBuilding.Building.Off = true;
            var held = radar.Rotation.Y;
            _renderer._Process(0.05);
            Check(Mathf.IsEqualApprox(radar.Rotation.Y, held), "a switched-off building stops its Radar spin");
            turretBuilding.Building.Off = false;
        }
        else Check(false, "animated building view exists for the active-parts hook");

        // GRY-925: ModelRegistry — exact id, archetype fallback, negative cache, proxy null.
        Check(ModelRegistry.SceneFor("rifleman") != null, "ModelRegistry loads res://assets/rifleman/rifleman.glb");
        Check(ModelRegistry.Resolve("unknown-infantry-type") != null, "unknown infantry id falls back to rifleman archetype");
        var tankScene = ModelRegistry.Resolve("some-tank-type");
        Check(tankScene == null || tankScene == ModelRegistry.SceneFor("lancer-mbt") || tankScene == ModelRegistry.SceneFor("bulwark"),
            "tank id falls back to lancer-mbt / bulwark archetype or proxy");
        Check(ModelRegistry.Resolve("no-such-unit-xyz") == null, "unknown id with no archetype resolves to batched proxy");
        Check(ModelRegistry.Resolve(null) == null, "null id resolves to batched proxy");

        // Review regression (GRY-931): archetype precedence. A short key must never shadow a
        // longer key that contains it ("ship" matched before "gunship"), and the bare "air"
        // substring must not exist as a key ("air" matched "field-repair"). Check both mobile
        // unit and building fallback tables.
        foreach (var (tableName, keys) in new[]
        {
            ("Fallbacks", ModelRegistry.Fallbacks.Select(f => f.Key).ToList()),
            ("BuildingFallbacks", ModelRegistry.BuildingFallbacks.Select(f => f.Key).ToList()),
        })
        {
            var shadowed = "";
            for (var i = 0; i < keys.Count && shadowed.Length == 0; i++)
                for (var j = i + 1; j < keys.Count; j++)
                    if (keys[j].Length > keys[i].Length && keys[j].Contains(keys[i], StringComparison.Ordinal))
                    { shadowed = keys[i]; break; }
            Check(shadowed.Length == 0, $"{tableName}: no fallback key is shadowed by a shorter earlier key (offender: {shadowed})");
            Check(!keys.Contains("air"), $"{tableName}: no bare 'air' fallback key");
        }

        // rts-61w: real GLB part discovery. ifv / rocket-barrage / flak-track export rigid
        // Turret/Barrel mesh nodes (object origins at the bone pivots) so
        // FindPart drives runtime yaw aim + recoil; vanguard-jet has neither.
        foreach (var partId in new[] { "ifv", "rocket-barrage", "flak-track" })
        {
            var partScene = ModelRegistry.SceneFor(partId);
            Check(partScene != null, $"{partId}.glb resolves");
            if (partScene == null) continue;
            var partModel = partScene.Instantiate<Node3D>();
            AddChild(partModel);
            var turretNode = ModelRegistry.FindPart(partModel, "Turret");
            var barrelNode = ModelRegistry.FindPart(partModel, "Barrel");
            Check(turretNode is MeshInstance3D, $"{partId} exposes a discoverable Turret MeshInstance3D");
            Check(barrelNode is MeshInstance3D, $"{partId} exposes a discoverable Barrel MeshInstance3D");
            // rts-nbl: Barrel must sit under Turret so recoil follows aim and
            // yawing the turret carries the barrel geometry with it.
            var barrelUnderTurret = false;
            for (Node? n = barrelNode; n != null && n != partModel; n = n.GetParent())
                if (ReferenceEquals(n, turretNode)) barrelUnderTurret = true;
            Check(barrelUnderTurret, $"{partId} Barrel node is parented under Turret");
            if (turretNode != null && barrelNode != null)
            {
                var barrelBefore = barrelNode.GlobalPosition;
                turretNode.Position += new Vector3(1, 2, 3);
                Check(barrelNode.GlobalPosition != barrelBefore, $"{partId} moving Turret moves Barrel geometry");
                // rts-nbl: flak-track's bore sits 42 deg up, so the recoil axis
                // (Basis * Back, same vector UnitRenderer slides along) must
                // point down-and-back along the bore, not horizontally.
                if (partId == "flak-track")
                {
                    var back = barrelNode.Basis * Vector3.Back;
                    Check(back.Y < 0f && back.Z > 0f,
                        $"flak-track BarrelBack points down-and-back along the 42 deg bore (got {back})");
                }
            }
            partModel.Free();
        }
        var jetScene = ModelRegistry.SceneFor("vanguard-jet");
        if (jetScene != null)
        {
            var jetModel = jetScene.Instantiate<Node3D>();
            Check(ModelRegistry.FindPart(jetModel, "Turret") == null, "vanguard-jet has no Turret node (by design)");
            jetModel.Free();
        }
        // rts-nbl: vanguard (carrier: weapon is its air wing) and shock-trooper
        // (infantry: handheld gun) must not expose turret parts.
        foreach (var bareId in new[] { "vanguard", "shock-trooper" })
        {
            var bareScene = ModelRegistry.SceneFor(bareId);
            Check(bareScene != null, $"{bareId}.glb resolves");
            if (bareScene == null) continue;
            var bareModel = bareScene.Instantiate<Node3D>();
            Check(ModelRegistry.FindPart(bareModel, "Turret") == null, $"{bareId} has no Turret node (by design)");
            Check(ModelRegistry.FindPart(bareModel, "Barrel") == null, $"{bareId} has no Barrel node (by design)");
            bareModel.Free();
        }

        // GRY-925: faction tinting on neutral assets — the rifleman GLB authors named coalition_* slots.
        var tintModel = ModelRegistry.SceneFor("rifleman")!.Instantiate<Node3D>();
        Check(ModelRegistry.ApplyFactionTint(tintModel, RenderPalette.Faction(1)),
            "rifleman GLB exposes named faction tint slots (team_accent / coalition_*)");
        var tintApplied = false;
        foreach (var node in EnumerateTree(tintModel))
            if (node is MeshInstance3D mesh)
            {
                if (mesh.MaterialOverride is StandardMaterial3D over && over.AlbedoColor == RenderPalette.Faction(1))
                    tintApplied = true;
                if (mesh.Mesh == null) continue;
                for (var i = 0; i < mesh.Mesh.GetSurfaceCount(); i++)
                    if (mesh.GetSurfaceOverrideMaterial(i) is StandardMaterial3D standard &&
                        standard.AlbedoColor == RenderPalette.Faction(1)) tintApplied = true;
            }
        Check(tintApplied, "faction tint lands on a per-surface material override");
        tintModel.Free();

        // GRY-925: turret / barrel / rotor hooks on a GLB view. The rifleman has no turret parts,
        // so attach stand-ins named like the tank GLBs and drive one frame.
        var shooterView = _renderer.ViewForTest(1);
        if (shooterView == null) Check(false, "animated view exists for shooter");
        else
        {
            var turret = new Node3D { Name = "Turret" };
            var barrel = new Node3D { Name = "Barrel", Position = new Vector3(0, 1.2f, 0.5f) };
            var rotor = new Node3D { Name = "Rotor" };
            turret.AddChild(barrel);
            shooterView.Model.AddChild(turret);
            shooterView.Model.AddChild(rotor);
            shooterView.Turret = turret;
            shooterView.Barrel = barrel;
            shooterView.BarrelRest = barrel.Position;
            shooterView.Rotor = rotor;

            shooter.TargetId = new EntityId(4); // marked enemy far east at (40,5)
            shooter.CooldownRemaining = 5;      // rising edge cues a shot: recoil kick this frame
            _renderer.CaptureSnapshot(13);
            _renderer._Process(0.05); // shot-cue frame: full recoil kick before decay
            // Review regression (GRY-931): direction, not magnitude. The nested barrel's recoil
            // must move back along its bore (opposite the turret's -Z forward), not sideways:
            // the old code applied a hull-space offset in the turret's parent-local frame.
            var barrelRestGlobal = turret.GlobalTransform * new Vector3(0, 1.2f, 0.5f);
            var recoilDisp = barrel.GlobalPosition - barrelRestGlobal;
            var turretFwd = -turret.GlobalTransform.Basis.Z;
            Check(recoilDisp.Dot(turretFwd) < -0.05f,
                $"recoil pushes the nested barrel back along its bore, not sideways (displacement {recoilDisp})");
            Check(barrel.Position.DistanceTo(new Vector3(0, 1.2f, 0.5f)) > 0.05f,
                $"shot cues a barrel recoil kick off rest (offset {barrel.Position - new Vector3(0, 1.2f, 0.5f)})");
            _renderer._Process(0.05);
            _renderer._Process(0.05);
            _renderer._Process(0.05); // aim converges
            Check(Mathf.Abs(turret.Rotation.Y) > 0.5f, $"turret rotates toward attack target (yaw {turret.Rotation.Y:F2})");
            // The documented model forward axis is -Z (docs/asset-pipeline.md): the turret's
            // global -Z must point at the east target, not west.
            turretFwd = -turret.GlobalTransform.Basis.Z;
            Check(turretFwd.Dot(new Vector3(1, 0, 0)) > 0.9f,
                $"turret -Z aims east at the target (forward {turretFwd})");
            Check(rotor.Rotation.Y > 0f, $"rotor spins every frame (yaw {rotor.Rotation.Y:F2})");
            shooter.TargetId = EntityId.None;
        }

        // GRY-931: a building whose id resolves to a GLB must render the model; an unresolved
        // building keeps the batched box proxy. "rifleman" is a GLB used as the resolved fixture;
        // "unknown-fixture-building" matches no catalog id or fallback key.
        var glbBuilding = _units.Spawn(new EntityId(8), new FixVec2(Fix64.FromInt(6), Fix64.FromInt(6)),
            Fix64.Zero, Fix64.FromDouble(1.5), new UnitProfile(0, Fix64.FromInt(500), Fix64.Zero, Fix64.Zero, Fix64.Zero, 0));
        glbBuilding.Building = new Rts.Sim.Production.BuildingState { Id = "rifleman", ConstructionRemaining = 0 };
        _renderer.CaptureSnapshot(14);
        _renderer._Process(0.05);
        var buildingView = _renderer.ViewForTest(8);
        Check(buildingView != null, "building with a resolved GLB gets a model view");
        Check(buildingView?.Model is not MeshInstance3D, "resolved building view draws the GLB, not the capsule proxy");
        Check(_renderer.ViewForTest(5) == null && _renderer.BuildingsForTest.DrawnCount >= 1,
            "unresolved building (unknown-fixture-building, no GLB) keeps the batched box proxy");
        // GRY-935: Waves C1+C2 installed all 15 faction GLBs; verify every one loads cleanly.
        string[] installedAssets =
        {
            "adept", "bastion-gunship", "bulwark", "coalition-construction-yard",
            "coalition-guard-turret", "coalition-refinery", "collector", "conscript",
            "engineer", "foundry-crawler", "gunboat", "lancer-mbt",
            "mobile-command", "rifleman", "seed-core",
        };
        foreach (var assetId in installedAssets)
            Check(ModelRegistry.SceneFor(assetId) != null, $"ModelRegistry loads installed GLB {assetId}");

        Check(ModelRegistry.ResolveBuilding("coalition-barracks") != null,
            "coalition-barracks resolves to an installed GLB via the barracks fallback");
        Check(ModelRegistry.ResolveBuilding("hegemony-refinery") != null,
            "hegemony-refinery resolves to an installed GLB via the refinery fallback");
        Check(ModelRegistry.ResolveBuilding("neutral-oil-derrick") != null,
            "neutral-oil-derrick resolves to an installed GLB via the derrick/oil fallback");
        // a unit uses its own GLB once Drive has one, else its stand-in
        static bool OwnOr(string id, string standIn) =>
            ModelRegistry.Resolve(id) == (ModelRegistry.SceneFor(id) ?? ModelRegistry.SceneFor(standIn));
        Check(OwnOr("miner", "collector") && OwnOr("cultivator", "collector"),
            "miner and cultivator resolve to their own GLB or the collector harvester");

        // Regression: naval siege-barge resolves to gunboat (not lancer-mbt); lancer infantry
        // resolves to rifleman (not lancer-mbt); engineer/sapper/weaver resolve cleanly;
        // buildings never resolve to mobile unit GLBs.
        var gunboatScene = ModelRegistry.SceneFor("gunboat");
        var gunshipScene = ModelRegistry.SceneFor("bastion-gunship");
        var lancerTankScene = ModelRegistry.SceneFor("lancer-mbt");
        var riflemanScene = ModelRegistry.SceneFor("rifleman");
        Check(ModelRegistry.Resolve("siege-barge") == gunboatScene,
            "siege-barge resolves to gunboat, not lancer-mbt");
        Check(ModelRegistry.Resolve("lancer-mbt") == lancerTankScene,
            "lancer-mbt resolves to lancer-mbt");
        Check(OwnOr("lancer", "rifleman") && ModelRegistry.Resolve("lancer") != lancerTankScene,
            "coalition lancer infantry resolves to its own GLB or rifleman, not tank");
        Check(OwnOr("engineer", "rifleman") && OwnOr("sapper", "conscript") && OwnOr("weaver", "adept"),
            "engineer/sapper/weaver resolve to their own or faction engineer/infantry GLBs");
        foreach (var bid in new[] { "coalition-shipyard", "hegemony-shipyard", "hegemony-helipad", "hegemony-siege-cannon" })
        {
            var bScene = ModelRegistry.ResolveBuilding(bid);
            Check(bScene != gunboatScene && bScene != gunshipScene && bScene != lancerTankScene,
                $"building {bid} never resolves to a mobile unit GLB");
        }

        // Regression: non-infantry units at catalog DefaultRadius (0.3) never fall back to rifleman.glb.
        var navalUnit = new Unit(new EntityId(9001), FixVec2.Zero, Fix64.One, Fix64.FromDouble(0.3),
            new UnitProfile(0, Fix64.FromInt(200), Fix64.FromInt(6), Fix64.Zero, Fix64.Zero, 0,
                ArmorClass.HeavyNaval, Domain: MoveDomain.Naval, TypeId: "sentinel"));
        var subUnit = new Unit(new EntityId(9002), FixVec2.Zero, Fix64.One, Fix64.FromDouble(0.3),
            new UnitProfile(0, Fix64.FromInt(200), Fix64.FromInt(6), Fix64.Zero, Fix64.Zero, 0,
                ArmorClass.Submerged, Domain: MoveDomain.Naval, TypeId: "silent"));
        var hoverUnit = new Unit(new EntityId(9003), FixVec2.Zero, Fix64.One, Fix64.FromDouble(0.3),
            new UnitProfile(2, Fix64.FromInt(150), Fix64.FromInt(6), Fix64.Zero, Fix64.Zero, 0,
                ArmorClass.Light, Domain: MoveDomain.Hover, TypeId: "skimmer"));
        var lightVehicle = new Unit(new EntityId(9004), FixVec2.Zero, Fix64.One, Fix64.FromDouble(0.3),
            new UnitProfile(0, Fix64.FromInt(150), Fix64.FromInt(6), Fix64.Zero, Fix64.Zero, 0,
                ArmorClass.Light, Domain: MoveDomain.Land, TypeId: "ifv"));
        Check(UnitRenderer.SceneForUnit(navalUnit) != riflemanScene, "naval ship never falls back to rifleman");
        Check(UnitRenderer.SceneForUnit(subUnit) == ModelRegistry.SceneFor("silent"), "submarine resolves to its own GLB or the hull proxy, not rifleman");
        Check(UnitRenderer.SceneForUnit(hoverUnit) != riflemanScene, "hovercraft never falls back to rifleman");
        Check(UnitRenderer.SceneForUnit(lightVehicle) != riflemanScene, "light vehicle never falls back to rifleman");

        // Skeleton3D bone-driven turret/barrel/rotor hooks + runtime animation loop guards on
        // real Wave C1+C2 skinned GLBs (lancer-mbt, bastion-gunship, coalition-guard-turret).
        var lancerTank = _units.Spawn(new EntityId(9), new FixVec2(Fix64.FromInt(7), Fix64.FromInt(5)),
            Fix64.One, Fix64.FromDouble(0.3),
            new UnitProfile(0, Fix64.FromInt(400), Fix64.FromInt(6), Fix64.FromInt(30), Fix64.FromInt(6), 10,
                ArmorClass.Heavy, Domain: MoveDomain.Land, TypeId: "lancer-mbt"));
        var gunship = _units.Spawn(new EntityId(10), new FixVec2(Fix64.FromInt(7), Fix64.FromInt(6)),
            Fix64.One, Fix64.FromDouble(0.3),
            new UnitProfile(1, Fix64.FromInt(200), Fix64.FromInt(6), Fix64.FromInt(15), Fix64.FromInt(5), 8,
                ArmorClass.Air, Domain: MoveDomain.Air, TypeId: "bastion-gunship"));

        // switched off: a dark film over the model, gone again when it is on
        _renderer.CaptureSnapshot(13);
        _renderer._Process(0.05);
        bool Filmed() => _renderer.ViewForTest(11) is { } v
            && v.Model.FindChildren("*", nameof(GeometryInstance3D), true, false).Any(n => n is GeometryInstance3D { MaterialOverlay: not null });
        Check(!Filmed(), "a working building has no dark film");
        turretBuilding.Building.Off = true;
        _renderer._Process(0.05);
        Check(Filmed(), "a building that is switched off is drawn dark");
        turretBuilding.Building.Off = false;
        _renderer._Process(0.05);
        Check(!Filmed(), "and bright again once it is on");

        lancerTank.TargetId = new EntityId(4); // marked enemy far east at (40, 5)
        lancerTank.CooldownRemaining = 5;
        _renderer.CaptureSnapshot(15);
        _renderer._Process(0.05);
        _renderer._Process(0.05);

        var lancerView = _renderer.ViewForTest(9);
        if (lancerView == null) Check(false, "animated view exists for lancer-mbt");
        else
        {
            Check(lancerView.Turret == null && lancerView.Barrel == null,
                "lancer-mbt does not misdetect skinned meshes as Node3D parts");
            Check(lancerView.TurretBone != null && lancerView.BarrelBone != null,
                "lancer-mbt binds Skeleton3D turret and barrel bones");
            if (lancerView.TurretBone != null)
            {
                var poseRot = lancerView.TurretBone.Skeleton.GetBonePoseRotation(lancerView.TurretBone.BoneIndex);
                Check(!poseRot.IsEqualApprox(lancerView.TurretBone.RestRotation),
                    "lancer-mbt turret bone rotates toward target");
            }
            if (lancerView.BarrelBone != null)
            {
                var posePos = lancerView.BarrelBone.Skeleton.GetBonePosePosition(lancerView.BarrelBone.BoneIndex);
                Check(posePos.DistanceTo(lancerView.BarrelBone.Rest.Origin) > 0.05f,
                    "lancer-mbt barrel bone recoils along bore on shot cue");
            }
            if (lancerView.Animator != null)
            {
                Check(lancerView.Animator.GetAnimation("fire")?.LoopMode == Animation.LoopModeEnum.None,
                    "fire clip LoopMode forced to None so it plays once");
                Check(lancerView.Animator.GetAnimation("idle")?.LoopMode == Animation.LoopModeEnum.Linear &&
                      lancerView.Animator.GetAnimation("move")?.LoopMode == Animation.LoopModeEnum.Linear,
                    "idle and move clips LoopMode forced to Linear");
            }
        }

        var gunshipView = _renderer.ViewForTest(10);
        if (gunshipView == null) Check(false, "animated view exists for bastion-gunship");
        else
        {
            Check(gunshipView.Rotor == null && gunshipView.RotorBones.Count == 2,
                $"bastion-gunship binds both Skeleton3D rotor bones (found {gunshipView.RotorBones.Count})");
            foreach (var rb in gunshipView.RotorBones)
            {
                var poseRot = rb.Skeleton.GetBonePoseRotation(rb.BoneIndex);
                Check(!poseRot.IsEqualApprox(rb.RestRotation),
                    $"bastion-gunship rotor bone {rb.Skeleton.GetBoneName(rb.BoneIndex)} spins");
            }
        }

        var turretBuildingView = _renderer.ViewForTest(11);
        if (turretBuildingView == null) Check(false, "animated view exists for coalition-guard-turret");
        else
        {
            Check(turretBuildingView.Turret == null && turretBuildingView.TurretBone != null,
                "coalition-guard-turret binds Skeleton3D turret bone without matching CoalitionGuardTurret mesh");
        }
        lancerTank.TargetId = EntityId.None;
        lancerTank.CooldownRemaining = 0;

        // 500-unit stress: batched hulls cover every visible non-animated unit in one draw.
        for (var i = 100; i < 600; i++)
            _units.Spawn(new EntityId(i), new FixVec2(Fix64.FromInt(2 + i % 40), Fix64.FromInt(2 + i % 20)),
                Fix64.One, Fix64.FromDouble(1.2), new UnitProfile(0, Fix64.FromInt(100), Fix64.Zero, Fix64.Zero, Fix64.Zero, 0));
        _renderer.CaptureSnapshot(12);
        _renderer._Process(0.05);
        var hulls = HullCount();
        Check(hulls > 400, $"500-unit batch drew {hulls} hulls");

        // Review regression (GRY-910): shrinking InstanceCount reallocated the MultiMesh and
        // erased transforms. Capacity must stay allocated above the drawn count and the resource
        // must persist between equal-size frames. Headless getters read zeros (dummy
        // RenderingServer), so transforms are asserted through the batch's frame mirror.
        var capHigh = hullBatch.Resource.InstanceCount;
        var mmHigh = hullBatch.Resource.GetInstanceId();
        _renderer._Process(0.05);
        Check(capHigh > hulls && hullBatch.Resource.InstanceCount == capHigh, $"capacity {capHigh} stays allocated above {hulls} drawn");
        Check(hullBatch.Resource.GetInstanceId() == mmHigh, "same MultiMesh resource across frames (no realloc erasure)");
        Check(hullBatch.FrameTransformAt(lowCount) != lowXform && hullBatch.FrameTransformAt(lowCount).Origin != Vector3.Zero,
            "high frame carries distinct hull transforms beyond the low frame count");
        Check(hullBatch.FrameTransformAt(hulls - 1).Origin != Vector3.Zero, "high-frame last hull transform is placed");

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

    private static IEnumerable<Node> EnumerateTree(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            yield return child;
            foreach (var deep in EnumerateTree(child)) yield return deep;
        }
    }

    private int HullCount() =>
        _renderer.GetNode<MultiMeshInstance3D>("BatchHulls").Multimesh?.VisibleInstanceCount ?? -1;

    private AnimationPlayer? FindViewAnimator(int unitId)
    {
        var view = _renderer.GetNode($"Unit_{unitId}");
        if (view == null) return null;
        if (view is AnimationPlayer direct) return direct;
        foreach (var child in view.GetChildren())
            if (FindInTree(child) is { } found) return found;
        return null;
    }

    private static AnimationPlayer? FindInTree(Node node)
    {
        if (node is AnimationPlayer player) return player;
        foreach (var child in node.GetChildren())
            if (FindInTree(child) is { } found) return found;
        return null;
    }
}
