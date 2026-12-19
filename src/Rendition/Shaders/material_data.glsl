// The material table's layout, shared by the passes that draw meshes and the fullscreen
// passes that look materials up by index. Each declares the buffer in its own set.

// Must match GpuMaterial in Vulkan/ResourceTable.cs.
struct Material {
    vec4 baseColor;
    float metallic;
    float roughness;
    float alphaCutoff;
    uint baseColorTexture;
    uint normalTexture;
    uint surfaceTexture;
    uint emissiveTexture;
    float clearcoat;
    vec4 emissive; // rgb
    vec4 shaderParameters[8];
    uint shaderTextures[4];
    uint shaderArrays[4];
    uint flags; // MaterialFlags in Types.cs.
    float transmission; // How much light from behind shines through, for subsurface materials and foliage.
    uint heightTexture;
    float heightDepth; // Metres, 0 for no parallax.
    uint detailColorTexture;
    uint detailNormalTexture;
    float detailScale; // 0 for no detail textures.
    float ior; // 1 or more; 1 bends nothing.
    vec4 subsurface; // How far red, green and blue spread under the surface in metres; w is the widest, 0 for none.
    uint maskTexture; // Read by the second uv: curvature, sky seen, height above the foot, wear breakup.
    float softEdge;    // Glass: metres behind it the scene must be for it to show fully. 0 never fades.
    float wearRoughness; // Below 0 keeps the surface's roughness.
    float dirtRoughness;
    vec4 wear; // rgb is the colour, a the amount: 0 for none.
    vec4 dirt;
    uint occlusionTexture; // Red is the soft light that reaches the surface; read by the uv MATERIAL_OCCLUSION_UV2 picks.
    float toonSteps;       // How many bands a toon material's light falls into; 0 reads toonRamp instead.
    uint toonRamp;         // Dark to lit from left to right, read across its middle row.
    float toonPadding;     // Unused, so toonRim lands on a 16-byte boundary.
    vec4 toonRim;          // rgb: light along the shape's outline, for toon materials.
};

const uint MATERIAL_TWO_SIDED = 1u;
const uint MATERIAL_TRANSPARENT = 2u;
const uint MATERIAL_FOLIAGE = 4u;
const uint MATERIAL_DETAIL_MASK = 8u;
const uint MATERIAL_WORLD_VARIATION = 16u;
const uint MATERIAL_DITHERED = 32u;
const uint MATERIAL_PUDDLES = 64u;
const uint MATERIAL_OCCLUSION_UV2 = 128u;
const uint MATERIAL_OUTLINE = 256u;
const uint MATERIAL_REFLECTION_SOURCE = 1024u;
const uint MATERIAL_NO_OCCLUSION = 32768u;
// Set from Material.Toon, not from MaterialFlags: ResourceTable.ToonFlag.
const uint MATERIAL_TOON = 65536u;

// A G-buffer emissive alpha at or above this marks a subsurface pixel, holding the
// material's index plus this. Clearcoat stays within 0 to 1 and foliage is negative.
// Half floats hold whole numbers exactly up to 2048, which covers every material: MaterialTable.MaxMaterials is 2040.
const float SUBSURFACE_MARK = 2.0;
