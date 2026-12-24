using System.Numerics;
using Rendition;

namespace Super;

public static class SkeletonDebug
{
    internal static readonly DebugLook Look = new("skeleton", OnTop: true);

    public static void DrawSkeleton(this AnimationPose pose, DebugDraw draw, Matrix4x4 world, float size = 0.05f)
    {
        if (!draw.Shows("skeleton"))
        {
            return;
        }

        var rig = pose.Rig.Skeleton;
        Span<JointPose> locals = stackalloc JointPose[rig.Count];
        Span<Matrix4x4> models = stackalloc Matrix4x4[rig.Count];
        pose.Evaluate(0, locals, stackalloc JointPose[rig.Count]);
        for (int i = 0; i < rig.Count; i++)
        {
            int parent = rig.Parents[i];
            var basis = parent < 0 ? rig.RootTransform * world : models[parent];
            models[i] = locals[i].Matrix * basis;
            var point = models[i].Translation;
            if (parent >= 0)
            {
                draw.Line(basis.Translation, point, Color.White, Look);
            }

            var turn = JointPose.FromMatrix(models[i]).Rotation;
            draw.Line(point, point + Vector3.Transform(Vector3.UnitX * size, turn), Color.Red, Look);
            draw.Line(point, point + Vector3.Transform(Vector3.UnitY * size, turn), Color.Green, Look);
            draw.Line(point, point + Vector3.Transform(Vector3.UnitZ * size, turn), Color.Blue, Look);
        }

        foreach (var limit in rig.Limits)
        {
            var axis = Vector3.Normalize(Vector3.TransformNormal(limit.Axis, models[limit.Joint]));
            var origin = models[limit.Joint].Translation;
            draw.Line(origin - axis * size, origin + axis * size, Color.Green, Look);
            draw.Circle(origin + axis * size * MathF.Cos(limit.Swing), axis, size * MathF.Sin(limit.Swing), Color.White, Look);
        }

        pose.Joints.Ik.Draw(draw, world, size);
    }
}
