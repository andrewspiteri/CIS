---
title: "Reference Governance and Drift Specification"
type: specification
status: Active
owner: "Andrew Spiteri"
last_reviewed: "2026-08-27"
review_cadence: "on reference-provider contract change"
cis:
  stable_id: change-impact-studio:spec:reference-governance-drift
---

# Reference Governance and Drift Specification

## Purpose

Canonical Markdown reference tables describe durable engineering contracts. CIS extracts
deterministic source observations, correlates them with those tables, and reports drift;
derived observations never modify or replace the canonical documents.

## Provider contract

`ICisReferenceProvider` registers one stable reference kind, canonical filename,
description, supported source paths, and deterministic per-file extraction. Duplicate
kind registrations are conflicts and fail validation. Provider load order never chooses
a winner.

The built-in providers cover configuration, permissions, commands, events, workflow
states, business invariants, projections, Problem Details, packages, screen routes,
module ownership, persistent entities, and entity relationships. The specialized
`api` module continues to own HTTP/OpenAPI correlation and compatibility.

## Canonical and derived state

Reference Markdown under the configured `references/` directory is canonical. Stable
identities, lifecycle, evidence, and human rationale remain there. Normalized state is
written to `.cis/local/references/inventory.json`; it contains provider provenance,
repository revision, source locations, aliases, canonical correlation, diagnostics,
and a content digest. Repeated unchanged discovery is idempotent.

## Commands

- `cis references discover` extracts and correlates source identities.
- `cis references inventory` reads normalized state without rescanning.
- `cis references validate` checks provider conflicts, duplicate identities, source and
  canonical drift, and evidence paths. `--strict` gates warnings.
- `cis references diff --base <revision>` compares canonical rows and source identities
  with an exact Git baseline and reports source changes without a reference co-change.

All commands support human, JSON, and compact agent output. Repository configuration
errors use exit code 2; unavailable state uses 4; governance failures use 5.

## Safety and evidence rules

- Discovery never writes canonical Markdown.
- Generated, dependency, build, coverage, Git, and `.cis/local/` paths are excluded.
- Source observations must retain repository-relative path and line when available.
- Missing source evidence does not delete a canonical row; lifecycle requires review.
- A source observation cannot prove a business rule, permission meaning, compatibility,
  or ownership decision by itself.
- Git comparison uses argument-list process execution without a shell.

## Completion criteria

The module is complete when every seeded non-API reference family has a registered
provider or an explicit specialized owner, conflicts are persisted as errors, strict
validation detects unmatched identities and invalid evidence, baseline diff detects
canonical and source-only changes, repository doctor routes missing state, and tests
cover registration, idempotence, correlation, drift, and Git-baseline behavior.
