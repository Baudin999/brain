using System.Text.Json;
using static Brain.Children.ClaudeStream;

namespace Brain.Code;

/// <summary>One <c>queue-operation</c> line: its operation, its words and, for a remove, why.</summary>
internal sealed record QueueLine(string Kind, string Words, string Reason)
{
    private const string Marker = "queue-operation";

    /// <summary>Whether a running turn took the words, or an agent was given them: they stand elsewhere.</summary>
    public bool WasTaken => Reason is "absorbed_mid_turn" or "delivered_to_agent";

    /// <summary>The operation the line holds, or null for a line that is no queue operation.</summary>
    public static QueueLine? Read(string line)
    {
        if (!line.Contains(Marker, StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Text(root, "type") != Marker)
            {
                return null;
            }

            return new QueueLine(Text(root, "operation"), Text(root, "content"), Text(root, "reason"));
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
