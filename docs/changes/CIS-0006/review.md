---
title: "CIS-0006 independent source review"
type: review-record
status: Reviewed
change_id: CIS-0006
---

# Retained accounting-owner repair review

The reviewed source has no remaining required logic finding. The focused Agent
rerun passed 34 cases, with no failures or skips. This is a bounded source review
and focused native result; it does not establish every engineering completion
gate, formal task completion or the older CIS-0005 closeout. The later local
candidate installation and preservation proof are recorded below and in
[verification](verification.md).

The reader is the controller assessing this exact correction and its bounded
functional qualification. The source review was performed by the independent
`rm10_durable_reconcile` agent. The reviewer read source and retained native
artifacts but did not execute tests, mutate CIS records or perform Git operations.

## Reviewed behavior and authority boundary

An approved scope or constraint amendment can leave a completed or decomposed
root's contract historical while current children still inherit its accounting.
Only `AllocateWork` and `AmendWorkTaskTime` select the new retained-accounting
check. It requires the exact already allocated, self-bound root, the same outcome,
its original allocation grant in genuine validated authorization history, and a
consistent authored/canonical contract. The existing Plan history resolver checks
the real retained scope and paths; it creates no synthetic approval.

The current allocation controller, revision, outer limits, original-authority
time-amendment decision, consumed work, used attempts, reservations, restoration,
sibling owners and independent holds remain governed by the existing ledger.
The retained read grants no execution authority. Ordinary direct, story and
native admission still use current scope and eligibility. A new historical root
or inheriting child cannot acquire a separate accounting pool through this path.

The fallback catches only failure of current task-scope validation, only for the
two opted-in accounting operations. Canonical identity/ownership checks remain
outside it. Missing or unsuitable planning providers fail closed. The default
interface member allows existing implementations to keep compiling while
refusing unsupported retained validation.

## Required findings and disposition

| Finding | Required correction | Reviewed disposition |
| --- | --- | --- |
| The new retained-row reread initially bypassed the normal canonical metadata protections. | Check linked paths and the existing metadata size bound before reading, and verify the bytes read remain bounded. | Applied in `PlanningService.ReadTaskDigestCore`. The canonical/hydrated executable projections must also match. |
| Same outcome ID alone did not retain the original ledger grant on the time-amendment route. | Require the ledger's original authorization digest to occur in the current decision or genuine retained history before either accounting route. | Applied in `ValidateRetainedAccountingOwnerScope`. The dedicated negative retains a task-matching intermediate revision while removing the original allocation grant; both operations must refuse without changing ledger bytes. |
| A null-provider negative did not exercise an existing non-null provider inheriting the new default method. | Use a current-only implementation of the old interface shape and exercise the actual historical fallback. | Applied as `legacy-provider`; it asserts the default refusal diagnostic and unchanged ledger bytes. |
| The first metadata fixtures omitted the existing context-graph prerequisite. | Supply the existing protected graph fixture and matching neutral source inputs; retain the failed attempt. | Applied in `HistoricalAccountingFixture`, reusing `ProtectedEvidenceGraph`. Production readiness was not relaxed. Constructor failure also disposes the owned fixture. |

There are no open optional code recommendations in this reviewed snapshot.
The manual's allocation section explains the accounting-only exception, retained
history, original grant, unchanged execution scope, inherited children and
preserved limits/holds.

## Checks and actual evidence

The owning class is the partial
`Cis.Modules.Agent.Tests.AgentExecutionTests`, despite the file name
`OutcomeNativeWorkflowTests.cs`. The new metadata selection is
`FullyQualifiedName~HistoricalAccountingOwner_`. The existing composed native
regression is
`FullyQualifiedName~OutcomeWorkflow_NativeReportsSurviveSupportingWorkSplitRefreshAndNormalCompletionUnderOneGrant`.
The latter launches the retained native fixture and must not be described as a
pure unit test. The new metadata cases do not launch external processes.

The new cases cover completed/decomposed roots with constraint-only and scope-ID
amendments; current child continuation; changed/missing authority, authored and
hydrated contracts, provider, owner and paths; unallocated roots, inheriting
children, deferred work, stale revision/authorization, unauthorized actors and
reduced restoration. The original native workflow additionally preserves real
consumption, attempts, native reports, source contracts and inherited admission.

Observed native artifacts, relative to this repository:

- `.artifacts/outcome-workflow-correction/CIS-0006/agent-focused-tests/native.log`
  and its `results/accounting-focused.trx` retain the first result: 15 passed,
  19 failed, none skipped. The failures reached fixture construction and reported
  the missing built context graph; they are not corrected behavior passes.
- `.artifacts/outcome-workflow-correction/CIS-0006/agent-focused-fixed/native.log`
  and `results/accounting-focused-fixed.trx` report 34 passed, zero failed and
  zero skipped after the fixture correction. The native Cobertura attachment is
  retained, but no changed-production coverage threshold pass is claimed here.
