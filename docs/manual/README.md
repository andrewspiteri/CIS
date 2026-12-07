---
title: "CIS Command Manual"
type: navigation
status: Active
owner: "Andrew Spiteri"
last_reviewed: "2026-11-15"
review_cadence: "on command change"
cis:
  stable_id: change-impact-studio:manual:root
---

# CIS command manual

For a new Windows .NET/C# project, follow the [trial guide](../../planning/engineering-defaults-dotnet-trial-guide.md).
For current package identity and scoped qualification, read the [readiness record](../../planning/engineering-defaults-trial-readiness.md).
Initialize local examples with [repo init](cis_repo_init.md), inspect [completion context](cis_plan_task_completion_context.md),
and use [verify finalize](cis_verify_finalize.md) for the standard final-sweep/coordination closure.

## Choose the current work route

Prepare a draft [change](cis_change_create.md) and [plan](cis_plan_build.md) without
claiming execution approval. Reuse applicable outcome authority, or record the actual
human decision through [outcome authorization](cis_change_create.md#authorize-the-outcome-once).
Its scope, constraints, overall limits and delegation govern subsequent work.

Within that delegation, use [task add, split and update](cis_plan_build.md#organize-authorized-tasks)
and [work allocation](cis_agent_work.md) to organize and resource necessary tasks.
Supporting tests, documentation and in-scope fixes share the same allowance; task
count and administrative plan changes do not create approval questions or reset costs.
New generated seeds need observable acceptance and targeted validation before
execution. Existing accepted contracts retain ordinary pause/resume compatibility
when their scope and authority remain unchanged.

[Task transitions](cis_plan_task_transition.md) enforce required checks and completion
under applicable authority. Legacy exact-plan approvals retain their original scope;
material scope or overall-limit changes and independent product, UI, publication
and final-acceptance decisions keep their specific gates.

For retained native evidence, [incremental testing](cis_test_incremental.md) provides
read-only `plan`, `status` and `verify` operations. Reuse current results without
launching native tests again merely for an administrative refresh. Preserve the
[work ledger and settlement references](cis_agent_work.md#scope-and-authority) they
require; rebuilding disposable graphs or indexes cannot recreate execution history.

## Visual Studio Code

| Guide | Purpose |
| --- | --- |
| [`Change Impact Studio for Visual Studio Code`](cis_vscode_extension.md) | Install the VSIX, select repository authority, navigate the six-view workspace and journey map, request governed agent work, and troubleshoot the thin client. |

CIS uses the command form:

```text
cis <module> <command> [options]
```

Each loaded module owns one top-level command group. The following leaf commands are currently available.

| Command | Purpose |
| --- | --- |
| [`cis brd feature intake`](cis_brd_feature_intake.md) | Introduce a prepared feature BRD and create or connect its implementation repository. |
| [`cis brd feature wizard list`](cis_brd_feature_wizard_list.md) | Find and resume saved feature requests. |
| [`cis brd feature wizard status`](cis_brd_feature_wizard_status.md) | Report the eight feature-definition pages and outstanding work. |
| [`cis brd feature wizard screens`](cis_brd_feature_wizard_screens.md) | Generate and inspect proposed feature screens against the existing UI baseline. |
| [`cis brd feature wizard architecture`](cis_brd_feature_wizard_architecture.md) | Generate feature-specific C4 context, container and component diagrams. |
| [`cis brd feature reconcile`](cis_brd_feature_reconcile.md) | Retain compatible feature scope against a reviewed definition update and clear approval. |
| [`cis brd feature wizard delivery`](cis_brd_feature_wizard_delivery.md) | Reconcile requirements with existing implementation and identify remaining work. |
| [`cis brd feature wizard save`](cis_brd_feature_wizard_save.md) | Save reviewed feature-page answers with drift and concurrency checks. |
| [`cis brd feature wizard navigation`](cis_brd_feature_wizard_navigation.md) | Navigate product features, repository work and saved definition progress. |
| [`cis brd feature wizard reimport`](cis_brd_feature_wizard_reimport.md) | Preview and apply an updated source BRD while preserving feature answers and history. |
| [`cis ai providers`](cis_ai_providers.md) | Governed AI routing command. |
| [`cis ai models`](cis_ai_models.md) | Governed AI routing command. |
| [`cis ai routes`](cis_ai_routes.md) | Governed AI routing command. |
| [`cis ai usage`](cis_ai_usage.md) | Governed AI routing command. |
| [`cis ai evaluate`](cis_ai_evaluate.md) | Governed AI routing command. |
| [`cis ai cache status`](cis_ai_cache_status.md) | Governed AI routing command. |
| [`cis generate templates`](cis_generate_templates.md) | Deterministic generation command. |
| [`cis generate status`](cis_generate_status.md) | Report generator and template availability. |
| [`cis generate applicable`](cis_generate_applicable.md) | Rank templates for a task without a model call. |
| [`cis generate describe`](cis_generate_describe.md) | Deterministic generation command. |
| [`cis generate validate`](cis_generate_validate.md) | Deterministic generation command. |
| [`cis generate render`](cis_generate_render.md) | Deterministic generation command. |
| [`cis workflow list`](cis_workflow_list.md) | Deterministic workflow command. |
| [`cis workflow describe`](cis_workflow_describe.md) | Deterministic workflow command. |
| [`cis workflow run`](cis_workflow_run.md) | Deterministic workflow command. |
| [`cis workflow status`](cis_workflow_status.md) | Deterministic workflow command. |
| [`cis workflow log`](cis_workflow_log.md) | Deterministic workflow command. |
| [`cis workflow summarise`](cis_workflow_summarise.md) | Deterministic workflow command. |
| [`cis test inventory`](cis_test_inventory.md) | Persist the classification-selected test-suite inventory. |
| [`cis test validate`](cis_test_validate.md) | Validate suite contracts, adapters, and local evidence paths. |
| [`cis test reconcile`](cis_test_reconcile.md) | Reconcile native runner outputs into typed test evidence. |
| [`cis test mutation run`](cis_test_mutation_run.md) | Run a reusable native profile with bounded execution and separate diagnostic and qualification results. |
| [`cis test incremental`](cis_test_incremental.md) | Run graph-guided unit and mutation file batches and reuse current completed results. |
| [Optional MSTest adapter compatibility tool](cis_mstest_adapter_compat.md) | Prepare and validate an opt-in overlay for the exact supported adapter binary. |
| [`cis test mutation assess`](cis_test_mutation_assess.md) | Assess native report outcomes with a conservative score and explicit evidence limits. |
| [`cis test trace`](cis_test_trace.md) | Prove exact manual-case identities executed and passed. |
| [`cis test status`](cis_test_status.md) | Report traceability for an exact or latest reconciled run. |
| [`cis security inventory`](cis_security_inventory.md) | Persist the classification-selected security-suite inventory. |
| [`cis security validate`](cis_security_validate.md) | Validate scanners, adapters, commands, and derived evidence paths. |
| [`cis security reconcile`](cis_security_reconcile.md) | Normalize scanner outputs into redacted, revision-bound evidence. |
| [`cis security status`](cis_security_status.md) | Report an exact or latest reconciled security run. |
| [`cis security summarise`](cis_security_summarise.md) | Produce deterministic and optional local-only AI triage. |
| [`cis security exceptions validate`](cis_security_exceptions_validate.md) | Validate exact, expiring, human-approved finding exceptions. |
| [`cis agent providers`](cis_agent_providers.md) | List portable and direct-execution providers. |
| [`cis agent provider diagnose`](cis_agent_provider_diagnose.md) | Probe one provider's executable, authentication, transports, and capabilities. |
| [`cis agent provider authenticate`](cis_agent_provider_authenticate.md) | Start provider-native authentication without exposing credentials to CIS. |
| [`cis agent prepare`](cis_agent_prepare.md) | Prepare a digest-bound provider-neutral task envelope. |
| [`cis agent run`](cis_agent_run.md) | Execute one eligible task with explicit provider, mode, permission, target, and isolation. |
| [`cis agent work`](cis_agent_work.md) | Allocate durable direct-task work, inspect consumption, and record bounded progress or continuation. |
| [`cis agent discover brd`](cis_agent_discover_brd.md) | Prepare local implementation and test evidence for BRD authoring without contacting a provider. |
| [`cis agent author brd`](cis_agent_author_brd.md) | Draft a Review Required BRD from selected digest-bound references in an isolated one-file workspace. |
| [`cis agent discover technical-intent`](cis_agent_discover_technical_intent.md) | Prepare the technical-intent scaffold and bounded implementation evidence without contacting a provider. |
| [`cis agent author technical-intent`](cis_agent_author_technical_intent.md) | Draft review-only technical intent from selected owned implementation and test repositories. |
| [`cis agent discover solution-design`](cis_agent_discover_solution_design.md) | Prepare local architecture evidence and a review-only solution-design scaffold without contacting a provider. |
| [`cis agent author solution-design`](cis_agent_author_solution_design.md) | Draft the overall solution design and component sheet from selected owned repositories. |
| [`cis agent author feature`](cis_agent_author_feature.md) | Expand one generated feature scaffold from the governed product and technical baseline in an isolated one-file workspace. |
| [`cis agent review brd`](cis_agent_review_brd.md) | Run a different-provider, read-only BRD review and retain structured advisory findings. |
| [`cis brd review`](cis_brd_review.md) | Approve each advisory BRD recommendation as written or edited; the final decision locks the exact remediation scope. |
| [`cis agent revise brd`](cis_agent_revise_brd.md) | Apply exact approved BRD recommendations in isolation and retain revision provenance. |
| [`cis brd questions`](cis_brd_questions.md) | List and answer canonical BRD open questions with human provenance. |
| [`cis agent incorporate brd-questions`](cis_agent_incorporate_brd_questions.md) | Update relevant BRD sections from the complete governed answer set before independent review. |
| [`cis technical-intent questions`](cis_technical_intent_questions.md) | Capture human high-level technology and architecture choices before generating technical intent. |
| [`cis agent runs`](cis_agent_runs.md) | List durable local run manifests. |
| [`cis agent show`](cis_agent_show.md) | Inspect one run's events, permissions, result, and artifact hashes. |
| [`cis agent cancel`](cis_agent_cancel.md) | Cancel an exact owned provider process tree. |
| [`cis agent recover`](cis_agent_recover.md) | Mark a proven orphaned run interrupted and release its matching stale lock. |
| [`cis agent revalidate`](cis_agent_revalidate.md) | Revalidate a retained BRD review affected solely by the corrected legacy Claude telemetry-retention defect. |
| [`cis agent resume`](cis_agent_resume.md) | Append a retained provider continuation attempt. |
| [`cis agent import-result`](cis_agent_import_result.md) | Import inspected structured evidence without lifecycle authority. |
| [`cis agent status`](cis_agent_status.md) | Report envelopes, runs, and imported results. |
| [`cis agent evidence validate`](cis_agent_evidence_validate.md) | Strict changed-file tooling-evidence validation. |
| [`cis verify diff`](cis_verify_diff.md) | Verification and acceptance command. |
| [`cis verify compare`](cis_verify_compare.md) | Verification and acceptance command. |
| [`cis verify validate`](cis_verify_validate.md) | Verification and acceptance command. |
| [`cis verify evidence`](cis_verify_evidence.md) | Verification and acceptance command. |
| [`cis verify accept`](cis_verify_accept.md) | Verification and acceptance command. |
| [`cis verify finalize`](cis_verify_finalize.md) | Complete final lifecycle tasks, close the change, recapture evidence, and record human acceptance. |
| [`cis diagnostics sources`](cis_diagnostics_sources.md) | Bounded diagnostics command. |
| [`cis diagnostics doctor`](cis_diagnostics_doctor.md) | Validate diagnostics source profiles and readiness. |
| [`cis diagnostics summary`](cis_diagnostics_summary.md) | Bounded diagnostics command. |
| [`cis diagnostics events`](cis_diagnostics_events.md) | Bounded diagnostics command. |
| [`cis diagnostics tail`](cis_diagnostics_tail.md) | Bounded diagnostics command. |
| [`cis diagnostics analyse`](cis_diagnostics_analyse.md) | Bounded diagnostics command. |
| [`cis diagnostics export`](cis_diagnostics_export.md) | Export normalized redacted JSONL evidence. |
| [`cis learn collect`](cis_learn_collect.md) | Governed learning command. |
| [`cis learn propose`](cis_learn_propose.md) | Governed learning command. |
| [`cis learn review`](cis_learn_review.md) | Governed learning command. |
| [`cis learn apply`](cis_learn_apply.md) | Governed learning command. |
| [`cis learn history`](cis_learn_history.md) | Governed learning command. |
| [`cis host modules`](cis_host_modules.md) | List the modules explicitly loaded by the host. |
| [`cis repo init`](cis_repo_init.md) | Classify a repository and initialize or reconcile its CIS documentation workspace. |
| [`cis repo import`](cis_repo_import.md) | Register existing repositories as product-owned implementation or directional dependency context. |
| [`cis repo list`](cis_repo_list.md) | Validate and list repositories registered in a CIS workspace. |
| [`cis repo doctor`](cis_repo_doctor.md) | Inspect repository readiness, detect Ollama, and report evidence-backed suggested fixes. |
| [`cis repo example`](cis_repo_example.md) | Inspect or export the bundled native .NET engineering recipe into a new directory. |
| [`cis skills inventory`](cis_skills_inventory.md) | List portable repository skills and detect structural errors. |
| [`cis skills validate`](cis_skills_validate.md) | Validate skill names, metadata, bodies, duplicates, and local resource links. |
| [`cis skills import`](cis_skills_import.md) | Import validated skill bundles from local paths, ZIP archives, or GitHub repositories. |
| [`cis skills audit`](cis_skills_audit.md) | Isolate duplicate, overlapping, and conflicting skills with local-first model review and optional quarantine. |
| [`cis workspace init`](cis_workspace_init.md) | Initialize one product authority with explicit product and ecosystem identities. |
| [`cis workspace snapshot`](cis_workspace_snapshot.md) | Share checked workspace reads across the startup projections in one process. |
| [`cis ai status`](cis_ai_status.md) | Report local and explicitly configured remote model providers without invoking generation. |
| [`cis api discover`](cis_api_discover.md) | Correlate source, API dictionary rows, and OpenAPI into normalized local state. |
| [`cis api inventory`](cis_api_inventory.md) | Read and filter the normalized API inventory without rescanning. |
| [`cis api validate`](cis_api_validate.md) | Enforce API governance and cross-artifact integrity. |
| [`cis api diff`](cis_api_diff.md) | Compare every supported OpenAPI baseline with the current contract using forward-transitive compatibility. |
| [`cis references discover`](cis_references_discover.md) | Extract source identities and correlate them with canonical reference tables. |
| [`cis references reconcile`](cis_references_reconcile.md) | Preview or apply safe additive source-backed canonical rows. |
| [`cis references inventory`](cis_references_inventory.md) | Read normalized reference state without rescanning source. |
| [`cis references validate`](cis_references_validate.md) | Validate providers, identities, source drift, and evidence paths. |
| [`cis references diff`](cis_references_diff.md) | Compare governed references and source identities with a Git baseline. |
| [`cis references source import`](cis_references_source_import.md) | Register a Word or text source and build its stable local Markdown projection. |
| [`cis references source build`](cis_references_source_build.md) | Rebuild derived content, source map, routing card, and anchor-level diff. |
| [`cis references source status`](cis_references_source_status.md) | Report accepted-digest and material BRD-citation drift read-only. |
| [`cis references source accept`](cis_references_source_accept.md) | Accept a reviewed source revision without rewriting the BRD. |
| [`cis ci providers`](cis_ci_providers.md) | Probe loaded CI providers and the resolved remote target. |
| [`cis ci status`](cis_ci_status.md) | Inspect checks and runs for one pull request. |
| [`cis ci runs`](cis_ci_runs.md) | List bounded remote workflow runs. |
| [`cis ci jobs`](cis_ci_jobs.md) | List jobs and step outcomes for one workflow run. |
| [`cis ci logs`](cis_ci_logs.md) | Preserve a bounded redacted job log. |
| [`cis ci artifacts`](cis_ci_artifacts.md) | List remote artifact metadata without automatic download. |
| [`cis ci diagnose`](cis_ci_diagnose.md) | Classify failed jobs and preserve evidence. |
| [`cis ci reproduce`](cis_ci_reproduce.md) | Suggest focused local reproduction commands. |
| [`cis ci rerun-failed`](cis_ci_rerun_failed.md) | Request an explicitly confirmed failed-job rerun. |
| [`cis tracker plan`](cis_tracker_plan.md) | Preview external issue creates, updates, and conflicts without writing. |
| [`cis tracker push`](cis_tracker_push.md) | Project non-conflicting canonical tasks into configured external trackers. |
| [`cis tracker pull`](cis_tracker_pull.md) | Detect and persist remote drift without rewriting canonical tasks. |
| [`cis tracker status`](cis_tracker_status.md) | Report tracker providers, durable mappings, and conflicts. |
| [`cis tracker resolve`](cis_tracker_resolve.md) | Record an explicit human conflict disposition. |
| [`cis index build`](cis_index_build.md) | Build incremental, non-authoritative per-file routing cards. |
| [`cis index status`](cis_index_status.md) | Report file-card coverage and content-hash freshness without invoking a model. |
| [`cis index find`](cis_index_find.md) | Route task terms to cached file paths and short summaries. |
| [`cis feedback summary`](cis_feedback_summary.md) | Aggregate local tool outcomes and possible token savings. |
| [`cis feedback usage`](cis_feedback_usage.md) | List recent sanitized per-invocation usage evidence. |
| [`cis feedback opportunities`](cis_feedback_opportunities.md) | Find repeated failures and compact-output opportunities. |
| [`cis graph build`](cis_graph_build.md) | Build the deterministic disposable local context graph. |
| [`cis graph status`](cis_graph_status.md) | Read cached graph metadata and verify input freshness without loading all nodes and edges. |
| [`cis graph validate`](cis_graph_validate.md) | Validate graph integrity, evidence, freshness, and local-artifact safety. |
| [`cis graph find`](cis_graph_find.md) | Find graph nodes by identity, type, facet, or bounded text. |
| [`cis graph related`](cis_graph_related.md) | Traverse an evidence-preserving bounded graph neighbourhood. |
| [`cis graph trace`](cis_graph_trace.md) | Find bounded deterministic shortest paths between exact nodes. |
| [`cis graph export`](cis_graph_export.md) | Export the validated graph as Markdown, JSON, JSONL, or Graphviz DOT. |
| [`cis context search`](cis_context_search.md) | Search graph-backed context by identity, type, facet, or bounded text. |
| [`cis context contract`](cis_context_contract.md) | Retrieve the immediate evidence-backed context for a governed contract. |
| [`cis context symbol`](cis_context_symbol.md) | Retrieve the immediate evidence-backed context for a symbol. |
| [`cis context references`](cis_context_references.md) | Retrieve documents and governed references connected to an exact target. |
| [`cis context callers`](cis_context_callers.md) | Retrieve explicit consumers and dependents connected to an exact target. |
| [`cis context tests-for`](cis_context_tests_for.md) | Retrieve tests connected by explicit verification evidence. |
| [`cis context pack`](cis_context_pack.md) | Create a deterministic, budget-bounded Markdown context pack. |
| [`cis brd discover`](cis_brd_discover.md) | Find possible BRD evidence without claiming currency. |
| [`cis brd init`](cis_brd_init.md) | Create or reconcile the canonical review-required BRD. |
| [`cis brd reconcile`](cis_brd_reconcile.md) | Reconcile changed BRD and approved feature evidence without silently replacing human-authored requirements. |
| [`cis brd status`](cis_brd_status.md) | Report effective BRD lifecycle and drift state. |
| [`cis brd sources assess`](cis_brd_sources_assess.md) | Save explicit human source decisions from the wizard or a checked JSON batch. |
| [`cis brd sources summarize`](cis_brd_sources_summarize.md) | Cache local-model document summaries for source review. |
| [`cis brd validate`](cis_brd_validate.md) | Validate BRD content, evidence assessment, and baselines. |
| [`cis brd layout`](cis_brd_layout.md) | Map existing BRD headings without rewriting business content. |
| [`cis brd approve`](cis_brd_approve.md) | Record explicit human approval of a valid BRD. |
| [`cis brd backlog build`](cis_brd_backlog_build.md) | Decompose the Active BRD into traceable high-level product outcomes. |
| [`cis brd backlog validate`](cis_brd_backlog_validate.md) | Validate high-level coverage, source currency, routing, and dependencies. |
| [`cis brd backlog status`](cis_brd_backlog_status.md) | Report high-level backlog lifecycle and source drift. |
| [`cis brd backlog approve`](cis_brd_backlog_approve.md) | Record explicit human approval before feature-specification preparation. |
| [`cis brd backlog start`](cis_brd_backlog_start.md) | Start and link a Draft specification for one dependency-ready high-level item. |
| [`cis brd feature validate`](cis_brd_feature_validate.md) | Validate feature structure, traceability, UI coverage, currency, and approval evidence. |
| [`cis brd feature status`](cis_brd_feature_status.md) | Report the effective lifecycle of a backlog-derived feature specification. |
| [`cis brd feature approve`](cis_brd_feature_approve.md) | Record explicit human approval of a complete, current feature specification. |
| [`cis technical-intent init`](cis_technical_intent_init.md) | Generate or reconcile the BRD-, classification-, standards-, and graph-derived technical-intent skeleton. |
| [`cis technical-intent validate`](cis_technical_intent_validate.md) | Validate technical-intent completeness, decisions, currency, and approval evidence. |
| [`cis technical-intent status`](cis_technical_intent_status.md) | Report effective technical-intent lifecycle and drift state. |
| [`cis technical-intent decisions resolve`](cis_technical_intent_decisions_resolve.md) | Save one human-reviewed document decision, reusing relevant questionnaire answers. |
| [`cis technical-intent refresh`](cis_technical_intent_refresh.md) | Refresh unchanged BRD, technical-intent, and backlog baselines without duplicate approval. |
| [`cis technical-intent approve`](cis_technical_intent_approve.md) | Record explicit human approval of valid, current technical direction. |
| [`cis solution-design init`](cis_solution_design_init.md) | Generate or reconcile the atomic overall solution-design and component-sheet bundle. |
| [`cis solution-design validate`](cis_solution_design_validate.md) | Validate architecture completeness, component traceability, currency, and bundle integrity. |
| [`cis solution-design status`](cis_solution_design_status.md) | Report lifecycle and drift for both solution-design artifacts. |
| [`cis solution-design diagrams`](cis_solution_design_diagrams.md) | Embed C4 context, container and scoped component SVGs in a review-only design. |
| [`cis solution-design approve`](cis_solution_design_approve.md) | Record one human approval for the exact overall design and component sheet. |
| [`cis ui-direction questions`](cis_ui_direction_questions.md) | Capture or override the high-level UI look-and-feel choices that code cannot safely establish. |
| [`cis ui-direction baseline`](cis_ui_direction_baseline.md) | Discover existing interface styles, shells and components for the wizard's UI review. |
| [`cis definition init`](cis_definition_init.md) | Start or resume the eight-page high-level product-definition wizard. |
| [`cis definition status`](cis_definition_status.md) | Report page, artifact, diagram, dictionary, preview, and consolidated readiness state. |
| [`cis definition prepare`](cis_definition_prepare.md) | Prepare or refresh one page from its governed upstream draft. |
| [`cis definition answer`](cis_definition_answer.md) | Save or revise one technical or experience direction in place. |
| [`cis definition activate`](cis_definition_activate.md) | Approve and activate the exact complete product baseline transactionally. |
| [`cis definition approve`](cis_definition_approve.md) | Approve the solution design, component sheet and diagrams together after upstream approval. |
| [`cis ui-direction init`](cis_ui_direction_init.md) | Generate or reconcile the workspace-level UI direction from approved architecture and resolved choices. |
| [`cis ui-direction validate`](cis_ui_direction_validate.md) | Validate UI-direction completeness, provenance, source currency, and approval integrity. |
| [`cis ui-direction status`](cis_ui_direction_status.md) | Report lifecycle and drift for high-level UI direction. |
| [`cis ui-direction approve`](cis_ui_direction_approve.md) | Record explicit human approval of the exact high-level UI direction. |
| [`cis docs inventory`](cis_docs_inventory.md) | Inventory Markdown beneath the configured documentation root. |
| [`cis docs validate`](cis_docs_validate.md) | Validate the documentation catalog and its Markdown files. |
| [`cis docs refresh`](cis_docs_refresh.md) | Preview, apply, or check source-backed documentation maintenance. |
| [`cis standards inventory`](cis_standards_inventory.md) | List canonical standards with target, stack, and lifecycle filters. |
| [`cis standards applicable`](cis_standards_applicable.md) | Resolve active standards for affected targets and technology stacks. |
| [`cis standards validate`](cis_standards_validate.md) | Validate standard metadata, stable rules, and conformance coverage. |
| [`cis standards conformance`](cis_standards_conformance.md) | Inspect rule enforcement mappings and governance gaps. |
| [`cis standards import`](cis_standards_import.md) | Preview and admit validated standards from local paths, ZIPs, or GitHub URLs. |
| [`cis standards audit`](cis_standards_audit.md) | Find duplicate, overlapping, or conflicting standards and optionally quarantine them. |
| [`cis standards patterns`](cis_standards_patterns.md) | Inventory and validate known compiler-graph patterns and repository extensions. |
| [`cis standards infer`](cis_standards_infer.md) | Match ready patterns against a fresh compiler graph and emit non-canonical candidates. |
| [`cis change create`](cis_change_create.md) | Create a catalogued change dossier against an exact baseline. |
| [`cis change rebaseline`](cis_change_rebaseline.md) | Adopt a genuine pre-impact baseline change with actor, rationale, and audit history. |
| [`cis change list`](cis_change_list.md) | List repository-owned change dossiers. |
| [`cis change show`](cis_change_show.md) | Show a change proposal and baseline. |
| [`cis change status`](cis_change_status.md) | Report change lifecycle status. |
| [`cis change close`](cis_change_close.md) | Record explicit change closure. |
| [`cis impact analyse`](cis_impact_analyse.md) | Discover deterministic graph-backed impact proposals. |
| [`cis impact findings`](cis_impact_findings.md) | List findings, evidence, and dispositions. |
| [`cis impact accept`](cis_impact_accept.md) | Accept an impact with a human review reason. |
| [`cis impact reject`](cis_impact_reject.md) | Reject an impact with a human review reason. |
| [`cis impact defer`](cis_impact_defer.md) | Defer an impact while keeping it visible as a gap. |
| [`cis impact completeness`](cis_impact_completeness.md) | Assess review completeness and planning readiness. |
| [`cis impact policy analyse`](cis_impact_policy_analyse.md) | Generate bounded policy-target impact candidates. |
| [`cis decision list`](cis_decision_list.md) | List change-local decisions, evidence, gates, and state. |
| [`cis decision create`](cis_decision_create.md) | Record a question, options, evidence, and approval gate. |
| [`cis decision resolve`](cis_decision_resolve.md) | Record the human-selected option and rationale. |
| [`cis decision defer`](cis_decision_defer.md) | Defer a decision while preserving its gate effect. |
| [`cis decision promote`](cis_decision_promote.md) | Promote a resolved durable decision into a catalogued ADR. |
| [`cis plan build`](cis_plan_build.md) | Build bounded work from accepted impacts. |
| [`cis plan import-spec`](cis_plan_import_spec.md) | Import a feature specification and generate a catalogued, complexity-bounded issue pack with design and verification gates. |
| [`cis plan derive`](cis_plan_derive.md) | Atomically carry current feature approval through eligible impacts and the exact generated plan. |
| [`cis plan show`](cis_plan_show.md) | Show the canonical dependency-aware plan. |
| [`cis plan validate`](cis_plan_validate.md) | Validate coverage, dependencies, decisions, acceptance, and tests. |
| [`cis plan approve`](cis_plan_approve.md) | Record explicit human approval of a valid plan. |
| [`cis plan status`](cis_plan_status.md) | Report plan lifecycle and readiness. |
| [`cis plan capability status`](cis_plan_capability_status.md) | Show canonical extension capability selections and unresolved provider conflicts. |
| [`cis plan capability select`](cis_plan_capability_select.md) | Record human-approved provider selection and compatible extension replacement. |
| [`cis plan task transition`](cis_plan_task_transition.md) | Move a generated task through its audited lifecycle while enforcing gates. |
| [`cis plan task completion-context`](cis_plan_task_completion_context.md) | Print a missing-state template for the current required gates and evidence identities. |
| [`cis plan performance-check`](cis_plan_performance_check.md) | Compare current native benchmark evidence with explicitly adopted budgets and baseline. |
| [`cis plan task migrate-type`](cis_plan_task_migrate_type.md) | Migrate an extension task to the selected compatible provider while preserving human evidence. |
| [`cis design templates`](cis_design_templates.md) | List reusable application-shell/component templates and possible token savings. |
| [`cis design reuse`](cis_design_reuse.md) | Carry exact approved PNGs into a target screen with verified source provenance. |
| [`cis design scaffold`](cis_design_scaffold.md) | Scaffold one self-contained renderer from validated textual wireframes. |
| [`cis design wireframe-validate`](cis_design_wireframe_validate.md) | Validate classified screens, states, actions, paths, and coverage before human review. |
| [`cis design wireframe-approve`](cis_design_wireframe_approve.md) | Approve the exact textual screen, action, state, and path contract. |
| [`cis design wireframe-reject`](cis_design_wireframe_reject.md) | Reject textual wireframes with preserved digest and rationale. |
| [`cis design render`](cis_design_render.md) | Render the PNG pack and activate the global human-review pause. |
| [`cis design validate`](cis_design_validate.md) | Validate renderer, guideline, shell, provenance, and artifact evidence. |
| [`cis design reconcile`](cis_design_reconcile.md) | Carry current feature authority across an unchanged PNG refresh without duplicating approval. |
| [`cis design approve`](cis_design_approve.md) | Approve exact renderer/manifest hashes and release the global design gate. |
| [`cis design reject`](cis_design_reject.md) | Reject the pack, preserve hashes, remove PNGs, and retain the pause. |
| [`cis design status`](cis_design_status.md) | Show the current design gate, approval, renderer, and artifacts. |
| [`cis ai model probe`](cis_ai_model_probe.md) | Execute a real model capability probe and retain hashed evidence. |
| [`cis ai model benchmark`](cis_ai_model_benchmark.md) | Run deterministic qualification cases for one task class. |
| [`cis ai eval prompt-regression`](cis_ai_eval_prompt_regression.md) | Execute a canonical runtime prompt-regression dataset. |
| [`cis ai model approve`](cis_ai_model_approve.md) | Record evidence-backed human task-class approval. |
| [`cis ai model status`](cis_ai_model_status.md) | Report qualification evidence and approvals. |
| [`cis ai route explain`](cis_ai_route_explain.md) | Explain route, privacy, model, and approval decisions. |
| [`cis mcp serve`](cis_mcp_serve.md) | Run the fixed-scope local MCP stdio adapter. |
| [`cis artifacts inventory`](cis_artifacts_inventory.md) | Inventory derived local artifacts and retention candidates. |
| [`cis artifacts plan`](cis_artifacts_plan.md) | Preview local retention actions. |
| [`cis artifacts compact`](cis_artifacts_compact.md) | Create a verified reversible archive. |
| [`cis artifacts clean`](cis_artifacts_clean.md) | Delete eligible derived entries with hash tombstones. |
| [`cis artifacts archives`](cis_artifacts_archives.md) | List retained archive manifests. |
| [`cis artifacts retrieve`](cis_artifacts_retrieve.md) | Non-destructively extract archived evidence. |
| [`cis artifacts restore`](cis_artifacts_restore.md) | Restore verified evidence without overwriting conflicts. |
| [`cis frontend discover`](cis_frontend_discover.md) | Discover normalized web, native, and Godot frontend context. |
| [`cis frontend inventory`](cis_frontend_inventory.md) | Read bounded frontend observations. |
| [`cis frontend validate`](cis_frontend_validate.md) | Validate providers, routes, evidence, and canonical drift. |

## Common conventions

Commands that return structured results support `--format human`, `--format json`, and `--format agent`.

- `human` is the default and is intended for interactive use.
- `json` emits a structured result for programs.
- `agent` emits stable, line-oriented `key=value` records for agent and shell workflows.

Diagnostics such as an unsupported format are written to standard error. Every command provides `-?`, `-h`, and `--help`; command-specific exit codes are documented on its page.

## Repository context

Repository-aware commands accept `--repo` and default it to the current directory. After initialization, `.cis/repository.yml` identifies the repository and its documentation root, so documentation commands do not need a separate root argument.

Multi-repository commands accept `--workspace`. The canonical `.cis/workspace.yml`
registry records initialized repositories by stable ID and path. Workspace graph
operations retain one independent graph generation per repository; context packs may
resolve registered IDs and federate those graphs at query time.

- [Review BRD section suggestions](cis_brd_sections.md).

Related command groups documented within existing references:

- [`cis definition documents`](cis_definition_status.md) — discover, select, or copy supplied product documents.
- [`cis brd feature wizard story` and `start-backlog`](cis_brd_feature_wizard_status.md#story-task-commands) — proposed tasks, approval, execution, review feedback and backlog handoff.
- [`cis agent recover-brd-revision`](cis_agent_review_brd.md) — recover exact approved BRD changes and require independent closure review.
