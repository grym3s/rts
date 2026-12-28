using System;
using Godot;
using Rts.Sim.World;
using TokisanGames;

namespace Rts.Game.World;

/// <summary>Renders the map's ground as a high-detail Terrain3D heightfield at 0.5m sub-cell
/// resolution (2x2 vertices per sim cell): playable land stays flush at y=0 for clean building
/// and unit grounding, coastlines slope organically into sandy seabeds, and cliffs rise into
/// sculpted stratified basalt ridges. Uses 4 seamless procedural PBR texture sets (albedo+height,
/// normal+roughness), triplanar cliff projection, dual-scaling, macro variation, and a baked
/// control + color/AO map tuned to the readability luminance ceiling (docs/readability.md).
/// Reads GameMap only; no rules.</summary>
public partial class Terrain3DBuilder : Node3D
{
    private const int Subdiv = 2;                   // 2 vertices per map cell (0.5m spacing)
    private const double VertexSpacing = 1.0 / Subdiv;
    private const float LandHeight = 0.0f;
    private const float CliffBaseHeight = 2.0f;
    private const float CliffPeakBonus = 1.55f;
    private const float ShallowBedHeight = -0.55f;
    private const float DeepBedHeight = -2.40f;

    private const int GroundId = 0;                 // Industrial olive-slate highland turf & soil
    private const int RockId = 1;                   // Stratified dark basalt cliff rock
    private const int SandId = 2;                   // Damp coastal shingle, sand & seabed
    private const int GravelId = 3;                 // Compacted tactical gravel / scorched earth

    private const int TexSize = 256;

    private Terrain3D? _terrain;

    /// <summary>Build the Terrain3D ground from the map. Call once at boot.</summary>
    public void Build(GameMap map)
    {
        Clear();

        _terrain = Terrain3D.Instantiate();
        _terrain.Name = "Terrain3D";
        _terrain.VertexSpacing = VertexSpacing;
        var maxVerts = Math.Max(map.Width, map.Height) * Subdiv + 2;
        _terrain.RegionSize = maxVerts <= 512
            ? Terrain3D.RegionSizeEnum.Size512
            : Terrain3D.RegionSizeEnum.Size1024;
        AddChild(_terrain);

        var material = _terrain.Material ?? Terrain3DMaterial.Instantiate();
        material.WorldBackground = Terrain3DMaterial.WorldBackgroundEnum.None;
        material.TextureFiltering = Terrain3DMaterial.TextureFilteringEnum.LinearAnisotropic;
        material.AutoShaderEnabled = false;
        material.DualScalingEnabled = true;
        material.ProjectionEnabled = true;
        material.MacroVariationEnabled = true;
        material.SetShaderParam("macro_variation1", new Color(0.84f, 0.87f, 0.84f));
        material.SetShaderParam("macro_variation2", new Color(0.91f, 0.88f, 0.83f));
        material.SetShaderParam("macro_variation_slope", 0.35f);
        material.SetShaderParam("noise1_scale", 0.032f);
        material.SetShaderParam("noise2_scale", 0.071f);
        material.SetShaderParam("blend_sharpness", 0.62f);
        material.SetShaderParam("dual_scale_far", 140.0f);
        material.SetShaderParam("dual_scale_near", 55.0f);
        material.SetShaderParam("dual_scale_reduction", 0.35f);
        material.SetShaderParam("projection_threshold", 0.78f);
        _terrain.Material = material;

        var assets = _terrain.Assets ?? Terrain3DAssets.Instantiate();
        assets.SetTextureAsset(GroundId, BuildGroundTexture());
        assets.SetTextureAsset(RockId, BuildRockTexture());
        assets.SetTextureAsset(SandId, BuildSandTexture());
        assets.SetTextureAsset(GravelId, BuildGravelTexture());
        _terrain.Assets = assets;

        var (heightImg, controlImg, colorImg) = BuildTerrainMaps(map);
        var data = _terrain.Data; // node-owned, read-only; non-null once in the tree
        var images = new Godot.Collections.Array { heightImg, controlImg, colorImg };
        data.ImportImages(images, Vector3.Zero, 0.0, 1.0);

        Probe(map, data);
    }

