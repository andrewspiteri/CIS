---
title: "cis docs refresh"
type: command-reference
status: Draft
owner: CIS maintainers
review_cadence: on command change
cis:
  stable_id: change-impact-studio:manual:cis-docs-refresh
---

# `cis docs refresh`

Check whether required documentation matches the selected implementation scope. Preview a plan before applying generated changes. The check is read-only and reports source coverage separately from documentation currency and document lifecycle.

## Commands

```text
cis docs refresh --repo <path> [--base <revision>] [--change <id>] [--format human|json|agent]
cis docs refresh --workspace <path> [--change <id>] [--format human|json|agent]
```

- Default or `--dry-run` previews proposed files and returns a plan hash.
- `--yes --plan-hash <hash>` verifies the plan against current inputs before applying it.
- `--check` verifies readiness from current sources and saved documentation. Use it in CI and for final verification.
- `--resolutions <json-path>` requires `--change` and preview or apply mode. It submits a version-1 JSON disposition against the source and document digests reported for the selected change.

Use `--base` for a repository comparison with the effective working tree, including relevant untracked files. Use `--workspace` to assess owned participants and their authority projections. A passing scoped check applies to the reported scope. Run without a base or change selector for a comprehensive result.

## Repairing documentation

Review the reported coverage and affected artifacts. Resolve unavailable or ambiguous inputs before relying on the result. A pristine generated Draft can migrate to a managed block. To adopt a block in an existing reference, place `<!-- cis:documentation-maintenance:adopt -->` on its own line where the current facts belong. Review the surrounding prose and label any retained inventory as historical. Preview the conversion before applying it. Register new Markdown with stable IDs and front matter so it can be cataloged.

For PostgreSQL targets with multiple source files, add `.cis/schema-targets.json`. Declare each target ID and default schema, map schema identifier placeholders where needed, and list the baseline and migrations in their actual order. A `csharp` source selects a method and can declare its identifier helper and schema argument for supported static SQL strings. An `export` source is a versioned JSON schema export with its source digests. See the [maintenance specification](../specs/documentation-maintenance-and-completeness-spec.md#7-persistence-and-design-source-interpretation) for the source contract and coverage limits.

Existing repositories can record `documentationDebt` entries in `.cis/engineering-adoption.json`. Each entry names an `obligationId`, repository-relative `artifact`, exact `sourceDigest` from the report, `owner`, and `remediationChange`. The report shows whether that basis still matches. Required debt continues to block readiness for an affected scope.

After an upgrade, run `cis references discover` to refresh a disposable inventory created under an earlier identity schema. `cis references reconcile` remains additive for legacy tables. Use `cis docs refresh` for sections with managed ownership.

## Authored dispositions

Preview with `--change <id> --format json` and inspect the `authored-impact` obligation. Use the reported `artifactIds` to cover the affected documents. Copy `semanticDigest` to each resolution's `sourceBasisDigest` and `sourceDigest` to `documentContentDigest`. Include the actual actor, a rationale tied to the changed behavior, and evidence with repository, path, and locator. Evidence must resolve to files in the current Git source scope or the retained baseline and cover at least one affected source or document. Locators can use a line range such as `L12-L16`, a Markdown anchor, or exact text in the file. For a deleted file, set `revision` to the repository's full retained change baseline and cite a locator in that revision.

Submit each workspace participant's resolution with its top-level `repositoryId`. The authority dossier stores each participant's disposition against that participant's sources and baseline. Refresh the disposition if either the implementation or affected authored content changes. Commit the assessed files before closing a workspace change. An unresolved decision continues to block readiness after its disposition is recorded.

To prepare evidence for a CI comparison, preview and apply with the same `--base <revision>` that CI uses, together with a Git-backed `--change <id>`. The dossier can keep separate dispositions for the CI comparison and the retained change baseline. A base-only check looks for a saved disposition bound to that comparison and the exact source and document digests. If the retained change baseline adds sources outside the CI delta, use a dossier with the CI baseline for that receipt. Commit the saved change evidence alongside the affected documentation.

A standalone change created without Git can use its retained graph input snapshot. Submit evidence against current files in that repository's input inventory. Historical locators require a retained Git commit.

## Exit codes

| Code | Meaning |
| --- | --- |
| `0` | Preview produced a plan, or the selected readiness check passed. Inspect `documentationReady` on previews. |
| `2` | The invocation, repository configuration, or requested scope could not be resolved. |
| `5` | Required documentation is incomplete, a stale plan was rejected, or publication needs recovery. Inspect the diagnostics and applied file list. |

[`cis docs validate`](cis_docs_validate.md) continues to check catalog and Markdown structure. The maintenance check also evaluates source-backed currency.
