// What the passes that walk rays through the depth buffer share: contact shadows in lighting.frag, the traced
// reflections in reflections.frag, the ambient occlusion in ao.frag and ao_blur.frag, and the lighting's reading of
// them. Needs common.glsl first.
#ifndef SCREEN_TRACE_GLSL
#define SCREEN_TRACE_GLSL

// The clear lacquer over car paint is very smooth and reflects like glass.
const float CLEARCOAT_ROUGHNESS = 0.06;
const vec3 CLEARCOAT_F0 = vec3(0.04);

// Surfaces rougher than this aren't traced: their reflection is too blurred to tell from the probes'.
const float TRACE_MAX_ROUGHNESS = 0.45;

// How far a point is behind what the camera sees there. Under perspective, clip z is the
// same everywhere and reversed-Z stores clip z / w, so dividing recovers the distance of
// the stored surface. Under orthographic, w is always 1 and depth is even, so the
// difference only needs scaling by how much depth one world unit is worth.
float gapBehind(mat4 m, vec4 clip, float stored);

float depthGap(sampler2D depthTexture, vec4 clip, out vec2 uv) {
    uv = clip.xy / clip.w * 0.5 + 0.5;
    float stored = texture(depthTexture, uv).r;
    if (stored <= 0.0) {
        return -1.0;
    }

    return gapBehind(frame.viewProjection, clip, stored);
}

// The same for a depth already read, above 0, and any camera: m is the camera's view and projection, which clip
// was made with.
float gapBehind(mat4 m, vec4 clip, float stored) {
    bool parallel = m[0][3] == 0.0 && m[1][3] == 0.0 && m[2][3] == 0.0;
    if (parallel) {
        return (stored - clip.z) / length(vec3(m[0][2], m[1][2], m[2][2]));
    }

    return clip.w - clip.z / stored;
}

// The same for four points at once, by the z and w of each one's clip position, and a depth for each.
vec4 gapsBehind(mat4 m, vec4 z, vec4 w, vec4 stored) {
    bool parallel = m[0][3] == 0.0 && m[1][3] == 0.0 && m[2][3] == 0.0;
    return parallel ? (stored - z) / length(vec3(m[0][2], m[1][2], m[2][2])) : w - z / stored;
}

// Where the camera's ray through this pixel crosses the puddles' water level. The depth
// buffer holds the ground under the water, and a reflection traced from there would run
// straight into the sides of its own hollow. Two points along the pixel's ray, at its depth
// and nearer, give the ray under any projection.
vec3 onWaterSurface(vec4 clip, vec3 ground) {
    vec4 nearer = frame.inverseViewProjection * vec4(clip.xy, min(clip.z * 2.0 + 1e-4, 1.0), 1.0);
    vec3 towardsCamera = nearer.xyz / nearer.w - ground;
    float rise = frame.puddles.x - ground.y;
    if (rise <= 0.0 || towardsCamera.y <= 1e-6) {
        return ground;
    }

    return ground + towardsCamera * (rise / towardsCamera.y);
}

// How much of a surface's reflection is traced on screen instead of read from the probes: all of it for a smooth
// surface, fading to none at TRACE_MAX_ROUGHNESS. Coated surfaces are traced for their mirror-like coat, which then
// serves both layers. reflections.frag traces where this is above 0, and the lighting weighs what it traced by it.
float traceStrength(float roughness, float clearcoat) {
    if (isOff(OFF_REFLECTIONS) || isOff(OFF_SPECULAR) || frame.historyValid == 0) {
        return 0.0;
    }

    return clearcoat > 0.0 ? 1.0 : 1.0 - smoothstep(TRACE_MAX_ROUGHNESS * 0.5, TRACE_MAX_ROUGHNESS, roughness);
}

// At half resolution one pixel of each block of four is traced, a different one each frame, so over four frames
// every pixel has had its own ray and anti-aliasing blends them into a full picture. Reflections and ambient
// occlusion both work this way.
ivec2 tracedCorner() {
    int turn = frame.frameNumber & 3;
    return ivec2(turn & 1, (turn >> 1) ^ (turn & 1));
}

// The screen pixel that a cell of a half-resolution target traces this frame.
ivec2 tracedPixel(ivec2 cell, ivec2 screenSize) {
    return min(cell * 2 + tracedCorner(), screenSize - 1);
}

// The same for a target scale times smaller than the screen each way, 2 or 4. At 4 a cell stands for a block of
// sixteen: the frames go round its four quarters as they go round a block of four, and each round takes the next
// pixel of every quarter. So any four frames in a row are spread over the whole block, and sixteen visit every pixel.
ivec2 tracedCorner(int scale) {
    ivec2 corner = tracedCorner();
    if (scale <= 2) {
        return corner;
    }

    int round = (frame.frameNumber >> 2) & 3;
    return corner * 2 + ivec2(round & 1, (round >> 1) ^ (round & 1));
}

// The screen pixel that a cell of such a target traces this frame.
ivec2 tracedPixel(ivec2 cell, ivec2 screenSize, int scale) {
    return min(cell * scale + tracedCorner(scale), screenSize - 1);
}

// How many frames ao_temporal.frag averages the occlusion over at a scale: 8, or as many as tracedPixel takes to visit
// every pixel of a block where that is more, 16 at a scale of 4. With fewer, something smaller than a block, such as a
// crease seen from far off, is traced in only some of the frames averaged, and the average swings with which.
float occlusionFrames(int scale) {
    return float(max(scale * scale, 8));
}

#endif
