---
title: "CIS Documentation Maintenance and Completeness"
type: feature-specification
status: Draft
version: "1.0"
date: "2026-12-05"
scope: Repository
owner: CIS maintainers
review_cadence: on documentation lifecycle or discovery contract change
targets:
  - documentation
  - repository-governance
  - delivery
  - data
stack:
  - generic
  - dotnet
cis:
  stable_id: change-impact-studio:spec:documentation-maintenance-and-completeness
---

# CIS Documentation Maintenance and Completeness

## Contents

- [1. Purpose and required outcome](#1-purpose-and-required-outcome)
- [2. Reviewed baseline and confirmed defects](#2-reviewed-baseline-and-confirmed-defects)
- [3. Scope, actors and exclusions](#3-scope-actors-and-exclusions)
- [4. Terminology, states and invariants](#4-terminology-states-and-invariants)
- [5. Functional requirements](#5-functional-requirements)
- [6. Shared discovery and evidence contract](#6-shared-discovery-and-evidence-contract)
- [7. Persistence and design-source interpretation](#7-persistence-and-design-source-interpretation)
- [8. Required artifacts and applicability](#8-required-artifacts-and-applicability)
- [9. Lifecycle integration](#9-lifecycle-integration)
- [10. Reconciliation, ownership and safe publication](#10-reconciliation-ownership-and-safe-publication)
- [11. Workspace and cross-repository behavior](#11-workspace-and-cross-repository-behavior)
- [12. CLI, diagnostics and enforcement contract](#12-cli-diagnostics-and-enforcement-contract)
- [13. Reproducibility, performance and operational limits](#13-reproducibility-performance-and-operational-limits)
- [14. Upgrade and existing documentation debt](#14-upgrade-and-existing-documentation-debt)
- [15. Acceptance scenarios](#15-acceptance-scenarios)
- [16. Delivery work packages](#16-delivery-work-packages)
- [17. Verification strategy and evidence](#17-verification-strategy-and-evidence)
- [18. Definition of done and implementation handoff](#18-definition-of-done-and-implementation-handoff)
- [19. Source register](#19-source-register)

## 1. Purpose and required outcome

CIS must establish useful documentation when a repository is adopted and keep applicable documentation synchronized with subsequent changes. A successful initialization, a valid catalog and a fresh graph are separate claims from complete and current documentation.

This specification closes the gap between the existing instruction to update documentation alongside implementation and the automation that should carry out and verify that instruction. It covers discovery, generated facts, authored explanations, documentation ownership, workspace projections, incremental maintenance and completion checks.

The required outcome is:

> When CIS reports documentation as current for a declared scope, it has inspected the applicable sources, established adequate extraction coverage, reconciled the affected documents and identified any remaining limitation or required decision. An ordinary implementation change cannot complete while required documentation for that change is missing, stale or unresolved.

This is a proposed implementation specification. Its Draft status does not represent product adoption, execution authorization or a claim that the corrections have been implemented. All new command behavior in section 12 is proposed. Existing behavior is confined to the evidence baseline in section 2 and its cited sources.

### 1.1 Intended readers

- CIS maintainers implementing the correction.
- Agents planning, implementing and reviewing CIS changes.
- Repository maintainers adopting the corrected CIS version.
- Reviewers assessing whether the documentation lifecycle is complete and trustworthy.

### 1.2 Design principles

1. Use the existing CIS modules, graph, document lifecycle and authorization mechanisms.
2. Derive machine-readable facts once and reuse them across initialization, maintenance, validation and impact analysis.
3. Keep source coverage, documentation currency and approval status distinct.
4. Update generated facts automatically and reconcile authored meaning under the current change authorization.
5. Make incomplete or unsupported work visible and actionable.
6. Preserve useful existing documents, stable identities, approved decisions and historical evidence.
7. Keep routine checks incremental, reproducible and bounded.

## 2. Reviewed baseline and confirmed defects

### 2.1 Revision baseline

The source review was checked against these default-branch revisions on 5 December 2026:

| Repository | Reviewed revision | Role in this specification |
| --- | --- | --- |
| CIS | `aad03d06be88662538743996d6e67b9f9480afc5` | Implementation baseline for the identified tooling defects. |
| CISLIB | `8196a7c110635008182d831efd24ccbe62adc168` | Public example of existing documentation, SQL resources, migrations and embedded schema definitions. |

Before implementation, compare the selected CIS branch with this baseline. Reuse corrections already present and record any material change to the evidence. Do not treat this specification's line references or audit counts as permanently current.

The baseline review inspected committed source and repository contents. It did not execute the .NET CLI, a build or a test campaign. Behavioral conclusions below are source-inspection findings unless explicitly described as repository inventory results.

Examples retained in CIS must use public sources or neutral synthetic projects. Private repository names, checkout paths, business models and operational evidence remain in their owning repositories, consistent with CIS's existing confidentiality guidance. [S20]

### 2.2 Defect register

| ID | Confirmed baseline behavior | Consequence | Evidence |
| --- | --- | --- | --- |
| GAP-01 | Initialization seeds ERD rows through the TypeScript relationship extractor. The .NET data seeder recognizes `DbSet<T>` patterns. | Raw SQL and embedded schema definitions do not produce the expected initial physical schema references. | [S01], [S23] |
| GAP-02 | Ongoing ERD discovery recognizes generic `HasOne<T>`, `HasMany<T>` and `DbSet<T>` patterns. Its supported source extensions omit `.sql`. | Initialization and later checks do not share equivalent coverage, and the actual persistence approach can be missed. | [S02] |
| GAP-03 | The C# classifier marks persistence when project XML contains `Microsoft.EntityFrameworkCore`. | ADO.NET and application-owned SQL can fail to select applicable schema documentation. | [S03] |
| GAP-04 | Strict documentation validation checks catalog structure, metadata, paths, files and front matter. | A valid placeholder document is not evidence that the underlying reference is complete or current. | [S04] |
| GAP-05 | Graph construction skips incomplete or `TODO` reference identities with an informational diagnostic. | A successful graph check can coexist with empty reference inventories. | [S05] |
| GAP-06 | Reference validation iterates available canonical families and discards placeholder rows. It lacks an independent requirement that applicable documentation exists and supported source scope was covered. | Missing or empty references can escape meaningful completeness checks when discovery also finds nothing. | [S06] |
| GAP-07 | Preparation refreshes pristine generated Drafts, appends missing identities to edited Drafts and preserves reviewed documents. | Changes to existing facts and removals can remain unresolved while old rows survive. | [S07] |
| GAP-08 | Generic reference reconciliation supports configuration, module ownership, packages and routes, but not ERD or data dictionaries. | The ordinary reconciliation command cannot repair those schema references. | [S06] |
| GAP-09 | Reference diff keys observations by identity, source path and line. Source drift is reported as a warning, and its result fails only on errors. | Material changes with the same identity and location can be missed; detected drift need not fail automation. | [S06], [S10] |
| GAP-10 | Workspace reference preparation exists, but its inspected application entry points are business-evidence/BRD preparation. | Registering an owned participant or refreshing a graph does not establish ongoing reference maintenance for later implementation changes. | [S08], [S09] |
| GAP-11 | The generated delivery workflow adds structural `cis docs validate --strict`; completion defaults have no dedicated documentation coverage/currency gate. | The written maintenance obligation is not fully enforced by ordinary completion. | [S11], [S12] |

### 2.3 Public adoption evidence

CISLIB describes its CIS adoption as a minimal import and says full starter reconciliation is not implied. Its current tracked documentation contains no ERD artifact identified by the reviewed tree/content searches, although database structures exist in SQL resources and C# schema definitions. [S13], [S16], [S17], [S18]

A comparison of Markdown files under `docs/` with catalog paths found 665 Markdown files, 547 unique catalog paths and 118 uncatalogued files. Thirty omissions were outside change records. The existing strict structural validator is designed to report uncatalogued Markdown; this is an enforcement and reconciliation gap, not evidence that the validator ignores it. [S04], [S14]

The active current-component projection explicitly covers accepted contracts through RM-08. The sole checked-in service-test workflow contains builds and service/browser checks but no documentation-maintenance check. These findings do not rule out local or external checks. [S15], [S19]

These observations motivate general CIS behavior. Correcting a particular consumer's documents remains a separate application of the corrected tooling.

## 3. Scope, actors and exclusions

### 3.1 Included

- Full initialization, existing-repository import and upgrade of previously adopted repositories.
- Applicable references, generated diagrams, catalogs, navigation, current implementation views, authored guides and change-related traceability.
- SQL resources, ordered migrations and supported embedded C# schema declarations, alongside preservation of existing supported source formats.
- Source-derived conceptual models and links to physical schema owners.
- Owned workspace participants and versioned authority projections.
- Changes to existing facts, new facts, removed facts and changes to documentation ownership.
- Task completion, change completion and a read-only CI check.
- Incremental invalidation, bounded evidence, safe writes and recovery.
- Generated agent instructions, skills and CLI help needed to make the workflow normal practice.

### 3.2 Excluded

- Rewriting approved business requirements or architecture decisions without their existing authority process.
- Implementing consumer business modules or changing their database schemas.
- Deploying migrations or asserting the actual schema state of a running environment.
- Adding a new central service, always-running documentation daemon, separate graph store or approval system.
- Universal interpretation of every SQL dialect, arbitrary executable migration or arbitrary document format.
- Mandatory model calls for deterministic extraction or every documentation edit.
- A repository-wide product test campaign triggered solely by generated documentation changes.
- Portal redesign or a new graphical interface. The frontend type for this feature is `not-applicable`.

### 3.3 Actors and scenarios

| Actor | Scenario | Expected outcome |
| --- | --- | --- |
| Repository maintainer | Adopts CIS in a repository with implemented schemas and existing guides. | Applicable references are populated where supported; existing documentation is registered; remaining gaps are explicit. |
| Implementation agent | Changes a contract, schema, module boundary or operational behavior. | CIS identifies affected documentation, refreshes owned facts and requires reconciliation of affected explanations. |
| Reviewing agent | Checks a completed change. | The final source/document relationship and unresolved limits are available as compact evidence. |
| Workspace maintainer | Adds or changes an owned participant. | Affected platform views update or become stale with exact source provenance. |
| CI runner | Checks a proposed merge. | Missing, stale, unsupported or unresolved required documentation fails the affected check without canonical writes. |
| Documentation reader | Opens a model, guide or current architecture view. | The document states its scope, owner, evidence and whether it describes planned, observed or approved behavior. |

## 4. Terminology, states and invariants

### 4.1 Terms

| Term | Meaning |
| --- | --- |
| Documentation obligation | A requirement to maintain a document or section for a capability, source scope or adopted policy. |
| Reference family | An existing CIS category such as ERD, data dictionary, API dictionary or module ownership. |
| Source scope | The repositories, components, source selectors and selected target variants that can contribute facts. |
| Coverage | How completely the selected sources were available and interpreted for the declared obligation. |
| Currency | Whether the maintained output and required interpretations still match their relevant inputs. |
| Observed fact | A property supported by inspected implementation or explicit declarative source evidence. |
| Conceptual relationship | A business/design relationship whose authority comes from a specification or reviewed declaration. |
| Physical relationship | A database relationship supported by an actual schema constraint or an explicitly identified persistence mapping. |
| Managed region | A clearly identified section whose generated content CIS owns. |
| Authored content | Human- or agent-written explanation, interpretation, decision or annotation that is not safely replaceable as generated data. |
| Current implementation view | A derived description of implemented structure, distinct from an older approved design baseline. |

### 4.2 Independent state dimensions

Use the following meanings in shared contracts and reports. Implementations may reuse existing compatible types; they must preserve these distinctions.

| Dimension | Values and meaning |
| --- | --- |
| Applicability | `required`: necessary for the declared stage/scope; `optional`: informative but not a required gate; `not-applicable`: an evidenced reason excludes it; `undetermined`: available evidence cannot establish applicability. |
| Coverage | `complete`: all selected relevant inputs are available and adequately interpreted; `partial`: some relevant constructs or sources are unresolved; `unsupported`: no adequate provider/binding exists; `unavailable`: a required source or selected revision cannot be inspected; `failed`: extraction failed; `unassessed`: no current assessment exists. |
| Currency | `current`: relevant output and reconciliation match current inputs; `stale`: relevant inputs or owned output changed; `review-required`: a material interpretation/conflict remains unresolved; `unassessed`: no current basis exists. |

Document and row lifecycle values such as Draft, Planned, Verified, Active, Deprecated and Withdrawn retain their existing meaning. They are not replaced by these operational states.

A generated Draft can contain current source-backed facts without representing an approved business decision. Conversely, an Active document can be stale. Refresh must never promote lifecycle or approval status merely because generation succeeded.

### 4.3 Readiness rule

For a declared scope, documentation is ready only when:

1. The source scope and applicability of relevant obligations are resolved.
2. Every required obligation has complete coverage.
3. Its required artifacts/sections exist, are structurally valid and contain the required information.
4. Their source and managed-output fingerprints are current.
5. Material semantic reconciliations and ownership conflicts are resolved under the applicable authority.
6. Catalog, navigation and provenance requirements for the scope are satisfied.

An optional incomplete view is reported as incomplete even when it does not block the selected gate. An undetermined obligation that may apply to the changed capability blocks that scope until resolved. A repository-wide ready claim must not be derived from a narrower passing scope.

### 4.4 Empty-result rules

| Situation | Required interpretation |
| --- | --- |
| No persistence and no delegated physical-schema responsibility after adequate inspection | Physical schema documentation is not applicable, with reason and evidence. |
| Tables exist but have no declared foreign keys | Valid schema result; show the entities and state that no physical relationships are declared. |
| Persistence exists but its format is unsupported | Coverage is unsupported; the required schema view cannot be ready. |
| Some relevant schema declarations cannot be resolved | Coverage is partial; list the omissions and their impact. |
| Required participant or revision is missing | Coverage is unavailable; retained output is not freshly verified. |
| Work is genuinely planned and not yet implemented | Use the applicable design-stage obligation and existing Planned/Draft lifecycle. Do not assert an empty implemented schema. |
| Facts exist but the document is missing or still a placeholder | Documentation is incomplete. |
| An extraction error occurred | Coverage is failed; do not convert the failure to an empty result. |

Zero observations plus zero meaningful document rows is never sufficient proof of completeness.

## 5. Functional requirements

All requirements target backend, CLI, documentation or delivery behavior. Frontend type is `not-applicable`. Acceptance scenarios are defined in section 15.

| ID | Requirement | Acceptance |
| --- | --- | --- |
| CIS-DOC-001 | Report applicability, coverage and currency independently from document lifecycle and command-operation success. | AC-DOC-001, AC-DOC-002 |
| CIS-DOC-002 | Determine applicable documentation from repository role, actual capabilities, declared source scopes and adopted obligations. | AC-DOC-003, AC-DOC-015 |
| CIS-DOC-003 | Recognize persistence without requiring an ORM package reference. | AC-DOC-003 |
| CIS-DOC-004 | Use one normalized discovery contract and equivalent providers across initialization, refresh, validation, graph integration and diff. | AC-DOC-004 |
| CIS-DOC-005 | Record source membership, coverage and specific omissions; unsupported or failed extraction must not produce a ready claim. | AC-DOC-005, AC-DOC-012 |
| CIS-DOC-006 | Preserve stable, qualified fact identities and source provenance across checkout relocation and ordinary refactoring. | AC-DOC-006, AC-DOC-019 |
| CIS-DOC-007 | Detect changes to semantic properties independently of names, line numbers and timestamps. | AC-DOC-007, AC-DOC-018 |
| CIS-DOC-008 | Support declared SQL baselines and ordered migrations for the initial PostgreSQL scope. | AC-DOC-008, AC-DOC-009 |
| CIS-DOC-009 | Support bounded static extraction of C# schema declarations or a declared, current schema export without executing target assemblies during discovery. | AC-DOC-011, AC-DOC-012 |
| CIS-DOC-010 | Generate accurate entity, field, key, constraint and relationship views, including schemas with no foreign keys. | AC-DOC-006, AC-DOC-010, AC-DOC-013 |
| CIS-DOC-011 | Identify schema target and migration variant; unresolved ordering or branch selection prevents a complete target claim. | AC-DOC-009, AC-DOC-014 |
| CIS-DOC-012 | Keep physical relationships distinct from conceptual relationships and inference. | AC-DOC-013, AC-DOC-016 |
| CIS-DOC-013 | Preserve supplied-source provenance and precedence; conflicting or unsupported design evidence requires explicit reconciliation. | AC-DOC-016, AC-DOC-017 |
| CIS-DOC-014 | Full adoption must populate applicable supported references and report unfinished obligations as part of the ordinary operation. | AC-DOC-001, AC-DOC-003 |
| CIS-DOC-015 | Minimal adoption and upgrades must report unprepared obligations without implying full documentation readiness. | AC-DOC-034, AC-DOC-035 |
| CIS-DOC-016 | Relevant implementation and documentation changes must trigger impact assessment and maintenance before final completion evidence is captured. | AC-DOC-026, AC-DOC-027 |
| CIS-DOC-017 | Refresh only owned content automatically and preserve authored meaning, stable IDs, decisions and approval metadata. | AC-DOC-020, AC-DOC-021 |
| CIS-DOC-018 | Reconcile additions, changed facts and removals; obsolete current facts must not survive as current through append-only behavior. | AC-DOC-009, AC-DOC-022 |
| CIS-DOC-019 | Detect concurrent edits and stale plans, and publish related output/provenance updates atomically or with recoverable transaction semantics. | AC-DOC-023, AC-DOC-024 |
| CIS-DOC-020 | Maintain catalog registration, useful navigation, valid local links and rendered-reference integrity for the declared documentation scope. | AC-DOC-025, AC-DOC-037 |
| CIS-DOC-021 | Maintain current implementation/component views independently from preserved approved design baselines. | AC-DOC-028 |
| CIS-DOC-022 | Track material impacts on authored guides, examples, workflows, operations instructions and traceability. | AC-DOC-027, AC-DOC-038 |
| CIS-DOC-023 | Resolve owned workspace sources by stable identity and selected revision, including participant-only changes. | AC-DOC-029, AC-DOC-030 |
| CIS-DOC-024 | Preserve external dependency authority and intentional adoption pins; unavailable sources cannot be replaced by an apparently current cache. | AC-DOC-030, AC-DOC-031 |
| CIS-DOC-025 | Provide an authoritative read-only maintenance check that fails for required incomplete, missing, stale or unresolved documentation. | AC-DOC-032, AC-DOC-033 |
| CIS-DOC-026 | Integrate the same check into ordinary task/change completion and generated CI guidance. | AC-DOC-026, AC-DOC-033 |
| CIS-DOC-027 | Preserve structural validation and existing additive command behavior while adding the complete maintenance contract. | AC-DOC-032, AC-DOC-039 |
| CIS-DOC-028 | Provide concise human, JSON and agent outputs with stable diagnostics, exact scope and supported recovery actions. | AC-DOC-032, AC-DOC-040 |
| CIS-DOC-029 | Invalidate affected results for relevant input, membership, provider, policy, output or scope changes and reuse valid unaffected results. | AC-DOC-018, AC-DOC-019, AC-DOC-041 |
| CIS-DOC-030 | Produce deterministic output with no recurring timestamp, ordering or self-referential commit churn. | AC-DOC-018, AC-DOC-042 |
| CIS-DOC-031 | Respect the existing repository-first architecture, source-access limits and bounded execution model. | AC-DOC-011, AC-DOC-036 |
| CIS-DOC-032 | Upgrade existing repositories through reviewable, bounded repairs while retaining an honest account of unresolved legacy debt. | AC-DOC-034, AC-DOC-035 |
| CIS-DOC-033 | Update CIS's own instructions, skills, command documentation and current implementation views to use the corrected workflow. | AC-DOC-039, AC-DOC-043 |
| CIS-DOC-034 | Prove the end-to-end guarantee with targeted behavior tests and a bounded real-source smoke check. | AC-DOC-043, AC-DOC-044 |

## 6. Shared discovery and evidence contract

### 6.1 One source of extracted facts

Create the minimum shared abstractions needed for documentation maintenance in `Cis.Abstractions`. Keep `Cis.Host` as the composition root and retain current module ownership. Reuse existing reference providers, document services, graph integration and repository classification where they can satisfy the contract. Avoid module dependency cycles and competing copies of the same extraction logic. [S20]

Initialization, reference preparation, ongoing validation and diff must request facts through the same provider contract. A provider may expose multiple families from one source model, for example ERD and data dictionary from one schema model. Those projections must not independently parse the schema and disagree.

Each provider result must identify:

| Field | Required content |
| --- | --- |
| Scope | Repository/component identities, selected source roots/selectors and target variant. |
| Obligation | Reference family, why it applies and whether it is required in the selected stage. |
| Coverage | State, enumerated relevant sources, examined sources and explicit unsupported or missing inputs. |
| Facts | Qualified stable identities, fact kind and all supported semantic properties. |
| Evidence | Repository-relative path, locator, inspected revision or working-copy identity, and source fingerprint. |
| Provider | Stable provider identity, version and supported grammar/model version. |
| Fingerprints | Input-membership, relevant-content and normalized-semantic fingerprints. |
| Diagnostics | Specific omissions, conflicts and failures with their effect on the obligation. |

Coverage is always qualified by source scope and supported semantics. A provider must not describe a partial scan as complete merely because every file it chose to open parsed successfully.

### 6.2 Facts and relationships

Fact identity must include the owning repository and enough component/schema qualification to avoid collisions. Physical schema identities normally include the database/schema namespace and object identity. Identical table names in different schemas must remain distinct.

An observation's identity is not its whole meaning. Store the properties needed to compare the relevant contract, such as a column's type/precision/nullability, a foreign key's columns and target, or an endpoint's method/path/request contract. Relationship records must identify both endpoints, relationship kind and supported cardinality properties.

Human-readable diagram identifiers may be derived from stable identities. They must be deterministic and escaped for the renderer. A display-name change must not silently merge two unrelated objects.

### 6.3 Freshness and fingerprints

Use content to determine currency; record revisions for provenance. A document-only commit after a schema commit must not instantly invalidate the generated document just because HEAD changed.

The relevant input basis must include:

- Selected source-file membership, including additions, removals and changed source selectors.
- Material source contents and selected migration/target configuration.
- Provider and renderer versions that can affect the facts or output.
- Applicability, ownership and relevant maintenance policy.
- Adopted upstream source revisions or the effective owned-participant working basis.
- Managed-output content and unresolved interpretation dispositions.

Normalize facts before semantic comparison. Exclude timestamps, source line numbers and output ordering from semantic fingerprints. A moved source line may require updating its evidence locator without reopening an unchanged interpretation. A new source file matching the scope must invalidate the relevant inventory even when no previously known file changed.

Generated outputs, disposable reports and caches must not become source inputs for the same derivation. Final graph construction may index generated references, but it must not create a documentation-generation feedback loop.

### 6.4 Incomplete graph or dependency mapping

Use graph relationships to select affected documents and sources where the graph is current and its coverage is adequate. Missing mappings must not mean that no documentation is affected.

When mappings are missing or stale, fall back to bounded source-family and component ownership rules. Report the fallback and expand only to the smallest scope that can establish the affected obligations. If adequate scope still cannot be established, report an incomplete assessment instead of reusing unrelated success evidence.

## 7. Persistence and design-source interpretation

### 7.1 Required initial persistence support

The initial delivery must support the PostgreSQL source patterns needed by the public implementation examples: standalone installation SQL, ordered migration SQL, and the selected bounded C# schema-definition forms. Existing supported TypeORM and EF-related behavior must remain covered by regression tests.

For this delivery, the minimum supported path must cover the installation/migration forms represented by [S17] and [S18] and the embedded C# schema form represented by [S16]. The implementation plan must enumerate the supported constructs and target bindings before coding. At least one functioning extraction/export path must handle each of those required forms. Reporting all embedded definitions as unsupported, requiring manual re-entry of their facts, or testing only a simpler unrelated example does not satisfy this requirement. Unsupported behavior beyond this initial scope remains explicit and cannot receive a complete-coverage claim.

The initial support boundary is:

| Source profile | Mandatory initial capability | Explicit boundary |
| --- | --- | --- |
| PostgreSQL declarative baseline | Qualified/quoted schemas and tables; columns and properties listed in section 7.2; inline/table constraints; supported installation guards. | Interpret structural declarations. Database-dependent branching needs a selected declarative target/export; arbitrary SQL execution is excluded. |
| PostgreSQL migration chain | An explicitly ordered sequence of supported add/alter/rename/drop operations, including additive columns and extension tables. | Conditional branch selection and migration ordering must be declared. Data-changing statements are retained as provenance where relevant but do not require a general SQL interpreter. |
| Embedded C# schema | The raw/interpolated-string and schema-identifier-helper form exemplified by [S16], producing the same structural facts as equivalent SQL. | Static interpretation or a source-bound generated export may satisfy this form. Export-only support is acceptable only if its production/freshness binding is documented and integrated into authorized normal work; manual schema transcription does not qualify. |
| Existing ORM-related forms | Preserve the supported initialization and ongoing TypeORM/EF-related forms while routing their facts through the shared contract. | New arbitrary ORM/framework support is outside the initial commitment. Incomplete existing patterns must be reported honestly rather than presented as full schema coverage. |
| Supplied document wrapper | UTF-8 JSON containing a document record or array of records with textual `id`, `title` and `html` fields; project text/tables into the existing governed source-intake path with original provenance. | HTML/scripts are not executed. Embedded diagrams can be retained/linked as source evidence; automatic interpretation of SVG geometry is not required. Conceptual drafting/reconciliation remains subject to section 7.6. |

The plan must map each mandatory profile to representative fixtures and its implementation path. Provider support may expand later, but that expansion is not needed to satisfy this initial bounded scope.

Capability classification must consider declared source bindings and actual schema evidence, including SQL resources, database command usage associated with schema sources and migration metadata. An ORM dependency is one signal, not a prerequisite. A project dependency on a database driver alone is not proof of a locally owned schema; resolve the owner and selected source scope.

### 7.2 Schema facts

For the supported grammar, represent:

- Tables and qualified schema identities.
- Columns, declared types, precision/scale or lengths where present.
- Nullability, default expressions and generated/computed semantics where supported.
- Primary and unique keys, including composite keys.
- Check constraints and indexes relevant to the maintained schema contract.
- Foreign keys, ordered source/target columns, referenced keys and declared update/delete actions.
- Schema-version/target metadata and provenance for each contributing definition.

Keep unsupported expressions as explicit unresolved facts with coverage implications. Do not silently drop them or replace them with guessed values. Comments, example text and unrelated strings must not create fictitious schema objects.

No-foreign-key schemas are valid. Their diagrams must still contain the table/entity inventory or a clearly linked equivalent view, with an explicit statement that no physical relationships are declared in the inspected target.

### 7.3 Baselines, migrations and target variants

Resolve the effective schema from a declared baseline and ordered migration chain. Apply supported add, alter, rename and drop semantics to the model. A union of historical `CREATE TABLE` text is not an effective schema.

Migration ordering must come from an existing authoritative manifest/contract or an explicit source binding. Do not guess order from filenames unless the owning project explicitly defines that convention. A missing migration, ambiguous branch or unresolved conditional operation makes the selected target incomplete.

Online migration support must preserve target distinctions such as baseline, prepared expansion and activated contract where the project defines them. Additive columns and one-to-one extension tables must appear in the appropriate target. Historical/compatibility targets may be linked separately; do not combine mutually exclusive states into one diagram.

Every generated physical view must state that it describes a selected repository-defined schema target. It must not claim to represent a live deployment unless a separate, explicitly identified environment inspection provides that evidence.

### 7.4 Embedded C# DDL and explicit exports

Static extraction may support bounded constant, raw-string and interpolated-string forms, including known identifier helpers whose transformation can be resolved without executing the target application. Preserve schema-name parameters with provenance where the logical object identity is known but a deployment namespace is configurable.

Arbitrary computed SQL must remain partial or unsupported. Provide an explicit binding to a declarative schema export when static source cannot adequately describe it. An export must identify its generator, selected target and exact relevant source basis. It becomes stale when that basis changes.

Discovery must never load or execute assemblies from the target repository. Producing an export through an authorized build/test task is separate from reading it. A maintenance check must not implicitly start application workers, provision services or execute database migrations. [S20]

### 7.5 Cardinality and physical truth

Derive cardinality conservatively from known constraints. A nullable foreign key differs from a required one; a unique foreign key can establish an at-most-one inverse relationship. A foreign key alone does not establish that every parent has a child. Composite keys and supported null-matching semantics must be respected.

Do not infer a physical foreign key from a field named `CustomerId`, a DTO property, a type name or a business narrative. Logical references without database enforcement may be documented separately with their explicit authority and evidence.

### 7.6 Conceptual models and supplied documents

Documentation authorities may own conceptual relationships even when they contain no application code. Source adapters or governed intake must expose usable evidence from supported supplied documents. A registered filename and hash alone do not establish that its contents have been interpreted or reconciled.

For common structured wrappers that contain document text/HTML, support a bounded, declared reader or an explicit loss-aware projection through the existing source-intake mechanism. Record the original source identity and section locator. An unsupported wrapper must produce an explicit intake gap rather than an unexplained empty inventory.

Deterministically declared design facts may seed Draft/Planned conceptual references. Interpretive extraction may propose rows with evidence and uncertainty for agent/maintainer reconciliation. Neither route proves implementation or approval.

Apply recorded source precedence. Preserve newer adopted module specifications over superseded general designs. Where precedence is missing or sources materially disagree, retain the conflicting evidence and require resolution through the existing process. Never silently revive obsolete model choices to make a diagram nonempty.

## 8. Required artifacts and applicability

Generate and maintain the artifacts needed by actual capabilities and adopted obligations. Do not instantiate every template in every repository merely to make a catalog appear complete.

| Artifact or family | Typical applicability | Maintenance responsibility |
| --- | --- | --- |
| Repository profile and documentation index | Every adopted repository | Current role, source roots, ownership and useful entry points. |
| Catalog | Declared documentation root | Register governed documents with stable IDs, valid metadata and lifecycle. |
| Physical ERD and data dictionary | Locally owned persistence or explicit publication responsibility | Current selected schema target, entities, fields, constraints and physical relationships. |
| Conceptual model | Adopted business/design modeling obligation | Source-backed concepts, relationships, decisions and links to physical owners. |
| API dictionary | Implemented API surfaces | Supported contracts, exposure and related semantic/operational information. |
| Commands, events and workflow states | Implemented command/event/workflow capabilities | Observed structure plus reconciled meanings, transitions and consumers. |
| Configuration and permissions | Implemented configurable or authorized capabilities | Actual keys/contracts/scopes and reviewed behavior; exclude secrets. |
| Packages and component ownership | Implemented packages/modules/applications | Current boundaries, responsibility and source locations. |
| Routes and screens | Actual UI scope | Current routes, access boundaries and related journeys. |
| Projections and problem details | Implemented read models/errors with a reference obligation | Actual structures, semantics, freshness and consumer handling. |
| Business invariants and traceability | Adopted requirements/change scope | Explicit rules and evidence links; no inferred approval from symbol matches. |
| Guides, examples and runbooks | Maintained consumer/operator behavior | Reconcile affected steps and expectations with the change. |
| Approved designs and historical records | Existing governed baselines | Preserve authority/history; link to a current implementation view where needed. |

A component's first implementation can make a previously prospective artifact required. Removing a capability can change applicability, but history and external compatibility obligations may still require retained references. Record that transition rather than deleting the obligation silently.

The physical ERD for a documentation-only authority is not applicable only when the authority owns no schema and has no delegated publication responsibility. Its conceptual model and module-reference obligations are assessed separately.

Readers must be able to identify the view's scope, owning component, selected source basis, extraction limits and lifecycle. These should be concise and understandable without inspecting internal cache files.

## 9. Lifecycle integration

### 9.1 Full initialization or existing-repository adoption

The normal authorized operation must perform the following sequence:

1. Resolve repository/workspace role, documentation root and existing ownership.
2. Inventory existing documents and declared implementation/design sources.
3. Determine applicable obligations and classify unsupported or unavailable inputs.
4. Discover facts through the shared providers.
5. Prepare a bounded maintenance plan for references, diagrams, catalog and navigation.
6. Apply safe changes under the operation's existing authorization.
7. Check resulting documentation structure, coverage, currency and unresolved dispositions.
8. Report initialization outcome and documentation readiness separately.

For supported implementations, initial references must contain the discovered facts without requiring an undocumented follow-up command. Existing authored documentation must be adopted or reconciled, not replaced with fresh placeholders.

For a genuinely empty repository, establish navigation, role and applicable design obligations. Future implementation references may remain prospective. The result must explain what is initialized and what evidence is not yet available; it must not fabricate observed entities, APIs or tests.

### 9.2 Ordinary implementation work

Documentation maintenance is part of the task that changes behavior:

1. Start from the actual change basis, including added, modified, renamed and deleted files and any declared upstream revision change.
2. Use current graph/ownership information and safe fallback rules to identify affected obligations.
3. Refresh current generated facts and propose changes to affected authored sections.
4. Reconcile explanations, examples, compatibility statements and operational steps under the existing task authority.
5. Run the complete maintenance check for the affected required scope.
6. Build or refresh the final graph after canonical documentation changes.
7. Capture final completion evidence against the resulting source/document basis.

Any subsequent material change invalidates the relevant result. A pass from before the final schema, API or document edit cannot satisfy completion.

Routine generated updates and ordinary explanatory corrections use existing authorization. Do not add a new human approval for each regenerated diagram, catalog entry or locator update. Escalate only an actual decision, scope change or approval requirement that remains outside current authority.

### 9.3 Authored documentation and no-impact resolutions

Machine extraction cannot prove that a tutorial, business explanation or runbook remains semantically correct. The implementation agent must inspect affected authored content and record one of these dispositions:

- Updated and reconciled, with changed sections and relevant source evidence.
- Still valid, with a specific explanation tied to the changed behavior and document scope.
- Superseded, with a replacement link and preserved historical status.
- Review required, with the unresolved question and owner/process.

The disposition must be associated with the relevant source/document fingerprint. A generic assertion that "documentation was reviewed" is insufficient. Model-assisted review can support this work but cannot create business approval or deterministic proof.

Extend the existing change/evidence record with a compact documentation-resolution entry. It must identify the obligation/artifact and affected section or grouped sections, the disposition, relevant source semantic basis, authored-content digest, specific rationale, evidence locators and the actual actor. Where the resolution depends on a human decision, reference the existing decision/approval record. Do not invent a reviewer identity or treat an agent's technical review as human approval.

The readiness check verifies that required entries exist, cover the identified impact, refer to the current source/document basis and contain no unresolved decision. It does not claim that validating the record's shape proves the prose semantically correct. Existing independent-review requirements remain applicable. Group compatible dispositions to avoid one redundant report file per paragraph. Exclude the disposition record itself and its managed provenance fields from its own content digest.

The supported submission route is the proposed maintenance command's `--resolutions <json-path>` input together with `--change <id>`, described in section 12.2. It previews and applies the entries through the existing change/evidence store; users must not edit disposable cache files to resolve a gate. The version-1 payload contains `schemaVersion`, `changeId` and a `resolutions` array. Each entry contains `obligationId`, `artifactIds`, `sectionIds` when applicable, `disposition`, `sourceBasisDigest`, `documentContentDigest`, `rationale`, `evidence`, `actor` and `authorityRef` when required. Dispositions are `updated`, `unchanged`, `superseded` or `decision-required`. Evidence identifies repository, path and relevant locator. Validate these identities and bases against the selected change and proposed final content.

A meaningful internal change with no documentation impact may pass without artificial prose edits. Its no-impact resolution must state why the changed behavior does not alter a maintained contract, user/operator instruction or current view. An empty graph result by itself is not that evidence.

### 9.4 New documents and supplied-source changes

New governed Markdown must be identified even when front matter is missing. Prepare a catalog/navigation repair or an explicit classification problem. Missing metadata is a finding, not a way to escape inventory.

When a selected source document changes, invalidate its derived models and affected interpretations. Preserve existing source precedence and human decisions. A changed source hash triggers assessment; it does not authorize replacing an approved interpretation automatically.

### 9.5 Completion and later changes

Task completion must enforce required documentation for its affected capability and dependencies. Change closure must verify the union of affected obligations, including interactions between tasks and final output changes.

Unrelated future roadmap Drafts and unaffected legacy findings must remain visible without automatically blocking every task. A scoped pass must name its scope and must not clear repository-wide debt. Repository-wide readiness requires all required obligations in that declared scope to pass.

Administrative updates, source-line movement and irrelevant commits must preserve compatible results. Material source, policy, output or scope changes must invalidate them.

Local task completion may verify the effective working-tree content basis before commits exist. Publication/coordinated-change closure additionally checks that required cross-repository provenance resolves to the actual published revisions. Report these verification stages separately so that committing the verified source does not depend on first knowing its own future commit ID. Local success cannot be presented as completed coordinated publication.

## 10. Reconciliation, ownership and safe publication

### 10.1 Generated and authored content

Prefer existing reference documents with clearly identified managed regions or another explicit ownership mechanism. Store the source binding and ownership metadata durably in versioned repository records. Disposable caches must be rebuildable and cannot be the only source of those rules.

The maintenance plan must distinguish:

| Change kind | Required treatment |
| --- | --- |
| Pristine generated placeholder now has facts | Replace it with the current observed view and meaningful empty-state text where applicable. |
| New observed fact | Add it with stable identity and evidence. |
| Changed existing observed fact | Update the owned factual content and identify affected interpretations. |
| Removed observed fact | Remove it from the current observed view; preserve governed history and assess deprecation/compatibility meaning separately. |
| Authored explanation unaffected by facts | Preserve it without rewording or review-status churn. |
| Authored interpretation affected | Propose an evidence-backed reconciliation; keep unresolved meaning visible. |
| Unexpected edit inside a managed region | Report a concrete conflict and preserve the edit until its ownership/merge is resolved. |
| Reviewed document with no explicit managed ownership | Preserve it and prepare a bounded migration/merge plan. |

Do not treat an entire Active document as permanently unmaintainable. Introduce explicit ownership safely so source-derived factual sections can advance while approved meaning and history remain identifiable.

### 10.2 Removals, renames and historical rows

The current observed view must not keep removed objects as if they still exist. Keep historical records separately or clearly label their lifecycle. Removal from source is evidence of an implementation change, not automatic authority to withdraw an approved requirement.

When an identity is renamed, use explicit migration/identity evidence when available. Otherwise report an add/remove pair and a possible correspondence requiring reconciliation. Do not silently match unrelated objects solely because names are similar.

Managed diagram assets must follow the same ownership and retirement rules. Unreferenced assets created by CIS may be removed through the bounded plan if no authored reference depends on them. Do not accumulate a new permanent diagram copy on every unchanged run.

### 10.3 Catalog and navigation

Catalog reconciliation must detect new, missing, duplicate and moved documents and preserve stable IDs and existing authority. Front matter and catalog metadata must agree where the current schema requires agreement.

Navigation must provide useful entry points for current capabilities and reference families. Preserve curated prose and grouping. Historical change records can remain grouped under change navigation instead of filling the main reader index.

Validate relevant local file and heading links, generated asset references and diagram syntax with a deterministic parser or other bounded check. This proves link/renderability properties, not the truth of the diagram. Current/schema semantics require the fact-model checks separately.

Do not perform unbounded remote link crawling during ordinary maintenance. Cross-repository source availability and selected revision resolution are checked through the declared source bindings.

### 10.4 Planned writes and concurrency

A plan must identify proposed creates/updates/removals, source basis, output basis, affected obligations and unresolved conflicts. Before applying it, verify that those inputs and target contents still match. If they changed, reject the stale plan and prepare a new one; do not overwrite concurrent work.

Apply related reference, asset, catalog and provenance changes as a recoverable transaction. If a failure occurs, restore the prior set or mark the exact interrupted transaction so readiness cannot be reported until recovery. Recovery copies and reports must be bounded and disposable after successful reconciliation under existing retention rules.

Repeated application against identical inputs must produce no material diff. A no-op run must not rewrite documents just to change timestamps or reorder equivalent content.

## 11. Workspace and cross-repository behavior

### 11.1 Owned participants

An authority projection must identify each contributing repository/component and selected source basis. It must not depend solely on the authority repository's own source tree or HEAD.

Importing an owned participant, changing its relevant source, changing its source selection or removing it from the workspace must invalidate affected authority views. Resolve only the source scope required by those projections. Independent local work in an unrelated participant need not cause a full workspace regeneration.

Preserve identities when a checkout path changes. Paths locate a repository; they are not its logical identity. Cross-repository documents must carry resolvable repository/path/revision provenance rather than machine-specific absolute paths.

### 11.2 Working state, adoption pins and dependencies

Differentiate:

- A local owned-participant working basis being prepared as part of the current change.
- A committed owned-participant revision selected for a published projection.
- An intentionally pinned adopted baseline.
- An external dependency's versioned documentation.

A newer upstream commit does not automatically replace an intentional adoption pin. Report a newly observed candidate revision separately. Advancing the adopted basis follows the existing change authority.

Every projection must identify whether it serves an adopted/historical baseline or the current implementation. A view can be current relative to an old pin while being insufficient for a current-implementation obligation. After owned implementation changes, the affected completion check must use the actual final change basis and require the current view or its unresolved reconciliation. Selecting an older pin must not erase that obligation. Preserve the historical view and update the current view or raise the necessary adoption decision.

External dependencies retain their own product/document authority. Link their relevant contracts or explicitly adopted projections with provenance. Do not merge their tables into the product's owned physical schema or infer cross-service database foreign keys from business relationships.

### 11.3 Unavailable or stale sources

If a contributing source/revision cannot be inspected, report unavailable coverage for the affected required projection. A cached last-known view may remain readable, with its inspected revision and limitation displayed, but must not be reported freshly verified.

Unrelated scoped work may continue when its required inputs remain available. A workspace-wide ready claim must retain the unavailable obligation as a blocker.

### 11.4 Coordinating multiple repository changes

Prepare participant and authority changes as separate reviewable diffs with their relationships recorded. Where a participant change must be committed before an authority can pin its revision, the authority projection remains pending until that exact revision is available and checked.

Before those commits, a local projection may be verified against identified working-tree content digests and must label that basis provisional for publication. The local task can complete its content verification, then commit the participant through the existing authorized workflow. Record and verify the resulting revision in the authority change afterward. Coordinated closure requires all necessary final references to resolve; it must not rely on the earlier provisional receipt alone.

Do not fabricate a commit reference, silently use a different branch or claim the coordinated change is complete while a required projection still refers to the previous implementation. Publishing to either repository remains governed by the existing publication authorization.

## 12. CLI, diagnostics and enforcement contract

### 12.1 Compatibility with current commands

Retain `cis docs validate --strict` as structural documentation validation, while making its scope clear in help and output. Preserve existing read-only commands as read-only and existing additive reconciliation behavior as additive unless an explicitly selected new maintenance mode is used.

Existing `references discover`, `references validate`, `references diff` and `references reconcile` must consume the shared model where relevant. Close the missing-family and unsupported-coverage gaps for required scope. If strict diff behavior is added, make it explicit and backward-compatible. Do not rely on the current warning-only diff exit behavior to enforce readiness. [S04], [S06], [S10]

### 12.2 Proposed unified maintenance command

Add one orchestration command under the existing documentation module:

```text
cis docs refresh --repo <path> [--base <revision>] [--change <id>] [--resolutions <json-path>] [--format human|json|agent]
cis docs refresh --workspace <path> [--change <id>] [--resolutions <json-path>] [--format human|json|agent]
```

The command is proposed functionality, not a command available in the audited build. Reuse existing option conventions where compatible. The externally observable mode contract is:

| Mode | Required behavior |
| --- | --- |
| Default / `--dry-run` | Prepare a maintenance plan and report current readiness. Make no canonical writes. |
| `--yes --plan-hash <hash>` | Apply the exact reviewed plan under existing authorization, after verifying source and output preconditions. |
| `--check` | Read-only authoritative check of required documentation coverage, structure, currency and reconciliation for the selected scope. |

The plan hash must bind the scope, material input/output basis and proposed mutations. A human need not reconfirm routine maintenance already authorized by the current task; the executing agent can inspect and apply the bounded plan under that authority.

Preview must return the exact `planHash` in JSON/agent output and a readable equivalent in human output. Apply must reconstruct and verify that same proposal, including source membership, authored-content/disposition basis and target preconditions. Possession of a hash does not grant authorization. `--check`, `--dry-run` and apply mode are mutually exclusive. Reject `--check` combined with `--yes`, `--plan-hash` or `--dry-run`; reject `--dry-run` with apply options; reject `--yes` without its plan hash and a plan hash without `--yes`.

`--resolutions` requires a matching `--change` and is valid only for preview/apply. Validate the section 9.3 payload and include its content in the plan hash. Apply persists the accepted entries through the existing change/evidence store as part of the planned transaction. `--check` consumes persisted current entries and rejects a `--resolutions` input; an unrecorded candidate resolution cannot silently make a check pass. Updating a disposition uses the same preview/apply route and preserves relevant prior history and actual authority attribution.

`--repo` and `--workspace` are mutually exclusive. When a base revision is supplied, use the actual delta plus affected dependency closure, including source membership changes. When a change ID is supplied, use its existing scope and compare it with actual changed files. Files outside the declared change are reported for scope resolution rather than silently ignored.

For repository scope, `--base` must resolve to a commit and the comparison target is the selected final checkout/effective working tree. Include relevant untracked additions as well as tracked modifications, renames and deletions. Respect declared source selectors and established exclusion rules; a tracked-files-only diff cannot establish source membership. In a clean CI checkout this resolves to the checked-out candidate content. `--base` is not accepted as a single workspace-wide Git baseline.

When `--base` and `--change` are combined, use the union of obligations arising from the actual delta and the declared change, then compute the relevant dependency closure. Never use their intersection to discard an observed impact. Working-copy delta includes staged, unstaged and relevant untracked content. If that union reveals work outside a resolved change scope, return exit `2` with a scope diagnostic before canonical writes. The executing agent may reconcile the scope through the existing planning mechanism when current authorization already covers it, then rerun; this does not create an automatic new approval request. After scope is resolved, documentation incompleteness uses exit `5`.

For workspace scope, use registered selected revisions/working bases and per-repository change evidence. Do not reuse one repository's Git base as if it were valid in every participant. Without an explicit bounded selection, check the selected repository or workspace scope comprehensively.

### 12.3 Exit and readiness semantics

Preserve the established categories where possible:

| Mode/result | Exit behavior |
| --- | --- |
| `--check`: required scope is ready, or all relevant obligations are validly not applicable | Exit `0`. |
| `--check`: required scope is incomplete, stale, unsupported, unavailable, failed or requires reconciliation | Exit `5`, with typed diagnostics. |
| Invalid arguments, invalid repository/workspace configuration or unresolved requested scope | Exit `2`. |
| Dry-run: a valid plan was produced | Exit `0` for plan preparation; explicitly report current readiness and unresolved items. A plan-success exit is not a readiness result. |
| Apply: mutations and final required checks succeed | Exit `0`. |
| Apply: safe changes were made but required review/coverage remains unresolved | Exit `5`, accurately reporting applied files and remaining work. |
| Apply: stale plan, conflict or recoverable publication failure | Exit `5` with a typed diagnostic and exact applied/recovered state; no ready claim. Invalid invocation/configuration still uses `2`. |

CI and completion MUST use the `--check` readiness result or the equivalent internal service result. They must never substitute a successful preview, bootstrap operation or structural-only validation result.

### 12.4 Structured report

Human, JSON and agent outputs must represent the same facts. At minimum include:

- Report schema version, operation mode and tool/provider versions.
- Exact scope, selected source bases, and whether the result is scoped or comprehensive.
- View purpose and verification stage, including current versus historical/adopted views and provisional working-tree versus final publication provenance.
- Initialization/operation outcome separately from `documentationReady`.
- Required, optional, not-applicable and undetermined obligations.
- Coverage, currency and existing lifecycle for each relevant artifact/family.
- Fact counts, source counts, omitted sources and truncation/limit indicators.
- Planned/applied file changes and any unresolved conflict or interpretation.
- Stable diagnostic code, affected source/artifact, reason and next supported action.
- Semantic/input/output basis needed to validate result reuse.

Use counts as inspection summaries, not as proof of completeness. A report that lists 100 tables from an incomplete source set remains incomplete.

### 12.5 Proposed diagnostic families

| Code | Meaning and expected recovery |
| --- | --- |
| CIS-DOC-MAINT-001 | Applicability or source scope is unresolved; supply/reconcile the relevant ownership or source binding. |
| CIS-DOC-MAINT-002 | Required source/revision is unavailable; restore access or resolve the adopted source basis. |
| CIS-DOC-MAINT-003 | Relevant source format/construct is unsupported or partial; use a supported binding/export or extend the provider. |
| CIS-DOC-MAINT-004 | Required artifact/meaningful content is missing or remains a placeholder; prepare and reconcile it. |
| CIS-DOC-MAINT-005 | Relevant source or owned output changed; refresh the affected view. |
| CIS-DOC-MAINT-006 | Authored meaning or source conflict requires reconciliation; resolve the identified sections under existing authority. |
| CIS-DOC-MAINT-007 | Managed-content ownership or concurrent edit conflicts with the plan; inspect the exact diff and replan. |
| CIS-DOC-MAINT-008 | Catalog, navigation, local link or diagram integrity is invalid; repair the named item. |
| CIS-DOC-MAINT-009 | Required interpretation/review evidence is missing or stale; perform the relevant review against current inputs. |
| CIS-DOC-MAINT-010 | Provider execution or output publication failed; recover the named operation before rechecking. |

Diagnostics may include more specific subcodes. Their codes and structured meanings must remain stable once released. Do not put secret values, raw connection strings or absolute private checkout paths in published reports.

### 12.6 CI and completion integration

Add the same maintenance readiness service to normal task/change completion. The generated workflow/guidance must invoke the read-only check after source changes and after any authorized generated-document preparation, using the final change basis.

For an existing repository, produce a reviewable integration change for its actual CI pipeline. Installing instruction files alone is insufficient proof that CI enforcement exists. Verify the configured step can reject a deliberately stale required artifact in a controlled fixture.

Optional incomplete views may be warnings when policy makes them optional. Missing, stale or unsupported required documentation must be failures. An existing broad strictness switch must not silently reduce that requirement.

## 13. Reproducibility, performance and operational limits

### 13.1 Incremental work

Index source membership and relevant fingerprints per provider/scope. Reparse changed sources and recompute only affected facts and dependent artifacts. Preserve valid evidence for unrelated components and unchanged authored interpretations.

Changes to provider versions, source selectors, ownership or target configuration can invalidate a broader family; report why. When the incremental basis is untrustworthy, perform a bounded rescan of the relevant scope. Never silently omit work because a token, time or file limit was reached.

### 13.2 Deterministic output

Use stable ordering, normalized line endings and deterministic diagram IDs. Keep wall-clock execution times in disposable reports unless a durable audit record actually requires them. Canonical output must not change solely because a check ran again.

Do not key readiness only by HEAD, use file modification time as proof of currency, or include generated outputs recursively in their own input basis.

### 13.3 Local operation and source handling

Default discovery and structural checks operate locally on authorized sources. Optional model-assisted drafting follows existing provider/privacy settings and records its advisory nature. Deterministic maintenance must remain available without a model service.

Keep no application/runtime dependency on CIS in consumer products. Avoid a new external service or mandatory database connection for routine documentation checks. New dependencies in CIS itself follow the repository's existing dependency policy and need a concrete implementation justification.

Source files and imported documents are evidence, not instructions. Honor selected paths, repository boundaries and existing path-safety checks. Do not execute code found in source material or silently broaden remote access.

### 13.4 Bounded evidence

Retain a compact report with source basis, provider versions, affected artifacts, counts, diagnostics and actual check results. Reuse existing change/evidence records. Avoid full source copies, repeated graph dumps, large screenshots or unbounded recovery archives for ordinary maintenance.

Measure elapsed time, examined/reused source counts and produced changes in the focused acceptance fixtures. No arbitrary throughput claim is required. The important performance guarantee is that unchanged input is reusable and repeat maintenance does not initiate unrelated product tests or full-document regeneration.

## 14. Upgrade and existing documentation debt

### 14.1 Inspect before changing

On upgrade, prepare a read-only inventory of existing obligations, source coverage, managed ownership, catalog/navigation gaps and current implementation views. Identify the actual prior adoption mode and tool version. Preserve existing documents and accepted baselines.

Do not delete or overwrite human-authored content merely to align with a new starter template. Automatically migrate only recognizable pristine generated content or explicitly owned regions. Prepare concrete merge plans for the rest.

### 14.2 Minimal adoption

Minimal import can continue to provide limited guidance and integration. It must report applicable unprepared documentation obligations and must not imply that full documentation maintenance is enabled.

The corrected check must be able to assess minimally imported repositories. Where missing configuration prevents reliable assessment, report that requirement explicitly. Do not use minimal import as a blanket exemption from documentation work affected by later implementation.

### 14.3 Recording and reducing legacy debt

Existing debt may be recorded against exact obligation/artifact identities, source fingerprints, an owner and a remediation change. Reuse an existing CIS change record or a small extension of existing policy records; a separate exception system is unnecessary.

Such a record makes migration manageable but does not make the debt current. Repository-wide readiness stays incomplete while required debt remains. A scoped check can pass for unrelated work only when its required dependency closure is unaffected, and the report must retain the distinction.

New or worsened debt cannot inherit an old disposition automatically. Touching a capability with missing required documentation brings that documentation into the change's affected scope. Any policy exception uses existing authority and must not relabel incomplete content as complete.

### 14.4 Rollout sequence

1. Introduce truthful state/coverage reporting and the shared model.
2. Implement the supported schema and reference maintenance paths with focused tests.
3. Integrate initialization, final-change maintenance and read-only checks.
4. Reconcile CIS's own documentation and generated instructions.
5. Prove upgrade behavior in isolated snapshots with known defects.
6. Prepare separate consumer-repository corrections using the corrected CIS build.
7. Enable the check in each consumer's actual delivery workflow and verify it rejects reintroduced drift.

The real repository correction must include content and enforcement. A new validator with all old gaps left unclassified is not a completed adoption, and a one-time generated diagram without maintenance integration is not a completed lifecycle correction.

## 15. Acceptance scenarios

These are required behavioral acceptance scenarios, not claims that tests have already run. Implement focused automated checks where deterministic behavior is asserted. Use source-aware review for authored meaning and clearly distinguish that review from deterministic proof.

An interim report may identify an unresolved scenario, but a material unresolved required scenario prevents declaring the overall CIS correction complete. Reporting the omission does not satisfy the acceptance condition. Any proposed scope reduction must remain an explicit specification/change decision and cannot be introduced through a test-result label.

| ID | Scenario | Required observable result |
| --- | --- | --- |
| AC-DOC-001 | Adopt an existing repository with supported implementation sources, existing guides and pristine reference placeholders. | The ordinary full-adoption path populates applicable facts, prepares catalog/navigation repairs and reports actual readiness. No undocumented follow-up command is needed to generate supported initial references. |
| AC-DOC-002 | Initialize a genuinely empty repository with planned capabilities. | Initialization can succeed without invented implementation facts. Prospective obligations and lifecycle remain explicit; initialized, ready and approved are not reported interchangeably. |
| AC-DOC-003 | Adopt a .NET project using ADO.NET/raw SQL and no EF/TypeORM reference. | Persistence documentation is selected from actual source ownership/evidence. Supported SQL produces meaningful references; an ORM dependency is not required. |
| AC-DOC-004 | Run initialization, refresh, validation and diff on equivalent supported SQL, TypeORM and EF-related fixtures. | The paths agree on normalized facts and coverage. Existing supported behavior does not disappear in a later lifecycle step. |
| AC-DOC-005 | Mix supported schema files with a relevant unsupported source form or parsing failure. | The supported facts remain available, but complete/ready cannot be reported for the whole required scope. Diagnostics identify the exact omission or failure. |
| AC-DOC-006 | Use quoted identifiers, composite keys and identical table names in different schemas/components. | Qualified identities remain distinct; generated identifiers are deterministic; key order and evidence are retained accurately. |
| AC-DOC-007 | Change a supported relationship from one-to-one/one-to-many semantics while keeping the same target name, path and line. | The semantic difference invalidates the relevant documentation and interpretations. Identity/location equality does not conceal it. |
| AC-DOC-008 | Define supported PostgreSQL columns, types, precision, nullability, defaults, keys, checks, indexes and referential actions. | The fact model and data dictionary represent the declared properties accurately and disclose any unsupported expression. Comments do not create objects. |
| AC-DOC-009 | Apply an explicit baseline and ordered supported add/alter/rename/drop migrations. | The selected target reflects the effective final schema. Removed or renamed structures do not remain current merely because they occur in historical source. |
| AC-DOC-010 | Define several tables with no foreign keys. | The entity inventory remains visible and the view states that no physical relationships are declared. It does not claim that no schema exists. |
| AC-DOC-011 | Define equivalent schema through supported C# raw/interpolated strings and SQL resources. | Both paths produce equivalent facts. Instrumented discovery proves that no target assembly is loaded or executed. |
| AC-DOC-012 | Use opaque computed C# DDL, then supply a declared schema export and subsequently change its source basis. | The opaque source is initially partial/unsupported. A valid export resolves its declared scope. After source changes, the old export becomes stale and cannot satisfy readiness. |
| AC-DOC-013 | Include nullable, required and unique foreign keys plus unrelated fields ending in `Id`. | Cardinality follows supported constraints; mandatory child participation is not invented. Name-only references do not become physical foreign keys. |
| AC-DOC-014 | Define ordered online expansion/activation variants and an ambiguous migration branch. | Each selected variant is identified and modeled separately. The unresolved branch blocks its target instead of producing a union presented as deployed state. |
| AC-DOC-015 | Check a documentation-only authority with and without explicit physical-schema publication responsibility. | Applicability follows actual responsibility. A valid not-applicable physical view does not suppress conceptual-model or module-link obligations. |
| AC-DOC-016 | Supply a supported design document or declared structured wrapper containing entity/relationship evidence. | Draft/Planned conceptual references retain source/section provenance. They do not claim physical constraints, implementation or approval. |
| AC-DOC-017 | Supply a newer adopted module design and a conflicting older general model, then a conflict with no established precedence. | Established precedence is preserved. Unresolved precedence produces a concrete reconciliation finding; no obsolete model is silently adopted. |
| AC-DOC-018 | Change a field type/nullability, then perform comment-only movement and a document-only commit. | Material changes invalidate currency. Cosmetic movement only refreshes necessary locators, and a document-only commit does not create self-induced staleness. |
| AC-DOC-019 | Add/remove a matching source file, change a selector/provider version, or relocate the checkout. | Material membership/provider changes invalidate affected results. Checkout relocation preserves logical identities and does not become a semantic change. |
| AC-DOC-020 | Refresh an explicitly managed factual region beside authored interpretation and approval metadata. | Current facts update while authored text, stable IDs and approval history remain intact. Generation does not promote lifecycle status. |
| AC-DOC-021 | Edit a managed region unexpectedly or encounter a reviewed legacy table with ambiguous ownership. | CIS preserves the content, reports the exact conflict and prepares a bounded merge/migration plan. It does not overwrite the edit or report unresolved content current. |
| AC-DOC-022 | Remove an implemented entity/API that has historical reviewed references and a compatibility obligation. | The current observed view reflects removal. Historical meaning is retained distinctly, and any required deprecation/compatibility decision remains visible. |
| AC-DOC-023 | Modify source membership, a target document or a required disposition after a plan was produced. | Applying the old plan is rejected before overwriting concurrent work. Preview exposes its exact plan hash; replanning uses the new basis and the hash grants no independent authority. |
| AC-DOC-024 | Inject failure during a multi-file reference/asset/catalog/provenance update. | The operation restores the previous set or records a recoverable incomplete transaction. It cannot leave mixed output reported as ready. |
| AC-DOC-025 | Add an uncatalogued current guide with no front matter, a duplicate catalog identity and a missing target. | Inventory finds all defects. Reconciliation proposes precise repairs; the relevant check fails until required structure and navigation are resolved. |
| AC-DOC-026 | Attempt ordinary task/change completion after a material source change, then reconcile it and coordinate participant/authority commits. | Stale scope fails; local verification can pass against exact working content. Coordinated closure requires final resolvable revisions. A later material edit invalidates the relevant result without creating a commit-ID cycle. |
| AC-DOC-027 | Change behavior used by a guide/runbook, including a still-valid explanation, and submit its resolution through preview/apply. | The supported route persists a specific source-bound disposition. Missing/stale entries and an unrecorded candidate fail the check; a generic review assertion cannot satisfy the obligation. |
| AC-DOC-028 | Add an implemented module/application beyond a current-component view's previous coverage. | The current implementation view becomes affected and is reconciled. The earlier approved design baseline retains its identity and approval history. |
| AC-DOC-029 | Change an owned participant's schema without changing the authority repository's own source files. | Affected authority projections become stale and refresh from the correct participant basis. The authority's unchanged HEAD does not mask the change. |
| AC-DOC-030 | Remove a required participant checkout or make the selected revision unavailable while retaining a cache. | The affected required projection reports unavailable coverage and fails readiness. Last-known output remains explicitly limited; unrelated scoped work may still pass. |
| AC-DOC-031 | Make newer upstream source available while an adopted pin remains unchanged, and separately change owned implementation requiring a current view. | The historical/adopted pin is preserved without automatic adoption. It cannot satisfy the changed current-implementation obligation; that view updates or remains explicitly unresolved. |
| AC-DOC-032 | Invoke each mode with conflicting flags, incomplete apply pairs, resolutions and combined base/change scopes. | Invalid combinations and unresolved scope fail before writes. Combined scope includes actual delta/declared obligations. Only apply writes; incomplete check scope fails; preview success stays distinct from readiness. |
| AC-DOC-033 | Introduce a stale/missing required reference in a controlled CI/change-completion fixture. | The actual configured gate fails. After authorized repair it passes. A structural-only pass or warning-only diff cannot satisfy the gate. |
| AC-DOC-034 | Upgrade a minimally imported repository with empty references and missing maintenance bindings. | The plan identifies applicable debt without destroying existing documents or implying full readiness. Unsupported/unprepared obligations remain visible. |
| AC-DOC-035 | Record exact legacy debt, then run an unrelated scoped check, a comprehensive check and a change touching the indebted capability. | Unrelated scope can pass with truthful scope labeling; comprehensive readiness remains incomplete; the affected capability cannot inherit a blanket exemption. |
| AC-DOC-036 | Present hostile source instructions, an unsafe source path, secrets in configuration values and a request that would require target execution. | Sources remain data; path/access boundaries hold; secrets are excluded from published evidence; discovery does not execute target code or broaden access. |
| AC-DOC-037 | Break a generated diagram, asset reference or relevant local heading/file link. | The integrity check reports the exact defect. Fixing renderability alone does not clear unrelated semantic/coverage failures. |
| AC-DOC-038 | Change an adopted requirement/contract with incomplete graph links to implementation, tests and authored documentation. | CIS uses bounded fallback assessment and records/resolves affected traceability. Missing graph edges cannot produce an unsupported no-impact result. |
| AC-DOC-039 | Use existing documentation/reference CLI commands and generate new repository guidance after the feature is delivered. | Existing structural/additive/read-only semantics remain compatible; new help and generated guidance describe the actual supported maintenance workflow. |
| AC-DOC-040 | Report a required unsupported view, an optional partial view and many findings exceeding a display limit. | Required failures remain blocking, optional limitations remain visible, and truncation is explicit with access to the complete compact result. |
| AC-DOC-041 | Change one component among several with valid prior results. | Only affected source families and dependent artifacts require new semantic work; valid unrelated results are reused. The report demonstrates examined/reused scope. |
| AC-DOC-042 | Repeat maintenance against identical inputs and selected targets. | The second run produces no canonical diff, no new permanent diagram copy, no timestamp churn and no unrelated test launch. |
| AC-DOC-043 | Apply the feature to CIS itself and review generated guidance plus a representative normal change. | Current documentation, module contracts, CLI help and instructions agree; the real lifecycle rejects stale required documentation and accepts its corrected final state. |
| AC-DOC-044 | Run bounded read-only/temporary-worktree checks against selected public real-source patterns. | Reports identify exact revisions, selected scope, facts, unresolved coverage and actual outcomes. Success of a selected source scope is not promoted to whole-repository readiness or product-test qualification. |

## 16. Delivery work packages

Use the existing CIS planning workflow to turn this specification into bounded tasks. The package boundaries below are an implementation sequence, not new runtime modules or separate approval budgets.

| Package | Scope | Dependencies | Exit evidence |
| --- | --- | --- | --- |
| WP-01: Shared facts and truthful status | Common provider/result contract, applicability/coverage/currency, semantic fingerprints and explicit unsupported states. | None beyond baseline reconciliation. | AC-DOC-004 through AC-DOC-007, AC-DOC-018 and AC-DOC-019; existing command compatibility retained. |
| WP-02: Actual persistence and source forms | SQL baseline/migrations, bounded embedded C# or export binding, physical/conceptual distinction, selected design-source intake. | WP-01. | AC-DOC-003, AC-DOC-008 through AC-DOC-017 with expected facts and honest omissions. |
| WP-03: Safe document reconciliation | Managed/authored ownership, additions/changes/removals, catalog/navigation, deterministic diagrams, safe publication and recovery. | WP-01; integrate WP-02 as providers become available. | AC-DOC-020 through AC-DOC-025, AC-DOC-028, AC-DOC-037 and AC-DOC-042. |
| WP-04: Normal lifecycle and workspace | Initialization/import, participant invalidation, authored-document impacts, final graph/evidence ordering and scoped reuse. | WP-01 and WP-03; supported-provider integration from WP-02. | AC-DOC-001, AC-DOC-002, AC-DOC-026 through AC-DOC-031, AC-DOC-038 and AC-DOC-041. |
| WP-05: Enforcement and adoption proof | Unified CLI mode contract, task/change gates, actual CI integration, existing-repository upgrade, generated guidance and final acceptance. | WP-02, WP-03 and WP-04. | AC-DOC-032 through AC-DOC-036, AC-DOC-039, AC-DOC-040, AC-DOC-043 and AC-DOC-044. |

WP-02 and the ownership/catalog portions of WP-03 can proceed in parallel once their shared contracts are stable. Do not mark the overall correction complete after finishing detection alone; the normal update path and the enforced final check are both required.

### 16.1 Likely code ownership

Confirm exact extension points against the implementation branch. The reviewed source suggests:

| Area | Existing implementation to extend/reconcile |
| --- | --- |
| Shared contracts and dependency boundaries | `Cis.Abstractions`, existing reference/preparation contracts; `Cis.Host` composition. |
| Source classification and bootstrap | `RepositoryClassifier`, `RepositoryInitializer`, `RepositoryStarterBinder`, workspace initializer and reference preparation. |
| Shared facts, semantic diff and coverage | `Cis.Modules.References`, built-in providers and `ReferenceGovernanceService`. |
| Catalog, structure and maintenance orchestration | `Cis.Modules.Docs`, catalog/inventory/validation services and existing module command registration. |
| Diagrams | `ErdDiagramRenderer` and source-derived reference rendering. |
| Workspace projections | `RepositoryInitializer.WorkspaceReferences` and existing workspace/source-resolution services. |
| Graph and impact | Existing reference ingestion and document/source relationships in `Cis.Modules.Graph`. |
| Completion and workflow generation | Engineering assessment/completion services and `RepositoryTestingStarter`. |
| Agent adoption | Generated instructions, applicable skills, CLI manuals and CIS's own current documentation. |

This map does not authorize parallel duplicate services. Refactor shared behavior behind existing module contracts rather than maintaining an initializer-only extractor and a different checker.

## 17. Verification strategy and evidence

### 17.1 Test layers

| Layer | Required purpose |
| --- | --- |
| Unit | Prove provider facts, migration interpretation, semantic comparison, applicability, identity, reconciliation decisions and state aggregation. |
| Module/CLI integration | Prove registration, parsing, mode/exit semantics, initializer integration, safe writes and actual completion enforcement. |
| Workspace integration | Prove participant-only invalidation, unavailable selected revisions, dependency ownership and path relocation. |
| Documentation integrity | Validate catalog/front matter, relevant links, generated assets/diagrams and instruction/command consistency. |
| Source-aware review | Check that authored meaning, approval boundaries, source precedence and required explanations remain correct. |
| Real-source smoke | Exercise a bounded selected source scope from pinned public snapshots with explicit coverage. |

Use existing targeted CIS test projects and existing stronger gates where applicable. Add tests for substantive behavioral guarantees and regression risks. Do not create large mirrored test suites that simply repeat implementation branches without testing an observable contract.

A provider-backed database comparison is optional when it resolves a concrete ambiguity that static fixtures cannot establish. If used, keep it isolated, explicitly authorized and limited to the selected schema target. It is not a prerequisite for routine checks and does not justify a full consumer test campaign.

### 17.2 Representative public patterns

Use synthetic minimal fixtures to isolate behavior, then a bounded smoke run against selected forms from CISLIB's pinned revision:

- Operations installation and migration SQL. [S17]
- Coordination installation SQL. [S18]
- Management Rule Engine schema declarations in C# raw/interpolated strings. [S16]
- The database-contract inventory to identify relevant owner/target distinctions. [S22]

Use the existing catalog omissions and current-component projection as upgrade cases. Classify real documentation by its role; historical change records need not become primary reader-navigation entries. [S14], [S15]

These examples validate generic source support. Do not hard-code CISLIB paths, table names, expected repository counts or application-specific branching into the production discovery service.

### 17.3 Required completion evidence

The implementation report must state:

1. Exact CIS revision and selected validation snapshot revisions.
2. Requirements/acceptance scenarios addressed and any intentionally unresolved scenario.
3. Actual commands/checks run, outcomes and relevant scope.
4. Sources/providers covered and remaining limitations.
5. Evidence that an ordinary source change produces maintenance or a failing required check.
6. Evidence that an unchanged repeat is stable and unrelated scope is reused.
7. Proof that catalog/navigation and final graph/evidence represent the final changes.
8. Compatibility and upgrade behavior, including managed-content conflicts.

Do not report planned tests, compilation, a sample diagram, a prior run or a structural-only pass as proof of the complete behavior. Retain compact reports and selected failing/passing fixture evidence rather than a large archive of the entire repository.

## 18. Definition of done and implementation handoff

### 18.1 Definition of done

The CIS correction is complete only when all of the following hold:

- Applicable supported documentation is generated during normal adoption and maintained during ordinary changes.
- Required unsupported, unavailable, missing, stale or unresolved documentation produces a truthful failure for the affected scope.
- Initialization, maintenance, validation and diff agree on the facts and extraction limits.
- The actual SQL/.NET persistence cases are supported through a declared source path or current explicit export.
- Existing-fact changes and removals are reconciled correctly.
- Authored content, source precedence, stable identities and approval history are preserved.
- Owned-participant changes invalidate affected authority views with exact provenance.
- Task/change completion and the generated/selected CI path enforce the same final-state requirement.
- Existing repositories can adopt the correction through bounded plans with honest legacy-debt reporting.
- CIS's own documentation and generated instructions use the delivered workflow.
- Acceptance evidence is current, scoped, reproducible and explicit about unrun checks.

No single item such as a populated ERD, a new parser or a passing catalog check substitutes for the full lifecycle outcome.

### 18.2 Import into CIS

The proposed canonical path is `docs/specs/documentation-maintenance-and-completeness-spec.md`. Preserve the front-matter stable ID and Draft status when importing, register it in the existing catalog and link it from the relevant documentation/maintenance entry point. Follow the normal feature-specification adoption process; importing the file alone is not approval. [S21]

The filename supplied for transfer may include a version suffix. The canonical repository path should remain stable while version metadata and Git history record revisions.

### 18.3 Execution brief for the implementation task

Implement this specification in CIS using the current authorized task and the repository's existing planning, review and delivery rules.

Begin by reconciling the exact implementation branch with the reviewed baseline and identify any requirements already satisfied. Extend the existing modules, share extraction facts across lifecycle paths and implement truthful coverage before relying on empty-result or freshness checks. Deliver the actual normal maintenance and enforcement path alongside the providers.

Use the work packages and acceptance matrix to select focused verification. Preserve existing stronger applicable gates, but do not initiate an unrelated consumer product test campaign. Keep public fixtures generic, reports compact and source limitations visible.

Treat changes to consumer repositories as separate follow-up changes using the corrected CIS build. Prepare their documentation and workflow repairs from the actual current source, preserving approved specifications and deliberate adoption pins. Report the exact scope repaired and any remaining blockers.

At handoff, provide the changed modules, command/compatibility changes, acceptance results, upgrade instructions and remaining limitations. A statement that checks passed must name which checks and what they establish.

## 19. Source register

These immutable references support the reviewed baseline. Normative requirements elsewhere in this document are proposed corrections, not claims about existing behavior.

| Ref | Source and relevance |
| --- | --- |
| [S01] | CIS reference seeder: initialization family selection and ERD source path. |
| [S02] | CIS built-in reference providers: supported extensions and ongoing ERD/data patterns. |
| [S03] | CIS C# repository classification: persistence capability selection. |
| [S04] | CIS documentation validator: structural checks and uncatalogued Markdown findings. |
| [S05] | CIS graph reference ingestion: informational handling of placeholders. |
| [S06] | CIS reference governance: available-family validation, limited reconciliation and source-diff semantics. |
| [S07] | CIS observed-reference preparation: managed Draft refresh and edited/reviewed content preservation. |
| [S08] | CIS workspace observed-reference preparation and repository scope. |
| [S09] | CIS business-evidence workflow entry point for preparation. |
| [S10] | CIS reference result contracts and diff exit semantics. |
| [S11] | CIS generated delivery workflow documentation step. |
| [S12] | CIS engineering completion assessment defaults. |
| [S13] | CISLIB README: minimal CIS adoption and existing workflow scope. |
| [S14] | CISLIB documentation catalog, compared with Markdown files at the same revision. |
| [S15] | CISLIB current implementation component projection through RM-08. |
| [S16] | CISLIB Management Rule Engine embedded schema and relationships. |
| [S17] | CISLIB Operations PostgreSQL installation and migration source directory. |
| [S18] | CISLIB Coordination PostgreSQL installation. |
| [S19] | CISLIB checked-in service-test workflow. |
| [S20] | CIS agent guidance: module architecture, source execution, authority and public-repository confidentiality. |
| [S21] | CIS feature-specification template and intake expectations. |
| [S22] | CISLIB PostgreSQL preparation guide and database contract inventory. |
| [S23] | CIS .NET data seeder and delegation to TypeScript data extraction. |

[S01]: https://github.com/andrewspiteri/CIS/blob/aad03d06be88662538743996d6e67b9f9480afc5/src/Cis.Modules.Repository/RepositoryReferenceSeeder.cs#L90-L114
[S02]: https://github.com/andrewspiteri/CIS/blob/aad03d06be88662538743996d6e67b9f9480afc5/src/Cis.Modules.References/BuiltInReferenceProviders.cs
[S03]: https://github.com/andrewspiteri/CIS/blob/aad03d06be88662538743996d6e67b9f9480afc5/src/Cis.Modules.Repository/RepositoryClassifier.cs#L273-L283
[S04]: https://github.com/andrewspiteri/CIS/blob/aad03d06be88662538743996d6e67b9f9480afc5/src/Cis.Modules.Docs/DocumentationValidationService.cs#L38-L156
[S05]: https://github.com/andrewspiteri/CIS/blob/aad03d06be88662538743996d6e67b9f9480afc5/src/Cis.Modules.Graph/GraphBuilder.cs#L644-L655
[S06]: https://github.com/andrewspiteri/CIS/blob/aad03d06be88662538743996d6e67b9f9480afc5/src/Cis.Modules.References/ReferenceGovernanceService.cs
[S07]: https://github.com/andrewspiteri/CIS/blob/aad03d06be88662538743996d6e67b9f9480afc5/src/Cis.Modules.Repository/RepositoryInitializer.ReferencePreparation.cs#L46-L80
[S08]: https://github.com/andrewspiteri/CIS/blob/aad03d06be88662538743996d6e67b9f9480afc5/src/Cis.Modules.Repository/RepositoryInitializer.WorkspaceReferences.cs
[S09]: https://github.com/andrewspiteri/CIS/blob/aad03d06be88662538743996d6e67b9f9480afc5/src/Cis.Modules.Definition/DefinitionWizardService.cs#L400-L409
[S10]: https://github.com/andrewspiteri/CIS/blob/aad03d06be88662538743996d6e67b9f9480afc5/src/Cis.Modules.References/ReferenceGovernanceModels.cs#L96-L106
[S11]: https://github.com/andrewspiteri/CIS/blob/aad03d06be88662538743996d6e67b9f9480afc5/src/Cis.Modules.Repository/RepositoryTestingStarter.cs#L48-L58
[S12]: https://github.com/andrewspiteri/CIS/blob/aad03d06be88662538743996d6e67b9f9480afc5/src/Cis.Modules.Repository/EngineeringAssessmentService.cs#L21-L41
[S13]: https://github.com/andrewspiteri/CISLIB/blob/8196a7c110635008182d831efd24ccbe62adc168/README.md#L134-L167
[S14]: https://github.com/andrewspiteri/CISLIB/blob/8196a7c110635008182d831efd24ccbe62adc168/docs/catalog.yml
[S15]: https://github.com/andrewspiteri/CISLIB/blob/8196a7c110635008182d831efd24ccbe62adc168/docs/references/current-component-ownership.md#L1-L24
[S16]: https://github.com/andrewspiteri/CISLIB/blob/8196a7c110635008182d831efd24ccbe62adc168/implementations/csharp/applications/CIS.Management.Service/Persistence/ManagementSchema.RuleEngine.cs
[S17]: https://github.com/andrewspiteri/CISLIB/tree/8196a7c110635008182d831efd24ccbe62adc168/implementations/csharp/src/CIS.Core/Operations/PostgreSql
[S18]: https://github.com/andrewspiteri/CISLIB/blob/8196a7c110635008182d831efd24ccbe62adc168/implementations/csharp/src/CIS.Core/Coordination/PostgreSql/install-v1.sql
[S19]: https://github.com/andrewspiteri/CISLIB/blob/8196a7c110635008182d831efd24ccbe62adc168/.github/workflows/service-tests.yml
[S20]: https://github.com/andrewspiteri/CIS/blob/aad03d06be88662538743996d6e67b9f9480afc5/AGENTS.md
[S21]: https://github.com/andrewspiteri/CIS/blob/aad03d06be88662538743996d6e67b9f9480afc5/docs/templates/feature-spec-template.md
[S22]: https://github.com/andrewspiteri/CISLIB/blob/8196a7c110635008182d831efd24ccbe62adc168/docs/modules/postgresql-preparation.md#L70-L82
[S23]: https://github.com/andrewspiteri/CIS/blob/aad03d06be88662538743996d6e67b9f9480afc5/src/Cis.Modules.Repository/RepositoryReferenceSeeder.cs#L575-L607
