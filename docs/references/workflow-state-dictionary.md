---
title: "Workflow State Dictionary"
type: reference
status: Draft
owner: Repository maintainer
review_cadence: on change
cis:
  stable_id: change-impact-studio:reference:workflow-state-dictionary
---

# Workflow State Dictionary

Governed by `change-impact-studio:spec:workflow-state-dictionary`. The inventory below reflects observed workflow state declarations. Review individual states and permitted transitions before changing this document to Active.

<!-- cis:documentation-maintenance:v1 sha256=bea71f33187f574c2f0b1e9a78d687acba3630cce75c81657e8d29efe0663245 -->

## Observed implementation

Repository `change-impact-studio`. Semantic basis `7667bb670d3befdbf945803cb551fa2215b4b05345dacfc21c4fd640e98c7dd7`.

| Workflow ID | Workflow | State | Meaning | Allowed transitions | Triggering commands | Blocking rules | Terminal | Visibility / search behavior | Status | Evidence |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| WF-CIS-ABSTRACTIONS-ENGINEERING-GATE-STATE | EngineeringGateState | Failed | Declared state; evidence: src/Cis.Abstractions/CisEngineeringContracts.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft | src/Cis.Abstractions/CisEngineeringContracts.cs |
| WF-CIS-ABSTRACTIONS-ENGINEERING-GATE-STATE | EngineeringGateState | Inapplicable | Declared state; evidence: src/Cis.Abstractions/CisEngineeringContracts.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft | src/Cis.Abstractions/CisEngineeringContracts.cs |
| WF-CIS-ABSTRACTIONS-ENGINEERING-GATE-STATE | EngineeringGateState | Missing | Declared state; evidence: src/Cis.Abstractions/CisEngineeringContracts.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft | src/Cis.Abstractions/CisEngineeringContracts.cs |
| WF-CIS-ABSTRACTIONS-ENGINEERING-GATE-STATE | EngineeringGateState | Passed | Declared state; evidence: src/Cis.Abstractions/CisEngineeringContracts.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft | src/Cis.Abstractions/CisEngineeringContracts.cs |
| WF-CIS-ABSTRACTIONS-ENGINEERING-GATE-STATE | EngineeringGateState | Skipped | Declared state; evidence: src/Cis.Abstractions/CisEngineeringContracts.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft | src/Cis.Abstractions/CisEngineeringContracts.cs |
| WF-CIS-ABSTRACTIONS-ENGINEERING-GATE-STATE | EngineeringGateState | Stale | Declared state; evidence: src/Cis.Abstractions/CisEngineeringContracts.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft | src/Cis.Abstractions/CisEngineeringContracts.cs |

<!-- cis:documentation-maintenance:end -->
## Earlier catalog entries

These rows preserve the pre-refresh inventory, including test declarations outside the current observed source scope.

| Workflow ID | Workflow | State | Meaning | Allowed transitions | Triggering commands | Blocking rules | Terminal | Visibility / search behavior | Status |
|---|---|---|---|---|---|---|---|---|---|
| WF-CIS-ABSTRACTIONS-ENGINEERING-GATE-STATE | EngineeringGateState | Failed | Declared state; evidence: src/Cis.Abstractions/CisEngineeringContracts.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft |
| WF-CIS-ABSTRACTIONS-ENGINEERING-GATE-STATE | EngineeringGateState | Inapplicable | Declared state; evidence: src/Cis.Abstractions/CisEngineeringContracts.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft |
| WF-CIS-ABSTRACTIONS-ENGINEERING-GATE-STATE | EngineeringGateState | Missing | Declared state; evidence: src/Cis.Abstractions/CisEngineeringContracts.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft |
| WF-CIS-ABSTRACTIONS-ENGINEERING-GATE-STATE | EngineeringGateState | Passed | Declared state; evidence: src/Cis.Abstractions/CisEngineeringContracts.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft |
| WF-CIS-ABSTRACTIONS-ENGINEERING-GATE-STATE | EngineeringGateState | Skipped | Declared state; evidence: src/Cis.Abstractions/CisEngineeringContracts.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft |
| WF-CIS-ABSTRACTIONS-ENGINEERING-GATE-STATE | EngineeringGateState | Stale | Declared state; evidence: src/Cis.Abstractions/CisEngineeringContracts.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft |
| WF-CIS-MODULES-REFERENCES-TESTS-ORDER-STATUS | OrderStatus | Closed | Declared state; evidence: tests/Cis.Modules.References.Tests/ReferenceGovernanceTests.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft |
| WF-CIS-MODULES-REFERENCES-TESTS-ORDER-STATUS | OrderStatus | Open | Declared state; evidence: tests/Cis.Modules.References.Tests/ReferenceGovernanceTests.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft |
| WF-CIS-MODULES-REPOSITORY-TESTS-DEPOSIT-STATUS | DepositStatus | Matured | Declared state; evidence: tests/Cis.Modules.Repository.Tests/ReferencePreparationTests.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft |
| WF-CIS-MODULES-REPOSITORY-TESTS-DEPOSIT-STATUS | DepositStatus | Pending | Declared state; evidence: tests/Cis.Modules.Repository.Tests/ReferencePreparationTests.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft |
| WF-CIS-MODULES-REPOSITORY-TESTS-FAKE-STATUS | FakeStatus | Never | Declared state; evidence: tests/Cis.Modules.Repository.Tests/ReferencePreparationTests.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft |
| WF-CIS-MODULES-REPOSITORY-TESTS-ORDER-STATUS | OrderStatus | Completed | Declared state; evidence: tests/Cis.Modules.Repository.Tests/RepositoryInitializerTests.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft |
| WF-CIS-MODULES-REPOSITORY-TESTS-ORDER-STATUS | OrderStatus | Draft | Declared state; evidence: tests/Cis.Modules.Repository.Tests/RepositoryInitializerTests.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft |
| WF-CIS-MODULES-REPOSITORY-TESTS-ORDER-STATUS | OrderStatus | Submitted | Declared state; evidence: tests/Cis.Modules.Repository.Tests/RepositoryInitializerTests.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft |
| WF-CIS-MODULES-REPOSITORY-TESTS-OWNED-STATUS | OwnedStatus | Complete | Declared state; evidence: tests/Cis.Modules.Repository.Tests/ReferencePreparationTests.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft |
| WF-CIS-MODULES-REPOSITORY-TESTS-OWNED-STATUS | OwnedStatus | Draft | Declared state; evidence: tests/Cis.Modules.Repository.Tests/ReferencePreparationTests.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft |
| WF-CIS-MODULES-REPOSITORY-TESTS-VERIFICATION-STATUS | VerificationStatus | Pending | Declared state; evidence: tests/Cis.Modules.Repository.Tests/ReferencePreparationTests.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft |
| WF-CIS-MODULES-REPOSITORY-TESTS-VERIFICATION-STATUS | VerificationStatus | Verified | Declared state; evidence: tests/Cis.Modules.Repository.Tests/ReferencePreparationTests.cs. Transition semantics require review. | unknown | unknown | unknown | unknown | unknown | Draft |
