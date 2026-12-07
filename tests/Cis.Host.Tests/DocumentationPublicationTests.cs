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
    public void InterruptedWorkspacePublicationBlocksStandaloneParticipantUntilRecovery()
    {
        var root = Directory.CreateTempSubdirectory("cis-docs-recovery-").FullName;
        try
        {
            const string workspaceMarker = ".cis/local/documentation-maintenance/workspace-pending.json";
            const string pendingJournal = ".cis/local/documentation-maintenance/pending";
            const string graphMarker = ".cis/local/documentation-maintenance/graph-pending.json";
            const string workspaceConfiguration = ".cis/workspace.yml";
            const string schema = "CREATE TABLE stock.original_item (id int PRIMARY KEY);";
            var authority = Path.Combine(root, "authority");
            var participant = Path.Combine(root, "participant");
            Initialize(authority, "authority");
            Initialize(participant, "participant");
            Write(authority, workspaceConfiguration, """
                schema_version: 2
                ecosystem:
                  id: sample
                  name: Sample
                product:
                  id: sample
                  name: Sample
                repositories:
                  - id: authority
                    path: .
                    documentation_root: docs
                    role: authority
                    participation: owned
                    relationship: none
                  - id: participant
                    path: ../participant
                    documentation_root: docs
                    role: participant
                    participation: owned
                    relationship: none
                """);
            Write(participant, "schema.sql", schema);
            var graph = new PublicationProbe();
            var capture = new CaptureProbeModule();
            using var application = new CisHostBuilder().AddModule(new RepositoryModule()).AddModule(new ReferencesModule())
                .AddModule(new DocsModule()).AddModule(graph).AddModule(capture).Build();

            var marker = Path.Combine(participant, workspaceMarker);
            var journal = Path.Combine(authority, pendingJournal);
            var diagram = Path.Combine(participant, "docs/references/erd.md");
            var workspaceDiagram = Path.Combine(authority, "docs/references/workspace-observed-erd.md");
            var initial = Apply("--workspace", authority);
            Assert.True(initial.ExitCode == 0, initial.StandardOutput + initial.StandardError);
            Assert.False(File.Exists(marker));
            Assert.False(Directory.Exists(journal));
            var originalWorkspaceDiagram = File.ReadAllText(workspaceDiagram);
            var originalParticipantDiagram = File.ReadAllText(diagram);

            Write(participant, "schema.sql", "CREATE TABLE stock.changed_item (id int PRIMARY KEY);");
            var concurrentEdit = false;
            graph.BeforeDiscover = context =>
            {
                if (context.RepositoryId != "participant" || !File.Exists(diagram)
                    || !File.ReadAllText(diagram).Contains("changed_item", StringComparison.Ordinal)) return;
                Assert.True(File.Exists(marker));
                if (concurrentEdit) File.AppendAllText(workspaceDiagram, "\nConcurrent workspace edit.\n");
                throw new JsonException("Fixture interrupted publication.");
            };
            var restored = Apply("--workspace", authority);
            Assert.Equal(5, restored.ExitCode);
            using (var report = JsonDocument.Parse(restored.StandardOutput))
                Assert.Equal("restored", report.RootElement.GetProperty("operation").GetString());
            Assert.Equal(originalParticipantDiagram, File.ReadAllText(diagram));
            Assert.False(File.Exists(marker));
            Assert.False(Directory.Exists(journal));

            concurrentEdit = true;
            var failed = Apply("--workspace", authority);
            graph.BeforeDiscover = null;
            Assert.Equal(5, failed.ExitCode);
            using (var report = JsonDocument.Parse(failed.StandardOutput))
                Assert.Equal("recovery-required", report.RootElement.GetProperty("operation").GetString());
            Assert.Equal(originalParticipantDiagram, File.ReadAllText(diagram));
            using var reverse = JsonDocument.Parse(File.ReadAllText(marker));
            using var recovery = JsonDocument.Parse(File.ReadAllText(Path.Combine(journal, "publication.json")));
            var transaction = recovery.RootElement.GetProperty("transactionId").GetString();
            Assert.Equal(transaction, reverse.RootElement.GetProperty("transactionId").GetString());
            Assert.Equal("authority", reverse.RootElement.GetProperty("authorityRepositoryId").GetString());
            Assert.Equal("participant", reverse.RootElement.GetProperty("participantRepositoryId").GetString());
            Assert.Equal("participant", Assert.Single(recovery.RootElement.GetProperty("participantRepositoryIds").EnumerateArray()).GetString());

            Write(participant, "schema.sql", schema);
            var blocked = Run("--repo", participant, "--check");
            Assert.Equal(5, blocked.ExitCode);
            Assert.Contains(workspaceMarker, blocked.StandardOutput, StringComparison.Ordinal);
            Assert.Contains("awaiting authority recovery", blocked.StandardOutput, StringComparison.Ordinal);
            var blockedApply = Apply("--repo", participant);
            Assert.Equal(5, blockedApply.ExitCode);
            using (var report = JsonDocument.Parse(blockedApply.StandardOutput))
                Assert.Equal("conflict", report.RootElement.GetProperty("operation").GetString());
            Assert.Equal(originalParticipantDiagram, File.ReadAllText(diagram));

            File.WriteAllText(workspaceDiagram, originalWorkspaceDiagram);
            Directory.Move(journal, Path.Combine(Path.GetDirectoryName(journal)!, $"settled-{transaction}"));
            Assert.Equal(5, Run("--repo", participant, "--check").ExitCode);
            File.Delete(marker);
            var recovered = Run("--repo", participant, "--check");
            Assert.True(recovered.ExitCode == 0, recovered.StandardOutput + recovered.StandardError);

            graph.BeforeDiscover = context =>
            {
                if (context.RepositoryId == "participant")
                    Write(participant, workspaceMarker, reverse.RootElement.GetRawText());
            };
            var duringInspection = Run("--repo", participant, "--check");
            Assert.Equal(5, duringInspection.ExitCode);
            Assert.Contains("awaiting authority recovery", duringInspection.StandardOutput, StringComparison.Ordinal);
            graph.BeforeDiscover = null;
            File.Delete(marker);

            graph.BeforeDiscover = context =>
            {
                if (context.RepositoryId != "participant") return;
                Directory.CreateDirectory(journal);
                Write(participant, workspaceMarker, reverse.RootElement.GetRawText());
            };
            var duringWorkspaceInspection = Run("--workspace", authority, "--check");
            Assert.Equal(5, duringWorkspaceInspection.ExitCode);
            Assert.Contains("A documentation publication was interrupted.", duringWorkspaceInspection.StandardOutput, StringComparison.Ordinal);
            Assert.Contains("awaiting authority recovery", duringWorkspaceInspection.StandardOutput, StringComparison.Ordinal);
            graph.BeforeDiscover = null;
            Directory.Delete(journal);
            File.Delete(marker);

            var completeRegistry = File.ReadAllText(Path.Combine(authority, workspaceConfiguration));
            graph.BuildSucceeds = false;
            Write(participant, "schema.sql", "CREATE TABLE stock.after_recovery (id int PRIMARY KEY);");
            var settled = Apply("--workspace", authority);
            Assert.Equal(5, settled.ExitCode);
            var pendingGraph = Path.Combine(authority, graphMarker);
            Assert.True(File.Exists(pendingGraph));
            Assert.False(File.Exists(marker));
            var graphAttempts = graph.RefreshCount;
            graph.BuildSucceeds = true;
            var pendingWithMembers = File.ReadAllText(pendingGraph);
            var legacyMarker = System.Text.Json.Nodes.JsonNode.Parse(pendingWithMembers)!.AsObject();
            Assert.True(legacyMarker.Remove("workspaceParticipants"));
            File.WriteAllText(pendingGraph, legacyMarker.ToJsonString());
            Assert.Equal(5, Apply("--workspace", authority).ExitCode);
            Assert.Equal(graphAttempts, graph.RefreshCount);
            Assert.True(File.Exists(pendingGraph));
            File.WriteAllText(pendingGraph, pendingWithMembers);

            var participantEntry = completeRegistry.IndexOf("  - id: participant", StringComparison.Ordinal);
            Assert.True(participantEntry > 0);
            Write(authority, workspaceConfiguration, completeRegistry[..participantEntry]);
            Assert.Equal(5, Apply("--workspace", authority).ExitCode);
            Assert.Equal(graphAttempts, graph.RefreshCount);
            Assert.True(File.Exists(pendingGraph));

            Write(authority, workspaceConfiguration, completeRegistry);
            var refreshed = Apply("--workspace", authority);
            Assert.True(refreshed.ExitCode == 0, refreshed.StandardOutput + refreshed.StandardError);
            Assert.False(File.Exists(pendingGraph));

            CisCommandCapture Run(string mode, string path, params string[] args)
                => capture.Dispatcher!.Capture(["docs", "refresh", mode, path, .. args, "--format", "json"]);

            CisCommandCapture Apply(string mode, string path)
            {
                var preview = Run(mode, path, "--dry-run");
                Assert.True(preview.ExitCode == 0, preview.StandardOutput + preview.StandardError);
                using var report = JsonDocument.Parse(preview.StandardOutput);
                return Run(mode, path, "--yes", "--plan-hash", report.RootElement.GetProperty("planHash").GetString()!);
            }
        }
        finally { DeleteTemporaryRepository(root); }

        static void Initialize(string path, string id)
        {
            Write(path, ".cis/repository.yml", $"schema_version: 1\nrepository:\n  id: {id}\ndocumentation_root: docs\n");
            Write(path, "docs/catalog.yml", $"schema_version: 1\nrepository: {id}\ndocuments: []\n");
        }

        static void Write(string root, string relative, string body)
        {
            var path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, body);
        }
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
    public void DocumentationPublicationKeepsSameNamedEventsWithTheirOwnSources()
    {
        using var fixture = new DocumentationPublicationFixture(buildGraph: true);
        fixture.Write("src/Orders/CreatedEvent.cs", "namespace Orders; public record CreatedEvent; public record PendingEvent;");
        fixture.Write("src/Billing/CreatedEvent.cs", "namespace Billing; public record CreatedEvent; public record PendingEvent;");
        const string reference = "docs/references/event-dictionary.md";
        fixture.Write(reference, ReferenceForAdoption("event-dictionary", """
            | Event ID | Event name | Event type | Producer | Consumers | Triggering command | Payload summary | Ordering / idempotency | Sensitivity | Status | Evidence |
            | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
            | EVT-ORDERS-CREATED | CreatedEvent | domain | orders | accounting | create order | Order number | unknown | internal | Verified | src/Orders/CreatedEvent.cs:1 |
            | EVT-PREVIOUS-PENDING | PendingEvent | unknown | unknown | unknown | unknown | unknown | unknown | unknown | Draft | unknown |
            """));

        var result = fixture.ApplyPreview();
        Assert.True(result.ExitCode == 0, result.StandardOutput + result.StandardError);
        var rows = ManagedPublicationTable(fixture.Read(reference)).Split('\n')
            .Where(line => line.StartsWith("| EVT-", StringComparison.Ordinal)).ToArray();
        Assert.Equal(4, rows.Length);
        Assert.Contains(rows, row => row.StartsWith("| EVT-ORDERS-CREATED | CreatedEvent | domain | orders |", StringComparison.Ordinal)
            && row.Contains("| Verified | src/Orders/CreatedEvent.cs |", StringComparison.Ordinal));
        Assert.Contains(rows, row => row.StartsWith("| EVT-BILLING-CREATED-EVENT | CreatedEvent | unknown | unknown |", StringComparison.Ordinal)
            && row.Contains("| Draft | src/Billing/CreatedEvent.cs |", StringComparison.Ordinal));
        Assert.Contains(rows, row => row.StartsWith("| EVT-ORDERS-PENDING-EVENT | PendingEvent |", StringComparison.Ordinal));
        Assert.Contains(rows, row => row.StartsWith("| EVT-BILLING-PENDING-EVENT | PendingEvent |", StringComparison.Ordinal));
        Assert.Equal(0, fixture.Run("--check").ExitCode);
    }

    [Fact]
    public void DocumentationPublicationRequiresSourceOwnershipForAdoptedSameNamedWorkflows()
    {
        using var fixture = new DocumentationPublicationFixture(buildGraph: true);
        const string orders = "src/Orders/Status.cs";
        const string billing = "src/Billing/Status.cs";
        const string reference = "docs/references/workflow-state-dictionary.md";
        fixture.Write(orders, "namespace Orders; public enum DeliveryStatus { Pending, Complete }");
        fixture.Write(billing, "namespace Billing; public enum DeliveryStatus { Pending, Complete }");
        const string authored = """
            | Workflow ID | Workflow | State | Meaning | Allowed transitions | Triggering commands | Blocking rules | Terminal | Visibility / search behavior | Status | Evidence |
            | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
            | WF-ORDERS-DELIVERY | DeliveryStatus | Pending | Waiting for approval | Complete | Submit order | unknown | no | unknown | Verified | unknown |
            | WF-ORDERS-DELIVERY | DeliveryStatus | Complete | Order complete | unknown | Deliver order | unknown | yes | unknown | Verified | unknown |
            """;
        var unbound = ReferenceForAdoption("workflow-state-dictionary", authored);
        fixture.Write(reference, unbound);

        var checkedAmbiguity = fixture.Run("--check");
        Assert.Equal(5, checkedAmbiguity.ExitCode);
        Assert.Contains("ambiguous source ownership", checkedAmbiguity.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("CIS-DOC-MAINT-007", checkedAmbiguity.StandardOutput, StringComparison.Ordinal);
        Assert.Equal(5, fixture.ApplyPreview().ExitCode);
        Assert.Equal(unbound, fixture.Read(reference));

        var bound = authored.Replace("Submit order | unknown | no | unknown | Verified | unknown |",
            $"Submit order | unknown | no | unknown | Verified | {orders}:1 |", StringComparison.Ordinal);
        fixture.Write(reference, ReferenceForAdoption("workflow-state-dictionary", bound));
        var applied = fixture.ApplyPreview();
        Assert.True(applied.ExitCode == 0, applied.StandardOutput + applied.StandardError);
        var rows = Rows();
        Assert.Equal(4, rows.Length);
        Assert.Equal(2, rows.Count(row => row.Contains("| WF-ORDERS-DELIVERY |", StringComparison.Ordinal)));
        Assert.Contains(rows, row => row.Contains("| Waiting for approval | Complete | Submit order |", StringComparison.Ordinal)
            && row.Contains($"| Verified | {orders} |", StringComparison.Ordinal));
        Assert.Contains(rows, row => row.Contains("| Order complete | unknown | Deliver order |", StringComparison.Ordinal)
            && row.Contains($"| Verified | {orders} |", StringComparison.Ordinal));
        var billingRows = rows.Where(row => row.Contains($"| Draft | {billing} |", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, billingRows.Length);
        Assert.All(billingRows, row => Assert.StartsWith("| WF-BILLING-DELIVERY-STATUS |", row, StringComparison.Ordinal));
        Assert.Equal(0, fixture.Run("--check").ExitCode);

        fixture.Write(orders, "namespace Orders;");
        var removed = fixture.ApplyPreview();
        Assert.True(removed.ExitCode == 0, removed.StandardOutput + removed.StandardError);
        Assert.Equal(billingRows, Rows());
        Assert.Equal(0, fixture.Run("--check").ExitCode);

        string[] Rows() => ManagedPublicationTable(fixture.Read(reference)).Split('\n')
            .Where(line => line.StartsWith("| WF-", StringComparison.Ordinal)).ToArray();
    }

    [Fact]
    public void DocumentationPublicationKeepsPackageStatusesInCanonicalInventory()
    {
        using var fixture = new DocumentationPublicationFixture(buildGraph: true);
        const string project = "src/Example/Example.csproj";
        const string package = "src/Web/package.json";
        const string reference = "docs/references/package-catalogue.md";
        fixture.Write(project, """
            <Project><ItemGroup><PackageReference Include="Example.Client" Version="1.2.3" /><PackageReference Include="Example.Removed" Version="1.0.0" /></ItemGroup></Project>
            """);
        fixture.Write(package, """{"name":"web","dependencies":{"widget-kit":"1.0.0"}}""");
        fixture.Write(reference, ReferenceForAdoption("package-catalogue", """
            | Package | Component | Purpose | Version policy | Dependency class | Status | Evidence |
            | --- | --- | --- | --- | --- | --- | --- |
            | Example.Client | example | Approved API client | Pin compatible release | package-reference | Active | src/Example/Example.csproj:1 |
            | Example.Old | example | Replaced by Example.Client | Previously pinned | package-reference | Deprecated | https://example.invalid/repository/blob/029a27ef770a4f6ffd7247e813d8724c69cfb027/src/Example/Example.csproj#L3 |
            | Example.Removed | example | Reviewed previous dependency | Pin 1.0.0 | package-reference | Verified | src/Example/Example.csproj:1 |
            | widget-kit | web | Reviewed toolbox | Pin compatible release | dependencies | Verified | src/Web/package.json |
            """));

        var result = fixture.ApplyPreview();
        Assert.True(result.ExitCode == 0, result.StandardOutput + result.StandardError);
        Assert.Contains("| Example.Client | example | Approved API client | 1.2.3 |", ManagedPublicationTable(fixture.Read(reference)), StringComparison.Ordinal);
        AssertStatuses(removedPackageIsHistorical: false);

        fixture.Write(project, """
            <Project><ItemGroup><PackageReference Include="Example.Client" Version="1.4.0" /></ItemGroup></Project>
            """);
        fixture.Write(package, """{"name":"web","devDependencies":{"widget-kit":"1.0.0"}}""");
        var changed = fixture.ApplyPreview();
        Assert.True(changed.ExitCode == 0, changed.StandardOutput + changed.StandardError);
        var managed = ManagedPublicationTable(fixture.Read(reference));
        var history = managed.IndexOf("### Retained package records", StringComparison.Ordinal);
        Assert.Contains("| Example.Client | example | Approved API client | 1.4.0 |", managed[..history], StringComparison.Ordinal);
        Assert.Contains("| widget-kit | web | Reviewed toolbox | 1.0.0 | devDependencies | Verified |", managed[..history], StringComparison.Ordinal);
        Assert.DoesNotContain("Example.Removed", managed[..history], StringComparison.Ordinal);
        Assert.Contains("Example.Removed", managed[history..], StringComparison.Ordinal);
        AssertStatuses(removedPackageIsHistorical: true);
        Assert.Equal(0, fixture.Run("--check").ExitCode);

        fixture.Write(project, "<Project />");
        fixture.Write(package, """{"name":"web"}""");
        Assert.Equal(5, fixture.Run("--check").ExitCode);
        var removedLast = fixture.ApplyPreview();
        Assert.True(removedLast.ExitCode == 0, removedLast.StandardOutput + removedLast.StandardError);
        using var lastDiscovery = JsonDocument.Parse(fixture.ReferenceDiscovery().StandardOutput);
        var family = lastDiscovery.RootElement.GetProperty("families").EnumerateArray()
            .Single(item => item.GetProperty("kind").GetString() == "package-catalogue");
        Assert.Equal("complete", family.GetProperty("coverage").GetString());
        Assert.Empty(family.GetProperty("observations").EnumerateArray());
        Assert.All(family.GetProperty("canonicalEntries").EnumerateArray(), entry => Assert.True(entry.GetProperty("historical").GetBoolean()));
        var snapshot = fixture.ReadGraph();
        var retained = Assert.Single(snapshot.Nodes, node => node.LocalId == "package/example/Example.Removed");
        Assert.Equal("historical", retained.Lifecycle);
        Assert.Equal("Verified", retained.Properties["Status"]);
        Assert.Contains(snapshot.Edges, edge => edge.To == retained.Key && edge.Type == "declares");
        Assert.Equal(0, fixture.Run("--check").ExitCode);

        void AssertStatuses(bool removedPackageIsHistorical)
        {
            var discovery = fixture.ReferenceDiscovery();
            using var report = JsonDocument.Parse(discovery.StandardOutput);
            var entries = report.RootElement.GetProperty("families").EnumerateArray()
                .Single(family => family.GetProperty("kind").GetString() == "package-catalogue")
                .GetProperty("canonicalEntries").EnumerateArray()
                .ToDictionary(entry => entry.GetProperty("identity").GetString()!);
            Assert.Equal("Draft", entries["Example.Client@example"].GetProperty("status").GetString());
            Assert.Equal("Deprecated", entries["Example.Old@example"].GetProperty("status").GetString());
            Assert.True(entries["Example.Old@example"].GetProperty("historical").GetBoolean());
            Assert.Equal("Verified", entries["Example.Removed@example"].GetProperty("status").GetString());
            Assert.Equal(removedPackageIsHistorical, entries["Example.Removed@example"].GetProperty("historical").GetBoolean());
        }
    }

    [Fact]
    public void DocumentationPublicationRequiresAnObservedEmptyInventoryToRetainTheLastVerifiedPackage()
    {
        using var fixture = new DocumentationPublicationFixture(buildGraph: true);
        const string project = "src/Example/Example.csproj";
        const string reference = "docs/references/package-catalogue.md";
        const string dependency = """
            <Project><ItemGroup><PackageReference Include="Example.Client" Version="1.2.3" /></ItemGroup></Project>
            """;
        fixture.Write(project, dependency);
        fixture.Write(reference, ReferenceForAdoption("package-catalogue", """
            | Package | Component | Purpose | Version policy | Dependency class | Status | Evidence |
            | --- | --- | --- | --- | --- | --- | --- |
            | Example.Client | example | Reviewed previous dependency | Pin 1.2.3 | PackageReference | Verified | src/Example/Example.csproj |
            """));

        var adopted = fixture.ApplyPreview();
        Assert.True(adopted.ExitCode == 0, adopted.StandardOutput + adopted.StandardError);
        var before = fixture.Read(reference);
        Assert.DoesNotContain("### Retained package records", ManagedPublicationTable(before), StringComparison.Ordinal);
        AssertStrictGraphValidation("verified");

        fixture.Remove(project);
        AssertCannotRetire("CIS-DOC-MAINT-003");

        fixture.Write(project, "<Project>");
        AssertCannotRetire("CIS-DOC-MAINT-010");

        fixture.Write(project, "<Project />");
        var applied = fixture.ApplyPreview();
        Assert.True(applied.ExitCode == 0, applied.StandardOutput + applied.StandardError);
        var managed = ManagedPublicationTable(fixture.Read(reference));
        var retained = managed.IndexOf("### Retained package records", StringComparison.Ordinal);
        Assert.True(retained > 0, managed);
        Assert.DoesNotContain("Example.Client", managed[..retained], StringComparison.Ordinal);
        Assert.Contains("| Example.Client | example | Reviewed previous dependency | Pin 1.2.3 | PackageReference | Verified | src/Example/Example.csproj | Historical |",
            managed[retained..], StringComparison.Ordinal);

        using var report = JsonDocument.Parse(fixture.ReferenceDiscovery().StandardOutput);
        var family = report.RootElement.GetProperty("families").EnumerateArray()
            .Single(candidate => candidate.GetProperty("kind").GetString() == "package-catalogue");
        Assert.Equal("complete", family.GetProperty("coverage").GetString());
        Assert.Empty(family.GetProperty("observations").EnumerateArray());
        var historical = Assert.Single(family.GetProperty("canonicalEntries").EnumerateArray());
        Assert.Equal("Example.Client@example", historical.GetProperty("identity").GetString());
        Assert.Equal("Verified", historical.GetProperty("status").GetString());
        Assert.True(historical.GetProperty("historical").GetBoolean());
        AssertStrictGraphValidation("historical");
        Assert.Equal(0, fixture.Run("--check").ExitCode);

        fixture.Write(project, dependency);
        var restored = fixture.ApplyPreview();
        Assert.True(restored.ExitCode == 0, restored.StandardOutput + restored.StandardError);
        AssertStrictGraphValidation("verified");

        void AssertStrictGraphValidation(string lifecycle)
        {
            var validation = fixture.ValidateGraphStrictly();
            Assert.True(validation.ExitCode == 0, validation.StandardOutput + validation.StandardError);
            var node = Assert.Single(fixture.ReadGraph().Nodes, candidate => candidate.LocalId == "package/example/Example.Client");
            Assert.Equal(lifecycle, node.Lifecycle);
            Assert.Equal("Verified", node.Properties["Status"]);
        }

        void AssertCannotRetire(string diagnostic)
        {
            var check = fixture.Run("--check");
            Assert.Equal(5, check.ExitCode);
            Assert.Contains(diagnostic, check.StandardOutput, StringComparison.Ordinal);
            Assert.Equal(5, fixture.ApplyPreview().ExitCode);
            Assert.Equal(before, fixture.Read(reference));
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

        public CisCommandCapture ValidateGraphStrictly() =>
            _capture.Dispatcher!.Capture(["graph", "validate", "--repo", _root, "--strict", "--format", "json"]);

        public CisCommandCapture ApplyPreview()
        {
            var preview = Run("--dry-run");
            Assert.True(preview.ExitCode == 0, preview.StandardOutput + preview.StandardError);
            using var report = JsonDocument.Parse(preview.StandardOutput);
            return Run("--yes", "--plan-hash", report.RootElement.GetProperty("planHash").GetString()!);
        }

        public string Read(string path) => File.ReadAllText(Path.Combine(_root, path));
        public CisGraphDocument ReadGraph()
        {
            var snapshot = new GraphSnapshotReader(new CisRepositoryContextResolver()).Read(_root);
            Assert.Equal(0, snapshot.ExitCode);
            return Assert.IsType<CisGraphDocument>(snapshot.Graph);
        }


        public bool Exists(string path) => File.Exists(Path.Combine(_root, path));

        public void Remove(string relative) => File.Delete(Path.Combine(_root, relative));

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
        public Action<CisRepositoryContext>? BeforeDiscover { get; set; }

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
            BeforeDiscover?.Invoke(context);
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
