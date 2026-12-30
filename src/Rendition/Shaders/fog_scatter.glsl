// Shared by the fog scattering passes. Needs common.glsl, sky.glsl and fog.glsl first.

// How far off the sky counts as, in metres, so the horizon and the sun blur in the fog in front of them.
const float SKY_DISTANCE = 1000.0;

// The share of the light at a pixel that the fog in front of it turned aside, from 0 in clear air to 1.
float scatteredShare(vec2 uv, float depth) {
    vec3 position;
    if (depth == 0.0) {
        vec3 origin;
        vec3 along;
        volumetricRay(uv, origin, along);
        position = origin + normalize(along) * SKY_DISTANCE;
    } else {
        vec4 world = frame.inverseViewProjection * vec4(uv * 2.0 - 1.0, depth, 1.0);
        position = world.xyz / world.w;
    }

    return clamp(1.0 - fogKept(position), 0.0, 1.0);
}
