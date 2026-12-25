namespace Super;

/// <summary>
/// A rule of the game's own about one type of record, such as that every tool must weigh something. Give it to
/// <see cref="Catalog{T}.AddRule"/>, and <c>--check-content</c> tries it on every record there. A rule that needs
/// other records takes their <see cref="Catalog{T}"/> in its constructor.
/// </summary>
public interface IContentRule<in T>
    where T : notnull
{
    /// <summary>Adds what's wrong with the record to <paramref name="problems"/>, or nothing when it follows the rule.</summary>
    void Check(T record, RecordProblems problems);
}
