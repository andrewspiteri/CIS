---
title: "CIS release assurance workflow"
type: workflow-definition
status: Active
owner: "Andrew Spiteri"
last_reviewed: "2026-08-28"
review_cadence: "on release test, coverage, mutation, or evidence change"
cis:
  stable_id: change-impact-studio:workflow:release-assurance
---

# Release assurance workflow

This workflow binds all applicable CIS test-suite profiles to one fresh release
manifest. Security scanners remain independently recorded by `standard-delivery` and
`security-verification`.

| Step | Command | Working directory | Test suites | Depends on | Continue on failure | Timeout seconds |
|---|---|---|---|---|---|---:|
| build | dotnet build ChangeImpactStudio.slnx -c Release --no-restore | . | - | - | no | 1200 |
| dotnet-tests | pwsh tools/run-dotnet-tests.ps1 | . | dotnet-tests | build | no | 3600 |
| cis-safety-mutation | pwsh tools/run-mutation.ps1 | . | cis-safety-mutation | dotnet-tests | no | 3600 |
| docs | dotnet src/Cis.Host/bin/Release/net10.0/cis.dll docs validate --repo . --strict | . | - | cis-safety-mutation | no | 600 |
