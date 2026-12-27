# Install, update and uninstall

This file covers getting brain onto a machine and off it again: prerequisites, a first install and a restore after a
wipe, what `./install.sh` and brain's installer do, its three sections and every change it makes, the restart of a
running window, backups and the install record, publishing after a change, the Gmail connections,
[`brain uninstall`](cli.md#brain-uninstall), and developing brain itself. Where everything lands on disk is in
[graph.md](graph.md#layout).

## Prerequisites

- bash 3.2 or newer, git, jq and the claude CLI.
- The .NET 10 SDK, to build brain: https://dotnet.microsoft.com/download. A Native AOT build, the default, also needs a
  C toolchain.
- A Chromium-family browser. The installer is a window, and so is brain's own, where you answer every graph write
  (see [window.md](window.md#the-browser)).

Linux, macOS with its stock bash 3.2, and WSL are supported, with or without systemd. On Windows, clone brain inside
WSL, not under `/mnt`, and run claude from WSL. `./install.sh` stops on Windows itself, and warns when a WSL checkout
is under `/mnt`, where builds and hooks are slow and links may not work.

Each check names every missing prerequisite before it stops, so one round of installs fixes them all. `./install.sh`
checks bash, git and the .NET SDK of the target framework. The installer's window checks git, jq and the claude CLI,
and installs nothing until they are there.

## A first install, and a restore after a wipe

```
git clone https://github.com/Baudin999/brain.git ~/Projects/brain
git clone <your private data remote> ~/.local/share/brain    # restore only; skip on a first install
~/Projects/brain/install.sh
```

There is no flag to clone the data. It becomes the agent's memory with your authority, so an install step that loads
someone else's data would be prompt injection.

## ./install.sh and the installer

`./install.sh` checks the prerequisites, builds brain's installer, a quick JIT build of `src/installer`, and starts it.
The installer opens one window on 127.0.0.1, drawn from the stylebook every brain window shares, and that window is the
only way to install brain. Everything it shows comes from one query, and everything it changes is a command you give
it there. Nothing changes before you press continue.

The window has three sections, which `1`, `2` and `3` reach:

1. **Build.** brain, and every plugin under `src/plugins/` that holds one project, each with its live progress and its
   last lines. A new plugin needs no change to the installer. Native AOT is on by default: one self-contained native
   binary per target. Off, it builds JIT, as `scripts/build.sh` does. `cache/publish/build.kind` says which kind is
   there, and a build of the other kind empties the folder first. The build stamps `cache/publish/source.stamp` with
   the hash of the source it was built from, plus ` aot` for an AOT build, which is how brain code and a restarted
   window tell a new build.
2. **Settings.** What brain is: that Claude Code, in every project, then starts as brain's open agent, which talks
   with you and sends closed agents to build, and never writes code itself; that brain is a beta under development;
   and what it costs: the installed settings default to Opus, and every graph write calls a Sonnet judge. Then the
   choices:
   - user or development: development links the harness parts you pick to this checkout, the rest to the installed
     harness;
   - the permission mode Claude Code starts in, for `permissions.defaultMode`. A first install offers the mode your
     settings.json sets now, but never `auto`: `auto` is yours to pick, never a default;
   - where your personal files go, the data repo, `BRAIN_HOME` or `~/.local/share/brain` by default. A data repo
     anywhere else goes into the installed settings.json as `env.BRAIN_HOME`, so Claude Code finds it. Your own shell
     needs `export BRAIN_HOME=<dir>` too, and the install says so;
   - replace or keep, where a CLAUDE.md or settings.json of your own stands, your edit of brain's settings.json
     included. Replaced, yours is backed up for the uninstall. Kept, the window says what brain then lacks. Continue
     waits until you answered.

   Below the choices it shows every change on disk, each with its diff, or the whole new file where nothing stood. A
   link that changes target, or a copy that becomes a link, says so in words. Last it names every target already in
   place, says that editing the installed harness is at your own risk, since installing again overwrites it, and that
   `brain uninstall` puts everything back.
3. **Gmail.** The guided setup of the read-only Gmail connections, below.

Continue, or Enter, builds what is not built yet, makes every change, registers each Gmail connection that works,
restarts a running window of this brain on the new build, and stores every choice. While it runs, the continue shows the
step it is on and where each build target stands. When it cannot start, the reason shows beside it, and a replace or
keep still to answer is brought into view. Enter in a text field, on a summary, a select, a link or a button belongs to
that element; from anywhere else, a file field included, it is continue. It makes the changes you continued on and no
others: when they moved during the build, such as a CLAUDE.md of your own that appeared, it makes none and shows them
again. No choice changes while a build or an install runs. Closing the window lets a running install finish, and the
installer exits non-zero when the install failed or you stopped it with Ctrl-C. A choice or a command refused while a
Gmail login waits on Google says so and names the "Cancel the login" button of the Gmail section. After a successful
install the continue is replaced by a Done block: open a new terminal, run `claude` in any project, `brain ui` opens
brain's window and `brain code` opens brain code, plus the `export BRAIN_HOME=...` line when the data repo is not at the
default.

### The stored choices

The installer stores every choice in `${XDG_CONFIG_HOME:-~/.config}/brain/install.json` the moment you make it, and each
Gmail connection's name, address and project ID the moment you give them, so a second `./install.sh` opens on them, also
after an install that failed or that you left. The install stores them all again at its end, the ones this machine
suggested included. `--settings <path>` reads and writes another file. A flag presets one value over the stored ones, and
`./install.sh --help` names them all:

| Flag | What it presets |
|---|---|
| `--user`, `--development` | user or development |
| `--harness-parts <list>` | the parts development links to this checkout, comma-separated from `CLAUDE.md`, `agents`, `hooks`, `skills`, or `none` |
| `--permission-mode <mode>` | `default`, `acceptEdits`, `plan`, `auto`, `dontAsk` or `bypassPermissions` |
| `--data <dir>` | the data repo |
| `--replace-claude-md`, `--keep-claude-md` | replace or keep your own CLAUDE.md |
| `--replace-settings`, `--keep-settings` | replace or keep your own settings.json |
| `--aot`, `--jit` | the kind of build |
| `--gmail <list>` | the Gmail connections, comma-separated, each `name`, `name:address` or `name:address:project-id` |

install.json holds choices only, never a secret. The installer keeps its window's own files, its key, launch files,
browser profile and log, in `${XDG_STATE_HOME:-~/.local/state}/brain-installer`, never in the data repo, which may not
exist yet.

### The installed harness

Everything brain puts in Claude Code's config directory, `CLAUDE_CONFIG_DIR` or `~/.claude`, is a link, but
settings.json, which it writes. The links go to the installed harness:

- When `../share/brain/harness` exists beside the binary, a package put it there, such as `/usr/share/brain/harness`
  under pacman or `$(brew --prefix)/share/brain/harness` under Homebrew, and brain links to it.
- Otherwise the binary is bare: brain unpacks the harness it carries into the data repo's gitignored `cache/harness`
  and links to that. A build from this checkout is bare too. Nothing generated lands in git.

### Every change it makes

- `CLAUDE.md`, a link to the harness's CLAUDE.md.
- `settings.json`: the harness's settings.json, then `BRAIN_HOME/harness/settings.json` when it exists, then the
  permission mode. Objects merge and lists append. Every PreToolUse command hook runs through `hooks/refusal.sh`, once,
  so each refusal lands in the usage log. Every hook command runs from the real config directory: the `~/.claude/` the
  harness writes becomes `CLAUDE_CONFIG_DIR` when it is set. The harness's settings.json is what makes Claude Code
  start as the open agent: it sets `agent` to `brain` and `model` to Opus, and turns Claude Code's auto-memory off, so
  the graph is the only memory.
- Each child of the harness's `hooks`, `skills` and `agents`, one link each, so `skills/synced` and anything else
  Claude Code manages stays put.
- `~/.local/bin/brain`, a link to `bin/brain`, when the binary was built from a checkout.
- An empty data repo at `BRAIN_HOME`, with `graph/personal`, `graph/global` and `voices`, made with `git init`. An
  existing `BRAIN_HOME` is never touched, so a data repo cloned there first is kept and used.
- Each child of `BRAIN_HOME/harness/hooks`, `skills`, `agents` and `rules`, linked the same way, and
  `BRAIN_HOME/harness/guard` linked to `~/.config/brain/guard`. This is where a machine's own rules live, such as CPU
  pinning, so they survive a reinstall without shipping in this repo.
- The files of the embedding model the data repo's `settings.json` names, each from the url its profile pins, into the
  model's own directory under `cache/model`. The install shows the size and every url first. Each file must match its
  pinned SHA-256, or nothing is kept and search ranks by keywords. `BRAIN_MODEL_URL` serves the same files from a mirror
  at the same paths, over http, https or file; the hashes stay pinned. A model file at the top of `cache/model`, where
  an install before each model had its own directory put it, moves into its model's directory, so it does not download
  again; any other file there is removed.

The judge reads its rules from the installed brain skill, in the config directory, so it works from a package and from
a bare binary alike.

### Restarting a running window

Last, the install restarts a running window. When a `brain serve` of `BRAIN_HOME` answers on `BRAIN_PORT`, `brain ui --restart`
asks it to restart. It starts its successor on this build, in its own directory and project, and the window that is
open moves onto the successor in place, so it is the same window on the new build and no second one opens. Only when
no window was open does the successor open one. Every write waiting for your answer stays waiting and shows in the
window, and a `brain land` blocked on one keeps waiting for it. When no window server runs, none starts.

It runs from a Claude Code session too: the successor is a child of the old server, never of the session, and the call
carries nothing that shapes it. When the window cannot restart, such as a `brain serve` from before this step existed,
the install's log says so, with the one command that fixes it, such as `kill <pid> && brain ui`.

### Backups and the record

Whatever of yours stood in the way moves to `backups/pre-install-<epoch>/` in the config directory, and nothing of
yours is deleted. What was brain's, such as a link brain made, is replaced without a backup, so a backup directory
holds only what was yours. Each install records what it made, the directories it created and what it backed up in
`backups/brain-install.tsv`. A second install on the same choices changes nothing. `CLAUDE_CONFIG_DIR`, `LOCAL_BIN`,
`BRAIN_HOME`, `XDG_CONFIG_HOME` and `XDG_STATE_HOME` move the targets, which is how `tests/drill.sh` installs into temp
dirs.

## Publish after a change

`scripts/publish.sh` is the update: after a pull, or after a change has landed, it rebuilds brain and every plugin,
makes the changes, registers again and restarts the window, on the stored choices, without a press. It starts the same
installer with `--publish`, and its window shows the run. When a choice is still yours to make, such as replace or
keep a CLAUDE.md that appeared since, it runs nothing and waits for your continue. With no stored choices it opens as a
first install.

`scripts/build.sh` only builds the CLI, JIT, into `cache/publish`, for development and the gate. It installs nothing.

## Gmail

The Gmail section is optional: brain works without Gmail, and the install goes on without a connection. Run
`./install.sh` again to connect an account later. It sets up each read-only connection, a
[brain-gmail](../src/plugins/gmail/README.md) server for one
account. A connection has a local name of your choosing, in lowercase and hyphens: `work` becomes the scheme
`gmail-work` and the server `brain-gmail-work`. It is for one Google account, by its address, and its OAuth client
lives in one Google Cloud project, by its ID, such as `example-project-123456`: the ID, not the project's name. The form
that adds a connection asks for all three; the project ID can follow when you have no project yet.

Every Cloud console page the section opens carries `authuser=<address>&project=<project id>`, so the browser opens it
as that account on that project, whichever account it signed in first and whichever project was selected last. The
address is used, not the account's number, because the number changes as accounts sign in and out.

Each connection lists its stages, each done, failed, next or still to come, says in words what to do now, and shows
the controls of each stage not done yet:

1. **Google account and Cloud project.** No project yet: the section opens the page that creates one, as the account.
2. **OAuth client.** It opens each console page in turn and says what to click there: enable the Gmail API, set up the
   consent screen, allow `gmail.readonly`, create a Desktop app client. It takes the client as the JSON Google lets you
   download, or as the client ID and secret pasted into two fields. It refuses a client ID that is not a Google client
   ID, digits, a dash and more ending in `.apps.googleusercontent.com`, and an empty or placeholder secret, before any
   login. When the JSON names its project, it must be the connection's. The client is kept in its token file the
   moment you give it, before any login, so an install left before the login opens past this stage. A client other
   than the one a login used drops that login, since Google gave its token to the other client.
3. **Log in.** It opens Google's consent page with `prompt=select_account consent` and `login_hint=<address>`: Google's
   account chooser shows with the account picked, and you can still switch. It asks for `gmail.readonly` only and
   refuses a login that Google granted more. Before storing the token it reads Gmail's profile: a login as another
   account, or as an address another connection holds, stores nothing and says which account Google used and how to
   pick the other. A profile that does not answer stores nothing either: with the Gmail API not enabled, the section
   names the page that enables it, as the account, and you log in again.
4. **Gmail reads.** It makes one test call. The Gmail API not enabled opens the enable page Google's error names, as
   the account, and you press done once it is on. A scope not granted runs the consent again. A revoked or expired
   token logs in again.
5. **Registered.** Only a connection that works is registered, each step skipped when it is registered the same already:
   `claude mcp add --scope user brain-gmail-<name> -- <checkout>/cache/plugins/gmail/brain-gmail serve <name>`, and
   `brain connector add gmail-<name> brain-gmail-<name>`. A connection that works before brain is built is registered
   by the install. Whether a connection is registered is read, never remembered: it is when Claude Code's
   `.claude.json` starts this checkout's server for it and brain's `connectors.tsv` names its scheme, so a connection
   registered by an earlier install opens registered.

Each connection can be removed, and removing it removes all of it: `brain connector remove gmail-<name>` and
`claude mcp remove --scope user brain-gmail-<name>`, each only where it is registered, then its token file, then its
entry in install.json. A registration that cannot be removed leaves the connection whole, and a connection the installer
works on, such as one being checked, is refused before anything is removed. The window asks you to confirm before it
removes a connection that holds a kept client, a login or a registration; only one with nothing but its name, address
and project, such as a mistyped one, goes at once.

When Google refuses a login on its redirect, the section says what the error means and opens the page that fixes it:
`access_denied`, you pressed Cancel or the app is in Testing without the account as a test user; `org_internal`, an
Internal consent screen and an account outside its organisation; `admin_policy_enforced`, a Workspace admin that does
not let apps read mail; `invalid_client`, a client ID Google does not know. Google shows some of these on its own error
page and never sends the browser back. While a login waits, the section lists them with the page that fixes each, and
the login can be cancelled, which frees the section and names `invalid_client` as the likeliest cause. A login that does
not come back within ten minutes ends the same way.

The installer opens each Google page in your own browser, with `xdg-open`, or `open` on macOS, or the program
`BRAIN_OPEN` names.

The secrets stay in `${XDG_CONFIG_HOME:-~/.config}/brain/gmail/<name>.json`, mode 0600 in a directory of mode 0700:
the client id and secret, the refresh token once a login got one, the address it read and the project ID. They are never
in install.json and never in git. install.json keeps each connection's name, address and project ID, which are not
secrets.

An install from before kept them in `${XDG_CONFIG_HOME:-~/.config}/brain-gmail`. The Gmail section says what continue
moves. After the build and the changes, the install writes each file whole in the new directory, then removes the old
one, and removes the old directory once it is empty. No account logs in again. When both directories hold an account of
the same name, the new one is used, the old one stays, and the section and the log say so until you delete it. Changing
that connection's Cloud project or removing it deletes both, so the old login does not come back: the section says so
before, the confirm of a removal names the old file, and the log names each file deleted. A file the two directories
share through a symlink is one file, in the new directory's place, and the move leaves it. Restart the Claude Code
sessions open during the move, since their Gmail server still looks in the old directory.

The installer opens on every connection with a token file, also one install.json does not name. What install.json lacks
of one, its address or its project ID, it takes from the token file; opening writes nothing. A login writes the project
ID into the token file. A connection whose client is kept never asks for a client again.

## Slack

The install builds [brain-slack](../src/plugins/slack/README.md), the read-only Slack server, into
`cache/plugins/slack/brain-slack`, as it builds every plugin. The installer has no Slack section: log a workspace in and
register its scheme with the two commands of its [README](../src/plugins/slack/README.md#log-in-a-workspace). The token
stays in `${XDG_CONFIG_HOME:-~/.config}/brain/slack/<workspace>.json`, mode 0600 in a directory of mode 0700, outside
every git repo. `brain uninstall` leaves it there.

## Uninstall

`brain uninstall` reads the install record, says what it will undo and asks `Do you want to continue? [y/N]`; `--yes` answers yes. It removes every link brain
made that still points where brain pointed it, and every file or directory brain wrote that still holds what brain
wrote, the unpacked harness included; one you edited since moves to `backups/uninstall-<epoch>/`, so no edit is lost.
It removes the embedding model and puts back every file of yours as it was before brain. A later backup of it, such as
your edit of brain's settings.json that a reinstall replaced, stays in `backups/`, and the uninstall names where. Then
it removes the record, every backup directory left empty and every directory brain created that is empty, so an
uninstall that put everything back leaves no `backups/` behind. It never touches the data repo's graph, and says where
it is.

## Developing brain

Pick development in the installer's settings, or run `./install.sh --development`. It links the parts of the harness
you pick, CLAUDE.md, agents, hooks and skills, all of them by default, to this checkout, and the rest to the installed
harness. It is the same install, so one install record and one `brain uninstall` cover it all.

A change to a linked part goes live when it lands on the default branch. Build it in a worktree like any other change
(see [gates.md](gates.md)). settings.json is written from the checkout's `harness/settings.json`, not linked, so the
tracked file never changes: run `scripts/publish.sh` after it does, and after a new child of `hooks`, `skills` or
`agents`. A publish keeps each part where it links. To switch a part back to the installed harness, pick it off in the
settings, or pick user. Commit the data with `git -C` on `BRAIN_HOME`.

## Packages

A package manager, pacman or Homebrew, puts a binary and its harness on the machine and runs nothing per user, and the
installer runs from a checkout only. Run `brain uninstall` before you remove brain's package, so it takes brain out of
your config directory.

## Related

- [graph.md](graph.md#layout): the layout of this repo and of the data repo.
- [gates.md](gates.md): the gate and the guard.
- [search.md](search.md#the-embedding-model): the embedding model the install downloads.
- [cli.md](cli.md#brain-uninstall): `brain uninstall`, with its flag.
- [src/plugins/gmail/README.md](../src/plugins/gmail/README.md): the Gmail server.
- [src/plugins/slack/README.md](../src/plugins/slack/README.md): the Slack server, with its login.
