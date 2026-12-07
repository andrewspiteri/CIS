using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cis.Abstractions;

namespace Cis.Modules.References.Tests;

public sealed class PostgreSqlSchemaDiscoveryTests
{
    private const string ParentChildSql = """
        CREATE TABLE parent (id integer PRIMARY KEY);
        CREATE TABLE child (id integer PRIMARY KEY, parent_id integer REFERENCES parent(id));
        """;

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
                IF false THEN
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
    public void VerifiedExportCoversAnOrderedMigrationWithUnresolvedRuntimeGuards()
    {
        var install = new CisReferenceSourceFile("install.sql", """
            DO $guard$ BEGIN
                IF current_setting('server_version_num')::integer < 180000 THEN
                    RAISE EXCEPTION 'Unsupported server version';
                END IF;
            END $guard$;
            CREATE TABLE selected.item (id integer PRIMARY KEY);
            """);
        var migration = new CisReferenceSourceFile("migrate.sql", """
            DO $migration$ BEGIN
                IF (SELECT value FROM schema_version) <> 1 THEN
                    RAISE EXCEPTION 'Unsupported schema version';
                END IF;
                ALTER TABLE selected.item ADD COLUMN label text NOT NULL;
            END $migration$;
            """);
        var direct = Discover(Binding(new { path = install.RelativePath, format = "sql" },
            new { path = migration.RelativePath, format = "sql" }), install, migration);
        Assert.Equal("partial", direct.Coverage);
        Assert.DoesNotContain(direct.Observations, item => Property(item, "column") == "label");

        const string exportPath = "schema.schema-export.json";
        var binding = Binding(new { path = exportPath, format = "export" });
        var export = new CisReferenceSourceFile(exportPath, JsonSerializer.Serialize(new
        {
            schemaVersion = 1, target = "example", generator = "fixture pg_dump",
            sourceDigests = new[] { install, migration }.ToDictionary(source => source.RelativePath,
                source => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source.Content.ReplaceLineEndings("\n"))))),
            sql = "CREATE TABLE selected.item (id integer PRIMARY KEY, label text NOT NULL);",
        }));
        var verified = Discover(binding, install, migration, export);
        Assert.Equal("complete", verified.Coverage);
        Assert.Empty(verified.Findings);
        Assert.Equal([install.RelativePath, migration.RelativePath], verified.VerifiedExportSources);
        Assert.Contains(verified.Observations, item => Property(item, "column") == "label" && Property(item, "nullable") == "false");

        var stale = Discover(binding, install, migration with { Content = migration.Content + "\n-- revised basis" }, export);
        Assert.Equal("unsupported", stale.Coverage);
        Assert.Empty(stale.Observations);
        Assert.Contains(stale.Findings, item => item.Code == "CIS-DOC-MAINT-005" && item.Evidence.Contains(migration.RelativePath));
    }

    [Fact]
    public void SourceBoundPgDumpPreservesIdentityModesAndSerialDefault()
    {
        var source = new CisReferenceSourceFile("schema.sql", """
            CREATE TABLE inventory.stock (
                id bigint GENERATED ALWAYS AS IDENTITY (START WITH 42 INCREMENT BY 5 CACHE 2) PRIMARY KEY,
                revision integer GENERATED BY DEFAULT AS IDENTITY (START WITH 10),
                item_no bigserial);
            """);
        const string exportPath = "schema.schema-export.json";
        var export = new CisReferenceSourceFile(exportPath, JsonSerializer.Serialize(new
        {
            schemaVersion = 1, target = "example", generator = "PostgreSQL 18 pg_dump fixture",
            sourceDigests = new Dictionary<string, string>
            {
                [source.RelativePath] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source.Content.ReplaceLineEndings("\n")))),
            },
            sql = """
                CREATE TABLE inventory.stock (id bigint NOT NULL, revision integer NOT NULL, item_no bigint NOT NULL);
                CREATE SEQUENCE inventory.stock_item_no_seq AS bigint START WITH 1 INCREMENT BY 1 NO MINVALUE NO MAXVALUE CACHE 1;
                ALTER SEQUENCE inventory.stock_item_no_seq OWNED BY inventory.stock.item_no;
                ALTER TABLE inventory.stock ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
                    SEQUENCE NAME inventory.stock_id_seq
                    START WITH 42
                    INCREMENT BY 5
                    NO MINVALUE
                    NO MAXVALUE
                    CACHE 2);
                ALTER TABLE inventory.stock ALTER COLUMN revision ADD GENERATED BY DEFAULT AS IDENTITY (
                    SEQUENCE NAME inventory.stock_revision_seq
                    START WITH 10
                    INCREMENT BY 1
                    NO MINVALUE
                    NO MAXVALUE
                    CACHE 1);
                ALTER TABLE ONLY inventory.stock ALTER COLUMN item_no SET DEFAULT nextval('inventory.stock_item_no_seq'::regclass);
                ALTER TABLE ONLY inventory.stock ADD CONSTRAINT stock_pkey PRIMARY KEY (id);
                """,
        }));

        var result = Discover(Binding(new { path = exportPath, format = "export" }), source, export);

        Assert.Equal("complete", result.Coverage);
        Assert.Empty(result.Findings);
        var id = Assert.Single(result.Observations, item => Property(item, "column") == "id");
        var revision = Assert.Single(result.Observations, item => Property(item, "column") == "revision");
        Assert.Equal("always as identity (sequence name inventory . stock_id_seq start with 42 increment by 5 no minvalue no maxvalue cache 2)",
            Property(id, "generated"));
        Assert.Equal("by default as identity (sequence name inventory . stock_revision_seq start with 10 increment by 1 no minvalue no maxvalue cache 1)",
            Property(revision, "generated"));
        Assert.All(new[] { id, revision }, column =>
        {
            Assert.Equal("false", Property(column, "nullable"));
            Assert.Null(Property(column, "default"));
        });
        var serial = Assert.Single(result.Observations, item => Property(item, "column") == "item_no");
        Assert.Equal("false", Property(serial, "nullable"));
        Assert.Contains("inventory.stock_item_no_seq", Property(serial, "default"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("OWNED BY inventory.stock.missing")]
    [InlineData("RESTART WITH 5")]
    public void SequenceAlterationsOutsideSupportedOwnershipAreReported(string action)
    {
        var result = Discover(Binding(new { path = "schema.sql", format = "sql" }), new("schema.sql", $"""
            CREATE TABLE inventory.stock (item_no bigint NOT NULL);
            CREATE SEQUENCE inventory.stock_item_no_seq;
            ALTER SEQUENCE inventory.stock_item_no_seq {action};
            """));

        Assert.Equal("partial", result.Coverage);
        Assert.Contains(result.Findings, item => item.Code == "CIS-DOC-MAINT-003");
    }

    [Theory]
    [InlineData("integer")]
    [InlineData("integer NOT NULL DEFAULT 0")]
    [InlineData("integer GENERATED ALWAYS AS IDENTITY")]
    [InlineData("integer GENERATED ALWAYS AS (base) STORED NOT NULL")]
    public void AddingIdentityRejectsNullableOrAlreadyGeneratedColumns(string declaration)
    {
        var result = Discover(Binding(new { path = "schema.sql", format = "sql" }), new("schema.sql", $"""
            CREATE TABLE stock (base integer, id {declaration});
            ALTER TABLE stock ADD COLUMN transient int, ALTER COLUMN id ADD GENERATED BY DEFAULT AS IDENTITY;
            """));

        Assert.Equal("partial", result.Coverage);
        Assert.Contains(result.Findings, item => item.Code == "CIS-DOC-MAINT-003"
            && item.Message.Contains("ADD GENERATED", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Observations, item => Property(item, "column") == "transient"
            || Property(item, "generated") == "by default as identity");
    }

    [Theory]
    [InlineData("DROP NOT NULL")]
    [InlineData("SET DEFAULT 5")]
    [InlineData("DROP DEFAULT")]
    public void IdentityColumnRejectsOrdinaryNullabilityAndDefaultActions(string action)
    {
        var result = Discover(Binding(new { path = "schema.sql", format = "sql" }), new("schema.sql", $"""
            CREATE TABLE stock (id bigint GENERATED ALWAYS AS IDENTITY);
            ALTER TABLE stock ALTER COLUMN id {action};
            """));

        Assert.Equal("partial", result.Coverage);
        Assert.Contains(result.Findings, item => item.Code == "CIS-DOC-MAINT-003"
            && item.Message.Contains("identity column", StringComparison.Ordinal));
        var id = Assert.Single(result.Observations, item => Property(item, "column") == "id");
        Assert.Equal("always as identity", Property(id, "generated"));
        Assert.Equal("false", Property(id, "nullable"));
        Assert.Null(Property(id, "default"));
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

    [Theory]
    [InlineData("CREATE TABLE records (id text DEFAULT 'unterminated);")]
    [InlineData("CREATE /* inventory */ UNLOGGED TABLE records (id text DEFAULT 'unterminated);")]
    public void MalformedUnboundEmbeddedDdlRequiresSchemaCoverage(string sql)
    {
        var result = Discover(new CisReferenceSourceFile("src/Store.cs", $"const string Ddl = \"{sql}\";"));

        Assert.Equal("required", result.Applicability);
        Assert.Equal("unsupported", result.Coverage);
        Assert.Equal("src/Store.cs", Assert.Single(result.SourcePaths));
        Assert.Contains(result.Findings, finding => finding.Code == "CIS-DOC-MAINT-001");

        var prose = Discover(new CisReferenceSourceFile("src/Error.cs",
            $"const string Guide = \"Example: {sql}\"; throw new Exception(\"{sql}\");"));
        Assert.Equal("not-applicable", prose.Applicability);
    }

    [Fact]
    public void IndexOnlyFilesArePartOfTheSchemaBasisAndAffectRelationshipFacts()
    {
        var baseline = new CisReferenceSourceFile("install.sql", ParentChildSql);
        var index = new CisReferenceSourceFile("index.sql", "CREATE UNIQUE INDEX child_parent_unique ON child (parent_id);");
        var remove = new CisReferenceSourceFile("remove.sql", "DROP INDEX child_parent_unique;");
        var baselineEntry = new { path = baseline.RelativePath, format = "sql" };
        var indexEntry = new { path = index.RelativePath, format = "sql" };
        var removeEntry = new { path = remove.RelativePath, format = "sql" };

        var unbound = Discover(baseline, index);
        Assert.Equal("unsupported", unbound.Coverage);
        Assert.Contains(index.RelativePath, unbound.SourcePaths);

        var omitted = Discover(Binding(baselineEntry), baseline, index);
        Assert.Equal("partial", omitted.Coverage);
        Assert.Contains(index.RelativePath, omitted.SourcePaths);
        Assert.Contains(omitted.Findings, finding => finding.Code == "CIS-DOC-MAINT-003" && finding.Evidence.Contains(index.RelativePath));

        var included = Discover(Binding(baselineEntry, indexEntry), baseline, index);
        Assert.Equal("complete", included.Coverage);
        Assert.Contains(included.Observations, item => Property(item, "factKind") == "index" && item.SourcePath == index.RelativePath);
        Assert.Equal("1", Property(ForeignKey(included), "inverseMaximum"));

        var removed = Discover(Binding(baselineEntry, indexEntry, removeEntry), baseline, index, remove);
        Assert.Equal("complete", removed.Coverage);
        Assert.Contains(remove.RelativePath, removed.SourcePaths);
        Assert.DoesNotContain(removed.Observations, item => Property(item, "factKind") == "index");
        Assert.Equal("many", Property(ForeignKey(removed), "inverseMaximum"));

        Assert.Equal("unavailable", Discover(Binding(baselineEntry, indexEntry), baseline).Coverage);
    }

    [Theory]
    [InlineData("CREATE UNLOGGED TABLE records (id integer PRIMARY KEY);")]
    [InlineData("CREATE LOCAL TEMP TABLE records (id integer PRIMARY KEY);")]
    [InlineData("CREATE FOREIGN TABLE records (id integer);")]
    public void UnsupportedTableModifiersRetainPersistenceAndBlockCompleteCoverage(string sql)
    {
        var result = Discover(new CisReferenceSourceFile("schema.sql", sql));
        Assert.Equal("required", result.Applicability);
        Assert.Equal("unsupported", result.Coverage);
        Assert.Contains("schema.sql", result.SourcePaths);
        Assert.Contains(result.Findings, item => item.Code == "CIS-DOC-MAINT-003");
    }

    [Fact]
    public void SqlCommentsBetweenKeywordsPreserveDdlMembership()
    {
        var result = Discover(new CisReferenceSourceFile("table.sql", """
            CREATE/* inventory */TABLE records (id integer PRIMARY KEY);
            """));
        Assert.Equal("complete", result.Coverage);
        Assert.Contains("table.sql", result.SourcePaths);
        Assert.Contains(result.Observations, item => Property(item, "table") == "records");
    }

    [Theory]
    [InlineData("parent_id")]
    [InlineData("parent_id ASC")]
    [InlineData("parent_id DESC")]
    [InlineData("parent_id DESC NULLS FIRST")]
    [InlineData("parent_id ASC NULLS LAST")]
    [InlineData("parent_id NULLS FIRST")]
    public void SortedUniqueIndexesRetainColumnsAndConstrainTheInverseRelationship(string key)
    {
        var result = Discover(new CisReferenceSourceFile("schema.sql",
            $"{ParentChildSql}\nCREATE UNIQUE INDEX child_parent_unique ON child ({key});"));
        Assert.Equal("complete", result.Coverage);
        var index = Assert.Single(result.Observations, item => Property(item, "factKind") == "index");
        Assert.Equal("\"parent_id\"", Property(index, "columns"));
        Assert.Equal("1", Property(ForeignKey(result), "inverseMaximum"));
    }

    [Fact]
    public void UnresolvedIndexKeyPreventsCompleteCoverage()
    {
        var result = Discover(new CisReferenceSourceFile("schema.sql",
            $"{ParentChildSql}\nCREATE UNIQUE INDEX child_parent_unique ON child ((parent_id + 1));"));
        Assert.Equal("partial", result.Coverage);
        Assert.Contains(result.Findings, finding => finding.Message.Contains("index key", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Observations, item => Property(item, "factKind") == "index");
    }

    [Fact]
    public void GuardedIndexNameLooksAtTheWholeSchemaAndAllowsTheSameNameInAnotherSchema()
    {
        var result = Discover(new CisReferenceSourceFile("schema.sql", ParentChildSql + """

            CREATE INDEX shared_name ON parent (id);
            CREATE UNIQUE INDEX IF NOT EXISTS shared_name ON child (parent_id);
            CREATE TABLE other.child (id integer PRIMARY KEY);
            CREATE INDEX IF NOT EXISTS shared_name ON other.child (id);
            """));

        Assert.Equal("complete", result.Coverage);
        Assert.Equal("many", Property(ForeignKey(result), "inverseMaximum"));
        var indexes = result.Observations.Where(item => Property(item, "factKind") == "index").ToArray();
        Assert.Equal(2, indexes.Length);
        Assert.Contains(indexes, item => Property(item, "schema") == "other");
        Assert.DoesNotContain(indexes, item => Property(item, "schema") == "public" && Property(item, "table") == "child");
    }

    [Theory]
    [InlineData("CREATE TABLE demo (id integer PRIMARY KEY);")]
    [InlineData("CREATE TABLE demo (id integer); ALTER TABLE demo ADD PRIMARY KEY (id);")]
    [InlineData("CREATE TABLE demo (PRIMARY KEY (id), id integer);")]
    public void PrimaryKeyRemovalPreservesNotNullUntilExplicitlyDropped(string create)
    {
        var binding = Binding(new { path = "schema.sql", format = "sql" });
        var dropKey = create + " ALTER TABLE demo DROP CONSTRAINT demo_pkey;";
        var kept = Discover(binding, new("schema.sql", dropKey));
        Assert.Equal("complete", kept.Coverage);
        Assert.DoesNotContain(kept.Observations, item => Property(item, "factKind") == "primary-key");
        Assert.Equal("false", Property(Assert.Single(kept.Observations, item => Property(item, "column") == "id"), "nullable"));

        var cleared = Discover(binding, new("schema.sql", dropKey + " ALTER TABLE demo ALTER COLUMN id DROP NOT NULL;"));
        Assert.Equal("complete", cleared.Coverage);
        Assert.Equal("true", Property(Assert.Single(cleared.Observations, item => Property(item, "column") == "id"), "nullable"));
    }

    [Fact]
    public void ExistingGuardedColumnConsumesItsDefinitionAndContinuesToNextAction()
    {
        var result = Discover(Binding(new { path = "schema.sql", format = "sql" }), new("schema.sql", """
            CREATE TABLE sample (x text);
            ALTER TABLE sample ADD COLUMN IF NOT EXISTS x integer, ADD COLUMN y integer;
            """));
        Assert.Equal("complete", result.Coverage);
        Assert.Equal("text", Property(Assert.Single(result.Observations, item => Property(item, "column") == "x"), "type"));
        Assert.Contains(result.Observations, item => Property(item, "column") == "y");
    }

    [Theory]
    [InlineData("true")]
    [InlineData("(SELECT version FROM versions) IS DISTINCT FROM 1")]
    public void PotentiallyAbortingGuardsPreventPublishingTheBlock(string condition)
    {
        var result = Discover(Binding(new { path = "schema.sql", format = "sql" }), new("schema.sql", $$"""
            CREATE TABLE outside_block (id integer);
            DO $migration$
            BEGIN
                CREATE TABLE before_guard (id integer);
                IF {{condition}} THEN RAISE EXCEPTION 'blocked'; END IF;
                CREATE TABLE after_guard (id integer);
            END;
            $migration$;
            """));
        Assert.Equal("partial", result.Coverage);
        Assert.Contains(result.Findings, finding => finding.Message.Contains("guard", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Observations, item => Property(item, "table") is "before_guard" or "after_guard");
    }

    [Fact]
    public void FailedStatementsDoNotPublishEarlierActionsFromTheSameStatement()
    {
        var result = Discover(Binding(new { path = "schema.sql", format = "sql" }), new("schema.sql", """
            CREATE TABLE sample (id integer);
            ALTER TABLE sample ADD COLUMN extra integer, ALTER COLUMN absent SET NOT NULL;
            ALTER TABLE sample RENAME TO invalid trailing;
            DO $migration$
            BEGIN
                CREATE TABLE invalid_block (id integer);
                ALTER TABLE absent ADD COLUMN x integer;
            END;
            $migration$;
            """));
        Assert.Equal("partial", result.Coverage);
        Assert.Equal(3, result.Findings.Count);
        Assert.Contains(result.Observations, item => Property(item, "table") == "sample");
        Assert.DoesNotContain(result.Observations, item => Property(item, "column") == "extra"
            || Property(item, "table") is "invalid" or "invalid_block");
    }

    [Theory]
    [InlineData("""schema = "audit";""")]
    [InlineData("Rebind(ref schema);")]
    public void BoundEmbeddedSchemaRejectsWritesToTheSchemaParameter(string mutation)
    {
        var source = new CisReferenceSourceFile("Schema.cs", $$""""
            static class Schema
            {
                static string Install(string schema)
                {
                    {{mutation}}
                    return $"""
                        CREATE TABLE {Ids.Table(schema, "record")} (id integer);
                        """;
                }
            }
            """");
        var result = Discover(Binding(
            new { path = "Schema.cs", format = "csharp", method = "Install", identifierHelper = "Ids.Table", schemaArgument = "schema" }), source);
        Assert.Equal("unsupported", result.Coverage);
        Assert.Empty(result.Observations);
        Assert.Contains(result.Findings, finding => finding.Message.Contains("schema parameter", StringComparison.Ordinal));
    }

    [Fact]
    public void CaseAndNullOperandsStayInsideTheDefaultExpression()
    {
        var result = Discover(new CisReferenceSourceFile("schema.sql", """
            CREATE TABLE samples (
                count integer DEFAULT CASE WHEN true THEN NULL ELSE 1 END NOT NULL,
                total integer DEFAULT 1 + NULL,
                flag boolean DEFAULT NULL IS NOT NULL
            );
            """));
        Assert.Equal("complete", result.Coverage);
        var count = Assert.Single(result.Observations, item => Property(item, "column") == "count");
        Assert.Equal("case when true then null else 1 end", Property(count, "default"));
        Assert.Equal("false", Property(count, "nullable"));
        var total = Assert.Single(result.Observations, item => Property(item, "column") == "total");
        Assert.Equal("1 + null", Property(total, "default"));
        Assert.Equal("true", Property(total, "nullable"));
        var flag = Assert.Single(result.Observations, item => Property(item, "column") == "flag");
        Assert.Equal("null is not null", Property(flag, "default"));
        Assert.Equal("true", Property(flag, "nullable"));
    }

    [Fact]
    public void QuotedPlaceholdersUseBindingCaseAndUtf8IdentifierSpellingIsPreserved()
    {
        var result = Discover(Binding(new { path = "schema.sql", format = "sql" }), new("schema.sql", """
            CREATE TABLE "__Schema__".demo (É integer, é integer);
            CREATE TABLE "MixedCase".demo (id integer);
            """));
        Assert.Equal("complete", result.Coverage);
        var columns = result.Observations.Where(item => Property(item, "schema") == "selected"
            && Property(item, "factKind") == "column").ToArray();
        Assert.Equal(2, columns.Length);
        Assert.Equal(2, columns.Select(item => item.Identity).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains(columns, item => Property(item, "column") == "É");
        Assert.Contains(columns, item => Property(item, "column") == "é");
        Assert.Contains(result.Observations, item => Property(item, "schema") == "MixedCase");
    }

    [Fact]
    public void LiteralCredentialDefaultsAndChecksAreExcludedFromPublishedFacts()
    {
        var result = Discover(new CisReferenceSourceFile("schema.sql", """
            CREATE TABLE settings (
                id integer PRIMARY KEY,
                "accessToken" text DEFAULT 'synthetic-sensitive-value' CHECK ("accessToken" <> 'synthetic-forbidden-value'),
                service_url text DEFAULT 'postgresql://demo:synthetic-dsn-value@example.invalid/catalog',
                environment text DEFAULT 'development',
                CHECK ("accessToken" <> $other$synthetic-dollar-value$sql$$other$),
                CHECK (environment <> $note$test$note$)
            );
            """));
        Assert.Equal("complete", result.Coverage);
        Assert.All(result.Observations, item => Assert.DoesNotContain(
            item.Properties ?? new Dictionary<string, string>(), pair => pair.Value.Contains("synthetic-", StringComparison.Ordinal)));
        Assert.Contains(result.Observations, item => Property(item, "column") == "accessToken"
            && Property(item, "sensitive") == "yes" && Property(item, "default") == "[redacted]");
        Assert.Contains(result.Observations, item => Property(item, "column") == "environment"
            && Property(item, "default") == "'development'");
        Assert.Contains(result.Observations, item => Property(item, "definition") == "environment <> $sql$test$sql$");
    }

    private static CisReferenceObservation ForeignKey(CisSchemaReferenceDiscovery discovery)
        => Assert.Single(discovery.Observations, item => item.Kind == "erd" && Property(item, "factKind") == "foreign-key");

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
