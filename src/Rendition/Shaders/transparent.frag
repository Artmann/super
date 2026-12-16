#version 460
#extension GL_EXT_nonuniform_qualifier : require
#extension GL_GOOGLE_include_directive : require
#include "common.glsl"
#include "brdf.glsl"
#include "material.glsl"
#include "light_data.glsl"
#include "reflection_probes.glsl"
#include "sky.glsl"
#include "fog.glsl"
// Of the lighting pass's parts, the glass is built without the local lights, specular light, multiscatter, fog and air
// as the frame leaves them out (TransparentPass.cs).
#include "lighting_cuts.glsl"

layout(location = 0) in vec3 inNormal;
layout(location = 2) in vec2 inUv;
layout(location = 3) in vec3 inPosition;
layout(location = 10) flat in float inFade; // how much of the copy is drawn; see instanceFade in instances.glsl
#ifdef SUPER_D3D12
// Direct3D 12 links inputs to gbuffer.vert's outputs by register, so the ones in between are declared too, unread.
layout(location = 1) in vec4 inTangent;
layout(location = 4) in vec2 inUv2;
layout(location = 5) in vec3 inClipNow;
layout(location = 6) in vec3 inClipBefore;
layout(location = 7) in vec2 inLightmapUv;
layout(location = 8) flat in ivec4 inLightmap;
layout(location = 9) in vec3 inChunkPosition;
#endif

layout(set = 2, binding = 0) uniform samplerCube reflectionTexture;
layout(set = 2, binding = 1) uniform samplerCube irradianceTexture;
layout(set = 2, binding = 2) uniform sampler2D sceneColor; // The picture behind, with blurrier mips.
layout(set = 2, binding = 3) uniform sampler2D sceneDepth;
layout(set = 2, binding = 4) uniform samplerCubeArray probeTexture;
// The environment without the sun's disc, what fog melts into.
layout(set = 2, binding = 5) uniform samplerCube backgroundTexture;

layout(location = 0) out vec4 outColor;

// How far bent light is followed before it's looked up, in metres. Further bends more
// but more often misses what's really behind.
const float REFRACTION_REACH = 0.5;
// How many mips blurrier the scene behind looks per unit of roughness.
const float FROST_LODS = 8.0;

// Where on screen the light reaching this pixel through the glass comes from. It's bent
// by the IOR and followed a short way, but never to something in front of the glass.
vec2 refractedUv(vec2 here, vec3 v, vec3 n, float ior) {
    if (ior <= 1.0001) {
        return here;
    }

    vec3 bent = refract(-v, n, 1.0 / ior);
    float reach = REFRACTION_REACH;
    float behind = texture(sceneDepth, here).r;
    if (behind > 0.0) {
        vec4 world = frame.inverseViewProjection * vec4(here * 2.0 - 1.0, behind, 1.0);
        reach = min(reach, distance(world.xyz / world.w, inPosition));
    }

    vec4 clip = frame.viewProjection * vec4(inPosition + bent * reach, 1.0);
    if (clip.w <= 1e-5) {
        return here;
    }

    vec2 uv = clip.xy / clip.w * 0.5 + 0.5;
    if (any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) {
        return here;
    }

    // Reversed-Z: nearer is larger.
    if (texture(sceneDepth, uv).r > gl_FragCoord.z) {
        return here;
    }

    return uv;
}

// How much of the glass shows, from 0 to 1. A copy fading out with distance fades its opacity
// rather than dithering, as glass blends anyway; two versions cross-fading each show their share.
// With a soft edge, the glass fades out where the scene behind comes within that many metres of
// it, as water does where it meets the shore. With Graphics.Drawing.Fades off, neither fades.
float glassShown(Material material, vec2 here) {
    if (isOff(OFF_FADES)) {
        return 1.0;
    }

    float shown = inFade == 0.0 ? 1.0 : abs(inFade);
    if (material.softEdge > 0.0) {
        float behind = texture(sceneDepth, here).r;
        if (behind > 0.0) { // Reversed-Z: 0 is the sky, which is never near.
            vec4 world = frame.inverseViewProjection * vec4(here * 2.0 - 1.0, behind, 1.0);
            float gap = distance(world.xyz / world.w, inPosition);
            shown *= clamp(gap / material.softEdge, 0.0, 1.0);
        }
    }

    return shown;
}

