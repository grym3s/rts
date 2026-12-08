using System;
using System.Collections.Generic;
using Godot;
using Rts.Sim.World;

namespace Rts.Game.World;

/// <summary>Draws the typed tile map in the Bastion art direction. Reads GameMap + BridgeStore
/// (+ authored map features for roads); no rules, writes nothing to the sim.
/// <list type="bullet">
/// <item>Ground: one plane over (and past) the map with <see cref="TerrainShaders.Ground"/>; a
/// per-cell data texture (shore distance, water depth, cliff proximity, building pads) drives
/// grass, sand, water, foam, roads and pads per pixel.</item>
/// <item>Cliffs: one smooth heightfield ridge (blurred cell mask), rock flanks, grassy crests.</item>
/// <item>Decks: one straight ribbon per standing bridge / causeway along its principal axis.</item>
/// <item>Trees: <see cref="TreeScatter"/> MultiMesh clumps away from bases, roads and shores.</item>
/// </list>
/// The data texture is rebuilt when GameMap.StructureEpoch changes (buildings placed / removed,
/// bridges falling or repaired); decks are rebuilt when a bridge's standing state changes.</summary>
public partial class TerrainBuilder : Node3D
{
    private const float CliffHeight = 0.7f;
    private const int CliffSamples = 3;        // heightfield vertices per cell edge
    private const float CliffBlurCells = 1.15f; // Gaussian sigma that rounds the cell staircase
    private const float DeckHeight = 0.07f;
    private const float DeckSkirt = -0.22f;
    private const int OceanMargin = 260;
    private const float ShoreRange = 6f;
    private const float DepthRange = 24f;

    private GameMap? _map;
    private BridgeStore? _bridges;
    private MeshInstance3D? _deckMesh;
    private ShaderMaterial? _groundMaterial;
    private readonly List<ShaderMaterial> _fogMaterials = new();
    private TreeScatter? _trees;
    private Image? _dataImage;
    private ImageTexture? _dataTexture;
    private byte[] _data = Array.Empty<byte>();
    private float[] _shore = Array.Empty<float>();
    private int _bridgeHash = int.MinValue;
    private int _epoch = int.MinValue;
    private Texture2D? _fogTexture;
    private bool _fogOn;

    /// <summary>Signed shore distance per cell (+land, -water), as last baked. Row-major.</summary>
    public IReadOnlyList<float> ShoreDistance => _shore;

