---
title: "cis brd feature wizard delivery"
type: command-reference
status: Active
owner: "Andrew Spiteri"
last_reviewed: "2026-11-04"
review_cadence: on command change
cis:
  stable_id: change-impact-studio:manual:cis-brd-feature-wizard-delivery
---

# `cis brd feature wizard delivery`

Compares feature requirements with existing code before treating a story as new implementation.

```text
cis brd feature wizard delivery status --slug <feature> --workspace <authority> --format json
cis brd feature wizard delivery prepare --slug <feature> --workspace <authority>
  --expected-revision <wizard revision> --format json
```

In **Delivery and acceptance**, review the ownership question, then select
**Reconcile with existing implementation**. The extension saves only this ownership
answer before reconciliation. Other answers, story drafts and repository work remain
in the form. Prepare uses a local model with no remote fallback. Status checks the
derived result without generating text or writing canonical documents.

Opening this step also reports initial code matches. If a recorded ownership direction
retains maintenance in an existing application, a matching maintenance requirement and
existing maintenance entry points produce an ownership-overlap warning without a model.
The model cannot turn that overlap into a new maintenance implementation recommendation.

CIS searches story titles and acceptance requirements against code contents and paths in all registered product-owned participant
repositories, including repositories absent from the feature's original integration
selection. Dependency repositories, documentation, generated folders, test fixtures,
scripts and sensitive-looking content do not establish owned implementation. File
names and content matches route to source; they do not establish that a requirement is satisfied.
CIS matches capability names and related operation or data concepts within identifiers.
It preserves requirement clause boundaries and excludes comments and string literals from
search signals. Shared words scattered across a file do not qualify it as evidence.
Root-level test scripts are excluded along with test directories. Selected excerpts show
the relevant operation in source order, with a link to the complete file.

Each code lead explains why it was selected. A **Capability candidate** names the capability
or a relevant maintenance operation. A **Possible integration point** identifies related
code where new behaviour might connect. For example, product selection may provide an
entry point for referral tracking; it does not establish click storage or retention.
**Requirement checks** links each acceptance requirement to related code, or reports that
no supporting code was established. Neither label claims implementation coverage or absence.
Raw excerpts are available under **View code excerpt**, beneath the relevance explanation.

Each assessment proposes **Reuse existing**, **Extend existing**, **New implementation**,
**Scope conflict** or an inconclusive assessment, with existing capability, remaining work,
owning repositories and supporting code excerpts. Foundation, MVP and Post-MVP remain
release categories, independent of these implementation assessments. Missing or weak
evidence remains unresolved. Existing-code claims require supplied code references and
valid product-owned repository identities. A complete-reuse proposal is rejected if it
has only integration points or lacks relevant code for any acceptance requirement.
With only integration points, a reuse or extension proposal must name an observed code
operation. Claims that the whole capability is implemented are rejected.
All model conclusions still require review.

The wizard distinguishes **Not yet assessed**, **No matching code found**, and
**Assessment inconclusive**. Each story explains whether the model was not run, no
matching code was found within search limits, confidence was low, an owner was missing,
or an existing-code claim lacked evidence. These states describe limits of the assessment;
they are not findings that the product is missing a capability.

To resolve a story, open **Resolve the delivery decision**, review its full requirements,
open the supporting code links, and choose **New work**, **Extend existing**, **Reuse existing**
or **Exclude from this feature**. Planned work and code references are prefilled as
suggestions. A valid model proposal also suggests treatment and owners. For an inconclusive
assessment, choose these explicitly: a code match does not automatically select extension
or assign ownership, and no match does not automatically select new work.
You can select repositories or edit the plan before choosing a treatment. These partial
drafts are retained without refreshing the form, including when you reopen the wizard.
**Save story decision** requires a treatment; an incomplete attempt keeps your edits.
Edit the suggestions, then select **Save story decision**. New work does not require an
existing-code reference. Reuse and extension require an existing file in an owned repository.
Keep relevant paths or add one per line using `repository-id/path/to/file`. The planned work
records the decision without a separate reason field. **Discard story draft** clears an
unsaved card edit. Save or discard edited cards before saving the delivery page.

