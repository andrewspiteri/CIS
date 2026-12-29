---
title: "Keep native launches and SDK setup from modifying the host environment"
type: change-proposal
record_format: proportionate
status: Proposed
change_id: CIS-0011
outcome: "Keep user and machine environment values intact across CIS execution, private installation and verification. Protect child SDK first use, preserve effective native input identity and report PATH risks without exposing its contents."
baseline_kind: git
baseline: "405580507633bb344d09d2997a334b25b1aaba12"
graph_build_id: "sha256:f3a6181c98293f0452310a9fbfdac76a7fcd08a308413351f7986ec94f5779da"
impact_roots: "[]"
repository_baselines_path: creation-inputs.json
repository_baselines_sha256: "sha256:6f063b73b873d6cf03d5c6a2ac9840c6831a52d41d9b250a4f0c14120356b1c5"
authority: proposed
---

# CIS-0011: Keep native launches and SDK setup from modifying the host environment

## Outcome

Keep user and machine environment values intact across CIS execution, private installation and verification. Protect child SDK first use, preserve effective native input identity and report PATH risks without exposing its contents.

## Impact roots

The affected boundaries are process creation in `Cis.Abstractions`, direct repository
and workflow launches, agent providers, incremental testing and mutation workers,
the standalone and private tool packages, and the VS Code CLI adapter. The
read-only inspection command belongs to the host module.

## Failure mechanism

A long PATH can prevent an application from starting. The SDK can register a
global tools directory during first use. A different `DOTNET_CLI_HOME` for each
fixture can repeatedly trigger that setup. A validation process also prepended a
tool directory to its own PATH. These mechanisms have different lifetimes.
The process prepend alone cannot establish who wrote a persistent value.
Attribution requires a trace from the original build and invocation on a
disposable Windows system.

## Constraints

- Necessary tasks and supporting work derive from the recorded outcome authorization.
- Changes outside its scope or overall limits require a specific decision.

## Acceptance criteria

- HE-001 through HE-004. Preserve the caller and persistent environment. Resolve
  a configured executable directly. Add an owned directory only to a child that
  needs nested lookup, at most once. Leave all unrelated segments unchanged.
- HE-005 and HE-011. Pass `DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=0` after the final
  environment overlay, including fresh SDK homes, providers and nested workers.
  Reject conflicting explicit input before launch. Retain the existing provider
  permissions and execution controls.
- HE-006 and HE-010. Support explicit standalone paths and private tool lifecycle
  commands. Document backup, ownership review and separately authorized recovery.
- HE-007 and HE-009. Distinguish CMD from direct native launch limits. Report
  unavailable reads and aggregate counts without revealing path values.
- HE-008. Include the effective policy in evidence and recovery identity. A
  material PATH change invalidates results unless a declared child value masks it.
- HE-012. Require packaged Windows evidence, including fresh SDK state and a real
  editor, before verified release. Report any gaps independently of prevention.

## Work and checks

| Boundary | Implementation and evidence |
| --- | --- |
| Common policy | Exercise exact inheritance, equivalent directories, nested use, aliases, limits, parallelism and cancellation in the abstractions tests. |
| Launchers | Check workflows, provider allowlists, direct launches and validation tool inputs. Use mock providers for the automated checks. |
| Retained results | Compare native unit, mutation, recovery and canary observations. Keep session details and original paths out of shared evidence. |
| Operator experience | Document private setup and recovery in the README. Check the three output formats of `cis host environment` and the configured editor executable. |
| Distribution | Run the writer guard with seeded violations. Check the standalone executable, private tool and VSIX on Windows. Verify Linux behavior separately. |
