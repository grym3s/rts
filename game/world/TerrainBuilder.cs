using System;
using System.Collections.Generic;
using Godot;
using Rts.Sim.World;

namespace Rts.Game.World;

/// <summary>Draws the animated coastal ocean water shader plane and 3D architectural bridge decks
/// (roadway slab, raised side curbs, support piers, lane markings, and demolished abutment stubs
/// when collapsed) over the typed tile map. The land / cliff / water-bed ground is a Terrain3D
/// heightfield drawn by Terrain3DBuilder. Reads GameMap + BridgeStore only; no rules.</summary>
public partial class TerrainBuilder : Node3D
{
    private const float CellSize = 1.0f;
    public const float WaterLevel = -3.40f;
    private const float OceanApron = 180.0f;
    private const float BridgeDeckY = 0.24f;
    private const float BridgeSlabBottomY = -0.18f;
    private const float BridgeCurbTopY = 0.50f;
    private const float BridgePierBottomY = -8.20f;

    private const string WaterShaderSource = """
        shader_type spatial;
        render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

        uniform sampler2D shore_dist_map : filter_linear, repeat_disable;
        uniform sampler2D wave_normal_map : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
        uniform vec2 map_size = vec2(260.0, 232.0);
        uniform vec3 shallow_color : source_color = vec3(0.14, 0.40, 0.43);
        uniform vec3 mid_color : source_color = vec3(0.065, 0.21, 0.32);
        uniform vec3 deep_color : source_color = vec3(0.032, 0.10, 0.19);
        uniform vec3 foam_color : source_color = vec3(0.84, 0.90, 0.93);

        varying vec3 v_world_pos;

        float hash21(vec2 p) {
            p = fract(p * vec2(127.1, 311.7));
            p += dot(p, p + 34.53);
            return fract(p.x * p.y);
        }

        float vnoise(vec2 p) {
            vec2 i = floor(p);
            vec2 f = fract(p);
            vec2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
            float a = hash21(i);
            float b = hash21(i + vec2(1.0, 0.0));
            float c = hash21(i + vec2(0.0, 1.0));
            float d = hash21(i + vec2(1.0, 1.0));
            return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
        }

        vec2 rot2(vec2 p, float c, float s) {
            return vec2(p.x * c - p.y * s, p.x * s + p.y * c);
        }

        void vertex() {
            v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
        }

        void fragment() {
            vec2 xz = v_world_pos.xz;
            float t = TIME;

            // Sample distance from nearest land/cliff cell; outside map bounds treat as deep ocean.
            vec2 map_uv = xz / map_size;
            float in_map = step(0.0, map_uv.x) * step(map_uv.x, 1.0) * step(0.0, map_uv.y) * step(map_uv.y, 1.0);
            float shore_d = mix(1.0, texture(shore_dist_map, clamp(map_uv, vec2(0.002), vec2(0.998))).r, in_map);

            // Dual scrolling mipmapped seamless normal maps: zero crosshatching, smooth at all zoom levels.
            vec2 uv1 = xz * 0.032 + vec2(t * 0.014, t * 0.009);
            vec2 uv2 = rot2(xz, 0.809, 0.588) * 0.058 + vec2(-t * 0.011, t * 0.016);
            vec3 n1 = texture(wave_normal_map, uv1).rgb * 2.0 - 1.0;
            vec3 n2 = texture(wave_normal_map, uv2).rgb * 2.0 - 1.0;
            vec3 blended_n = normalize(vec3(n1.xy + n2.xy * 0.8, n1.z * n2.z));
            NORMAL_MAP = blended_n * 0.5 + 0.5;
            NORMAL_MAP_DEPTH = mix(0.16, 0.34, shore_d);

            // Depth-based coastal water absorption: shallow sea-glass -> tactical slate -> deep navy.
            // Offset shore_d slightly outward to align with the 3.4m elevated coastal bluff waterline.
            float coast_d = max(0.0, shore_d - 0.085);
            vec3 water_col = mix(shallow_color, mid_color, smoothstep(0.02, 0.34, coast_d));
            water_col = mix(water_col, deep_color, smoothstep(0.28, 0.82, coast_d));

            // Subtle shallow underwater caustic shimmer.
            float caustic = smoothstep(0.56, 0.86, vnoise(rot2(xz, 0.866, 0.5) * 0.85 + vec2(t * 0.30, -t * 0.22)));
            water_col += vec3(0.055, 0.105, 0.115) * caustic * (1.0 - smoothstep(0.01, 0.24, coast_d));

            // Animated shoreline surf foam band lapping cleanly against the elevated rocky sea-bluffs.
            float foam_noise = vnoise(rot2(xz, 0.707, 0.707) * 0.65 + vec2(t * 0.14, -t * 0.11));
            float wave_lap = sin(coast_d * 26.0 - t * 1.9 + foam_noise * 3.6) * 0.5 + 0.5;
            float inner_foam = (1.0 - smoothstep(0.0, 0.095, coast_d)) * smoothstep(0.28, 0.76, foam_noise + 0.28);
            float ripple_foam = (1.0 - smoothstep(0.03, 0.20, coast_d)) * smoothstep(0.66, 0.94, wave_lap * foam_noise);
            float foam = clamp(inner_foam * 0.74 + ripple_foam * 0.36, 0.0, 0.78);

            // Fresnel sky reflection balanced for crisp ocean readability without white glare washout.
            float ndotv = clamp(dot(NORMAL, VIEW), 0.0, 1.0);
            float fresnel = pow(1.0 - ndotv, 4.2);
            vec3 sky_tint = vec3(0.24, 0.38, 0.52);
            vec3 final_col = mix(water_col, sky_tint, fresnel * 0.22);
            final_col = mix(final_col, foam_color, foam);

            ALBEDO = final_col;
            METALLIC = 0.02 * (1.0 - foam);
            ROUGHNESS = mix(0.46 + (1.0 - shore_d) * 0.08, 0.88, foam);
            SPECULAR = mix(0.14, 0.08, foam);
        }
        """;

    public readonly record struct LandingRamp(Vector2 Origin, Vector2 SeaDir, float HalfWidth, float RunLength);

    private MeshInstance3D? _bridgeMesh;
    private GameMap? _map;
    private readonly List<(int Id, bool Broken, long HpRaw)> _lastBridgeState = new();
    private bool _bridgeInitialized;

    private static StandardMaterial3D? _deckMat;
    private static StandardMaterial3D? _curbMat;
    private static StandardMaterial3D? _trimMat;
    private static StandardMaterial3D? _steelMat;
    private static StandardMaterial3D? _lampMat;
    private static StandardMaterial3D? _dockBeaconMat;

