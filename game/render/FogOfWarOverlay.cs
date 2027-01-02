using Godot;

namespace Rts.Game;

/// <summary>Presentation fog of war: a depth-projected world-space overlay whose shader
/// reconstructs each pixel's world XZ from the scene depth buffer so cliffs, bridges, trees,
/// boulders, water, and flat ground are all shrouded consistently at their true map cell
/// (nothing pokes through the shroud). The CPU writes the three-level grid into a tiny texture
/// once per completed tick. F6 toggles it.</summary>
public partial class FogOfWarOverlay : Node3D
{
    internal const string ShaderSource = """
        shader_type spatial;
        render_mode unshaded, shadows_disabled, depth_draw_never, depth_test_disabled, cull_disabled;
        uniform sampler2D fog_map : filter_linear, repeat_disable;
        uniform sampler2D depth_texture : hint_depth_texture, filter_nearest;
        uniform vec2 map_size = vec2(260.0, 232.0);
        void vertex() {
            POSITION = vec4(VERTEX.xy * 2.0, 0.0, 1.0);
        }
        void fragment() {
            float depth = texture(depth_texture, SCREEN_UV).r;
            if (depth <= 0.00001) discard;
            vec4 ndc = vec4(SCREEN_UV * 2.0 - 1.0, depth, 1.0);
            vec4 view = INV_PROJECTION_MATRIX * ndc;
            view.xyz /= view.w;
            vec3 world_pos = (INV_VIEW_MATRIX * vec4(view.xyz, 1.0)).xyz;
            vec2 fog_uv = world_pos.xz / map_size;
            if (fog_uv.x < 0.0 || fog_uv.x > 1.0 || fog_uv.y < 0.0 || fog_uv.y > 1.0) discard;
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
    private int _uploadedVersion = -1;

    public bool FogEnabled
    {
        get => _enabled;
        set { _enabled = value; _plane.Visible = value; }
    }

    public void Configure(RenderVisibility visibility)
    {
        _visibility = visibility;
        _uploadedVersion = -1;
        _image = Image.CreateEmpty(visibility.Width, visibility.Height, false, Image.Format.R8);
        _texture = ImageTexture.CreateFromImage(_image);
        var material = new ShaderMaterial { Shader = new Shader { Code = ShaderSource } };
        material.SetShaderParameter("fog_map", _texture);
        material.SetShaderParameter("map_size", new Vector2(visibility.Width, visibility.Height));
        _plane = new MeshInstance3D
        {
            Name = "FogPlane",
            Mesh = new QuadMesh { Size = new Vector2(2f, 2f) },
            MaterialOverride = material,
            ExtraCullMargin = 16384.0f,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_plane);
        Refresh();
    }

    /// <summary>Copy the visibility grid into the texture via one bulk SetData call when changed.</summary>
    public void Refresh()
    {
        if (_visibility == null || _uploadedVersion == _visibility.Version) return;
        _uploadedVersion = _visibility.Version;
        _image.SetData(_visibility.Width, _visibility.Height, false, Image.Format.R8, _visibility.LevelsBuffer);
        _texture.Update(_image);
    }

    public void Toggle() => FogEnabled = !_enabled;
}
