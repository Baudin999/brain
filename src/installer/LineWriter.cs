using System.Globalization;
using System.Text;

namespace BrainInstaller;

/// <summary>A writer that hands each whole line written to it to <paramref name="line"/>, and what is left of the last one when it is disposed.</summary>
internal sealed class LineWriter(Action<string> line) : TextWriter(CultureInfo.InvariantCulture)
{
    private readonly StringBuilder pending = new();

    public override Encoding Encoding => Encoding.UTF8;

    // navarone: 0000265
    public override void Write(char value)
    {
        if (value == '\n')
        {
            line(pending.ToString());
            pending.Clear();
            return;
        }

        pending.Append(value);
    }

    // navarone: 0000266
    protected override void Dispose(bool disposing)
    {
        if (disposing && pending.Length > 0)
        {
            line(pending.ToString());
            pending.Clear();
        }

        base.Dispose(disposing);
    }
}
