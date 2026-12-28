using System;
using System.Collections.Generic;
using Godot;
using Rts.Sim.World;
using SimControl = Rts.Sim.Combat.Control;

namespace Rts.Game.World;

/// <summary>Renders every neutral / capturable Oil Derrick (`neutral-oil-derrick` when no custom
/// GLB exists yet) in heavy riveted military-industrial PBR quality matching the Hegemony
/// aesthetic: procedural normal-mapped riveted steel plates, diamond-plate grated decking,
/// chipped diagonal yellow/black hazard chevrons, corrugated crude silos with flanged manifold
/// pipes and valve wheels, armored control bunker with recessed mullioned visor and rotating
/// radar dish, multi-tier lattice derrick with catwalk balconies, moving internal hoist block,
/// compact caged aviation strobe, deck crane with pulley hook, animated volumetric shader gas
/// flare with rising smoke plumes, and a sleek 6m worldspace capture ring with live radial
/// progress fill. Reads UnitStore only; never mutates sim state.</summary>
public partial class OilRigVisuals : Node3D
{
    private const string RingShaderSource = """
        shader_type spatial;
        render_mode unshaded, blend_mix, depth_draw_never, cull_disabled;

        uniform vec4 base_color : source_color = vec4(0.92, 0.72, 0.24, 0.55);
        uniform vec4 fill_color : source_color = vec4(0.20, 0.72, 1.00, 0.90);
        uniform float progress : hint_range(0.0, 1.0) = 0.0;
        uniform float contested : hint_range(0.0, 1.0) = 0.0;

        void fragment() {
            vec2 p = UV * 2.0 - 1.0;
            float r = length(p);
            float outer_ring = smoothstep(0.935, 0.955, r) * (1.0 - smoothstep(0.978, 0.995, r));
            float inner_hairline = smoothstep(0.900, 0.908, r) * (1.0 - smoothstep(0.914, 0.922, r)) * 0.45;
            float inner_fill = (1.0 - smoothstep(0.94, 0.97, r)) * 0.055;

            float ang = atan(p.x, -p.y);
            float frac = fract(ang / 6.2831853);
            float seg = smoothstep(0.14, 0.26, fract(frac * 32.0));
            float dash_ring = outer_ring * mix(0.35, 1.0, seg);

            float arc_band = smoothstep(0.865, 0.892, r) * (1.0 - smoothstep(0.955, 0.980, r));
            float in_arc = step(frac, progress) * step(0.001, progress);

            float pulse = 0.80 + 0.20 * sin(TIME * mix(2.2, 7.5, contested));
            vec3 col = mix(base_color.rgb, fill_color.rgb, in_arc);
            float a = clamp((dash_ring + inner_hairline) * base_color.a * pulse + inner_fill * base_color.a + arc_band * in_arc * fill_color.a, 0.0, 0.92);
            if (a < 0.01) discard;
            ALBEDO = col;
            ALPHA = a;
        }
        """;

    private const string FlareFireShaderSource = """
        shader_type spatial;
        render_mode unshaded, blend_add, depth_draw_never, cull_disabled;

        float hash(vec2 p) {
            p = fract(p * vec2(127.1, 311.7));
            p += dot(p, p + 34.53);
            return fract(p.x * p.y);
        }
        float noise(vec2 p) {
            vec2 i = floor(p);
            vec2 f = fract(p);
            f = f * f * (3.0 - 2.0 * f);
            return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x),
                       mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
        }

        void fragment() {
            // UV.y = 1 at bottom base, 0 at top tip (Godot QuadMesh UV)
            float h = 1.0 - UV.y;
            float x = (UV.x - 0.5) * 2.0;
            float t = TIME * 6.5;
            float n1 = noise(vec2(x * 2.6, h * 3.8 - t));
            float n2 = noise(vec2(x * 5.2 + 3.1, h * 7.5 - t * 1.45));
            float turb = (n1 * 0.65 + n2 * 0.35 - 0.5);

            // Tapered teardrop flame envelope with turbulent lick at top
            float sway = turb * (0.28 + h * 0.72);
            float half_w = mix(0.42, 0.04, pow(h, 0.85)) * (0.85 + 0.3 * n1);
            float dist = abs(x + sway) / max(half_w, 0.02);
            float shape = (1.0 - smoothstep(0.25, 1.0, dist)) * smoothstep(0.0, 0.12, h) * (1.0 - smoothstep(0.55, 1.0, h + turb * 0.35));
            if (shape < 0.03) discard;

            vec3 core = vec3(1.0, 0.95, 0.72);
            vec3 mid = vec3(1.0, 0.55, 0.10);
            vec3 outer = vec3(0.85, 0.18, 0.02);
            vec3 col = mix(outer, mid, smoothstep(0.15, 0.58, shape));
            col = mix(col, core, smoothstep(0.55, 0.90, shape) * (1.0 - h * 0.7));
            ALBEDO = col * 2.6;
            ALPHA = clamp(shape * 1.15, 0.0, 1.0);
        }
        """;

    private const string SmokeShaderSource = """
        shader_type spatial;
        render_mode unshaded, blend_mix, depth_draw_never, cull_disabled;
        uniform float puff_alpha = 0.34;
        void fragment() {
            vec2 p = UV * 2.0 - 1.0;
            float r = length(p);
            float a = (1.0 - smoothstep(0.18, 1.0, r)) * puff_alpha;
            if (a < 0.01) discard;
            ALBEDO = vec3(0.12, 0.13, 0.14);
            ALPHA = a;
        }
        """;

    private sealed class RigView
    {
        public required Node3D Root;
        public required Node3D Structure;
        public required Node3D PumpBeam;
        public required Node3D RadarDish;
        public required Node3D HoistBlock;
        public required Node3D FlareGroup;
        public required MeshInstance3D[] SmokePuffs;
        public required Vector3 SmokeOrigin;
        public required StandardMaterial3D AccentMat;
        public required StandardMaterial3D BeaconMat;
        public required ShaderMaterial RingMat;
        public int LastFaction = int.MinValue;
        public bool LastWrecked;
    }

    // Shared procedural PBR industrial materials (generated once and reused across rigs).
    private static StandardMaterial3D? _steelPlateMat;
    private static StandardMaterial3D? _steelDarkMat;
    private static StandardMaterial3D? _deckGrateMat;
    private static StandardMaterial3D? _hazardMat;
    private static StandardMaterial3D? _tankMat;
    private static StandardMaterial3D? _helipadMat;
    private static StandardMaterial3D? _rustPipeMat;
    private static StandardMaterial3D? _glassMat;
    private static StandardMaterial3D? _valveRedMat;
    private static ShaderMaterial? _flareFireMat;
    private static Shader? _ringShader;
    private static Shader? _smokeShader;

    private readonly Dictionary<int, RigView> _rigs = new();
    private readonly HashSet<int> _seen = new();
    private readonly List<int> _stale = new();
    private float _time;

    /// <summary>True when this unit is rendered by OilRigVisuals instead of UnitRenderer's generic stand-in.</summary>
    public static bool HandlesUnit(Unit u) =>
        u.Building?.Id == "neutral-oil-derrick" && ModelRegistry.SceneFor("neutral-oil-derrick") == null;

