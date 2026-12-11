using System.Security.Cryptography;
using System.Text;
using Cis.Abstractions;
using Cis.Modules.References;

namespace Cis.Modules.References.Tests;

public sealed class PostgreSqlCatalogExportTests
{
    private const string SourcePath = "database/rendered-input.sql";
    private const string ExportPath = "database/hash.schema-export.json";
    private const string Basis = "CREATE DOMAIN balance AS numeric;\n";
    private static readonly string Digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Basis)));

    [Fact]
    public void ReadsNativeFactsUsingSourceDigestsAndPreservesConstraintsAndBackingIndexes()
    {
        var result = Discover(Export(), Basis.ReplaceLineEndings("\r\n"));

        Assert.Equal("complete", result.Coverage);
        Assert.Equal([SourcePath], result.VerifiedExportSources);
        var child = Assert.Single(result.Observations, item => item.Kind == "erd" && item.Properties!["table"] == "items_0");
        Assert.Equal("\"public\".\"items\"", child.Properties!["partitionParent"]);
        Assert.Equal("FOR VALUES WITH (modulus 2, remainder 0)", child.Properties["partitionBound"]);
        Assert.Contains(result.Observations, item => item.Kind == "data-dictionary"
            && item.Properties!["factKind"] == "primary-key" && item.Properties["name"] == "items_pkey");
        Assert.Contains(result.Observations, item => item.Kind == "data-dictionary"
            && item.Properties!["factKind"] == "index" && item.Properties["name"] == "items_pkey");
        Assert.Contains(result.Observations, item => item.Kind == "data-dictionary"
            && item.Properties!["factKind"] == "not-null" && item.Properties["name"] == "items_amount_nn");
        Assert.Contains(result.Observations, item => item.Kind == "data-dictionary"
            && item.Properties!["factKind"] == "constraint-trigger" && item.Properties["name"] == "audit_amount");
        var domain = Assert.Single(result.Observations, item => item.Properties!["factKind"] == "domain");
        Assert.Equal("numeric", domain.Properties!["baseType"]);
        Assert.Contains(result.Observations, item => item.Properties!["factKind"] == "enum");
    }

    [Fact]
    public void RefusesAStaleOrIncompleteCatalogBasis()
    {
        var stale = Discover(Export(), Basis + "ALTER DOMAIN balance SET DEFAULT 1;\n");
        Assert.NotEqual("complete", stale.Coverage);
        Assert.Empty(stale.Observations);
        Assert.Contains(stale.Findings, finding => finding.Code == "CIS-DOC-MAINT-005");

        var omittedType = Discover(Export(), Basis,
            new CisReferenceSourceFile("database/extra.sql", "CREATE TYPE currency AS ENUM ('EUR');"));
        Assert.Equal("partial", omittedType.Coverage);
        Assert.Contains(omittedType.Findings, finding => finding.Evidence.Contains("database/extra.sql"));
    }

    [Theory]
    [InlineData("\"nullable\":false,", "")]
    [InlineData("\"name\":\"items_0\"", "\"name\":\"items\"")]
    [InlineData("\"parentTable\":\"items\"", "\"parentTable\":\"absent\"")]
    [InlineData("\"parentIndex\":\"items_pkey\"", "\"parentIndex\":\"absent\"")]
    [InlineData("\"catalog\":", "\"sql\":\"CREATE TABLE sample (id int)\",\"catalog\":")]
    public void RefusesIncompleteOrInconsistentFacts(string original, string replacement)
    {
        var export = Export();
        Assert.Contains(original, export, StringComparison.Ordinal);
        var result = Discover(export.Replace(original, replacement, StringComparison.Ordinal), Basis);

        Assert.NotEqual("complete", result.Coverage);
        Assert.Contains(result.Findings, finding => finding.Code == "CIS-DOC-MAINT-003");
    }

    private static CisSchemaReferenceDiscovery Discover(string export, string basis, params CisReferenceSourceFile[] extra)
        => new PostgreSqlSchemaDiscovery().Discover(new(".", "./docs", "neutral"),
        [
            new(PostgreSqlSchemaDiscovery.BindingsPath, $$"""
                {"schemaVersion":1,"targets":[{"id":"hash","defaultSchema":"public","sources":[{"path":"{{ExportPath}}","format":"export"}]}]}
                """),
            new(ExportPath, export),
            new(SourcePath, basis),
            .. extra,
        ]);

    private static string Export() => $$$"""
        {"schemaVersion":2,"target":"hash","generator":"PostgreSQL test catalog","sourceDigests":{"{{{SourcePath}}}":"{{{Digest}}}"},
        "catalog":{"tables":[
          {"schema":"public","name":"items","partitionKey":"HASH (id)",
           "columns":[{"name":"id","nullable":false,"type":"integer"},{"name":"amount","nullable":false,"type":"balance"}],
           "constraints":[{"name":"items_pkey","kind":"primary-key","columns":["id"],"definition":"PRIMARY KEY (id)"},
                          {"name":"items_amount_nn","kind":"not-null","columns":["amount"],"definition":"NOT NULL amount"},
                          {"name":"audit_amount","kind":"constraint-trigger","columns":[],"definition":"TRIGGER DEFERRABLE INITIALLY DEFERRED"}],
           "indexes":[{"name":"items_pkey","columns":["id"],"definition":"CREATE UNIQUE INDEX items_pkey ON public.items (id)",
                       "unique":true,"partial":false,"valid":true,"hasExpressions":false}]},
          {"schema":"public","name":"items_0","parentSchema":"public","parentTable":"items","partitionBound":"FOR VALUES WITH (modulus 2, remainder 0)",
           "columns":[{"name":"id","nullable":false,"type":"integer"},{"name":"amount","nullable":false,"type":"balance"}],
           "constraints":[],"indexes":[{"name":"items_0_pkey","columns":["id"],"definition":"CREATE UNIQUE INDEX items_0_pkey ON public.items_0 (id)",
           "unique":true,"partial":false,"valid":true,"hasExpressions":false,"parentSchema":"public","parentIndex":"items_pkey"}]}],
        "types":[{"schema":"public","name":"balance","kind":"domain","baseType":"numeric","nullable":true,
                  "constraints":[{"name":"positive","definition":"CHECK (VALUE >= 0)"}]},
                 {"schema":"public","name":"state","kind":"enum","labels":["open","closed"]}]}}
        """;
}