    private static (Image Height, Image Control, Image Color) BuildTerrainMaps(GameMap map)
    {
        var w = map.Width;
        var h = map.Height;
        var vw = w * Subdiv + 1;
        var vh = h * Subdiv + 1;

        // Precompute cell distance fields for organic coastal slopes, cliff ridges, and transitions.
        var distToWater = ComputeDistanceField(map, t => t == Terrain.Water || t == Terrain.Bridge, 10);
        var distToLand = ComputeDistanceField(map, t => t == Terrain.Land, 10);
        var distToCliff = ComputeDistanceField(map, t => t == Terrain.Cliff, 8);
        var distToNonCliff = ComputeDistanceField(map, t => t != Terrain.Cliff, 8);
        var distToOre = ComputeResourceDistanceField(map, 6);

        var rawHeights = new float[vw * vh];
        var vertexKind = new byte[vw * vh]; // 0 = water/bed, 1 = land (flush 0), 2 = cliff
        for (var vy = 0; vy < vh; vy++)
        {
            var wy = vy * (float)VertexSpacing;
            for (var vx = 0; vx < vw; vx++)
            {
                var wx = vx * (float)VertexSpacing;
                var kind = ClassifyVertex(map, vx, vy);
                vertexKind[vy * vw + vx] = kind;
                rawHeights[vy * vw + vx] = EvaluateVertexHeight(map, kind, wx, wy,
                    distToLand, distToNonCliff);
            }
        }

        // Smooth ONLY non-land vertices (cliffs and water seabeds) while keeping every vertex
        // touching a playable Land cell strictly flush at y=0.0 so islands never shift or shrink
        // away from bridge landings.
        var heights = new float[vw * vh];
        Array.Copy(rawHeights, heights, rawHeights.Length);
        for (var pass = 0; pass < 2; pass++)
        {
            var src = pass == 0 ? rawHeights : heights;
            var dst = new float[vw * vh];
            Array.Copy(src, dst, src.Length);
            for (var vy = 1; vy < vh - 1; vy++)
            {
                for (var vx = 1; vx < vw - 1; vx++)
                {
                    var idx = vy * vw + vx;
                    var kind = vertexKind[idx];
                    if (kind == 1)
                    {
                        dst[idx] = LandHeight;
                        continue;
                    }
                    var sum = src[idx] * 4f
                            + src[idx - 1] + src[idx + 1]
                            + src[idx - vw] + src[idx + vw]
                            + 0.5f * (src[idx - vw - 1] + src[idx - vw + 1]
                                    + src[idx + vw - 1] + src[idx + vw + 1]);
                    var blurred = sum / 10f;
                    if (kind == 2) blurred = MathF.Max(blurred, CliffBaseHeight);
                    else blurred = MathF.Min(blurred, -0.22f);
                    dst[idx] = blurred;
                }
            }
            heights = dst;
        }

        // Write Height (Rf), Control (Rf bitfield), and Color (Rgba8 macro tint + roughness) images.
        var heightImg = Image.CreateEmpty(vw, vh, false, Image.Format.Rf);
        var controlImg = Image.CreateEmpty(vw, vh, false, Image.Format.Rf);
        var colorImg = Image.CreateEmpty(vw, vh, false, Image.Format.Rgba8);

        var heightBytes = new byte[vw * vh * 4];
        var controlBytes = new byte[vw * vh * 4];
        var colorBytes = new byte[vw * vh * 4];

        for (var vy = 0; vy < vh; vy++)
        {
            var wy = vy * (float)VertexSpacing;
            var cy = Math.Clamp((int)MathF.Floor(wy), 0, h - 1);
            for (var vx = 0; vx < vw; vx++)
            {
                var wx = vx * (float)VertexSpacing;
                var cx = Math.Clamp((int)MathF.Floor(wx), 0, w - 1);
                var idx = vy * vw + vx;
                var y = heights[idx];
                var kind = vertexKind[idx];
                var terrain = kind == 2 ? Terrain.Cliff : kind == 1 ? Terrain.Land : Terrain.Water;

                // Compute approximate slope from finite differences in heightfield.
                var hL = heights[vy * vw + Math.Max(0, vx - 1)];
                var hR = heights[vy * vw + Math.Min(vw - 1, vx + 1)];
                var hU = heights[Math.Max(0, vy - 1) * vw + vx];
                var hD = heights[Math.Min(vh - 1, vy + 1) * vw + vx];
                var grad = MathF.Sqrt((hR - hL) * (hR - hL) + (hD - hU) * (hD - hU)) / (2f * (float)VertexSpacing);

                var dWater = SampleField(distToWater, w, h, wx, wy);
                var dCliff = SampleField(distToCliff, w, h, wx, wy);
                var dOre = SampleField(distToOre, w, h, wx, wy);
                var macroA = WorldFbm(wx * 0.045f, wy * 0.045f, 3, 17);
                var macroB = WorldFbm(wx * 0.13f, wy * 0.13f, 2, 73);

                // Splat channel selection (base + overlay + blend 0..255).
                int baseId;
                int overId;
                float blend;

                if (terrain == Terrain.Cliff || grad > 0.55f || y > 0.65f)
                {
                    baseId = RockId;
                    overId = GravelId;
                    blend = Math.Clamp((0.45f - grad) * 0.8f + macroB * 0.25f, 0f, 0.42f);
                }
                else if (terrain == Terrain.Water || terrain == Terrain.Bridge || y < -0.04f)
                {
                    baseId = SandId;
                    overId = RockId;
                    blend = Math.Clamp((macroA - 0.35f) * 0.65f, 0f, 0.45f);
                }
                else if (dWater < 2.2f)
                {
                    // Coastal beach / shingle collar fading naturally into highland ground.
                    baseId = SandId;
                    overId = GroundId;
                    blend = Smoothstep(0.6f, 2.2f, dWater + (macroB - 0.5f) * 0.6f);
                }
                else if (dCliff < 1.8f)
                {
                    // Talus gravel apron around cliff bases.
                    baseId = GravelId;
                    overId = GroundId;
                    blend = Smoothstep(0.5f, 1.8f, dCliff + (macroB - 0.5f) * 0.45f);
                }
                else
                {
                    // Playable interior: dark olive-slate turf blended with compacted industrial gravel
                    // around ore fields and organic tactical dirt patches.
                    baseId = GroundId;
                    overId = GravelId;
                    var oreWear = 1f - Smoothstep(0.8f, 3.6f, dOre);
                    var patchWear = Smoothstep(0.46f, 0.78f, macroA * 0.72f + macroB * 0.28f);
                    blend = Math.Clamp(MathF.Max(oreWear * 0.88f, patchWear * 0.75f), 0f, 0.92f);
                }

                var packedControl = PackControl(baseId, overId, (int)MathF.Round(Math.Clamp(blend, 0f, 1f) * 255f));
                Buffer.BlockCopy(BitConverter.GetBytes(y), 0, heightBytes, idx * 4, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(packedControl), 0, controlBytes, idx * 4, 4);

                // Macro ColorMap: RGB modulates texture albedo (1.0 = neutral), A modulates roughness (0.5 = neutral).
                var tintR = 0.92f + (macroA - 0.5f) * 0.18f;
                var tintG = 0.94f + (macroA - 0.5f) * 0.16f;
                var tintB = 0.92f + (macroB - 0.5f) * 0.14f;
                var roughMod = 0.54f;

                if (terrain == Terrain.Water || terrain == Terrain.Bridge || y < -0.02f)
                {
                    // Wet darkened seabed so shallow water reads rich and deep water falls off cleanly.
                    var depthT = Math.Clamp((-y) / 2.2f, 0f, 1f);
                    var wet = Lerp(0.68f, 0.36f, depthT);
                    tintR = wet * 0.92f;
                    tintG = wet * 0.98f;
                    tintB = wet * 1.05f;
                    roughMod = 0.18f;
                }
                else if (dWater < 1.6f)
                {
                    // Damp waterline fringe right above sea level.
                    var damp = 1f - Smoothstep(0.35f, 1.6f, dWater);
                    tintR *= Lerp(1f, 0.68f, damp);
                    tintG *= Lerp(1f, 0.70f, damp);
                    tintB *= Lerp(1f, 0.72f, damp);
                    roughMod = Lerp(0.55f, 0.22f, damp);
                }
                else if (terrain == Terrain.Cliff)
                {
                    // Stratified basalt shading: darker crevices near cliff base, lighter weathered ridges.
                    var strata = 0.88f + 0.12f * MathF.Sin(y * 5.2f + macroB * 3.0f);
                    var ridge = Smoothstep(CliffBaseHeight, CliffBaseHeight + CliffPeakBonus, y);
                    var rockShade = strata * Lerp(0.76f, 1.04f, ridge);
                    tintR = rockShade * 0.96f;
                    tintG = rockShade * 0.97f;
                    tintB = rockShade * 1.02f;
                    roughMod = 0.78f;
                }
                else
                {
                    // Contact AO shadow right beside cliff walls + subtle warm mineral soil near ore veins.
                    if (dCliff < 2.2f)
                    {
                        var ao = 1f - Smoothstep(0.4f, 2.2f, dCliff);
                        tintR *= Lerp(1f, 0.72f, ao);
                        tintG *= Lerp(1f, 0.73f, ao);
                        tintB *= Lerp(1f, 0.76f, ao);
                    }
                    if (dOre < 3.0f)
                    {
                        var stain = 1f - Smoothstep(0.5f, 3.0f, dOre);
                        tintR *= Lerp(1f, 0.84f, stain);
                        tintG *= Lerp(1f, 0.80f, stain);
                        tintB *= Lerp(1f, 0.70f, stain);
                    }
                }

                var cBase = idx * 4;
                colorBytes[cBase + 0] = ToByte(tintR);
                colorBytes[cBase + 1] = ToByte(tintG);
                colorBytes[cBase + 2] = ToByte(tintB);
                colorBytes[cBase + 3] = ToByte(roughMod);
            }
        }

        heightImg.SetData(vw, vh, false, Image.Format.Rf, heightBytes);
        controlImg.SetData(vw, vh, false, Image.Format.Rf, controlBytes);
        colorImg.SetData(vw, vh, false, Image.Format.Rgba8, colorBytes);
        return (heightImg, controlImg, colorImg);
    }

