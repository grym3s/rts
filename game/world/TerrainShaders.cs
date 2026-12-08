namespace Rts.Game.World;

/// <summary>Shader sources for the terrain look (Bastion art direction: noisy olive grass with
/// hill shading, sandy shore band, deep-to-shallow water with animated foam, asphalt roads with a
/// dashed centre line, concrete building pads and bridge decks). Inline like FogOfWarOverlay so
/// the area stays self-contained. All maths is per-pixel; nothing is computed on the CPU per frame.
/// Coordinates: world X/Z are sim map cells (1 cell = 1 unit).</summary>
internal static class TerrainShaders
{
    /// <summary>Shared noise + fog helpers, prepended to every terrain shader.</summary>
    private const string Common = """
        uniform sampler2D fog_map : filter_linear, repeat_disable;
        uniform bool fog_on = false;
        uniform vec2 map_size = vec2(260.0, 232.0);

        // Integer hash: float "fract(sin)"-style hashes lose precision at large lattice
        // coordinates and draw straight seams across the map.
        float hash21(ivec2 p) {
            uint h = uint(p.x) * 1597334677u ^ uint(p.y) * 3812015801u;
            h = (h ^ (h >> 16u)) * 2146121005u;
            h = (h ^ (h >> 15u)) * 2221713035u;
            h = h ^ (h >> 16u);
            return float(h) * (1.0 / 4294967295.0);
        }
        float vnoise(vec2 p) {
            ivec2 i = ivec2(floor(p));
            vec2 f = fract(p);
            vec2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
            float a = hash21(i);
            float b = hash21(i + ivec2(1, 0));
            float c = hash21(i + ivec2(0, 1));
            float d = hash21(i + ivec2(1, 1));
            return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
        }
        float fbm(vec2 p) {
            float s = 0.0;
            float a = 0.5;
            for (int i = 0; i < 4; i++) {
                s += a * vnoise(p);
                p = mat2(vec2(1.6, 1.2), vec2(-1.2, 1.6)) * p;
                a *= 0.5;
            }
            return s;
        }
        // Same blend the fog overlay applies (0.78 unseen, 0.38 explored, 0 visible), for
        // geometry that stands above the fog plane (cliffs, decks, trees).
        float fog_alpha(vec2 cell) {
            if (!fog_on) return 0.0;
            float lvl = texture(fog_map, cell / map_size).r * 2.0;
            return mix(mix(0.78, 0.38, step(0.5, lvl)), 0.0, step(1.5, lvl));
        }
        """;

