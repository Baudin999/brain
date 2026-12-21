---
kind: information
subjects: [brain-code, agents, usage]
named-by: user
born: 2026-12-21
session: 516544e8-abb2-466f-9cdc-d09ec2a3c8ad
---
# A session is the open agent and every closed agent it sent

In brain code a session is not one Claude process: it is the open agent together with the builders, validators and readiness checks it sent. Its statistics are shown either aggregated, one set of totals for the whole session, or broken up, the open agent and each sent agent apart, as the user chooses. The account is every session of the user's Claude login on this machine, across projects and terminal sessions, and is seen in brain ui and in brain code.

## Why
The user wants the statistics to tell the story of what using brain costs. That cost is the open agent and the agents it sent together, so a session that counts only the open agent would hide most of it, and only the split shows which agent spent what.

## Edges
- part-of -> brain-code
- relates-to -> brain-code-sent-agents
