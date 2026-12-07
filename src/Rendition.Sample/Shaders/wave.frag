#version 460
#extension GL_GOOGLE_include_directive : require
#include "surface.glsl"

// The material as it is; wave.surface.vert moves it.
void main() {
    writeSurface(materialSurface());
}
