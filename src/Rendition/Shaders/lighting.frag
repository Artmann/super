#version 460
#extension GL_GOOGLE_include_directive : require
#extension GL_EXT_nonuniform_qualifier : require
#ifdef SUPER_WEB
// The samplers the web's textures share, see below. They come first, as spirv-opt's split of the other combined
// samplers takes the sampler type from the first one declared, and fails when it comes after them.
layout(set = 1, binding = 19) uniform sampler nearestSampler;
layout(set = 1, binding = 20) uniform sampler mipSampler;
layout(set = 1, binding = 21) uniform samplerShadow shadowSampler;
#endif
#include "common.glsl"
#include "brdf.glsl"
#include "sampling.glsl"
#include "probes.glsl"
#include "water.glsl"
#include "material_data.glsl"
#include "light_data.glsl"
#include "reflection_probes.glsl"
#include "local_shadows.glsl"
#include "sky.glsl"
#include "fog.glsl"
#include "screen_trace.glsl"
#include "cloud_layer.glsl"
#include "lighting_cuts.glsl"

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
// The G-buffer's baked light and shadow mask; see writeBaked in surface.glsl. Alpha above 0 in the baked light marks a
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
// Binding 9 is last frame's picture, which only reflections.frag reads now, through its own set.
layout(set = 1, binding = 10) uniform samplerCubeArray probeTexture;
// The environment without the sun's disc, at its sharpest: the sky shown where nothing was drawn, and what fog and
// haze melt into.
layout(set = 1, binding = 17) uniform samplerCube backgroundTexture;

// The clouds' half-size picture from cloud_resolve.comp: their light in rgb, and how much of what lies past them
// shows in a. A texel that shows no cloud while they're off.
layout(set = 0, binding = 15) uniform sampler3D cloudPictureTexture;

// The clouds laid over what lies along the pixel's ray: the sky, at no distance, or a surface this far off. They
// were marched without the scene's depth, so they cover only what lies past where the ray enters their layer.
vec3 underClouds(vec3 color, vec3 direction, float distance) {
    // CLOUDS beside a runtime value: a specialization constant negated alone is an expression naga cannot take.
    bool drawn = CLOUDS && frame.cloudLight.w >= 0.5;
    if (!drawn) {
        return color;
    }

    if (distance > 0.0) {
        vec2 span = cloudLayerSpan(direction);
        if (span.x >= span.y || distance < span.x) {
            return color;
        }
    }

    vec4 cloud = textureLod(cloudPictureTexture, vec3(inUv, 0.5), 0.0);
    return color * cloud.a + cloud.rgb;
}

// How much of the screen's occlusion a lightmapped pixel's soft light still takes. The bake already saw the creases it
// could resolve, so taking all of it would darken them twice; the screen still adds the contact it is too coarse for.
const float LIGHTMAP_OCCLUSION = 0.5;

// A Mixed light's visibility on a lightmapped pixel, which the bake's shadow mask also measured in one channel. With a
// real-time shadow too it takes the darker of the two, so a moving thing's shadow still falls and the mask covers what
// the shadow map can't, such as past the sun's last cascade, where shadowVisibility gives 1. A light without a shadow
// map takes the mask alone. A light without a channel (-1), or a pixel without a lightmap, keeps what it had: the
// mask's unused channels hold 0, so they must never be read. In a chunk's edge band, where the baked weight is between
// 0 and 1, the mask moves towards 1, the real-time shadow alone, by the weight, and a light without a shadow map moves
// from the mask to what it had, so both meet the live light at the band's edge.
float maskedVisibility(float bakedWeight, vec4 shadowMask, float channel, bool shadowed, float visibility) {
    if (bakedWeight <= 0.0 || channel < 0.0) {
        return visibility;
    }

    float mask = shadowMask[int(channel + 0.5)];
    if (bakedWeight < 1.0) {
        return shadowed ? min(mix(1.0, mask, bakedWeight), visibility) : mix(visibility, mask, bakedWeight);
    }

    return shadowed ? min(mask, visibility) : mask;
}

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
layout(set = 2, binding = 0) uniform sampler2D textures[];
#endif

layout(location = 0) out vec4 outColor;

