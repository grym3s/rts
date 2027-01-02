using System;
using System.Collections.Generic;
using Godot;
using Rts.Sim.Economy;

namespace Rts.Game.World;

/// <summary>Renders AAA faceted amber-citrine crystal mineral outcrops per resource vein:
/// 3 distinct procedural cluster variants with razor-sharp flat-faceted prismatic crystal spires,
/// a custom Fresnel/emissive crystalline gem shader, normal-mapped fractured dark basalt crater
/// beds with scattered ore rock chunks, glowing mineral core fissures, and a subtle warm amber
/// ground-glow halo. Crystals scale smoothly as the vein depletes and vanish when dry.
/// Reads EconomyStore only; no rules.</summary>
public partial class VeinVisuals : Node3D
{
    private const string CrystalShaderSource = """
        shader_type spatial;
        render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

        varying vec3 v_world_pos;
        varying float v_height;
        varying float v_facet;

        void vertex() {
            v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
            v_height = clamp(UV.y, 0.0, 1.0);
            v_facet = UV.x;
        }

        void fragment() {
            float ndotv = clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0);
            float fresnel = pow(1.0 - ndotv, 2.6);
            float phase = v_world_pos.x * 0.37 + v_world_pos.z * 0.53;
            float pulse = 0.84 + 0.16 * sin(TIME * 1.85 + phase);

            // Deep molten-amber root -> rich golden-citrine crystal body -> blazing sunlit amber-gold tips.
            vec3 root_col = vec3(0.68, 0.20, 0.02);
            vec3 mid_col  = vec3(0.96, 0.56, 0.06);
            vec3 tip_col  = vec3(1.00, 0.82, 0.28);

            vec3 base_col = mix(root_col, mid_col, smoothstep(0.05, 0.58, v_height));
            base_col = mix(base_col, tip_col, smoothstep(0.62, 1.0, v_height));
            // Crisp per-facet contrast so flat gem planes read razor-sharp under sunlight.
            base_col *= (0.76 + 0.36 * v_facet);
            base_col = mix(base_col, vec3(1.0, 0.88, 0.44), fresnel * 0.38);

            // Internal incandescent mineral glow strongest at root core and shimmering along sharp edges.
            float core_glow = (1.0 - smoothstep(0.0, 0.62, v_height)) * 0.90;
            float edge_glow = fresnel * 0.62 + smoothstep(0.76, 1.0, v_height) * 0.26;
            vec3 em_col = mix(vec3(1.0, 0.38, 0.03), vec3(1.0, 0.68, 0.12), smoothstep(0.15, 0.85, v_height));

            ALBEDO = base_col;
            METALLIC = mix(0.24, 0.42, v_height);
            ROUGHNESS = mix(0.18, 0.09, fresnel);
            SPECULAR = 0.92;
            CLEARCOAT = 1.0;
            CLEARCOAT_ROUGHNESS = 0.08;
            EMISSION = em_col * (core_glow + edge_glow) * 1.15 * pulse;
        }
        """;

    private const string CoreFissureShaderSource = """
        shader_type spatial;
        render_mode unshaded, blend_mix, depth_draw_opaque, cull_back;

        varying vec3 v_world_pos;

        void vertex() {
            v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
        }

        void fragment() {
            float phase = v_world_pos.x * 0.41 + v_world_pos.z * 0.29;
            float pulse = 0.78 + 0.22 * sin(TIME * 2.1 + phase);
            float radial = clamp(1.0 - UV.y, 0.0, 1.0);
            vec3 col = mix(vec3(0.45, 0.16, 0.02), vec3(1.0, 0.68, 0.12), smoothstep(0.15, 0.9, radial));
            ALBEDO = col * (1.25 * pulse);
        }
        """;

