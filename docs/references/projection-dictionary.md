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

<!-- cis:documentation-maintenance:v1 sha256=2d43c00541e3e6f6a1cf8979fe32d8abb8b96bc61938538949b14e674555bd0d -->

## Observed implementation

Repository `change-impact-studio`. Semantic basis `68a2864112cb8cb6718f31622b8c06bd2ad974746a1a47a73efa49ca50e42dcb`.

| ID | Name | Status | Evidence |
| --- | --- | --- | --- |
| ChangedCoverageProjection | ChangedCoverageProjection | Draft | src/Cis.Modules.Testing/ChangedCoverageProjection.cs |
| ConceptualProjection | ConceptualProjection | Draft | src/Cis.Modules.References/SourceEvidenceProjectionService.ConceptualModel.cs |
| PlanProjection | PlanProjection | Draft | src/Cis.Modules.Plan/PlanningService.PlanContent.cs |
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
