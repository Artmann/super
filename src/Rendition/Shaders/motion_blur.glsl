// Shared by the motion blur passes. Needs common.glsl first.

// Must match MotionBlurConstants in Passes/MotionBlurConstants.cs.
#include "constants.glsl"
layout(CONSTANTS) uniform Blur {
    float shutter;     // The share of a frame the shutter is open: the shutter angle over 360.
    float maxLength;   // The longest streak, in scene pixels: two tiles.
    float tileSize;    // A tile's side, in scene pixels, a whole number of 8-pixel blocks.
    float objectsOnly; // 1 to leave the camera's own motion out.
} blur;

// A motion this long or longer is gbuffer_marks.glsl's mark for a point that was behind last frame's camera.
const float MOTION_MARK = 30000.0;

// The camera's own motion at a point on the screen, in scene pixels from now back to last frame, as Passes/Motion.cs
// encodes motion, worked out as taa.frag and fsr_motion.frag do. Depth 0 is the horizon, a direction that only the
// camera's turn moves. Zero for a point that was behind last frame's camera, which streaks nowhere it could be seen.
vec2 cameraMotion(vec2 uv, float depth) {
    vec2 ndc = uv * 2.0 - 1.0;
    vec4 before = frame.previousViewProjection * (frame.inverseViewProjection * vec4(ndc, depth, 1.0));
    if (!(before.w > 0.0)) {
        return vec2(0.0);
    }

    return (before.xy / before.w - (ndc - frame.finish.zw)) * 0.5 * frame.screen.xy;
}

// A point's streak, in scene pixels, from its motion and depth: the shutter's share of how far it moved, less the
// camera's own motion when that's left out, and no longer than the longest streak. The sky wrote no motion, so it
// takes the camera's. Its direction doesn't matter, since the blur spreads both ways.
vec2 streak(vec2 uv, vec2 motion, float depth) {
    vec2 moved = depth > 0.0 ? motion : cameraMotion(uv, 0.0);
    if (!(length(moved) < MOTION_MARK)) {
        return vec2(0.0);
    }

    if (blur.objectsOnly > 0.5) {
        moved -= cameraMotion(uv, depth);
    }

    vec2 shuttered = moved * blur.shutter;
    float size = length(shuttered);
    return size > blur.maxLength ? shuttered * (blur.maxLength / size) : shuttered;
}

// The longer of two streaks.
vec2 longer(vec2 a, vec2 b) {
    return dot(b, b) > dot(a, a) ? b : a;
}

// How far in front of the camera a point is, along its view, in metres. The sky is as far as anything gets.
float blurDistance(vec2 uv, float depth) {
    if (depth == 0.0) {
        return 1e30;
    }

    vec4 world = frame.inverseViewProjection * vec4(uv * 2.0 - 1.0, depth, 1.0);
    world /= world.w;
    return -(frame.view * vec4(world.xyz, 1.0)).z;
}
