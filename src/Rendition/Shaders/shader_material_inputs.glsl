// Material inputs available in opaque and transparent surface shaders.
vec4 shaderParameter(int slot) {
    return materials[draw.material].shaderParameters[slot];
}

// The material's shader texture in the given slot, 0 to 3. Unset slots read white.
vec4 shaderTexture(int slot, vec2 uv) {
#ifdef SUPER_WEB
    return shaderTextureAt(slot, uv, frame.mipBias);
#else
    return texture(textures[materials[draw.material].shaderTextures[slot]], uv, frame.mipBias);
#endif
}

// One layer of the material's shader texture array in the given slot, 0 to 3. Layers
// blend when the layer number is fractional. Unset slots read white.
vec4 shaderLayer(int slot, vec2 uv, float layer) {
#ifdef SUPER_WEB
    return shaderArrayAt(slot, vec3(uv, layer), frame.mipBias);
#else
    return texture(textureArrays[materials[draw.material].shaderArrays[slot]], vec3(uv, layer), frame.mipBias);
#endif
}

// A game-defined value shared by every material in this frame, 0 to 7.
vec4 shaderFrameValue(int slot) {
    return slot >= 0 && slot < 8 ? frame.shaderFrameValues[slot] : vec4(0.0);
}

// A game-defined texture shared by every material in this frame, 0 to 3.
vec4 shaderFrameTexture(int slot, vec2 uv) {
#ifdef SUPER_WEB
    return vec4(1.0);
#else
    if (slot < 0 || slot >= 4) {
        return vec4(1.0);
    }
    return texture(textures[nonuniformEXT(frame.shaderFrameTextures[slot])], uv, frame.mipBias);
#endif
}
