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
    if (frame.cloudLight.w < 0.5) {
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

const int BLOCKER_SAMPLES = 16;
const int SHADOW_SAMPLES = 24;

// Contact shadows walk this many steps towards the sun, and count a surface as in the way
// when the ray passes more than this many metres behind it.
const int CONTACT_STEPS = 12;
const float CONTACT_THICKNESS = 0.02;
// A surface more than this far in front of the ray is a nearer object passing in front, not
// something touching, and the shadow maps already cover it.
const float CONTACT_DEPTH_LIMIT = 0.15;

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

// How soft the step from one toon band to the next is, as a share of a band.
const float TOON_EDGE = 0.04;

// How much light, as a share of one band, must arrive before a toon surface's first band lights it: a little, so the
// line where light gives way to shade sits near where the surface turns from the light.
const float TOON_FIRST_BAND = 0.1;

// A toon highlight shows where the GGX highlight is past half its peak, on surfaces smoother than this roughness.
const float TOON_ROUGHEST = 0.75;

// Cel shading for one light, in place of shade()'s: the light that arrives, its angle times what the shadow lets
// through, falls into the material's bands or is read across its ramp, and shine is a hard spot as bright as the lit
// colour, white or, for metal, the metal's own. Both are for each unit of the light's brightness, as shade()'s are,
// with the shadow already taken.
void toonLight(Surface s, vec3 l, float visibility, Material m, out vec3 diffuseLit, out vec3 specularLit) {
    float arriving = max(dot(s.n, l), 0.0) * visibility;
    vec3 band;
    if (m.toonSteps > 0.0) {
        // One step up just past each whole band, softened over TOON_EDGE so its edge doesn't crawl.
        float k = arriving * m.toonSteps + (1.0 - TOON_FIRST_BAND);
        float steps = floor(k) - 1.0 + smoothstep(0.0, TOON_EDGE, fract(k));
        band = vec3(clamp(steps, 0.0, m.toonSteps) / m.toonSteps);
    } else {
        // Kept inside the first and last texels, so a ramp that repeats doesn't blend its two ends.
#ifdef SUPER_WEB
        float texel = 0.5 / float(textureSize(sampler2DArray(toonRampTexture_image, mipSampler), 0).x);
        band = textureLod(sampler2DArray(toonRampTexture_image, mipSampler),
            vec3(clamp(arriving, texel, 1.0 - texel), 0.5, float(m.toonRamp)), 0.0).rgb;
#else
        float texel = 0.5 / float(textureSize(textures[m.toonRamp], 0).x);
        band = textureLod(textures[m.toonRamp], vec2(clamp(arriving, texel, 1.0 - texel), 0.5), 0.0).rgb;
#endif
    }

    diffuseLit = (1.0 - s.metallic) * s.baseColor / PI * band;

    vec3 h = normalize(s.v + l);
    float alpha2 = s.alpha * s.alpha;
    float peak = distributionGgx(max(dot(s.n, h), 0.0), s.alpha) * PI * alpha2;
    float glossy = 1.0 - smoothstep(TOON_ROUGHEST - 0.1, TOON_ROUGHEST, sqrt(s.alpha));
    float spot = smoothstep(0.5 - TOON_EDGE, 0.5 + TOON_EDGE, peak * arriving) * glossy;
    specularLit = mix(vec3(1.0), s.baseColor, s.metallic) * spot / PI;
}

// The rim of light a toon material adds where its surface turns away from the camera, a band along the outline.
vec3 toonRim(Material m, float nDotV) {
    return m.toonRim.rgb * smoothstep(0.65, 0.75, 1.0 - nDotV);
}

// The eight directions an outline looks for an edge in, a thickness away.
const vec2 OUTLINE_DIRECTIONS[8] = vec2[8](
    vec2(1.0, 0.0), vec2(-1.0, 0.0), vec2(0.0, 1.0), vec2(0.0, -1.0),
    vec2(0.7071, 0.7071), vec2(-0.7071, 0.7071), vec2(0.7071, -0.7071), vec2(-0.7071, -0.7071));

// A neighbour this much further from the camera than the pixel, as a share of the pixel's distance, is behind an edge.
const float OUTLINE_DEPTH_STEP = 0.06;

// Normals that turn more than this from the pixel's, as the cosine between them, are across a crease.
const float OUTLINE_CREASE = 0.75;

// How much of an outline covers a pixel of an outlined surface at this distance from the camera: all of it where a
// pixel a thickness away lies well behind, or nothing was drawn there, as along the shape's silhouette, or faces
// another way, as across a crease, faded out over frame.outlineFade. The line falls on the surface's own side of the
// silhouette, so it never covers what's behind.
float outlineCoverage(vec3 n, float away) {
    float fade = 1.0 - smoothstep(frame.outlineFade.x, frame.outlineFade.y, away);
    if (fade <= 0.0) {
        return 0.0;
    }

    ivec2 here = ivec2(gl_FragCoord.xy);
    ivec2 last = ivec2(frame.screen.xy) - 1;
    for (int i = 0; i < 8; i++) {
        ivec2 at = clamp(here + ivec2(round(OUTLINE_DIRECTIONS[i] * frame.outline.w)), ivec2(0), last);
        float depth = texelFetch(depthTexture, at, 0).r;
        if (depth == 0.0) {
            return fade;
        }

        vec2 uv = (vec2(at) + 0.5) * frame.screen.zw;
        vec4 world = frame.inverseViewProjection * vec4(uv * 2.0 - 1.0, depth, 1.0);
        float there = length(world.xyz / world.w - frame.cameraPosition.xyz);
        vec3 facing = octahedralDecode(texelFetch(normalRoughnessAoTexture, at, 0).xy);
        if (there > away * (1.0 + OUTLINE_DEPTH_STEP) || dot(facing, n) < OUTLINE_CREASE) {
            return fade;
        }
    }

    return 0.0;
}

// How far inside a cascade's map the point is, as a share of the map from its nearest
// edge, leaving room for the filter: below 0 is outside.
float cascadeMargin(int c, vec3 position, float inset) {
    vec4 projected = frame.shadowMatrices[c] * vec4(position, 1.0);
    vec2 uv = projected.xy * 0.5 + 0.5;
    vec2 margins = min(uv - inset, 1.0 - inset - uv);
    return projected.z > 0.0 && projected.z < 1.0 ? min(margins.x, margins.y) : -1.0;
}

// The first cascade whose map holds the point with room for the filter around it, or -1
// when none does. Near the edge of its map a point hands over to the next cascade, more
// often the nearer it is, so the line where the sharpness changes melts into noise that
// anti-aliasing smooths. In the last map, edge says how far into that band it is.
int shadowCascade(vec3 position, float inset, vec3 noiseAt, out float edge) {
    edge = 0.0;
    float band = frame.shadowFade.z;
    for (int c = 0; c < frame.shadowCascades; c++) {
        float margin = cascadeMargin(c, position, inset);
        if (margin <= 0.0) {
            continue;
        }

        float handOver = 1.0 - clamp(margin / band, 0.0, 1.0);
        if (c + 1 == frame.shadowCascades) {
            edge = handOver;
            return c;
        }

        bool next = handOver > 0.0 && shadowNoise(noiseAt, 37.0) < handOver
            && cascadeMargin(c + 1, position, inset) > 0.0;
        return next ? c + 1 : c;
    }
    return -1;
}

// How far shadows have faded out at a point, from 0 to 1: with distance from the camera,
// so they end smoothly rather than at a line, and at the edge of the last map.
float shadowFadeOut(vec3 position, float edge) {
    float distance = length(position - frame.cameraPosition.xyz);
    float far = frame.shadowFade.x < frame.shadowFade.y
        ? smoothstep(frame.shadowFade.x, frame.shadowFade.y, distance) : 0.0;
    return max(far, smoothstep(0.0, 1.0, edge));
}

// Soft shadow that is sharp where an object touches the surface and blurs with
// distance, like a real studio light. Returns 1 for fully lit.
float shadowVisibility(vec3 position, vec3 n, vec3 l, vec3 noiseAt) {
    float lightAngle = frame.parameters.z;
    float nDotL = clamp(dot(n, l), 0.05, 1.0);
    float texel = 1.0 / float(textureSize(shadowDepthTexture, 0).x);

    float edge;
    int cascade = shadowCascade(position, 2.0 * texel, noiseAt, edge);
    if (cascade < 0) {
        return 1.0;
    }

    float fadeOut = shadowFadeOut(position, edge);
    if (fadeOut >= 1.0) {
        return 1.0;
    }

    // Moving the point two texels off its surface stops it shadowing itself.
    float normalOffset = 4.0 * frame.shadowRadii[cascade] * texel;
    vec4 projected = frame.shadowMatrices[cascade] * vec4(position + n * normalOffset * (1.0 - nDotL), 1.0);
    vec2 uv = projected.xy * 0.5 + 0.5;
    float depth = projected.z;
    if (depth <= 0.0 || depth >= 1.0) {
        return 1.0;
    }

    // One unit across the map covers as far as depthScale units of depth do, so a slope's
    // bias is the sample offset times the slope, times depthScale.
    float depthScale = frame.shadowDepthScales[cascade];
    float slope = min(sqrt(1.0 - nDotL * nDotL) / nDotL, 2.0);
    float layer = float(cascade);
    float rotation = shadowNoise(noiseAt, 0.0) * 2.0 * PI;
    float searchRadius = max(lightAngle * 0.2, 2.0 * texel);
    float blockerDepth = depth + (2.0 * texel + searchRadius * slope) * depthScale;

    // A sun so small that the search spans only two texels each way, as a sun of size 0 does: every tap below reads a
    // texel less than two from the point's own, so the 6 x 6 round it hold all they can find. Most of a sunlit picture
    // has no blocker that near, and nine gathers find that out for less than the sixteen taps would. Where one of the
    // 36 is a blocker, the search runs as before.
    if (searchRadius <= 2.0 * texel) {
        float size = float(textureSize(shadowDepthTexture, 0).x);
        vec2 first = floor(uv * size) - 2.0;
        float nearest = 0.0;
        for (int y = 0; y < 3; y++) {
            for (int x = 0; x < 3; x++) {
                // Each gather reads the 2 x 2 texels round the corner it is centred on.
                vec4 four = textureGather(shadowDepthTexture, vec3((first + vec2(2 * x + 1, 2 * y + 1)) / size, layer), 0);
                nearest = max(nearest, max(max(four.x, four.y), max(four.z, four.w)));
            }
        }
        if (nearest <= blockerDepth) {
            return 1.0;
        }
    }

    // Reversed-Z: blockers sit nearer the light, which means a larger depth.
    float blockerSum = 0.0;
    int blockers = 0;
    for (int i = 0; i < BLOCKER_SAMPLES; i++) {
        vec2 offset = diskSample(i, BLOCKER_SAMPLES, rotation) * searchRadius;
        float stored = texture(shadowDepthTexture, vec3(uv + offset, layer)).r;
        if (stored > blockerDepth) {
            blockerSum += stored;
            blockers++;
        }
    }
    if (blockers == 0) {
        return 1.0;
    }

    float penumbra = clamp((blockerSum / float(blockers) - depth) / depthScale * lightAngle, 1.5 * texel, searchRadius);
    float reference = depth + (2.0 * texel + penumbra * slope) * depthScale;
    float visibility = 0.0;
    for (int i = 0; i < SHADOW_SAMPLES; i++) {
        vec2 offset = diskSample(i, SHADOW_SAMPLES, rotation) * penumbra;
        visibility += texture(shadowCompareTexture, vec4(uv + offset, layer, reference));
    }
    return mix(visibility / float(SHADOW_SAMPLES), 1.0, fadeOut);
}

// What the reflection probes, or the studio where there are none, show in a direction.
vec3 sampleReflection(vec3 position, vec3 direction, float lod) {
    return probeReflection(probeTexture, reflectionTexture, gl_FragCoord.xy, position, direction, lod);
}

// Light blocked by something touching the surface, nearer than the shadow maps' texels can
// tell: walks frame.shadowFade.w metres towards the light, seeing each step where the camera
// sees it, and darkens the light where the step is behind what the camera sees there. A
// surface far more in front of the ray than the ray is long is a nearer object passing
// across it, not something touching, so it doesn't count. Hits near the ray's end fade, as
// does the whole effect towards the edge of the first cascade, past which it isn't drawn.
// Returns 1 for fully lit.
float contactShadow(vec3 position, vec3 n, vec3 l, vec3 noiseAt) {
    float reach = frame.shadowFade.w;
    if (reach <= 0.0) {
        return 1.0;
    }

    // The first cascade's map spans its radius each way from its centre.
    vec4 inFirst = frame.shadowMatrices[0] * vec4(position, 1.0);
    float strength = 1.0 - smoothstep(0.9, 1.0, length(inFirst.xy));
    if (strength <= 0.0) {
        return 1.0;
    }

    float stepLength = reach / float(CONTACT_STEPS);
    float noise = shadowNoise(noiseAt, 71.0);
    vec3 start = position + n * 0.005;
    for (int i = 0; i < CONTACT_STEPS; i++) {
        float travelled = (float(i) + noise) * stepLength;
        vec4 clip = frame.viewProjection * vec4(start + l * travelled, 1.0);
        if (clip.w <= 0.0) {
            break;
        }

        vec2 uv;
        float gap = depthGap(depthTexture, clip, uv);
        if (uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0) {
            break;
        }

        if (gap > CONTACT_THICKNESS && gap < CONTACT_DEPTH_LIMIT) {
            float blocked = 1.0 - smoothstep(0.75, 1.0, travelled / reach);
            return 1.0 - blocked * strength;
        }
    }
    return 1.0;
}

// How far from the plane a surface still takes the planar reflection, in metres: it fades out from the first to the
// second. The plane's own surfaces sit on it, give or take how they were modelled.
const float PLANAR_NEAR = 0.01;
const float PLANAR_FAR = 0.05;
// The mip the planar reflection's height is read at: blurred enough that an edge of what is reflected doesn't snap the
// blur from sharp to soft.
const float PLANAR_HEIGHT_LOD = 3.0;
// How far a bumpy normal bends the reflection across the picture, in metres along the bent ray.
const float PLANAR_BEND = 0.5;

// The planar reflection for a point on its plane: rgb the light the mirror saw there and a how far to trust it. A
// rough surface spreads its reflection, and the spread grows with how far the ray goes past the plane before it
// meets something, so what stands on the plane reflects sharp at its foot and softer up its height. The trust fades
// off the plane, on surfaces that don't face up, on rough ones, where nothing was drawn and towards the edge of the
// picture, and there the probes and the traced reflection show through.
vec4 planarReflection(vec3 position, vec3 n, vec3 v, float roughness) {
    if (frame.mirrorPlane.y < 0.5) {
        return vec4(0.0);
    }

    float onPlane = 1.0 - smoothstep(PLANAR_NEAR, PLANAR_FAR, abs(position.y - frame.mirrorPlane.x));
    float facing = smoothstep(0.7, 0.9, n.y);
    float smooth_ = 1.0 - smoothstep(0.5, 0.8, roughness);
    float weight = onPlane * facing * smooth_;
    if (weight <= 0.0) {
        return vec4(0.0);
    }

    // The flat plane's reflection of a point on it is where the mirrored camera sees that point. A bumpy normal bends
    // the ray off the flat one, which moves where it is read.
    vec3 bent = reflect(-v, n) - reflect(-v, vec3(0.0, 1.0, 0.0));
    vec4 clip = frame.mirrorViewProjection * vec4(position + bent * PLANAR_BEND, 1.0);
    if (clip.w <= 0.0) {
        return vec4(0.0);
    }

    vec2 uv = clip.xy / clip.w * 0.5 + 0.5;
    vec2 edge = min(uv, 1.0 - uv);
    weight *= smoothstep(0.0, 0.05, min(edge.x, edge.y));
    if (weight <= 0.0) {
        return vec4(0.0);
    }

    // The ray spreads by about alpha for each metre it goes, and it goes as far past the plane as what it meets
    // stands over it. Seen from the mirrored camera, which is the camera's height on the other side, that spread
    // covers h / (h + camera height) of the picture's pixels per unit tangent. The height is read as wide as the
    // widest blur could reach, so a point beside what is reflected, where nothing was drawn, still blurs it over. That
    // wide read takes in the tall parts too, so it is read again only as wide as the blur it gave, which lets the foot
    // of what stands on the plane come back sharp.
    float alpha = roughness * roughness;
    float pixels = frame.mirrorPlane.w * alpha;
    for (int pass = 0; pass < 2; pass++) {
        float reach = clamp(log2(max(2.0 * pixels, 1.0)) + 1.0, PLANAR_HEIGHT_LOD, frame.mirrorEye.w);
        vec4 heights = textureLod(planarTexture, vec3(uv, 1.0), reach);
        float height = heights.r / max(heights.a, 1e-3);
        // An orthographic camera's rays don't spread from an eye, so the blur is the spread itself, in metres.
        float spread = frame.mirrorPlane.z < 0.0 ? height : height / max(height + frame.mirrorPlane.z, 1e-3);
        pixels = frame.mirrorPlane.w * alpha * spread;
    }

    float lod = clamp(log2(max(2.0 * pixels, 1.0)), 0.0, frame.mirrorEye.w);

    // Cleared to nothing, so a blurred texel's light is weighed by what was drawn in it.
    vec4 seen = textureLod(planarTexture, vec3(uv, 0.0), lod);
    vec3 light = seen.rgb / max(seen.a, 1e-3) / max(frame.backgroundRadiance.a, 1e-3);
    return vec4(light, weight * clamp(seen.a, 0.0, 1.0));
}

// How much a half-resolution reflection counts for a pixel it wasn't traced from. Two surfaces at different distances
// or facing different ways reflect different things, so one's ray says little about the other.
const float TRACED_DEPTH_FALLOFF = 40.0;
const float TRACED_NORMAL_POWER = 16.0;

// The screen-space reflection traced for a pixel: rgb the colour and a how far to trust it. At full resolution it is
// the pixel's own ray. At half resolution only one pixel of each block of four was traced this frame, so the pixel
// blends the four traced round it, each weighed by how near it is and how alike its surface: the same depth and the
// same normal count in full, and a ray from across an edge counts for almost nothing.
vec4 tracedReflection(ivec2 pixel, float depth, vec3 n) {
    ivec2 size = textureSize(depthTexture, 0);
    ivec2 cells = textureSize(tracedTexture, 0);
    if (cells == size) {
        vec4 own = texelFetch(tracedTexture, pixel, 0);
        return own.a < 0.0 ? vec4(0.0) : own;
    }

    // Where the pixel sits among the traced ones, which are two pixels apart: on one, or halfway between two.
    ivec2 fromFirst = pixel - tracedCorner();
    ivec2 first = fromFirst >> 1;
    vec2 between = vec2(fromFirst & 1) * 0.5;

    vec3 color = vec3(0.0);
    float trust = 0.0;
    float total = 0.0;
    for (int i = 0; i < 4; i++) {
        ivec2 corner = ivec2(i & 1, i >> 1);
        ivec2 cell = clamp(first + corner, ivec2(0), cells - 1);
        vec4 tap = texelFetch(tracedTexture, cell, 0);
        if (tap.a < 0.0) {
            continue;
        }

        ivec2 from = tracedPixel(cell, size);
        float fromDepth = texelFetch(depthTexture, from, 0).r;
        vec3 fromNormal = octahedralDecode(texelFetch(normalRoughnessAoTexture, from, 0).xy);
        vec2 nearness = mix(1.0 - between, between, vec2(corner));
        // A little weight even at no nearness, so a pixel on a traced one still has neighbours to fall back on.
        float weight = (nearness.x * nearness.y + 0.02)
            * exp(-abs(fromDepth / depth - 1.0) * TRACED_DEPTH_FALLOFF)
            * pow(max(dot(n, fromNormal), 0.0), TRACED_NORMAL_POWER);
        color += tap.rgb * tap.a * weight;
        trust += tap.a * weight;
        total += weight;
    }

    // A ray that found nothing has no colour, so the colour is the average of those that did.
    return total > 1e-6 ? vec4(color / max(trust, 1e-6), trust / total) : vec4(0.0);
}

// How fast a half-resolution pixel of occlusion stops counting as its depth leaves the pixel's own.
const float OCCLUSION_DEPTH_FALLOFF = 40.0;

// The ambient occlusion for a pixel: xyz the bent normal in view space and w how much of the sky the point sees. At
// full resolution it is the pixel's own. At half resolution only one pixel of each block of four was worked out this
// frame, and at quarter resolution one of each block of sixteen, so the pixel blends the four cells round it, each
// weighed by how near it is and how close its depth is, which keeps one object's occlusion from spilling over its edge
// onto what lies behind. The bounce found with it is read the same way.
vec4 screenOcclusionAt(ivec2 pixel, float depth, out vec3 bounce) {
    ivec2 size = textureSize(depthTexture, 0);
    ivec2 cells = textureSize(ambientOcclusionTexture, 0);
    if (cells == size) {
        vec4 own = texelFetch(ambientOcclusionTexture, pixel, 0);
        bounce = texelFetch(bounceTexture, pixel, 0).rgb;
        return vec4(octahedralDecode(own.xy * 2.0 - 1.0), own.z);
    }

    // The targets are half the screen's size each way, rounded up, or a quarter of it. Both ways are asked, since a
    // screen one or two pixels wide rounds up to the same width at either.
    int scale = all(greaterThanEqual(cells * 2, size)) ? 2 : 4;

    // One frame's occlusion belongs to the pixel traced that frame. Averaged over the last frames by ao_temporal.frag
    // it belongs to all the pixels of its block alike, so to the block's middle: read as if it sat on this frame's
    // traced pixel, the shading of a crease would shift by a pixel from frame to frame. The texture's alpha counts
    // the frames averaged, as a share of eight. Four of them have been round a block of four once, and eight, the
    // most it counts, have been twice round the quarters of a block of sixteen.
    float settledFrames = float(min(scale * scale, 8));
    float frames = texelFetch(ambientOcclusionTexture, min(pixel / scale, cells - 1), 0).a * 8.0;
    float averaged = clamp((frames - 1.0) / (settledFrames - 1.0), 0.0, 1.0);
    vec2 fromFirst = vec2(pixel) - mix(vec2(tracedCorner(scale)), vec2(0.5 * float(scale - 1)), averaged);
    ivec2 first = ivec2(floor(fromFirst / float(scale)));
    vec2 between = fromFirst / float(scale) - vec2(first);

    vec3 bent = vec3(0.0);
    float visibility = 0.0;
    float total = 0.0;
    bounce = vec3(0.0);
    for (int i = 0; i < 4; i++) {
        ivec2 corner = ivec2(i & 1, i >> 1);
        ivec2 cell = clamp(first + corner, ivec2(0), cells - 1);
        vec4 tap = texelFetch(ambientOcclusionTexture, cell, 0);
        // An averaged cell is compared by the pixel that sits in its block where this pixel sits in its own, which is
        // the same every frame. A block across the edge of something in front never gets that far: its history starts
        // over each time the traced pixel changes surface.
        ivec2 from = averaged > 0.5 ? min(cell * scale + (pixel & (scale - 1)), size - 1) : tracedPixel(cell, size, scale);
        float fromDepth = texelFetch(depthTexture, from, 0).r;
        vec2 nearness = mix(1.0 - between, between, vec2(corner));
        // A little weight even at no nearness and across an edge, so the pixel always has something to read.
        float weight = (nearness.x * nearness.y + 0.02)
            * (exp(-abs(fromDepth / depth - 1.0) * OCCLUSION_DEPTH_FALLOFF) + 1e-4);
        bent += octahedralDecode(tap.xy * 2.0 - 1.0) * weight;
        visibility += tap.z * weight;
        bounce += texelFetch(bounceTexture, cell, 0).rgb * weight;
        total += weight;
    }
    bounce /= total;

    // Directions that cancel leave no bent normal. A zero one tells the caller to keep the surface's own.
    return vec4(dot(bent, bent) > 1e-12 ? normalize(bent) : vec3(0.0), visibility / total);
}

void main() {
    float depth = texture(depthTexture, inUv).r;

    outScatter = vec4(0.0);

    // Reversed-Z: a depth of 0 is the far plane, so nothing was drawn here.
    if (depth == 0.0) {
        if (isUnderwater()) {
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

            outColor = vec4(fogOverSky(underClouds(background * frame.backgroundRadiance.a, direction, 0.0), inUv), 1.0);
            return;
        }

        outColor = vec4(fogOverSky(frame.backgroundRadiance.rgb, inUv), 1.0);
        return;
    }

    vec4 baseColorMetallic = texture(baseColorMetallicTexture, inUv);
    vec4 normalRoughnessAo = texture(normalRoughnessAoTexture, inUv);

    vec3 baseColor = baseColorMetallic.rgb;
    float metallic = baseColorMetallic.a;
    vec3 n = octahedralDecode(normalRoughnessAo.xy);
    float roughness = clamp(normalRoughnessAo.z, 0.045, 1.0);
    // Left out, the occlusion pass never ran, so its target holds nothing to read.
    bool occlusionOff = isOff(OFF_AMBIENT_OCCLUSION);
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
    bool toon = (markedFlags & MATERIAL_TOON) != 0u;
    bool subsurface = marked && !toon && materials[materialIndex].subsurface.w > 0.0 && !isOff(OFF_SUBSURFACE);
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
    bool specular = !isOff(OFF_SPECULAR) && !toon;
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
        if (!isOff(OFF_MULTISCATTER_SPECULAR)) {
            multiscatter = multiscatterCompensation(f0, nDotV, roughness);
        }
        reflectedLight = sampleReflection(position, reflect(-v, n), roughness * REFLECTION_LODS);
    }

    // What reflections.frag traced on screen for this pixel, weighed by how much of its reflection is traced. With
    // specular off the coat is already 0 and traceStrength is too.
    float strength = traceStrength(roughness, clearcoat);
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
    vec4 planar = specular ? planarReflection(position, n, v, roughness) : vec4(0.0);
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
        bool shadowed = frame.lights[i].direction.w > 0.5;
        float channel = frame.lights[i].radiance.w;
        float shadow = 1.0;
        // A pixel that takes none of the suns' shadows looks none up.
        if (shadowed && daylightTaken.y > 0.0) {
            // Where the shadow map already blocks all the light, a contact shadow can take nothing more away.
            shadow = shadowVisibility(litPosition, lightSide, l, noiseAt);
            if (shadow > 0.0 && !foliage) {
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
    uint localCount = localFade > 0.0 ? clusterLightCount(cluster) : 0u;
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
        bool shadowed = light.radianceShadow.w >= 0.0;
        // As for a sun: all of the occlusion without a shadow map, and the direct share with one or under the baked mask.
        float visibility = shadowed
            ? maskedVisibility(bakedWeight, shadowMask, localMaskChannel(light), true, localShadow(light, litPosition, lightSide, l, noiseAt)) * directAo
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
    if ((markedFlags & MATERIAL_OUTLINE) != 0u && frame.outline.w > 0.0) {
        float ink = outlineCoverage(n, length(position - frame.cameraPosition.xyz));
        color = mix(color, frame.outline.rgb, ink);
        scattered *= 1.0 - ink;
    }

    // Water tints everything on its way to the camera, which the blur can't redo, so
    // under water the light isn't spread.
    if (isUnderwater()) {
        outColor = vec4(throughWater(color + scattered, position), 1.0);
        return;
    }

    // The fog between the surface and the camera dims it and adds its own light. The light kept
    // apart for the subsurface blur is dimmed alike, and the fog's light goes with the rest.
    vec4 fog = fogInFront(position, backgroundTexture);
    if (fog.a < 1.0) {
        color = color * fog.a + fog.rgb;
        scattered *= fog.a;
    }

    // Distant surfaces melt into the background, which hides the horizon of a studio floor.
    // When the environment is the background, each one melts into the sky behind it.
    float fadeStart = frame.parameters.x;
    float fadeEnd = frame.parameters.y;
    if (fadeEnd > fadeStart) {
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
    } else if (frame.airSun.a > 0.5) {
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
