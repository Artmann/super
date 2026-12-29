using System.Numerics;
using Rendition.Gpu;

namespace Rendition.Passes;

/// <summary>
/// What blending glass and particles over one view's lit image keeps for that view: the groups over its targets, the
/// copy of its scene that glass looks through, its particles in its camera's order, and where it is seen from. The
/// window has one, and so has each picture camera's picture. The pipelines are every view's, in
/// <see cref="TransparentPass"/> and <see cref="ParticlePass"/>.
/// </summary>
internal sealed class ViewBlend(GpuDevice gpu, SamplerId sampler, ParticleView particles) : IDisposable
{
    /// <summary>What glass reads in its group 2.</summary>
    public ImageGroup Glass { get; } = new(gpu, sampler);

    /// <summary>The copy of the scene that glass looks through.</summary>
    public TransparentTargets Copies { get; } = new(gpu);

    /// <summary>The frame's particles as this view draws them.</summary>
    public ParticleView Particles { get; } = particles;

    /// <summary>Where this frame's glass and particles are seen from, as the last <see cref="Upload"/> took it.</summary>
    public TransparentView Seen { get; private set; }

    /// <summary>Takes this frame's camera and uploads its particles in the camera's order.</summary>
    public void Upload(int slot, ReadOnlySpan<Particle> drawn, (Matrix4x4 View, Matrix4x4 Projection, Vector3 Eye) camera)
    {
        Particles.Upload(slot, drawn, camera.View, camera.Eye);
        Seen = TransparentView.From(camera.View, camera.Projection);
    }

    public void Dispose()
    {
        Glass.Dispose();
        Copies.Dispose();
        Particles.Dispose();
    }
}
