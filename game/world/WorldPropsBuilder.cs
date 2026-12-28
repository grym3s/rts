using System;
using System.Collections.Generic;
using Godot;
using Rts.Sim.World;

namespace Rts.Game.World;

/// <summary>Populates the map with deterministic GPU-instanced 3D environmental dressing
/// (smooth outward-wound mossy boulders, natural layered coastal pines, rounded coastal bushes,
/// and subtle grass tufts) using MultiMeshInstance3D batches. Strictly decorative and read-only:
/// keeps all base pads, cardinal AND diagonal cliff-gate entrances, bridge approaches, narrow
/// causeways, and ore fields completely clear.</summary>
public partial class WorldPropsBuilder : Node3D
{
    private static StandardMaterial3D? _boulderMat;
    private static StandardMaterial3D? _needleMat;
    private static StandardMaterial3D? _barkMat;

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

        // Detects BOTH cardinal (N/S, E/W) and diagonal (NE/SW, NW/SE) cliff gates so trees and
        // boulders NEVER spawn inside any base doorway or narrow cliff passage.
        bool IsCliffChokepoint(int cx, int cy, int range)
        {
            bool cW = false, cE = false, cN = false, cS = false;
            bool cNW = false, cSE = false, cNE = false, cSW = false;
            for (var d = 1; d <= range; d++)
            {
                if (cx - d >= 0 && map.TerrainAt(cx - d, cy) == Terrain.Cliff) cW = true;
                if (cx + d < w && map.TerrainAt(cx + d, cy) == Terrain.Cliff) cE = true;
                if (cy - d >= 0 && map.TerrainAt(cx, cy - d) == Terrain.Cliff) cN = true;
                if (cy + d < h && map.TerrainAt(cx, cy + d) == Terrain.Cliff) cS = true;
                if (cx - d >= 0 && cy - d >= 0 && map.TerrainAt(cx - d, cy - d) == Terrain.Cliff) cNW = true;
                if (cx + d < w && cy + d < h && map.TerrainAt(cx + d, cy + d) == Terrain.Cliff) cSE = true;
                if (cx + d < w && cy - d >= 0 && map.TerrainAt(cx + d, cy - d) == Terrain.Cliff) cNE = true;
                if (cx - d >= 0 && cy + d < h && map.TerrainAt(cx - d, cy + d) == Terrain.Cliff) cSW = true;
            }
            return (cW && cE) || (cN && cS) || (cNW && cSE) || (cNE && cSW);
        }

