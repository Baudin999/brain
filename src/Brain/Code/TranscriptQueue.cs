namespace Brain.Code;

/// <summary>
/// The words the user said that the session's claude has not taken yet, from the <c>queue-operation</c> lines Claude
/// Code writes into its transcript: <c>enqueue</c> with the words, the moment they come in on its input while a turn
/// runs, then <c>dequeue</c> when the next turn takes the oldest, or <c>remove</c> with the words, when the running
/// turn absorbs them, which then stand as a <c>queued_command</c> attachment, or when they were given to an agent.
/// Words that are no user's, as a notification the harness queued, open with a tag and are never listed.
/// </summary>
internal sealed class TranscriptQueue
{
    private readonly List<string> entries = [];

    /// <summary>The user's words still waiting, oldest first.</summary>
    public IReadOnlyList<string> Waiting => [.. entries.Where(words => !words.StartsWith('<'))];

    public void Clear() => entries.Clear();

    /// <summary>
    /// Applies one line of the transcript. Words a <c>remove</c> took out of the queue for any other reason than being
    /// absorbed or given to an agent were not taken by a turn: they come back as the user's words, so they never leave
    /// the conversation unseen.
    /// </summary>
    public CodeEvent? Apply(string line)
    {
        var operation = QueueLine.Read(line);
        if (operation is null)
        {
            return null;
        }

        if (operation.Kind == "enqueue" && operation.Words.Length > 0)
        {
            entries.Add(operation.Words);
        }

        if (operation.Kind == "dequeue" && entries.Count > 0)
        {
            entries.RemoveAt(0);
        }

        if (operation.Kind == "remove")
        {
            return Removed(operation);
        }

        return null;
    }

    private CodeEvent? Removed(QueueLine operation)
    {
        var removed = entries.Remove(operation.Words);
        if (!removed)
        {
            return null;
        }

        if (operation.Words.StartsWith('<'))
        {
            return null;
        }

        if (operation.WasTaken)
        {
            return null;
        }

        return new CodeEvent(CodeEvent.User, Text: operation.Words.Trim());
    }
}