    /// <summary>Symmetrically classifies a sub-cell vertex by inspecting every cell it touches.
    /// Interior cell vertices (odd vx/vy) take that cell's terrain; shared boundary vertices (even
    /// vx or vy) preserve Cliff > Land > Water so land footprints never shift or shrink by half a
    /// cell relative to bridges and units.</summary>
    private static byte ClassifyVertex(GameMap map, int vx, int vy)
    {
        var cxMin = (vx & 1) == 0 ? Math.Max(0, vx / Subdiv - 1) : Math.Min(map.Width - 1, vx / Subdiv);
        var cxMax = (vx & 1) == 0 ? Math.Min(map.Width - 1, vx / Subdiv) : cxMin;
        var cyMin = (vy & 1) == 0 ? Math.Max(0, vy / Subdiv - 1) : Math.Min(map.Height - 1, vy / Subdiv);
        var cyMax = (vy & 1) == 0 ? Math.Min(map.Height - 1, vy / Subdiv) : cyMin;

        var hasLand = false;
        var hasCliff = false;
        for (var cy = cyMin; cy <= cyMax; cy++)
            for (var cx = cxMin; cx <= cxMax; cx++)
            {
                var t = map.TerrainAt(cx, cy);
                if (t == Terrain.Cliff) hasCliff = true;
                else if (t == Terrain.Land) hasLand = true;
            }
        if (hasCliff) return 2;
        if (hasLand) return 1;
        return 0;
    }

