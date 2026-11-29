#version 460
#extension GL_GOOGLE_include_directive : require
#include "common.glsl"
#include "instances.glsl"
#include "probe_capture.glsl"

// Draws the scene round one probe into one face of its cube, the one the probe constant's w
// names, for GPUs and browsers without multiview, which probe_capture.vert needs.

void main() {
    capture(int(draw.probe.w));
}
