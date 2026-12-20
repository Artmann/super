// The pond's ripples, for its vertex part, which lifts the water, and its fragment part, which tilts the light to
// match. Three trains of waves cross each other so no pattern repeats in sight.
// Returns the height in metres in x, and how steeply it climbs along x and z in y and z.
vec3 pondWave(vec2 at, float time, float height) {
    const vec2 directions[3] = vec2[3](vec2(0.8, 0.6), vec2(-0.45, 0.89), vec2(0.96, -0.28));
    const float lengths[3] = float[3](1.9, 1.1, 0.6);
    const float shares[3] = float[3](0.55, 0.3, 0.15);

    vec3 wave = vec3(0.0);
    for (int i = 0; i < 3; i++) {
        float turns = 6.2832 / lengths[i];
        // Short waves travel slower, as they do on water.
        float phase = dot(directions[i], at) * turns - time * sqrt(9.8 * turns) * 0.35;
        float tall = height * shares[i];
        wave.x += tall * sin(phase);
        wave.yz += tall * turns * cos(phase) * directions[i];
    }
    return wave;
}
