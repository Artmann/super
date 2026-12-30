// The tonemap pass. tonemap.frag writes Ldr alone; tonemap_window.frag defines TONEMAP_WINDOW and writes the window's image
// too, for a frame whose finish pass would only copy Ldr there.
#include "common.glsl"
#include "grade_lut.glsl"
#include "sampling.glsl"
#include "tonemap_cuts.glsl"
#define EXPOSURE_SET 2
#define EXPOSURE_ACCESS readonly
#include "exposure.glsl"

layout(location = 0) in vec2 inUv;

layout(set = 1, binding = 0) uniform sampler2D hdrTexture;
layout(set = 1, binding = 1) uniform sampler2D bloomTexture;
// The lens flare, half the picture's size. LensFlareDraw clears it when there is none.
layout(set = 1, binding = 2) uniform sampler2D flareTexture;
// What lies on the lens, or white when there is none.
layout(set = 1, binding = 3) uniform sampler2D dirtTexture;

// The whole grade, from white balance to the artist's table, baked by grade_lut.comp.
layout(set = 3, binding = 0) uniform sampler3D gradeTable;

layout(location = 0) out vec4 outColor;
#ifdef TONEMAP_WINDOW
layout(location = 1) out vec4 outWindow;
#endif

void writePicture(vec3 color) {
    outColor = vec4(clamp(color, 0.0, 1.0), 1.0);
#ifdef TONEMAP_WINDOW
    outWindow = outColor;
#endif
}

// Auto exposure puts the metered brightness here.
const float MIDDLE_GREY = 0.18;

// How far the colour fringes reach at strength 1, in uv per unit of the distance from the middle cubed: a corner's
// red and blue land about 16 pixels either side of its green on a 1080p picture.
const float ABERRATION_REACH = 0.033;

// How many points along its streak the speed blur reads, and how much of the way to its centre the streak reaches at 1.
const int SPEED_BLUR_TAPS = 16;
const float SPEED_BLUR_REACH = 0.25;

// How far out the soft blur's ring of taps reads, in bloom texels, which are two of the picture's.
const float SOFTEN_REACH = 3.0;

// The picture behind a pause menu: bloom's blur, already a wide average of the scene, read again over a ring and its
// middle so no step of it shows. The bloom pass runs for it even when the glow is off.
vec3 softened(vec2 uv) {
    vec2 texel = SOFTEN_REACH / vec2(textureSize(bloomTexture, 0));
    vec3 sum = textureLod(bloomTexture, uv, 0.0).rgb * 2.0;
    for (int tap = 0; tap < 8; tap++) {
        float angle = float(tap) * 0.785398;
        sum += textureLod(bloomTexture, uv + vec2(cos(angle), sin(angle)) * texel, 0.0).rgb;
    }

    return sum / 10.0;
}

// The scene's light with its glow. Every pixel gives a little light to its surroundings, so bright things glow by
// themselves and no brightness threshold is needed. Left out, the bloom pass never ran, so its target holds nothing to read.
// Read at the top level: the speed blur's taps start at noise that jumps from pixel to pixel, and with that in the
// derivatives an implicit level would read a small, averaged level of the targets and wash the picture out.
vec3 glowing(vec2 uv) {
    vec3 color = textureLod(hdrTexture, uv, 0.0).rgb;
    if (!isOff(OFF_BLOOM)) {
        color = mix(color, textureLod(bloomTexture, uv, 0.0).rgb, frame.lift.a);
    }

    float soften = frame.screenRetro.w;
    if (SOFTEN && soften > 0.0) {
        color = mix(color, softened(uv), soften);
    }

    return color;
}

// The light at uv through a lens that bends red outwards and blue inwards more the further from the middle it is.
vec3 fringed(vec2 uv, float aberration) {
    if (ABERRATION && aberration > 0.0) {
        vec2 fromCenter = uv - 0.5;
        vec2 shift = fromCenter * dot(fromCenter, fromCenter) * (aberration * ABERRATION_REACH);
        return vec3(glowing(uv - shift).r, glowing(uv).g, glowing(uv + shift).b);
    }

    return glowing(uv);
}

// The light, streaked towards the speed blur's centre, with the colour fringes on each point it reads. The points
// start at a different place each pixel, so the steps between them come out as fine noise rather than copies.
vec3 scene(vec2 uv) {
    float aberration = frame.screenLens.x;
    float blur = frame.screenLens.y;
    if (SPEED_BLUR && blur > 0.0) {
        vec2 streak = (frame.screenLens.zw - uv) * (blur * SPEED_BLUR_REACH);
        float start = frameNoise(gl_FragCoord.xy, frame.frameNumber) / float(SPEED_BLUR_TAPS);
        vec3 sum = vec3(0.0);
        for (int tap = 0; tap < SPEED_BLUR_TAPS; tap++) {
            sum += fringed(uv + streak * (start + float(tap) / float(SPEED_BLUR_TAPS)), aberration);
        }

        return sum / float(SPEED_BLUR_TAPS);
    }

    return fringed(uv, aberration);
}

// Where the dirt texture is read: stretched to cover the picture with its shape kept, so the longer way is cropped.
vec2 dirtUv(vec2 uv) {
    vec2 perDirt = vec2(textureSize(hdrTexture, 0)) / vec2(textureSize(dirtTexture, 0));
    return (uv - 0.5) * perDirt / max(perDirt.x, perDirt.y) + 0.5;
}

void main() {
    // A debug view's colours are shown as they are: no glow, screen effects, exposure, grade or curve.
    if (isOff(OFF_DEBUG_VIEW)) {
        writePicture(texture(hdrTexture, inUv).rgb);
        return;
    }

    // The flare is light in the lens, so the speed blur and the fringes, which move the scene, leave it be.
    vec3 color = scene(inUv) + textureLod(flareTexture, inUv, 0.0).rgb;

    // The dirt is on the lens too, and the wide glow behind each speck of it is what lights it up.
    if (LENS_DIRT && frame.lensDirt.x > 0.0) {
        color += textureLod(bloomTexture, inUv, 0.0).rgb * texture(dirtTexture, dirtUv(inUv)).rgb * frame.lensDirt.x;
    }

    // Auto exposure puts the metered brightness at middle grey, and grade.x becomes compensation
    // on top. Left out, the fixed exposure is all there is, exactly as before.
    float exposureScale = frame.grade.x;
    if (!isOff(OFF_AUTO_EXPOSURE)) {
        exposureScale *= MIDDLE_GREY * exp2(-exposure.adaptedEv);
    }

    // Everything after exposure is the same for every pixel, so it is one look-up.
    color *= exposureScale;
    if (frame.curve.x < 2.5) {
        vec3 u = gradeLutEncode(color);
        color = texture(gradeTable, lutCoordinate(u, GRADE_LUT_SIZE)).rgb;
    }

    // The target is an sRGB format, so the hardware applies gamma on write.
    writePicture(color);
}
