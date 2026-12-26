// What a surface shader can use. Write main() to fill in a Surface and pass it to
// writeSurface(). Lighting, shadows and post-processing then apply as usual.
#extension GL_EXT_nonuniform_qualifier : require
#include "common.glsl"
#include "material.glsl"
#include "sampling.glsl"
#include "chunks.glsl"
#include "gbuffer_marks.glsl"

layout(location = 0) in vec3 inNormal;
layout(location = 1) in vec4 inTangent;
layout(location = 2) in vec2 inUv;
layout(location = 3) in vec3 inPosition;
layout(location = 4) in vec2 inUv2;
layout(location = 5) in vec3 inClipNow;    // clip x, y and w, without the anti-aliasing shift; see gbuffer.vert
layout(location = 6) in vec3 inClipBefore; // the same, last frame
layout(location = 7) in vec2 inLightmapUv; // where the pixel is on its lightmap page; see gbuffer.vert
// The page's irradiance, direction and mask textures, -1 for none, and in w the copy's placed chunk in chunks.glsl, -1
// for none.
layout(location = 8) flat in ivec4 inLightmap;
layout(location = 9) in vec3 inChunkPosition; // where the pixel is in that chunk's own space
layout(location = 10) flat in float inFade;    // how much of the copy is drawn; see instanceFade in instances.glsl

#if defined(SURFACE_MIRROR)
// Built for the planar reflection (see MirrorPipeline.cs): writeSurface lights the surface as mirror_light.glsl does
// and writes what mirror.frag writes, the colour with a coverage of 1 and how high the surface stands over the plane.
// The G-buffer's targets are plain variables here, so a shader that writes them still builds, and nothing reads them.
layout(location = 0) out vec4 outMirrorColor;
layout(location = 1) out vec4 outMirrorHeight;
vec4 outBaseColorMetallic;
vec4 outNormalRoughnessAo;
vec4 outEmissiveClearcoat;
vec2 outMotion;
vec4 outBaked;
vec4 outShadowMask;
float outReflectionSource;
#elif defined(SURFACE_SHADOW)
// Built for the shadow maps (see ShadowPass.cs), which have no colour to write: the shader runs for its discards
// alone, so what it cuts away casts no shadow. Every target is a plain variable that nothing reads.
vec4 outBaseColorMetallic;
vec4 outNormalRoughnessAo;
vec4 outEmissiveClearcoat;
vec2 outMotion;
vec4 outBaked;
vec4 outShadowMask;
float outReflectionSource;
#else
layout(location = 0) out vec4 outBaseColorMetallic;
layout(location = 1) out vec4 outNormalRoughnessAo;
layout(location = 2) out vec4 outEmissiveClearcoat;
layout(location = 3) out vec2 outMotion;   // see Passes/Motion.cs
// Baked diffuse light over pi, alpha how much the bake lights it; see writeBaked. With alpha 0 it is how far from the
// pixel the surface is lit; see lightSurfaceAt.
layout(location = 4) out vec4 outBaked;
// The baked shadow mask, 1 where nothing is masked. On a pixel that isn't lightmapped the lighting reads red, green and
// blue as the daylight it takes (takeDaylight, takeSunlight), so anything written there by hand has to leave them 1.
layout(location = 5) out vec4 outShadowMask;
layout(location = 6) out float outReflectionSource;
#endif

#include "surface_cuts.glsl"

struct Surface {
    vec3 baseColor;
    float metallic;
    float roughness;
    vec3 normal; // World space, unit length.
    vec3 emissive;
    float clearcoat;
};

// The value a detail colour texture has where it changes nothing.
const float DETAIL_NEUTRAL = 128.0 / 255.0;

#include "surface_layers.glsl"
#include "surface_puddles.glsl"

// How much soft light reaches the pixel, from 0 for none to 1 for all, which the lighting multiplies into the sky's,
// the probes' and the bake's light and the reflections. materialSurface sets it from the material's occlusion texture.
// It stays 1 for a shader that builds its Surface by hand, and a shader can set its own.
float surfaceOcclusion = 1.0;

