// What every copy drawn this frame has of its own, one after another: its model matrix and how it
// swims. An instanced draw of copies that look the same starts at its own place, so
// gl_InstanceIndex, which counts from the draw's first instance, picks this copy's.
// Filled by InstanceBuffer in Vulkan/InstanceBuffer.cs, from SceneDraws.Record, and must match
// GpuInstance there.
struct Instance {
    mat4 model;
    vec4 swim; // amplitude, body length and phase; w is the copy's fade: see instanceFade()
};

layout(std430, set = 0, binding = 2) readonly buffer Instances {
    Instance copies[];
} instances;

mat4 instanceModel() {
    return instances.copies[gl_InstanceIndex].model;
}

// The copy's swim, as amplitude, body length and phase: see swim in common.glsl. Each fish of a shoal
// is at its own point in the stroke, so this is the copy's and not the draw's.
vec3 instanceSwim(int firstBone) {
    return firstBone == -2 ? vec3(0.0) : instances.copies[gl_InstanceIndex].swim.xyz;
}

// DrawOrder.PerInstanceSkin: the phase of a non-swimming copy holds its first bone.
int instanceFirstBone(int firstBone) {
    return firstBone == -2 ? int(instances.copies[gl_InstanceIndex].swim.z) : firstBone;
}

// How much of the copy is drawn, as DrawSelection set it: 0 draws it whole, a share above 0 keeps
// pixels whose noise is below it, and one below 0 keeps the top of the noise, so a finer version
// fading in fills just the pixels the coarser one fading out leaves. See "Fades" in docs/design/rendition.md.
float instanceFade() {
    return instances.copies[gl_InstanceIndex].swim.w;
}

// Where each copy stood last frame, beside its matrix above, for motion vectors. With no last frame,
// history is 0 and the rest holds this frame's placing. Must match PreviousInstance in Passes/Motion.cs.
struct PreviousInstance {
    mat4 model;
    vec3 swim;      // amplitude, body length and phase
    int firstBone;  // where last frame's skin matrices start, or -1 for no skin
    int history;    // 1 when the copy has a last frame
    int pad0;
    int pad1;
    int pad2;
};

layout(std430, set = 0, binding = 9) readonly buffer PreviousInstances {
    PreviousInstance copies[];
} previousInstances;

PreviousInstance previousInstance() {
    return previousInstances.copies[gl_InstanceIndex];
}

// Where each copy reads its baked light, beside its matrix above. Must match GpuLightmapRect in Vulkan/InstanceBuffer.cs.
struct LightmapRect {
    vec4 scaleOffset; // xy scale and zw offset from the second uv to 0 to 1 on the page
    ivec4 textures;   // bindless irradiance, direction and shadow mask, then the page; -1 for no lightmap
    ivec4 chunk;      // x: the copy's placed chunk in chunks.glsl, relit by the frame's sky and suns, or -1 for none
};

layout(std430, set = 0, binding = 10) readonly buffer LightmapRects {
    LightmapRect rects[];
} lightmapRects;

LightmapRect lightmapRect() {
    return lightmapRects.rects[gl_InstanceIndex];
}
