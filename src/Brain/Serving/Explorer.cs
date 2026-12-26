using System.Globalization;
using Brain.Search;

namespace Brain.Serving;

/// <summary>
/// What the Explorer tab reads: a search over the graph, and a node with the edges in and out of it, each with its
/// weight and the day it was last travelled, and the day the node was last opened. It only reads: a search or a look
/// here never opens a node and never travels an edge, so no date or weight changes.
/// </summary>
internal static class Explorer
{
    private const string Out = "out";
    private const string In = "in";

    /// <summary>The one ranking over the graph, limited to the scope named <paramref name="focus"/>, or every scope when it is empty.</summary>
    public static SearchResult Search(BrainEnv env, string focus, string words)
    {
        if (string.IsNullOrWhiteSpace(words))
        {
            return new SearchResult([], KeywordsOnly: null);
        }

        var ranked = Ranking.Rank(env, Graph.Load(env), node => focus.Length == 0 || node.Scope.Name == focus, words);
        return new SearchResult(
            [.. ranked.Hits.Select(SearchHit.Of)],
            ranked.KeywordsOnly ? env.Embedder.Silence : null);
    }

    public static ExploreView Open(BrainEnv env, string reference)
    {
        var graph = Graph.Load(env);
        var node = graph.Require(reference);
        var weigher = new EdgeWeigher(env.Today);
        var edges = Neighbours.Of(graph, weigher, node).Select(neighbour => Edge(weigher, node, neighbour));
        var opened = SessionTrail.LastOpened(SessionTrail.PathIn(env.Home), node.Location);
        return new ExploreView(ReviewViews.View(graph, node, node.Ref, node.Node), Day(opened), [.. edges]);
    }

    private static ExploreEdge Edge(EdgeWeigher weigher, PlacedNode node, Neighbour neighbour)
    {
        var direction = neighbour.Edge.From.Ref == node.Ref ? Out : In;
        var other = neighbour.Other;
        return new ExploreEdge(
            direction,
            neighbour.Edge.Edge.Rel,
            other?.Ref,
            other?.Node.Title,
            neighbour.Edge.Edge.Target,
            neighbour.Edge.Weight,
            Day(weigher.LastTravelled(neighbour.Edge.From, neighbour.Edge.Edge)));
    }

    private static string? Day(DateOnly? day)
    {
        if (day is null)
        {
            return null;
        }

        return day.Value.ToString(FieldNames.DateFormat, CultureInfo.InvariantCulture);
    }
}

/// <summary>A node and its edges in and out, and the day it was last opened, null when no session opened it.</summary>
internal sealed record ExploreView(NodeView Node, string? LastOpened, IReadOnlyList<ExploreEdge> Edges);

/// <summary>
/// One edge at the node: out or in, its relation, the node at the far end (a null Ref when the edge points at none),
/// the target as written, its weight today and the day it was last travelled, null when it never was.
/// </summary>
internal sealed record ExploreEdge(string Direction, string Rel, string? Ref, string? Title, string Target, double Weight, string? LastTravelled);
