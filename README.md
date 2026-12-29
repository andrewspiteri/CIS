# Change Impact Studio

## 1. Introduction

Change Impact Studio (CIS) is a local-first, repository-backed workspace for governing
software change from intent through acceptance.

```text
cis <module> <command> [arguments] [options]
```

Software is becoming easier to generate than it is to understand. Important context is
often scattered across requirements, source code, contracts, tests, workflows, Git
history, tickets, and individual knowledge. A developer or coding agent can therefore
produce a plausible implementation that is incomplete, inconsistent, or aimed at the
wrong outcome.

CIS creates a controlled workflow around that problem:

```text
Establish intent
    → build repository context
    → review likely impact
    → resolve decisions
    → authorize the outcome, scope and overall limits
    → organize and allocate bounded tasks under that authority
    → prepare or run bounded human/agent execution
    → compare actual change with approved scope
    → accept completion
    → improve repository knowledge
```

Canonical meaning remains in repository-owned Markdown and structured files. Local
indexes, graphs, caches, model output and diagnostic analysis remain derived. Work
accounting, reservations, settlement and recovery records preserve execution history;
they are not disposable caches. Retain native results, transcripts, receipts and the
references they require while they support verification or review. Rebuilding context
does not recreate a past run or its accounting.

> AI and coding agents may discover, propose, analyse, draft, and implement. Humans
> confirm meaning, resolve material decisions, accept risk, and authorize outcomes.
> A delegated controller organizes and completes in-scope tasks through the required
> checks within the same shared limits. Formal change acceptance remains a human decision.

CIS complements Git, GitHub, Jira, editors, coding agents, and CI/CD. It does not
replace them or silently perform commits, pushes, merges, releases, or approvals.

## Engineering defaults: current trial

The isolated Windows .NET/C# candidate is ready for a new-project trial. Start with the
[trial guide](planning/engineering-defaults-dotnet-trial-guide.md); the
[readiness record](planning/engineering-defaults-trial-readiness.md) identifies its exact package,
qualification evidence and limits. This development candidate is separate from a published release.

Declared or detected C# initialization installs reference code under ignored
`.cis/local/examples/dotnet-engineering/`. It supplies native test layers, test-mode diagnostics,
quality/architecture examples and a portable CLI skill. It does not add application code or execute
its tests automatically. Adopted completion checks reassess required gates and source/review identity;
passing configured commands alone does not establish task completion.

## 2. Quick start

### 2.1. Installing CIS

CIS builds produce standalone executables for Windows x64 and Linux x64:

