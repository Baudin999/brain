---
kind: information
subjects: [brain-code, agents, claude-code, brain-ask]
named-by: agent
born: 2026-11-17
session: 61dafcaa-3186-45b2-bf23-d740b4de8d69
---
# Claude Code tells brain code neither when a background agent failed nor which subagent ran a command

Two facts about Claude Code bound what brain code can show. First, a background agent's end leaves no trace of failure: its task notification always says completed and its meta file only ever writes finished. Only background shell commands and monitors report failed or killed. So brain code shows an agent as failed only when the Agent call itself returned an error.

Second, a subagent's Bash command carries no identity of its own: subagents run inside the session's one claude process, with no per-agent environment variable. The only exact route is a PreToolUse hook, whose input holds the agent's id, rewriting every command, which costs more than it gives. So a `brain ask` is placed with the agent whose unanswered call holds the question's text, and with the session when exactly one agent cannot be found, never on a guess.

## Why
Both were checked against this machine's transcripts in November 2026: thousands of task notifications and hundreds of meta files. Knowing the limit stops the next change from promising a failed mark or an exact asker that Claude Code cannot give, and tells it where to look when a newer Claude Code adds them.

## Edges
- part-of -> brain-code-sent-agents
- relates-to -> brain-ask
