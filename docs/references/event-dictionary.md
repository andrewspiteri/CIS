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

<!-- cis:documentation-maintenance:v1 sha256=3ec0990edafd555eae1113ca7f85c64e9e10cade559a26ef681149df980acb46 -->

## Observed implementation

Repository `change-impact-studio`. Semantic basis `666315d44eeabdead5ad6e017c0167a4e0c6e206db6e96779b36b31d7eb9387a`.

| Event ID | Event name | Event type | Producer | Consumers | Triggering command | Payload summary | Ordering / idempotency | Sensitivity | Status | Evidence |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| EVT-CIS-MODULES-AGENT-AGENT-RUN-EVENT | AgentRunEvent | unknown | cis-modules-agent | unknown | unknown | unknown | unknown | unknown | Draft | src/Cis.Modules.Agent/AgentService.cs |
| EVT-CIS-ABSTRACTIONS-CIS-AGENT-PROVIDER-EVENT | CisAgentProviderEvent | unknown | cis-abstractions | unknown | unknown | unknown | unknown | unknown | Draft | src/Cis.Abstractions/CisAgentProviderContracts.cs |
| EVT-CIS-MODULES-DIAGNOSTICS-DIAGNOSTIC-EVENT | DiagnosticEvent | unknown | cis-modules-diagnostics | unknown | unknown | unknown | unknown | unknown | Draft | src/Cis.Modules.Diagnostics/DiagnosticsService.cs |
| EVT-CIS-MODULES-BRD-STORY-TASK-EVENT | StoryTaskEvent | unknown | cis-modules-brd | unknown | unknown | unknown | unknown | unknown | Draft | src/Cis.Modules.Brd/FeatureIntakeService.StoryWorkflow.cs |

<!-- cis:documentation-maintenance:end -->

## Local review generation receipt

The loopback reviewer records a `provider-receipt` event when the pinned Ollama model returns a generation. The event records the request and response digests, model manifest digest, and completion reason. CIS validates the review result separately before it can establish readiness.

## Earlier catalog entries

These rows preserve the pre-refresh inventory, including test declarations outside the current observed source scope.

| Event ID | Event name | Event type | Producer | Consumers | Triggering command | Payload summary | Ordering / idempotency | Sensitivity | Status | Evidence |
|---|---|---|---|---|---|---|---|---|---|---|
| EVT-CIS-ABSTRACTIONS-CIS-AGENT-PROVIDER-EVENT | CisAgentProviderEvent | unknown | cis-abstractions | unknown | unknown | unknown | unknown | unknown | Draft | src/Cis.Abstractions/CisAgentProviderContracts.cs |
| EVT-CIS-MODULES-AGENT-AGENT-RUN-EVENT | AgentRunEvent | unknown | cis-modules-agent | unknown | unknown | unknown | unknown | unknown | Draft | src/Cis.Modules.Agent/AgentService.cs |
| EVT-CIS-MODULES-BRD-STORY-TASK-EVENT | StoryTaskEvent | unknown | cis-modules-brd | unknown | unknown | unknown | unknown | unknown | Draft | src/Cis.Modules.Brd/FeatureIntakeService.StoryWorkflow.cs |
| EVT-CIS-MODULES-DIAGNOSTICS-DIAGNOSTIC-EVENT | DiagnosticEvent | unknown | cis-modules-diagnostics | unknown | unknown | unknown | unknown | unknown | Draft | src/Cis.Modules.Diagnostics/DiagnosticsService.cs |
| EVT-CIS-MODULES-REFERENCES-TESTS-LIST-CREATED-EVENT | ListCreatedEvent | unknown | cis-modules-references-tests | unknown | unknown | unknown | unknown | unknown | Draft | tests/Cis.Modules.References.Tests/ReferenceGovernanceTests.cs |
| EVT-CIS-MODULES-REPOSITORY-TESTS-ORDER-CREATED-EVENT | OrderCreatedEvent | unknown | cis-modules-repository-tests | unknown | unknown | unknown | unknown | unknown | Draft | tests/Cis.Modules.Repository.Tests/RepositoryInitializerTests.cs |
| EVT-CIS-MODULES-REPOSITORY-TESTS-OWNED-CREATED-EVENT | OwnedCreatedEvent | unknown | cis-modules-repository-tests | unknown | unknown | unknown | unknown | unknown | Draft | tests/Cis.Modules.Repository.Tests/ReferencePreparationTests.cs |
| EVT-CIS-MODULES-REPOSITORY-TESTS-PROGRESS-EVENT | ProgressEvent | unknown | cis-modules-repository-tests | unknown | unknown | unknown | unknown | unknown | Draft | tests/Cis.Modules.Repository.Tests/RepositoryGuidanceReviewRunnerTests.cs |
