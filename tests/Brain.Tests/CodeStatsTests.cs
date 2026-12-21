using Brain.Code;

namespace Brain.Tests;

/// <summary>
/// The statistics of a brain code session as the transcripts say them: a message's usage counts once however many lines
/// hold it, a session sums the open agent and every agent it sent, and the totals add up with the same code an account's
/// sessions will use.
/// </summary>
public sealed class CodeStatsTests : IDisposable
{
    private readonly TempBrain brain = new();

    public void Dispose() => brain.Dispose();

    private static string Message(string id, string model, int input, int output, int write, int read, string at)
    {
        var usage = $$"""{"input_tokens":{{input}},"output_tokens":{{output}},"cache_creation_input_tokens":{{write}},"cache_read_input_tokens":{{read}}}""";
        return $$$"""{"type":"assistant","timestamp":"{{{at}}}","uuid":"u{{{id}}}","message":{"id":"{{{id}}}","model":"{{{model}}}","usage":{{{usage}}},"content":[]}}""";
    }

    [Fact]
    public void AMessageHeldByTwoLinesCountsOnceAndTheCacheHitRateIsReadsOverAllInput()
    {
        var path = Path.Combine(brain.Root, "s.jsonl");
        var lines = new[]
        {
            Message("m1", "claude-opus-5-5", 10, 100, 200, 790, "2026-12-21T10:00:00Z"),
            Message("m1", "claude-opus-5-5", 10, 100, 200, 790, "2026-12-21T10:00:01Z"),
            """{"type":"system","subtype":"turn_duration","durationMs":4000,"timestamp":"2026-12-21T10:00:04Z"}""",
            """{"type":"system","subtype":"compact_boundary","timestamp":"2026-12-21T10:01:00Z"}""",
        };
        File.WriteAllLines(path, lines);

        var tallied = new UsageTally(path).Read();

        Assert.Equal(new CodeUsage(10, 100, 200, 790, 1, 4000, 1), tallied.Usage);
        Assert.Equal(0.79, tallied.Usage.HitRate);
        Assert.Equal(["claude-opus-5-5"], tallied.Models);
    }

    [Fact]
    public void ATranscriptWithNoTurnDurationIsOneTurnFromItsFirstLineToItsLast()
    {
        var path = Path.Combine(brain.Root, "a.jsonl");
        File.WriteAllLines(path, [Message("a1", "claude-sonnet-5-5", 1, 2, 0, 0, "2026-12-21T10:00:00Z"), Message("a2", "claude-sonnet-5-5", 1, 3, 0, 0, "2026-12-21T10:00:30Z")]);

        var usage = new UsageTally(path).Read().Usage;

        Assert.Equal((1, 30000L, 5L), (usage.Turns, usage.TurnMs, usage.Output));
    }

    [Fact]
    public void ALineStillBeingWrittenWaitsForItsEndAndTheNextReadTakesOnlyWhatWasAdded()
    {
        var path = Path.Combine(brain.Root, "g.jsonl");
        var whole = Message("g1", "m", 5, 5, 0, 0, "2026-12-21T10:00:00Z");
        File.WriteAllText(path, whole[..40]);
        var tally = new UsageTally(path);
        Assert.Equal(0, tally.Read().Usage.Input);

        File.AppendAllText(path, whole[40..] + "\n");

        Assert.Equal(5, tally.Read().Usage.Input);
    }

    [Fact]
    public void ASessionSumsTheOpenAgentAndEveryAgentItSentAndLeavesTheQuotaToClaude()
    {
        var folder = Path.Combine(brain.Root, "s1");
        var subagents = Path.Combine(folder, "subagents");
        Directory.CreateDirectory(subagents);
        File.WriteAllLines(folder + ".jsonl", [Message("o1", "claude-opus-5-5", 1, 10, 100, 900, "2026-12-21T10:00:00Z")]);
        File.WriteAllLines(Path.Combine(subagents, "agent-b1.jsonl"), [Message("b1", "claude-sonnet-5-5", 2, 20, 0, 0, "2026-12-21T10:00:05Z")]);
        File.WriteAllText(Path.Combine(subagents, "agent-b1.meta.json"), """{"agentType":"builder","description":"build it","toolUseId":"toolu_1","finished":true}""");

        var stats = new SessionStats().Of(new Transcript(folder + ".jsonl"), "brain", null);

        Assert.Equal(["brain", "builder"], stats.Agents.Select(agent => agent.Name));
        Assert.Equal(["open", "builder"], stats.Agents.Select(agent => agent.Kind));
        Assert.Equal((3L, 30L), (stats.Total.Input, stats.Total.Output));
        Assert.Equal("toolu_1", stats.Agents[1].Tool);
        Assert.Null(stats.Quota);
    }
}
