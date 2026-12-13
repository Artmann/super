// World variation and the wear and dirt a material's baked masks lay on it, for surface.glsl.

// What a material with world variation is multiplied by in its darkest and lightest
// patches. The darker end is a little warmer, as grime is.
const vec3 WORLD_VARIATION_DARK = vec3(0.8, 0.77, 0.74);
const vec3 WORLD_VARIATION_LIGHT = vec3(1.1, 1.1, 1.1);

// Smooth noise from 0 to 1 over world space, one bump about every unit.
float worldNoise(vec3 p) {
    vec3 cell = floor(p);
    vec3 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    float corners[8];
    for (int i = 0; i < 8; i++) {
        vec3 corner = cell + vec3(i & 1, (i >> 1) & 1, (i >> 2) & 1);
        corners[i] = fract(sin(dot(corner, vec3(127.1, 311.7, 74.7))) * 43758.5453);
    }

    float x0 = mix(mix(corners[0], corners[1], f.x), mix(corners[2], corners[3], f.x), f.y);
    float x1 = mix(mix(corners[4], corners[5], f.x), mix(corners[6], corners[7], f.x), f.y);
    return mix(x0, x1, f.z);
}

// Broad patches of a few metres with smaller ones over them, laid by where the surface is in
// the world rather than by its uv, so they never repeat with the texture.
float worldVariation(vec3 position) {
    float broad = worldNoise(position * 0.35);
    float smaller = worldNoise(position * 1.3 + 17.0);
    return smoothstep(0.15, 0.85, broad * 0.65 + smaller * 0.35);
}

// Wear starts where the mask's curvature passes the first of these and is whole at the second.
// 0.5 is flat, so a little rounding stays clean. With the baker's 25 mm reach, an edge wears
// fully for about a centimetre and fades out by about two.
const float WEAR_FROM = 0.55;
const float WEAR_FULL = 0.8;

// Dirt starts where the sky the mask saw drops below 1 minus the first of these and is whole
// below 1 minus the second, so a face beside a wall stays clean and only true hollows darken.
const float DIRT_FROM = 0.25;
const float DIRT_FULL = 0.75;

// Lays the material's wear and dirt over a colour and roughness, by the masks baked from its
// mesh and read through the second uv. Wear goes on convex edges, where the mask's breakup
// lets it, and dirt in hollows the sky can't reach and low down near the mesh's foot, but not
// over wear, which rubs it off. Each tints rather than paints: the colour is multiplied by
// twice the layer's, so the grain underneath still shows. Graphics.Surfaces.WearAndDirt turns it off.
void applyLayers(Material material, inout vec3 color, inout float roughness) {
    bool layered = WEAR_AND_DIRT && !isOff(OFF_WEAR_AND_DIRT);
    if (!layered || (material.wear.a <= 0.0 && material.dirt.a <= 0.0)) {
        return;
    }

    vec4 mask = texture(MATERIAL_TEXTURE(material, maskTexture), inUv2, frame.mipBias);
    float wear = smoothstep(WEAR_FROM, WEAR_FULL, mask.r) * mask.a * material.wear.a;
    float hollow = smoothstep(DIRT_FROM, DIRT_FULL, 1.0 - mask.g);
    float dirt = max(hollow, clamp(1.0 - mask.b, 0.0, 1.0)) * material.dirt.a * (1.0 - wear);

    color = mix(color, clamp(color * material.wear.rgb * 2.0, 0.0, 1.0), wear);
    if (material.wearRoughness >= 0.0) {
        roughness = mix(roughness, material.wearRoughness, wear);
    }

    color = mix(color, clamp(color * material.dirt.rgb * 2.0, 0.0, 1.0), dirt);
    if (material.dirtRoughness >= 0.0) {
        roughness = mix(roughness, material.dirtRoughness, dirt);
    }
}
