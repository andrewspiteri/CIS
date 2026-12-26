---
title: "Local Artifact Retention and Recovery"
type: technical-specification
status: Active
owner: "Andrew Spiteri"
last_reviewed: "2026-10-26"
review_cadence: "on artifact family, storage, privacy, cleanup, or recovery change"
cis:
  stable_id: change-impact-studio:spec:local-artifact-retention
---

# Local artifact retention and recovery

## Scope

Explicit inventory and plan walk regular files beneath `.cis/local` once for the census, including legacy, unconfigured and management paths. Group logical bytes and files by immediate root, family and disposition. `--under` changes the census scope. Show available volume bytes separately. Skip links, report skipped counts and surface inaccessible paths as incomplete. Doctor samples top-level names and inspects configured candidate metadata without a whole-store census. Ordinary inventory omits entry digests unless `--digests` is requested. Archive verification and deletion recheck exact content.

Only declared immediate entries can be candidates. Reject traversal, overlapping paths and the management root. Permit specific management leaves under the existing ownership checks. Never archive management data recursively or independently evict an archive and its manifest. Completed cleanup receipts can expire under policy. Pending, partial and malformed managed receipts stay protected.

A family declares path, age, newest entries to retain and action. Optional sixth and seventh integer columns limit live bytes and files. Missing cells leave those dimensions unbounded. Only mutation profile runs and preserved incremental profile reports support single profile wildcards. Rank each profile independently, giving explicit paths precedence. Current native evidence and active or uncertain output remain protected.

- `preserve`: report size and hashes, never remove;
- `archive`: compact eligible entries into a verified reversible ZIP;
- `delete`: remove eligible derived entries after writing a hash tombstone.

Inventory and plan are read-only. Compact, clean, and restore require explicit `--yes` confirmation.

## Planning and producer settlement

Rank entries by most recent contained file time, breaking ties by path. Retain the newest configured count. Select eligible old entries, then the oldest remaining unprotected entries until both budget dimensions fit or no candidates remain. Report live, eligible and projected usage, protected bytes and unmet limits. A protected overage permits independent eligible cleanup with a warning. A blocked budget with no candidates requires owner review. Unknown roots grant no authority.

Report configured live bytes, management bytes and ZIP bytes separately. Count management entries once and include ZIP bytes only once. The census also covers unconfigured local output. Use the owner inventory for exact registered external scratch and outstanding reservations. Never add overlapping totals.

The manual confirmation rule is independent of delegated producer retirement. Successful mutation postflight under the existing native lease may retire up to four eligible summaries and their stopped run output after verifying original settlement, authority, task and cleanup delegation. Preserve current native results, protected paths, time and attempt accounting. Recovery rechecks exact scratch location and stop evidence. Expiration alone cannot prove termination. A pending cleanup receipt identifies intent. Only the recorded removed paths establish successful deletion.

Freeze tracked changes and required new source inputs without copying generated stores. Only after verified application may the final detached story worktrees be removed through Git, preserving the reviewed commit and run evidence. Keep unfinished work and earlier correction inputs. A repeated read-only review can retire a previous equivalent disposable workspace while retaining the latest copy and both review receipts.

## Archive integrity

Compaction hashes every immediate file or directory entry, creates a ZIP using repository-relative names, then streams its expanded content through bounded hashing before moving the ZIP into place. Verification does not create a full extracted temporary copy. It checks every candidate's expanded size and digest, retaining the existing directory hash convention of sorted relative file names followed by their bytes. Only then are originals removed. A manifest records archive identity, family, timestamp, ZIP path/digest, entry kind, size, digest, and last-write time.

Archives retain the 100,000-entry and 20GiB expanded-size limits. Verification rejects traversal, duplicate paths, symbolic links, undeclared entries, missing content and digest or size mismatches. Actual streamed bytes must match each ZIP entry's declared length; directory entries have no payload. Retrieval and restore verify the archive's content against the manifest before extracting requested content, including when the ZIP digest itself has been rewritten.

Retrieval verifies the ZIP digest and extracts all or one retained entry into `.cis/local/artifacts/retrieved/` without changing original locations. Restore additionally preflights original locations and refuses different existing content; it never overwrites a conflict.

Delete cleanup creates a tombstone with the same entry metadata before removal. A tombstone proves what was removed but cannot recover its bytes.

Mutation run directories use a small delete-policy budget by default. Diagnostic
and iteration artifacts are transient: retain a failing native report, assessment
and necessary run context only while useful for an open issue or current gate.
Remove successful canary captures, duplicate reports and superseded diagnostics;
remove the remaining issue-specific artifacts after resolution. A brief outcome
and commit reference can remain. Explicit qualification and release retention
requirements still apply to their own records.

The planner does not determine issue resolution. Review cleanup after writers
finish and review the profile before removing protected entries. Copying completed
diagnostics into permanent archive bundles is not the default retention strategy.

## Idempotence and failure

No candidates produces `unchanged`. Invalid policy, missing archives, digest mismatch, traversal, and restore conflicts fail before destructive work. The management root and unknown descendants cannot become retention families. Its known generated `archive`, `retrieved`, `restore` and `cleanup` subtrees may use explicit delete or preserve policies under the existing ownership and leases. Re-archiving them remains rejected. Exact controls, pending output and current required results remain protected; an operation does not protect every historical management artifact merely by reserving its own output.
