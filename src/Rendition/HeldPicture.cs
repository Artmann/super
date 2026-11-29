using System.Numerics;
using Rendition.Gpu;
using Rendition.Passes;

namespace Rendition;

/// <summary>
/// The picture a dissolve, wipe or iris shows over the new frames: the last finished frame, kept when the view asks
/// for a new one, and the transition the finish pass draws with it.
/// </summary>
internal sealed class HeldPicture
{
    // Which hold the frame asks for, and which hold the held picture belongs to. Whether the held picture and the last
    // finished frame exist yet is on the targets.
    private int _hold;
    private int _heldNumber;

    /// <summary>What the frame's transition asks the finish pass for.</summary>
    public TransitionConstants Transition { get; private set; }

    /// <summary>Takes the frame's transition and the hold it names.</summary>
    public void Take(in ScreenTransition transition)
    {
        Transition = TransitionConstants.From(transition);
        _hold = transition.Hold;
    }

    /// <summary>
    /// Keeps the last finished frame when the frame names a new hold, for a dissolve or wipe to show over the new ones,
    /// or black if there is none yet. Ldr still holds it, before this frame draws over it. The layer leaves both ready
    /// to sample.
    /// </summary>
    public void Record(CommandList list, GBuffer targets)
    {
        if (_hold == _heldNumber && targets.Picture.HeldReady)
        {
            return;
        }

        var picture = targets.Picture;
        if (_hold != _heldNumber && picture.LdrReady)
        {
            HistoryCopier.Record(list, picture.Ldr, picture.Held, picture.Display);
        }
        else
        {
            // WebGPU clears a texture only as a render pass begins, so this is a pass that draws nothing.
            list.BeginRenderPass([new ColorTarget(picture.Held.Id, LoadOp.Clear, new Vector4(0f, 0f, 0f, 1f))], null);
            list.EndPass();
        }

        _heldNumber = _hold;
        picture.HeldReady = true;
    }
}
