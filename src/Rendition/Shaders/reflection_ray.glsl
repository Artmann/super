// Tilts a mirror reflection the way a slightly rough surface scatters it. One random
// tilt per pixel per frame turns into a smooth blur once frames are averaged.
vec3 scatterReflection(vec3 v, vec3 n, float alpha, vec2 random) {
    float cosTheta = sqrt((1.0 - random.y) / (1.0 + (alpha * alpha - 1.0) * random.y));
    float sinTheta = sqrt(1.0 - cosTheta * cosTheta);
    float phi = 2.0 * PI * random.x;
    vec3 tangent = normalize(cross(abs(n.y) < 0.99 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0), n));
    vec3 bitangent = cross(n, tangent);
    vec3 h = tangent * sinTheta * cos(phi) + bitangent * sinTheta * sin(phi) + n * cosTheta;
    vec3 direction = reflect(-v, h);
    return dot(direction, n) > 0.0 ? direction : reflect(-v, n);
}

// Both passes follow the same reflection through this pixel.
vec3 reflectionDirection(vec2 centre, vec3 v, vec3 n, float roughness, float clearcoat, out float jitter) {
    // Two independent numbers per pixel, each visiting new values every frame.
    vec2 random = fract(vec2(
        interleavedGradientNoise(centre) + float(frame.frameNumber % 64) * 0.7548777,
        interleavedGradientNoise(centre.yx + 47.0) + float(frame.frameNumber % 64) * 0.5698403));
    float scatter = clearcoat > 0.0 ? CLEARCOAT_ROUGHNESS * CLEARCOAT_ROUGHNESS : roughness * roughness;
    jitter = random.x;
    return scatterReflection(v, n, scatter, random);
}
