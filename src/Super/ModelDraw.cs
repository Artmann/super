using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// A model to draw. It only exists until the next frame describes the world again. A
/// pose skins a rigged model; PoseAhead is how many seconds past the last tick the
/// display is, so clips keep moving between ticks. A ghost draws it in one colour. Meshes,
/// when set, shows only the masked meshes of the model; null shows them all. Static marks a
/// draw that never moves, so baked lighting can hold it; its parts get bake ids. Grass, when set, grows over it.
/// Opacity, when set, shows that much of it, from 0 to 1.
/// Layers decide which cameras draw it, and Marks keep it drawn always or only in pictures. Texture, when set, takes
/// the place of its textured materials' colour textures. Range, when set, says how small it may get, how far it casts a
/// shadow, and how it swaps with a merged stand-in. Levels, when set, are the simpler versions drawn in its place
/// further away.
/// </summary>
public readonly record struct ModelDraw(
    int Key,
    ModelRef Model,
    Matrix4x4 Transform,
    Vector3? Color,
    SwimMotion Swim = default,
    AnimationPose? Pose = null,
    float PoseAhead = 0f,
    Ghost? Ghost = null,
    MeshMask? Meshes = null,
    bool Static = false,
    DistanceFade? Fade = null,
    Grass? Grass = null,
    float? Opacity = null,
    Layers Layers = default,
    DrawMarks Marks = DrawMarks.None,
    TextureRef? Texture = null,
    VisibilityRange? Range = null,
    IReadOnlyList<ModelLevel>? Levels = null,
    IReadOnlyDictionary<string, float>? Morphs = null);