    /// <summary>Build the animated coastal ocean plane, military amphibious landing ramps, and
    /// bridge mesh host from the map. Call once at boot.</summary>
    public void Build(GameMap map, BridgeStore? bridges = null, IReadOnlyList<Vector2>? landmarks = null)
    {
        Clear();
        _map = map;

        var shoreTex = BuildShoreDistanceTexture(map, bridges);
        var waveNormalTex = BuildWaterNormalTexture();
        var waterMat = new ShaderMaterial { Shader = new Shader { Code = WaterShaderSource } };
        waterMat.SetShaderParameter("shore_dist_map", shoreTex);
        waterMat.SetShaderParameter("wave_normal_map", waveNormalTex);
        waterMat.SetShaderParameter("map_size", new Vector2(map.Width * CellSize, map.Height * CellSize));

        var water = new MeshInstance3D
        {
            Name = "Water",
            Mesh = new PlaneMesh
            {
                Size = new Vector2(map.Width * CellSize + OceanApron * 2f, map.Height * CellSize + OceanApron * 2f),
                SubdivideWidth = 1,
                SubdivideDepth = 1,
            },
            MaterialOverride = waterMat,
            Position = new Vector3(map.Width * CellSize * 0.5f, WaterLevel, map.Height * CellSize * 0.5f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(water);

        var ramps = FindLandingRamps(map, bridges, landmarks);
        if (ramps.Count > 0)
        {
            var rampMesh = BuildLandingRampsMesh(ramps);
            if (rampMesh != null)
            {
                AddChild(new MeshInstance3D
                {
                    Name = "NavalLandingRamps",
                    Mesh = rampMesh,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                });
            }
        }

        _bridgeMesh = new MeshInstance3D
        {
            Name = "Bridges",
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
        AddChild(_bridgeMesh);
        _bridgeInitialized = false;
        _lastBridgeState.Clear();
        UpdateBridges(null);
    }

    /// <summary>Deterministically finds well-spaced coastal amphibious landing ramp locations on
    /// solid land shores facing unobstructed open ocean (near bases, radar islands, and center ring
    /// lobes) so infantry and vehicles have clear visual beachheads to embark/disembark ships.</summary>
    public static List<LandingRamp> FindLandingRamps(
        GameMap map, BridgeStore? bridges, IReadOnlyList<Vector2>? landmarks)
    {
        var w = map.Width;
        var h = map.Height;
        var isBridge = new bool[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                if (map.TerrainAt(x, y) == Terrain.Bridge) isBridge[y * w + x] = true;
        if (bridges != null)
            foreach (var b in bridges.Bridges)
                foreach (var c in b.Cells)
                    if (c.X >= 0 && c.X < w && c.Y >= 0 && c.Y < h)
                        isBridge[c.Y * w + c.X] = true;

        bool IsSolidLand(int cx, int cy) =>
            cx >= 0 && cx < w && cy >= 0 && cy < h && map.TerrainAt(cx, cy) == Terrain.Land && !isBridge[cy * w + cx];
        bool IsOpenWater(int cx, int cy) =>
            cx >= 0 && cx < w && cy >= 0 && cy < h && map.TerrainAt(cx, cy) == Terrain.Water && !isBridge[cy * w + cx];

        // Quick distance fields to keep ramps well clear of bridges, cliffs, and ore veins.
        var dWater = new float[w * h];
        var dBridge = new float[w * h];
        var dCliff = new float[w * h];
        var dOre = new float[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = y * w + x;
                var t = map.TerrainAt(x, y);
                dWater[i] = (t == Terrain.Water || isBridge[i]) ? 0f : 12f;
                dBridge[i] = isBridge[i] ? 0f : 14f;
                dCliff[i] = t == Terrain.Cliff ? 0f : 12f;
                dOre[i] = map.IsResource(x, y) ? 0f : 12f;
            }
        Propagate2D(dWater, w, h);
        Propagate2D(dBridge, w, h);
        Propagate2D(dCliff, w, h);
        Propagate2D(dOre, w, h);

        var candidates = new List<(LandingRamp Ramp, float Score)>();
        for (var y = 8; y < h - 8; y += 2)
        {
            for (var x = 8; x < w - 8; x += 2)
            {
                var idx = y * w + x;
                if (!IsSolidLand(x, y)) continue;
                if (dWater[idx] < 1.2f || dWater[idx] > 2.6f) continue;
                if (dBridge[idx] < 9.0f || dCliff[idx] < 3.8f || dOre[idx] < 4.0f) continue;

                // Estimate outward sea normal from surrounding open water cells.
                float nx = 0f, ny = 0f;
                for (var dy = -4; dy <= 4; dy++)
                    for (var dx = -4; dx <= 4; dx++)
                        if (IsOpenWater(x + dx, y + dy)) { nx += dx; ny += dy; }
                var nLen = MathF.Sqrt(nx * nx + ny * ny);
                if (nLen < 3.0f) continue;
                var seaDir = new Vector2(nx / nLen, ny / nLen);
                var perpDir = new Vector2(-seaDir.Y, seaDir.X);
                var origin = new Vector2(x + 0.5f, y + 0.5f);

                // Require clean unobstructed open water channel in front of the ramp (for landing ships!).
                var waterClear = true;
                for (var dist = 3.2f; dist <= 10.5f && waterClear; dist += 1.4f)
                    for (var lat = -3.0f; lat <= 3.01f; lat += 1.5f)
                    {
                        var p = origin + seaDir * dist + perpDir * lat;
                        if (!IsOpenWater((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y)))
                        { waterClear = false; break; }
                    }
                if (!waterClear) continue;

                // Require generous flat land staging pad behind the ramp crest (skips ultra-thin rim ribbons).
                var landClear = true;
                for (var dist = 0.0f; dist <= 5.8f && landClear; dist += 1.2f)
                    for (var lat = -2.8f; lat <= 2.81f; lat += 1.4f)
                    {
                        var p = origin - seaDir * dist + perpDir * lat;
                        var px = (int)MathF.Floor(p.X);
                        var py = (int)MathF.Floor(p.Y);
                        if (!IsSolidLand(px, py) || dCliff[py * w + px] < 2.2f)
                        { landClear = false; break; }
                    }
                if (!landClear) continue;

                // Score: favor ramps near strategic landmarks (bases, radar outposts, center ring) and wide coasts.
                var score = 10.0f + MathF.Min(dBridge[idx], 14f) * 0.4f;
                if (landmarks != null && landmarks.Count > 0)
                {
                    var minLm = float.MaxValue;
                    foreach (var lm in landmarks)
                    {
                        var d = origin.DistanceTo(lm);
                        if (d < minLm) minLm = d;
                    }
                    // Ideal distance from a base/radar/oil-rig hub: 10..34m
                    if (minLm >= 9f && minLm <= 36f)
                        score += 24f - MathF.Abs(minLm - 20f) * 0.65f;
                    else if (minLm < 9f)
                        score -= 10f;
                }
                // Favor sheltered interior bays facing toward map center slightly over map-edge backsides.
                var toCenter = (new Vector2(w * 0.5f, h * 0.5f) - origin).Normalized();
                score += seaDir.Dot(toCenter) * 4.5f;

                candidates.Add((new LandingRamp(origin, seaDir, HalfWidth: 3.1f, RunLength: 9.2f), score));
            }
        }

        candidates.Sort((a, b) => b.Score.CompareTo(a.Score));
        var chosen = new List<LandingRamp>();
        const float minSpacing = 36.0f;
        foreach (var (ramp, _) in candidates)
        {
            if (chosen.Count >= 12) break;
            var tooClose = false;
            foreach (var existing in chosen)
                if (ramp.Origin.DistanceTo(existing.Origin) < minSpacing)
                { tooClose = true; break; }
            if (!tooClose) chosen.Add(ramp);
        }
        return chosen;
    }

    private static void Propagate2D(float[] dist, int w, int h)
    {
        const float diag = 1.41421356f;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var d = dist[y * w + x];
                if (x > 0) d = MathF.Min(d, dist[y * w + x - 1] + 1f);
                if (y > 0) d = MathF.Min(d, dist[(y - 1) * w + x] + 1f);
                if (x > 0 && y > 0) d = MathF.Min(d, dist[(y - 1) * w + x - 1] + diag);
                if (x + 1 < w && y > 0) d = MathF.Min(d, dist[(y - 1) * w + x + 1] + diag);
                dist[y * w + x] = d;
            }
        for (var y = h - 1; y >= 0; y--)
            for (var x = w - 1; x >= 0; x--)
            {
                var d = dist[y * w + x];
                if (x + 1 < w) d = MathF.Min(d, dist[y * w + x + 1] + 1f);
                if (y + 1 < h) d = MathF.Min(d, dist[(y + 1) * w + x] + 1f);
                if (x + 1 < w && y + 1 < h) d = MathF.Min(d, dist[(y + 1) * w + x + 1] + diag);
                if (x > 0 && y + 1 < h) d = MathF.Min(d, dist[(y + 1) * w + x - 1] + diag);
                dist[y * w + x] = d;
            }
    }

    /// <summary>Builds heavy reinforced-concrete & ribbed-steel military amphibious landing slipways
    /// sloping smoothly from island ground (y=0.0m) down into the ocean (y=-3.95m) with concrete
    /// flank walls, yellow/black hazard trim, steel traction ribs, mooring bollards, and glowing
    /// marine embarkation beacons.</summary>
    private static ArrayMesh? BuildLandingRampsMesh(List<LandingRamp> ramps)
    {
        if (ramps.Count == 0) return null;
        EnsureBridgeMaterials();

        var deck = new SurfaceTool();
        var curb = new SurfaceTool();
        var trim = new SurfaceTool();
        var steel = new SurfaceTool();
        var beacon = new SurfaceTool();
        deck.Begin(Mesh.PrimitiveType.Triangles);
        curb.Begin(Mesh.PrimitiveType.Triangles);
        trim.Begin(Mesh.PrimitiveType.Triangles);
        steel.Begin(Mesh.PrimitiveType.Triangles);
        beacon.Begin(Mesh.PrimitiveType.Triangles);

        foreach (var r in ramps)
        {
            var origin = new Vector3(r.Origin.X, 0f, r.Origin.Y);
            var uAxis = new Vector3(r.SeaDir.X, 0f, r.SeaDir.Y);         // +u points out to sea
            var vAxis = new Vector3(-r.SeaDir.Y, 0f, r.SeaDir.X);        // lateral width
            var uStart = -1.2f;
            var uEnd = uStart + r.RunLength;                             // +8.0m out into ocean
            var yTop = 0.04f;
            var yBot = WaterLevel - 0.58f;                               // -3.98m submerged cleanly
            var hw = r.HalfWidth;                                        // 3.1m -> 6.2m wide slipway

            // 1. Solid sloped concrete slipway wedge descending into the ocean floor (-6.8m base).
            AddSlopedBlock(deck, origin, uAxis, vAxis, uStart, uEnd, -hw + 0.34f, hw - 0.34f, yTop, yBot, -6.8f);
            // Flat concrete staging apron at the top land threshold + bolted steel entry seam.
            AddOrientedBox(deck, origin, uAxis, vAxis, uStart - 1.15f, uStart + 0.05f, -hw, hw, -0.45f, yTop);
            AddOrientedBox(steel, origin, uAxis, vAxis, uStart - 0.12f, uStart + 0.12f, -hw + 0.30f, hw - 0.30f, yTop - 0.01f, yTop + 0.03f);

            // 2. Flanking heavy concrete seawall guide curbs + yellow/black marine hazard stripes.
            const float wallW = 0.42f;
            AddSlopedBlock(curb, origin, uAxis, vAxis, uStart - 0.6f, uEnd - 0.2f, -hw, -hw + wallW, yTop + 0.36f, yBot + 0.48f, -6.8f);
            AddSlopedBlock(curb, origin, uAxis, vAxis, uStart - 0.6f, uEnd - 0.2f, hw - wallW, hw, yTop + 0.36f, yBot + 0.48f, -6.8f);
            AddSlopedBlock(trim, origin, uAxis, vAxis, uStart - 0.3f, uEnd - 0.6f, -hw + 0.08f, -hw + wallW - 0.08f, yTop + 0.41f, yBot + 0.53f, yTop + 0.34f, yBot + 0.46f);
            AddSlopedBlock(trim, origin, uAxis, vAxis, uStart - 0.3f, uEnd - 0.6f, hw - wallW + 0.08f, hw - 0.08f, yTop + 0.41f, yBot + 0.53f, yTop + 0.34f, yBot + 0.46f);

            // 3. Horizontal anti-slip steel traction cleats down the entire slipway for tanks & infantry.
            const int ribs = 9;
            for (var k = 1; k <= ribs; k++)
            {
                var f = k / (float)(ribs + 1);
                var ru = uStart + (uEnd - uStart) * f;
                var ry = yTop + (yBot - yTop) * f;
                AddOrientedBox(steel, origin, uAxis, vAxis, ru - 0.07f, ru + 0.07f, -hw + 0.52f, hw - 0.52f, ry - 0.02f, ry + 0.055f);
            }

            // 4. Twin head pylons at island crest + twin tall marine dock fender pylons at the waterline
            //    with steel mooring bollards and glowing emerald-teal naval embarkation beacons!
            foreach (var sv in new[] { -hw + 0.21f, hw - 0.21f })
            {
                // Top ramp entry bollard post
                AddOrientedBox(curb, origin, uAxis, vAxis, uStart - 0.95f, uStart - 0.25f, sv - 0.24f, sv + 0.24f, -0.5f, yTop + 0.92f);
                AddOrientedBox(trim, origin, uAxis, vAxis, uStart - 0.97f, uStart - 0.23f, sv - 0.26f, sv + 0.26f, yTop + 0.42f, yTop + 0.56f);
                AddOrientedBox(beacon, origin, uAxis, vAxis, uStart - 0.72f, uStart - 0.48f, sv - 0.12f, sv + 0.12f, yTop + 0.92f, yTop + 1.08f);

                // Waterline marine mooring pier bollard & navigation beacon rising out of WaterLevel (-3.40m)
                var uDock = uEnd - 0.65f;
                AddOrientedBox(steel, origin, uAxis, vAxis, uDock - 0.36f, uDock + 0.36f, sv - 0.32f, sv + 0.32f, -7.2f, WaterLevel + 1.25f);
                AddOrientedBox(trim, origin, uAxis, vAxis, uDock - 0.40f, uDock + 0.40f, sv - 0.36f, sv + 0.36f, WaterLevel - 0.12f, WaterLevel + 0.34f);
                AddOrientedBox(steel, origin, uAxis, vAxis, uDock - 0.42f, uDock + 0.42f, sv - 0.38f, sv + 0.38f, WaterLevel + 1.25f, WaterLevel + 1.38f);
                AddOrientedBox(beacon, origin, uAxis, vAxis, uDock - 0.15f, uDock + 0.15f, sv - 0.15f, sv + 0.15f, WaterLevel + 1.38f, WaterLevel + 1.62f);

                // Mid-ramp steel tie-off mooring bollard
                var uMid = uStart + (uEnd - uStart) * 0.52f;
                var yMid = yTop + (yBot - yTop) * 0.52f;
                AddOrientedBox(steel, origin, uAxis, vAxis, uMid - 0.16f, uMid + 0.16f, sv - 0.16f, sv + 0.16f, yMid + 0.36f, yMid + 0.72f);
                AddOrientedBox(steel, origin, uAxis, vAxis, uMid - 0.22f, uMid + 0.22f, sv - 0.22f, sv + 0.22f, yMid + 0.66f, yMid + 0.76f);
            }
        }

        var mesh = new ArrayMesh();
        deck.GenerateNormals(); deck.SetMaterial(_deckMat!); deck.Commit(mesh);
        curb.GenerateNormals(); curb.SetMaterial(_curbMat!); curb.Commit(mesh);
        trim.GenerateNormals(); trim.SetMaterial(_trimMat!); trim.Commit(mesh);
        steel.GenerateNormals(); steel.SetMaterial(_steelMat!); steel.Commit(mesh);
        beacon.GenerateNormals(); beacon.SetMaterial(_dockBeaconMat!); beacon.Commit(mesh);
        return mesh;
    }

    private static void AddSlopedBlock(
        SurfaceTool st, Vector3 origin, Vector3 uAxis, Vector3 vAxis,
        float u0, float u1, float v0, float v1, float yTop0, float yTop1, float yBase)
        => AddSlopedBlock(st, origin, uAxis, vAxis, u0, u1, v0, v1, yTop0, yTop1, yBase, yBase);

    private static void AddSlopedBlock(
        SurfaceTool st, Vector3 origin, Vector3 uAxis, Vector3 vAxis,
        float u0, float u1, float v0, float v1, float yTop0, float yTop1, float yBot0, float yBot1)
    {
        Vector3 P(float u, float v, float y) => origin + uAxis * u + vAxis * v + new Vector3(0f, y, 0f);
        var b00 = P(u0, v0, yBot0); var b10 = P(u1, v0, yBot1); var b11 = P(u1, v1, yBot1); var b01 = P(u0, v1, yBot0);
        var t00 = P(u0, v0, yTop0); var t10 = P(u1, v0, yTop1); var t11 = P(u1, v1, yTop1); var t01 = P(u0, v1, yTop0);
        Quad(st, t00, t10, t11, t01); // sloped top
        Quad(st, t10, t00, b00, b10); // -V side
        Quad(st, t01, t11, b11, b01); // +V side
        Quad(st, t00, t01, b01, b00); // u0 end
        Quad(st, t11, t10, b10, b11); // u1 end
    }

    /// <summary>Rebuild the 3D bridge mesh if any bridge's state changed. Pass the live BridgeStore;
    /// a null store clears the bridge mesh cleanly without emitting empty-surface errors.</summary>
    public void UpdateBridges(BridgeStore? bridges)
    {
        if (_bridgeMesh == null) return;
        var count = bridges?.Bridges.Count ?? 0;
        var dirty = !_bridgeInitialized || count != _lastBridgeState.Count;
        if (!dirty && bridges != null)
        {
            for (var i = 0; i < count; i++)
            {
                var b = bridges.Bridges[i];
                var prev = _lastBridgeState[i];
                if (prev.Id != b.Id || prev.Broken != b.Broken || prev.HpRaw != b.Hp.Raw)
                {
                    dirty = true;
                    break;
                }
            }
        }
        if (!dirty) return;

        _bridgeInitialized = true;
        _lastBridgeState.Clear();
        if (bridges != null)
            for (var i = 0; i < count; i++)
            {
                var b = bridges.Bridges[i];
                _lastBridgeState.Add((b.Id, b.Broken, b.Hp.Raw));
            }

        if (bridges == null || count == 0)
        {
            _bridgeMesh.Mesh = null;
            return;
        }

        EnsureBridgeMaterials();
        var deck = new SurfaceTool();
        var curb = new SurfaceTool();
        var trim = new SurfaceTool();
        var steel = new SurfaceTool();
        var lamp = new SurfaceTool();
        deck.Begin(Mesh.PrimitiveType.Triangles);
        curb.Begin(Mesh.PrimitiveType.Triangles);
        trim.Begin(Mesh.PrimitiveType.Triangles);
        steel.Begin(Mesh.PrimitiveType.Triangles);
        lamp.Begin(Mesh.PrimitiveType.Triangles);
        var hasDeck = false;
        var hasCurb = false;
        var hasTrim = false;
        var hasSteel = false;
        var hasLamp = false;

        // Collect every standing bridge cell across all bridges so touching bridges merge seamlessly
        // without internal curbs.
        var allStanding = new HashSet<(int X, int Y)>();
        foreach (var b in bridges.Bridges)
            if (!b.Broken)
                foreach (var c in b.Cells)
                    allStanding.Add((c.X, c.Y));

        foreach (var b in bridges.Bridges)
        {
            var minX = int.MaxValue; var maxX = int.MinValue;
            var minY = int.MaxValue; var maxY = int.MinValue;
            foreach (var c in b.Cells)
            {
                if (c.X < minX) minX = c.X;
                if (c.X > maxX) maxX = c.X;
                if (c.Y < minY) minY = c.Y;
                if (c.Y > maxY) maxY = c.Y;
            }
            var horizontal = (maxX - minX) >= (maxY - minY);
            var spanLen = horizontal ? (maxX - minX + 1) : (maxY - minY + 1);
            var spanWidth = horizontal ? (maxY - minY + 1) : (maxX - minX + 1);
            var isStraight = spanLen >= spanWidth * 2 && spanWidth <= 8;
            var midCoord = horizontal ? (minY + maxY) / 2 : (minX + maxX) / 2;

            if (b.Broken)
            {
                // Demolished bridge: concrete abutment stubs only on cells adjacent to Land.
                foreach (var c in b.Cells)
                {
                    if (!TouchesLand(c.X, c.Y)) continue;
                    var x0 = c.X * CellSize;
                    var z0 = c.Y * CellSize;
                    AddBox(curb, new Vector3(x0 + 0.08f, BridgePierBottomY, z0 + 0.08f),
                        new Vector3(x0 + 0.92f, BridgeDeckY - 0.04f, z0 + 0.92f));
                    hasCurb = true;
                }
                continue;
            }

            // Unified architectural steel-truss & arched-girder bridge builder for ALL straight and
            // diagonal highway/causeway spans (both axis-aligned and diagonal, long and short!).
            // Irregular multi-way hubs (such as the central Oil Rig sea-platform) fall through to
            // the fortified offshore concrete pier builder below.
            if (TryEmitArchitecturalBridge(b, _map, allStanding, deck, curb, trim, steel, lamp))
            {
                hasDeck = true;
                hasCurb = true;
                hasTrim = true;
                hasSteel = true;
                hasLamp = true;
                continue;
            }

            // Fortified offshore concrete sea-platform / irregular bridge hub builder (e.g., central Oil Rig plaza).
            foreach (var c in b.Cells)
            {
                var x0 = c.X * CellSize;
                var z0 = c.Y * CellSize;
                var x1 = x0 + CellSize;
                var z1 = z0 + CellSize;

                // Main heavy reinforced concrete / aggregate deck slab + deep structural sea-apron.
                AddBox(deck, new Vector3(x0, BridgeSlabBottomY, z0), new Vector3(x1, BridgeDeckY, z1));
                hasDeck = true;

                var nNorth = NeighborKind(c.X, c.Y - 1, allStanding);
                var nSouth = NeighborKind(c.X, c.Y + 1, allStanding);
                var nWest = NeighborKind(c.X - 1, c.Y, allStanding);
                var nEast = NeighborKind(c.X + 1, c.Y, allStanding);
                var pierSlot = ((c.X + c.Y) % 3) == 0;
                var postSlot = ((c.X + c.Y) & 1) == 0;

                if (nNorth == EdgeKind.Water)
                {
                    AddBox(curb, new Vector3(x0, BridgeSlabBottomY - 0.38f, z0), new Vector3(x1, BridgeCurbTopY, z0 + 0.24f));
                    AddBox(trim, new Vector3(x0 + 0.06f, BridgeCurbTopY, z0 + 0.05f), new Vector3(x1 - 0.06f, BridgeCurbTopY + 0.05f, z0 + 0.16f));
                    AddBox(steel, new Vector3(x0, BridgeCurbTopY + 0.34f, z0 + 0.06f), new Vector3(x1, BridgeCurbTopY + 0.42f, z0 + 0.14f));
                    AddBox(steel, new Vector3(x0, BridgeCurbTopY + 0.16f, z0 + 0.07f), new Vector3(x1, BridgeCurbTopY + 0.22f, z0 + 0.13f));
                    if (postSlot) AddBox(steel, new Vector3(x0 + 0.44f, BridgeCurbTopY, z0 + 0.05f), new Vector3(x0 + 0.56f, BridgeCurbTopY + 0.44f, z0 + 0.15f));
                    hasCurb = true; hasTrim = true; hasSteel = true;
                    if (pierSlot)
                    {
                        AddBox(steel, new Vector3(x0 + 0.14f, BridgePierBottomY, z0 + 0.08f), new Vector3(x0 + 0.86f, BridgeSlabBottomY - 0.38f, z0 + 0.68f));
                        AddBox(trim, new Vector3(x0 + 0.08f, WaterLevel - 0.18f, z0 + 0.02f), new Vector3(x0 + 0.92f, WaterLevel + 0.34f, z0 + 0.74f));
                    }
                }
                else if (nNorth == EdgeKind.Land)
                {
                    AddRampNorth(deck, x0, x1, z0, 0.58f, BridgeDeckY, 0.01f);
                    AddBox(steel, new Vector3(x0, BridgeDeckY - 0.01f, z0 - 0.08f), new Vector3(x1, BridgeDeckY + 0.025f, z0 + 0.08f));
                    hasSteel = true;
                }

                if (nSouth == EdgeKind.Water)
                {
                    AddBox(curb, new Vector3(x0, BridgeSlabBottomY - 0.38f, z1 - 0.24f), new Vector3(x1, BridgeCurbTopY, z1));
                    AddBox(trim, new Vector3(x0 + 0.06f, BridgeCurbTopY, z1 - 0.16f), new Vector3(x1 - 0.06f, BridgeCurbTopY + 0.05f, z1 - 0.05f));
                    AddBox(steel, new Vector3(x0, BridgeCurbTopY + 0.34f, z1 - 0.14f), new Vector3(x1, BridgeCurbTopY + 0.42f, z1 - 0.06f));
                    AddBox(steel, new Vector3(x0, BridgeCurbTopY + 0.16f, z1 - 0.13f), new Vector3(x1, BridgeCurbTopY + 0.22f, z1 - 0.07f));
                    if (postSlot) AddBox(steel, new Vector3(x0 + 0.44f, BridgeCurbTopY, z1 - 0.15f), new Vector3(x0 + 0.56f, BridgeCurbTopY + 0.44f, z1 - 0.05f));
                    hasCurb = true; hasTrim = true; hasSteel = true;
                    if (pierSlot)
                    {
                        AddBox(steel, new Vector3(x0 + 0.14f, BridgePierBottomY, z1 - 0.68f), new Vector3(x0 + 0.86f, BridgeSlabBottomY - 0.38f, z1 - 0.08f));
                        AddBox(trim, new Vector3(x0 + 0.08f, WaterLevel - 0.18f, z1 - 0.74f), new Vector3(x0 + 0.92f, WaterLevel + 0.34f, z1 - 0.02f));
                    }
                }
                else if (nSouth == EdgeKind.Land)
                {
                    AddRampSouth(deck, x0, x1, z1, 0.58f, BridgeDeckY, 0.01f);
                    AddBox(steel, new Vector3(x0, BridgeDeckY - 0.01f, z1 - 0.08f), new Vector3(x1, BridgeDeckY + 0.025f, z1 + 0.08f));
                    hasSteel = true;
                }

                if (nWest == EdgeKind.Water)
                {
                    AddBox(curb, new Vector3(x0, BridgeSlabBottomY - 0.38f, z0), new Vector3(x0 + 0.24f, BridgeCurbTopY, z1));
                    AddBox(trim, new Vector3(x0 + 0.05f, BridgeCurbTopY, z0 + 0.06f), new Vector3(x0 + 0.16f, BridgeCurbTopY + 0.05f, z1 - 0.06f));
                    AddBox(steel, new Vector3(x0 + 0.06f, BridgeCurbTopY + 0.34f, z0), new Vector3(x0 + 0.14f, BridgeCurbTopY + 0.42f, z1));
                    AddBox(steel, new Vector3(x0 + 0.07f, BridgeCurbTopY + 0.16f, z0), new Vector3(x0 + 0.13f, BridgeCurbTopY + 0.22f, z1));
                    if (postSlot) AddBox(steel, new Vector3(x0 + 0.05f, BridgeCurbTopY, z0 + 0.44f), new Vector3(x0 + 0.15f, BridgeCurbTopY + 0.44f, z0 + 0.56f));
                    hasCurb = true; hasTrim = true; hasSteel = true;
                    if (pierSlot)
                    {
                        AddBox(steel, new Vector3(x0 + 0.08f, BridgePierBottomY, z0 + 0.14f), new Vector3(x0 + 0.68f, BridgeSlabBottomY - 0.38f, z0 + 0.86f));
                        AddBox(trim, new Vector3(x0 + 0.02f, WaterLevel - 0.18f, z0 + 0.08f), new Vector3(x0 + 0.74f, WaterLevel + 0.34f, z0 + 0.92f));
                    }
                }
                else if (nWest == EdgeKind.Land)
                {
                    AddRampWest(deck, z0, z1, x0, 0.58f, BridgeDeckY, 0.01f);
                    AddBox(steel, new Vector3(x0 - 0.08f, BridgeDeckY - 0.01f, z0), new Vector3(x0 + 0.08f, BridgeDeckY + 0.025f, z1));
                    hasSteel = true;
                }

                if (nEast == EdgeKind.Water)
                {
                    AddBox(curb, new Vector3(x1 - 0.24f, BridgeSlabBottomY - 0.38f, z0), new Vector3(x1, BridgeCurbTopY, z1));
                    AddBox(trim, new Vector3(x1 - 0.16f, BridgeCurbTopY, z0 + 0.06f), new Vector3(x1 - 0.05f, BridgeCurbTopY + 0.05f, z1 - 0.06f));
                    AddBox(steel, new Vector3(x1 - 0.14f, BridgeCurbTopY + 0.34f, z0), new Vector3(x1 - 0.06f, BridgeCurbTopY + 0.42f, z1));
                    AddBox(steel, new Vector3(x1 - 0.13f, BridgeCurbTopY + 0.16f, z0), new Vector3(x1 - 0.07f, BridgeCurbTopY + 0.22f, z1));
                    if (postSlot) AddBox(steel, new Vector3(x1 - 0.15f, BridgeCurbTopY, z0 + 0.44f), new Vector3(x1 - 0.05f, BridgeCurbTopY + 0.44f, z0 + 0.56f));
                    hasCurb = true; hasTrim = true; hasSteel = true;
                    if (pierSlot)
                    {
                        AddBox(steel, new Vector3(x1 - 0.68f, BridgePierBottomY, z0 + 0.14f), new Vector3(x1 - 0.08f, BridgeSlabBottomY - 0.38f, z0 + 0.86f));
                        AddBox(trim, new Vector3(x1 - 0.74f, WaterLevel - 0.18f, z0 + 0.08f), new Vector3(x1 - 0.02f, WaterLevel + 0.34f, z0 + 0.92f));
                    }
                }
                else if (nEast == EdgeKind.Land)
                {
                    AddRampEast(deck, z0, z1, x1, 0.58f, BridgeDeckY, 0.01f);
                    AddBox(steel, new Vector3(x1 - 0.08f, BridgeDeckY - 0.01f, z0), new Vector3(x1 + 0.08f, BridgeDeckY + 0.025f, z1));
                    hasSteel = true;
                }
            }
        }

        if (!hasDeck && !hasCurb && !hasTrim && !hasSteel && !hasLamp)
        {
            _bridgeMesh.Mesh = null;
            return;
        }

        var arrayMesh = new ArrayMesh();
        if (hasDeck) { deck.GenerateNormals(); deck.SetMaterial(_deckMat!); deck.Commit(arrayMesh); }
        if (hasCurb) { curb.GenerateNormals(); curb.SetMaterial(_curbMat!); curb.Commit(arrayMesh); }
        if (hasTrim) { trim.GenerateNormals(); trim.SetMaterial(_trimMat!); trim.Commit(arrayMesh); }
        if (hasSteel) { steel.GenerateNormals(); steel.SetMaterial(_steelMat!); steel.Commit(arrayMesh); }
        if (hasLamp) { lamp.GenerateNormals(); lamp.SetMaterial(_lampMat!); lamp.Commit(arrayMesh); }
        _bridgeMesh.Mesh = arrayMesh;
    }

    private static ImageTexture BuildWaterNormalTexture()
    {
        // Seamless 256x256 mipmapped ocean wave normal map generated from isotropic gradient noise
        // so dual-scrolled normals have zero grid lines or crosshatching at any zoom.
        const int size = 256;
        var h = new float[size * size];
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var v = 0f;
                var amp = 0.5f;
                var norm = 0f;
                var period = 4;
                for (var o = 0; o < 5; o++)
                {
                    var u = x * (float)period / size;
                    var w = y * (float)period / size;
                    v += amp * PeriodicGradNoise(u, w, period, 401 + o * 83);
                    norm += amp;
                    amp *= 0.52f;
                    period <<= 1;
                }
                h[y * size + x] = v / norm;
            }

        var bytes = new byte[size * size * 3];
        const float strength = 3.2f;
        for (var y = 0; y < size; y++)
        {
            var ym = (y - 1 + size) & (size - 1);
            var yp = (y + 1) & (size - 1);
            for (var x = 0; x < size; x++)
            {
                var xm = (x - 1 + size) & (size - 1);
                var xp = (x + 1) & (size - 1);
                var dx = (h[y * size + xp] - h[y * size + xm]) * strength;
                var dy = (h[yp * size + x] - h[ym * size + x]) * strength;
                var nx = -dx;
                var ny = -dy;
                var nz = 1.0f;
                var inv = 1.0f / MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                var idx = (y * size + x) * 3;
                bytes[idx + 0] = (byte)Math.Clamp((int)MathF.Round((nx * inv * 0.5f + 0.5f) * 255f), 0, 255);
                bytes[idx + 1] = (byte)Math.Clamp((int)MathF.Round((ny * inv * 0.5f + 0.5f) * 255f), 0, 255);
                bytes[idx + 2] = (byte)Math.Clamp((int)MathF.Round((nz * inv * 0.5f + 0.5f) * 255f), 0, 255);
            }
        }
        var img = Image.CreateFromData(size, size, false, Image.Format.Rgb8, bytes);
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    private static float PeriodicGradNoise(float x, float y, int period, int seed)
    {
        var x0 = (int)MathF.Floor(x);
        var y0 = (int)MathF.Floor(y);
        var fx = x - x0;
        var fy = y - y0;
        var u = fx * fx * fx * (fx * (fx * 6f - 15f) + 10f);
        var v = fy * fy * fy * (fy * (fy * 6f - 15f) + 10f);
        var mask = period - 1;
        var ix0 = x0 & mask;
        var ix1 = (x0 + 1) & mask;
        var iy0 = y0 & mask;
        var iy1 = (y0 + 1) & mask;
        var n00 = GradDot(ix0, iy0, fx, fy, seed);
        var n10 = GradDot(ix1, iy0, fx - 1f, fy, seed);
        var n01 = GradDot(ix0, iy1, fx, fy - 1f, seed);
        var n11 = GradDot(ix1, iy1, fx - 1f, fy - 1f, seed);
        var a = n00 + (n10 - n00) * u;
        var b = n01 + (n11 - n01) * u;
        return 0.5f + 0.5f * (a + (b - a) * v);
    }

    private static float GradDot(int ix, int iy, float dx, float dy, int seed)
    {
        unchecked
        {
            uint h = (uint)(ix * 374761393 + iy * 668265263 + seed * 1442695041);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            var angle = (h & 0xFFFFu) * (MathF.Tau / 65536f);
            return MathF.Cos(angle) * dx + MathF.Sin(angle) * dy;
        }
    }

    private static ImageTexture BuildShoreDistanceTexture(GameMap map, BridgeStore? bridges)
    {
        // Build at 2x sub-cell resolution with 5 Gaussian smoothing passes so shallow coastal
        // water gradients and surf foam wrap organically around solid land bluffs only (never
        // along causeway bridge spans!).
        const int scale = 2;
        var w = map.Width * scale;
        var h = map.Height * scale;
        const float maxDist = 11.0f * scale;
        var isBridgeCell = new bool[map.Width * map.Height];
        if (bridges != null)
            foreach (var b in bridges.Bridges)
                foreach (var c in b.Cells)
                    if (c.X >= 0 && c.X < map.Width && c.Y >= 0 && c.Y < map.Height)
                        isBridgeCell[c.Y * map.Width + c.X] = true;

        var dist = new float[w * h];
        for (var py = 0; py < h; py++)
        {
            var cy = py / scale;
            for (var px = 0; px < w; px++)
            {
                var cx = px / scale;
                var t = map.TerrainAt(cx, cy);
                var solid = (t == Terrain.Land && !isBridgeCell[cy * map.Width + cx]) || t == Terrain.Cliff;
                dist[py * w + px] = solid ? 0f : maxDist;
            }
        }
        const float diag = 1.41421356f;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var d = dist[y * w + x];
                if (x > 0) d = MathF.Min(d, dist[y * w + x - 1] + 1f);
                if (y > 0) d = MathF.Min(d, dist[(y - 1) * w + x] + 1f);
                if (x > 0 && y > 0) d = MathF.Min(d, dist[(y - 1) * w + x - 1] + diag);
                if (x + 1 < w && y > 0) d = MathF.Min(d, dist[(y - 1) * w + x + 1] + diag);
                dist[y * w + x] = d;
            }
        for (var y = h - 1; y >= 0; y--)
            for (var x = w - 1; x >= 0; x--)
            {
                var d = dist[y * w + x];
                if (x + 1 < w) d = MathF.Min(d, dist[y * w + x + 1] + 1f);
                if (y + 1 < h) d = MathF.Min(d, dist[(y + 1) * w + x] + 1f);
                if (x + 1 < w && y + 1 < h) d = MathF.Min(d, dist[(y + 1) * w + x + 1] + diag);
                if (x > 0 && y + 1 < h) d = MathF.Min(d, dist[(y + 1) * w + x - 1] + diag);
                dist[y * w + x] = d;
            }

        var cur = dist;
        var nxt = new float[w * h];
        for (var pass = 0; pass < 5; pass++)
        {
            Array.Copy(cur, nxt, cur.Length);
            for (var y = 1; y < h - 1; y++)
                for (var x = 1; x < w - 1; x++)
                {
                    var i = y * w + x;
                    nxt[i] = (cur[i] * 4f + cur[i - 1] + cur[i + 1] + cur[i - w] + cur[i + w]
                            + 0.5f * (cur[i - w - 1] + cur[i - w + 1] + cur[i + w - 1] + cur[i + w + 1])) / 10f;
                }
            (cur, nxt) = (nxt, cur);
        }

        var bytes = new byte[w * h];
        for (var i = 0; i < w * h; i++)
        {
            var norm = Math.Clamp(cur[i] / maxDist, 0f, 1f);
            bytes[i] = (byte)MathF.Round(norm * 255f);
        }

        var img = Image.CreateFromData(w, h, false, Image.Format.R8, bytes);
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>Unified architectural steel-truss & arched-girder military bridge builder for ALL
    /// straight and diagonal spans (both axis-aligned and diagonal, long spoke highways and short
    /// rim causeways). Emits concrete bluff abutments, bridgehead pylons, tall Warren lattice steel
    /// side trusses, high-clearance overhead portal cross-frames on long spans, arched steel underside
    /// haunch girders, and widely spaced concrete caisson piers plunging into the -7.8m seabed so
    /// naval ships sail cleanly underneath every bridge.</summary>
    private static bool TryEmitArchitecturalBridge(
        Bridge b, GameMap? map, HashSet<(int X, int Y)> allStanding,
        SurfaceTool deck, SurfaceTool curb, SurfaceTool trim, SurfaceTool steel, SurfaceTool lamp)
    {
        var n = b.Cells.Count;
        if (n < 16) return false;

        var ownCells = new HashSet<(int X, int Y)>(n);
        float mx = 0f, mz = 0f;
        foreach (var c in b.Cells)
        {
            ownCells.Add((c.X, c.Y));
            mx += c.X + 0.5f;
            mz += c.Y + 0.5f;
        }
        mx /= n; mz /= n;

        float cxx = 0f, cxz = 0f, czz = 0f;
        foreach (var c in b.Cells)
        {
            var dx = (c.X + 0.5f) - mx;
            var dz = (c.Y + 0.5f) - mz;
            cxx += dx * dx; cxz += dx * dz; czz += dz * dz;
        }
        var angle = 0.5f * MathF.Atan2(2f * cxz, cxx - czz);
        var ax = MathF.Cos(angle);
        var az = MathF.Sin(angle);
        // Snap near-cardinal bridges cleanly to exact X/Z axes so ramps sit razor-flush.
        if (MathF.Abs(ax) < 0.08f) { ax = 0f; az = 1f; }
        else if (MathF.Abs(az) < 0.08f) { ax = 1f; az = 0f; }
        var px = -az;
        var pz = ax;

        void ProjectBounds(float ux, float uz, float vx, float vz,
            out float uLo, out float uHi, out float vLo, out float vHi)
        {
            uLo = float.MaxValue; uHi = float.MinValue;
            vLo = float.MaxValue; vHi = float.MinValue;
            foreach (var c in b.Cells)
            {
                var dx = (c.X + 0.5f) - mx;
                var dz = (c.Y + 0.5f) - mz;
                var u = dx * ux + dz * uz;
                var v = dx * vx + dz * vz;
                if (u < uLo) uLo = u;
                if (u > uHi) uHi = u;
                if (v < vLo) vLo = v;
                if (v > vHi) vHi = v;
            }
        }

        ProjectBounds(ax, az, px, pz, out var uMin, out var uMax, out var vMin, out var vMax);

        // Determine which axis connects Land/Bridge -> Land/Bridge (traffic direction `uAxis`) vs
        // open Water on both sides (`vAxis`). Essential for short wide rim/hub bridges!
        if (map != null)
        {
            int CountAbutmentHits(float ux, float uz, float vx, float vz, float uPos, float vLo, float vHi)
            {
                int hits = 0;
                for (var t = -0.35f; t <= 0.351f; t += 0.35f)
                {
                    var v = (vLo + vHi) * 0.5f + (vHi - vLo) * t;
                    var sx = (int)MathF.Floor(mx + ux * uPos + vx * v);
                    var sz = (int)MathF.Floor(mz + uz * uPos + vz * v);
                    if (!map.InBounds(sx, sz) || ownCells.Contains((sx, sz))) continue;
                    var terr = map.TerrainAt(sx, sz);
                    if (terr == Terrain.Land || (terr == Terrain.Bridge && allStanding.Contains((sx, sz)))) hits++;
                }
                return hits;
            }
            var uLand = CountAbutmentHits(ax, az, px, pz, uMin - 1.5f, vMin, vMax)
                      + CountAbutmentHits(ax, az, px, pz, uMax + 1.5f, vMin, vMax);
            var vLand = CountAbutmentHits(px, pz, -ax, -az, vMin - 1.5f, uMin, uMax)
                      + CountAbutmentHits(px, pz, -ax, -az, vMax + 1.5f, uMin, uMax);
            if (vLand > uLand)
            {
                var oldAx = ax; var oldAz = az;
                ax = px; az = pz;
                px = -oldAx; pz = -oldAz;
                ProjectBounds(ax, az, px, pz, out uMin, out uMax, out vMin, out vMax);
            }
        }

        var len = (uMax - uMin) + 1.0f;
        var wid = (vMax - vMin) + 0.8f;
        // Reject irregular wide plaza hubs (like the 16x14 central Oil Rig island platform).
        if (len < 5.0f || wid > 9.6f) return false;
        var fillRatio = n / (len * wid);
        if (fillRatio < 0.54f) return false;

        var origin = new Vector3(mx, 0f, mz);
        var uAxis = new Vector3(ax, 0f, az);
        var vAxis = new Vector3(px, 0f, pz);
        Vector3 P(float u, float v, float y) => origin + uAxis * u + vAxis * v + new Vector3(0f, y, 0f);

        // Extend slightly into land abutments so angled & straight landings sit 100% flush with bluffs.
        var u0 = uMin - 0.85f;
        var u1 = uMax + 0.85f;
        var v0 = vMin - 0.42f;
        var v1 = vMax + 0.42f;
        var vMid = (v0 + v1) * 0.5f;
        var totalLen = u1 - u0;
        var isLongSpan = totalLen >= 18.0f;

        // 1. Main weathered aggregate asphalt roadway slab + deep twin under-deck steel box girders.
        AddOrientedBox(deck, origin, uAxis, vAxis, u0, u1, v0, v1, BridgeSlabBottomY, BridgeDeckY);
        AddOrientedBox(steel, origin, uAxis, vAxis, u0 + 0.25f, u1 - 0.25f, v0 + 0.06f, v0 + 0.36f, BridgeSlabBottomY - 0.42f, BridgeSlabBottomY);
        AddOrientedBox(steel, origin, uAxis, vAxis, u0 + 0.25f, u1 - 0.25f, v1 - 0.36f, v1 - 0.06f, BridgeSlabBottomY - 0.42f, BridgeSlabBottomY);
        // Under-deck transverse steel cross-floorbeams every 4.2m (visible from side & low camera!).
        for (var fu = u0 + 2.2f; fu <= u1 - 2.2f; fu += 4.2f)
            AddOrientedBox(steel, origin, uAxis, vAxis, fu - 0.14f, fu + 0.14f, v0 + 0.22f, v1 - 0.22f, BridgeSlabBottomY - 0.34f, BridgeSlabBottomY);

        // 2. Concrete Bluff Abutments (anchored deep into the 3.4m coastal bluffs) + Entry Ramps + Expansion Plates.
        AddOrientedRamp(deck, origin, uAxis, vAxis, u0, u0 - 0.90f, v0, v1, BridgeDeckY, 0.01f);
        AddOrientedRamp(deck, origin, uAxis, vAxis, u1, u1 + 0.90f, v0, v1, BridgeDeckY, 0.01f);
        AddOrientedBox(steel, origin, uAxis, vAxis, u0 - 0.12f, u0 + 0.16f, v0, v1, BridgeDeckY - 0.01f, BridgeDeckY + 0.028f);
        AddOrientedBox(steel, origin, uAxis, vAxis, u1 - 0.16f, u1 + 0.12f, v0, v1, BridgeDeckY - 0.01f, BridgeDeckY + 0.028f);
        // Solid concrete abutment breast walls tucked neatly under the road ends into the island bluffs.
        AddOrientedBox(curb, origin, uAxis, vAxis, u0 - 0.55f, u0 + 0.55f, v0 + 0.04f, v1 - 0.04f, WaterLevel - 2.2f, BridgeSlabBottomY);
        AddOrientedBox(curb, origin, uAxis, vAxis, u1 - 0.55f, u1 + 0.55f, v0 + 0.04f, v1 - 0.04f, WaterLevel - 2.2f, BridgeSlabBottomY);

        // 3. Heavy Cast-Concrete Bridgehead Pylons (4 corners) with Glowing Amber Navigation Beacons.
        var pylonH = isLongSpan ? 1.85f : 1.15f;
        foreach (var pu in new[] { u0 + 0.34f, u1 - 0.34f })
            foreach (var pv in new[] { v0 + 0.18f, v1 - 0.18f })
            {
                AddOrientedBox(curb, origin, uAxis, vAxis, pu - 0.38f, pu + 0.38f, pv - 0.24f, pv + 0.24f, BridgeSlabBottomY - 0.42f, BridgeDeckY + pylonH);
                AddOrientedBox(steel, origin, uAxis, vAxis, pu - 0.42f, pu + 0.42f, pv - 0.28f, pv + 0.28f, BridgeDeckY + pylonH, BridgeDeckY + pylonH + 0.12f);
                AddOrientedBox(trim, origin, uAxis, vAxis, pu - 0.40f, pu + 0.40f, pv - 0.26f, pv + 0.26f, BridgeDeckY + 0.44f, BridgeDeckY + 0.58f);
                AddOrientedBox(lamp, origin, uAxis, vAxis, pu - 0.12f, pu + 0.12f, pv - 0.12f, pv + 0.12f, BridgeDeckY + pylonH + 0.12f, BridgeDeckY + pylonH + 0.28f);
            }

        // 4. Cast-Concrete Jersey Crash Curbs + Hazard Trim Strip along both water-facing edges.
        const float curbW = 0.30f;
        AddOrientedBox(curb, origin, uAxis, vAxis, u0 + 0.4f, u1 - 0.4f, v0, v0 + curbW, BridgeDeckY, BridgeCurbTopY);
        AddOrientedBox(curb, origin, uAxis, vAxis, u0 + 0.4f, u1 - 0.4f, v1 - curbW, v1, BridgeDeckY, BridgeCurbTopY);
        AddOrientedBox(trim, origin, uAxis, vAxis, u0 + 0.8f, u1 - 0.8f, v0 + 0.06f, v0 + 0.22f, BridgeCurbTopY, BridgeCurbTopY + 0.05f);
        AddOrientedBox(trim, origin, uAxis, vAxis, u0 + 0.8f, u1 - 0.8f, v1 - 0.22f, v1 - 0.06f, BridgeCurbTopY, BridgeCurbTopY + 0.05f);

        // 5. ICONIC STEEL SUPERSTRUCTURE:
        // - Long highway spans (>= 18m): Heavy Warren-truss steel walls + high-clearance overhead portals.
        // - Short channel/rim spans (< 18m): Graceful Bowstring Tied-Arch Steel Ribs rising high at mid-span
        //   with vertical hanger columns so every short bridge reads unmistakably as an arched steel bridge!
        var trussTopY = BridgeDeckY + (isLongSpan ? 2.65f : 2.35f);
        var trussBotY = BridgeCurbTopY + 0.05f;
        var rakerInset = isLongSpan ? 2.4f : 1.35f;
        var tStart = u0 + 0.58f;
        var tEnd = u1 - 0.58f;
        var topStart = MathF.Min(tStart + rakerInset, (tStart + tEnd) * 0.5f - 0.4f);
        var topEnd = MathF.Max(tEnd - rakerInset, (tStart + tEnd) * 0.5f + 0.4f);

        if (isLongSpan)
        {
            var bayCount = Math.Max(3, (int)MathF.Round((topEnd - topStart) / 3.8f));
            var bayStep = (topEnd - topStart) / bayCount;
            foreach (var vEdge in new[] { v0 + 0.14f, v1 - 0.14f })
            {
                AddOrientedBox(steel, origin, uAxis, vAxis, topStart - 0.14f, topEnd + 0.14f, vEdge - 0.14f, vEdge + 0.14f, trussTopY - 0.22f, trussTopY + 0.04f);
                AddOrientedBox(steel, origin, uAxis, vAxis, tStart, tEnd, vEdge - 0.08f, vEdge + 0.08f, trussBotY + 0.42f, trussBotY + 0.50f);
                AddOrientedStrut(steel, P(tStart, vEdge, trussBotY), P(topStart, vEdge, trussTopY - 0.08f), 0.13f);
                AddOrientedStrut(steel, P(tEnd, vEdge, trussBotY), P(topEnd, vEdge, trussTopY - 0.08f), 0.13f);

                for (var i = 0; i <= bayCount; i++)
                {
                    var bu = topStart + i * bayStep;
                    AddOrientedBox(steel, origin, uAxis, vAxis, bu - 0.11f, bu + 0.11f, vEdge - 0.12f, vEdge + 0.12f, trussBotY, trussTopY - 0.16f);
                    if (i < bayCount)
                    {
                        var buNext = bu + bayStep;
                        var buMid = (bu + buNext) * 0.5f;
                        AddOrientedStrut(steel, P(bu, vEdge, trussBotY + 0.06f), P(buMid, vEdge, trussTopY - 0.12f), 0.085f);
                        AddOrientedStrut(steel, P(buMid, vEdge, trussTopY - 0.12f), P(buNext, vEdge, trussBotY + 0.06f), 0.085f);
                    }
                }
            }
        }
        else
        {
            // Bowstring tied-arch steel bridge ribs + vertical hanger columns on both water-facing edges.
            const int archSegs = 8;
            var archRise = 2.15f;
            foreach (var vEdge in new[] { v0 + 0.14f, v1 - 0.14f })
            {
                AddOrientedBox(steel, origin, uAxis, vAxis, tStart, tEnd, vEdge - 0.08f, vEdge + 0.08f, trussBotY + 0.42f, trussBotY + 0.50f);
                for (var s = 0; s < archSegs; s++)
                {
                    var f0 = s / (float)archSegs;
                    var f1 = (s + 1) / (float)archSegs;
                    var ua = tStart + (tEnd - tStart) * f0;
                    var ub = tStart + (tEnd - tStart) * f1;
                    var ya = trussBotY + 4f * archRise * f0 * (1f - f0);
                    var yb = trussBotY + 4f * archRise * f1 * (1f - f1);
                    AddOrientedStrut(steel, P(ua, vEdge, ya), P(ub, vEdge, yb), 0.14f);
                    // Vertical steel hanger rods suspending deck from arch rib
                    if (s > 0)
                        AddOrientedBox(steel, origin, uAxis, vAxis, ua - 0.065f, ua + 0.065f, vEdge - 0.075f, vEdge + 0.075f, trussBotY, ya);
                }
            }
        }

        // 6. HIGH-CLEARANCE OVERHEAD STEEL PORTAL CROSS-FRAMES & FLOODLIGHTS (on long spans >= 18m).
        // Positioned at y = +3.55m above deck so tanks and superheavies drive cleanly underneath!
        if (isLongSpan)
        {
            var portalY = BridgeDeckY + 3.45f;
            var portalCount = Math.Max(2, (int)MathF.Round((topEnd - topStart) / 15.0f) + 1);
            var portalStep = (topEnd - topStart) / (portalCount - 1);
            for (var pi = 0; pi < portalCount; pi++)
            {
                var pu = topStart + pi * portalStep;
                // Tall side portal columns rising from the top truss chord to the overhead gantry
                AddOrientedBox(steel, origin, uAxis, vAxis, pu - 0.15f, pu + 0.15f, v0 + 0.01f, v0 + 0.28f, trussTopY - 0.10f, portalY + 0.24f);
                AddOrientedBox(steel, origin, uAxis, vAxis, pu - 0.15f, pu + 0.15f, v1 - 0.28f, v1 - 0.01f, trussTopY - 0.10f, portalY + 0.24f);
                // Twin overhead portal cross-girders + corner knee braces
                AddOrientedBox(steel, origin, uAxis, vAxis, pu - 0.16f, pu + 0.16f, v0 + 0.04f, v1 - 0.04f, portalY, portalY + 0.26f);
                AddOrientedStrut(steel, P(pu, v0 + 0.14f, trussTopY + 0.05f), P(pu, v0 + 1.15f, portalY + 0.06f), 0.09f);
                AddOrientedStrut(steel, P(pu, v1 - 0.14f, trussTopY + 0.05f), P(pu, v1 - 1.15f, portalY + 0.06f), 0.09f);
                // Yellow clearance stripe along the bottom of the overhead gantry + twin sodium deck floodlights
                AddOrientedBox(trim, origin, uAxis, vAxis, pu - 0.18f, pu + 0.18f, vMid - 1.35f, vMid + 1.35f, portalY - 0.04f, portalY + 0.05f);
                AddOrientedBox(lamp, origin, uAxis, vAxis, pu - 0.10f, pu + 0.10f, vMid - 1.15f, vMid - 0.75f, portalY - 0.12f, portalY - 0.02f);
                AddOrientedBox(lamp, origin, uAxis, vAxis, pu - 0.10f, pu + 0.10f, vMid + 0.75f, vMid + 1.15f, portalY - 0.12f, portalY - 0.02f);
            }
            // Longitudinal overhead wind-bracing tie beams connecting the portal gantries
            if (portalCount >= 2)
            {
                AddOrientedBox(steel, origin, uAxis, vAxis, topStart, topEnd, v0 + 0.08f, v0 + 0.22f, portalY + 0.08f, portalY + 0.22f);
                AddOrientedBox(steel, origin, uAxis, vAxis, topStart, topEnd, v1 - 0.22f, v1 - 0.08f, portalY + 0.08f, portalY + 0.22f);
            }
        }

        // 7. WIDELY SPACED HEAVY CONCRETE CAISSON PIERS + ARCHED STEEL UNDER-HAUNCHES (high ship clearance!).
        // Short spans (< 18m) use a pure single-span arched steel girder with ZERO center pier so ships
        // pass freely underneath; long spans place massive piers ~17m apart with wide open ship bays!
        var archDropY = BridgeSlabBottomY - 1.35f;
        // Arched steel knee-haunches at both land abutments
        foreach (var vEdge in new[] { v0 + 0.22f, v1 - 0.22f })
        {
            var haunchReach = MathF.Min(3.4f, totalLen * 0.34f);
            AddOrientedStrut(steel, P(u0 + 0.60f, vEdge, archDropY), P(u0 + 0.60f + haunchReach, vEdge, BridgeSlabBottomY - 0.26f), 0.18f);
            AddOrientedStrut(steel, P(u1 - 0.60f, vEdge, archDropY), P(u1 - 0.60f - haunchReach, vEdge, BridgeSlabBottomY - 0.26f), 0.18f);
        }

        if (isLongSpan)
        {
            var spanInner = totalLen - 6.0f;
            var baySpans = Math.Max(2, (int)MathF.Round(spanInner / 17.5f));
            var pierSpacing = spanInner / baySpans;
            for (var k = 1; k < baySpans; k++)
            {
                var pu = u0 + 3.0f + k * pierSpacing;
                // Heavy steel pier cap girder supporting the bridge deck
                AddOrientedBox(steel, origin, uAxis, vAxis, pu - 0.85f, pu + 0.85f, v0 + 0.02f, v1 - 0.02f, BridgeSlabBottomY - 0.72f, BridgeSlabBottomY - 0.22f);
                // Twin heavy reinforced concrete caisson pier columns plunging into the -7.8m seabed
                // with cross-strut tie beam and yellow/black marine navigation fenders at WaterLevel (-3.40m)!
                AddOrientedBox(curb, origin, uAxis, vAxis, pu - 0.72f, pu + 0.72f, v0 + 0.18f, v0 + 1.38f, BridgePierBottomY, BridgeSlabBottomY - 0.70f);
                AddOrientedBox(curb, origin, uAxis, vAxis, pu - 0.72f, pu + 0.72f, v1 - 1.38f, v1 - 0.18f, BridgePierBottomY, BridgeSlabBottomY - 0.70f);
                // Concrete cutwater nose extensions facing up/downstream
                AddOrientedBox(curb, origin, uAxis, vAxis, pu - 0.42f, pu + 0.42f, v0 - 0.35f, v0 + 0.22f, BridgePierBottomY, WaterLevel + 0.75f);
                AddOrientedBox(curb, origin, uAxis, vAxis, pu - 0.42f, pu + 0.42f, v1 - 0.22f, v1 + 0.35f, BridgePierBottomY, WaterLevel + 0.75f);
                // Submerged + waterline tie-beam & yellow/black marine clearance collision fenders at WaterLevel
                AddOrientedBox(curb, origin, uAxis, vAxis, pu - 0.56f, pu + 0.56f, v0 + 0.40f, v1 - 0.40f, WaterLevel - 0.55f, WaterLevel + 0.45f);
                AddOrientedBox(trim, origin, uAxis, vAxis, pu - 0.80f, pu + 0.80f, v0 - 0.40f, v0 + 1.46f, WaterLevel - 0.18f, WaterLevel + 0.34f);
                AddOrientedBox(trim, origin, uAxis, vAxis, pu - 0.80f, pu + 0.80f, v1 - 1.46f, v1 + 0.40f, WaterLevel - 0.18f, WaterLevel + 0.34f);
                // Arched steel knee-haunches curving outward from both sides of the pier into the under-deck girders
                foreach (var vEdge in new[] { v0 + 0.24f, v1 - 0.24f })
                {
                    AddOrientedStrut(steel, P(pu - 0.55f, vEdge, BridgeSlabBottomY - 1.55f), P(pu - 3.6f, vEdge, BridgeSlabBottomY - 0.28f), 0.18f);
                    AddOrientedStrut(steel, P(pu + 0.55f, vEdge, BridgeSlabBottomY - 1.55f), P(pu + 3.6f, vEdge, BridgeSlabBottomY - 0.28f), 0.18f);
                }
            }
        }

        // 8. Crisp dashed yellow highway centerline + expansion seams across roadway deck.
        if (totalLen >= 10f)
            for (var du = u0 + 1.5f; du <= u1 - 2.1f; du += 3.0f)
                AddOrientedBox(trim, origin, uAxis, vAxis, du, du + 1.45f, vMid - 0.09f, vMid + 0.09f, BridgeDeckY + 0.004f, BridgeDeckY + 0.022f);
        for (var ju = u0 + 7.5f; ju <= u1 - 7.5f; ju += 7.5f)
            AddOrientedBox(steel, origin, uAxis, vAxis, ju - 0.06f, ju + 0.06f, v0 + curbW, v1 - curbW, BridgeDeckY - 0.005f, BridgeDeckY + 0.014f);

        return true;
    }

    /// <summary>Emits a solid rectangular structural steel beam/strut connecting any two 3D world points.</summary>
    private static void AddOrientedStrut(SurfaceTool st, Vector3 p0, Vector3 p1, float halfThick)
    {
        var delta = p1 - p0;
        var len = delta.Length();
        if (len < 0.001f) return;
        var dir = delta / len;
        var refUp = MathF.Abs(dir.Y) < 0.92f ? Vector3.Up : Vector3.Right;
        var side = dir.Cross(refUp).Normalized() * halfThick;
        var up = side.Cross(dir).Normalized() * halfThick;

        var a0 = p0 - side - up; var a1 = p0 + side - up; var a2 = p0 + side + up; var a3 = p0 - side + up;
        var b0 = p1 - side - up; var b1 = p1 + side - up; var b2 = p1 + side + up; var b3 = p1 - side + up;
        // 4 longitudinal faces (outward CW winding matching Godot front-face culling)
        Quad(st, a3, b3, b2, a2);
        Quad(st, a2, b2, b1, a1);
        Quad(st, a1, b1, b0, a0);
        Quad(st, a0, b0, b3, a3);
        // End caps
        Quad(st, a0, a3, a2, a1);
        Quad(st, b0, b1, b2, b3);
    }

    private static void AddOrientedBox(
        SurfaceTool st, Vector3 origin, Vector3 uAxis, Vector3 vAxis,
        float u0, float u1, float v0, float v1, float y0, float y1)
    {
        Vector3 P(float u, float v, float y) => origin + uAxis * u + vAxis * v + new Vector3(0f, y, 0f);
        var b00 = P(u0, v0, y0); var b10 = P(u1, v0, y0); var b11 = P(u1, v1, y0); var b01 = P(u0, v1, y0);
        var t00 = P(u0, v0, y1); var t10 = P(u1, v0, y1); var t11 = P(u1, v1, y1); var t01 = P(u0, v1, y1);
        // Top (+Y)
        Quad(st, t00, t10, t11, t01);
        // Sides (Godot CW front-face outward winding matching AddBox)
        Quad(st, t10, t00, b00, b10);
        Quad(st, t01, t11, b11, b01);
        Quad(st, t00, t01, b01, b00);
        Quad(st, t11, t10, b10, b11);
    }

    private static void AddOrientedRamp(
        SurfaceTool st, Vector3 origin, Vector3 uAxis, Vector3 vAxis,
        float uHigh, float uLow, float v0, float v1, float yHigh, float yLow)
    {
        Vector3 P(float u, float v, float y) => origin + uAxis * u + vAxis * v + new Vector3(0f, y, 0f);
        var h0 = P(uHigh, v0, yHigh);
        var h1 = P(uHigh, v1, yHigh);
        var l0 = P(uLow, v0, yLow);
        var l1 = P(uLow, v1, yLow);
        // Ensure upward-facing winding regardless of uLow < uHigh or uLow > uHigh
        if (uLow < uHigh) Quad(st, l0, h0, h1, l1);
        else Quad(st, h0, l0, l1, h1);
    }

    private static void EnsureBridgeMaterials()
    {
        if (_deckMat != null) return;
        _deckMat = BuildWeatheredAsphaltMaterial();
        _curbMat = BuildWeatheredConcreteMaterial();
        _trimMat = BuildBridgeHazardMaterial();
        _steelMat = BuildBridgeSteelMaterial();
        _lampMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(1.0f, 0.86f, 0.52f),
            EmissionEnabled = true,
            Emission = new Color(1.0f, 0.78f, 0.36f),
            EmissionEnergyMultiplier = 2.6f,
            Roughness = 0.20f,
        };
        _dockBeaconMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.28f, 0.96f, 0.76f),
            EmissionEnabled = true,
            Emission = new Color(0.18f, 0.92f, 0.68f),
            EmissionEnergyMultiplier = 2.8f,
            Roughness = 0.20f,
        };
    }

