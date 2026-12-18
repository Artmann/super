// What the passes that cull placed copies share. Each job is one placed draw seen from one view, the camera or a sun
// cascade: every copy the view can see goes to the bin of the version its size on screen calls for, the full mesh or a
// simpler one, and each bin is one indirect draw. See PlacedCopies.cs and "Placed copies" in docs/design/gpu-layer.md.
#include "constants.glsl"
#include "placings.glsl"

layout(local_size_x = 64) in;

// A job's flags, in sizes.w: it culls and simplifies its copies, it writes where they stood last frame, which only the
// camera's motion vectors read, and it fades them with distance. Must match PlacedPlan.
const int CullsFlag = 1;
const int MovesFlag = 2;
const int FadesFlag = 4;

// Must match PlacedPlan.MaxVersions and DrawSelection.NearestDistance.
const int MaxVersions = 5;
const float NearestDistance = 0.1;

// Must match GpuJob in PlacedPlan.cs.
struct Job {
    vec4 planes[6];  // A copy is in view when its ball is ahead of all six, as DetailView.CanSee.
    vec4 eye;        // xyz: where the view is; w: pixels per unit one unit away, for a perspective view.
    vec4 sizes;      // x: pixels per unit at any distance; y: the most pixels a simpler version may stray by;
                     // z: the part's radius in the model's units; w: the flags below.
    vec4 center;     // xyz: the middle of the part's ball in the model's units; w: how many simpler versions it has.
    vec4 errors;     // How far each simpler version strays, in the model's units, finest first.
    vec4 fade;       // xyz: where the camera is, which copies fade with their distance from; w: where fading starts.
    vec4 fadeEnd;    // x: where a fading copy is gone, as DistanceFade.End.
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

// How many bins a job has: one for each version, and, when its copies fade, one more for each version fading.
int binCount(Job job) {
    return (int(job.center.w) + 1) * ((int(job.sizes.w) & FadesFlag) != 0 ? 2 : 1);
}

// The middle of a copy's ball in xyz, and the copy's scale in w.
vec4 ballOf(Job job, mat4 model) {
    float scale = max(length(model[0].xyz), max(length(model[1].xyz), length(model[2].xyz)));
    return vec4((model * vec4(job.center.xyz, 1.0)).xyz, scale);
}

// How much of a copy its distance from the camera keeps, as DistanceFade.Keep: 1 all of it, 0 none.
float keepOf(Job job, vec3 middle) {
    if ((int(job.sizes.w) & FadesFlag) == 0) {
        return 1.0;
    }

    float distance = length(job.fade.xyz - middle);
    float start = job.fade.w;
    float end = job.fadeEnd.x;
    return distance <= start ? 1.0 : distance >= end ? 0.0 : (end - distance) / (end - start);
}

// Which bin a copy goes in, or -1 when the view can't see it, it has faded away or it has no size, as a slot of
// simulated particles with no particle in it.
int binOf(Job job, mat4 model) {
    if ((int(job.sizes.w) & CullsFlag) == 0) {
        return 0;
    }

    vec4 ball = ballOf(job, model);
    if (ball.w <= 0.0) {
        return -1;
    }

    float radius = job.sizes.z * ball.w;
    for (int i = 0; i < 6; i++) {
        if (dot(job.planes[i].xyz, ball.xyz) + job.planes[i].w < -radius) {
            return -1;
        }
    }

    float keep = keepOf(job, ball.xyz);
    if (keep <= 0.0) {
        return -1;
    }

    // The coarsest version within the error the view allows, as DrawSelection's LevelChoice.Chosen.
    float distance = max(length(job.eye.xyz - ball.xyz) - radius, NearestDistance);
    float pixels = ball.w * (job.sizes.x + job.eye.w / distance);
    int version = 0;
    for (int level = int(job.center.w) - 1; level >= 0; level--) {
        if (job.errors[level] * pixels <= job.sizes.y) {
            version = level + 1;
            break;
        }
    }

    // A fading copy goes in the fading bins, after the whole ones.
    return keep < 1.0 ? version + int(job.center.w) + 1 : version;
}
