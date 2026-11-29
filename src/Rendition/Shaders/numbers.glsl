// Tests for values that aren't numbers or are infinite, made by looking at their bits: an exponent of all ones is
// infinite, or not a number when the rest isn't zero. WGSL has no isnan or isinf, so the shaders test bits instead,
// which means the same on Vulkan.
const uint EXPONENT_BITS = 0x7f800000u;

bool isFinite(float x) {
    return (floatBitsToUint(x) & EXPONENT_BITS) != EXPONENT_BITS;
}

// Whether every part is a number that isn't infinite.
bool isFinite(vec3 v) {
    return all(notEqual(floatBitsToUint(v) & uvec3(EXPONENT_BITS), uvec3(EXPONENT_BITS)));
}

bool isFinite(vec4 v) {
    return all(notEqual(floatBitsToUint(v) & uvec4(EXPONENT_BITS), uvec4(EXPONENT_BITS)));
}

// Whether any part isn't a number. Infinities are numbers here.
bool hasNaN(vec3 v) {
    return any(greaterThan(floatBitsToUint(v) & uvec3(0x7fffffffu), uvec3(EXPONENT_BITS)));
}
