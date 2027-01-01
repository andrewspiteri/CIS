---
title: "Current CIS development"
type: reference
status: Active
owner: "Repository maintainers"
last_reviewed: "2026-11-30"
review_cadence: "on development behavior or release change"
cis:
  stable_id: change-impact-studio:reference:current-development
---

# Current CIS development

Build CIS from `main` to use the task context and test evidence workflows below.
The latest source changes covered here were merged on 25 November 2026. For a
packaged installation and its version-specific notes, see the CIS 0.3.0 release.
[Build from source](../../README.md#41-building-from-source) · [Merged changes](https://github.com/andrewspiteri/CIS/pull/4) · [CIS 0.3.0 release](https://github.com/andrewspiteri/CIS/releases/tag/v0.3.0)

## Inspect the current context for a task

Prepare a task already recorded in its change dossier. With the Context module
available, CIS checks or refreshes the graph and assembles `taskContext` from
the task's links to requirements, constraints, components, source and verification
evidence. The advisory context accompanies the digest-bound task instructions.

```text
cis agent prepare <change-id> <task-id> --summary
cis agent prepare <change-id> <task-id> --format json
```

Use `--summary` to see freshness, blockers, omission counts and where to find the
detail. Use the ordinary JSON output to inspect the delivered context. A linked
test identifies a candidate check. If the context reports a recorded pass, inspect
its provenance and verify the native result against current inputs before relying
on it. Assess criterion coverage separately. [Task preparation](../manual/cis_agent_prepare.md) · [Context packs](../manual/cis_context_pack.md)

## Inspect impact against current implementation

Use an existing change dossier to inspect a current implementation projection.
This mode returns `applied: false`. Use the dossier to review the historical
proposal, graph baseline and finding dispositions.

```text
cis impact analyse <change-id> --current --format json
```

Check `decisionSuitability` even when the command exits successfully. The
`incomplete-current` value means graph diagnostics or analysis limits leave
impact unassessed.
[Current impact analysis](../manual/cis_impact_analyse.md)

## Select tests and verify retained results

From the target repository, use its repository-relative incremental test profile
to preview selection or check saved evidence. Both operations read evidence
without launching native tests.

```text
cis test incremental plan --profile <profile.json> --format json
cis test incremental verify --profile <profile.json> --format json
```

For C#, selection includes compiler-bound declarations and member dependencies,
including partial types and inheritance or interface relationships. When CIS cannot
reliably narrow an affected dependency family, it reports the uncertainty and uses
the profile's configured full filter. Retained results can be reused while relevant
source, tests, configuration, tools and other material inputs still match, and any
required settlement is resolved. Verify reports on the declared scope. Use the
release qualification workflow for the separate release decision.
[Incremental testing](../manual/cis_test_incremental.md)

## Reconcile a selected workflow scope

When a recorded workflow ran a subset of registered suites for a task, identify
each suite with its own `--suite` option. Every selected suite needs a bound step in
that workflow. Omit `--suite` to assess the full profile.

```text
cis test reconcile --run <workflow-run-id> --suite <suite-id> --format json
```

`scope-passed` applies to the selected suites. The result lists the omitted suites
as unassessed and records a separate reference for the selected evidence. For a
Playwright run, review the exact case and project identities and the recorded
attempt outcomes before relying on the result for a browser journey.
[Test reconciliation](../manual/cis_test_reconcile.md)
