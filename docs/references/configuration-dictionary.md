---
title: "Configuration Dictionary"
type: reference
status: Active
owner: Repository maintainer
review_cadence: on change
cis:
  stable_id: change-impact-studio:reference:configuration-dictionary
---

# Configuration Dictionary

Governed by `change-impact-studio:spec:configuration-dictionary`. These settings define
the repository-local CIS documentation boundary, runtime settings and example/tool configuration.
Environment variables use `environment:` locators; Stryker settings use their JSON source path.
A connection string may contain credentials and must not be copied into reports or transcripts.

## SDK child environment

CIS supplies `DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=0` to child processes after
applying allowed overrides. This disables global tool registration during SDK
first use, including runs with a new `DOTNET_CLI_HOME`. A conflicting explicit
override stops the launch. The setting does not change the user or machine
environment. See `src/Cis.Abstractions/CisChildEnvironment.cs` and the
[installation guide](../../README.md#check-path-without-changing-it).

## Current configuration observations

<!-- cis:documentation-maintenance:v1 sha256=c9479f677b04f9bb40f365ad3fc58e5368118b3d5a1e89bea4daed8d8d28314e -->

## Observed implementation

Repository `change-impact-studio`. Semantic basis `5575dc09a475a11a4e8638b46ed1ed883cbbfdc4f185d3ad2293159ba167ddaf`.

| ID | Name | Status | Evidence |
| --- | --- | --- | --- |
| CIS_AI_API_KEY | CIS_AI_API_KEY | Draft | src/Cis.Modules.Ai/OpenAiCompatibleProvider.cs |
| CIS_AI_ENDPOINT | CIS_AI_ENDPOINT | Draft | src/Cis.Modules.Ai/OpenAiCompatibleProvider.cs |
| CIS_AI_MODEL | CIS_AI_MODEL | Draft | src/Cis.Modules.Ai/OpenAiCompatibleProvider.cs |
| CIS_ASSURANCE_TECHNIQUE | CIS_ASSURANCE_TECHNIQUE | Draft | src/Cis.Modules.Testing/TestingService.cs |
| CIS_ASSURER | CIS_ASSURER | Draft | src/Cis.Modules.Testing/TestingService.cs |
| CIS_CLAUDE_EXECUTABLE | CIS_CLAUDE_EXECUTABLE | Draft | src/Cis.Providers.Agent.Claude/ClaudeAgentProvider.cs |
| CIS_CODEX_EXECUTABLE | CIS_CODEX_EXECUTABLE | Draft | src/Cis.Providers.Agent.Codex/CodexAgentProvider.cs |
| CIS_IMPLEMENTER | CIS_IMPLEMENTER | Draft | src/Cis.Modules.Testing/TestingService.cs |
| CIS_PERF_TRACE | CIS_PERF_TRACE | Draft | src/Cis.Abstractions/CisPerformanceTrace.cs |
| CIS_PROFILE_OUTPUT | CIS_PROFILE_OUTPUT | Draft | tools/function-profiler/Runtime/Probe.cs |
| CIS_SHARP_NODE_MODULES | CIS_SHARP_NODE_MODULES | Draft | src/Cis.Modules.Design/DesignProcessRunner.cs |
| CIS_WORK_PARENT_EXECUTION | CIS_WORK_PARENT_EXECUTION | Draft | tools/Cis.IncrementalValidation.Tool/Program.cs |
| CODEX_HOME | CODEX_HOME | Draft | src/Cis.Providers.Agent.Codex/CodexTextGenerationProvider.cs |
| EXAMPLE_DATABASE_CONNECTION | EXAMPLE_DATABASE_CONNECTION | Draft | examples/dotnet-engineering/src/Example.Cli/ReadingCommand.cs |
| GITHUB_REPOSITORY | GITHUB_REPOSITORY | Draft | src/Cis.Modules.Ci/CiService.cs |
| LOCALAPPDATA | LOCALAPPDATA | Draft | src/Cis.Providers.Agent.Codex/CodexAgentProvider.cs |
| NODE_PATH | NODE_PATH | Draft | src/Cis.Modules.Design/DesignProcessRunner.cs |
| NUGET_PACKAGES | NUGET_PACKAGES | Draft | tools/Cis.MSTestAdapterCompat/Tool/Program.cs |
| OLLAMA_HOST | OLLAMA_HOST | Draft | src/Cis.Modules.Ai/OllamaAiProvider.cs |
| PATH | PATH | Draft | src/Cis.Modules.Agent/AgentService.cs |
| PATHEXT | PATHEXT | Draft | src/Cis.Modules.Agent/AgentService.cs |
| PSModulePath | PSModulePath | Draft | src/Cis.Modules.Testing/IncrementalTestService.Environment.cs |
| Path | Path | Draft | src/Cis.Modules.Host/HostEnvironment.cs |
| USERPROFILE | USERPROFILE | Draft | src/Cis.Providers.Agent.Claude/ClaudeAgentProvider.cs |
| additional-timeout | additional-timeout | Draft | src/Cis.Modules.Testing/IncrementalTestService.cs |
| mutate | mutate | Draft | src/Cis.Modules.Testing/IncrementalTestService.cs |
| stryker-config | stryker-config | Draft | examples/dotnet-engineering/stryker-config.json |
| stryker-config:additional-timeout | stryker-config:additional-timeout | Draft | src/Cis.Abstractions/stryker-config.json |
| stryker-config:break-on-initial-test-failure | stryker-config:break-on-initial-test-failure | Draft | src/Cis.Abstractions/stryker-config.json |
| stryker-config:concurrency | stryker-config:concurrency | Draft | examples/dotnet-engineering/stryker-config.json |
| stryker-config:configuration | stryker-config:configuration | Draft | src/Cis.Abstractions/stryker-config.json |
| stryker-config:coverage-analysis | stryker-config:coverage-analysis | Draft | examples/dotnet-engineering/stryker-config.json |
| stryker-config:mutate | stryker-config:mutate | Draft | examples/dotnet-engineering/stryker-config.json |
| stryker-config:mutation-level | stryker-config:mutation-level | Draft | src/Cis.Abstractions/stryker-config.json |
| stryker-config:project | stryker-config:project | Draft | examples/dotnet-engineering/stryker-config.json |
| stryker-config:report-file-name | stryker-config:report-file-name | Draft | src/Cis.Abstractions/stryker-config.json |
| stryker-config:reporters | stryker-config:reporters | Draft | examples/dotnet-engineering/stryker-config.json |
| stryker-config:solution | stryker-config:solution | Draft | examples/dotnet-engineering/stryker-config.json |
| stryker-config:target-framework | stryker-config:target-framework | Draft | src/Cis.Abstractions/stryker-config.json |
| stryker-config:test-projects | stryker-config:test-projects | Draft | examples/dotnet-engineering/stryker-config.json |
| stryker-config:test-runner | stryker-config:test-runner | Draft | examples/dotnet-engineering/stryker-config.json |
| stryker-config:thresholds | stryker-config:thresholds | Draft | examples/dotnet-engineering/stryker-config.json |
| stryker-config:thresholds:break | stryker-config:thresholds:break | Draft | examples/dotnet-engineering/stryker-config.json |
| stryker-config:thresholds:high | stryker-config:thresholds:high | Draft | examples/dotnet-engineering/stryker-config.json |
| stryker-config:thresholds:low | stryker-config:thresholds:low | Draft | examples/dotnet-engineering/stryker-config.json |
| test-case-filter | test-case-filter | Draft | src/Cis.Modules.Testing/IncrementalTestService.cs |

<!-- cis:documentation-maintenance:end -->

## Maintainer guidance and historical inventory

The retained rows describe the allowed values, ownership and refresh behavior
recorded when the settings were reviewed. See the observations above for the
current source inventory.

| Name | Path | Allowed values | Refresh class | Owner | Sensitive | Description | Status | Evidence |
|---|---|---|---|---|---|---|---|---|
| `schema_version` | `.cis/repository.yml#schema_version` | Positive supported integer | repository initialization | Repository maintainer | no | Selects the CIS repository configuration schema. | Active | `.cis/repository.yml` |
| `documentation_root` | `.cis/repository.yml#documentation_root` | Repository-relative directory | repository initialization | Repository maintainer | no | Locates canonical Markdown and its catalog. | Active | `.cis/repository.yml` |
| `CIS_AI_API_KEY` | `environment:CIS_AI_API_KEY` | Runtime-configured value | process start | Repository maintainer | yes | Discovered runtime configuration identity. | Active | `src/Cis.Modules.Ai/OpenAiCompatibleProvider.cs:39` |
| `CIS_AI_ENDPOINT` | `environment:CIS_AI_ENDPOINT` | Runtime-configured value | process start | Repository maintainer | no | Discovered runtime configuration identity. | Active | `src/Cis.Modules.Ai/OpenAiCompatibleProvider.cs:14` |
| `CIS_AI_MODEL` | `environment:CIS_AI_MODEL` | Runtime-configured value | process start | Repository maintainer | no | Discovered runtime configuration identity. | Active | `src/Cis.Modules.Ai/OpenAiCompatibleProvider.cs:15` |
| `CIS_ASSURANCE_TECHNIQUE` | `environment:CIS_ASSURANCE_TECHNIQUE` | Runtime-configured value | process start | Repository maintainer | no | Discovered runtime configuration identity. | Active | `src/Cis.Modules.Testing/TestingService.cs:184` |
| `CIS_ASSURER` | `environment:CIS_ASSURER` | Runtime-configured value | process start | Repository maintainer | no | Discovered runtime configuration identity. | Active | `src/Cis.Modules.Testing/TestingService.cs:183` |
| `CIS_IMPLEMENTER` | `environment:CIS_IMPLEMENTER` | Runtime-configured value | process start | Repository maintainer | no | Discovered runtime configuration identity. | Active | `src/Cis.Modules.Testing/TestingService.cs:182` |
| `CIS_SHARP_NODE_MODULES` | `environment:CIS_SHARP_NODE_MODULES` | Runtime-configured value | process start | Repository maintainer | no | Discovered runtime configuration identity. | Active | `src/Cis.Modules.Design/DesignProcessRunner.cs:46` |
| `GITHUB_REPOSITORY` | `environment:GITHUB_REPOSITORY` | Runtime-configured value | process start | Repository maintainer | no | Discovered runtime configuration identity. | Active | `src/Cis.Modules.Ci/CiService.cs:151` |
| `NODE_PATH` | `environment:NODE_PATH` | Runtime-configured value | process start | Repository maintainer | no | Discovered runtime configuration identity. | Active | `src/Cis.Modules.Design/DesignProcessRunner.cs:73` |
| `OLLAMA_HOST` | `environment:OLLAMA_HOST` | Runtime-configured value | process start | Repository maintainer | no | Discovered runtime configuration identity. | Active | `src/Cis.Modules.Ai/OllamaAiProvider.cs:124` |
| `PATH` | `environment:PATH` | Runtime-configured value | process start | Repository maintainer | no | Discovered runtime configuration identity. | Active | `src/Cis.Modules.Agent/AgentService.cs:561` |
| `PATHEXT` | `environment:PATHEXT` | Runtime-configured value | process start | Repository maintainer | no | Discovered runtime configuration identity. | Active | `src/Cis.Modules.Agent/AgentService.cs:559` |
| `stryker-config` | `src/Cis.Abstractions/stryker-config.json#stryker-config` | See JSON source | test invocation | Repository maintainer | no | Native Stryker JSON configuration; not an environment variable. | Active | `src/Cis.Abstractions/stryker-config.json` |
| `stryker-config:additional-timeout` | `src/Cis.Abstractions/stryker-config.json#stryker-config.additional-timeout` | See JSON source | test invocation | Repository maintainer | no | Native Stryker JSON configuration; not an environment variable. | Active | `src/Cis.Abstractions/stryker-config.json` |
| `stryker-config:concurrency` | `src/Cis.Abstractions/stryker-config.json#stryker-config.concurrency` | See JSON source | test invocation | Repository maintainer | no | Native Stryker JSON configuration; not an environment variable. | Active | `src/Cis.Abstractions/stryker-config.json` |
| `stryker-config:configuration` | `src/Cis.Abstractions/stryker-config.json#stryker-config.configuration` | See JSON source | test invocation | Repository maintainer | no | Native Stryker JSON configuration; not an environment variable. | Active | `src/Cis.Abstractions/stryker-config.json` |
| `stryker-config:coverage-analysis` | `src/Cis.Abstractions/stryker-config.json#stryker-config.coverage-analysis` | See JSON source | test invocation | Repository maintainer | no | Native Stryker JSON configuration; not an environment variable. | Active | `src/Cis.Abstractions/stryker-config.json` |
| `stryker-config:mutate` | `src/Cis.Abstractions/stryker-config.json#stryker-config.mutate` | See JSON source | test invocation | Repository maintainer | no | Native Stryker JSON configuration; not an environment variable. | Active | `src/Cis.Abstractions/stryker-config.json` |
| `stryker-config:mutation-level` | `src/Cis.Abstractions/stryker-config.json#stryker-config.mutation-level` | See JSON source | test invocation | Repository maintainer | no | Native Stryker JSON configuration; not an environment variable. | Active | `src/Cis.Abstractions/stryker-config.json` |
| `stryker-config:report-file-name` | `src/Cis.Abstractions/stryker-config.json#stryker-config.report-file-name` | See JSON source | test invocation | Repository maintainer | no | Native Stryker JSON configuration; not an environment variable. | Active | `src/Cis.Abstractions/stryker-config.json` |
| `stryker-config:reporters` | `src/Cis.Abstractions/stryker-config.json#stryker-config.reporters` | See JSON source | test invocation | Repository maintainer | no | Native Stryker JSON configuration; not an environment variable. | Active | `src/Cis.Abstractions/stryker-config.json` |
| `stryker-config:target-framework` | `src/Cis.Abstractions/stryker-config.json#stryker-config.target-framework` | See JSON source | test invocation | Repository maintainer | no | Native Stryker JSON configuration; not an environment variable. | Active | `src/Cis.Abstractions/stryker-config.json` |
| `stryker-config:test-projects` | `src/Cis.Abstractions/stryker-config.json#stryker-config.test-projects` | See JSON source | test invocation | Repository maintainer | no | Native Stryker JSON configuration; not an environment variable. | Active | `src/Cis.Abstractions/stryker-config.json` |
| `stryker-config:test-runner` | `src/Cis.Abstractions/stryker-config.json#stryker-config.test-runner` | See JSON source | test invocation | Repository maintainer | no | Native Stryker JSON configuration; not an environment variable. | Active | `src/Cis.Abstractions/stryker-config.json` |
| `stryker-config:thresholds` | `src/Cis.Abstractions/stryker-config.json#stryker-config.thresholds` | See JSON source | test invocation | Repository maintainer | no | Native Stryker JSON configuration; not an environment variable. | Active | `src/Cis.Abstractions/stryker-config.json` |
| `stryker-config:thresholds:break` | `src/Cis.Abstractions/stryker-config.json#stryker-config.thresholds.break` | See JSON source | test invocation | Repository maintainer | no | Native Stryker JSON configuration; not an environment variable. | Active | `src/Cis.Abstractions/stryker-config.json` |
| `stryker-config:thresholds:high` | `src/Cis.Abstractions/stryker-config.json#stryker-config.thresholds.high` | See JSON source | test invocation | Repository maintainer | no | Native Stryker JSON configuration; not an environment variable. | Active | `src/Cis.Abstractions/stryker-config.json` |
| `stryker-config:thresholds:low` | `src/Cis.Abstractions/stryker-config.json#stryker-config.thresholds.low` | See JSON source | test invocation | Repository maintainer | no | Native Stryker JSON configuration; not an environment variable. | Active | `src/Cis.Abstractions/stryker-config.json` |
| `CIS_CLAUDE_EXECUTABLE` | `environment:CIS_CLAUDE_EXECUTABLE` | Executable path or command | process start | Repository maintainer | no | Overrides Claude CLI discovery; absent values use native discovery. | Active | `src/Cis.Providers.Agent.Claude/ClaudeAgentProvider.cs:20` |
| `CIS_CODEX_EXECUTABLE` | `environment:CIS_CODEX_EXECUTABLE` | Executable path or command | process start | Repository maintainer | no | Overrides Codex CLI discovery; absent values use native discovery. | Active | `src/Cis.Providers.Agent.Codex/CodexAgentProvider.cs:17` |
| `CIS_PERF_TRACE` | `environment:CIS_PERF_TRACE` | `1` enables; otherwise disabled | process start | Repository maintainer | no | Emits local phase timings to standard error without repository content. | Active | `src/Cis.Abstractions/CisPerformanceTrace.cs:18` |
| `CIS_PROFILE_OUTPUT` | `environment:CIS_PROFILE_OUTPUT` | Output file path; unset disables recording | process start | Repository maintainer | no | Used by the opt-in function profiler runtime; normal CIS builds have no profiler dependency. | Active | `tools/function-profiler/Runtime/Probe.cs:12` |
| `CODEX_HOME` | `environment:CODEX_HOME` | Codex directory path | process start | Repository maintainer | no | Locates the public model catalogue for the Codex text-generation provider; defaults to the user profile .codex directory. | Active | `src/Cis.Providers.Agent.Codex/CodexTextGenerationProvider.cs:18` |
| `EXAMPLE_DATABASE_CONNECTION` | `environment:EXAMPLE_DATABASE_CONNECTION` | Npgsql connection string for an isolated example database | process start | Repository maintainer | yes | Required by the synthetic reading CLI; may include credentials. Example-only, not CIS product configuration. | Active | `examples/dotnet-engineering/src/Example.Cli/ReadingCommand.cs:24` |
| `LOCALAPPDATA` | `environment:LOCALAPPDATA` | Windows local application-data directory | process start | Repository maintainer | no | Ambient Windows input to Codex executable discovery. | Active | `src/Cis.Providers.Agent.Codex/CodexAgentProvider.cs:19` |
| `stryker-config:project` | `examples/dotnet-engineering/stryker-config.json#stryker-config.project` | See JSON source | test invocation | Repository maintainer | no | Native Stryker JSON configuration; not an environment variable. | Active | `examples/dotnet-engineering/stryker-config.json` |
| `stryker-config:solution` | `examples/dotnet-engineering/stryker-config.json#stryker-config.solution` | See JSON source | test invocation | Repository maintainer | no | Native Stryker JSON configuration; not an environment variable. | Active | `examples/dotnet-engineering/stryker-config.json` |
| `USERPROFILE` | `environment:USERPROFILE` | Windows user-profile directory | process start | Repository maintainer | no | Ambient Windows input to Claude executable discovery. | Active | `src/Cis.Providers.Agent.Claude/ClaudeAgentProvider.cs:22` |
| `additional-timeout` | `.cis/local/testing/incremental/{profile-id}/work/{run-id}/stryker-config.json#stryker-config.additional-timeout` | Milliseconds supplied by `RerunAdditionalTimeoutMilliseconds`, when set | native mutation invocation | unknown (review required) | unknown (review required) | Overrides the generated native Stryker JSON timeout when the profile supplies a rerun timeout; otherwise the template value is retained. Not an environment variable. | Draft | `src/Cis.Modules.Testing/IncrementalTestService.cs:193`; `src/Cis.Modules.Testing/IncrementalTestService.Profile.cs:107`; `src/Cis.Modules.Testing/IncrementalTestService.Storage.cs:35` |
| `mutate` | `.cis/local/testing/incremental/{profile-id}/work/{run-id}/stryker-config.json#stryker-config.mutate` | JSON array containing the selected source path relative to the native working directory | native mutation invocation | unknown (review required) | unknown (review required) | Sets the generated native Stryker JSON mutation scope for the selected batch. Not an environment variable. | Draft | `src/Cis.Modules.Testing/IncrementalTestService.cs:191`; `src/Cis.Modules.Testing/IncrementalTestService.Profile.cs:107`; `src/Cis.Modules.Testing/IncrementalTestService.Storage.cs:35` |
| `test-case-filter` | `.cis/local/testing/incremental/{profile-id}/work/{run-id}/stryker-config.json#stryker-config.test-case-filter` | Selected batch test-filter string | native mutation invocation | unknown (review required) | unknown (review required) | Sets the generated native Stryker JSON test selection from `batch.TestFilter`. Not an environment variable. | Draft | `src/Cis.Modules.Testing/IncrementalTestService.cs:192`; `src/Cis.Modules.Testing/IncrementalTestService.Profile.cs:107`; `src/Cis.Modules.Testing/IncrementalTestService.Storage.cs:35` |
| `NUGET_PACKAGES` | `environment:NUGET_PACKAGES` | Configured package-cache directory path or unset | adapter tool invocation | unknown (review required) | unknown (review required) | Read-only output-location guard: the adapter compatibility tool rejects overlay output beneath the configured NuGet cache. | Draft | `tools/Cis.MSTestAdapterCompat/Tool/Program.cs:164` |
| `stryker-config:break-on-initial-test-failure` | `src/Cis.Abstractions/stryker-config.json#stryker-config.break-on-initial-test-failure` | JSON boolean; checked-in value is `true` | test invocation | unknown (review required) | unknown (review required) | Checked-in native Stryker JSON setting for stopping after an initial test failure. Not an environment variable or an inferred global default. | Draft | `src/Cis.Abstractions/stryker-config.json:17` |
