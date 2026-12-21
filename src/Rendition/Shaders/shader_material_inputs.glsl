// Material inputs available in opaque and transparent surface shaders, and in a surface shader's vertex part.
// A vertex has no screen derivatives to pick a mip level by, so there textures are read at their finest.
#ifdef SURFACE_VERTEX
#define SHADER_SAMPLE(image, at) textureLod(image, at, 0.0)
#else
#define SHADER_SAMPLE(image, at) texture(image, at, frame.mipBias)
#endif

vec4 shaderParameter(int slot) {
    return materials[draw.material].shaderParameters[slot];
}

// The material's shader texture in the given slot, 0 to 3. Unset slots read white.
vec4 shaderTexture(int slot, vec2 uv) {
#ifdef SUPER_WEB
    return shaderTextureAt(slot, uv, frame.mipBias);
#else
    return SHADER_SAMPLE(TABLE_TEXTURE(materials[draw.material].shaderTextures[slot]), uv);
#endif
}

// One layer of the material's shader texture array in the given slot, 0 to 3. Layers
// blend when the layer number is fractional. Unset slots read white.
vec4 shaderLayer(int slot, vec2 uv, float layer) {
#ifdef SUPER_WEB
    return shaderArrayAt(slot, vec3(uv, layer), frame.mipBias);
#else
    return SHADER_SAMPLE(TABLE_ARRAY(materials[draw.material].shaderArrays[slot]), vec3(uv, layer));
#endif
}

// A game-defined value shared by every material in this frame, 0 to 7.
vec4 shaderFrameValue(int slot) {
    return slot >= 0 && slot < 8 ? frame.shaderFrameValues[slot] : vec4(0.0);
}

// The game's data for this frame's surface shaders: the storage buffer it gave as the frame's data, as vec4s.
#ifndef SUPER_WEB
layout(std430, set = 0, binding = 16) readonly buffer ShaderData {
    vec4 value[];
} shaderData;
#endif

// One vec4 of the frame's data, by its place in the buffer. Past the end, and in the browser, it reads zero.
vec4 shaderFrameData(int index) {
#ifdef SUPER_WEB
    return vec4(0.0);
#else
    return index >= 0 && index < shaderData.value.length() ? shaderData.value[index] : vec4(0.0);
#endif
}

// A game-defined texture shared by every material in this frame, 0 to 7.
vec4 shaderFrameTexture(int slot, vec2 uv) {
#ifdef SUPER_WEB
    return vec4(1.0);
#else
    if (slot < 0 || slot >= 8) {
        return vec4(1.0);
    }
    return SHADER_SAMPLE(TABLE_TEXTURE(nonuniformEXT(frame.shaderFrameTextures[slot >> 2][slot & 3])), uv);
#endif
}

// One texel of a frame texture exactly as it was written, with nothing blended in: for bytes that hold packed values.
// The texel must be inside the texture.
vec4 shaderFrameTexel(int slot, ivec2 texel) {
#ifdef SUPER_WEB
    return vec4(1.0);
#else
    if (slot < 0 || slot >= 8) {
        return vec4(1.0);
    }
    return texelFetch(TABLE_TEXTURE(nonuniformEXT(frame.shaderFrameTextures[slot >> 2][slot & 3])), texel, 0);
#endif
}