// The diffuse light of subsurface materials, which sss_blur.frag spreads and adds to
// outColor. Alpha holds the material's index plus one, or 0 for every other pixel.
layout(location = 1) out vec4 outScatter;

// Light that bounces between the walls of a crease before it escapes, which plain
// occlusion leaves out. Pale surfaces pass most of it on, so their creases darken less
// and take on their own colour; dark surfaces absorb it and keep the plain result.
// Jimenez et al., "Practical Real-Time Strategies for Accurate Indirect Occlusion"
// (2016), fitted the curve to ray-traced scenes.
vec3 multiBounceOcclusion(float visibility, vec3 albedo) {
    vec3 a = 2.0404 * albedo - 0.3324;
    vec3 b = -4.7951 * albedo + 0.6417;
    vec3 c = 2.7552 * albedo + 0.6903;
    return max(vec3(visibility), ((visibility * a + b) * visibility + c) * visibility);
}

// How much of the environment's reflection gets out of a crease. A reflection leaves in a
// narrow cone, which a mirror-like surface can aim through the opening, while a rough one
// spreads into the walls; at grazing angles it skims along them. Lagarde and de
// Rousiers, "Moving Frostbite to Physically Based Rendering" (2014).
float specularOcclusion(float nDotV, float ao, float roughness) {
    return clamp(pow(nDotV + ao, exp2(-16.0 * roughness - 1.0)) - 1.0 + ao, 0.0, 1.0);
}

#include "soft_light.glsl"

// What a surface is made of and how it's seen, for lighting it one light at a time.
struct Surface {
    vec3 n;
    vec3 v;
    float nDotV;
    float alpha;
    vec3 f0;
    vec3 multiscatter; // What specular is multiplied by for the light that bounces between facets.
    vec3 baseColor;
    float metallic;
    float clearcoat;
    float translucency;
    vec3 transmissionTint;
    float scatter; // for foliage, its translucency: thin blades and leaves glow most looking toward the light
};

// How tightly the glow of foliage seen against the light gathers round the light, and how bright it is at most.
const float FOLIAGE_SCATTER_POWER = 6.0;
const float FOLIAGE_SCATTER = 0.6;

// The light a surface sends to the eye from a light arriving along l, for each unit of
// the light's brightness, kept as diffuse and specular so subsurface materials can blur
// the diffuse: a glossy highlight, the diffuse colour beneath, the coat over both, and
// what shines through thin parts from behind. False when none of it arrives. A light that wraps (wrap above 0, see
// wrappedAngle in light_data.glsl) lifts the diffuse colour's angle alone, so its highlight stays where it was.
bool shade(Surface s, vec3 l, float wrap, out vec3 diffuseLit, out vec3 specularLit) {
    diffuseLit = vec3(0.0);
    specularLit = vec3(0.0);
    float facing = dot(s.n, l);
    float nDotL = max(facing, 0.0);
    float diffuseAngle = wrappedAngle(facing, wrap);

    // Leaves lit from behind glow with their own colour, and foliage the more so the nearer the light is behind it, as
    // light through a thin blade mostly keeps going the way it was.
    float transmitted = s.translucency * max(-facing, 0.0);
    transmitted += s.scatter * FOLIAGE_SCATTER * pow(max(dot(-s.v, l), 0.0), FOLIAGE_SCATTER_POWER);
    if (diffuseAngle == 0.0 && transmitted == 0.0) {
        return false;
    }

    vec3 h = normalize(s.v + l);
    vec3 f = fresnelSchlick(max(dot(s.v, h), 0.0), s.f0);
    vec3 specular = distributionGgx(max(dot(s.n, h), 0.0), s.alpha) * visibilitySmithGgx(s.nDotV, nDotL, s.alpha) * f * s.multiscatter;
    vec3 diffuse = (1.0 - f) * (1.0 - s.metallic) * s.baseColor / PI;

    diffuseLit = diffuse * diffuseAngle;
    specularLit = specular * nDotL;
    if (s.clearcoat > 0.0) {
        float coatAlpha = CLEARCOAT_ROUGHNESS * CLEARCOAT_ROUGHNESS;
        vec3 coatF = fresnelSchlick(max(dot(s.v, h), 0.0), CLEARCOAT_F0) * s.clearcoat;
        float coatHighlight = distributionGgx(max(dot(s.n, h), 0.0), coatAlpha) * visibilitySmithGgx(s.nDotV, nDotL, coatAlpha);
        diffuseLit *= 1.0 - coatF;
        specularLit = specularLit * (1.0 - coatF) + coatHighlight * coatF * nDotL;
    }

    diffuseLit += (1.0 - s.metallic) * s.baseColor / PI * transmitted * s.transmissionTint;
    return true;
}

