#version 460
#extension GL_GOOGLE_include_directive : require
// One vertex of a blade of grass into the G-buffer, drawn once for each blade the scatter pass left at one detail.
#include "common.glsl"
#include "wind.glsl"
#include "grass.glsl"

// Must match GrassConstants in GrassStage.cs.
#include "constants.glsl"
layout(CONSTANTS) uniform GrassDraw {
    mat4 model;
    ivec4 params;     // w: the detail the blades are drawn at
    vec4 densityArea; // unused here
} draw;

layout(location = 0) out vec3 outNormal;
layout(location = 1) out float outUp;
layout(location = 2) flat out uvec2 outLook; // x: the blade's tint; y: its look
layout(location = 3) out vec3 outClipNow;    // clip x, y and w, without the anti-aliasing shift; see gbuffer.vert
layout(location = 4) out vec3 outClipBefore; // the same, last frame

void main() {
    int detail = draw.params.w;
    GrassBlade blade = blades[grass.regions[detail] + gl_InstanceIndex];
    BladePoint point = bladePoint(blade, gl_VertexIndex, detail, frame.time);
    outNormal = point.normal;
    outUp = point.up;
    outLook = uvec2(blade.tint, blade.kind);
    gl_Position = frame.viewProjection * vec4(point.position, 1.0);
    outClipNow = vec3(gl_Position.xy - frame.finish.zw * gl_Position.w, gl_Position.w);
    vec3 before = bladePoint(blade, gl_VertexIndex, detail, frame.previousTime).position;
    outClipBefore = (frame.previousViewProjection * vec4(before, 1.0)).xyw;
}
