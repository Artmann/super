// Where the renderer's texture table, textures[], and the material's texture arrays, textureArrays[], are bound on the
// desktop: write layout(TEXTURE_TABLE(group)) and layout(TEXTURE_ARRAYS(group)), for binding 0 and 2 of the group.
#ifndef TEXTURE_TABLE_GLSL
#define TEXTURE_TABLE_GLSL

#ifdef SUPER_D3D12
// An unbounded array in Direct3D 12 covers every register from its own on, so each has a space of its own there.
#define TEXTURE_TABLE(group) set = 16, binding = 0
#define TEXTURE_ARRAYS(group) set = 17, binding = 0
#else
#define TEXTURE_TABLE(group) set = group, binding = 0
#define TEXTURE_ARRAYS(group) set = group, binding = 2
#endif

#endif
