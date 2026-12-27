using System.Text.Json.Serialization;

namespace Brain.Workspace;

/// <summary>One rebase of a branch, from its reflog: when it ended, and the commit it put the branch onto.</summary>
internal sealed record Rebase(DateTimeOffset At, string Onto);

/// <summary>
/// One life of a branch, from its creation to its deletion: the commit it was last seen on, when it was created, its
/// rebases, the oldest first, and, once it is gone, when it was deleted and where it had left the default branch. A
/// time that is null is one nothing saw, and it is never filled in by a guess. A name used again is a new life.
/// </summary>
internal sealed record BranchLife(
    string Name,
    string Tip,
    DateTimeOffset? Created,
    IReadOnlyList<Rebase> Rebases,
    bool Deleted = false,
    DateTimeOffset? DeletedAt = null,
    string? Base = null);

/// <summary>
/// One life of a worktree, from its creation to its deletion: its folder, the branch it was last seen on, or null for
/// none, the commit it was on, and when it came and went, null for a time nothing saw.
/// </summary>
internal sealed record WorktreeLife(
    string Path,
    string? Branch,
    string Head,
    DateTimeOffset? Created,
    bool Deleted = false,
    DateTimeOffset? DeletedAt = null,
    string? Base = null);

/// <summary>Every branch and worktree brain saw in a repo, the living and the deleted, in the order it first saw them.</summary>
internal sealed record RepoLives(IReadOnlyList<BranchLife> Branches, IReadOnlyList<WorktreeLife> Worktrees)
{
    public static readonly RepoLives None = new([], []);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(RepoLives))]
internal sealed partial class RepoLivesJson : JsonSerializerContext;
