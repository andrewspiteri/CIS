---
title: "CIS-0011 impact analysis"
type: impact-analysis
status: Draft
change_id: CIS-0011
graph_build_id: "sha256:7db917fd36b22de77ff283faca1b53d54460a3f43d9d5cee50a5042d8f6e6c44"
analysis_truncated: false
authority: human-reviewed
---

# Impact analysis

Findings remain proposals until a recorded human decision or eligible derivation supplies their disposition. Derived rows retain original authority separately from the controller action.

## Findings

| ID | Category | Target | Label | State | Confidence | Evidence | Rationale | Review reason |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| IMPACT-40A1ED3126 | documentation | change-impact-studio::document::change-impact-studio:reference:local-artifact-retention | Change Impact Studio Local Artifact Retention | proposed | high | docs/references/local-artifact-retention.md:document=change-impact-studio:reference:local-artifact-retention | Explicit analysis root. |  |
| IMPACT-2C696E768D | documentation | change-impact-studio::document::change-impact-studio:spec:local-artifact-retention | Local Artifact Retention and Recovery | proposed | high | docs/specs/local-artifact-retention-spec.md:document=change-impact-studio:spec:local-artifact-retention | Explicit analysis root. |  |
| IMPACT-F2CD2C885A | implementation | change-impact-studio::component::cis-modules-agent | cis-modules-agent | proposed | high | docs/references/repository-profile.md:heading=cis-modules-agent | Related through belongs-to at depth 1. |  |
| IMPACT-23FC41C121 | implementation | change-impact-studio::component::cis-modules-artifacts | cis-modules-artifacts | proposed | high | docs/references/repository-profile.md:heading=cis-modules-artifacts | Related through belongs-to at depth 1. |  |
| IMPACT-98FB0FABFC | implementation | change-impact-studio::component::cis-modules-testing | cis-modules-testing | proposed | high | docs/references/repository-profile.md:heading=cis-modules-testing | Related through belongs-to at depth 1. |  |
| IMPACT-5C79408FFF | implementation | change-impact-studio::source-file::src/Cis.Modules.Agent/AgentService.StoryTasks.cs | AgentService.StoryTasks.cs | proposed | high | src/Cis.Modules.Agent/AgentService.StoryTasks.cs:file=src/Cis.Modules.Agent/AgentService.StoryTasks.cs | Explicit analysis root. |  |
| IMPACT-1A4B3AA141 | implementation | change-impact-studio::source-file::src/Cis.Modules.Artifacts/ArtifactRetentionService.cs | ArtifactRetentionService.cs | proposed | high | src/Cis.Modules.Artifacts/ArtifactRetentionService.cs:file=src/Cis.Modules.Artifacts/ArtifactRetentionService.cs | Explicit analysis root. |  |
| IMPACT-D007089462 | implementation | change-impact-studio::source-file::src/Cis.Modules.Testing/MutationRunService.Execution.cs | MutationRunService.Execution.cs | proposed | high | src/Cis.Modules.Testing/MutationRunService.Execution.cs:file=src/Cis.Modules.Testing/MutationRunService.Execution.cs | Explicit analysis root. |  |

## Coverage

- Total findings: 8
- Accepted: 0
- Proposed: 8
- Rejected: 0
- Deferred: 0
- Traversal truncated: false
