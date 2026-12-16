// Parallax: following the view ray into a height map, for surface.glsl.

// Parallax fades out between these distances from the camera, in metres, and is off past
// the far one. Grooves a few centimetres deep are too small to see that far away.
const float PARALLAX_FADE_START = 15.0;
const float PARALLAX_FADE_END = 25.0;

// How many steps the view ray takes into the height map: few when looking straight at
// the surface, where it hardly travels, and more at grazing angles, where it travels far.
const int PARALLAX_MIN_STEPS = 8;
const int PARALLAX_MAX_STEPS = 32;

// The steepest the ray is followed, as the cosine of its angle to the surface. Flatter
// views would slide the texture without limit.
const float PARALLAX_FLATTEST = 0.1;

// Texture units per metre on this pixel, from how fast the uv and the position change
// across the screen. Exact for a mapping that stretches both directions the same.
float uvPerMetre(vec2 uvX, vec2 uvY) {
    vec3 positionX = dFdx(inPosition);
    vec3 positionY = dFdy(inPosition);
    float metres = dot(positionX, positionX) + dot(positionY, positionY);
    return metres > 0.0 ? sqrt((dot(uvX, uvX) + dot(uvY, uvY)) / metres) : 0.0;
}

// Follows the view ray down into a height map (red, white at the top) until it meets
// the surface, and returns the uv it meets it at. depth is how far below the top black
// lies, in metres. uvX and uvY are the uv's screen derivatives, which keep the mip level
// steady at the steep edges of grooves. heightMap names the height map: on the desktop its slot in textures[], and on
// the web, which can't hand a texture on, OWN_HEIGHT_MAP for the material's height texture or a shader texture's slot.
#ifdef SUPER_WEB
const uint WEB_OWN_HEIGHT_MAP = 4u;
#define OWN_HEIGHT_MAP(material) WEB_OWN_HEIGHT_MAP
#define SHADER_HEIGHT_MAP(slot) uint(slot)
#define PARALLAX_HEIGHT(map, at, uvX, uvY) \
    (map == WEB_OWN_HEIGHT_MAP ? textureGrad(sampler2D(heightTexture, materialSampler), at, uvX, uvY) : shaderTextureGrad(int(map), at, uvX, uvY))
#else
#define OWN_HEIGHT_MAP(material) material.heightTexture
#define SHADER_HEIGHT_MAP(slot) materials[draw.material].shaderTextures[slot]
#define PARALLAX_HEIGHT(map, at, uvX, uvY) textureGrad(TABLE_TEXTURE(map), at, uvX, uvY)
#endif
vec2 parallaxUvIn(uint heightMap, vec2 uv, float depth, mat3 basis, vec2 uvX, vec2 uvY) {
    // Screen derivatives are only defined before any pixel of the quad leaves early.
    float density = uvPerMetre(uvX, uvY);
    vec3 toEye = frame.cameraPosition.xyz - inPosition;
    float distance = length(toEye);
    float fade = 1.0 - smoothstep(PARALLAX_FADE_START, PARALLAX_FADE_END, distance);
    vec3 view = transpose(basis) * (toEye / max(distance, 1e-6));
    bool heights = HEIGHT_MAPS && !isOff(OFF_HEIGHT_MAPS);
    if (depth <= 0.0 || fade <= 0.0 || view.z <= 0.0 || !heights) {
        return uv;
    }

    // How far the uv slides from the top of the height map to its deepest point.
    vec2 slide = -view.xy / max(view.z, PARALLAX_FLATTEST) * depth * fade * density;
    int steps = int(mix(float(PARALLAX_MAX_STEPS), float(PARALLAX_MIN_STEPS), view.z) * fade + 0.5);
    steps = max(steps, PARALLAX_MIN_STEPS / 2);
    float layer = 1.0 / float(steps);

    float ray = 1.0;
    vec2 at = uv;
    float height = PARALLAX_HEIGHT(heightMap, at, uvX, uvY).r;
    float previousRay = ray;
    float previousHeight = height;
    for (int i = 0; i < steps && ray > height; i++) {
        previousRay = ray;
        previousHeight = height;
        ray -= layer;
        at += slide * layer;
        height = PARALLAX_HEIGHT(heightMap, at, uvX, uvY).r;
    }

    // Where between the last two steps the ray crossed the surface, so the result moves
    // smoothly as the view does instead of jumping a step at a time.
    float below = height - ray;
    float above = previousRay - previousHeight;
    float back = below + above > 0.0 ? below / (below + above) : 0.0;
    return at - slide * layer * back;
}
