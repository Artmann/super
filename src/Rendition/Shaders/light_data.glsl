// Point and spot lights, sorted into clusters: the view cut into CLUSTER_X by CLUSTER_Y
// tiles on screen and CLUSTER_Z slices of depth, each listing the lights that reach it and
// marking the reflection probes whose box it touches. cluster.comp fills the lists; the
// lighting, glass and particle passes read them. Needs common.glsl. The sizes must match
// LocalLights in Passes/LocalLights.cs.

// A shader built in parts leaves the area lights out of a frame that has none (lighting_cuts.glsl).
#ifdef LIGHTING_CUTS
#define HAS_AREA_LIGHTS AREA_LIGHTS
#else
#define HAS_AREA_LIGHTS true
#endif

const uint CLUSTER_X = 16;
const uint CLUSTER_Y = 9;
const uint CLUSTER_Z = 24;
const uint CLUSTER_COUNT = CLUSTER_X * CLUSTER_Y * CLUSTER_Z;
const uint CLUSTER_LIGHTS = 256; // The most one cluster lists; two to a word.

// Must match GpuLocalLight in Passes/FrameUniforms.cs.
struct LocalLight {
    vec4 positionRange;  // xyz: where it is; w: how far it reaches
    vec4 radianceShadow; // rgb: colour times brightness at one metre; w: first shadow tile, or -1
    vec4 directionCone;  // xyz: which way a spot shines; w: cosine of its outer angle, -2 point, -3 rectangle, -4 disk, -5 tube
    vec4 fade;           // x: 1 / (cos inner - cos outer); y: the light's radius; z: how strongly it lights the volumetric fog;
                         // w: shadow flags, see GpuLocalLight.ShadowFlags: bit 0 is 1 when it casts a shadow, with a
                         // tile or not; the bits above hold one more than its baked shadow mask channel, 0 for none
    vec4 falloff;        // x: the exponent of a drawn falloff, 0 to dim by the square of the distance; y: where it starts
                         // to fade, as a share of the range; z: its core; w: how far the light wraps round a surface
    vec4 cookie;         // xyz: the cookie's right axis, scaled to the spot's angle; w: one more than its slot, or 0
};

// Whether a local light casts a shadow, with a shadow tile or not. Traced probe updates trace these.
bool localCastsShadow(LocalLight light) {
    return (int(light.fade.w + 0.5) & 1) != 0;
}

// A local light's channel of the baked shadow mask, or -1 for none.
float localMaskChannel(LocalLight light) {
    return float((int(light.fade.w + 0.5) >> 1) - 1);
}

// Must match GpuShadowTile in Passes/FrameUniforms.cs.
struct ShadowTile {
    mat4 matrix; // world to the tile's clip space, reversed-Z
    vec4 rect;   // xy: corner in the atlas; zw: size, as fractions of it
    vec4 depth;  // x, y: near and far planes; z: 1 / tan of half the view
};

// Must match LightCookie in Lights: COOKIE_SLOTS grayscale pictures COOKIE_SIDE square, a byte a pixel.
const uint COOKIE_SIDE = 128;
const uint COOKIE_SLOTS = 16;
const uint COOKIE_WORDS = COOKIE_SIDE * COOKIE_SIDE / 4;

layout(std430, set = 0, binding = 3) readonly buffer LocalLights {
    uint cookieTexels[COOKIE_SLOTS * COOKIE_WORDS];
    LocalLight localLights[];
};

layout(std430, set = 0, binding = 4) readonly buffer ShadowTiles {
    ShadowTile shadowTiles[];
};

// Must match GpuReflectionProbe in Passes/FrameUniforms.cs.
struct ReflectionProbe {
    vec4 position; // xyz: where it was captured; w: distance over which it fades out
    vec4 boxMin;   // xyz: the room it describes; w: its cube in the cube array
    vec4 boxMax;
};

// The frame.probeCount probes the view sees, in the order they blend: see ReflectionProbeOrder.
layout(std430, set = 0, binding = 13) readonly buffer ReflectionProbes {
    ReflectionProbe reflectionProbes[];
};

#ifndef CLUSTER_WRITER
layout(std430, set = 0, binding = 5) readonly buffer Clusters {
    uint clusterCounts[CLUSTER_COUNT];
    uvec2 clusterProbes[CLUSTER_COUNT]; // Bit i is set when reflectionProbes[i]'s box touches the cluster.
    uint clusterLights[]; // CLUSTER_LIGHTS / 2 words per cluster, two 16-bit light indices to a word
};
#endif

// The slice a depth in front of the camera falls in. Under perspective the slices grow in
// step with depth, so near ones are thin; a parallel view's are all alike.
uint clusterSlice(float viewDepth) {
    float nearest = frame.clusters.x;
    float furthest = frame.clusters.y;
    float t = frame.clusters.z > 0.5
        ? (viewDepth - nearest) / (furthest - nearest)
        : log(max(viewDepth, 1e-4) / nearest) / log(furthest / nearest);
    return uint(clamp(t * float(CLUSTER_Z), 0.0, float(CLUSTER_Z) - 1.0));
}

