using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cis.Abstractions;
using Cis.Host;
using Cis.Modules.Docs;
using Cis.Modules.References;
using Cis.Modules.Repository;

namespace Cis.Host.Tests;

public sealed partial class CisHostBuilderTests
{
    [Fact]
    public void NativeCatalogDocumentsEachSelectedLayoutAndRejectsStaleSource()
    {
        using var fixture = new DocumentationPublicationFixture();
        const string schemaSource = "src/schema.sql";
        const string unpartitionedExport = "src/unpartitioned.schema-export.json";
        const string hashExport = "src/group-hash.schema-export.json";
        const string source = "CREATE TABLE work_owner (id integer PRIMARY KEY); CREATE TABLE work_item (id integer, owner_id int REFERENCES work_owner (id));";
        fixture.Write(schemaSource, source);
        fixture.Write(".cis/schema-targets.json", $$"""
            {
              "schemaVersion": 1,
              "targets": [
                {"id":"unpartitioned","sources":[{"format":"export","path":"{{unpartitionedExport}}"}]},
                {"id":"group-hash","sources":[{"format":"export","path":"{{hashExport}}"}]}
              ]
            }
            """);
        var ordinary = JsonNode.Parse("""
            {
              "tables": [
                {"schema":"public","name":"work_item",
                 "columns":[{"name":"id","type":"integer","nullable":false,"identity":"by default"},{"name":"owner_id","type":"integer","nullable":true}],
                 "constraints":[{"name":"work_item_id_nn","kind":"not-null","columns":["id"],"definition":"NOT NULL id"},
                                {"name":"work_item_owner_fk","kind":"foreign-key","columns":["owner_id"],"definition":"FOREIGN KEY (owner_id) REFERENCES public.work_owner (id)",
                                 "referencedSchema":"public","referencedTable":"work_owner","referencedColumns":["id"]}],
                 "indexes":[{"name":"work_item_owner_index","columns":["owner_id"],"definition":"CREATE INDEX work_item_owner_index ON public.work_item (owner_id)",
                             "unique":false,"partial":false,"valid":true,"hasExpressions":false}]},
                {"schema":"public","name":"work_owner",
                 "columns":[{"name":"id","type":"integer","nullable":false}],
                 "constraints":[{"name":"work_owner_pkey","kind":"primary-key","columns":["id"],"definition":"PRIMARY KEY (id)"}],"indexes":[]}
              ],
              "types":[{"schema":"public","name":"positive_count","kind":"domain","baseType":"integer","nullable":true,
                        "constraints":[{"name":"positive_count_check","definition":"CHECK (VALUE > 0)"}]},
                       {"schema":"public","name":"work_state","kind":"enum","labels":["new","done"]}]
            }
            """)!;
        var hash = ordinary.DeepClone();
        var hashTables = hash["tables"]!.AsArray();
        var partitionedParent = hashTables[0]!;
        partitionedParent["partitionKey"] = "HASH (id)";
        var isolated = hashTables[1]!.DeepClone();
        isolated["name"] = "standalone_metadata";
        isolated["constraints"]![0]!["name"] = "standalone_metadata_pkey";
        hashTables.Add(isolated);
        const int partitionCount = 64;
        for (var index = 0; index < partitionCount; index++)
        {
            var partitionName = $"work_item_p{index}";
            var partition = partitionedParent.DeepClone().AsObject();
            partition.Remove("partitionKey");
            partition["name"] = partitionName;
            partition["parentTable"] = "work_item";
            partition["parentSchema"] = "public";
            partition["partitionBound"] = $"FOR VALUES WITH (modulus {partitionCount}, remainder {index})";
            var attachedIndex = partition["indexes"]![0]!;
            attachedIndex["name"] = $"{partitionName}_owner_index";
            attachedIndex["definition"] = $"CREATE INDEX {partitionName}_owner_index ON public.{partitionName} (owner_id)";
            attachedIndex["parentIndex"] = "work_item_owner_index";
            attachedIndex["parentSchema"] = "public";
            hashTables.Add(partition);
        }
        WriteExport(unpartitionedExport, "unpartitioned", ordinary);
        WriteExport(hashExport, "group-hash", hash);

        var applied = fixture.ApplyPreview();
        Assert.True(applied.ExitCode == 0, applied.StandardOutput + applied.StandardError);
        Assert.Equal(0, fixture.Run("--check").ExitCode);
        var dictionary = fixture.Read("docs/references/data-dictionary.md");
        Assert.Contains("partition key: HASH (id)", dictionary, StringComparison.Ordinal);
        Assert.Contains($"partition bound: FOR VALUES WITH (modulus {partitionCount}, remainder 0)", dictionary, StringComparison.Ordinal);
        Assert.Contains("parent index: \"public\".\"work_item_owner_index\"", dictionary, StringComparison.Ordinal);
        Assert.Contains("(not-null) work_item_id_nn", dictionary, StringComparison.Ordinal);
        Assert.Contains("identity: by default", dictionary, StringComparison.Ordinal);
        Assert.Contains("(domain) positive_count", dictionary, StringComparison.Ordinal);
        Assert.Contains("(domain-check) positive_count_check", dictionary, StringComparison.Ordinal);
        Assert.Contains("enum labels: 'new', 'done'", dictionary, StringComparison.Ordinal);

        const string erdPath = "docs/references/erd.md";
        var erd = fixture.Read(erdPath);
        var ordinaryDiagram = Diagram(erd, "unpartitioned");
        var hashDiagram = Diagram(erd, "group-hash");
        Assert.Contains(" --> ", ordinaryDiagram, StringComparison.Ordinal);
        Assert.DoesNotContain("work_item_p0", ordinaryDiagram, StringComparison.Ordinal);
        Assert.DoesNotContain(" -.-> ", ordinaryDiagram, StringComparison.Ordinal);
        Assert.Contains($"public.work_item_p{partitionCount - 1}", hashDiagram, StringComparison.Ordinal);
        Assert.Contains("public.standalone_metadata", hashDiagram, StringComparison.Ordinal);
        var diagrams = hashDiagram.Split("```mermaid", StringSplitOptions.None)[1..];
        Assert.Equal(3, diagrams.Length);
        Assert.Equal(partitionCount, diagrams.Sum(diagram => LinkCount(diagram, " -.-> ")));
        Assert.Equal(partitionCount + 1, diagrams.Sum(diagram => LinkCount(diagram, " --> ")));

        fixture.Write(schemaSource, source + "\n-- Revised schema input.");
        var stale = fixture.Run("--check");
        Assert.Equal(5, stale.ExitCode);
        Assert.Contains("schema export source basis is stale", stale.StandardOutput, StringComparison.Ordinal);
        Assert.Equal(erd, fixture.Read(erdPath));

        void WriteExport(string path, string target, JsonNode catalog)
            => fixture.Write(path, JsonSerializer.Serialize(new
            {
                schemaVersion = 2, target, generator = "PostgreSQL catalog fixture",
                sourceDigests = new Dictionary<string, string>
                {
                    [schemaSource] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source))),
                },
                catalog,
            }));

        static string Diagram(string document, string target)
        {
            const string prefix = "### Physical schema diagram for selected target ";
            var start = document.IndexOf($"{prefix}`{target}`", StringComparison.Ordinal);
            Assert.True(start >= 0, $"The diagram is missing for '{target}'.");
            var end = document.IndexOf(prefix, start + prefix.Length, StringComparison.Ordinal);
            return end < 0 ? document[start..] : document[start..end];
        }

        static int LinkCount(string diagram, string arrow)
            => diagram.Split('\n').Count(line => line.Contains(arrow, StringComparison.Ordinal));
    }

    [Fact]
    public void SchemaReadinessIncludesIndexOnlyMigrationsAndRequiresCoverageOfModifiedTableDeclarations()
    {
        var root = Directory.CreateTempSubdirectory("cis-docs-schema-").FullName;
        try
        {
            Write(".cis/repository.yml", "schema_version: 1\nrepository:\n  id: schema-fixture\ndocumentation_root: docs\n");
            Write("docs/catalog.yml", "schema_version: 1\nrepository: schema-fixture\ndocuments: []\n");
            Write("sql/install.sql", "CREATE UNLOGGED TABLE records (id int PRIMARY KEY);");
            var probe = new CaptureProbeModule();
            using var application = new CisHostBuilder()
                .AddModule(new RepositoryModule()).AddModule(new ReferencesModule()).AddModule(new DocsModule())
                .AddModule(probe).Build();

            var unsupported = Run("--check");
            Assert.Equal(5, unsupported.ExitCode);
            Assert.False(ReadRoot(unsupported).GetProperty("documentationReady").GetBoolean());
            Assert.Contains("sql/install.sql", Sources(unsupported));
            Assert.NotEqual("complete", Erd(unsupported).GetProperty("coverage").GetString());

            Write("sql/install.sql", """
                CREATE TABLE parent (id int PRIMARY KEY);
                CREATE TABLE child (parent_id int REFERENCES parent (id));
                """);
            SelectSources("sql/install.sql");
            ApplyPreview();
            var baseline = Run("--check");
            AssertReady(baseline);
            var erdPath = Path.Combine(root, "docs/references/erd.md");
            var dataPath = Path.Combine(root, "docs/references/data-dictionary.md");
            var baselineDiagram = File.ReadAllText(erdPath);
            Assert.Contains("0..1 to 0..many", baselineDiagram, StringComparison.Ordinal);

            Write("sql/index.sql", "CREATE UNIQUE INDEX child_parent_unique ON child (parent_id DESC NULLS LAST);");
            var omitted = Run("--check");
            Assert.Equal(5, omitted.ExitCode);
            Assert.False(ReadRoot(omitted).GetProperty("documentationReady").GetBoolean());
            Assert.Equal("partial", Erd(omitted).GetProperty("coverage").GetString());
            Assert.Contains("sql/index.sql", Sources(omitted));
            Assert.Contains("CIS-DOC-MAINT-003", omitted.StandardOutput, StringComparison.Ordinal);
            Assert.Equal(baselineDiagram, File.ReadAllText(erdPath));

            SelectSources("sql/install.sql", "sql/index.sql");
            Assert.Equal(5, Run("--check").ExitCode);
            ApplyPreview();
            var indexed = Run("--check");
            AssertReady(indexed);
            Assert.Contains("sql/index.sql", Sources(indexed));
            Assert.Contains("0..1 to 0..1", File.ReadAllText(erdPath), StringComparison.Ordinal);
            Assert.Contains("child_parent_unique", File.ReadAllText(dataPath), StringComparison.Ordinal);
            Assert.NotEqual(Erd(baseline).GetProperty("sourceDigest").GetString(), Erd(indexed).GetProperty("sourceDigest").GetString());

            File.Delete(Path.Combine(root, "sql/index.sql"));
            var missing = Run("--check");
            Assert.Equal(5, missing.ExitCode);
            Assert.NotEqual("complete", Erd(missing).GetProperty("coverage").GetString());
            SelectSources("sql/install.sql");
            Assert.Equal(5, Run("--check").ExitCode);
            ApplyPreview();
            var removed = Run("--check");
            AssertReady(removed);
            Assert.DoesNotContain("sql/index.sql", Sources(removed));
            Assert.Contains("0..1 to 0..many", File.ReadAllText(erdPath), StringComparison.Ordinal);
            Assert.DoesNotContain("child_parent_unique", File.ReadAllText(dataPath), StringComparison.Ordinal);

            CisCommandCapture Run(params string[] args)
                => probe.Dispatcher!.Capture(["docs", "refresh", "--repo", root, .. args, "--format", "json"]);

            void ApplyPreview()
            {
                var preview = Run("--dry-run");
                Assert.True(preview.ExitCode == 0, preview.StandardOutput + preview.StandardError);
                var hash = ReadRoot(preview).GetProperty("planHash").GetString()!;
                var apply = Run("--yes", "--plan-hash", hash);
                Assert.True(apply.ExitCode == 0, apply.StandardOutput + apply.StandardError);
            }

            void SelectSources(params string[] paths)
                => Write(".cis/schema-targets.json", JsonSerializer.Serialize(new
                {
                    schemaVersion = 1, targets = new[] { new
                    {
                        id = "sample", defaultSchema = "public",
                        sources = paths.Select(path => new { format = "sql", path }),
                    } },
                }));

            void Write(string relative, string content)
            {
                var path = Path.Combine(root, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, content);
            }
        }
        finally
        {
            DeleteTemporaryRepository(root);
        }

        static JsonElement ReadRoot(CisCommandCapture capture)
        {
            using var result = JsonDocument.Parse(capture.StandardOutput);
            return result.RootElement.Clone();
        }

        static JsonElement Erd(CisCommandCapture capture)
            => Assert.Single(ReadRoot(capture).GetProperty("obligations").EnumerateArray(),
                obligation => obligation.GetProperty("id").GetString() == "erd");

        static string?[] Sources(CisCommandCapture capture)
            => Erd(capture).GetProperty("sources").EnumerateArray().Select(source => source.GetString()).ToArray();

        static void AssertReady(CisCommandCapture capture)
        {
            Assert.True(capture.ExitCode == 0, capture.StandardOutput + capture.StandardError);
            Assert.True(ReadRoot(capture).GetProperty("documentationReady").GetBoolean());
        }
    }
}
