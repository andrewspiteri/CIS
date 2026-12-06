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
        var graph = new PublicationProbe { FailInspectionAfterWrites = true };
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

        graph.FailInspectionAfterWrites = false;
        var retry = fixture.ApplyPreview();
        Assert.True(retry.ExitCode == 0, retry.StandardOutput + retry.StandardError);
    }

    [Fact]
    public void DocumentationPublicationPreservesGovernedEventAndWorkflowIdentities()
    {
        using var fixture = new DocumentationPublicationFixture(buildGraph: true);
        fixture.Write("src/Lifecycle.cs", "public record InvoiceIssuedEvent; public enum InvoiceStatus { Pending, Approved }");
        fixture.Write("docs/references/event-dictionary.md", Reference("event-dictionary", """
            | Event ID | Event name | Event type | Producer | Consumers | Triggering command | Payload summary | Ordering / idempotency | Sensitivity | Status | Evidence |
            | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
            | EVT-GOVERNED-INVOICE | InvoiceIssuedEvent | domain | billing | ledger | issue invoice | Invoice number | unknown | internal | Draft | src/Lifecycle.cs |
            """));
        fixture.Write("docs/references/workflow-state-dictionary.md", Reference("workflow-state-dictionary", """
            | Workflow ID | Workflow | State | Meaning | Allowed transitions | Triggering commands | Blocking rules | Terminal | Visibility / search behavior | Status |
            | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
            | WF-GOVERNED-INVOICE | InvoiceStatus | Pending | Waiting for approval | Approved | unknown | unknown | no | unknown | Draft |
            """));

        var result = fixture.ApplyPreview();
        Assert.True(result.ExitCode == 0, result.StandardOutput + result.StandardError);
        var events = ManagedBody("event-dictionary");
        Assert.Contains("| EVT-GOVERNED-INVOICE | InvoiceIssuedEvent | domain | billing | ledger | issue invoice | Invoice number |",
            events, StringComparison.Ordinal);
        var workflow = ManagedBody("workflow-state-dictionary");
        Assert.Contains("| WF-GOVERNED-INVOICE | InvoiceStatus | Pending | Waiting for approval | Approved |", workflow, StringComparison.Ordinal);
        Assert.Contains("| WF-GOVERNED-INVOICE | InvoiceStatus | Approved |", workflow, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Run("--check").ExitCode);
        Assert.DoesNotContain("CIS-REF-CANON-001", fixture.ReferenceDoctor().StandardOutput, StringComparison.Ordinal);

        string ManagedBody(string name)
        {
            var content = fixture.Read($"docs/references/{name}.md");
            return content[content.IndexOf("## Observed implementation", StringComparison.Ordinal)..];
        }

        static string Reference(string name, string table) =>
            $"---\ntitle: Reference\ntype: reference\nstatus: Draft\ncis:\n  stable_id: example:reference:{name}\n---\n\n# Reference\n\n{table}\n\n<!-- cis:documentation-maintenance:adopt -->\n";
    }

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

        public CisCommandCapture ReferenceDoctor() =>
            _capture.Dispatcher!.Capture(["references", "doctor", "--repo", _root, "--format", "json"]);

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
        public bool FailInspectionAfterWrites { get; set; }
        public int RefreshCount { get; private set; }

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
            if (_failNextInspection || FailInspectionAfterWrites && File.Exists(Path.Combine(context.DocumentationPath, "references/erd.md")))
            {
                _failNextInspection = false;
                throw new JsonException("Fixture inspection failed.");
            }
            return [];
        }
    }
}
