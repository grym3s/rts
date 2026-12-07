using Godot;

namespace Rts.Game;

/// <summary>Presentation fog of war: a ground quad whose shader darkens cells the local faction
/// has never seen (opaque) or saw but no longer sees (partial). Visible cells stay clear. The CPU
/// writes the three-level grid into a tiny texture once per completed tick. F6 toggles it.</summary>
public partial class FogOfWarOverlay : Node3D
{
    internal const string ShaderSource = """
        shader_type spatial;
        render_mode unshaded, shadows_disabled, depth_draw_never, cull_disabled;
        uniform sampler2D fog_map : source_color;
        varying vec2 fog_uv;
        void vertex() { fog_uv = UV; }
        void fragment() {
            float lvl = texture(fog_map, fog_uv).r * 2.0;
            float a = mix(mix(0.78, 0.38, step(0.5, lvl)), 0.0, step(1.5, lvl));
            ALPHA = a;
            ALBEDO = vec3(0.02, 0.028, 0.036);
        }
        """;

    private RenderVisibility _visibility = null!;
    private Image _image = null!;
    private ImageTexture _texture = null!;
    private MeshInstance3D _plane = null!;
    private bool _enabled = true;

    /// <summary>The per-cell fog level texture (R: 0 unseen, 0.5 seen, 1 visible); raised terrain samples it.</summary>
    public Texture2D? FogTexture => _texture;

    public bool FogEnabled
    {
        get => _enabled;
        set { _enabled = value; _plane.Visible = value; }
    }

    public void Configure(RenderVisibility visibility)
    {
        _visibility = visibility;
        _image = Image.CreateEmpty(visibility.Width, visibility.Height, false, Image.Format.R8);
        _texture = ImageTexture.CreateFromImage(_image);
        var material = new ShaderMaterial { Shader = new Shader { Code = ShaderSource } };
        material.SetShaderParameter("fog_map", _texture);
        _plane = new MeshInstance3D
        {
            Name = "FogPlane",
            Mesh = new PlaneMesh { Size = new Vector2(visibility.Width, visibility.Height) },
            MaterialOverride = material,
            Position = new Vector3(visibility.Width / 2f, 0.02f, visibility.Height / 2f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_plane);
        Refresh();
    }

    /// <summary>Copy the visibility grid into the texture: 0 unseen, 1 seen, 2 visible.</summary>
    public void Refresh()
    {
        if (_visibility == null) return;
        for (var y = 0; y < _visibility.Height; y++)
            for (var x = 0; x < _visibility.Width; x++)
            {
                var level = _visibility.CellVisible(x, y) ? 2 : _visibility.CellSeen(x, y) ? 1 : 0;
                _image.SetPixel(x, y, new Color(level / 2f, 0f, 0f, 1f));
            }
        _texture.Update(_image);
    }

    public void Toggle() => FogEnabled = !_enabled;
}
