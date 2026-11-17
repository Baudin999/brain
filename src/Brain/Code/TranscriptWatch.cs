namespace Brain.Code;

/// <summary>
/// A session's transcript once claude wrote it, and the watch on it and on the folder of the agents it sent, through the
/// system's file events, never polled: each write of either says the session changed. A watch that fails is made again;
/// one that cannot be says why it was lost. Once the session stopped, a failed watch is not made again.
/// </summary>
internal sealed class TranscriptWatch(ClaudeFiles claude, Action changed, Action<string> lost) : IDisposable
{
    private readonly Lock gate = new();
    private readonly List<FileSystemWatcher> watchers = [];
    private Transcript? transcript;
    private bool stopped;

    /// <summary>
    /// The transcript of the session id <paramref name="runsAs"/> once claude wrote it, watched from then on, and the
    /// folder of the agents it sent once that is there: a write of an agent's transcript or of its meta, as it finishes,
    /// says the session changed. Null before claude wrote the transcript.
    /// </summary>
    public Transcript? Follow(string runsAs)
    {
        var read = Found(runsAs);
        if (read is not null && Directory.Exists(read.Subagents))
        {
            Watch(read.Subagents, "*");
        }

        return read;
    }

    /// <summary>The transcript of the session id <paramref name="runsAs"/>, found anew when that id changed; null before claude wrote it.</summary>
    public Transcript? Found(string runsAs)
    {
        lock (gate)
        {
            if (transcript is not null && transcript.Location.EndsWith(runsAs + ".jsonl", StringComparison.Ordinal))
            {
                return transcript;
            }
        }

        if (claude.Session(runsAs) is not { } path)
        {
            return null;
        }

        var found = new Transcript(path);
        lock (gate)
        {
            transcript = found;
        }

        Watch(Path.GetDirectoryName(path)!, Path.GetFileName(path));
        return found;
    }

    /// <summary>The session stopped: a watch that fails from now on is not made again.</summary>
    public void Stop()
    {
        lock (gate)
        {
            stopped = true;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            foreach (var watcher in watchers)
            {
                watcher.Dispose();
            }

            watchers.Clear();
        }
    }

    /// <summary>Watches <paramref name="filter"/> in <paramref name="folder"/>: each write says the session changed.</summary>
    // navarone: 0000234
    private void Watch(string folder, string filter)
    {
        lock (gate)
        {
            if (watchers.Any(watcher => watcher.Path == folder && watcher.Filter == filter))
            {
                return;
            }

            var watcher = new FileSystemWatcher(folder, filter) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName };
            watcher.Changed += (_, _) => changed();
            watcher.Created += (_, _) => changed();
            watcher.Error += (_, _) => Rearm(watcher);
            watcher.EnableRaisingEvents = true;
            watchers.Add(watcher);
        }
    }

    /// <summary>
    /// A watch that failed, as when inotify overflows, stops sending events, so the window would keep stale state. The
    /// watch is dropped and made again, and the session is said to have changed, so the next read finds what the lost
    /// events wrote. When the folder is gone and the watch cannot be made again, the session is told why it was lost.
    /// </summary>
    private void Rearm(FileSystemWatcher failed)
    {
        string? why = null;
        lock (gate)
        {
            if (!watchers.Remove(failed))
            {
                return;
            }

            failed.Dispose();
            if (stopped)
            {
                return;
            }

            try
            {
                Watch(failed.Path, failed.Filter);
            }
            catch (Exception error) when (error is ArgumentException or IOException or InvalidOperationException or PlatformNotSupportedException)
            {
                why = $"the window cannot watch {failed.Path} any more, so it may show stale state: {error.Message}";
            }
        }

        if (why is not null)
        {
            lost(why);
        }

        changed();
    }
}
