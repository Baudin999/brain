using System.Globalization;
using System.Security.Cryptography;

namespace Brain.Serving;

/// <summary>
/// The launch code a window server hands its successor, so the window already open moves onto the new build and no
/// second window opens. The old server writes it in <see cref="FileName"/> among its own files, which only the user's
/// account can read, and tells its window the successor's launch URL on that window's own event stream. The successor
/// takes the code once as it starts and admits it in place of opening a window. A code older than <see cref="Life"/>,
/// left by a successor that never started, is no handover: the server that finds it opens its own window. A server with
/// windows of more than one kind hands a code for each, every one in a file of its own that <c>name</c> gives.
/// </summary>
internal static class HandedLaunch
{
    public const string FileName = "handed-launch";
    public static readonly TimeSpan Life = TimeSpan.FromMinutes(1);
    private const int SecretBytes = 32;

    /// <summary>Writes a fresh launch code for the successor in the file <paramref name="name"/>, with when it was handed, and returns it.</summary>
    public static string Hand(ServeFiles files, TimeProvider time, string name = FileName)
    {
        var code = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(SecretBytes));
        var at = time.GetUtcNow().ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        files.Write(name, at + " " + code);
        return code;
    }

    /// <summary>
    /// Removes the handed code in the file <paramref name="name"/>, one no window will trade or one just taken, so the next
    /// server that starts opens its own window.
    /// </summary>
    public static void Withdraw(ServeFiles files, string name = FileName) => File.Delete(Path.Combine(files.Dir, name));

    /// <summary>
    /// The code a predecessor handed in the file <paramref name="name"/>, which is gone from then on; null when none
    /// waits, or it is past its life.
    /// </summary>
    public static string? Take(ServeFiles files, TimeProvider time, string name = FileName)
    {
        var text = files.Read(name);
        if (text is null)
        {
            return null;
        }

        Withdraw(files, name);
        var parts = text.Split(' ');
        if (parts.Length != 2 || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var at))
        {
            return null;
        }

        var handed = DateTimeOffset.FromUnixTimeMilliseconds(at);
        if (time.GetUtcNow() - handed > Life)
        {
            return null;
        }

        return parts[1];
    }
}
