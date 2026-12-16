// A material's textures, for the passes that draw with one. Include it where the shader declares textures[], the
// material table's textures.
//
// On the desktop every material's textures sit in that one bindless array, each with the sampler its edges call for,
// and MATERIAL_TEXTURE(m, slot) reads the one material m names in its slot, such as baseColorTexture. The web has no
// arrays of bindings, so there group 1 holds one material's textures, named for their slots, and MATERIAL_TEXTURE
// reads them by name. A stage has only 16 samplers, so the slots share three: materialSampler repeats, as every slot
// but two does on the desktop, and so do the shader textures and arrays; maskSampler clamps, as masks are atlases of
// islands; and occlusionSampler is the one the material's occlusion calls for, clamping on the second UV set and
// repeating on the first. The material table stays at binding 1, so a shader still reads its numbers by the draw's
// material.
//
// So a web draw binds the group of the material it draws, and draws with different materials can't share one call.
#ifndef MATERIAL_TEXTURES_GLSL
#define MATERIAL_TEXTURES_GLSL

#ifdef SUPER_WEB
layout(set = 1, binding = 2) uniform texture2D baseColorTexture;
layout(set = 1, binding = 3) uniform texture2D normalTexture;
layout(set = 1, binding = 4) uniform texture2D surfaceTexture;
layout(set = 1, binding = 5) uniform texture2D emissiveTexture;
layout(set = 1, binding = 6) uniform texture2D heightTexture;
layout(set = 1, binding = 7) uniform texture2D detailColorTexture;
layout(set = 1, binding = 8) uniform texture2D detailNormalTexture;
layout(set = 1, binding = 9) uniform texture2D maskTexture;
layout(set = 1, binding = 10) uniform texture2D occlusionTexture;
layout(set = 1, binding = 11) uniform texture2D shaderTexture0;
layout(set = 1, binding = 12) uniform texture2D shaderTexture1;
layout(set = 1, binding = 13) uniform texture2D shaderTexture2;
layout(set = 1, binding = 14) uniform texture2D shaderTexture3;
layout(set = 1, binding = 15) uniform texture2DArray shaderArray0;
layout(set = 1, binding = 16) uniform texture2DArray shaderArray1;
layout(set = 1, binding = 17) uniform texture2DArray shaderArray2;
layout(set = 1, binding = 18) uniform texture2DArray shaderArray3;
layout(set = 1, binding = 19) uniform sampler materialSampler;
layout(set = 1, binding = 20) uniform sampler maskSampler;
layout(set = 1, binding = 21) uniform sampler occlusionSampler;

// The sampler each slot reads with.
#define baseColorTextureSampler materialSampler
#define normalTextureSampler materialSampler
#define surfaceTextureSampler materialSampler
#define emissiveTextureSampler materialSampler
#define heightTextureSampler materialSampler
#define detailColorTextureSampler materialSampler
#define detailNormalTextureSampler materialSampler
#define maskTextureSampler maskSampler
#define occlusionTextureSampler occlusionSampler

#define MATERIAL_TEXTURE(m, slot) sampler2D(slot, slot##Sampler)

// The shader texture in a slot, 0 to 3, at a mip bias. A slot past 3 reads the first.
vec4 shaderTextureAt(int slot, vec2 uv, float bias) {
    if (slot == 1) {
        return texture(sampler2D(shaderTexture1, materialSampler), uv, bias);
    }

    if (slot == 2) {
        return texture(sampler2D(shaderTexture2, materialSampler), uv, bias);
    }

    if (slot == 3) {
        return texture(sampler2D(shaderTexture3, materialSampler), uv, bias);
    }

    return texture(sampler2D(shaderTexture0, materialSampler), uv, bias);
}

// The same, with the uv's screen derivatives given.
vec4 shaderTextureGrad(int slot, vec2 uv, vec2 uvX, vec2 uvY) {
    if (slot == 1) {
        return textureGrad(sampler2D(shaderTexture1, materialSampler), uv, uvX, uvY);
    }

    if (slot == 2) {
        return textureGrad(sampler2D(shaderTexture2, materialSampler), uv, uvX, uvY);
    }

    if (slot == 3) {
        return textureGrad(sampler2D(shaderTexture3, materialSampler), uv, uvX, uvY);
    }

    return textureGrad(sampler2D(shaderTexture0, materialSampler), uv, uvX, uvY);
}

// One layer of the shader texture array in a slot, 0 to 3, at a mip bias. A slot past 3 reads the first.
vec4 shaderArrayAt(int slot, vec3 uvLayer, float bias) {
    if (slot == 1) {
        return texture(sampler2DArray(shaderArray1, materialSampler), uvLayer, bias);
    }

    if (slot == 2) {
        return texture(sampler2DArray(shaderArray2, materialSampler), uvLayer, bias);
    }

    if (slot == 3) {
        return texture(sampler2DArray(shaderArray3, materialSampler), uvLayer, bias);
    }

    return texture(sampler2DArray(shaderArray0, materialSampler), uvLayer, bias);
}
#else
#define MATERIAL_TEXTURE(m, slot) TABLE_TEXTURE(m.slot)
#endif

#endif
