---
kind: idea
subjects: [workspace, brain-code, navarone]
named-by: user
born: 2026-11-04
session: 812f9ff1-d454-4044-831e-354cf3c8e7cb
---
# The workspace is a session's folder in brain code, tailored to how the user reads and understands code

This is the idea the workspace grows from; each feature has its own node, because features change and the thesis stays the same.

The user used Zed only to watch a project's tree, click through it and read files. We discussed keeping that part and making it amazing:

- exploring the file structure, with the codebase's problems shown in the tree
- reading files: code and markdown
- understanding a method through Navarone's lens: its callers, what it calls and its class
- writing markdown. The user no longer writes code, so the workspace doesn't type code.
- switching worktrees, very fast and very easily, to see what an agent is doing in its worktree, while the session stays at the project's root
- seeing what changed by colour, in the tree and in the open file. The railroad, committing and pushing belong to the git view beside the workspace, not in it.

We rejected sign-in, collaboration and typing code. We also rejected a separate AI inside the workspace: questions about what the user reads go to the session's own agent, right beside it.

## Edges
- respects -> stylebook
- respects -> sitting-is-the-open-agent
- part-of -> brain-code
- relates-to -> brain-code-apart-from-ui
- relates-to -> navarone-in-brain