// Glass reflects its surroundings at full strength however clear it is. Only its own
// colour is scaled by opacity. When it sees the scene through the copy (draw.tint.w), it
// adds what's behind, bent and blurred, and covers the pixel. Otherwise the output is
// premultiplied by alpha and blends over what's there.
void main() {
    Material material = materials[draw.material];
    vec4 baseColor = texture(MATERIAL_TEXTURE(material, baseColorTexture), inUv, frame.mipBias) * material.baseColor * vec4(draw.tint.rgb, 1.0);
    // Opacity can come from either texture, as in surface.glsl and shadow.frag: a material
    // graph keeps it in the surface texture's alpha.
    baseColor.a *= texture(MATERIAL_TEXTURE(material, surfaceTexture), inUv, frame.mipBias).a;
    vec3 emissive = isOff(OFF_EMISSIVE) ? vec3(0.0) : texture(MATERIAL_TEXTURE(material, emissiveTexture), inUv, frame.mipBias).rgb * material.emissive.rgb;
    float roughnessOfSurface = material.roughness;

    // A see-through ghost is one matte colour that glows a little, like solid ghosts in
    // surface.glsl, with the world showing through as much as its opacity says.
    if (draw.ghost.a > 0.0) {
        vec3 color = clamp(draw.ghost.rgb, 0.0, 1.0);
        baseColor = vec4(color, draw.ghost.a);
        emissive = color * GHOST_GLOW * draw.ghost.a;
        roughnessOfSurface = 0.7;
    }

    // With materials off, see-through things keep how see-through they are, and only that:
    // plain clay in colour, matte, and clear, with no bending or frosting of what's behind.
    bool plain = isOff(OFF_MATERIALS) && draw.ghost.a <= 0.0;
    if (plain) {
        baseColor.rgb = PLAIN_COLOR;
        roughnessOfSurface = PLAIN_ROUGHNESS;
    }

    vec3 n = normalize(gl_FrontFacing ? inNormal : -inNormal);
    vec3 v = normalize(frame.cameraPosition.xyz - inPosition);
    float nDotV = max(dot(n, v), 1e-4);
    float roughness = clamp(roughnessOfSurface, 0.045, 1.0);
    float alpha = roughness * roughness;
    // With Graphics.Lighting.Specular off a zero f0 leaves no highlight and no reflection, only the diffuse light.
    bool specularOn = SPECULAR && !isOff(OFF_SPECULAR);
    vec3 f0 = specularOn ? vec3(0.04) : vec3(0.0);

    vec3 multiscatter = vec3(1.0);
    vec3 specular = vec3(0.0);
    if (specularOn) {
        vec2 brdf = environmentBrdf(roughness, nDotV);
        if (MULTISCATTER_SPECULAR && !isOff(OFF_MULTISCATTER_SPECULAR)) {
            multiscatter = multiscatterCompensation(f0, nDotV, roughness);
        }
        // Glass reflects the yard or room round it where a reflection probe sees it, as lit surfaces do.
        vec3 reflectedLight = probeReflection(probeTexture, reflectionTexture, gl_FragCoord.xy, inPosition, reflect(-v, n), roughness * REFLECTION_LODS);
        specular = reflectedLight * (f0 * brdf.x + brdf.y) * frame.backgroundRadiance.a * multiscatter;
    }
    vec3 diffuse = skyIrradiance(irradianceTexture, n) * frame.backgroundRadiance.a;

    for (int i = 0; i < frame.lightCount; i++) {
        vec3 l = frame.lights[i].direction.xyz;
        float nDotL = max(dot(n, l), 0.0);
        if (nDotL == 0.0) {
            continue;
        }

        vec3 h = normalize(v + l);
        vec3 f = fresnelSchlick(max(dot(v, h), 0.0), f0);
        float highlight = distributionGgx(max(dot(n, h), 0.0), alpha) * visibilitySmithGgx(nDotV, nDotL, alpha);
        specular += highlight * f * multiscatter * frame.lights[i].radiance.rgb * nDotL;
        diffuse += frame.lights[i].radiance.rgb * nDotL / PI;
    }

    // Point and spot lights from this pixel's cluster, without their shadows.
    uint cluster = clusterAt(gl_FragCoord.xy, inPosition);
    uint localCount = LOCAL_LIGHTS ? clusterLightCount(cluster) : 0u;
    for (uint i = 0; i < localCount; i++) {
        LocalLight light = localLights[clusterLight(cluster, i)];
        vec3 l;
        float reaching = localLightReaching(light, inPosition, l);
        float nDotL = max(dot(n, l), 0.0);
        if (reaching <= 0.0 || nDotL == 0.0) {
            continue;
        }

        vec3 radiance = light.radianceShadow.rgb * reaching;
        vec3 h = normalize(v + l);
        vec3 f = fresnelSchlick(max(dot(v, h), 0.0), f0);
        float highlight = distributionGgx(max(dot(n, h), 0.0), alpha) * visibilitySmithGgx(nDotV, nDotL, alpha);
        specular += highlight * f * multiscatter * radiance * nDotL;
        diffuse += radiance * nDotL / PI;
    }

    float opacity = baseColor.a;
    float reflectance = dot(fresnelSchlick(nDotV, f0), vec3(1.0 / 3.0));
    float coverage = opacity + (1.0 - opacity) * reflectance;
    vec3 own = baseColor.rgb * diffuse * opacity + specular + emissive;

    // The fog in front dims the glass's own light and adds its own over the part the glass
    // covers. What shows through already has the fog all the way to it.
    if (FOG) {
        vec4 fog = fogInFront(inPosition, backgroundTexture);
        if (fog.a < 1.0) {
            own = own * fog.a + fog.rgb * coverage;
        }
    }

    // Without a haze of its own, the physical sky's air dims the glass alike and adds its light over the part the
    // glass covers.
    if (AIR && frame.parameters.y <= frame.parameters.x && frame.airSun.a > 0.5) {
        vec3 away = inPosition - frame.cameraPosition.xyz;
        float distance = length(away);
        vec3 air = throughAir(vec3(0.0), away / max(distance, 1e-4), distance, frame.airExtinction, frame.airSun,
            frame.skySun.xyz, frame.flatIrradiance.rgb * frame.backgroundRadiance.a);
        own = own * exp(-frame.airExtinction.rgb * distance) + air * coverage;
    }

    vec2 here = gl_FragCoord.xy / vec2(textureSize(sceneDepth, 0));
    float shown = glassShown(material, here);
    if (draw.tint.w < 0.5) {
        outColor = vec4(own, coverage) * shown;
        return;
    }

    vec2 uv = plain ? here : refractedUv(here, v, n, material.ior);
    float lod = plain ? 0.0 : min(roughnessOfSurface * FROST_LODS, float(textureQueryLevels(sceneColor) - 1));
    vec3 transmitted = textureLod(sceneColor, uv, lod).rgb;
    vec3 glass = own + (1.0 - coverage) * transmitted;
    outColor = vec4(shown < 1.0 ? mix(textureLod(sceneColor, here, 0.0).rgb, glass, shown) : glass, 1.0);
}
