#version 450

// Fills the quad of one primitive of a view. The pass has no multisampling, so every edge is smoothed here: how
// much of the pixel is covered follows from its distance to the edge.

const uint GLYPH = 2u;
const uint SLANTED = 3u;

// The ground is not known here, so ink below this lightness is taken to lie on a light one.
const float DARK_INK = 0.25;

layout(set = 0, binding = 0) uniform sampler2D atlas;

layout(location = 0) in vec2 vAt;
layout(location = 1) flat in vec4 vColour;
layout(location = 2) flat in uint vKind;
layout(location = 3) flat in vec4 vShape;
layout(location = 4) flat in vec3 vEdge;

layout(location = 0) out vec4 outColour;

float glyphCoverage() {
    // The level is named because a branch leaves no derivatives to choose one.
    float inside = (textureLod(atlas, vAt, 0.0).r - 0.5) * vShape.x;
    float coverage = clamp(inside + 0.5, 0.0, 1.0);
    return vShape.y < DARK_INK ? 1.0 - pow(1.0 - coverage, vShape.z) : pow(coverage, vShape.z);
}

float slantedCoverage() {
    vec2 start = vec2(0.0, vEdge.y > 0.0 ? vShape.y : 0.0);
    vec2 along = vec2(vShape.x, vShape.y - 2.0 * start.y);
    float part = clamp(dot(vAt - start, along) / dot(along, along), 0.0, 1.0);
    return clamp(0.5 + vEdge.x * 0.5 - distance(vAt, start + part * along), 0.0, 1.0);
}

float shapeCoverage() {
    const float DIAGONAL = 0.70710678;
    vec2 fromEnd = vShape.xy - vAt;
    float outside = max(max(-vAt.x, -vAt.y), max(-fromEnd.x, -fromEnd.y));
    outside = max(outside, (vEdge.y - vAt.x - vAt.y) * DIAGONAL);
    outside = max(outside, (vEdge.z - fromEnd.x - fromEnd.y) * DIAGONAL);
    float filled = clamp(0.5 - outside, 0.0, 1.0);
    float hollow = vEdge.x > 0.0 ? clamp(0.5 - outside - vEdge.x, 0.0, 1.0) : 0.0;
    return filled - hollow;
}

void main() {
    float coverage = vKind == GLYPH ? glyphCoverage() : vKind == SLANTED ? slantedCoverage() : shapeCoverage();
    float alpha = vColour.a * coverage;
    outColour = vec4(vColour.rgb * alpha, alpha);
}
