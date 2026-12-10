// What the passes that cull placed copies share. Each job is one placed draw seen from one view, the camera or a sun
// cascade: every copy the view can see goes to the bin of the version its size on screen calls for, the full mesh or a
// simpler one, and each bin is one indirect draw. See PlacedCopies.cs and "Placed copies" in docs/design/gpu-layer.md.
#include "constants.glsl"
#include "placings.glsl"

layout(local_size_x = 64) in;

// Must match PlacedCopies.MaxBins and DrawSelection.NearestDistance.
const int MaxBins = 5;
const float NearestDistance = 0.1;

// Must match GpuJob in PlacedCopies.cs.
struct Job {
    vec4 planes[6];  // A copy is in view when its ball is ahead of all six, as DetailView.CanSee.
    vec4 eye;        // xyz: where the view is; w: pixels per unit one unit away, for a perspective view.
    vec4 sizes;      // x: pixels per unit at any distance; y: the most pixels a simpler version may stray by;
                     // z: the part's radius in the model's units; w: 1 to cull and simplify, 0 to keep every copy whole.
    vec4 center;     // xyz: the middle of the part's ball in the model's units; w: how many simpler versions it has.
    vec4 errors;     // How far each simpler version strays, in the model's units, finest first.
    ivec4 range;     // x: the first placing; y: how many; z: where the job's copies start in the instance buffer;
                     // w: its first bin.
};

// Five words a bin, as VkDrawIndexedIndirectCommand: index count, instance count, first index, base vertex and first
// instance. The instance count counts the copies in, then is reset by placed_offsets.comp and counts them again as
// placed_write.comp writes them.
layout(std430, set = 0, binding = 0) readonly buffer Jobs { Job items[]; } jobs;
layout(std430, set = 0, binding = 1) buffer Args { uint words[]; } args;
layout(std430, set = 0, binding = 2) buffer Bins { int items[]; } bins;

layout(CONSTANTS) uniform PlacedParameters {
    // x: this dispatch's first job; y: how many jobs; z: 1 when last frame's placings were kept.
    ivec4 value;
} parameters;

// The word of a bin's argument: 1 is its instance count, 4 its first instance.
uint argWord(Job job, int bin, int word) {
    return uint((job.range.w + bin) * 5 + word);
}

// Which bin a copy goes in, or -1 when the view can't see it.
int binOf(Job job, mat4 model) {
    if (job.sizes.w == 0.0) {
        return 0;
    }

    float scale = max(length(model[0].xyz), max(length(model[1].xyz), length(model[2].xyz)));
    vec3 middle = (model * vec4(job.center.xyz, 1.0)).xyz;
    float radius = job.sizes.z * scale;
    for (int i = 0; i < 6; i++) {
        if (dot(job.planes[i].xyz, middle) + job.planes[i].w < -radius) {
            return -1;
        }
    }

    // The coarsest version within the error the view allows, as DrawSelection's LevelChoice.Chosen.
    float distance = max(length(job.eye.xyz - middle) - radius, NearestDistance);
    float pixels = scale * (job.sizes.x + job.eye.w / distance);
    for (int level = int(job.center.w) - 1; level >= 0; level--) {
        if (job.errors[level] * pixels <= job.sizes.y) {
            return level + 1;
        }
    }

    return 0;
}
