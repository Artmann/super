#version 460
#extension GL_GOOGLE_include_directive : require
#extension GL_EXT_multiview : require
#include "common.glsl"
#include "instances.glsl"
#include "probe_capture.glsl"

// Draws the scene round one probe into half the faces of its cube at once (CubeViews.MultiviewFaces):
// multiview runs this once per face, and the face is gl_ViewIndex on from the one the probe constant's w
// names. probe_capture_face.vert draws one face a pass instead.

void main() {
    capture(gl_ViewIndex + int(draw.probe.w));
}
