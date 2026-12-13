// How lighting.frag lights a surface: the shadow mask, the occlusion of soft light and reflections, the soft light
// itself (soft_light.glsl), and shade(), one light's diffuse and specular.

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
