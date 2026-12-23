using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// A pose being worked on in the skeleton's own space, before the root transform: each joint's local pose, and beside
/// it the place and rotation the joint ends up with. Parents come first, so a joint is placed once its parent is.
/// </summary>
internal readonly ref struct SkeletonSpace
{
    public SkeletonSpace(int[] parents, Span<JointPose> pose, Span<Matrix4x4> globals, Span<Quaternion> turned)
    {
        Parents = parents;
        Pose = pose;
        Globals = globals;
        Turned = turned;
    }

    public int[] Parents { get; }

    /// <summary>Each joint's pose relative to its parent.</summary>
    public Span<JointPose> Pose { get; }

    /// <summary>Each joint's place in the skeleton, worked out by <see cref="Place"/>.</summary>
    public Span<Matrix4x4> Globals { get; }

    /// <summary>Each joint's rotation in the skeleton, worked out by <see cref="Place"/>.</summary>
    public Span<Quaternion> Turned { get; }

    /// <summary>Works out a joint's place and rotation in the skeleton from its parent's.</summary>
    public void Place(int joint)
    {
        int parent = Parents[joint];
        Globals[joint] = parent >= 0 ? Pose[joint].Matrix * Globals[parent] : Pose[joint].Matrix;
        Turned[joint] = parent >= 0 ? Quaternion.Normalize(Turned[parent] * Pose[joint].Rotation) : Pose[joint].Rotation;
    }

    /// <summary>Turns a joint about itself by a rotation in the skeleton's space, its parent's place already known.</summary>
    public void Turn(int joint, Quaternion turn)
    {
        int parent = Parents[joint];
        var local = parent >= 0 ? Within(turn, Turned[parent]) : turn;
        Pose[joint].Rotation = Quaternion.Normalize(local * Pose[joint].Rotation);
    }

    /// <summary>
    /// Bends a limb so <paramref name="point"/>, in its tip's space, reaches <paramref name="goal"/> in the skeleton's
    /// space, mixed in by <paramref name="weight"/>. The bend keeps to the side it's on, and the end keeps its turn.
    /// </summary>
    public void Reach(LimbJoints limb, Vector3 point, float weight, Vector3 goal, ReachOptions options = default)
    {
        var upper = Globals[limb.Upper].Translation;
        var lower = Globals[limb.Lower].Translation;
        var end = Globals[limb.End].Translation;
        var current = Turned[limb.End];
        var endTurn = Quaternion.Slerp(current, options.EndRotation ?? current, weight);

        // What the tip holds stays where it is relative to the end, which keeps its turn, so
        // the end's goal is the goal less that.
        var held = Vector3.Transform(point, Globals[limb.Tip]) - end;
        held = Vector3.Transform(held, endTurn * Quaternion.Inverse(current));
        if (options.Stretch > 0)
        {
            Stretch(limb, goal - held, options.Stretch * weight);
            lower = Globals[limb.Lower].Translation;
            end = Globals[limb.End].Translation;
        }

        if (Bend(upper, lower, end, goal - held, options.Pole) is not { } bend)
        {
            return;
        }

        var (elbow, wrist) = bend;
        var first = Quaternion.Slerp(Quaternion.Identity, Between(lower - upper, elbow - upper), weight);
        Turn(limb.Upper, first);
        Refresh(limb.Upper);

        var bent = Globals[limb.Lower].Translation;
        var second = Quaternion.Slerp(Quaternion.Identity, Between(Globals[limb.End].Translation - bent, wrist - bent), weight);
        Turn(limb.Lower, second);
        Refresh(limb.Lower);

        Turn(limb.End, endTurn * Quaternion.Inverse(Turned[limb.End]));
        Refresh(limb.End);
    }

    /// <summary>
    /// Turns a chain so its last joint looks towards <paramref name="target"/> in the skeleton's space. The whole turn
    /// is worked out from where the last joint is now, held to <paramref name="maxAngle"/> and mixed in by
    /// <paramref name="weight"/>, then each joint, from the top, takes its share of what's left.
    /// </summary>
    public void Look(GazeJoints look, Vector3 target, float weight, float maxAngle)
    {
        var chain = look.Chain;
        int last = chain[^1];
        var toTarget = target - Globals[last].Translation;
        if (toTarget.LengthSquared() < 1e-12f)
        {
            return;
        }

        var facing = Facing(look);
        var whole = Between(facing, Vector3.Normalize(toTarget));
        float angle = 2f * MathF.Acos(Math.Clamp(whole.W, -1f, 1f));
        float share = angle > maxAngle ? maxAngle / angle : 1f;
        var goal = Vector3.Transform(facing, Quaternion.Slerp(Quaternion.Identity, whole, share * weight));

        // Turning a joint turns the last one with it, so each takes its share of the turn still needed.
        for (int i = 0; i < chain.Length; i++)
        {
            var left = Between(Facing(look), goal);
            Turn(chain[i], Quaternion.Slerp(Quaternion.Identity, left, look.Shares[i]));
            Refresh(chain[i]);
        }
    }

    private void Stretch(LimbJoints limb, Vector3 goal, float extra)
    {
        var upper = Globals[limb.Upper].Translation;
        var lower = Globals[limb.Lower].Translation;
        float length = Vector3.Distance(upper, lower) + Vector3.Distance(lower, Globals[limb.End].Translation);
        if (length > 1e-6f)
        {
            float factor = Math.Clamp(Vector3.Distance(upper, goal) / length, 1, 1 + extra);
            Pose[limb.Lower].Position *= factor;
            Pose[limb.End].Position *= factor;
            Refresh(limb.Lower);
        }
    }

    // The way a look's last joint looks now, in the skeleton's space.
    private Vector3 Facing(GazeJoints look) => Vector3.Normalize(Vector3.Transform(look.Forward, Turned[look.Chain[^1]]));

    /// <summary>
    /// Where the lower joint goes, and where the end can get to, for a limb whose end reaches for
    /// <paramref name="wrist"/>: as near as the bones' lengths let it, bent to the side it's on now.
    /// Null for a limb with no length, or a goal on the upper joint.
    /// </summary>
    private static (Vector3 Elbow, Vector3 Wrist)? Bend(Vector3 upper, Vector3 lower, Vector3 end, Vector3 wrist, Vector3? pole)
    {
        float upperLength = Vector3.Distance(upper, lower);
        float lowerLength = Vector3.Distance(lower, end);
        var toGoal = wrist - upper;
        float span = toGoal.Length();
        if (upperLength < 1e-6f || lowerLength < 1e-6f || span < 1e-6f)
        {
            return null;
        }

        var along = toGoal / span;
        span = Math.Clamp(span, MathF.Abs(upperLength - lowerLength), upperLength + lowerLength);

        // The bend keeps to the side the layers bend it: the lower joint's way out from the line
        // between the upper joint and the goal.
        var hint = (pole ?? lower) - upper;
        var bend = hint - (Vector3.Dot(hint, along) * along);
        if (bend.LengthSquared() < 1e-10f)
        {
            bend = Vector3.Cross(along, MathF.Abs(along.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
        }

        bend = Vector3.Normalize(bend);
        float cos = Math.Clamp(((upperLength * upperLength) + (span * span) - (lowerLength * lowerLength)) / (2f * upperLength * span), -1f, 1f);
        var elbow = upper + (upperLength * ((cos * along) + (MathF.Sqrt(1f - (cos * cos)) * bend)));
        return (elbow, upper + (span * along));
    }

    /// <summary>A rotation given outside a frame, such as the model's, as the same rotation inside it.</summary>
    public static Quaternion Within(Quaternion turn, Quaternion frame) => Quaternion.Inverse(frame) * turn * frame;

    /// <summary>Works out a joint and everything under it again, after it's turned.</summary>
    internal void Refresh(int joint)
    {
        Span<bool> under = Parents.Length <= 256 ? stackalloc bool[Parents.Length] : new bool[Parents.Length];
        under.Clear();
        under[joint] = true;
        Place(joint);
        for (int i = joint + 1; i < Parents.Length; i++)
        {
            if (Parents[i] >= 0 && under[Parents[i]])
            {
                under[i] = true;
                Place(i);
            }
        }
    }

    /// <summary>The shortest rotation that takes one direction to another.</summary>
    internal static Quaternion Between(Vector3 from, Vector3 to)
    {
        from = Vector3.Normalize(from);
        to = Vector3.Normalize(to);
        float dot = Vector3.Dot(from, to);
        var axis = Vector3.Cross(from, to);
        float sine = axis.Length();
        if (sine < 1e-7f && dot > 0)
        {
            return Quaternion.Identity;
        }

        if (sine < 1e-7f)
        {
            axis = Vector3.Cross(from, MathF.Abs(from.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
        }

        return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Atan2(sine, dot));
    }
}
