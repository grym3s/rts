using System;
using System.Collections.Generic;
using Godot;
using Rts.Sim.World;

namespace Rts.Game.World;

/// <summary>Populates the map with deterministic GPU-instanced 3D environmental dressing
/// (sculpted cliff-base & shoreline boulders, wind-swept coastal pines, coastal scrub bushes,
/// and sunlit meadow grass tufts) using MultiMeshInstance3D batches (5 draw calls total).
/// Strictly decorative and read-only: avoids starting base zones, neutral structures, ore veins,
/// and bridge approaches so gameplay footprints and lanes stay 100% clear.</summary>
public partial class WorldPropsBuilder : Node3D
{
    public void Build(GameMap map, IReadOnlyList<Vector2>? exclusionCenters = null)
    {
        Clear();

        var w = map.Width;
        var h = map.Height;

        var dWater = ComputeDistanceField(map, t => t == Terrain.Water || t == Terrain.Bridge, 12);
        var dCliff = ComputeDistanceField(map, t => t == Terrain.Cliff, 10);
        var dBridge = ComputeDistanceField(map, t => t == Terrain.Bridge, 12);
        var dOre = ComputeResourceDistanceField(map, 10);

        var boulders = new List<(Transform3D Xform, Color Tint)>();
        var pineTrunks = new List<(Transform3D Xform, Color Tint)>();
        var pineCanopies = new List<(Transform3D Xform, Color Tint)>();
        var bushes = new List<(Transform3D Xform, Color Tint)>();
        var grassTufts = new List<(Transform3D Xform, Color Tint)>();
        var jerseyBarriers = new List<(Transform3D Xform, Color Tint)>();

        bool TooCloseToExclusion(float wx, float wy, float radius)
        {
            if (exclusionCenters == null) return false;
            var r2 = radius * radius;
            foreach (var c in exclusionCenters)
            {
                var dx = wx - c.X;
                var dy = wy - c.Y;
                if (dx * dx + dy * dy < r2) return true;
            }
            return false;
        }

        bool IsCliffChokepoint(int cx, int cy)
        {
            // Detects narrow cliff gates (e.g. classic circular crater exits) where cliffs flank
            // both sides within 6 cells so pine trees never spawn inside base doorways.
            bool cW = false, cE = false, cN = false, cS = false;
            for (var d = 1; d <= 6; d++)
            {
                if (cx - d >= 0 && map.TerrainAt(cx - d, cy) == Terrain.Cliff) cW = true;
                if (cx + d < w && map.TerrainAt(cx + d, cy) == Terrain.Cliff) cE = true;
                if (cy - d >= 0 && map.TerrainAt(cx, cy - d) == Terrain.Cliff) cN = true;
                if (cy + d < h && map.TerrainAt(cx, cy + d) == Terrain.Cliff) cS = true;
            }
            return (cW && cE) || (cN && cS);
        }

        for (var cy = 3; cy < h - 3; cy++)
        {
            for (var cx = 3; cx < w - 3; cx++)
            {
                if (map.TerrainAt(cx, cy) != Terrain.Land) continue;

                var idx = cy * w + cx;
                var dw = dWater[idx];
                var dc = dCliff[idx];
                var db = dBridge[idx];
                var dr = dOre[idx];

                // Place weathered military concrete Jersey barriers flanking bridge approaches
                // (strictly on the outer water-edge shoulder so roadways stay 100% open).
                if (db >= 1.8f && db <= 2.9f && dw >= 1.0f && dw <= 2.3f && dc >= 2.0f && dr >= 3.0f &&
                    Hash01(cx, cy, 3109) < 0.34f && !TooCloseToExclusion(cx + 0.5f, cy + 0.5f, 5.5f))
                {
                    var bYaw = Hash01(cx, cy, 3137) * MathF.PI;
                    var bx = cx + 0.5f;
                    var bz = cy + 0.5f;
                    var bBasis = Basis.FromEuler(new Vector3(0f, bYaw, 0f)).Scaled(new Vector3(1.15f, 0.72f, 0.55f));
                    var bShade = 0.88f + Hash01(cx, cy, 3181) * 0.22f;
                    jerseyBarriers.Add((new Transform3D(bBasis, new Vector3(bx, 0f, bz)), new Color(bShade, bShade, bShade * 0.96f)));
                    continue;
                }

                if (db < 4.5f || dr < 3.2f) continue;

                var h0 = Hash01(cx, cy, 401);
                var h1 = Hash01(cx, cy, 709);
                var h2 = Hash01(cx, cy, 1033);
                var wx = cx + 0.18f + h1 * 0.64f;
                var wy = cy + 0.18f + h2 * 0.64f;

                var groveNoise = WorldFbm(wx * 0.11f, wy * 0.11f, 2, 557);

                // 1. Sculpted boulders clustered tightly along cliff bases and rocky headlands.
                if ((dc >= 0.9f && dc <= 2.7f && h0 < 0.24f) ||
                    (dw >= 0.9f && dw <= 2.2f && groveNoise > 0.56f && h0 < 0.12f))
                {
                    if (!TooCloseToExclusion(wx, wy, 6.5f))
                    {
                        var sx = 0.55f + h1 * 1.05f;
                        var sy = 0.35f + h2 * 0.68f;
                        var sz = 0.50f + Hash01(cx, cy, 1301) * 0.95f;
                        var yaw = h0 * MathF.Tau;
                        var pitch = (h1 - 0.5f) * 0.32f;
                        var roll = (h2 - 0.5f) * 0.32f;
                        var basis = Basis.FromEuler(new Vector3(pitch, yaw, roll)).Scaled(new Vector3(sx, sy, sz));
                        var pos = new Vector3(wx, -0.10f * sy, wy);
                        var shade = 0.85f + Hash01(cx, cy, 1451) * 0.28f;
                        boulders.Add((new Transform3D(basis, pos), new Color(shade * 1.02f, shade * 1.00f, shade * 0.95f)));
                        continue;
                    }
                }

                // 2. Coastal pine trees in scenic groves along cliff skirts & wide island shoulders.
                // Guaranteed clear of base build pads (12.5m), landmarks, bridges, ore fields,
                // cliff gate chokepoints, and narrow causeways/harbor islets (dw >= 3.4m).
                var nearCliffPocket = dc >= 1.7f && dc <= 4.6f && dw >= 3.4f && groveNoise > 0.44f && h0 < 0.17f;
                var nearScenicCoast = dw >= 3.6f && dw <= 6.2f && dc >= 2.2f && groveNoise > 0.60f && h0 < 0.10f;
                if ((nearCliffPocket || nearScenicCoast) && db >= 6.5f && dr >= 4.5f &&
                    !IsCliffChokepoint(cx, cy) && !TooCloseToExclusion(wx, wy, 12.0f))
                {
                    var scale = 0.78f + h1 * 0.62f;
                    var yaw = h2 * MathF.Tau;
                    var leanX = (Hash01(cx, cy, 1777) - 0.5f) * 0.08f;
                    var leanZ = (Hash01(cx, cy, 1993) - 0.5f) * 0.08f;
                    var basis = Basis.FromEuler(new Vector3(leanX, yaw, leanZ)).Scaled(new Vector3(scale, scale * (0.92f + h0 * 0.28f), scale));
                    var xform = new Transform3D(basis, new Vector3(wx, -0.05f, wy));
                    var foliageVar = Hash01(cx, cy, 2111);
                    var canopyTint = new Color(
                        0.84f + foliageVar * 0.22f,
                        0.92f + foliageVar * 0.16f,
                        0.82f + foliageVar * 0.14f);
                    pineTrunks.Add((xform, new Color(0.95f, 0.92f, 0.88f)));
                    pineCanopies.Add((xform, canopyTint));

                    // Add an occasional companion scrub bush beneath the pine.
                    if (h1 > 0.45f)
                    {
                        var bPos = new Vector3(wx + MathF.Cos(yaw) * 0.75f, -0.02f, wy + MathF.Sin(yaw) * 0.75f);
                        var bs = 0.42f + h2 * 0.38f;
                        bushes.Add((new Transform3D(Basis.FromEuler(new Vector3(0, yaw * 1.7f, 0)).Scaled(new Vector3(bs * 1.2f, bs * 0.75f, bs)), bPos),
                            new Color(0.88f + foliageVar * 0.18f, 0.94f + foliageVar * 0.14f, 0.80f)));
                    }
                    continue;
                }

                // 3. Low coastal scrub bushes near cliffs, dune edges, and rock borders.
                if (((dc >= 1.3f && dc <= 4.2f && h0 < 0.18f) || (dw >= 2.2f && dw <= 4.8f && groveNoise > 0.48f && h0 < 0.11f))
                    && !TooCloseToExclusion(wx, wy, 8.5f))
                {
                    var bs = 0.36f + h1 * 0.46f;
                    var yaw = h2 * MathF.Tau;
                    var basis = Basis.FromEuler(new Vector3(0, yaw, 0)).Scaled(new Vector3(bs * 1.25f, bs * 0.72f, bs));
                    var v = Hash01(cx, cy, 2333);
                    var tint = new Color(0.86f + v * 0.22f, 0.92f + v * 0.16f, 0.76f + v * 0.14f);
                    bushes.Add((new Transform3D(basis, new Vector3(wx, -0.02f, wy)), tint));
                    continue;
                }

                // 4. Low meadow grass tufts clustered naturally near rocks, bushes, and coastal dunes
                // (never scattered like confetti across open flat grass).
                if (((dc >= 1.5f && dc <= 4.2f) || (dw >= 2.2f && dw <= 4.8f)) && groveNoise > 0.50f && h0 < 0.22f && !TooCloseToExclusion(wx, wy, 7.0f))
                {
                    var gs = 0.45f + h1 * 0.42f;
                    var yaw = h2 * MathF.Tau;
                    var basis = Basis.FromEuler(new Vector3(0, yaw, 0)).Scaled(new Vector3(gs, gs * (0.75f + h0 * 0.45f), gs));
                    var warm = Hash01(cx, cy, 2609);
                    var tint = new Color(0.86f + warm * 0.16f, 0.90f + warm * 0.10f, 0.78f + warm * 0.08f);
                    grassTufts.Add((new Transform3D(basis, new Vector3(wx, 0f, wy)), tint));
                }
            }
        }

        SpawnMultiMesh("CoastalBoulders", BuildBoulderMesh(), boulders, castShadows: true);
        SpawnMultiMesh("CoastalPineTrunks", BuildPineTrunkMesh(), pineTrunks, castShadows: true);
        SpawnMultiMesh("CoastalPineCanopies", BuildPineCanopyMesh(), pineCanopies, castShadows: true);
        SpawnMultiMesh("CoastalScrub", BuildScrubMesh(), bushes, castShadows: true);
        SpawnMultiMesh("MeadowGrass", BuildGrassTuftMesh(), grassTufts, castShadows: false);
        SpawnMultiMesh("BridgeShoulderBarriers", BuildJerseyBarrierMesh(), jerseyBarriers, castShadows: true);
    }

