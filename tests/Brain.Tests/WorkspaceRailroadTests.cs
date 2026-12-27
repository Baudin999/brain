using System.Globalization;
using System.Net;
using System.Text.Json;
using Brain.Windows;
using Brain.Workspace;

namespace Brain.Tests;

/// <summary>
/// The git view of a workspace, over its server and in a real browser: the railroad's calls answer the window's session
/// only and name commits by their hash; a file is staged, unstaged, committed and pushed from the view, by the keys and
/// by the mouse, and the railroad grows by the commit with no reload; and a branch and a worktree deleted while brain
/// watches stay on the railroad with the time they went.
/// </summary>
public sealed partial class WorkspaceServerTests
{
    private const string Rows = "[...document.querySelectorAll('.row.rail')].map((row) => row.dataset.kind + ' ' + row.querySelector('.rail-name, .rail-subject').textContent).join('|')";

    private const string Staged = "[...document.querySelectorAll('[data-side=\"staged\"] .git-file-path')].map((path) => path.textContent).join('|')";

    private const string Unstaged = "[...document.querySelectorAll('[data-side=\"unstaged\"] .git-file-path')].map((path) => path.textContent).join('|')";

    [Fact]
    public async Task TheRailroadAndAChangeAnswerTheWindowsSessionAndOnlyHashes()
    {
        TempBrain.CommitAll(project);
        TempBrain.Git(project, "branch", "-M", "main");
        var head = TempBrain.Git(project, "rev-parse", "HEAD").Trim();
        var token = await Trade(Code(await Launch()));

        var refused = await Send(HttpMethod.Get, "/api/railroad?count=10");
        using var rail = await Json(await Send(HttpMethod.Get, "/api/railroad?count=10", token: token));
        using var change = await Json(await Send(HttpMethod.Get, "/api/railroad/change?to=" + head, token: token));
        using var patch = await Json(await Send(HttpMethod.Get, $"/api/railroad/change/patch?to={head}&path=README.md", token: token));
        var option = await Send(HttpMethod.Get, "/api/railroad/change?to=--output%3Dstolen", token: token);
        var elsewhere = await Send(HttpMethod.Get, "/api/railroad/worktree?worktree=" + Uri.EscapeDataString(brain.Root), token: token);

        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Equal("main", rail.RootElement.GetProperty("default").GetString());
        Assert.Equal(["end", "commit"], rail.RootElement.GetProperty("rows").EnumerateArray().Select((row) => row.GetProperty("kind").GetString()));
        Assert.Contains("README.md", change.RootElement.GetProperty("files").EnumerateArray().Select((file) => file.GetProperty("path").GetString()));
        Assert.Equal("added", patch.RootElement.GetProperty("lines")[0].GetProperty("kind").GetString());
        Assert.False(option.IsSuccessStatusCode);
        Assert.False(elsewhere.IsSuccessStatusCode);
    }

