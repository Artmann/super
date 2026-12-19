// Where a shader's constants live: push constants on the desktop, and a uniform block in the last group on the web,
// which has no push constants (ShaderLayout.WebConstantsGroup). Write layout(CONSTANTS) uniform Name { ... }. The block
// lays its members out by std140 on the web and std430 on the desktop, which only differ for arrays of scalars and
// two-component vectors, so constants hold none: WebConstantsTests checks both match.
#ifndef CONSTANTS
#ifdef SUPER_WEB
#define CONSTANTS set = 3, binding = 0
#elif defined(SUPER_D3D12)
// Direct3D 12 fills them as root constants, a constant buffer at register(b0, space15), where no group is.
#define CONSTANTS set = 15, binding = 0
#else
#define CONSTANTS push_constant
#endif
#endif
