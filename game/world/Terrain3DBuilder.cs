using System;
using System.Collections.Generic;
using Godot;
using Rts.Sim.World;
using TokisanGames;

namespace Rts.Game.World;

/// <summary>Renders the map's ground as a high-detail Terrain3D heightfield at 0.5m sub-cell
/// resolution (2x2 vertices per sim cell): playable interior land stays flush at y=0 for clean
/// building and unit grounding, open coastlines slope smoothly into warm sandy beaches and
/// shallow seabeds (without blocky stair-steps), bridge abutments stay razor-flush, and cliffs
/// rise into terraced sculpted rock formations. Uses 4 seamless 512x512 procedural PBR texture
/// sets (CoastalMeadow, StratifiedRock, CoastalSand, TacticalRoad), triplanar cliff projection,
/// dual-scaling, macro biome tinting, and automatic tactical dirt-road painting from bridge
/// landings to island hubs and ore fields. Reads GameMap only; no rules.</summary>
public partial class Terrain3DBuilder : Node3D
{
    private const int Subdiv = 3;                   // 3 vertices per map cell (~0.333m spacing) for silky curves
    private const double VertexSpacing = 1.0 / Subdiv;
    private const float LandHeight = 0.0f;
    private const float CliffMaxHeight = 3.85f;
    private const float ShallowBedHeight = -0.42f;
    private const float DeepBedHeight = -2.35f;

    private const int GroundId = 0;                 // Sunlit coastal highland grass & meadow
    private const int RockId = 1;                   // Stratified coastal cliff rock
    private const int SandId = 2;                   // Warm golden coastal beach sand & shingle
    private const int RoadId = 3;                   // Compacted tactical dirt road & gravel

    private const int TexSize = 512;

    private Terrain3D? _terrain;

    /// <summary>Build the Terrain3D ground from the map. Call once at boot.</summary>
    public void Build(GameMap map, IReadOnlyList<Vector2>? landmarkCenters = null)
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
        // Subtle warm/cool daylight macro breakup without darkening the terrain below readability band.
        material.SetShaderParam("macro_variation1", new Color(0.95f, 0.97f, 0.93f));
        material.SetShaderParam("macro_variation2", new Color(1.02f, 0.99f, 0.94f));
        material.SetShaderParam("macro_variation_slope", 0.30f);
        material.SetShaderParam("noise1_scale", 0.026f);
        material.SetShaderParam("noise2_scale", 0.064f);
        material.SetShaderParam("blend_sharpness", 0.68f);
        material.SetShaderParam("dual_scale_far", 130.0f);
        material.SetShaderParam("dual_scale_near", 48.0f);
        material.SetShaderParam("dual_scale_reduction", 0.32f);
        material.SetShaderParam("projection_threshold", 0.72f);
        _terrain.Material = material;

        var assets = _terrain.Assets ?? Terrain3DAssets.Instantiate();
        assets.SetTextureAsset(GroundId, BuildGrassTexture());
        assets.SetTextureAsset(RockId, BuildRockTexture());
        assets.SetTextureAsset(SandId, BuildSandTexture());
        assets.SetTextureAsset(RoadId, BuildRoadTexture());
        _terrain.Assets = assets;

        var (heightImg, controlImg, colorImg) = BuildTerrainMaps(map, landmarkCenters);
        var data = _terrain.Data;
        var images = new Godot.Collections.Array { heightImg, controlImg, colorImg };
        data.ImportImages(images, Vector3.Zero, 0.0, 1.0);

