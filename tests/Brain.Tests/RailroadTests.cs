using Brain.Windows;
using Brain.Workspace;

namespace Brain.Tests;

/// <summary>
/// The railroad of a real repo, as the git view draws it: each landing a lane of its own with its branch's name, also
/// once the branch is gone; open branches and worktrees as lanes from where they left the default branch; a merge
/// commit's branch as a lane; and what brain recorded of branches and worktrees, a deletion with its time when it saw
/// it and without one when it did not. A commit's files and patches, and what another worktree has uncommitted, read
/// from the same repo.
/// </summary>
public sealed class RailroadTests : IDisposable
{
    private readonly TempBrain brain = new();
    private readonly string repo;
    private readonly string trees;
    private readonly Records records;
    private readonly RepoRecord record;

    public RailroadTests()
    {
        repo = Path.Combine(brain.Root, "lens");
        trees = Path.Combine(brain.Root, "trees");
        Directory.CreateDirectory(repo);
        TempBrain.CommitAll(repo);
        TempBrain.Git(repo, "branch", "-M", "main");
        records = new Records(new WindowLog(brain.Home, WorkspaceServer.LogDir, "lens", TimeProvider.System), TimeProvider.System);
        record = new RepoRecord(brain.Home, Path.Combine(repo, ".git"));
    }

    public void Dispose() => brain.Dispose();

    [Fact]
    public void ALandingIsALaneOfItsOwnWithItsBranchsNameAfterTheBranchIsGone()
    {
        Land("lens", "Draw the lens", "Test the lens");
        Commit(repo, "On main");
        TempBrain.Git(repo, "branch", "-q", "-d", "lens");

        var rail = Read();

        Assert.Equal(
            ["0 end main", "0 commit On main", "0 landing lens", "1 commit Test the lens", "1 commit Draw the lens", "0 commit start"],
            Rows(rail));
        var lane = Assert.Single(rail.Lanes, (one) => one.Kind == RailLane.Landed);
        Assert.Equal((2, 5, 1), (lane.JoinRow, lane.ForkRow, lane.Column));
        Assert.Equal(["landed", "branch deleted"], lane.Events.Select((one) => one.Kind));
        Assert.NotNull(lane.Events[0].At);
        Assert.Null(lane.Events[1].At);
    }

    /// <summary>A lane that left the default branch where another landed leaves the landing's row, not the commit on that lane.</summary>
    [Fact]
    public void ALandingAfterALandingLeavesTheDefaultBranchAtTheLandingBeforeIt()
    {
        Land("first", "One");
        Land("second", "Two");

        var rail = Read();

        Assert.Equal(["0 end main", "0 landing second", "1 commit Two", "0 landing first", "1 commit One", "0 commit start"], Rows(rail));
        var second = Lane(rail, "second");
        Assert.Equal((3, 0), (second.ForkRow, second.ForkColumn));
        Assert.Equal(1, second.Column);
        Assert.Equal(1, Lane(rail, "first").Column);
    }

    [Fact]
    public void WhatHasNotLandedIsAnOpenLaneFromWhereItLeftTheDefaultBranch()
    {
        var tree = AddTree("prune");
        Commit(tree, "Prune");
        Commit(repo, "On main");
        TempBrain.Git(repo, "branch", "idea", "HEAD~1");

        var rail = Read();

        Assert.Equal(["0 end main", "2 end prune", "2 commit Prune", "0 commit On main", "1 branch idea", "0 commit start"], Rows(rail));
        var prune = Lane(rail, "prune");
        Assert.Equal((RailLane.Open, tree, 5, 0), (prune.Kind, prune.Worktree, prune.ForkRow, prune.ForkColumn));
        Assert.True(rail.Lanes[0].Own);
        Assert.False(prune.Own);
        Assert.Null(Lane(rail, "idea").Worktree);
    }

