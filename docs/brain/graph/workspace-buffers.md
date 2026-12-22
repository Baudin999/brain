---
kind: idea
subjects: [workspace, buffers, tabs]
named-by: user
born: 2026-12-22
session: 036a7eb6-a9ac-468f-a5f4-fa396e131ca5
---
# A file opened in the workspace loads into a buffer, and the open buffers show as tabs

The workspace holds a list of open buffers and one current buffer, and the reader draws the current one. Opening a file loads it into a buffer; opening a file that already has one goes to its tab. Each buffer keeps its own scroll.

For now a buffer is read only: it follows its file on disk and never holds unsaved changes. The idea reaches further. In the user's words, a buffer "can have changes, a buffer can be saved to a file", and buffers "can extend to terminal emulators, web pages, anything". Conversations stay as they are: they are harder to lift into the buffer idea.

The workspace is "not a full blown IDE, but a really powerful tool to work with agents who change code". After buffers in tabs comes a git interface, then syntax highlighting and other features.

## Edges
- part-of -> brain-workspace
- refines -> workspace-commands
