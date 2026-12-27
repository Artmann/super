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
#include "lighting_cuts.glsl"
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

#include "lighting_bindings.glsl"
#define SHARED_LIGHT_READER
#include "shared_light.glsl"
#include "lighting_atmosphere.glsl"
#include "lighting_shade.glsl"
#include "sun_shadows.glsl"
#include "lighting_reflections.glsl"
#include "screen_occlusion.glsl"
#include "toon.glsl"

// Four equal-weight samples match the second moments of a uniform rectangle
// (axis variance 1/3) or disk (1/4). Keep the range window centred for clustering.
void shadeArea(Surface s, LocalLight light, vec3 position,
               out vec3 diffuseLit, out vec3 specularLit) {
    vec3 centre = light.positionRange.xyz - position;
    vec3 right = light.directionCone.xyz;
    vec3 up = light.cookie.xyz;
    bool tube = light.directionCone.w < -4.5;
    vec4 weights = vec4(light.fade.x, light.falloff.yz, light.cookie.w);
    float extent = light.directionCone.w < -3.5 ? 0.5 : 0.57735027;
    float r2 = light.fade.y * light.fade.y;
    float centreDistance = length(centre);
    diffuseLit = vec3(0.0);
    specularLit = vec3(0.0);
    for (int i = 0; i < 4; i++) {
        vec3 offset = (i < 2 ? right : -right) + ((i & 1) == 0 ? up : -up);
        vec3 ray = centre + (tube ? right * (float(i) * 0.5 - 0.75) : extent * offset);
        float d2 = dot(ray, ray);
        float inverseDistance = inversesqrt(max(d2, 1e-8));
        vec3 diffuse;
        vec3 specular;
        if (shade(s, ray * inverseDistance, 0.0, diffuse, specular)) {
            // Centre attenuation already includes the emitter cosine. Correct both
            // that cosine and inverse-square falloff for each sample's distance.
            float weight = weights[i] * 0.25 * centreDistance * inverseDistance * (dot(centre, centre) + r2) / (d2 + r2);
            diffuseLit += diffuse * weight;
            specularLit += specular * weight;
        }
    }
}

