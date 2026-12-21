using System.Runtime.CompilerServices;
using Rendition;

namespace Super;

/// <summary>
/// Gives each simulated emitter, and each emitter its particles start in when they hit or die, its sprite's slot on the
/// GPU in place of the texture it names in the content. The program with the slots in is kept, so a frame that draws the
/// same emitters makes nothing new, and the renderer, which knows a pool by its program, keeps the pool's particles.
/// </summary>
internal sealed class SimulatedSprites
{
    private readonly ConditionalWeakTable<ParticleProgram, ParticleProgram> _kept = [];

    // The programs this made, which already hold slots, for a list a frame draws more than once.
    private readonly ConditionalWeakTable<ParticleProgram, object> _made = [];

    /// <summary>The program as the GPU draws it: the same program when nothing in it changed since it was last asked for.</summary>
    public ParticleProgram Resolve(ParticleProgram program, UploadedItems items, Content content)
    {
        if (_made.TryGetValue(program, out _))
        {
            return program;
        }

        int slot = SlotOf(program.Settings.Sprite, items, content);
        bool same = _kept.TryGetValue(program, out var kept) && kept.Settings.Sprite.Texture == slot;
        var children = new (ParticleProgram Program, int PerEvent, ParticleEvent On)[program.Children.Length];
        for (int i = 0; i < children.Length; i++)
        {
            var (child, perEvent, on) = program.Children[i];
            children[i] = (Resolve(child, items, content), perEvent, on);
            same = same && kept!.Children[i].Program == children[i].Program;
        }

        if (same)
        {
            return kept!;
        }

        var resolved = new ParticleProgram
        {
            Spawn = program.Spawn,
            Update = program.Update,
            Write = program.Write,
            Tables = program.Tables,
            Duration = program.Duration,
            Settings = program.Settings with { Sprite = program.Settings.Sprite with { Texture = slot } },
            Children = children,
        };
        _kept.AddOrUpdate(program, resolved);
        _made.AddOrUpdate(resolved, resolved);
        return resolved;
    }

    // The texture's slot plus one, as the GPU reads it, or zero for the default soft puff.
    private static int SlotOf(in ParticleSpriteSettings sprite, UploadedItems items, Content content) =>
        sprite.Texture == 0 ? 0 : items.Require<TextureOnGpu>(sprite.Texture - 1, sprite.Generation, content).Handle.Index + 1;
}
