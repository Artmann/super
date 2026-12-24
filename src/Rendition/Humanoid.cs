using System.Text.RegularExpressions;

namespace Rendition;

/// <summary>
/// A bone of a human body. Every humanoid rig has the same ones, whatever its joints are called, which is what lets a
/// clip made for one rig play on another.
/// </summary>
public enum HumanBone
{
    Hips,
    Spine,
    Chest,
    UpperChest,
    Neck,
    Head,
    LeftShoulder,
    LeftUpperArm,
    LeftLowerArm,
    LeftHand,
    RightShoulder,
    RightUpperArm,
    RightLowerArm,
    RightHand,
    LeftUpperLeg,
    LeftLowerLeg,
    LeftFoot,
    LeftToes,
    RightUpperLeg,
    RightLowerLeg,
    RightFoot,
    RightToes,
    LeftThumb1,
    LeftThumb2,
    LeftThumb3,
    LeftIndex1,
    LeftIndex2,
    LeftIndex3,
    LeftMiddle1,
    LeftMiddle2,
    LeftMiddle3,
    LeftRing1,
    LeftRing2,
    LeftRing3,
    LeftLittle1,
    LeftLittle2,
    LeftLittle3,
    RightThumb1,
    RightThumb2,
    RightThumb3,
    RightIndex1,
    RightIndex2,
    RightIndex3,
    RightMiddle1,
    RightMiddle2,
    RightMiddle3,
    RightRing1,
    RightRing2,
    RightRing3,
    RightLittle1,
    RightLittle2,
    RightLittle3,
}

/// <summary>A <see cref="HumanBone"/>'s twin on the other side of the body.</summary>
public static class HumanBoneSides
{
    /// <summary>The bone on the other side of the body, or the bone itself when it is in the middle.</summary>
    public static HumanBone Mirror(this HumanBone bone) => bone switch
    {
        >= HumanBone.LeftShoulder and <= HumanBone.LeftHand => bone + (HumanBone.RightShoulder - HumanBone.LeftShoulder),
        >= HumanBone.RightShoulder and <= HumanBone.RightHand => bone - (HumanBone.RightShoulder - HumanBone.LeftShoulder),
        >= HumanBone.LeftUpperLeg and <= HumanBone.LeftToes => bone + (HumanBone.RightUpperLeg - HumanBone.LeftUpperLeg),
        >= HumanBone.RightUpperLeg and <= HumanBone.RightToes => bone - (HumanBone.RightUpperLeg - HumanBone.LeftUpperLeg),
        >= HumanBone.LeftThumb1 and <= HumanBone.LeftLittle3 => bone + (HumanBone.RightThumb1 - HumanBone.LeftThumb1),
        >= HumanBone.RightThumb1 and <= HumanBone.RightLittle3 => bone - (HumanBone.RightThumb1 - HumanBone.LeftThumb1),
        _ => bone,
    };
}

/// <summary>
/// Which joint of a skeleton is each <see cref="HumanBone"/>. <see cref="Find"/> works it out from the joints' names,
/// for the usual ways of naming them (see <see cref="HumanBoneNames"/>). The spine is whatever hangs between the hips
/// and the neck, so its joints can be called anything.
/// </summary>
public sealed partial class HumanoidBones
{
    /// <summary>The bones a skeleton needs to be a humanoid: the hips, a spine, the head, and each arm and leg.</summary>
    public static IReadOnlyList<HumanBone> Required { get; } =
    [
        HumanBone.Hips, HumanBone.Spine, HumanBone.Head,
        HumanBone.LeftUpperArm, HumanBone.LeftLowerArm, HumanBone.LeftHand,
        HumanBone.RightUpperArm, HumanBone.RightLowerArm, HumanBone.RightHand,
        HumanBone.LeftUpperLeg, HumanBone.LeftLowerLeg, HumanBone.LeftFoot,
        HumanBone.RightUpperLeg, HumanBone.RightLowerLeg, HumanBone.RightFoot,
    ];

    private static readonly HumanBone[] Spines = [HumanBone.Spine, HumanBone.Chest, HumanBone.UpperChest];

