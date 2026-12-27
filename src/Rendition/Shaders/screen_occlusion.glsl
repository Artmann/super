// The screen's ambient occlusion and the bounce found with it, read back at the pixel's own size. Part of
// lighting.frag, which declares the textures it reads first.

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
    // While the bounce is off its texture is black.
    bool bounces = SCREEN_BOUNCE && frame.occlusion.z > 0.0;
    if (cells == size) {
        vec4 own = texelFetch(ambientOcclusionTexture, pixel, 0);
        bounce = bounces ? texelFetch(bounceTexture, pixel, 0).rgb : vec3(0.0);
        return vec4(octahedralDecode(own.xy * 2.0 - 1.0), own.z);
    }

    // The targets are half the screen's size each way, rounded up, or a quarter of it. Both ways are asked, since a
    // screen one or two pixels wide rounds up to the same width at either.
    int scale = all(greaterThanEqual(cells * 2, size)) ? 2 : 4;

    // One frame's occlusion belongs to the pixel traced that frame. Averaged over the last frames by ao_temporal.frag
    // it belongs to all the pixels of its block alike, so to the block's middle: read as if it sat on this frame's
    // traced pixel, the shading of a crease would shift by a pixel from frame to frame. The texture's alpha counts
    // the frames averaged, as a share of occlusionFrames(). Four of them have been round a block of four once, and
    // sixteen round a block of sixteen.
    float settledFrames = float(scale * scale);
    float frames = texelFetch(ambientOcclusionTexture, min(pixel / scale, cells - 1), 0).a * occlusionFrames(scale);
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
        // the same every frame. A block across the edge of something in front averages both its surfaces, which
        // ao_temporal.frag keeps while each is still in the block.
        ivec2 from = averaged > 0.5 ? min(cell * scale + (pixel & (scale - 1)), size - 1) : tracedPixel(cell, size, scale);
        float fromDepth = texelFetch(depthTexture, from, 0).r;
        vec2 nearness = mix(1.0 - between, between, vec2(corner));
        // A little weight even at no nearness and across an edge, so the pixel always has something to read.
        float weight = (nearness.x * nearness.y + 0.02)
            * (exp(-abs(fromDepth / depth - 1.0) * OCCLUSION_DEPTH_FALLOFF) + 1e-4);
        bent += octahedralDecode(tap.xy * 2.0 - 1.0) * weight;
        visibility += tap.z * weight;
        if (bounces) {
            bounce += texelFetch(bounceTexture, cell, 0).rgb * weight;
        }
        total += weight;
    }
    bounce /= total;

    // Directions that cancel leave no bent normal. A zero one tells the caller to keep the surface's own.
    return vec4(dot(bent, bent) > 1e-12 ? normalize(bent) : vec3(0.0), visibility / total);
}
