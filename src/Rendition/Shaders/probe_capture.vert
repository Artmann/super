#version 460
#extension GL_GOOGLE_include_directive : require
#extension GL_EXT_multiview : require
#include "common.glsl"
#include "instances.glsl"
#include "probe_capture.glsl"

// Draws the scene round one probe into the six faces of its cube at once: multiview runs this once
// per face, with gl_ViewIndex as the face. probe_capture_face.vert draws one face a pass instead.

void main() {
    capture(gl_ViewIndex);
}