    private const string GroundGlowShaderSource = """
        shader_type spatial;
        render_mode unshaded, blend_add, depth_draw_never, cull_disabled;

        void fragment() {
            vec2 p = UV * 2.0 - 1.0;
            float r = length(p);
            float glow = pow(clamp(1.0 - r, 0.0, 1.0), 2.3);
            if (glow < 0.01) discard;
            float pulse = 0.86 + 0.14 * sin(TIME * 1.9);
            ALBEDO = vec3(0.95, 0.56, 0.10) * glow * 0.38 * pulse;
            ALPHA = glow * 0.48;
        }
        """;

    private sealed class VeinView
    {
        public required Node3D Root;
        public required MeshInstance3D Crystals;
        public required MeshInstance3D GroundGlow;
    }

    private readonly Dictionary<int, int> _maxPool = new();
    private readonly Dictionary<int, int> _lastPool = new();
    private readonly Dictionary<int, VeinView> _views = new();
    private readonly HashSet<int> _live = new();
    private readonly List<int> _stale = new();

    private static ArrayMesh[]? _rockVariants;
    private static ArrayMesh[]? _crystalVariants;
    private static ShaderMaterial? _glowMat;
    private static PlaneMesh? _glowPlane;

    public override void _Ready()
    {
        EnsureSharedAssets();
    }