    private static float EvaluateVertexHeight(
        GameMap map, byte kind, float wx, float wy,
        float[] distToLand, float[] distToNonCliff)
    {
        if (kind == 1)
            return LandHeight;

        if (kind == 2)
        {
            var inward = SampleField(distToNonCliff, map.Width, map.Height, wx, wy);
            var ridgeNoise = WorldFbm(wx * 0.22f, wy * 0.22f, 3, 101);
            var detail = WorldFbm(wx * 0.55f, wy * 0.55f, 2, 211);
            var rise = Smoothstep(0.2f, 2.8f, inward);
            var crag = MathF.Abs(ridgeNoise - 0.5f) * 2.0f;
            return CliffBaseHeight + rise * CliffPeakBonus * (0.45f + 0.55f * (1f - crag)) + (detail - 0.5f) * 0.28f;
        }

        // Water & Bridge cells: smooth sloping seabed so depth-tinted water reveals shorelines naturally.
        var fromLand = SampleField(distToLand, map.Width, map.Height, wx, wy);
        var bedNoise = (WorldFbm(wx * 0.12f, wy * 0.12f, 2, 59) - 0.5f) * 0.22f;
        var deepT = Smoothstep(0.4f, 6.0f, fromLand);
        return Lerp(ShallowBedHeight, DeepBedHeight, deepT) + bedNoise;
    }

