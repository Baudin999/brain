---
kind: idea
subjects: [brain-code, brain-execute, terminal]
named-by: user
born: 2026-11-07
session: eb2b8519-f279-4098-a18e-cfb794315943
---
# brain execute: a command the agent gives the user is clickable in brain code and runs in a terminal buffer

Sometimes the agent gives the user a command to run. With `brain execute`, the agent outputs that command as JSON, as `brain ask` does with questions, so the UI can parse it and make it clickable. Nothing runs until the user clicks Run. A click opens a new terminal buffer in the opened project and runs the commands one at a time, stopping at the first that fails; the shell stays open after them, so the user keeps working there. When a command fails, its command line, exit code and the tail of its output go to the session as the user's next message, so the agent sees the error without the user copying it over. A chain that succeeds sends nothing. Outside a brain code session, the agent gives the command in prose.

There is no modal terminal: everything in the workspace is a command, so a click opens a terminal buffer like any other.

We weighed `brain terminal` as the name, since it is more on the nose, and chose `brain execute`. Interaction with a normal terminal should feel much smoother than copying commands out of the conversation and errors back into it.

## Edges
- part-of -> brain-code
- relates-to -> brain-ask
- relates-to -> workspace-terminal
