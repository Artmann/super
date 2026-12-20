#version 460
#extension GL_GOOGLE_include_directive : require
#include "surface.glsl"
#include "pond_waves.glsl"

// The pond's water: dark and smooth, so it mirrors the sky and the firs. A vertex part doesn't change a mesh's
// normals, so the normal is worked out here from the same ripples that pond.surface.vert lifts the water by.
// shaderParameters[0].x is how tall the ripples are, in metres.
void main() {
    Material material = materials[draw.material];
    vec3 wave = pondWave(inPosition.xz, frame.time, material.shaderParameters[0].x);

    Surface surface;
    // Lighter on the crests, as if the light caught them.
    surface.baseColor = material.baseColor.rgb * (1.0 + wave.x * 6.0);
    surface.metallic = 0.0;
    surface.roughness = material.roughness;
    surface.normal = normalize(vec3(-wave.y, 1.0, -wave.z));
    surface.emissive = vec3(0.0);
    surface.clearcoat = 0.0;
    writeSurface(surface);
}
