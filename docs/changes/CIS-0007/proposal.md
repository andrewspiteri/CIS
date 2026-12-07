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

At CISLIB revision `8196a7c110635008182d831efd24ccbe62adc168`, the bound Management, Configuration, and Rule Engine sources returned complete coverage with 21 tables, 137 columns, 28 foreign keys, and four indexes.

The exact pinned Operations installation and v2 migration were verified against their Git blobs, then applied in order to a disposable PostgreSQL 18.7 instance with UTF-8 encoding and 8,192-byte blocks. The migration recorded schema version 2. The exact pinned Coordination installation was verified and applied in the same instance under its own schema.

| Selected target | Direct parsing of guarded SQL | Verified schema-only export |
|---|---|---|
| Operations installation and v2 migration | Partial coverage with two tables and 21 columns. The unresolved guards block readiness. | Complete coverage with four tables, 53 columns, two foreign keys, and four separately declared indexes. |
| Coordination installation | Unsupported coverage. The unresolved guard prevents applying the installation block. | Complete coverage with two tables and 13 columns. |

Both generated exports matched the PostgreSQL catalog counts. Each export retained the SHA-256 digests of the LF-normalized original sources and declared runtime inputs. The CLI previewed and applied each export, then verified complete, current ERD and data-dictionary output. Changing a bound input caused the readiness check to fail until the export basis matched again. These results establish coverage for the selected disposable targets. Whole-CISLIB readiness remains unassessed. [Source-bound PostgreSQL export procedure](../../manual/cis_docs_refresh.md#generate-a-source-bound-postgresql-export)
