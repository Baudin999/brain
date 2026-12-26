using Brain.Code;

namespace Brain.Tests;

/// <summary>
/// The words the user said while a turn ran, as the transcript holds them in the shape Claude Code writes: the
/// <c>queue-operation</c> lines list what waits, and a <c>queued_command</c> attachment, with no user line, holds what
/// the running turn absorbed.
/// </summary>
public sealed class CodeQueueTests : IDisposable
{
    private const string Header = """{"type":"queue-operation","operation":"enqueue","timestamp":"2026-12-26T10:00:00.000Z","sessionId":"s","content":"first"}""";
    private readonly string folder = Directory.CreateTempSubdirectory("brain-queue").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private CodeConversation Read(params string[] lines)
    {
        var path = Path.Combine(folder, "s.jsonl");
        File.WriteAllLines(path, lines);
        return new Transcript(path).From(0, null);
    }

    private static string Queue(string operation, string content, string reason = "")
    {
        var why = reason.Length == 0 ? "" : $",\"reason\":\"{reason}\"";
        return $$"""{"type":"queue-operation","operation":"{{operation}}","timestamp":"2026-12-26T10:00:00.000Z","sessionId":"s"{{why}},"content":"{{content}}"}""";
    }

    [Fact]
    public void EnqueuedWordsWaitUntilADequeueOrARemoveTakesThemOff()
    {
        var waiting = Read(Header, Queue("enqueue", "second"));
        var dequeued = Read(Header, Queue("enqueue", "second"), """{"type":"queue-operation","operation":"dequeue","timestamp":"2026-12-26T10:00:01.000Z","sessionId":"s"}""");
        var removed = Read(Header, Queue("enqueue", "second"), Queue("remove", "first", "absorbed_mid_turn"));

        Assert.Equal(["first", "second"], waiting.Queued);
        Assert.Equal(["second"], dequeued.Queued);
        Assert.Equal(["second"], removed.Queued);
    }

    [Fact]
    public void WordsAQueuedCommandAttachmentHoldsAreTheUsersWordsAtTheirPlace()
    {
        var attachment = """{"type":"attachment","attachment":{"type":"queued_command","prompt":"stop","commandMode":"prompt"},"timestamp":"2026-12-26T10:00:02.000Z"}""";
        var assistant = """{"type":"assistant","message":{"content":[{"type":"text","text":"on it"}]}}""";

        var read = Read(Header, Queue("remove", "first", "absorbed_mid_turn"), assistant, attachment, assistant);

        Assert.Null(read.Queued);
        Assert.Equal(["text:on it", "user:stop", "text:on it"], read.Events.Select(one => one.Kind + ":" + one.Text));
    }

    [Fact]
    public void AnAttachmentThatIsNoWordsOfTheUsersIsNoEvent()
    {
        var notification = """{"type":"attachment","attachment":{"type":"queued_command","prompt":"<task-notification>done</task-notification>","origin":{"kind":"task-notification"}}}""";
        var agent = """{"type":"attachment","attachment":{"type":"queued_command","prompt":"hello","origin":{"kind":"peer","body":"hello"}}}""";
        var meta = """{"type":"attachment","isMeta":true,"attachment":{"type":"queued_command","prompt":"hello","origin":{"kind":"unclassified"}}}""";
        var other = """{"type":"attachment","attachment":{"type":"edited_text_file","filename":"a"}}""";

        Assert.Empty(Read(notification, agent, meta, other).Events);
    }

    [Fact]
    public void WordsRemovedForAnyOtherReasonStayAsTheUsersWords()
    {
        var read = Read(Header, Queue("remove", "first", "agent_stopped"));

        Assert.Null(read.Queued);
        Assert.Equal(["user:first"], read.Events.Select(one => one.Kind + ":" + one.Text));
    }

    [Fact]
    public void NoticesTheHarnessQueuedAreNeverListedAsTheUsersWords()
    {
        var read = Read(Queue("enqueue", "<task-notification>x</task-notification>"), Queue("enqueue", "mine"));

        Assert.Equal(["mine"], read.Queued);
    }
}