    private void SpawnMultiMesh(string name, Mesh mesh, List<(Transform3D Xform, Color Tint)> items, bool castShadows)
    {
        if (items.Count == 0) return;
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = mesh,
            InstanceCount = items.Count,
        };
        for (var i = 0; i < items.Count; i++)
        {
            mm.SetInstanceTransform(i, items[i].Xform);
            mm.SetInstanceColor(i, items[i].Tint);
        }
        AddChild(new MultiMeshInstance3D
        {
            Name = name,
            Multimesh = mm,
            CastShadow = castShadows
                ? GeometryInstance3D.ShadowCastingSetting.On
                : GeometryInstance3D.ShadowCastingSetting.Off,
        });
    }

    // --- Procedural sculpted low-poly/stylized AAA RTS meshes ---

    private static ArrayMesh BuildBoulderMesh()
    {
        // Sculpted angular coastal boulder with weathered granite + mossy cap vertex shading.
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        const int segs = 10;
        const int rings = 6;
        Vector3 Pt(int r, int s)
        {
            var v = r / (float)rings;
            var phi = (v - 0.5f) * MathF.PI;
            var theta = (s % segs) / (float)segs * MathF.Tau;
            var x = MathF.Cos(phi) * MathF.Cos(theta);
            var y = MathF.Sin(phi);
            var z = MathF.Cos(phi) * MathF.Sin(theta);
            // Deterministic faceted rock displacement
            var n = 0.76f + 0.24f * MathF.Sin(x * 3.7f + y * 2.1f) * MathF.Cos(z * 3.3f - x * 1.9f)
                  + 0.14f * MathF.Sin(theta * 3f + phi * 2f);
            var px = x * n * 0.95f;
            var py = (y < 0 ? y * 0.45f : y * 0.78f) * n + 0.34f;
            var pz = z * n * 0.85f;
            return new Vector3(px, MathF.Max(0f, py), pz);
        }

        Color Col(Vector3 p)
        {
            var top = Math.Clamp((p.Y - 0.25f) / 0.75f, 0f, 1f);
            // Weathered coastal shale/granite matching cliff rock with subtle olive lichen on top.
            return new Color(
                0.28f + top * 0.11f,
                0.29f + top * 0.12f,
                0.27f + top * 0.08f);
        }

        for (var r = 0; r < rings; r++)
            for (var s = 0; s < segs; s++)
            {
                var a = Pt(r, s);
                var b = Pt(r, s + 1);
                var c = Pt(r + 1, s + 1);
                var d = Pt(r + 1, s);
                EmitFlatTri(st, a, d, c, Col(a), Col(d), Col(c));
                EmitFlatTri(st, a, c, b, Col(a), Col(c), Col(b));
            }

        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, GetBoulderMaterial());
        return mesh;
    }

    private static StandardMaterial3D? _boulderMat;
    private static StandardMaterial3D? _needleMat;
    private static StandardMaterial3D? _barrierMat;

    private static StandardMaterial3D GetBoulderMaterial()
    {
        if (_boulderMat != null) return _boulderMat;
        var (alb, nrm) = BuildRockNoiseTextures(128, 701, 4.2f, mossy: true);
        _boulderMat = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            AlbedoTexture = alb,
            NormalEnabled = true,
            NormalTexture = nrm,
            NormalScale = 1.25f,
            Roughness = 0.88f,
            Metallic = 0.04f,
            Uv1Triplanar = true,
            Uv1Scale = new Vector3(0.65f, 0.65f, 0.65f),
        };
        return _boulderMat;
    }

    private static StandardMaterial3D GetNeedleMaterial()
    {
        if (_needleMat != null) return _needleMat;
        var (alb, nrm) = BuildRockNoiseTextures(128, 823, 3.0f, mossy: false);
        _needleMat = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            AlbedoTexture = alb,
            NormalEnabled = true,
            NormalTexture = nrm,
            NormalScale = 0.95f,
            Roughness = 0.88f,
            Metallic = 0.0f,
            Uv1Triplanar = true,
            Uv1Scale = new Vector3(1.1f, 1.1f, 1.1f),
        };
        return _needleMat;
    }

    private static ArrayMesh BuildJerseyBarrierMesh()
    {
        // Sloped military-industrial cast concrete Jersey roadblock barrier with yellow warning stripe.
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var concrete = new Color(0.56f, 0.56f, 0.52f);
        var darkBase = new Color(0.36f, 0.36f, 0.34f);
        var stripe = new Color(0.84f, 0.64f, 0.16f);

        void EmitBox(Vector3 min, Vector3 max, Color cBot, Color cTop)
        {
            var x0 = min.X; var y0 = min.Y; var z0 = min.Z;
            var x1 = max.X; var y1 = max.Y; var z1 = max.Z;
            EmitFlatTri(st, new(x0, y1, z0), new(x1, y1, z0), new(x1, y1, z1), cTop, cTop, cTop);
            EmitFlatTri(st, new(x0, y1, z0), new(x1, y1, z1), new(x0, y1, z1), cTop, cTop, cTop);
            EmitFlatTri(st, new(x1, y1, z0), new(x0, y1, z0), new(x0, y0, z0), cTop, cTop, cBot);
            EmitFlatTri(st, new(x1, y1, z0), new(x0, y0, z0), new(x1, y0, z0), cTop, cBot, cBot);
            EmitFlatTri(st, new(x0, y1, z1), new(x1, y1, z1), new(x1, y0, z1), cTop, cTop, cBot);
            EmitFlatTri(st, new(x0, y1, z1), new(x1, y0, z1), new(x0, y0, z1), cTop, cBot, cBot);
            EmitFlatTri(st, new(x0, y1, z0), new(x0, y1, z1), new(x0, y0, z1), cTop, cTop, cBot);
            EmitFlatTri(st, new(x0, y1, z0), new(x0, y0, z1), new(x0, y0, z0), cTop, cBot, cBot);
            EmitFlatTri(st, new(x1, y1, z1), new(x1, y1, z0), new(x1, y0, z0), cTop, cTop, cBot);
            EmitFlatTri(st, new(x1, y1, z1), new(x1, y0, z0), new(x1, y0, z1), cTop, cBot, cBot);
        }

        // Flared heavy base + narrower upper wall + painted warning cap
        EmitBox(new(-0.50f, 0.00f, -0.45f), new(0.50f, 0.26f, 0.45f), darkBase, concrete);
        EmitBox(new(-0.48f, 0.26f, -0.24f), new(0.48f, 0.88f, 0.24f), concrete, concrete);
        EmitBox(new(-0.46f, 0.88f, -0.20f), new(0.46f, 1.00f, 0.20f), stripe, stripe);

        var mesh = st.Commit();
        if (_barrierMat == null)
        {
            var (alb, nrm) = BuildRockNoiseTextures(128, 941, 2.4f, mossy: false);
            _barrierMat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                AlbedoTexture = alb,
                NormalEnabled = true,
                NormalTexture = nrm,
                NormalScale = 0.9f,
                Roughness = 0.86f,
                Uv1Triplanar = true,
                Uv1Scale = new Vector3(0.8f, 0.8f, 0.8f),
            };
        }
        mesh.SurfaceSetMaterial(0, _barrierMat);
        return mesh;
    }

    private static (ImageTexture Albedo, ImageTexture Normal) BuildRockNoiseTextures(int size, int seed, float strength, bool mossy)
    {
        var alb = new byte[size * size * 4];
        var h = new float[size * size];
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var n1 = WorldFbm(x * 0.09f, y * 0.09f, 3, seed);
                var n2 = WorldFbm(x * 0.26f, y * 0.26f, 2, seed + 37);
                var hv = Math.Clamp(0.58f * n1 + 0.42f * n2, 0f, 1f);
                var i = y * size + x;
                h[i] = hv;
                var shade = 0.72f + hv * 0.48f;
                var m = mossy && n1 > 0.62f ? 0.14f : 0f;
                alb[i * 4 + 0] = (byte)Math.Clamp((int)((shade - m * 0.5f) * 255f), 0, 255);
                alb[i * 4 + 1] = (byte)Math.Clamp((int)((shade + m * 0.4f) * 255f), 0, 255);
                alb[i * 4 + 2] = (byte)Math.Clamp((int)((shade - m * 0.8f) * 255f), 0, 255);
                alb[i * 4 + 3] = 255;
            }
        var nrm = new byte[size * size * 3];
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
                var nx = -dx; var ny = -dy; var nz = 1f;
                var inv = 1f / MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                var i = y * size + x;
                nrm[i * 3 + 0] = (byte)Math.Clamp((int)((nx * inv * 0.5f + 0.5f) * 255f), 0, 255);
                nrm[i * 3 + 1] = (byte)Math.Clamp((int)((ny * inv * 0.5f + 0.5f) * 255f), 0, 255);
                nrm[i * 3 + 2] = (byte)Math.Clamp((int)((nz * inv * 0.5f + 0.5f) * 255f), 0, 255);
            }
        }
        var albImg = Image.CreateFromData(size, size, false, Image.Format.Rgba8, alb);
        albImg.GenerateMipmaps();
        var nrmImg = Image.CreateFromData(size, size, false, Image.Format.Rgb8, nrm);
        nrmImg.GenerateMipmaps();
        return (ImageTexture.CreateFromImage(albImg), ImageTexture.CreateFromImage(nrmImg));
    }

    private static ArrayMesh BuildPineTrunkMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        const int segs = 6;
        const float rBot = 0.18f;
        const float rTop = 0.06f;
        const float height = 1.65f;
        var cBot = new Color(0.24f, 0.19f, 0.15f);
        var cTop = new Color(0.32f, 0.25f, 0.19f);

        for (var s = 0; s < segs; s++)
        {
            var a0 = s / (float)segs * MathF.Tau;
            var a1 = (s + 1) / (float)segs * MathF.Tau;
            var b0 = new Vector3(MathF.Cos(a0) * rBot, 0f, MathF.Sin(a0) * rBot);
            var b1 = new Vector3(MathF.Cos(a1) * rBot, 0f, MathF.Sin(a1) * rBot);
            var t0 = new Vector3(MathF.Cos(a0) * rTop, height, MathF.Sin(a0) * rTop);
            var t1 = new Vector3(MathF.Cos(a1) * rTop, height, MathF.Sin(a1) * rTop);
            EmitFlatTri(st, b0, t0, t1, cBot, cTop, cTop);
            EmitFlatTri(st, b0, t1, b1, cBot, cTop, cBot);
        }

        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Roughness = 0.94f,
        });
        return mesh;
    }

    private static ArrayMesh BuildPineCanopyMesh()
    {
        // Multi-tiered stylized coastal conifer with sunlit crown & cool shadowed lower boughs.
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        var tiers = new (float yBot, float yTop, float radius, float twist, Color botCol, Color topCol)[]
        {
            (0.75f, 1.95f, 1.18f, 0.00f, new Color(0.08f, 0.15f, 0.09f), new Color(0.15f, 0.25f, 0.13f)),
            (1.38f, 2.58f, 0.96f, 0.42f, new Color(0.10f, 0.18f, 0.10f), new Color(0.18f, 0.29f, 0.15f)),
            (1.98f, 3.18f, 0.72f, 0.85f, new Color(0.12f, 0.21f, 0.11f), new Color(0.21f, 0.33f, 0.17f)),
            (2.55f, 3.72f, 0.46f, 1.25f, new Color(0.15f, 0.24f, 0.13f), new Color(0.25f, 0.37f, 0.19f)),
        };

        const int segs = 9;
        foreach (var t in tiers)
        {
            var apex = new Vector3(0f, t.yTop, 0f);
            var centerBot = new Vector3(0f, t.yBot + 0.15f, 0f);
            for (var s = 0; s < segs; s++)
            {
                var a0 = t.twist + s / (float)segs * MathF.Tau;
                var a1 = t.twist + (s + 1) / (float)segs * MathF.Tau;
                var r0 = t.radius * (s % 2 == 0 ? 1.12f : 0.82f);
                var r1 = t.radius * ((s + 1) % 2 == 0 ? 1.12f : 0.82f);
                var drop0 = s % 2 == 0 ? -0.10f : 0.08f;
                var drop1 = (s + 1) % 2 == 0 ? -0.10f : 0.08f;
                var p0 = new Vector3(MathF.Cos(a0) * r0, t.yBot + drop0, MathF.Sin(a0) * r0);
                var p1 = new Vector3(MathF.Cos(a1) * r1, t.yBot + drop1, MathF.Sin(a1) * r1);
                // Outer cone face (Godot CW front-face winding)
                EmitFlatTri(st, p0, apex, p1, t.botCol, t.topCol, t.botCol);
                // Underside bough cap
                EmitFlatTri(st, p1, centerBot, p0, t.botCol * 0.72f, t.botCol * 0.60f, t.botCol * 0.72f);
            }
        }

        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, GetNeedleMaterial());
        return mesh;
    }

    private static ArrayMesh BuildScrubMesh()
    {
        // Multi-lobe low coastal bush cluster.
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        var lobes = new (Vector3 Center, float Rx, float Ry, float Rz)[]
        {
            (new Vector3(0.00f, 0.28f, 0.00f), 0.55f, 0.42f, 0.52f),
            (new Vector3(0.32f, 0.22f, 0.16f), 0.40f, 0.32f, 0.38f),
            (new Vector3(-0.28f, 0.20f, -0.18f), 0.38f, 0.30f, 0.36f),
        };

        const int segs = 7;
        const int rings = 4;
        foreach (var l in lobes)
        {
            Vector3 Pt(int r, int s)
            {
                var phi = (r / (float)rings - 0.35f) * MathF.PI * 0.65f;
                var theta = (s % segs) / (float)segs * MathF.Tau;
                var bump = 0.88f + 0.16f * MathF.Sin(theta * 3f + l.Center.X * 5f);
                return new Vector3(
                    l.Center.X + MathF.Cos(phi) * MathF.Cos(theta) * l.Rx * bump,
                    MathF.Max(0f, l.Center.Y + MathF.Sin(phi) * l.Ry * bump),
                    l.Center.Z + MathF.Cos(phi) * MathF.Sin(theta) * l.Rz * bump);
            }
            Color Col(Vector3 p)
            {
                var top = Math.Clamp(p.Y / 0.65f, 0f, 1f);
                return new Color(0.15f + top * 0.14f, 0.23f + top * 0.15f, 0.13f + top * 0.08f);
            }

            for (var r = 0; r < rings; r++)
                for (var s = 0; s < segs; s++)
                {
                    var a = Pt(r, s);
                    var b = Pt(r, s + 1);
                    var c = Pt(r + 1, s + 1);
                    var d = Pt(r + 1, s);
                    EmitFlatTri(st, a, d, c, Col(a), Col(d), Col(c));
                    EmitFlatTri(st, a, c, b, Col(a), Col(c), Col(b));
                }
        }

        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Roughness = 0.90f,
        });
        return mesh;
    }

    private static ArrayMesh BuildGrassTuftMesh()
    {
        // Starburst of 5 tapered sunlit coastal grass blades (double-sided, zero shadow cost).
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var botCol = new Color(0.18f, 0.26f, 0.15f);
        var tipCol = new Color(0.32f, 0.37f, 0.21f);

        const int blades = 5;
        for (var i = 0; i < blades; i++)
        {
            var ang = i / (float)blades * MathF.Tau + 0.25f;
            var dir = new Vector3(MathF.Cos(ang), 0f, MathF.Sin(ang));
            var perp = new Vector3(-dir.Z, 0f, dir.X);
            var h = 0.30f + (i % 2) * 0.11f;
            var lean = 0.18f + (i % 3) * 0.06f;
            var p0 = dir * 0.05f - perp * 0.07f;
            var p1 = dir * 0.05f + perp * 0.07f;
            var tip = dir * (0.05f + lean) + new Vector3(0f, h, 0f);
            var n = Vector3.Up;
            st.SetNormal(n); st.SetColor(botCol); st.AddVertex(p0);
            st.SetNormal(n); st.SetColor(tipCol); st.AddVertex(tip);
            st.SetNormal(n); st.SetColor(botCol); st.AddVertex(p1);
        }

        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            Roughness = 0.85f,
        });
        return mesh;
    }

    private static void EmitFlatTri(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Color ca, Color cb, Color cc)
    {
        var n = (c - a).Cross(b - a).Normalized();
        if (n.LengthSquared() < 1e-6f) n = Vector3.Up;
        st.SetNormal(n); st.SetColor(ca); st.AddVertex(a);
        st.SetNormal(n); st.SetColor(cb); st.AddVertex(b);
        st.SetNormal(n); st.SetColor(cc); st.AddVertex(c);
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

    private static float WorldFbm(float x, float y, int octaves, int seed)
    {
        var sum = 0f; var amp = 0.5f; var norm = 0f; var freq = 1f;
        for (var o = 0; o < octaves; o++)
        {
            sum += amp * ValueNoise(x * freq, y * freq, seed + o * 61);
            norm += amp; amp *= 0.5f; freq *= 2.02f;
        }
        return sum / norm;
    }

    private static float ValueNoise(float x, float y, int seed)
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

    private void Clear()
    {
        foreach (var child in GetChildren()) child.QueueFree();
    }
}
