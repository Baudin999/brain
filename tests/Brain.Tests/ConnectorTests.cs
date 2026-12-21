namespace Brain.Tests;

public sealed class ConnectorTests : IDisposable
{
    private const string Gmail = "claude.ai Gmail";
    private const string Thread = "gmail:18c3fA2b9e0d1a2f";

    private readonly TempBrain brain = new();

    public void Dispose() => brain.Dispose();

    private string Registry => Path.Combine(brain.Home, "connectors.tsv");

    [Fact]
    public void AddWritesTheRegistryAndConnectorsListsIt()
    {
        Assert.Equal("no connectors in connectors.tsv\n", brain.Ok("connectors"));

        Assert.Equal($"registered gmail {Gmail}\n", brain.Ok("connector", "add", "gmail", Gmail));
        Assert.Equal($"already registered gmail {Gmail}\n", brain.Ok("connector", "add", "gmail", Gmail));

        Assert.Equal($"scheme\tserver\ngmail\t{Gmail}\n", File.ReadAllText(Registry));
        Assert.Equal($"gmail  {Gmail}\n", brain.Ok("connectors"));
    }

    [Theory]
    [InlineData("global", "is a scope or a ref kind")]
    [InlineData("url", "is a scope or a ref kind")]
    [InlineData("session", "is a scope or a ref kind")]
    [InlineData("Gmail", "is not lowercase-hyphenated")]
    public void AddRefusesASchemeThatWouldReadAsSomethingElse(string scheme, string refusal)
    {
        var (code, _, errors) = brain.Run("connector", "add", scheme, Gmail);

        Assert.Equal(1, code);
        Assert.Contains(refusal, errors, StringComparison.Ordinal);
        Assert.False(File.Exists(Registry));
    }

    [Fact]
    public void AddRefusesAProjectNameAndASchemeTakenByAnotherServer()
    {
        brain.MakeRepo("lens");
        brain.Init();
        brain.Ok("connector", "add", "gmail", Gmail);

        Assert.Contains("is a project in projects.tsv", brain.Run("connector", "add", "lens", "lens mail").Err, StringComparison.Ordinal);
        Assert.Contains($"the scheme gmail is registered for {Gmail}", brain.Run("connector", "add", "gmail", "other").Err, StringComparison.Ordinal);
        Assert.Equal(1, brain.Run("connector", "remove", "gmail", Gmail).Code);
    }

    [Fact]
    public void InitRefusesAProjectNameThatIsAScheme()
    {
        brain.Ok("connector", "add", "gmail", Gmail);
        brain.MakeRepo("gmail");

        var (code, _, errors) = brain.Run("init");

        Assert.Equal(1, code);
        Assert.Contains($"name gmail is a connector's scheme in connectors.tsv, served by {Gmail}", errors, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEdgeRestsOnAConnectorDocumentAndNodeAndWalkNameItsServer()
    {
        brain.Ok("connector", "add", "gmail", Gmail);
        brain.Ok("add", "--subjects", "test", "global", "offer", "The offer came by mail", "--kind", "idea");

        Assert.Equal($"linked global:offer rests-on {Thread}\n", brain.Ok("link", "offer", "rests-on", Thread));

        Assert.Contains($"  1.00  rests-on -> {Thread}  via {Gmail}\n", brain.Ok("node", "offer"), StringComparison.Ordinal);
        Assert.Contains($"  1.00  global:offer rests-on -> {Thread}  via {Gmail}\n", brain.Ok("walk", "offer"), StringComparison.Ordinal);
        Assert.Equal("check: 1 nodes, 1 edges, 0 errors in global, personal\n", brain.Ok("check"));
    }

    [Fact]
    public void AddAndEditCarryAConnectorEdge()
    {
        brain.Ok("connector", "add", "gmail", Gmail);
        var markdown = $"---\nsubjects: [test]\n---\n# The offer came by mail\n\n## Edges\n- rests-on -> {Thread}\n";

        Assert.Equal(0, brain.RunWithInput(markdown, "add", "global", "offer", "--kind", "idea").Code);
        Assert.Equal(0, brain.RunWithInput(markdown.Replace("came", "arrived", StringComparison.Ordinal), "edit", "offer").Code);

        Assert.Contains($"- rests-on -> {Thread}\n", brain.NodeText("global", "offer"), StringComparison.Ordinal);
    }

    [Fact]
    public void LinkRefusesAnUnregisteredSchemeAndAConnectorRefWithNoId()
    {
        brain.Ok("add", "--subjects", "test", "global", "offer", "The offer came by mail", "--kind", "idea");

        var unregistered = brain.Run("link", "offer", "rests-on", Thread).Err;
        brain.Ok("connector", "add", "gmail", Gmail);
        var empty = brain.Run("link", "offer", "rests-on", "gmail:").Err;

        Assert.Contains($"edge target {Thread}: gmail is neither a ref kind, a connector in connectors.tsv nor a registered project", unregistered, StringComparison.Ordinal);
        Assert.Contains("malformed gmail ref gmail:", empty, StringComparison.Ordinal);
    }

    [Fact]
    public void CheckReportsAnEdgeWhoseSchemeIsNoLongerRegistered()
    {
        brain.Ok("connector", "add", "gmail", Gmail);
        brain.Ok("add", "--subjects", "test", "global", "offer", "The offer came by mail", "--kind", "idea");
        brain.Ok("link", "offer", "rests-on", Thread);
        File.WriteAllText(Registry, "scheme\tserver\n");

        var (code, _, errors) = brain.Run("check");

        Assert.Equal(1, code);
        Assert.Contains($"global:offer: edge target {Thread}: gmail is neither a ref kind, a connector in connectors.tsv nor a registered project", errors, StringComparison.Ordinal);
    }
}
