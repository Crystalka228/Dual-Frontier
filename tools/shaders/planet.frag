#version 450

// The planet of the main menu, without its air: ground, sea, clouds and the lamps of the night. It is drawn seldom
// into a small picture, which sky.frag puts on the screen.
//
// Nothing is read but the numbers below, so one seed and one time are one picture. The noise comes from whole
// numbers, which every driver computes alike. The turning comes in as the cosine and the sine of an angle that the
// processor keeps within one turn, so no number grows with the time.

const int GroundOctaves = 6;
const int CloudOctaves = 5;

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

layout(location = 0) out vec4 colour;

const vec3 Sun = normalize(vec3(0.74, 0.56, 0.24));

uint mixed(uint h) {
    h = (h ^ (h >> 15)) * 0x2c1b3c6du;
    h = (h ^ (h >> 12)) * 0x297a2d39u;
    return h ^ (h >> 15);
}

// The n-th property of this planet, 0 to 1.
float trait(uint n) { return float(mixed(seed * 0x9e3779b9u + n * 0x85ebca6bu) >> 8) / 16777215.0; }

// ---- noise --------------------------------------------------------------------------------------------------------

// Simplex noise: the value, about -1 to 1, and its derivatives. A cell has four corners where a cube has eight. The
// place of a corner goes into ten bits for each axis, so p must stay within 250 of the origin.
vec4 noise(vec3 p, uint salt) {
    vec3 cell = floor(p + dot(p, vec3(1.0 / 3.0)));
    vec3 a = p - cell + dot(cell, vec3(1.0 / 6.0));

    // Which of the six parts of the cube: the corners after the first follow the axes from the longest on.
    vec3 g = step(a.yzx, a.xyz);
    vec3 l = 1.0 - g;
    vec3 one = min(g, l.zxy);
    vec3 two = max(g, l.zxy);
    vec3 b = a - one + 1.0 / 6.0;
    vec3 c = a - two + 1.0 / 3.0;
    vec3 d = a - 0.5;

    uvec3 i = uvec3(ivec3(cell) + 512), i1 = i + uvec3(one), i2 = i + uvec3(two), i3 = i + 1u;
    uvec4 h = uvec4(i.x | (i.y << 10) | (i.z << 20), i1.x | (i1.y << 10) | (i1.z << 20),
        i2.x | (i2.y << 10) | (i2.z << 20), i3.x | (i3.y << 10) | (i3.z << 20)) + salt;
    h *= 0x8da6b343u;
    h = (h ^ (h >> 15)) * 0x2c1b3c6du;
    h ^= h >> 14;

    const float s = 1.0 / 511.5;
    vec4 gx = vec4(h & 1023u) * s - 1.0, gy = vec4((h >> 10) & 1023u) * s - 1.0, gz = vec4((h >> 20) & 1023u) * s - 1.0;
    vec4 x = vec4(a.x, b.x, c.x, d.x), y = vec4(a.y, b.y, c.y, d.y), z = vec4(a.z, b.z, c.z, d.z);
    vec4 t = max(0.5 - x * x - y * y - z * z, 0.0);
    vec4 t2 = t * t, t4 = t2 * t2;
    vec4 v = gx * x + gy * y + gz * z;
    vec4 fall = -8.0 * t2 * t * v;
    return 62.0 * vec4(dot(t4, v), dot(t4, gx) + dot(fall, x), dot(t4, gy) + dot(fall, y), dot(t4, gz) + dot(fall, z));
}

const mat3 Turn = mat3(0.00, 0.80, 0.60, -0.80, 0.36, -0.48, -0.60, -0.48, 0.64);

// Octaves of noise: the sum, and how it rises towards `along`. An octave finer than the pixels is left out, softly, or
// it would crawl where the surface turns away at the rim. `pixel` is the size of one pixel in the units of p.
vec2 octaves(vec3 p, vec3 along, float pixel, int count, float gain, uint salt) {
    vec2 sum = vec2(0.0);
    float height = 1.0;
    for (int k = 0; k < count; k++) {
        float seen = height * (1.0 - smoothstep(0.15, 0.45, pixel));
        if (seen <= 0.0) break;
        vec4 n = noise(p, salt + uint(k) * 0x9e3779b9u);
        sum += seen * vec2(n.x, dot(n.yzw, along));
        p = Turn * p * 2.03;
        along = Turn * along * 1.55;    // less than p, or the slopes of the fine octaves drown the coarse ones
        pixel *= 2.03;
        height *= gain;
    }
    return sum;
}

