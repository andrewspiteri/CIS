---
title: CIS-0011 verification
type: verification-record
status: Proposed
change_id: CIS-0011
---

# Verification

The reviewed build passed its hosted checks. The table separates those
observations from follow-up tests and remaining gaps. This record supplies
evidence for review. It grants no change, installation or release approval.

## Hosted evidence for 15d63d2

[CI run 52438340664](https://github.com/andrewspiteri/CIS/actions/runs/52438340664)
passed all seven jobs for
[15d63d23f15e90b6fc00a2406a25be3cf8cda383](https://github.com/andrewspiteri/CIS/commit/15d63d23f15e90b6fc00a2406a25be3cf8cda383).

- [Windows verification](https://github.com/andrewspiteri/CIS/actions/runs/52438340664/job/162214865217)
  passed 3,344 .NET tests with four skips and all 344 JavaScript tests.
- [Linux verification](https://github.com/andrewspiteri/CIS/actions/runs/52438340664/job/162214865267)
  passed 3,340 .NET tests with eight skips and all 344 JavaScript tests.
- [Packaged Windows checks](https://github.com/andrewspiteri/CIS/actions/runs/52438340664/job/162246959015)
  ran on Windows 10.0.26100.0 with SDK 10.0.405. All 41 snapshot comparisons
  matched. Each comparison covered the process PATH and the presence, type and
  unexpanded contents of the values in both persistent environment keys.
  These point-in-time checks cannot rule out a write reversed between reads.

| Task ID | Check | Command or artifact | Result | Notes |
| --- | --- | --- | --- | --- |
| WORK-001 | HE-T01 to HE-T08 | Abstractions and workflow tests | Passed | Exact inheritance, 1,000 compositions, distinct child inputs, a direct 8,192-character PATH, limit checks, ten concurrent launches, failure, cancellation and timeout. |
| WORK-001 | HE-T09 and HE-T10 | Incremental and mutation environment tests | Passed | Unit, baseline, postflight, recovery, mutation and canary probes checked the SDK flag and PATH digests. A declared PATH masks ambient changes. Changing it invalidates retained results. |
| WORK-001 | HE-T11 | Provider and agent tests | Passed for fixtures | Provider mocks and text generation ran. No live provider session was used. |
| WORK-001 | HE-T12 | `node --test vscode-extension/test/*.test.js` | Passed | All 344 tests passed. The packaged adapter also passed with an absolute executable path containing spaces. |
| WORK-001 | HE-T13 | Host tests and packaged CLI | Passed | Missing, empty, unavailable and over-limit cases, counts and supported formats. |
| WORK-001 | HE-W01 | Extracted standalone CLI | Passed for the hosted account | Initialization and three cycles of imports, workflows, graph, doctor and repeated host queries. A newly created Windows user was not tested. |
| WORK-001 | HE-W02 | Packaged workflow | Passed | The caller setting was absent. The native child confirmed 0 before running `dotnet new console --no-restore` with each of three fresh SDK homes. |
| WORK-001 | HE-W03 | Private package lifecycle | Passed for failure and normal operation | Three cycles included an unavailable version, install, launch, update, second launch and uninstall. Forced interruption during installation remains untested. |
| WORK-001 | HE-W04 | Installation guide | Inapplicable | Supported setup uses standalone files or a private tool directory. Global installation guidance was removed. |
| WORK-001 | HE-W05 | Windows native tests | Group comparison passed | The hosted snapshot covered the test group. Separate follow-up comparisons are listed below. |
| WORK-001 | HE-W06 | Packaged VSIX | Passed for disposable sessions | The extracted adapter exercised failure. The editor refused execution in Restricted Mode. Two subsequent sessions launched the configured CLI on the disposable sample using session-only trust settings. |
| WORK-001 | HE-W07 | Concurrent and long-PATH launches | Group comparison passed | The follow-up checks isolate both cases. No persistent PATH was seeded. |
| WORK-001 | HE-W08 | Historical reproduction | Unavailable | The writer, exact binary and triggering command are unconfirmed. Keep attribution open unless an observed trace or a safe, exact reproduction becomes available. |

## Windows package hashes for 15d63d2

The [uploaded verification archive](https://github.com/andrewspiteri/CIS/actions/runs/52438340664/artifacts/18117987783)
has SHA-256 `DD5381DCE6B606F67BA1AA2F051633E2F8C7DA64BEA9497C5B14385EDC4EF58A`.
The job recorded these SHA-256 values before running the packaged checks.

| Artifact | SHA-256 |
| --- | --- |
| `change-impact-studio-0.3.0-win-x64.zip` | `B90889FB3C3344AE20B4ABB6B7643C480A4E9FF60176CD1DAF9CF20952C1F8BE` |
| `AndrewSpiteri.ChangeImpactStudio.0.3.0.nupkg` | `49929C471C16264AC3478888309D9D2DE6DC3933C259AF67937DCD7C01AFE3A9` |
| `change-impact-studio-0.3.0.vsix` | `DDB4D6FEBA041744FC08B3483B7DF6B540528284CF61BC2929B10E6C3A1E7E5D` |

These hashes apply only to that build. Check the exact release revision,
package hashes and hosted results again before distribution.

## Follow-up verification on Windows

On 29 December 2026, `tools/test-native-host-environment.ps1` ran eight
isolated Release tests locally. Each produced one passing TRX result and a
matching process and registry comparison. The Windows package gate now
requires these checks on a disposable runner.

| Check | Observed behavior |
| --- | --- |
| HE-W05 | A workflow PATH override stayed local to its step. The incremental fixture reused evidence only with matching effective inputs. The mutation fixture checked baseline, mutation, recovery and postflight launches. Separate tests exercised native exit 7, cancellation with the owned child stopped, and timeout with baseline recovery. |
| HE-W07 | Ten simultaneous children kept independent settings. A direct child received all 8,192 characters and the next invocation inherited its original value. |

The end-to-end `Cis.IncrementalValidation.Tool` check also passed on a
fresh synthetic repository with SDK 10.0.401 and Stryker 4.16.0. The real
pilot and two-source qualification passed. The fixture resumed after a batch
limit, reused unchanged results, invalidated affected tests and dependencies,
and recovered from a timed-out mutant. The final unchanged run executed
zero batches and reused both mutation results. The recovery marker was clear.
The process and persistent snapshots matched across the full utility run.

The focused child policy and host suites passed 24 cases, including equivalent
absolute spellings and the combined persisted PATH estimate. The example
passed 57 unit tests and five harness diagnostics, including a conflicting
opt-out. The example database workflows were outside this check.
`node --test tools/check-host-environment.test.mjs` rejected seeded violations.
`node tools/check-host-environment.mjs` checked 766 executable sources.

The separate [mutation executable change](https://github.com/andrewspiteri/CIS/commit/f7a51214c7e45f30ddd3e92ef42b8cc5282b7dab)
addresses retained tool identity. The two-shell regression rejected named
commands under a masked search path and launched the explicit private copy.
This issue did not explain persistent PATH growth.

## Remaining checks

Use a disposable Windows account for a first login and an interrupted
private installation. Retain the comparisons for each phase. Broader
interruption and scheduling combinations remain outside the observed cases.
The tested workflows do not establish deployment, installation on another
computer or the original writer's identity.

## Reference checks

A method-only change in a file containing a record initially selected the
physical data dictionary. A regression test reproduced the issue. The focused
comparison now checks C# declarations separately while keeping physical schema
sources in scope. All 144 reference tests passed, including changes to record
fields and embedded SQL. The existing schema-binding diagnostics remain
visible when reviewing unrelated launch code.
