#version 450

// The quad of one primitive of a view: an instance, drawn as a strip. Its four corners are the first four
// vertices, and the rest repeat the last one. A border uses them all for a ring along its edge, because most of
// what a large border encloses would be shaded for nothing.

const uint BORDER = 1u;
const uint GLYPH = 2u;
const uint SLANTED = 3u;

// Shapes are smoothed over the pixel around their edge, so their quad is a pixel larger on each side.
// The cell of a glyph has its margin in the atlas.
const float MARGIN = 1.0;

// An sRGB target blends linear light, and the look is designed for blending in sRGB. There a half covered pixel
// of light ink on a dark ground is darker than here, and one of dark ink on a light ground is lighter;
// uncorrected, light text comes out bold and dark text thin. The exponent stays below the 2.2 of sRGB, where
// strokes thinner than a pixel fade.
const float INK_GAMMA = 1.8;

layout(location = 0) in vec4 inRect;     // left, top, width, height in pixels, y down
layout(location = 1) in vec4 inUv;       // left, top, right, bottom of the glyph in the atlas
layout(location = 2) in vec4 inColour;   // sRGB, alpha not multiplied in
layout(location = 3) in uvec4 inShape;   // kind, thickness in quarters of a pixel, cut top left, cut bottom right

layout(push_constant) uniform PushConstants {
    vec2 clipPerPixel;
    float atlasHeight;                   // texels
    float distanceRange;                 // texels of distance one unit of the atlas stands for
    float targetEncodes;                 // 1 when the target turns linear light into sRGB, 0 when it stores as given
} pc;

layout(location = 0) out vec2 vAt;            // a glyph: place in the atlas; else pixels from the top left
layout(location = 1) flat out vec4 vColour;   // what the target takes, alpha not multiplied in
layout(location = 2) flat out uint vKind;
layout(location = 3) flat out vec4 vShape;    // a glyph: pixels per unit of the atlas, lightness of the ink, its gamma;
                                              // else width, height
layout(location = 4) flat out vec3 vEdge;     // thickness, cut top left, cut bottom right, in pixels

vec3 toLinear(vec3 srgb) {
    return mix(srgb / 12.92, pow((srgb + 0.055) / 1.055, vec3(2.4)), greaterThan(srgb, vec3(0.04045)));
}

vec2 borderVertex() {
    int turn = gl_VertexIndex >> 1;
    vec2 corner = vec2(turn == 1 || turn == 2, turn == 2 || turn == 3);
    // Halfway along a cut corner the ring has to be half as wide as the cut.
    float inwards = min(max(vEdge.y, vEdge.z) * 0.5 + vEdge.x + MARGIN, min(inRect.z, inRect.w) * 0.5);
    float beyond = (gl_VertexIndex & 1) == 0 ? MARGIN : -inwards;
    return corner * inRect.zw + (corner * 2.0 - 1.0) * beyond;
}

void main() {
    int index = min(gl_VertexIndex, 3);
    vec2 corner = vec2(index & 1, index >> 1);
    vEdge = vec3(float(inShape.y) * 0.25, float(inShape.z), float(inShape.w));
    vKind = inShape.x;
    vec2 pixel;
    if (inShape.x == GLYPH) {
        pixel = inRect.xy + corner * inRect.zw;
        vAt = mix(inUv.xy, inUv.zw, corner);
        float pixelsPerTexel = inRect.w / ((inUv.w - inUv.y) * pc.atlasHeight);
        vShape = vec4(
            pc.distanceRange * pixelsPerTexel, dot(inColour.rgb, vec3(0.2126, 0.7152, 0.0722)),
            pc.targetEncodes > 0.0 ? INK_GAMMA : 1.0, 0.0);
    } else {
        float margin = inShape.x == SLANTED ? MARGIN + vEdge.x * 0.5 : MARGIN;
        vAt = inShape.x == BORDER ? borderVertex() : corner * (inRect.zw + 2.0 * margin) - margin;
        pixel = inRect.xy + vAt;
        vShape = vec4(inRect.zw, 0.0, 0.0);
    }
    gl_Position = vec4(pixel * pc.clipPerPixel - 1.0, 0.0, 1.0);
    vColour = vec4(pc.targetEncodes > 0.0 ? toLinear(inColour.rgb) : inColour.rgb, inColour.a);
}
