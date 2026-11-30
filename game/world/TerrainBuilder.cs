using System;
using System.Collections.Generic;
using Godot;
using Rts.Sim.World;

namespace Rts.Game.World;

/// <summary>Draws the typed tile map: a water plane under the whole map, then land / cliff /
/// bridge cells as merged flat quads. Reads GameMap + BridgeStore only; no rules.
/// Bridge cells are rebuilt when any bridge's state changes (collapse / repair).</summary>
public partial class TerrainBuilder : Node3D
{
    private const float CellSize = 1.0f;
    private const float LandHeight = 0.0f;
    private const float CliffHeight = 0.45f;
    private const float BridgeHeight = 0.22f;

    private MeshInstance3D? _staticMesh;
    private MeshInstance3D? _bridgeMesh;
    private string _bridgeSignature = "";

    /// <summary>Build the static terrain (land/cliff/water) from the map. Call once at boot.</summary>
    public void Build(GameMap map)
    {
        Clear();

        var waterMaterial = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.10f, 0.22f, 0.34f),
            Roughness = 0.85f,
        };
        var water = new MeshInstance3D
        {
            Name = "Water",
            Mesh = new PlaneMesh { Size = new Vector2(map.Width * CellSize, map.Height * CellSize) },
            MaterialOverride = waterMaterial,
            Position = new Vector3(map.Width * CellSize * 0.5f, -0.08f, map.Height * CellSize * 0.5f),
        };
        AddChild(water);

        var landMaterial = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.20f, 0.30f, 0.22f),
            Roughness = 0.95f,
        };
        var cliffMaterial = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.36f, 0.32f, 0.26f),
            Roughness = 1.0f,
        };

        var landMesh = new ImmediateMesh();
        landMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles, landMaterial);
        var cliffMesh = new ImmediateMesh();
        cliffMesh.SurfaceBegin(Mesh.PrimitiveType.Triangles, cliffMaterial);

        for (var y = 0; y < map.Height; y++)
            for (var x = 0; x < map.Width; x++)
            {
                var t = map.TerrainAt(x, y);
                if (t == Terrain.Land)
                    EmitQuad(landMesh, x, y, LandHeight);
                else if (t == Terrain.Cliff)
                    EmitQuad(cliffMesh, x, y, CliffHeight);
            }
        landMesh.SurfaceEnd();
        cliffMesh.SurfaceEnd();

        _staticMesh = new MeshInstance3D
        {
            Name = "StaticTerrain",
            Mesh = landMesh,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_staticMesh);
        AddChild(new MeshInstance3D
        {
            Name = "Cliffs",
            Mesh = cliffMesh,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        _bridgeMesh = new MeshInstance3D
        {
            Name = "Bridges",
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_bridgeMesh);
        _bridgeSignature = "";
        UpdateBridges(null);
    }

    /// <summary>Rebuild the bridge mesh if any bridge's state changed. Pass the live BridgeStore;
    /// a null store clears the bridge mesh (used right after Build, before the first update).</summary>
    public void UpdateBridges(BridgeStore? bridges)
    {
        if (_bridgeMesh == null) return;
        var signature = "";
        if (bridges != null)
            foreach (var b in bridges.Bridges)
                signature += $"{b.Id}:{(b.Broken ? 1 : 0)}:{b.Hp.ToDouble():F1};";
        if (signature == _bridgeSignature) return;
        _bridgeSignature = signature;

        var mesh = new ImmediateMesh();
        var material = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.42f, 0.34f, 0.24f),
            Roughness = 0.9f,
        };
        mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles, material);
        if (bridges != null)
            foreach (var b in bridges.Bridges)
            {
                if (b.Broken) continue;
                foreach (var c in b.Cells)
                    EmitQuad(mesh, c.X, c.Y, BridgeHeight);
            }
        mesh.SurfaceEnd();
        _bridgeMesh.Mesh = mesh;
    }

    private static void EmitQuad(ImmediateMesh mesh, int cx, int cy, float height)
    {
        var x0 = cx * CellSize;
        var z0 = cy * CellSize;
        var x1 = x0 + CellSize;
        var z1 = z0 + CellSize;
        // two triangles, CCW from above
        mesh.SurfaceAddVertex(new Vector3(x0, height, z0));
        mesh.SurfaceAddVertex(new Vector3(x1, height, z0));
        mesh.SurfaceAddVertex(new Vector3(x1, height, z1));
        mesh.SurfaceAddVertex(new Vector3(x0, height, z0));
        mesh.SurfaceAddVertex(new Vector3(x1, height, z1));
        mesh.SurfaceAddVertex(new Vector3(x0, height, z1));
    }

    private void Clear()
    {
        foreach (var child in GetChildren()) child.QueueFree();
        _staticMesh = null;
        _bridgeMesh = null;
        _bridgeSignature = "";
    }
}
