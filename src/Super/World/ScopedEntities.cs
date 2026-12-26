namespace Super;

/// <summary>Clears away the entities a game scoped to a state with <see cref="ScopedTo{TState}"/> when it leaves it.</summary>
internal static class ScopedEntities
{
    /// <summary>
    /// Destroys every entity scoped to this state. The walk counts as a query, so the destroys wait for it to end
    /// and no row moves while it's being read.
    /// </summary>
    public static void DestroyScopedTo<TState>(World world, TState state)
        where TState : struct, Enum
    {
        var same = EqualityComparer<TState>.Default;
        string name = state.ToString();
        Destroy<ScopedTo<TState>>(world, scope => same.Equals(scope.State, state));
        Destroy<ScopedTo>(world, scope => scope.State == name);
    }

    private static void Destroy<TScope>(World world, Func<TScope, bool> isExited)
        where TScope : struct
    {
        var archetypes = world.Archetypes;
        int scopedType = archetypes.TypeIdOrMissing<TScope>();
        if (scopedType < 0)
        {
            return;
        }

        var mask = default(ComponentMask).With(scopedType);
        int index = -1;
        world.BeginIteration();
        try
        {
            while (archetypes.NextMatching(ref index, mask) is { } archetype)
            {
                var scopes = archetype.Column<TScope>(scopedType).Values;
                for (int i = 0; i < archetype.Count; i++)
                {
                    if (isExited(scopes[i]))
                    {
                        world.Destroy(archetype.Entities[i]);
                    }
                }
            }
        }
        finally
        {
            world.EndIteration();
        }
    }
}
