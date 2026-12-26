---
kind: idea
subjects: [conversations, dreaming]
named-by: user
born: 2026-11-03
session: 2e6e1b51-5f4b-4f70-887e-453b61fcca7c
---
# A session parks into a conversation, a conversation is removed whole, and a dream compresses and then embeds into the graph

A project keeps track of its sessions until the user clears them, and a stopped or closed session resumes as it was. Parking is how a session's work is distilled and kept beyond its transcript: the session is parked "directly into a conversation" in the project's conversations, one conversation per session, and the next sitting can start from what the conversation holds.

When a conversation is no longer needed, removing it deletes its folder, all of it: `settled.md`, the trails, the research and everything else. Nothing of it is kept as a closed conversation.

"Dream" means what the user means by it: "dreaming is the distilling", not the place it is kept. It runs in two steps:

1. Compress the sittings into `settled.md`, so the context over multiple sessions does not bloat too much. Dreaming a session again distills again into its same conversation.
2. Really dream: embed into brain. Search the graph, update the nodes that are stale, delete the nodes that are no longer needed and add what is new. This step runs only when the user asks for it, from a second button, "dream into brain". The open agent runs it, not the tool-less dreamer of step one, because only the open agent searches the graph and stages writes. It prioritizes `settled.md` but may read anything in the conversation it wants. A dream cannot blindly change the graph: every write it makes is staged through the CLI and waits for the user's yes, one node at a time, so he can refuse one change and keep the rest.

## Edges
- relates-to -> brain-code-session-states
