---
title: "Event Dictionary"
type: reference
status: Draft
owner: Repository maintainer
review_cadence: on change
cis:
  stable_id: change-impact-studio:reference:event-dictionary
---

# Event Dictionary

Governed by `change-impact-studio:spec:event-dictionary`. The inventory below reflects observed event declarations. Review event meaning and consumers before changing this document to Active.

<!-- cis:documentation-maintenance:v1 sha256=1d92a279e5dcc28c55054a1ae8434e506ecddd27309c056451a7536386b6f84e -->

## Observed implementation

Repository `change-impact-studio`. Semantic basis `666315d44eeabdead5ad6e017c0167a4e0c6e206db6e96779b36b31d7eb9387a`.

| ID | Name | Status | Evidence |
| --- | --- | --- | --- |
| AgentRunEvent | AgentRunEvent | Draft | src/Cis.Modules.Agent/AgentService.cs |
| CisAgentProviderEvent | CisAgentProviderEvent | Draft | src/Cis.Abstractions/CisAgentProviderContracts.cs |
| DiagnosticEvent | DiagnosticEvent | Draft | src/Cis.Modules.Diagnostics/DiagnosticsService.cs |
| StoryTaskEvent | StoryTaskEvent | Draft | src/Cis.Modules.Brd/FeatureIntakeService.StoryWorkflow.cs |

<!-- cis:documentation-maintenance:end -->