    private readonly int[] _joints;

    private HumanoidBones(int[] joints)
    {
        _joints = joints;
    }

    /// <summary>Each bone's joint in <see cref="HumanBone"/>'s order, or -1, as a cooked file keeps them.</summary>
    internal ReadOnlySpan<int> Joints => _joints;

    /// <summary>The bones from <see cref="Joints"/>.</summary>
    internal static HumanoidBones Of(int[] joints) => joints.Length == Enum.GetValues<HumanBone>().Length
        ? new HumanoidBones(joints)
        : throw new InvalidDataException($"The skeleton keeps {joints.Length} human bones, not {Enum.GetValues<HumanBone>().Length}. Cook it again.");

    /// <summary>The joint that is the bone, or -1 when the skeleton has none.</summary>
    public int this[HumanBone bone] => _joints[(int)bone];

    /// <summary>The <see cref="Required"/> bones the skeleton lacks. A humanoid lacks none.</summary>
    public IReadOnlyList<HumanBone> Missing => Required.Where(bone => _joints[(int)bone] < 0).ToArray();

    /// <summary>Every bone the skeleton has, with its joint.</summary>
    public IEnumerable<(HumanBone Bone, int Joint)> Found =>
        Enum.GetValues<HumanBone>().Where(bone => _joints[(int)bone] >= 0).Select(bone => (bone, _joints[(int)bone]));

    /// <summary>
    /// Finds each bone's joint. When several joints fit a bone, the one nearest the root is it, so a wrist that holds a
    /// hand joint is the hand. <paramref name="chosen"/> names joints, or -1 for none, for bones whose joints aren't
    /// found by name or are found wrongly.
    /// </summary>
    /// <param name="parents">Each joint's parent, or -1, parents before their children.</param>
    public static HumanoidBones Find(IReadOnlyList<string> names, IReadOnlyList<int> parents, IReadOnlyDictionary<HumanBone, int>? chosen = null)
    {
        var joints = new int[Enum.GetValues<HumanBone>().Length];
        Array.Fill(joints, -1);
        var depths = Depths(parents);
        for (int joint = 0; joint < names.Count; joint++)
        {
            if (HumanBoneNames.Recognise(names[joint]) is { } bone && (joints[(int)bone] < 0 || depths[joint] < depths[joints[(int)bone]]))
            {
                joints[(int)bone] = joint;
            }
        }

        if (joints[(int)HumanBone.Hips] < 0)
        {
            FindRigifySpine(names, joints);
        }

        foreach (var (bone, joint) in chosen ?? new Dictionary<HumanBone, int>())
        {
            joints[(int)bone] = joint;
        }

        FindSpine(joints, parents, chosen);
        return new HumanoidBones(joints);
    }

    /// <summary>
    /// The spine is the joints between the hips and the neck, or the head without one: the first is the spine, the
    /// last the upper chest when there are three or more, and the chest one between, so a spine of any length and
    /// with any names fits. Bones chosen by name are left alone.
    /// </summary>
    private static void FindSpine(int[] joints, IReadOnlyList<int> parents, IReadOnlyDictionary<HumanBone, int>? chosen)
    {
        int hips = joints[(int)HumanBone.Hips];
        int top = joints[(int)HumanBone.Neck] >= 0 ? joints[(int)HumanBone.Neck] : joints[(int)HumanBone.Head];
        if (hips < 0 || top < 0 || Between(parents, hips, top) is not { } chain)
        {
            return;
        }

        int[] picks = SpinePicks(chain);
        for (int i = 0; i < picks.Length; i++)
        {
            if (chosen?.ContainsKey(Spines[i]) != true)
            {
                joints[(int)Spines[i]] = picks[i];
            }
        }
    }

    /// <summary>The joints of a spine chain that are the spine, the chest and the upper chest, as many as it has.</summary>
    private static int[] SpinePicks(List<int> chain) => chain.Count switch
    {
        0 => [],
        1 => [chain[0]],
        2 => [chain[0], chain[1]],
        _ => [chain[0], chain[(chain.Count - 1) / 2], chain[^1]],
    };

