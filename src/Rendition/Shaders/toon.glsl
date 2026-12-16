// Cel shading and outlines for the lighting pass. Part of lighting.frag, which declares Surface, the material table
// and the textures they read first.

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
        float texel = 0.5 / float(textureSize(TABLE_TEXTURE(m.toonRamp), 0).x);
        band = textureLod(TABLE_TEXTURE(m.toonRamp), vec2(clamp(arriving, texel, 1.0 - texel), 0.5), 0.0).rgb;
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