Saving a decision changes that story to **Decision saved**, retains actor and evidence hashes
in the canonical feature request, and preserves all other answers, story lists and repository
work. It does not call a model or mark implementation complete. Changed BRD, direction,
repository registration or implementation makes the retained decision require a recheck.
Model assessment and human planning choice remain separate. A saved exclusion or ownership
choice does not silently rewrite conflicting BRD requirements.

The CLI uses the existing `cis brd feature wizard save --input <json> --workspace <authority>`:

```json
{
  "slug": "feature-slug",
  "page": "delivery",
  "answers": {},
  "actor": "Reviewer",
  "expectedRevision": "<wizard revision>",
  "deliveryReview": {
    "storyId": "<delivery story id>",
    "treatment": "new",
    "owners": ["feature-repository"],
    "plan": "Implement the reviewed acceptance requirements.",
    "evidencePaths": [],
    "expectedInputHash": "<delivery input hash>"
  }
}
```

Send a story decision separately from page answers and repository work. Reopening the
wizard retains the saved choice. Use the reconciled stories as a draft when ready to
include those decisions in the three release lists, then review and save those lists.

The saved ownership direction is included explicitly. A conflict with older BRD wording
must be exposed rather than silently removing that requirement. The source text and its
hidden requirement references remain in the suggested lists for reconciliation.

**Use reconciled stories as draft** copies the proposed lists into the form. It does not
save them, resolve conflicts, approve scope or create implementation tasks. Existing
draft edits require confirmation before replacement. Save the page after reviewing the
scope and acceptance requirements. Saved story lists are never replaced on status reads.

The disposable cache under `.cis/local/feature-delivery/<slug>/` is bound to the source,
saved direction, repository registration, source-file inventory and selected file hashes.
Code additions, edits or changed direction invalidate it. Preparation uses an exclusive
lock and checks inputs again before writing the cache. Concurrent changes preserve the
previous result and require a retry. Normal wizard startup does not scan implementation;
the separate check runs when the delivery step is opened.

Code search caches the selected file routes against the BRD and source inventory.
Repeated checks verify file hashes and reconstruct excerpts from source instead of
repeating the full search. Cached text is not treated as implementation evidence.

Selection is bounded to 80 stories, 40 MiB of code and files no larger than 256 KiB,
with up to eight excerpts for each story. Omitted content is reported. These excerpts cannot prove complete implementation or absence
of a capability. Review code and full acceptance criteria before planning work.

Exit codes: `0` for successful status/preparation; `5` for invalid, unavailable or changed
inputs, concurrent preparation, unavailable local generation or rejected output.

See [wizard status](cis_brd_feature_wizard_status.md) and [save](cis_brd_feature_wizard_save.md).

## Engineering completion evidence

