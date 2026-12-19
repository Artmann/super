// Shared by the depth of field passes. Needs common.glsl first.

// Must match DepthOfFieldConstants in Passes/DepthOfFieldPass.cs.
#include "constants.glsl"
layout(CONSTANTS) uniform Lens {
    float focusDistance;    // Metres in front of the camera.
    float pixelsAtInfinity; // The circle's width in scene pixels for a point at the horizon.
    float maxRadius;        // The widest circle's radius, in scene pixels.
    float tiltCenter;       // The middle of a tilt-shift's sharp band, as a share of the height from the top.
    float tiltHalfWidth;    // Half the band's height, as a share of the height.
    float tiltPixels;       // The radius gained per picture height beyond the band; 0 without a tilt-shift.
    float unused0;
    float unused1;
} lens;

// How far in front of the camera a pixel is, along its view, or -1 for the sky.
float viewDistance(vec2 uv, float depth) {
    if (depth == 0.0) {
        return -1.0;
    }

    vec4 world = frame.inverseViewProjection * vec4(uv * 2.0 - 1.0, depth, 1.0);
    world /= world.w;
    return -(frame.view * vec4(world.xyz, 1.0)).z;
}

// The thin lens circle's radius in scene pixels: f/N * |d - s| / d * f / (s - f), worked out on the CPU
// up to the |d - s| / d part. Negative in front of the focus, positive behind it.
float circleRadius(vec2 uv, float depth) {
    if (lens.tiltPixels > 0.0) {
        // A tilt-shift goes by height on the screen, not depth. Below the band counts as in front of the focus and
        // above it as behind, as in a picture looking down on a town, so what's low spreads over what's above it.
        float below = uv.y - lens.tiltCenter;
        float beyond = max(abs(below) - lens.tiltHalfWidth, 0.0);
        return clamp(-sign(below) * beyond * lens.tiltPixels, -lens.maxRadius, lens.maxRadius);
    }

    float metres = viewDistance(uv, depth);
    float away = metres < 0.0 ? 1.0 : (metres - lens.focusDistance) / max(metres, 1e-4);
    return clamp(0.5 * lens.pixelsAtInfinity * away, -lens.maxRadius, lens.maxRadius);
}

// How much of a blurred layer shows for a circle this wide, in scene pixels: none below a quarter of a
// pixel, all from one and a half. A circle that small hardly blurs, so it fades in rather than
// switching the half-size layer on at once.
float layerShare(float radius) {
    return smoothstep(0.25, 1.5, radius);
}
