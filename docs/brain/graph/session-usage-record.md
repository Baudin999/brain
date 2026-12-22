---
kind: information
subjects: [usage, cost, data-repo]
named-by: user
born: 2026-12-22
session: 3b928c9b-ebd5-450a-84d8-63232623a98c
---
# Brain keeps each session's usage totals in the data repo

Once a session has been counted, brain writes its totals as one line to `usage/sessions-YYYY-MM.jsonl` in the data repo: the account, the project, the session id, and per agent its kind, model and token figures. The overviews sum these lines, so history stays when Claude Code prunes its transcripts. The lines are plain text in git, like the usage event log; should summing them ever grow slow, an index lives in `cache` and is rebuilt from them. The lines hold numbers only, no content, so a work account's usage may sit in the personal data repo.

## Why
Claude Code deletes old transcripts, so an overview that only reads them loses its past, and a question like what brain cost this quarter could never be answered. Totals that cannot be rebuilt are truth, not cache, and brain's truth is plain text in git.

## Edges
- relates-to -> usage-event-log
