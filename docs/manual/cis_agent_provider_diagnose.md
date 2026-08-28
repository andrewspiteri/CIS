---
title: "cis agent provider diagnose"
type: command-reference
status: Active
owner: "Andrew Spiteri"
last_reviewed: "2026-08-28"
review_cadence: "on command change"
cis:
  stable_id: change-impact-studio:manual:cis-agent-provider-diagnose
---

# `cis agent provider diagnose`

Probe one provider without starting model work.

```text
cis agent provider diagnose <provider> [--repo <path>] [--format <human|json|agent>]
```

The probe reports executable, version, provider-native authentication availability, transports, and capabilities. `portable` is always available for envelope preparation. Availability grants no execution permission.