    public void Update(UnitStore units, float dt)
    {
        _time += dt;
        _seen.Clear();

        var list = units.Units;
        for (var i = 0; i < list.Count; i++)
        {
            var u = list[i];
            if (!HandlesUnit(u) || u.Hp.Raw <= 0) continue;

            var id = u.Id.Value;
            _seen.Add(id);

            if (!_rigs.TryGetValue(id, out var view))
            {
                view = CreateRigView((float)u.Ability.HoldRadius.ToDouble());
                AddChild(view.Root);
                _rigs[id] = view;
            }

            view.Root.Position = new Vector3((float)u.Position.X.ToDouble(), 0f, (float)u.Position.Y.ToDouble());

            var wrecked = u.Building is { Wrecked: true };
            var faction = u.Faction;
            var ownerColor = FactionAccent(faction);

            if (view.LastFaction != faction || view.LastWrecked != wrecked)
            {
                view.LastFaction = faction;
                view.LastWrecked = wrecked;

                var accentCol = wrecked ? new Color(0.24f, 0.23f, 0.22f) : ownerColor;
                view.AccentMat.AlbedoColor = accentCol;
                view.BeaconMat.AlbedoColor = wrecked ? new Color(0.16f, 0.16f, 0.16f) : ownerColor.Lightened(0.22f);
                view.BeaconMat.Emission = wrecked ? Colors.Black : ownerColor.Lightened(0.22f);
                view.BeaconMat.EmissionEnergyMultiplier = wrecked ? 0f : 3.2f;
                view.FlareGroup.Visible = !wrecked;
                foreach (var p in view.SmokePuffs) p.Visible = !wrecked;
                view.Structure.RotationDegrees = wrecked ? new Vector3(4.5f, 0f, -5.5f) : Vector3.Zero;
                view.Structure.Position = wrecked ? new Vector3(0f, -0.18f, 0f) : Vector3.Zero;
            }

            // Live industrial motion while operational: pumpjack, rotating radar, traveling derrick hoist,
            // pulsing caged strobe, and rising smoke wisps drifting off the gas flare.
            if (!wrecked)
            {
                view.PumpBeam.RotationDegrees = new Vector3(MathF.Sin(_time * 2.1f) * 14.0f, 0f, 0f);
                view.RadarDish.Rotation = new Vector3(0f, _time * 1.15f, 0f);
                view.HoistBlock.Position = new Vector3(-0.15f, 3.05f + MathF.Sin(_time * 0.9f) * 1.15f, -0.15f);

                var strobe = 1.6f + 2.4f * MathF.Pow(0.5f + 0.5f * MathF.Sin(_time * 4.5f), 2.5f);
                view.BeaconMat.EmissionEnergyMultiplier = strobe;

                for (var s = 0; s < view.SmokePuffs.Length; s++)
                {
                    var phase = (_time * 0.34f + s / (float)view.SmokePuffs.Length) % 1.0f;
                    var puff = view.SmokePuffs[s];
                    puff.Position = view.SmokeOrigin + new Vector3(
                        phase * 1.35f + MathF.Sin(_time * 1.8f + s * 2.1f) * 0.12f,
                        0.45f + phase * 2.45f,
                        -phase * 0.75f + MathF.Cos(_time * 1.5f + s * 1.7f) * 0.10f);
                    var sc = 0.28f + phase * 1.15f;
                    puff.Scale = new Vector3(sc, sc, sc);
                    if (puff.MaterialOverride is ShaderMaterial sm)
                        sm.SetShaderParameter("puff_alpha", MathF.Sin(phase * MathF.PI) * 0.36f);
                }
            }

            // Live 6m capture zone ring + radial progress sweep.
            var progress = wrecked ? 0f : Math.Clamp(u.HoldProgress / (float)SimControl.HoldTicks, 0f, 1f);
            var state = SimControl.StateOf(u, units);
            var contested = state == SimControl.State.Contested ? 1f : 0f;
            var fillCol = u.HoldFaction >= 0 ? FactionAccent(u.HoldFaction) : ownerColor;
            var ringBase = wrecked
                ? new Color(0.45f, 0.44f, 0.42f, 0.35f)
                : new Color(ownerColor.R, ownerColor.G, ownerColor.B, faction < 0 ? 0.62f : 0.70f);

            view.RingMat.SetShaderParameter("base_color", ringBase);
            view.RingMat.SetShaderParameter("fill_color", new Color(fillCol.R, fillCol.G, fillCol.B, 0.94f));
            view.RingMat.SetShaderParameter("progress", progress);
            view.RingMat.SetShaderParameter("contested", contested);
        }

        _stale.Clear();
        foreach (var id in _rigs.Keys)
            if (!_seen.Contains(id)) _stale.Add(id);
        for (var i = 0; i < _stale.Count; i++)
        {
            _rigs[_stale[i]].Root.QueueFree();
            _rigs.Remove(_stale[i]);
        }
    }

    private static Color FactionAccent(int faction) => faction switch
    {
        0 => RenderPalette.Selection(0),      // Coalition crisp cyan-blue
        1 => RenderPalette.Selection(1),      // Hegemony crimson-red
        2 => RenderPalette.Selection(2),      // Ascendant bright violet
        _ => new Color(0.88f, 0.64f, 0.18f),  // Neutral weathered industrial amber-gold
    };

    private RigView CreateRigView(float holdRadius)
    {
        EnsureSharedMaterials();

        var root = new Node3D { Name = "OilRig" };
        var structure = new Node3D { Name = "Structure" };
        root.AddChild(structure);

        // Per-rig dynamic faction accent & beacon materials so multiple rigs could differ independently.
        var accentMat = new StandardMaterial3D
        {
            AlbedoTexture = _steelPlateMat!.AlbedoTexture,
            NormalEnabled = true,
            NormalTexture = _steelPlateMat.NormalTexture,
            NormalScale = 0.85f,
            AlbedoColor = new Color(0.88f, 0.64f, 0.18f),
            Roughness = 0.56f,
            Metallic = 0.32f,
            Uv1Triplanar = true,
            Uv1Scale = new Vector3(0.45f, 0.45f, 0.45f),
        };
        var beaconMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(1.0f, 0.76f, 0.22f),
            EmissionEnabled = true,
            Emission = new Color(1.0f, 0.68f, 0.15f),
            EmissionEnergyMultiplier = 3.0f,
            Roughness = 0.22f,
        };

        const float deckY = 0.72f;
        const float legSpan = 1.54f;

