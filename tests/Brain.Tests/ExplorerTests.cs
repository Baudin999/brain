using Brain.Serving;

namespace Brain.Tests;

/// <summary>
/// The Explorer reads a node with its edges in and out, their weights, the day each was last travelled and the day the
/// node was last opened. Reading never opens a node and never travels an edge.
/// </summary>
public sealed class ExplorerTests : IDisposable
{
    private readonly TempBrain brain = new();

    public ExplorerTests()
    {
        brain.Ok("add", "--subjects", "test", "global", "meadow", "Ground cover", "--kind", "idea");
        brain.Ok("add", "--subjects", "test", "global", "wg-12", "The ground phase", "--kind", "idea");
        brain.Ok("add", "--subjects", "test", "global", "wg-1", "The first phase", "--kind", "idea");
        brain.Ok("link", "meadow", "part-of", "wg-12");
        brain.Ok("link", "wg-1", "before", "meadow");
        brain.Session = "s1";
        brain.Ok("node", "meadow");
        brain.Ok("node", "wg-12");
        brain.Session = null;
    }

    public void Dispose() => brain.Dispose();

    private ExploreView Open(string reference) => Explorer.Open(brain.Env(TextReader.Null, TextWriter.Null, TextWriter.Null), reference);

    [Fact]
    public void ANodeShowsItsEdgesInAndOutWithWeightAndLastTravelledDay()
    {
        var view = Open("global:meadow");

        var outgoing = Assert.Single(view.Edges, edge => edge.Direction == "out");
        Assert.Equal(("part-of", "global:wg-12", "2026-10-03"), (outgoing.Rel, outgoing.Ref, outgoing.LastTravelled));
        Assert.Equal(2, outgoing.Weight, 2);
        var inbound = Assert.Single(view.Edges, edge => edge.Direction == "in");
        Assert.Equal(("before", "global:wg-1", null), (inbound.Rel, inbound.Ref, inbound.LastTravelled));
    }

    [Fact]
    public void ANodeShowsTheDayItWasLastOpenedAndANeverOpenedOneShowsNone()
    {
        Assert.Equal("2026-10-03", Open("global:meadow").LastOpened);
        Assert.Null(Open("global:wg-1").LastOpened);
    }

    [Fact]
    public void LookingAndSearchingChangeNoDateAndNoWeight()
    {
        var env = brain.Env(TextReader.Null, TextWriter.Null, TextWriter.Null);
        var before = File.ReadAllText(brain.LogPath);
        brain.Date = TempBrain.Today.AddDays(30);

        Open("global:meadow");
        Open("global:wg-1");
        Explorer.Search(env with { Today = brain.Date }, string.Empty, "ground");

        Assert.Equal(before, File.ReadAllText(brain.LogPath));
        Assert.Equal("2026-10-03", Open("global:meadow").LastOpened);
        Assert.Null(Open("global:wg-1").LastOpened);
    }
}
