---
title: "Command Dictionary"
type: reference
status: Draft
owner: Repository maintainer
review_cadence: on change
cis:
  stable_id: change-impact-studio:reference:command-dictionary
---

# Command Dictionary

Governed by `change-impact-studio:spec:command-dictionary`. CIS seeded rows from deterministic repository evidence; the synthetic example command is identified separately. Review them before changing this document to Active.

## Host environment check

Run `cis host environment` to inspect the effective PATH. The Windows report
also checks the user and machine registry values. The `combined` scope estimates
their expanded machine-then-user length with a separator as needed. Its
`rawLength` is null because there is no single stored value. A shorter process
copy prompts review. An unreadable input makes the estimate unavailable.
Choose `--format json` for
structured output or `--format agent` for one line per scope. The default is
human-readable. An unavailable scope indicates a read problem. The command
reports counts and launch limits without exposing directory names or making
repairs. Its implementation is in `src/Cis.Modules.Host/HostEnvironment.cs`.

## Current command observations

<!-- cis:documentation-maintenance:v1 sha256=5152b2f8b3e2f270c601a6d29d56bae322a127320eda502700b459b31fb592bd -->

## Observed implementation

Repository `change-impact-studio`. Semantic basis `32fcc164d3f4770b4aceddd90aa9e8f41e8aaa7ed1157fe73cf607002c85da54`.

| ID | Name | Status | Evidence |
| --- | --- | --- | --- |
| ReadingCommand | ReadingCommand | Draft | examples/dotnet-engineering/src/Example.Cli/ReadingCommand.cs |
| RepositoryExampleCommand | RepositoryExampleCommand | Draft | src/Cis.Modules.Repository/RepositoryExampleCommand.cs |

<!-- cis:documentation-maintenance:end -->

## Historical discovery inventory

The original discovery rows below include example commands and test fixtures.
Use the command help for current invocation details.

| Command ID | Command name | Module | Actor / trigger | API / screen / source | Preconditions | Result | Emits events | Permissions / auth | Status | Evidence |
|---|---|---|---|---|---|---|---|---|---|---|
| CMD-CIS-MODULES-REFERENCES-TESTS-CACHED-COMMAND | CachedCommand | cis-modules-references-tests | unknown | tests/Cis.Modules.References.Tests/ReferenceGovernanceTests.cs | unknown | unknown | unknown | unknown | Draft | tests/Cis.Modules.References.Tests/ReferenceGovernanceTests.cs |
| CMD-CIS-MODULES-REFERENCES-TESTS-CREATE-LIST-COMMAND | CreateListCommand | cis-modules-references-tests | unknown | tests/Cis.Modules.References.Tests/ReferenceGovernanceTests.cs | unknown | unknown | unknown | unknown | Draft | tests/Cis.Modules.References.Tests/ReferenceGovernanceTests.cs |
| CMD-CIS-MODULES-REFERENCES-TESTS-GENERATED-COMMAND | GeneratedCommand | cis-modules-references-tests | unknown | tests/Cis.Modules.References.Tests/ReferenceGovernanceTests.cs | unknown | unknown | unknown | unknown | Draft | tests/Cis.Modules.References.Tests/ReferenceGovernanceTests.cs |
| CMD-CIS-MODULES-REFERENCES-TESTS-REAL-COMMAND | RealCommand | cis-modules-references-tests | unknown | tests/Cis.Modules.References.Tests/ReferenceGovernanceTests.cs | unknown | unknown | unknown | unknown | Draft | tests/Cis.Modules.References.Tests/ReferenceGovernanceTests.cs |
| CMD-CIS-MODULES-REFERENCES-TESTS-TEST-ONLY-COMMAND | TestOnlyCommand | cis-modules-references-tests | unknown | tests/Cis.Modules.References.Tests/ReferenceGovernanceTests.cs | unknown | unknown | unknown | unknown | Draft | tests/Cis.Modules.References.Tests/ReferenceGovernanceTests.cs |
| CMD-CIS-MODULES-REPOSITORY-REPOSITORY-EXAMPLE-COMMAND | RepositoryExampleCommand | cis-modules-repository | unknown | src/Cis.Modules.Repository/RepositoryExampleCommand.cs | unknown | unknown | unknown | unknown | Draft | src/Cis.Modules.Repository/RepositoryExampleCommand.cs |
| CMD-CIS-MODULES-REPOSITORY-TESTS-CREATE-ORDER-COMMAND | CreateOrderCommand | cis-modules-repository-tests | unknown | tests/Cis.Modules.Repository.Tests/RepositoryInitializerTests.cs | unknown | unknown | unknown | unknown | Draft | tests/Cis.Modules.Repository.Tests/RepositoryInitializerTests.cs |
| CMD-EXAMPLE-CLI-READING-COMMAND | ReadingCommand | example-cli (bundled synthetic example) | CLI caller invokes `apply --input <file>` | examples/dotnet-engineering/src/Example.Cli/ReadingCommand.cs | Valid bounded input and EXAMPLE_DATABASE_CONNECTION for an isolated PostgreSQL database | Idempotent stored readings and versioned JSON summary; nonzero exit on failure | No domain events declared | Database permissions from the supplied connection; not a CIS authorization boundary | Draft | examples/dotnet-engineering/src/Example.Cli/ReadingCommand.cs |
