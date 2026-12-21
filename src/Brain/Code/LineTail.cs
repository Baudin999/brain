using System.Text;

namespace Brain.Code;

/// <summary>
/// The lines a growing file gained since the last read: only what was added is read, and a line still being written
/// waits for its end. A file that is shorter than what was read was written anew, and is read from its start.
/// </summary>
internal sealed class LineTail(string path)
{
    private readonly StringBuilder partial = new();
    private long offset;

    /// <summary>The lines written since the last call, and whether the file started over, in which case they are all its lines.</summary>
    public (IReadOnlyList<string> Lines, bool Restarted) Next()
    {
        if (!File.Exists(path))
        {
            return ([], false);
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var restarted = stream.Length < offset;
        if (restarted)
        {
            offset = 0;
            partial.Clear();
        }

        stream.Seek(offset, SeekOrigin.Begin);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
        partial.Append(reader.ReadToEnd());
        offset = stream.Length;
        var whole = partial.ToString();
        var end = whole.LastIndexOf('\n');
        if (end < 0)
        {
            return ([], restarted);
        }

        partial.Clear();
        partial.Append(whole[(end + 1)..]);
        return (whole[..end].Split('\n'), restarted);
    }
}
