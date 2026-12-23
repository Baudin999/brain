# A workspace

This file covers a workspace: one project folder, with its file tree, a reader that follows the disk live, git's changes
drawn in place, a git pane to stage, commit and push, and terminals. A workspace is a brain code session's folder, shown
in brain code's window. It says how a workspace is served, what it reads and writes, its keys, how it is built from
commands and plugins, and what it records about its own speed. brain's own window is in [window.md](window.md), and
brain code's in [brain-code.md](brain-code.md).

## A session's folder

Each session of [brain code](brain-code.md#a-sessions-folder-its-workspace) runs in a folder, and that folder has its
workspace: its file tree on the left and its open files on the right, as tabs, live as files change on disk. Sessions in the
same folder share one workspace. brain code shows it in a tab of its own, or beside the conversation; there is no
window of a workspace's own.

## Its server

Each workspace runs its own server, [`brain workspace --serve <path>`](cli.md#brain-workspace), a process of the same
binary, apart from brain code's. brain code starts it in the background the first time it shows the folder, with its
output in the data repo's `cache/workspace/<id>/serve.log`. It serves only its folder on a free port of 127.0.0.1, and
ends a few seconds after nothing shows it.

The server opens no window. brain code's server, with the key in the workspace's `cache/workspace/<id>`, asks it for a
launch, naming brain code's origin, and brain code's window opens the workspace's page in a frame on it. From then on
only that origin may frame the page. Like brain serve, the server takes calls only from its frame's session, which the
frame trades for the launch code once; brain code's window itself reads nothing of the folder. It writes nothing but
what the git pane asks of git, a stage, an unstage, a commit and a push, and what is typed into a terminal.

## Reading

The tree lists a folder's entries once it is open, folders first, without `.git` and, in a git checkout, without what
git ignores. The reader draws markdown as brain's window does, mermaid diagrams included, and follows a link to another
file. Code and other text read plain, in the monospace font with their line numbers, and with no colour by keyword. A
binary file, or one over 2 MB, says so in place of its text. The server watches the folder through the system's file
events, inotify on Linux, and never polls; the tree and the open files follow what changed.

A file opens as a buffer, shown as a tab in a row across the top of the reader, in the order they were opened. Opening a
file that has a buffer makes it current and never opens a second. A buffer is read only, keeps its own scroll position
and lives as long as the workspace's frame does. A file gone from disk keeps its tab, and the reader says so.

## Terminals

A terminal is a buffer of the opened project, not of a session: `t` opens a new one as a tab beside the files, every
time, and the tabs' keys reach it as they reach a file. Its shell is the user's login shell, `bash -l`, started in the
project's folder on a real terminal the workspace's server holds, with `TERM=xterm-256color`. Every window of the
project may listen to a terminal and type into it, and one that listens late is told the last 64 KB it said. Closing
its tab ends its shell, and every shell ends when the server does; a terminal does not survive the server yet. The
agent never types into one, and it is the user's own: it takes no build slot.

A shell wants every key, so while a terminal is current it has the keys: everything goes to the shell but `Alt+Escape`,
which leaves it for the tree, and `Alt+]` and `Alt+[`, which step to the next and the previous tab. brain code's own Alt
keys, as `Alt+C`, go to the shell too. `Tab` from the tree goes back in. The window draws it with xterm.js, mounted once
per terminal and kept with its scrollback as its tab comes and goes, in the `--terminal-*` tokens of `tokens.css`. It
draws with xterm's WebGL renderer, since its DOM renderer writes inline styles the page's policy refuses; without WebGL
the text shows without its colours.

A terminal may open with a chain of commands, which [`brain execute`](cli.md#brain-execute) gives and brain code's
window hands the workspace at your press of Run, as the arguments of `terminal.open`. Its login bash runs them one at a
time, each as bash runs a line typed, printing each before it runs, and stops at the first that exits other than 0.
Then a new login shell starts in its place: it runs your login profile again and keeps the folder and the exported
variables the commands left, but not their plain shell variables, functions or aliases. A command that ends the bash
that runs them, as `exit` or `exec` does, ends the chain at that command, and no new shell starts. Ctrl+C stops the
command that runs and ends the chain with exit code 130, and the shell stays. Closing the tab before the chain ended
tells brain code's window the run stopped. Once the chain ended the terminal's stream says
the command it ended on, its exit code and its last 40 lines of output, without their escapes, and the workspace tells
brain code's window.

A terminal runs a shell, so its calls answer only the workspace's own page: they need the page's session, a POST names
the page's origin, and a call the browser marks as coming from any other page, brain code's window included, is
refused. The host, brain code's window, executes a command in the workspace only by a message to its frame: the
workspace takes one only from the window that frames it, at the origin the browser says frames it, and only a command a
plugin lets the host execute. `terminal.open` is the one.

## Keys

Everything is a key. `/` opens the bar, which finds files and commands alike, each command with its key. The keys work
while the workspace has the focus; then its panes carry the focus line, and while brain code's conversation has it, none
does. A key with Alt the workspace does not bind is brain code's: `Alt+C`, `Alt+W`, `Alt+V` and `Alt+T` work from the
workspace too (see [brain-code.md](brain-code.md#keys)).

| Where | Key | What it does |
|---|---|---|
| tree | `j`, `k` | move |
| tree | `l`, `h` | open and close a folder |
| tree | `Enter` | open a folder or a file |
| reader | `j`, `k`, `Space`, `u`, `g`, `G` | scroll |
| reader | `n`, `N` | step through its links |
| reader | `Enter` | follow a link |
| tree, reader | `]`, `[`, `1` to `9` | the next and the previous tab, or the tab by its place |
| tree, reader | `x` | close the tab |
| tree, reader | `t` | open a new terminal |
| a terminal | `Alt+Escape` | leave it for the tree |
| a terminal | `Alt+]`, `Alt+[` | the next and the previous tab |
| anywhere | `Tab` | move between the panes |
| anywhere | `Backspace` | open the file before |
| anywhere | `Ctrl+B` | show or hide the tree |
| anywhere | `F5` | read the files again |
| anywhere | `F3` | show the probe |
| anywhere | `Alt+D` | switch the open file to its diff, and back |
| anywhere | `Ctrl+G` | open the git pane |
| anywhere | `Alt+S` | stage or unstage the file open |

## Git

In a git checkout the workspace shows what is uncommitted against HEAD: staged and unstaged changes together, and the
files git does not track yet. The tree colours each changed file by its state, added, changed, deleted or untracked, a
folder that holds changes in theirs, and lists a deleted file where it was.

Code has no colour by keyword, so the colour in the open file is git's: a changed or added run of lines takes its
state's wash behind the text and a bar in the margin, a changed paragraph, heading, list item, table, quote or code
block of markdown is coloured whole, and a line marks where lines were removed. `Alt+D` switches the file to its diff,
its removed lines read in place, and back; reading stays the default. A deleted file has nothing left to read, so it
opens on its diff, every line removed.

`Ctrl+G` opens the git pane under the tree:

- `j` and `k` move over the changed files;
- `s` or `Space` stages or unstages the whole file;
- `Enter` opens it;
- `c` puts the keys in the message, where `Enter` commits what is staged and `Esc` goes back;
- `C` commits and `P` pushes.

`Alt+S` stages or unstages the file open from anywhere. A commit takes only what the pane shows: in a workspace over one
folder of a large repo, what is staged outside the folder stays staged and out of the commit. A push sends only the
current branch to its upstream and never forces. A commit or a push git refuses says why in the pane.

The colours, the pane and the open file's marks follow the disk, git's index and its refs through the same watch, never
by polling: the watch takes a change to the index, HEAD or a ref as git moving, and watches a worktree's common git
folder beside the root. The colours are the `--git-*` tokens of `tokens.css`, a mark and a wash for each state, and
follow the Omarchy theme.

## How it is built

The workspace is built of five things:

- the workspace, which holds all its state;
- commands, each a name, a title, a budget and a run against the workspace;
- the keymap: a key, the focus it applies in and a command;
- views, which draw from the state with lit-html and never change it;
- plugins, which register commands, keys, views, renderers and kinds of buffer, as a file and a terminal, and say which
  of their commands the host may execute.

A key, the bar, a click, a link, a change on disk and the host's message all end in executing a command. The tree, the
reader, the bar, the probe, git and the terminals are plugins, and plugins come only from this codebase. A plugin can
also say what a path is, as git says changed, add entries a folder no longer holds, as git adds a deleted file, and
mark the open file's lines.
## Records and budgets

Every command executed is a record: its name, its arguments, its source, how long it took until the change was on
screen, its outcome, and whether it went over its budget.

| What | Budget |
|---|---|
| a key | paints within one frame |
| a file opens | within 100 ms |
| the tree shows | within 200 ms |
| git's status | within 200 ms |
| a file's diff | within 100 ms |
| a commit, a push | none: they wait on hooks and the network |

The server records each file read, folder listing, watch event and git call the same way, and once a minute the CPU it
used, over budget past 1 percent of a minute in which the workspace made no call. The records go to the data repo's
`perf/workspace/`, a JSON line each in a file per day and workspace, kept 14 days and out of git; they never leave the
machine. `F3` shows the last five seconds of them in the probe, the one brain's window shows its frame times in.

## Related

- [window.md](window.md): brain's window, and the Stylebook a workspace shares.
- [brain-code.md](brain-code.md): brain code's window, which shows a session's folder as its workspace.
- [cli.md](cli.md#brain-workspace): the server's command.
