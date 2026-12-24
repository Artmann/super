using System.Numerics;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>A view's grade, finish and screen effects in its frame uniforms, for the window's view and each picture's.</summary>
internal static class GradeUniforms
{
    /// <summary>
    /// Writes <paramref name="picture"/>'s grade, tone, screen effects and retro pixels without what
    /// <paramref name="off"/> leaves out, with the camera's <paramref name="shift"/> for anti-aliasing.
    /// </summary>
    public static void Write(ref FrameUniforms uniforms, in PictureSettings picture, RenderEffects off, Vector2 shift, ResourceTable resources)
    {
        var post = PostGrade.Without(picture.Post, off);
        uniforms.GradeBlock.Grade = new Vector4(MathF.Pow(2f, post.Exposure), 1f + post.Contrast, 1f + post.Saturation, post.Vignette);
        uniforms.GradeBlock.Finish = new Vector4(post.Sharpen, post.Grain, shift.X, shift.Y);
        var (lift, gain) = PostGrade.Tint(post);
        uniforms.GradeBlock.Lift = lift;
        uniforms.GradeBlock.Gain = gain with { W = off.HasFlag(RenderEffects.Dither) ? 1f : 0f };
        uniforms.ToneBlock = PostGrade.Tone(post);
        // A paper whose texture is gone, or never was, reads as none rather than a slot the table no longer fills.
        int canvas = post.Screen.Canvas is { } paper && resources.Textures.IsLive(paper.Index) ? paper.Index : -1;
        uniforms.ScreenBlock = PostGrade.Screen(post.Screen, canvas);
        uniforms.ScreenBlock.ScreenRetro = picture.Retro.Pack(off) with { W = uniforms.ScreenBlock.ScreenRetro.W };
        uniforms.ScreenBlock.LensDirt = new Vector4(post.Lens.Dirt.Strength, 0f, 0f, 0f);
    }
}
