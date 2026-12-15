// What a surface shader can ask of the lighting before writeSurface: where it is lit, light of its own and how much
// of the daylight it takes. For surface.glsl.

// Whether the surface is being drawn for the frame's capture from above rather than for the camera, so a shader can
// leave out what only the camera should see, such as a sparkle that mustn't light the ground. There the frame's camera
// is the capture's, straight overhead.
bool surfaceSeenFromAbove() {
    return frame.overhead.x > 0.5;
}

// How far from the pixel the surface is lit, in world metres. Zero lights it where it is.
vec3 surfaceLitOffset = vec3(0.0);

// Lights this pixel as if it were at another place in the world: the suns and the point and spot lights reach it
// there and are shadowed there. Call it before writeSurface. Pixels given the same place get the same light, so
// snapping the place to a grid lights a surface in blocks. A lightmapped surface is lit where it is.
void lightSurfaceAt(vec3 position) {
    surfaceLitOffset = position - inPosition;
}

// Light of the shader's own falling on the surface, in times its base colour, and the share of the surface's glow it
// makes up once writeSurface has added it there.
vec3 surfaceOwnLight = vec3(0.0);
float surfaceOwnLightShare = 0.0;

// Lights this pixel with light the shader works out itself, such as from a light map the game keeps: a white light of 1
// shows the surface in its base colour. Call it before writeSurface. The light is added to the surface's glow, so the
// frame's light limit leaves it alone unless the limit counts own light, but unlike glow it fades in daylight as the
// frame's point and spot lights do, which only the lighting knows how to do, since it depends on the sun's shadow. A
// lightmapped surface doesn't fade it.
void lightSurfaceBy(vec3 light) {
    surfaceOwnLight += light;
}

// How much of the daylight the pixel takes: x of the suns' and the sky's light, y of the suns' shadows, and z of the
// suns' light alone.
vec3 surfaceDaylight = vec3(1.0);

// Gives this pixel a share of the daylight: `share` of the suns' and the sky's soft light, from 0 for none to 1 for all
// of it, and `shadows` of the shade the suns' shadows lay on it, from 0 for none to 1. Call it before writeSurface.
// Ground under an awning can take half the daylight and none of the shadows, and is then evenly dim instead of black
// where the awning's shadow falls. The point and spot lights, the surface's own light, its glow and its reflections stay
// whole, and the frame's fade of local lights counts the daylight that is left. Where the scene has light probes the
// soft light is theirs, and the share dims all of it. A lightmapped surface takes all of both.
void takeDaylight(float share, float shadows) {
    surfaceDaylight.xy = clamp(vec2(share, shadows), 0.0, 1.0);
}

// Gives this pixel a share of the suns' light alone, from 0 for none to 1 for all of it, and leaves the soft light
// whole: shade from something the shadow maps don't hold, such as a cloud the shader reads from a picture. Call it
// before writeSurface. It counts on top of takeDaylight's share, so half of each leaves a quarter of the suns and half
// of the soft light, and the frame's fade of local lights counts the suns that are left. A lightmapped surface takes
// all of the suns.
void takeSunlight(float share) {
    surfaceDaylight.z = clamp(share, 0.0, 1.0);
}