    [WindowFact]
    public async Task AFileIsStagedCommittedAndPushedFromTheKeysAndTheMouseAndTheRailroadGrows()
    {
        var remote = Path.Combine(brain.Root, "remote.git");
        TempBrain.CommitAll(project);
        TempBrain.Git(project, "branch", "-M", "main");
        TempBrain.Git(project, "init", "-q", "--bare", remote);
        TempBrain.Git(project, "remote", "add", "origin", remote);
        TempBrain.Git(project, "push", "-q", "-u", "origin", "main");
        await File.WriteAllTextAsync(Path.Combine(project, "README.md"), "# The lens\n").ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(project, "src", "Fold.cs"), "class Lens {}\n").ConfigureAwait(false);
        var window = await Headless.Open(await Launch().ConfigureAwait(false), Path.Combine(brain.Root, "chromium")).ConfigureAwait(false);
        try
        {
            await window.Until("workspace.git.files.length", "2").ConfigureAwait(false);
            await window.Eval("window.unreloaded = true").ConfigureAwait(false);
            await window.Press("g", "KeyG", modifiers: 2).ConfigureAwait(false);
            await window.Until(Rows, "end main|commit start").ConfigureAwait(false);

            await window.Press("Enter", "Enter").ConfigureAwait(false);
            await window.Until("workspace.focus", "git").ConfigureAwait(false);
            await window.Press("s", "KeyS").ConfigureAwait(false);
            await window.Until(Staged + " + ' / ' + " + Unstaged, "README.md / src/Fold.cs").ConfigureAwait(false);
            await window.Press("c", "KeyC").ConfigureAwait(false);
            await window.Until("document.activeElement?.id", "git-message").ConfigureAwait(false);
            await window.Type("Name the lens").ConfigureAwait(false);
            await window.Press("Enter", "Enter", modifiers: 2).ConfigureAwait(false);
            await window.Until(Rows, "end main|commit Name the lens|commit start").ConfigureAwait(false);
            await window.Press("P", "KeyP", modifiers: 8).ConfigureAwait(false);
            await window.Until("workspace.git.said?.area + ' ' + workspace.git.said?.ok + ' ' + workspace.git.ahead", "push true 0").ConfigureAwait(false);
            Assert.Equal("Name the lens\n", TempBrain.Git(remote, "log", "-1", "--format=%s", "main"));

            await window.Press("Enter", "Enter").ConfigureAwait(false);
            await window.Until("workspace.focus", "git").ConfigureAwait(false);
            await window.Press("s", "KeyS").ConfigureAwait(false);
            await window.Until(Staged, "src/Fold.cs").ConfigureAwait(false);
            await window.Press("l", "KeyL").ConfigureAwait(false);
            await window.Press("s", "KeyS").ConfigureAwait(false);
            await window.Until(Staged + " + ' / ' + " + Unstaged, " / src/Fold.cs").ConfigureAwait(false);
            await window.Click("[data-side=\"unstaged\"] .row.git-file", 1).ConfigureAwait(false);
            await window.Click(".ws-git-toggle .button", 1).ConfigureAwait(false);
            await window.Until(Staged, "src/Fold.cs").ConfigureAwait(false);
            await window.Click(".ws-git-toggle .button", 1).ConfigureAwait(false);
            await window.Until(Unstaged, "src/Fold.cs").ConfigureAwait(false);
            await window.Click(".ws-git-toggle .button", 1).ConfigureAwait(false);
            await window.Until(Staged, "src/Fold.cs").ConfigureAwait(false);
            await window.Click("#git-message", 1).ConfigureAwait(false);
            await window.Type("Fold becomes the lens").ConfigureAwait(false);
            await window.Click(".ws-git-commit .button", 1).ConfigureAwait(false);
            await window.Until(Rows, "end main|commit Fold becomes the lens|commit Name the lens|commit start").ConfigureAwait(false);
            await window.Until("workspace.git.ahead", "1").ConfigureAwait(false);
            await window.Click(".ws-git-remote .button", 1).ConfigureAwait(false);
            await window.Until("workspace.git.said?.area + ' ' + workspace.git.ahead", "push 0").ConfigureAwait(false);
            Assert.Equal("Fold becomes the lens\n", TempBrain.Git(remote, "log", "-1", "--format=%s", "main"));

            await window.Click(".row.rail[data-kind=\"commit\"]", 1).ConfigureAwait(false);
            await window.Until("document.querySelector('.ws-change .pane-title')?.textContent", "Fold becomes the lens").ConfigureAwait(false);
            await window.Until("document.querySelector('[data-side=\"files\"] .git-file-path')?.textContent", "src/Fold.cs").ConfigureAwait(false);
            await window.Until("document.querySelector('#git-diff [data-change=\"added\"]')?.textContent.trim() !== undefined", "true").ConfigureAwait(false);
            Assert.Equal("true", (await window.Eval("String(window.unreloaded)").ConfigureAwait(false)));
            Assert.True(window.Exceptions.Count == 0, string.Join('\n', window.Exceptions));
        }
        finally
        {
            await window.DisposeAsync().ConfigureAwait(false);
        }
    }

    [WindowFact]
    public async Task ABranchAndAWorktreeDeletedWhileBrainWatchesStayOnTheRailroadWithTheirTime()
    {
        TempBrain.CommitAll(project);
        TempBrain.Git(project, "branch", "-M", "main");
        var tree = Path.Combine(brain.Root, "spike");
        TempBrain.Git(project, "worktree", "add", "-q", "-b", "spike", tree);
        await File.WriteAllTextAsync(Path.Combine(tree, "spike.md"), "A try\n").ConfigureAwait(false);
        TempBrain.Git(tree, "add", "spike.md");
        TempBrain.Git(tree, "commit", "-q", "-m", "A try");
        await File.WriteAllTextAsync(Path.Combine(tree, "spike.md"), "Another\n").ConfigureAwait(false);
        var records = new Records(new WindowLog(brain.Home, WorkspaceServer.LogDir, "lens", TimeProvider.System), TimeProvider.System);
        using var recorder = RepoRecorder.Start(brain.Home, project, records, TimeProvider.System);
        var window = await Headless.Open(await Launch().ConfigureAwait(false), Path.Combine(brain.Root, "chromium")).ConfigureAwait(false);
        try
        {
            await window.Until("workspace.git.repo", "true").ConfigureAwait(false);
            await window.Press("g", "KeyG", modifiers: 2).ConfigureAwait(false);
            await window.Until(Rows, "end main|end spike|commit A try|commit start").ConfigureAwait(false);
            await window.Press("j", "KeyJ").ConfigureAwait(false);
            await window.Until("document.querySelector('[data-side=\"files\"] .git-file-path')?.textContent", "spike.md").ConfigureAwait(false);
            Assert.Equal("0", await window.Eval("document.querySelectorAll('.ws-git-toggle, .ws-git-commit').length").ConfigureAwait(false));

            TempBrain.Git(project, "worktree", "remove", "--force", tree);
            TempBrain.Git(project, "branch", "-q", "-D", "spike");

            await window.Until(Rows, "end main|deleted spike|commit A try|commit start").ConfigureAwait(false);
            await window.Until("document.querySelector('.row.rail[data-kind=\"deleted\"] .rail-time').textContent !== ''", "true").ConfigureAwait(false);
            await window.Until("/^worktree deleted .*\\d.* · branch deleted$/.test(document.querySelector('.row.rail[data-kind=\"deleted\"] .rail-note').textContent)", "true").ConfigureAwait(false);
            await window.Click(".row.rail[data-kind=\"deleted\"]", 1).ConfigureAwait(false);
            await window.Until("/Branch deleted, .*\\d/.test(document.querySelector('.ws-change-story')?.textContent)", "true").ConfigureAwait(false);
            await window.Until("/Worktree spike deleted, .*\\d/.test(document.querySelector('.ws-change-story')?.textContent)", "true").ConfigureAwait(false);
            Assert.True(window.Exceptions.Count == 0, string.Join('\n', window.Exceptions));
        }
        finally
        {
            await window.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Each other worktree's row says first how much is uncommitted in it: as the view shows, as a file changes in one
    /// inside the folder, and after F5 for one outside it. A pick by the mouse is recorded as a click.
    /// </summary>
    [WindowFact]
    public async Task EachWorktreesRowSaysHowMuchIsUncommittedInItAndFollowsIt()
    {
        await File.AppendAllTextAsync(Path.Combine(project, ".gitignore"), "trees/\n").ConfigureAwait(false);
        TempBrain.CommitAll(project);
        TempBrain.Git(project, "branch", "-M", "main");
        var inside = Path.Combine(project, "trees", "inside");
        var outside = Path.Combine(brain.Root, "outside");
        TempBrain.Git(project, "worktree", "add", "-q", "-b", "inside", inside);
        TempBrain.Git(project, "worktree", "add", "-q", "-b", "outside", outside);
        await File.WriteAllTextAsync(Path.Combine(inside, "one.md"), "One\n").ConfigureAwait(false);
        var window = await Headless.Open(await Launch().ConfigureAwait(false), Path.Combine(brain.Root, "chromium")).ConfigureAwait(false);
        try
        {
            await window.Until("workspace.git.repo", "true").ConfigureAwait(false);
            await window.Press("g", "KeyG", modifiers: 2).ConfigureAwait(false);
            await window.Until(Note("inside"), "1 file uncommitted · worktree").ConfigureAwait(false);
            await window.Until(Note("outside"), "nothing uncommitted · worktree").ConfigureAwait(false);

            await File.WriteAllTextAsync(Path.Combine(inside, "two.md"), "Two\n").ConfigureAwait(false);
            await window.Until(Note("inside"), "2 files uncommitted · worktree").ConfigureAwait(false);

            await File.WriteAllTextAsync(Path.Combine(outside, "three.md"), "Three\n").ConfigureAwait(false);
            await window.Press("F5", "F5").ConfigureAwait(false);
            await window.Until(Note("outside"), "1 file uncommitted · worktree").ConfigureAwait(false);

            await ClickRow(window, "commit").ConfigureAwait(false);
            await window.Until("workspace.records.findLast((record) => record.name === 'change.read')?.source", "click").ConfigureAwait(false);
            Assert.True(window.Exceptions.Count == 0, string.Join('\n', window.Exceptions));
        }
        finally
        {
            await window.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Two worktrees on no branch, deleted at the same commit, are two rows: the keys step through both, one is selected
    /// at a time, and each shows its own story. A merged branch's name heads its lane, and its story says when it merged.
    /// </summary>
    [WindowFact]
    public async Task LanesDeletedAtOneCommitAreRowsOfTheirOwnAndAMergedBranchIsNamed()
    {
        TempBrain.CommitAll(project);
        TempBrain.Git(project, "branch", "-M", "main");
        TempBrain.Git(project, "switch", "-q", "-c", "side");
        TempBrain.Git(project, "commit", "-q", "--allow-empty", "-m", "Side");
        TempBrain.Git(project, "switch", "-q", "main");
        TempBrain.Git(project, "merge", "-q", "--no-ff", "--no-edit", "side");
        TempBrain.Git(project, "branch", "-q", "-D", "side");
        var head = TempBrain.Git(project, "rev-parse", "HEAD").Trim();
        var record = new RepoRecord(brain.Home, Path.Combine(project, ".git"));
        record.Make();
        record.Update((lives) => new RepoLives(lives.Branches, [Gone("first", head), Gone("second", head), Gone("second", head)]));
        var window = await Headless.Open(await Launch().ConfigureAwait(false), Path.Combine(brain.Root, "chromium")).ConfigureAwait(false);
        try
        {
            await window.Until("workspace.git.repo", "true").ConfigureAwait(false);
            await window.Press("g", "KeyG", modifiers: 2).ConfigureAwait(false);
            await window.Until("document.querySelectorAll('.row.rail[data-kind=\"deleted\"]').length", "3").ConfigureAwait(false);
            await window.Until("new Set([...document.querySelectorAll('.row.rail')].map((row) => row.dataset.key)).size === document.querySelectorAll('.row.rail').length", "true").ConfigureAwait(false);
            for (var at = 1; at <= 4; at++)
            {
                await window.Press("j", "KeyJ").ConfigureAwait(false);
                await window.Until("[...document.querySelectorAll('.row.rail')].map((row, at) => [row.getAttribute('aria-selected'), at]).filter(([selected]) => selected === 'true').map(([, at]) => at).join()", at.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            }

            foreach (var name in new[] { "first", "second" })
            {
                await window.Eval($"[...document.querySelectorAll('.row.rail')].find((row) => row.querySelector('.rail-name')?.textContent === '{name}').click()").ConfigureAwait(false);
                await window.Until("document.querySelector('.ws-change .pane-title')?.textContent", name).ConfigureAwait(false);
            }

            await window.Until(Note("side"), "merged · branch deleted").ConfigureAwait(false);
            await ClickRow(window, "merged").ConfigureAwait(false);
            await window.Until("/^Merged, .*Branch deleted, at a time nothing saw$/s.test(document.querySelector('.ws-change-story')?.textContent.trim())", "true").ConfigureAwait(false);
            Assert.True(window.Exceptions.Count == 0, string.Join('\n', window.Exceptions));
        }
        finally
        {
            await window.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Clicks the first row of <paramref name="kind"/>, brought into view first: the tests' window is low.</summary>
    private static async Task ClickRow(Headless window, string kind)
    {
        var row = $".row.rail[data-kind=\"{kind}\"]";
        await window.Eval($"document.querySelector('{row}').scrollIntoView({{ block: 'nearest' }})").ConfigureAwait(false);
        await window.Click(row, 1).ConfigureAwait(false);
    }

    private WorktreeLife Gone(string name, string head) =>
        new(Path.Combine(brain.Root, name), null, head, null) { Deleted = true };

    private static string Note(string lane) =>
        $"[...document.querySelectorAll('.row.rail')].find((row) => row.querySelector('.rail-name')?.textContent === '{lane}')?.querySelector('.rail-note').textContent";
}
