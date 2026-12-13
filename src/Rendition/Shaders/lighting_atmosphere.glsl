// What lies between the camera and what it sees, for lighting.frag: the sky where nothing was drawn, and the water,
// fog, haze, air and clouds in front of a surface.

// The clouds laid over what lies along the pixel's ray: the sky, at no distance, or a surface this far off. They
// were marched without the scene's depth, so they cover only what lies past where the ray enters their layer.
vec3 underClouds(vec3 color, vec3 direction, float distance) {
    // CLOUDS beside a runtime value: a specialization constant negated alone is an expression naga cannot take.
    bool drawn = CLOUDS && frame.cloudLight.w >= 0.5;
    if (!drawn) {
        return color;
    }

    if (distance > 0.0) {
        vec2 span = cloudLayerSpan(direction);
        if (span.x >= span.y || distance < span.x) {
            return color;
        }
    }

    vec4 cloud = textureLod(cloudPictureTexture, vec3(inUv, 0.5), 0.0);
    return color * cloud.a + cloud.rgb;
}

// The colour of a pixel where nothing was drawn: the water around the camera, the background with the sun's, the
// moon's and the stars' discs, or the plain background colour, under the clouds and the fog.
vec3 nothingDrawn() {
    if (UNDERWATER && isUnderwater()) {
        vec4 ahead = frame.inverseViewProjection * vec4(inUv * 2.0 - 1.0, 1.0, 1.0);
        vec3 direction = normalize(ahead.xyz / ahead.w - frame.cameraPosition.xyz);
        return throughWater(vec3(0.0), frame.cameraPosition.xyz + direction * NOTHING_DRAWN_DISTANCE);
    }

    if (frame.showEnvironment == 1) {
        vec4 ahead = frame.inverseViewProjection * vec4(inUv * 2.0 - 1.0, 1.0, 1.0);
        vec3 direction = normalize(ahead.xyz / ahead.w - frame.cameraPosition.xyz);

        // The sun's disc is drawn for each pixel, so it is as sharp as the screen. The physical sky's sinks
        // behind the horizon with the sun; a photographed sky's stays where it was photographed. The bands have none.
        vec3 background = textureLod(backgroundTexture, direction, 0.0).rgb;
        if (frame.skySun.w == 0.0 || direction.y >= 0.0) {
            background += sunDiscRadiance(direction, frame.skySun.xyz, frame.sunDisc);
        }

        if (frame.skySun.w > 0.0 && direction.y >= 0.0) {
            // The moon and the stars are drawn the same way, as sharp as the screen; the moon hides the
            // stars behind it.
            // The pixel's width in radians, from the direction one pixel across: fwidth is undefined in
            // this branch, which only some pixels take.
            vec4 beside = frame.inverseViewProjection * vec4((inUv + vec2(1.0 / frame.screen.x, 0.0)) * 2.0 - 1.0, 1.0, 1.0);
            float pixel = length(normalize(beside.xyz / beside.w - frame.cameraPosition.xyz) - direction);
            vec4 moon = frame.moon.w > 0.5
                ? moonDisc(direction, frame.moon.xyz, frame.moonRadiance.rgb, frame.skySun.xyz, pixel)
                : vec4(0.0);
            vec3 stars = starLight(direction, frame.stars.x, frame.stars.y, pixel);
            background += moon.rgb * moon.a + stars * (1.0 - moon.a);
        }

        vec3 sky = underClouds(background * frame.backgroundRadiance.a, direction, 0.0);
        return FOG ? fogOverSky(sky, inUv) : sky;
    }

    return FOG ? fogOverSky(frame.backgroundRadiance.rgb, inUv) : frame.backgroundRadiance.rgb;
}

// A surface at position as it reaches the camera, through the fog, the haze or the air, and the clouds. The light
// kept apart for the subsurface blur is dimmed alike. Under water, main uses throughWater instead.
vec3 throughAtmosphere(vec3 color, vec3 position, inout vec3 scattered) {
    // The fog between the surface and the camera dims it and adds its own light. The light kept
    // apart for the subsurface blur is dimmed alike, and the fog's light goes with the rest.
    if (FOG) {
        vec4 fog = fogInFront(position, backgroundTexture);
        if (fog.a < 1.0) {
            color = color * fog.a + fog.rgb;
            scattered *= fog.a;
        }
    }

    // Distant surfaces melt into the background, which hides the horizon of a studio floor.
    // When the environment is the background, each one melts into the sky behind it.
    float fadeStart = frame.parameters.x;
    float fadeEnd = frame.parameters.y;
    if (HAZE && fadeEnd > fadeStart) {
        vec3 away = position - frame.cameraPosition.xyz;
        vec3 behind = frame.backgroundRadiance.rgb;
        if (frame.hazeColor.a > 0.5) {
            behind = frame.hazeColor.rgb;
        } else if (frame.showEnvironment == 1) {
            behind = skyBehind(backgroundTexture, normalize(away)) * frame.backgroundRadiance.a;
        }

        float fade = smoothstep(fadeStart, fadeEnd, hazeDistance(position));
        color = mix(color, behind, fade);
        scattered *= 1.0 - fade;
    } else if (AIR && frame.airSun.a > 0.5) {
        // Without a haze of its own, the physical sky's air dims far surfaces and adds its light.
        vec3 away = position - frame.cameraPosition.xyz;
        float distance = length(away);
        vec3 ambient = frame.flatIrradiance.rgb * frame.backgroundRadiance.a;
        color = throughAir(color, away / max(distance, 1e-4), distance, frame.airExtinction, frame.airSun,
            frame.skySun.xyz, ambient);
        scattered *= exp(-frame.airExtinction.rgb * distance);
    }

    // Clouds between the camera and a far mountain hide it, haze and all.
    vec3 away = position - frame.cameraPosition.xyz;
    float far = length(away);
    color = underClouds(color, away / max(far, 1e-4), max(far, 1e-4));
    return color;
}