// What to write in the normal target's alpha: WATER_SIDE for the front of puddle water, the occlusion for the rest.
// Water lies open over the hollows, so it has none. A material that takes no occlusion from the screen writes its own
// from OPEN_SIDE up, which tells the lighting so.
float waterSide(uint flags) {
    if (puddleWater >= 0.5) {
        return WATER_SIDE;
    }

    float occlusion = clamp(surfaceOcclusion, 0.0, 1.0);
    return (flags & MATERIAL_NO_OCCLUSION) != 0u ? OPEN_SIDE + OPEN_SPAN * occlusion : occlusion;
}

// Whether this pixel's material gets wet and the frame has puddles to wet it.
bool puddlesHere() {
    return PUDDLES && (materials[draw.material].flags & MATERIAL_PUDDLES) != 0u && frame.puddles.z > 0.5 && !isOff(OFF_PUDDLES);
}

// The surface's frame in world space: tangent, bitangent and normal. Back faces flip the
// normal, except foliage, which keeps the normal its mesh gives, out of the whole crown.
mat3 surfaceFrame() {
    bool foliage = (materials[draw.material].flags & MATERIAL_FOLIAGE) != 0u;
    vec3 n = normalize(gl_FrontFacing || foliage ? inNormal : -inNormal);
    vec3 t = inTangent.xyz - n * dot(n, inTangent.xyz);
    // A tangent along the normal, such as a heightfield's fixed +x on a sheer face, or one that isn't a number, leaves
    // nothing to normalise. Any direction across the surface is used instead, so the lighting stays a number.
    if (!(dot(t, t) > 1e-12)) {
        t = cross(abs(n.y) < 0.9 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0), n);
    }
    t = normalize(t);
    vec3 b = cross(n, t) * (inTangent.w < 0.0 ? -1.0 : 1.0);
    return mat3(t, b, n);
}

#include "surface_parallax.glsl"

// Parallax for a surface shader: the uv shifted by the height map in the shader texture
// in the given slot (red, white at the top). depth is how far below the top black lies,
// in metres. Sample the other textures at the uv it returns.
vec2 parallaxUv(int slot, vec2 uv, float depth) {
    return parallaxUvIn(SHADER_HEIGHT_MAP(slot), uv, depth, surfaceFrame(), dFdx(uv), dFdy(uv));
}

// The material's own uv for this pixel, shifted by its height texture when it has one.
vec2 materialUv() {
    Material material = materials[draw.material];
    return parallaxUvIn(OWN_HEIGHT_MAP(material), inUv, material.heightDepth, surfaceFrame(), dFdx(inUv), dFdy(inUv));
}

// A tangent-space normal from a normal map's red and green. The third axis is worked out
// from them rather than read, since compressed normal maps keep only those two.
vec3 normalFrom(vec4 texel) {
    vec2 xy = texel.xy * 2.0 - 1.0;
    return vec3(xy, sqrt(max(1.0 - dot(xy, xy), 0.0)));
}

// Lays a detail normal over a base one, both in tangent space, so the detail follows the
// base's slopes. This is reoriented normal mapping.
vec3 blendNormals(vec3 base, vec3 detail) {
    vec3 t = base + vec3(0.0, 0.0, 1.0);
    vec3 u = detail * vec3(-1.0, -1.0, 1.0);
    return normalize(t * dot(t, u) / t.z - u);
}

#ifdef SURFACE_SHADOW
// In a shadow map the noise is a 4x4 ordered pattern that stays where it is, as shadow.frag's does: a map drawn once
// and kept must not hold one frame's noise, and the soft shadow filter smooths the pattern.
float frameNoise() {
    const float DITHER[16] = float[16](
        0.0, 8.0, 2.0, 10.0,
        12.0, 4.0, 14.0, 6.0,
        3.0, 11.0, 1.0, 9.0,
        15.0, 7.0, 13.0, 5.0);
    ivec2 texel = ivec2(gl_FragCoord.xy) & 3;
    return (DITHER[texel.y * 4 + texel.x] + 0.5) / 16.0;
}
#else
// Noise from 0 to 1 that changes from pixel to pixel and from frame to frame, interleaved gradient
// noise, so anti-aliasing blends a dithered share of pixels into a smooth one.
float frameNoise() {
    vec2 pixel = gl_FragCoord.xy + 5.588238 * float(frame.frameNumber % 64);
    return fract(52.9829189 * fract(dot(pixel, vec2(0.06711056, 0.00583715))));
}
#endif

