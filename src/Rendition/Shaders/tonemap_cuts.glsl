// What the tonemap pass is built with, as specialization constants: each one false leaves that part out of the
// pipeline altogether. TonemapPass builds one pipeline for each mix the frames ask for, from the frame's finish
// (TonemapCuts.cs), and their order there must match the ids here.
//
// Each one only goes false where the frame's own values already leave that part doing nothing, so a pipeline with
// all of them true tonemaps exactly as before. Use them only beside a value the shader works out as it runs, as in
// CONSTANT && check, never alone in an expression such as !CONSTANT, which naga can't turn into WGSL.
//
// The speed blur reads the picture 16 times, each read with the fringes reads it 3 times, and each of those with the
// soft blur 10 times more. A small GPU keeps registers for all of that even when none of it runs.

// The colour fringes (ScreenEffects.ChromaticAberration).
layout(constant_id = 0) const bool ABERRATION = true;
// The speed blur (ScreenEffects.SpeedBlur).
layout(constant_id = 1) const bool SPEED_BLUR = true;
// The soft blur behind a pause menu (ScreenEffects.Blur).
layout(constant_id = 2) const bool SOFTEN = true;
// The dirt on the lens (LensSettings.Dirt).
layout(constant_id = 3) const bool LENS_DIRT = true;
