---
kind: idea
subjects: [prune, graph-model, window]
named-by: user
born: 2026-12-26
session: 09abe2e9-878c-4267-91f8-87f719706b82
---
# Prune keeps brain correct: a conversation about one node at a time, beside the work, in a page we can leave and resume

Brain describes projects that move on their own, and no edge ties a node to the code it describes, so brain cannot see
a node go stale. Prune is how we keep it correct.

Prune is an interface in brain's window, an algorithm and a conversation. The algorithm finds candidates, each with
the reason it needs a look: a node without a why, an idea that was never made concrete or removed, a node that is no
longer correct, a faded edge, a node in the wrong scope. The page shows the candidate node or edge, that reason, our
conversation about it, and the evidence: nodes found by searching brain, which either of us brings in to make a point.
Each answer that changes the graph still waits for the user's yes.

A prune is always about one scope: one project, the personal scope or the global scope, never everything. Each scope
is checked against its own truth: the code for a project, the user for personal, the world for global.

Prune runs beside the work, like a conversation while an agent builds, a node at a time. Timing does not matter;
correctness does. The page keeps the queue and where we stopped, so the user continues whenever he wants, for two
minutes or an hour, never longer. The queue puts the node most likely to be wrong first.

A keep has two modes, because nothing lasts forever: keep for now brings the node back at the next prune, and keep
don't nag brings it back after a longer time, set per scope, because external factors such as the code change without
brain seeing it.

## Edges
- relates-to -> global:knowledge-is-a-graph
- relates-to -> chat-and-conversation
- relates-to -> tool-disputes
- respects -> user-says-yes