// The surface as the material's constants and textures describe it at this uv, with
// cut-out pixels discarded. Textures pick their mip level from inUv, so pass inUv or a uv
// shifted from it, such as parallaxUv's.
Surface materialSurface(vec2 uv) {
    Material material = materials[draw.material];

    // A sharper mip while anti-aliasing shifts the view (frame.mipBias): one frame alone
    // would shimmer, but the frames it blends together settle.
    float sharper = exp2(frame.mipBias);
    vec2 uvX = dFdx(inUv) * sharper;
    vec2 uvY = dFdy(inUv) * sharper;

    // Opacity can come from either texture. Asset packs and glTF keep it in the colour
    // texture, and both read white where a material has no texture.
    vec4 baseColor = textureGrad(MATERIAL_TEXTURE(material, baseColorTexture), uv, uvX, uvY) * material.baseColor;
    vec4 mask = textureGrad(MATERIAL_TEXTURE(material, surfaceTexture), uv, uvX, uvY);
    if (CUT_OUTS && baseColor.a * mask.a < material.alphaCutoff) {
        discard;
    }

    // A dithered material keeps a share of its pixels as large as its opacity, a different
    // share each frame, and anti-aliasing blends them with what's behind into a soft fade.
    if (CUT_OUTS && (material.flags & MATERIAL_DITHERED) != 0u) {
        if (baseColor.a * mask.a <= frameNoise()) {
            discard;
        }
    }

    vec3 mapped = normalize(normalFrom(textureGrad(MATERIAL_TEXTURE(material, normalTexture), uv, uvX, uvY)));
    if (material.detailScale > 0.0) {
        float strength = (material.flags & MATERIAL_DETAIL_MASK) != 0u ? mask.b : 1.0;
        vec2 detailUv = uv * material.detailScale;
        vec2 detailX = uvX * material.detailScale;
        vec2 detailY = uvY * material.detailScale;
        vec3 grain = textureGrad(MATERIAL_TEXTURE(material, detailColorTexture), detailUv, detailX, detailY).rgb / DETAIL_NEUTRAL;
        baseColor.rgb *= mix(vec3(1.0), grain, strength);
        vec3 detail = normalFrom(textureGrad(MATERIAL_TEXTURE(material, detailNormalTexture), detailUv, detailX, detailY));
        mapped = blendNormals(mapped, normalize(mix(vec3(0.0, 0.0, 1.0), detail, strength)));
    }

    // Moves the normal map out of the surface's own tangent space into world space.
    mat3 basis = surfaceFrame();

    float roughness = material.roughness * mask.g;
    if ((material.flags & MATERIAL_WORLD_VARIATION) != 0u) {
        float variation = worldVariation(inPosition);
        baseColor.rgb *= mix(WORLD_VARIATION_DARK, WORLD_VARIATION_LIGHT, variation);
        roughness = clamp(roughness * mix(1.08, 0.94, variation), 0.0, 1.0);
    }

    applyLayers(material, baseColor.rgb, roughness);

    Surface surface;
    surface.baseColor = baseColor.rgb;
    surface.metallic = material.metallic * mask.r;
    surface.normal = normalize(basis * mapped);
    // Filter the base GGX lobe before layering water. Each pixel covers a range of
    // normal slopes. Add their variance to squared GGX alpha (roughness to the fourth).
    vec3 nx = dFdx(surface.normal);
    vec3 ny = dFdy(surface.normal);
    float variance = min((dot(nx, nx) + dot(ny, ny)) / 12.0, 0.008);
    float alpha = roughness * roughness;
    surface.roughness = sqrt(sqrt(min(1.0, alpha * alpha + variance)));
    surface.emissive = textureGrad(MATERIAL_TEXTURE(material, emissiveTexture), uv, uvX, uvY).rgb * material.emissive.rgb;
    surface.clearcoat = material.clearcoat;

    // Occlusion on the first uv moves with the height map like the rest. On the second it was baked onto a layout
    // of its own, which the height map doesn't shift.
    if ((material.flags & MATERIAL_OCCLUSION_UV2) != 0u) {
        surfaceOcclusion = textureGrad(MATERIAL_TEXTURE(material, occlusionTexture), inUv2,
            dFdx(inUv2) * sharper, dFdy(inUv2) * sharper).r;
    } else {
        surfaceOcclusion = textureGrad(MATERIAL_TEXTURE(material, occlusionTexture), uv, uvX, uvY).r;
    }

    // Without a level set, or with Graphics.Surfaces.Puddles off, frame.puddles.z is 0 and nothing is wet.
    if (puddlesHere()) {
        float height = material.heightDepth > 0.0 ? textureGrad(MATERIAL_TEXTURE(material, heightTexture), uv, uvX, uvY).r : 1.0;
        applyPuddles(surface, inPosition, height, material.heightDepth);
    }

    return surface;
}

