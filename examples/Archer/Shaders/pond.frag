#version 460
#extension GL_GOOGLE_include_directive : require
#include "surface.glsl"
#include "pond_waves.glsl"

// The pond's water. It is drawn as a solid surface, so it gets the firs' and the sky's reflections, and it only looks
// clear: the bed shows through the shallows because the colour is worked out from how deep the water is here.
// A vertex part doesn't change a mesh's normals, so the normal is worked out from the same swell that
// pond.surface.vert lifts the water by, plus fine ripples too small for the mesh.
// shaderParameters[0] holds the swell's height in metres, how steep the wind's ripples are, and how far the water lies
// below the ground. [1] holds the pond's middle in x and z, its radius and the depth of its hollow. [2] is the bed's colour.

// Fine ripples the wind raises: short waves fanned round the wind's direction. Returns how steeply they climb along x and z.
vec2 windRipples(vec2 at, float time, float steepness) {
    const vec2 directions[5] = vec2[5](vec2(0.94, 0.35), vec2(0.75, 0.66), vec2(0.99, -0.1), vec2(0.55, 0.83), vec2(0.9, -0.44));
    const float lengths[5] = float[5](0.47, 0.33, 0.24, 0.19, 0.14);

    vec2 slope = vec2(0.0);
    for (int i = 0; i < 5; i++) {
        float turns = 6.2832 / lengths[i];
        float phase = dot(directions[i], at) * turns - time * sqrt(9.8 * turns) * 0.5 + float(i) * 1.7;
        slope += cos(phase) * directions[i];
    }
    return slope * steepness * 0.45;
}

void main() {
    Material material = materials[draw.material];
    vec4 waves = material.shaderParameters[0];
    vec2 at = inPosition.xz;
    float depth = pondDepth(at, material.shaderParameters[1], waves.z);
    float open = smoothstep(0.0, 0.2, depth);

    // The wind comes in gusts, which ruffle patches of the water and leave the rest a mirror. The shallows stay calm.
    vec2 wind = vec2(0.94, 0.35);
    float gust = smoothstep(0.35, 0.7, worldNoise(vec3(at * 0.45 - wind * frame.time * 0.35, frame.time * 0.05)));
    float ruffled = gust * open;
    vec3 swell = pondSwell(at, frame.time, waves.x);
    vec2 slope = swell.yz + windRipples(at, frame.time, waves.y) * ruffled;

    // Light dies away in the water, red first, so the bed fades into the silt's dark green within a few hand-widths.
    vec3 clear = exp(-max(depth, 0.0) * vec3(9.0, 6.0, 7.0));

    Surface surface;
    surface.baseColor = mix(material.baseColor.rgb, material.shaderParameters[2].rgb, clear);
    surface.metallic = 0.0;
    surface.roughness = mix(material.roughness, 0.14, ruffled);
    surface.normal = normalize(vec3(-slope.x, 1.0, -slope.y));
    surface.emissive = vec3(0.0);
    surface.clearcoat = 0.0;
    writeSurface(surface);
}
