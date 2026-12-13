// What the occlusion trace is built with, as specialization constants: each one false leaves that part out of the
// pipeline altogether. OcclusionStage builds one pipeline for each mix the frames ask for, from the frame's
// switched-off effects (OcclusionCuts.cs), and their order there must match the ids here.
//
// Each one only goes false where the frame's own values already leave that part doing nothing, so a pipeline with
// both true traces exactly as before. Use them only beside a value the shader works out as it runs, as in
// CONSTANT && check, never alone in an expression such as !CONSTANT, which naga can't turn into WGSL.

// The light bounced from the screen (RenderEffects.ScreenBounce).
layout(constant_id = 0) const bool BOUNCE = true;
// The shade under what stands over a point in the sun's shadow map (SunShadows).
layout(constant_id = 1) const bool OVERHEAD = true;