Where work controls apply, the supported story loop carries one proven canonical
work owner through implementation, independent review, required correction and application.
Reading status never creates an allocation. Inspect or establish a missing association through the headless
[`work-status` / `bind-work` routes](cis_brd_feature_wizard_status.md#work-ownership-and-continuation),
then use the existing owner-scoped work allocation, progress and disposition commands.
Applicable participant controls and an explicit finite allocation from retained story
correction history use this same authority route. Establishing that allocation adopts work
accounting across the authority: every supported direct-task and story route, including
siblings without correction history, then needs its canonical owner and applicable finite
allocation. One task's allocation grants no capacity to another. This does not adopt
engineering quality policy or grant plan, design or completion approval.
Stage IDs and linked repositories do not receive fresh allowances or correction limits.
This coverage governs supported CIS routes sharing authoritative state; it does not account
for independent external commands/hosts or establish a total storage-retention guarantee.

Required findings must be corrected or legitimately resolved with current authority and
evidence before application. Optional advice remains visible without compulsory engineering
or feedback answers. A consistent ready review with optional minor advice can proceed through
the same completion checks below. Saved answers are context, not defect closure or permission.

For a scoped task with one owned participant and retained native unit evidence, use
`execution-plan` and `execute` with `--local-candidate <absolute-worktree>`,
`--candidate-input-digest <sha256:digest>`, `--implementation-actor <actual-author>`,
`--local-review-model <installed-tag>` and `--local-review-model-digest <manifest-hex>`.
The participant must be clean and the retained worktree must belong to it and be in
authorized local storage. Start Ollama on `127.0.0.1:11434` with cloud support disabled.
The installed GGUF model must report a context capacity of at least 32,768 tokens.
The plan selects the pinned local reviewer. Execution freezes the verified candidate and gives
the read-only reviewer the selected authority direction, task contract, native verification
and any applicable prior findings and responses. If these inputs cannot fit in the bounded
packet, CIS reports that the route is unsuitable for the task.

Inspect the retained review. CIS carries forward the latest valid review and its unresolved
required findings when a subsequent attempt fails or is interrupted. Use the existing story
feedback and governed work continuation to record decisions and direct any necessary
correction. Review the corrected candidate with matching native evidence. The reviewer must
account for previous required findings before it can accept the candidate. Optional advice
stays visible without requiring a response.

To apply a ready result, refresh the plan and repeat execution with the same candidate and
model options, `--apply-local-review`, and the current hashes. CIS checks the exact task
contract, consumed execution authority, canonical work owner, candidate and retained native
verification before writing participant files. Application makes no model call. If a material
input changed, CIS holds application and retains the evidence for renewed review. Changes
outside the consumed scope leave the review current.

For retained candidates, the read-only run manifest records the adoption ID, adoption
digest and reviewed Git tree. The story execution record links that adoption to the
reviewer run, its manifest digest and the exact participant input digest. The adoption also
records the scoped execution basis and the digest of the authority used for the review.

When engineering defaults are adopted, the story's verified-criteria flag is necessary but insufficient. Completion checks current source, graph, policy, alignment and required gate evidence separately for every owned participant. A missing completion service cannot bypass adopted obligations. Projects without engineering quality-policy adoption retain their established completion-evidence workflow; authority-wide work accounting remains a separate requirement where established.

Prepare templates without changing task state:

Every declared participant must produce exactly one completion result. Results expose `adoptionStatus`, including `not-adopted` for a legacy participant; successful completion retains those outcomes in the event and response. A missing or partial service result cannot silently close the story.

```text
cis brd feature wizard story completion-context --workspace <authority> --slug <feature> --story <story-id> --task <task-id> --expected-plan-hash <hash> --expected-revision <revision> --actor <identity> --format json
```

The result's `completionContexts` gives each repository's receipt path and `templateJson`. Save reviewed receipts at the indicated repository-relative `.cis/local/engineering/story-completion/` path. Templates start with Missing gates. They grant no approval and run no checks. Use the same artifact, gate-state and independent-review rules as [task completion context](cis_plan_task_completion_context.md).

Story review manifests bind the resolved task contract, including its real category,
type/version, outputs, criteria, verification obligations, direction and constraints;
their native task ID ends in `-REVIEW`. Native implementation records stay at their
original authority paths. For the standard implementation route, retain the authority
original and provide a byte-identical, hash-verified participant
copy of the read-only review manifest, its sibling result and referenced evidence at
the same repository-relative run paths. Preserve native identity and target metadata;
record the actual author of the implementation. For the retained local route, the authority
keeps the adoption and review records. Completion verifies the matching native build and test
evidence in the retained worktree. Ordinary gate artifacts and explicitly
labelled human implementation records remain relative to the participant. Review covers the final source
after alignment changes. Refresh graph, execution evidence and review when relevant source
or the task contract changes. Each participant must pass before the shared task can
complete; later-phase tasks remain separate obligations. Non-code tasks use their actual
category and artifact/conformance/review routes rather than a blanket implementation
inventory. Missing classification cannot bypass adopted completion policy.
