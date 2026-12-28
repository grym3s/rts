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
    private const float WaterLevel = -0.10f;
    private const float OceanApron = 180.0f;
    private const float BridgeDeckY = 0.22f;
    private const float BridgeSlabBottomY = -0.08f;
    private const float BridgeCurbTopY = 0.44f;
    private const float BridgePierBottomY = -2.40f;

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
            NORMAL_MAP_DEPTH = mix(0.28, 0.52, shore_d);

            // Depth-based coastal water absorption: shallow sea-glass -> tactical slate -> deep navy.
            vec3 water_col = mix(shallow_color, mid_color, smoothstep(0.04, 0.34, shore_d));
            water_col = mix(water_col, deep_color, smoothstep(0.30, 0.85, shore_d));

            // Subtle shallow underwater caustic shimmer.
            float caustic = smoothstep(0.56, 0.86, vnoise(rot2(xz, 0.866, 0.5) * 0.85 + vec2(t * 0.30, -t * 0.22)));
            water_col += vec3(0.05, 0.095, 0.105) * caustic * (1.0 - smoothstep(0.02, 0.25, shore_d));

            // Animated shoreline foam band lapping gently against coasts and cliff bases.
            float foam_noise = vnoise(rot2(xz, 0.707, 0.707) * 0.65 + vec2(t * 0.14, -t * 0.11));
            float wave_lap = sin(shore_d * 24.0 - t * 1.8 + foam_noise * 3.6) * 0.5 + 0.5;
            float inner_foam = (1.0 - smoothstep(0.0, 0.085, shore_d)) * smoothstep(0.32, 0.78, foam_noise + 0.24);
            float ripple_foam = (1.0 - smoothstep(0.03, 0.18, shore_d)) * smoothstep(0.68, 0.95, wave_lap * foam_noise);
            float foam = clamp(inner_foam * 0.68 + ripple_foam * 0.34, 0.0, 0.72);

            // Fresnel sky reflection so oblique camera views read like real ocean water.
            float ndotv = clamp(dot(NORMAL, VIEW), 0.0, 1.0);
            float fresnel = pow(1.0 - ndotv, 3.8);
            vec3 sky_tint = vec3(0.32, 0.45, 0.58);
            vec3 final_col = mix(water_col, sky_tint, fresnel * 0.32);
            final_col = mix(final_col, foam_color, foam);

            ALBEDO = final_col;
            METALLIC = 0.03 * (1.0 - foam);
            ROUGHNESS = mix(0.28 + (1.0 - shore_d) * 0.06, 0.84, foam);
            SPECULAR = mix(0.38, 0.16, foam);
        }
        """;

    private MeshInstance3D? _bridgeMesh;
    private GameMap? _map;
    private readonly List<(int Id, bool Broken, long HpRaw)> _lastBridgeState = new();
    private bool _bridgeInitialized;

    private static StandardMaterial3D? _deckMat;
    private static StandardMaterial3D? _curbMat;
    private static StandardMaterial3D? _trimMat;

    /// <summary>Build the animated coastal ocean plane and bridge mesh host from the map.
    /// Call once at boot. The land/cliff/water-bed ground is Terrain3DBuilder's job.</summary>
    public void Build(GameMap map)
    {
        Clear();
        _map = map;

        var shoreTex = BuildShoreDistanceTexture(map);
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
        deck.Begin(Mesh.PrimitiveType.Triangles);
        curb.Begin(Mesh.PrimitiveType.Triangles);
        trim.Begin(Mesh.PrimitiveType.Triangles);
        var hasDeck = false;
        var hasCurb = false;
        var hasTrim = false;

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

            // Detect straight diagonal spans (e.g. Tri-Point Classic's diagonal spoke bridges) via
            // principal-axis analysis and build a sleek oriented highway deck with continuous straight
            // guardrails, evenly spaced piers, end ramps, and dashed centerlines instead of 1-cell stairs.
            if (TryEmitOrientedDiagonalBridge(b, deck, curb, trim))
            {
                hasDeck = true;
                hasCurb = true;
                hasTrim = true;
                continue;
            }

            foreach (var c in b.Cells)
            {
                var x0 = c.X * CellSize;
                var z0 = c.Y * CellSize;
                var x1 = x0 + CellSize;
                var z1 = z0 + CellSize;

                // Main weathered asphalt/concrete deck slab.
                AddBox(deck, new Vector3(x0, BridgeSlabBottomY, z0), new Vector3(x1, BridgeDeckY, z1));
                hasDeck = true;

                // Classify each of the 4 cardinal neighbors using the real GameMap:
                // - Water: raised concrete curb + hazard trim (on straight runs) + occasional pier.
                // - Land: smooth sloped approach ramp flush down to y=0.0 (never a blocking curb!).
                // - Standing bridge: open interior roadway.
                var nNorth = NeighborKind(c.X, c.Y - 1, allStanding);
                var nSouth = NeighborKind(c.X, c.Y + 1, allStanding);
                var nWest = NeighborKind(c.X - 1, c.Y, allStanding);
                var nEast = NeighborKind(c.X + 1, c.Y, allStanding);
                var pierSlot = ((c.X + c.Y) & 3) == 1;

                if (nNorth == EdgeKind.Water)
                {
                    var straightEdge = nWest == EdgeKind.Bridge || nEast == EdgeKind.Bridge;
                    AddBox(curb, new Vector3(x0, BridgeDeckY, z0), new Vector3(x1, straightEdge ? BridgeCurbTopY : BridgeDeckY + 0.14f, z0 + 0.16f));
                    hasCurb = true;
                    if (straightEdge && isStraight)
                    {
                        AddBox(trim, new Vector3(x0 + 0.10f, BridgeCurbTopY, z0 + 0.04f), new Vector3(x1 - 0.10f, BridgeCurbTopY + 0.04f, z0 + 0.12f));
                        hasTrim = true;
                    }
                    if (pierSlot) AddBox(curb, new Vector3(x0 + 0.25f, BridgePierBottomY, z0 + 0.05f), new Vector3(x0 + 0.75f, BridgeSlabBottomY, z0 + 0.45f));
                }
                else if (nNorth == EdgeKind.Land)
                {
                    AddRampNorth(deck, x0, x1, z0, 0.45f, BridgeDeckY, 0.01f);
                }

                if (nSouth == EdgeKind.Water)
                {
                    var straightEdge = nWest == EdgeKind.Bridge || nEast == EdgeKind.Bridge;
                    AddBox(curb, new Vector3(x0, BridgeDeckY, z1 - 0.16f), new Vector3(x1, straightEdge ? BridgeCurbTopY : BridgeDeckY + 0.14f, z1));
                    hasCurb = true;
                    if (straightEdge && isStraight)
                    {
                        AddBox(trim, new Vector3(x0 + 0.10f, BridgeCurbTopY, z1 - 0.12f), new Vector3(x1 - 0.10f, BridgeCurbTopY + 0.04f, z1 - 0.04f));
                        hasTrim = true;
                    }
                    if (pierSlot) AddBox(curb, new Vector3(x0 + 0.25f, BridgePierBottomY, z1 - 0.45f), new Vector3(x0 + 0.75f, BridgeSlabBottomY, z1 - 0.05f));
                }
                else if (nSouth == EdgeKind.Land)
                {
                    AddRampSouth(deck, x0, x1, z1, 0.45f, BridgeDeckY, 0.01f);
                }

                if (nWest == EdgeKind.Water)
                {
                    var straightEdge = nNorth == EdgeKind.Bridge || nSouth == EdgeKind.Bridge;
                    AddBox(curb, new Vector3(x0, BridgeDeckY, z0), new Vector3(x0 + 0.16f, straightEdge ? BridgeCurbTopY : BridgeDeckY + 0.14f, z1));
                    hasCurb = true;
                    if (straightEdge && isStraight)
                    {
                        AddBox(trim, new Vector3(x0 + 0.04f, BridgeCurbTopY, z0 + 0.10f), new Vector3(x0 + 0.12f, BridgeCurbTopY + 0.04f, z1 - 0.10f));
                        hasTrim = true;
                    }
                    if (pierSlot) AddBox(curb, new Vector3(x0 + 0.05f, BridgePierBottomY, z0 + 0.25f), new Vector3(x0 + 0.45f, BridgeSlabBottomY, z0 + 0.75f));
                }
                else if (nWest == EdgeKind.Land)
                {
                    AddRampWest(deck, z0, z1, x0, 0.45f, BridgeDeckY, 0.01f);
                }

                if (nEast == EdgeKind.Water)
                {
                    var straightEdge = nNorth == EdgeKind.Bridge || nSouth == EdgeKind.Bridge;
                    AddBox(curb, new Vector3(x1 - 0.16f, BridgeDeckY, z0), new Vector3(x1, straightEdge ? BridgeCurbTopY : BridgeDeckY + 0.14f, z1));
                    hasCurb = true;
                    if (straightEdge && isStraight)
                    {
                        AddBox(trim, new Vector3(x1 - 0.12f, BridgeCurbTopY, z0 + 0.10f), new Vector3(x1 - 0.04f, BridgeCurbTopY + 0.04f, z1 - 0.10f));
                        hasTrim = true;
                    }
                    if (pierSlot) AddBox(curb, new Vector3(x1 - 0.45f, BridgePierBottomY, z0 + 0.25f), new Vector3(x1 - 0.05f, BridgeSlabBottomY, z0 + 0.75f));
                }
                else if (nEast == EdgeKind.Land)
                {
                    AddRampEast(deck, z0, z1, x1, 0.45f, BridgeDeckY, 0.01f);
                }

                // Single clean dashed centerline on straight long roadways.
                if (isStraight)
                {
                    if (horizontal && c.Y == midCoord && (c.X & 1) == 0 && nNorth == EdgeKind.Bridge && nSouth == EdgeKind.Bridge)
                    {
                        AddTopQuad(trim, x0 + 0.16f, z0 + 0.45f, x1 - 0.16f, z0 + 0.55f, BridgeDeckY + 0.012f);
                        hasTrim = true;
                    }
                    else if (!horizontal && c.X == midCoord && (c.Y & 1) == 0 && nWest == EdgeKind.Bridge && nEast == EdgeKind.Bridge)
                    {
                        AddTopQuad(trim, x0 + 0.45f, z0 + 0.16f, x0 + 0.55f, z1 - 0.16f, BridgeDeckY + 0.012f);
                        hasTrim = true;
                    }
                }
            }
        }

        if (!hasDeck && !hasCurb && !hasTrim)
        {
            _bridgeMesh.Mesh = null;
            return;
        }

        var arrayMesh = new ArrayMesh();
        if (hasDeck) { deck.GenerateNormals(); deck.SetMaterial(_deckMat!); deck.Commit(arrayMesh); }
        if (hasCurb) { curb.GenerateNormals(); curb.SetMaterial(_curbMat!); curb.Commit(arrayMesh); }
        if (hasTrim) { trim.GenerateNormals(); trim.SetMaterial(_trimMat!); trim.Commit(arrayMesh); }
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

    private static ImageTexture BuildShoreDistanceTexture(GameMap map)
    {
        var w = map.Width;
        var h = map.Height;
        const float maxDist = 11.0f;
        var dist = new float[w * h];
        for (var cy = 0; cy < h; cy++)
            for (var cx = 0; cx < w; cx++)
            {
                var t = map.TerrainAt(cx, cy);
                dist[cy * w + cx] = (t == Terrain.Land || t == Terrain.Cliff) ? 0f : maxDist;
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

        // Two Gaussian smoothing passes for organic coastal foam curves without corner wedges.
        var cur = dist;
        var nxt = new float[w * h];
        for (var pass = 0; pass < 2; pass++)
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

    /// <summary>Detects elongated straight diagonal bridges via 2D PCA on cell centers and emits
    /// a sleek oriented concrete highway deck (continuous curbs, hazard rails, piers, end ramps,
    /// and dashed yellow centerlines) instead of serrated 1-cell stair-steps.</summary>
    private static bool TryEmitOrientedDiagonalBridge(
        Bridge b, SurfaceTool deck, SurfaceTool curb, SurfaceTool trim)
    {
        var n = b.Cells.Count;
        if (n < 20) return false;

        float mx = 0f, mz = 0f;
        foreach (var c in b.Cells) { mx += c.X + 0.5f; mz += c.Y + 0.5f; }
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
        // Only handle genuinely diagonal spans (axis-aligned bridges already use flush cell quads).
        if (MathF.Abs(ax) < 0.14f || MathF.Abs(az) < 0.14f) return false;

        var px = -az;
        var pz = ax;

        float uMin = float.MaxValue, uMax = float.MinValue;
        float vMin = float.MaxValue, vMax = float.MinValue;
        foreach (var c in b.Cells)
        {
            var dx = (c.X + 0.5f) - mx;
            var dz = (c.Y + 0.5f) - mz;
            var u = dx * ax + dz * az;
            var v = dx * px + dz * pz;
            if (u < uMin) uMin = u;
            if (u > uMax) uMax = u;
            if (v < vMin) vMin = v;
            if (v > vMax) vMax = v;
        }
        var len = (uMax - uMin) + 1.0f;
        var wid = (vMax - vMin) + 0.6f;
        if (len < 10f || wid > 8.5f || len < wid * 1.5f) return false;

        // Verify the cells genuinely fill this oriented rectangle (rules out curved or Y-shaped hubs).
        var fillRatio = n / (len * wid);
        if (fillRatio < 0.62f) return false;

        var origin = new Vector3(mx, 0f, mz);
        var uAxis = new Vector3(ax, 0f, az);
        var vAxis = new Vector3(px, 0f, pz);

        // Extend slightly into land abutments so angled landings sit 100% flush with zero water gap.
        var u0 = uMin - 0.85f;
        var u1 = uMax + 0.85f;
        var v0 = vMin - 0.35f;
        var v1 = vMax + 0.35f;
        var vMid = (v0 + v1) * 0.5f;

        // Main continuous asphalt deck slab.
        AddOrientedBox(deck, origin, uAxis, vAxis, u0, u1, v0, v1, BridgeSlabBottomY, BridgeDeckY);

        // Sloped approach ramps at both ends down to y=0.01.
        AddOrientedRamp(deck, origin, uAxis, vAxis, u0, u0 - 0.75f, v0, v1, BridgeDeckY, 0.01f);
        AddOrientedRamp(deck, origin, uAxis, vAxis, u1, u1 + 0.75f, v0, v1, BridgeDeckY, 0.01f);

        // Continuous side curbs + yellow safety rail strips along both water edges.
        const float curbW = 0.24f;
        AddOrientedBox(curb, origin, uAxis, vAxis, u0, u1, v0, v0 + curbW, BridgeDeckY, BridgeCurbTopY);
        AddOrientedBox(curb, origin, uAxis, vAxis, u0, u1, v1 - curbW, v1, BridgeDeckY, BridgeCurbTopY);
        AddOrientedBox(trim, origin, uAxis, vAxis, u0 + 0.25f, u1 - 0.25f, v0 + 0.05f, v0 + 0.17f, BridgeCurbTopY, BridgeCurbTopY + 0.045f);
        AddOrientedBox(trim, origin, uAxis, vAxis, u0 + 0.25f, u1 - 0.25f, v1 - 0.17f, v1 - 0.05f, BridgeCurbTopY, BridgeCurbTopY + 0.045f);

        // Support piers spaced evenly into the seabed.
        for (var pu = u0 + 4.0f; pu <= u1 - 4.0f; pu += 7.5f)
        {
            AddOrientedBox(curb, origin, uAxis, vAxis, pu - 0.45f, pu + 0.45f, v0 + 0.15f, v0 + 0.85f, BridgePierBottomY, BridgeSlabBottomY);
            AddOrientedBox(curb, origin, uAxis, vAxis, pu - 0.45f, pu + 0.45f, v1 - 0.85f, v1 - 0.15f, BridgePierBottomY, BridgeSlabBottomY);
        }

        // Crisp dashed yellow highway centerline.
        for (var du = u0 + 1.4f; du <= u1 - 2.0f; du += 3.0f)
            AddOrientedBox(trim, origin, uAxis, vAxis, du, du + 1.45f, vMid - 0.08f, vMid + 0.08f, BridgeDeckY + 0.004f, BridgeDeckY + 0.020f);

        return true;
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
        _deckMat ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(0.28f, 0.29f, 0.30f),
            Roughness = 0.88f,
            Metallic = 0.06f,
        };
        _curbMat ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(0.40f, 0.40f, 0.38f),
            Roughness = 0.86f,
            Metallic = 0.10f,
        };
        _trimMat ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(0.60f, 0.52f, 0.28f),
            Roughness = 0.72f,
            Metallic = 0.22f,
        };
    }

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