        // --- 1. Armored Offshore/Inland Steel Caisson Base & Deep Cross-Braced Jacket Legs ---
        var waterY = TerrainBuilder.WaterLevel;
        foreach (var sx in new[] { -1f, 1f })
            foreach (var sz in new[] { -1f, 1f })
            {
                // Heavy riveted corner caisson column extending deep into the -7.8m ocean seabed (-8.4m to +0.72m)
                AddBox(structure, new Vector3(sx * legSpan, -3.84f, sz * legSpan), new Vector3(0.40f, 9.12f, 0.40f), _steelDarkMat!);
                // Upper deck-level armored corner gusset collar + hazard bumper
                AddBox(structure, new Vector3(sx * legSpan, 0.16f, sz * legSpan), new Vector3(0.54f, 0.38f, 0.54f), _hazardMat!);
                AddBox(structure, new Vector3(sx * legSpan, 0.48f, sz * legSpan), new Vector3(0.48f, 0.18f, 0.48f), _steelPlateMat!);
                // Ocean waterline marine fender collar at WaterLevel (-3.40m)
                AddBox(structure, new Vector3(sx * legSpan, waterY + 0.12f, sz * legSpan), new Vector3(0.58f, 0.48f, 0.58f), _hazardMat!);
                AddBox(structure, new Vector3(sx * legSpan, waterY - 0.25f, sz * legSpan), new Vector3(0.52f, 0.24f, 0.52f), _steelPlateMat!);
            }
        // Multi-tier under-deck & offshore jacket I-beam cross-bracing
        foreach (var braceY in new[] { 0.30f, -1.55f, waterY + 0.10f })
        {
            AddBox(structure, new Vector3(0f, braceY, -legSpan), new Vector3(legSpan * 2f, 0.18f, 0.18f), _steelDarkMat!);
            AddBox(structure, new Vector3(0f, braceY, legSpan), new Vector3(legSpan * 2f, 0.18f, 0.18f), _steelDarkMat!);
            AddBox(structure, new Vector3(-legSpan, braceY, 0f), new Vector3(0.18f, 0.18f, legSpan * 2f), _steelDarkMat!);
            AddBox(structure, new Vector3(legSpan, braceY, 0f), new Vector3(0.18f, 0.18f, legSpan * 2f), _steelDarkMat!);
        }
        // Upper & lower offshore jacket X-braces
        foreach (var (yLo, yHi) in new[] { (-1.45f, 0.30f), (waterY + 0.15f, -1.55f) })
        {
            AddStrut(structure, new Vector3(-legSpan, yLo, legSpan), new Vector3(legSpan, yHi, legSpan), 0.11f, _steelDarkMat!);
            AddStrut(structure, new Vector3(legSpan, yLo, legSpan), new Vector3(-legSpan, yHi, legSpan), 0.11f, _steelDarkMat!);
            AddStrut(structure, new Vector3(-legSpan, yLo, -legSpan), new Vector3(legSpan, yHi, -legSpan), 0.11f, _steelDarkMat!);
            AddStrut(structure, new Vector3(legSpan, yLo, -legSpan), new Vector3(-legSpan, yHi, -legSpan), 0.11f, _steelDarkMat!);
        }

        // Exterior steel boarding ladder on front-right leg
        for (var ry = -0.25f; ry <= deckY + 0.1f; ry += 0.22f)
            AddBox(structure, new Vector3(0.45f, ry, 1.96f), new Vector3(0.32f, 0.04f, 0.04f), _steelDarkMat!);
        AddBox(structure, new Vector3(0.29f, 0.28f, 1.96f), new Vector3(0.04f, 1.25f, 0.04f), _steelDarkMat!);
        AddBox(structure, new Vector3(0.61f, 0.28f, 1.96f), new Vector3(0.04f, 1.25f, 0.04f), _steelDarkMat!);

        // --- 2. Heavy Diamond-Plate Industrial Deck + Diagonal Hazard Skirts + Handrails ---
        AddBox(structure, new Vector3(0f, deckY, 0f), new Vector3(3.86f, 0.28f, 3.86f), _steelPlateMat!);
        AddBox(structure, new Vector3(0f, deckY + 0.165f, 0f), new Vector3(3.64f, 0.06f, 3.64f), _deckGrateMat!);
        // Chipped yellow/black diagonal hazard chevron edge bumpers on all 4 sides
        AddBox(structure, new Vector3(0f, deckY + 0.06f, -1.94f), new Vector3(3.90f, 0.14f, 0.07f), _hazardMat!);
        AddBox(structure, new Vector3(0f, deckY + 0.06f, 1.94f), new Vector3(3.90f, 0.14f, 0.07f), _hazardMat!);
        AddBox(structure, new Vector3(-1.94f, deckY + 0.06f, 0f), new Vector3(0.07f, 0.14f, 3.90f), _hazardMat!);
        AddBox(structure, new Vector3(1.94f, deckY + 0.06f, 0f), new Vector3(0.07f, 0.14f, 3.90f), _hazardMat!);
        // Faction identification armor skirt right underneath the hazard strip
        AddBox(structure, new Vector3(0f, deckY - 0.11f, -1.92f), new Vector3(3.70f, 0.13f, 0.08f), accentMat);
        AddBox(structure, new Vector3(0f, deckY - 0.11f, 1.92f), new Vector3(3.70f, 0.13f, 0.08f), accentMat);
        AddBox(structure, new Vector3(-1.92f, deckY - 0.11f, 0f), new Vector3(0.08f, 0.13f, 3.70f), accentMat);
        AddBox(structure, new Vector3(1.92f, deckY - 0.11f, 0f), new Vector3(0.08f, 0.13f, 3.70f), accentMat);

        // Perimeter safety handrails & stanchion posts around deck edge
        AddHandrailRun(structure, new Vector3(-1.84f, deckY + 0.19f, -1.84f), new Vector3(1.84f, deckY + 0.19f, -1.84f), _steelDarkMat!);
        AddHandrailRun(structure, new Vector3(1.84f, deckY + 0.19f, -1.84f), new Vector3(1.84f, deckY + 0.19f, 0.45f), _steelDarkMat!);
        AddHandrailRun(structure, new Vector3(-1.84f, deckY + 0.19f, -1.84f), new Vector3(-1.84f, deckY + 0.19f, 0.35f), _steelDarkMat!);
        AddHandrailRun(structure, new Vector3(-0.30f, deckY + 0.19f, 1.84f), new Vector3(0.25f, deckY + 0.19f, 1.84f), _steelDarkMat!);

