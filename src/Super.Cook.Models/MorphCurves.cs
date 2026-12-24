using Silk.NET.Assimp;

namespace Super.Cook.Models;

using Scene = Silk.NET.Assimp.Scene;

/// <summary>
/// Reads the names of a mesh's morph targets, and samples the weights an Assimp animation gives them, a frame at a time as
/// <see cref="ClipSampler"/> does joints.
/// </summary>
internal static unsafe class MorphCurves
{
    /// <summary>
    /// Each frame's weight for each of <paramref name="targets"/>, the model's, or null when the animation moves none of
    /// them. The animation's own targets, which it finds by the meshes of <paramref name="scene"/>, the file it's from,
    /// are matched to the model's by name. A target it doesn't move is not a number.
    /// </summary>
    public static float[]? Read(Scene* scene, Animation* animation, string[] targets)
    {
        if (targets.Length == 0 || animation->MNumMorphMeshChannels == 0)
        {
            return null;
        }

        var times = ClipSampler.Times(animation);
        var weights = new float[times.Length * targets.Length];
        var claimed = new bool[targets.Length];
        for (uint c = 0; c < animation->MNumMorphMeshChannels; c++)
        {
            var channel = animation->MMorphMeshChannels[c];
            int[] numbers = Numbers(scene, channel->MName.AsString, targets);
            Claim(numbers, claimed);
            for (int frame = 0; frame < times.Length; frame++)
            {
                Sample(channel, times[frame], numbers, weights.AsSpan(frame * targets.Length, targets.Length));
            }
        }

        for (int i = 0; i < weights.Length; i++)
        {
            weights[i] = claimed[i % targets.Length] ? weights[i] : float.NaN;
        }

        return claimed.Contains(true) ? weights : null;
    }

    /// <summary>The names of a mesh's targets, numbered from 0 for those the file gives none.</summary>
    public static string[] TargetNames(Mesh* mesh)
    {
        var names = new string[mesh->MNumAnimMeshes];
        for (int t = 0; t < names.Length; t++)
        {
            names[t] = mesh->MAnimMeshes[t]->MName.AsString is { Length: > 0 } name ? Undoubled(name) : $"target{t}";
        }

        return names;
    }

    // Assimp names an FBX file's target after its channel and its shape, which most tools name the same: "smile.smile".
    private static string Undoubled(string name)
    {
        int dot = name.LastIndexOf('.');
        return dot > 0 && name[..dot].EndsWith(name[(dot + 1)..], StringComparison.Ordinal) ? name[..dot] : name;
    }

    // The model's number for each target of the meshes a channel moves, or -1 for one the model hasn't got. A channel is
    // named after the node that holds the meshes, or in an FBX file after its node, a star and a number.
    private static int[] Numbers(Scene* scene, string channel, string[] targets)
    {
        var node = Find(scene->MRootNode, channel);
        int star = channel.LastIndexOf('*');
        if (node == null && star > 0)
        {
            node = Find(scene->MRootNode, channel[..star]);
        }

        for (uint m = 0; node != null && m < node->MNumMeshes; m++)
        {
            string[] names = TargetNames(scene->MMeshes[node->MMeshes[m]]);
            if (names.Length > 0)
            {
                return [.. names.Select(name => Array.IndexOf(targets, name))];
            }
        }

        return [];
    }

    // Leaves out the targets an earlier channel moves, such as a smile that the face's and the teeth's meshes both have.
    private static void Claim(int[] numbers, bool[] claimed)
    {
        for (int i = 0; i < numbers.Length; i++)
        {
            if (numbers[i] >= 0 && claimed[numbers[i]])
            {
                numbers[i] = -1;
            }
            else if (numbers[i] >= 0)
            {
                claimed[numbers[i]] = true;
            }
        }
    }

    private static Node* Find(Node* node, string name)
    {
        if (node->MName.AsString == name)
        {
            return node;
        }

        for (uint i = 0; i < node->MNumChildren; i++)
        {
            var found = Find(node->MChildren[i], name);
            if (found != null)
            {
                return found;
            }
        }

        return null;
    }

    private static void Sample(MeshMorphAnim* channel, double ticks, int[] numbers, Span<float> weights)
    {
        uint count = channel->MNumKeys;
        if (count == 0)
        {
            return;
        }

        uint next = 0;
        while (next < count && channel->MKeys[next].MTime <= ticks)
        {
            next++;
        }

        var after = channel->MKeys[Math.Min(next, count - 1)];
        var before = channel->MKeys[next == 0 ? 0 : next - 1];
        float share = ClipSampler.Share(before.MTime, after.MTime, ticks);
        Add(before, 1f - share, numbers, weights);
        Add(after, share, numbers, weights);
    }

    // Adds a key's weights, times a share. A key lists the targets it gives a weight, and leaves the rest at 0.
    private static void Add(in MeshMorphKey key, float share, int[] numbers, Span<float> weights)
    {
        for (uint i = 0; i < key.MNumValuesAndWeights; i++)
        {
            if (key.MValues[i] < numbers.Length && numbers[key.MValues[i]] is >= 0 and var number)
            {
                weights[number] += share * (float)key.MWeights[i];
            }
        }
    }
}
