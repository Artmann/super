// What the surface shaders are built with, as specialization constants: each one false leaves that part out of the
// pipeline. GBufferPass builds the pipelines for each mix the frames ask for (SurfaceCuts.cs), and their order there
// must match the ids here.
//
// Each part but CUT_OUTS goes false only where the frame already leaves it doing nothing, so every branch
// it guards keeps the runtime check it had, and a pipeline with all of them true draws exactly as before.
//
// Use them only beside a value the shader works out as it runs, as in CONSTANT && check, never alone in an
// expression such as !CONSTANT: that becomes an OpSpecConstantOp, which naga can't turn into WGSL.

// False in the pipeline for materials without holes (PipelineDescription.Solid), which then never discard, so the GPU
// can reject a hidden pixel by depth before shading it. A shader that may discard has to be shaded first.
layout(constant_id = 0) const bool CUT_OUTS = true;

// Height maps' parallax (RenderEffects.HeightMaps), wear and dirt (WearAndDirt) and puddles (Puddles).
layout(constant_id = 1) const bool HEIGHT_MAPS = true;
layout(constant_id = 2) const bool WEAR_AND_DIRT = true;
layout(constant_id = 3) const bool PUDDLES = true;

// The lightmaps and relit chunks a surface takes its baked light from (writeBaked), for frames that name no baked area.
layout(constant_id = 4) const bool BAKED_LIGHT = true;