    /// <summary>Update the crystal outcrops from the live vein list. Call after sim ticks.</summary>
    public void Update(IReadOnlyList<EconomyStore.Vein> veins)
    {
        EnsureSharedAssets();
        _live.Clear();
        for (var i = 0; i < veins.Count; i++)
        {
            var v = veins[i];
            _live.Add(v.Id);
            if (!_maxPool.TryGetValue(v.Id, out var max) || v.Pool > max) _maxPool[v.Id] = Math.Max(v.Pool, 1);
            var created = !_views.TryGetValue(v.Id, out var view);
            if (!created && _lastPool.TryGetValue(v.Id, out var prevPool) && prevPool == v.Pool)
                continue;
            _lastPool[v.Id] = v.Pool;

            var maxSeen = _maxPool[v.Id];
            var fraction = maxSeen <= 0 ? 0.0f : Mathf.Clamp((float)v.Pool / maxSeen, 0.0f, 1.0f);
            var pos = new Vector3((float)v.Position.X.ToDouble(), 0f, (float)v.Position.Y.ToDouble());

            if (created)
            {
                var variant = Math.Abs(v.Id) % _crystalVariants!.Length;
                var yaw = (v.Id * 2.39996f) % Mathf.Tau;
                var sizeJitter = 0.92f + ((Math.Abs(v.Id * 37) % 100) / 100f) * 0.22f;

                var root = new Node3D
                {
                    Name = $"Vein{v.Id}",
                    Position = pos,
                    Rotation = new Vector3(0f, yaw, 0f),
                    Scale = new Vector3(sizeJitter, sizeJitter, sizeJitter),
                };

                var rockMesh = new MeshInstance3D
                {
                    Name = "BasaltCrater",
                    Mesh = _rockVariants![variant],
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                };
                root.AddChild(rockMesh);

                var crystalMesh = new MeshInstance3D
                {
                    Name = "Crystals",
                    Mesh = _crystalVariants[variant],
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                };
                root.AddChild(crystalMesh);

                var glow = new MeshInstance3D
                {
                    Name = "AmbientGlow",
                    Mesh = _glowPlane!,
                    MaterialOverride = _glowMat!,
                    Position = new Vector3(0f, 0.025f, 0f),
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                root.AddChild(glow);

                AddChild(root);
                view = new VeinView { Root = root, Crystals = crystalMesh, GroundGlow = glow };
                _views[v.Id] = view;
            }

            var xzScale = 0.62f + 0.42f * fraction;
            var yScale = 0.24f + 0.82f * fraction;
            view!.Root.Position = pos;
            view.Crystals.Scale = new Vector3(xzScale, yScale, xzScale);
            view.GroundGlow.Scale = new Vector3(0.65f + 0.45f * fraction, 1f, 0.65f + 0.45f * fraction);
            view.Root.Visible = fraction > 0.001f;
        }

        _stale.Clear();
        foreach (var id in _views.Keys)
            if (!_live.Contains(id)) _stale.Add(id);
        for (var i = 0; i < _stale.Count; i++)
        {
            var id = _stale[i];
            _views[id].Root.QueueFree();
            _views.Remove(id);
            _maxPool.Remove(id);
            _lastPool.Remove(id);
        }
    }

    private static void EnsureSharedAssets()
    {
        if (_crystalVariants != null) return;

        var rockMat = BuildBasaltOreRockMaterial();
        var fissureMat = new ShaderMaterial { Shader = new Shader { Code = CoreFissureShaderSource } };
        var crystalMat = new ShaderMaterial { Shader = new Shader { Code = CrystalShaderSource } };
        _glowMat = new ShaderMaterial { Shader = new Shader { Code = GroundGlowShaderSource } };
        _glowPlane = new PlaneMesh { Size = new Vector2(2.35f, 2.35f) };

        _rockVariants = new ArrayMesh[3];
        _crystalVariants = new ArrayMesh[3];
        for (var v = 0; v < 3; v++)
        {
            _rockVariants[v] = BuildBasaltCraterVariant(v, rockMat, fissureMat);
            _crystalVariants[v] = BuildCrystalSpireVariant(v, crystalMat);
        }
    }

    private static ArrayMesh BuildBasaltCraterVariant(int variant, Material rockMat, Material fissureMat)
    {
        var rock = new SurfaceTool();
        rock.Begin(Mesh.PrimitiveType.Triangles);

        var seed = 1009 + variant * 313;
        // 1. Rugged multi-ring fractured dark basalt mound with sunken central mineral fissure crater.
        const int segs = 12;
        var centerDip = new Vector3(0f, 0.09f, 0f);
        var outerPts = new Vector3[segs];
        var rimPts = new Vector3[segs];
        var innerPts = new Vector3[segs];

        for (var i = 0; i < segs; i++)
        {
            var a = i * Mathf.Tau / segs + (Hash01(i, variant, seed) - 0.5f) * 0.14f;
            var rOuter = 0.72f + Hash01(i, 1, seed) * 0.30f;
            var rRim = rOuter * (0.60f + Hash01(i, 2, seed) * 0.12f);
            var hRim = 0.14f + Hash01(i, 3, seed) * 0.12f;
            var rInner = rRim * 0.54f;

            outerPts[i] = new Vector3(MathF.Cos(a) * rOuter, -0.04f, MathF.Sin(a) * rOuter);
            rimPts[i] = new Vector3(MathF.Cos(a) * rRim, hRim, MathF.Sin(a) * rRim);
            innerPts[i] = new Vector3(MathF.Cos(a) * rInner, 0.10f, MathF.Sin(a) * rInner);
        }

        for (var i = 0; i < segs; i++)
        {
            var j = (i + 1) % segs;
            // Outer rocky slope
            EmitFlatTri(rock, outerPts[j], rimPts[j], rimPts[i], 0f, 0.5f);
            EmitFlatTri(rock, outerPts[j], rimPts[i], outerPts[i], 0f, 0.5f);
            // Inner crater rim slope
            EmitFlatTri(rock, rimPts[j], innerPts[j], innerPts[i], 0.5f, 0.8f);
            EmitFlatTri(rock, rimPts[j], innerPts[i], rimPts[i], 0.5f, 0.8f);
        }

        // 2. Scattered sharp angular fractured basalt ore boulders around the crater rim.
        var chunkCount = 6 + variant;
        for (var c = 0; c < chunkCount; c++)
        {
            var ang = (c * Mathf.Tau / chunkCount) + Hash01(c, 11, seed) * 0.55f;
            var dist = 0.50f + Hash01(c, 12, seed) * 0.42f;
            var cx = MathF.Cos(ang) * dist;
            var cz = MathF.Sin(ang) * dist;
            var rx = 0.14f + Hash01(c, 13, seed) * 0.14f;
            var ry = 0.11f + Hash01(c, 14, seed) * 0.14f;
            var rz = 0.13f + Hash01(c, 15, seed) * 0.14f;
            AddAngularRockChunk(rock, new Vector3(cx, ry * 0.35f, cz), new Vector3(rx, ry, rz), ang, seed + c * 31);
        }

        // 3. Glowing molten mineral crust filling the center crater floor beneath the crystal roots.
        var core = new SurfaceTool();
        core.Begin(Mesh.PrimitiveType.Triangles);
        for (var i = 0; i < segs; i++)
        {
            var j = (i + 1) % segs;
            EmitFlatTri(core, centerDip + Vector3.Up * 0.03f, innerPts[i] + Vector3.Up * 0.02f, innerPts[j] + Vector3.Up * 0.02f, 0.5f, 0.15f);
        }

        var mesh = new ArrayMesh();
        rock.SetMaterial(rockMat);
        rock.Commit(mesh);
        core.SetMaterial(fissureMat);
        core.Commit(mesh);
        return mesh;
    }

    private static ArrayMesh BuildCrystalSpireVariant(int variant, Material crystalMat)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var seed = 4001 + variant * 577;

        // 1. Two dramatic leaning hero prismatic crystal spires (sharp beveled hexagonal columns).
        AddFacetedCrystal(st,
            origin: new Vector3(0.02f, 0.04f, -0.02f),
            axisDir: new Vector3(0.14f * (variant - 1), 0.96f, 0.12f - 0.10f * variant),
            baseRadius: 0.175f, length: 1.18f + 0.08f * variant, sides: 6, seed: seed + 1);

        AddFacetedCrystal(st,
            origin: new Vector3(-0.14f, 0.03f, 0.12f),
            axisDir: new Vector3(-0.34f, 0.90f, 0.28f),
            baseRadius: 0.145f, length: 0.94f - 0.05f * variant, sides: 6, seed: seed + 2);

        // 2. Six medium angled blade-like companion crystal spires fanning asymmetrically outward.
        const int medCount = 6;
        for (var i = 0; i < medCount; i++)
        {
            var a = i * (Mathf.Tau / medCount) + 0.35f * variant + (Hash01(i, 1, seed) - 0.5f) * 0.36f;
            var radial = 0.18f + Hash01(i, 2, seed) * 0.18f;
            var lean = 0.36f + Hash01(i, 3, seed) * 0.34f;
            var dir = new Vector3(MathF.Cos(a) * lean, 0.86f - lean * 0.25f, MathF.Sin(a) * lean);
            var rad = 0.095f + Hash01(i, 4, seed) * 0.045f;
            var len = 0.56f + Hash01(i, 5, seed) * 0.34f;
            var sides = (i % 2 == 0) ? 6 : 5;
            AddFacetedCrystal(st,
                new Vector3(MathF.Cos(a) * radial, 0.02f, MathF.Sin(a) * radial),
                dir, rad, len, sides, seed + 20 + i * 7);
        }

        // 3. Eight sharp low crystalline splinters & perimeter crystal fangs jutting out of the rock rim.
        const int smallCount = 8;
        for (var i = 0; i < smallCount; i++)
        {
            var a = (i + 0.5f) * (Mathf.Tau / smallCount) + (Hash01(i, 10, seed) - 0.5f) * 0.42f;
            var radial = 0.34f + Hash01(i, 11, seed) * 0.28f;
            var lean = 0.55f + Hash01(i, 12, seed) * 0.42f;
            var dir = new Vector3(MathF.Cos(a) * lean, 0.70f - lean * 0.22f, MathF.Sin(a) * lean);
            var rad = 0.052f + Hash01(i, 13, seed) * 0.036f;
            var len = 0.26f + Hash01(i, 14, seed) * 0.24f;
            AddFacetedCrystal(st,
                new Vector3(MathF.Cos(a) * radial, 0.01f, MathF.Sin(a) * radial),
                dir, rad, len, sides: 5, seed + 100 + i * 11);
        }

        var mesh = new ArrayMesh();
        st.SetMaterial(crystalMat);
        st.Commit(mesh);
        return mesh;
    }