// The surface as the material's constants and textures describe it, shifted by its
// height texture, with cut-out pixels discarded. Custom shaders can start from this and
// change what they need.
Surface materialSurface() {
    return materialSurface(materialUv());
}

#include "shader_material_inputs.glsl"
#ifdef SURFACE_MIRROR
#include "mirror_light.glsl"
#endif

#include "surface_light.glsl"
#include "surface_baked.glsl"

#if defined(SURFACE_MIRROR)
// Lights the surface as the planar reflection sees it, with the draw's tint, and writes it. The shader's own light
// joins its glow, foliage takes the light from behind as far as it lets it through, and takeDaylight's share dims the
// soft light; the suns' share and their shadows, and takeSunlight, are left out, since the mirror's direct light is the
// suns' and the point and spot lights' together. A copy fading out keeps its share of the pixels, as in the G-buffer.
void writeSurface(Surface surface) {
    if (CUT_OUTS && !fadeKeeps(inFade, frameNoise())) {
        discard;
    }

    Material material = materials[draw.material];
    vec3 color = surface.baseColor * draw.tint.rgb;
    float metallic = surface.metallic;
    vec3 normal = surface.normal;
    if (isOff(OFF_MATERIALS)) {
        color = PLAIN_COLOR;
        metallic = 0.0;
        normal = surfaceFrame()[2];
    }

    vec3 emissive = isOff(OFF_EMISSIVE) ? vec3(0.0) : surface.emissive;
    emissive += color * (1.0 - metallic) * max(surfaceOwnLight, vec3(0.0));
    vec3 position = inPosition + surfaceLitOffset;
    vec3 direct = probeDirectLight(position, normal);
    if ((material.flags & MATERIAL_FOLIAGE) != 0u) {
        direct += material.transmission * probeDirectLight(position, -normal);
    }

    vec3 soft = mirrorSoftLight(position, normal) * surfaceDaylight.x * clamp(surfaceOcclusion, 0.0, 1.0);
    outMirrorColor = vec4(mirrorShade(color, metallic, direct, soft, emissive), 1.0);
    outMirrorHeight = vec4(max(inPosition.y - frame.mirrorPlane.x, 0.0), 0.0, 0.0, 1.0);
}
#elif defined(SURFACE_SHADOW)
// A copy fading out casts as much shadow as it shows; see shadow.frag.
void writeSurface(Surface surface) {
    if (!fadeKeeps(inFade, frameNoise())) {
        discard;
    }
}
#else
// Applies the draw's tint, so every surface shader gets it. Foliage has no clearcoat, so
// its translucency travels in the same channel as a negative number, and a subsurface,
// toon or outlined material puts its index there, plus SUBSURFACE_MARK, so the lighting and blur find it.
// A ghost keeps only the surface's shape: one matte colour that glows a little,
// whatever the material.
// Every surface also writes its motion: in scene pixels, from where it is now back to where it was, as Motion.Pack does.
void writeSurface(Surface surface) {
    outReflectionSource = 0.0;
    // A copy fading out with distance, or cross-fading into a finer version of itself, keeps only its
    // share of the pixels. Fading copies are drawn with the cut-out pipelines, so CUT_OUTS is on.
    if (CUT_OUTS && !fadeKeeps(inFade, frameNoise())) {
        discard;
    }

    // Behind last frame's camera there's nowhere to point, so it points far off the picture, which has no history.
    outMotion = inClipBefore.z > 0.0
        ? (inClipBefore.xy / inClipBefore.z - inClipNow.xy / inClipNow.z) * 0.5 * frame.screen.xy
        : vec2(MOTION_OFF_PICTURE);
    Material material = materials[draw.material];

    if (draw.ghost.a > 0.0) {
        vec3 color = clamp(draw.ghost.rgb, 0.0, 1.0);
        outBaseColorMetallic = vec4(color, 0.0);
        outNormalRoughnessAo = vec4(octahedralEncode(surface.normal), 0.7, 1.0);
        outEmissiveClearcoat = vec4(color * GHOST_GLOW, 0.0);
        outBaked = vec4(0.0);
        outShadowMask = vec4(1.0); // a ghost takes all of the daylight
        return;
    }

    outReflectionSource = (material.flags & MATERIAL_REFLECTION_SOURCE) != 0u ? 1.0 : 0.0;

    bool foliage = (material.flags & MATERIAL_FOLIAGE) != 0u;
    if (isOff(OFF_EMISSIVE)) {
        surface.emissive = vec3(0.0);
    }

    // The shader's own light joins the glow, which carries it to the lighting, with how much of the glow it is.
    vec3 ownLight = surface.baseColor * draw.tint.rgb * (1.0 - surface.metallic) * max(surfaceOwnLight, vec3(0.0));
    float ownLightSum = ownLight.r + ownLight.g + ownLight.b;
    if (ownLightSum > 0.0) {
        float glowSum = max(surface.emissive.r + surface.emissive.g + surface.emissive.b, 0.0);
        surface.emissive += ownLight;
        surfaceOwnLightShare = ownLightSum / (ownLightSum + glowSum);
    }

    // With materials off, every surface is the same plain clay, shaped only by its mesh: no
    // colour, tint, normal map, occlusion, shine, coat or subsurface. Cut-outs still cut and glows still glow.
    // Puddles are the frame's weather, not the material's, so the clay still gets wet, at the
    // height of its mesh, as there is no height map to sink it.
    if (isOff(OFF_MATERIALS)) {
        Surface plain;
        plain.baseColor = PLAIN_COLOR;
        plain.metallic = 0.0;
        plain.roughness = PLAIN_ROUGHNESS;
        plain.normal = surfaceFrame()[2];
        puddleWater = 0.0;
        surfaceOcclusion = 1.0;
        if (puddlesHere()) {
            applyPuddles(plain, inPosition, 1.0, 0.0);
        }

        outBaseColorMetallic = vec4(plain.baseColor, plain.metallic);
        outNormalRoughnessAo = vec4(octahedralEncode(plain.normal), plain.roughness, waterSide(material.flags));
        outEmissiveClearcoat = vec4(surface.emissive, foliage ? foliageChannel(material.transmission) : 0.0);
        writeBaked(plain.normal);
        return;
    }

    float channel = foliage ? foliageChannel(material.transmission) : surface.clearcoat;
    // With subsurface off the surface is marked plain, so the lighting shades it as matte and sends nothing to blur.
    // Toon and outlined materials are marked the same way, and the lighting looks up which the material is.
    if ((material.subsurface.w > 0.0 && !isOff(OFF_SUBSURFACE)) || (material.flags & (MATERIAL_TOON | MATERIAL_OUTLINE)) != 0u) {
        channel = SUBSURFACE_MARK + float(draw.material);
    }
    outBaseColorMetallic = vec4(surface.baseColor * draw.tint.rgb, surface.metallic);
    outNormalRoughnessAo = vec4(octahedralEncode(surface.normal), surface.roughness, waterSide(material.flags));
    outEmissiveClearcoat = vec4(surface.emissive, channel);
    writeBaked(surface.normal);
}
#endif
