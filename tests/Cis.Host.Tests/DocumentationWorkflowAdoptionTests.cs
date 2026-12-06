namespace Cis.Host.Tests;

public sealed partial class CisHostBuilderTests
{
    [Fact]
    public void DocumentationPublicationAdoptsSameNamedWorkflowsBySource()
    {
        using var fixture = new DocumentationPublicationFixture(buildGraph: true);
        const string reference = "docs/references/workflow-state-dictionary.md";
        fixture.Write("src/Orders/DeliveryStatus.cs", "namespace Orders; public enum DeliveryStatus { Pending, Complete }");
        fixture.Write("src/Billing/DeliveryStatus.cs", "namespace Billing; public enum DeliveryStatus { Pending, Complete }");
        fixture.Write(reference, ReferenceForAdoption("workflow-state-dictionary", """
            | Workflow ID | Workflow | State | Meaning | Allowed transitions | Triggering commands | Blocking rules | Terminal | Visibility / search behavior | Status | Evidence |
            | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
            | WF-ORDERS-DELIVERY | DeliveryStatus | Pending | Waiting for the warehouse | Complete | pack order | unknown | no | unknown | Verified | unknown |
            | WF-ORDERS-DELIVERY | DeliveryStatus | Complete | Order received by customer | unknown | dispatch order | unknown | yes | unknown | Verified | src/Orders/DeliveryStatus.cs:1 |
            """));

        var result = fixture.ApplyPreview();
        Assert.True(result.ExitCode == 0, result.StandardOutput + result.StandardError);

        var rows = ManagedPublicationTable(fixture.Read(reference)).Split('\n')
            .Where(line => line.StartsWith("| WF-", StringComparison.Ordinal)).ToArray();
        Assert.Equal(4, rows.Length);
        Assert.Contains(rows, row => row.StartsWith("| WF-ORDERS-DELIVERY | DeliveryStatus | Pending | Waiting for the warehouse | Complete | pack order |", StringComparison.Ordinal)
            && row.Contains("| Verified | src/Orders/DeliveryStatus.cs |", StringComparison.Ordinal));
        Assert.Contains(rows, row => row.StartsWith("| WF-ORDERS-DELIVERY | DeliveryStatus | Complete | Order received by customer |", StringComparison.Ordinal));
        Assert.Equal(2, rows.Count(row => row.StartsWith("| WF-BILLING-DELIVERY-STATUS | DeliveryStatus |", StringComparison.Ordinal)
            && row.Contains("| Draft | src/Billing/DeliveryStatus.cs |", StringComparison.Ordinal)));
        Assert.Equal(0, fixture.Run("--check").ExitCode);

        fixture.Write("src/Orders/DeliveryStatus.cs", "namespace Orders; // Prior workflow declaration removed.");
        var afterRemoval = fixture.ApplyPreview();
        Assert.True(afterRemoval.ExitCode == 0, afterRemoval.StandardOutput + afterRemoval.StandardError);
        var remaining = ManagedPublicationTable(fixture.Read(reference));
        Assert.Contains("| WF-BILLING-DELIVERY-STATUS | DeliveryStatus | Pending |", remaining, StringComparison.Ordinal);
        Assert.DoesNotContain("WF-ORDERS-DELIVERY", remaining, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Run("--check").ExitCode);
    }

    [Fact]
    public void DocumentationPublicationRequiresSourceForAmbiguousWorkflowAdoption()
    {
        using var fixture = new DocumentationPublicationFixture(buildGraph: true);
        const string reference = "docs/references/workflow-state-dictionary.md";
        fixture.Write("src/Orders/DeliveryStatus.cs", "namespace Orders; public enum DeliveryStatus { Pending, Complete }");
        fixture.Write("src/Billing/DeliveryStatus.cs", "namespace Billing; public enum DeliveryStatus { Pending, Complete }");
        var authored = ReferenceForAdoption("workflow-state-dictionary", """
            | Workflow ID | Workflow | State | Meaning | Allowed transitions | Triggering commands | Blocking rules | Terminal | Visibility / search behavior | Status |
            | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
            | WF-ORDERS-DELIVERY | DeliveryStatus | Pending | Waiting for the warehouse | Complete | pack order | unknown | no | unknown | Verified |
            | WF-ORDERS-DELIVERY | DeliveryStatus | Complete | Order received by customer | unknown | dispatch order | unknown | yes | unknown | Verified |
            """);
        fixture.Write(reference, authored);

        var checkedResult = fixture.Run("--check");
        Assert.Equal(5, checkedResult.ExitCode);
        Assert.Contains("CIS-DOC-MAINT-007", checkedResult.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("WF-ORDERS-DELIVERY", checkedResult.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("src/Billing/DeliveryStatus.cs", checkedResult.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("src/Orders/DeliveryStatus.cs", checkedResult.StandardOutput, StringComparison.Ordinal);

        var applied = fixture.ApplyPreview();
        Assert.Equal(5, applied.ExitCode);
        Assert.Equal(authored, fixture.Read(reference));
    }

    [Fact]
    public void DocumentationPublicationReportsSameNamedWorkflowsWithinOneSource()
    {
        using var fixture = new DocumentationPublicationFixture(buildGraph: true);
        fixture.Write("src/DeliveryStatus.cs",
            "namespace Orders { public enum DeliveryStatus { Pending } } namespace Billing { public enum DeliveryStatus { Pending } }");

        var checkedResult = fixture.Run("--check");
        Assert.Equal(5, checkedResult.ExitCode);
        Assert.Contains("More than one workflow declaration has the same name within one source file", checkedResult.StandardOutput, StringComparison.Ordinal);
        Assert.False(fixture.Exists("docs/references/workflow-state-dictionary.md"));
    }
}
