// The lighting pass's inputs and outputs: the G-buffer, the shadows, the environment, the clouds' picture and the
// material table. Included by lighting.frag after the web's shared samplers and the files it reads.

layout(location = 0) in vec2 inUv;

// A browser binds at most 16 samplers a stage, and split from their textures the lighting pass's would be 24. The
// lighting group has three kinds of sampler (LightingStage.WriteLightingGroup), so on the web the textures this file
// reads itself share them: each is declared alone as <name>_image, the name the split gives the others, and <name>
// builds the sampler where it's read, which is the only place GLSL allows. The textures handed to functions keep a
// sampler of their own.
#ifdef SUPER_WEB
layout(set = 1, binding = 0) uniform texture2D baseColorMetallicTexture_image;
layout(set = 1, binding = 1) uniform texture2D normalRoughnessAoTexture_image;
layout(set = 1, binding = 3) uniform texture2DArray shadowDepthTexture_image;
layout(set = 1, binding = 4) uniform texture2DArray shadowCompareTexture_image;
layout(set = 1, binding = 7) uniform texture2D emissiveClearcoatTexture_image;
layout(set = 1, binding = 8) uniform texture2D ambientOcclusionTexture_image;
layout(set = 1, binding = 9) uniform texture2D sharedLightTexture_image;
layout(set = 1, binding = 13) uniform texture2D bakedTexture_image;
layout(set = 1, binding = 14) uniform texture2D shadowMaskTexture_image;
layout(set = 1, binding = 15) uniform texture2D tracedTexture_image;
layout(set = 1, binding = 16) uniform texture2D bounceTexture_image;
layout(set = 1, binding = 18) uniform texture2DArray planarTexture_image;
#define baseColorMetallicTexture sampler2D(baseColorMetallicTexture_image, nearestSampler)
#define normalRoughnessAoTexture sampler2D(normalRoughnessAoTexture_image, nearestSampler)
#define shadowDepthTexture sampler2DArray(shadowDepthTexture_image, nearestSampler)
#define shadowCompareTexture sampler2DArrayShadow(shadowCompareTexture_image, shadowSampler)
#define emissiveClearcoatTexture sampler2D(emissiveClearcoatTexture_image, nearestSampler)
#define ambientOcclusionTexture sampler2D(ambientOcclusionTexture_image, nearestSampler)
#define sharedLightTexture sampler2D(sharedLightTexture_image, nearestSampler)
#define bakedTexture sampler2D(bakedTexture_image, nearestSampler)
#define shadowMaskTexture sampler2D(shadowMaskTexture_image, nearestSampler)
#define tracedTexture sampler2D(tracedTexture_image, nearestSampler)
#define bounceTexture sampler2D(bounceTexture_image, nearestSampler)
#define planarTexture sampler2DArray(planarTexture_image, mipSampler)
#else
layout(set = 1, binding = 0) uniform sampler2D baseColorMetallicTexture;
layout(set = 1, binding = 1) uniform sampler2D normalRoughnessAoTexture;
layout(set = 1, binding = 3) uniform sampler2DArray shadowDepthTexture;
layout(set = 1, binding = 4) uniform sampler2DArrayShadow shadowCompareTexture;
layout(set = 1, binding = 7) uniform sampler2D emissiveClearcoatTexture;
layout(set = 1, binding = 8) uniform sampler2D ambientOcclusionTexture;
// What shared_light.frag summed of the point and spot lights' diffuse light, at half the screen's size, or one texel
// while the lights aren't shared. rgb is the light and a the share of it from lights without a shadow map, or -1
// where the cell has no sum. See shared_light.glsl.
layout(set = 1, binding = 9) uniform sampler2D sharedLightTexture;
// The G-buffer's baked light and shadow mask; see writeBaked in surface_baked.glsl. Alpha above 0 in the baked light marks a
// pixel with a lightmap, whose soft light comes from it instead of the probes or the sky; alpha below 1 is a chunk's edge
// band, which blends the two.
layout(set = 1, binding = 13) uniform sampler2D bakedTexture;
layout(set = 1, binding = 14) uniform sampler2D shadowMaskTexture;
// What reflections.frag traced on screen, at the screen's size or half of it. rgb is the colour a ray found and a how
// far to trust it, or -1 where the surface isn't one that is traced.
layout(set = 1, binding = 15) uniform sampler2D tracedTexture;
// The light ao.frag found nearby surfaces bounce onto a point, at the occlusion's size. Black when the bounce is off.
layout(set = 1, binding = 16) uniform sampler2D bounceTexture;
// The planar reflection's half-size picture from mirror.frag, with its mips: the mirrored scene's light in layer 0
// with how much was drawn in a, and in layer 1 how high what was drawn stands over the plane. See PlanarStage.cs.
layout(set = 1, binding = 18) uniform sampler2DArray planarTexture;
#endif
layout(set = 1, binding = 2) uniform sampler2D depthTexture;
layout(set = 1, binding = 5) uniform samplerCube reflectionTexture;
layout(set = 1, binding = 6) uniform samplerCube irradianceTexture;
layout(set = 1, binding = 10) uniform samplerCubeArray probeTexture;
// The environment without the sun's disc, at its sharpest: the sky shown where nothing was drawn, and what fog and
// haze melt into.
layout(set = 1, binding = 17) uniform samplerCube backgroundTexture;

// The clouds' half-size picture from cloud_resolve.comp: their light in rgb, and how much of what lies past them
// shows in a. A texel that shows no cloud while they're off.
layout(set = 0, binding = 15) uniform sampler3D cloudPictureTexture;

layout(std430, set = 2, binding = 1) readonly buffer Materials {
    Material materials[];
};
// The material table's textures, which hold the drawn bake's probe atlases as they hold its lightmaps. The lighting set
// is written once for every frame in flight, so a bake loaded or let go can't swap textures in it. The web has no
// arrays of bindings, so there the toon ramps are layers of one texture, m.toonRamp picks the layer, and the bake's
// atlases are bound by name (see soft_light.glsl).
#ifdef SUPER_WEB
layout(set = 2, binding = 0) uniform texture2DArray toonRampTexture_image;
#define BAKED_PROBE_SET 2
#define BAKED_PROBE_BINDING 2
#define BAKED_PROBE_SAMPLER mipSampler
#else
#include "texture_table.glsl"
TEXTURE_TABLE_DECLARED(2)
#endif

layout(location = 0) out vec4 outColor;

// The diffuse light of subsurface materials, which sss_blur.frag spreads and adds to
// outColor. Alpha holds the material's index plus one, or 0 for every other pixel.
layout(location = 1) out vec4 outScatter;
