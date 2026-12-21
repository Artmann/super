// The diffuse light of the point and spot lights, summed once and shared between pixels (LocalLightResolution.Half).
// shared_light.frag sums it for one pixel of each block of four, and lighting.frag gives a pixel the sum of a pixel
// beside it that is lit at the same place, or works the lights out itself where none is. Needs common.glsl,
// light_data.glsl, local_shadows.glsl, sampling.glsl and lighting_cuts.glsl, and depthTexture,
// normalRoughnessAoTexture and bakedTexture declared before it. shared_light.frag defines SHARED_LIGHT_WRITER for the
// sum, and lighting.frag SHARED_LIGHT_READER for the sharing.

// What a cell holds where its pixel has no sum to share: nothing drawn, or a lightmapped pixel.
const vec4 NOT_SHARED = vec4(0.0, 0.0, 0.0, -1.0);

// How far apart two places still count as one, in metres, for a surface lit somewhere other than where it is: one lit
// texel by texel works every pixel of a texel out at the same place, give or take what each pixel's own depth adds.
// A surface lit where it is has a place to every pixel, so there only a pixel's own cell is the same place.
const float SHARED_SAME_PLACE = 1.0 / 128.0;
const float SHARED_OWN_CELL = 0.05;
// How far from a pixel's place a sum still stands in for its own, in pixels, and how far off its surface, as a share
// of that. The pixels beside a pixel are within one and a half.
const float SHARED_REACH = 1.5;
const float SHARED_OFF_SURFACE = 0.25;
// The cosine of the widest angle between two normals that still count as facing the same way: a twelfth of a degree,
// which is what the normal target's rounding leaves between two pixels of a flat surface. A light that skims a surface
// changes fast with the normal, so a curved or bumpy surface, whose pixels each face their own way, shares nothing
// and every pixel of it works its lights out.
const float SHARED_NORMAL = 0.999999;

// How many steps the share of the lights without a shadow map has in a cell of foliage.
const float SHARED_FOLIAGE_OPEN_STEPS = 7.0;

// The screen pixel a cell of the half-size target sums the lights for.
ivec2 sharedLightPixel(ivec2 cell, ivec2 screenSize) {
    return min(cell * 2, screenSize - 1);
}

// Where a pixel is lit: where it is, or where its surface asked to be lit instead (lightSurfaceAt in
// surface_light.glsl), as lighting.frag works it out.
vec3 sharedLitPosition(ivec2 pixel, ivec2 screenSize, float depth, vec4 baked, out vec3 position) {
    vec4 clip = vec4((vec2(pixel) + 0.5) / vec2(screenSize) * 2.0 - 1.0, depth, 1.0);
    vec4 world = frame.inverseViewProjection * clip;
    position = world.xyz / world.w;
    return baked.a <= 0.0 && baked.rgb != vec3(0.0) ? position + baked.rgb : position;
}

#ifdef SHARED_LIGHT_WRITER
// The diffuse light a cluster's point and spot lights send to a place on a surface facing n, before the surface's
// colour and the screen's occlusion: each light's brightness there times the share its angle takes, wrap and all.
// The lights with a shadow map come apart from those without, as the occlusion weighs on the two differently.
// For foliage, which light shines through from behind, through is its translucency and toEye where the eye is: the
// sums then hold that light too, and onFace the light on its face alone, shadows and all, which is what a light limit
// counts.
void localDiffuseLight(uint cluster, vec3 litPosition, vec3 n, vec3 noiseAt, float through, vec3 toEye,
    out vec3 shadowed, out vec3 open, out vec3 onFace) {
    shadowed = vec3(0.0);
    open = vec3(0.0);
    onFace = vec3(0.0);
    uint count = clusterLightCount(cluster);
    // The sums are of light times pi, as the reader takes them. Foliage keeps every light: the limit doesn't count
    // the light through it.
    vec2 stop = through > 0.0 ? vec2(1e30, 2e30) : lightLimitStop() * PI;
    vec3 counted = vec3(0.0);
    for (uint i = 0; i < count; i++) {
        float takes = lightLimitTakes(counted, stop);
        if (takes <= 0.0) {
            break;
        }

        LocalLight light = localLights[clusterLight(cluster, i)];
        vec3 l;
        float reaching = localLightReaching(light, litPosition, l);
        if (reaching <= 0.0) {
            continue;
        }

        float facing = dot(n, l);
        float angle = wrappedAngle(facing, light.falloff.w);
        float behind = through > 0.0 ? through * (max(-facing, 0.0) + foliageScatter(toEye, l)) : 0.0;
        if (angle == 0.0 && behind == 0.0) {
            continue;
        }

        vec3 whole = light.radianceShadow.rgb * reaching;
        bool mapped = LIGHT_SHADOWS && light.radianceShadow.w >= 0.0;
        if (mapped) {
            vec3 lightSide = facing >= 0.0 ? n : -n;
            whole *= localShadow(light, litPosition, lightSide, l, noiseAt, SOFT_SHADOWS);
        }

        counted += whole * angle;
        vec3 arriving = whole * takes;
        if (mapped) {
            shadowed += arriving * (angle + behind);
        } else {
            open += arriving * (angle + behind);
        }
        onFace += arriving * angle;
    }
}

// The two sums as a cell holds them: all of the light in rgb, and in a the share of it that came from lights without
// a shadow map, by brightness. Lights of one colour come back apart exactly; where the two kinds differ in colour the
// split takes the colour of the whole.
vec4 packSharedLight(vec3 shadowed, vec3 open) {
    vec3 all = shadowed + open;
    float brightness = all.r + all.g + all.b;
    return vec4(all, brightness > 0.0 ? (open.r + open.g + open.b) / brightness : 0.0);
}

