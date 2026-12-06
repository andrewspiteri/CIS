using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cis.Abstractions;

namespace Cis.Modules.References.Tests;

public sealed class PostgreSqlSchemaDiscoveryTests
{
    [Fact]
    public void StandaloneBaselinePreservesQualifiedTablesTypesAndPhysicalCardinality()
    {
        var result = Discover(new CisReferenceSourceFile("schema.sql", """
            -- CREATE TABLE ignored (id integer);
            CREATE TABLE public."Accounts" (
                region text NOT NULL,
                id integer NOT NULL,
                PRIMARY KEY (region, id)
            );
            CREATE TABLE public.accounts (count numeric(8, 2) DEFAULT 0);
            CREATE TABLE other.accounts (id integer PRIMARY KEY);
            CREATE TABLE public.usage (
                parent_region text NOT NULL,
                parent_id integer NULL,
                apparent_fk_id integer,
                UNIQUE (parent_region, parent_id),
                FOREIGN KEY (parent_region, parent_id) REFERENCES public."Accounts" (region, id) ON DELETE CASCADE
            );
            """));

        Assert.Equal("required", result.Applicability);
        Assert.Equal("complete", result.Coverage);
        Assert.Empty(result.Findings);
        var entities = result.Observations.Where(item => item.Kind == "erd" && Property(item, "factKind") == "table").ToArray();
        Assert.Equal(4, entities.Length);
        Assert.Equal(4, entities.Select(item => item.Identity).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var field = Assert.Single(result.Observations, item => Property(item, "column") == "count");
        Assert.Equal("numeric ( 8 , 2 )", Property(field, "type"));
        Assert.Equal("0", Property(field, "default"));
        var relation = Assert.Single(result.Observations, item => item.Kind == "erd" && Property(item, "factKind") == "foreign-key");
        Assert.Equal("\"public\".\"Accounts\"", Property(relation, "referencedTable"));
        Assert.Equal("0", Property(relation, "minimum"));
        Assert.Equal("1", Property(relation, "maximum"));
        Assert.Equal("0", Property(relation, "inverseMinimum"));
        Assert.Equal("1", Property(relation, "inverseMaximum"));
        Assert.Equal("cascade", Property(relation, "onDelete"));
    }

    [Fact]
    public void OrderedGuardedMigrationAppliesChangesAndDoesNotUnionHistoricalObjects()
    {
        var baseline = new CisReferenceSourceFile("install.sql", """
            CREATE SCHEMA IF NOT EXISTS __SCHEMA__;
            CREATE TABLE __SCHEMA__.people (id bigint PRIMARY KEY, label text, redundant text);
            CREATE TABLE __SCHEMA__.historical (id bigint PRIMARY KEY);
            """);
        var migration = new CisReferenceSourceFile("migration.sql", """
            DO $migration$
            BEGIN
                IF (SELECT version FROM versions) IS DISTINCT FROM 1 THEN
                    RAISE EXCEPTION 'Unexpected version';
                END IF;
                LOCK TABLE __SCHEMA__.people IN ACCESS EXCLUSIVE MODE;
                ALTER TABLE __SCHEMA__.people ALTER COLUMN label SET NOT NULL,
                    DROP COLUMN redundant, ADD COLUMN amount numeric(12, 4) CHECK (amount >= 0);
                ALTER TABLE __SCHEMA__.people RENAME COLUMN label TO display_label;
                ALTER TABLE __SCHEMA__.people RENAME TO residents;
                DROP TABLE __SCHEMA__.historical;
                CREATE TABLE __SCHEMA__.profile (
                    resident bigint PRIMARY KEY REFERENCES __SCHEMA__.residents(id) ON UPDATE CASCADE,
                    enabled boolean NOT NULL DEFAULT true
                );
                CREATE INDEX enabled_profile ON __SCHEMA__.profile (resident) WHERE enabled;
                UPDATE versions SET version = 2;
            END;
            $migration$;
            """);
        var binding = Binding(new { path = "install.sql", format = "sql" }, new { path = "migration.sql", format = "sql" });
        var result = Discover(binding, migration, baseline);

        Assert.Equal("complete", result.Coverage);
        Assert.Empty(result.Findings);
        Assert.Equal(new[] { PostgreSqlSchemaDiscovery.BindingsPath, "install.sql", "migration.sql" }, result.SourcePaths);
        Assert.DoesNotContain(result.Observations, item => Property(item, "table") is "people" or "historical"
            || Property(item, "column") is "label" or "redundant");
        var renamed = Assert.Single(result.Observations, item => Property(item, "column") == "display_label");
        Assert.Equal("false", Property(renamed, "nullable"));
        Assert.Equal("migration.sql", renamed.SourcePath);
        var foreignKey = Assert.Single(result.Observations, item => item.Kind == "erd" && Property(item, "factKind") == "foreign-key");
        Assert.Equal("\"selected\".\"residents\"", Property(foreignKey, "referencedTable"));
        Assert.Equal("1", Property(foreignKey, "minimum"));
        Assert.Equal("1", Property(foreignKey, "inverseMaximum"));
        Assert.Contains(result.Observations, item => Property(item, "factKind") == "index" && Property(item, "partial") == "true");

        var unbound = Discover(baseline, migration);
        Assert.Equal("unsupported", unbound.Coverage);
        Assert.Contains(unbound.Findings, item => item.Code == "CIS-DOC-MAINT-001");
        var unavailable = Discover(binding, baseline);
        Assert.Equal("unavailable", unavailable.Coverage);
        Assert.Contains(unavailable.Findings, item => item.Evidence.Contains("migration.sql"));
    }

    [Fact]
    public void StaticCSharpMethodBindingSupportsLocalIdentifierHelpersAndInlineCommandLiterals()
    {
        var source = new CisReferenceSourceFile("Schema.cs", """"
            namespace Demo;
            static class Schema
            {
                static string Install(string schema)
                {
                    string Table(string name) => Identifiers.Table(schema, name);
                    return $"""
                        CREATE TABLE {Table("parent")} (id uuid PRIMARY KEY);
                        """;
                }

                static void Migrate(string schema)
                {
                    string Table(string name) => Identifiers.Table(schema, name);
                    _ = Sql.Command($"""
                        CREATE TABLE {Table("child")} (
                            id uuid PRIMARY KEY,
                            parent_id uuid NOT NULL REFERENCES {Table("parent")}(id));
                        INSERT INTO {Table("child")} SELECT id, id FROM {Table("parent")};
                        """);
                }
            }
            """");
        var result = Discover(Binding(
            new { path = "Schema.cs", format = "csharp", method = "Demo.Schema.Install", identifierHelper = "Identifiers.Table", schemaArgument = "schema" },
            new { path = "Schema.cs", format = "csharp", method = "Migrate", identifierHelper = "Identifiers.Table", schemaArgument = "schema" }), source);

        Assert.Equal("complete", result.Coverage);
        Assert.Empty(result.Findings);
        var relation = Assert.Single(result.Observations, item => item.Kind == "erd" && Property(item, "factKind") == "foreign-key");
        Assert.Equal("\"selected\".\"parent\"", Property(relation, "referencedTable"));
        Assert.Equal(18, relation.Line);
    }

    [Fact]
    public void UnresolvedStructuralBranchRetainsSupportedFactsAndBlocksCoverage()
    {
        var result = Discover(Binding(new { path = "schema.sql", format = "sql" }), new("schema.sql", """
            CREATE TABLE supported (id integer PRIMARY KEY);
            DO $migration$
            BEGIN
                IF runtime_choice() THEN
                    CREATE TABLE a (id integer);
                ELSE
                    CREATE TABLE b (id integer);
                END IF;
            END;
            $migration$;
            CREATE TABLE unresolved (id integer REFERENCES a (id));
            """));
        Assert.Equal("partial", result.Coverage);
        Assert.Contains(result.Observations, item => Property(item, "table") == "supported");
        Assert.DoesNotContain(result.Observations, item => Property(item, "table") is "a" or "b");
        Assert.All(result.Findings, item => Assert.Equal("CIS-DOC-MAINT-003", item.Code));
        Assert.Equal(2, result.Findings.Count);
    }

    [Fact]
    public void CurrentExportResolvesOpaqueSourceAndStaleExportCannotProduceFacts()
    {
        const string opaque = """string Schema() => "CREATE TABLE " + NameAtRuntime();""";
        const string path = "schema.schema-export.json";
        var basis = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(opaque)));
        var binding = Binding(new { path, format = "export" });
        var export = new CisReferenceSourceFile(path, JsonSerializer.Serialize(new
        {
            schemaVersion = 1, target = "example", generator = "example export",
            sourceDigests = new Dictionary<string, string> { ["Schema.cs"] = basis },
            sql = "CREATE TABLE exported (id integer PRIMARY KEY);",
        }));
        var current = Discover(binding, export, new("Schema.cs", opaque));
        var stale = Discover(binding, export, new("Schema.cs", opaque + "\n"));
        Assert.Equal("complete", current.Coverage);
        Assert.Contains("Schema.cs", current.SourcePaths);
        Assert.Equal("unsupported", stale.Coverage);
        Assert.Empty(stale.Observations);
        Assert.Contains(stale.Findings, item => item.Message.Contains("stale", StringComparison.Ordinal));
    }

