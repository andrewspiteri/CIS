---
title: "Bound verification storage and account for unclassified output"
type: change-proposal
record_format: proportionate
status: Proposed
change_id: CIS-0011
outcome: "Expose total local usage and retire only settled, delegated work while preserving evidence, recovery and existing accounting."
baseline_kind: git
baseline: "5a5ec8ef61934a80d707dd9e07fcac34bea665a1"
graph_build_id: "sha256:7db917fd36b22de77ff283faca1b53d54460a3f43d9d5cee50a5042d8f6e6c44"
impact_roots: "[]"
repository_baselines_path: creation-inputs.json
repository_baselines_sha256: "sha256:395567bdb438b4a26d69270a992526da0e508be7c5861c52afd3fea1c548eb51"
authority: proposed
---

# CIS-0011: Bound verification storage and account for unclassified output

## Outcome

Expose total local usage and retire only settled, delegated work while preserving evidence, recovery and existing accounting.

## Impact roots

change-impact-studio:reference:local-artifact-retention and change-impact-studio:spec:local-artifact-retention

## Constraints

- Necessary tasks and supporting work derive from the recorded outcome authorization.
- Changes outside its scope or overall limits require a specific decision.

## Acceptance criteria

- Reconcile local logical bytes and file counts including unconfigured and management output. Surface incomplete scans and retain opt-in integrity digests.
- Honor latest evidence, native stop and settlement, owner delegation, recovery and budget boundaries at individual run scope.
- Exclude generated inputs from snapshots and retire only recoverable completed workspaces. Preserve exact dirty inputs, prior review evidence and task accounting.