    /// <summary>Packs Terrain3D control map bits matching Terrain3D's native shader macros:
    /// bits 27..31 = base ID, bits 22..26 = overlay ID, bits 14..21 = blend (0..255).</summary>
    private static float PackControl(int baseId, int overlayId, int blend)
    {
        uint packed = (((uint)baseId & 0x1Fu) << 27)
                    | (((uint)overlayId & 0x1Fu) << 22)
                    | (((uint)blend & 0xFFu) << 14);
        return BitConverter.UInt32BitsToSingle(packed);
    }

    // --- Procedural seamless 256x256 PBR texture generation (Albedo+Height, Normal+Roughness) ---

    private static Terrain3DTextureAsset BuildGroundTexture()
    {
        // Industrial coastal highland earth: muted dark olive-slate turf + fine gravel & dry grass tufts.
        // Linear luminance stays strictly in the 0.18-0.28 readability band.
        return BuildProceduralAsset(
            name: "HighlandGround",
            uvScale: 0.085,
            detileRot: 0.35,
            detileShift: 0.25,
            normalDepth: 1.15,
            aoStrength: 0.65,
            roughnessMod: 0.12,
            generator: (x, y) =>
            {
                var macro = TileFbm(x, y, 4, 4, 11);
                var turf = TileFbm(x, y, 16, 4, 29);
                var grit = TileFbm(x, y, 64, 2, 47);
                var tuft = Smoothstep(0.52f, 0.80f, turf);
                var h = Math.Clamp(0.45f * macro + 0.35f * turf + 0.20f * grit, 0f, 1f);

                // Industrial olive-slate highland soil + muted tactical moss/turf tufts.
                // sRGB 0.34-0.46 (~0.10-0.18 linear), keeping clear separation under units (>=0.42 linear).
                var soilR = 0.37f; var soilG = 0.38f; var soilB = 0.34f;
                var grassR = 0.31f; var grassG = 0.42f; var grassB = 0.32f;
                var speck = (grit - 0.5f) * 0.11f;
                var r = Lerp(soilR, grassR, tuft) + speck;
                var g = Lerp(soilG, grassG, tuft) + speck;
                var b = Lerp(soilB, grassB, tuft) + speck * 0.9f;
                var rough = Math.Clamp(0.88f + (1f - tuft) * 0.06f - (grit - 0.5f) * 0.06f, 0.78f, 0.97f);
                return (r, g, b, h, rough);
            },
            normalStrength: 2.6f);
    }

