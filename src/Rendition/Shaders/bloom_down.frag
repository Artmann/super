#version 460

#include "numbers.glsl"

layout(location = 0) in vec2 inUv;

layout(set = 0, binding = 0) uniform sampler2D sourceTexture;

layout(location = 0) out vec4 outColor;

// A single tiny highlight must not become a flickering blob. Alpha is a share, and never above 1.
const vec4 BRIGHTEST = vec4(vec3(20.0), 1.0);

// A tap that isn't a number counts as nothing, or the blur would carry it over every pixel it reaches.
vec4 tap(vec2 uv) {
    vec4 color = texture(sourceTexture, uv);
    return hasNaN(color.rgb) ? vec4(0.0) : color;
}

void main() {
    vec2 texel = 1.0 / vec2(textureSize(sourceTexture, 0));
    vec4 color = tap(inUv + texel * vec2(-1.0, -1.0))
        + tap(inUv + texel * vec2(1.0, -1.0))
        + tap(inUv + texel * vec2(-1.0, 1.0))
        + tap(inUv + texel * vec2(1.0, 1.0));
    outColor = min(color * 0.25, BRIGHTEST);
}
