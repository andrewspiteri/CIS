using System.Text.Json;
using Cis.Abstractions;
using Cis.Host;
using Cis.Modules.Docs;
using Cis.Modules.References;
using Cis.Modules.Repository;

namespace Cis.Host.Tests;

public sealed partial class CisHostBuilderTests
{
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
