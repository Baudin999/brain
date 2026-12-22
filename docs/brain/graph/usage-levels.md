---
kind: information
subjects: [usage, cost, account]
named-by: user
born: 2026-12-22
session: 3b928c9b-ebd5-450a-84d8-63232623a98c
---
# What brain costs is seen per session, per project and for me and my AI, filtered by Anthropic account

Usage adds up in three levels. A session is the open agent and every agent it sent. A project is a collection of sessions. Me and my AI is the collection of projects, every session of the user on this machine, terminal sessions included. The account is an Anthropic login, such as the user's personal one and his work one, and it is a filter on every level, not a level above them: a project can be worked on under both logins. Each transcript names its login in its `session-owner` line, with `accountUuid` and `organizationUuid`. The session level is shown in brain code; the project and me-and-my-AI levels are aggregated overviews and live in brain ui. Both are drawn from the same statistics components in the stylebook.

## Why
The user wants to know what a session costs, and what his projects and his use of AI cost together, with his personal and work accounts apart. Aggregated overviews belong in brain itself, because they span the projects that brain code opens one at a time.

## Edges
- relates-to -> session-is-open-and-closed-agents
- relates-to -> stylebook
- relates-to -> brain-code-apart-from-ui
