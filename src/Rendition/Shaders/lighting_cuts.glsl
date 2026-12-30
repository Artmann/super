// What the lighting pass is built with, as specialization constants: each one false leaves that part out of the
// pipeline altogether, so the GPU neither runs it nor keeps registers for it. LightingStage builds one pipeline for
// each mix the frames ask for, from the frame's switched-off effects and from what the live materials use
// (LightingCuts.cs), and their order there must match the ids here.
//
// Each one only ever goes false where the frame's own values already leave that part doing nothing, so every
// branch it guards keeps the runtime check it had: a pipeline with all of them true lights exactly as before. The
// exception is SOFT_SHADOWS, which picks between two shadow filters (RenderEffects.SoftShadows).
//
// Use them only beside a value the shader works out as it runs, as in CONSTANT && check or CONSTANT ? a : b, never
// alone in an expression such as !CONSTANT: that becomes an OpSpecConstantOp, which naga can't turn into WGSL.

// Files a shader reads that other shaders read too, soft_light.glsl and light_data.glsl, ask for this to know that the
// parts below are there. They must come after this one to leave any out.
#define LIGHTING_CUTS

// The sun's shadow map (RenderEffects.SunShadows) and the contact shadows (ContactShadows).
layout(constant_id = 0) const bool SUN_SHADOWS = true;
layout(constant_id = 1) const bool CONTACT_SHADOWS = true;
// The point and spot lights (LocalLights) and their shadows (LightShadows).
layout(constant_id = 2) const bool LOCAL_LIGHTS = true;
layout(constant_id = 3) const bool LIGHT_SHADOWS = true;
// The screen's ambient occlusion (AmbientOcclusion).
layout(constant_id = 4) const bool AMBIENT_OCCLUSION = true;
// Specular light and every reflection (Specular), the multiscatter compensation (MultiscatterSpecular), the
// reflections traced on screen (Reflections) and the planar mirror's (PlanarReflections).
layout(constant_id = 5) const bool SPECULAR = true;
layout(constant_id = 6) const bool MULTISCATTER_SPECULAR = true;
layout(constant_id = 7) const bool SCREEN_REFLECTIONS = true;
layout(constant_id = 8) const bool PLANAR_REFLECTIONS = true;
// Materials that scatter light under their surface (Subsurface, and a live material that does), toon materials and
// outlined ones, each only when a live material has it.
layout(constant_id = 9) const bool SUBSURFACE = true;
layout(constant_id = 10) const bool TOON = true;
layout(constant_id = 11) const bool OUTLINES = true;
// The height fog and the volumetric fog (Fog and VolumetricFog), the background's haze (Haze), the physical sky's air
// (AerialPerspective), the clouds (Clouds) and the view from under water (Underwater).
layout(constant_id = 12) const bool FOG = true;
layout(constant_id = 13) const bool HAZE = true;
layout(constant_id = 14) const bool AIR = true;
layout(constant_id = 15) const bool CLOUDS = true;
layout(constant_id = 16) const bool UNDERWATER = true;
// The soft shadow filter, or the fixed one (SoftShadows), for the suns' and the lights' shadows.
layout(constant_id = 17) const bool SOFT_SHADOWS = true;
// The point and spot lights' diffuse light summed at half resolution and shared between pixels
// (LocalLightResolution.Half), where the view's targets hold the sums.
layout(constant_id = 18) const bool SHARED_LOCAL_LIGHTS = true;
// The light bounced from the screen (ScreenBounce), the live light probes (LightProbes), the bakes' lightmaps and probes
// (BakedLighting), the sky's light from each direction (EnvironmentLight) and puddle water (Puddles).
layout(constant_id = 19) const bool SCREEN_BOUNCE = true;
layout(constant_id = 20) const bool LIGHT_PROBES = true;
layout(constant_id = 21) const bool BAKED_LIGHTING = true;
layout(constant_id = 22) const bool ENVIRONMENT_LIGHT = true;
layout(constant_id = 23) const bool PUDDLES = true;
// The light limit and the fade of the local lights in daylight (LightResponse), while the frame asks for either.
layout(constant_id = 24) const bool LIGHT_RESPONSE = true;
// Lights shaped as a rectangle, a disk or a tube, while the frame has any.
layout(constant_id = 25) const bool AREA_LIGHTS = true;
