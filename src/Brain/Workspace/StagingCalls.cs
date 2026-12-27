using System.Net;
using static Brain.Serving.WebCalls;
using static Brain.Windows.WindowServer;

namespace Brain.Workspace;

/// <summary>
/// The calls under <see cref="Calls"/> about what is uncommitted in the workspace's root, answered by
/// <see cref="WorkspaceGit"/>: GETs that read the status, a file's diff and patches and the remote's commits, and POSTs
/// that stage, unstage, commit and push. Those are all a workspace writes of a repo, so each must come from a page's
/// origin, which the server took only from the window.
/// </summary>
internal sealed class StagingCalls(WorkspaceGit git)
{
    public const string Calls = "/api/git/";

    /// <summary>Answers one call about git, which the window's session made.</summary>
    // navarone: 0000337
    public void Answer(HttpListenerRequest request, HttpListenerResponse response, string path)
    {
        var call = path[Calls.Length..];
        if (request.HttpMethod == Get)
        {
            AnswerRead(response, call, request.QueryString["path"] ?? string.Empty);
            return;
        }

        if (request.HttpMethod == Post && request.Headers["Origin"] is not null)
        {
            AnswerWrite(request, response, call);
            return;
        }

        Refuse(response, HttpStatusCode.NotFound, "no such call");
    }

    // navarone: 0000338
    private void AnswerRead(HttpListenerResponse response, string call, string file)
    {
        switch (call)
        {
            case "status":
                Send(response, git.Status(), WorkspaceJson.Default.GitStatus);
                break;
            case "diff":
                Reading(response, () => git.Diff(file), WorkspaceJson.Default.FileDiff);
                break;
            case "patch/unstaged":
                Reading(response, () => git.UnstagedPatch(file), WorkspaceJson.Default.GitPatch);
                break;
            case "patch/staged":
                Reading(response, () => git.StagedPatch(file), WorkspaceJson.Default.GitPatch);
                break;
            case "remote":
                Reading(response, git.Remote, WorkspaceJson.Default.GitRemote);
                break;
            default:
                Refuse(response, HttpStatusCode.NotFound, "no such call");
                break;
        }
    }

    // navarone: 0000339
    private void AnswerWrite(HttpListenerRequest request, HttpListenerResponse response, string call)
    {
        switch (call)
        {
            case "stage":
                Acting(response, () => git.Stage(FileOf(request)));
                break;
            case "unstage":
                Acting(response, () => git.Unstage(FileOf(request)));
                break;
            case "commit":
                Acting(response, () => git.Commit(Read(request, WorkspaceJson.Default.GitMessage)?.Message));
                break;
            case "push":
                Acting(response, git.Push);
                break;
            default:
                Refuse(response, HttpStatusCode.NotFound, "no such call");
                break;
        }
    }

    private static string FileOf(HttpListenerRequest request) =>
        Read(request, WorkspaceJson.Default.GitPath)?.Path ?? string.Empty;

    /// <summary>
    /// Does what the window asked of git and says what it did, or answers 409 with why git said no, which the window shows
    /// in its git view. A failure is no refusal: it goes on to <see cref="Brain.Serving.WebCalls.Answer"/>.
    /// </summary>
    private static void Acting(HttpListenerResponse response, Func<GitDone> act)
    {
        try
        {
            Send(response, act(), WorkspaceJson.Default.GitDone);
        }
        catch (BrainException refusal) when (!refusal.IsFailure)
        {
            Refuse(response, HttpStatusCode.Conflict, refusal.Message);
        }
    }

    private static void Acting(HttpListenerResponse response, Action act) =>
        Acting(response, () =>
        {
            act();
            return new GitDone(string.Empty);
        });
}
