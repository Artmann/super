// The material table and every material's textures, group 1, for the stages that draw with a material.
#ifndef MATERIAL_BINDINGS_GLSL
#define MATERIAL_BINDINGS_GLSL

#include "material_data.glsl"

#ifndef SUPER_WEB
#include "texture_table.glsl"
TEXTURE_TABLE_DECLARED(1)
TEXTURE_ARRAYS_DECLARED(1)
#endif
#include "material_textures.glsl"
layout(std430, set = 1, binding = 1) readonly buffer Materials {
    Material materials[];
};

#endif
