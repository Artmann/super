#version 460
#extension GL_GOOGLE_include_directive : require
#include "common.glsl"
#include "sampling.glsl"

layout(location = 0) in vec2 inUv;

// The lit scene, at the scene's size, which a render scale below 1 makes smaller than the picture drawn here.
layout(set = 1, binding = 0) uniform sampler2D currentTexture;
// Last frame's picture, the size of the one drawn here.
layout(set = 1, binding = 1) uniform sampler2D historyTexture;
layout(set = 1, binding = 2) uniform sampler2D depthTexture;
layout(set = 1, binding = 3) uniform sampler2D motionTexture; // see Passes/Motion.cs

layout(location = 0) out vec4 outColor;

const float HISTORY_WEIGHT = 0.92;

// How wide, in pixels, the filter each frame's sample is weighed by as it lands. Every frame the pixel is sampled
// somewhere else within it, and taken evenly the samples average the whole pixel's square, a box filter that softens
// fine detail such as mortar lines and mouldings. Weighed by how near the pixel's middle each fell, a narrow Gaussian,
// the picture gathers mostly what lies at the middle and keeps more of that detail, its edges still smoothed by the
// samples further out.
const float SAMPLE_SPREAD = 0.3;

// The Gaussian's average over the pixel's square, which the jitter covers evenly: dividing by it keeps the blend's
// weight on the current frame the same on average, so the picture settles no slower.
const float SAMPLE_MEAN = 0.4625;

// How far history may stray from this frame's nearby pixels, in standard deviations.
const float HISTORY_TOLERANCE = 1.25;

// How far, in pixels, a surface's own motion may differ from the camera's before it counts as moving by itself: a
// hundredth of a pixel, plus what 16-bit floats lose of a large motion.
const float MOTION_TOLERANCE = 0.01;
const float MOTION_PRECISION = 1.0 / 512.0;

// Averaging raw HDR lets one very bright pixel dominate, so edges next to bright
// surfaces stay jagged. Blending in this squeezed range keeps them smooth.
vec3 squeeze(vec3 color) {
    return color / (1.0 + max(color.r, max(color.g, color.b)));
}

vec3 unsqueeze(vec3 color) {
    return color / max(1.0 - max(color.r, max(color.g, color.b)), 1e-3);
}

// Catmull-Rom lookup. Plain blending would soften the picture a little every frame.
vec3 sampleHistory(vec2 uv) {
    return catmullRom(historyTexture, uv);
}

// The error function for x of 0 or more, to 1.5e-7 (Abramowitz and Stegun 7.1.26).
float erfOf(float x) {
    float t = 1.0 / (1.0 + 0.3275911 * x);
    float poly = t * (0.254829592 + t * (-0.284496736 + t * (1.421413741 + t * (-1.453152027 + t * 1.061405429))));
    return 1.0 - poly * exp(-x * x);
}

// The Gaussian's average along one side of a square reaching some pixels each way from its middle, as a share of its
// average along one pixel's side.
float sideShare(float reach) {
    float scale = 1.0 / (SAMPLE_SPREAD * sqrt(2.0));
    return (erfOf(reach * scale) / reach) / (erfOf(0.5 * scale) / 0.5);
}