    private static StandardMaterial3D BuildWeatheredAsphaltMaterial()
    {
        // Clean weathered aggregate tarmac & brushed concrete slab seams (zero contour-worm cracks).
        const int S = 256;
        var alb = new byte[S * S * 4];
        var hMap = new float[S * S];
        var rMap = new float[S * S];
        for (var y = 0; y < S; y++)
            for (var x = 0; x < S; x++)
            {
                var u = x / (float)S;
                var v = y / (float)S;
                var fine = PeriodicGradNoise(u * 64f, v * 64f, 64, 701);
                var med = PeriodicGradNoise(u * 24f, v * 24f, 24, 719);
                var patch = PeriodicGradNoise(u * 6f, v * 6f, 6, 733);
                var joint = (y % 128 < 2 || x % 128 < 2) ? 0.50f : 0f;
                var stain = Math.Clamp((PeriodicGradNoise(u * 4f, v * 4f, 4, 809) - 0.45f) * 2.0f, 0f, 1f);

                var h = Math.Clamp(0.48f + (fine - 0.5f) * 0.34f + (med - 0.5f) * 0.22f + (patch - 0.5f) * 0.12f - joint * 0.28f, 0f, 1f);
                var shade = (0.25f + fine * 0.08f + med * 0.05f + (patch - 0.5f) * 0.06f) * (1f - joint * 0.28f - stain * 0.16f);
                var r = shade * 1.02f;
                var g = shade * 1.02f;
                var b = shade * 1.01f;

                var i = y * S + x;
                hMap[i] = h;
                rMap[i] = Math.Clamp(0.84f - stain * 0.24f - (fine - 0.5f) * 0.10f, 0.46f, 0.96f);
                alb[i * 4 + 0] = ToByte(r);
                alb[i * 4 + 1] = ToByte(g);
                alb[i * 4 + 2] = ToByte(b);
                alb[i * 4 + 3] = 255;
            }
        return BuildTriplanarPbr(S, alb, hMap, rMap, metallic: 0.08f, normalStrength: 2.6f, uvScale: 0.24f);
    }

