// The pond's shape and its swell, for its vertex part, which lifts the water, and its fragment part, which tilts the
// light to match and colours the water by its depth.

// How deep the water is at a place, in metres, and below zero on the bank. pond is the pond's middle in x and z, its
// radius and the depth of its hollow, and sink is how far the water lies below the ground. Pond.Hollow does the
// same sum for the ground, and the two have to match.
float pondDepth(vec2 at, vec4 pond, float sink) {
    float rim = clamp((length(at - pond.xy) - pond.z * 0.45) / (pond.z * 0.65), 0.0, 1.0);
    return pond.w * (1.0 - rim * rim * (3.0 - 2.0 * rim)) - sink;
}

// A slow swell: two long trains of waves crossing each other.
// Returns the height in metres in x, and how steeply it climbs along x and z in y and z.
vec3 pondSwell(vec2 at, float time, float height) {
    const vec2 directions[2] = vec2[2](vec2(0.94, 0.35), vec2(0.42, 0.91));
    const float lengths[2] = float[2](2.6, 1.7);
    const float shares[2] = float[2](0.65, 0.35);

    vec3 wave = vec3(0.0);
    for (int i = 0; i < 2; i++) {
        float turns = 6.2832 / lengths[i];
        // Short waves travel slower, as they do on water.
        float phase = dot(directions[i], at) * turns - time * sqrt(9.8 * turns) * 0.3;
        float tall = height * shares[i];
        wave.x += tall * sin(phase);
        wave.yz += tall * turns * cos(phase) * directions[i];
    }
    return wave;
}
