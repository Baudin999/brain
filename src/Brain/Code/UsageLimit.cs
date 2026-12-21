using System.Text.Json;

namespace Brain.Code;

/// <summary>
/// The user's usage limit as claude's stream-json output reports it: a <c>rate_limit_event</c> carries the
/// <c>utilization</c> of each window, the five hours and the seven days, and when it resets. Nothing is estimated: an
/// event that names no window says nothing.
/// </summary>
internal static class UsageLimit
{
    /// <summary>The windows the <c>rate_limit_event</c> <paramref name="root"/> holds, as of now, or null when it names none.</summary>
    public static CodeQuota? Of(JsonElement root)
    {
        if (!root.TryGetProperty("rate_limit_info", out var info) || !info.TryGetProperty("unifiedWindows", out var windows) || windows.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var found = new List<CodeQuotaWindow>();
        foreach (var window in windows.EnumerateObject())
        {
            if (Window(window) is { } read)
            {
                found.Add(read);
            }
        }

        if (found.Count == 0)
        {
            return null;
        }

        return new CodeQuota(found, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }

    private static CodeQuotaWindow? Window(JsonProperty window)
    {
        if (!window.Value.TryGetProperty("utilization", out var used) || !used.TryGetDouble(out var share))
        {
            return null;
        }

        var resets = 0L;
        if (window.Value.TryGetProperty("resetsAt", out var at))
        {
            at.TryGetInt64(out resets);
        }

        return new CodeQuotaWindow(window.Name, share, resets);
    }
}
