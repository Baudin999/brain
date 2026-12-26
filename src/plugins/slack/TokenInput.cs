using System.Text;

namespace Brain.Slack;

/// <summary>Reads the token of a login from stdin: one line of a pipe or a file, or typed at a terminal, which does not show it.</summary>
internal static class TokenInput
{
    public static string? Read()
    {
        if (Console.IsInputRedirected)
        {
            return Console.In.ReadLine();
        }

        Console.Error.Write("Paste the user token (xoxp-) and press Enter; it does not show: ");
        var typed = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.Error.WriteLine();
                return typed.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                typed.Length = Math.Max(0, typed.Length - 1);
                continue;
            }

            typed.Append(key.KeyChar);
        }
    }
}
