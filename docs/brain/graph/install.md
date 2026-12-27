---
kind: information
subjects: [install, window, stylebook, gmail, slack, connectors]
named-by: user
born: 2026-11-02
session: 84ba6677-c4af-44cf-9737-601ab42eaa05
---
# brain installs through one installer window, a wizard of steps that remembers every choice for the next install

The installer is its own program, `src/installer`, and its window is the only way to install brain. It is a window in brain's style, drawn from the shared stylebook, not a terminal UI. Installs are local; brain is not installed on remote servers for now. From a checkout, `./install.sh` builds the installer and opens it, and `scripts/publish.sh` opens it on the stored choices, rebuilds and registers again without asking anything already answered. A packaged install, from the AUR or Homebrew, ships the installer as well.

The window is a wizard: one step per screen, with back and next, never one big page to scroll. Only a list or a diff inside a step scrolls. A step shows only when it is needed:

- What brain is: on a first install.
- Build settings, such as Native AOT, on by default: only when installing from source. A package brings its binaries, so there is nothing to build.
- Your own CLAUDE.md or settings: only when one stands in the way.
- Your choices: user or development, the permission mode, the parts of the harness linked to the checkout, and where personal files go.
- Connectors: none is selected at first, because connectors are optional.
- Gmail and Slack: a step for each one picked. It links to the exact pages where that connector is set up, and its Check button makes one real read-only call. The check says it works, or names what is wrong with a link to the page that fixes it.
- Install, the last step: what will change, the button, and then the live progress of everything the install does, the build included, on that same screen.

Where brain is already installed, the window opens on an overview. It shows what is installed where: the agents, skills, hooks, rules and settings, the program, the graph and the connectors, each by name with its path, where it links to, and whether it is brain's, the user's own or changed since. From there the user updates, changes choices, adds a connector or rolls back. Rolling back is two actions. Undo the last install puts settings, links and choices back as they were before it. Remove brain does what `brain uninstall` does and puts everything back the way it was before brain. Neither touches the graph. Going back to an older version of brain is the package manager's job, or git's from source.

Every choice is stored in `~/.config/brain/install.json` the moment the user gives it, so a second install opens on the current choices, even after an install that failed or was left halfway. A Gmail connection's address and Cloud project are kept in its token file as well, so a connection on disk opens complete without install.json. `--settings <path>` points the installer at another file, and flags preset single values. Everything the installer changes is a command, and everything the window shows comes from a query.

Everything it puts in ~/.claude is a link, never a copy, except settings.json, which it writes merged from the harness settings, the data repo's settings and the chosen permission mode. It informs, in this order. First what brain is: that Claude in every project then works as an open agent that talks and sends closed agents to build, and never writes code itself; that it is a beta under development; and what it costs, Opus by default and a Sonnet judge on every graph write. Then each change on disk, shown with its diff before it happens, and a link that changes target says so. Then a very clear: do you want to continue. What it applies is exactly what was shown; when the changes moved during the build, it applies none and shows the new preview. Where someone already has a CLAUDE.md or settings, the choice to replace or keep them is made very very clear. On a first install the permission mode never defaults to auto, and on a reinstall it defaults to the mode you have.

## Why
The user wants brain installed well because it is such an integrated tool, and connecting Gmail by hand in four steps was unacceptable to him. He called an earlier window chaotic, and said: "It should not be a scrollable big screen. It should be "steps" and not all steps are needed." He missed a rollback and a view of what is installed where, such as which skills and where they are. He wants the choices of an installation stored "so that a 2e installation can ask you based on the current settings". He found a terminal UI no good fit and wanted a custom UI in the style of brain. Links everywhere make one install path and show at a glance which files in ~/.claude are brain's; copies would drift from the source without anyone seeing. Brain changes how Claude works in every project, so a stranger who learns that only after installing would feel tricked. Replacing someone's CLAUDE.md or settings without a clear choice, and without a way back, would cost their trust before they ever used brain. An install must not change behaviour under its user: a changed install script once turned the user's own links into copies and dropped his mode from auto without him choosing it. He lost a connection's address and project once because they were stored only at the end of a full install, and had to fill out again what he had already given: he does not want to fill out anything twice.

## Edges
- refines -> open-source-install
- respects -> workspace-shared-stylebook
- respects -> workspace-commands