    [Fact]
    public void NonSchemaSourceAndUnsafeBindingDoNotProduceFacts()
    {
        var absent = Discover(
            new("src/Read.cs", "// CREATE TABLE pretend (id integer);"),
            new("src/GuideBuilder.cs", """var example = "# Example\n\nCREATE TABLE pretend (id integer);";"""),
            new("src/Classifier.cs", """var keywords = new[] { "create table", "alter table", "drop table" };"""),
            new("src/Parser.cs", """throw new InvalidDataException("A SQL ALTER TABLE declaration is missing its action.");"""),
            new("src/Migrations.cs", """throw new InvalidDataException("DROP TABLE has foreign key dependents in the selected target.");"""),
            new("src/query.sql", "SELECT id FROM something;"));
        Assert.Equal("not-applicable", absent.Applicability);
        Assert.Empty(absent.Observations);
        var unsafePath = Discover(Binding(new { path = "../private.sql", format = "sql" }));
        Assert.Equal("unsupported", unsafePath.Coverage);
        Assert.Contains(unsafePath.Findings, item => item.Code == "CIS-DOC-MAINT-001");
        Assert.DoesNotContain(unsafePath.Findings.SelectMany(item => item.Evidence), path => path.Contains("private.sql", StringComparison.Ordinal));
    }

