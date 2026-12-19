#version 460
#extension GL_GOOGLE_include_directive : require
#include "common.glsl"

// One soft puff, as a square that faces the camera. Each corner looks up the shadow map
// on its own, so a puff half in shade is shaded across, and the fragment shader only
// blends between them.

layout(location = 0) in vec4 inPositionSize; // xyz: middle; w: width in metres
layout(location = 1) in vec4 inColor;        // rgb: linear colour; a: opacity
layout(location = 2) in vec3 inShape;        // x: rotation in radians; y: variant; z: glow

layout(location = 3) in vec4 inSpriteUv;
layout(location = 4) in ivec3 inSprite;
layout(location = 5) in vec3 inStretch;
layout(location = 6) in vec4 inFacing;       // a quaternion that turns a flat one from lying level; all zero turns nothing

layout(set = 1, binding = 1) uniform sampler2DArrayShadow shadowCompareTexture;

// Must match ParticlePass.CameraConstants.
#include "constants.glsl"
layout(CONSTANTS) uniform Camera {
    vec4 right;
    vec4 up;
    vec4 forward;
} camera;

layout(location = 0) out vec2 outCorner;        // -1 to 1 across the puff, turning with it
layout(location = 1) out vec2 outScreenCorner;  // the same, lined up with the screen
layout(location = 2) out vec4 outColor;
layout(location = 3) out vec3 outPosition;      // this point on the square, in the world
layout(location = 4) out float outSunlight;     // how much the shadow-casting light reaches
layout(location = 5) flat out vec3 outPuff;     // x: width; y: variant; z: glow

layout(location = 6) flat out vec4 outSpriteUv;
layout(location = 7) flat out ivec2 outSprite;
layout(location = 8) flat out vec3 outFacing;   // the way a flat one faces

const vec2 Corners[6] = vec2[](
    vec2(-1.0, -1.0), vec2(1.0, -1.0), vec2(-1.0, 1.0),
    vec2(-1.0, 1.0), vec2(1.0, -1.0), vec2(1.0, 1.0));

const int SHADOW_TAPS = 5;
const vec2 ShadowTaps[SHADOW_TAPS] = vec2[](
    vec2(0.0, 0.0), vec2(1.5, 0.5), vec2(-0.5, 1.5), vec2(-1.5, -0.5), vec2(0.5, -1.5));

// A few filtered taps at one point. Particles float in the air, so there's no surface to
// lift off, only a small allowance for the map's own blur.
float sunlightAt(vec3 position) {
    float texel = 1.0 / float(textureSize(shadowCompareTexture, 0).x);
    for (int c = 0; c < frame.shadowCascades; c++) {
        vec4 projected = frame.shadowMatrices[c] * vec4(position, 1.0);
        vec2 uv = projected.xy * 0.5 + 0.5;
        if (any(lessThan(uv, vec2(3.0 * texel))) || any(greaterThan(uv, vec2(1.0 - 3.0 * texel)))
            || projected.z <= 0.0 || projected.z >= 1.0) {
            continue;
        }

        // Reversed-Z: the point is lit when it's at least as near the light as the map.
        float reference = projected.z + 2.0 * texel * frame.shadowDepthScales[c];
        float lit = 0.0;
        for (int i = 0; i < SHADOW_TAPS; i++) {
            lit += texture(shadowCompareTexture, vec4(uv + ShadowTaps[i] * texel, float(c), reference));
        }

        // Shadows fade out towards their furthest reach, as they do on surfaces.
        float distance = length(position - frame.cameraPosition.xyz);
        float fadeOut = frame.shadowFade.x < frame.shadowFade.y
            ? smoothstep(frame.shadowFade.x, frame.shadowFade.y, distance) : 0.0;
        return mix(lit / float(SHADOW_TAPS), 1.0, fadeOut);
    }
    return 1.0;
}

// A direction turned by a quaternion. One that is all zero leaves it as it is.
vec3 turnedBy(vec4 q, vec3 v) {
    return v + 2.0 * cross(q.xyz, cross(q.xyz, v) + q.w * v);
}

void main() {
    vec2 corner = Corners[gl_VertexIndex];
    float rotation = inShape.x;
    float c = cos(rotation);
    float s = sin(rotation);
    vec2 turned = vec2(c * corner.x - s * corner.y, s * corner.x + c * corner.y);

    // A flat one lies on the ground, facing up, with its top towards -z, then turned by its
    // facing. Must match Particle.Flat.
    bool lying = (inSprite.y & 4) != 0;
    vec3 right = lying ? turnedBy(inFacing, vec3(1.0, 0.0, 0.0)) : camera.right.xyz;
    vec3 up = lying ? turnedBy(inFacing, vec3(0.0, 0.0, -1.0)) : camera.up.xyz;
    outFacing = turnedBy(inFacing, vec3(0.0, 1.0, 0.0));

    outColor = inColor;
    vec3 position;
    if ((inSprite.y & 64) != 0) {
        // A ribbon's segment: a strip from here back to the particle born before it, as wide and opaque as each end,
        // turned about its length to face the camera. One that reaches nowhere folds to a point and draws nothing.
        // The side is the way to the camera crossed with the length, which keeps the corners turning the way a
        // sprite's do, so the strip faces front whichever way it runs. Must match Particle.Ribbon.
        bool far = corner.x > 0.0;
        vec3 end = inPositionSize.xyz + (far ? inStretch : vec3(0.0));
        vec3 side = cross(frame.cameraPosition.xyz - end, inStretch);
        float reach = length(side);
        side = reach > 0.0 ? side / reach : vec3(0.0);
        position = end + side * corner.y * 0.5 * (far ? inFacing.x : inPositionSize.w);
        outColor.a = far ? inFacing.y : inColor.a;
        turned = vec2(0.0);
    } else {
        vec2 stretch = vec2(dot(inStretch, right), dot(inStretch, up));
        float travel = length(stretch);
        if (travel > 0.0) {
            vec2 axis = stretch / travel;
            turned = axis * turned.x * (1.0 + travel / inPositionSize.w) + vec2(-axis.y, axis.x) * turned.y;
        }

        position = inPositionSize.xyz + (right * turned.x + up * turned.y) * inPositionSize.w * 0.5;
    }

    outCorner = corner;
    outScreenCorner = turned;
    outPosition = position;
    outPuff = vec3(inPositionSize.w, inShape.y, inShape.z);
    outSpriteUv = inSpriteUv;
    outSprite = inSprite.xy;

    outSunlight = 1.0;
    for (int i = 0; i < frame.lightCount; i++) {
        if (frame.lights[i].direction.w > 0.5) {
            outSunlight = sunlightAt(position);
        }
    }

    gl_Position = frame.viewProjection * vec4(position, 1.0);
}
