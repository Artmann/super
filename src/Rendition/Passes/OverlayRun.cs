namespace Rendition.Passes;

/// <summary>
/// Quads in a row that one draw can show where a draw binds a single image, as in the browser: from
/// <see cref="First"/>, <see cref="Count"/> of them, all showing the texture at <see cref="Slot"/> of the table or
/// only the atlas, where <see cref="Slot"/> is -1.
/// </summary>
internal readonly record struct OverlayRun(int First, int Count, int Slot)
{
    /// <summary>
    /// Splits <paramref name="quads"/> into <paramref name="runs"/>, keeping their order, starting a run only where a
    /// quad shows an image other than the one the run already shows. Quads that read only the atlas join any run.
    /// </summary>
    public static void Split(ReadOnlySpan<OverlayQuad> quads, List<OverlayRun> runs)
    {
        runs.Clear();
        int first = 0;
        int slot = -1;
        for (int i = 0; i < quads.Length; i++)
        {
            int wanted = quads[i].TextureIndex - 1;
            if (wanted < 0 || wanted == slot)
            {
                continue;
            }

            if (slot >= 0)
            {
                runs.Add(new OverlayRun(first, i - first, slot));
                first = i;
            }

            slot = wanted;
        }

        if (quads.Length > first)
        {
            runs.Add(new OverlayRun(first, quads.Length - first, slot));
        }
    }
}