// Which cluster a pixel at a point falls in.
uint clusterAt(vec2 fragCoord, vec3 position) {
    float viewDepth = -(frame.view * vec4(position, 1.0)).z;
    uvec2 tile = min(uvec2(fragCoord / frame.screen.xy * vec2(CLUSTER_X, CLUSTER_Y)), uvec2(CLUSTER_X - 1, CLUSTER_Y - 1));
    return (clusterSlice(viewDepth) * CLUSTER_Y + tile.y) * CLUSTER_X + tile.x;
}

#ifndef CLUSTER_WRITER
uint clusterLightCount(uint cluster) {
    return frame.localLightCount > 0 ? clusterCounts[cluster] : 0u;
}

uint clusterLight(uint cluster, uint i) {
    uint word = clusterLights[cluster * (CLUSTER_LIGHTS / 2) + i / 2];
    return (word >> (16u * (i & 1u))) & 0xFFFFu;
}

// The reflection probes whose box touches the cluster, one bit each.
uvec2 clusterProbeMask(uint cluster) {
    return frame.probeCount > 0 ? clusterProbes[cluster] : uvec2(0u);
}
#endif

// How much of a light reaches a point, and the unit vector towards it. It dims with the
// square of the distance, and a window takes it smoothly to nothing at its range. A spot
// fades between its inner and outer angles.
//
// The light has a radius, as a flame or a bulb has a size, so it can't get brighter than
// about 1 / radius² however close a surface is: (1 + r²) / (d² + r²). That is 1 at a
// metre whatever the radius, so a bigger light calms a wall beside it without dimming
// the room.
//
// A light with a drawn falloff (falloff.x above 0) dims by LightFalloff's curve instead: full to a share of its range,
// eased to nothing at the range, divided by its core's softened square, and raised to its exponent. It is 1 at the
// light and never more.
// What daylight leaves of the local lights and of a surface's own light: all of it up to the fade's start, none from
// its end. 1 while the frame fades nothing.
float localLightFade(vec3 daylight) {
    return frame.lightResponse.w > 0.0
        ? 1.0 - smoothstep(frame.lightResponse.z, frame.lightResponse.w, max(daylight.r, max(daylight.g, daylight.b)))
        : 1.0;
}

// What the light limit keeps of light this bright in its brightest channel: all of it under the knee, and above it
// what bends it towards the most. 1 while the frame has no limit.
float lightLimitKept(float brightest) {
    float most = abs(frame.lightResponse.x);
    float knee = most * frame.lightResponse.y;
    if (most <= 0.0 || brightest <= knee) {
        return 1.0;
    }

    float room = most - knee;
    float over = brightest - knee;
    return (knee + room * over / (over + room)) / brightest;
}

// How tightly the glow of foliage seen against the light gathers round the light, and how bright it is at most.
const float FOLIAGE_SCATTER_POWER = 6.0;
const float FOLIAGE_SCATTER = 0.6;

// The glow of foliage seen from toEye against a light along l, for each unit of its translucency: light through a
// thin blade mostly keeps going the way it was.
float foliageScatter(vec3 toEye, vec3 l) {
    return FOLIAGE_SCATTER * pow(max(dot(-toEye, l), 0.0), FOLIAGE_SCATTER_POWER);
}

// Where many lights overlap far past the light limit, the limit bends nearly all of a further light away, so the
// lights stop adding up there. Those two are how far the limit has bent from its knee to its most where a further
// light starts to count for less, and where it counts for nothing: between them it fades out, so a surface shows no
// edge where the lights stop.
const float LIGHT_LIMIT_FADE = 0.7;
const float LIGHT_LIMIT_FULL = 0.85;

// The light, in its brightest channel, at those two: x where a further light starts to fade and y where it is gone.
// It counts the point and spot lights' own light on a surface, shadows and all, before occlusion. Endless while the
// frame has no limit, and while it fades the lights in daylight, which the shared sums can't count. The fade is never
// narrower than the most, so a limit with no room above its knee shows no edge either.
vec2 lightLimitStop() {
    float most = abs(frame.lightResponse.x);
    if (most <= 0.0 || frame.lightResponse.w > 0.0) {
        return vec2(1e30, 2e30);
    }

    float knee = most * frame.lightResponse.y;
    vec2 stop = knee + (most - knee) * vec2(LIGHT_LIMIT_FADE / (1.0 - LIGHT_LIMIT_FADE), LIGHT_LIMIT_FULL / (1.0 - LIGHT_LIMIT_FULL));
    return vec2(stop.x, max(stop.y, stop.x + most));
}

// How much of the next light a surface takes when the lights so far sum to soFar: all of it up to the stop's start,
// and none from its end. soFar is of the lights whole, not of what was taken of each, or the sum would creep
// towards the end and never reach it.
float lightLimitTakes(vec3 soFar, vec2 stop) {
    return clamp((stop.y - max(soFar.r, max(soFar.g, soFar.b))) / max(stop.y - stop.x, 1e-6), 0.0, 1.0);
}

// The share of a pixel's glow that is the surface's own light, from the G-buffer's baked alpha, where it is kept
// under 0. See lightSurfaceBy in surface_light.glsl.
float ownLightShareOf(float bakedAlpha) {
    return max(-bakedAlpha, 0.0);
}