        // Rejects any point sitting near the direct travel corridor from a base start to the map
        // center (where base entrances and main dirt roads exit).
        var mapCenter = new Vector2(w * 0.5f, h * 0.5f);
        bool InBaseExitCorridor(float wx, float wy)
        {
            if (exclusionCenters == null) return false;
            var p = new Vector2(wx, wy);
            foreach (var c in exclusionCenters)
            {
                var toCenter = mapCenter - c;
                var len = toCenter.Length();
                if (len < 25f) continue; // skip central oil rig
                var dir = toCenter / len;
                var rel = p - c;
                var along = rel.Dot(dir);
                if (along > 0f && along < 32f)
                {
                    var perp = MathF.Abs(rel.X * -dir.Y + rel.Y * dir.X);
                    if (perp < 8.5f) return true;
                }
            }
            return false;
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
                if (db < 5.0f || dr < 3.8f) continue;

                var h0 = Hash01(cx, cy, 401);
                var h1 = Hash01(cx, cy, 709);
                var h2 = Hash01(cx, cy, 1033);
                var wx = cx + 0.20f + h1 * 0.60f;
                var wy = cy + 0.20f + h2 * 0.60f;

                if (InBaseExitCorridor(wx, wy)) continue;
                var choke = IsCliffChokepoint(cx, cy, 9);
                var groveNoise = WorldFbm(wx * 0.11f, wy * 0.11f, 2, 557);

                // 1. Solid weathered coastal boulders tucked tightly against cliff bases & rocky coves.
                if (!choke && ((dc >= 1.1f && dc <= 2.4f && h0 < 0.18f) ||
                    (dw >= 1.2f && dw <= 2.4f && groveNoise > 0.60f && h0 < 0.08f)))
                {
                    if (!TooCloseToExclusion(wx, wy, 7.5f))
                    {
                        var sx = 0.50f + h1 * 0.78f;
                        var sy = 0.34f + h2 * 0.50f;
                        var sz = 0.48f + Hash01(cx, cy, 1301) * 0.72f;
                        var yaw = h0 * MathF.Tau;
                        var pitch = (h1 - 0.5f) * 0.22f;
                        var roll = (h2 - 0.5f) * 0.22f;
                        var basis = Basis.FromEuler(new Vector3(pitch, yaw, roll)).Scaled(new Vector3(sx, sy, sz));
                        var pos = new Vector3(wx, -0.08f * sy, wy);
                        var shade = 0.86f + Hash01(cx, cy, 1451) * 0.24f;
                        boulders.Add((new Transform3D(basis, pos), new Color(shade * 1.01f, shade * 1.00f, shade * 0.96f)));
                        continue;
                    }
                }

                // 2. Smooth layered coastal pines tucked cleanly behind cliff pockets & scenic shoulders.
                // Guaranteed clear of base pads (13.5m), base exit corridors, all cardinal+diagonal
                // cliff gates, narrow causeways (dw >= 4.0m), bridges, and ore fields.
                var nearCliffPocket = dc >= 2.0f && dc <= 4.4f && dw >= 4.0f && groveNoise > 0.46f && h0 < 0.14f;
                var nearScenicCoast = dw >= 4.2f && dw <= 6.8f && dc >= 2.4f && groveNoise > 0.64f && h0 < 0.08f;
                if (!choke && (nearCliffPocket || nearScenicCoast) && db >= 7.0f && dr >= 5.0f &&
                    !TooCloseToExclusion(wx, wy, 13.5f))
                {
                    var scale = 0.76f + h1 * 0.52f;
                    var yaw = h2 * MathF.Tau;
                    var leanX = (Hash01(cx, cy, 1777) - 0.5f) * 0.06f;
                    var leanZ = (Hash01(cx, cy, 1993) - 0.5f) * 0.06f;
                    var basis = Basis.FromEuler(new Vector3(leanX, yaw, leanZ)).Scaled(new Vector3(scale, scale * (0.94f + h0 * 0.24f), scale));
                    var xform = new Transform3D(basis, new Vector3(wx, -0.04f, wy));
                    var foliageVar = Hash01(cx, cy, 2111);
                    var canopyTint = new Color(
                        0.86f + foliageVar * 0.20f,
                        0.92f + foliageVar * 0.16f,
                        0.84f + foliageVar * 0.14f);
                    pineTrunks.Add((xform, new Color(0.95f, 0.92f, 0.88f)));
                    pineCanopies.Add((xform, canopyTint));

                    if (h1 > 0.52f)
                    {
                        var bPos = new Vector3(wx + MathF.Cos(yaw) * 0.72f, -0.02f, wy + MathF.Sin(yaw) * 0.72f);
                        var bs = 0.36f + h2 * 0.30f;
                        bushes.Add((new Transform3D(Basis.FromEuler(new Vector3(0, yaw * 1.7f, 0)).Scaled(new Vector3(bs * 1.15f, bs * 0.78f, bs)), bPos),
                            new Color(0.88f + foliageVar * 0.18f, 0.94f + foliageVar * 0.14f, 0.82f)));
                    }
                    continue;
                }

                // 3. Rounded coastal scrub bushes near cliffs and dune borders (never in chokes/roads).
                if (!choke && ((dc >= 1.6f && dc <= 3.8f && dw >= 3.2f && h0 < 0.14f) ||
                    (dw >= 2.8f && dw <= 5.0f && groveNoise > 0.54f && h0 < 0.08f))
                    && !TooCloseToExclusion(wx, wy, 9.5f))
                {
                    var bs = 0.34f + h1 * 0.38f;
                    var yaw = h2 * MathF.Tau;
                    var basis = Basis.FromEuler(new Vector3(0, yaw, 0)).Scaled(new Vector3(bs * 1.18f, bs * 0.76f, bs));
                    var v = Hash01(cx, cy, 2333);
                    var tint = new Color(0.86f + v * 0.20f, 0.92f + v * 0.16f, 0.78f + v * 0.12f);
                    bushes.Add((new Transform3D(basis, new Vector3(wx, -0.02f, wy)), tint));
                    continue;
                }

                // 4. Subtle meadow grass tufts near rocks & coastal dunes.
                if (!choke && ((dc >= 1.8f && dc <= 4.0f) || (dw >= 2.6f && dw <= 4.8f)) &&
                    groveNoise > 0.54f && h0 < 0.16f && !TooCloseToExclusion(wx, wy, 7.5f))
                {
                    var gs = 0.42f + h1 * 0.36f;
                    var yaw = h2 * MathF.Tau;
                    var basis = Basis.FromEuler(new Vector3(0, yaw, 0)).Scaled(new Vector3(gs, gs * (0.75f + h0 * 0.40f), gs));
                    var warm = Hash01(cx, cy, 2609);
                    var tint = new Color(0.86f + warm * 0.14f, 0.90f + warm * 0.10f, 0.78f + warm * 0.08f);
                    grassTufts.Add((new Transform3D(basis, new Vector3(wx, 0f, wy)), tint));
                }
            }
        }

        SpawnMultiMesh("CoastalBoulders", BuildBoulderMesh(), boulders, castShadows: true);
        SpawnMultiMesh("CoastalPineTrunks", BuildPineTrunkMesh(), pineTrunks, castShadows: true);
        SpawnMultiMesh("CoastalPineCanopies", BuildPineCanopyMesh(), pineCanopies, castShadows: true);
        SpawnMultiMesh("CoastalScrub", BuildScrubMesh(), bushes, castShadows: true);
        SpawnMultiMesh("MeadowGrass", BuildGrassTuftMesh(), grassTufts, castShadows: false);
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

    // --- Solid outward-wound smooth procedural meshes (guaranteed outward normals!) ---

    private static ArrayMesh BuildBoulderMesh()
    {
        // Smooth organic rounded coastal boulder with guaranteed outward-facing normals & rock PBR.
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        const int segs = 14;
        const int rings = 8;
        var center = new Vector3(0f, 0.25f, 0f);
        Vector3 Pt(int r, int s)
        {
            var v = r / (float)rings;
            var phi = (v - 0.5f) * MathF.PI;
            var theta = (s % segs) / (float)segs * MathF.Tau;
            var x = MathF.Cos(phi) * MathF.Cos(theta);
            var y = MathF.Sin(phi);
            var z = MathF.Cos(phi) * MathF.Sin(theta);
            var n = 0.84f + 0.14f * MathF.Sin(x * 3.1f + y * 2.0f) * MathF.Cos(z * 2.9f - x * 1.5f)
                  + 0.08f * MathF.Sin(theta * 2f + phi * 2f);
            var px = x * n * 0.94f;
            var py = (y < 0 ? y * 0.35f : y * 0.76f) * n + 0.30f;
            var pz = z * n * 0.86f;
            return new Vector3(px, MathF.Max(0f, py), pz);
        }

        Color Col(Vector3 p)
        {
            var top = Math.Clamp((p.Y - 0.20f) / 0.72f, 0f, 1f);
            return new Color(0.32f + top * 0.12f, 0.33f + top * 0.13f, 0.31f + top * 0.08f);
        }

        for (var r = 0; r < rings; r++)
            for (var s = 0; s < segs; s++)
            {
                var a = Pt(r, s);
                var b = Pt(r, s + 1);
                var c = Pt(r + 1, s + 1);
                var d = Pt(r + 1, s);
                EmitOutwardTri(st, a, d, c, center, Col(a), Col(d), Col(c));
                EmitOutwardTri(st, a, c, b, center, Col(a), Col(c), Col(b));
            }

        st.GenerateNormals();
        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, GetBoulderMaterial());
        return mesh;
    }

    private static ArrayMesh BuildPineTrunkMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        const int segs = 8;
        const float rBot = 0.18f;
        const float rTop = 0.06f;
        const float height = 1.65f;
        var cBot = new Color(0.24f, 0.18f, 0.14f);
        var cTop = new Color(0.32f, 0.25f, 0.18f);
        var center = new Vector3(0f, height * 0.5f, 0f);

        for (var s = 0; s < segs; s++)
        {
            var a0 = s / (float)segs * MathF.Tau;
            var a1 = (s + 1) / (float)segs * MathF.Tau;
            var b0 = new Vector3(MathF.Cos(a0) * rBot, 0f, MathF.Sin(a0) * rBot);
            var b1 = new Vector3(MathF.Cos(a1) * rBot, 0f, MathF.Sin(a1) * rBot);
            var t0 = new Vector3(MathF.Cos(a0) * rTop, height, MathF.Sin(a0) * rTop);
            var t1 = new Vector3(MathF.Cos(a1) * rTop, height, MathF.Sin(a1) * rTop);
            EmitOutwardTri(st, b0, t0, t1, center, cBot, cTop, cTop);
            EmitOutwardTri(st, b0, t1, b1, center, cBot, cTop, cBot);
        }

        st.GenerateNormals();
        var mesh = st.Commit();
        _barkMat ??= new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.94f };
        mesh.SurfaceSetMaterial(0, _barkMat);
        return mesh;
    }

    private static ArrayMesh BuildPineCanopyMesh()
    {
        // Natural asymmetric clustered-bough coastal pine (overlapping irregular foliage tufts
        // spiraling up the trunk, replacing smooth party-hat cones with an authentic RTS silhouette).
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        var tufts = new (Vector3 Center, float Rx, float Ry, float Rz, Color Bot, Color Top)[]
        {
            // Lower wide asymmetric bough ring
            (new Vector3( 0.42f, 1.25f,  0.22f), 0.78f, 0.46f, 0.72f, new Color(0.08f, 0.15f, 0.08f), new Color(0.16f, 0.26f, 0.13f)),
            (new Vector3(-0.46f, 1.32f,  0.18f), 0.74f, 0.44f, 0.76f, new Color(0.09f, 0.16f, 0.09f), new Color(0.17f, 0.27f, 0.13f)),
            (new Vector3( 0.06f, 1.28f, -0.48f), 0.80f, 0.46f, 0.70f, new Color(0.08f, 0.15f, 0.08f), new Color(0.15f, 0.25f, 0.12f)),
            (new Vector3(-0.08f, 1.38f,  0.46f), 0.72f, 0.45f, 0.68f, new Color(0.10f, 0.17f, 0.09f), new Color(0.18f, 0.29f, 0.14f)),
            // Mid fullness tier
            (new Vector3( 0.34f, 1.92f, -0.20f), 0.66f, 0.44f, 0.62f, new Color(0.10f, 0.18f, 0.09f), new Color(0.19f, 0.30f, 0.15f)),
            (new Vector3(-0.32f, 1.98f, -0.24f), 0.64f, 0.44f, 0.60f, new Color(0.11f, 0.19f, 0.10f), new Color(0.20f, 0.31f, 0.15f)),
            (new Vector3( 0.04f, 2.02f,  0.34f), 0.64f, 0.46f, 0.62f, new Color(0.11f, 0.20f, 0.10f), new Color(0.21f, 0.33f, 0.16f)),
            // Upper crown clusters
            (new Vector3( 0.20f, 2.58f,  0.12f), 0.50f, 0.42f, 0.48f, new Color(0.13f, 0.22f, 0.11f), new Color(0.23f, 0.35f, 0.17f)),
            (new Vector3(-0.22f, 2.64f, -0.10f), 0.48f, 0.42f, 0.48f, new Color(0.13f, 0.23f, 0.11f), new Color(0.24f, 0.36f, 0.18f)),
            (new Vector3( 0.02f, 3.16f,  0.00f), 0.40f, 0.54f, 0.40f, new Color(0.15f, 0.25f, 0.12f), new Color(0.26f, 0.39f, 0.19f)),
        };

        const int segs = 9;
        const int rings = 5;
        foreach (var t in tufts)
        {
            Vector3 Pt(int r, int s)
            {
                var phi = (r / (float)rings - 0.5f) * MathF.PI;
                var theta = (s % segs) / (float)segs * MathF.Tau;
                var bump = 0.88f + 0.14f * MathF.Sin(theta * 3f + t.Center.Y * 4f);
                return new Vector3(
                    t.Center.X + MathF.Cos(phi) * MathF.Cos(theta) * t.Rx * bump,
                    t.Center.Y + MathF.Sin(phi) * t.Ry * bump,
                    t.Center.Z + MathF.Cos(phi) * MathF.Sin(theta) * t.Rz * bump);
            }
            Color Col(Vector3 p)
            {
                var k = Math.Clamp((p.Y - (t.Center.Y - t.Ry)) / (t.Ry * 2f), 0f, 1f);
                return t.Bot.Lerp(t.Top, k);
            }
            for (var r = 0; r < rings; r++)
                for (var s = 0; s < segs; s++)
                {
                    var a = Pt(r, s);
                    var b = Pt(r, s + 1);
                    var c = Pt(r + 1, s + 1);
                    var d = Pt(r + 1, s);
                    EmitOutwardTri(st, a, d, c, t.Center, Col(a), Col(d), Col(c));
                    EmitOutwardTri(st, a, c, b, t.Center, Col(a), Col(c), Col(b));
                }
        }

        st.GenerateNormals();
        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, GetNeedleMaterial());
        return mesh;
    }

    private static ArrayMesh BuildScrubMesh()
    {
        // Solid, smooth multi-lobe coastal bush cluster with guaranteed outward normals.
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        var lobes = new (Vector3 Center, float Rx, float Ry, float Rz)[]
        {
            (new Vector3(0.00f, 0.26f, 0.00f), 0.52f, 0.38f, 0.50f),
            (new Vector3(0.30f, 0.20f, 0.16f), 0.38f, 0.30f, 0.36f),
            (new Vector3(-0.26f, 0.18f, -0.16f), 0.36f, 0.28f, 0.34f),
        };

        const int segs = 10;
        const int rings = 6;
        foreach (var l in lobes)
        {
            Vector3 Pt(int r, int s)
            {
                var phi = (r / (float)rings - 0.35f) * MathF.PI * 0.70f;
                var theta = (s % segs) / (float)segs * MathF.Tau;
                var bump = 0.92f + 0.08f * MathF.Sin(theta * 3f + l.Center.X * 5f);
                return new Vector3(
                    l.Center.X + MathF.Cos(phi) * MathF.Cos(theta) * l.Rx * bump,
                    MathF.Max(0f, l.Center.Y + MathF.Sin(phi) * l.Ry * bump),
                    l.Center.Z + MathF.Cos(phi) * MathF.Sin(theta) * l.Rz * bump);
            }
            Color Col(Vector3 p)
            {
                var top = Math.Clamp(p.Y / 0.60f, 0f, 1f);
                return new Color(0.15f + top * 0.14f, 0.23f + top * 0.15f, 0.13f + top * 0.08f);
            }

            for (var r = 0; r < rings; r++)
                for (var s = 0; s < segs; s++)
                {
                    var a = Pt(r, s);
                    var b = Pt(r, s + 1);
                    var c = Pt(r + 1, s + 1);
                    var d = Pt(r + 1, s);
                    EmitOutwardTri(st, a, d, c, l.Center, Col(a), Col(d), Col(c));
                    EmitOutwardTri(st, a, c, b, l.Center, Col(a), Col(c), Col(b));
                }
        }

        st.GenerateNormals();
        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, GetNeedleMaterial());
        return mesh;
    }

    private static ArrayMesh BuildGrassTuftMesh()
    {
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
            var h = 0.26f + (i % 2) * 0.10f;
            var lean = 0.16f + (i % 3) * 0.05f;
            var p0 = dir * 0.04f - perp * 0.06f;
            var p1 = dir * 0.04f + perp * 0.06f;
            var tip = dir * (0.04f + lean) + new Vector3(0f, h, 0f);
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
            Roughness = 0.86f,
        });
        return mesh;
    }

    /// <summary>Emits a triangle guaranteed to have Godot CW front-face winding pointing away from
    /// `interiorCenter`, making inside-out / backface-culled shells mathematically impossible.</summary>
    private static void EmitOutwardTri(
        SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 interiorCenter,
        Color ca, Color cb, Color cc)
    {
        // Godot front-face CW normal = (c - a).Cross(b - a)
        var n = (c - a).Cross(b - a);
        if (n.LengthSquared() < 1e-8f) return;
        var outward = ((a + b + c) / 3f) - interiorCenter;
        if (n.Dot(outward) < 0f)
        {
            (b, c) = (c, b);
            (cb, cc) = (cc, cb);
        }
        st.SetColor(ca); st.AddVertex(a);
        st.SetColor(cb); st.AddVertex(b);
        st.SetColor(cc); st.AddVertex(c);
    }

    private static StandardMaterial3D GetBoulderMaterial()
    {
        if (_boulderMat != null) return _boulderMat;
        var (alb, nrm) = BuildRockNoiseTextures(128, 701, 3.6f, mossy: true);
        _boulderMat = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            AlbedoTexture = alb,
            NormalEnabled = true,
            NormalTexture = nrm,
            NormalScale = 1.15f,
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
        var (alb, nrm) = BuildRockNoiseTextures(128, 823, 2.2f, mossy: false);
        _needleMat = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            AlbedoColor = new Color(0.50f, 0.64f, 0.48f),
            AlbedoTexture = alb,
            NormalEnabled = true,
            NormalTexture = nrm,
            NormalScale = 0.85f,
            Roughness = 0.88f,
            Metallic = 0.0f,
            Uv1Triplanar = true,
            Uv1Scale = new Vector3(1.1f, 1.1f, 1.1f),
        };
        return _needleMat;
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
                var shade = 0.78f + hv * 0.38f;
                var m = mossy && n1 > 0.60f ? 0.14f : 0f;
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