// The lit ball without the air above its rim.
vec3 ball(vec3 n) {
    float pixel = 1.0 / (radius * max(n.z, 0.04));

    // The axis leans to the right and to the viewer.
    float lean = mix(0.25, 0.55, trait(1u));
    vec2 tilt = vec2(cos(lean), sin(lean));
    const vec2 nod = vec2(0.955, 0.296);
    mat3 toAxis = mat3(1.0, 0.0, 0.0, 0.0, nod.x, nod.y, 0.0, -nod.y, nod.x)
        * mat3(tilt.x, tilt.y, 0.0, -tilt.y, tilt.x, 0.0, 0.0, 0.0, 1.0);
    vec3 a = toAxis * n;
    vec3 sun = toAxis * Sun;
    mat3 spin = mat3(groundTurn.x, 0.0, groundTurn.y, 0.0, 1.0, 0.0, -groundTurn.y, 0.0, groundTurn.x);
    mat3 drift = mat3(cloudTurn.x, 0.0, cloudTurn.y, 0.0, 1.0, 0.0, -cloudTurn.y, 0.0, cloudTurn.x);
    vec3 p = spin * a;
    vec3 toSun = spin * (sun - a * dot(sun, a));

    float light = dot(n, Sun);
    float day = smoothstep(-0.12, 0.70, light);

    // Ground.
    vec3 bend = cross(p, noise(p * 1.1, seed).yzw);
    vec2 land = octaves(p * 1.15 + bend * 0.035, toSun, pixel * 1.15, GroundOctaves, 0.54, seed ^ 0x1f83d9abu);
    float sea = mix(0.02, 0.30, trait(2u));
    float rise = land.x - sea;
    float shore = smoothstep(-0.010, 0.025, rise);
    float cold = smoothstep(0.84, 0.95, abs(a.y) + 0.08 * land.x);

    vec3 deep = mix(vec3(0.004, 0.016, 0.050), vec3(0.003, 0.024, 0.050), trait(3u));
    vec3 shallow = mix(vec3(0.007, 0.052, 0.120), vec3(0.006, 0.070, 0.115), trait(3u));
    vec3 water = mix(deep, shallow, smoothstep(-0.30, 0.0, rise) * 0.8);
    vec3 low = mix(vec3(0.022, 0.060, 0.082), vec3(0.036, 0.056, 0.092), trait(4u));
    vec3 high = mix(vec3(0.125, 0.190, 0.250), vec3(0.150, 0.180, 0.260), trait(4u));
    vec3 earth = mix(low, high, smoothstep(0.05, 0.80, rise));
    earth *= clamp(1.0 - 0.15 * land.y, 0.35, 1.9);
    vec3 ground = mix(water, earth, shore);
    ground = mix(ground, vec3(0.34, 0.47, 0.60), cold * 0.8);

    // The star in the water.
    vec3 halfway = normalize(Sun + vec3(0.0, 0.0, 1.0));
    float glint = pow(max(dot(n, halfway), 0.0), 24.0) * (1.0 - shore) * (1.0 - cold);

    // Clouds: whirled, and drawn out along the parallels.
    vec3 c = drift * a;
    vec3 cloudSun = drift * (sun - a * dot(sun, a));
    vec3 whirl = cross(c, noise(c * 1.3, seed ^ 0x5be0cd19u).yzw);
    vec2 cloud = octaves(c * vec3(1.5, 2.3, 1.5) + whirl * 0.075, cloudSun, pixel * 1.9, CloudOctaves, 0.62, seed ^ 0x9b05688cu);
    float cover = mix(0.18, -0.02, trait(5u));
    float veil = smoothstep(cover, cover + 0.80, cloud.x);
    float shade = smoothstep(cover - 0.25, cover + 0.45, cloud.x);
    vec3 white = vec3(0.50, 0.64, 0.80) * clamp(1.0 - 0.07 * cloud.y, 0.60, 1.35);

    vec3 lit = ground * (1.0 - 0.45 * shade) + vec3(0.30, 0.55, 0.80) * glint * 0.22;
    lit = mix(lit, white, veil * 0.90);
    vec3 c0 = lit * day;

    // The night: a trace of light from the sky, and those who live there.
    c0 += (lit * vec3(0.006, 0.012, 0.020) + vec3(0.0003, 0.0008, 0.0020)) * (1.0 - day);
    float night = 1.0 - smoothstep(-0.25, 0.0, light);
    float dwell = night * shore * (1.0 - cold) * (1.0 - veil) * smoothstep(0.45, 0.0, rise);
    if (dwell > 0.0) {
        float where = smoothstep(-0.05, 0.60, noise(p * 6.0, seed ^ 0x6a09e667u).x);
        float town = noise(p * 46.0, seed ^ 0x3c6ef372u).x;
        float lamps = where * smoothstep(0.24, 0.80, town) * (1.0 - smoothstep(0.15, 0.45, pixel * 46.0));
        c0 += vec3(0.80, 0.66, 0.44) * lamps * dwell * 0.80;
    }

    return c0;
}

void main() {
    vec2 p = (gl_FragCoord.xy - centre) / radius;
    p.y = -p.y;
    float r = length(p);
    // A little beyond the rim the rim goes on, for the filter that reads the picture.
    if (r * radius > radius + 3.0) {
        colour = vec4(0.0);
        return;
    }
    p *= min(1.0, 0.9995 / max(r, 1e-4));
    colour = vec4(ball(vec3(p, sqrt(1.0 - dot(p, p)))), 1.0);
}
