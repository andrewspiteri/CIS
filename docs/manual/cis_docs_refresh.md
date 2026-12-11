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

A comprehensive Git check revisits the retained authored-comparison bases as well as working-tree changes. Committing an implementation edit keeps any affected authored disposition subject to review. A tracked receipt that disappears blocks comprehensive readiness. A current receipt from a later change can cover a closed comparison when its Git base follows the earlier base and its validated source and document digests cover the same affected scope. A scoped CI comparison reports unreadable historical dossiers as advisory when they have no evidence or changes in that comparison.

## Repairing documentation

Review the reported coverage and affected artifacts. Resolve unavailable or ambiguous inputs before relying on the result. A pristine generated Draft can migrate to a managed block. To adopt a block in an existing reference, place `<!-- cis:documentation-maintenance:adopt -->` on its own line where the current facts belong. Review the surrounding prose and label any retained inventory as historical. Preview the conversion before applying it. Register new Markdown with stable IDs and front matter so it can be cataloged.

For PostgreSQL targets with multiple source files, add `.cis/schema-targets.json`. Declare each target ID and default schema, map schema identifier placeholders where needed, and list the baseline and migrations in their actual order. A `csharp` source selects a method and can declare its identifier helper and schema argument for supported static SQL strings. An `export` source is a versioned JSON schema export with its source digests. See the [maintenance specification](../specs/documentation-maintenance-and-completeness-spec.md#7-persistence-and-design-source-interpretation) for the source contract and coverage limits.

Existing repositories can record `documentationDebt` entries in `.cis/engineering-adoption.json`. Each entry names an `obligationId`, repository-relative `artifact`, exact `sourceDigest` from the report, `owner`, and `remediationChange`. The report shows whether that basis still matches. Required debt continues to block readiness for an affected scope.

After an upgrade, run `cis references discover` to refresh a disposable inventory created under an earlier identity schema. `cis references reconcile` remains additive for legacy tables. Use `cis docs refresh` for sections with managed ownership.

When adopting existing workflow rows, use the Evidence column to bind a governed workflow ID to its declaration's repository-relative path. This identifies the owner when separate implementations declare workflows with the same name. The managed rows retain the evidence path and the authored Meaning values.

Discovered package declarations enter the catalogue as Draft. An adopted catalogue may contain the older Active label. The original table preserves that label, and the managed table uses Draft until a maintainer records Verified.

## Generate a source-bound PostgreSQL export

Use an export when an ordered installation or migration needs database settings or stored state to resolve a SQL guard. Run the exact selected sources in deployment order against an authorized disposable PostgreSQL instance. Apply the repository's declared schema and other deployment inputs. Record the source revision, target parameters, server version, encoding, and relevant settings used to produce the result.

Collect the selected schema with `pg_dump --schema-only --no-owner --no-acl --no-comments --schema=<name> <database>`. Review the dump and retain the generated object definitions in order. Omit only the dump's transport and session scaffolding, such as the psql restriction markers, session setup, and default tablespace and access-method settings emitted for the dump. Preserve table definitions, defaults, constraints, indexes, and identity declarations with their sequence options. For serial columns, keep the generated sequence, the `ALTER SEQUENCE ... OWNED BY` statement, and the column's `nextval` default. CIS documents the table column and default. [PostgreSQL pg_dump reference](https://www.postgresql.org/docs/18/app-pgdump.html)

Save the generated SQL in a `*.schema-export.json` file with `schemaVersion: 1`, the target ID in `target`, the generating tool and version in `generator`, and the SQL text in `sql`. The `sourceDigests` object maps repository-relative filenames of the original sources and recorded target inputs to their SHA-256 digests. Normalize line endings to LF before hashing the UTF-8 bytes of each input. Keep the original guarded source files as the digest inputs.

Select the export as the target's ordered input in `.cis/schema-targets.json`. CIS checks the source digests each time it assesses the target. An edited source requires regeneration and another preview before documents can become current.

```json
{
  "schemaVersion": 1,
  "targets": [
    {
      "id": "operations",
      "defaultSchema": "operations",
      "sources": [
        { "path": "db/operations.schema-export.json", "format": "export" }
      ]
    }
  ]
}
```

Run `cis docs refresh --repo <path> --dry-run --format json` and inspect coverage for the ERD and data dictionary. Apply the reviewed plan hash and run `--check` to verify the generated artifacts.

### Use a native catalog export

When the effective schema has PostgreSQL partitions, attached indexes, domains or enums, a version-2 export can carry the native catalog facts directly. Provision each declared target in a disposable database using its exact installer and settings. Collect schema metadata only. Record the PostgreSQL version and capture procedure in `generator` and bind every applicable repository source and target input in `sourceDigests`. Include the capture procedure in that basis when it is a repository file.

Use the same `format: "export"` binding and `*.schema-export.json` extension. Each native catalog export is the sole schema input for its target and includes `schemaVersion: 2`, `target`, `generator`, `sourceDigests` and `catalog`. Bind multiple selected layouts as separate targets. Use a distinct export for each target, including layouts that use the same schema and table names.

| Catalog row | Required facts |
| --- | --- |
| `tables` | Each row has `schema`, `name`, and complete `columns`, `constraints`, and `indexes` arrays. Include the native `partitionKey` on a partitioned table. On a partition include `parentSchema`, `parentTable`, and `partitionBound`. |
| Columns | Record `name`, the formatted PostgreSQL `type`, and boolean `nullable`. When present, include `default`, `generated`, `identity` (`always` or `by default`), and `collation`. |
| Constraints | Record `name`, `kind`, ordered `columns` and native `definition`. Kinds are `primary-key`, `unique`, `foreign-key`, `check`, `not-null`, `exclusion`, and `constraint-trigger`. For a foreign key include `referencedSchema`, `referencedTable`, ordered `referencedColumns`, the native actions and the match mode. Set `notValid` for an unvalidated constraint. |
| Indexes | Record `name`, ordered direct key `columns`, native `definition`, and boolean `unique`, `partial`, `valid` and `hasExpressions`. Include `parentSchema` and `parentIndex` for an attached index. Include a constraint's index even when both share a name. |
| `types` | Each row has `schema`, `name`, and `kind`. A `domain` has `baseType`, boolean `nullable`, optional `default`, and `constraints` with names, definitions and `notValid` when applicable. An `enum` has its ordered `labels`. |

Project tables and types from the selected owned schemas and retain any table or index endpoints needed to resolve their declared relationships. Keep empty inventories explicit. CIS checks the export's structure, relationships and source digests offline. Rerun the capture against the selected target when the bound sources or deployment inputs change.

## Authored dispositions

Preview with `--change <id> --format json` and inspect the `authored-impact` obligation. Use the reported `artifactIds` to cover the affected documents. Copy `semanticDigest` to each resolution's `sourceBasisDigest` and `sourceDigest` to `documentContentDigest`. Include the actual actor, a rationale tied to the changed behavior, and evidence with repository, path, and locator. Evidence must resolve to files in the current Git source scope or the retained baseline and cover at least one affected source or document. Locators can use a line range such as `L12-L16`, a Markdown anchor, or exact text in the file. For a deleted file, set `revision` to the repository's full retained change baseline and cite a locator in that revision.

Submit each workspace participant's resolution with its top-level `repositoryId`. The authority dossier stores each participant's disposition against that participant's sources and baseline. Refresh the disposition if either the implementation or affected authored content changes. Commit the assessed files before closing a workspace change. An unresolved decision continues to block readiness after its disposition is recorded.

To prepare evidence for a CI comparison, preview and apply with the same `--base <revision>` that CI uses, together with a Git-backed `--change <id>`. The dossier can keep separate dispositions for the CI comparison and the retained change baseline. A base-only check looks for a saved disposition bound to that comparison and the exact source and document digests. If the retained change baseline adds sources outside the CI delta, use a dossier with the CI baseline for that receipt. Commit the saved change evidence alongside the affected documentation.

A standalone change created without Git can use its retained graph input snapshot. Submit evidence against current files in that repository's input inventory. For a deleted graph input, use the retained graph build ID as `revision` and `sha256:<digest>` as `locator`, using the exact hash recorded for that path in the dossier's `creation-inputs.json`. Historical line, heading, and text locators require a retained Git commit.

## Recovering an interrupted publication

If the command reports interrupted publication after the publishing process has stopped, use the journal in `.cis/local/documentation-maintenance/pending` in the repository or workspace authority that started the publication. Hold exclusive handles on `apply.lock` in the same recovery directory of the authority and each affected participant while inspecting or changing the recovery state. Acquire the locks in absolute path order, using case-insensitive ordering on Windows, and stop if any lock is unavailable.

For each entry in `inventory.json`, compare the current file and the files at its displaced, staged, rollback-displaced, and rollback-staged paths with the saved original and the proposed digest. A displaced file may hold an edit even when the current path is empty. Preserve any differing copy until the edit has been reconciled. Restore the attempted writes before retiring the journal.

If `pending` is empty, check that neither `publication.json` nor `inventory.json` was created and confirm that the attempt wrote no canonical files. You can then remove the empty directory while holding the locks.

Before retiring the journal after rollback, compare `pending/publication.json` with `graph-pending.json` in the same recovery directory. Retire a graph marker created by the rolled-back attempt only when `ownsNewGraphMarker` is true and the `transactionId` values match. Preserve an inherited marker identified by `inheritedGraphMarkerDigest`. Keep the recovery records for inspection when ownership is unclear.

An affected workspace participant has a local `workspace-pending.json` in its recovery directory. Once the files are restored and the graph marker is reconciled, rename the authority's `pending` directory to `settled-<transactionId>`. Re-read each participant marker while still holding the locks. Match its transaction ID against the archived `publication.json`, its authority ID against the authority's `.cis/repository.yml`, and its participant ID against both the local repository ID and the archived participant inventory. Clear matching markers while holding the locks. Preserve the archive and any unmatched markers.

When only a settled graph publication remains, preview and apply again in its original repository or workspace scope. Use the `workspaceParticipants` map in `graph-pending.json` to restore any original participant registrations. If an older workspace marker lacks that map, recover the original participant IDs and absolute paths from the registry used for the publication. Record that verified map in the marker while holding the publication locks before retrying.

## Exit codes

| Code | Meaning |
| --- | --- |
| `0` | Preview produced a plan, or the selected readiness check passed. Inspect `documentationReady` on previews. |
| `2` | The invocation, repository configuration, or requested scope could not be resolved. |
| `5` | Required documentation is incomplete, a stale plan was rejected, or publication needs recovery. Inspect the diagnostics and applied file list. |

[`cis docs validate`](cis_docs_validate.md) continues to check catalog and Markdown structure. The maintenance check also evaluates source-backed currency.
