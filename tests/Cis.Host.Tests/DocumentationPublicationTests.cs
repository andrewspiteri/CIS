using System.Text.Json;
using Cis.Abstractions;
using Cis.Host;
using Cis.Modules.Docs;
using Cis.Modules.Graph;
using Cis.Modules.References;
using Cis.Modules.Repository;
using Microsoft.Extensions.DependencyInjection;

namespace Cis.Host.Tests;

public sealed partial class CisHostBuilderTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DocumentationPublicationPreservesCommentedCatalogKeys(bool emptySequence)
    {
        using var fixture = new DocumentationPublicationFixture();
        var catalog = "schema_version: 1\nrepository: example\n";
        if (emptySequence) catalog += "documents: [] # maintained catalog\n";
        else
        {
            fixture.Write("docs/guide.md", Guide("example:docs:guide"));
            catalog += "documents: # maintained catalog\n  - id: example:docs:guide\n    path: docs/guide.md\n    type: manual\n    status: active\n    authority: canonical\n";
        }
        fixture.Write("docs/catalog.yml", catalog);

        var result = fixture.ApplyPreview();
        Assert.True(result.ExitCode == 0, result.StandardOutput + result.StandardError);
        Assert.Contains("documents: # maintained catalog", fixture.Read("docs/catalog.yml"), StringComparison.Ordinal);
        Assert.Contains("path: 'docs/references/erd.md'", fixture.Read("docs/catalog.yml"), StringComparison.Ordinal);
        Assert.Equal(0, fixture.Run("--check").ExitCode);
    }

    [Fact]
    public void DocumentationPublicationRejectsDuplicateProposedCatalogIdentities()
    {
        using var fixture = new DocumentationPublicationFixture();
        fixture.Write("docs/guide.md", Guide("example:docs:references"));
        var originalCatalog = fixture.Read("docs/catalog.yml");

        var result = fixture.ApplyPreview();
        Assert.Equal(5, result.ExitCode);
        Assert.Contains("CIS-DOC-MAINT-007", result.StandardOutput, StringComparison.Ordinal);
        Assert.Equal(originalCatalog, fixture.Read("docs/catalog.yml"));
        Assert.False(fixture.Exists("docs/references/erd.md"));
        Assert.False(fixture.Exists("docs/references/README.md"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DocumentationPublicationReportsAppliedFilesAndRetriesPendingGraphWithoutRewrites(bool graphBuildFails)
    {
        var graph = new PublicationProbe
        {
            BuildSucceeds = !graphBuildFails,
            FailInspectionAfterBuild = !graphBuildFails,
        };
        using var fixture = new DocumentationPublicationFixture(graph);
        var applied = fixture.ApplyPreview();
        Assert.Equal(5, applied.ExitCode);
        using var failedReport = JsonDocument.Parse(applied.StandardOutput);
        Assert.Equal("applied", failedReport.RootElement.GetProperty("operation").GetString());
        Assert.Contains(failedReport.RootElement.GetProperty("appliedFiles").EnumerateArray(),
            file => file.GetProperty("path").GetString() == "docs/references/erd.md");
        Assert.Contains(graphBuildFails ? "final graph did not build" : "final inspection failed",
            applied.StandardOutput, StringComparison.Ordinal);
        using (var graphMarker = JsonDocument.Parse(fixture.Read(".cis/local/documentation-maintenance/graph-pending.json")))
            Assert.True(Guid.TryParseExact(graphMarker.RootElement.GetProperty("transactionId").GetString(), "N", out _));
        var pendingCheck = fixture.Run("--check");
        Assert.Equal(5, pendingCheck.ExitCode);
        Assert.Contains("graph-pending.json", pendingCheck.StandardOutput, StringComparison.Ordinal);
        var before = fixture.Read("docs/references/erd.md");

        graph.BuildSucceeds = true;
        graph.FailInspectionAfterBuild = false;
        var retry = fixture.ApplyPreview();
        Assert.True(retry.ExitCode == 0, retry.StandardOutput + retry.StandardError);
        using var retryReport = JsonDocument.Parse(retry.StandardOutput);
        Assert.Equal("unchanged", retryReport.RootElement.GetProperty("operation").GetString());
        Assert.Empty(retryReport.RootElement.GetProperty("appliedFiles").EnumerateArray());
        Assert.Equal(before, fixture.Read("docs/references/erd.md"));
        Assert.Equal(2, graph.RefreshCount);
        Assert.Equal(0, fixture.Run("--check").ExitCode);
    }

    [Fact]
    public void DocumentationPublicationRestoresCanonicalWritesWhenFinalInspectionThrows()
    {
        var graph = new PublicationProbe { FailInspectionWhenPresent = "references/erd.md" };
        using var fixture = new DocumentationPublicationFixture(graph);
        var originalCatalog = fixture.Read("docs/catalog.yml");

        var result = fixture.ApplyPreview();
        Assert.Equal(5, result.ExitCode);
        using var report = JsonDocument.Parse(result.StandardOutput);
        Assert.Equal("restored", report.RootElement.GetProperty("operation").GetString());
        Assert.Empty(report.RootElement.GetProperty("appliedFiles").EnumerateArray());
        Assert.Equal(originalCatalog, fixture.Read("docs/catalog.yml"));
        Assert.False(fixture.Exists("docs/references/erd.md"));
        Assert.Equal(0, graph.RefreshCount);
        using (var recovery = JsonDocument.Parse(graph.RecoveryMetadata!))
        {
            Assert.True(recovery.RootElement.GetProperty("ownsNewGraphMarker").GetBoolean());
            Assert.Equal(JsonValueKind.Null, recovery.RootElement.GetProperty("inheritedGraphMarkerDigest").ValueKind);
            Assert.True(Guid.TryParseExact(recovery.RootElement.GetProperty("transactionId").GetString(), "N", out _));
        }

        graph.FailInspectionWhenPresent = null;
        var retry = fixture.ApplyPreview();
        Assert.True(retry.ExitCode == 0, retry.StandardOutput + retry.StandardError);
    }

    [Fact]
    public void DocumentationPublicationRollbackPreservesAnInheritedGraphMarker()
    {
        const string markerPath = ".cis/local/documentation-maintenance/graph-pending.json";
        var graph = new PublicationProbe { BuildSucceeds = false };
        using var fixture = new DocumentationPublicationFixture(graph);
        Assert.Equal(5, fixture.ApplyPreview().ExitCode);
        var inherited = fixture.Read(markerPath);

        fixture.Write("src/NewEvent.cs", "public record InvoicePostedEvent;");
        graph.FailInspectionWhenPresent = "references/event-dictionary.md";
        var rolledBack = fixture.ApplyPreview();
        Assert.Equal(5, rolledBack.ExitCode);
        using var report = JsonDocument.Parse(rolledBack.StandardOutput);
        Assert.Equal("restored", report.RootElement.GetProperty("operation").GetString());
        Assert.Equal(inherited, fixture.Read(markerPath));
        Assert.False(fixture.Exists("docs/references/event-dictionary.md"));

        using var metadata = JsonDocument.Parse(graph.RecoveryMetadata!);
        using var previous = JsonDocument.Parse(inherited);
        Assert.False(metadata.RootElement.GetProperty("ownsNewGraphMarker").GetBoolean());
        Assert.Matches("^[0-9a-f]{64}$", metadata.RootElement.GetProperty("inheritedGraphMarkerDigest").GetString()!);
        Assert.NotEqual(previous.RootElement.GetProperty("transactionId").GetString(),
            metadata.RootElement.GetProperty("transactionId").GetString());
    }

    [Fact]
    public void DocumentationPublicationPreservesGovernedEventAndWorkflowIdentities()
    {
        using var fixture = new DocumentationPublicationFixture(buildGraph: true);
        fixture.Write("src/Lifecycle.cs", """
            public record InvoiceIssuedEvent { public const string Id = "EVT-GOVERNED-INVOICE"; }
            public enum InvoiceStatus { [System.Obsolete("Old, kept for compatibility")] Pending, Approved }
            """);
        fixture.Write("docs/references/event-dictionary.md", ReferenceForAdoption("event-dictionary", """
            | Event ID | Event name | Event type | Producer | Consumers | Triggering command | Payload summary | Ordering / idempotency | Sensitivity | Status | Evidence |
            | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
            | EVT-GOVERNED-INVOICE | InvoiceIssuedEvent | domain | billing | ledger | issue invoice | Invoice number | unknown | internal | Draft | src/Lifecycle.cs |
            """));
        fixture.Write("docs/references/workflow-state-dictionary.md", ReferenceForAdoption("workflow-state-dictionary", """
            | Workflow ID | Workflow | State | Meaning | Allowed transitions | Triggering commands | Blocking rules | Terminal | Visibility / search behavior | Status |
            | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
            | WF-GOVERNED-INVOICE | InvoiceStatus | Pending | Waiting for approval | Approved | unknown | unknown | no | unknown | Draft |
            """));

        var result = fixture.ApplyPreview();
        Assert.True(result.ExitCode == 0, result.StandardOutput + result.StandardError);
        var events = ManagedPublicationTable(fixture.Read("docs/references/event-dictionary.md"));
        Assert.Contains("| EVT-GOVERNED-INVOICE | InvoiceIssuedEvent | domain | billing | ledger | issue invoice | Invoice number |",
            events, StringComparison.Ordinal);
        var workflow = ManagedPublicationTable(fixture.Read("docs/references/workflow-state-dictionary.md"));
        Assert.Contains("| WF-GOVERNED-INVOICE | InvoiceStatus | Pending | Waiting for approval | Approved |", workflow, StringComparison.Ordinal);
        Assert.Contains("| WF-GOVERNED-INVOICE | InvoiceStatus | Approved |", workflow, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Run("--check").ExitCode);
        Assert.DoesNotContain("CIS-REF-CANON-001", fixture.ReferenceDiscovery().StandardOutput, StringComparison.Ordinal);

        fixture.Write("src/Lifecycle.cs", """
            public static class InvoiceEvents { public const string Issued = "EVT-GOVERNED-INVOICE"; }
            public enum InvoiceStatus { [System.Obsolete("Old, kept for compatibility")] Pending, Approved }
            """);
        var retained = fixture.ApplyPreview();
        Assert.True(retained.ExitCode == 0, retained.StandardOutput + retained.StandardError);
        Assert.Contains("| EVT-GOVERNED-INVOICE | InvoiceIssuedEvent | domain | billing | ledger | issue invoice | Invoice number |",
            ManagedPublicationTable(fixture.Read("docs/references/event-dictionary.md")), StringComparison.Ordinal);
    }

    [Fact]
    public void DocumentationPublicationGivesCollidingLifecycleNamesDistinctStableIdentities()
    {
        using var fixture = new DocumentationPublicationFixture(buildGraph: true);
        const string source = "src/Orders/Lifecycle.cs";
        fixture.Write(source, """
            public record OrderCreatedEvent;
            public record Order_CreatedEvent;
            public enum OrderStatus { Open, Closed }
            public enum Order_Status { Open, Closed }
            """);

        var result = fixture.ApplyPreview();
        Assert.True(result.ExitCode == 0, result.StandardOutput + result.StandardError);
        var events = Rows("event-dictionary", "EVT-");
        Assert.Equal(2, events.Length);
        Assert.Equal(2, events.Select(cells => cells[1]).Distinct(StringComparer.Ordinal).Count());
        var workflows = Rows("workflow-state-dictionary", "WF-");
        Assert.Equal(4, workflows.Length);
        Assert.All(workflows.GroupBy(cells => cells[1]), group => Assert.Equal(2, group.Count()));

        fixture.Write(source, """
            public record Order_CreatedEvent;
            public enum Order_Status { Open, Closed }
            """);
        var changed = fixture.ApplyPreview();
        Assert.True(changed.ExitCode == 0, changed.StandardOutput + changed.StandardError);
        Assert.Equal(events.Single(cells => cells[2] == "Order_CreatedEvent")[1], Assert.Single(Rows("event-dictionary", "EVT-"))[1]);
        Assert.All(Rows("workflow-state-dictionary", "WF-"), cells =>
            Assert.Equal(workflows.First(prior => prior[2] == "Order_Status")[1], cells[1]));

        string[][] Rows(string name, string prefix) => ManagedPublicationTable(fixture.Read($"docs/references/{name}.md"))
            .Split('\n').Where(line => line.StartsWith("| " + prefix, StringComparison.Ordinal))
            .Select(line => line.Split('|', StringSplitOptions.TrimEntries)).ToArray();
    }

    [Fact]
    public void DocumentationPublicationKeepsPackageStatusesInCanonicalInventory()
    {
        using var fixture = new DocumentationPublicationFixture(buildGraph: true);
        const string project = "src/Example/Example.csproj";
        const string reference = "docs/references/package-catalogue.md";
        fixture.Write(project, """
            <Project><ItemGroup><PackageReference Include="Example.Client" Version="1.2.3" /></ItemGroup></Project>
            """);
        fixture.Write(reference, ReferenceForAdoption("package-catalogue", """
            | Package | Component | Purpose | Version policy | Dependency class | Status | Evidence |
            | --- | --- | --- | --- | --- | --- | --- |
            | Example.Client | example | Approved API client | Pin compatible release | package-reference | Active | src/Example/Example.csproj:1 |
            | Example.Old | example | Replaced by Example.Client | Previously pinned | package-reference | Deprecated | src/Example/Example.csproj:1 |
            """));

        var result = fixture.ApplyPreview();
        Assert.True(result.ExitCode == 0, result.StandardOutput + result.StandardError);
        Assert.Contains("| Example.Client | example | Approved API client | 1.2.3 |", ManagedPublicationTable(fixture.Read(reference)), StringComparison.Ordinal);
        AssertStatuses();

        fixture.Write(project, """
            <Project><ItemGroup><PackageReference Include="Example.Client" Version="1.4.0" /></ItemGroup></Project>
            """);
        var changed = fixture.ApplyPreview();
        Assert.True(changed.ExitCode == 0, changed.StandardOutput + changed.StandardError);
        Assert.Contains("| Example.Client | example | Approved API client | 1.4.0 |", ManagedPublicationTable(fixture.Read(reference)), StringComparison.Ordinal);
        AssertStatuses();
        Assert.Equal(0, fixture.Run("--check").ExitCode);

        void AssertStatuses()
        {
            var discovery = fixture.ReferenceDiscovery();
            using var report = JsonDocument.Parse(discovery.StandardOutput);
            var entries = report.RootElement.GetProperty("families").EnumerateArray()
                .Single(family => family.GetProperty("kind").GetString() == "package-catalogue")
                .GetProperty("canonicalEntries").EnumerateArray()
                .ToDictionary(entry => entry.GetProperty("identity").GetString()!, entry => entry.GetProperty("status").GetString());
            Assert.Equal("Active", entries["Example.Client@example"]);
            Assert.Equal("Deprecated", entries["Example.Old@example"]);
        }
    }

    private static string ManagedPublicationTable(string content)
        => content[content.IndexOf("## Observed implementation", StringComparison.Ordinal)..
            content.IndexOf("<!-- cis:documentation-maintenance:end -->", StringComparison.Ordinal)];

    private static string ReferenceForAdoption(string name, string table) =>
        $"---\ntitle: Reference\ntype: reference\nstatus: Draft\ncis:\n  stable_id: example:reference:{name}\n---\n\n# Reference\n\n{table}\n\n<!-- cis:documentation-maintenance:adopt -->\n";

    private static string Guide(string id) =>
        $"---\ntitle: Guide\ntype: manual\nstatus: Active\ncis:\n  stable_id: {id}\n---\n\n# Guide\n";

    private sealed class DocumentationPublicationFixture : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("cis-docs-publication-").FullName;
        private readonly CaptureProbeModule _capture = new();
        private readonly CisApplication _application;

        public DocumentationPublicationFixture(PublicationProbe? graph = null, bool buildGraph = false)
        {
            Write(".cis/repository.yml", "schema_version: 1\nrepository:\n  id: example\ndocumentation_root: docs\n");
            Write("docs/catalog.yml", "schema_version: 1\nrepository: example\ndocuments: []\n");
            Write("src/schema.sql", "CREATE TABLE work_item (id integer PRIMARY KEY);");
            var builder = new CisHostBuilder()
                .AddModule(new RepositoryModule())
                .AddModule(new ReferencesModule())
                .AddModule(new DocsModule());
            if (graph is not null) builder.AddModule(graph);
            if (buildGraph) builder.AddModule(new GraphModule());
            _application = builder.AddModule(_capture).Build();
        }

        public CisCommandCapture Run(params string[] args) =>
            _capture.Dispatcher!.Capture(["docs", "refresh", "--repo", _root, .. args, "--format", "json"]);

        public CisCommandCapture ReferenceDiscovery() =>
            _capture.Dispatcher!.Capture(["references", "discover", "--repo", _root, "--format", "json"]);

        public CisCommandCapture ApplyPreview()
        {
            var preview = Run("--dry-run");
            Assert.True(preview.ExitCode == 0, preview.StandardOutput + preview.StandardError);
            using var report = JsonDocument.Parse(preview.StandardOutput);
            return Run("--yes", "--plan-hash", report.RootElement.GetProperty("planHash").GetString()!);
        }

        public string Read(string path) => File.ReadAllText(Path.Combine(_root, path));

        public bool Exists(string path) => File.Exists(Path.Combine(_root, path));

        public void Write(string relative, string body)
        {
            var path = Path.Combine(_root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, body);
        }

        public void Dispose()
        {
            _application.Dispose();
            DeleteTemporaryRepository(_root);
        }
    }

    private sealed class PublicationProbe : ICisModule, ICisDocumentationGraphRefresh, ICisBrdSourceEvidenceProvider
    {
        private bool _failNextInspection;

        public string Name => "documentation-publication-fixture";
        public string Description => "Documentation publication fixture.";
        public bool BuildSucceeds { get; set; } = true;
        public bool FailInspectionAfterBuild { get; set; }
        public string? FailInspectionWhenPresent { get; set; }
        public int RefreshCount { get; private set; }
        public string? RecoveryMetadata { get; private set; }

        public void RegisterServices(IServiceCollection services)
        {
            services.AddSingleton<ICisDocumentationGraphRefresh>(this);
            services.AddSingleton<ICisBrdSourceEvidenceProvider>(this);
        }

        public void RegisterCommands(ICisCommandRegistry commands, IServiceProvider services) { }

        public bool Refresh(string path, bool workspace)
        {
            RefreshCount++;
            _failNextInspection = FailInspectionAfterBuild;
            return BuildSucceeds;
        }

        public IReadOnlyList<CisBrdSourceEvidence> Discover(CisRepositoryContext context)
        {
            if (_failNextInspection || FailInspectionWhenPresent is { } path && File.Exists(Path.Combine(context.DocumentationPath, path)))
            {
                var metadata = Path.Combine(context.RepositoryPath, ".cis/local/documentation-maintenance/pending/publication.json");
                if (File.Exists(metadata)) RecoveryMetadata = File.ReadAllText(metadata);
                _failNextInspection = false;
                throw new JsonException("Fixture inspection failed.");
            }
            return [];
        }
    }
}
