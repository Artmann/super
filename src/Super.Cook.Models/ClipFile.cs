using System.Numerics;
using Rendition;
using Silk.NET.Assimp;

namespace Super.Cook.Models;

using Scene = Silk.NET.Assimp.Scene;

/// <summary>
/// A file of clips, from another file than the model, read with its own skeleton: every node of its scene, parents
/// first, with its rest pose, and which of them its clips move.
/// </summary>
internal sealed unsafe class ClipFile
{
    private ClipFile(Scene* scene, string name, IReadOnlyDictionary<string, string?> humanoid)
    {
        Name = name;
        var nodes = new SceneNodes(scene);
        var names = new string[nodes.Count];
        Parents = new int[nodes.Count];
        Rest = new JointPose[nodes.Count];
        for (int i = 0; i < nodes.Count; i++)
        {
            var (node, parent, global, _) = nodes[i];
            names[i] = node;
            Parents[i] = parent;
            var local = parent >= 0 && Matrix4x4.Invert(nodes[parent].Global, out var inverseParent) ? global * inverseParent : global;
            Rest[i] = JointPose.FromMatrix(local);
        }

        Joints = new JointNames(names);
        Bones = HumanoidSettings.Find(Joints, Parents, humanoid, name);
        Moved = new bool[names.Length];
        for (uint a = 0; a < scene->MNumAnimations; a++)
        {
            var animation = scene->MAnimations[a];
            for (uint c = 0; c < animation->MNumChannels; c++)
            {
                if (Joints.Of(animation->MChannels[c]->MNodeName.AsString) is { } node)
                {
                    Moved[node] = true;
                }
            }
        }
    }

    /// <summary>The file's name, as the settings give it.</summary>
    public string Name { get; }

    public JointNames Joints { get; }

    public int[] Parents { get; }

    public JointPose[] Rest { get; }

    public HumanoidBones Bones { get; }

    /// <summary>Whether any clip of the file moves each node.</summary>
    public bool[] Moved { get; }

    /// <param name="humanoid">The settings' joints for human bones that aren't found by their names.</param>
    public static ClipFile Read(Scene* scene, string name, IReadOnlyDictionary<string, string?> humanoid) => new(scene, name, humanoid);

    /// <summary>Every node's pose in every frame of a clip, at <see cref="ClipSampler.FrameRate"/>, or null when it moves no node.</summary>
    public JointPose[]? Frames(Animation* animation) =>
        ClipSampler.Channels(animation, Joints) is { } channels ? ClipSampler.Frames(animation, channels, Rest) : null;

    /// <summary>The skeleton to retarget from, or null when the file's isn't a humanoid.</summary>
    public RetargetSkeleton? Humanoid() => Bones.Missing.Count == 0 ? new RetargetSkeleton(Parents, Rest, Bones) : null;

    /// <summary>
    /// Whether every node the file's clips move is a joint of a rig by name, and every node with a joint's name has
    /// the joint's bone: the same offset from its parent and the same scale. Rest turns aren't compared, as a file of
    /// clips often rests in its first frame, and neither is the offset of the topmost joint the clips move, such as the
    /// hips, which says where the body stands rather than how long a bone is. <paramref name="shares"/> says whether its
    /// clips move any joint of the rig by name.
    /// </summary>
    /// <param name="rest">Each of the rig's joints at rest.</param>
    public bool SameRig(JointNames joints, JointPose[] rest, out bool shares)
    {
        bool all = true;
        shares = false;
        for (int node = 0; node < Rest.Length; node++)
        {
            int? joint = joints.Of(Joints.Names[node]);
            shares |= joint is not null && Moved[node];
            int parent = Parents[node];
            bool root = Moved[node] && (parent < 0 || !Moved[parent]);
            all &= joint is { } found ? SameBone(Rest[node], rest[found], root) : !Moved[node];
        }

        return all;
    }

    private static bool SameBone(in JointPose a, in JointPose b, bool root)
    {
        float reach = MathF.Max(a.Position.Length(), b.Position.Length());
        return (root || Vector3.Distance(a.Position, b.Position) <= reach * 1e-3f + 1e-5f)
            && Vector3.Distance(a.Scale, b.Scale) <= 1e-3f;
    }
}

/// <summary>Finds a skeleton's human bones, with the joints a settings file's <c>humanoid</c> names for some of them.</summary>
internal static class HumanoidSettings
{
    /// <param name="settings">Human bones, such as <c>LeftUpperLeg</c>, and the joint each is, or null for none.</param>
    /// <param name="what">The model or file the skeleton is from, to say in an error.</param>
    /// <exception cref="InvalidDataException">The settings name a bone or a joint there isn't.</exception>
    public static HumanoidBones Find(JointNames joints, int[] parents, IReadOnlyDictionary<string, string?> settings, string what)
    {
        var chosen = new Dictionary<HumanBone, int>();
        foreach (var (key, joint) in settings)
        {
            if (Enum.GetNames<HumanBone>().FirstOrDefault(name => name.Equals(key, StringComparison.OrdinalIgnoreCase)) is not { } name)
            {
                throw new InvalidDataException($"\"{key}\" in the humanoid settings of {what} isn't a human bone. The bones are {string.Join(", ", Enum.GetNames<HumanBone>())}.");
            }

            var bone = Enum.Parse<HumanBone>(name);

            chosen[bone] = string.IsNullOrEmpty(joint)
                ? -1
                : joints.Of(joint) ?? throw new InvalidDataException($"The humanoid settings of {what} make {bone} the joint \"{joint}\", but there's no joint called that.");
        }

        return HumanoidBones.Find(joints.Names, parents, chosen);
    }

    /// <summary>
    /// Says which bones a skeleton lacks and which it has, for an error: "it has no LeftFoot or RightFoot; it has Hips
    /// (pelvis), ...".
    /// </summary>
    public static string Describe(HumanoidBones bones, IReadOnlyList<string> names)
    {
        var missing = bones.Missing;
        string lacks = missing.Count == 1 ? $"{missing[0]}" : $"{string.Join(", ", missing.Take(missing.Count - 1))} or {missing[^1]}";
        var found = bones.Found.Select(pair => $"{pair.Bone} ({names[pair.Joint]})").ToArray();
        return found.Length == 0
            ? $"it has no {lacks}, and no joint is named like a human bone"
            : $"it has no {lacks}. It has {string.Join(", ", found)}";
    }
}