    /// <summary>Builds a sharp, flat-faceted prismatic quartz/citrine spire with asymmetric beveled
    /// gem shoulders and chisel apex. Every triangle receives its own exact face normal so crystal
    /// facets stay razor-sharp under sunlight instead of blurring into smooth plastic cones.</summary>
    private static void AddFacetedCrystal(
        SurfaceTool st, Vector3 origin, Vector3 axisDir, float baseRadius, float length, int sides, int seed)
    {
        var up = axisDir.Normalized();
        var refVec = MathF.Abs(up.Y) < 0.90f ? Vector3.Up : Vector3.Right;
        var right = up.Cross(refVec).Normalized();
        var fwd = right.Cross(up).Normalized();

        // Subtle asymmetric bevel on the crystal crown so it looks like a real cleaved mineral prism.
        var bevelAngle = Hash01(1, 2, seed) * Mathf.Tau;
        var bevelDir = right * MathF.Cos(bevelAngle) + fwd * MathF.Sin(bevelAngle);
        var tip = origin + up * length + bevelDir * (baseRadius * 0.24f);

        var baseRing = new Vector3[sides];
        var midRing = new Vector3[sides];
        var shoulderRing = new Vector3[sides];
        var shoulderFrac = new float[sides];

        for (var i = 0; i < sides; i++)
        {
            var a = i * Mathf.Tau / sides + (Hash01(i, 1, seed) - 0.5f) * 0.12f;
            var dir = right * MathF.Cos(a) + fwd * MathF.Sin(a);
            // Slightly irregular cross-section (elongated hexagonal crystal prism, not a cylinder).
            var rScale = 0.84f + 0.30f * Hash01(i, 2, seed);
            var rBase = baseRadius * rScale;
            var rMid = rBase * 1.06f; // slight crystal swell above the rock root
            var rShoulder = rBase * 0.72f;
            // Asymmetric chisel-cut shoulder heights per facet!
            var sH = length * (0.64f + 0.14f * (0.5f + 0.5f * dir.Dot(bevelDir)));
            shoulderFrac[i] = sH / length;

            baseRing[i] = origin - up * 0.05f + dir * rBase;
            midRing[i] = origin + up * (length * 0.24f) + dir * rMid;
            shoulderRing[i] = origin + up * sH + dir * rShoulder;
        }

        for (var i = 0; i < sides; i++)
        {
            var j = (i + 1) % sides;
            var facetShade = 0.20f + 0.80f * Hash01(i, 9, seed);
            var tipShade = Math.Clamp(facetShade + 0.18f, 0f, 1f);

            // Lower flared crystal prism facet (root -> swell)
            EmitFlatTri(st, baseRing[j], midRing[j], midRing[i], facetShade, 0.0f, 0.24f, 0.24f);
            EmitFlatTri(st, baseRing[j], midRing[i], baseRing[i], facetShade, 0.0f, 0.24f, 0.0f);

            // Upper main prismatic column facet (swell -> beveled shoulder)
            EmitFlatTri(st, midRing[j], shoulderRing[j], shoulderRing[i], facetShade, 0.24f, shoulderFrac[j], shoulderFrac[i]);
            EmitFlatTri(st, midRing[j], shoulderRing[i], midRing[i], facetShade, 0.24f, shoulderFrac[i], 0.24f);

            // Razor-sharp pyramid chisel tip facet (shoulder -> apex)
            EmitFlatTri(st, shoulderRing[j], tip, shoulderRing[i], tipShade, shoulderFrac[j], 1.0f, shoulderFrac[i]);
        }
    }

