---
kind: idea
subjects: [git, brain-code, workspace, worktrees]
named-by: user
born: 2026-11-04
session: 812f9ff1-d454-4044-831e-354cf3c8e7cb
---
# Git is a view of its own in brain code, beside the chat and the workspace, and it holds the railroad and committing

brain code has three views of a session: the chat, the workspace and git. Each is a tab in the strip at the window's side. Side by side shows the chat with either the workspace or git, and the tabs select which. On a smaller screen the user toggles between the three, one at a time. In the user's words: "Working with git is not 'just a side bar' it is an integral part of the experience."

## The railroad

The railroad shows how the work came together: what was rebased and merged onto what, the names of the branches and the worktrees that belong to them, and when a branch or a worktree was deleted. It is not a feature apart. It is the part of the git view that everything else is picked from. Picking a commit shows its files and their diff. A lane's uncommitted work is its open end, and picking that shows the changes to stage and commit.

We always rebase and land by fast-forward, so the commits alone draw one straight line. The railroad therefore draws each landing as a lane of its own that joins the default branch, with the branch's name. Git's reflog of the default branch keeps the name, the time and the commits of a landing after the branch is gone. Git keeps no record of when a branch or worktree was deleted, and a worktree's rebases go with it. So brain records these itself as it sees them happen. What happened before that, or while nothing watched, shows without a time instead of with a guessed one.

## Committing

Staging is moving a file between two lists: left is unstaged, right is staged, with the message and its buttons under them and the diff beside them. The diff is a real diff in the file: removed lines red, added lines green, inline among the unchanged lines. Whole files are enough, so nothing stages a hunk or a line: the user no longer writes code. A commit takes only what is staged.

The remote area shows the branch and its upstream, the commits a push would send, those behind, and push. Push sends only the current branch to its upstream and never forces. Pull and fetch wait for their own design, since a pull can conflict.

## Worktrees

Switching worktree moves only the workspace and git, never the session. The project is always the root of the project, and conversations work from that root. The user switches when he wants to see what an agent is doing in its worktree.

## Rollback

Rollback discards a file's uncommitted changes, reverts a commit with a new commit, or resets the branch to an earlier commit. A reset goes only over commits that were never pushed, and shows what goes before the user confirms.

## Changes in the workspace

The workspace shows what changed by colour. Changed means uncommitted against HEAD: staged and unstaged together, and untracked files. The tree colours each changed file by its state. In a file, the background of the changed text itself is coloured, in code and in rendered markdown alike, where a changed paragraph or block is coloured whole. In the user's words: "This is visual! We do not have syntax highlighting like other IDEs, so these visual cues are different."

The workspace "should be ready for mono repos which can get huge", so status, diff and commit stay scoped to the workspace's root, even when it is a subfolder of its repo. Added, changed, deleted and untracked are tokens in the shared stylebook.

## Edges
- refines -> workspace-reading
- part-of -> brain-workspace
- part-of -> brain-code
- respects -> stylebook
- relates-to -> landing-asked-of-git
- respects -> global:always-rebase
