using System.Globalization;
using System.Net;
using Brain.Windows;
using static Brain.Serving.WebCalls;

namespace Brain.Workspace;

/// <summary>
/// The calls under <see cref="Calls"/> that read the railroad and what is picked from it, all GETs, over the whole repo:
/// the lanes and rows; a commit, or a lane of them, with its files and their patches; and what is uncommitted in another
/// worktree of the repo, with its patches, for the folder of it that the workspace is in. Another worktree is only read.
/// </summary>
/// <param name="prefix">The root's place in its checkout, empty at its top, else ending in a slash.</param>
internal sealed class RailroadCalls(string root, string prefix, RepoRecord record, Records records)
{
    public const string Calls = "/api/railroad";

    private readonly GitCalls calls = new(root, records);

    /// <summary>Answers one GET about the railroad, which the window's session made.</summary>
    // navarone: 0000328
    public void Answer(HttpListenerRequest request, HttpListenerResponse response, string path)
    {
        var history = new GitHistory(calls);
        var query = request.QueryString;
        var file = query["path"] ?? string.Empty;
        switch (path[Calls.Length..])
        {
            case "":
                Reading(response, () => new Railroad(root, calls, record, records).Read(Count(query["count"])), WorkspaceJson.Default.GitRailroad);
                break;
            case "/change":
                Reading(response, () => history.Change(query["from"], query["to"] ?? string.Empty), WorkspaceJson.Default.GitChange);
                break;
            case "/change/patch":
                Reading(response, () => history.Patch(query["from"], query["to"] ?? string.Empty, file), WorkspaceJson.Default.GitPatch);
                break;
            case "/worktree":
                Reading(response, () => Worktree(query["worktree"]).Status(), WorkspaceJson.Default.GitStatus);
                break;
            case "/worktree/patch":
                Reading(response, () => Worktree(query["worktree"]).UncommittedPatch(file), WorkspaceJson.Default.GitPatch);
                break;
            default:
                Refuse(response, HttpStatusCode.NotFound, "no such call");
                break;
        }
    }

    private static int Count(string? asked)
    {
        if (!int.TryParse(asked, CultureInfo.InvariantCulture, out var count))
        {
            throw new BrainException("the railroad is read by a count of commits");
        }

        return count;
    }

    /// <summary>Git for the workspace's folder in the worktree at <paramref name="path"/>, refused for a folder that is no worktree of this repo.</summary>
    private WorkspaceGit Worktree(string? path)
    {
        var checkouts = WorktreeList.Read(root, records) ?? [];
        if (checkouts.All((checkout) => checkout.Path != path))
        {
            throw new BrainException($"{path} is no worktree of this repo");
        }

        var folder = Path.Combine(path!, prefix);
        if (!Directory.Exists(folder))
        {
            throw new BrainException($"{folder} is not there");
        }

        return new WorkspaceGit(new ProjectFiles(folder, records), records);
    }
}