    private static void AddAngularRockChunk(SurfaceTool st, Vector3 center, Vector3 scale, float yaw, int seed)
    {
        // Faceted angular octahedral basalt rock chunk with outward flat normals.
        var rot = Basis.FromEuler(new Vector3((Hash01(1, 3, seed) - 0.5f) * 0.5f, yaw, (Hash01(2, 3, seed) - 0.5f) * 0.5f));
        Vector3 V(float x, float y, float z, int k)
        {
            var j = 0.78f + Hash01(k, 4, seed) * 0.44f;
            return center + rot * new Vector3(x * scale.X * j, y * scale.Y * j, z * scale.Z * j);
        }
        var top = V(0f, 1.05f, 0f, 0);
        var bot = V(0f, -0.75f, 0f, 1);
        var ring = new[]
        {
            V(1f, 0.08f, 0f, 2),
            V(0.28f, 0.18f, 0.94f, 3),
            V(-0.82f, -0.05f, 0.62f, 4),
            V(-0.86f, 0.12f, -0.58f, 5),
            V(0.24f, -0.04f, -0.92f, 6),
        };
        for (var i = 0; i < ring.Length; i++)
        {
            var j = (i + 1) % ring.Length;
            EmitOutwardFlatTri(st, center, top, ring[i], ring[j]);
            EmitOutwardFlatTri(st, center, bot, ring[j], ring[i]);
        }
    }

