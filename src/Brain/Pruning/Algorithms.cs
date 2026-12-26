namespace Brain.Pruning;

/// <summary>A node an algorithm picked for a look, and the reason the window shows above its title.</summary>
internal sealed record Pick(Node Node, string Reason);

/// <summary>A node in a prune's queue: the node, the name of the algorithm that picked it, and its reason.</summary>
internal sealed record Candidate(Node Node, string Algorithm, string Reason);

/// <summary>
/// One way prune finds the nodes of a scope that need a look. Each lives in a file of its own in <c>Algorithms/</c>,
/// named for what it finds, and <see cref="Algorithms.All"/> lists it; nothing else knows it is there.
/// </summary>
internal interface IAlgorithm
{
    /// <summary>The name the window shows as the chip of each candidate it picked.</summary>
    string Name { get; }

    /// <summary>The nodes of one scope it picks, the one most likely to be wrong first.</summary>
    IEnumerable<Pick> Find(IReadOnlyList<Node> nodes);
}

/// <summary>The algorithms prune runs over a scope, and the one queue they make together.</summary>
internal static class Algorithms
{
    /// <summary>Every algorithm, in the order its candidates come in the queue.</summary>
    public static readonly IReadOnlyList<IAlgorithm> All = [new NoWhy()];

    /// <summary>
    /// The candidates of one scope's nodes: each algorithm's in its own order, the algorithms in theirs. A node two
    /// algorithms pick is a candidate once, with the reason of the first.
    /// </summary>
    public static IReadOnlyList<Candidate> Run(IReadOnlyList<Node> nodes, IReadOnlyList<IAlgorithm> algorithms)
    {
        var candidates = new List<Candidate>();
        var picked = new HashSet<string>(StringComparer.Ordinal);
        foreach (var algorithm in algorithms)
        {
            foreach (var pick in algorithm.Find(nodes))
            {
                if (!picked.Add(pick.Node.Slug))
                {
                    continue;
                }

                candidates.Add(new Candidate(pick.Node, algorithm.Name, pick.Reason));
            }
        }

        return candidates;
    }
}
