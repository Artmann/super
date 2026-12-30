#version 460
#extension GL_EXT_nonuniform_qualifier : require
#extension GL_GOOGLE_include_directive : require
#include "common.glsl"
#include "material.glsl"
#include "shadow_dither.glsl"

layout(location = 0) in vec2 inUv;
layout(location = 1) flat in float inFade; // how much of the copy is drawn; see instanceFade in instances.glsl

// The most light even perfectly clear glass lets straight through. Bending spreads the
// rest, which is why a glass ball still casts a shadow.
const float GLASS_LIGHT = 0.75;

// Cut-out holes, such as grille meshes, let light through. Opacity is worked out as in
// materialSurface() in surface.glsl. Glass leaves out as many texels as light it lets
// through, and the soft shadow filter and anti-aliasing smooth the pattern into a
// lighter shadow.
void main() {
    Material material = materials[draw.material];
    float opacity = texture(MATERIAL_TEXTURE(material, baseColorTexture), inUv).a * material.baseColor.a
        * texture(MATERIAL_TEXTURE(material, surfaceTexture), inUv).a;
    if (opacity < material.alphaCutoff) {
        discard;
    }

    // An ordered pattern, so glass lets a share of the light through evenly.
    float threshold = shadowDither(draw.cascade);

    // A copy fading out casts as much shadow as it shows, and two cross-fading versions of one
    // model cast one shadow between them, as they never keep the same texel.
    if (!fadeKeeps(inFade, threshold)) {
        discard;
    }

    if ((material.flags & MATERIAL_TRANSPARENT) != 0u) {
        if (threshold < (1.0 - opacity) * GLASS_LIGHT) {
            discard;
        }
    } else if ((material.flags & MATERIAL_DITHERED) != 0u && opacity <= threshold) {
        // A dithered material shades as much as it shows.
        discard;
    }
}
