// The material table and every material's textures, group 1, for the stages that draw with a material.
#ifndef MATERIAL_BINDINGS_GLSL
#define MATERIAL_BINDINGS_GLSL

#include "material_data.glsl"

#ifndef SUPER_WEB
layout(set = 1, binding = 0) uniform sampler2D textures[];
layout(set = 1, binding = 2) uniform sampler2DArray textureArrays[];
#endif
#include "material_textures.glsl"
layout(std430, set = 1, binding = 1) readonly buffer Materials {
    Material materials[];
};

#endif
