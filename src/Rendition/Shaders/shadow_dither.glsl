// The noise a caster's pixel is kept or left out by in a shadow map. Needs common.glsl.
#ifndef SHADOW_DITHER_GLSL
#define SHADOW_DITHER_GLSL

// A 4x4 ordered pattern from 0 to 1 that stays where it is from frame to frame: a map drawn once and kept must not
// hold one frame's noise, and the soft shadow filter smooths the pattern. In a sun's cascade, the first four, the
// pattern is laid out from the world's origin and not from the map's corner. The map follows the camera in whole
// texels, so a pattern laid from its corner would move over the ground with it, and the shadow of glass or of a
// fading model would flicker as the camera moved.
float shadowDither(int cascade) {
    const float DITHER[16] = float[16](
        0.0, 8.0, 2.0, 10.0,
        12.0, 4.0, 14.0, 6.0,
        3.0, 11.0, 1.0, 9.0,
        15.0, 7.0, 13.0, 5.0);
    ivec2 texel = ivec2(gl_FragCoord.xy);
    if (cascade >= 0 && cascade < 4) {
        // Where the world's origin lands in the map, which CreateMatrix keeps a whole number of texels from its middle.
        texel -= ivec2(round(frame.shadowMatrices[cascade][3].xy * 0.5 * frame.shadowSettings.w));
    }
    texel &= 3;
    return (DITHER[texel.y * 4 + texel.x] + 0.5) / 16.0;
}
#endif
