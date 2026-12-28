---
title: CIS-0006 verification
type: verification-record
status: Draft
change_id: CIS-0006
---

# Verification

The bounded accounting-owner correction has **47 passing selected test
executions**: 34 Agent cases and 13 Plan contract cases, with no failures or skips
in those final selections. Release builds and scoped whitespace verification
passed. The tested candidate was packaged and installed, and the authorized
consumer allocation successfully updated the five required existing owners.

The correction permits current allocation or explicit time amendment of an
already allocated historical root through genuine retained authority. It keeps
current execution eligibility, original ownership, costs, attempts, reservations,
restoration and independent holds intact. See the independent
[source review](review.md) for the eight-file snapshot, required-finding
dispositions and responsibility assessment.

All native paths in the following table are beneath
`.artifacts/outcome-workflow-correction/CIS-0006/` in this repository.

| Task | Check | Retained artifact | Actual result |
| --- | --- | --- | --- |
| WORK-001 | Release Agent test-project build | `agent-build-fixture-fixed/native.log` | Passed; zero warnings/errors. |
| WORK-001 | Focused Agent selection | `agent-focused-fixed/results/accounting-focused-fixed.trx` and `agent-focused-fixed/native.log` | 34 passed, zero failed/skipped. Includes historical-root positives/denials, existing admission/amendment/ledger cases and the composed native-report workflow. |
| WORK-001 | Release Delivery test-project/Host dependency build | `delivery-build/native.log` | Passed; zero warnings/errors. |
| WORK-001 | Focused Plan contract selection | `plan-contract-tests/results/plan-contract.trx` and `plan-contract-tests/native.log` | 13 passed, zero failed/skipped. Actual theory expansion produced 13 executions rather than the estimated 12. |
| WORK-001 | Pinned scoped whitespace formatter | `format-scoped-native/native.log` | Completed successfully for the seven changed C# files. |
| WORK-001 | Scoped `--verify-no-changes` | `format-verify-native/native.log` | Completed successfully. Only test-file whitespace changed; the seven other reviewed source/manual hashes were unchanged. |

The focused tests exercise completed/decomposed roots with constraint-only and
scope-ID amendments, current child continuation and refusal of changed or missing
contracts, ownership, authority/history, paths, providers, fresh child/root grants,
stale revisions, unauthorized actors and reduced restoration. A current-only
legacy contract reader exercises the default fail-closed path. The original
composed workflow retains its real native report and inherited ownership across
reallocation and explicit time amendment. It launches an existing native fixture
and is not a pure unit test. These are selected scopes, not whole-suite or release
qualification.

The first Agent attempt remains in
`agent-focused-tests/results/accounting-focused.trx`: 15 passed, 19 failed and
none skipped. The new fixtures lacked the existing context-graph prerequisite.
They were corrected to reuse `ProtectedEvidenceGraph` with the matching neutral
fixture inputs; no production readiness check was disabled. The successful rerun
is separate evidence and does not erase those failures or their costs.

The early sandbox formatter failed while loading its MSBuild workspace; its
`format-scoped/native.log` remains retained. The later native formatter and
verification succeeded. The Agent Cobertura attachment is also retained, but this
record claims no changed-production coverage threshold pass from its presence.
The 34-case report predates the whitespace-only test-file update; source-aware
review of the formatted file found no material change and records both hashes.

Measured native command costs, failed attempts and controller checkpoints remain
under `.cis/local/historical-accounting-repair/`. All work shares the approved
WORK-001 allocation; this document grants no additional time, attempts or storage.

## Local candidate and actual allocation proof

The framework-dependent local candidate contains **257 files, 83,322,936 bytes**.
`publish-candidate/native.log`, beneath the artifact root above, records the
successful existing Host publish. Before installation, the four affected
production assemblies (`Cis.Abstractions.dll`, `Cis.Modules.Plan.dll`,
`Cis.Modules.Agent.dll` and `cis.dll`) matched both tested Agent and Delivery
outputs by SHA-256. Every installed file was verified against the candidate
inventory. This was a local candidate installation, not a release.

The local installation records are
`.cis/local/historical-accounting-repair/consumer-install-manifest.json`,
`consumer-install-result.json` and `consumer-install-size-correction.json` in
that same directory. The first helper incorrectly used `Measure-Object` on
dictionary rows, underestimating its growth forecast and recording zero incoming
bytes in the result. Those original records remain retained. Summing the actual
inventory corrected the byte count and established that the installation fitted
the unchanged 6 GiB consumer ceiling with its 64 MiB reserve and **5,199,320 bytes
of calculated headroom from that measured baseline, before subsequent metadata growth**. Installed hashes and the complete
rollback were verified; the forecast defect is not hidden by the successful
installation.

The first allocation retry was correctly held because the request included an
unchanged cancelled owner. The controller retained that refusal and submitted
only the five already authorized decomposed-root cap changes with a fresh ledger
revision. No source guard, task contract or cancelled-owner rule was relaxed.

The successful result and comparison are retained as
`.cis/local/historical-accounting-repair/consumer-five-owner-allocation-proof.json`
and `consumer-allocation-preservation-proof.json`. The comparison records one
revision increment and one appended allocation entry. All pre-existing owner
fields outside the selected caps, costs, restoration, used attempts, bindings,
original authority, earlier allocation history, unmentioned owners, other changes,
plan/authorization documents and protected user-file hashes were unchanged. This
establishes the actual blocked-operation repair and preservation proof, rather
than only a simulated service test.

The full previous tool inventory remains available for rollback: **258 files,
83,483,824 bytes**. After drainage, hash verification and a capacity check, it was
relocated to the existing source-owned
`.cis/local/historical-accounting-repair/consumer-tool-rollback` directory.
`consumer-rollback-relocation.json` retains that operation. No rollback files were
deleted, no new storage pool was created and no existing ceiling or reserve was
increased.

This is a functional verification checkpoint, not an engineering completion
receipt. The source task's 23 adopted gate assessments and their current evidence
remain pending before formal CIS task completion can be claimed. No such
completion, release or wider qualification is asserted here. The broader
CIS-0005 closeout and its historical evidence remain unchanged.