- `.cis/local/historical-accounting-repair/costs.jsonl` records successful Agent
  test-project builds, the failed focused test attempt and successful rerun with
  their elapsed costs. This review does not replace that accounting.
- The pinned scoped whitespace formatter and `--verify-no-changes` then completed
  successfully as `format-scoped-native` and `format-verify-native`. The preceding
  failed formatter invocation remains retained. Only the reviewed test file's
  whitespace changed; all seven other reviewed file hashes, including production
  source, remained unchanged. Read-only inspection found no material test change.

The later Plan selection passed 13 cases, making 47 selected test executions
across the Agent and Plan scopes, with no failures or skips in their final
selections. The local 257-file candidate was installed after its four affected
production assemblies matched both tested outputs and all installed files matched
the retained inventory. The actual allocation proof changed only five approved
existing owner caps, with one appended allocation and all protected non-cap
state unchanged. The earlier cancelled-owner refusal remained enforced.

The review also inspected the retained installation forecast correction: the
first dictionary-based byte estimate was wrong; the actual inventory established
83,322,936 incoming bytes and fit within the existing ceiling and reserve. The
complete 258-file rollback was preserved and relocated after verified drainage,
hash and capacity checks. These local facts do not establish release qualification.
Exact artifacts and the preserved failures are listed in
[verification](verification.md).

All 23 adopted engineering gates still need their
own current applicability/evidence assessment before formal CIS source task
completion can be claimed. This record is not a completion receipt, native
provider-run substitute or policy exception.

## Responsibility and verification scope

The accepted obligation is to update an existing historical accounting owner
without making its old contract executable or multiplying capacity. The simpler
existing alternatives were inspected: allocating a current child is correctly
refused as a new owner, and updating the historical contract would discard the
preserved contract boundary. Reopening completed work, changing ancestry or
editing ledger state is not an acceptable workaround.

The correction reuses the existing Plan contract reader/history resolver and
ledger. It adds one default, fail-closed companion read and one narrow accounting
predicate, not another accounting schema, provider framework, authority store or
test harness. Verification extends existing service/controller fixtures. No
material product-responsibility or verification-machinery expansion was found.
Maintenance cost is the small additional reader/predicate and negative cases;
exact long-term cost is unknown. Actual build/test costs remain in the retained
cost ledger. The review recommends using this bounded functional repair for
authorized continuation under the controller's existing authority, while retaining
every broader unresolved qualification.

A separate context-limited model reader read only this record and correctly
identified the review result, actual native pass, available next step and remaining
verification limits. Its one wording concern was corrected by making the review's
recommendation explicitly advisory. This was a wording check, not human acceptance
or additional native evidence.

## Eight-file reviewed snapshot

SHA-256 values below identify the reviewed source/manual bytes after the fixture
and legacy-provider corrections, successful focused rerun and pinned whitespace
formatting. The focused test report predates the whitespace-only test-file update;
its former hash was `c9f95506ba17fb3aff2802f27960e3572c68b42ed76ff627b2af2bf1ebae6073`.
The formatted test was read again without finding a material change. A later
source or formatting change needs a fresh hash comparison and review of its
material effect; these hashes are not a package or installation inventory.

| Path | SHA-256 |
| --- | --- |
| `src/Cis.Abstractions/CisEngineeringContracts.cs` | `170a5036412b39136c3c64f80612e85d3882de8927e8e7eb95ba0cc7bf50203d` |
| `src/Cis.Modules.Plan/PlanningService.cs` | `2939172e012b73bd94db9f13688c347031bddea8e0ba06369e8310642bc561fd` |
| `src/Cis.Modules.Agent/AgentService.WorkControl.cs` | `b505f43d3db58ee24f7b38e6b871ec8b4c562070f037b9df65f318ffebb23a7f` |
| `src/Cis.Modules.Agent/AgentService.WorkTimeAmendments.cs` | `bd83233395fbc157328de7914471b89f5ace23131eaffda066ca4678c045e390` |
| `src/Cis.Modules.Agent/AgentService.cs` | `139a8f6a633104c563b75a8b7e00620129809166d92069c4b547acd3d2e74a66` |
| `src/Cis.Modules.Agent/AgentService.OutcomeAuthorization.cs` | `411fb017cc7a31bacab4443711eb5a1a7e95a02ef023e015fd075cc132637e39` |
| `tests/Cis.Modules.Agent.Tests/OutcomeNativeWorkflowTests.cs` | `b6df994b07482e4b38dc853e2b898b87e7e4fe79e2f2d0f7053c64d85ab5c067` |
| `docs/manual/cis_agent_work.md` | `597df36452a84a79dc79b0fc08e580399fff6f46563b545a8571d73b6aaba164` |