    private static Terrain3DTextureAsset BuildRockTexture()
    {
        // Stratified weathered basalt cliff rock with fractured cracks and matte stone roughness.
        return BuildProceduralAsset(
            name: "BasaltCliff",
            uvScale: 0.075,
            detileRot: 0.12,
            detileShift: 0.18,
            normalDepth: 1.35,
            aoStrength: 0.75,
            roughnessMod: 0.22,
            generator: (x, y) =>
            {
                var warp = TileFbm(x, y, 8, 3, 131);
                var strataCoord = (y / (float)TexSize) * 14f + warp * 2.2f;
                var strata = 0.5f + 0.5f * MathF.Sin(strataCoord * MathF.Tau);
                var crag = 1f - MathF.Abs(TileFbm(x, y, 16, 4, 157) - 0.5f) * 2f;
                var crack = Smoothstep(0.72f, 0.96f, crag);
                var fine = TileFbm(x, y, 64, 2, 193);
                var h = Math.Clamp(0.45f * strata + 0.35f * (1f - crack) + 0.20f * fine, 0f, 1f);

                // Weathered charcoal-slate basalt with subtle warm mineral ochre in seams.
                var shade = Lerp(0.28f, 0.49f, h);
                var r = shade * 1.01f + crack * 0.03f;
                var g = shade * 0.99f + crack * 0.015f;
                var b = shade * 1.01f - crack * 0.02f;
                var rough = Math.Clamp(0.86f + crack * 0.10f - (fine - 0.5f) * 0.06f, 0.80f, 0.98f);
                return (r, g, b, h, rough);
            },
            normalStrength: 3.8f);
    }

    private static Terrain3DTextureAsset BuildSandTexture()
    {
        // Damp coastal shingle, weathered beach sand, and wave-rippled seabed sediment.
        return BuildProceduralAsset(
            name: "CoastalShingle",
            uvScale: 0.10,
            detileRot: 0.40,
            detileShift: 0.30,
            normalDepth: 1.00,
            aoStrength: 0.45,
            roughnessMod: 0.04,
            generator: (x, y) =>
            {
                var drift = TileFbm(x, y, 8, 3, 223);
                var ripple = 0.5f + 0.5f * MathF.Sin(((x + y * 0.35f) / (float)TexSize) * 18f * MathF.Tau + drift * 2.8f);
                var pebbles = TileFbm(x, y, 32, 3, 251);
                var grain = TileFbm(x, y, 64, 2, 277);
                var h = Math.Clamp(0.32f * ripple + 0.38f * pebbles + 0.30f * grain, 0f, 1f);

                var baseShade = Lerp(0.42f, 0.55f, h);
                var r = baseShade * 1.05f;
                var g = baseShade * 1.00f;
                var b = baseShade * 0.88f;
                var rough = Math.Clamp(0.76f + (pebbles - 0.5f) * 0.14f, 0.62f, 0.92f);
                return (r, g, b, h, rough);
            },
            normalStrength: 2.0f);
    }

    private static Terrain3DTextureAsset BuildGravelTexture()
    {
        // Compacted tactical gravel, industrial dirt, and worn ground around bases and ore veins.
        return BuildProceduralAsset(
            name: "IndustrialEarth",
            uvScale: 0.095,
            detileRot: 0.25,
            detileShift: 0.25,
            normalDepth: 1.20,
            aoStrength: 0.65,
            roughnessMod: 0.14,
            generator: (x, y) =>
            {
                var patch = TileFbm(x, y, 8, 3, 307);
                var stones = TileFbm(x, y, 32, 3, 331);
                var dust = TileFbm(x, y, 64, 2, 353);
                var h = Math.Clamp(0.30f * patch + 0.45f * stones + 0.25f * dust, 0f, 1f);

                var shade = Lerp(0.34f, 0.47f, h);
                var r = shade * 1.04f;
                var g = shade * 1.00f;
                var b = shade * 0.94f;
                var rough = Math.Clamp(0.88f - (stones - 0.5f) * 0.10f, 0.76f, 0.97f);
                return (r, g, b, h, rough);
            },
            normalStrength: 2.8f);
    }

