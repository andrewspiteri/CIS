---
title: "cis agent show"
type: command-reference
status: Active
owner: "Andrew Spiteri"
last_reviewed: "2026-08-28"
review_cadence: "on command change"
cis:
  stable_id: change-impact-studio:manual:cis-agent-show
---

# `cis agent show`

Show one run and its retained provenance.

```text
cis agent show <run-id> [--repo <path>] [--format <human|json|agent>]
```

The result includes the current manifest, append-only normalized events, permission decisions, structured result, and content-hashed artifact inventory. It does not read provider credential stores or mutate the run.