    /// <summary>Ground plane: land, shore, water, roads and pads in one pass.
    /// terrain_data (per cell, linear-filtered): R = signed shore distance (+land, -water) in
    /// [-6, 6] cells, G = water distance from land in [0, 24] cells, B = cliff proximity,
    /// A = building footprint.</summary>
    public const string Ground = """
        shader_type spatial;
        render_mode cull_back;
        uniform sampler2D terrain_data : filter_linear, repeat_disable;
        uniform vec4 roads[24];
        uniform int road_count = 0;
        varying vec3 wpos;
        """ + Common + """

        float land_height(vec2 c) {
            return fbm(c * 0.045) * 2.2 + fbm(c * 0.55 + 7.0) * 0.45 + vnoise(c * 2.1) * 0.12;
        }

        void vertex() {
            wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
        }

        vec3 shade_land(vec2 c, vec4 d, float sd, out vec3 n_land, out float rough) {
            float h = land_height(c);
            float e = 0.3;
            n_land = normalize(vec3(land_height(c - vec2(e, 0.0)) - land_height(c + vec2(e, 0.0)),
                                    2.0 * e * 1.3,
                                    land_height(c - vec2(0.0, e)) - land_height(c + vec2(0.0, e))));
            float grain = fbm(c * 3.1);
            float mottle = fbm(c * 0.9 + 21.0);
            float dry = smoothstep(0.45, 0.75, fbm(c * 0.08 + 11.0));
            vec3 grass_lo = vec3(0.16, 0.23, 0.09);
            vec3 grass_hi = vec3(0.33, 0.39, 0.17);
            vec3 grass_dry = vec3(0.45, 0.42, 0.26);
            vec3 land = mix(grass_lo, grass_hi, clamp(mottle * 1.3 - 0.15 + grain * 0.3, 0.0, 1.0));
            land = mix(land, grass_dry, dry * 0.6);
            land *= 0.7 + 0.55 * grain;
            // rocky dirt near cliffs
            land = mix(land, vec3(0.36, 0.33, 0.27) * (0.85 + 0.3 * grain), smoothstep(0.15, 0.6, d.b));
            // sand band by distance to shore, wet sand at the waterline
            float sand_w = 1.15 + (fbm(c * 0.21) - 0.5) * 0.9;
            float sand = 1.0 - smoothstep(sand_w * 0.55, sand_w, sd);
            vec3 sand_col = mix(vec3(0.70, 0.61, 0.43), vec3(0.55, 0.48, 0.34), grain);
            land = mix(land, sand_col, sand);
            land = mix(land, vec3(0.42, 0.37, 0.27), 1.0 - smoothstep(0.0, 0.2, sd));
            // valleys darker (hill shading beyond the normal)
            land *= mix(0.66, 1.12, smoothstep(0.45, 1.6, h));

            // roads: asphalt, white edge lines, dashed yellow centre line
            float best = 1e9;
            float along = 0.0;
            for (int i = 0; i < road_count; i++) {
                vec2 a = roads[i].xy;
                vec2 ab = roads[i].zw - a;
                float len = max(length(ab), 1e-3);
                float t = clamp(dot(c - a, ab) / (len * len), 0.0, 1.0);
                float dist = length(c - (a + ab * t));
                if (dist < best) { best = dist; along = t * len; }
            }
            float road_mask = (1.0 - smoothstep(1.0, 1.1, best)) * smoothstep(0.7, 1.1, sd);
            vec3 road_col = vec3(0.17, 0.175, 0.185) * (0.85 + 0.3 * fbm(c * 6.0));
            float edge = smoothstep(0.80, 0.84, best) * (1.0 - smoothstep(0.90, 0.94, best));
            road_col = mix(road_col, vec3(0.70, 0.70, 0.68), edge);
            float dash = (1.0 - smoothstep(0.05, 0.08, best)) * step(fract(along / 1.7), 0.55);
            road_col = mix(road_col, vec3(0.78, 0.70, 0.36), dash);
            land = mix(land, road_col, road_mask);

            // concrete building pads (crisp per cell) with a cell grid and a lighter rim
            ivec2 cell = clamp(ivec2(floor(c)), ivec2(0), ivec2(map_size) - 1);
            float pad = step(0.5, texelFetch(terrain_data, cell, 0).a) * step(0.0, sd);
            vec2 g = abs(fract(c) - 0.5);
            float grid = smoothstep(0.46, 0.49, max(g.x, g.y));
            vec3 pad_col = vec3(0.47, 0.47, 0.46) * (0.9 + 0.18 * fbm(c * 4.0)) * (1.0 - 0.2 * grid);
            land = mix(land, pad_col, pad);
            if (pad > 0.5) n_land = vec3(0.0, 1.0, 0.0);
            rough = 0.95 - 0.2 * pad - 0.1 * road_mask;
            return land;
        }

        vec3 shade_water(vec2 c, float depth, out vec3 n_water) {
            float t = TIME;
            vec2 w1 = c * 0.32 + vec2(t * 0.05, t * 0.03);
            vec2 w2 = c * 0.71 - vec2(t * 0.04, -t * 0.06);
            float wh1 = fbm(w1);
            float wh2 = fbm(w2);
            n_water = normalize(vec3((wh1 - fbm(w1 + vec2(0.15, 0.0))) * 1.0 + (wh2 - fbm(w2 + vec2(0.15, 0.0))) * 0.5,
                                     1.0,
                                     (wh1 - fbm(w1 + vec2(0.0, 0.15))) * 1.0 + (wh2 - fbm(w2 + vec2(0.0, 0.15))) * 0.5));
            vec3 shallow = vec3(0.20, 0.55, 0.58);
            vec3 mid = vec3(0.06, 0.28, 0.44);
            vec3 deep = vec3(0.025, 0.12, 0.27);
            vec3 water = mix(shallow, mid, smoothstep(0.2, 4.0, depth));
            water = mix(water, deep, smoothstep(3.5, 16.0, depth));
            water *= 0.86 + 0.28 * fbm(c * 0.12 + vec2(t * 0.01));
            // foam: a bright line on the sand plus a broken band drifting in and out
            float wave = 0.5 + 0.5 * sin(t * 1.3 - depth * 3.2 + fbm(c * 0.5) * 6.0);
            float band = 1.0 - smoothstep(0.1, 0.8 + 0.4 * wave, depth);
            float broken = smoothstep(0.38, 0.68, fbm(c * 2.3 + vec2(t * 0.15, -t * 0.1)));
            float foam = max(1.0 - smoothstep(0.05, 0.28, depth), band * broken);
            return mix(water, vec3(0.86, 0.91, 0.90), clamp(foam, 0.0, 1.0) * 0.9);
        }

        void fragment() {
            vec2 c = wpos.xz;
            vec2 uv = c / map_size;
            bool outside = any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)));
            vec4 d = texture(terrain_data, clamp(uv, vec2(0.0), vec2(1.0)));
            float sd = outside ? -24.0 : d.r * 12.0 - 6.0 + (fbm(c * 0.4 + 3.1) - 0.5) * 0.7;
            float depth = outside ? 24.0 : max(d.g * 24.0, -sd);
            float is_land = smoothstep(-0.04, 0.04, sd);

            vec3 n_land = vec3(0.0, 1.0, 0.0);
            vec3 n_water = vec3(0.0, 1.0, 0.0);
            vec3 land = vec3(0.0);
            vec3 water = vec3(0.0);
            float rough = 0.95;
            if (is_land > 0.0) land = shade_land(c, d, sd, n_land, rough);
            if (is_land < 1.0) water = shade_water(c, depth, n_water);

            vec3 n = normalize(mix(n_water, n_land, is_land));
            NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
            ALBEDO = mix(water, land, is_land);
            ROUGHNESS = mix(0.22, rough, is_land);
            SPECULAR = mix(0.55, 0.25, is_land);
            if (outside) {
                // the fog overlay stops at the map edge: carry the edge cell's fog level outward
                float fa = fog_alpha(clamp(c, vec2(0.5), map_size - 0.5));
                ALBEDO *= 1.0 - fa;
                SPECULAR *= 1.0 - fa;
                EMISSION = vec3(0.02, 0.028, 0.036) * fa;
            }
        }
        """;