// The sums of foliage as a cell holds them: all of the light in rgb, and in a, from 2 up so that it tells the cell
// from one of another surface, two shares of it by brightness: in whole steps the share from lights without a shadow
// map, and in the half above each step the share that is on the face. Where the kinds differ in colour, each comes
// back in the colour of the whole.
vec4 packSharedFoliageLight(vec3 shadowed, vec3 open, vec3 onFace) {
    vec3 all = shadowed + open;
    float brightness = all.r + all.g + all.b;
    if (brightness <= 0.0) {
        return vec4(all, 2.0);
    }

    float openShare = (open.r + open.g + open.b) / brightness;
    float faceShare = min((onFace.r + onFace.g + onFace.b) / brightness, 1.0);
    return vec4(all, 2.0 + floor(openShare * SHARED_FOLIAGE_OPEN_STEPS + 0.5) + faceShare * 0.5);
}
#endif

#ifdef SHARED_LIGHT_READER
// The sum of a pixel beside this one that is lit at the same place facing the same way, or of the ones on the same
// surface within reach, blended by how near they are. False where there is none, and the pixel works its lights out.
// position is the pixel's own place, which sets how big a pixel is there, and litPosition where it is lit.
// foliageMark is what the pixel holds in the clearcoat channel, negative for foliage, which takes only a cell of
// foliage as translucent as itself, since its sums hold the light through it. onFace is then the share of the light
// that is on its face, and 1 for any other surface.
bool sharedLocalLight(ivec2 pixel, vec3 position, vec3 litPosition, vec3 n, float foliageMark, out vec3 shadowed, out vec3 open,
    out float onFace) {
    bool foliage = foliageMark < 0.0;
    onFace = 1.0;
    ivec2 size = textureSize(depthTexture, 0);
    ivec2 cells = textureSize(sharedLightTexture, 0);
    ivec2 first = pixel >> 1;
    vec2 between = vec2(pixel & 1) * 0.5;

    // How far apart two pixels side by side are at this pixel's depth, across the view.
    vec4 clip = frame.viewProjection * vec4(position, 1.0);
    vec4 beside = frame.inverseViewProjection * vec4(clip.xy + vec2(2.0 * clip.w / float(size.x), 0.0), clip.zw);
    float pixelSize = distance(beside.xyz / beside.w, position);
    // A surface seen at a slant spreads its pixels further apart along it.
    float slant = max(abs(dot(n, normalize(frame.cameraPosition.xyz - position))), 0.25);
    float reach = SHARED_REACH * pixelSize / slant;

    // A cell further off than that is blended with the others, so a shadow's edge falls between them and not on
    // the block's.
    float samePlace = litPosition != position ? SHARED_SAME_PLACE : SHARED_OWN_CELL * pixelSize;

    // The lights without a shadow map are blended apart from the rest: a cell's share of them is by its own
    // brightness, so shares of cells of different brightness don't average.
    vec3 nearAll = vec3(0.0);
    vec3 nearOpen = vec3(0.0);
    float nearFace = 0.0;
    float nearBrightness = 0.0;
    float total = 0.0;
    for (int i = 0; i < 4; i++) {
        ivec2 corner = ivec2(i & 1, i >> 1);
        ivec2 cell = min(first + corner, cells - 1);
        vec4 tap = texelFetch(sharedLightTexture, cell, 0);
        if (tap.a < 0.0 || (tap.a >= 2.0) != foliage) {
            continue;
        }

        float share = tap.a;
        float face = 1.0;
        if (foliage) {
            float steps = floor(tap.a - 2.0 + 0.125);
            share = steps / SHARED_FOLIAGE_OPEN_STEPS;
            face = clamp((tap.a - 2.0 - steps) * 2.0, 0.0, 1.0);
        }

        ivec2 from = sharedLightPixel(cell, size);
        if (foliage && abs(texelFetch(emissiveClearcoatTexture, from, 0).a - foliageMark) > 1.0 / 512.0) {
            continue;
        }

        vec3 fromNormal = octahedralDecode(texelFetch(normalRoughnessAoTexture, from, 0).xy);
        if (dot(n, fromNormal) < SHARED_NORMAL) {
            continue;
        }

        vec3 fromPosition;
        vec3 fromLit = sharedLitPosition(from, size, texelFetch(depthTexture, from, 0).r, texelFetch(bakedTexture, from, 0),
            fromPosition);
        vec3 apart = fromLit - litPosition;
        float distanceApart = length(apart);
        // The same place has the same light, so the first one found is the pixel's own.
        if (distanceApart <= samePlace) {
            open = tap.rgb * share;
            shadowed = tap.rgb - open;
            onFace = face;
            return true;
        }

        if (distanceApart > reach || abs(dot(apart, n)) > SHARED_OFF_SURFACE * reach) {
            continue;
        }

        vec2 nearness = mix(1.0 - between, between, vec2(corner));
        // A little weight even at no nearness, so a pixel whose nearest cells miss still has the others.
        float weight = nearness.x * nearness.y + 0.02;
        nearAll += tap.rgb * weight;
        nearOpen += tap.rgb * (share * weight);
        float brightness = (tap.r + tap.g + tap.b) * weight;
        nearFace += brightness * face;
        nearBrightness += brightness;
        total += weight;
    }

    if (total <= 0.0) {
        return false;
    }

    open = nearOpen / total;
    shadowed = nearAll / total - open;
    onFace = nearBrightness > 0.0 ? nearFace / nearBrightness : 1.0;
    return true;
}
#endif