    /// <summary>The joints between an ancestor and a joint under it, from the top of the ancestor down, or null when it isn't under it.</summary>
    private static List<int>? Between(IReadOnlyList<int> parents, int ancestor, int joint)
    {
        var chain = new List<int>();
        for (int above = parents[joint]; above != ancestor; above = parents[above])
        {
            if (above < 0)
            {
                return null;
            }

            chain.Insert(0, above);
        }

        return chain;
    }

    /// <summary>
    /// Blender's human metarig, and the Rigify rig made from it, call the hips <c>spine</c>, then number the rest up
    /// to the head: <c>spine.004</c> is the neck and <c>spine.006</c> the head.
    /// </summary>
    private static void FindRigifySpine(IReadOnlyList<string> names, int[] joints)
    {
        for (int joint = 0; joint < names.Count; joint++)
        {
            var match = RigifySpine().Match(HumanBoneNames.Bare(names[joint]));
            HumanBone? bone = !match.Success ? null : match.Groups[1].Value switch
            {
                "" => HumanBone.Hips,
                "004" => HumanBone.Neck,
                "006" => HumanBone.Head,
                _ => null,
            };
            if (bone is { } found && joints[(int)found] < 0)
            {
                joints[(int)found] = joint;
            }
        }
    }

    private static int[] Depths(IReadOnlyList<int> parents)
    {
        var depths = new int[parents.Count];
        for (int joint = 0; joint < parents.Count; joint++)
        {
            depths[joint] = parents[joint] >= 0 ? depths[parents[joint]] + 1 : 0;
        }

        return depths;
    }

    [GeneratedRegex(@"^spine(?:\.(\d{3}))?$", RegexOptions.IgnoreCase)]
    private static partial Regex RigifySpine();
}

/// <summary>
/// The bone a joint's name says it is, in the usual ways of naming them: Mixamo's with any prefix, Unreal's,
/// Blender's and Rigify's, VRM's, 3ds Max Biped's and Unity's.
/// </summary>
public static partial class HumanBoneNames
{
    private static readonly Dictionary<string, HumanBone> Middle = new(StringComparer.Ordinal)
    {
        ["hips"] = HumanBone.Hips, ["hip"] = HumanBone.Hips, ["pelvis"] = HumanBone.Hips,
        ["neck"] = HumanBone.Neck, ["neck01"] = HumanBone.Neck, ["neck1"] = HumanBone.Neck,
        ["head"] = HumanBone.Head,
    };

    // Each is the left bone; the right one follows it in the same place among the right side's bones.
    private static readonly Dictionary<string, HumanBone> Sided = new(StringComparer.Ordinal)
    {
        ["shoulder"] = HumanBone.LeftShoulder, ["clavicle"] = HumanBone.LeftShoulder, ["collar"] = HumanBone.LeftShoulder,
        ["upperarm"] = HumanBone.LeftUpperArm, ["arm"] = HumanBone.LeftUpperArm, ["uparm"] = HumanBone.LeftUpperArm,
        ["lowerarm"] = HumanBone.LeftLowerArm, ["forearm"] = HumanBone.LeftLowerArm,
        ["hand"] = HumanBone.LeftHand, ["wrist"] = HumanBone.LeftHand,
        ["upperleg"] = HumanBone.LeftUpperLeg, ["upleg"] = HumanBone.LeftUpperLeg, ["thigh"] = HumanBone.LeftUpperLeg,
        ["lowerleg"] = HumanBone.LeftLowerLeg, ["leg"] = HumanBone.LeftLowerLeg, ["calf"] = HumanBone.LeftLowerLeg,
        ["shin"] = HumanBone.LeftLowerLeg, ["knee"] = HumanBone.LeftLowerLeg,
        ["foot"] = HumanBone.LeftFoot, ["ankle"] = HumanBone.LeftFoot,
        ["toes"] = HumanBone.LeftToes, ["toe"] = HumanBone.LeftToes, ["toebase"] = HumanBone.LeftToes,
        ["ball"] = HumanBone.LeftToes, ["toe0"] = HumanBone.LeftToes,
    };

