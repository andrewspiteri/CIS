---
title: "Address documentation maintenance review"
type: change-proposal
record_format: proportionate
status: Proposed
change_id: CIS-0007
outcome: "Keep documentation readiness and published evidence accurate for the changes reviewed in PR #6."
baseline_kind: git
baseline: "2cb3e31c4ee8a967e5e0c64de211b4af94fa9090"
graph_build_id: "sha256:85efba2185c74c5113fc3eff923c5f3fecd87e13afc255b4e623e9d3778d00fa"
impact_roots: "[]"
repository_baselines_path: creation-inputs.json
repository_baselines_sha256: "sha256:9062668adf9bacec14a9b2eb3382d8fe0e0d67d37e93f16725e3b54b5c677133"
authority: proposed
---

# CIS-0007: Address documentation maintenance review

## Outcome

Keep documentation readiness and published evidence accurate for the changes reviewed in PR #6.

## Impact roots

No roots declared. Supply roots to `cis impact analyse`.

## Constraints

- Necessary tasks and supporting work derive from the recorded outcome authorization.
- Changes outside its scope or overall limits require a specific decision.

## Acceptance criteria

- The workspace and CI documentation checks require current, source-bound dispositions for affected authored material.
- PostgreSQL schema coverage and ERD facts reflect ordered migrations, index uniqueness, and effective nullability.
- Scoped checks include affected incoming links, and comprehensive checks inspect all cataloged documentation.
- The hosted verification jobs build their native fixtures, test the solution, and reach the documentation readiness gate.

## Repository-wide readiness

The PR's readiness check evaluates its Git delta. CIS still has repository-wide work to reconcile the authored command, configuration, module ownership, and permissions references with generated ownership. The ERD and data dictionary require explicit source bindings and coverage for the embedded PostgreSQL example and SQLite sources. These findings remain blocking in the comprehensive check.

## Pinned CISLIB source check

At CISLIB revision `8196a7c110635008182d831efd24ccbe62adc168`, the bound Management, Configuration, and Rule Engine sources returned complete coverage with 21 tables, 137 columns, 28 foreign keys, and four indexes. The ordered Operations sources returned partial coverage with two tables and 21 columns. The Coordination installation returned unsupported coverage. The Operations and Coordination diagnostics identify runtime guards whose effects require a verified schema export.