    [Fact]
    public void ALaneThatGrewFromAnotherLeavesThatLane()
    {
        var tree = AddTree("prune");
        Commit(tree, "Prune");
        TempBrain.Git(tree, "worktree", "add", "-q", Path.Combine(trees, "more"), "-b", "more");
        Commit(Path.Combine(trees, "more"), "More");

        var rail = Read();

        var more = Lane(rail, "more");
        var prune = Lane(rail, "prune");
        Assert.True(more.Top < prune.Top, string.Join('\n', Rows(rail)));
        Assert.Equal(prune.Column, more.ForkColumn);
        Assert.Equal("Prune", rail.Rows[more.ForkRow!.Value].Subject);
    }

    [Fact]
    public void ABranchMergedWithAMergeCommitIsALaneIntoIt()
    {
        TempBrain.Git(repo, "switch", "-q", "-c", "side");
        Commit(repo, "Side");
        TempBrain.Git(repo, "switch", "-q", "main");
        Commit(repo, "On main");
        TempBrain.Git(repo, "merge", "-q", "--no-edit", "side");

        var rail = Read();

        Assert.Equal(["0 end main", "0 commit Merge branch 'side'", "1 merged side", "1 commit Side", "0 commit On main", "0 commit start"], Rows(rail));
        var side = Lane(rail, "side");
        Assert.Equal((RailLane.Merged, 1, 5), (side.Kind, side.JoinRow, side.ForkRow));
        Assert.Equal([RailEvent.Merged], side.Events.Select((one) => one.Kind));
    }

    [Fact]
    public void OlderHistoryWaitsAndALaneThatLeftItHasNoForkYet()
    {
        var tree = AddTree("prune");
        Commit(tree, "Prune");
        Commit(repo, "One");
        Commit(repo, "Two");

        var rail = Read(1);

        Assert.True(rail.More);
        Assert.Equal(["0 end main", "1 end prune", "1 commit Prune", "0 commit Two"], Rows(rail));
        Assert.Null(Lane(rail, "prune").ForkRow);
    }

    /// <summary>A landing's change is all it brought, also while only its newest commit is read, and stays so as older ones are.</summary>
    [Fact]
    public void ALandingCutByTheLimitStillCountsItsChangeFromWhereItBegan()
    {
        var before = Hash(repo, "HEAD");
        Land("lens", "One", "Two", "Three");

        var cut = Lane(Read(1), "lens");
        var whole = Lane(Read(), "lens");

        Assert.Null(cut.ForkRow);
        Assert.Equal((before, before), (cut.From, whole.From));
    }

    /// <summary>
    /// A look that failed saw nothing, so a branch found gone at the next one has no time: it may have gone at any time
    /// since the last good look. A git folder without its HEAD is no repo to git, which fails every look until it is back.
    /// </summary>
    [Fact]
    public void ABranchGoneAcrossALookThatFailedHasNoTime()
    {
        TempBrain.Git(repo, "branch", "spike");
        using var recorder = RepoRecorder.Start(brain.Home, repo, records, TimeProvider.System);
        WaitFor((lives) => lives.Branches.Count == 2);
        var git = Path.Combine(repo, ".git");
        File.Move(Path.Combine(git, "HEAD"), Path.Combine(git, "away"));
        File.Delete(Path.Combine(git, "refs", "heads", "spike"));
        WaitForLooks(git, 2);

        File.Move(Path.Combine(git, "away"), Path.Combine(git, "HEAD"));

        WaitFor((lives) => lives.Branches.Any((life) => life.Deleted));
        var spike = Assert.Single(record.Read().Branches, (life) => life.Name == "spike");
        Assert.Null(spike.DeletedAt);
    }

