// Skin matrices for every skinned draw this frame, one after another. Each copy gets
// its first bone from the instance or push constants, or -1 when it has no skin.
// Filled from FrameView.Bones in Renderer.cs.
layout(std430, set = 0, binding = 1) readonly buffer Bones {
    mat4 bones[];
} skin;

// The matrix that moves a vertex from the mesh into the posed model, from its four
// joints and their weights. The identity when the draw has no skin.
mat4 skinMatrix(int firstBone, uvec4 joints, vec4 weights) {
    if (firstBone < 0) {
        return mat4(1.0);
    }
    return weights.x * skin.bones[firstBone + int(joints.x)]
         + weights.y * skin.bones[firstBone + int(joints.y)]
         + weights.z * skin.bones[firstBone + int(joints.z)]
         + weights.w * skin.bones[firstBone + int(joints.w)];
}

// One of the numbers packed sixteen to a matrix from matrix start, as the morph tables and weights are.
float packedNumber(int start, int at) {
    return skin.bones[start + at / 16][(at / 4) % 4][at % 4];
}

// Moves a vertex by its mesh's morph targets, before its skin does. The first skin matrix says in its fourth row, which
// moves nothing, where the mesh's table of deltas is and how far on the draw's weights are, or 0 for a draw that has no
// weight. MorphTargets.cs writes the table and the weights. Vertices are always drawn from the start of their
// buffer, so gl_VertexIndex counts within the mesh.
void morph(int firstBone, inout vec3 position, inout vec3 normal, inout vec3 tangent) {
    if (firstBone < 0) {
        return;
    }
    int table = int(skin.bones[firstBone][0].w);
    if (table <= 0) {
        return;
    }
    int weights = firstBone + int(skin.bones[firstBone][1].w);
    int end = int(packedNumber(table, gl_VertexIndex + 1));
    for (int i = int(packedNumber(table, gl_VertexIndex)); i < end; i++) {
        vec4 moved = skin.bones[table + i][0];
        float weight = packedNumber(weights, int(moved.w));
        if (weight != 0.0) {
            position += weight * moved.xyz;
            normal += weight * skin.bones[table + i][1].xyz;
            tangent += weight * skin.bones[table + i][2].xyz;
        }
    }
}

// The morph of a vertex whose shader needs only where it is.
vec3 morphedPosition(int firstBone, vec3 position) {
    vec3 normal = vec3(0.0);
    vec3 tangent = vec3(0.0);
    morph(firstBone, position, normal, tangent);
    return position;
}
