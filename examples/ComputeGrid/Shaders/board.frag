#version 460
#extension GL_GOOGLE_include_directive : require
#include "surface.glsl"

void main() {
    Surface surface = materialSurface();
    vec2 cell = floor(inUv * 32.0);
    vec2 uv = (cell + 0.5) / 32.0;
    vec3 light = shaderFrameTexture(0, uv).rgb;
    vec2 border = abs(fract(inUv * 32.0) - 0.5);
    float grid = max(border.x, border.y) < 0.47 ? 1.0 : 0.35;
    surface.emissive = light * grid;
    writeSurface(surface);
}
