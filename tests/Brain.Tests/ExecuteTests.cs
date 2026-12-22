using Brain.Code;
using Brain.Commands;

namespace Brain.Tests;

/// <summary>
/// brain execute's contract: a document of commands is read or refused with every problem it has, the agent reads a
/// failed command with its exit code and output, and the command refuses outside a brain code session and with no
/// window running.
/// </summary>
public sealed class ExecuteTests : IDisposable
{
    private const string Good = """{"commands": ["scripts/build.sh", "tests/run.sh --quick"]}""";

    private readonly TempBrain brain = new();

    public void Dispose() => brain.Dispose();

    [Fact]
    public void AGoodExecuteIsReadAsItsCommands()
    {
        var document = ExecuteContract.Read(Good);

        Assert.Equal(["scripts/build.sh", "tests/run.sh --quick"], document.Commands);
        Assert.Equal("scripts/build.sh", document.FirstLine());
    }

    [Theory]
    [InlineData("{}", "commands is missing")]
    [InlineData("""{"commands": []}""", "commands is missing")]
    [InlineData("""{"commands": ["ls", "  "]}""", "command 2 is empty")]
    [InlineData("""{"commands": ["ls"], "wait": true}""", "reads no commands")]
    [InlineData("null", "the execute is empty")]
    [InlineData("ls -la", "reads no commands")]
    public void ABadExecuteIsRefusedWithWhatIsWrong(string json, string problem)
    {
        var refused = Assert.Throws<BrainException>(() => ExecuteContract.Read(json));

        Assert.Contains(problem, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheAgentReadsAFailedCommandWithItsExitCodeAndTheLastOfItsOutput()
    {
        var executed = new CodeExecute("commands-2", 0, DateTimeOffset.UnixEpoch, ["scripts/build.sh", "tests/run.sh", "git push"], CodeExecute.Failed, 1);

        var text = ExecuteContract.Failed(executed, new CodeExecuteRan("s", "commands-2", 1, 2, 3, "Passed: 10\nFailed: 1\n"));
        var silent = ExecuteContract.Failed(executed, new CodeExecuteRan("s", "commands-2", 1, 3, 128, string.Empty));

        Assert.Equal(
            "The user ran your commands commands-2 from brain code's window, in a terminal of the project, and command 2 of 3 failed with exit code 3:\n\n"
            + "```sh\ntests/run.sh\n```\n\nThe commands after it did not run.\n\nThe last of its output:\n\n```\nPassed: 10\nFailed: 1\n```\n",
            text);
        Assert.DoesNotContain("did not run", silent, StringComparison.Ordinal);
        Assert.EndsWith("It wrote no output.\n", silent, StringComparison.Ordinal);
    }

    [Fact]
    public void AnExecuteOutsideABrainCodeSessionIsRefusedAndSaysToGiveTheCommandsInProse()
    {
        var env = brain.Env(new StringReader(Good), TextWriter.Null, TextWriter.Null);

        var refused = Assert.Throws<BrainException>(() => ExecuteCommand.Run(env, []));

        Assert.Contains("give the user the commands in prose", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ABadExecuteInASessionIsRefusedBeforeTheWindowIsLookedFor()
    {
        var env = brain.Env(new StringReader("{}"), TextWriter.Null, TextWriter.Null) with { CodeSession = Guid.NewGuid().ToString("D"), CodeProject = brain.Root };

        var refused = Assert.Throws<BrainException>(() => ExecuteCommand.Run(env, []));

        Assert.Contains("commands is missing", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AGoodExecuteWithNoWindowRunningIsRefused()
    {
        var env = brain.Env(new StringReader(Good), TextWriter.Null, TextWriter.Null) with { CodeSession = Guid.NewGuid().ToString("D"), CodeProject = brain.Root };

        var refused = Assert.Throws<BrainException>(() => ExecuteCommand.Run(env, []));

        Assert.Contains("brain code's window is not running", refused.Message, StringComparison.Ordinal);
    }
}