// Temporal anti-aliasing: the camera shifts by less than a pixel each frame, so blending
// with where this surface was on screen last frame averages many samples per pixel.
// Below a render scale of 1 the picture is drawn at the window's size from a smaller scene: each frame's samples
// land on different window pixels, and together they fill in the detail one frame alone is too coarse to hold.
void main() {
    ivec2 sceneSize = textureSize(currentTexture, 0);
    vec2 scene = vec2(sceneSize);
    // How many of this picture's pixels one scene pixel covers each way: 1 unless TAA upscales.
    vec2 pictureScale = vec2(textureSize(historyTexture, 0)) / scene;

    // Each scene pixel shows what lies the shift away from its middle, so a point shows where it is plus the shift.
    // This frame's sample nearest the pixel's middle is the scene pixel that point falls in.
    vec2 position = inUv * scene + frame.finish.zw * 0.5 * scene;
    ivec2 texel = clamp(ivec2(floor(position)), ivec2(0), sceneSize - 1);
    vec3 current = texelFetch(currentTexture, texel, 0).rgb;

    // Where there's no history, a picture larger than the scene shows the scene rebuilt by Catmull-Rom, which keeps
    // it sharper than a plain stretch. At the scene's own size the nearest sample is this pixel's own.
    bool upscaling = any(greaterThan(pictureScale, vec2(1.0)));
    vec3 alone = upscaling ? max(catmullRom(currentTexture, position / scene), vec3(0.0)) : current;
    if (frame.historyValid == 0) {
        outColor = vec4(alone, 1.0);
        return;
    }

    // Takes in the nearest surface around the pixel, so the edges of objects follow them.
    vec3 mean = vec3(0.0);
    vec3 meanSquared = vec3(0.0);
    float nearest = 0.0;
    ivec2 nearestTexel = texel;
    for (int y = -1; y <= 1; y++) {
        for (int x = -1; x <= 1; x++) {
            ivec2 at = clamp(texel + ivec2(x, y), ivec2(0), sceneSize - 1);
            vec3 color = squeeze(texelFetch(currentTexture, at, 0).rgb);
            mean += color;
            meanSquared += color * color;
            float depth = texelFetch(depthTexture, at, 0).r;
            if (depth > nearest) { // Reversed-Z: larger is nearer.
                nearest = depth;
                nearestTexel = at;
            }
        }
    }
    mean /= 9.0;
    meanSquared /= 9.0;

    // History has no shift of its own, so this frame's shift comes out of the lookup.
    // Left homogeneous, because the background sits at infinity.
    vec4 world = frame.inverseViewProjection * vec4(inUv * 2.0 - 1.0 + frame.finish.zw, nearest, 1.0);
    vec4 previous = frame.previousViewProjection * world;
    vec2 historyUv = previous.xy / previous.w * 0.5 + 0.5;
    bool behind = previous.w <= 0.0;

    // A surface that moved by itself, such as a walking figure or grass in the wind, follows its motion vector,
    // from the nearest surface around too. Where the motion is the camera's alone, worked out here for the same
    // pixel, the camera's reprojection above stands, so a still scene gives what it always has. The sky wrote no
    // motion, and is left to the camera.
    if (nearest > 0.0) {
        vec2 motion = texelFetch(motionTexture, nearestTexel, 0).xy;
        vec2 ndc = (vec2(nearestTexel) + 0.5) / scene * 2.0 - 1.0;
        vec4 surface = frame.previousViewProjection * (frame.inverseViewProjection * vec4(ndc, nearest, 1.0));
        vec2 cameraMotion = (surface.xy / surface.w - (ndc - frame.finish.zw)) * 0.5 * frame.screen.xy;
        if (surface.w > 0.0 && length(motion - cameraMotion) > MOTION_TOLERANCE + MOTION_PRECISION * length(cameraMotion)) {
            historyUv = inUv + motion / frame.screen.xy;
            behind = false;
        }
    }

    // Written so a motion that isn't a number falls back too.
    if (behind || !(all(greaterThanEqual(historyUv, vec2(0.0))) && all(lessThanEqual(historyUv, vec2(1.0))))) {
        outColor = vec4(alone, 1.0);
        return;
    }

    // History showing something this frame doesn't, such as a surface that moved away,
    // falls outside the range of nearby colours and gets pulled back in.
    vec3 spread = sqrt(max(meanSquared - mean * mean, vec3(0.0))) * HISTORY_TOLERANCE;
    vec3 history = clamp(squeeze(sampleHistory(historyUv)), mean - spread, mean + spread);

    // How far this frame's sample sits from the pixel's middle, in this picture's pixels. Upscaling, the samples
    // are further apart than the pixels, so one lands near a given pixel less often: the Gaussian's average over
    // the wider square they fall in keeps the blend's weight on the current frame the same on average.
    vec2 offset = (vec2(texel) + 0.5 - position) * pictureScale;
    vec2 reach = 0.5 * pictureScale;
    float sampleMean = upscaling ? SAMPLE_MEAN * sideShare(reach.x) * sideShare(reach.y) : SAMPLE_MEAN;
    float near = exp(-dot(offset, offset) / (2.0 * SAMPLE_SPREAD * SAMPLE_SPREAD)) / sampleMean;
    float weight = clamp((1.0 - HISTORY_WEIGHT) * near, 0.0, 1.0);
    outColor = vec4(unsqueeze(mix(history, squeeze(current), weight)), 1.0);
}