    /// <summary>Build the terrain once at boot. `features` may be empty (no roads, trees still scatter).</summary>
    public void Build(GameMap map, BridgeStore bridges, IReadOnlyList<ScenarioLoader.MapFeature> features)
    {
        Clear();
        _map = map;
        _bridges = bridges;

        var roads = RoadSegments(features);

        // --- ground plane + data texture ---
        _data = new byte[map.Width * map.Height * 4];
        _shore = new float[map.Width * map.Height];
        BakeTerrain();
        BakePads();
        _dataImage = Image.CreateFromData(map.Width, map.Height, false, Image.Format.Rgba8, _data);
        _dataTexture = ImageTexture.CreateFromImage(_dataImage);

        _groundMaterial = FogMaterial(TerrainShaders.Ground);
        _groundMaterial.SetShaderParameter("terrain_data", _dataTexture);
        var roadArray = new Vector4[24];
        var roadCount = Math.Min(roads.Count, roadArray.Length);
        for (var i = 0; i < roadCount; i++) roadArray[i] = roads[i];
        _groundMaterial.SetShaderParameter("roads", roadArray);
        _groundMaterial.SetShaderParameter("road_count", roadCount);
        AddChild(new MeshInstance3D
        {
            Name = "Ground",
            Mesh = new PlaneMesh { Size = new Vector2(map.Width + 2 * OceanMargin, map.Height + 2 * OceanMargin) },
            MaterialOverride = _groundMaterial,
            Position = new Vector3(map.Width * 0.5f, 0f, map.Height * 0.5f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        // --- cliffs ---
        var cliffMaterial = FogMaterial(TerrainShaders.Cliff);
        AddChild(new MeshInstance3D
        {
            Name = "Cliffs",
            Mesh = BuildCliffMesh(map),
            MaterialOverride = cliffMaterial,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        });

        // --- decks ---
        _deckMesh = new MeshInstance3D
        {
            Name = "Decks",
            MaterialOverride = FogMaterial(TerrainShaders.Deck),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
        AddChild(_deckMesh);

        // --- trees ---
        _trees = new TreeScatter { Name = "Trees" };
        AddChild(_trees);
        _trees.Build(map, _shore, _data, roads, features, FogMaterial(TerrainShaders.Tree));

        _bridgeHash = int.MinValue;
        _epoch = map.StructureEpoch;
        UpdateBridges(bridges);
    }

    /// <summary>Per sim tick: rebuild what changed. No allocations when nothing changed.</summary>
    public void UpdateBridges(BridgeStore? bridges)
    {
        if (_map == null || bridges == null) return;
        _bridges = bridges;
        var hash = 17;
        foreach (var b in bridges.Bridges) hash = hash * 31 + (b.Broken ? 1 : 2);
        var bridgesChanged = hash != _bridgeHash;
        var epochChanged = _map.StructureEpoch != _epoch;
        if (!bridgesChanged && !epochChanged) return;
        _epoch = _map.StructureEpoch;
        if (bridgesChanged)
        {
            _bridgeHash = hash;
            BakeTerrain();
            RebuildDecks();
        }
        BakePads();
        _dataImage!.SetData(_map.Width, _map.Height, false, Image.Format.Rgba8, _data);
        _dataTexture!.Update(_dataImage);
        _trees?.HideUnderStructures(_map);
    }

    /// <summary>Feed the fog-of-war texture to the raised geometry (cliffs, decks, trees), which
    /// stands above the fog plane, and to the ground past the map edge. Cheap when unchanged; call every tick.</summary>
    public void BindFog(Texture2D? fogTexture, bool enabled)
    {
        var on = enabled && fogTexture != null;
        if (fogTexture == _fogTexture && on == _fogOn) return;
        _fogTexture = fogTexture;
        _fogOn = on;
        foreach (var m in _fogMaterials)
        {
            m.SetShaderParameter("fog_map", fogTexture is null ? default(Variant) : fogTexture);
            m.SetShaderParameter("fog_on", on);
        }
    }

    private ShaderMaterial FogMaterial(string code)
    {
        var m = new ShaderMaterial { Shader = new Shader { Code = code } };
        m.SetShaderParameter("map_size", new Vector2(_map!.Width, _map.Height));
        _fogMaterials.Add(m);
        return m;
    }

    // ------------------------------------------------------------------ data texture

    /// <summary>Cells drawn as water: open water, bridge cells, and standing causeway cells (a
    /// causeway is land laid over the sea; its deck covers it).</summary>
    private bool ShadesAsWater(int x, int y)
    {
        var t = _map!.TerrainAt(x, y);
        if (t == Terrain.Water || t == Terrain.Bridge) return true;
        if (t == Terrain.Land && _bridges != null)
        {
            var b = _bridges.At(x, y);
            if (b != null && b.Causeway && !b.Broken) return true;
        }
        return false;
    }

    private void BakeTerrain()
    {
        var map = _map!;
        int w = map.Width, h = map.Height, n = w * h;
        var water = new bool[n];
        var cliff = new bool[n];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                water[y * w + x] = ShadesAsWater(x, y);
                cliff[y * w + x] = map.TerrainAt(x, y) == Terrain.Cliff;
            }
        var toWater = Distance(w, h, water, false);
        var toLand = Distance(w, h, water, true);
        var toCliff = Distance(w, h, cliff, false);
        for (var i = 0; i < n; i++)
        {
            var sd = water[i] ? -(toLand[i] - 0.5f) : toWater[i] - 0.5f;
            _shore[i] = sd;
            var o = i * 4;
            _data[o] = ToByte((Mathf.Clamp(sd, -ShoreRange, ShoreRange) + ShoreRange) / (2 * ShoreRange));
            _data[o + 1] = water[i] ? ToByte(Mathf.Min(toLand[i], DepthRange) / DepthRange) : (byte)0;
            _data[o + 2] = ToByte(Mathf.Clamp(1f - toCliff[i] / 2.5f, 0f, 1f));
        }
    }

    private void BakePads()
    {
        var map = _map!;
        for (var y = 0; y < map.Height; y++)
            for (var x = 0; x < map.Width; x++)
                _data[(y * map.Width + x) * 4 + 3] = map.StructureAt(x, y) >= 0 ? (byte)255 : (byte)0;
    }

    private static byte ToByte(float v) => (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);

    /// <summary>Chamfer (1, √2) distance from every cell to the nearest cell where
    /// `mask[i] == !invert` (to the nearest source cell centre). Two raster passes.</summary>
    private static float[] Distance(int w, int h, bool[] mask, bool invert)
    {
        const float Inf = 1e6f;
        const float D = 1.41421356f;
        var d = new float[w * h];
        for (var i = 0; i < d.Length; i++) d[i] = mask[i] != invert ? 0f : Inf;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = y * w + x;
                var v = d[i];
                if (x > 0) v = Math.Min(v, d[i - 1] + 1f);
                if (y > 0)
                {
                    v = Math.Min(v, d[i - w] + 1f);
                    if (x > 0) v = Math.Min(v, d[i - w - 1] + D);
                    if (x < w - 1) v = Math.Min(v, d[i - w + 1] + D);
                }
                d[i] = v;
            }
        for (var y = h - 1; y >= 0; y--)
            for (var x = w - 1; x >= 0; x--)
            {
                var i = y * w + x;
                var v = d[i];
                if (x < w - 1) v = Math.Min(v, d[i + 1] + 1f);
                if (y < h - 1)
                {
                    v = Math.Min(v, d[i + w] + 1f);
                    if (x < w - 1) v = Math.Min(v, d[i + w + 1] + D);
                    if (x > 0) v = Math.Min(v, d[i + w - 1] + D);
                }
                d[i] = v;
            }
        return d;
    }

    // ------------------------------------------------------------------ roads

    /// <summary>Road centrelines (x0, z0, x1, z1) in cells: each base to its natural expansion and
    /// harbour, and every causeway's authored from→to line. The shader clips them to dry land.</summary>
    private static List<Vector4> RoadSegments(IReadOnlyList<ScenarioLoader.MapFeature> features)
    {
        var roads = new List<Vector4>();
        foreach (var main in features)
        {
            if (main.Type != "main" || main.At is not { } m) continue;
            foreach (var f in features)
                if (f.Player == main.Player && f.At is { } p && (f.Type == "natural" || f.Type == "harbour"))
                    roads.Add(new Vector4(m.X, m.Y, p.X, p.Y));
        }
        foreach (var f in features)
            if (f.Type == "causeway" && f.From is { } a && f.To is { } b)
                roads.Add(new Vector4(a.X, a.Y, b.X, b.Y));
        return roads;
    }

    // ------------------------------------------------------------------ cliffs

    /// <summary>Cliff rings as one smooth heightfield: the cliff mask is supersampled
    /// <see cref="CliffSamples"/>× per cell, Gaussian-blurred, and the height is a smoothstep of
    /// the blurred value, so outlines are rounded and the flanks slope instead of stepping per
    /// cell. The 0.5 contour stays on the cell boundary sim passability uses (corners round off).
    /// Built once; cliffs never change.</summary>
    private static ArrayMesh BuildCliffMesh(GameMap map)
    {
        const int S = CliffSamples;
        const int Pad = 3;
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        for (var y = 0; y < map.Height; y++)
            for (var x = 0; x < map.Width; x++)
            {
                if (map.TerrainAt(x, y) != Terrain.Cliff) continue;
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
            }
        if (minX == int.MaxValue) return new ArrayMesh();
        minX -= Pad; minY -= Pad; maxX += Pad; maxY += Pad;
        int nx = (maxX - minX + 1) * S, ny = (maxY - minY + 1) * S;

        // supersampled mask (out of bounds = not cliff, so the map edge gets no wall)
        var field = new float[nx * ny];
        for (var j = 0; j < ny; j++)
            for (var i = 0; i < nx; i++)
            {
                int cx = minX + i / S, cy = minY + j / S;
                field[j * nx + i] = map.InBounds(cx, cy) && map.TerrainAt(cx, cy) == Terrain.Cliff ? 1f : 0f;
            }
        Blur(field, nx, ny, CliffBlurCells * S);

        // heights
        var noise = new FastNoiseLite { Seed = 4127, Frequency = 0.32f, NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex };
        var h = new float[nx * ny];
        for (var j = 0; j < ny; j++)
            for (var i = 0; i < nx; i++)
            {
                var k = j * nx + i;
                var s = SmoothStep(0.15f, 0.85f, field[k]);
                float wx = minX + (i + 0.5f) / S, wz = minY + (j + 0.5f) / S;
                var bump = noise.GetNoise2D(wx, wz) * 0.14f + noise.GetNoise2D(wx * 3.1f, wz * 3.1f) * 0.04f;
                h[k] = s * (CliffHeight + bump * s) - (1f - s) * 0.06f;
            }

        // indexed grid; only quads that rise above the ground plane
        var index = new int[nx * ny];
        Array.Fill(index, -1);
        var verts = new List<Vector3>();
        var norms = new List<Vector3>();
        var tris = new List<int>();
        const float Step = 1f / S;
        int Vert(int i, int j)
        {
            var k = j * nx + i;
            if (index[k] >= 0) return index[k];
            index[k] = verts.Count;
            verts.Add(new Vector3(minX + (i + 0.5f) * Step, h[k], minY + (j + 0.5f) * Step));
            float hl = h[j * nx + Math.Max(i - 1, 0)], hr = h[j * nx + Math.Min(i + 1, nx - 1)];
            float hd = h[Math.Max(j - 1, 0) * nx + i], hu = h[Math.Min(j + 1, ny - 1) * nx + i];
            norms.Add(new Vector3(hl - hr, 2f * Step, hd - hu).Normalized());
            return index[k];
        }
        for (var j = 0; j < ny - 1; j++)
            for (var i = 0; i < nx - 1; i++)
            {
                var k = j * nx + i;
                if (Math.Max(Math.Max(field[k], field[k + 1]), Math.Max(field[k + nx], field[k + nx + 1])) < 0.12f) continue;
                int v00 = Vert(i, j), v10 = Vert(i + 1, j), v11 = Vert(i + 1, j + 1), v01 = Vert(i, j + 1);
                // Godot front faces are clockwise seen from the front (+Y here)
                tris.Add(v00); tris.Add(v10); tris.Add(v11);
                tris.Add(v00); tris.Add(v11); tris.Add(v01);
            }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = norms.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = tris.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    private static float SmoothStep(float a, float b, float x)
    {
        var t = Mathf.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>Separable Gaussian blur in place (sigma in samples, clamped edges).</summary>
    private static void Blur(float[] f, int w, int h, float sigma)
    {
        var r = (int)Mathf.Ceil(sigma * 2.5f);
        var kernel = new float[2 * r + 1];
        float sum = 0;
        for (var i = -r; i <= r; i++) { kernel[i + r] = Mathf.Exp(-0.5f * i * i / (sigma * sigma)); sum += kernel[i + r]; }
        for (var i = 0; i < kernel.Length; i++) kernel[i] /= sum;
        var tmp = new float[f.Length];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                float v = 0;
                for (var k = -r; k <= r; k++) v += kernel[k + r] * f[y * w + Math.Clamp(x + k, 0, w - 1)];
                tmp[y * w + x] = v;
            }
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                float v = 0;
                for (var k = -r; k <= r; k++) v += kernel[k + r] * tmp[Math.Clamp(y + k, 0, h - 1) * w + x];
                f[y * w + x] = v;
            }
    }

    // ------------------------------------------------------------------ decks

    private void RebuildDecks()
    {
        if (_deckMesh == null || _bridges == null) return;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var any = false;
        foreach (var b in _bridges.Bridges)
        {
            if (b.Broken || b.Cells.Count == 0) continue;
            any = true;
            EmitDeck(st, b);
        }
        _deckMesh.Mesh = any ? st.Commit() : null;
    }

    /// <summary>A straight deck along the bridge's principal axis, covering its cells.</summary>
    private static void EmitDeck(SurfaceTool st, Bridge b)
    {
        float mx = 0, mz = 0;
        foreach (var c in b.Cells) { mx += c.X + 0.5f; mz += c.Y + 0.5f; }
        mx /= b.Cells.Count; mz /= b.Cells.Count;
        float sxx = 0, szz = 0, sxz = 0;
        foreach (var c in b.Cells)
        {
            var dx = c.X + 0.5f - mx; var dz = c.Y + 0.5f - mz;
            sxx += dx * dx; szz += dz * dz; sxz += dx * dz;
        }
        var angle = 0.5f * Mathf.Atan2(2 * sxz, sxx - szz);
        var axis = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        var perp = new Vector2(-axis.Y, axis.X);
        float aMin = float.MaxValue, aMax = float.MinValue, half = 0;
        foreach (var c in b.Cells)
        {
            var p = new Vector2(c.X + 0.5f - mx, c.Y + 0.5f - mz);
            var along = p.Dot(axis);
            aMin = Math.Min(aMin, along - 0.5f);
            aMax = Math.Max(aMax, along + 0.5f);
            half = Math.Max(half, Math.Abs(p.Dot(perp)));
        }
        half += 0.5f;
        var centre = new Vector2(mx, mz);
        Vector3 At(float along, float across, float y)
        {
            var p = centre + axis * along + perp * across;
            return new Vector3(p.X, y, p.Y);
        }
        var p00 = At(aMin, -half, DeckHeight); var p01 = At(aMin, half, DeckHeight);
        var p10 = At(aMax, -half, DeckHeight); var p11 = At(aMax, half, DeckHeight);
        var hw = new Vector2(half, 0);
        void V(Vector3 p, float across, float along, Vector2 uv2, Vector3 n)
        {
            st.SetNormal(n);
            st.SetUV(new Vector2(across, along));
            st.SetUV2(uv2);
            st.AddVertex(p);
        }
        // top (front face seen from above: clockwise in X/Z as seen from +Y)
        void Tri(Vector3 a, Vector2 ua, Vector3 bb, Vector2 ub, Vector3 c, Vector2 uc, Vector2 uv2, Vector3 n)
        {
            var faceN = (bb - a).Cross(c - a);
            if (faceN.Dot(n) > 0) { V(a, ua.X, ua.Y, uv2, n); V(c, uc.X, uc.Y, uv2, n); V(bb, ub.X, ub.Y, uv2, n); }
            else { V(a, ua.X, ua.Y, uv2, n); V(bb, ub.X, ub.Y, uv2, n); V(c, uc.X, uc.Y, uv2, n); }
        }
        var u00 = new Vector2(-half, aMin); var u01 = new Vector2(half, aMin);
        var u10 = new Vector2(-half, aMax); var u11 = new Vector2(half, aMax);
        Tri(p00, u00, p10, u10, p11, u11, hw, Vector3.Up);
        Tri(p00, u00, p11, u11, p01, u01, hw, Vector3.Up);
        // skirts on all four sides (dark concrete), reaching below the water line
        var wall = new Vector2(half, 1);
        void Side(Vector3 a, Vector3 bb, Vector2 outward)
        {
            var n = new Vector3(outward.X, 0, outward.Y);
            var a2 = new Vector3(a.X, DeckSkirt, a.Z);
            var b2 = new Vector3(bb.X, DeckSkirt, bb.Z);
            Tri(a, Vector2.Zero, bb, Vector2.Zero, b2, Vector2.Zero, wall, n);
            Tri(a, Vector2.Zero, b2, Vector2.Zero, a2, Vector2.Zero, wall, n);
        }
        Side(p00, p10, -perp);
        Side(p01, p11, perp);
        Side(p00, p01, -axis);
        Side(p10, p11, axis);
    }

    private void Clear()
    {
        foreach (var child in GetChildren()) child.QueueFree();
        _deckMesh = null;
        _trees = null;
        _fogMaterials.Clear();
        _bridgeHash = int.MinValue;
    }
}
