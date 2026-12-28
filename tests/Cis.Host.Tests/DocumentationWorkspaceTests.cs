using System.Diagnostics;
using System.Text.Json;
using Cis.Abstractions;
using Cis.Host;
using Cis.Modules.Docs;
using Cis.Modules.References;
using Cis.Modules.Repository;
using Microsoft.Extensions.DependencyInjection;

namespace Cis.Host.Tests;

public sealed partial class CisHostBuilderTests
{
    [Fact]
    public void WorkspaceDocumentationTracksOwnedSchemaAndRetainsLastKnownProjectionWhenSourceIsUnavailable()
    {
        var root = Directory.CreateTempSubdirectory("cis-docs-workspace-").FullName;
        try
        {
            var authority = Path.Combine(root, "authority");
            var owned = Path.Combine(root, "owned");
            var dependency = Path.Combine(root, "dependency");
            InitializeRepository(authority, "authority");
            InitializeRepository(owned, "owned");
            InitializeRepository(dependency, "dependency");
            Write(authority, ".cis/workspace.yml", """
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
                  - id: owned
                    path: ../owned
                    documentation_root: docs
                    role: participant
                    participation: owned
                    relationship: none
                  - id: dependency
                    path: ../dependency
                    documentation_root: docs
                    role: participant
                    participation: dependency
                    relationship: producer
                """);
            WriteSchema(owned, "owned_item");
            WriteSchema(dependency, "external_item");
            Write(owned, "package.json", """{"name":"owned-sample","dependencies":{"retired-dependency":"1.0.0"}}""");

            var probe = new CaptureProbeModule();
            var scope = new ProjectionScopeFixture();
            using var application = new CisHostBuilder()
                .AddModule(new RepositoryModule())
                .AddModule(new ReferencesModule())
                .AddModule(new DocsModule())
                .AddModule(scope)
                .AddModule(probe)
                .Build();
            var dispatch = probe.Dispatcher!;
            var projection = Path.Combine(authority, "docs/references/workspace-observed-erd.md");
            ApplyPreview();
            var ready = Run("--check");
            Assert.True(ready.ExitCode == 0, ready.StandardOutput + ready.StandardError);
            var prior = File.ReadAllText(projection);
            Assert.Contains("owned_item", prior, StringComparison.Ordinal);
            Assert.DoesNotContain("external_item", prior, StringComparison.Ordinal);
            Assert.False(File.Exists(Path.Combine(dependency, "docs/references/erd.md")));

            WriteSchema(owned, "renamed_item");
            var stale = Run("--check");
            Assert.Equal(5, stale.ExitCode);
            Assert.Contains("workspace-observed-erd.md", stale.StandardOutput, StringComparison.Ordinal);
            Assert.Contains("CIS-DOC-MAINT-005", stale.StandardOutput, StringComparison.Ordinal);
            Assert.Equal(prior, File.ReadAllText(projection));

            var lockedPreview = Run("--dry-run");
            using (var lockedPlan = JsonDocument.Parse(lockedPreview.StandardOutput))
            using (new FileStream(Path.Combine(owned, ".cis/local/documentation-maintenance/apply.lock"), FileMode.Open,
                FileAccess.ReadWrite, FileShare.None))
            {
                var blockedApply = Run("--yes", "--plan-hash", lockedPlan.RootElement.GetProperty("planHash").GetString()!);
                Assert.Equal(5, blockedApply.ExitCode);
                Assert.Contains("publication lock could not be acquired", blockedApply.StandardOutput, StringComparison.Ordinal);
                Assert.Equal(prior, File.ReadAllText(projection));
            }

            ApplyPreview();
            var repaired = Run("--check");
            Assert.True(repaired.ExitCode == 0, repaired.StandardOutput + repaired.StandardError);
            var current = File.ReadAllText(projection);
            Assert.Contains("renamed_item", current, StringComparison.Ordinal);
            Assert.DoesNotContain("owned_item", current, StringComparison.Ordinal);
            Assert.DoesNotContain("external_item", current, StringComparison.Ordinal);
            Assert.DoesNotContain(root, current, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(root.Replace('\\', '/'), current, StringComparison.OrdinalIgnoreCase);
            using var report = JsonDocument.Parse(repaired.StandardOutput);
            var erd = Assert.Single(report.RootElement.GetProperty("obligations").EnumerateArray(),
                obligation => obligation.GetProperty("id").GetString() == "workspace-observed-erd");
            Assert.Contains(erd.GetProperty("sources").EnumerateArray(), source => source.GetString() == "owned:sql/install.sql");
            Assert.Equal("effective-working-tree", report.RootElement.GetProperty("verificationStage").GetString());

            const string participantGraphMarker = ".cis/local/documentation-maintenance/graph-pending.json";
            Write(owned, participantGraphMarker, "{}");
            var participantRecovery = Run("--check");
            Assert.Equal(5, participantRecovery.ExitCode);
            using var participantReport = JsonDocument.Parse(participantRecovery.StandardOutput);
            Assert.Contains(participantReport.RootElement.GetProperty("diagnostics").EnumerateArray(), diagnostic =>
                diagnostic.GetProperty("repositoryId").GetString() == "owned"
                && diagnostic.GetProperty("artifact").GetString() == participantGraphMarker
                && diagnostic.GetProperty("blocking").GetBoolean());
            var authorityOnly = scope.Maintenance!.CheckWorkspace(authority, repositoryIds: ["authority"]);
            var unsettledProjection = Assert.Single(authorityOnly.Obligations, item => item.Id == "workspace-observed-erd");
            Assert.Equal("unavailable", unsettledProjection.Coverage);
            Assert.Equal("unassessed", unsettledProjection.Currency);
            Assert.Contains(authorityOnly.Diagnostics, item => item.Artifact == unsettledProjection.Artifact
                && item.Message.Contains("unsettled participant publication", StringComparison.Ordinal));
            Assert.DoesNotContain(authorityOnly.PlannedFiles, item => item.Path == unsettledProjection.Artifact);
            File.Delete(Path.Combine(owned, participantGraphMarker));

            const string packageProjection = "docs/references/workspace-observed-package-catalogue.md";
            var packagePath = Path.Combine(authority, packageProjection);
            Assert.Contains("retired-dependency", File.ReadAllText(packagePath), StringComparison.Ordinal);
            Git(authority, "init");
            Git(owned, "init");
            Git(authority, "add", ".cis/repository.yml", ".cis/workspace.yml", "docs");
            Git(owned, "add", ".cis/repository.yml", ".cis/schema-targets.json", "docs", "sql", "package.json");
            Git(authority, "-c", "user.name=CIS Tests", "-c", "user.email=tests@cis.local", "commit", "-m", "baseline");
            Git(owned, "-c", "user.name=CIS Tests", "-c", "user.email=tests@cis.local", "commit", "-m", "baseline");
            Write(owned, "package.json", """{"name":"owned-sample","dependencies":{}}""");

            var retired = Run("--change", "CIS-0001", "--check");
            Assert.Equal(5, retired.ExitCode);
            using var retiredReport = JsonDocument.Parse(retired.StandardOutput);
            Assert.Contains(retiredReport.RootElement.GetProperty("diagnostics").EnumerateArray(), diagnostic =>
                diagnostic.GetProperty("blocking").GetBoolean()
                && diagnostic.GetProperty("artifact").GetString() == packageProjection);
            var packagePreview = Run("--change", "CIS-0001", "--dry-run");
            Assert.Equal(0, packagePreview.ExitCode);
            using var packagePlan = JsonDocument.Parse(packagePreview.StandardOutput);
            var retiredApply = Run("--change", "CIS-0001", "--yes", "--plan-hash",
                packagePlan.RootElement.GetProperty("planHash").GetString()!);
            using var appliedReport = JsonDocument.Parse(retiredApply.StandardOutput);
            Assert.Contains(appliedReport.RootElement.GetProperty("appliedFiles").EnumerateArray(),
                file => file.GetProperty("path").GetString() == packageProjection);
            Assert.DoesNotContain("retired-dependency", File.ReadAllText(packagePath), StringComparison.Ordinal);
            Assert.Equal(current, File.ReadAllText(projection));

            const string authorityDraft = "docs/unrelated-authority-draft.md";
            const string ownedDraft = "docs/unregistered-participant-draft.md";
            Write(authority, authorityDraft, "# Unrelated authority draft");
            Write(owned, ownedDraft, "# Draft requiring participant registration");
            var maintenance = scope.Maintenance!;
            var workspaceCheck = maintenance.CheckWorkspace(authority, "CIS-0001", ["owned"]);
            Assert.Contains(workspaceCheck.Diagnostics, item => item.Blocking && item.RepositoryId == "authority"
                && item.Message.Contains(authorityDraft, StringComparison.Ordinal));
            var scopedStoryCheck = maintenance.CheckScopedStoryWorkspace(authority, "CIS-0001", ["owned"], []);
            Assert.Equal(5, scopedStoryCheck.ExitCode);
            Assert.Equal(new[] { "owned" }, scopedStoryCheck.SelectedRepositoryIds);
            Assert.Contains(scopedStoryCheck.Diagnostics, item => item.Blocking && item.RepositoryId == "owned"
                && item.Message.Contains(ownedDraft, StringComparison.Ordinal));
            Assert.DoesNotContain(scopedStoryCheck.Diagnostics, item => item.RepositoryId == "authority");
            Assert.DoesNotContain(scopedStoryCheck.Obligations, item => item.Id.StartsWith("workspace-observed-", StringComparison.Ordinal));
            Assert.Equal(GitRevision(owned), scopedStoryCheck.SelectedGitBases["owned"]);

            var scopedAuthority = maintenance.CheckScopedStoryWorkspace(authority, "CIS-0001", ["authority"], [packageProjection]);
            Assert.Contains(scopedAuthority.Diagnostics, item => item.Blocking && item.RepositoryId == "authority"
                && item.Message.Contains(authorityDraft, StringComparison.Ordinal));
            var exactProjection = Assert.Single(scopedAuthority.Obligations,
                item => item.Id.StartsWith("workspace-observed-", StringComparison.Ordinal));
            Assert.Equal(packageProjection, exactProjection.Artifact);
            File.Delete(Path.Combine(authority, authorityDraft));
            File.Delete(Path.Combine(owned, ownedDraft));

            var workspacePath = Path.Combine(authority, ".cis/workspace.yml");
            var registry = File.ReadAllText(workspacePath);
            File.AppendAllText(workspacePath, "\n  - id: newly-owned\n    path: ../unavailable\n    documentation_root: docs\n"
                + "    role: participant\n    participation: owned\n    relationship: none\n");
            var newMember = Run("--change", "CIS-0001", "--check");
            Assert.Equal(5, newMember.ExitCode);
            using var newMemberReport = JsonDocument.Parse(newMember.StandardOutput);
            Assert.Contains(newMemberReport.RootElement.GetProperty("diagnostics").EnumerateArray(), diagnostic =>
                diagnostic.GetProperty("blocking").GetBoolean()
                && diagnostic.GetProperty("code").GetString() == "CIS-DOC-MAINT-002"
                && diagnostic.GetProperty("artifact").GetString() == "docs/references/workspace-observed-erd.md");
            File.WriteAllText(workspacePath, registry);

            File.Delete(Path.Combine(owned, ".cis/repository.yml"));
            var unavailable = Run("--check");
            Assert.Equal(5, unavailable.ExitCode);
            Assert.Contains("CIS-DOC-MAINT-002", unavailable.StandardOutput, StringComparison.Ordinal);
            Assert.Equal(current, File.ReadAllText(projection));

            CisCommandCapture Run(params string[] args)
                => dispatch.Capture(["docs", "refresh", "--workspace", authority, .. args, "--format", "json"]);

            void ApplyPreview()
            {
                var preview = Run("--dry-run");
                Assert.True(preview.ExitCode == 0, preview.StandardOutput + preview.StandardError);
                using var result = JsonDocument.Parse(preview.StandardOutput);
                var hash = result.RootElement.GetProperty("planHash").GetString();
                Assert.False(string.IsNullOrWhiteSpace(hash));
                var apply = Run("--yes", "--plan-hash", hash!);
                Assert.True(apply.ExitCode == 0, apply.StandardOutput + apply.StandardError);
            }
        }
        finally
        {
            DeleteTemporaryRepository(root);
        }

        static void InitializeRepository(string path, string id)
        {
            Write(path, ".cis/repository.yml", $"schema_version: 1\nrepository:\n  id: {id}\ndocumentation_root: docs\n");
            Write(path, "docs/catalog.yml", $"schema_version: 1\nrepository: {id}\ndocuments: []\n");
        }

        static void WriteSchema(string path, string table)
        {
            Write(path, ".cis/schema-targets.json", """
                {"schemaVersion":1,"targets":[{"id":"sample","defaultSchema":"sample","sources":[{"format":"sql","path":"sql/install.sql"}]}]}
                """);
            Write(path, "sql/install.sql", $"CREATE SCHEMA sample;\nCREATE TABLE sample.{table} (id integer PRIMARY KEY);\n");
        }

        static void Write(string root, string relative, string content)
        {
            var path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        static string GitRevision(string repository) => Git(repository, "rev-parse", "HEAD").Trim();

        static string Git(string repository, params string[] args)
        {
            var command = new ProcessStartInfo("git") { WorkingDirectory = repository };
            foreach (var argument in args) command.ArgumentList.Add(argument);
            var result = CisProcessSafety.Run(command, TimeSpan.FromSeconds(15), cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(result.ExitCode == 0 && !result.TimedOut && !result.OutputTruncated, result.StandardError);
            return result.StandardOutput;
        }
    }

    private sealed class ProjectionScopeFixture : ICisModule, ICisDocumentationChangeScopeReader
    {
        public string Name => "documentation-projection-fixture";
        public string Description => "Documentation projection fixture.";
        public ICisDocumentationMaintenance? Maintenance { get; private set; }

        public void RegisterServices(IServiceCollection services)
            => services.AddSingleton<ICisDocumentationChangeScopeReader>(this);

        public void RegisterCommands(ICisCommandRegistry commands, IServiceProvider services)
            => Maintenance = services.GetRequiredService<ICisDocumentationMaintenance>();

        public CisDocumentationChangeScope Read(string authorityRepository, string changeId) =>
            new(true, "HEAD", new Dictionary<string, string>(StringComparer.Ordinal) { ["owned"] = "HEAD" },
                [], "docs/changes/CIS-0001", null);
    }
}
