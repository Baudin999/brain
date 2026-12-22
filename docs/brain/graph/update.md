---
kind: information
subjects: [update, install]
named-by: user
born: 2026-11-02
session: 84ba6677-c4af-44cf-9737-601ab42eaa05
---
# Updating brain is opening the installer again, which reinstalls on the stored choices

There is no `brain update` command. From a checkout, `scripts/publish.sh` rebuilds brain and every plugin and opens the installer on the stored choices, asking nothing already answered. After pacman or Homebrew put a new binary and harness in place, you open the installer that ships with the package again. Either way it puts every link right, keeps the data repo, offers the permission mode you have and keeps a CLAUDE.md or settings of your own, as `install.json` remembers them. It overwrites any edit to an installed harness file. Getting a new binary is the package manager's job.

## Why
A package manager already knows how to fetch and replace a binary, so brain does not do it twice. One installer that installs and reinstalls is less to learn than two, and `brain update` already changes a node. The user wants a second installation to ask based on the current settings, not from scratch. The user wants editing installed harness files to be at your own risk: whoever edits them should know a reinstall overwrites them, rather than brain merging their edits.

## Edges
- part-of -> install
