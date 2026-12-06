---
title: "Package Catalogue"
type: reference
status: Draft
owner: Repository maintainer
review_cadence: on change
cis:
  stable_id: change-impact-studio:reference:package-catalogue
---

# Package Catalogue

Governed by `change-impact-studio:spec:package-catalogue`. CIS seeded rows from deterministic repository evidence, including the native example harness dependencies. Review them before changing this document to Active. Additions on 9 October 2026 retain Draft status: discovered project/package identities do not approve ownership boundaries or dependency policy.

<!-- cis:documentation-maintenance:v1 sha256=f308fd859dc7ddeedf562cbb75170e6bc991c766fdc0b5568b1899c4db652d31 -->

## Observed implementation

Repository `change-impact-studio`. Semantic basis `2381f75975feef1bf6382461ae0ff11739d4e99b096acb0c55cd93b42263e0ee`.

| Package | Component | Purpose | Version policy | Dependency class | Status | Evidence |
| --- | --- | --- | --- | --- | --- | --- |
| @playwright/test | cis-playwright-browser-smoke | Declared package dependency | 1.62.1 | devDependencies | Draft | tests/fixtures/PlaywrightBrowserSmoke/package.json |
| BenchmarkDotNet | example-performance | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/performance/Example.Performance.csproj:5 |
| MSTest.TestAdapter | tests | Adapter for the synthetic MSTest fixture | 4.5.1 | package-reference | Draft | tests/fixtures/MSTestAdapterCompat/Tests/Tests.csproj:6 |
| MSTest.TestFramework | tests | Test framework for the synthetic MSTest fixture | 4.5.1 | package-reference | Draft | tests/fixtures/MSTestAdapterCompat/Tests/Tests.csproj:5 |
| Microsoft.AspNetCore.Authentication.JwtBearer | example-web | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/src/Example.Web/Example.Web.csproj:5 |
| Microsoft.AspNetCore.OpenApi | example-web | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/src/Example.Web/Example.Web.csproj:6 |
| Microsoft.CodeAnalysis.CSharp | cis-modules-api | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Api/Cis.Modules.Api.csproj:9 |
| Microsoft.CodeAnalysis.CSharp | cis-modules-graph | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Graph/Cis.Modules.Graph.csproj |
| Microsoft.CodeAnalysis.CSharp | cis-modules-references | Declared package dependency | See dependency manifest | PackageReference | Draft | src/Cis.Modules.References/Cis.Modules.References.csproj |
| Microsoft.Data.Sqlite | cis-modules-graph | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Graph/Cis.Modules.Graph.csproj:13 |
| Microsoft.Extensions.DependencyInjection.Abstractions | cis-abstractions | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Abstractions/Cis.Abstractions.csproj |
| Microsoft.Extensions.DependencyInjection | cis-host | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Host/Cis.Host.csproj |
| Microsoft.Extensions.DependencyInjection | cis-modules-frontend-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Frontend.Tests/Cis.Modules.Frontend.Tests.csproj:7 |
| Microsoft.Extensions.Logging.Abstractions | example-core | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/src/Example.Core/Example.Core.csproj:2 |
| Microsoft.NET.Test.Sdk | cis-abstractions-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Abstractions.Tests/Cis.Abstractions.Tests.csproj:11 |
| Microsoft.NET.Test.Sdk | cis-host-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Host.Tests/Cis.Host.Tests.csproj |
| Microsoft.NET.Test.Sdk | cis-modules-agent-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Agent.Tests/Cis.Modules.Agent.Tests.csproj:10 |
| Microsoft.NET.Test.Sdk | cis-modules-api-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Api.Tests/Cis.Modules.Api.Tests.csproj:9 |
| Microsoft.NET.Test.Sdk | cis-modules-artifacts-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Artifacts.Tests/Cis.Modules.Artifacts.Tests.csproj:7 |
| Microsoft.NET.Test.Sdk | cis-modules-brd-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Brd.Tests/Cis.Modules.Brd.Tests.csproj |
| Microsoft.NET.Test.Sdk | cis-modules-ci-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Ci.Tests/Cis.Modules.Ci.Tests.csproj:9 |
| Microsoft.NET.Test.Sdk | cis-modules-context-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Context.Tests/Cis.Modules.Context.Tests.csproj |
| Microsoft.NET.Test.Sdk | cis-modules-definition-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | tests/Cis.Modules.Definition.Tests/Cis.Modules.Definition.Tests.csproj:11 |
| Microsoft.NET.Test.Sdk | cis-modules-delivery-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Delivery.Tests/Cis.Modules.Delivery.Tests.csproj |
| Microsoft.NET.Test.Sdk | cis-modules-docs-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Docs.Tests/Cis.Modules.Docs.Tests.csproj |
| Microsoft.NET.Test.Sdk | cis-modules-feedback-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Feedback.Tests/Cis.Modules.Feedback.Tests.csproj |
| Microsoft.NET.Test.Sdk | cis-modules-frontend-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Frontend.Tests/Cis.Modules.Frontend.Tests.csproj:8 |
| Microsoft.NET.Test.Sdk | cis-modules-graph-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Graph.Tests/Cis.Modules.Graph.Tests.csproj |
| Microsoft.NET.Test.Sdk | cis-modules-index-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Index.Tests/Cis.Modules.Index.Tests.csproj |
| Microsoft.NET.Test.Sdk | cis-modules-mcp-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Mcp.Tests/Cis.Modules.Mcp.Tests.csproj:6 |
| Microsoft.NET.Test.Sdk | cis-modules-references-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.References.Tests/Cis.Modules.References.Tests.csproj:9 |
| Microsoft.NET.Test.Sdk | cis-modules-repository-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Repository.Tests/Cis.Modules.Repository.Tests.csproj |
| Microsoft.NET.Test.Sdk | cis-modules-security-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Security.Tests/Cis.Modules.Security.Tests.csproj:8 |
| Microsoft.NET.Test.Sdk | cis-modules-skills-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Skills.Tests/Cis.Modules.Skills.Tests.csproj:13 |
| Microsoft.NET.Test.Sdk | cis-modules-solution-design-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | tests/Cis.Modules.SolutionDesign.Tests/Cis.Modules.SolutionDesign.Tests.csproj:12 |
| Microsoft.NET.Test.Sdk | cis-modules-standards-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Standards.Tests/Cis.Modules.Standards.Tests.csproj:10 |
| Microsoft.NET.Test.Sdk | cis-modules-technical-intent-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.TechnicalIntent.Tests/Cis.Modules.TechnicalIntent.Tests.csproj:15 |
| Microsoft.NET.Test.Sdk | cis-modules-testing-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Testing.Tests/Cis.Modules.Testing.Tests.csproj:8 |
| Microsoft.NET.Test.Sdk | cis-modules-tracker-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Tracker.Tests/Cis.Modules.Tracker.Tests.csproj:11 |
| Microsoft.NET.Test.Sdk | cis-modules-ui-direction-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | tests/Cis.Modules.UiDirection.Tests/Cis.Modules.UiDirection.Tests.csproj:12 |
| Microsoft.NET.Test.Sdk | cis-mstest-adapter-compat-tests | Test SDK for adapter compatibility tests | Centrally managed in Directory.Packages.props; declared version 18.6.0 | package-reference | Draft | tests/Cis.MSTestAdapterCompat.Tests/Cis.MSTestAdapterCompat.Tests.csproj:6; Directory.Packages.props:11 |
| Microsoft.NET.Test.Sdk | example-business-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/business/Example.BusinessTests.csproj:9 |
| Microsoft.NET.Test.Sdk | example-migration-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/migration/Example.MigrationTests.csproj:7 |
| Microsoft.NET.Test.Sdk | example-unit-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/unit/Example.UnitTests.csproj:13 |
| Microsoft.NET.Test.Sdk | example-web-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/web/Example.WebTests.csproj:6 |
| Microsoft.NET.Test.Sdk | tests | Test SDK for the synthetic MSTest fixture | 18.10.1 | package-reference | Draft | tests/fixtures/MSTestAdapterCompat/Tests/Tests.csproj:4 |
| Microsoft.OpenApi | example-web | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/src/Example.Web/Example.Web.csproj:7 |
| Microsoft.Playwright | example-web-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/web/Example.WebTests.csproj:9 |
| Mono.Cecil | cis-mstest-adapter-compat-tool | Dependency of the adapter compatibility tool | 0.11.6 | package-reference | Draft | tools/Cis.MSTestAdapterCompat/Tool/Cis.MSTestAdapterCompat.Tool.csproj:9 |
| Mono.Cecil | weaver | Declared package dependency | 0.11.6 | package-reference | Draft | tools/function-profiler/Weaver/Weaver.csproj:9 |
| Npgsql | example-persistence | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/src/Example.Persistence/Example.Persistence.csproj:4 |
| SQLitePCLRaw.bundle_e_sqlite3 | cis-modules-graph | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Graph/Cis.Modules.Graph.csproj:14 |
| SSH.NET | example-business-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/business/Example.BusinessTests.csproj:15 |
| SSH.NET | example-web-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/web/Example.WebTests.csproj:11 |
| SonarAnalyzer.CSharp | directory-build | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/Directory.Build.props:13 |
| System.CommandLine | cis-abstractions | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Abstractions/Cis.Abstractions.csproj |
| System.CommandLine | cis-host | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Host/Cis.Host.csproj |
| System.CommandLine | cis-modules-agent | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Agent/Cis.Modules.Agent.csproj:4 |
| System.CommandLine | cis-modules-ai | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Ai/Cis.Modules.Ai.csproj |
| System.CommandLine | cis-modules-api | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Api/Cis.Modules.Api.csproj:10 |
| System.CommandLine | cis-modules-artifacts | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Artifacts/Cis.Modules.Artifacts.csproj:9 |
| System.CommandLine | cis-modules-brd | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Brd/Cis.Modules.Brd.csproj |
| System.CommandLine | cis-modules-change | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Change/Cis.Modules.Change.csproj |
| System.CommandLine | cis-modules-ci | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Ci/Cis.Modules.Ci.csproj:4 |
| System.CommandLine | cis-modules-context | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Context/Cis.Modules.Context.csproj |
| System.CommandLine | cis-modules-decision | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Decision/Cis.Modules.Decision.csproj |
| System.CommandLine | cis-modules-definition | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | src/Cis.Modules.Definition/Cis.Modules.Definition.csproj:15 |
| System.CommandLine | cis-modules-design | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Design/Cis.Modules.Design.csproj |
| System.CommandLine | cis-modules-diagnostics | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Diagnostics/Cis.Modules.Diagnostics.csproj:1 |
| System.CommandLine | cis-modules-docs | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Docs/Cis.Modules.Docs.csproj |
| System.CommandLine | cis-modules-feedback | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Feedback/Cis.Modules.Feedback.csproj |
| System.CommandLine | cis-modules-frontend | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Frontend/Cis.Modules.Frontend.csproj:9 |
| System.CommandLine | cis-modules-generate | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Generate/Cis.Modules.Generate.csproj:4 |
| System.CommandLine | cis-modules-graph | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Graph/Cis.Modules.Graph.csproj |
| System.CommandLine | cis-modules-host | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Host/Cis.Modules.Host.csproj |
| System.CommandLine | cis-modules-impact | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Impact/Cis.Modules.Impact.csproj |
| System.CommandLine | cis-modules-index | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Index/Cis.Modules.Index.csproj |
| System.CommandLine | cis-modules-learn | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Learn/Cis.Modules.Learn.csproj:1 |
| System.CommandLine | cis-modules-mcp | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Mcp/Cis.Modules.Mcp.csproj:12 |
| System.CommandLine | cis-modules-plan | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Plan/Cis.Modules.Plan.csproj |
| System.CommandLine | cis-modules-references | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.References/Cis.Modules.References.csproj:9 |
| System.CommandLine | cis-modules-repository | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Repository/Cis.Modules.Repository.csproj |
| System.CommandLine | cis-modules-security | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Security/Cis.Modules.Security.csproj:10 |
| System.CommandLine | cis-modules-skills | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Skills/Cis.Modules.Skills.csproj:9 |
| System.CommandLine | cis-modules-solution-design | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | src/Cis.Modules.SolutionDesign/Cis.Modules.SolutionDesign.csproj:11 |
| System.CommandLine | cis-modules-standards | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Standards/Cis.Modules.Standards.csproj:11 |
| System.CommandLine | cis-modules-technical-intent | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.TechnicalIntent/Cis.Modules.TechnicalIntent.csproj:11 |
| System.CommandLine | cis-modules-testing | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Testing/Cis.Modules.Testing.csproj:10 |
| System.CommandLine | cis-modules-tracker | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Tracker/Cis.Modules.Tracker.csproj:9 |
| System.CommandLine | cis-modules-ui-direction | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | src/Cis.Modules.UiDirection/Cis.Modules.UiDirection.csproj:11 |
| System.CommandLine | cis-modules-verify | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Verify/Cis.Modules.Verify.csproj:4 |
| System.CommandLine | cis-modules-workflow | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Workflow/Cis.Modules.Workflow.csproj:4 |
| System.CommandLine | example-cli | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/src/Example.Cli/Example.Cli.csproj:6 |
| Testcontainers.PostgreSql | example-business-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/business/Example.BusinessTests.csproj:13 |
| Testcontainers.PostgreSql | example-web-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/web/Example.WebTests.csproj:10 |
| YamlDotNet | cis-abstractions | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | src/Cis.Abstractions/Cis.Abstractions.csproj:12 |
| YamlDotNet | cis-modules-docs | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Docs/Cis.Modules.Docs.csproj |
| YamlDotNet | cis-modules-repository | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Repository/Cis.Modules.Repository.csproj |
| YamlDotNet | cis-modules-skills | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Skills/Cis.Modules.Skills.csproj:10 |
| YamlDotNet | cis-modules-standards | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Standards/Cis.Modules.Standards.csproj:12 |
| coverlet.collector | directory-build | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | tests/Directory.Build.props:4 |
| coverlet.collector | example-business-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/business/Example.BusinessTests.csproj:10 |
| coverlet.collector | example-unit-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/unit/Example.UnitTests.csproj:16 |
| xunit.runner.visualstudio | cis-abstractions-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Abstractions.Tests/Cis.Abstractions.Tests.csproj:13 |
| xunit.runner.visualstudio | cis-host-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Host.Tests/Cis.Host.Tests.csproj |
| xunit.runner.visualstudio | cis-modules-agent-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Agent.Tests/Cis.Modules.Agent.Tests.csproj:12 |
| xunit.runner.visualstudio | cis-modules-api-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Api.Tests/Cis.Modules.Api.Tests.csproj:11 |
| xunit.runner.visualstudio | cis-modules-artifacts-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Artifacts.Tests/Cis.Modules.Artifacts.Tests.csproj:9 |
| xunit.runner.visualstudio | cis-modules-brd-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Brd.Tests/Cis.Modules.Brd.Tests.csproj |
| xunit.runner.visualstudio | cis-modules-ci-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Ci.Tests/Cis.Modules.Ci.Tests.csproj:9 |
| xunit.runner.visualstudio | cis-modules-context-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Context.Tests/Cis.Modules.Context.Tests.csproj |
| xunit.runner.visualstudio | cis-modules-definition-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | tests/Cis.Modules.Definition.Tests/Cis.Modules.Definition.Tests.csproj:13 |
| xunit.runner.visualstudio | cis-modules-delivery-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Delivery.Tests/Cis.Modules.Delivery.Tests.csproj |
| xunit.runner.visualstudio | cis-modules-docs-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Docs.Tests/Cis.Modules.Docs.Tests.csproj |
| xunit.runner.visualstudio | cis-modules-feedback-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Feedback.Tests/Cis.Modules.Feedback.Tests.csproj |
| xunit.runner.visualstudio | cis-modules-frontend-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Frontend.Tests/Cis.Modules.Frontend.Tests.csproj:10 |
| xunit.runner.visualstudio | cis-modules-graph-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Graph.Tests/Cis.Modules.Graph.Tests.csproj |
| xunit.runner.visualstudio | cis-modules-index-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Index.Tests/Cis.Modules.Index.Tests.csproj |
| xunit.runner.visualstudio | cis-modules-mcp-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Mcp.Tests/Cis.Modules.Mcp.Tests.csproj:8 |
| xunit.runner.visualstudio | cis-modules-references-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.References.Tests/Cis.Modules.References.Tests.csproj:11 |
| xunit.runner.visualstudio | cis-modules-repository-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Repository.Tests/Cis.Modules.Repository.Tests.csproj |
| xunit.runner.visualstudio | cis-modules-security-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Security.Tests/Cis.Modules.Security.Tests.csproj:10 |
| xunit.runner.visualstudio | cis-modules-skills-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Skills.Tests/Cis.Modules.Skills.Tests.csproj:15 |
| xunit.runner.visualstudio | cis-modules-solution-design-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | tests/Cis.Modules.SolutionDesign.Tests/Cis.Modules.SolutionDesign.Tests.csproj:14 |
| xunit.runner.visualstudio | cis-modules-standards-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Standards.Tests/Cis.Modules.Standards.Tests.csproj:12 |
| xunit.runner.visualstudio | cis-modules-technical-intent-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.TechnicalIntent.Tests/Cis.Modules.TechnicalIntent.Tests.csproj:17 |
| xunit.runner.visualstudio | cis-modules-testing-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Testing.Tests/Cis.Modules.Testing.Tests.csproj:10 |
| xunit.runner.visualstudio | cis-modules-tracker-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Tracker.Tests/Cis.Modules.Tracker.Tests.csproj:13 |
| xunit.runner.visualstudio | cis-modules-ui-direction-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | tests/Cis.Modules.UiDirection.Tests/Cis.Modules.UiDirection.Tests.csproj:14 |
| xunit.runner.visualstudio | cis-mstest-adapter-compat-tests | Test runner for adapter compatibility tests | Centrally managed in Directory.Packages.props; declared version 3.1.5 | package-reference | Draft | tests/Cis.MSTestAdapterCompat.Tests/Cis.MSTestAdapterCompat.Tests.csproj:8; Directory.Packages.props:15 |
| xunit.runner.visualstudio | example-business-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/business/Example.BusinessTests.csproj:12 |
| xunit.runner.visualstudio | example-migration-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/migration/Example.MigrationTests.csproj:9 |
| xunit.runner.visualstudio | example-unit-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/unit/Example.UnitTests.csproj:15 |
| xunit.runner.visualstudio | example-web-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/web/Example.WebTests.csproj:8 |
| xunit.v3.mtp-off | cis-abstractions-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Abstractions.Tests/Cis.Abstractions.Tests.csproj:12 |
| xunit.v3.mtp-off | cis-host-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Host.Tests/Cis.Host.Tests.csproj |
| xunit.v3.mtp-off | cis-modules-agent-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Agent.Tests/Cis.Modules.Agent.Tests.csproj:11 |
| xunit.v3.mtp-off | cis-modules-api-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Api.Tests/Cis.Modules.Api.Tests.csproj:10 |
| xunit.v3.mtp-off | cis-modules-artifacts-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Artifacts.Tests/Cis.Modules.Artifacts.Tests.csproj:8 |
| xunit.v3.mtp-off | cis-modules-brd-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Brd.Tests/Cis.Modules.Brd.Tests.csproj |
| xunit.v3.mtp-off | cis-modules-ci-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Ci.Tests/Cis.Modules.Ci.Tests.csproj:9 |
| xunit.v3.mtp-off | cis-modules-context-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Context.Tests/Cis.Modules.Context.Tests.csproj |
| xunit.v3.mtp-off | cis-modules-definition-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | tests/Cis.Modules.Definition.Tests/Cis.Modules.Definition.Tests.csproj:12 |
| xunit.v3.mtp-off | cis-modules-delivery-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Delivery.Tests/Cis.Modules.Delivery.Tests.csproj |
| xunit.v3.mtp-off | cis-modules-docs-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Docs.Tests/Cis.Modules.Docs.Tests.csproj |
| xunit.v3.mtp-off | cis-modules-feedback-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Feedback.Tests/Cis.Modules.Feedback.Tests.csproj |
| xunit.v3.mtp-off | cis-modules-frontend-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Frontend.Tests/Cis.Modules.Frontend.Tests.csproj:9 |
| xunit.v3.mtp-off | cis-modules-graph-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Graph.Tests/Cis.Modules.Graph.Tests.csproj |
| xunit.v3.mtp-off | cis-modules-index-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Index.Tests/Cis.Modules.Index.Tests.csproj |
| xunit.v3.mtp-off | cis-modules-mcp-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Mcp.Tests/Cis.Modules.Mcp.Tests.csproj:7 |
| xunit.v3.mtp-off | cis-modules-references-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.References.Tests/Cis.Modules.References.Tests.csproj:10 |
| xunit.v3.mtp-off | cis-modules-repository-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Repository.Tests/Cis.Modules.Repository.Tests.csproj |
| xunit.v3.mtp-off | cis-modules-security-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Security.Tests/Cis.Modules.Security.Tests.csproj:9 |
| xunit.v3.mtp-off | cis-modules-skills-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Skills.Tests/Cis.Modules.Skills.Tests.csproj:14 |
| xunit.v3.mtp-off | cis-modules-solution-design-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | tests/Cis.Modules.SolutionDesign.Tests/Cis.Modules.SolutionDesign.Tests.csproj:13 |
| xunit.v3.mtp-off | cis-modules-standards-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Standards.Tests/Cis.Modules.Standards.Tests.csproj:11 |
| xunit.v3.mtp-off | cis-modules-technical-intent-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.TechnicalIntent.Tests/Cis.Modules.TechnicalIntent.Tests.csproj:16 |
| xunit.v3.mtp-off | cis-modules-testing-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Testing.Tests/Cis.Modules.Testing.Tests.csproj:9 |
| xunit.v3.mtp-off | cis-modules-tracker-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Tracker.Tests/Cis.Modules.Tracker.Tests.csproj:12 |
| xunit.v3.mtp-off | cis-modules-ui-direction-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | tests/Cis.Modules.UiDirection.Tests/Cis.Modules.UiDirection.Tests.csproj:13 |
| xunit.v3.mtp-off | cis-mstest-adapter-compat-tests | Test framework for adapter compatibility tests | Centrally managed in Directory.Packages.props; declared version 3.2.2 | package-reference | Draft | tests/Cis.MSTestAdapterCompat.Tests/Cis.MSTestAdapterCompat.Tests.csproj:7; Directory.Packages.props:15 |
| xunit.v3 | example-business-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/business/Example.BusinessTests.csproj:11 |
| xunit.v3 | example-migration-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/migration/Example.MigrationTests.csproj:8 |
| xunit.v3 | example-unit-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/unit/Example.UnitTests.csproj:14 |
| xunit.v3 | example-web-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/web/Example.WebTests.csproj:7 |
| xunit.v3 | cis-host-tests | NuGet dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Host.Tests/Cis.Host.Tests.csproj |
| xunit.v3 | cis-modules-brd-tests | NuGet dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Brd.Tests/Cis.Modules.Brd.Tests.csproj |
| xunit.v3 | cis-modules-context-tests | NuGet dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Context.Tests/Cis.Modules.Context.Tests.csproj |
| xunit.v3 | cis-modules-delivery-tests | NuGet dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Delivery.Tests/Cis.Modules.Delivery.Tests.csproj |
| xunit.v3 | cis-modules-docs-tests | NuGet dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Docs.Tests/Cis.Modules.Docs.Tests.csproj |
| xunit.v3 | cis-modules-feedback-tests | NuGet dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Feedback.Tests/Cis.Modules.Feedback.Tests.csproj |
| xunit.v3 | cis-modules-graph-tests | NuGet dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Graph.Tests/Cis.Modules.Graph.Tests.csproj |
| xunit.v3 | cis-modules-index-tests | NuGet dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Index.Tests/Cis.Modules.Index.Tests.csproj |
| xunit.v3 | cis-modules-repository-tests | NuGet dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Repository.Tests/Cis.Modules.Repository.Tests.csproj |
| xunit.v3 | cis-modules-api-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Api.Tests/Cis.Modules.Api.Tests.csproj:10 |
| xunit.v3 | cis-modules-artifacts-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Artifacts.Tests/Cis.Modules.Artifacts.Tests.csproj:8 |
| xunit.v3 | cis-modules-ci-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Ci.Tests/Cis.Modules.Ci.Tests.csproj:9 |
| xunit.v3 | cis-modules-frontend-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Frontend.Tests/Cis.Modules.Frontend.Tests.csproj:9 |
| xunit.v3 | cis-modules-mcp-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Mcp.Tests/Cis.Modules.Mcp.Tests.csproj:7 |
| xunit.v3 | cis-modules-references-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.References.Tests/Cis.Modules.References.Tests.csproj:10 |
| xunit.v3 | cis-modules-security-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Security.Tests/Cis.Modules.Security.Tests.csproj:9 |
| xunit.v3 | cis-modules-skills-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Skills.Tests/Cis.Modules.Skills.Tests.csproj:14 |
| xunit.v3 | cis-modules-standards-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Standards.Tests/Cis.Modules.Standards.Tests.csproj:11 |
| xunit.v3 | cis-modules-technical-intent-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.TechnicalIntent.Tests/Cis.Modules.TechnicalIntent.Tests.csproj:16 |
| xunit.v3 | cis-modules-testing-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Testing.Tests/Cis.Modules.Testing.Tests.csproj:9 |
| xunit.v3 | cis-modules-tracker-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Tracker.Tests/Cis.Modules.Tracker.Tests.csproj:12 |
| xunit.v3 | cis-abstractions-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Abstractions.Tests/Cis.Abstractions.Tests.csproj:12 |
| xunit.v3 | cis-modules-agent-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Agent.Tests/Cis.Modules.Agent.Tests.csproj:11 |
| xunit.v3 | cis-modules-definition-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | Resolved by MSBuild; see source manifest | package-reference | Deprecated | tests/Cis.Modules.Definition.Tests/Cis.Modules.Definition.Tests.csproj:12 |
| xunit.v3 | cis-modules-solution-design-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | Resolved by MSBuild; see source manifest | package-reference | Deprecated | tests/Cis.Modules.SolutionDesign.Tests/Cis.Modules.SolutionDesign.Tests.csproj:13 |
| xunit.v3 | cis-modules-ui-direction-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | Resolved by MSBuild; see source manifest | package-reference | Deprecated | tests/Cis.Modules.UiDirection.Tests/Cis.Modules.UiDirection.Tests.csproj:13 |
| xunit.v3 | cis-mstest-adapter-compat-tests | Test framework for adapter compatibility tests; replaced by xunit.v3.mtp-off for VSTest execution | Centrally managed in Directory.Packages.props; declared version 3.2.2 | package-reference | Deprecated | tests/Cis.MSTestAdapterCompat.Tests/Cis.MSTestAdapterCompat.Tests.csproj:7; Directory.Packages.props:14 |

