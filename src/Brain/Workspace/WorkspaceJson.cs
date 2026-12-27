using System.Text.Json.Serialization;

namespace Brain.Workspace;

/// <summary>One entry of a folder: its name, its path from the root with / between its parts, and whether it is a folder.</summary>
internal sealed record TreeEntry(string Name, string Path, bool Dir);

/// <summary>A folder's entries, folders first, each group by name; <c>Path</c> is empty for the root.</summary>
internal sealed record TreeListing(string Path, IReadOnlyList<TreeEntry> Entries);

/// <summary>
/// A file as the window reads it: its text, or null with the reason it shows none, binary or too large, or gone when it
/// is not there.
/// </summary>
internal sealed record FileView(
    string Path,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Text,
    long Size,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Problem);

/// <summary>Every file of the folder the bar finds in, and whether the list stopped at its limit.</summary>
internal sealed record FileList(IReadOnlyList<string> Paths, bool Cut);

/// <summary>
/// The paths that changed on disk, or all when the watch lost track of which, and whether git's index or a ref moved,
/// as a stage, a commit or a push moves them.
/// </summary>
internal sealed record Changes(IReadOnlyList<string> Paths, bool All, bool Git);

/// <summary>
/// One file uncommitted against HEAD, its path from the root: added, changed, deleted or untracked, and whether it has
/// changes staged and changes not staged.
/// </summary>
internal sealed record GitFile(string Path, string State, bool Staged, bool Unstaged);

/// <summary>
/// What is uncommitted under the root, with the branch, its upstream and how far ahead and behind it is; not a repo
/// when the root lies in none. Cut says the list stopped at its limit.
/// </summary>
internal sealed record GitStatus(bool Repo, string? Branch, string? Upstream, int Ahead, int Behind, IReadOnlyList<GitFile> Files, bool Cut);

/// <summary>
/// One hunk of a file's changes against HEAD: where it starts and how many lines it spans on each side, numbered from 1.
/// A side of no lines starts at the line it follows.
/// </summary>
internal sealed record GitHunk(int OldStart, int OldCount, int NewStart, int NewCount);

/// <summary>A file's changes against HEAD.</summary>
internal sealed record FileDiff(string Path, IReadOnlyList<GitHunk> Hunks);

/// <summary>One line of a patch: same, added or removed, and its text.</summary>
internal sealed record GitPatchLine(string Kind, string Text);

/// <summary>
/// A file's patch with every line of the file in it and the removed ones among them, in place: what staging it would
/// change when it is not staged, what it changed when it is. A file the window shows no text of, as a binary one, one
/// over the reader's limit or one gone, has no lines and says why in <c>Problem</c>.
/// </summary>
internal sealed record GitPatch(
    string Path,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Problem,
    IReadOnlyList<GitPatchLine> Lines);

/// <summary>One commit: its short hash and its subject.</summary>
internal sealed record GitCommit(string Hash, string Subject);

/// <summary>The commits a push would send, ahead of the upstream, and those the upstream has that the branch lacks.</summary>
internal sealed record GitRemote(IReadOnlyList<GitCommit> Ahead, IReadOnlyList<GitCommit> Behind);

/// <summary>One file a change touched, its path from the repo's top: added, changed or deleted.</summary>
internal sealed record GitChangedFile(string Path, string State);

/// <summary>
/// What a commit changed, or a lane of commits as one: the commit it ends on, with its author, its time and its whole
/// message, the commit it is compared with, null for the first of a history, and its files. Cut says the list stopped
/// at its limit.
/// </summary>
internal sealed record GitChange(string To, string? From, string Author, DateTimeOffset At, string Message, IReadOnlyList<GitChangedFile> Files, bool Cut);

/// <summary>
/// The railroad: how the work of a repo came together, the newest first. Default is the default branch, or null when the
/// repo has none and there is nothing to draw; Columns is how many tracks stand side by side, and More says older
/// history waits.
/// </summary>
internal sealed record GitRailroad(string? Default, IReadOnlyList<RailLane> Lanes, IReadOnlyList<RailRow> Rows, int Columns, bool More);