        Probe(map, data);
    }

    private static (Image Height, Image Control, Image Color) BuildTerrainMaps(
        GameMap map, IReadOnlyList<Vector2>? landmarkCenters)
    {
        var w = map.Width;
        var h = map.Height;
        var vw = w * Subdiv + 1;
        var vh = h * Subdiv + 1;

        // Cell distance fields for organic beaches, cliffs, roads, and bridge abutments.
        var distToWater = ComputeDistanceField(map, t => t == Terrain.Water || t == Terrain.Bridge, 14);
        var distToLand = ComputeDistanceField(map, t => t == Terrain.Land, 14);
        var distToCliff = ComputeDistanceField(map, t => t == Terrain.Cliff, 10);
        var distToNonCliff = ComputeDistanceField(map, t => t != Terrain.Cliff, 10);
        var distToBridge = ComputeDistanceField(map, t => t == Terrain.Bridge, 10);
        var distToOre = ComputeResourceDistanceField(map, 10);
        var distToRoad = ComputeRoadDistanceField(map, distToWater, distToCliff, landmarkCenters);

        // Build smooth sub-cell occupancy fields so coastlines and cliff bases curve organically
        // instead of showing jagged 1-cell Minecraft stair-steps.
        var landOcc = new float[vw * vh];
        var cliffOcc = new float[vw * vh];
        var vertexKind = new byte[vw * vh]; // 0 = water, 1 = land, 2 = cliff
        for (var vy = 0; vy < vh; vy++)
        {
            for (var vx = 0; vx < vw; vx++)
            {
                var idx = vy * vw + vx;
                var kind = ClassifyVertex(map, vx, vy);
                vertexKind[idx] = kind;
                landOcc[idx] = kind >= 1 ? 1f : 0f;
                cliffOcc[idx] = kind == 2 ? 1f : 0f;
            }
        }

        // Smooth shoreline & cliff silhouettes on the 0.333m sub-cell grid (8/6 passes for silky organic curves).
        var smoothLand = SmoothField(landOcc, vw, vh, 8);
        var smoothCliff = SmoothField(cliffOcc, vw, vh, 6);

        var heights = new float[vw * vh];
        for (var vy = 0; vy < vh; vy++)
        {
            var wy = vy * (float)VertexSpacing;
            for (var vx = 0; vx < vw; vx++)
            {
                var wx = vx * (float)VertexSpacing;
                var idx = vy * vw + vx;
                var kind = vertexKind[idx];
                var dBridge = SampleField(distToBridge, w, h, wx, wy);
                var dLand = SampleField(distToLand, w, h, wx, wy);
                var dNonCliff = SampleField(distToNonCliff, w, h, wx, wy);
                var sLand = smoothLand[idx];
                var sCliff = smoothCliff[idx];

                // Near bridges: keep exact hard land abutment at y=0.0 so concrete bridges meet land
                // cleanly with zero water gaps or lip clipping.
                if (dBridge < 2.4f && kind == 1)
                {
                    heights[idx] = LandHeight;
                    continue;
                }

                // Smooth organic cliff mesas: keep true Land cell interiors strictly at y=0.0 while
                // sculpting Cliff vertices (and shared cliff borders) into terraced natural rock crags.
                if (kind == 2)
                {
                    var cliffNoise = WorldFbm(wx * 0.20f, wy * 0.20f, 3, 101);
                    var cragDetail = WorldFbm(wx * 0.52f, wy * 0.52f, 2, 211);
                    var cliffShape = Smoothstep(0.18f, 0.78f, sCliff + (cliffNoise - 0.5f) * 0.14f);
                    var inward = Smoothstep(0.0f, 3.0f, dNonCliff);
                    var rawH = 0.65f + cliffShape * (1.55f + inward * (CliffMaxHeight - 2.20f));
                    var terraced = rawH + MathF.Sin(rawH * 2.8f) * 0.14f;
                    var ridge = (1f - MathF.Abs(cliffNoise - 0.5f) * 2f) * 0.62f * inward;
                    var hVal = terraced + ridge + (cragDetail - 0.5f) * 0.22f;
                    if (dNonCliff >= 0.5f)
                        hVal = MathF.Max(hVal, 2.05f);
                    heights[idx] = MathF.Max(0.45f, hVal);
                    continue;
                }

                // Open coastline & seabed: keep thin diagonal causeways (like Tri-Point Classic's
                // land ribbons) solid and notch-free while smoothly sloping outer water edges into
                // sandy beaches and shallow seabeds.
                var coastWarp = (WorldFbm(wx * 0.24f, wy * 0.24f, 2, 41) - 0.5f) * 0.14f;
                var shoreVal = sLand + coastWarp;
                if (kind == 1 && shoreVal >= 0.36f)
                {
                    heights[idx] = LandHeight;
                }
                else if (shoreVal > 0.16f && dBridge >= 2.2f)
                {
                    // Gentle natural beach slope across the waterline (-0.10m).
                    var t = Smoothstep(0.16f, 0.52f, shoreVal);
                    heights[idx] = Lerp(ShallowBedHeight, LandHeight, t);
                }
                else
                {
                    var bedNoise = (WorldFbm(wx * 0.11f, wy * 0.11f, 2, 59) - 0.5f) * 0.20f;
                    var deepT = Smoothstep(0.5f, 6.5f, dLand);
                    heights[idx] = Lerp(ShallowBedHeight, DeepBedHeight, deepT) + bedNoise;
                }
            }
        }

        // Three smoothing passes on non-interior shoreline/cliff vertices so waterlines sweep
        // smoothly across beaches without faceted triangle notches.
        var finalHeights = new float[vw * vh];
        Array.Copy(heights, finalHeights, heights.Length);
        var tmpHeights = new float[vw * vh];
        for (var pass = 0; pass < 3; pass++)
        {
            Array.Copy(finalHeights, tmpHeights, finalHeights.Length);
            for (var vy = 1; vy < vh - 1; vy++)
            {
                var wy = vy * (float)VertexSpacing;
                for (var vx = 1; vx < vw - 1; vx++)
                {
                    var wx = vx * (float)VertexSpacing;
                    var idx = vy * vw + vx;
                    if (vertexKind[idx] == 1 && heights[idx] == LandHeight && SampleField(distToWater, w, h, wx, wy) >= 1.35f)
                    {
                        tmpHeights[idx] = LandHeight;
                        continue;
                    }
                    if (SampleField(distToBridge, w, h, wx, wy) < 2.2f && vertexKind[idx] == 1)
                    {
                        tmpHeights[idx] = LandHeight;
                        continue;
                    }
                    var sum = finalHeights[idx] * 4f
                            + finalHeights[idx - 1] + finalHeights[idx + 1]
                            + finalHeights[idx - vw] + finalHeights[idx + vw]
                            + 0.5f * (finalHeights[idx - vw - 1] + finalHeights[idx - vw + 1]
                                    + finalHeights[idx + vw - 1] + finalHeights[idx + vw + 1]);
                    var blurred = sum / 10f;
                    if (vertexKind[idx] == 2 && SampleField(distToNonCliff, w, h, wx, wy) >= 0.5f)
                        blurred = MathF.Max(blurred, 2.05f);
                    tmpHeights[idx] = blurred;
                }
            }
            (finalHeights, tmpHeights) = (tmpHeights, finalHeights);
        }

        var heightImg = Image.CreateEmpty(vw, vh, false, Image.Format.Rf);
        var controlImg = Image.CreateEmpty(vw, vh, false, Image.Format.Rf);
        var colorImg = Image.CreateEmpty(vw, vh, false, Image.Format.Rgba8);

        var heightBytes = new byte[vw * vh * 4];
        var controlBytes = new byte[vw * vh * 4];
        var colorBytes = new byte[vw * vh * 4];

        for (var vy = 0; vy < vh; vy++)
        {
            var wy = vy * (float)VertexSpacing;
            for (var vx = 0; vx < vw; vx++)
            {
                var wx = vx * (float)VertexSpacing;
                var idx = vy * vw + vx;
                var y = finalHeights[idx];
                var sCliff = smoothCliff[idx];

                var hL = finalHeights[vy * vw + Math.Max(0, vx - 1)];
                var hR = finalHeights[vy * vw + Math.Min(vw - 1, vx + 1)];
                var hU = finalHeights[Math.Max(0, vy - 1) * vw + vx];
                var hD = finalHeights[Math.Min(vh - 1, vy + 1) * vw + vx];
                var grad = MathF.Sqrt((hR - hL) * (hR - hL) + (hD - hU) * (hD - hU)) / (2f * (float)VertexSpacing);

                var dWater = SampleField(distToWater, w, h, wx, wy);
                var dCliff = SampleField(distToCliff, w, h, wx, wy);
                var dOre = SampleField(distToOre, w, h, wx, wy);
                var dRoad = SampleField(distToRoad, w, h, wx, wy);
                var dBridge = SampleField(distToBridge, w, h, wx, wy);

                var macroA = WorldFbm(wx * 0.036f, wy * 0.036f, 3, 17);
                var macroB = WorldFbm(wx * 0.115f, wy * 0.115f, 2, 73);
                var detailN = WorldFbm(wx * 0.28f, wy * 0.28f, 2, 149);

                // --- 4-layer splat blending: Rock, Beach Sand, Tactical Road, Highland Meadow ---
                int baseId;
                int overId;
                float blend;

                var rockMask = Math.Clamp(MathF.Max(Smoothstep(0.22f, 0.75f, grad), Smoothstep(0.30f, 0.85f, y)), 0f, 1f);
                var roadNoise = (macroB - 0.5f) * 1.45f + (detailN - 0.5f) * 0.95f;
                var roadMask = (1f - Smoothstep(0.9f, 3.3f, dRoad + roadNoise)) * 0.78f;
                // Keep bridge approaches gravel/road so concrete ramps flow organically onto dirt roads.
                var bridgePad = (1f - Smoothstep(1.0f, 3.6f, dBridge + (detailN - 0.5f) * 0.9f)) * 0.88f;
                var orePad = (1f - Smoothstep(0.8f, 3.4f, dOre + (macroB - 0.5f) * 1.0f)) * 0.76f;
                var combinedRoad = Math.Clamp(MathF.Max(roadMask, MathF.Max(bridgePad, orePad)), 0f, 1f);
                var beachWidth = 2.8f + (macroA - 0.5f) * 2.0f + (macroB - 0.5f) * 1.0f;

                if (rockMask > 0.35f)
                {
                    // Cliff faces & rocky crags: stratified stone with dusty scree pockets on flatter ledges.
                    baseId = RockId;
                    overId = RoadId;
                    blend = Math.Clamp((1f - rockMask) * 0.55f + (macroB - 0.45f) * 0.22f, 0f, 0.42f);
                }
                else if (y < -0.02f)
                {
                    // Seabed: sunlit warm sand in shallows, rocky dark sediment deeper out.
                    baseId = SandId;
                    overId = RockId;
                    blend = Math.Clamp(Smoothstep(-0.35f, -1.9f, y) * 0.55f + (macroA - 0.4f) * 0.25f, 0f, 0.62f);
                }
                else if (dWater < beachWidth && combinedRoad < 0.45f)
                {
                    // Golden coastal beaches fading organically into sunlit highland meadow.
                    baseId = SandId;
                    overId = GroundId;
                    blend = Smoothstep(0.55f, beachWidth, dWater + (detailN - 0.5f) * 0.85f);
                }
                else
                {
                    // Playable island interior: rich coastal meadow blended smoothly with rocky cliff-base
                    // scree, worn tactical dirt roads, and subtle dry-earth highland patches.
                    baseId = GroundId;
                    overId = RoadId;
                    var talus = (1f - Smoothstep(0.4f, 2.5f, dCliff + (detailN - 0.5f) * 0.9f)) * 0.78f;
                    var dryPatch = Smoothstep(0.55f, 0.85f, macroA * 0.65f + macroB * 0.35f) * 0.38f;
                    blend = Math.Clamp(MathF.Max(combinedRoad, MathF.Max(talus, dryPatch)), 0f, 0.92f);
                }

                var packedControl = PackControl(baseId, overId, (int)MathF.Round(Math.Clamp(blend, 0f, 1f) * 255f));
                Buffer.BlockCopy(BitConverter.GetBytes(y), 0, heightBytes, idx * 4, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(packedControl), 0, controlBytes, idx * 4, 4);

                // --- Macro ColorMap: warm/cool biome variation, wet sand tide-line, cliff AO ---
                // Centered near 1.0 so calibrated 512px textures stay vibrant and crisp (not crushed dark).
                var biomeWarm = (macroA - 0.5f);
                var tintR = 1.00f + biomeWarm * 0.14f + (macroB - 0.5f) * 0.06f;
                var tintG = 1.01f + biomeWarm * 0.06f - (macroB - 0.5f) * 0.05f;
                var tintB = 0.96f - biomeWarm * 0.08f + (detailN - 0.5f) * 0.04f;
                var roughMod = 0.52f;

                if (y < -0.02f)
                {
                    // Underwater seabed: warm sunlit shallow sand falling off cleanly into deep shadow.
                    var depthT = Math.Clamp((-y) / 2.2f, 0f, 1f);
                    var wet = Lerp(0.82f, 0.42f, depthT);
                    tintR = wet * 0.96f;
                    tintG = wet * 1.00f;
                    tintB = wet * 1.04f;
                    roughMod = 0.16f;
                }
                else if (rockMask > 0.35f)
                {
                    // Stratified coastal cliff rock: cool shadowed crevices, warm sun-bleached crowns.
                    var strata = 0.90f + 0.11f * MathF.Sin(y * 4.4f + macroB * 3.4f);
                    var crown = Smoothstep(1.2f, CliffMaxHeight, y);
                    var shade = strata * Lerp(0.84f, 1.12f, crown);
                    tintR = shade * 1.02f;
                    tintG = shade * 1.00f;
                    tintB = shade * 0.96f;
                    roughMod = 0.78f;
                }
                else
                {
                    // Realistic wet-sand tide line right along the shoreline (glossy dark sand strip).
                    if (dWater < 1.25f && combinedRoad < 0.45f)
                    {
                        var wetLine = 1f - Smoothstep(0.15f, 1.25f, dWater + (detailN - 0.5f) * 0.35f);
                        tintR *= Lerp(1f, 0.72f, wetLine);
                        tintG *= Lerp(1f, 0.70f, wetLine);
                        tintB *= Lerp(1f, 0.67f, wetLine);
                        roughMod = Lerp(0.52f, 0.16f, wetLine);
                    }

                    // Soft ambient occlusion tucked tightly under cliff bases.
                    if (dCliff < 2.6f)
                    {
                        var ao = 1f - Smoothstep(0.25f, 2.6f, dCliff);
                        tintR *= Lerp(1f, 0.74f, ao);
                        tintG *= Lerp(1f, 0.75f, ao);
                        tintB *= Lerp(1f, 0.78f, ao);
                    }

                    // Subtle golden-ochre mineral stain around crystal ore veins.
                    if (dOre < 3.4f)
                    {
                        var stain = 1f - Smoothstep(0.6f, 3.4f, dOre);
                        tintR *= Lerp(1f, 1.04f, stain);
                        tintG *= Lerp(1f, 0.96f, stain);
                        tintB *= Lerp(1f, 0.80f, stain);
                    }

                    // Wheel-rutted military dirt road shading: dusty bright crown in the middle,
                    // darker compacted vehicle ruts along twin tracks, and damp gravel shoulders.
                    if (combinedRoad > 0.20f)
                    {
                        var rT = Smoothstep(0.20f, 0.85f, combinedRoad);
                        var rutBand = MathF.Exp(-MathF.Pow((dRoad - 0.88f) / 0.36f, 2f));
                        var shoulderDark = Smoothstep(1.35f, 2.65f, dRoad) * (1f - Smoothstep(2.65f, 3.6f, dRoad));
                        var crownDust = 1f - Smoothstep(0.0f, 0.65f, dRoad);
                        var roadMod = 1.00f + crownDust * 0.08f - rutBand * 0.16f - shoulderDark * 0.10f;
                        tintR *= Lerp(1f, roadMod * 1.03f, rT);
                        tintG *= Lerp(1f, roadMod * 0.99f, rT);
                        tintB *= Lerp(1f, roadMod * 0.93f, rT);
                        roughMod = Lerp(roughMod, 0.68f - rutBand * 0.16f, rT);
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

    /// <summary>Computes natural worn tactical dirt/gravel road corridors connecting bridge landings
    /// to nearby island hubs, ore fields, and neutral landmarks.</summary>
    private static float[] ComputeRoadDistanceField(
        GameMap map, float[] distToWater, float[] distToCliff, IReadOnlyList<Vector2>? landmarkCenters)
    {
        var w = map.Width;
        var h = map.Height;
        var roadDist = new float[w * h];
        Array.Fill(roadDist, 14f);

        // 1. Find every bridge landing centroid (connected clusters of Land cells touching a Bridge).
        var bridgeLanding = new bool[w * h];
        for (var y = 1; y < h - 1; y++)
            for (var x = 1; x < w - 1; x++)
            {
                if (map.TerrainAt(x, y) != Terrain.Land) continue;
                if (map.TerrainAt(x - 1, y) == Terrain.Bridge || map.TerrainAt(x + 1, y) == Terrain.Bridge ||
                    map.TerrainAt(x, y - 1) == Terrain.Bridge || map.TerrainAt(x, y + 1) == Terrain.Bridge)
                    bridgeLanding[y * w + x] = true;
            }

        var visited = new bool[w * h];
        var landings = new List<Vector2>();
        var q = new Queue<(int X, int Y)>();
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                if (!bridgeLanding[y * w + x] || visited[y * w + x]) continue;
                visited[y * w + x] = true;
                q.Enqueue((x, y));
                float sx = 0, sy = 0; int cnt = 0;
                while (q.Count > 0)
                {
                    var (cx, cy) = q.Dequeue();
                    sx += cx + 0.5f; sy += cy + 0.5f; cnt++;
                    roadDist[cy * w + cx] = 0f;
                    for (var dy = -1; dy <= 1; dy++)
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            var nx = cx + dx; var ny = cy + dy;
                            if (nx >= 0 && nx < w && ny >= 0 && ny < h && bridgeLanding[ny * w + nx] && !visited[ny * w + nx])
                            {
                                visited[ny * w + nx] = true;
                                q.Enqueue((nx, ny));
                            }
                        }
                }
                if (cnt > 0) landings.Add(new Vector2(sx / cnt, sy / cnt));
            }

        // 2. Collect island hub targets: ore field centroids + passed landmarks (start pads, oil rig, radars).
        var hubs = new List<Vector2>();
        if (landmarkCenters != null) hubs.AddRange(landmarkCenters);

        var oreVis = new bool[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                if (!map.IsResource(x, y) || oreVis[y * w + x]) continue;
                oreVis[y * w + x] = true;
                q.Enqueue((x, y));
                float sx = 0, sy = 0; int cnt = 0;
                while (q.Count > 0)
                {
                    var (cx, cy) = q.Dequeue();
                    sx += cx + 0.5f; sy += cy + 0.5f; cnt++;
                    for (var dy = -2; dy <= 2; dy++)
                        for (var dx = -2; dx <= 2; dx++)
                        {
                            var nx = cx + dx; var ny = cy + dy;
                            if (nx >= 0 && nx < w && ny >= 0 && ny < h && map.IsResource(nx, ny) && !oreVis[ny * w + nx])
                            {
                                oreVis[ny * w + nx] = true;
                                q.Enqueue((nx, ny));
                            }
                        }
                }
                if (cnt > 0) hubs.Add(new Vector2(sx / cnt, sy / cnt));
            }

        // 3. Paint gently curved dirt road spines from each bridge landing to the nearest same-island hub(s).
        var islandId = ComputeLandIslands(map);
        foreach (var l in landings)
        {
            var lx = Math.Clamp((int)l.X, 0, w - 1);
            var ly = Math.Clamp((int)l.Y, 0, h - 1);
            var isl = islandId[ly * w + lx];
            if (isl <= 0) continue;

            Vector2? bestHub = null;
            float bestD = float.MaxValue;
            foreach (var hub in hubs)
            {
                var hx = Math.Clamp((int)hub.X, 0, w - 1);
                var hy = Math.Clamp((int)hub.Y, 0, h - 1);
                if (islandId[hy * w + hx] != isl) continue;
                var d = l.DistanceTo(hub);
                if (d < bestD && d < 65f)
                {
                    bestD = d;
                    bestHub = hub;
                }
            }
            if (bestHub.HasValue)
                StampCurvedRoad(map, roadDist, distToWater, distToCliff, l, bestHub.Value);
        }

        // Also link nearby hubs on the same island (e.g. home start <-> forward expansion) when short.
        for (var i = 0; i < hubs.Count; i++)
        {
            var a = hubs[i];
            var ia = islandId[Math.Clamp((int)a.Y, 0, h - 1) * w + Math.Clamp((int)a.X, 0, w - 1)];
            if (ia <= 0) continue;
            for (var j = i + 1; j < hubs.Count; j++)
            {
                var b = hubs[j];
                var ib = islandId[Math.Clamp((int)b.Y, 0, h - 1) * w + Math.Clamp((int)b.X, 0, w - 1)];
                if (ib != ia) continue;
                var d = a.DistanceTo(b);
                if (d is > 8f and < 36f)
                    StampCurvedRoad(map, roadDist, distToWater, distToCliff, a, b);
            }
        }

        // Stamp a subtle circular staging plaza around central/landmark hubs (like the Oil Rig).
        if (landmarkCenters != null)
            foreach (var c in landmarkCenters)
            {
                var cx = Math.Clamp((int)c.X, 0, w - 1);
                var cy = Math.Clamp((int)c.Y, 0, h - 1);
                for (var dy = -4; dy <= 4; dy++)
                    for (var dx = -4; dx <= 4; dx++)
                    {
                        var nx = cx + dx; var ny = cy + dy;
                        if (nx >= 0 && nx < w && ny >= 0 && ny < h &&
                            map.TerrainAt(nx, ny) == Terrain.Land && dx * dx + dy * dy <= 12)
                            roadDist[ny * w + nx] = MathF.Min(roadDist[ny * w + nx], 0.5f);
                    }
            }

        PropagateDistance(roadDist, w, h);
        return roadDist;
    }

    private static void StampCurvedRoad(
        GameMap map, float[] roadDist, float[] distToWater, float[] distToCliff, Vector2 a, Vector2 b)
    {
        var w = map.Width;
        var h = map.Height;
        var steps = Math.Max(8, (int)(a.DistanceTo(b) * 2.5f));
        var dir = (b - a).Normalized();
        var perp = new Vector2(-dir.Y, dir.X);
        var bend = (Hash01((int)a.X + (int)b.X, (int)a.Y + (int)b.Y, 911) - 0.5f) * MathF.Min(6f, a.DistanceTo(b) * 0.16f);

        for (var i = 0; i <= steps; i++)
        {
            var t = i / (float)steps;
            var curve = MathF.Sin(t * MathF.PI) * bend;
            var p = a.Lerp(b, t) + perp * curve;
            var gx = Math.Clamp((int)p.X, 0, w - 1);
            var gy = Math.Clamp((int)p.Y, 0, h - 1);
            if (map.TerrainAt(gx, gy) == Terrain.Land && distToWater[gy * w + gx] >= 1.2f && distToCliff[gy * w + gx] >= 1.4f)
                roadDist[gy * w + gx] = 0f;
        }
    }

    private static int[] ComputeLandIslands(GameMap map)
    {
        var w = map.Width;
        var h = map.Height;
        var ids = new int[w * h];
        var nextId = 1;
        var q = new Queue<(int X, int Y)>();
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                if (ids[y * w + x] != 0 || map.TerrainAt(x, y) != Terrain.Land) continue;
                var cur = nextId++;
                ids[y * w + x] = cur;
                q.Enqueue((x, y));
                while (q.Count > 0)
                {
                    var (cx, cy) = q.Dequeue();
                    ReadOnlySpan<(int Dx, int Dy)> dirs = stackalloc[] { (1, 0), (-1, 0), (0, 1), (0, -1) };
                    foreach (var (dx, dy) in dirs)
                    {
                        var nx = cx + dx; var ny = cy + dy;
                        if (nx >= 0 && nx < w && ny >= 0 && ny < h && ids[ny * w + nx] == 0 && map.TerrainAt(nx, ny) == Terrain.Land)
                        {
                            ids[ny * w + nx] = cur;
                            q.Enqueue((nx, ny));
                        }
                    }
                }
            }
        return ids;
    }

    private static float[] SmoothField(float[] src, int w, int h, int passes)
    {
        var cur = new float[src.Length];
        Array.Copy(src, cur, src.Length);
        var nxt = new float[src.Length];
        for (var p = 0; p < passes; p++)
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
        return cur;
    }

    private static byte ClassifyVertex(GameMap map, int vx, int vy)
    {
        var onX = (vx % Subdiv) == 0;
        var onY = (vy % Subdiv) == 0;
        var cxMin = onX ? Math.Max(0, vx / Subdiv - 1) : Math.Min(map.Width - 1, vx / Subdiv);
        var cxMax = onX ? Math.Min(map.Width - 1, vx / Subdiv) : cxMin;
        var cyMin = onY ? Math.Max(0, vy / Subdiv - 1) : Math.Min(map.Height - 1, vy / Subdiv);
        var cyMax = onY ? Math.Min(map.Height - 1, vy / Subdiv) : cyMin;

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

    private static float PackControl(int baseId, int overlayId, int blend)
    {
        uint packed = (((uint)baseId & 0x1Fu) << 27)
                    | (((uint)overlayId & 0x1Fu) << 22)
                    | (((uint)blend & 0xFFu) << 14);
        return BitConverter.UInt32BitsToSingle(packed);
    }

    // --- High-resolution 512x512 seamless PBR texture synthesis (Albedo+Height, Normal+Roughness) ---

    private static Terrain3DTextureAsset BuildGrassTexture()
    {
        // High-detail coastal highland turf: crisp multi-scale grass clumps, weathered dry-straw
        // tufts, subtle dark-soil pockets, and sharp micro-blade normal relief (~0.14-0.23 linear).
        return BuildProceduralAsset(
            name: "CoastalMeadow",
            uvScale: 0.26,
            detileRot: 0.42,
            detileShift: 0.30,
            normalDepth: 1.65,
            aoStrength: 0.78,
            roughnessMod: 0.10,
            generator: (x, y) =>
            {
                var macro = TileFbm(x, y, 4, 3, 11);
                var clumps = TileFbm(x, y, 16, 4, 29);
                var blades = TileFbm(x, y, 64, 3, 47);
                var microBlade = TileFbm(x, y, 128, 2, 83);
                var tuft = Smoothstep(0.32f, 0.78f, clumps * 0.56f + blades * 0.44f);
                var dryStraw = Smoothstep(0.54f, 0.84f, macro * 0.60f + clumps * 0.40f);
                var soilPocket = 1f - Smoothstep(0.20f, 0.42f, clumps);

                var h = Math.Clamp(0.18f * macro + 0.34f * clumps + 0.30f * blades + 0.18f * microBlade, 0f, 1f);

                // Grounded coastal highland turf with rich clump depth & weathered golden-straw highlights.
                var deepR = 0.20f; var deepG = 0.29f; var deepB = 0.17f;
                var sunlitR = 0.35f; var sunlitG = 0.43f; var sunlitB = 0.25f;
                var strawR = 0.48f; var strawG = 0.45f; var strawB = 0.30f;
                var soilR = 0.32f; var soilG = 0.29f; var soilB = 0.22f;

                var r = Lerp(deepR, sunlitR, tuft);
                var g = Lerp(deepG, sunlitG, tuft);
                var b = Lerp(deepB, sunlitB, tuft);
                r = Lerp(r, strawR, dryStraw * 0.46f);
                g = Lerp(g, strawG, dryStraw * 0.46f);
                b = Lerp(b, strawB, dryStraw * 0.46f);
                r = Lerp(r, soilR, soilPocket * 0.62f);
                g = Lerp(g, soilG, soilPocket * 0.62f);
                b = Lerp(b, soilB, soilPocket * 0.62f);

                var micro = (blades - 0.5f) * 0.11f + (microBlade - 0.5f) * 0.08f;
                var rough = Math.Clamp(0.86f + soilPocket * 0.08f - (blades - 0.5f) * 0.08f, 0.74f, 0.97f);
                return (r + micro, g + micro * 1.03f, b + micro * 0.82f, h, rough);
            },
            normalStrength: 4.3f);
    }

    private static Terrain3DTextureAsset BuildRockTexture()
    {
        // Chiseled coastal cliff rock: sharp domain-warped sedimentary/volcanic strata, deep
        // fracture fissures, weathered warm ochre-slate facets, and subtle olive lichen shelves.
        return BuildProceduralAsset(
            name: "StratifiedRock",
            uvScale: 0.16,
            detileRot: 0.10,
            detileShift: 0.20,
            normalDepth: 1.90,
            aoStrength: 0.85,
            roughnessMod: 0.18,
            generator: (x, y) =>
            {
                var warpA = TileFbm(x, y, 4, 3, 131);
                var warpB = TileFbm(x, y, 8, 3, 149);
                var sx = (x + (int)((warpA - 0.5f) * 92f)) & (TexSize - 1);
                var sy = (y + (int)((warpB - 0.5f) * 52f)) & (TexSize - 1);
                var strataWave = MathF.Sin((sy / (float)TexSize) * 11f * MathF.Tau + warpA * 4.8f) * 0.5f + 0.5f;
                var strataStep = Smoothstep(0.22f, 0.78f, strataWave);
                var strataFine = TileFbm(sx, sy, 8, 4, 157);
                var ridge = 1f - MathF.Abs(TileFbm(sx, sy, 16, 4, 179) - 0.5f) * 2f;
                var fissure = Smoothstep(0.72f, 0.95f, ridge);
                var grain = TileFbm(x, y, 64, 3, 193);
                var lichen = Smoothstep(0.68f, 0.88f, strataStep * 0.55f + warpB * 0.45f) * (1f - fissure);

                var h = Math.Clamp((0.38f * strataStep + 0.30f * strataFine + 0.18f * (1f - ridge * 0.7f) + 0.14f * grain) * (1f - fissure * 0.58f), 0f, 1f);

                var shade = Lerp(0.22f, 0.52f, h);
                var warm = Smoothstep(0.42f, 0.85f, strataStep * 0.6f + warpA * 0.4f);
                var r = shade * Lerp(0.95f, 1.08f, warm) - fissure * 0.08f;
                var g = shade * Lerp(0.96f, 1.03f, warm) - fissure * 0.08f;
                var b = shade * Lerp(1.01f, 0.92f, warm) - fissure * 0.07f;
                // Subtle weathered coastal moss/lichen clinging to horizontal ledges
                r = Lerp(r, 0.30f, lichen * 0.32f);
                g = Lerp(g, 0.36f, lichen * 0.32f);
                b = Lerp(b, 0.24f, lichen * 0.32f);
                var rough = Math.Clamp(0.86f + fissure * 0.10f - (grain - 0.5f) * 0.08f, 0.76f, 0.98f);
                return (r, g, b, h, rough);
            },
            normalStrength: 5.2f);
    }

    private static Terrain3DTextureAsset BuildSandTexture()
    {
        // Crisp wind-rippled coastal beach sand with scattered rounded coastal cobbles & shingle.
        return BuildProceduralAsset(
            name: "CoastalSand",
            uvScale: 0.28,
            detileRot: 0.38,
            detileShift: 0.30,
            normalDepth: 1.45,
            aoStrength: 0.56,
            roughnessMod: 0.05,
            generator: (x, y) =>
            {
                var drift = TileFbm(x, y, 8, 3, 223);
                var ripple = 0.5f + 0.5f * MathF.Sin(((x + y * 0.42f) / (float)TexSize) * 20f * MathF.Tau + drift * 3.0f);
                var vor = PeriodicVoronoi(x, y, 32, 251);
                var pebble = (1f - Smoothstep(0.14f, 0.30f, vor.F1)) * Smoothstep(0.68f, 0.85f, vor.CellHash);
                var grain = TileFbm(x, y, 64, 3, 277);

                var h = Math.Clamp(0.28f * ripple + 0.26f * drift + 0.24f * grain + 0.22f * pebble, 0f, 1f);

                var baseS = Lerp(0.44f, 0.56f, h);
                var r = baseS * 1.07f;
                var g = baseS * 1.00f;
                var b = baseS * 0.84f;
                r = Lerp(r, 0.34f + vor.CellHash * 0.14f, pebble * 0.70f);
                g = Lerp(g, 0.33f + vor.CellHash * 0.13f, pebble * 0.70f);
                b = Lerp(b, 0.31f + vor.CellHash * 0.11f, pebble * 0.70f);
                var rough = Math.Clamp(0.80f - pebble * 0.16f + (grain - 0.5f) * 0.10f, 0.60f, 0.94f);
                return (r, g, b, h, rough);
            },
            normalStrength: 3.2f);
    }

    private static Terrain3DTextureAsset BuildRoadTexture()
    {
        // Smooth, natural compacted military dirt & fine gravel road (zero polka-dot Voronoi bumps!).
        return BuildProceduralAsset(
            name: "TacticalRoad",
            uvScale: 0.28,
            detileRot: 0.30,
            detileShift: 0.25,
            normalDepth: 1.35,
            aoStrength: 0.62,
            roughnessMod: 0.14,
            generator: (x, y) =>
            {
                var macro = TileFbm(x, y, 4, 3, 307);
                var dirt = TileFbm(x, y, 16, 4, 331);
                var fineGrit = TileFbm(x, y, 64, 3, 347);
                var microDust = TileFbm(x, y, 128, 2, 353);

                var h = Math.Clamp(0.24f * macro + 0.32f * dirt + 0.26f * fineGrit + 0.18f * microDust, 0f, 1f);

                var earthR = 0.40f; var earthG = 0.36f; var earthB = 0.29f;
                var gravelR = 0.47f; var gravelG = 0.44f; var gravelB = 0.38f;
                var gritMask = Smoothstep(0.44f, 0.78f, fineGrit * 0.65f + dirt * 0.35f);
                var tone = Lerp(0.86f, 1.10f, 0.5f * macro + 0.5f * dirt);
                var r = Lerp(earthR, gravelR, gritMask * 0.58f) * tone;
                var g = Lerp(earthG, gravelG, gritMask * 0.58f) * tone;
                var b = Lerp(earthB, gravelB, gritMask * 0.58f) * tone;
                var rough = Math.Clamp(0.86f - gritMask * 0.10f + (microDust - 0.5f) * 0.08f, 0.72f, 0.96f);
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

    // --- Seamless periodic Voronoi + FBM & fast Chamfer distance fields ---

    private static (float F1, float Edge, float CellHash) PeriodicVoronoi(int px, int py, int period, int seed)
    {
        var u = px * (float)period / TexSize;
        var v = py * (float)period / TexSize;
        var ix = (int)MathF.Floor(u);
        var iy = (int)MathF.Floor(v);
        var fx = u - ix;
        var fy = v - iy;
        var mask = period - 1;

        var d1 = 9f;
        var d2 = 9f;
        var bestHash = 0.5f;
        for (var oy = -1; oy <= 1; oy++)
            for (var ox = -1; ox <= 1; ox++)
            {
                var cx = (ix + ox) & mask;
                var cy = (iy + oy) & mask;
                var rx = ox + Hash01(cx, cy, seed) - fx;
                var ry = oy + Hash01(cx, cy, seed + 17) - fy;
                var d = MathF.Sqrt(rx * rx + ry * ry);
                if (d < d1)
                {
                    d2 = d1;
                    d1 = d;
                    bestHash = Hash01(cx, cy, seed + 53);
                }
                else if (d < d2)
                {
                    d2 = d;
                }
            }
        return (Math.Clamp(d1, 0f, 1f), Math.Clamp(d2 - d1, 0f, 1f), bestHash);
    }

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
