---
kind: idea
subjects: [workspace, buffers, terminal, brain-code]
named-by: user
born: 2026-12-22
session: e362f451-7978-4c57-b089-0056010d707d
---
# A terminal is a buffer of the opened project, and the project can hold several

Sometimes the user just wants a bash prompt to type in, to run scripts or a command like `brain lookup`. In brain code that prompt is a terminal buffer: a plugin registers a `terminal` buffer kind, a `terminal.open` command and its view, and the terminal opens as a tab in the same strip as the files, reached by the same next, previous and `buffer.show` commands.

A terminal belongs to the folder, which the user calls "the opened project", not to a session. Its shell starts there, and two sessions in one project share its terminals. A project holds as many terminals as the user opens.

A shell wants every key, so a terminal has its own focus in the keymap where nearly every key goes to the shell, and one fixed chord leaves it. The view mounts xterm.js once and keeps it across redraws; the terminal keeps its own scrollback. The shell lives in the workspace's server; for now it ends when that server does, and keeping it alive across a reload comes later.

The agent never types into a terminal. The user sends its output to the chat. The modal terminal of `brain execute` is drawn by the same terminal view, so brain code builds one terminal, not two. It is the user's own terminal, so it takes no build slot.

## Edges
- refines -> workspace-buffers
- part-of -> brain-workspace
- relates-to -> brain-execute
- respects -> workspace-commands
- respects -> agents-never-steer-the-window
