// What the finish pass is built with, as specialization constants: each one false leaves that part out of the
// pipeline altogether. FinishPass builds one pipeline for each mix the frames ask for, from the frame's transition
// (FinishCuts.cs), and their order there must match the ids here.
//
// Each one only goes false where the frame's own values already leave that part doing nothing, so a pipeline with
// all of them true finishes exactly as before. Use them only beside a value the shader works out as it runs, as in
// CONSTANT && check, never alone in an expression such as !CONSTANT, which naga can't turn into WGSL.
//
// The split and the blend each sharpen a second picture, the held one, and the resize reads 5 pixels for each one it
// sharpens. A small GPU keeps registers for all of it even when none of it runs.

// The held picture on the right of a split (TransitionConstants.Split).
layout(constant_id = 0) const bool SPLIT = true;
// The held picture a dissolve, wipe or iris moves from (TransitionConstants.Style).
layout(constant_id = 1) const bool HELD_BLEND = true;
// The Catmull-Rom resize, for a scene drawn at another size than the window's (TransitionConstants.Style.z).
layout(constant_id = 2) const bool RESIZE = true;
