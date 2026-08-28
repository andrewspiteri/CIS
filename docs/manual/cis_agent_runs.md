---
title: "cis agent runs"
type: command-reference
status: Active
owner: "Andrew Spiteri"
last_reviewed: "2026-08-28"
review_cadence: "on command change"
cis:
  stable_id: change-impact-studio:manual:cis-agent-runs
---

# `cis agent runs`

List durable local run manifests.

```text
cis agent runs [--change <change-id>] [--task <task-id>] [--status <state>] [--repo <path>] [--format <human|json|agent>]
```

Filters are optional and read-only. Manifests identify the provider, transport, target repository, exact revision and working-tree digest, isolation path, permission ceiling, actor, attempt, provider session, and terminal state.