    private static Terrain3DTextureAsset BuildProceduralAsset(
        string name, double uvScale, double detileRot, double detileShift,
        double normalDepth, double aoStrength, double roughnessMod,
        Func<int, int, (float R, float G, float B, float H, float Rough)> generator,
        float normalStrength)
    {
        var albedoBytes = new byte[TexSize * TexSize * 4];
        var normalBytes = new byte[TexSize * TexSize * 4];
        var heightField = new float[TexSize * TexSize];
        var roughField = new float[TexSize * TexSize];

        for (var y = 0; y < TexSize; y++)
            for (var x = 0; x < TexSize; x++)
            {
                var (r, g, b, h, rough) = generator(x, y);
                var i = y * TexSize + x;
                heightField[i] = h;
                roughField[i] = rough;
                albedoBytes[i * 4 + 0] = ToByte(r);
                albedoBytes[i * 4 + 1] = ToByte(g);
                albedoBytes[i * 4 + 2] = ToByte(b);
                albedoBytes[i * 4 + 3] = ToByte(h);
            }

        // Compute tangent-space normal map + pack roughness in alpha (Terrain3D convention).
        for (var y = 0; y < TexSize; y++)
        {
            var ym = (y - 1 + TexSize) & (TexSize - 1);
            var yp = (y + 1) & (TexSize - 1);
            for (var x = 0; x < TexSize; x++)
            {
                var xm = (x - 1 + TexSize) & (TexSize - 1);
                var xp = (x + 1) & (TexSize - 1);
                var dx = (heightField[y * TexSize + xp] - heightField[y * TexSize + xm]) * normalStrength;
                var dy = (heightField[yp * TexSize + x] - heightField[ym * TexSize + x]) * normalStrength;
                var nx = -dx;
                var ny = -dy;
                var nz = 1.0f;
                var invLen = 1.0f / MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                var i = y * TexSize + x;
                normalBytes[i * 4 + 0] = ToByte(nx * invLen * 0.5f + 0.5f);
                normalBytes[i * 4 + 1] = ToByte(ny * invLen * 0.5f + 0.5f);
                normalBytes[i * 4 + 2] = ToByte(nz * invLen * 0.5f + 0.5f);
                normalBytes[i * 4 + 3] = ToByte(roughField[i]);
            }
        }

        var albedoImg = Image.CreateFromData(TexSize, TexSize, false, Image.Format.Rgba8, albedoBytes);
        albedoImg.GenerateMipmaps();
        var normalImg = Image.CreateFromData(TexSize, TexSize, false, Image.Format.Rgba8, normalBytes);
        normalImg.GenerateMipmaps();

        var ta = Terrain3DTextureAsset.Instantiate();
        ta.Name = name;
        ta.AlbedoTexture = ImageTexture.CreateFromImage(albedoImg);
        ta.NormalTexture = ImageTexture.CreateFromImage(normalImg);
        ta.UvScale = uvScale;
        ta.DetilingRotation = detileRot;
        ta.DetilingShift = detileShift;
        ta.NormalDepth = normalDepth;
        ta.AoStrength = aoStrength;
        ta.Roughness = roughnessMod;
        return ta;
    }

    // --- Fast distance fields (Chamfer 2-pass) & deterministic noise ---

    private static float[] ComputeDistanceField(GameMap map, Func<Terrain, bool> match, float cap)
    {
        var w = map.Width;
        var h = map.Height;
        var dist = new float[w * h];
        for (var cy = 0; cy < h; cy++)
            for (var cx = 0; cx < w; cx++)
                dist[cy * w + cx] = match(map.TerrainAt(cx, cy)) ? 0f : cap;
        PropagateDistance(dist, w, h);
        return dist;
    }

    private static float[] ComputeResourceDistanceField(GameMap map, float cap)
    {
        var w = map.Width;
        var h = map.Height;
        var dist = new float[w * h];
        for (var cy = 0; cy < h; cy++)
            for (var cx = 0; cx < w; cx++)
                dist[cy * w + cx] = map.IsResource(cx, cy) ? 0f : cap;
        PropagateDistance(dist, w, h);
        return dist;
    }

    private static void PropagateDistance(float[] dist, int w, int h)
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