    [Fact]
    public void ActualUnboundEmbeddedDdlRequiresCoverageEvenForAnUnsupportedDialect()
    {
        var result = Discover(
            new CisReferenceSourceFile("src/Store.cs", """const string SqliteSql = "CREATE TABLE local_cache (key TEXT PRIMARY KEY) WITHOUT ROWID;";"""));

        Assert.Equal("required", result.Applicability);
        Assert.Equal("unsupported", result.Coverage);
        Assert.Contains("src/Store.cs", result.SourcePaths);
        Assert.Empty(result.Observations);
    }

    [Fact]
    public void LiteralCredentialDefaultsAndChecksAreExcludedFromPublishedFacts()
    {
        var result = Discover(new CisReferenceSourceFile("schema.sql", """
            CREATE TABLE settings (
                id integer PRIMARY KEY,
                "accessToken" text DEFAULT 'synthetic-sensitive-value' CHECK ("accessToken" <> 'synthetic-forbidden-value'),
                service_url text DEFAULT 'postgresql://demo:synthetic-dsn-value@example.invalid/catalog',
                environment text DEFAULT 'development'
            );
            """));
        Assert.Equal("complete", result.Coverage);
        Assert.All(result.Observations, item => Assert.DoesNotContain(
            item.Properties ?? new Dictionary<string, string>(), pair => pair.Value.Contains("synthetic-", StringComparison.Ordinal)));
        Assert.Contains(result.Observations, item => Property(item, "column") == "accessToken"
            && Property(item, "sensitive") == "yes" && Property(item, "default") == "[redacted]");
        Assert.Contains(result.Observations, item => Property(item, "column") == "environment"
            && Property(item, "default") == "'development'");
    }

    private static CisSchemaReferenceDiscovery Discover(params CisReferenceSourceFile[] sources)
        => new PostgreSqlSchemaDiscovery().Discover(new CisReferenceDiscoveryContext(".", "./docs", "neutral"), sources);

    private static string? Property(CisReferenceObservation item, string name) => item.Properties?.GetValueOrDefault(name);

    private static CisReferenceSourceFile Binding(params object[] entries)
        => new(PostgreSqlSchemaDiscovery.BindingsPath, JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            targets = new[] { new
            {
                id = "example",
                defaultSchema = "selected",
                schemaIdentifiers = new Dictionary<string, string> { ["__SCHEMA__"] = "selected" },
                sources = entries,
            } },
        }));
}
