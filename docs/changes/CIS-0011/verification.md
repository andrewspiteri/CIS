---
title: "CIS-0011 verification"
type: verification-record
status: Draft
change_id: CIS-0011
---

# Verification storage checks

## Scope

Base commit `5a5ec8ef61934a80d707dd9e07fcac34bea665a1`. The draft covers the CLI, artifact service, native testing settlement, isolated agent work, starter and adopted policy. Existing source selection, approval, restoration and evidence gates still apply. The branch does not ship a user interface.

## Observations

| Release check on Windows | Result |
|---|---|
| Host build | Succeeded with zero warnings and errors |
| Artifact module | 57 passed, including metadata-only locked payloads, census totals, delegated cleanup, archive verification, file pressure, wildcard profiles and the native output lease |
| Native mutation service | 72 passed, including cancellation, held and safely stopped scratch, caller environment, failure diagnostics and independent postflight checks |
| Agent storage, Git and review | 34 passed across isolated dirty inputs, prior-work recovery, verified adoption, review failure, superseded evidence and native provenance. A separate 12-case selection checked repeated review, authoring, resume and dirty inputs. The final 10-case recheck included actual producer cleanup with delegation. Selections overlap. |
| Starter | Nine checks passed, including idempotent setup |
| Consumer census | Two independent metadata walks matched at 630,831 files and 72,132,698,725 logical bytes. Both skipped two linked directories. The owner-scoped plan distinguished owned, protected, reusable and unclassified output. No paths or payloads are exported here. |

The initial standalone test run inherited a parent repository through the Windows temporary directory. The controller refused unassociated execution. The successful run used an isolated temporary test root. This did not change adoption settings. Tests used .NET 10 Release and the existing module test projects. The native selection was `MutationRunServiceTests`. No broad mutation campaign, Linux runner or external deployment formed part of these checks.

## Review boundaries

The initial graph was built from the base checkout. Subsequent code and documentation edits make the derived graph stale. Use the complete branch diff against the base alongside the CIS diff, since some edits predate the generated draft snapshot. The proposed impact findings require human disposition and a bounded plan. Local test results do not constitute plan acceptance, release approval or an allocation.
