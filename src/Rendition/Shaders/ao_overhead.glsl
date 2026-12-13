// What stands over a point, seen in the sun's shadow map, for ao.frag. It needs the occlusion's constants and
// shadowDepthTexture declared before it.

// Share of the shadow map to search around a point, and how close a blocker can be
// before it counts as the surface itself.
const float OVERHEAD_RADIUS = 0.08;
const float OVERHEAD_BIAS = 0.008;
const float OVERHEAD_STRENGTH = 0.75;
const int OVERHEAD_SAMPLES = 8; // Points over the disc, of which a frame takes occlusion.overheadTaps.

// The camera can't see the underside of a car, but the light can. The shadow map's
// first cascade shows how much stands over a point, which dims the soft light
// reaching the ground. Only called while there is a sun shadow this frame: without one, the map and its matrix still
// hold the last frame that had one.
//
// A frame that is averaged with those before it takes only some of the disc's points: every few, starting at a
// different one each frame, which turn picks from 0 to 1, so the average still gathers all of them.
float overheadOcclusion(vec3 position, vec3 n, float rotation, float turn) {
    vec4 projected = frame.shadowMatrices[0] * vec4(position + n * frame.parameters.w, 1.0);
    vec2 uv = projected.xy * 0.5 + 0.5;
    if (projected.z <= 0.0 || projected.z >= 1.0) {
        return 0.0;
    }

    // The light rarely looks straight down, so a surface's depth changes across the map.
    // Following its slope stops a flat floor from counting as its own blocker. The slope comes from two directions
    // along the surface: the map scales its depth and its width apart, so a normal can't be carried through its matrix.
    vec3 tangent = normalize(cross(n, abs(n.y) < 0.99 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0)));
    mat3 toMap = mat3(frame.shadowMatrices[0]);
    vec3 facing = normalize(cross(toMap * tangent, toMap * cross(n, tangent)));
    vec2 slope = -facing.xy * 2.0 / (sign(facing.z) * max(abs(facing.z), 0.02));

    int every = OVERHEAD_SAMPLES / occlusion.overheadTaps;
    int first = min(int(turn * float(every)), every - 1);
    float blocked = 0.0;
    for (int i = first; i < OVERHEAD_SAMPLES; i += every) {
        vec2 offset = diskSample(i, OVERHEAD_SAMPLES, rotation) * OVERHEAD_RADIUS;
        vec2 sampleUv = uv + offset;
        bool insideMap = all(greaterThan(sampleUv, vec2(0.0))) && all(lessThan(sampleUv, vec2(1.0)));

        // The map holds 0 where nothing was drawn. Near its far limit the surface's expected
        // depth can dip below that, and empty space must not count as a blocker.
        float surfaceDepth = max(projected.z + dot(offset, slope) + OVERHEAD_BIAS * frame.shadowDepthScales.x, 0.0);
        if (insideMap && texture(shadowDepthTexture, vec3(sampleUv, 0.0)).r > surfaceDepth) {
            blocked += 1.0;
        }
    }
    return blocked / float(occlusion.overheadTaps) * max(n.y, 0.0);
}
