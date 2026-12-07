---
name: cis-documentation
description: Maintain CIS specifications, references, templates, and catalog metadata when repository behavior or documentation authority changes.
---

# CIS Documentation Maintenance

## Purpose

Keep repository-owned documentation navigable, authoritative, and synchronized with behavior.

## When to Use

Use when adding or changing a specification, reference, ADR, template, guide, policy, standard, procedure, or implementation contract.

## Inputs

Read `.cis/repository.yml`, `docs/README.md`, `docs/catalog.yml`, and related canonical documents.

## Workflow

1. Classify the document and confirm its scope, authority, owner, lifecycle, and source-of-truth relationship.
2. Preserve stable IDs and update the nearest navigation and catalog entry.
3. Update implementation and documentation together when behavior changes.
4. Distinguish discovered, proposed, verified, deprecated, and withdrawn facts.
5. Preview affected references with `cis docs refresh --repo <path> --base <revision>`, or select the governed change with `--change <id>`. Use `--workspace <path>` for authority projections from owned participants.
6. Review the proposed files and source coverage. Apply eligible changes with `--yes --plan-hash <hash>` under the current change authority. Preserve authored interpretations, approval metadata, and historical views.
7. Record source-bound dispositions for affected authored material through `--change <id> --resolutions <file>`. Resolve required coverage and ownership findings, then run `cis docs refresh --check` with the same scope before completion.
8. Use `cis docs validate --strict` for structural diagnostics. Review the final graph after canonical documentation edits.

## Output Expectations

Leave valid front matter, catalog registration, navigation, cross-links, and explicit review status.

## Guardrails

Do not create duplicate authorities, treat generated summaries as canonical, or silently replace human-authored content.

## Related Files

See `docs/catalog.yml`, `docs/manual/cis_docs_refresh.md`, and `.github/skills/cis-add-documentation/SKILL.md`.

## Human-readable content

Apply the [shared content standard](../../../docs/standards/human-readable-content-standard.md) to in-scope prose. Use [cis-technical-writing](../cis-technical-writing/SKILL.md) for documents and reports, [cis-ux-writing](../cis-ux-writing/SKILL.md) for interface wording, and [cis-content-review](../cis-content-review/SKILL.md) for source-aware review followed by a separate reader check. Preserve this workflow's authority, evidence, privacy and lifecycle rules. Clarity does not remove legitimate uncertainty or mandatory specification sections.