void main() {
    float depth = texture(depthTexture, inUv).r;

    outScatter = vec4(0.0);

    // Reversed-Z: a depth of 0 is the far plane, so nothing was drawn here.
    if (depth == 0.0) {
        outColor = vec4(nothingDrawn(), 1.0);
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
    bool water = PUDDLES && normalRoughnessAo.w > 0.5 * (1.0 + WATER_SIDE);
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
    // fades in daylight as the local lights do. See lightSurfaceBy in surface_light.glsl.
    float bakedWeight = BAKED_LIGHTING ? max(baked.a, 0.0) : 0.0;
    float ownLightShare = ownLightShareOf(baked.a);
    bool lightmapped = bakedWeight > 0.0;
    // A surface that isn't lightmapped may ask to be lit somewhere else (lightSurfaceAt in surface_light.glsl), and its baked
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
    // takes (takeDaylight and takeSunlight in surface_light.glsl): of the soft light, of the suns' shadows and of the suns'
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
    if (SCREEN_BOUNCE && !toon && !water && frame.occlusion.z > 0.0) {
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
    bool limited = LIGHT_RESPONSE && frame.lightResponse.x != 0.0;
    bool fading = LIGHT_RESPONSE && frame.lightResponse.w > 0.0;
    vec3 unlimited = color - environmentDiffuse;
    vec3 suns = vec3(0.0);
    vec3 sunsArrived = vec3(0.0);

    // Subsurface materials keep the diffuse light of every light apart, for the blur.
    Surface surface = Surface(n, v, nDotV, alpha, f0, multiscatter, baseColor, metallic, clearcoat, translucency, transmissionTint,
        foliage ? translucency : 0.0, v);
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
    // A plain matte surface takes each light's diffuse light and nothing else of it, which is the same for every pixel
    // lit at one place. So where the frame holds the lights' sums at half resolution, such a pixel takes the sum of a
    // pixel beside it lit at the same place, and works the lights out below only where none is. The sum leaves out
    // the sheen shade() still gives a light where it and the view both skim the surface, the Fresnel term at a zero
    // f0, which is each pixel's own. So a pixel that works its lights out here is lit as if seen from straight on,
    // where that term is nothing, or it would come out brighter than the pixels beside it that took a sum.
    bool sharing = SHARED_LOCAL_LIGHTS && textureSize(sharedLightTexture, 0).x > 1;
    // Foliage shares too: its sum holds the light through it from behind apart from the light on its face, which
    // alone counts for the limit.
    if (sharing && localCount > 0u && !specular && !toon && !subsurface && !lightmapped && !water) {
        vec3 shadowedLight;
        vec3 openLight;
        float onFace;
        if (sharedLocalLight(ivec2(gl_FragCoord.xy), position, litPosition, n, emissiveClearcoat.a, shadowedLight, openLight, onFace)) {
            // As below: the lights without a shadow take all of the occlusion, and those with one the direct share.
            // Of foliage's light the limit counts what is on its face, not what shines through it.
            vec3 arriving = (shadowedLight * directAo + openLight * screenAo) * (localFade / PI);
            if (limited) {
                arrived += arriving * onFace;
            }
            color += baseColor * arriving;
            localCount = 0u;
        } else {
            surface.v = n;
            surface.nDotV = 1.0;
        }
    }
    // Far past the light limit the lights stop adding up (lightLimitStop), on a pixel that takes nothing of a light but
    // its diffuse light. The lights' own light is counted, before occlusion, as where their sums are shared.
    bool stopping = limited && !specular && !toon && !subsurface && !foliage && !lightmapped;
    vec2 stop = stopping ? lightLimitStop() : vec2(1e30, 2e30);
    vec3 fromLocals = vec3(0.0);
    for (uint i = 0; i < localCount; i++) {
        float takes = lightLimitTakes(fromLocals, stop);
        if (takes <= 0.0) {
            break;
        }

        LocalLight light = localLights[clusterLight(cluster, i)];
        vec3 l;
        float reaching = localLightReaching(light, litPosition, l);
        if (reaching <= 0.0) {
            continue;
        }

        vec3 diffuseLit;
        vec3 specularLit;
        float wrap = light.falloff.w;
        if (AREA_LIGHTS && light.directionCone.w < -2.5) {
            shadeArea(surface, light, litPosition, diffuseLit, specularLit);
        } else if (!shade(surface, l, wrap, diffuseLit, specularLit)) {
            continue;
        }

        vec3 lightSide = dot(n, l) >= 0.0 ? n : -n;
        bool shadowed = LIGHT_SHADOWS && light.radianceShadow.w >= 0.0;
        // As for a sun: all of the occlusion without a shadow map, and the direct share with one or under the baked mask.
        float unblocked = shadowed ? localShadow(light, litPosition, lightSide, l, noiseAt, SOFT_SHADOWS) : 1.0;
        float visibility = shadowed
            ? maskedVisibility(bakedWeight, shadowMask, localMaskChannel(light), true, unblocked) * directAo
            : maskedVisibility(bakedWeight, shadowMask * directAo, localMaskChannel(light), false, screenAo);
        vec3 whole = light.radianceShadow.rgb * (reaching * localFade);
        vec3 radiance = whole * takes;
        if (limited) {
            float onFace = wrappedAngle(dot(n, l), wrap) / PI;
            arrived += radiance * (onFace * visibility);
            // Of the light whole, not of what was taken of it: see lightLimitTakes.
            fromLocals += whole * (onFace * unblocked);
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
    // When the surface's own light counts, it is taken back out of the glow, where the daylight fade left it, as light
    // in times the base colour, and bends with the rest.
    if (limited) {
        vec3 ownGlow = vec3(0.0);
        if (frame.lightResponse.x < 0.0) {
            ownGlow = emissiveClearcoat.rgb * (ownLightShare * localFade);
            // Not baseColor, which puddle water has darkened by now.
            arrived += ownLightOf(ownGlow, baseColorMetallic.rgb, baseColorMetallic.a);
        }

        float kept = lightLimitKept(max(arrived.r, max(arrived.g, arrived.b)));
        if (kept < 1.0) {
            color = unlimited + (color - unlimited) * kept - ownGlow * (1.0 - kept);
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

    color = throughAtmosphere(color, position, scattered);

    outColor = vec4(color, 1.0);
    if (subsurface) {
        outScatter = vec4(scattered, float(materialIndex) + 1.0);
    }
}
