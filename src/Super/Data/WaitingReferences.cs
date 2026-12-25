namespace Super;

/// <summary>
/// The references of a game's content that have no catalog to point at yet. Files can load in any order, so each waits
/// here for the catalog it needs.
/// </summary>
internal sealed class WaitingReferences
{
    private List<ContentReference> _waiting = [];

    /// <summary>
    /// Reports references that point at nothing, among these and those that wait, and gives the ones that still have no
    /// catalog. They don't wait here before <see cref="Keep"/>, since what was read may yet be dropped.
    /// </summary>
    public List<ContentReference> Resolve(List<ContentReference> references, ICatalog[] known, List<string> problems)
    {
        var stillWaiting = new List<ContentReference>();
        foreach (var reference in _waiting.Concat(references))
        {
            var targets = known.Where(catalog => catalog.RecordType == reference.Target).ToArray();
            if (targets.Length == 0)
            {
                stillWaiting.Add(reference);
            }
            else if (!targets.Any(catalog => catalog.Has(reference.Id)))
            {
                problems.Add($"{reference.Place}: {reference.Field} points at {reference.Id}, but there is no {reference.Target.Name} called that");
            }
        }

        return stillWaiting;
    }

    /// <summary>Makes these the ones that wait.</summary>
    public void Keep(List<ContentReference> waiting) => _waiting = waiting;

    /// <summary>Fails if any still waits.</summary>
    public void Require(ContentMistakes mistakes)
    {
        if (_waiting.Count == 0)
        {
            return;
        }

        var problems = mistakes.Begin();
        problems.AddRange(_waiting.Select(reference =>
            $"{reference.Place}: {reference.Field} points at {reference.Id}, but no {reference.Target.Name} was loaded"));
        _waiting = [];
        mistakes.End(problems);
    }
}