/// <summary>
/// One lane of the railroad: the default branch, which is lane 0, an open branch or worktree, a landing, a merge, or a
/// branch or worktree that was deleted without landing. Name is its branch, or null for a worktree on none; Worktree is
/// the folder of its worktree while it stands, and Own says that is the checkout the workspace is in. To is the commit
/// it ends on and From the one its work began from, null while that is not known. It stands in Column from row Top to row Bottom.
/// It joins another lane's track in row JoinRow at JoinColumn, null for one that joined none, and left one in row
/// ForkRow at ForkColumn, null when that row is older than those read. Events tell its story, the oldest first.
/// </summary>
internal sealed record RailLane(
    string Kind,
    string? Name,
    string? Worktree,
    bool Own,
    string? From,
    string? To,
    int Column,
    int Top,
    int Bottom,
    int? JoinRow,
    int JoinColumn,
    int? ForkRow,
    int ForkColumn,
    IReadOnlyList<RailEvent> Events)
{
    public const string Default = "default";
    public const string Open = "open";
    public const string Landed = "landed";
    public const string Merged = "merged";
    public const string Deleted = "deleted";
}

/// <summary>
/// One thing that happened to a lane: it was created, rebased onto the commit What, landed, merged, its branch was
/// deleted, or its worktree What was. At is null when nothing saw when.
/// </summary>
internal sealed record RailEvent(string Kind, DateTimeOffset? At, string? What)
{
    public const string Created = "created";
    public const string Rebased = "rebased";
    public const string Landed = "landed";
    public const string Merged = "merged";
    public const string BranchDeleted = "branch deleted";
    public const string WorktreeDeleted = "worktree deleted";
}

/// <summary>
/// One row of the railroad, its node in Column: a commit of its lane, or the head of a lane, which is the open end of a
/// worktree, the name of a branch without one, the landing of a lane on the default branch, the name of a merged one
/// under its merge commit, or the end of a lane that was deleted.
/// </summary>
internal sealed record RailRow(string Kind, int Lane, int Column, string? Hash, string? Subject, DateTimeOffset? At)
{
    public const string Commit = "commit";
    public const string End = "end";
    public const string Branch = "branch";
    public const string Landing = "landing";
    public const string Merged = "merged";
    public const string Deleted = "deleted";
}

/// <summary>
/// How many files are uncommitted in a worktree, in the workspace's folder of it. Cut says there are more than were
/// counted.
/// </summary>
internal sealed record WorktreeCount(string Worktree, int Files, bool Cut);

/// <summary>The file a window stages or unstages.</summary>
internal sealed record GitPath(string? Path);

/// <summary>The message a window commits with.</summary>
internal sealed record GitMessage(string? Message);

/// <summary>What a commit or a push did, in a line the window shows.</summary>
internal sealed record GitDone(string Said);

/// <summary>The origin of the window that frames the workspace, as brain code's server names it.</summary>
internal sealed record WorkspaceFrame(string? Frame);

/// <summary>The page's URL with a fresh launch code, for a frame to open.</summary>
internal sealed record WorkspaceLaunch(string Url);

/// <summary>The number of a terminal the window opened.</summary>
internal sealed record TerminalOpened(string Id);

/// <summary>
/// A terminal by its number, and what the window types into it, or the size it opens or resizes it to, with the
/// commands a new one runs first as a chain, if any.
/// </summary>
internal sealed record TerminalCall(string? Id, string? Data, int Columns, int Rows, IReadOnlyList<string?>? Commands = null);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(TreeListing))]
[JsonSerializable(typeof(FileView))]
[JsonSerializable(typeof(FileList))]
[JsonSerializable(typeof(Changes))]
[JsonSerializable(typeof(GitStatus))]
[JsonSerializable(typeof(FileDiff))]
[JsonSerializable(typeof(GitPatch))]
[JsonSerializable(typeof(GitRemote))]
[JsonSerializable(typeof(GitChange))]
[JsonSerializable(typeof(GitRailroad))]
[JsonSerializable(typeof(List<WorktreeCount>))]
[JsonSerializable(typeof(GitPath))]
[JsonSerializable(typeof(GitMessage))]
[JsonSerializable(typeof(GitDone))]
[JsonSerializable(typeof(WorkspaceFrame))]
[JsonSerializable(typeof(WorkspaceLaunch))]
[JsonSerializable(typeof(TerminalOpened))]
[JsonSerializable(typeof(TerminalCall))]
[JsonSerializable(typeof(ChainEnd))]
internal sealed partial class WorkspaceJson : JsonSerializerContext;