    /// <summary>With the user's log.showSignature on, git would print what gpg says of a signed commit among the commits read.</summary>
    [Fact]
    public void ASignedCommitReadsLikeAnyOtherWhateverTheUsersConfigSays()
    {
        var gpg = Path.Combine(brain.Root, "gpg");
        File.WriteAllText(gpg, """
            #!/bin/sh
            case "$*" in
                *--verify*) echo "gpg: Good signature" >&2; echo "[GNUPG:] GOODSIG 1 t" ;;
                *) cat >/dev/null; echo "[GNUPG:] SIG_CREATED " >&2; echo "-----BEGIN PGP SIGNATURE-----"; echo "-----END PGP SIGNATURE-----" ;;
            esac

            """);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(gpg, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        TempBrain.Git(repo, "config", "gpg.program", gpg);
        TempBrain.Git(repo, "config", "log.showSignature", "true");
        TempBrain.Git(repo, "commit", "-q", "--allow-empty", "-S", "-m", "Signed");
        Assert.Contains("gpg: Good signature", TempBrain.Git(repo, "log", "-1", "--format=%s"), StringComparison.Ordinal);

        var rail = Read();
        var change = new GitHistory(new GitCalls(repo, records)).Change(null, Hash(repo, "HEAD"));

        Assert.Equal(["0 end main", "0 commit Signed", "0 commit start"], Rows(rail));
        Assert.Equal("Signed", change.Message);
    }

    [Fact]
    public void ALandingTheDefaultBranchNoLongerHoldsIsOpenAgain()
    {
        Land("lens", "Draw the lens");
        TempBrain.Git(repo, "reset", "-q", "--hard", "HEAD~1");

        var rail = Read();

        Assert.Equal(["0 end main", "1 branch lens", "1 commit Draw the lens", "0 commit start"], Rows(rail));
    }

    /// <summary>
    /// A worktree and its branch that are removed while the recorder runs stay on the railroad, with the time each went,
    /// what the branch was rebased onto and its commits, though git keeps none of it.
    /// </summary>
    [Fact]
    public void ABranchAndAWorktreeDeletedWhileBrainWatchesStayWithTheirTimes()
    {
        using var recorder = RepoRecorder.Start(brain.Home, repo, records, TimeProvider.System);
        WaitFor((lives) => lives.Branches.Count == 1);
        var tree = AddTree("prune");
        Commit(tree, "Prune");
        var onto = Commit(repo, "On main");
        TempBrain.Git(tree, "rebase", "-q", "main");
        WaitFor((lives) => lives.Branches.Any((life) => life.Rebases.Count == 1) && lives.Worktrees.Count == 1);
        var before = DateTimeOffset.UtcNow;
        TempBrain.Git(repo, "worktree", "remove", tree);
        WaitFor((lives) => lives.Worktrees[0].Deleted);
        TempBrain.Git(repo, "branch", "-q", "-D", "prune");
        WaitFor((lives) => lives.Branches.Any((life) => life.Deleted));

        var rail = Read();

        Assert.Equal(["0 end main", "1 deleted prune", "1 commit Prune", "0 commit On main", "0 commit start"], Rows(rail));
        var events = Lane(rail, "prune").Events;
        Assert.Equal(["created", "rebased", "worktree deleted", "branch deleted"], events.Select((one) => one.Kind));
        Assert.Equal((onto, tree), (events[1].What, events[2].What));
        Assert.InRange(events[2].At!.Value, before, DateTimeOffset.UtcNow);
        Assert.InRange(events[3].At!.Value, events[2].At!.Value, DateTimeOffset.UtcNow);
        Assert.Equal(events[3].At, rail.Rows[1].At);
    }

    /// <summary>What went while nothing watched is deleted without a time, and its commits show as long as git has them.</summary>
    [Fact]
    public void ABranchDeletedWhileNothingWatchedShowsWithoutATime()
    {
        var tree = AddTree("prune");
        Commit(tree, "Prune");
        using (RepoRecorder.Start(brain.Home, repo, records, TimeProvider.System))
        {
            WaitFor((lives) => lives.Worktrees.Count == 1);
        }

        TempBrain.Git(repo, "worktree", "remove", tree);
        TempBrain.Git(repo, "branch", "-q", "-D", "prune");
        var unwatched = Read();
        using (RepoRecorder.Start(brain.Home, repo, records, TimeProvider.System))
        {
            WaitFor((lives) => lives.Branches.Any((life) => life.Deleted));
        }

        var looked = Read();

        foreach (var rail in new[] { unwatched, looked })
        {
            Assert.Equal(["0 end main", "1 deleted prune", "1 commit Prune", "0 commit start"], Rows(rail));
            Assert.All(Lane(rail, "prune").Events.Where((one) => one.Kind != RailEvent.Created), (one) => Assert.Null(one.At));
        }
    }

    [Fact]
    public void ALandedBranchDeletedWhileBrainWatchesIsMarkedOnItsLanding()
    {
        using var recorder = RepoRecorder.Start(brain.Home, repo, records, TimeProvider.System);
        WaitFor((lives) => lives.Branches.Count == 1);
        Land("lens", "Draw the lens");
        WaitFor((lives) => lives.Branches.Count == 2);
        TempBrain.Git(repo, "branch", "-q", "-d", "lens");
        WaitFor((lives) => lives.Branches[1].Deleted);

        var rail = Read();

        Assert.Equal(["0 end main", "0 landing lens", "1 commit Draw the lens", "0 commit start"], Rows(rail));
        var events = Lane(rail, "lens").Events;
        Assert.Equal(["created", "landed", "branch deleted"], events.Select((one) => one.Kind));
        Assert.NotNull(events[2].At);
    }

    [Fact]
    public void AWorktreeInTheMiddleOfARebaseIsStillOnItsBranch()
    {
        var tree = AddTree("prune");
        File.WriteAllText(Path.Combine(tree, "same.txt"), "theirs\n");
        TempBrain.Git(tree, "add", "same.txt");
        TempBrain.Git(tree, "commit", "-q", "-m", "Prune");
        File.WriteAllText(Path.Combine(repo, "same.txt"), "ours\n");
        TempBrain.Git(repo, "add", "same.txt");
        TempBrain.Git(repo, "commit", "-q", "-m", "On main");
        Git.Run(tree, "rebase", "main");

        var checkouts = WorktreeList.Read(repo, records);

        Assert.Equal(["main", "prune"], checkouts!.Select((checkout) => checkout.Branch));
    }

    /// <summary>The record is the repo's, the same from each of its worktrees, and git in the data repo never sees it.</summary>
    [Fact]
    public void TheRecordIsSharedByTheWorktreesAndIgnoredByGit()
    {
        var tree = AddTree("prune");
        using (RepoRecorder.Start(brain.Home, tree, records, TimeProvider.System))
        {
            WaitFor((lives) => lives.Worktrees.Count == 1);
        }

        Assert.Equal("*\n", File.ReadAllText(Path.Combine(brain.Home, "railroad", ".gitignore")));
        Assert.Equal(["main", "prune"], record.Read().Branches.Select((life) => life.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ARecordThatCannotBeReadIsKeptBesideTheNewOne()
    {
        record.Make();
        var file = Path.Combine(brain.Home, "railroad", WorkspaceServer.Id(Path.Combine(repo, ".git")) + ".json");
        File.WriteAllText(file, "{ broken");

        using (RepoRecorder.Start(brain.Home, repo, records, TimeProvider.System))
        {
            WaitFor((lives) => lives.Branches.Count == 1);
        }

        Assert.Equal("{ broken", File.ReadAllText(file + ".unreadable"));
    }

    [Fact]
    public void ACommitsChangeIsItsMessageItsFilesAndTheirPatches()
    {
        File.WriteAllText(Path.Combine(repo, "Fold.cs"), "one\ntwo\n");
        File.WriteAllText(Path.Combine(repo, "Old.cs"), "gone\n");
        TempBrain.CommitAll(repo);
        File.WriteAllText(Path.Combine(repo, "Fold.cs"), "one\nTWO\n");
        File.WriteAllText(Path.Combine(repo, "New.cs"), "new\n");
        File.Delete(Path.Combine(repo, "Old.cs"));
        TempBrain.Git(repo, "add", "-A");
        TempBrain.Git(repo, "commit", "-q", "-m", "Fold\n\nThe whole story.");
        var history = new GitHistory(new GitCalls(repo, records));

        var change = history.Change(null, Hash(repo, "HEAD"));
        var first = history.Change(null, Hash(repo, "HEAD~2"));
        var lane = history.Change(Hash(repo, "HEAD~2"), Hash(repo, "HEAD"));

        Assert.Equal("Fold\n\nThe whole story.", change.Message);
        Assert.Equal(("t", Hash(repo, "HEAD~1")), (change.Author, change.From));
        Assert.Equal(["Fold.cs changed", "New.cs added", "Old.cs deleted"], change.Files.Select((file) => $"{file.Path} {file.State}"));
        Assert.Equal(["same one", "removed two", "added TWO"], history.Patch(change.From, change.To, "Fold.cs").Lines.Select((line) => $"{line.Kind} {line.Text}"));
        Assert.Null(first.From);
        Assert.Equal(["Fold.cs added", "New.cs added"], lane.Files.Select((file) => $"{file.Path} {file.State}"));
    }

    [Theory]
    [InlineData("HEAD")]
    [InlineData("--output=/tmp/x")]
    [InlineData("")]
    public void AChangeIsNamedByAHashAndNothingElse(string name)
    {
        var history = new GitHistory(new GitCalls(repo, records));

        Assert.False(Assert.Throws<BrainException>(() => history.Change(null, name)).IsFailure);
        Assert.False(Assert.Throws<BrainException>(() => history.Patch(name, Hash(repo, "HEAD"), "x")).IsFailure);
    }

    private GitRailroad Read(int count = 100) => new Railroad(repo, new GitCalls(repo, records), record, records).Read(count);

    /// <summary>Each row as its column, its kind and the lane's name, or the commit's subject.</summary>
    private static IEnumerable<string> Rows(GitRailroad rail) =>
        rail.Rows.Select((row) => $"{row.Column} {row.Kind} {row.Subject ?? rail.Lanes[row.Lane].Name}");

    private static RailLane Lane(GitRailroad rail, string name) => Assert.Single(rail.Lanes, (lane) => lane.Name == name);

    private void WaitFor(Func<RepoLives, bool> seen)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!seen(record.Read()))
        {
            Assert.True(DateTime.UtcNow < until, "the record never said so");
            Thread.Sleep(20);
        }
    }

    /// <summary>Has the recorder look <paramref name="more"/> times more, each for a change to a file that holds refs.</summary>
    private void WaitForLooks(string git, int more)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        var wanted = Looks() + more;
        while (Looks() < wanted)
        {
            Assert.True(DateTime.UtcNow < until, "the recorder never looked");
            File.WriteAllText(Path.Combine(git, "packed-refs"), "# pack-refs with: peeled fully-peeled sorted \n");
            Thread.Sleep(100);
        }
    }

    private int Looks() => records.Since(0).Records.Count((one) => one.Args == "look");

    private string AddTree(string branch)
    {
        var tree = Path.Combine(trees, branch);
        TempBrain.Git(repo, "worktree", "add", "-q", tree, "-b", branch);
        return tree;
    }

    /// <summary>Commits each of <paramref name="subjects"/> on a branch of its own and lands it by fast-forward.</summary>
    private void Land(string branch, params string[] subjects)
    {
        TempBrain.Git(repo, "switch", "-q", "-c", branch);
        foreach (var subject in subjects)
        {
            Commit(repo, subject);
        }

        TempBrain.Git(repo, "switch", "-q", "main");
        TempBrain.Git(repo, "merge", "-q", "--ff-only", branch);
    }

    private static string Commit(string directory, string subject)
    {
        var file = subject.Replace(' ', '-') + ".txt";
        File.WriteAllText(Path.Combine(directory, file), subject + "\n");
        TempBrain.Git(directory, "add", file);
        TempBrain.Git(directory, "commit", "-q", "-m", subject);
        return Hash(directory, "HEAD");
    }

    private static string Hash(string directory, string commit) => TempBrain.Git(directory, "rev-parse", commit).Trim();
}
