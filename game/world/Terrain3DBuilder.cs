using Godot;
using Rts.Sim.World;
using TokisanGames;

namespace Rts.Game.World;

/// <summary>Renders the map's ground as a Terrain3D heightfield: land flat at 0, cliffs raised,
/// water and bridge cells sunk to a bed under the water plane. Reads GameMap only; no rules.
/// The water surface plane and bridge decks stay with TerrainBuilder. Cell (cx,cy) maps to world
/// (cx, h, cy) at one vertex per cell (VertexSpacing = 1), so the heightfield is cell-aligned.</summary>
public partial class Terrain3DBuilder : Node3D
{
    private const double VertexSpacing = 1.0;      // world units per vertex = one map cell
    private const float LandHeight = 0.0f;
    private const float CliffHeight = 2.0f;         // raised ridge so cliffs read at gameplay zoom
    private const float BedHeight = -1.0f;          // water/bridge bed, below the water plane (-0.08)

    private const int GrassId = 0;
    private const int RockId = 1;
    private const int SandId = 2;

    private Terrain3D? _terrain;

    /// <summary>Build the Terrain3D ground from the map. Call once at boot.</summary>
    public void Build(GameMap map)
    {
        Clear();

        _terrain = Terrain3D.Instantiate();
        _terrain.Name = "Terrain3D";
        _terrain.VertexSpacing = VertexSpacing;
        _terrain.RegionSize = Terrain3D.RegionSizeEnum.Size512;
        AddChild(_terrain);

        var material = _terrain.Material ?? Terrain3DMaterial.Instantiate();
        material.AutoShaderEnabled = true;
        _terrain.Material = material;

        var assets = _terrain.Assets ?? Terrain3DAssets.Instantiate();
        assets.SetTextureAsset(GrassId, MakeTexture("Grass", new Color(0.20f, 0.30f, 0.22f)));
        assets.SetTextureAsset(RockId, MakeTexture("Rock", new Color(0.36f, 0.32f, 0.26f)));
        assets.SetTextureAsset(SandId, MakeTexture("Sand", new Color(0.55f, 0.50f, 0.38f)));
        _terrain.Assets = assets;

        var data = _terrain.Data; // node-owned, read-only; non-null once in the tree
        var images = new Godot.Collections.Array
        {
            BuildHeightImage(map),
            BuildControlImage(map),
            new Variant(),
        };
        // globalPosition = world min corner; offset 0 + scale 1 => height = the baked pixel value.
        data.ImportImages(images, Vector3.Zero, 0.0, 1.0);

        Probe(map, data);
    }

    private static Image BuildHeightImage(GameMap map)
    {
        var img = Image.CreateEmpty(map.Width, map.Height, false, Image.Format.Rf);
        for (var cy = 0; cy < map.Height; cy++)
            for (var cx = 0; cx < map.Width; cx++)
            {
                var h = map.TerrainAt(cx, cy) switch
                {
                    Terrain.Cliff => CliffHeight,
                    Terrain.Water => BedHeight,
                    Terrain.Bridge => BedHeight,
                    _ => LandHeight,
                };
                img.SetPixel(cx, cy, new Color(h, 0f, 0f, 1f));
            }
        return img;
    }

    /// <summary>Splat control: R = base texture id, G = overlay id, B = blend, A = 255.</summary>
    private static Image BuildControlImage(GameMap map)
    {
        var img = Image.CreateEmpty(map.Width, map.Height, false, Image.Format.Rgba8);
        for (var cy = 0; cy < map.Height; cy++)
            for (var cx = 0; cx < map.Width; cx++)
            {
                var id = map.TerrainAt(cx, cy) switch
                {
                    Terrain.Cliff => RockId,
                    Terrain.Water => SandId,
                    _ => GrassId, // land and bridge beds read as grass
                };
                img.SetPixel(cx, cy, new Color(id / 255f, 0f, 1f, 1f));
            }
        return img;
    }

    private static Terrain3DTextureAsset MakeTexture(string name, Color albedo)
    {
        // ponytail: flat colour, no noise; swap in a NoiseTexture2D albedo when art lands.
        var img = Image.CreateEmpty(64, 64, false, Image.Format.Rgba8);
        img.Fill(albedo);
        img.GenerateMipmaps();
        var ta = Terrain3DTextureAsset.Instantiate();
        ta.Name = name;
        ta.AlbedoTexture = ImageTexture.CreateFromImage(img);
        return ta;
    }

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