    private static readonly string[][] Fingers =
    [
        ["thumb"], ["index"], ["middle"], ["ring"], ["little", "pinky"],
    ];

    private static readonly string[][] Segments =
    [
        ["1", "01", "proximal", "p"], ["2", "02", "intermediate", "medial", "i"], ["3", "03", "distal", "d"],
    ];

    /// <summary>The bone a joint's name says it is, or null.</summary>
    public static HumanBone? Recognise(string name)
    {
        var words = Words(name);
        bool left = words.Remove("l") | words.Remove("left");
        bool right = words.Remove("r") | words.Remove("right");
        words.Remove("c");
        string key = string.Concat(words);
        if (left == right)
        {
            return !left && Middle.TryGetValue(key, out var middle) ? middle : null;
        }

        HumanBone? bone = Sided.TryGetValue(key, out var limb) ? limb : Finger(key);
        return bone is { } found && right ? found.Mirror() : bone;
    }

    /// <summary>A name after its last colon, without Rigify's <c>DEF-</c>, VRM's <c>J_Bip_</c>, Biped's <c>Bip01</c> or Mixamo's <c>mixamorig_</c>.</summary>
    internal static string Bare(string name) => Prefix().Replace(name[(name.LastIndexOf(':') + 1)..], "");

    /// <summary>
    /// The lower-case words of a name, without its prefix. Words split at spaces, dots, dashes and underscores, and
    /// where a capital follows a small letter or a digit.
    /// </summary>
    private static List<string> Words(string name)
    {
        return Breaks().Split(Bare(name)).Where(word => word.Length > 0).Select(word => word.ToLowerInvariant()).ToList();
    }

    /// <summary>
    /// The left finger bone a name says, such as Mixamo's <c>HandIndex1</c>, Unreal's <c>index_01</c>, Rigify's
    /// <c>f_index.01</c>, Unity's <c>Index Proximal</c> or Biped's <c>Finger1</c> and <c>Finger11</c>.
    /// </summary>
    private static HumanBone? Finger(string key)
    {
        key = key.StartsWith("hand", StringComparison.Ordinal) ? key[4..] : key;
        if (BipedFinger().Match(key) is { Success: true } biped)
        {
            int segment = biped.Groups[2].Success ? biped.Groups[2].Value[0] - '0' : 0;
            return FingerBone(biped.Groups[1].Value[0] - '0', segment);
        }

        for (int finger = 0; finger < Fingers.Length; finger++)
        {
            if (After(key, Fingers[finger]) is { } rest)
            {
                int segment = Array.FindIndex(Segments, names => names.Contains(rest));
                return segment >= 0 ? FingerBone(finger, segment) : null;
            }
        }

        return null;
    }

    /// <summary>What follows the first of a finger's words the key starts with, alone or after Rigify's <c>f</c>, or null.</summary>
    private static string? After(string key, string[] words)
    {
        foreach (string word in words)
        {
            if (key.StartsWith(word, StringComparison.Ordinal))
            {
                return key[word.Length..];
            }

            if (key.StartsWith("f" + word, StringComparison.Ordinal))
            {
                return key[(word.Length + 1)..];
            }
        }

        return null;
    }

    private static HumanBone FingerBone(int finger, int segment) => HumanBone.LeftThumb1 + finger * 3 + segment;

    [GeneratedRegex(@"^(?:def-|j_bip_|j_adj_|bip0*1(?:[ _]|$)|mixamorig\d*_)", RegexOptions.IgnoreCase)]
    private static partial Regex Prefix();

    [GeneratedRegex(@"[\s_.\-]+|(?<=[a-z0-9])(?=[A-Z])")]
    private static partial Regex Breaks();

    // Biped numbers the fingers from the thumb, 0 to 4, and their segments past the first 1 and 2: Finger0, Finger01, Finger02.
    [GeneratedRegex(@"^finger([0-4])([12])?$")]
    private static partial Regex BipedFinger();
}
