namespace Super;

/// <summary>
/// One copy of a scene file in the world: which entity each of its paths became. It's how an entity is found by its
/// name in the file, and how the copy follows the file when that's saved again.
/// </summary>
/// <param name="name">The scene's name.</param>
/// <param name="plan">The scene as it was when the copy was last built or changed.</param>
/// <param name="made">The entity of each place in the plan. One the game has destroyed is still here, no longer alive.</param>
/// <param name="under">The entity that holds a placed copy with more than one entity at its top, or null.</param>
/// <param name="at">Where a placed copy with one entity at its top was put, or null for where the file has it.</param>
/// <param name="placed">Whether code placed it, and it isn't the scene the game went to.</param>
internal sealed class SceneCopy(string name, ScenePlan plan, Entity[] made, Entity? under, Transform? at, bool placed)
{
    public string Name { get; } = name;

    /// <summary>Whether code placed it, and it isn't the scene the game went to.</summary>
    public bool Placed { get; } = placed;

    public ScenePlan Plan { get; set; } = plan;

    public Entity[] Made { get; set; } = made;

    public Entity? Under { get; } = under;

    public Transform? At { get; } = at;

    /// <summary>Every copy there is in a world: the scene the game went to, and those that code placed.</summary>
    public static IEnumerable<SceneCopy> AllIn(World world, Scene? open)
    {
        if (open?.Opened is { } opened)
        {
            yield return opened;
        }

        // Looked up without making the type known to a world that never had one.
        int placed = world.Archetypes.TypeIdOrMissing<PlacedCopy>();
        int index = -1;
        while (placed >= 0 && world.Archetypes.NextMatching(ref index, default(ComponentMask).With(placed)) is { } archetype)
        {
            for (int row = 0; row < archetype.Count; row++)
            {
                yield return archetype.Column<PlacedCopy>(placed).Values[row].Copy;
            }
        }
    }

    /// <summary>Whether code placed it with one entity at its top, which paths then count from.</summary>
    private bool CountsFromTop => Placed && Under is null;

    /// <summary>
    /// The entity at a path, or null when the scene has none there or it's no longer alive. In a copy that code placed,
    /// the path counts from the entity the copy is known by, which the empty path names.
    /// </summary>
    public Entity? Find(World world, string path)
    {
        int place = Plan.Find(PathInPlan(Plan, path));
        return place >= 0 && world.IsAlive(Made[place]) ? Made[place] : null;
    }

    /// <summary>
    /// What an entity of a plan is known by across two versions of the file. It's its path, but for a copy placed by
    /// code with one entity at its top: that entity stays the same one whatever the file calls it.
    /// </summary>
    public string KeyOf(ScenePlan plan, PlannedEntity entity)
    {
        if (!IsOneTop(plan))
        {
            return entity.Path;
        }

        string top = plan.Entities[0].Path;
        return entity.Path.Length > top.Length ? entity.Path[(top.Length + 1)..] : string.Empty;
    }

    /// <summary>Whether a new version of the file still has the shape the copy was placed with.</summary>
    public bool Fits(ScenePlan plan) => Under is null ? !CountsFromTop || plan.Tops == 1 : plan.Tops != 1;

    private bool IsOneTop(ScenePlan plan) => CountsFromTop && plan.Tops == 1;

    private string PathInPlan(ScenePlan plan, string path)
    {
        if (!IsOneTop(plan))
        {
            return path;
        }

        return ScenePath.Join(plan.Entities[0].Path, path).TrimEnd(ScenePath.Between);
    }
}

/// <summary>Marks the entity a copy of a scene file is known by, when code placed it.</summary>
internal readonly record struct PlacedCopy(SceneCopy Copy);