> Standalone downloads are available from successful [CI runs](https://github.com/andrewspiteri/CIS/actions/workflows/ci.yml)
> as `cis-standalone-win-x64` and `cis-standalone-linux-x64` artifacts. GitHub requires
> sign-in to download workflow artifacts. The published v0.3.0 release predates this
> packaging change and contains only the .NET tool, extension and source archive.
> Use the .NET tool instructions below for v0.3.0, or [build from source](#4-cloning-and-building).
> Future tagged releases include the standalone archives described here.

| Platform | Archive | Executable |
| --- | --- | --- |
| Windows x64 | `change-impact-studio-<version>-win-x64.zip` | `cis.exe` |
| Linux x64 | `change-impact-studio-<version>-linux-x64.tar.gz` | `cis` |

Download the archive for your operating system from a CI artifact or a release that
includes standalone builds. Unpack the outer GitHub artifact ZIP first when using CI.
Verify the archive's hash
against `SHA256SUMS`. Extract it into a private tools directory and run the
executable by its full path. Set `cis.executablePath` to that file in VS Code.
An existing `cis` on `PATH` still works. The standalone build includes .NET. Linux uses the standard
glibc-based `linux-x64` runtime, not Alpine/musl. Git and any external tools used by
your chosen workflows still need to be installed.

```powershell
# Windows: after extracting the ZIP into C:\tools\cis
C:\tools\cis\cis.exe --help
```

```sh
# Linux: replace <version> with the release version
tar -xzf change-impact-studio-<version>-linux-x64.tar.gz
./cis --help
```

Each archive contains one executable. On first run, .NET
extracts the bundled libraries into its per-user cache so SQLite and C# compiler
analysis can use them. The cache location can be configured with
`DOTNET_BUNDLE_EXTRACT_BASE_DIR`. Keep that directory writable only by the intended
user. These builds are self-contained single-file applications, without trimming or
Native AOT. See [.NET single-file deployment](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview).

The `AndrewSpiteri.ChangeImpactStudio` .NET tool is also included in each release.
It installs from the downloaded release folder rather than a public NuGet feed.
The following instructions apply to that alternative installation method.

Prerequisites:

- Git.
- The .NET 10 SDK for tool installation.
- PowerShell for the examples below.

Download a release bundle, verify its `SHA256SUMS`, and place the extracted files in a
local directory such as `C:\tools\cis-release`. The directory should contain the
`AndrewSpiteri.ChangeImpactStudio.<version>.nupkg` file.

```powershell
Set-Location C:\tools\cis-release
Get-FileHash .\* -Algorithm SHA256

$cisVersion = "<release-version>"
$previous = $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH
try {
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
    dotnet tool install AndrewSpiteri.ChangeImpactStudio `
        --tool-path C:\tools\cis-private `
        --version $cisVersion `
        --add-source C:\tools\cis-release
    if ($LASTEXITCODE) { throw 'CIS installation failed.' }
    C:\tools\cis-private\cis.exe --help
} finally {
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = $previous
}
```

Replace `<release-version>` with the version without the leading `v`. Check the
calculated hashes against the published `SHA256SUMS` before installing. For an
update, use `dotnet tool update` with the same options. To remove the private
tool, run `dotnet tool uninstall AndrewSpiteri.ChangeImpactStudio --tool-path C:\tools\cis-private`.
Keep either command inside the same guarded block. For a source build, see
[section 4](#4-cloning-and-building).

#### Check PATH without changing it

Examples below use `cis` as shorthand for the executable you chose. Run
`cis host environment` for a summary or add `--format json` or `--format agent`
for automation. The report counts entries, duplicates and .NET tools directories
without displaying the entries. It checks the current process and, on Windows,
the user and machine settings. The Windows `combined` estimate joins the expanded
machine and user values. A shorter process PATH can reflect older or filtered
settings. Check that estimate for launch limits even if this session works.
An unavailable scope needs a separate access check.

On Windows, prefer a direct executable if the value exceeds CMD's 8,191-character
limit. A Windows environment variable has a separate 32,767-character limit,
including the terminator. CIS checks the final child value and never truncates it.
Managed launches set `DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=0` to
[prevent SDK tool registration](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-environment-variables#dotnet_add_global_tools_to_path).
A fresh `DOTNET_CLI_HOME` can repeat SDK first use. A conflicting workflow, test
profile or provider override fails before launch. The setting does not restrict
what an arbitrary executable can do. Review third-party commands separately.

If cleanup is needed, handle it as a separate, authorized operation.

1. Identify the affected scope. Back up the raw value, its registry type and
   whether it exists. Verify that you can read the original back from the backup.
2. Establish which entries came from obsolete tool homes. A missing directory,
   duplicate or `.dotnet\tools` suffix alone does not establish ownership.
3. Review the exact removal list. Stop if the source changed after backup.
   Preserve every other entry, empty segment, variable reference, spelling and
   position. Keep the original value type. Avoid `setx` and global resets.
4. Verify the raw result and check a fresh session. If the result differs from
   the reviewed edit, investigate before restoring the verified backup to the
   original scope. Keep backups private.

### 2.2. Starting a new repository

Use this path when creating a new Git repository whose product knowledge will be
governed by CIS from the beginning.

```powershell
New-Item -ItemType Directory C:\work\new-product
Set-Location C:\work\new-product
git init

cis workspace init `
  --root docs\cis `
  --ecosystem new-product-ecosystem `
  --product new-product `
  --dry-run --format agent

cis workspace init `
  --root docs\cis `
  --ecosystem new-product-ecosystem `
  --product new-product `
  --yes

cis docs validate --strict
cis skills validate --strict
cis standards validate --strict
cis graph build --format agent
cis graph validate --strict
cis definition init
cis definition status
```

The dry run shows every planned directory, file, standard, skill, instruction, warning,
collision, and authority record without changing the repository. Review it before passing
`--yes`. Replace the sample ecosystem and product IDs with stable identifiers for the
product being created. One workspace governs one product.

As source projects are added, rerun initialization. CIS will reconcile newly detected
languages, frameworks, roles, and capabilities without silently overwriting reviewed
content.

### 2.3. Onboarding a single existing repository

Use this path for an existing application or library that will own its product and
engineering documentation locally.

```powershell
Set-Location C:\work\orders

cis repo import `
  --workspace C:\work\orders `
  --source C:\work\orders `
  --root docs\cis `
  --participation owned --relationship none `
  --ecosystem commerce --product ordering `
  --dry-run --format agent

cis repo import `
  --workspace C:\work\orders `
  --source C:\work\orders `
  --root docs\cis `
  --participation owned --relationship none `
  --ecosystem commerce --product ordering `
  --yes

cis docs inventory
cis docs validate --strict
cis skills validate --strict
cis standards validate --strict
cis graph build --format agent
cis graph validate --strict
```

Self-import initializes the repository in place and registers that same repository as
the product authority in one reviewed transaction. It classifies repository evidence and
proposes the applicable documentation, standards, references, skills, and instructions.
Deterministically discovered material starts with a truthful review state; discovery is
evidence, not proof that the generated meaning is complete or approved.

If initialization reports an error or collision, do not repeatedly force it. Inspect
the repository with the same documentation root:

```powershell
cis repo doctor --root docs\cis --format agent
```

See the [`cis repo import` manual](docs/manual/cis_repo_import.md) for the self-import
contract and the [`cis repo init` manual](docs/manual/cis_repo_init.md) for underlying
confirmation, ownership, collision, and recoverable-quarantine behavior.

### 2.4. Initializing a multi-repository workspace

Use one documentation repository as the workspace authority when one product spans
several repositories. The workspace records a stable product identity inside its wider
software ecosystem. Product-owned repositories can receive implementation work;
external producer or consumer repositories are bounded read context only.

Initialize the authority repository first:

```powershell
Set-Location C:\work\commerce-docs

cis workspace init --root docs --ecosystem commerce --product ordering --dry-run --format agent
cis workspace init --root docs --ecosystem commerce --product ordering --yes
```

Then import the participant repositories. Import records their locations and initializes
their selected documentation roots; it does not copy, clone, move, or execute their source.

```powershell
cis repo import `
  --workspace C:\work\commerce-docs `
  --source C:\work\orders-api C:\work\orders-web C:\work\orders-infra `
  --root docs\cis `
  --participation owned --relationship none `
  --dry-run --format agent

cis repo import `
  --workspace C:\work\commerce-docs `
  --source C:\work\orders-api C:\work\orders-web C:\work\orders-infra `
  --root docs\cis `
  --participation owned --relationship none `
  --yes

cis repo list --workspace C:\work\commerce-docs
cis graph build --workspace C:\work\commerce-docs --format agent
cis graph validate --workspace C:\work\commerce-docs --strict
```

Import a repository owned by another product with `--participation dependency` and an
explicit `producer`, `consumer`, or `bidirectional` relationship. Its contracts and
components can inform technical intent, but its implementation is governed by its own
product workspace. The authority repository owns this product's business requirements
and technical intent. Draft change and plan preparation grants no execution approval;
governed product work must satisfy its applicable approved-baseline checks.

Continue with the [workspace initialization](docs/manual/cis_workspace_init.md),
[repository import](docs/manual/cis_repo_import.md), and
[business requirements governance](docs/specs/business-requirements-governance-spec.md)
documentation.

### 2.5. Authorizing and organizing an outcome

Prepare a draft [change](docs/manual/cis_change_create.md) and
[plan](docs/manual/cis_plan_build.md) without claiming execution approval. Reuse an
applicable outcome authorization. When it is missing, prepare the complete outcome,
explicit scope, constraints and finite overall time, attempt and storage limits,
then record the actual human decision:

```powershell
cis change authorize CIS-0001 --input outcome-request.json `
  --reviewer "Actual human reviewer" --reason "Authorized outcome and limits"
```

The [authorization reference](docs/manual/cis_change_create.md#authorize-the-outcome-once)
describes the request fields and delegation. Within that delegation, the controller
uses [`cis plan task add|split|update`](docs/manual/cis_plan_build.md#organize-authorized-tasks)
for implementation, supporting tests, documentation and in-scope corrections, and
[`cis agent work allocate`](docs/manual/cis_agent_work.md) to distribute the shared
allowance. Each new or split task needs no separate human approval when the existing
delegation covers it. New tasks, agents and profiles cannot reset spent work or add
another containing allowance.

A newly generated seed still needs concrete observable acceptance and targeted
validation before execution; authorization alone does not resolve its planning
placeholders. Previously accepted legacy contracts remain compatible across ordinary
pause and resume when their scope and authority are unchanged. Required checks and
[lifecycle transitions](docs/manual/cis_plan_task_transition.md) still govern completion.

Ask for a targeted decision when scope, constraints or overall limits exceed existing
authority. Legacy accepted-impact and exact-plan approvals retain their original
boundaries, and product, UI, permission, publication and formal final-acceptance gates
still apply.

Reuse valid results while their material inputs and required settlement references
remain current. Administrative refreshes alone require neither approval nor another
native test run. Use incremental
[`plan`, `status` and `verify`](docs/manual/cis_test_incremental.md) for read-only
inspection; they do not launch native tests. Preserve required evidence and protected
accounting when cleaning generated output. These current-development instructions do
not establish a new published release.

## 3. What CIS generates inside a repository

The exact files vary with repository classification. A typical initialized repository
contains:

```text
<repository>/
├── .cis/
│   ├── repository.yml
│   ├── workspace.yml                 # workspace authority or participant registry, when used
│   ├── starter-manifest.yml
│   ├── .gitignore
│   └── local/                        # caches, protected accounting and retained evidence
│       ├── api/
│       ├── feedback/
│       ├── graph/
│       ├── index-cards/
│       └── runs/
├── .github/
│   ├── instructions/                # repository and classification-specific guidance
│   └── skills/                      # CIS workflow and implementation skills
└── <documentation-root>/            # for example docs/cis
    ├── README.md
    ├── catalog.yml
    ├── architecture/
    │   └── decisions/
    ├── changes/                     # baseline-bound change dossiers
    ├── references/                  # inventories, profiles, dictionaries, and matrices
    ├── specs/                       # product and technical contracts
    ├── standards/                   # normative rules with stable rule IDs
    ├── templates/                   # feature, ADR, standard, and design templates
    └── workflows/                   # shell-free workflow definitions
```

The important boundary is:

- Canonical documentation, configuration, decisions, plans, and acceptance evidence are
  reviewable repository files.
- `.cis/local/` contains rebuildable indexes, graphs and caches alongside protected work
  ledgers, reservations, settlement/recovery records, native results, run transcripts and
  execution receipts. Use supported cleanup; deleting accounting files cannot reset spent
  work. Preserve the references current results require. Retain durable product decisions
  and acceptance records in canonical documentation.
- Generated or discovered documents retain their declared lifecycle and applicable
  review gates; generation alone grants no approval.
- Initialization is idempotent and collision-aware. It preserves divergent human edits
  rather than silently replacing them.

`catalog.yml` gives every governed document a stable identity, type, lifecycle, path,
and authority. Use `cis docs inventory` to inspect the result and
`cis docs validate --strict` to detect missing, malformed, duplicate, or uncatalogued
documentation.

## 4. Cloning and building

### 4.1. Building from source

The CIS source repository requires the .NET SDK `10.0.400` feature band. `global.json`
accepts later `10.0.4xx` patches but does not cross into another feature band or use
preview SDKs. Node.js 22 is required for the Visual Studio Code extension and complete
release build.

```powershell
git clone https://github.com/andrewspiteri/CIS.git change-impact-studio
Set-Location change-impact-studio

$previous = $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH
try {
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
    dotnet --version
    dotnet restore ChangeImpactStudio.slnx
    dotnet build ChangeImpactStudio.slnx --no-restore
    dotnet test ChangeImpactStudio.slnx --no-build --no-restore
    dotnet run --project src\Cis.Host -- --help
    dotnet run --project src\Cis.Host -- host modules
} finally {
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = $previous
}
```

During development, run the built executable directly. For example, on Windows
use `.\src\Cis.Host\bin\Debug\net10.0\cis.exe repo doctor --repo C:\work\orders --root docs\cis`.
On Linux use `./src/Cis.Host/bin/Debug/net10.0/cis`. When using `dotnet run`,
keep the SDK setting scoped to the invoking session as shown above.

To build the complete release bundle, run `.\tools\build-release.ps1`. For a
private installation, use the guarded installation example in section 2.1
with `artifacts\release` as the local package source and the version from
`Version.props`.

The release script builds and tests the solution, validates the editor client, creates
the .NET tool and VS Code packages and both standalone archives, smoke-tests the
packaged CLI, archives tracked source, and writes SHA-256 checksums beneath
`artifacts/release`.

To build just the standalone archives with the pinned .NET SDK and PowerShell 7.4 or
later:

```powershell
./tools/build-standalone.ps1
# Or build one target:
./tools/build-standalone.ps1 -Runtime linux-x64
```

The archives and their `SHA256SUMS` are written to `artifacts/standalone`. Publishing
can cross-compile both targets; execution is smoke-tested only when the target
matches the build host. CI and release workflows build and smoke-test each target
on its own operating system and retain a separate artifact for each. The smoke test
runs a copied executable outside the checkout with .NET installation lookup disabled,
then checks built-in modules, embedded repository starters, SQLite graph creation,
and compiler binding of a .NET runtime method.

### 4.2. Source repository structure

```text
src/
├── Cis.Abstractions/                 public module contracts
├── Cis.Host/                         executable composition root
├── Cis.Modules.*/                    product capability modules
└── Cis.Providers.Tracker.*/          separately loaded tracker transports
tests/                                focused module and cross-module verification
docs/specs/                           canonical product and technical contracts
docs/standards/                       normative engineering expectations
docs/references/                      inventories, profiles, and conformance evidence
docs/manual/                          command reference
docs/articles/                        explanatory articles and editorial navigation
docs/changes/                         governed change dossiers
docs/architecture/                    durable architecture decisions
vscode-extension/                     thin client over the CLI and Markdown
tools/                                build, validation, packaging, and release scripts
.cis/                                 CIS repository configuration and local-state routing
```

`Cis.Host` is the only composition root. Public contracts live in `Cis.Abstractions`,
and each module owns one top-level `cis <module>` command. The Visual Studio Code
extension remains a thin client and contains no product-domain authority.

The current component responsibilities are documented in the
[module catalogue](docs/specs/module-catalog-spec.md).

## 5. Additional notes

### Documentation and articles

Use these entry points rather than browsing every Markdown file:

| Need | Start here |
|---|---|
| Product purpose and boundaries | [Product intent](docs/specs/product-intent-spec.md) and [system context](docs/specs/system-context-spec.md) |
| Architecture and implementation principles | [Technical intent](docs/specs/technical-intent-spec.md) and [overall solution-design governance](docs/specs/overall-solution-design-governance-spec.md) |
| Product-wide UI look, feel, shell, reuse, responsiveness, and accessibility | [High-level UI direction governance](docs/specs/high-level-ui-direction-governance-spec.md) |
| Eight-page product-definition journey and consolidated activation | [High-level product-definition wizard](docs/specs/high-level-product-definition-wizard-spec.md) |
| Feature intake, definition, design, delivery review, and implementation reconciliation | [`cis brd feature intake`](docs/manual/cis_brd_feature_intake.md) and [feature-wizard status](docs/manual/cis_brd_feature_wizard_status.md) |
| Command syntax and behavior | [Command manual](docs/manual/README.md) |
| Authorize an outcome and organize its tasks | [Outcome authorization](docs/manual/cis_change_create.md#authorize-the-outcome-once), [planning](docs/manual/cis_plan_build.md) and [shared work accounting](docs/manual/cis_agent_work.md) |
| Inspect or reuse retained native results | [Incremental testing](docs/manual/cis_test_incremental.md) |
| Normative engineering rules | [`docs/standards/`](docs/standards/) and the [conformance matrix](docs/references/standards-conformance-matrix.md) |
| Current inventories and profiles | [References index](docs/references/README.md) |
| Product completion state | [Implementation roadmap](docs/specs/implementation-roadmap.md) |
| Governance and CIS articles | [Articles index](docs/articles/README.md) |

The articles index lists all 78 publication-ready articles by topic and reading order.
Find a specific article from the repository with:

```powershell
git ls-files "docs/articles/*.md"
rg -n -i "governance|impact|verification" docs\articles
cis docs inventory
cis graph find --kind document --text "governance"
```

Articles explain CIS but do not override canonical specifications, standards,
decisions, references, manuals, or implemented behavior.

### Starting a governed change

Once repository context and required intent are current, choose the entry point that
matches the work.

For a product feature described by a prepared BRD, begin with
[`cis brd feature intake`](docs/manual/cis_brd_feature_intake.md). Review the eight feature
pages, reconcile proposed delivery stories with existing owned implementation, and record
the final feature-definition review. This records review of the proposed definition; it
does not create or approve the feature specification, approve the product backlog,
authorize implementation, or approve a release. Use the applicable feature adoption,
planning and execution gates; draft preparation alone grants none of that authority.

For a bounded engineering change that does not start from a feature BRD, create a dossier
directly:

```powershell
cis graph find --text "concept or component"
cis graph related --id <node-id> --depth 2

cis change create `
  --title "Observable change outcome" `
  --outcome "Result a reviewer can verify" `
  --root <node-id>#<kind>

cis impact analyse CIS-0001
cis impact findings CIS-0001
cis impact completeness CIS-0001
cis plan build CIS-0001
cis plan validate CIS-0001
```

These commands prepare reviewable context and a draft plan; they grant no execution
authority. Continue with [outcome authorization and task organization](#25-authorizing-and-organizing-an-outcome).
The retained accepted-impact route instead requires human disposition and its existing
exact-plan approval. Executors produce candidate changes; CIS compares independently
observed Git and validation evidence with the authorized scope.

See [Change impact and bounded planning](docs/specs/change-impact-and-planning-spec.md)
for the complete lifecycle.

### Useful diagnostics

```powershell
cis host modules --format agent
cis repo doctor --format agent
cis docs validate --strict
cis skills audit --format agent
cis standards conformance --gaps-only
cis graph validate --strict
cis ai status
cis feedback summary --since 7d
cis feedback opportunities --format agent
```

Structured commands support human, JSON, and agent-oriented output where applicable.
Standard output remains parseable and diagnostics are written to standard error.

Provider-neutral direct execution is explicit and foreground-only:

```powershell
cis agent providers --format agent
cis agent provider diagnose codex --format agent
cis agent run CIS-0002 WORK-090 --provider codex --transport app-server `
  --mode implement --permission workspace-write --actor "Andrew Spiteri"
```

Workspace-write runs use isolated Git worktrees by default. Provider credentials remain
provider-native. Codex permission escalation is limited by its declared ceiling; Claude uses native
permission rules. Optional `--allow-command` entries preauthorize reviewed literal commands for one
Claude implementation attempt. They do not create a shell or filesystem sandbox. See
[agent run](docs/manual/cis_agent_run.md) for native permissions, denied-command results and
[resume](docs/manual/cis_agent_resume.md) for fresh authorization. Events are retained under
`.cis/local/agents/runs/`; importing results does not approve or complete work.

### Versioning, releases, and validation

The authoritative product version is declared in [`Version.props`](Version.props) and
must match [`vscode-extension/package.json`](vscode-extension/package.json). NuGet
dependency versions are pinned in
[`Directory.Packages.props`](Directory.Packages.props). The release policy is defined
in [Versioning and release](docs/standards/versioning-and-release.md).

The [delivery and assurance specification](docs/specs/delivery-and-assurance-spec.md)
defines proportionate focused and wider validation. Repository-specific agent guidance
is in [`AGENTS.md`](AGENTS.md).

Change Impact Studio is licensed under the [MIT License](LICENSE.md).
