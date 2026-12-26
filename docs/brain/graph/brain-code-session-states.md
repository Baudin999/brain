---
kind: information
subjects: [brain-code, conversations, resume, dreaming]
named-by: user
born: 2026-12-26
session: 85d7a03d-7c47-4510-9cf3-378326b01a52
---
# A project tracks its sessions as active, stopped or closed, and any of them can be resumed, cleared or dreamed

In the user's words, a project "can have changes, and those changes are what we make in the sessions". So brain code's window over a project tracks every session that project has had, in one of three states. Active: running now. Stopped: it ended without the user closing it, by a shutdown, a reboot or a crash. Closed: the user ended it himself. A stopped or closed session resumes in the window with its history, its name and its original agent, or the open agent when brain code has no record of the agent. The user can clear a session, which takes it out of the project's list, and dream a session.

"Dreaming is the distilling", not the place it is kept. A session is parked into one conversation, always in the project's conversations, and that conversation is where its distillation lives. Dreaming it again distills again into the same conversation. When he asks, a second step updates brain from it, every write waiting for his yes.

## Why
When the user shuts down or reboots, "we should be able to resume every stopped session". A session is part of a project's work, so the project keeps track of all of them until he clears them, and its distillation belongs with the project.

## Edges
- part-of -> brain-code
- refines -> brain-code-several-sessions
- relates-to -> brain-code-lift-and-shift
- relates-to -> park-dream-remove
- relates-to -> brain-code-agent-and-folder