#include "sun_shadows.glsl"
#include "lighting_reflections.glsl"
#include "screen_occlusion.glsl"
#include "toon.glsl"

void main() {
    float depth = texture(depthTexture, inUv).r;

    outScatter = vec4(0.0);

    // Reversed-Z: a depth of 0 is the far plane, so nothing was drawn here.
    if (depth == 0.0) {
        if (UNDERWATER && isUnderwater()) {
            vec4 ahead = frame.inverseViewProjection * vec4(inUv * 2.0 - 1.0, 1.0, 1.0);
            vec3 direction = normalize(ahead.xyz / ahead.w - frame.cameraPosition.xyz);
            outColor = vec4(throughWater(vec3(0.0), frame.cameraPosition.xyz + direction * NOTHING_DRAWN_DISTANCE), 1.0);
            return;
        }

        if (frame.showEnvironment == 1) {
            vec4 ahead = frame.inverseViewProjection * vec4(inUv * 2.0 - 1.0, 1.0, 1.0);
            vec3 direction = normalize(ahead.xyz / ahead.w - frame.cameraPosition.xyz);

            // The sun's disc is drawn for each pixel, so it is as sharp as the screen. The physical sky's sinks
            // behind the horizon with the sun; a photographed sky's stays where it was photographed. The bands have none.
            vec3 background = textureLod(backgroundTexture, direction, 0.0).rgb;
            if (frame.skySun.w == 0.0 || direction.y >= 0.0) {
                background += sunDiscRadiance(direction, frame.skySun.xyz, frame.sunDisc);
            }

            if (frame.skySun.w > 0.0 && direction.y >= 0.0) {
                // The moon and the stars are drawn the same way, as sharp as the screen; the moon hides the
                // stars behind it.
                // The pixel's width in radians, from the direction one pixel across: fwidth is undefined in
                // this branch, which only some pixels take.
                vec4 beside = frame.inverseViewProjection * vec4((inUv + vec2(1.0 / frame.screen.x, 0.0)) * 2.0 - 1.0, 1.0, 1.0);
                float pixel = length(normalize(beside.xyz / beside.w - frame.cameraPosition.xyz) - direction);
                vec4 moon = frame.moon.w > 0.5
                    ? moonDisc(direction, frame.moon.xyz, frame.moonRadiance.rgb, frame.skySun.xyz, pixel)
                    : vec4(0.0);
                vec3 stars = starLight(direction, frame.stars.x, frame.stars.y, pixel);
                background += moon.rgb * moon.a + stars * (1.0 - moon.a);
            }

            vec3 sky = underClouds(background * frame.backgroundRadiance.a, direction, 0.0);
            outColor = vec4(FOG ? fogOverSky(sky, inUv) : sky, 1.0);
            return;
        }

        outColor = vec4(FOG ? fogOverSky(frame.backgroundRadiance.rgb, inUv) : frame.backgroundRadiance.rgb, 1.0);
        return;
    }

    vec4 baseColorMetallic = texture(baseColorMetallicTexture, inUv);
    vec4 normalRoughnessAo = texture(normalRoughnessAoTexture, inUv);

    vec3 baseColor = baseColorMetallic.rgb;
    float metallic = baseColorMetallic.a;
    vec3 n = octahedralDecode(normalRoughnessAo.xy);
    float roughness = clamp(normalRoughnessAo.z, 0.045, 1.0);
    // Left out, the occlusion pass never ran, so its target holds nothing to read.
    bool occlusionOff = AMBIENT_OCCLUSION ? isOff(OFF_AMBIENT_OCCLUSION) : true;
    vec3 bounce = vec3(0.0);
    vec4 screenOcclusion = occlusionOff ? vec4(0.0, 0.0, 0.0, 1.0) : screenOcclusionAt(ivec2(gl_FragCoord.xy), depth, bounce);
    float screenAo = screenOcclusion.w;
    // Puddle water lies open under the sky. The occlusion pass only saw the hollow beneath it.
    bool water = normalRoughnessAo.w > 0.5 * (1.0 + WATER_SIDE);
    // A surface that takes none of it, such as a flat card the ground it stands on would shade all over.
    if (water || openSide(normalRoughnessAo.w)) {
        screenAo = 1.0;
    }
    float ao = sideOcclusion(normalRoughnessAo.w) * screenAo;
    // What the screen's occlusion leaves of the light from a sun or a light whose shadow says what blocks it, from a
    // shadow map or the baked shadow mask: by default all of it. It is the pixel's own, as the soft light's is, for a
    // surface lit somewhere else too.
    float directAo = mix(1.0, screenAo, frame.shadowSettings.y);

    // A point in a crease sees the sky through the opening, so its soft light comes from
    // along the bent normal. The bent normal is blurred, so the more open the point, the more
    // its own normal and the detail in it take over.
    vec3 bentNormal = n;
    if (!occlusionOff && !water && screenOcclusion.xyz != vec3(0.0)) {
        vec3 bent = transpose(mat3(frame.view)) * screenOcclusion.xyz;
        bentNormal = normalize(mix(n, bent, 1.0 - screenAo) + n * 1e-3);
    }
    // Alpha holds the clearcoat, for foliage how much light shines through as a negative
    // number, or for a subsurface, toon or outlined material its index plus SUBSURFACE_MARK.
    // writeSurface() in surface.glsl packs it.
    vec4 emissiveClearcoat = texture(emissiveClearcoatTexture, inUv);
    bool marked = emissiveClearcoat.a >= SUBSURFACE_MARK - 0.5;
    int materialIndex = marked ? int(emissiveClearcoat.a - SUBSURFACE_MARK + 0.5) : 0;
    uint markedFlags = marked ? materials[materialIndex].flags : 0u;
    // Toon wins over subsurface, which it can't be combined with.
    bool toon = TOON && (markedFlags & MATERIAL_TOON) != 0u;
    bool subsurface = SUBSURFACE && marked && !toon && materials[materialIndex].subsurface.w > 0.0 && !isOff(OFF_SUBSURFACE);
    float clearcoat = marked ? 0.0 : max(emissiveClearcoat.a, 0.0);
    float translucency = max(-emissiveClearcoat.a, 0.0);
    // Foliage is marked by a negative channel. Its cut-out leaves are too thin for the depth
    // buffer, which holds only the front leaf, so it gets no contact shadows.
    bool foliage = emissiveClearcoat.a < 0.0;

    // Light through a thin part of a subsurface material comes out in the colours that
    // travel furthest, which for skin is red.
    vec3 transmissionTint = vec3(1.0);
    if (subsurface) {
        vec4 spread = materials[materialIndex].subsurface;
        translucency = materials[materialIndex].transmission;
        transmissionTint = spread.rgb / max(spread.w, 1e-6);
    }

    vec4 clip = vec4(inUv * 2.0 - 1.0, depth, 1.0);
    vec4 world = frame.inverseViewProjection * clip;
    vec3 position = world.xyz / world.w;
    if (water) {
        position = onWaterSurface(clip, position);
    }

    vec3 v = normalize(frame.cameraPosition.xyz - position);
    float nDotV = max(dot(n, v), 1e-4);
    float alpha = roughness * roughness;
    vec3 f0 = mix(vec3(0.04), baseColor, metallic);
    // Puddle water reflects as water does, WATER_F0 straight on and nearly all at grazing, and
    // what is in it, the silt and the ground under it, shows only by the light the surface lets
    // back out: the share the reflection leaves. Puddles.WaterBody does the same sum.
    if (water) {
        f0 = vec3(WATER_F0);
        baseColor *= 1.0 - fresnelSchlick(nDotV, f0);
    }

    // With Graphics.Lighting.Specular off every surface is plain diffuse: metals in their base colour, no coat, and a
    // zero f0, so shade() lights only the diffuse part. A toon surface is drawn so too, its reflections being too busy for a
    // flat look; its shine is toonLight()'s hard spot.
    bool specular = SPECULAR && !isOff(OFF_SPECULAR) && !toon;
    if (!specular) {
        metallic = 0.0;
        clearcoat = 0.0;
        f0 = vec3(0.0);
    }

    // Without specular nothing reflects, so the reflection and its share aren't worked out at all. A zero f0 makes the
    // multiscatter compensation exactly 1.
    vec2 brdf = vec2(0.0);
    vec3 multiscatter = vec3(1.0);
    vec3 reflectedLight = vec3(0.0);
    if (specular) {
        brdf = environmentBrdf(roughness, nDotV);
        if (MULTISCATTER_SPECULAR && !isOff(OFF_MULTISCATTER_SPECULAR)) {
            multiscatter = multiscatterCompensation(f0, nDotV, roughness);
        }
        reflectedLight = sampleReflection(position, reflect(-v, n), roughness * REFLECTION_LODS);
    }

    // What reflections.frag traced on screen for this pixel, weighed by how much of its reflection is traced. With
    // specular off the coat is already 0 and traceStrength is too.
    float strength = SCREEN_REFLECTIONS ? traceStrength(roughness, clearcoat) : 0.0;
    vec4 traced = vec4(0.0);
    if (strength > 0.0) {
        traced = tracedReflection(ivec2(gl_FragCoord.xy), depth, n);
        traced.rgb /= max(frame.backgroundRadiance.a, 1e-3);
        traced.a *= strength;
    }

    // Probes and the environment can't see what hides them in a crease, so their
    // reflection is occluded. A traced reflection found what's in the way itself.
    reflectedLight *= specularOcclusion(nDotV, ao, roughness);
    reflectedLight = mix(reflectedLight, traced.rgb, traced.a);
    // The planar reflection sees what the screen can't, so on its plane it wins over both.
    vec4 planar = PLANAR_REFLECTIONS && specular ? planarReflection(position, n, v, roughness) : vec4(0.0);
    reflectedLight = mix(reflectedLight, planar.rgb, planar.a);
    vec3 environmentSpecular = specular ? reflectedLight * (f0 * brdf.x + brdf.y) * multiscatter : vec3(0.0);
    // Soft light already carries the environment's intensity; the reflections don't yet.
    // A lightmapped pixel's soft light is baked, with the environment's intensity in it, and the screen's occlusion
    // weighs on it only by LIGHTMAP_OCCLUSION. Its reflections are occluded as any other pixel's. In a chunk's edge band
    // the baked alpha is less than 1, and the pixel moves by it from the baked rule to the live one: its soft light, its
    // occlusion and, in maskedVisibility, its shadow mask. Alpha 1 takes the baked rule alone and 0 the live one alone,
    // so a space's lightmap and an unlightmapped pixel are drawn exactly as without the band.
    vec4 baked = texture(bakedTexture, inUv);
    // Under 0 it isn't a weight: the surface isn't lightmapped, and that share of its glow is light of its own, which
    // fades in daylight as the local lights do. See lightSurfaceBy in surface.glsl.
    float bakedWeight = max(baked.a, 0.0);
    float ownLightShare = ownLightShareOf(baked.a);
    bool lightmapped = bakedWeight > 0.0;
    // A surface that isn't lightmapped may ask to be lit somewhere else (lightSurfaceAt in surface.glsl), and its baked
    // channel then holds how far off that is. The suns and the lights reach it there and are shadowed there, with the
    // shadow filters' noise taken from there too. The soft light, reflections, fog and the cluster's lights stay the
    // pixel's own.
    vec3 litPosition = position;
    vec3 noiseAt = pixelShadowNoise();
    if (!lightmapped && baked.rgb != vec3(0.0)) {
        litPosition += baked.rgb;
        noiseAt = sharedShadowNoise(litPosition);
    }
    // The mask target is a lightmapped pixel's shadow mask. Any other pixel keeps there how much of the daylight it
    // takes (takeDaylight and takeSunlight in surface.glsl): of the soft light, of the suns' shadows and of the suns'
    // light.
    vec4 maskTexel = textureLod(shadowMaskTexture, inUv, 0.0);
    vec4 shadowMask = lightmapped ? maskTexel : vec4(1.0);
    vec3 daylightTaken = daylightTakenOf(baked.a, maskTexel);
    float diffuseAo = ao;
    vec3 softDiffuse;
    // A toon surface takes its soft light as it comes from straight up, the same all over, so its shape is drawn by
    // its bands alone.
    vec3 softNormal = toon ? vec3(0.0, 1.0, 0.0) : bentNormal;
    if (lightmapped) {
        diffuseAo = sideOcclusion(normalRoughnessAo.w) * mix(1.0, screenAo, LIGHTMAP_OCCLUSION);
        softDiffuse = baked.rgb;
        if (bakedWeight < 1.0) {
            diffuseAo = mix(ao, diffuseAo, bakedWeight);
            softDiffuse = mix(softLight(position, softNormal, v), baked.rgb, bakedWeight);
        }
    } else {
        softDiffuse = softLight(position, softNormal, v) * daylightTaken.x;
    }

    vec3 diffuseColor = baseColor * (1.0 - metallic) * multiBounceOcclusion(diffuseAo, baseColor);
    vec3 environmentDiffuse = softDiffuse * diffuseColor;
    // Light bounced off nearby surfaces on screen, which the occlusion took away from the soft light. A lightmap baked
    // its own bounce, and a toon surface keeps its flat soft light, so neither takes it. Puddle water lies open.
    if (!toon && !water && frame.occlusion.z > 0.0) {
        environmentDiffuse += bounce * baseColor * (1.0 - metallic) * (1.0 - bakedWeight);
    }
    if (translucency > 0.0) {
        environmentDiffuse += softLight(position, -n, v) * diffuseColor * translucency * transmissionTint * daylightTaken.x;
    }

    // Subsurface materials keep their diffuse light apart, for the blur to spread.
    float environmentIntensity = frame.backgroundRadiance.a;
    vec3 scattered = vec3(0.0);
    if (subsurface) {
        scattered = environmentDiffuse;
        environmentDiffuse = vec3(0.0);
    }

    vec3 environmentLight = environmentSpecular;

    // The coat reflects first and what it lets through lights the layers below.
    vec3 coatFresnel = fresnelSchlick(nDotV, CLEARCOAT_F0) * clearcoat;
    if (clearcoat > 0.0) {
        vec3 coatReflection = sampleReflection(position, reflect(-v, n), CLEARCOAT_ROUGHNESS * REFLECTION_LODS);
        coatReflection *= specularOcclusion(nDotV, ao, CLEARCOAT_ROUGHNESS);
        coatReflection = mix(coatReflection, traced.rgb, traced.a);
        coatReflection = mix(coatReflection, planar.rgb, planar.a);
        environmentLight = environmentLight * (1.0 - coatFresnel) + coatReflection * coatFresnel;
        environmentDiffuse *= 1.0 - coatFresnel;
    }

    vec3 color = environmentLight * environmentIntensity + environmentDiffuse + emissiveClearcoat.rgb;
    if (toon) {
        color += toonRim(materials[materialIndex], nDotV);
    }

    // The frame's light limit and its fade of local lights, both off unless the frame asks. They count light as times
    // the base colour it shows on a white light straight on: daylight is the suns and the sky before occlusion, which
    // the fade reads, and arrived is everything that lights the surface, which the limit reads. Reflections, glow and
    // a toon rim aren't light falling on the surface, so the limit leaves them as they are. A light added to the
    // colour below has to be added to these too.
    bool limited = frame.lightResponse.x > 0.0;
    bool fading = frame.lightResponse.w > 0.0;
    vec3 unlimited = color - environmentDiffuse;
    vec3 suns = vec3(0.0);
    vec3 sunsArrived = vec3(0.0);

    // Subsurface materials keep the diffuse light of every light apart, for the blur.
    Surface surface = Surface(n, v, nDotV, alpha, f0, multiscatter, baseColor, metallic, clearcoat, translucency, transmissionTint,
        foliage ? translucency : 0.0);
    // A pixel that takes none of the suns' light works none of them out, shadows and all.
    int sunCount = daylightTaken.z > 0.0 ? frame.lightCount : 0;
    for (int i = 0; i < sunCount; i++) {
        vec3 l = frame.lights[i].direction.xyz;
        vec3 diffuseLit;
        vec3 specularLit;
        if (!shade(surface, l, 0.0, diffuseLit, specularLit)) {
            continue;
        }

        // Light from behind is looked up from the side it arrives on.
        vec3 lightSide = dot(n, l) >= 0.0 ? n : -n;
        bool shadowed = SUN_SHADOWS && frame.lights[i].direction.w > 0.5;
        float channel = frame.lights[i].radiance.w;
        float shadow = 1.0;
        // A pixel that takes none of the suns' shadows looks none up.
        if (shadowed && daylightTaken.y > 0.0) {
            // Where the shadow map already blocks all the light, a contact shadow can take nothing more away.
            shadow = shadowVisibility(litPosition, lightSide, l, noiseAt, SOFT_SHADOWS);
            if (CONTACT_SHADOWS && shadow > 0.0 && !foliage) {
                shadow *= contactShadow(litPosition, lightSide, l, noiseAt);
            }
        }
        // The shadows' strength lightens the shade of the shadow map and of the baked mask, and not the occlusion. So
        // does a pixel that takes only a share of the suns' shadows.
        shadow = mix(1.0, shadow, frame.shadowSettings.x * daylightTaken.y);
        vec4 mask = mix(vec4(1.0), shadowMask, frame.shadowSettings.x);
        // What its shadow leaves of the light, from the shadow map, the baked mask or both, without the screen's
        // occlusion. The fade of the local lights below is measured with this, or a dark crease would let them back in.
        float unblocked = maskedVisibility(bakedWeight, mask, channel, shadowed, shadow);
        // A light without a shadow map would shine through everything, so nearby surfaces are all that can block it,
        // and it takes all of the occlusion. One with a shadow takes the direct share, and so does the part of the
        // light that the baked mask shadows.
        float visibility = shadowed
            ? unblocked * directAo
            : maskedVisibility(bakedWeight, mask * directAo, channel, false, screenAo);
        vec3 sun = sunlightReaching(litPosition, l, i) * daylightTaken.z;
        float facing = max(dot(n, l), 0.0) / PI;
        if (fading) {
            suns += sun * (unblocked * facing);
        }
        // The light limit counts what arrives, occlusion and all.
        if (limited) {
            sunsArrived += sun * (visibility * facing);
        }
        // A toon surface's bands take the shadow in with the angle, so a shadow's edge is a band's edge too.
        if (toon) {
            toonLight(surface, l, visibility, materials[materialIndex], diffuseLit, specularLit);
            visibility = 1.0;
        }

        vec3 reaching = sun * visibility;
        if (subsurface) {
            scattered += diffuseLit * reaching;
            color += specularLit * reaching;
        } else {
            color += (diffuseLit + specularLit) * reaching;
        }
    }

    // Point and spot lights, only those listed for this pixel's cluster. Those without a
    // shadow are blocked by nearby surfaces only, as suns without one are. Where daylight has faded them out
    // altogether, none is worked out.
    vec3 daylight = softDiffuse + suns;
    vec3 arrived = softDiffuse * diffuseAo + sunsArrived;
    float localFade = 1.0;
    if (fading) {
        localFade = localLightFade(daylight);

        // A surface's own light went in with its glow, which the limit leaves alone, so what fades comes out of both.
        vec3 fadedOwnLight = emissiveClearcoat.rgb * (ownLightShare * (1.0 - localFade));
        color -= fadedOwnLight;
        unlimited -= fadedOwnLight;
    }

    uint cluster = clusterAt(gl_FragCoord.xy, position);
    uint localCount = LOCAL_LIGHTS && localFade > 0.0 ? clusterLightCount(cluster) : 0u;
    for (uint i = 0; i < localCount; i++) {
        LocalLight light = localLights[clusterLight(cluster, i)];
        vec3 l;
        float reaching = localLightReaching(light, litPosition, l);
        if (reaching <= 0.0) {
            continue;
        }

        vec3 diffuseLit;
        vec3 specularLit;
        float wrap = light.falloff.w;
        if (!shade(surface, l, wrap, diffuseLit, specularLit)) {
            continue;
        }

        vec3 lightSide = dot(n, l) >= 0.0 ? n : -n;
        bool shadowed = LIGHT_SHADOWS && light.radianceShadow.w >= 0.0;
        // As for a sun: all of the occlusion without a shadow map, and the direct share with one or under the baked mask.
        float visibility = shadowed
            ? maskedVisibility(bakedWeight, shadowMask, localMaskChannel(light), true, localShadow(light, litPosition, lightSide, l, noiseAt, SOFT_SHADOWS)) * directAo
            : maskedVisibility(bakedWeight, shadowMask * directAo, localMaskChannel(light), false, screenAo);
        vec3 radiance = light.radianceShadow.rgb * (reaching * localFade);
        if (limited) {
            arrived += radiance * (visibility * wrappedAngle(dot(n, l), wrap) / PI);
        }
        if (toon) {
            toonLight(surface, l, visibility, materials[materialIndex], diffuseLit, specularLit);
            visibility = 1.0;
        }

        vec3 arriving = radiance * visibility;
        if (subsurface) {
            scattered += diffuseLit * arriving;
            color += specularLit * arriving;
        } else {
            color += (diffuseLit + specularLit) * arriving;
        }
    }

    // The light limit: under its knee the light is left alone, and above it bends towards the most, keeping its colour.
    if (limited) {
        float kept = lightLimitKept(max(arrived.r, max(arrived.g, arrived.b)));
        if (kept < 1.0) {
            color = unlimited + (color - unlimited) * kept;
            scattered *= kept;
        }
    }

    // An outline is ink on the surface, so it's drawn over the lit colour and then fogged and tinted like the rest.
    if (OUTLINES && (markedFlags & MATERIAL_OUTLINE) != 0u && frame.outline.w > 0.0) {
        float ink = outlineCoverage(n, length(position - frame.cameraPosition.xyz));
        color = mix(color, frame.outline.rgb, ink);
        scattered *= 1.0 - ink;
    }

    // Water tints everything on its way to the camera, which the blur can't redo, so
    // under water the light isn't spread.
    if (UNDERWATER && isUnderwater()) {
        outColor = vec4(throughWater(color + scattered, position), 1.0);
        return;
    }

    // The fog between the surface and the camera dims it and adds its own light. The light kept
    // apart for the subsurface blur is dimmed alike, and the fog's light goes with the rest.
    if (FOG) {
        vec4 fog = fogInFront(position, backgroundTexture);
        if (fog.a < 1.0) {
            color = color * fog.a + fog.rgb;
            scattered *= fog.a;
        }
    }

    // Distant surfaces melt into the background, which hides the horizon of a studio floor.
    // When the environment is the background, each one melts into the sky behind it.
    float fadeStart = frame.parameters.x;
    float fadeEnd = frame.parameters.y;
    if (HAZE && fadeEnd > fadeStart) {
        vec3 away = position - frame.cameraPosition.xyz;
        vec3 behind = frame.backgroundRadiance.rgb;
        if (frame.hazeColor.a > 0.5) {
            behind = frame.hazeColor.rgb;
        } else if (frame.showEnvironment == 1) {
            behind = skyBehind(backgroundTexture, normalize(away)) * frame.backgroundRadiance.a;
        }

        float fade = smoothstep(fadeStart, fadeEnd, hazeDistance(position));
        color = mix(color, behind, fade);
        scattered *= 1.0 - fade;
    } else if (AIR && frame.airSun.a > 0.5) {
        // Without a haze of its own, the physical sky's air dims far surfaces and adds its light.
        vec3 away = position - frame.cameraPosition.xyz;
        float distance = length(away);
        vec3 ambient = frame.flatIrradiance.rgb * frame.backgroundRadiance.a;
        color = throughAir(color, away / max(distance, 1e-4), distance, frame.airExtinction, frame.airSun,
            frame.skySun.xyz, ambient);
        scattered *= exp(-frame.airExtinction.rgb * distance);
    }

    // Clouds between the camera and a far mountain hide it, haze and all.
    vec3 away = position - frame.cameraPosition.xyz;
    float far = length(away);
    color = underClouds(color, away / max(far, 1e-4), max(far, 1e-4));

    outColor = vec4(color, 1.0);
    if (subsurface) {
        outScatter = vec4(scattered, float(materialIndex) + 1.0);
    }
}
