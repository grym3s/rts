using System;
using System.Collections.Generic;
using Godot;
using SimControl = Rts.Sim.Combat.Control;
using Rts.Sim.World;

namespace Rts.Game.World;

/// <summary>Renders every neutral / capturable Oil Derrick (`neutral-oil-derrick` when no custom
/// GLB exists yet) as an iconic 3D offshore/inland industrial oil rig: heavy cross-braced steel
/// jacket legs reaching down into the lagoon or volcanic basin, raised hazard-striped steel deck
/// with helipad and control cabin, tall tapered lattice derrick tower, animated rocking pumpjack,
/// twin faction-striped crude storage tanks, glowing gas flare stack, pulsing faction beacon, and
/// a live 6m worldspace hold-capture zone ring with radial progress fill. Reads UnitStore only;
/// never mutates sim state.</summary>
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
            // Outer capture perimeter ring + subtle inner zone tint
            float outer_ring = smoothstep(0.91, 0.945, r) * (1.0 - smoothstep(0.965, 1.0, r));
            float inner_fill = (1.0 - smoothstep(0.93, 0.96, r)) * 0.11;

            // Clockwise angle from North (-Z -> UV.y = 0) in [0, 1]
            float ang = atan(p.x, -p.y);
            float frac = fract(ang / 6.2831853);

            // Segmented tactical ticks around the perimeter
            float seg = smoothstep(0.18, 0.30, fract(frac * 24.0));
            float dash_ring = outer_ring * mix(0.45, 1.0, seg);

            // Live radial capture progress arc (thick bright band sweeping clockwise)
            float arc_band = smoothstep(0.84, 0.875, r) * (1.0 - smoothstep(0.955, 0.985, r));
            float in_arc = step(frac, progress) * step(0.001, progress);

            float pulse = 0.78 + 0.22 * sin(TIME * mix(2.2, 7.0, contested));
            vec3 col = mix(base_color.rgb, fill_color.rgb, in_arc);
            float a = clamp(dash_ring * base_color.a * pulse + inner_fill * base_color.a + arc_band * in_arc * fill_color.a, 0.0, 0.95);
            if (a < 0.01) discard;
            ALBEDO = col;
            ALPHA = a;
        }
        """;

    private sealed class RigView
    {
        public required Node3D Root;
        public required Node3D Structure;
        public required Node3D PumpBeam;
        public required MeshInstance3D Beacon;
        public required MeshInstance3D Flare;
        public required StandardMaterial3D AccentMat;
        public required StandardMaterial3D BeaconMat;
        public required ShaderMaterial RingMat;
        public int LastFaction = int.MinValue;
        public bool LastWrecked;
    }

    private readonly Dictionary<int, RigView> _rigs = new();
    private readonly HashSet<int> _seen = new();
    private readonly List<int> _stale = new();
    private Shader? _ringShader;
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

                var accentCol = wrecked ? new Color(0.28f, 0.27f, 0.26f) : ownerColor;
                view.AccentMat.AlbedoColor = accentCol;
                view.BeaconMat.AlbedoColor = wrecked ? new Color(0.18f, 0.18f, 0.18f) : ownerColor.Lightened(0.25f);
                view.BeaconMat.Emission = wrecked ? Colors.Black : ownerColor.Lightened(0.25f);
                view.BeaconMat.EmissionEnergyMultiplier = wrecked ? 0f : 3.2f;
                view.Flare.Visible = !wrecked;
                view.Structure.RotationDegrees = wrecked ? new Vector3(4.5f, 0f, -5.5f) : Vector3.Zero;
                view.Structure.Position = wrecked ? new Vector3(0f, -0.18f, 0f) : Vector3.Zero;
            }

            // Animate walking-beam pumpjack and pulsing crown beacon while operational.
            if (!wrecked)
            {
                view.PumpBeam.RotationDegrees = new Vector3(MathF.Sin(_time * 2.1f) * 14.0f, 0f, 0f);
                var pulse = 2.4f + 1.4f * (0.5f + 0.5f * MathF.Sin(_time * 3.8f));
                view.BeaconMat.EmissionEnergyMultiplier = pulse;
                var flareScale = 0.85f + 0.28f * MathF.Sin(_time * 13.5f + 0.7f);
                view.Flare.Scale = new Vector3(flareScale, flareScale * 1.35f, flareScale);
            }

            // Live capture zone ring + radial progress sweep.
            var progress = wrecked ? 0f : Math.Clamp(u.HoldProgress / (float)SimControl.HoldTicks, 0f, 1f);
            var state = SimControl.StateOf(u, units);
            var contested = state == SimControl.State.Contested ? 1f : 0f;
            var fillCol = u.HoldFaction >= 0 ? FactionAccent(u.HoldFaction) : ownerColor;
            var ringBase = wrecked
                ? new Color(0.45f, 0.44f, 0.42f, 0.35f)
                : new Color(ownerColor.R, ownerColor.G, ownerColor.B, faction < 0 ? 0.65f : 0.72f);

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
        _ => new Color(0.95f, 0.72f, 0.22f),  // Neutral industrial amber-gold
    };

    private RigView CreateRigView(float holdRadius)
    {
        var root = new Node3D { Name = "OilRig" };
        var structure = new Node3D { Name = "Structure" };
        root.AddChild(structure);

        var steelDark = new StandardMaterial3D { AlbedoColor = new Color(0.22f, 0.24f, 0.26f), Roughness = 0.62f, Metallic = 0.65f };
        var steelMid = new StandardMaterial3D { AlbedoColor = new Color(0.38f, 0.40f, 0.42f), Roughness = 0.56f, Metallic = 0.58f };
        var hazardYellow = new StandardMaterial3D { AlbedoColor = new Color(0.86f, 0.66f, 0.16f), Roughness = 0.50f, Metallic = 0.20f };
        var tankShell = new StandardMaterial3D { AlbedoColor = new Color(0.68f, 0.69f, 0.66f), Roughness = 0.48f, Metallic = 0.35f };
        var accentMat = new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.72f, 0.22f), Roughness = 0.40f, Metallic = 0.30f };
        var glassMat = new StandardMaterial3D { AlbedoColor = new Color(0.16f, 0.30f, 0.38f), Roughness = 0.16f, Metallic = 0.45f };
        var beaconMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(1.0f, 0.80f, 0.25f),
            EmissionEnabled = true,
            Emission = new Color(1.0f, 0.75f, 0.20f),
            EmissionEnergyMultiplier = 3.0f,
            Roughness = 0.2f,
        };
        var flareMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(1.0f, 0.68f, 0.18f),
            EmissionEnabled = true,
            Emission = new Color(1.0f, 0.48f, 0.08f),
            EmissionEnergyMultiplier = 4.5f,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };

        // --- 1. Heavy offshore/inland steel jacket legs (down to -2.6m for Classic lagoon + Archipelago land) ---
        const float deckY = 0.72f;
        const float legSpan = 1.48f;
        foreach (var sx in new[] { -1f, 1f })
            foreach (var sz in new[] { -1f, 1f })
            {
                AddBox(structure, new Vector3(sx * legSpan, -0.95f, sz * legSpan), new Vector3(0.32f, 3.35f, 0.32f), steelDark);
                // Concrete/steel collar footing right at water/ground level
                AddBox(structure, new Vector3(sx * legSpan, 0.12f, sz * legSpan), new Vector3(0.46f, 0.34f, 0.46f), hazardYellow);
            }
        // Horizontal lower & upper jacket cross-beams
        AddBox(structure, new Vector3(0f, 0.25f, -legSpan), new Vector3(legSpan * 2f, 0.16f, 0.16f), steelDark);
        AddBox(structure, new Vector3(0f, 0.25f, legSpan), new Vector3(legSpan * 2f, 0.16f, 0.16f), steelDark);
        AddBox(structure, new Vector3(-legSpan, 0.25f, 0f), new Vector3(0.16f, 0.16f, legSpan * 2f), steelDark);
        AddBox(structure, new Vector3(legSpan, 0.25f, 0f), new Vector3(0.16f, 0.16f, legSpan * 2f), steelDark);

        // --- 2. Raised industrial steel deck + yellow hazard bumpers + perimeter railings ---
        AddBox(structure, new Vector3(0f, deckY, 0f), new Vector3(3.75f, 0.28f, 3.75f), steelDark);
        AddBox(structure, new Vector3(0f, deckY + 0.16f, 0f), new Vector3(3.48f, 0.06f, 3.48f), steelMid);
        // Perimeter hazard trim strips
        AddBox(structure, new Vector3(0f, deckY + 0.06f, -1.89f), new Vector3(3.78f, 0.12f, 0.07f), hazardYellow);
        AddBox(structure, new Vector3(0f, deckY + 0.06f, 1.89f), new Vector3(3.78f, 0.12f, 0.07f), hazardYellow);
        AddBox(structure, new Vector3(-1.89f, deckY + 0.06f, 0f), new Vector3(0.07f, 0.12f, 3.78f), hazardYellow);
        AddBox(structure, new Vector3(1.89f, deckY + 0.06f, 0f), new Vector3(0.07f, 0.12f, 3.78f), hazardYellow);
        // Perimeter faction accent band right below deck rim
        AddBox(structure, new Vector3(0f, deckY - 0.12f, -1.88f), new Vector3(3.62f, 0.11f, 0.08f), accentMat);
        AddBox(structure, new Vector3(0f, deckY - 0.12f, 1.88f), new Vector3(3.62f, 0.11f, 0.08f), accentMat);
        AddBox(structure, new Vector3(-1.88f, deckY - 0.12f, 0f), new Vector3(0.08f, 0.11f, 3.62f), accentMat);
        AddBox(structure, new Vector3(1.88f, deckY - 0.12f, 0f), new Vector3(0.08f, 0.11f, 3.62f), accentMat);

        // Corner helipad pad (+X, +Z corner) with crisp yellow H-ring
        AddCyl(structure, new Vector3(1.12f, deckY + 0.21f, 1.12f), 0.62f, 0.05f, steelDark);
        AddBox(structure, new Vector3(0.95f, deckY + 0.245f, 1.12f), new Vector3(0.08f, 0.02f, 0.50f), hazardYellow);
        AddBox(structure, new Vector3(1.29f, deckY + 0.245f, 1.12f), new Vector3(0.08f, 0.02f, 0.50f), hazardYellow);
        AddBox(structure, new Vector3(1.12f, deckY + 0.245f, 1.12f), new Vector3(0.36f, 0.02f, 0.08f), hazardYellow);

        // --- 3. Control cabin (-X, +Z corner) with glass visor & faction stripe ---
        AddBox(structure, new Vector3(-1.08f, deckY + 0.60f, 1.05f), new Vector3(1.18f, 0.86f, 1.08f), tankShell);
        AddBox(structure, new Vector3(-1.08f, deckY + 1.06f, 1.05f), new Vector3(1.24f, 0.10f, 1.14f), accentMat);
        AddBox(structure, new Vector3(-1.08f, deckY + 0.72f, 1.60f), new Vector3(0.86f, 0.30f, 0.05f), glassMat);
        AddBox(structure, new Vector3(-1.68f, deckY + 0.72f, 1.05f), new Vector3(0.05f, 0.30f, 0.74f), glassMat);

        // --- 4. Twin cylindrical crude-oil storage tanks (+X, -Z corner) with faction stripes ---
        foreach (var tx in new[] { 0.85f, 1.44f })
        {
            AddCyl(structure, new Vector3(tx, deckY + 0.82f, -1.05f), 0.30f, 1.32f, tankShell);
            AddCyl(structure, new Vector3(tx, deckY + 1.18f, -1.05f), 0.315f, 0.22f, accentMat);
            AddCyl(structure, new Vector3(tx, deckY + 1.50f, -1.05f), 0.26f, 0.08f, steelDark);
        }
        // Heavy manifold pipes linking tanks to central drill head
        AddBox(structure, new Vector3(0.55f, deckY + 0.38f, -0.78f), new Vector3(0.95f, 0.14f, 0.14f), steelDark);
        AddBox(structure, new Vector3(0.55f, deckY + 0.56f, -0.55f), new Vector3(0.85f, 0.12f, 0.12f), steelMid);

        // --- 5. Iconic Tall Tapered Steel Lattice Derrick Tower (center, 5.8m tall) ---
        var towerCenter = new Vector3(-0.15f, deckY + 0.18f, -0.15f);
        const float towerH = 5.45f;
        const float rBot = 0.72f;
        const float rTop = 0.24f;
        // 4 tapered corner steel struts
        foreach (var sx in new[] { -1f, 1f })
            foreach (var sz in new[] { -1f, 1f })
            {
                var p0 = towerCenter + new Vector3(sx * rBot, 0f, sz * rBot);
                var p1 = towerCenter + new Vector3(sx * rTop, towerH, sz * rTop);
                AddStrut(structure, p0, p1, 0.11f, steelMid);
            }
        // 5 horizontal lattice collar tiers + X cross-bracing
        const int levels = 5;
        for (var lv = 0; lv < levels; lv++)
        {
            var t0 = lv / (float)levels;
            var t1 = (lv + 1) / (float)levels;
            var y0 = towerCenter.Y + t0 * towerH;
            var y1 = towerCenter.Y + t1 * towerH;
            var rad0 = Mathf.Lerp(rBot, rTop, t0);
            var rad1 = Mathf.Lerp(rBot, rTop, t1);

            // Horizontal frame at top of tier
            var c00 = new Vector3(towerCenter.X - rad1, y1, towerCenter.Z - rad1);
            var c10 = new Vector3(towerCenter.X + rad1, y1, towerCenter.Z - rad1);
            var c11 = new Vector3(towerCenter.X + rad1, y1, towerCenter.Z + rad1);
            var c01 = new Vector3(towerCenter.X - rad1, y1, towerCenter.Z + rad1);
            AddStrut(structure, c00, c10, 0.065f, steelDark);
            AddStrut(structure, c10, c11, 0.065f, steelDark);
            AddStrut(structure, c11, c01, 0.065f, steelDark);
            AddStrut(structure, c01, c00, 0.065f, steelDark);

            // Diagonal X braces on all 4 faces
            var b00 = new Vector3(towerCenter.X - rad0, y0, towerCenter.Z - rad0);
            var b10 = new Vector3(towerCenter.X + rad0, y0, towerCenter.Z - rad0);
            var b11 = new Vector3(towerCenter.X + rad0, y0, towerCenter.Z + rad0);
            var b01 = new Vector3(towerCenter.X - rad0, y0, towerCenter.Z + rad0);
            AddStrut(structure, b00, c10, 0.045f, steelDark);
            AddStrut(structure, b10, c11, 0.045f, steelDark);
            AddStrut(structure, b11, c01, 0.045f, steelDark);
            AddStrut(structure, b01, c00, 0.045f, steelDark);
        }

        // Central vertical drill pipe + crown pulley housing + faction collar
        AddCyl(structure, towerCenter + new Vector3(0f, towerH * 0.45f, 0f), 0.11f, towerH * 0.90f, steelDark);
        AddBox(structure, towerCenter + new Vector3(0f, towerH + 0.16f, 0f), new Vector3(0.68f, 0.30f, 0.68f), accentMat);
        AddBox(structure, towerCenter + new Vector3(0f, towerH + 0.38f, 0f), new Vector3(0.46f, 0.18f, 0.46f), steelDark);

        // Glowing crown aviation/control beacon
        var beacon = new MeshInstance3D
        {
            Name = "CrownBeacon",
            Mesh = new SphereMesh { Radius = 0.24f, Height = 0.48f, RadialSegments = 12, Rings = 6 },
            MaterialOverride = beaconMat,
            Position = towerCenter + new Vector3(0f, towerH + 0.66f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        structure.AddChild(beacon);

        // --- 6. Animated Walking-Beam Pumpjack (-X, -Z quadrant) ---
        var pumpBase = new Vector3(-1.12f, deckY + 0.18f, -1.05f);
        AddBox(structure, pumpBase + new Vector3(0f, 0.55f, 0f), new Vector3(0.24f, 1.10f, 0.36f), steelDark);
        var pumpBeam = new Node3D { Name = "PumpBeam", Position = pumpBase + new Vector3(0f, 1.12f, 0f) };
        structure.AddChild(pumpBeam);
        AddBox(pumpBeam, Vector3.Zero, new Vector3(0.18f, 0.18f, 1.38f), hazardYellow);
        AddBox(pumpBeam, new Vector3(0f, -0.05f, 0.68f), new Vector3(0.28f, 0.48f, 0.22f), steelDark);
        AddBox(pumpBeam, new Vector3(0f, 0.04f, -0.64f), new Vector3(0.30f, 0.32f, 0.26f), accentMat);

        // --- 7. Side Gas Flare Boom + Glowing Flame Tip ---
        var flareBase = new Vector3(-1.45f, deckY + 0.20f, -1.45f);
        var flareTipPos = new Vector3(-2.45f, deckY + 2.85f, -2.25f);
        AddStrut(structure, flareBase, flareTipPos, 0.09f, steelDark);
        var flare = new MeshInstance3D
        {
            Name = "GasFlare",
            Mesh = new SphereMesh { Radius = 0.22f, Height = 0.52f, RadialSegments = 10, Rings = 6 },
            MaterialOverride = flareMat,
            Position = flareTipPos + new Vector3(0f, 0.22f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        structure.AddChild(flare);

        // --- 8. Worldspace 6m Hold-Capture Perimeter Ring & Live Radial Progress Arc ---
        _ringShader ??= new Shader { Code = RingShaderSource };
        var ringMat = new ShaderMaterial { Shader = _ringShader };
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
            Beacon = beacon,
            Flare = flare,
            AccentMat = accentMat,
            BeaconMat = beaconMat,
            RingMat = ringMat,
        };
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
            Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = height, RadialSegments = 14 },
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
}
