---
title: "Projection Dictionary"
type: reference
status: Draft
owner: Repository maintainer
review_cadence: on change
cis:
  stable_id: change-impact-studio:reference:projection-dictionary
---

# Projection Dictionary

Governed by `change-impact-studio:spec:projection-dictionary`. CIS seeded 4 row(s) from deterministic repository evidence. Review them before changing this document to Active.

`ChangedCoverageProjection` measures Cobertura line hits against the configured Git
comparison. Native test reconciliation and scoped story review use the same projection.

<!-- cis:documentation-maintenance:v1 sha256=d66600a902172e1817507a5562cc35efbf8e2c83c85c22b2b8652320bf14b9b1 -->

## Observed implementation

Repository `change-impact-studio`. Semantic basis `d3ecc7c62c96c7fc086751e18eb7be8475626b466a077f164d04081c75f06097`.

| ID | Name | Status | Evidence |
| --- | --- | --- | --- |
| ChangedCoverageProjection | ChangedCoverageProjection | Draft | src/Cis.Abstractions/ChangedCoverageProjection.cs |
| ConceptualProjection | ConceptualProjection | Draft | src/Cis.Modules.References/SourceEvidenceProjectionService.ConceptualModel.cs |
| PlanProjection | PlanProjection | Draft | src/Cis.Modules.Plan/PlanningService.PlanContent.cs |
| StoryTrxCaseProjection | StoryTrxCaseProjection | Draft | src/Cis.Modules.Agent/AgentService.StoryNativeEvidence.cs |
| TaskDocumentProjection | TaskDocumentProjection | Draft | src/Cis.Modules.Graph/TaskDocumentProjection.cs |
| TrackerTaskProjection | TrackerTaskProjection | Draft | src/Cis.Modules.Tracker/TrackerContracts.cs |

<!-- cis:documentation-maintenance:end -->

## Earlier draft inventory

The table below records the prior curated draft. Use the observed implementation section above for the current discovered projection types.

| Projection ID | Projection / read model | Source of truth | Producer / refresh | Consumers | Fields summary | Freshness / staleness | Sensitivity | Status | Evidence |
|---|---|---|---|---|---|---|---|---|---|
| PROJ-CIS-MODULES-REPOSITORY-TESTS-ORDER-SUMMARY-PROJECTION | OrderSummaryProjection | unknown | cis-modules-repository-tests | unknown | unknown | unknown | unknown | Draft | tests/Cis.Modules.Repository.Tests/RepositoryInitializerTests.cs |
| PROJ-CIS-MODULES-REPOSITORY-TESTS-OWNED-PROJECTION | OwnedProjection | unknown | cis-modules-repository-tests | unknown | unknown | unknown | unknown | Draft | tests/Cis.Modules.Repository.Tests/ReferencePreparationTests.cs |
| PROJ-CIS-MODULES-TESTING-CHANGED-COVERAGE-PROJECTION | ChangedCoverageProjection | unknown | cis-modules-testing | unknown | unknown | unknown | unknown | Draft | src/Cis.Modules.Testing/ChangedCoverageProjection.cs |
| PROJ-CIS-MODULES-TRACKER-TRACKER-TASK-PROJECTION | TrackerTaskProjection | unknown | cis-modules-tracker | unknown | unknown | unknown | unknown | Draft | src/Cis.Modules.Tracker/TrackerContracts.cs |
