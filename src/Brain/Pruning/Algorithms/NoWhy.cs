namespace Brain.Pruning;

/// <summary>
/// Every node of the scope without a why, ideas included. Information must say why it is true, so it comes first; an
/// idea needs no why, but one without it may be a fact in disguise. Within each, the oldest comes first: it had the
/// longest to go stale.
/// </summary>
internal sealed class NoWhy : IAlgorithm
{
    public const string Information = "It has no why.";
    public const string Idea = "An idea without a why, which may be a fact in disguise.";

    public string Name => "no why";

    public IEnumerable<Pick> Find(IReadOnlyList<Node> nodes)
    {
        var without = nodes
            .Where(node => string.IsNullOrWhiteSpace(node.Why))
            .OrderBy(node => node.Born ?? DateOnly.MaxValue)
            .ThenBy(node => node.Slug, StringComparer.Ordinal)
            .ToList();
        var information = without.Where(node => !IsIdea(node)).Select(node => new Pick(node, Information));
        var ideas = without.Where(IsIdea).Select(node => new Pick(node, Idea));
        return [.. information, .. ideas];
    }

    private static bool IsIdea(Node node) => string.Equals(node.Field(FieldNames.Kind), Kinds.Idea, StringComparison.Ordinal);
}
