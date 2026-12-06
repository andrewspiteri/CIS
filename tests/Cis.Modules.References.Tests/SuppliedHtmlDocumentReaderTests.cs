using System.Text.Json;
using Cis.Abstractions;
using Cis.Modules.Repository;

namespace Cis.Modules.References.Tests;

public sealed class SuppliedHtmlDocumentReaderTests
{
    [Fact]
    public void ImportProjectsSafeTextTablesAndProvenanceWithoutAdoptingConcepts()
    {
        using var repository = new SourceRepository();
        repository.Write("inputs/design.json", JsonSerializer.Serialize(new[]
        {
            new
            {
                id = "accepted-input",
                title = "Order design",
                html = """
                    <h2 id="domain">Order concepts</h2>
                    <p>Orders &amp; dispatch. &lt;literal&gt;</p>
                    <script>untrusted-script-body</script>
                    <svg><svg><text>diagram-label</text></svg><text>nested-label</text></svg>
                    <img src="https://example.invalid/never-fetch">
                    <table data-cis-model="conceptual">
                    <tr><th>Entity</th><th>Relationship</th><th>Target</th><th>Cardinality</th></tr>
                    <tr id="delivery"><td>Order</td><td>can arrange</td><td>Delivery</td><td>0..1</td></tr>
                    </table>
                    """,
            },
            new
            {
                id = "alternative-input",
                title = "Alternative design",
                html = """
                    <table data-cis-model="conceptual">
                    <tr><th>Entity</th><th>Relationship</th><th>Target</th><th>Cardinality</th></tr>
                    <tr><td>Order</td><td>can arrange</td><td>Delivery</td><td>1..n</td></tr>
                    </table>
                    """,
            },
        }));

        var imported = repository.Service.Import(repository.Path, "inputs/design.json", "Reference", "fixture-author", "Evaluate conceptual evidence.");

        Assert.Equal(0, imported.ExitCode);
        var source = Assert.Single(imported.Sources);
        Assert.Contains("| html-wrapper |", repository.Read("docs/references/source-evidence.md"), StringComparison.Ordinal);
        Assert.Equal("Reference", source.Assessment);
        Assert.Equal(source.RegisteredDigest, source.DetectedDigest);
        var projection = repository.Read(source.ProjectionPath! + "/content.md");
        Assert.Contains("Orders &amp; dispatch", projection, StringComparison.Ordinal);
        Assert.Contains("&lt;literal&gt;", projection, StringComparison.Ordinal);
        Assert.Contains("| Entity | Relationship | Target | Cardinality |", projection, StringComparison.Ordinal);
        Assert.Contains("Draft conceptual source evidence", projection, StringComparison.Ordinal);
        Assert.DoesNotContain("untrusted", projection, StringComparison.Ordinal);
        Assert.DoesNotContain("diagram", projection, StringComparison.Ordinal);
        Assert.DoesNotContain("nested", projection, StringComparison.Ordinal);
        Assert.DoesNotContain("never", projection, StringComparison.Ordinal);
        Assert.Contains(imported.Diagnostics, finding => finding.Contains("cardinality and require precedence review", StringComparison.Ordinal));
        Assert.Contains(imported.Diagnostics, finding => finding.Contains("script", StringComparison.Ordinal) && finding.Contains("svg", StringComparison.Ordinal));
        Assert.Contains(repository.Service.Status(repository.Path, source.Id).Diagnostics,
            finding => finding.Contains("cardinality and require precedence review", StringComparison.Ordinal));
        var map = JsonSerializer.Deserialize<SourceEvidenceAnchor[]>(repository.Read(source.ProjectionPath! + "/source-map.json"),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var heading = Assert.Single(map, item => item.ParagraphId == "domain");
        var row = Assert.Single(map, item => item.ParagraphId == "delivery");
        Assert.Equal("records/accepted-input", row.Part);
        Assert.Equal(heading.Anchor, row.HeadingPath);
        Assert.Equal("Order | can arrange | Delivery | 0..1", row.Text);
        Assert.False(File.Exists(System.IO.Path.Combine(repository.Path, "docs/references/erd.md")));
    }

    [Fact]
    public void UnsupportedWrapperFailsBeforeCatalogOrRegistryWrite()
    {
        using var repository = new SourceRepository();
        var catalog = repository.Read("docs/catalog.yml");
        repository.Write("inputs/config.json", """{"features":{"enabled":true}}""");

        var imported = repository.Service.Import(repository.Path, "inputs/config.json", "Reference", "fixture-author", "Check format.");

        Assert.NotEqual(0, imported.ExitCode);
        Assert.Contains(imported.Diagnostics, finding => finding.Contains("required text field 'id'", StringComparison.Ordinal));
        Assert.Equal(catalog, repository.Read("docs/catalog.yml"));
        Assert.False(File.Exists(System.IO.Path.Combine(repository.Path, "docs/references/source-evidence.md")));
    }

    [Fact]
    public void ChangedWrapperPreservesAcceptedBasisAndReportsInvalidContent()
    {
        using var repository = new SourceRepository();
        repository.Write("inputs/design.json", """
            {"id":"model","title":"Model","html":"<h1 id='scope'>Scope</h1><p id='decision'>Initial design</p>"}
            """);
        var registered = Assert.Single(repository.Service.Import(repository.Path, "inputs/design.json", "Reference",
            "fixture-author", "Reconcile a supplied design.").Sources);
        var registry = repository.Read("docs/references/source-evidence.md");
        var map = JsonSerializer.Deserialize<SourceEvidenceAnchor[]>(repository.Read(registered.ProjectionPath! + "/source-map.json"),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var decision = Assert.Single(map, item => item.ParagraphId == "decision");
        repository.Write("docs/specs/business-requirements.md", $"# BRD\n\n- {registered.Id}#{decision.Anchor}\n");

        repository.Write("inputs/design.json", """
            {"id":"model","title":"Model","html":"<h1 id='scope'>Scope</h1><p id='decision'>Changed design</p>"}
            """);
        var rebuilt = repository.Service.Build(repository.Path, registered.Id);
        var changed = Assert.Single(rebuilt.Sources);
        Assert.Equal("changed", changed.Status);
        Assert.Equal(registered.RegisteredDigest, changed.RegisteredDigest);
        Assert.True(changed.MaterialToBrd);
        Assert.Equal(registry, repository.Read("docs/references/source-evidence.md"));

        repository.Write("inputs/design.json", """{"id":"model","title":"Model","html":"<script>unclosed"}""");
        var rejected = repository.Service.Build(repository.Path, registered.Id);
        Assert.NotEqual(0, rejected.ExitCode);
        Assert.Equal("invalid", Assert.Single(rejected.Sources).Status);
        Assert.Equal(registry, repository.Read("docs/references/source-evidence.md"));
    }

    [Fact]
    public void ConceptualAssessmentHonorsAdoptedPrecedenceAndReportsUnresolvedAdoptedConflicts()
    {
        using var repository = new SourceRepository();
        repository.Write("inputs/accepted.json", Wrapper("approved-model-source", "0..1"));
        repository.Write("inputs/reference.json", Wrapper("reference-model-source", "1..n"));
        Assert.Equal(0, repository.Service.Import(repository.Path, "inputs/accepted.json", "Adopted", "fixture-author", "Source authority.").ExitCode);
        Assert.Equal(0, repository.Service.Import(repository.Path, "inputs/reference.json", "Reference", "fixture-author", "Supporting source.").ExitCode);

        var report = repository.Service.AssessConceptualModel(repository.Path);
        var model = Assert.IsType<CisReferenceFamilyAssessment>(report.Family);
        Assert.Equal("conceptual-model", model.Kind);
        Assert.Equal("required", model.Applicability);
        Assert.Equal("complete", model.Coverage);
        Assert.Equal("docs/references/conceptual-model.md", model.CanonicalPath);
        var relation = Assert.Single(model.Facts);
        Assert.Equal("inputs/accepted.json", relation.SourcePath);
        Assert.Equal("conceptual-relationship", relation.Properties!["factKind"]);
        Assert.Equal("0..1", relation.Properties["cardinality"]);
        Assert.Equal("approved-model-source", relation.Properties["recordId"]);
        Assert.Equal("declared-relation", relation.Properties["elementId"]);
        Assert.Contains(report.Findings, item => item.Code == "CIS-DOC-MAINT-006" && item.Severity == "warning");
        Assert.Equal(model.SemanticDigest, repository.Service.AssessConceptualModel(repository.Path).Family?.SemanticDigest);
        Assert.False(File.Exists(System.IO.Path.Combine(repository.Path, model.CanonicalPath)));

        Assert.Equal(0, repository.Service.Import(repository.Path, "inputs/reference.json", "Adopted", "fixture-author", "Adopted second source.").ExitCode);
        var conflict = repository.Service.AssessConceptualModel(repository.Path);
        Assert.Equal("partial", conflict.Family?.Coverage);
        Assert.Equal(2, conflict.Family?.Facts.Count);
        Assert.Contains(conflict.Findings, item => item.Code == "CIS-DOC-MAINT-006" && item.Severity == "error");
    }

    [Fact]
    public void ConceptualAssessmentDoesNotPromoteStaleAdoptedInputOrInferFromProse()
    {
        using var repository = new SourceRepository();
        repository.Write("inputs/background.json", """{"id":"context","title":"Context","html":"<p>An order can arrange delivery.</p>"}""");
        Assert.Equal(0, repository.Service.Import(repository.Path, "inputs/background.json", "Reference", "fixture-author", "Context only.").ExitCode);
        Assert.Null(repository.Service.AssessConceptualModel(repository.Path).Family);

        repository.Write("inputs/accepted.json", Wrapper("accepted", "0..1"));
        Assert.Equal(0, repository.Service.Import(repository.Path, "inputs/accepted.json", "Adopted", "fixture-author", "Source authority.").ExitCode);
        repository.Write("inputs/accepted.json", Wrapper("accepted", "1..n"));
        var stale = repository.Service.AssessConceptualModel(repository.Path);
        Assert.Equal("partial", stale.Family?.Coverage);
        Assert.Empty(stale.Family!.Facts);
        Assert.Contains(stale.Findings, item => item.Code == "CIS-DOC-MAINT-005" && item.Severity == "error");
    }

    private static string Wrapper(string id, string cardinality) => JsonSerializer.Serialize(new
    {
        id,
        title = "Concept relationships",
        html = $$"""
            <table data-cis-model="conceptual">
            <tr><th>Entity</th><th>Relationship</th><th>Target</th><th>Cardinality</th></tr>
            <tr id="declared-relation"><td>Order</td><td>can arrange</td><td>Delivery</td><td>{{cardinality}}</td></tr>
            </table>
            """,
    });

    private sealed class SourceRepository : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("cis-html-wrapper-").FullName;
        public SourceEvidenceProjectionService Service { get; } = new(new CisRepositoryContextResolver(), new DocumentationCatalogMerger());

        public SourceRepository()
        {
            Write(".cis/repository.yml", "schema_version: 1\nrepository:\n  id: html-fixture\ndocumentation_root: docs\n");
            Write("docs/catalog.yml", "schema_version: 1\nrepository: html-fixture\ndocuments:\n");
        }

        public void Write(string relative, string content)
        {
            var file = System.IO.Path.Combine(Path, relative);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);
        }

        public string Read(string relative) => File.ReadAllText(System.IO.Path.Combine(Path, relative));

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
