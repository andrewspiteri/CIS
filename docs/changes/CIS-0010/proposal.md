---
title: "Correct scoped story evidence after review"
type: change-proposal
record_format: proportionate
status: Proposed
change_id: CIS-0010
outcome: "Keep independently reviewed scoped story evidence compatible with the native coverage contract and record authored impact against the reviewed delivery comparison."
baseline_kind: git
baseline: "d2ed6b4fbd003bc63bd31c6b18424d8a9e8685f0"
graph_build_id: "sha256:b36cf014a0d40216b5e9cf1adb08eb80169825467639db573c8374402698596b"
impact_roots: "[]"
repository_baselines_path: creation-inputs.json
repository_baselines_sha256: "sha256:44a42edb2ef0a0760ccbdf28ebe159e36e2dd4e05cb0d53227b74d5abc7434ed"
authority: proposed
---

# CIS-0010: Correct scoped story evidence after review

## Outcome

Keep independently reviewed scoped story evidence compatible with the native coverage contract and record authored impact against the reviewed delivery comparison.

## Impact roots

No roots declared. Supply roots to `cis impact analyse`.

## Constraints

- Necessary tasks and supporting work derive from the recorded outcome authorization.
- Changes outside its scope or overall limits require a specific decision.

## Acceptance criteria

- Scoped story review accepts the unique native report selected during reconciliation and retains the exact candidate and artifact bindings.
- Review accepts valid zero-measurement evidence. Closing checks enforce coverage applicability and the minimum percentage for applicable coverage.
- The documentation readiness check passes against the pull request's retained base with a current authored-impact disposition.
