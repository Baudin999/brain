# The gate, and how work lands

This file covers how a change to this repo is checked and how it reaches the default branch: the gate,
`tests/run.sh`, and what it runs; the guard every dotnet call goes through; the builder and validator who build and
land work; and the immediate agent for a small change made in place. The project-specific rules for each role are in
[BUILDER.md](../BUILDER.md) and [VALIDATOR.md](../VALIDATOR.md), and the roles themselves in `harness/agents`.

## The gate

```
tests/run.sh
```

It runs, and exits non-zero on any failure of:

- shellcheck on every shell script;
- a build that must report 0 warnings;
- the tests;
- the CLI against an empty temp data dir;
- the hooks' tests, `tests/hooks.sh`;
- the wipe drill, `tests/drill.sh`, which clones this repo, installs it into temp dirs and checks the result.

Two of the tests hold the window's style:

- `StyleTokenTests` fails on a raw color, named colors included, font size or radius in any sheet of brain's window or
  a workspace's but `tokens.css`, and in any style their scripts set.
- `ComponentPlacementTests` fails on a sheet other than `components.css` that sets more than a component's place: its
  margin, flex, grid, position, size or display. It also fails on a control, a link, button, field, summary or element
  in a control's role or reached by its tabindex or its onclick, whose class names no component of `components.css`.

The unit tests build their environment through `tests/Brain.Tests/TempBrain.cs`, and the scripts set `BRAIN_HOME` to a
temp dir. Nothing touches the real graph, and the gate never calls the judge.

## The guard

Run dotnet only through `scripts/dotnet-guard.sh`; `tests/run.sh`, `scripts/build.sh` and the installer call it themselves. It runs `dotnet`
itself, giving build, test and publish two MSBuild nodes, no node reuse and no shared compiler server, so nothing
outlives the command. When `${XDG_CONFIG_HOME:-~/.config}/brain/guard` is executable it runs
`guard dotnet <args>` instead, so a machine can pin or lock its builds without this repo knowing. The install links
that file from `BRAIN_HOME/harness/guard` (see [install.md](install.md)).

## The runners

GitHub Actions builds brain and each connector on the public mirror, https://github.com/Baudin999/brain, for Linux x64
and macOS arm64, since Native AOT cannot compile for another operating system. Every push that a workflow covers runs
it:

- `brain.yml` runs on every push: the gate above, then the CLI.
- `gmail.yml` and `slack.yml` each run when their connector, its tests or what it builds on changes: the connector's
  tests, then its binary.

All three call `build.yml`, which holds the steps they share. It runs the check, publishes the program as Native AOT and
uploads it as the artifact `<name>-linux-x64` or `<name>-osx-arm64`, a tar.gz. A second job deletes .NET from a fresh
runner and runs that binary with `tests/smoke.sh`, which fails when .NET is still there. For brain it ranks by meaning
and by words, so ONNX Runtime and SQLite load, stages a write that leaves the graph as it was, and starts `brain serve`.
For a connector it lists its tools as an MCP client does. `tests/model.sh` downloads the embedding model first, at the
hashes brain pins.

A new connector needs a workflow of its own: copy `slack.yml` and change its name, its paths, its project and its tests.

The workflows run nowhere but on GitHub: Forgejo reads the same folder, and there each job's condition skips it.

## How work lands

A builder builds in its own worktree under `.claude/worktrees/<name>`, on a branch from the default branch. It commits
there with the gate green and never merges. A validator, a second fresh agent, then reviews the work adversarially and
fixes nothing itself. It sends its findings back to the builder, and this repeats until the validator is satisfied.

The validator then rebases the branch on the default branch, runs the gate again, fast-forwards the default branch with
`git -C <primary> merge --ff-only <branch>` and removes the worktree. When the rebase conflicts, the validator aborts it
and sends the conflict to the builder, which rebases its own branch, resolves it and reports again. The default branch
carries the work, with no merge commits, and the validator reports the hashes as they landed.

The brain, the open agent, never merges code: it verifies the validator's report. Closed agents write nothing to the
graph. Before it sends a builder or a validator, the open agent runs the readiness check, `brain-ready`, on the exact
brief, and sends only on READY.

This is the builder's and the validator's process, taught by the `brain-developer` skill. No hook enforces it: a hook
that refused work in a primary worktree would impose one way of working on everyone who installs brain. What a hook
does enforce is that a closed agent loads the `brain-developer` skill before its first edit, build, test or commit.

## The immediate agent

A small change, such as a line in a bashrc, files moved around or a quick fix, needs no builder and no validator. For
that you launch the immediate agent yourself: `claude --agent immediate`, or an alias such as
`alias bi='claude --agent immediate'` in your own shell file. It makes the change in place, in the current directory or
wherever you point it, in any repo, and commits it when it is done unless you say otherwise.

It uses no worktree, no validator, no readiness check and no `brain-developer` skill: the developer gate lets a session
of agent type `immediate` through without the skill, and only when you launched it, never as an agent the brain sends.
The open agent never sends it and stays as locked as before. The graph door still refuses its direct writes to the
graph, and the machine's own rules, such as CPU pinning, still bind it.

## Related

- [BUILDER.md](../BUILDER.md) and [VALIDATOR.md](../VALIDATOR.md): what each role must know about this repo.
- [harness/CLAUDE.md](../harness/CLAUDE.md): how the open agent and the closed agents work together.
- [brain-code.md](brain-code.md): how brain code's window shows a builder's and a validator's rounds.
- [install.md](install.md): a development install, and why a harness change goes live when it lands.
