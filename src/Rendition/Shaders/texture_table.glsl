// The renderer's texture table, textures[], and the material's texture arrays, textureArrays[], on the desktop: write
// TEXTURE_TABLE_DECLARED(group) and TEXTURE_ARRAYS_DECLARED(group) where a shader declares them, binding 0 and 2 of the
// group, and read a slot with TABLE_TEXTURE(slot) and TABLE_ARRAY(slot), each a sampler2D or sampler2DArray.
//
// On Vulkan each slot is a texture and its sampler together, so these are the arrays as they are. Direct3D 12 keeps
// textures and samplers in heaps of their own, so there a slot is a texture in one array without a size and its
// sampler, repeating, clamped or nearest as the table wrote it, in another. Each table has a space of its own, 16 and
// 17, as an array without a size covers every register from its own on, and the renderer binds them itself.
#ifndef TEXTURE_TABLE_GLSL
#define TEXTURE_TABLE_GLSL

#ifdef SUPER_D3D12
#define TEXTURE_TABLE_DECLARED(group) \
    layout(set = 16, binding = 0) uniform texture2D tableTextures[]; \
    layout(set = 16, binding = 1) uniform sampler tableSamplers[];
#define TEXTURE_ARRAYS_DECLARED(group) \
    layout(set = 17, binding = 0) uniform texture2DArray tableArrays[]; \
    layout(set = 17, binding = 1) uniform sampler tableArraySamplers[];
#define TABLE_TEXTURE(slot) sampler2D(tableTextures[slot], tableSamplers[slot])
#define TABLE_ARRAY(slot) sampler2DArray(tableArrays[slot], tableArraySamplers[slot])
#else
#define TEXTURE_TABLE_DECLARED(group) layout(set = group, binding = 0) uniform sampler2D textures[];
#define TEXTURE_ARRAYS_DECLARED(group) layout(set = group, binding = 2) uniform sampler2DArray textureArrays[];
#define TABLE_TEXTURE(slot) textures[slot]
#define TABLE_ARRAY(slot) textureArrays[slot]
#endif

#endif
