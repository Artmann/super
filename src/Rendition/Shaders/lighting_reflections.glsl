// The reflections the lighting pass reads: the probes', the planar mirror's and the one traced on screen. Part of
// lighting.frag, which declares the textures they read first.

// What the reflection probes, or the studio where there are none, show in a direction.
vec3 sampleReflection(vec3 position, vec3 direction, float lod) {
    return probeReflection(probeTexture, reflectionTexture, gl_FragCoord.xy, position, direction, lod);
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
    float support = 0.0;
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
        float agreement = exp(-abs(fromDepth / depth - 1.0) * TRACED_DEPTH_FALLOFF)
            * pow(max(dot(n, fromNormal), 0.0), TRACED_NORMAL_POWER);
        support += agreement;
        float weight = (nearness.x * nearness.y + 0.02) * agreement;
        color += tap.rgb * tap.a * weight;
        trust += tap.a * weight;
        total += weight;
    }

    // A ray that found nothing has no colour, so the colour is the average of those that did.
    // A lone tap on a narrow edge must not become fully trusted after normalization.
    float confidence = smoothstep(0.5, 2.0, support);
    return total > 1e-6 ? vec4(color / max(trust, 1e-6), confidence * trust / total) : vec4(0.0);
}