<!-- cis:documentation-maintenance:end -->

## Earlier draft inventory

The table below records the prior curated draft. Use the observed implementation section above for current package declarations.

| Package | Component | Purpose | Version policy | Dependency class | Status | Evidence |
|---|---|---|---|---|---|---|
| Microsoft.CodeAnalysis.CSharp | cis-modules-graph | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Graph/Cis.Modules.Graph.csproj |
| Microsoft.Extensions.DependencyInjection | cis-host | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Host/Cis.Host.csproj |
| Microsoft.Extensions.DependencyInjection.Abstractions | cis-abstractions | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Abstractions/Cis.Abstractions.csproj |
| Microsoft.NET.Test.Sdk | cis-host-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Host.Tests/Cis.Host.Tests.csproj |
| Microsoft.NET.Test.Sdk | cis-modules-brd-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Brd.Tests/Cis.Modules.Brd.Tests.csproj |
| Microsoft.NET.Test.Sdk | cis-modules-context-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Context.Tests/Cis.Modules.Context.Tests.csproj |
| Microsoft.NET.Test.Sdk | cis-modules-delivery-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Delivery.Tests/Cis.Modules.Delivery.Tests.csproj |
| Microsoft.NET.Test.Sdk | cis-modules-docs-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Docs.Tests/Cis.Modules.Docs.Tests.csproj |
| Microsoft.NET.Test.Sdk | cis-modules-feedback-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Feedback.Tests/Cis.Modules.Feedback.Tests.csproj |
| Microsoft.NET.Test.Sdk | cis-modules-graph-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Graph.Tests/Cis.Modules.Graph.Tests.csproj |
| Microsoft.NET.Test.Sdk | cis-modules-index-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Index.Tests/Cis.Modules.Index.Tests.csproj |
| Microsoft.NET.Test.Sdk | cis-modules-repository-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Repository.Tests/Cis.Modules.Repository.Tests.csproj |
| System.CommandLine | cis-abstractions | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Abstractions/Cis.Abstractions.csproj |
| System.CommandLine | cis-host | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Host/Cis.Host.csproj |
| System.CommandLine | cis-modules-ai | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Ai/Cis.Modules.Ai.csproj |
| System.CommandLine | cis-modules-brd | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Brd/Cis.Modules.Brd.csproj |
| System.CommandLine | cis-modules-change | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Change/Cis.Modules.Change.csproj |
| System.CommandLine | cis-modules-context | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Context/Cis.Modules.Context.csproj |
| System.CommandLine | cis-modules-decision | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Decision/Cis.Modules.Decision.csproj |
| System.CommandLine | cis-modules-design | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Design/Cis.Modules.Design.csproj |
| System.CommandLine | cis-modules-docs | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Docs/Cis.Modules.Docs.csproj |
| System.CommandLine | cis-modules-feedback | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Feedback/Cis.Modules.Feedback.csproj |
| System.CommandLine | cis-modules-graph | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Graph/Cis.Modules.Graph.csproj |
| System.CommandLine | cis-modules-host | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Host/Cis.Modules.Host.csproj |
| System.CommandLine | cis-modules-impact | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Impact/Cis.Modules.Impact.csproj |
| System.CommandLine | cis-modules-index | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Index/Cis.Modules.Index.csproj |
| System.CommandLine | cis-modules-plan | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Plan/Cis.Modules.Plan.csproj |
| System.CommandLine | cis-modules-repository | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Repository/Cis.Modules.Repository.csproj |
| xunit.runner.visualstudio | cis-host-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Host.Tests/Cis.Host.Tests.csproj |
| xunit.runner.visualstudio | cis-modules-brd-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Brd.Tests/Cis.Modules.Brd.Tests.csproj |
| xunit.runner.visualstudio | cis-modules-context-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Context.Tests/Cis.Modules.Context.Tests.csproj |
| xunit.runner.visualstudio | cis-modules-delivery-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Delivery.Tests/Cis.Modules.Delivery.Tests.csproj |
| xunit.runner.visualstudio | cis-modules-docs-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Docs.Tests/Cis.Modules.Docs.Tests.csproj |
| xunit.runner.visualstudio | cis-modules-feedback-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Feedback.Tests/Cis.Modules.Feedback.Tests.csproj |
| xunit.runner.visualstudio | cis-modules-graph-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Graph.Tests/Cis.Modules.Graph.Tests.csproj |
| xunit.runner.visualstudio | cis-modules-index-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Index.Tests/Cis.Modules.Index.Tests.csproj |
| xunit.runner.visualstudio | cis-modules-repository-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Repository.Tests/Cis.Modules.Repository.Tests.csproj |
| xunit.v3 | cis-host-tests | NuGet dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Host.Tests/Cis.Host.Tests.csproj |
| xunit.v3.mtp-off | cis-host-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Host.Tests/Cis.Host.Tests.csproj |
| xunit.v3 | cis-modules-brd-tests | NuGet dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Brd.Tests/Cis.Modules.Brd.Tests.csproj |
| xunit.v3.mtp-off | cis-modules-brd-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Brd.Tests/Cis.Modules.Brd.Tests.csproj |
| xunit.v3 | cis-modules-context-tests | NuGet dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Context.Tests/Cis.Modules.Context.Tests.csproj |
| xunit.v3.mtp-off | cis-modules-context-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Context.Tests/Cis.Modules.Context.Tests.csproj |
| xunit.v3 | cis-modules-delivery-tests | NuGet dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Delivery.Tests/Cis.Modules.Delivery.Tests.csproj |
| xunit.v3.mtp-off | cis-modules-delivery-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Delivery.Tests/Cis.Modules.Delivery.Tests.csproj |
| xunit.v3 | cis-modules-docs-tests | NuGet dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Docs.Tests/Cis.Modules.Docs.Tests.csproj |
| xunit.v3.mtp-off | cis-modules-docs-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Docs.Tests/Cis.Modules.Docs.Tests.csproj |
| xunit.v3 | cis-modules-feedback-tests | NuGet dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Feedback.Tests/Cis.Modules.Feedback.Tests.csproj |
| xunit.v3.mtp-off | cis-modules-feedback-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Feedback.Tests/Cis.Modules.Feedback.Tests.csproj |
| xunit.v3 | cis-modules-graph-tests | NuGet dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Graph.Tests/Cis.Modules.Graph.Tests.csproj |
| xunit.v3.mtp-off | cis-modules-graph-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Graph.Tests/Cis.Modules.Graph.Tests.csproj |
| xunit.v3 | cis-modules-index-tests | NuGet dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Index.Tests/Cis.Modules.Index.Tests.csproj |
| xunit.v3.mtp-off | cis-modules-index-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Index.Tests/Cis.Modules.Index.Tests.csproj |
| xunit.v3 | cis-modules-repository-tests | NuGet dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Repository.Tests/Cis.Modules.Repository.Tests.csproj |
| xunit.v3.mtp-off | cis-modules-repository-tests | NuGet dependency | centrally managed | package-reference | Draft | tests/Cis.Modules.Repository.Tests/Cis.Modules.Repository.Tests.csproj |
| YamlDotNet | cis-modules-docs | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Docs/Cis.Modules.Docs.csproj |
| YamlDotNet | cis-modules-repository | NuGet dependency | centrally managed | package-reference | Draft | src/Cis.Modules.Repository/Cis.Modules.Repository.csproj |
| Microsoft.CodeAnalysis.CSharp | cis-modules-api | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Api/Cis.Modules.Api.csproj:9 |
| Microsoft.Data.Sqlite | cis-modules-graph | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Graph/Cis.Modules.Graph.csproj:13 |
| Microsoft.Extensions.DependencyInjection | cis-modules-frontend-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Frontend.Tests/Cis.Modules.Frontend.Tests.csproj:7 |
| Microsoft.NET.Test.Sdk | cis-modules-api-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Api.Tests/Cis.Modules.Api.Tests.csproj:9 |
| Microsoft.NET.Test.Sdk | cis-modules-artifacts-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Artifacts.Tests/Cis.Modules.Artifacts.Tests.csproj:7 |
| Microsoft.NET.Test.Sdk | cis-modules-ci-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Ci.Tests/Cis.Modules.Ci.Tests.csproj:9 |
| Microsoft.NET.Test.Sdk | cis-modules-frontend-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Frontend.Tests/Cis.Modules.Frontend.Tests.csproj:8 |
| Microsoft.NET.Test.Sdk | cis-modules-mcp-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Mcp.Tests/Cis.Modules.Mcp.Tests.csproj:6 |
| Microsoft.NET.Test.Sdk | cis-modules-references-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.References.Tests/Cis.Modules.References.Tests.csproj:9 |
| Microsoft.NET.Test.Sdk | cis-modules-security-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Security.Tests/Cis.Modules.Security.Tests.csproj:8 |
| Microsoft.NET.Test.Sdk | cis-modules-skills-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Skills.Tests/Cis.Modules.Skills.Tests.csproj:13 |
| Microsoft.NET.Test.Sdk | cis-modules-standards-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Standards.Tests/Cis.Modules.Standards.Tests.csproj:10 |
| Microsoft.NET.Test.Sdk | cis-modules-technical-intent-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.TechnicalIntent.Tests/Cis.Modules.TechnicalIntent.Tests.csproj:15 |
| Microsoft.NET.Test.Sdk | cis-modules-testing-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Testing.Tests/Cis.Modules.Testing.Tests.csproj:8 |
| Microsoft.NET.Test.Sdk | cis-modules-tracker-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Tracker.Tests/Cis.Modules.Tracker.Tests.csproj:11 |
| SQLitePCLRaw.bundle_e_sqlite3 | cis-modules-graph | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Graph/Cis.Modules.Graph.csproj:14 |
| System.CommandLine | cis-modules-agent | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Agent/Cis.Modules.Agent.csproj:4 |
| System.CommandLine | cis-modules-api | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Api/Cis.Modules.Api.csproj:10 |
| System.CommandLine | cis-modules-artifacts | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Artifacts/Cis.Modules.Artifacts.csproj:9 |
| System.CommandLine | cis-modules-ci | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Ci/Cis.Modules.Ci.csproj:4 |
| System.CommandLine | cis-modules-diagnostics | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Diagnostics/Cis.Modules.Diagnostics.csproj:1 |
| System.CommandLine | cis-modules-frontend | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Frontend/Cis.Modules.Frontend.csproj:9 |
| System.CommandLine | cis-modules-generate | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Generate/Cis.Modules.Generate.csproj:4 |
| System.CommandLine | cis-modules-learn | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Learn/Cis.Modules.Learn.csproj:1 |
| System.CommandLine | cis-modules-mcp | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Mcp/Cis.Modules.Mcp.csproj:12 |
| System.CommandLine | cis-modules-references | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.References/Cis.Modules.References.csproj:9 |
| System.CommandLine | cis-modules-security | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Security/Cis.Modules.Security.csproj:10 |
| System.CommandLine | cis-modules-skills | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Skills/Cis.Modules.Skills.csproj:9 |
| System.CommandLine | cis-modules-standards | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Standards/Cis.Modules.Standards.csproj:11 |
| System.CommandLine | cis-modules-technical-intent | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.TechnicalIntent/Cis.Modules.TechnicalIntent.csproj:11 |
| System.CommandLine | cis-modules-testing | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Testing/Cis.Modules.Testing.csproj:10 |
| System.CommandLine | cis-modules-tracker | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Tracker/Cis.Modules.Tracker.csproj:9 |
| System.CommandLine | cis-modules-verify | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Verify/Cis.Modules.Verify.csproj:4 |
| System.CommandLine | cis-modules-workflow | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Workflow/Cis.Modules.Workflow.csproj:4 |
| xunit.runner.visualstudio | cis-modules-api-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Api.Tests/Cis.Modules.Api.Tests.csproj:11 |
| xunit.runner.visualstudio | cis-modules-artifacts-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Artifacts.Tests/Cis.Modules.Artifacts.Tests.csproj:9 |
| xunit.runner.visualstudio | cis-modules-ci-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Ci.Tests/Cis.Modules.Ci.Tests.csproj:9 |
| xunit.runner.visualstudio | cis-modules-frontend-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Frontend.Tests/Cis.Modules.Frontend.Tests.csproj:10 |
| xunit.runner.visualstudio | cis-modules-mcp-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Mcp.Tests/Cis.Modules.Mcp.Tests.csproj:8 |
| xunit.runner.visualstudio | cis-modules-references-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.References.Tests/Cis.Modules.References.Tests.csproj:11 |
| xunit.runner.visualstudio | cis-modules-security-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Security.Tests/Cis.Modules.Security.Tests.csproj:10 |
| xunit.runner.visualstudio | cis-modules-skills-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Skills.Tests/Cis.Modules.Skills.Tests.csproj:15 |
| xunit.runner.visualstudio | cis-modules-standards-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Standards.Tests/Cis.Modules.Standards.Tests.csproj:12 |
| xunit.runner.visualstudio | cis-modules-technical-intent-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.TechnicalIntent.Tests/Cis.Modules.TechnicalIntent.Tests.csproj:17 |
| xunit.runner.visualstudio | cis-modules-testing-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Testing.Tests/Cis.Modules.Testing.Tests.csproj:10 |
| xunit.runner.visualstudio | cis-modules-tracker-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Tracker.Tests/Cis.Modules.Tracker.Tests.csproj:13 |
| xunit.v3 | cis-modules-api-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Api.Tests/Cis.Modules.Api.Tests.csproj:10 |
| xunit.v3.mtp-off | cis-modules-api-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Api.Tests/Cis.Modules.Api.Tests.csproj:10 |
| xunit.v3 | cis-modules-artifacts-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Artifacts.Tests/Cis.Modules.Artifacts.Tests.csproj:8 |
| xunit.v3.mtp-off | cis-modules-artifacts-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Artifacts.Tests/Cis.Modules.Artifacts.Tests.csproj:8 |
| xunit.v3 | cis-modules-ci-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Ci.Tests/Cis.Modules.Ci.Tests.csproj:9 |
| xunit.v3.mtp-off | cis-modules-ci-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Ci.Tests/Cis.Modules.Ci.Tests.csproj:9 |
| xunit.v3 | cis-modules-frontend-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Frontend.Tests/Cis.Modules.Frontend.Tests.csproj:9 |
| xunit.v3.mtp-off | cis-modules-frontend-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Frontend.Tests/Cis.Modules.Frontend.Tests.csproj:9 |
| xunit.v3 | cis-modules-mcp-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Mcp.Tests/Cis.Modules.Mcp.Tests.csproj:7 |
| xunit.v3.mtp-off | cis-modules-mcp-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Mcp.Tests/Cis.Modules.Mcp.Tests.csproj:7 |
| xunit.v3 | cis-modules-references-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.References.Tests/Cis.Modules.References.Tests.csproj:10 |
| xunit.v3.mtp-off | cis-modules-references-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.References.Tests/Cis.Modules.References.Tests.csproj:10 |
| xunit.v3 | cis-modules-security-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Security.Tests/Cis.Modules.Security.Tests.csproj:9 |
| xunit.v3.mtp-off | cis-modules-security-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Security.Tests/Cis.Modules.Security.Tests.csproj:9 |
| xunit.v3 | cis-modules-skills-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Skills.Tests/Cis.Modules.Skills.Tests.csproj:14 |
| xunit.v3.mtp-off | cis-modules-skills-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Skills.Tests/Cis.Modules.Skills.Tests.csproj:14 |
| xunit.v3 | cis-modules-standards-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Standards.Tests/Cis.Modules.Standards.Tests.csproj:11 |
| xunit.v3.mtp-off | cis-modules-standards-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Standards.Tests/Cis.Modules.Standards.Tests.csproj:11 |
| xunit.v3 | cis-modules-technical-intent-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.TechnicalIntent.Tests/Cis.Modules.TechnicalIntent.Tests.csproj:16 |
| xunit.v3.mtp-off | cis-modules-technical-intent-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.TechnicalIntent.Tests/Cis.Modules.TechnicalIntent.Tests.csproj:16 |
| xunit.v3 | cis-modules-testing-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Testing.Tests/Cis.Modules.Testing.Tests.csproj:9 |
| xunit.v3.mtp-off | cis-modules-testing-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Testing.Tests/Cis.Modules.Testing.Tests.csproj:9 |
| xunit.v3 | cis-modules-tracker-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Tracker.Tests/Cis.Modules.Tracker.Tests.csproj:12 |
| xunit.v3.mtp-off | cis-modules-tracker-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Tracker.Tests/Cis.Modules.Tracker.Tests.csproj:12 |
| YamlDotNet | cis-modules-skills | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Skills/Cis.Modules.Skills.csproj:10 |
| YamlDotNet | cis-modules-standards | Declared package dependency | centrally managed | package-reference | Active | src/Cis.Modules.Standards/Cis.Modules.Standards.csproj:12 |
| Microsoft.NET.Test.Sdk | cis-abstractions-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Abstractions.Tests/Cis.Abstractions.Tests.csproj:11 |
| Microsoft.NET.Test.Sdk | cis-modules-agent-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Agent.Tests/Cis.Modules.Agent.Tests.csproj:10 |
| xunit.runner.visualstudio | cis-abstractions-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Abstractions.Tests/Cis.Abstractions.Tests.csproj:13 |
| xunit.runner.visualstudio | cis-modules-agent-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Agent.Tests/Cis.Modules.Agent.Tests.csproj:12 |
| xunit.v3 | cis-abstractions-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Abstractions.Tests/Cis.Abstractions.Tests.csproj:12 |
| xunit.v3.mtp-off | cis-abstractions-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Abstractions.Tests/Cis.Abstractions.Tests.csproj:12 |
| xunit.v3 | cis-modules-agent-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | centrally managed | package-reference | Deprecated | tests/Cis.Modules.Agent.Tests/Cis.Modules.Agent.Tests.csproj:11 |
| xunit.v3.mtp-off | cis-modules-agent-tests | Declared package dependency | centrally managed | package-reference | Active | tests/Cis.Modules.Agent.Tests/Cis.Modules.Agent.Tests.csproj:11 |
| BenchmarkDotNet | example-performance | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/performance/Example.Performance.csproj:5 |
| coverlet.collector | directory-build | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | tests/Directory.Build.props:4 |
| coverlet.collector | example-business-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/business/Example.BusinessTests.csproj:10 |
| coverlet.collector | example-unit-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/unit/Example.UnitTests.csproj:16 |
| Microsoft.AspNetCore.Authentication.JwtBearer | example-web | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/src/Example.Web/Example.Web.csproj:5 |
| Microsoft.AspNetCore.OpenApi | example-web | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/src/Example.Web/Example.Web.csproj:6 |
| Microsoft.Extensions.Logging.Abstractions | example-core | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/src/Example.Core/Example.Core.csproj:2 |
| Microsoft.NET.Test.Sdk | cis-modules-definition-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | tests/Cis.Modules.Definition.Tests/Cis.Modules.Definition.Tests.csproj:11 |
| Microsoft.NET.Test.Sdk | cis-modules-solution-design-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | tests/Cis.Modules.SolutionDesign.Tests/Cis.Modules.SolutionDesign.Tests.csproj:12 |
| Microsoft.NET.Test.Sdk | cis-modules-ui-direction-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | tests/Cis.Modules.UiDirection.Tests/Cis.Modules.UiDirection.Tests.csproj:12 |
| Microsoft.NET.Test.Sdk | example-business-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/business/Example.BusinessTests.csproj:9 |
| Microsoft.NET.Test.Sdk | example-migration-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/migration/Example.MigrationTests.csproj:7 |
| Microsoft.NET.Test.Sdk | example-unit-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/unit/Example.UnitTests.csproj:13 |
| Microsoft.NET.Test.Sdk | example-web-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/web/Example.WebTests.csproj:6 |
| Microsoft.OpenApi | example-web | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/src/Example.Web/Example.Web.csproj:7 |
| Microsoft.Playwright | example-web-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/web/Example.WebTests.csproj:9 |
| Mono.Cecil | weaver | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | tools/function-profiler/Weaver/Weaver.csproj:9 |
| Npgsql | example-persistence | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/src/Example.Persistence/Example.Persistence.csproj:4 |
| SonarAnalyzer.CSharp | directory-build | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/Directory.Build.props:13 |
| SSH.NET | example-business-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/business/Example.BusinessTests.csproj:15 |
| SSH.NET | example-web-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/web/Example.WebTests.csproj:11 |
| System.CommandLine | cis-modules-definition | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | src/Cis.Modules.Definition/Cis.Modules.Definition.csproj:15 |
| System.CommandLine | cis-modules-solution-design | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | src/Cis.Modules.SolutionDesign/Cis.Modules.SolutionDesign.csproj:11 |
| System.CommandLine | cis-modules-ui-direction | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | src/Cis.Modules.UiDirection/Cis.Modules.UiDirection.csproj:11 |
| System.CommandLine | example-cli | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/src/Example.Cli/Example.Cli.csproj:6 |
| Testcontainers.PostgreSql | example-business-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/business/Example.BusinessTests.csproj:13 |
| Testcontainers.PostgreSql | example-web-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/web/Example.WebTests.csproj:10 |
| xunit.runner.visualstudio | cis-modules-definition-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | tests/Cis.Modules.Definition.Tests/Cis.Modules.Definition.Tests.csproj:13 |
| xunit.runner.visualstudio | cis-modules-solution-design-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | tests/Cis.Modules.SolutionDesign.Tests/Cis.Modules.SolutionDesign.Tests.csproj:14 |
| xunit.runner.visualstudio | cis-modules-ui-direction-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | tests/Cis.Modules.UiDirection.Tests/Cis.Modules.UiDirection.Tests.csproj:14 |
| xunit.runner.visualstudio | example-business-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/business/Example.BusinessTests.csproj:12 |
| xunit.runner.visualstudio | example-migration-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/migration/Example.MigrationTests.csproj:9 |
| xunit.runner.visualstudio | example-unit-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/unit/Example.UnitTests.csproj:15 |
| xunit.runner.visualstudio | example-web-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/web/Example.WebTests.csproj:8 |
| xunit.v3 | cis-modules-definition-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | Resolved by MSBuild; see source manifest | package-reference | Deprecated | tests/Cis.Modules.Definition.Tests/Cis.Modules.Definition.Tests.csproj:12 |
| xunit.v3.mtp-off | cis-modules-definition-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | tests/Cis.Modules.Definition.Tests/Cis.Modules.Definition.Tests.csproj:12 |
| xunit.v3 | cis-modules-solution-design-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | Resolved by MSBuild; see source manifest | package-reference | Deprecated | tests/Cis.Modules.SolutionDesign.Tests/Cis.Modules.SolutionDesign.Tests.csproj:13 |
| xunit.v3.mtp-off | cis-modules-solution-design-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | tests/Cis.Modules.SolutionDesign.Tests/Cis.Modules.SolutionDesign.Tests.csproj:13 |
| xunit.v3 | cis-modules-ui-direction-tests | Declared package dependency; replaced by xunit.v3.mtp-off for VSTest execution | Resolved by MSBuild; see source manifest | package-reference | Deprecated | tests/Cis.Modules.UiDirection.Tests/Cis.Modules.UiDirection.Tests.csproj:13 |
| xunit.v3.mtp-off | cis-modules-ui-direction-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | tests/Cis.Modules.UiDirection.Tests/Cis.Modules.UiDirection.Tests.csproj:13 |
| xunit.v3 | example-business-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/business/Example.BusinessTests.csproj:11 |
| xunit.v3 | example-migration-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/migration/Example.MigrationTests.csproj:8 |
| xunit.v3 | example-unit-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/unit/Example.UnitTests.csproj:14 |
| xunit.v3 | example-web-tests | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | examples/dotnet-engineering/tests/web/Example.WebTests.csproj:7 |
| YamlDotNet | cis-abstractions | Declared package dependency | Resolved by MSBuild; see source manifest | package-reference | Draft | src/Cis.Abstractions/Cis.Abstractions.csproj:12 |
| Microsoft.NET.Test.Sdk | cis-mstest-adapter-compat-tests | Test SDK for adapter compatibility tests | Centrally managed in Directory.Packages.props; declared version 18.6.0 | package-reference | Draft | tests/Cis.MSTestAdapterCompat.Tests/Cis.MSTestAdapterCompat.Tests.csproj:6; Directory.Packages.props:11 |
| Microsoft.NET.Test.Sdk | tests | Test SDK for the synthetic MSTest fixture | Project-pinned 18.10.1; central version management disabled | package-reference | Draft | tests/fixtures/MSTestAdapterCompat/Tests/Tests.csproj:4 |
| Mono.Cecil | cis-mstest-adapter-compat-tool | Dependency of the adapter compatibility tool | Project-pinned 0.11.6; central version management disabled | package-reference | Draft | tools/Cis.MSTestAdapterCompat/Tool/Cis.MSTestAdapterCompat.Tool.csproj:9 |
| MSTest.TestAdapter | tests | Adapter for the synthetic MSTest fixture | Project-pinned 4.5.1; central version management disabled | package-reference | Draft | tests/fixtures/MSTestAdapterCompat/Tests/Tests.csproj:6 |
| MSTest.TestFramework | tests | Test framework for the synthetic MSTest fixture | Project-pinned 4.5.1; central version management disabled | package-reference | Draft | tests/fixtures/MSTestAdapterCompat/Tests/Tests.csproj:5 |
| xunit.runner.visualstudio | cis-mstest-adapter-compat-tests | Test runner for adapter compatibility tests | Centrally managed in Directory.Packages.props; declared version 3.1.5 | package-reference | Draft | tests/Cis.MSTestAdapterCompat.Tests/Cis.MSTestAdapterCompat.Tests.csproj:8; Directory.Packages.props:15 |
| xunit.v3 | cis-mstest-adapter-compat-tests | Test framework for adapter compatibility tests; replaced by xunit.v3.mtp-off for VSTest execution | Centrally managed in Directory.Packages.props; declared version 3.2.2 | package-reference | Deprecated | tests/Cis.MSTestAdapterCompat.Tests/Cis.MSTestAdapterCompat.Tests.csproj:7; Directory.Packages.props:14 |
| xunit.v3.mtp-off | cis-mstest-adapter-compat-tests | Test framework for adapter compatibility tests | Centrally managed in Directory.Packages.props; declared version 3.2.2 | package-reference | Draft | tests/Cis.MSTestAdapterCompat.Tests/Cis.MSTestAdapterCompat.Tests.csproj:7; Directory.Packages.props:15 |
