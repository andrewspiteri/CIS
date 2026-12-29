---
title: CIS-0011 verification
type: verification-record
status: Draft
change_id: CIS-0011
---

# Verification

| Task ID | Check | Command or artifact | Result | Notes |
| --- | --- | --- | --- | --- |
| WORK-001 | HE-T01 to HE-T08 | Abstractions and workflow tests | Passed | Exact inheritance, 1,000 compositions, distinct child inputs, a direct 8,192-character PATH, limit checks, ten concurrent launches, failure, cancellation and timeout. |
| WORK-001 | HE-T09 and HE-T10 | Incremental and mutation environment tests | Passed | Native unit, baseline, postflight, recovery, mutation and canary probes checked the SDK flag and compared path digests. A declared PATH masks ambient changes. Changing the declared PATH invalidates retained results. |
| WORK-001 | HE-T11 | Provider and agent tests | Passed for fixtures | Includes provider mocks and text generation. No live provider session was used. |
| WORK-001 | HE-T12 | `node --test vscode-extension/test/*.test.js` | Passed | All 344 tests passed. The packaged adapter also passed with an absolute executable path containing spaces. |
| WORK-001 | HE-T13 | Host tests and packaged CLI | Passed | Missing, empty, unavailable and over-limit cases, counts and supported formats. |
| WORK-001 | Static writer checks | `node --test tools/check-host-environment.test.mjs` and `node tools/check-host-environment.mjs` | Passed | Seeded violations rejected. Reviewed 765 executable sources with the automated check. Static inspection cannot identify every indirect writer. |
| WORK-001 | HE-W01 and HE-W03 | `tools/test-host-environment.ps1` in local mode | Passed locally | Three standalone cycles with import previews, workflow, graph, doctor and repeated host queries. Three private tool cycles included a failed installation, install, update, launches and uninstall. A new Windows user and forced interruption were not tested locally. |
| WORK-001 | HE-W02 | Packaged workflow probe | Partial | Each of three child launches received 0 with the calling flag absent. First-use SDK setup in fresh CLI homes is reserved for the disposable runner. |
| WORK-001 | HE-W04 | Installation guide | Inapplicable | Automatic setup uses standalone files or a private tool directory. Global installation guidance was removed. |
| WORK-001 | HE-W05 and HE-W07 | Native fixtures and package checks | Passed for focused cases | Windows snapshots matched after the test groups. A full mutation campaign and end-to-end validation utility run were not performed. |
| WORK-001 | HE-W06 | `tools/test-packaged-extension.cjs` | Partial | The extracted adapter succeeded against the packaged executable, including a failed command. Real editor activation and reopening with a clean profile await Windows CI. |
| WORK-001 | HE-W08 | Historical reproduction | Unavailable | The original writer, exact binary and triggering command are unconfirmed. No unguarded reproduction was attempted on a workstation. |

## Local evidence and release boundary

The source is the working change over the Git baseline in [the proposal](proposal.md).
The local packages are verification builds of 0.3.0. They have no release approval.

- The Windows release build and incremental validation tool built with SDK 10.0.405.
  The focused checks passed across 86 distinct .NET cases. The process PATH and
  the raw user and machine environment entries matched before and after the
  checked groups, including the presence and type of each value.
- All 85 focused Linux cases passed under Ubuntu 24.04 with the same SDK and
  PowerShell 7.6.11. The self-contained executable reported the process scope.
  Hashes of the checked user and system shell startup files stayed unchanged.
- The package audit initially blocked publication with NU1903. The build used
  YamlDotNet 18.1.2 with auditing enabled. The packaged adapter check initially
  compared build metadata as part of the version. It passed after comparing the
  release version while retaining prerelease identifiers.
- The CI and release workflows require `tools/test-host-environment.ps1
  -DisposableRunner` on Windows before publishing artifacts. Check the actual run
  and package hashes at release time. The full hosted workflows have not run
  for this working change. Keep qualification open until that evidence exists.

## Reference checks

A method-only change in a file containing a record initially selected the
physical data dictionary. A regression test reproduced the issue. The focused
comparison now checks C# declarations separately while keeping physical schema
sources in scope. All 144 reference tests passed, including changes to record
fields and embedded SQL. The existing schema-binding diagnostics remain
visible when reviewing unrelated launch code.

## Windows verification packages

These hashes identify the initial local packaging run before the reference
comparison correction. Use the hosted run for the final commit.

| Artifact | SHA-256 |
| --- | --- |
| `change-impact-studio-0.3.0-win-x64.zip` | `8FD9F5CB443C5157B7C2EBFA7BE2B7B8138FC520E8AD7D8844726958E39173EA` |
| `AndrewSpiteri.ChangeImpactStudio.0.3.0.nupkg` | `40BB91673B76AD7B16956151748B46A9440C2F692C53B00A501690AEBBFFFFE7` |
| `change-impact-studio-0.3.0.vsix` | `8917CB8E748F3A0065D8443C73C4D5CF8794A15A25A27BEFC59B48D40E9E09B4` |