    private static float SampleField(float[] field, int w, int h, float wx, float wy)
    {
        var fx = Math.Clamp(wx - 0.5f, 0f, w - 1.001f);
        var fy = Math.Clamp(wy - 0.5f, 0f, h - 1.001f);
        var x0 = (int)fx;
        var y0 = (int)fy;
        var x1 = Math.Min(x0 + 1, w - 1);
        var y1 = Math.Min(y0 + 1, h - 1);
        var tx = fx - x0;
        var ty = fy - y0;
        var a = Lerp(field[y0 * w + x0], field[y0 * w + x1], tx);
        var b = Lerp(field[y1 * w + x0], field[y1 * w + x1], tx);
        return Lerp(a, b, ty);
    }

    private static float TileFbm(int px, int py, int basePeriod, int octaves, int seed)
    {
        var sum = 0f;
        var amp = 0.5f;
        var norm = 0f;
        var period = basePeriod;
        for (var o = 0; o < octaves; o++)
        {
            var u = px * (float)period / TexSize;
            var v = py * (float)period / TexSize;
            sum += amp * PeriodicValueNoise(u, v, period, seed + o * 97);
            norm += amp;
            amp *= 0.5f;
            period <<= 1;
        }
        return sum / norm;
    }

    private static float PeriodicValueNoise(float u, float v, int period, int seed)
    {
        var x0 = (int)MathF.Floor(u);
        var y0 = (int)MathF.Floor(v);
        var fx = u - x0;
        var fy = v - y0;
        fx = fx * fx * (3f - 2f * fx);
        fy = fy * fy * (3f - 2f * fy);
        var mask = period - 1;
        var ix0 = x0 & mask;
        var ix1 = (x0 + 1) & mask;
        var iy0 = y0 & mask;
        var iy1 = (y0 + 1) & mask;
        var a = Lerp(Hash01(ix0, iy0, seed), Hash01(ix1, iy0, seed), fx);
        var b = Lerp(Hash01(ix0, iy1, seed), Hash01(ix1, iy1, seed), fx);
        return Lerp(a, b, fy);
    }

    private static float WorldFbm(float x, float y, int octaves, int seed)
    {
        var sum = 0f;
        var amp = 0.5f;
        var norm = 0f;
        var freq = 1f;
        for (var o = 0; o < octaves; o++)
        {
            sum += amp * ValueNoise(x * freq, y * freq, seed + o * 61);
            norm += amp;
            amp *= 0.5f;
            freq *= 2.02f;
        }
        return sum / norm;
    }

    private static float ValueNoise(float x, float y, int seed)
    {
        var x0 = (int)MathF.Floor(x);
        var y0 = (int)MathF.Floor(y);
        var fx = x - x0;
        var fy = y - y0;
        fx = fx * fx * (3f - 2f * fx);
        fy = fy * fy * (3f - 2f * fy);
        var a = Lerp(Hash01(x0, y0, seed), Hash01(x0 + 1, y0, seed), fx);
        var b = Lerp(Hash01(x0, y0 + 1, seed), Hash01(x0 + 1, y0 + 1, seed), fx);
        return Lerp(a, b, fy);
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

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static float Smoothstep(float edge0, float edge1, float x)
    {
        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

    /// <summary>Headless alignment check: sample a cell of each terrain type and confirm the
    /// heightfield landed at the right world position. Prints T3D_PROBE lines for CI.</summary>
    private static void Probe(GameMap map, Terrain3DData data)
    {
        (Terrain type, string label)[] wanted =
        {
            (Terrain.Land, "land"), (Terrain.Cliff, "cliff"), (Terrain.Water, "water"),
        };
        foreach (var (type, label) in wanted)
        {
            var found = false;
            for (var cy = 0; cy < map.Height && !found; cy++)
                for (var cx = 0; cx < map.Width && !found; cx++)
                    if (map.TerrainAt(cx, cy) == type)
                    {
                        var h = data.GetHeight(new Vector3(cx + 0.5f, 0, cy + 0.5f));
                        GD.Print($"T3D_PROBE {label} cell=({cx},{cy}) height={h:F2}");
                        found = true;
                    }
            if (!found) GD.Print($"T3D_PROBE {label} cell=none (no such tile)");
        }
    }

    private void Clear()
    {
        foreach (var child in GetChildren()) child.QueueFree();
        _terrain = null;
    }
}
