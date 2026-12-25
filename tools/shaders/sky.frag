#version 450

// The background of the main menu: the picture of planet.frag in its thin air, and a sparse field of stars. What has
// a fine edge is made here, at the pixels of the window.

layout(push_constant) uniform Sky {
    vec2 centre;          // of the planet, in pixels
    float radius;         // of the planet, in pixels
    float unit;           // pixels in one unit of the design
    vec2 groundTurn;      // cosine and sine
    vec2 cloudTurn;
    uint seed;
    float targetEncodes;  // 1 when the hardware turns linear light into sRGB
    float shrink;         // radius of the planet in the picture of planet.frag, as a part of its width
};

layout(set = 0, binding = 0) uniform sampler2D planet;
layout(location = 0) out vec4 colour;

const vec3 Sun = normalize(vec3(0.74, 0.56, 0.24));

uint mixed(uint h) {
    h = (h ^ (h >> 15)) * 0x2c1b3c6du;
    h = (h ^ (h >> 12)) * 0x297a2d39u;
    return h ^ (h >> 15);
}

// ---- light --------------------------------------------------------------------------------------------------------

vec3 encode(vec3 c) { return mix(c * 12.92, 1.055 * pow(max(c, vec3(1e-6)), vec3(1.0 / 2.4)) - 0.055, step(0.0031308, c)); }

vec3 stars() {
    // One star at the most in a square of 26 units, away from its edge, so that none is ever cut. The squares hang on
    // the planet, so the texts have the same stars behind them at every size.
    vec2 at = (gl_FragCoord.xy - centre) / (26.0 * unit);
    vec2 square = floor(at);
    uint h = mixed(uint(int(square.x)) * 0x8da6b343u ^ uint(int(square.y)) * 0xd8163841u ^ 0x51ed270bu);
    if ((h & 7u) > 2u) return vec3(0.0);
    uint g = mixed(h);
    vec2 place = 0.15 + 0.7 * vec2(g & 1023u, (g >> 10) & 1023u) / 1023.0;
    float rank = float((g >> 20) & 1023u) / 1023.0;
    // Fewer and fainter on the left, where the texts are.
    float calm = smoothstep(-0.1, 1.1, (gl_FragCoord.x - centre.x) / radius + 2.0);
    float bright = (0.02 + 0.60 * pow(rank, 12.0)) * mix(0.22, 1.0, calm);
    float size = max(0.55, 0.42 * unit) * (0.85 + 0.6 * rank * rank * rank);
    vec2 off = (at - square - place) * 26.0 * unit / size;
    vec3 tint = mix(vec3(0.50, 0.72, 1.0), vec3(0.95, 0.97, 1.0), float((h >> 8) & 255u) / 255.0);
    return tint * bright * exp(-0.5 * dot(off, off));
}

// The air: seen from the side it is thick at the rim. Both halves meet at the rim with the same value.
vec3 air(float strength, float towardsSun) {
    float lit = smoothstep(-0.45, 0.75, towardsSun);
    vec3 blue = mix(vec3(0.010, 0.085, 0.300), vec3(0.060, 0.500, 1.000), lit);
    return (blue * strength + vec3(0.16, 0.24, 0.28) * strength * strength * strength * lit) * lit;
}

void main() {
    vec2 p = (gl_FragCoord.xy - centre) / radius;
    p.y = -p.y;
    float r = length(p);
    vec3 c = vec3(0.0006, 0.0017, 0.0044);

    float edge = clamp((1.0 - r) * radius + 0.5, 0.0, 1.0);
    if (edge < 1.0) {
        float above = max(r - 1.0, 0.0);
        float strength = 0.80 * exp(-above / 0.016) + 0.16 * exp(-above / 0.060) + 0.04 * exp(-above / 0.22);
        c += stars() * (1.0 - strength);
        c += air(strength, dot(p, Sun.xy) / r);
    }
    if (edge > 0.0) {
        vec2 q = p * min(1.0, 0.9995 / max(r, 1e-4));
        vec3 n = vec3(q, sqrt(1.0 - dot(q, q)));
        float strength = 0.05 + 0.95 * pow(1.0 - n.z, 3.6);
        vec3 body = textureLod(planet, 0.5 + vec2(q.x, -q.y) * shrink, 0.0).rgb * (1.0 - 0.75 * strength) + air(strength, dot(n, Sun));
        c = mix(c, body, edge);
    }

    // Less than one step of the screen, and always the same at a place: without it the dark parts show bands.
    uint h = mixed(uint(gl_FragCoord.x) * 0x8da6b343u ^ uint(gl_FragCoord.y) * 0xd8163841u);
    vec3 grain = vec3(h & 1023u, (h >> 10) & 1023u, (h >> 20) & 1023u) / 1023.0 - 0.5;
    if (targetEncodes > 0.5) {
        // One step of sRGB in linear light grows with the light, about as its root.
        c += grain / 255.0 * max(vec3(0.0774), 1.4 * sqrt(c));
    } else {
        c = encode(c) + grain / 255.0;
    }
    colour = vec4(c, 1.0);
}
