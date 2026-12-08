using Rendition.Vulkan;

namespace Rendition;

/// <summary>Which of the draws picked for a shadow map cast into it, going by their materials.</summary>
internal static class ShadowCasters
{
    /// <summary>
    /// Moves the draws whose material has none of the flags in <paramref name="optOut"/> to the front, in order, and
    /// returns how many there are.
    /// </summary>
    public static int Keep(Span<DrawItem> selected, MaterialTable materials, MaterialFlags optOut)
    {
        int kept = 0;
        for (int i = 0; i < selected.Length; i++)
        {
            if ((materials[selected[i].Material].Flags & optOut) != 0)
            {
                continue;
            }

            // Until a draw is dropped every draw is already where it belongs.
            if (kept != i)
            {
                selected[kept] = selected[i];
            }

            kept++;
        }

        return kept;
    }
}