// The surface's own light in times its base colour, as the light limit counts it, from the share of the glow that is
// that light: see lightSurfaceBy. baseColor is the G-buffer's, which the own light was made with, not one the lighting
// has darkened since. The share is one for all three channels, so where the surface also glows in another colour, some
// of that glow lands in a channel the base colour hardly has. So no channel counts for more than all the own light
// would on the base colour's strongest.
vec3 ownLightOf(vec3 ownGlow, vec3 baseColor, float metallic) {
    vec3 diffuse = max(baseColor * (1.0 - metallic), vec3(1.0 / 255.0));
    float total = ownGlow.r + ownGlow.g + ownGlow.b;
    return min(ownGlow / diffuse, vec3(total / max(diffuse.r, max(diffuse.g, diffuse.b))));
}

// How much of the daylight a pixel takes, from the G-buffer's baked alpha and its mask: x of the soft light, y of the
// suns' shadows, and z of the suns' light, which is the share of the daylight times the share of the suns alone. A
// lightmapped pixel's mask is its shadow mask, and it takes all of each. See takeDaylight and takeSunlight in
// surface.glsl.
vec3 daylightTakenOf(float bakedAlpha, vec4 mask) {
    return bakedAlpha > 0.0 ? vec3(1.0) : vec3(mask.rg, mask.r * mask.b);
}

float cookieTexel(uint slot, ivec2 at) {
    uvec2 p = uvec2(clamp(at, ivec2(0), ivec2(int(COOKIE_SIDE) - 1)));
    uint word = cookieTexels[slot * COOKIE_WORDS + (p.y * COOKIE_SIDE + p.x) / 4u];
    return float((word >> (8u * (p.x & 3u))) & 0xFFu) / 255.0;
}

// What a spot's cookie lets through towards a point, filtered between its four nearest pixels. 1 without one.
float localCookie(LocalLight light, vec3 position) {
    if (light.cookie.w < 0.5) {
        return 1.0;
    }

    vec3 v = position - light.positionRange.xyz;
    float along = dot(v, light.directionCone.xyz);
    if (along <= 0.0) {
        return 0.0;
    }

    vec3 up = cross(light.cookie.xyz, light.directionCone.xyz);
    vec2 uv = vec2(dot(v, light.cookie.xyz), -dot(v, up)) / along + 0.5;
    if (any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) {
        return 0.0;
    }

    uint slot = uint(light.cookie.w - 0.5);
    vec2 texel = uv * float(COOKIE_SIDE) - 0.5;
    ivec2 base = ivec2(floor(texel));
    vec2 f = texel - vec2(base);
    float top = mix(cookieTexel(slot, base), cookieTexel(slot, base + ivec2(1, 0)), f.x);
    float bottom = mix(cookieTexel(slot, base + ivec2(0, 1)), cookieTexel(slot, base + ivec2(1, 1)), f.x);
    return mix(top, bottom, f.y);
}

float localLightReaching(LocalLight light, vec3 position, out vec3 l) {
    vec3 toLight = light.positionRange.xyz - position;
    float d2 = dot(toLight, toLight);
    float range = light.positionRange.w;
    float r2 = light.fade.y * light.fade.y;
    l = toLight * inversesqrt(max(d2, 1e-8));
    float edge = d2 / (range * range);
    float reaching;
    if (light.falloff.x > 0.0) {
        float fade = 1.0 - smoothstep(light.falloff.y, 1.0, sqrt(edge));
        reaching = pow(fade / (1.0 + light.falloff.z * edge), light.falloff.x);
    } else {
        float window = clamp(1.0 - edge * edge, 0.0, 1.0);
        reaching = window * window * (1.0 + r2) / (d2 + r2);
    }

    float cosOuter = light.directionCone.w;
    if (HAS_AREA_LIGHTS && cosOuter < -4.5) {
        // Projected area of a cylindrical side, zero looking along the axis.
        reaching *= length(cross(l, normalize(light.directionCone.xyz)));
    } else if (HAS_AREA_LIGHTS && cosOuter < -2.5) {
        // Area emitters reuse the point light's spare direction and cookie axes.
        vec3 facing = normalize(cross(light.directionCone.xyz, light.cookie.xyz));
        reaching *= max(dot(-l, facing), 0.0);
    } else if (cosOuter > -1.5) {
        float t = clamp((dot(-l, light.directionCone.xyz) - cosOuter) * light.fade.x, 0.0, 1.0);
        reaching *= t * t;
        if (reaching > 0.0) {
            reaching *= localCookie(light, position);
        }
    }

    return reaching;
}

// The share of a light a surface takes for the angle it faces it at, given the cosine of that angle: the cosine, or
// with wrap above 0 one lifted so that grazing and turned-away surfaces still take some, down to nothing facing
// straight away at a wrap of 1.
float wrappedAngle(float facing, float wrap) {
    return wrap > 0.0 ? clamp((facing + wrap) / (1.0 + wrap), 0.0, 1.0) : max(facing, 0.0);
}
