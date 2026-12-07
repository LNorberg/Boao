// Draws region fills, borders, selection and status patterns over the terrain map.
//
// region_ids is the region ID raster (regions.png, also the sprite's texture): 0 = water,
// 1..254 = region index + 1, 255 = land outside the known world.
// region_data is a 256 x 2 lookup texture written by MapView each snapshot:
//   row 0: fill colour (alpha = strength) for the active lens
//   row 1: flags. r = drought, g = selected
shader_type canvas_item;

uniform sampler2D region_ids : filter_nearest, repeat_disable;
uniform sampler2D region_data : filter_nearest, repeat_disable;
uniform float zoom = 1.0;
uniform vec4 border_color : source_color = vec4(0.30, 0.21, 0.13, 0.55);
uniform vec4 world_edge_color : source_color = vec4(0.30, 0.21, 0.13, 0.85);
uniform vec4 outside_color : source_color = vec4(0.93, 0.90, 0.83, 0.62);
uniform vec4 select_color : source_color = vec4(0.80, 0.55, 0.08, 1.0);
uniform vec4 drought_color : source_color = vec4(0.70, 0.18, 0.08, 0.55);

int region_at(vec2 uv) {
	return int(texture(region_ids, uv).r * 255.0 + 0.5);
}

// True if any sample `radius` screen pixels away belongs to another region.
// Water only counts as "another region" when include_water is set.
bool near_other(vec2 uv, int id, float radius, vec2 px, bool include_water) {
	vec2 r = px * radius / zoom;
	for (int i = 0; i < 8; i++) {
		float a = float(i) * 0.785398;
		int o = region_at(uv + vec2(cos(a), sin(a)) * r);
		if (o != id && (include_water || o != 0)) {
			return true;
		}
	}
	return false;
}

void fragment() {
	vec2 px = TEXTURE_PIXEL_SIZE;
	int id = region_at(UV);
	vec4 c = vec4(0.0);

	if (id == 255) {
		c = outside_color;
		if (near_other(UV, id, 1.2, px, false)) {
			c = world_edge_color;
		}
	} else if (id > 0) {
		c = texelFetch(region_data, ivec2(id, 0), 0);
		vec4 flags = texelFetch(region_data, ivec2(id, 1), 0);

		if (flags.r > 0.5) {
			// Drought: diagonal hatching, constant on screen at any zoom.
			vec2 p = UV / px * zoom;
			float stripe = step(0.62, fract((p.x + p.y) / 10.0));
			c = mix(c, vec4(drought_color.rgb, max(c.a, drought_color.a)), stripe);
		}

		if (flags.g > 0.5) {
			c = vec4(mix(c.rgb, vec3(1.0, 0.96, 0.82), 0.35), max(c.a, 0.22));
			if (near_other(UV, id, 3.0, px, true)) {
				c = select_color;
			}
		} else if (near_other(UV, id, 1.0, px, false)) {
			c = border_color;
		}
	}
	COLOR = c;
}
