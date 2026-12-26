// The frame's puddles on a surface whose material gets wet, for surface.glsl. Passes/Puddles.cs does the same sums.

// How far below the level, in metres, a surface goes from dry of water to all water, so the
// shore is soft. Must match Puddles.Shore in Passes/Puddles.cs.
const float PUDDLE_SHORE = 0.003;

// Standing water: a near mirror. Shallow, it shows the wet ground under it. Deeper, the silt it
// holds hides the bottom, and by PUDDLE_DEEP metres it is the near-black brown of turbid water,
// which takes in nearly all the light that gets into it. So the sky and what stands round it
// read in it as a reflection on a dark sheet, as they do in a real puddle: the reflection is
// only a fifth of the light at a standing eye's angle, and a paler body would wash it out. The
// lighting lets the body show only through the share the reflection leaves (WATER_F0).
const float PUDDLE_ROUGHNESS = 0.03;
const float PUDDLE_DEEP = 0.04;
const vec3 PUDDLE_TURBID = vec3(0.01, 0.0085, 0.006);

// The ripples: two layers of drifting, changing waves, each RIPPLE_AMPLITUDE metres high. The
// first is broad and slow, the second fine and quicker. Each moves one wavelength a cycle.
const float RIPPLE_AMPLITUDE = 0.001;
const float RIPPLE_SLOW_HZ = 0.4;
const float RIPPLE_SLOW_WAVELENGTH = 0.3;
const float RIPPLE_QUICK_HZ = 0.9;
const float RIPPLE_QUICK_WAVELENGTH = 0.11;

// The slope, along x and z, of one layer of ripples at a point on the water.
vec2 rippleSlope(vec2 position, float wavelength, float hz, vec2 drift) {
    float cycles = frame.time * hz;
    vec3 at = vec3(position / wavelength + drift * cycles, cycles);
    const float delta = 0.05;
    float here = worldNoise(at);
    float alongX = worldNoise(at + vec3(delta, 0.0, 0.0));
    float alongZ = worldNoise(at + vec3(0.0, delta, 0.0));
    // The noise runs 0 to 1, so the wave is twice the amplitude from trough to crest.
    return vec2(alongX - here, alongZ - here) / delta * (2.0 * RIPPLE_AMPLITUDE / wavelength);
}

// A ring fits entirely within its 36 cm cell. Stagger two grids so their
// wavefronts can overlap without searching neighbouring cells or keeping history.
vec2 rainRing(vec2 metres, float clock) {
    vec2 grid = metres / 0.36;
    vec2 cell = floor(grid);
    vec3 hash = fract(cell.xyx * vec3(0.1031, 0.1030, 0.0973));
    hash += dot(hash, hash.yzx + 33.33);
    vec3 random = fract((hash.xxy + hash.yzz) * hash.zyx);
    float age = fract(clock + random.z);
    vec2 offset = (fract(grid) - 0.5) * 0.36 - (random.xy - 0.5) * 0.08;
    float radius = length(offset);
    float wave = (radius - age * 0.115) / 0.022;
    float envelope = max(0.0, 1.0 - wave * wave);
    float strength = smoothstep(0.0, 0.09, age) * (1.0 - age);
    return offset / max(radius, 0.001) * (0.18 * wave * envelope * envelope * strength);
}

// Lays the frame's puddles over a surface whose material has MATERIAL_PUDDLES. The surface's height
// at this pixel is its world height less how far its height map sinks it, so the bottom of a groove
// sits below its face. Below frame.puddles.x it is water: rippled, smooth, not metal and darker with silt the
// deeper it gets. For frame.puddles.y metres above, it is damp: at the waterline its colour is squared
// and its roughness halved, fading in a straight line to dry. Passes/Puddles.cs does the same sums.
// A pixel that is at least half water sets puddleWater, and writeSurface marks it as water.
float puddleWater = 0.0;

void applyPuddles(inout Surface surface, vec3 worldPos, float height, float heightDepth) {
    float surfaceHeight = worldPos.y + (height - 1.0) * heightDepth;
    float level = frame.puddles.x;
    float band = frame.puddles.y;
    float below = level - surfaceHeight;
    float water = clamp(below / PUDDLE_SHORE, 0.0, 1.0);
    float damp = band > 0.0 ? clamp(1.0 + below / band, 0.0, 1.0) : (below > 0.0 ? 1.0 : 0.0);
    if (damp <= 0.0) {
        return;
    }

    surface.baseColor = mix(surface.baseColor, surface.baseColor * surface.baseColor, damp);
    surface.roughness = mix(surface.roughness, surface.roughness * 0.5, damp);
    if (water <= 0.0) {
        return;
    }

    vec2 slope = rippleSlope(worldPos.xz, RIPPLE_SLOW_WAVELENGTH, RIPPLE_SLOW_HZ, vec2(0.8, 0.6))
        + rippleSlope(worldPos.xz + 31.0, RIPPLE_QUICK_WAVELENGTH, RIPPLE_QUICK_HZ, vec2(-0.5, 0.87));
    if (frame.puddles.w > 0.0) {
        float rain = frame.puddles.w * (1.0 - smoothstep(4.0, 13.0, distance(frame.cameraPosition.xyz, worldPos)));
        slope += rain * (rainRing(worldPos.xz, frame.time * 2.3)
            + rainRing(worldPos.xz + vec2(5.58, 8.82), frame.time * 1.9));
    }
    vec3 rippled = normalize(vec3(-slope.x, 1.0, -slope.y));
    vec3 silty = mix(surface.baseColor, PUDDLE_TURBID, clamp(below / PUDDLE_DEEP, 0.0, 1.0));

    surface.baseColor = mix(surface.baseColor, silty, water);
    surface.roughness = mix(surface.roughness, PUDDLE_ROUGHNESS, water);
    surface.metallic = mix(surface.metallic, 0.0, water);
    surface.normal = normalize(mix(surface.normal, rippled, water));
    puddleWater = water;
}