        // Textured weathered circular Helipad (+X, +Z corner): dark steel base disc + centered PlaneMesh decal
        AddCyl(structure, new Vector3(1.06f, deckY + 0.21f, 1.06f), 0.72f, 0.05f, _steelDarkMat!);
        structure.AddChild(new MeshInstance3D
        {
            Name = "HelipadDecal",
            Mesh = new PlaneMesh { Size = new Vector2(1.42f, 1.42f) },
            MaterialOverride = _helipadMat!,
            Position = new Vector3(1.06f, deckY + 0.242f, 1.06f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        // --- 3. Armored Military-Industrial Control Bunker (-X, +Z corner) ---
        var bunkPos = new Vector3(-1.08f, deckY + 0.56f, 1.06f);
        AddBox(structure, bunkPos, new Vector3(1.26f, 0.78f, 1.16f), _steelPlateMat!);
        // Lower reinforced armor skirt + corner pilaster ribs
        AddBox(structure, bunkPos + new Vector3(0f, -0.28f, 0f), new Vector3(1.34f, 0.24f, 1.24f), _steelDarkMat!);
        // Angled armored overhanging blast visor roof + faction roof band
        AddBox(structure, bunkPos + new Vector3(0f, 0.44f, 0.04f), new Vector3(1.34f, 0.12f, 1.26f), _steelDarkMat!);
        AddBox(structure, bunkPos + new Vector3(0f, 0.53f, 0f), new Vector3(1.16f, 0.08f, 1.06f), accentMat);
        // Recessed armored glass viewport + vertical steel window mullions (like Foundry Crawler cab!)
        AddBox(structure, bunkPos + new Vector3(0f, 0.14f, 0.59f), new Vector3(0.92f, 0.26f, 0.06f), _glassMat!);
        foreach (var mx in new[] { -0.28f, 0.0f, 0.28f })
            AddBox(structure, bunkPos + new Vector3(mx, 0.14f, 0.615f), new Vector3(0.05f, 0.28f, 0.05f), _steelDarkMat!);
        AddBox(structure, bunkPos + new Vector3(-0.64f, 0.14f, 0f), new Vector3(0.06f, 0.26f, 0.76f), _glassMat!);
        AddBox(structure, bunkPos + new Vector3(-0.665f, 0.14f, 0f), new Vector3(0.05f, 0.28f, 0.05f), _steelDarkMat!);
        // Rooftop HVAC chiller box + twin comms whip antennas
        AddBox(structure, bunkPos + new Vector3(-0.28f, 0.66f, -0.20f), new Vector3(0.46f, 0.20f, 0.36f), _steelDarkMat!);
        AddCyl(structure, bunkPos + new Vector3(-0.46f, 1.15f, -0.34f), 0.018f, 1.15f, _steelDarkMat!);
        AddCyl(structure, bunkPos + new Vector3(-0.36f, 1.02f, -0.38f), 0.014f, 0.88f, _steelDarkMat!);

        // Slowly rotating slatted radar dish on bunker roof
        var radarMount = bunkPos + new Vector3(0.28f, 0.62f, -0.10f);
        AddCyl(structure, radarMount, 0.07f, 0.20f, _steelDarkMat!);
        var radarDish = new Node3D { Name = "RadarDish", Position = radarMount + new Vector3(0f, 0.16f, 0f) };
        structure.AddChild(radarDish);
        AddBox(radarDish, new Vector3(0f, 0.10f, 0f), new Vector3(0.56f, 0.24f, 0.06f), _steelPlateMat!);
        AddBox(radarDish, new Vector3(0f, 0.10f, 0.12f), new Vector3(0.06f, 0.06f, 0.22f), _steelDarkMat!);

        // --- 4. Twin Corrugated Crude Oil Silos + Overhead Catwalk + Flanged Manifold Piping ---
        foreach (var tx in new[] { 0.86f, 1.48f })
        {
            AddCyl(structure, new Vector3(tx, deckY + 0.86f, -1.06f), 0.31f, 1.38f, _tankMat!);
            // Bolted conical top dome + bottom structural skirt ring + faction band
            AddCone(structure, new Vector3(tx, deckY + 1.66f, -1.06f), 0.32f, 0.08f, 0.22f, _steelDarkMat!);
            AddCyl(structure, new Vector3(tx, deckY + 1.24f, -1.06f), 0.328f, 0.20f, accentMat);
            AddCyl(structure, new Vector3(tx, deckY + 0.26f, -1.06f), 0.335f, 0.16f, _steelDarkMat!);
            AddCyl(structure, new Vector3(tx, deckY + 0.72f, -1.06f), 0.322f, 0.06f, _steelDarkMat!);
        }
        // Overhead steel inspection catwalk bridging twin silos
        AddBox(structure, new Vector3(1.17f, deckY + 1.72f, -1.06f), new Vector3(0.76f, 0.06f, 0.26f), _deckGrateMat!);
        // Flanged rusty steel crude manifold pipes + red valve handwheels
        AddCylX(structure, new Vector3(0.45f, deckY + 0.42f, -0.78f), 0.09f, 1.15f, _rustPipeMat!);
        AddCylX(structure, new Vector3(0.45f, deckY + 0.62f, -0.56f), 0.075f, 0.96f, _steelDarkMat!);
        foreach (var fx in new[] { 0.15f, 0.55f, 0.88f })
            AddCylX(structure, new Vector3(fx, deckY + 0.42f, -0.78f), 0.125f, 0.05f, _steelDarkMat!);
        // Industrial valve handwheels
        AddCyl(structure, new Vector3(0.38f, deckY + 0.58f, -0.78f), 0.11f, 0.035f, _valveRedMat!);
        AddCyl(structure, new Vector3(0.68f, deckY + 0.76f, -0.56f), 0.095f, 0.035f, _valveRedMat!);

        // --- 5. Armored Diesel Pump/Generator House + Perforated Exhaust Stack ---
        var genPos = new Vector3(-0.35f, deckY + 0.48f, -1.35f);
        AddBox(structure, genPos, new Vector3(0.96f, 0.58f, 0.68f), _steelPlateMat!);
        AddBox(structure, genPos + new Vector3(0f, 0.31f, 0f), new Vector3(1.00f, 0.06f, 0.72f), _steelDarkMat!);
        // Twin heavy dark exhaust stacks with perforated heat shields
        foreach (var ex in new[] { -0.26f, -0.06f })
        {
            AddCyl(structure, genPos + new Vector3(ex, 0.72f, -0.18f), 0.065f, 0.95f, _rustPipeMat!);
            AddCyl(structure, genPos + new Vector3(ex, 0.62f, -0.18f), 0.095f, 0.48f, _steelDarkMat!);
        }

        // --- 6. Heavy Multi-Tier Lattice Derrick Tower + 2 Catwalks + Traveling Hoist + Caged Strobe ---
        var towerCenter = new Vector3(-0.15f, deckY + 0.18f, -0.15f);
        const float towerH = 5.35f;
        const float rBot = 0.76f;
        const float rTop = 0.25f;

        // Heavy riveted base plinth under the derrick legs
        AddBox(structure, towerCenter + new Vector3(0f, 0.12f, 0f), new Vector3(1.66f, 0.24f, 1.66f), _steelDarkMat!);

        // 4 tapered corner structural I-beam legs
        foreach (var sx in new[] { -1f, 1f })
            foreach (var sz in new[] { -1f, 1f })
            {
                var p0 = towerCenter + new Vector3(sx * rBot, 0.12f, sz * rBot);
                var p1 = towerCenter + new Vector3(sx * rTop, towerH, sz * rTop);
                AddStrut(structure, p0, p1, 0.115f, _steelPlateMat!);
            }

        // 6 lattice collar tiers + double X-bracing + 2 grated maintenance catwalk balconies
        const int levels = 6;
        for (var lv = 0; lv < levels; lv++)
        {
            var t0 = lv / (float)levels;
            var t1 = (lv + 1) / (float)levels;
            var y0 = towerCenter.Y + 0.12f + t0 * (towerH - 0.12f);
            var y1 = towerCenter.Y + 0.12f + t1 * (towerH - 0.12f);
            var rad0 = Mathf.Lerp(rBot, rTop, t0);
            var rad1 = Mathf.Lerp(rBot, rTop, t1);

            var c00 = new Vector3(towerCenter.X - rad1, y1, towerCenter.Z - rad1);
            var c10 = new Vector3(towerCenter.X + rad1, y1, towerCenter.Z - rad1);
            var c11 = new Vector3(towerCenter.X + rad1, y1, towerCenter.Z + rad1);
            var c01 = new Vector3(towerCenter.X - rad1, y1, towerCenter.Z + rad1);
            AddStrut(structure, c00, c10, 0.068f, _steelDarkMat!);
            AddStrut(structure, c10, c11, 0.068f, _steelDarkMat!);
            AddStrut(structure, c11, c01, 0.068f, _steelDarkMat!);
            AddStrut(structure, c01, c00, 0.068f, _steelDarkMat!);

            var b00 = new Vector3(towerCenter.X - rad0, y0, towerCenter.Z - rad0);
            var b10 = new Vector3(towerCenter.X + rad0, y0, towerCenter.Z - rad0);
            var b11 = new Vector3(towerCenter.X + rad0, y0, towerCenter.Z + rad0);
            var b01 = new Vector3(towerCenter.X - rad0, y0, towerCenter.Z + rad0);
            AddStrut(structure, b00, c10, 0.044f, _steelDarkMat!);
            AddStrut(structure, b10, c00, 0.044f, _steelDarkMat!);
            AddStrut(structure, b10, c11, 0.044f, _steelDarkMat!);
            AddStrut(structure, b11, c10, 0.044f, _steelDarkMat!);
            AddStrut(structure, b11, c01, 0.044f, _steelDarkMat!);
            AddStrut(structure, b01, c11, 0.044f, _steelDarkMat!);
            AddStrut(structure, b01, c00, 0.044f, _steelDarkMat!);
            AddStrut(structure, b00, c01, 0.044f, _steelDarkMat!);

            // Grated maintenance catwalk balconies at levels 2 and 4
            if (lv == 2 || lv == 4)
            {
                var catW = rad1 * 2f + 0.56f;
                AddBox(structure, new Vector3(towerCenter.X, y1, towerCenter.Z), new Vector3(catW, 0.06f, catW), _deckGrateMat!);
                var hr = catW * 0.5f - 0.02f;
                AddHandrailRun(structure, new Vector3(towerCenter.X - hr, y1 + 0.03f, towerCenter.Z - hr), new Vector3(towerCenter.X + hr, y1 + 0.03f, towerCenter.Z - hr), _steelDarkMat!, 0.24f);
                AddHandrailRun(structure, new Vector3(towerCenter.X + hr, y1 + 0.03f, towerCenter.Z - hr), new Vector3(towerCenter.X + hr, y1 + 0.03f, towerCenter.Z + hr), _steelDarkMat!, 0.24f);
                AddHandrailRun(structure, new Vector3(towerCenter.X + hr, y1 + 0.03f, towerCenter.Z + hr), new Vector3(towerCenter.X - hr, y1 + 0.03f, towerCenter.Z + hr), _steelDarkMat!, 0.24f);
                AddHandrailRun(structure, new Vector3(towerCenter.X - hr, y1 + 0.03f, towerCenter.Z + hr), new Vector3(towerCenter.X - hr, y1 + 0.03f, towerCenter.Z - hr), _steelDarkMat!, 0.24f);
            }
        }

        // Central vertical drill shaft + animated traveling hoist block inside derrick
        AddCyl(structure, towerCenter + new Vector3(0f, towerH * 0.48f, 0f), 0.10f, towerH * 0.92f, _rustPipeMat!);
        var hoistBlock = new Node3D { Name = "HoistBlock", Position = new Vector3(-0.15f, 3.05f, -0.15f) };
        structure.AddChild(hoistBlock);
        AddBox(hoistBlock, Vector3.Zero, new Vector3(0.34f, 0.52f, 0.34f), _hazardMat!);
        AddBox(hoistBlock, new Vector3(0f, -0.32f, 0f), new Vector3(0.20f, 0.18f, 0.20f), _steelDarkMat!);

        // Crown pulley housing + faction collar + realistic COMPACT caged strobe beacon (no giant sphere!)
        var crownY = towerCenter.Y + towerH;
        AddBox(structure, new Vector3(towerCenter.X, crownY + 0.14f, towerCenter.Z), new Vector3(0.74f, 0.26f, 0.74f), _steelPlateMat!);
        AddBox(structure, new Vector3(towerCenter.X, crownY + 0.28f, towerCenter.Z), new Vector3(0.78f, 0.10f, 0.78f), accentMat);
        // Twin crown sheave wheels
        AddCylX(structure, new Vector3(towerCenter.X, crownY + 0.42f, towerCenter.Z), 0.16f, 0.12f, _steelDarkMat!);
        // Compact caged aviation beacon mast
        AddCyl(structure, new Vector3(towerCenter.X, crownY + 0.62f, towerCenter.Z), 0.045f, 0.36f, _steelDarkMat!);
        AddCyl(structure, new Vector3(towerCenter.X, crownY + 0.80f, towerCenter.Z), 0.12f, 0.06f, _steelDarkMat!);
        AddCyl(structure, new Vector3(towerCenter.X, crownY + 1.02f, towerCenter.Z), 0.11f, 0.05f, _steelDarkMat!);
        // 4 fine wire cage bars around the compact beacon lens
        foreach (var bx in new[] { -0.10f, 0.10f })
            foreach (var bz in new[] { -0.10f, 0.10f })
                AddBox(structure, new Vector3(towerCenter.X + bx, crownY + 0.91f, towerCenter.Z + bz), new Vector3(0.022f, 0.22f, 0.022f), _steelDarkMat!);
        var beacon = new MeshInstance3D
        {
            Name = "CrownBeacon",
            Mesh = new CylinderMesh { TopRadius = 0.085f, BottomRadius = 0.095f, Height = 0.18f, RadialSegments = 12 },
            MaterialOverride = beaconMat,
            Position = new Vector3(towerCenter.X, crownY + 0.91f, towerCenter.Z),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        structure.AddChild(beacon);

        // --- 7. Animated Heavy Walking-Beam Pumpjack (-X, -Z quadrant) ---
        var pumpBase = new Vector3(-1.26f, deckY + 0.18f, -0.96f);
        AddBox(structure, pumpBase + new Vector3(0f, 0.56f, 0f), new Vector3(0.28f, 1.12f, 0.42f), _steelPlateMat!);
        AddStrut(structure, pumpBase + new Vector3(0f, 0.04f, -0.45f), pumpBase + new Vector3(0f, 1.08f, 0f), 0.10f, _steelDarkMat!);
        AddStrut(structure, pumpBase + new Vector3(0f, 0.04f, 0.45f), pumpBase + new Vector3(0f, 1.08f, 0f), 0.10f, _steelDarkMat!);
        var pumpBeam = new Node3D { Name = "PumpBeam", Position = pumpBase + new Vector3(0f, 1.14f, 0f) };
        structure.AddChild(pumpBeam);
        AddBox(pumpBeam, Vector3.Zero, new Vector3(0.20f, 0.20f, 1.46f), _hazardMat!);
        AddBox(pumpBeam, new Vector3(0f, -0.06f, 0.72f), new Vector3(0.30f, 0.52f, 0.24f), _steelDarkMat!);
        AddBox(pumpBeam, new Vector3(0f, 0.05f, -0.68f), new Vector3(0.34f, 0.36f, 0.30f), accentMat);

        // --- 8. Sleek Offshore Deck Crane (+X, center-right edge, matching Foundry Crawler vibe) ---
        var craneBase = new Vector3(1.52f, deckY + 0.18f, 0.06f);
        AddCyl(structure, craneBase + new Vector3(0f, 0.30f, 0f), 0.22f, 0.60f, _steelDarkMat!);
        AddBox(structure, craneBase + new Vector3(0f, 0.68f, 0f), new Vector3(0.46f, 0.34f, 0.52f), _steelPlateMat!);
        var jibStart = craneBase + new Vector3(0.06f, 0.78f, 0.08f);
        var jibTip = craneBase + new Vector3(1.38f, 2.15f, 0.62f);
        AddStrut(structure, jibStart, jibTip, 0.13f, _hazardMat!);
        AddStrut(structure, craneBase + new Vector3(0.14f, 0.52f, 0.10f), jibStart.Lerp(jibTip, 0.42f), 0.07f, _rustPipeMat!);
        AddStrut(structure, jibTip, jibTip + new Vector3(0f, -0.95f, 0f), 0.025f, _steelDarkMat!);
        AddBox(structure, jibTip + new Vector3(0f, -1.02f, 0f), new Vector3(0.18f, 0.22f, 0.14f), _hazardMat!);

        // --- 9. Truss Gas Flare Boom + Volumetric Shader Flame + Rising Dark Smoke Plume ---
        var flareBase = new Vector3(-1.42f, deckY + 0.22f, -1.42f);
        var flareTip = new Vector3(-2.58f, deckY + 2.92f, -2.28f);
        AddStrut(structure, flareBase, flareTip, 0.11f, _steelDarkMat!);
        AddStrut(structure, flareBase + new Vector3(0.28f, 0f, 0f), flareTip + new Vector3(0.08f, -0.25f, 0.06f), 0.06f, _steelDarkMat!);
        // Burner nozzle shroud at boom tip
        AddCyl(structure, flareTip + new Vector3(0f, 0.12f, 0f), 0.13f, 0.26f, _rustPipeMat!);

        // Crossed turbulent fire shader quads (3 planes at 60 deg so it reads volumetric from every angle!)
        var flareGroup = new Node3D { Name = "GasFlareFire", Position = flareTip + new Vector3(0f, 0.68f, 0f) };
        structure.AddChild(flareGroup);
        for (var fi = 0; fi < 3; fi++)
        {
            flareGroup.AddChild(new MeshInstance3D
            {
                Mesh = new QuadMesh { Size = new Vector2(0.76f, 1.15f) },
                MaterialOverride = _flareFireMat!,
                RotationDegrees = new Vector3(0f, fi * 60f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }

        // 4 drifting dark industrial smoke puffs rising downwind from the gas flare
        var smokeOrigin = flareTip + new Vector3(0f, 0.72f, 0f);
        var smokePuffs = new MeshInstance3D[4];
        for (var s = 0; s < smokePuffs.Length; s++)
        {
            var sm = new ShaderMaterial { Shader = _smokeShader! };
            sm.SetShaderParameter("puff_alpha", 0.30f);
            var puff = new MeshInstance3D
            {
                Name = $"SmokePuff{s}",
                Mesh = new QuadMesh { Size = new Vector2(0.85f, 0.85f) },
                MaterialOverride = sm,
                Position = smokeOrigin,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                RotationDegrees = new Vector3(-48f, -35f, 0f),
            };
            structure.AddChild(puff);
            smokePuffs[s] = puff;
        }

        // --- 10. Sleek Worldspace 6m Hold-Capture Perimeter Ring & Live Radial Progress Arc ---
        var ringMat = new ShaderMaterial { Shader = _ringShader! };
        var ringDiam = Math.Max(4f, holdRadius) * 2f;
        var ring = new MeshInstance3D
        {
            Name = "CaptureZoneRing",
            Mesh = new PlaneMesh { Size = new Vector2(ringDiam, ringDiam) },
            MaterialOverride = ringMat,
            Position = new Vector3(0f, 0.25f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        root.AddChild(ring);

        return new RigView
        {
            Root = root,
            Structure = structure,
            PumpBeam = pumpBeam,
            RadarDish = radarDish,
            HoistBlock = hoistBlock,
            FlareGroup = flareGroup,
            SmokePuffs = smokePuffs,
            SmokeOrigin = smokeOrigin,
            AccentMat = accentMat,
            BeaconMat = beaconMat,
            RingMat = ringMat,
        };
    }

    // --- Procedural 256x256 weathered Hegemony-style PBR industrial texture synthesis ---

    private static void EnsureSharedMaterials()
    {
        if (_steelPlateMat != null) return;

        _ringShader = new Shader { Code = RingShaderSource };
        _flareFireMat = new ShaderMaterial { Shader = new Shader { Code = FlareFireShaderSource } };
        _smokeShader = new Shader { Code = SmokeShaderSource };

        _steelPlateMat = BuildRivetedSteelMaterial(new Color(0.47f, 0.50f, 0.43f), rustAmount: 0.34f, metallic: 0.38f, scale: 0.42f);
        _steelDarkMat = BuildRivetedSteelMaterial(new Color(0.28f, 0.30f, 0.31f), rustAmount: 0.25f, metallic: 0.45f, scale: 0.55f);
        _deckGrateMat = BuildDiamondGrateMaterial();
        _hazardMat = BuildHazardChevronMaterial();
        _tankMat = BuildCorrugatedTankMaterial();
        _helipadMat = BuildHelipadMaterial();

        _rustPipeMat = new StandardMaterial3D
        {
            AlbedoTexture = _steelDarkMat.AlbedoTexture,
            NormalEnabled = true,
            NormalTexture = _steelDarkMat.NormalTexture,
            AlbedoColor = new Color(0.46f, 0.32f, 0.22f),
            Roughness = 0.72f,
            Metallic = 0.52f,
            Uv1Triplanar = true,
        };
        _glassMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.14f, 0.26f, 0.32f),
            EmissionEnabled = true,
            Emission = new Color(0.28f, 0.22f, 0.10f),
            EmissionEnergyMultiplier = 0.55f,
            Roughness = 0.14f,
            Metallic = 0.55f,
        };
        _valveRedMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.72f, 0.18f, 0.14f),
            Roughness = 0.45f,
            Metallic = 0.35f,
        };
    }

    private static StandardMaterial3D BuildRivetedSteelMaterial(Color baseTint, float rustAmount, float metallic, float scale)
    {
        const int S = 256;
        var alb = new byte[S * S * 4];
        var hMap = new float[S * S];
        var rMap = new float[S * S];

        for (var y = 0; y < S; y++)
            for (var x = 0; x < S; x++)
            {
                var u = x / (float)S;
                var v = y / (float)S;
                // 2x2 bolted armor plates with recessed seams & corner rivets
                var px = (x % 128);
                var py = (y % 128);
                var seam = (px < 3 || px > 124 || py < 3 || py > 124) ? 1f : 0f;
                var bevel = (px == 4 || px == 123 || py == 4 || py == 123) ? 1f : 0f;

                // Corner & edge rivets
                var rivet = 0f;
                var rx = Math.Min(px, 127 - px);
                var ry = Math.Min(py, 127 - py);
                if (rx >= 6 && rx <= 14 && (py % 24 >= 8 && py % 24 <= 16))
                {
                    var d = MathF.Sqrt((rx - 10) * (rx - 10) + ((py % 24) - 12) * ((py % 24) - 12));
                    rivet = MathF.Max(rivet, 1f - Smoothstep(1.5f, 3.8f, d));
                }
                if (ry >= 6 && ry <= 14 && (px % 24 >= 8 && px % 24 <= 16))
                {
                    var d = MathF.Sqrt((ry - 10) * (ry - 10) + ((px % 24) - 12) * ((px % 24) - 12));
                    rivet = MathF.Max(rivet, 1f - Smoothstep(1.5f, 3.8f, d));
                }

                // Vertical rain/rust streaking + scratched brushed metal noise
                var grime = Fbm(u * 8f, v * 8f, 3, 19);
                var streak = Fbm(u * 24f, v * 4f, 3, 41);
                var scratch = Fbm(u * 36f, v * 36f, 2, 73);
                var rust = Smoothstep(0.56f, 0.84f, streak * 0.65f + grime * 0.35f + seam * 0.25f) * rustAmount;

                var h = 0.55f - seam * 0.38f + bevel * 0.14f + rivet * 0.32f + (scratch - 0.5f) * 0.12f;
                var shade = (0.86f + (grime - 0.5f) * 0.24f + bevel * 0.14f + rivet * 0.10f) * (1f - seam * 0.45f);
                var r = Math.Clamp(baseTint.R * shade, 0f, 1f);
                var g = Math.Clamp(baseTint.G * shade, 0f, 1f);
                var b = Math.Clamp(baseTint.B * shade, 0f, 1f);
                // Blend warm iron oxide rust in crevices and streaks
                r = Mathf.Lerp(r, 0.44f, rust);
                g = Mathf.Lerp(g, 0.24f, rust);
                b = Mathf.Lerp(b, 0.13f, rust);

                var i = y * S + x;
                hMap[i] = Math.Clamp(h, 0f, 1f);
                rMap[i] = Math.Clamp(0.52f + rust * 0.36f + seam * 0.25f - bevel * 0.18f + (scratch - 0.5f) * 0.18f, 0.24f, 0.96f);
                alb[i * 4 + 0] = ToByte(r);
                alb[i * 4 + 1] = ToByte(g);
                alb[i * 4 + 2] = ToByte(b);
                alb[i * 4 + 3] = 255;
            }

        return CreatePbrMat(S, alb, hMap, rMap, metallic, normalStrength: 3.2f, uvScale: scale);
    }

    private static StandardMaterial3D BuildDiamondGrateMaterial()
    {
        const int S = 256;
        var alb = new byte[S * S * 4];
        var hMap = new float[S * S];
        var rMap = new float[S * S];

        for (var y = 0; y < S; y++)
            for (var x = 0; x < S; x++)
            {
                var u = x / (float)S;
                var v = y / (float)S;
                // Industrial perforated/ribbed steel deck grating + oil stains
                var gx = (x % 16);
                var gy = (y % 16);
                var bar = (gx < 3 || gy < 3) ? 1f : 0f;
                var diag = MathF.Abs(((x + y) % 16) - 8) < 2 ? 0.65f : 0f;
                var oil = Smoothstep(0.52f, 0.80f, Fbm(u * 6f, v * 6f, 3, 107));
                var rust = Smoothstep(0.62f, 0.86f, Fbm(u * 10f, v * 10f, 2, 131)) * 0.35f;

                var h = Math.Clamp(0.20f + MathF.Max(bar, diag) * 0.65f, 0f, 1f);
                var s = Mathf.Lerp(0.14f, 0.34f, MathF.Max(bar, diag)) * (1f - oil * 0.35f);
                var r = Mathf.Lerp(s * 1.00f, 0.38f, rust);
                var g = Mathf.Lerp(s * 1.03f, 0.23f, rust);
                var b = Mathf.Lerp(s * 1.05f, 0.14f, rust);

                var i = y * S + x;
                hMap[i] = h;
                rMap[i] = Math.Clamp(0.68f - oil * 0.36f - bar * 0.12f, 0.22f, 0.94f);
                alb[i * 4 + 0] = ToByte(r);
                alb[i * 4 + 1] = ToByte(g);
                alb[i * 4 + 2] = ToByte(b);
                alb[i * 4 + 3] = 255;
            }

        return CreatePbrMat(S, alb, hMap, rMap, metallic: 0.62f, normalStrength: 3.6f, uvScale: 0.65f);
    }

    private static StandardMaterial3D BuildHazardChevronMaterial()
    {
        const int S = 256;
        var alb = new byte[S * S * 4];
        var hMap = new float[S * S];
        var rMap = new float[S * S];

        for (var y = 0; y < S; y++)
            for (var x = 0; x < S; x++)
            {
                var u = x / (float)S;
                var v = y / (float)S;
                var stripe = (((x + y) / 24) & 1) == 0;
                var chip = Fbm(u * 24f, v * 24f, 3, 211);
                var grime = Fbm(u * 10f, v * 10f, 2, 239);
                var worn = Smoothstep(0.64f, 0.82f, chip);

                var r = stripe ? 0.82f : 0.14f;
                var g = stripe ? 0.62f : 0.14f;
                var b = stripe ? 0.14f : 0.15f;
                // Chipped paint reveals dark weathered steel beneath
                r = Mathf.Lerp(r, 0.26f, worn * 0.72f) * (0.82f + grime * 0.25f);
                g = Mathf.Lerp(g, 0.25f, worn * 0.72f) * (0.82f + grime * 0.25f);
                b = Mathf.Lerp(b, 0.23f, worn * 0.72f) * (0.82f + grime * 0.25f);

                var i = y * S + x;
                hMap[i] = 0.60f - worn * 0.28f + (grime - 0.5f) * 0.10f;
                rMap[i] = Math.Clamp(0.54f + grime * 0.24f - worn * 0.16f, 0.28f, 0.92f);
                alb[i * 4 + 0] = ToByte(r);
                alb[i * 4 + 1] = ToByte(g);
                alb[i * 4 + 2] = ToByte(b);
                alb[i * 4 + 3] = 255;
            }

        return CreatePbrMat(S, alb, hMap, rMap, metallic: 0.30f, normalStrength: 2.2f, uvScale: 0.85f);
    }

    private static StandardMaterial3D BuildCorrugatedTankMaterial()
    {
        const int S = 256;
        var alb = new byte[S * S * 4];
        var hMap = new float[S * S];
        var rMap = new float[S * S];

        for (var y = 0; y < S; y++)
            for (var x = 0; x < S; x++)
            {
                var u = x / (float)S;
                var v = y / (float)S;
                var rib = 0.5f + 0.5f * MathF.Sin(u * 24f * MathF.Tau);
                var seamY = (y % 64 < 3) ? 1f : 0f;
                var drip = Fbm(u * 22f, v * 4f, 3, 313);
                var rust = Smoothstep(0.54f, 0.82f, drip + seamY * 0.30f) * 0.45f;

                var shade = (0.58f + rib * 0.14f) * (1f - seamY * 0.32f);
                var r = Mathf.Lerp(shade * 1.01f, 0.46f, rust);
                var g = Mathf.Lerp(shade * 1.00f, 0.26f, rust);
                var b = Mathf.Lerp(shade * 0.94f, 0.15f, rust);

                var i = y * S + x;
                hMap[i] = Math.Clamp(0.45f + rib * 0.35f - seamY * 0.30f, 0f, 1f);
                rMap[i] = Math.Clamp(0.48f + rust * 0.38f, 0.28f, 0.95f);
                alb[i * 4 + 0] = ToByte(r);
                alb[i * 4 + 1] = ToByte(g);
                alb[i * 4 + 2] = ToByte(b);
                alb[i * 4 + 3] = 255;
            }

        return CreatePbrMat(S, alb, hMap, rMap, metallic: 0.36f, normalStrength: 3.0f, uvScale: 0.55f);
    }

    private static StandardMaterial3D BuildHelipadMaterial()
    {
        const int S = 256;
        var alb = new byte[S * S * 4];
        var hMap = new float[S * S];
        var rMap = new float[S * S];

        for (var y = 0; y < S; y++)
            for (var x = 0; x < S; x++)
            {
                var px = (x / (float)S) * 2f - 1f;
                var py = (y / (float)S) * 2f - 1f;
                var rad = MathF.Sqrt(px * px + py * py);
                var ang = MathF.Atan2(py, px);
                var wear = Fbm(x / 24f, y / 24f, 3, 409);

                var ring = rad > 0.74f && rad < 0.86f && (((int)((ang + MathF.PI) / MathF.Tau * 16f) & 1) == 0);
                var hBarL = px > -0.36f && px < -0.18f && MathF.Abs(py) < 0.42f;
                var hBarR = px > 0.18f && px < 0.36f && MathF.Abs(py) < 0.42f;
                var hMid = MathF.Abs(px) <= 0.22f && MathF.Abs(py) < 0.10f;
                var paint = (ring || hBarL || hBarR || hMid) && wear < 0.76f;

                var baseCol = 0.21f + (wear - 0.5f) * 0.08f;
                var r = paint ? 0.84f * (0.85f + wear * 0.2f) : baseCol;
                var g = paint ? 0.66f * (0.85f + wear * 0.2f) : baseCol * 1.03f;
                var b = paint ? 0.20f * (0.85f + wear * 0.2f) : baseCol * 1.07f;

                var i = y * S + x;
                hMap[i] = 0.50f + (wear - 0.5f) * 0.16f + (paint ? 0.05f : 0f);
                rMap[i] = paint ? 0.64f : 0.84f;
                alb[i * 4 + 0] = ToByte(r);
                alb[i * 4 + 1] = ToByte(g);
                alb[i * 4 + 2] = ToByte(b);
                alb[i * 4 + 3] = rad <= 0.96f ? (byte)255 : (byte)0;
            }

        var mat = CreatePbrMat(S, alb, hMap, rMap, metallic: 0.18f, normalStrength: 1.6f, uvScale: 1.0f);
        mat.Uv1Triplanar = false;
        mat.Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor;
        mat.AlphaScissorThreshold = 0.5f;
        return mat;
    }

    private static StandardMaterial3D CreatePbrMat(
        int size, byte[] albedoBytes, float[] hMap, float[] rMap,
        float metallic, float normalStrength, float uvScale)
    {
        var nrmBytes = new byte[size * size * 3];
        var rghBytes = new byte[size * size];
        for (var y = 0; y < size; y++)
        {
            var ym = (y - 1 + size) & (size - 1);
            var yp = (y + 1) & (size - 1);
            for (var x = 0; x < size; x++)
            {
                var xm = (x - 1 + size) & (size - 1);
                var xp = (x + 1) & (size - 1);
                var dx = (hMap[y * size + xp] - hMap[y * size + xm]) * normalStrength;
                var dy = (hMap[yp * size + x] - hMap[ym * size + x]) * normalStrength;
                var nx = -dx; var ny = -dy; var nz = 1f;
                var inv = 1f / MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                var i = y * size + x;
                nrmBytes[i * 3 + 0] = ToByte(nx * inv * 0.5f + 0.5f);
                nrmBytes[i * 3 + 1] = ToByte(ny * inv * 0.5f + 0.5f);
                nrmBytes[i * 3 + 2] = ToByte(nz * inv * 0.5f + 0.5f);
                rghBytes[i] = ToByte(rMap[i]);
            }
        }

        var albImg = Image.CreateFromData(size, size, false, Image.Format.Rgba8, albedoBytes);
        albImg.GenerateMipmaps();
        var nrmImg = Image.CreateFromData(size, size, false, Image.Format.Rgb8, nrmBytes);
        nrmImg.GenerateMipmaps();
        var rghImg = Image.CreateFromData(size, size, false, Image.Format.L8, rghBytes);
        rghImg.GenerateMipmaps();

        return new StandardMaterial3D
        {
            AlbedoTexture = ImageTexture.CreateFromImage(albImg),
            NormalEnabled = true,
            NormalTexture = ImageTexture.CreateFromImage(nrmImg),
            NormalScale = 1.0f,
            RoughnessTexture = ImageTexture.CreateFromImage(rghImg),
            Roughness = 1.0f,
            Metallic = metallic,
            Uv1Triplanar = true,
            Uv1Scale = new Vector3(uvScale, uvScale, uvScale),
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
    }

    // --- Geometry helpers ---

    private static void AddHandrailRun(Node3D parent, Vector3 a, Vector3 b, Material mat, float height = 0.28f)
    {
        var dist = a.DistanceTo(b);
        if (dist < 0.05f) return;
        AddStrut(parent, a + new Vector3(0f, height, 0f), b + new Vector3(0f, height, 0f), 0.030f, mat);
        AddStrut(parent, a + new Vector3(0f, height * 0.52f, 0f), b + new Vector3(0f, height * 0.52f, 0f), 0.022f, mat);
        var posts = Math.Max(2, (int)MathF.Ceiling(dist / 0.65f) + 1);
        for (var i = 0; i < posts; i++)
        {
            var p = a.Lerp(b, i / (float)(posts - 1));
            AddBox(parent, p + new Vector3(0f, height * 0.5f, 0f), new Vector3(0.032f, height, 0.032f), mat);
        }
    }

    private static void AddBox(Node3D parent, Vector3 pos, Vector3 size, Material mat)
    {
        parent.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = size },
            MaterialOverride = mat,
            Position = pos,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        });
    }

    private static void AddCyl(Node3D parent, Vector3 pos, float radius, float height, Material mat)
    {
        parent.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = height, RadialSegments = 16 },
            MaterialOverride = mat,
            Position = pos,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        });
    }

    private static void AddCylX(Node3D parent, Vector3 pos, float radius, float length, Material mat)
    {
        parent.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = length, RadialSegments = 12 },
            MaterialOverride = mat,
            Position = pos,
            RotationDegrees = new Vector3(0f, 0f, 90f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        });
    }

    private static void AddCone(Node3D parent, Vector3 pos, float botR, float topR, float height, Material mat)
    {
        parent.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = topR, BottomRadius = botR, Height = height, RadialSegments = 16 },
            MaterialOverride = mat,
            Position = pos,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        });
    }

    private static void AddStrut(Node3D parent, Vector3 a, Vector3 b, float thickness, Material mat)
    {
        var diff = b - a;
        var len = diff.Length();
        if (len < 1e-4f) return;
        var mid = (a + b) * 0.5f;
        var dir = diff / len;
        var up = MathF.Abs(dir.Dot(Vector3.Up)) > 0.99f ? Vector3.Right : Vector3.Up;
        var xAxis = up.Cross(dir).Normalized();
        var zAxis = dir.Cross(xAxis).Normalized();
        var basis = new Basis(xAxis, dir, zAxis);
        parent.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(thickness, len, thickness) },
            MaterialOverride = mat,
            Transform = new Transform3D(basis, mid),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        });
    }

    private static float Fbm(float x, float y, int octaves, int seed)
    {
        var sum = 0f; var amp = 0.5f; var norm = 0f; var freq = 1f;
        for (var o = 0; o < octaves; o++)
        {
            sum += amp * VNoise(x * freq, y * freq, seed + o * 59);
            norm += amp; amp *= 0.5f; freq *= 2.0f;
        }
        return sum / norm;
    }

    private static float VNoise(float x, float y, int seed)
    {
        var x0 = (int)MathF.Floor(x); var y0 = (int)MathF.Floor(y);
        var fx = x - x0; var fy = y - y0;
        fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
        var a = Hash01(x0, y0, seed) + (Hash01(x0 + 1, y0, seed) - Hash01(x0, y0, seed)) * fx;
        var b = Hash01(x0, y0 + 1, seed) + (Hash01(x0 + 1, y0 + 1, seed) - Hash01(x0, y0 + 1, seed)) * fx;
        return a + (b - a) * fy;
    }

    private static float Hash01(int x, int y, int seed)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0x00FFFFFFu) / 16777215f;
        }
    }

    private static float Smoothstep(float e0, float e1, float x)
    {
        var t = Math.Clamp((x - e0) / (e1 - e0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
}
