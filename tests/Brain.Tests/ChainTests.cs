using System.Text;
using Brain.Workspace;

namespace Brain.Tests;

/// <summary>
/// A terminal's chain of commands, as its watch reads what the terminal says: the sequences that carry its own mark,
/// however the reads cut them, and the last of the output of the command it ended on, its escapes left out.
/// </summary>
public sealed class ChainTests
{
    [Fact]
    public void TheWatchHearsTheEndOfTheChainWithTheLastOutputOfItsCommandHoweverTheReadsCutIt()
    {
        var chain = Chain.Fresh();
        var said = Encoding.UTF8.GetBytes(
            "\u001b[1m$ first\u001b[0m\n" + Run(chain.Mark, 1) + "first's output\n"
            + "\u001b[1m$ second\u001b[0m\n" + Run(chain.Mark, 2) + "\u001b[31mred\u001b[0m line\u001b(B\r\nprogress 10%\rprogress 100%\r\n"
            + "\u001b]0;a title\u0007done\n" + End(chain.Mark, 2, 1) + "the shell after it");

        ChainEnd? end = null;
        foreach (var piece in said.Chunk(1))
        {
            end ??= chain.Read(piece);
        }

        Assert.Equal(new ChainEnd(2, 1, "red line\nprogress 100%\ndone"), end);
        Assert.Null(chain.Read(Encoding.UTF8.GetBytes(End(chain.Mark, 2, 0))));
    }

    [Fact]
    public void ASequenceWithAnotherMarkIsOutputAndEndsNothing()
    {
        var chain = Chain.Fresh();

        var end = chain.Read(Encoding.UTF8.GetBytes(Run(chain.Mark, 1) + End("0123456789abcdef0123456789abcdef", 1, 0) + "still running\n"));
        var lost = chain.Lost(130);

        Assert.Null(end);
        Assert.Equal(1, lost?.At);
        Assert.Equal(130, lost?.Exit);
        Assert.EndsWith("still running", lost?.Tail, StringComparison.Ordinal);
        Assert.Null(chain.Lost(0));
    }

    [Fact]
    public void AChainThatEndedIsNotLostWithItsShell()
    {
        var chain = Chain.Fresh();
        chain.Read(Encoding.UTF8.GetBytes(Run(chain.Mark, 1) + "ok\n" + End(chain.Mark, 1, 0)));

        Assert.Equal(new ChainEnd(1, 0, "ok"), chain.End);
        Assert.Null(chain.Lost(129));
    }

    private static string Run(string mark, int at) => $"\u001b]7770;{mark};run;{at}\u0007";

    private static string End(string mark, int at, int exit) => $"\u001b]7770;{mark};end;{at};{exit}\u0007";
}