    private static StandardMaterial3D BuildWeatheredConcreteMaterial()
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
                var grain = PeriodicGradNoise(u * 32f, v * 32f, 32, 853);
                var streak = PeriodicGradNoise(u * 16f, v * 4f, 16, 881);
                var seam = (x % 64 < 3 || y % 128 < 3) ? 1f : 0f;
                // Formwork tie-bolt dimples
                var bx = (x % 64) - 32;
                var by = (y % 64) - 32;
                var bolt = (bx * bx + by * by < 10) ? 1f : 0f;

                var h = Math.Clamp(0.54f + (grain - 0.5f) * 0.24f - seam * 0.35f - bolt * 0.28f, 0f, 1f);
                var shade = (0.44f + (grain - 0.5f) * 0.10f - (streak - 0.45f) * 0.14f) * (1f - seam * 0.36f - bolt * 0.32f);
                var rust = Math.Clamp((streak - 0.60f) * 2.5f, 0f, 1f) * 0.25f;
                var r = shade * 1.02f * (1f - rust) + 0.42f * rust;
                var g = shade * 1.00f * (1f - rust) + 0.28f * rust;
                var b = shade * 0.95f * (1f - rust) + 0.18f * rust;

                var i = y * S + x;
                hMap[i] = h;
                rMap[i] = Math.Clamp(0.84f + seam * 0.10f - (grain - 0.5f) * 0.12f, 0.62f, 0.98f);
                alb[i * 4 + 0] = ToByte(r);
                alb[i * 4 + 1] = ToByte(g);
                alb[i * 4 + 2] = ToByte(b);
                alb[i * 4 + 3] = 255;
            }
        return BuildTriplanarPbr(S, alb, hMap, rMap, metallic: 0.06f, normalStrength: 3.0f, uvScale: 0.35f);
    }

    private static StandardMaterial3D BuildBridgeHazardMaterial()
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
                var wear = PeriodicGradNoise(u * 24f, v * 24f, 24, 919);
                var grit = PeriodicGradNoise(u * 48f, v * 48f, 48, 947);
                var chipped = wear > 0.68f ? 0.55f : 0f;
                var r = (0.76f * (1f - chipped) + 0.30f * chipped) * (0.86f + grit * 0.22f);
                var g = (0.60f * (1f - chipped) + 0.29f * chipped) * (0.86f + grit * 0.22f);
                var b = (0.20f * (1f - chipped) + 0.27f * chipped) * (0.86f + grit * 0.22f);

                var i = y * S + x;
                hMap[i] = Math.Clamp(0.55f - chipped * 0.25f + (grit - 0.5f) * 0.18f, 0f, 1f);
                rMap[i] = Math.Clamp(0.62f + chipped * 0.22f, 0.42f, 0.92f);
                alb[i * 4 + 0] = ToByte(r);
                alb[i * 4 + 1] = ToByte(g);
                alb[i * 4 + 2] = ToByte(b);
                alb[i * 4 + 3] = 255;
            }
        return BuildTriplanarPbr(S, alb, hMap, rMap, metallic: 0.16f, normalStrength: 2.2f, uvScale: 0.55f);
    }

    private static StandardMaterial3D BuildBridgeSteelMaterial()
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
                var grain = PeriodicGradNoise(u * 32f, v * 32f, 32, 971);
                var rustN = PeriodicGradNoise(u * 12f, v * 12f, 12, 997);
                var seam = (x % 64 < 3 || y % 64 < 3) ? 1f : 0f;
                var rust = Math.Clamp((rustN - 0.58f) * 2.8f, 0f, 1f) * 0.34f;
                var shade = (0.28f + (grain - 0.5f) * 0.08f) * (1f - seam * 0.35f);

                var i = y * S + x;
                hMap[i] = Math.Clamp(0.52f - seam * 0.32f + (grain - 0.5f) * 0.16f, 0f, 1f);
                rMap[i] = Math.Clamp(0.48f + rust * 0.38f, 0.28f, 0.94f);
                alb[i * 4 + 0] = ToByte(shade * 0.96f * (1f - rust) + 0.44f * rust);
                alb[i * 4 + 1] = ToByte(shade * 1.00f * (1f - rust) + 0.25f * rust);
                alb[i * 4 + 2] = ToByte(shade * 1.02f * (1f - rust) + 0.14f * rust);
                alb[i * 4 + 3] = 255;
            }
        return BuildTriplanarPbr(S, alb, hMap, rMap, metallic: 0.48f, normalStrength: 2.8f, uvScale: 0.48f);
    }

    private static StandardMaterial3D BuildTriplanarPbr(
        int size, byte[] alb, float[] hMap, float[] rMap,
        float metallic, float normalStrength, float uvScale)
    {
        var nrm = new byte[size * size * 3];
        var rgh = new byte[size * size];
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
                nrm[i * 3 + 0] = ToByte(nx * inv * 0.5f + 0.5f);
                nrm[i * 3 + 1] = ToByte(ny * inv * 0.5f + 0.5f);
                nrm[i * 3 + 2] = ToByte(nz * inv * 0.5f + 0.5f);
                rgh[i] = ToByte(rMap[i]);
            }
        }
        var albImg = Image.CreateFromData(size, size, false, Image.Format.Rgba8, alb);
        albImg.GenerateMipmaps();
        var nrmImg = Image.CreateFromData(size, size, false, Image.Format.Rgb8, nrm);
        nrmImg.GenerateMipmaps();
        var rghImg = Image.CreateFromData(size, size, false, Image.Format.L8, rgh);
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

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

    private enum EdgeKind { Bridge, Land, Water }

    private EdgeKind NeighborKind(int nx, int ny, HashSet<(int X, int Y)> standing)
    {
        if (standing.Contains((nx, ny))) return EdgeKind.Bridge;
        if (_map != null && _map.InBounds(nx, ny))
        {
            var t = _map.TerrainAt(nx, ny);
            if (t == Terrain.Land || t == Terrain.Cliff) return EdgeKind.Land;
        }
        return EdgeKind.Water;
    }

    private bool TouchesLand(int cx, int cy)
    {
        if (_map == null) return false;
        return (_map.InBounds(cx, cy - 1) && _map.TerrainAt(cx, cy - 1) == Terrain.Land)
            || (_map.InBounds(cx, cy + 1) && _map.TerrainAt(cx, cy + 1) == Terrain.Land)
            || (_map.InBounds(cx - 1, cy) && _map.TerrainAt(cx - 1, cy) == Terrain.Land)
            || (_map.InBounds(cx + 1, cy) && _map.TerrainAt(cx + 1, cy) == Terrain.Land);
    }

    private static void AddRampNorth(SurfaceTool st, float x0, float x1, float z0, float len, float yHigh, float yLow)
    {
        // Sloped deck descending toward -Z onto land, CW from +Y
        Quad(st, new(x0, yLow, z0 - len), new(x1, yLow, z0 - len), new(x1, yHigh, z0), new(x0, yHigh, z0));
    }

    private static void AddRampSouth(SurfaceTool st, float x0, float x1, float z1, float len, float yHigh, float yLow)
    {
        Quad(st, new(x0, yHigh, z1), new(x1, yHigh, z1), new(x1, yLow, z1 + len), new(x0, yLow, z1 + len));
    }

    private static void AddRampWest(SurfaceTool st, float z0, float z1, float x0, float len, float yHigh, float yLow)
    {
        Quad(st, new(x0 - len, yLow, z0), new(x0, yHigh, z0), new(x0, yHigh, z1), new(x0 - len, yLow, z1));
    }

    private static void AddRampEast(SurfaceTool st, float z0, float z1, float x1, float len, float yHigh, float yLow)
    {
        Quad(st, new(x1, yHigh, z0), new(x1 + len, yLow, z0), new(x1 + len, yLow, z1), new(x1, yHigh, z1));
    }

    private static void AddTopQuad(SurfaceTool st, float x0, float z0, float x1, float z1, float y)
    {
        st.AddVertex(new Vector3(x0, y, z0));
        st.AddVertex(new Vector3(x1, y, z0));
        st.AddVertex(new Vector3(x1, y, z1));
        st.AddVertex(new Vector3(x0, y, z0));
        st.AddVertex(new Vector3(x1, y, z1));
        st.AddVertex(new Vector3(x0, y, z1));
    }

    private static void AddBox(SurfaceTool st, Vector3 min, Vector3 max)
    {
        var x0 = min.X; var y0 = min.Y; var z0 = min.Z;
        var x1 = max.X; var y1 = max.Y; var z1 = max.Z;
        // Top (+Y)
        Quad(st, new(x0, y1, z0), new(x1, y1, z0), new(x1, y1, z1), new(x0, y1, z1));
        // North (-Z)
        Quad(st, new(x1, y1, z0), new(x0, y1, z0), new(x0, y0, z0), new(x1, y0, z0));
        // South (+Z)
        Quad(st, new(x0, y1, z1), new(x1, y1, z1), new(x1, y0, z1), new(x0, y0, z1));
        // West (-X)
        Quad(st, new(x0, y1, z0), new(x0, y1, z1), new(x0, y0, z1), new(x0, y0, z0));
        // East (+X)
        Quad(st, new(x1, y1, z1), new(x1, y1, z0), new(x1, y0, z0), new(x1, y0, z1));
    }

    private static void Quad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        st.AddVertex(a); st.AddVertex(b); st.AddVertex(c);
        st.AddVertex(a); st.AddVertex(c); st.AddVertex(d);
    }

    private void Clear()
    {
        foreach (var child in GetChildren()) child.QueueFree();
        _bridgeMesh = null;
        _bridgeInitialized = false;
        _lastBridgeState.Clear();
    }
}
