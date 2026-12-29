using Cis.Host;
using Cis.Modules.References;
using Cis.Modules.Repository;
using Cis.Abstractions;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Cis.Modules.References.Tests;

public sealed class ReferenceGovernanceTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EngineeringAlignmentUsesTheSameReferenceDiscoveryAsInitialization(bool includeSchemaDiscovery)
    {
        using var repository = ReferenceRepository.CreateEmpty();
        repository.Replace("data/schema.sql", "CREATE TABLE stock.item (id bigint PRIMARY KEY);");
        var registrations = new ServiceCollection();
        new RepositoryModule().RegisterServices(registrations);
        if (includeSchemaDiscovery) new ReferencesModule().RegisterServices(registrations);
        using var services = registrations.BuildServiceProvider();
        var initializer = services.GetRequiredService<RepositoryInitializer>();
        var result = initializer.Initialize(new(repository.Path, "docs/cis", DryRun: false, Confirmed: true,
            AdoptEngineeringDefaults: true, Examples: "off"));

        Assert.Equal(0, result.ExitCode);
        if (includeSchemaDiscovery)
            Assert.Contains("/standalone/stock/item",
                File.ReadAllText(System.IO.Path.Combine(repository.Path, "docs/cis/references/erd.md")), StringComparison.Ordinal);
        var context = Assert.IsType<CisRepositoryContext>(new CisRepositoryContextResolver().Resolve(repository.Path).Context);
        var alignment = Assert.Single(services.GetServices<ICisRepositoryDoctorCheck>(), check => check.Name == "engineering-alignment");
        var findings = alignment.Inspect(context);
        Assert.DoesNotContain(findings, finding => finding.Code == "CIS-ENGINEERING-003" &&
            finding.Evidence.Any(path => path.EndsWith("/erd.md", StringComparison.Ordinal)
                || path.EndsWith("/data-dictionary.md", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("net9.0", "Debug", "net10.0", "Debug")]
    [InlineData("net9.0", "Debug", "net9.0", "Release")]
    [InlineData("net9.0", null, "net10.0", null)]
    [InlineData(null, "Debug", null, "Release")]
    public void Diff_TracksBothPackageReferenceConditions(string? beforeGroup, string? beforeItem, string? afterGroup, string? afterItem)
    {
        using var repository = ReferenceRepository.Create(aligned: true, initializeGit: true);
        const string project = "src/example.csproj";
        static string Condition(string property, string? value)
            => value is null ? "" : $" Condition=\"'$({property})' == '{value}'\"";
        static string Project(string? group, string? item)
            => $"<Project><ItemGroup{Condition("TargetFramework", group)}><PackageReference Include=\"Example.Client\"{Condition("Configuration", item)} /></ItemGroup></Project>";

        repository.Replace(project, Project(beforeGroup, beforeItem));
        repository.Commit("Add conditional package");
        repository.Replace(project, Project(afterGroup, afterItem));
        using var services = ReferenceServices();
        var service = services.GetRequiredService<ReferenceGovernanceService>();

        Assert.Contains(service.Diff(repository.Path, "HEAD").Changes, change =>
            change.Kind == "package-catalogue" && change.Change == "source-changed" && change.Identity == "Example.Client@example");
    }

    public static TheoryData<string, string, string, string[]> DoctorObservationContexts => new()
    {
        {
            "permissions-dictionary", "src/Permissions.cs", """
            private const string Policy = "cis-mstest-4.5.1-net9-vstest-v1";
            [Authorize(Policy = "read")] public void Read() { }
            app.RequireAuthorization("write");
            """, ["PERM-LISTS-READ", "read", "write"]
        },
        {
            "workflow-state-dictionary", "src/Workflow.cs", """
            const string diagnostics = "CIS-API-STATE-001 CIS-REF-STATE-001 CIS-API-STATE-002";
            const string descriptions = "State-changing state-dictionary state-machine-segment state-store state-transition state-write";
            const string identities = "WF-ORDER STATE-ORDER-OPEN";
            public enum OrderStatus { [Obsolete("Old state, kept for compatibility")] Open = 1, Closed }
            """, ["OrderStatus.Closed", "OrderStatus.Open", "STATE-ORDER-OPEN", "WF-ORDER"]
        },
        {
            "workflow-state-dictionary", "src/workflow.ts", """
            const example = "enum SampleStatus { Ghost }";
            // enum CommentStatus { Ghost }
            export enum /* states */ OrderStatus {
                Open = "open,Paused,closed // literal }",
                Pending /* ,CommentGhost, */ = 'it\'s,Interrupted,still',
                Closed = "closed", // ,LineGhost,
            }
            """, ["OrderStatus.Closed", "OrderStatus.Open", "OrderStatus.Pending"]
        },
        {
            "screen-route-map", "web/links.js", """
            assert.doesNotMatch(html, /<img|<script|href=/u);
            const route = { path: "/features" };
            router.push("/details");
            const html = '<a href="/reports">Reports</a><a href=/plain?q=x>Plain</a>';
            router.push("/search?q=x");
            const query = { path: "/items?page=2" };
            const anchor = '<a href="/docs#top">Docs</a>';
            """, ["/details", "/docs", "/features", "/items", "/plain", "/reports", "/search"]
        },
    };

    [Theory]
    [MemberData(nameof(DoctorObservationContexts))]
    public void Discover_DoctorCandidatesRequireSourceContext(string kind, string path, string source, string[] expected)
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        repository.Replace(path, source);
        var services = new ServiceCollection();
        new ReferencesModule().RegisterServices(services);
        using var provider = services.BuildServiceProvider();
        var service = new ReferenceGovernanceService(new CisRepositoryContextResolver(),
            provider.GetServices<ICisReferenceProvider>().Where(item => item.Kind == kind));

        var discovered = service.Discover(repository.Path);

        Assert.Equal(0, discovered.ExitCode);
        var family = Assert.Single(discovered.Families);
        Assert.Equal(expected, family.Observations.Select(item => item.Identity).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal));
        Assert.All(family.Observations, item => Assert.True(item.Line > 0));
    }

    [Theory]
    [InlineData("export enum /* states */ OrderStatus { Open, Closed }")]
    [InlineData("export enum OrderStatus { Open, Closed }")]
    public void Assess_DiscoversStandaloneTypeScriptWorkflowEnum(string source)
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        repository.Replace("src/workflow.ts", source);
        using var services = ReferenceServices();
        var service = services.GetRequiredService<ReferenceGovernanceService>();

        var assessment = service.Assess(repository.Path);
        var workflow = Assert.Single(assessment.Families, family => family.Kind == "workflow-state-dictionary");
        Assert.Equal("required", workflow.Applicability);
        Assert.Equal("complete", workflow.Coverage);
        Assert.Equal(["OrderStatus.Closed", "OrderStatus.Open"], workflow.Facts.Select(fact => fact.Identity));
    }

    [Fact]
    public void Assess_DoesNotRequireWorkflowCoverageForUnrelatedScriptIdentifiers()
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        repository.Replace("src/workflow.ts", """
            const enumerated = true;
            if (enumerated) {} /[`]/.test('input');
            """);
        using var services = ReferenceServices();
        var service = services.GetRequiredService<ReferenceGovernanceService>();

        var assessment = service.Assess(repository.Path);
        var workflow = Assert.Single(assessment.Families, family => family.Kind == "workflow-state-dictionary");
        Assert.Equal("optional", workflow.Applicability);
        Assert.Equal("complete", workflow.Coverage);
        Assert.Empty(workflow.Facts);
    }

    [Theory]
    [InlineData("src/Workflow.cs", """
        public enum OrderStatus { Open }
        #if FEATURE
        public enum FeatureStatus { Hidden }
        #endif
        """, "unresolved C# preprocessor symbols", "OrderStatus.Open")]
    [InlineData("src/Workflow.cs", """
        public enum OrderStatus
        {
        #if FEATURE
            Hidden,
        #endif
            Open
        }
        """, "unresolved C# preprocessor symbols", "OrderStatus.Open")]
    [InlineData("src/Workflow.cs", """
        #if !FEATURE
        public enum OrderStatus { Open }
        #endif
        """, "unresolved C# preprocessor symbols", "OrderStatus.Open")]
    [InlineData("src/Workflow.cs", """
        #if FEATURE
        public enum FeatureStatus { Hidden }
        #endif
        """, "unresolved C# preprocessor symbols", null)]
    [InlineData("src/workflow.ts", """
        enum OrderStatus { Open = 1 }
        enum ComputedStatus { Some = classify(1, Ghost, 2), Closed = 2 }
        """, "outside the supported member forms", "OrderStatus.Open")]
    [InlineData("src/Workflow.cs", """
        #if FEATURE
        public enum Unrelated { One }
        #endif
        public enum OrderStatus { Open }
        """, null, "OrderStatus.Open")]
    [InlineData("src/Workflow.cs", """
        #if true
        public enum OrderStatus { Open }
        #endif
        """, null, "OrderStatus.Open")]
    [InlineData("src/Workflow.cs", """
        #define LOCAL
        #undef DISABLED
        #if LOCAL && (!DISABLED || EXTERNAL)
        public enum OrderStatus { Open }
        #else
        public enum ExcludedStatus { Hidden }
        #endif
        """, null, "OrderStatus.Open")]
    [InlineData("src/Workflow.cs", """
        #if false
        #if EXTERNAL
        public enum ExcludedStatus { Hidden }
        #endif
        #elif true
        public enum OrderStatus { Open }
        #endif
        """, null, "OrderStatus.Open")]
    [InlineData("src/workflow.ts", """
        const ratio = 8 / 2 / 2;
        const hasBacktick = /`/;
        const pattern = /[`\/]/u;
        const commentPattern = /enum FakeStatus { Hidden }/;
        if (ratio) /[`]/.test("input");
        enum OrderStatus { Open = 1 }
        """, null, "OrderStatus.Open")]
    [InlineData("src/workflow.ts", """
        if (true) {} /[`]/.test("input");
        enum OrderStatus { Open = 1 }
        """, "could not establish script token boundaries", "OrderStatus.Open")]
    [InlineData("src/Workflow.cs", "namespace Orders { public enum OrderStatus { Open } } namespace Billing { public enum OrderStatus { Open } }",
        "More than one workflow declaration has the same name within one source file", "OrderStatus.Open")]
    public void Assess_DistinguishesKnownWorkflowStatesFromIncompleteEnumCoverage(string path, string source,
        string? limitation, string? knownIdentity)
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        repository.Replace(path, source);
        using var services = ReferenceServices();
        var service = services.GetRequiredService<ReferenceGovernanceService>();

        foreach (var _ in Enumerable.Range(0, 2))
        {
            var assessment = service.Assess(repository.Path);
            var workflow = Assert.Single(assessment.Families, family => family.Kind == "workflow-state-dictionary");
            Assert.Equal("required", workflow.Applicability);
            Assert.Equal(limitation is null ? "complete" : "partial", workflow.Coverage);
            Assert.Equal(knownIdentity is null ? [] : new[] { knownIdentity }, workflow.Facts.Select(fact => fact.Identity));
            if (limitation is null)
                Assert.DoesNotContain(assessment.Findings, finding => finding.Kind == workflow.Kind && finding.Code == "CIS-DOC-MAINT-003");
            else
                Assert.Contains(assessment.Findings, finding => finding.Kind == workflow.Kind && finding.Code == "CIS-DOC-MAINT-003"
                    && finding.Message.Contains(limitation, StringComparison.Ordinal) && finding.Evidence.Contains(path));
        }
    }

    [Theory]
    [InlineData("Directory.Build.props", "directory-build")]
    [InlineData("build/Analyzers.targets", "analyzers")]
    public void SharedBuildPackageDeclarationsAreDiscoveredAndValidated(string path, string component)
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        repository.Replace(path, "<Project><ItemGroup><PackageReference Include=\"Example.Analyzer\" PrivateAssets=\"all\" /></ItemGroup></Project>");
        repository.Replace("Directory.Packages.props", "<Project><ItemGroup><PackageVersion Include=\"Unused.Optional\" Version=\"1.0.0\" /></ItemGroup></Project>");
        repository.Replace("docs/cis/references/package-catalogue.md", ReferenceRepository.Table("Package Catalogue",
            "Package | Component | Status | Evidence", $"Example.Analyzer | {component} | Verified | {path}"));
        var services = new ServiceCollection();
        new ReferencesModule().RegisterServices(services);
        using var provider = services.BuildServiceProvider();
        var service = new ReferenceGovernanceService(new CisRepositoryContextResolver(),
            provider.GetServices<ICisReferenceProvider>().Where(item => item.Kind == "package-catalogue"));
        var validation = service.Validate(repository.Path, strict: true);
        Assert.True(validation.ExitCode == 0, System.Text.Json.JsonSerializer.Serialize(validation.Diagnostics));
        var state = File.ReadAllText(System.IO.Path.Combine(repository.Path, ".cis", "local", "references", "inventory.json"));
        Assert.Contains($"Example.Analyzer@{component}", state, StringComparison.Ordinal);
        Assert.DoesNotContain("Unused.Optional", state, StringComparison.Ordinal);
        repository.Replace("docs/cis/references/package-catalogue.md", ReferenceRepository.Table("Package Catalogue",
            "Package | Component | Status | Evidence", "TODO | | Draft |"));
        Assert.Contains(service.Validate(repository.Path, strict: true).Diagnostics,
            diagnostic => diagnostic.Code == "CIS-REF-DRIFT-001" && diagnostic.Message.Contains("Example.Analyzer", StringComparison.Ordinal));
    }

    [Fact]
    public void Commands_AreRegistered()
    {
        using var application = new CisHostBuilder()
            .AddModule(new RepositoryModule())
            .AddModule(new ReferencesModule())
            .Build();
        Assert.Equal(0, application.Invoke(["references", "discover", "--help"]));
        Assert.Equal(0, application.Invoke(["references", "inventory", "--help"]));
        Assert.Equal(0, application.Invoke(["references", "validate", "--help"]));
        Assert.Equal(0, application.Invoke(["references", "reconcile", "--help"]));
        Assert.Equal(0, application.Invoke(["references", "diff", "--help"]));
        Assert.Equal(0, application.Invoke(["references", "source", "import", "--help"]));
        Assert.Equal(0, application.Invoke(["references", "source", "build", "--help"]));
        Assert.Equal(0, application.Invoke(["references", "source", "status", "--help"]));
        Assert.Equal(0, application.Invoke(["references", "source", "accept", "--help"]));
    }

    [Fact]
    public void Discover_CorrelatesMultipleReferenceFamiliesAndIsIdempotent()
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        using var application = new CisHostBuilder()
            .AddModule(new RepositoryModule())
            .AddModule(new ReferencesModule())
            .Build();

        Assert.Equal(0, application.Invoke(["references", "discover", "--repo", repository.Path, "--format", "agent"]));
        var statePath = System.IO.Path.Combine(repository.Path, ".cis", "local", "references", "inventory.json");
        Assert.True(File.Exists(statePath));
        var first = File.ReadAllText(statePath);
        Assert.Equal(0, application.Invoke(["references", "discover", "--repo", repository.Path, "--format", "agent"]));
        var second = File.ReadAllText(statePath);
        Assert.Equal(first, second);
        Assert.Contains("PERM-LISTS-READ", first, StringComparison.Ordinal);
        Assert.Contains("CreateListCommand", first, StringComparison.Ordinal);
        Assert.Contains("ListCreatedEvent", first, StringComparison.Ordinal);
        Assert.Contains("Features:MaximumLists", first, StringComparison.Ordinal);
        Assert.DoesNotContain("schema_version", first, StringComparison.Ordinal);
        Assert.DoesNotContain("documentation_root", first, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateStrict_RejectsUndeclaredSourceIdentity()
    {
        using var repository = ReferenceRepository.Create(aligned: false);
        using var application = new CisHostBuilder()
            .AddModule(new RepositoryModule())
            .AddModule(new ReferencesModule())
            .Build();

        Assert.Equal(5, application.Invoke(["references", "validate", "--repo", repository.Path, "--strict", "--format", "agent"]));
        var state = File.ReadAllText(System.IO.Path.Combine(repository.Path, ".cis", "local", "references", "inventory.json"));
        Assert.Contains("PERM-LISTS-DELETE", state, StringComparison.Ordinal);
        Assert.Contains("\"canonicalDeclared\": false", state, StringComparison.Ordinal);
    }

    [Fact]
    public void Diff_ReportsCanonicalAndUnaccompaniedSourceChanges()
    {
        using var repository = ReferenceRepository.Create(aligned: true, initializeGit: true);
        repository.Append("src/ListFeature.cs", "\n[Authorize(Policy = \"PERM-LISTS-DELETE\")] public void Delete() { }\n");
        using var application = new CisHostBuilder()
            .AddModule(new RepositoryModule())
            .AddModule(new ReferencesModule())
            .Build();

        Assert.Equal(0, application.Invoke(["references", "diff", "--repo", repository.Path, "--base", "HEAD", "--format", "agent"]));
    }

    [Fact]
    public void Diff_ComparesSemanticPackagePropertiesAndIgnoresLineMovement()
    {
        using var repository = ReferenceRepository.Create(aligned: true, initializeGit: true);
        const string project = "src/example.csproj";
        const string v1 = """<Project><ItemGroup><PackageReference Include="Example.Client" Version="1.0.0" /></ItemGroup></Project>""";
        repository.Replace(project, v1);
        repository.Commit("Add project");
        using var services = ReferenceServices();
        var service = services.GetRequiredService<ReferenceGovernanceService>();

        repository.Replace(project, "\n" + v1);
        Assert.DoesNotContain(service.Diff(repository.Path, "HEAD").Changes, change => change.Change.StartsWith("source-", StringComparison.Ordinal));

        repository.Replace(project, v1.Replace("1.0.0", "2.0.0", StringComparison.Ordinal));
        var diff = service.Diff(repository.Path, "HEAD");
        Assert.Equal(0, diff.ExitCode);
        Assert.Contains(diff.Changes, change => change.Kind == "package-catalogue" && change.Change == "source-changed"
            && change.Identity == "Example.Client@example");
        Assert.Contains(diff.Diagnostics, item => item.Code == "CIS-REF-DIFF-003");
        var changed = Assert.IsAssignableFrom<IReadOnlySet<string>>(service.ChangedFamilies(repository.Path, "HEAD"));
        Assert.Contains("package-catalogue", changed);
        Assert.DoesNotContain("configuration-dictionary", changed);
        Assert.False(File.Exists(System.IO.Path.Combine(repository.Path, ".cis", "local", "references", "inventory.json")));
    }

    [Fact]
    public void ChangedFamilies_DistinguishesLaunchCodeFromRecordAndPhysicalSchemaChanges()
    {
        using var repository = ReferenceRepository.Create(aligned: true, initializeGit: true);
        const string model = "src/Launcher.cs";
        const string original = "record LaunchRecord(int Id); class Launcher { void Run() { Start(); } }";
        const string sql = "src/Setup.cs";
        const string setup = "record SetupRecord(int Id); class Setup { string Create() => \"CREATE TABLE sample (id int)\"; }";
        repository.Replace(model, original);
        repository.Replace(sql, setup);
        repository.Commit("Add records and an embedded schema");
        using var services = ReferenceServices();
        var service = services.GetRequiredService<ReferenceGovernanceService>();

        repository.Replace(model, original.Replace("Start();", "Protect(); Start();", StringComparison.Ordinal));
        var affected = Assert.IsAssignableFrom<IReadOnlySet<string>>(service.ChangedFamilies(repository.Path, "HEAD"));
        Assert.DoesNotContain("data-dictionary", affected);
        Assert.DoesNotContain("erd", affected);

        repository.Replace(model, original.Replace("int Id", "long Id", StringComparison.Ordinal));
        Assert.Contains("data-dictionary", service.ChangedFamilies(repository.Path, "HEAD")!);
        repository.Replace(model, original);
        repository.Replace(sql, setup.Replace("id int", "id bigint", StringComparison.Ordinal));
        var schema = Assert.IsAssignableFrom<IReadOnlySet<string>>(service.ChangedFamilies(repository.Path, "HEAD"));
        Assert.Contains("data-dictionary", schema);
        Assert.Contains("erd", schema);
    }

    [Fact]
    public void Assess_DoesNotTreatRepositoryPoliciesAsApplicationFacts()
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        File.Delete(System.IO.Path.Combine(repository.Path, "appsettings.json"));
        repository.Replace(".cis/schema-targets.json", """{"permission":"PERM-POLICY-ONLY"}""");
        using var services = ReferenceServices();
        var service = services.GetRequiredService<ICisReferenceAssessment>();
        var result = service.Assess(repository.Path);
        var config = Assert.Single(result.Families, family => family.Kind == "configuration-dictionary");
        Assert.Empty(config.Facts);
        Assert.DoesNotContain(result.Families.SelectMany(family => family.Facts), fact => fact.Identity == "PERM-POLICY-ONLY");
        Assert.Contains(".cis/schema-targets.json", Assert.Single(result.Families, family => family.Kind == "erd").SourcePaths);
    }

    [Fact]
    public void AdditivePathsPreserveManagedReferenceAndDirectToRefresh()
    {
        using var repository = ReferenceRepository.CreateEmpty();
        repository.Replace("data/schema.sql", "CREATE TABLE stock.item (id bigint PRIMARY KEY);");
        using var services = ReferenceServices();
        var initializer = services.GetRequiredService<RepositoryInitializer>();
        Assert.Equal(0, initializer.Initialize(new(repository.Path, "docs/cis", DryRun: false, Confirmed: true)).ExitCode);
        repository.Replace("src/Example/Example.csproj", """<Project Sdk="Microsoft.NET.Sdk" />""");
        repository.Replace("src/Example/appsettings.json", """{"Features":{"Original":true}}""");
        Assert.Empty(initializer.PrepareObservedReferences(repository.Path).Errors);
        const string relativePath = "docs/cis/references/configuration-dictionary.md";
        var path = System.IO.Path.Combine(repository.Path, relativePath);
        var original = File.ReadAllText(path).ReplaceLineEndings("\n");
        var table = original.IndexOf("\n|", StringComparison.Ordinal);
        Assert.True(table >= 0);
        var body = original[table..] + "\n";
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
        var managed = original[..table] + $"\n<!-- cis:documentation-maintenance:v1 sha256={digest} -->{body}<!-- cis:documentation-maintenance:end -->\n";
        repository.Replace(relativePath, managed);
        repository.Replace("src/Example/appsettings.json", """{"Features":{"Original":true,"Added":true}}""");

        var references = services.GetRequiredService<ReferenceGovernanceService>();
        var reconcile = references.Reconcile(repository.Path, ["configuration-dictionary"], yes: true);
        Assert.Equal(5, reconcile.ExitCode);
        Assert.Contains(reconcile.Diagnostics, item => item.Contains("cis docs refresh", StringComparison.Ordinal));
        var preparation = initializer.PrepareObservedReferences(repository.Path);
        Assert.Empty(preparation.Errors);
        Assert.Contains(preparation.Warnings, item => item.Contains(relativePath, StringComparison.Ordinal) && item.Contains("cis docs refresh", StringComparison.Ordinal));
        var preview = initializer.Initialize(new(repository.Path, "docs/cis", DryRun: true, Confirmed: false, Examples: "off"));
        Assert.DoesNotContain(preview.Collisions, item => item.Contains(relativePath, StringComparison.Ordinal));
        Assert.DoesNotContain(relativePath, preview.FilesToUpdate);
        Assert.Contains(relativePath, preview.RetainedPaths);
        Assert.Equal(managed, File.ReadAllText(path));
    }

    [Fact]
    public void Assess_ReportsRequiredPhysicalFactsEvenWithoutCanonicalArtifacts()
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        repository.Replace("data/schema.sql", "CREATE TABLE stock.item (id bigint PRIMARY KEY, label text NOT NULL);");
        using var services = ReferenceServices();
        var service = services.GetRequiredService<ReferenceGovernanceService>();
        var initial = service.Assess(repository.Path);
        var erd = Assert.Single(initial.Families, family => family.Kind == "erd");
        var data = Assert.Single(initial.Families, family => family.Kind == "data-dictionary");
        Assert.Equal("required", erd.Applicability);
        Assert.Equal("complete", erd.Coverage);
        Assert.False(erd.CanonicalAvailable);
        Assert.Equal("table", Assert.Single(erd.Facts).Properties!["factKind"]);
        Assert.Contains(data.Facts, fact => fact.Properties?.GetValueOrDefault("column") == "label"
            && fact.Properties!.GetValueOrDefault("nullable") == "false");
        Assert.False(File.Exists(System.IO.Path.Combine(repository.Path, ".cis", "local", "references", "inventory.json")));

        var validation = service.Validate(repository.Path, strict: true);
        Assert.Equal(5, validation.ExitCode);
        Assert.Contains(validation.Diagnostics, item => item.Code == "CIS-DOC-MAINT-004" && item.Kind == "erd");
    }

    [Fact]
    public void Initialize_SeedsStandaloneSqlWithoutAnOrmPackage()
    {
        using var repository = ReferenceRepository.CreateEmpty();
        repository.Replace("data/schema.sql", "CREATE TABLE stock.item (id bigint PRIMARY KEY, label text NOT NULL);");
        using var services = ReferenceServices();
        var initializer = services.GetRequiredService<RepositoryInitializer>();
        var result = initializer.Initialize(new(repository.Path, "docs/cis", DryRun: false, Confirmed: true));

        Assert.Equal(0, result.ExitCode);
        Assert.True(result.Applied);
        Assert.Contains(result.Classification!.Components, item => item.Capabilities.Contains("persistence", StringComparer.Ordinal));
        var erd = File.ReadAllText(System.IO.Path.Combine(repository.Path, "docs", "cis", "references", "erd.md"));
        var data = File.ReadAllText(System.IO.Path.Combine(repository.Path, "docs", "cis", "references", "data-dictionary.md"));
        Assert.Contains("/standalone/stock/item", erd, StringComparison.Ordinal);
        Assert.Contains("No physical relationships are declared in this target.", erd, StringComparison.Ordinal);
        Assert.Contains("| label | text | yes |", data, StringComparison.Ordinal);
    }

    [Fact]
    public void Assess_PreservesExistingTypeOrmMappingsAndShowsTheirCoverageLimit()
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        repository.Replace("src/stock.ts", """
            import { Entity, Column, ManyToOne } from 'typeorm';
            @Entity()
            class Stock {
                @Column({type: 'text', nullable: true})
                code: string;
                @ManyToOne(() => Warehouse)
                warehouse: Warehouse;
            }
            """);
        using var services = ReferenceServices();
        var service = services.GetRequiredService<ICisReferenceAssessment>();
        var result = service.Assess(repository.Path);
        var erd = Assert.Single(result.Families, family => family.Kind == "erd");
        var data = Assert.Single(result.Families, family => family.Kind == "data-dictionary");
        Assert.Equal("required", erd.Applicability);
        Assert.Equal("partial", erd.Coverage);
        Assert.Equal("ManyToOne", Assert.Single(erd.Facts).Properties!["mappingKind"]);
        Assert.Equal("true", Assert.Single(data.Facts).Properties!["mapping:nullable"]);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Assess_TracksExplicitTrackedExportBasisAndDoesNotTreatFileMembershipAsOrmCoverage(string lineEnding)
    {
        using var repository = ReferenceRepository.Create(aligned: true, initializeGit: true);
        const string modelPath = "db/Schema.cs";
        const string optionsPath = "db/migration-options.yml";
        const string exportPath = "db/schema.schema-export.json";
        var model = """
            namespace Demo;
            class Schema {
                DbSet<Audit> Audits { get; set; }
                string Install() => "CREATE TABLE stock.item (id int);";
            }
            """.ReplaceLineEndings(lineEnding);
        const string options = "target: stock";
        repository.Replace(modelPath, model);
        repository.Replace(optionsPath, options);
        repository.Replace("db/unrelated.yml", "sample: true");
        repository.Replace(".cis/schema-targets.json", """
            {"schemaVersion":1,"targets":[{"id":"sample","defaultSchema":"stock","sources":[
                {"path":"db/Schema.cs","format":"csharp","method":"Demo.Schema.Install"}
            ]}]}
            """);
        using var services = ReferenceServices();
        var service = services.GetRequiredService<ReferenceGovernanceService>();
        var partial = AssessErd();
        Assert.Equal("partial", partial.Coverage);
        Assert.Contains(partial.Facts, item => item.Properties?.GetValueOrDefault("table") == "item");

        repository.Replace(".cis/schema-targets.json", """
            {"schemaVersion":1,"targets":[{"id":"sample","defaultSchema":"stock","sources":[
                {"path":"db/schema.schema-export.json","format":"export"}
            ]}]}
            """);
        repository.Replace(exportPath, JsonSerializer.Serialize(new
        {
            schemaVersion = 1, target = "sample", generator = "fixture",
            sourceDigests = new Dictionary<string, string> { [modelPath] = Digest(model), [optionsPath] = Digest(options) },
            sql = "CREATE TABLE stock.item (id int); CREATE TABLE stock.audit (id int);",
        }));
        repository.Commit("export and declared basis");
        var complete = AssessErd();
        Assert.Equal("complete", complete.Coverage);
        Assert.Contains(optionsPath, complete.SourcePaths);
        Assert.DoesNotContain("db/unrelated.yml", complete.SourcePaths);
        Assert.Contains(complete.Facts, item => item.Properties?.GetValueOrDefault("table") == "audit");

        repository.Replace(optionsPath, "target: other");
        var stale = AssessErd();
        Assert.NotEqual("complete", stale.Coverage);
        Assert.DoesNotContain(stale.Facts, item => item.Properties?.GetValueOrDefault("table") == "audit");
        Assert.Contains("erd", service.ChangedFamilies(repository.Path, "HEAD")!);

        CisReferenceFamilyAssessment AssessErd() => Assert.Single(service.Assess(repository.Path).Families, item => item.Kind == "erd");
        static string Digest(string content)
            => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content.ReplaceLineEndings("\n"))));
    }

    [Fact]
    public void Assess_DistinguishesTypeOrmModulesAndAcceptsTheSeederSourceExtensions()
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        const string source = """
            import { Entity, Column } from 'typeorm';
            @Entity()
            class Item {
                @Column()
                code: string;
            }
            """;
        repository.Replace("billing/Item.mjs", source);
        repository.Replace("stock/Item.cjs", source);
        using var services = ReferenceServices();
        var service = services.GetRequiredService<ICisReferenceAssessment>();
        var data = Assert.Single(service.Assess(repository.Path).Families, family => family.Kind == "data-dictionary");
        Assert.Equal("partial", data.Coverage);
        Assert.Equal(["billing/Item.mjs", "stock/Item.cjs"], data.SourcePaths);
        Assert.Equal(2, data.Facts.Select(item => item.Identity).Distinct(StringComparer.Ordinal).Count());
        Assert.All(data.Facts, item => Assert.Contains("Item.code", item.Aliases));
    }

    [Fact]
    public void ChangedFamilies_PreservesLeadingSpacesInGitSourcePaths()
    {
        using var repository = ReferenceRepository.Create(aligned: true, initializeGit: true);
        const string relativePath = " schema.sql";
        const string sql = "CREATE TABLE stock.item (id int);";
        repository.Replace(relativePath, sql);
        repository.Commit("schema with leading space");
        using var services = ReferenceServices();
        var service = services.GetRequiredService<ReferenceGovernanceService>();

        var assessment = service.Assess(repository.Path);
        var baseline = Assert.Single(assessment.Families, item => item.Kind == "erd");
        Assert.True(baseline.SourcePaths.SequenceEqual([relativePath]), JsonSerializer.Serialize(assessment));
        repository.Replace(relativePath, sql + "\n-- update the source basis without changing its facts");
        var current = Assert.Single(service.Assess(repository.Path).Families, item => item.Kind == "erd");
        Assert.Equal(baseline.SemanticDigest, current.SemanticDigest);
        Assert.NotEqual(baseline.SourceDigest, current.SourceDigest);
        Assert.Contains("erd", service.ChangedFamilies(repository.Path, "HEAD")!);
    }

    [Fact]
    public void ChangedFamilies_VerifiesExportBasisAgainstTheCommittedBlobWhenAnEditIsRestored()
    {
        using var repository = ReferenceRepository.Create(aligned: true, initializeGit: true);
        const string optionsPath = "db/migration-options.yml";
        const string afterOptions = "z/after-options.txt";
        const string options = "target: stock";
        repository.Replace(optionsPath, options);
        repository.Replace(afterOptions, "");
        repository.Replace(".cis/schema-targets.json", """
            {"schemaVersion":1,"targets":[{"id":"sample","sources":[
                {"path":"db/schema.schema-export.json","format":"export"}
            ]}]}
            """);
        repository.Replace("db/schema.schema-export.json", JsonSerializer.Serialize(new
        {
            schemaVersion = 1, target = "sample", generator = "fixture",
            sourceDigests = new Dictionary<string, string> { [optionsPath] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(options))) },
            sql = "CREATE TABLE stock.item (id int);",
        }));
        repository.Commit("export and basis");

        using var services = ReferenceServices();
        var restored = false;
        var observer = new RecordingReferenceProvider("test-source-probe", path =>
        {
            // ReadSources visits files in path order, with this marker following the edit.
            if (path == afterOptions && !restored)
            {
                repository.Replace(optionsPath, options);
                restored = true;
            }
            return path == optionsPath;
        });
        var service = new ReferenceGovernanceService(services.GetRequiredService<ICisRepositoryContextResolver>(),
            services.GetServices<ICisReferenceProvider>().Where(item => item.Kind is "erd" or "data-dictionary").Append(observer),
            schema: services.GetRequiredService<ICisSchemaReferenceProvider>());

        repository.Replace(optionsPath, "target: transient");
        var affected = service.ChangedFamilies(repository.Path, "HEAD");

        Assert.True(restored);
        Assert.Equal(options, File.ReadAllText(Path.Combine(repository.Path, optionsPath)));
        Assert.Contains("erd", affected!);
        Assert.Contains("data-dictionary", affected!);
    }

    [Fact]
    public void Initialize_PreservesCaseSensitiveFieldsAndSeparatesSyntheticTableRows()
    {
        using var repository = ReferenceRepository.CreateEmpty();
        repository.Replace("schema.sql", """CREATE TABLE demo (id integer, "ID" integer, "(table)" integer, "column:%28table%29" integer);""");
        using var services = ReferenceServices();
        var initialized = services.GetRequiredService<RepositoryInitializer>()
            .Initialize(new(repository.Path, "docs/cis", DryRun: false, Confirmed: true));

        Assert.Equal(0, initialized.ExitCode);
        var text = File.ReadAllText(Path.Combine(repository.Path, "docs/cis/references/data-dictionary.md"));
        Assert.Contains("| (table) | table |", text, StringComparison.Ordinal);
        Assert.Contains("| id | integer |", text, StringComparison.Ordinal);
        Assert.Contains("| ID | integer |", text, StringComparison.Ordinal);
        Assert.Contains("| column:%28table%29 | integer |", text, StringComparison.Ordinal);
        Assert.Contains("| column:column%3A%2528table%2529 | integer |", text, StringComparison.Ordinal);
        var family = Assert.Single(services.GetRequiredService<ReferenceGovernanceService>().Discover(repository.Path).Families,
            item => item.Kind == "data-dictionary");
        var table = Assert.Single(family.Observations, item => item.Properties?.GetValueOrDefault("factKind") == "table");
        Assert.EndsWith("/standalone/public/demo", table.Identity, StringComparison.Ordinal);
        var identities = new[]
        {
            table.Identity,
            table.Identity + "/column/%49%44",
            table.Identity + "/column/%28table%29",
            table.Identity + "/column/column%3A%2528table%2529",
            table.Identity + "/column/id",
        };
        Assert.Equal(identities.Order(StringComparer.Ordinal), family.Observations.Select(item => item.Identity).Order(StringComparer.Ordinal));
        Assert.All(family.Observations, item => Assert.True(item.CanonicalDeclared, item.Identity));
    }

    [Fact]
    public void Initialize_PreservesTypeOrmRelationshipNamedEntityInTheDiagram()
    {
        using var repository = ReferenceRepository.CreateEmpty();
        repository.Replace("package.json", """{"name":"shop","dependencies":{"typeorm":"0.3.20"}}""");
        repository.Replace("src/Order.ts", """
            import { Entity, ManyToOne } from 'typeorm';
            @Entity()
            class Order {
                @ManyToOne(() => Item)
                entity: Item;
            }
            """);
        using var services = ReferenceServices();
        var initialized = services.GetRequiredService<RepositoryInitializer>()
            .Initialize(new(repository.Path, "docs/cis", DryRun: false, Confirmed: true));

        Assert.Equal(0, initialized.ExitCode);
        var directory = Path.Combine(repository.Path, "docs/cis/references");
        var diagram = Assert.Single(Directory.GetFiles(Path.Combine(directory, "erd-diagrams"), "*.svg"));
        var svg = File.ReadAllText(diagram);
        Assert.Contains("Order", svg, StringComparison.Ordinal);
        Assert.Contains("Item", svg, StringComparison.Ordinal);
        Assert.Contains("entity", svg, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("src/contract.json", "{\"openapi\":\"3.1.0\",\"paths\":{}}")]
    [InlineData("src/contract.yaml", "\"openapi\": '3.1.0'\n'paths': {}\n")]
    [InlineData("src/contract.yaml", "openapi: 3.0.3\npaths: # Endpoints\n  /items: {}\n")]
    [InlineData("src/contract.yaml", "openapi: 3.1.0\nwebhooks:\n  events: {}\n")]
    [InlineData("src/contract.json", "{\"openapi\":\"3.1.0\",\"webhooks\":{}}")]
    [InlineData("src/contract.json", "{\"swagger\":\"2.0\",\"paths\":{}}")]
    public void Assess_RequiresDeclaredOpenApiEvenWhenNoOperationFactsAreAvailable(string path, string contract)
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        repository.Replace("src/openapi.json", """{"name":"just a filename"}""");
        using var services = ReferenceServices();
        var service = services.GetRequiredService<ICisReferenceAssessment>();
        repository.Replace("src/swaggertest.json", """{"swagger":"2.01","paths":{}}""");
        repository.Replace("src/webhooktest.json", """{"openapi":"3.0.3","webhooks":{}}""");
        Assert.DoesNotContain(service.Assess(repository.Path).Families, family => family.Kind == "api-dictionary");

        repository.Replace(path, contract);
        var api = Assert.Single(service.Assess(repository.Path).Families, family => family.Kind == "api-dictionary");
        Assert.Equal("required", api.Applicability);
        Assert.Equal("unsupported", api.Coverage);
        Assert.Empty(api.Facts);
        Assert.Equal(path, Assert.Single(api.SourcePaths));
    }

    [Fact]
    public void ApiDictionary_ValidatesAndDiffsCanonicalEntriesWithoutAnOpenApiDeclaration()
    {
        using var repository = ReferenceRepository.Create(aligned: true, initializeGit: true);
        using var services = ReferenceServices();
        var service = new ReferenceGovernanceService(services.GetRequiredService<ICisRepositoryContextResolver>(),
            services.GetServices<ICisReferenceProvider>().Where(item => item.Kind == "api-dictionary"));
        var table = ReferenceRepository.Table("API Dictionary", "API ID | Status | Evidence", "list-items | Active | src/ListFeature.cs");
        const string path = "docs/cis/references/api-dictionary.md";
        repository.Replace(path, table);
        repository.Commit("record manually governed endpoint");
        Assert.Equal(0, service.Validate(repository.Path, strict: true, refresh: true).ExitCode);

        repository.Replace(path, table + "| list-items | Active | src/missing.cs |\n");
        var validation = service.Validate(repository.Path, strict: true, refresh: true);
        Assert.Contains(validation.Diagnostics, item => item.Kind == "api-dictionary" && item.Code == "CIS-REF-CANON-001");
        Assert.Contains(validation.Diagnostics, item => item.Kind == "api-dictionary" && item.Code == "CIS-REF-EVIDENCE-001");

        repository.Replace(path, ReferenceRepository.Table("API Dictionary", "API ID | Status | Evidence", "get-items | Active | src/ListFeature.cs"));
        var comparison = service.Diff(repository.Path, "HEAD");
        Assert.Contains(comparison.Changes, item => item.Kind == "api-dictionary" && item.Identity == "get-items");
    }

    [Fact]
    public void ChangedFamilies_KeepsFailedExtractionInScopeWhenTheManifestChanges()
    {
        using var repository = ReferenceRepository.Create(aligned: true, initializeGit: true);
        repository.Replace("app/package.json", "{ broken");
        repository.Commit("record malformed manifest");
        using var services = ReferenceServices();
        var service = services.GetRequiredService<ICisReferenceAssessment>();
        repository.Replace("app/package.json", "{ still broken");

        Assert.Contains("package-catalogue", service.ChangedFamilies(repository.Path, "HEAD")!);
        Assert.Contains(service.Assess(repository.Path).Findings, item => item.Kind == "package-catalogue" && item.Code == "CIS-DOC-MAINT-010");
    }

    [Fact]
    public void Assess_ReusesUnchangedProvidersAndRechecksChangedFilesByContent()
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        using var services = ReferenceServices();
        var service = services.GetRequiredService<ICisReferenceAssessment>();
        var initial = service.Assess(repository.Path);
        repository.Replace("appsettings.json", """{"Features":{"MaximumLists":"ten"}}""");
        var second = service.Assess(repository.Path);
        var before = Assert.Single(initial.Families, family => family.Kind == "configuration-dictionary");
        var after = Assert.Single(second.Families, family => family.Kind == "configuration-dictionary");
        Assert.NotEqual(before.SemanticDigest, after.SemanticDigest);
        Assert.Equal(1, after.ExaminedSources);
        Assert.True(after.ReusedSources > 0);
        Assert.DoesNotContain(after.Facts.SelectMany(item => item.Properties?.Values ?? []), value => value == "ten");
        var permissions = Assert.Single(second.Families, family => family.Kind == "permissions-dictionary");
        Assert.Equal(1, permissions.ExaminedSources);
        Assert.True(permissions.ReusedSources > 0);
    }

    [Fact]
    public void Assess_ReusesPersistedFactsInFreshServicesAndFallsBackOnCorruption()
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        repository.Replace("data/schema.sql", "CREATE TABLE stock.item (id bigint PRIMARY KEY);");
        var path = Path.Combine(repository.Path, ".cis", "local", "references", "extraction-cache.json");
        CisReferenceFamilyAssessment Cold(string kind)
        {
            using var services = ReferenceServices();
            var assessment = services.GetRequiredService<ICisReferenceAssessment>().Assess(repository.Path);
            return Assert.Single(assessment.Families, family => family.Kind == kind);
        }

        using (var services = ReferenceServices())
        {
            var assessment = services.GetRequiredService<ICisReferenceAssessment>();
            var first = assessment.Assess(repository.Path);
            Assert.All(first.Families, family => Assert.Equal(0, family.ReusedSources));
            Assert.False(File.Exists(path));
            assessment.PersistReusableAssessment(repository.Path);
        }

        var persisted = File.ReadAllText(path);
        var warm = Cold("configuration-dictionary");
        Assert.Equal(0, warm.ExaminedSources);
        Assert.True(warm.ReusedSources > 0);
        Assert.Equal(0, Cold("erd").ExaminedSources);

        var input = Path.Combine(repository.Path, "appsettings.json");
        var timestamp = File.GetLastWriteTimeUtc(input);
        repository.Replace("appsettings.json", """{"Features":{"MaximumLists":"ten"}}""");
        File.SetLastWriteTimeUtc(input, timestamp);
        var changed = Cold("configuration-dictionary");
        Assert.Equal(1, changed.ExaminedSources);
        Assert.True(changed.ReusedSources > 0);
        Assert.NotEqual(warm.SemanticDigest, changed.SemanticDigest);
        Assert.Equal(persisted, File.ReadAllText(path));

        var damaged = persisted.Replace("\"repositoryId\":\"references-fixture\"", "\"repositoryId\":\"unrelated\"", StringComparison.Ordinal);
        Assert.NotEqual(persisted, damaged);
        File.WriteAllText(path, damaged);
        var recovered = Cold("configuration-dictionary");
        Assert.Equal(0, recovered.ReusedSources);
        Assert.Equal(changed.SemanticDigest, recovered.SemanticDigest);
        Assert.Equal(damaged, File.ReadAllText(path));
    }

    private static ServiceProvider ReferenceServices()
    {
        var services = new ServiceCollection();
        new RepositoryModule().RegisterServices(services);
        new ReferencesModule().RegisterServices(services);
        return services.BuildServiceProvider();
    }

    [Fact]
    public void Reconcile_IsConfirmedAdditiveAndMakesSupportedDriftStrictlyValid()
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        repository.Replace("docs/cis/references/configuration-dictionary.md", ReferenceRepository.Table("Configuration Dictionary",
            "Name | Path | Allowed values | Refresh class | Owner | Sensitive | Description | Status | Evidence",
            "Features:MaximumLists | appsettings.json#Features:MaximumLists | integer | startup | maintainer | no | limit | Active | appsettings.json"));
        repository.Append("src/ListFeature.cs", "\nvar endpoint = Environment.GetEnvironmentVariable(\"CIS_NEW_ENDPOINT\");\n");
        using var application = new CisHostBuilder().AddModule(new RepositoryModule()).AddModule(new ReferencesModule()).Build();

        Assert.Equal(3, application.Invoke(["references", "reconcile", "--repo", repository.Path, "--kind", "configuration-dictionary", "--format", "agent"]));
        Assert.Equal(0, application.Invoke(["references", "reconcile", "--repo", repository.Path, "--kind", "configuration-dictionary", "--yes", "--format", "agent"]));
        Assert.Contains("CIS_NEW_ENDPOINT", File.ReadAllText(System.IO.Path.Combine(repository.Path, "docs", "cis", "references", "configuration-dictionary.md")), StringComparison.Ordinal);
        Assert.Equal(0, application.Invoke(["references", "validate", "--repo", repository.Path, "--strict", "--format", "agent"]));
    }

    [Fact]
    public void Reconcile_AddsPhysicalRowsToTheRecognizedTableInDestinationColumnOrder()
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        repository.Replace(".cis/schema-targets.json", """
            {"schemaVersion":1,"targets":[{"id":"sample","sources":[{"path":"schema.sql","format":"sql"}]}]}
            """);
        repository.Replace("schema.sql", """
            CREATE TABLE parent (id int PRIMARY KEY);
            CREATE TABLE child (parent_id int NOT NULL);
            ALTER TABLE child ADD CONSTRAINT child_parent FOREIGN KEY (parent_id) REFERENCES parent (id) NOT VALID;
            """);
        const string erdPath = "docs/cis/references/erd.md";
        var preliminary = ReferenceRepository.Table("Notes", "Term | Definition", "Unrelated | Do not edit");
        repository.Replace(erdPath, preliminary + "\n" + ReferenceRepository.Table("ERD",
            "Relationship | Entity | Target | Repository | Cardinality | Owner | Status | Evidence",
            "TODO | TODO | TODO | TODO | TODO | TODO | Draft | TODO"));
        using var services = ReferenceServices();
        var service = services.GetRequiredService<ReferenceGovernanceService>();
        var reconciled = service.Reconcile(repository.Path, ["erd"], yes: true);

        Assert.True(reconciled.ExitCode == 0, string.Join("\n", reconciled.Diagnostics));
        Assert.Equal(3, reconciled.Added);
        var text = File.ReadAllText(Path.Combine(repository.Path, erdPath));
        Assert.StartsWith(preliminary, text, StringComparison.Ordinal);
        Assert.Contains("| foreign-key child_parent | postgresql/", text, StringComparison.Ordinal);
        Assert.Contains("| references-fixture | 0..1 to 0..many (not validated) |", text, StringComparison.Ordinal);
        var family = Assert.Single(service.Discover(repository.Path).Families, item => item.Kind == "erd");
        Assert.All(family.Observations, item => Assert.True(item.CanonicalDeclared, item.Identity));
        Assert.Equal("unchanged", service.Reconcile(repository.Path, ["erd"], yes: true).Status);
    }

    [Fact]
    public void Discover_IgnoresCisInternalManifestAndReconcileSupportsScreenRoutes()
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        repository.Replace(".cis/starter-manifest.yml", "definition: STATE-INTERNAL-MANIFEST\n");
        repository.Replace("docs/cis/internal.md", "Internal canonical identifier STATE-DOCUMENTATION-ONLY.\n");
        repository.Replace("web/app/page.tsx", "export default function Page() { return null; }\n");
        repository.Replace("web/package.json", "{\"name\":\"sample-web\",\"dependencies\":{\"next\":\"16.0.0\"}}\n");
        repository.Replace("docs/cis/references/package-catalogue.md", ReferenceRepository.Table("Package Catalogue",
            "Package | Component | Purpose | Version policy | Dependency class | Status | Evidence",
            "next | sample-web | runtime | pinned | dependency | Draft | web/package.json"));
        repository.Replace("docs/cis/references/screen-route-map.md", ReferenceRepository.Table("Screen Route Map",
            "Screen or route | Component | Platform | Access / permission | Destination | Status | Evidence | Notes",
            "TODO | TODO | web | TODO | TODO | Draft | TODO | TODO"));
        using var application = new CisHostBuilder().AddModule(new RepositoryModule()).AddModule(new ReferencesModule()).Build();

        Assert.Equal(0, application.Invoke(["references", "discover", "--repo", repository.Path, "--format", "agent"]));
        var state = File.ReadAllText(System.IO.Path.Combine(repository.Path, ".cis", "local", "references", "inventory.json"));
        Assert.DoesNotContain("STATE-INTERNAL-MANIFEST", state, StringComparison.Ordinal);
        Assert.DoesNotContain("STATE-DOCUMENTATION-ONLY", state, StringComparison.Ordinal);
        Assert.Contains("\"identity\": \"/\"", state, StringComparison.Ordinal);
        Assert.Contains("\"canonicalIdentity\": \"next@sample-web\"", state, StringComparison.Ordinal);
        Assert.Equal(0, application.Invoke(["references", "reconcile", "--repo", repository.Path,
            "--kind", "screen-route-map", "--yes", "--format", "agent"]));
        var routes = File.ReadAllText(System.IO.Path.Combine(repository.Path, "docs", "cis", "references", "screen-route-map.md"));
        Assert.Contains("| / | web | web | application-defined | / | Active | web/app/page.tsx:1 |", routes, StringComparison.Ordinal);
    }

    [Fact]
    public void Discover_PrunesGeneratedArtifactTreesBeforeSourceEnumeration()
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        string[] generatedRoots = [".github/copilot-runtime", "tmp", "temp", ".tmp", ".temp", ".cache",
            "__pycache__", ".pytest_cache", ".mypy_cache", ".ruff_cache", ".stryker-tmp",
            "TestResults", "test-results", "playwright-report", "blob-report", "src/nested/.cache"];
        foreach (var root in generatedRoots)
            repository.Replace($"{root}/Generated.cs", "[Authorize(Policy = \"PERM-CACHE-ONLY\")] public sealed record CachedCommand;");
        repository.Replace(".github/scripts/Check.cs", "[Authorize(Policy = \"PERM-SCRIPT-REAL\")] public sealed record RealCommand;");
        repository.Replace(
            "artifacts/clean-profile/agent-host/local-endpoint/Generated.cs",
            "[Authorize(Policy = \"PERM-ARTIFACT-ONLY\")] public sealed record GeneratedCommand;");
        repository.Replace(
            "tests/GeneratedFixture.cs",
            "[Authorize(Policy = \"PERM-TEST-ONLY\")] public sealed record TestOnlyCommand;");
        using var application = new CisHostBuilder()
            .AddModule(new RepositoryModule())
            .AddModule(new ReferencesModule())
            .Build();

        Assert.Equal(0, application.Invoke(["references", "discover", "--repo", repository.Path, "--format", "agent"]));
        var state = File.ReadAllText(System.IO.Path.Combine(repository.Path, ".cis", "local", "references", "inventory.json"));
        Assert.DoesNotContain("PERM-ARTIFACT-ONLY", state, StringComparison.Ordinal);
        Assert.DoesNotContain("PERM-TEST-ONLY", state, StringComparison.Ordinal);
        Assert.DoesNotContain("GeneratedCommand", state, StringComparison.Ordinal);
        Assert.DoesNotContain("PERM-CACHE-ONLY", state, StringComparison.Ordinal);
        Assert.DoesNotContain("CachedCommand", state, StringComparison.Ordinal);
        Assert.Contains("PERM-SCRIPT-REAL", state, StringComparison.Ordinal);
        Assert.Contains("PERM-LISTS-READ", state, StringComparison.Ordinal);
    }

    [Fact]
    public void Discover_SharesOneSourceReadAcrossProvidersAndRefreshesChangedAddedAndRemovedFiles()
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        repository.Replace("src/Shared.ts", "before");
        var first = new RecordingReferenceProvider("first");
        var second = new RecordingReferenceProvider("second");
        var service = new ReferenceGovernanceService(new CisRepositoryContextResolver(), [first, second]);

        var original = service.Discover(repository.Path);

        Assert.Equal(0, original.ExitCode);
        Assert.Same(Assert.Single(first.Sources), Assert.Single(second.Sources));
        Assert.All(original.Families, family => Assert.Equal("before", Assert.Single(family.Observations).Identity));
        var path = Path.Combine(repository.Path, "src/Shared.ts");
        var timestamp = File.GetLastWriteTimeUtc(path);
        repository.Replace("src/Shared.ts", "after!");
        File.SetLastWriteTimeUtc(path, timestamp);
        repository.Replace("src/Added.ts", "added");
        first.Sources.Clear(); second.Sources.Clear();

        var refreshed = service.Discover(repository.Path);

        Assert.Equal(0, refreshed.ExitCode);
        Assert.NotEqual(original.Digest, refreshed.Digest);
        Assert.All(refreshed.Families, family => Assert.Equal(new[] { "added", "after!" },
            family.Observations.Select(observation => observation.Identity).ToArray()));
        Assert.Equal(2, first.Sources.Count);
        foreach (var source in first.Sources)
            Assert.Same(source, Assert.Single(second.Sources, item => item.RelativePath == source.RelativePath));

        File.Delete(Path.Combine(repository.Path, "src/Added.ts"));
        var removed = service.Discover(repository.Path);
        Assert.All(removed.Families, family => Assert.Equal("after!", Assert.Single(family.Observations).Identity));
    }

    private sealed class RecordingReferenceProvider(string kind, Func<string, bool>? sourceFilter = null) : ICisReferenceProvider
    {
        public string Kind => kind;
        public string CanonicalFileName => kind + ".md";
        public string Description => "Record source snapshots for reference discovery tests.";
        public List<CisReferenceSourceFile> Sources { get; } = [];
        public bool Supports(string path) => sourceFilter?.Invoke(path) ?? path.EndsWith(".ts", StringComparison.Ordinal);
        public IReadOnlyList<CisReferenceObservation> Discover(CisReferenceDiscoveryContext context, CisReferenceSourceFile source)
        {
            Sources.Add(source);
            return [new(Kind, source.Content, source.Content, source.RelativePath, 1, [])];
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SourceImport_ProjectsWordEvidenceAndPreservesStableRegisteredDigest(bool hiddenCitation)
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        var source = System.IO.Path.Combine(repository.Path, "docs", "ref", "proposal.docx");
        WriteDocx(source, "Scope", "Original governed scope", "00112233");
        using var application = new CisHostBuilder().AddModule(new RepositoryModule()).AddModule(new ReferencesModule()).Build();

        Assert.Equal(0, application.Invoke(["references", "source", "import", "--repo", repository.Path,
            "--file", source, "--assessment", "Reference", "--actor", "Andrew",
            "--reason", "Selected proposal evidence", "--format", "agent"]));
        var registry = File.ReadAllText(System.IO.Path.Combine(repository.Path, "docs", "cis", "references", "source-evidence.md"));
        var sourceId = registry.Split('\n').Select(line => line.Split('|', StringSplitOptions.TrimEntries))
            .Select(cells => cells.FirstOrDefault(item => item.StartsWith("BRD-SRC-", StringComparison.Ordinal)))
            .First(item => item is not null)!;
        var registeredDigest = registry.Split('|').First(item => item.Trim().StartsWith("sha256:", StringComparison.Ordinal)).Trim();
        var projection = System.IO.Path.Combine(repository.Path, ".cis", "local", "references", sourceId);
        Assert.Contains("Original governed scope", File.ReadAllText(System.IO.Path.Combine(projection, "content.md")), StringComparison.Ordinal);
        Assert.Contains("scope--p-00112233", File.ReadAllText(System.IO.Path.Combine(projection, "source-map.json")), StringComparison.Ordinal);
        Assert.True(File.Exists(System.IO.Path.Combine(projection, "index-card.md")));

        var citation = $"{sourceId}#scope--p-00112233";
        var brd = "# BRD\n\n## Traceability\n\n" + (hiddenCitation
            ? $"<!-- Evidence: {citation} -->\n" : $"- {citation}\n");
        repository.Replace("docs/cis/specs/business-requirements.md", brd);
        WriteDocx(source, "Scope", "Changed governed scope", "00112233");
        Assert.Equal(0, application.Invoke(["references", "source", "build", "--repo", repository.Path,
            "--id", sourceId, "--format", "agent"]));

        Assert.Equal(brd, File.ReadAllText(System.IO.Path.Combine(repository.Path, "docs", "cis", "specs", "business-requirements.md")));
        Assert.Contains("\"materialToBrd\": true", File.ReadAllText(System.IO.Path.Combine(projection, "diff.json")), StringComparison.Ordinal);
        var currentRegistry = File.ReadAllText(System.IO.Path.Combine(repository.Path, "docs", "cis", "references", "source-evidence.md"));
        Assert.Contains(registeredDigest, currentRegistry, StringComparison.Ordinal);
        Assert.Contains("Changed governed scope", File.ReadAllText(System.IO.Path.Combine(projection, "content.md")), StringComparison.Ordinal);
    }

    [Fact]
    public void SourceImport_ProjectsInitializedRepositoryGraphInsteadOfDumpingSourceCode()
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        var graph = new CisGraphDocument(2,
            new CisGraphBuildMetadata("sha256:repository-graph", "references-fixture", "abc123", false, "complete"),
            [new CisGraphNode("references-fixture::endpoint::GET-/lists", "references-fixture", "endpoint", "api-operation",
                "GET /lists", "List discovery", ["contract"], "derived", "active",
                [new CisGraphLocation("src/ListFeature.cs", "line", "1")], new Dictionary<string, string>
                { ["Request contract"] = "CreateDepositDto", ["Permission / auth"] = "deposits.create", ["rawSource"] = "never project raw source" }, []),
             new CisGraphNode("references-fixture::field::minimumDeposit", "references-fixture", "reference-item", "data-field",
                "Product/minimumDeposit", "Product / minimumDeposit", ["data"], "canonical", "draft", [],
                new Dictionary<string, string> { ["Entity"] = "Product", ["Field"] = "minimumDeposit", ["Constraints"] = "decimal; precision=18; scale=2" }, [])],
            [], new CisGraphDiagnosticSummary(0, 0, 0));
        var resolver = new CisRepositoryContextResolver();
        var reader = new FakeGraphReader(repository.Path, graph);
        var service = new SourceEvidenceProjectionService(resolver, new DocumentationCatalogMerger(),
            new WorkspaceRegistry(resolver), reader);

        var result = service.Import(repository.Path, repository.Path, "Reference", "Andrew", "Existing product behavior");

        Assert.Equal(0, result.ExitCode);
        var source = Assert.Single(result.Sources);
        Assert.Equal("current", source.Status);
        var projection = File.ReadAllText(System.IO.Path.Combine(repository.Path, source.ProjectionPath!.Replace('/', System.IO.Path.DirectorySeparatorChar), "content.md"));
        Assert.Contains("Repository snapshot", projection, StringComparison.Ordinal);
        Assert.Contains("List discovery", projection, StringComparison.Ordinal);
        Assert.Contains("Request contract: CreateDepositDto", projection, StringComparison.Ordinal);
        Assert.Contains("Permission / auth: deposits.create", projection, StringComparison.Ordinal);
        Assert.Contains("precision=18", projection, StringComparison.Ordinal);
        Assert.Contains("Dictionary coverage", projection, StringComparison.Ordinal);
        Assert.DoesNotContain("never project raw source", projection, StringComparison.Ordinal);
        Assert.DoesNotContain("public sealed record CreateListCommand", projection, StringComparison.Ordinal);
        var registry = File.ReadAllText(System.IO.Path.Combine(repository.Path, "docs", "cis", "references", "source-evidence.md"));
        Assert.Contains("workspace:references-fixture", registry, StringComparison.Ordinal);
        Assert.Contains("| repository |", registry, StringComparison.Ordinal);
        var fullReads = reader.FullReads;
        Assert.Equal("current", Assert.Single(service.Status(repository.Path).Sources).Status);
        Assert.Equal(fullReads, reader.FullReads);
        reader.CurrentBuildId = "sha256:new-build";
        Assert.Equal("changed", Assert.Single(service.Status(repository.Path).Sources).Status);
        reader.Fresh = false;
        var stale = service.Status(repository.Path);
        Assert.NotEqual(0, stale.ExitCode);
        Assert.Equal("missing", Assert.Single(stale.Sources).Status);
        Assert.Equal(fullReads, reader.FullReads);
    }

    [Fact]
    public void RepositoryProjection_BoundsUtf8SizeAndKeepsSmallDictionaryFamiliesVisible()
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        var nodes = Enumerable.Range(0, 2500).Select(index => new CisGraphNode("field-" + index, "references-fixture",
            "reference-item", "data-field", "field-" + index, "Field " + index, [], "canonical", "draft", [],
            new Dictionary<string, string> { ["Entity"] = "Entity" + index % 40, ["Constraints"] = new string('界', 3000) }, [])).ToList();
        nodes.Add(new("workflow-final", "references-fixture", "reference-item", "workflow-state", "Deposit/Matured", "Matured", [],
            "canonical", "draft", [], new Dictionary<string, string> { ["State"] = "Matured" }, []));
        var graph = new CisGraphDocument(2, new("sha256:bounded", "references-fixture", null, false, "complete"), nodes, [], new(0, 0, 0));
        var resolver = new CisRepositoryContextResolver();
        var service = new SourceEvidenceProjectionService(resolver, new DocumentationCatalogMerger(), new WorkspaceRegistry(resolver), new FakeGraphReader(repository.Path, graph));
        var result = service.Import(repository.Path, repository.Path, "Reference", "Andrew", "Existing system evidence");
        Assert.Equal(0, result.ExitCode);
        var projection = File.ReadAllText(System.IO.Path.Combine(repository.Path, Assert.Single(result.Sources).ProjectionPath!, "content.md"));
        Assert.True(Encoding.UTF8.GetByteCount(projection) < 512 * 1024);
        Assert.Contains("**Matured**", projection, StringComparison.Ordinal);
        Assert.Contains("details truncated", projection, StringComparison.Ordinal);
        Assert.Contains("Omitted evidence is not evidence of absence", projection, StringComparison.Ordinal);
    }

    private static void WriteDocx(string path, string heading, string paragraph, string paragraphId)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        if (File.Exists(path)) File.Delete(path);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        WriteEntry(archive, "[Content_Types].xml", "<?xml version=\"1.0\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"xml\" ContentType=\"application/xml\"/></Types>");
        WriteEntry(archive, "word/styles.xml", "<?xml version=\"1.0\"?><w:styles xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:style w:type=\"paragraph\" w:styleId=\"Heading1\"><w:name w:val=\"heading 1\"/></w:style></w:styles>");
        WriteEntry(archive, "word/document.xml", $"<?xml version=\"1.0\"?><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:w14=\"http://schemas.microsoft.com/office/word/2010/wordml\"><w:body><w:p><w:pPr><w:pStyle w:val=\"Heading1\"/></w:pPr><w:r><w:t>{heading}</w:t></w:r></w:p><w:p w14:paraId=\"{paragraphId}\"><w:r><w:t>{paragraph}</w:t></w:r></w:p></w:body></w:document>");
    }

    private static void WriteEntry(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name); using var stream = entry.Open();
        var bytes = Encoding.UTF8.GetBytes(content); stream.Write(bytes);
    }

    private sealed class FakeGraphReader(string repositoryPath, CisGraphDocument graph) : ICisGraphSnapshotReader
    {
        public int FullReads { get; private set; }
        public bool Fresh { get; set; } = true;
        public string CurrentBuildId { get; set; } = graph.Build.Id;
        public CisGraphSnapshotReadResult Read(string path)
        {
            FullReads++;
            return new("available", 0, repositoryPath, "fresh", graph,
            new CisGraphManifest(2, graph.Build.Id, graph.Build.RepositoryId, "docs/cis", graph.Build.Head,
                graph.Build.Dirty, [], ["test"]), ["test"], [], []);
        }
        public CisGraphMetadataReadResult ReadMetadata(string path)
            => new(Fresh ? "available" : "stale", Fresh ? 0 : 5, repositoryPath, Fresh ? "fresh" : "stale",
                graph.Build with { Id = CurrentBuildId }, null, [], []);
    }

    private sealed class ReferenceRepository : IDisposable
    {
        public string Path { get; }
        private ReferenceRepository(string path) => Path = path;
        public static ReferenceRepository CreateEmpty()
        {
            var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cis-reference-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            return new(root);
        }
        public static ReferenceRepository Create(bool aligned, bool initializeGit = false)
        {
            var repository = CreateEmpty();
            var root = repository.Path;
            Write(root, ".cis/repository.yml", "schema_version: 1\nrepository:\n  id: references-fixture\ndocumentation_root: docs/cis\n");
            Write(root, "docs/cis/catalog.yml", "schema_version: 1\nrepository: references-fixture\ndocuments:\n");
            Write(root, "docs/cis/references/configuration-dictionary.md", Table("Configuration Dictionary", "Name | Path | Status | Evidence", "Features:MaximumLists | appsettings.json#Features:MaximumLists | Active | appsettings.json"));
            Write(root, "docs/cis/references/permissions-dictionary.md", Table("Permissions Dictionary", "Permission code | Permission name | Status | Source location", "PERM-LISTS-READ | Read lists | Active | src/ListFeature.cs"));
            Write(root, "docs/cis/references/command-dictionary.md", Table("Command Dictionary", "Command ID | Command name | Status | Evidence", "CMD-LISTS-CREATE | CreateListCommand | Active | src/ListFeature.cs"));
            Write(root, "docs/cis/references/event-dictionary.md", Table("Event Dictionary", "Event ID | Event name | Status | Evidence", "EVT-LISTS-CREATED | ListCreatedEvent | Active | src/ListFeature.cs"));
            Write(root, "appsettings.json", "{\"Features\":{\"MaximumLists\":100}}");
            Write(root, "src/ListFeature.cs", "[Authorize(Policy = \"PERM-LISTS-READ\")] public sealed record CreateListCommand; public sealed record ListCreatedEvent;");
            if (!aligned) Append(root, "src/ListFeature.cs", "\n[Authorize(Policy = \"PERM-LISTS-DELETE\")] public void Delete() { }\n");
            if (initializeGit)
            {
                Git(root, "init"); Git(root, "config", "user.email", "tests@cis.local"); Git(root, "config", "user.name", "CIS Tests");
                Git(root, "add", "."); Git(root, "commit", "-m", "baseline");
            }
            return repository;
        }
        public void Append(string relative, string content) => Append(Path, relative, content);
        public void Replace(string relative, string content) => Write(Path, relative, content);
        public void Commit(string message)
        {
            Git(Path, "add", ".");
            Git(Path, "commit", "-m", message);
        }
        public void Dispose() { try { Directory.Delete(Path, true); } catch { } }
        public static string Table(string title, string headers, string row)
        {
            var count = headers.Split('|').Length;
            return $"# {title}\n\n| {headers} |\n| {string.Join(" | ", Enumerable.Repeat("---", count))} |\n| {row} |\n";
        }
        private static void Write(string root, string relative, string content)
        {
            var path = System.IO.Path.Combine(root, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!); File.WriteAllText(path, content);
        }
        private static void Append(string root, string relative, string content) => File.AppendAllText(System.IO.Path.Combine(root, relative.Replace('/', System.IO.Path.DirectorySeparatorChar)), content);
        private static void Git(string root, params string[] arguments)
        {
            var start = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = root, UseShellExecute = false };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = System.Diagnostics.Process.Start(start)!; process.WaitForExit(); Assert.Equal(0, process.ExitCode);
        }
    }
}