    /// <summary>Cliff ridges (smooth heightfield): rock on the slopes with horizontal strata,
    /// grass on the crests in the ground's palette, darker toward the foot.</summary>
    public const string Cliff = """
        shader_type spatial;
        varying vec3 wpos;
        varying vec3 wnrm;
        """ + Common + """

        void vertex() {
            wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
            wnrm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
        }
        void fragment() {
            vec2 c = wpos.xz;
            vec3 n = normalize(wnrm);
            float grain = fbm(c * 3.1);
            float n1 = fbm(c * 1.7 + wpos.y * 3.0);
            // rock: warm grey with strata that follow height, broken up along the face
            float strata = fbm(vec2(dot(c, vec2(0.6, 0.8)) * 0.7, wpos.y * 9.0 + fbm(c * 0.8) * 2.0));
            vec3 rock = mix(vec3(0.29, 0.27, 0.24), vec3(0.52, 0.48, 0.41), n1);
            rock *= 0.78 + 0.4 * strata;
            rock *= 0.85 + 0.25 * fbm(c * 7.0);
            // crest: grass matching the ground shader's mottle, with rock showing through
            float mottle = fbm(c * 0.9 + 21.0);
            vec3 grass = mix(vec3(0.16, 0.23, 0.09), vec3(0.33, 0.39, 0.17), clamp(mottle * 1.3 - 0.15 + grain * 0.3, 0.0, 1.0));
            grass *= 0.7 + 0.55 * grain;
            float flat_top = smoothstep(0.86, 0.96, n.y + (fbm(c * 1.3) - 0.5) * 0.2) * smoothstep(0.3, 0.5, fbm(c * 0.7 + 5.0));
            float high = smoothstep(0.35, 0.55, wpos.y);
            vec3 col = mix(rock, grass, flat_top * high);
            // ambient occlusion toward the foot of the slope
            col *= mix(0.62, 1.0, smoothstep(-0.05, 0.4, wpos.y));
            float fa = fog_alpha(c);
            ALBEDO = col * (1.0 - fa);
            EMISSION = vec3(0.02, 0.028, 0.036) * fa;
            ROUGHNESS = 0.95;
        }
        """;