    private static void EmitOutwardFlatTri(SurfaceTool st, Vector3 center, Vector3 a, Vector3 b, Vector3 c)
    {
        var triCenter = (a + b + c) * (1f / 3f);
        var outward = triCenter - center;
        var n = (c - a).Cross(b - a); // Godot CW front-face normal
        if (n.Dot(outward) < 0f) (b, c) = (c, b);
        EmitFlatTri(st, a, b, c, 0.5f, 0.5f);
    }

    private static void EmitFlatTri(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, float uvX, float uvY)
        => EmitFlatTri(st, a, b, c, uvX, uvY, uvY, uvY);

    private static void EmitFlatTri(
        SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, float facetU, float vA, float vB, float vC)
    {
        // Godot front-face winding is clockwise; outward normal is (c - a) x (b - a).
        var n = (c - a).Cross(b - a);
        if (n.LengthSquared() < 1e-10f) return;
        n = n.Normalized();
        st.SetNormal(n); st.SetUV(new Vector2(facetU, vA)); st.AddVertex(a);
        st.SetNormal(n); st.SetUV(new Vector2(facetU, vB)); st.AddVertex(b);
        st.SetNormal(n); st.SetUV(new Vector2(facetU, vC)); st.AddVertex(c);
    }

    private static StandardMaterial3D BuildBasaltOreRockMaterial()
    {
        // Seamless 256x256 dark fractured volcanic basalt with embedded warm gold mineral flecks.
        const int S = 256;
        var alb = new byte[S * S * 4];
        var hMap = new float[S * S];
        var rMap = new float[S * S];
        for (var y = 0; y < S; y++)
            for (var x = 0; x < S; x++)
            {
                var u = x / (float)S;
                var v = y / (float)S;
                var n1 = PeriodicNoise(u * 8f, v * 8f, 8, 601);
                var n2 = PeriodicNoise(u * 24f, v * 24f, 24, 619);
                var n3 = PeriodicNoise(u * 48f, v * 48f, 48, 641);
                var ridge = 1f - MathF.Abs(n1 * 2f - 1f);
                var crack = ridge > 0.84f ? (ridge - 0.84f) / 0.16f : 0f;
                var fleck = n3 > 0.82f && n2 > 0.62f ? (n3 - 0.82f) / 0.18f : 0f;

                var shade = 0.14f + n2 * 0.09f + n3 * 0.05f - crack * 0.08f;
                var r = shade * 1.05f + fleck * 0.42f + crack * 0.12f;
                var g = shade * 1.00f + fleck * 0.28f + crack * 0.05f;
                var b = shade * 0.96f + fleck * 0.04f;

                var idx = y * S + x;
                hMap[idx] = Math.Clamp(0.55f + (n2 - 0.5f) * 0.36f + (n3 - 0.5f) * 0.22f - crack * 0.42f, 0f, 1f);
                rMap[idx] = Math.Clamp(0.90f - fleck * 0.52f - (n2 - 0.5f) * 0.12f, 0.28f, 0.98f);
                alb[idx * 4 + 0] = ToByte(r);
                alb[idx * 4 + 1] = ToByte(g);
                alb[idx * 4 + 2] = ToByte(b);
                alb[idx * 4 + 3] = 255;
            }

        var nrm = new byte[S * S * 3];
        var rgh = new byte[S * S];
        for (var y = 0; y < S; y++)
        {
            var ym = (y - 1 + S) & (S - 1);
            var yp = (y + 1) & (S - 1);
            for (var x = 0; x < S; x++)
            {
                var xm = (x - 1 + S) & (S - 1);
                var xp = (x + 1) & (S - 1);
                var dx = (hMap[y * S + xp] - hMap[y * S + xm]) * 3.4f;
                var dy = (hMap[yp * S + x] - hMap[ym * S + x]) * 3.4f;
                var inv = 1f / MathF.Sqrt(dx * dx + dy * dy + 1f);
                var i = y * S + x;
                nrm[i * 3 + 0] = ToByte(-dx * inv * 0.5f + 0.5f);
                nrm[i * 3 + 1] = ToByte(-dy * inv * 0.5f + 0.5f);
                nrm[i * 3 + 2] = ToByte(inv * 0.5f + 0.5f);
                rgh[i] = ToByte(rMap[i]);
            }
        }
        var albImg = Image.CreateFromData(S, S, false, Image.Format.Rgba8, alb); albImg.GenerateMipmaps();
        var nrmImg = Image.CreateFromData(S, S, false, Image.Format.Rgb8, nrm); nrmImg.GenerateMipmaps();
        var rghImg = Image.CreateFromData(S, S, false, Image.Format.L8, rgh); rghImg.GenerateMipmaps();
        return new StandardMaterial3D
        {
            AlbedoTexture = ImageTexture.CreateFromImage(albImg),
            NormalEnabled = true,
            NormalTexture = ImageTexture.CreateFromImage(nrmImg),
            NormalScale = 1.15f,
            RoughnessTexture = ImageTexture.CreateFromImage(rghImg),
            Roughness = 1.0f,
            Metallic = 0.14f,
            Uv1Triplanar = true,
            Uv1Scale = new Vector3(0.95f, 0.95f, 0.95f),
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
    }

    private static float PeriodicNoise(float x, float y, int period, int seed)
    {
        var x0 = (int)MathF.Floor(x);
        var y0 = (int)MathF.Floor(y);
        var fx = x - x0; var fy = y - y0;
        var u = fx * fx * (3f - 2f * fx);
        var v = fy * fy * (3f - 2f * fy);
        var mask = period - 1;
        var ix0 = x0 & mask; var ix1 = (x0 + 1) & mask;
        var iy0 = y0 & mask; var iy1 = (y0 + 1) & mask;
        var a = Hash01(ix0, iy0, seed) + (Hash01(ix1, iy0, seed) - Hash01(ix0, iy0, seed)) * u;
        var b = Hash01(ix0, iy1, seed) + (Hash01(ix1, iy1, seed) - Hash01(ix0, iy1, seed)) * u;
        return a + (b - a) * v;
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

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
}