    /// <summary>Bridge and causeway decks. UV.x = signed cells across the deck, UV.y = cells
    /// along it, UV2.x = deck half-width; side walls carry UV2.y = 1.</summary>
    public const string Deck = """
        shader_type spatial;
        varying vec3 wpos;
        varying vec2 deck;
        """ + Common + """

        void vertex() {
            wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
            deck = UV2;
        }
        void fragment() {
            float across = abs(UV.x);
            float along = UV.y;
            float hw = deck.x;
            float grain = fbm(wpos.xz * 5.0);
            vec3 concrete = vec3(0.50, 0.49, 0.46) * (0.85 + 0.25 * grain);
            float road_hw = min(hw - 0.45, 1.25);
            vec3 col = concrete;
            if (across < road_hw) {
                col = vec3(0.17, 0.175, 0.185) * (0.85 + 0.3 * grain);
                float edge = smoothstep(road_hw - 0.2, road_hw - 0.16, across) * (1.0 - smoothstep(road_hw - 0.1, road_hw - 0.06, across));
                col = mix(col, vec3(0.72, 0.72, 0.70), edge);
                float dash = (1.0 - smoothstep(0.05, 0.08, across)) * step(fract(along / 1.7), 0.55);
                col = mix(col, vec3(0.80, 0.72, 0.36), dash);
            } else {
                // expansion joints across the shoulders, railing strip at the outer edge
                float joint = step(0.48, abs(fract(along / 3.0) - 0.5));
                col *= 1.0 - 0.25 * joint;
                col = mix(col, vec3(0.80, 0.80, 0.78), smoothstep(hw - 0.14, hw - 0.1, across));
            }
            if (deck.y > 0.5) col = vec3(0.34, 0.33, 0.31) * (0.8 + 0.3 * grain);
            float fa = fog_alpha(wpos.xz);
            ALBEDO = col * (1.0 - fa);
            EMISSION = vec3(0.02, 0.028, 0.036) * fa;
            ROUGHNESS = 0.9;
        }
        """;

    /// <summary>Tree clumps (MultiMesh, per-instance colour). Slight top-light gradient.</summary>
    public const string Tree = """
        shader_type spatial;
        varying vec3 wpos;
        varying vec3 inst_col;
        varying float local_y;
        """ + Common + """

        void vertex() {
            wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
            inst_col = COLOR.rgb;
            local_y = VERTEX.y;
        }
        void fragment() {
            float leaf = fbm(wpos.xz * 9.0 + wpos.y * 4.0);
            vec3 col = inst_col * (0.7 + 0.5 * leaf) * mix(0.6, 1.15, clamp(local_y * 0.5 + 0.5, 0.0, 1.0));
            float fa = fog_alpha(wpos.xz);
            ALBEDO = col * (1.0 - fa);
            EMISSION = vec3(0.02, 0.028, 0.036) * fa;
            ROUGHNESS = 0.92;
        }
        """;
}
