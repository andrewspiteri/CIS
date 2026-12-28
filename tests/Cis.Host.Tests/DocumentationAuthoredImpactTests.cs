using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Cis.Abstractions;
using Cis.Host;
using Cis.Modules.Change;
using Cis.Modules.Docs;
using Cis.Modules.Graph;
using Cis.Modules.References;
using Cis.Modules.Repository;
using Microsoft.Extensions.DependencyInjection;

namespace Cis.Host.Tests;

public sealed partial class CisHostBuilderTests
{
    [Fact]
    public void WorkspaceCloseRequiresCurrentParticipantDispositionInAuthorityDossier()
    {
        var root = Directory.CreateTempSubdirectory("cis-docs-authored-workspace-").FullName;
        try
        {
            var authority = Path.Combine(root, "authority");
            var participant = Path.Combine(root, "participant");
            InitializeAuthoredFixture(authority, "authority", withGuide: false);
            InitializeAuthoredFixture(participant, "participant");
            RegisterAuthoredWorkspace(authority);
            CommitAuthoredFixture(authority);

            var probe = new CaptureProbeModule();
            using var host = CreateAuthoredFixtureHost(probe);
            var dispatch = probe.Dispatcher!;
            PrepareAuthoredChange(dispatch, authority);

            WriteAuthoredFixture(participant, "src/Policy.cs", "public static class Policy { public const int RetryCount = 5; }\n");
            CisCommandCapture Refresh(params string[] args) =>
                dispatch.Capture(["docs", "refresh", "--workspace", authority, "--change", "CIS-0001", "--format", "json", .. args]);
            CisCommandCapture RefreshParticipant(params string[] args) => Refresh(["--participant", "participant", .. args]);
            CisCommandCapture Close() => dispatch.Capture(["change", "close", "CIS-0001", "--repo", authority, "--format", "json"]);

            var stale = Refresh("--check");
            Assert.Equal(5, stale.ExitCode);
            Assert.Contains("CIS-DOC-MAINT-009", stale.StandardOutput, StringComparison.Ordinal);
            Assert.NotEqual(0, Close().ExitCode);
            var obligation = ReadAuthoredObligation(stale, "participant");
            Assert.Equal(["participant:guide:retry"], obligation.GetProperty("artifactIds").EnumerateArray().Select(item => item.GetString()));

            Assert.Equal(2, Refresh("--participant", "authority", "--check").ExitCode);
            Assert.Equal(2, Refresh("--participant", "unregistered", "--check").ExitCode);
            Assert.Equal(2, dispatch.Capture(["docs", "refresh", "--workspace", authority, "--participant", "participant", "--check"]).ExitCode);
            Assert.Equal(2, dispatch.Capture(["docs", "refresh", "--repo", authority, "--change", "CIS-0001",
                "--participant", "participant", "--check"]).ExitCode);
            const string authorityDraft = "docs/unrelated-authority-draft.md";
            WriteAuthoredFixture(authority, authorityDraft, "# Unrelated authority draft\n");
            WriteAuthoredFixture(participant, "docs/retries.md", RetryGuide(5));
            var scoped = RefreshParticipant("--check");
            Assert.Equal(5, scoped.ExitCode);
            using (var report = JsonDocument.Parse(scoped.StandardOutput))
            {
                Assert.Equal(["participant"], report.RootElement.GetProperty("selectedRepositoryIds").EnumerateArray().Select(item => item.GetString()));
                Assert.All(report.RootElement.GetProperty("obligations").EnumerateArray(),
                    item => Assert.Equal("participant", item.GetProperty("repositoryId").GetString()));
            }
            Assert.DoesNotContain(authorityDraft, scoped.StandardOutput, StringComparison.Ordinal);
            Assert.Contains(authorityDraft, Refresh("--check").StandardOutput, StringComparison.Ordinal);
            var resolution = Path.Combine(root, "participant-resolution.json");
            File.WriteAllText(resolution, AuthoredResolution(ReadAuthoredObligation(scoped, "participant"), "participant",
                new { repository = "participant", path = "src/Policy.cs", locator = "RetryCount = 5" }));
            ApplyAuthoredResolution(RefreshParticipant, resolution);
            Assert.True(File.Exists(Path.Combine(authority, authorityDraft)));
            File.Delete(Path.Combine(authority, authorityDraft));
            Assert.True(File.Exists(Path.Combine(authority, "docs/changes/CIS-0001/documentation-resolutions/participant.json")));
            Assert.False(Directory.Exists(Path.Combine(participant, "docs/changes")));
            Assert.Equal(0, Refresh("--check").ExitCode);
            var unpublished = Close();
            Assert.NotEqual(0, unpublished.ExitCode);
            Assert.Contains("must be committed", unpublished.StandardOutput, StringComparison.Ordinal);
            CommitAuthoredFixture(participant);

            WriteAuthoredFixture(participant, "src/Policy.cs", "public static class Policy { public const int RetryCount = 6; }\n");
            Assert.Equal(5, Refresh("--check").ExitCode);
            Assert.NotEqual(0, Close().ExitCode);
            AuthoredFixtureGit(participant, "restore", "--", "src/Policy.cs");

            var registry = Path.Combine(authority, ".cis/workspace.yml");
            var registered = File.ReadAllText(registry);
            File.WriteAllText(registry, registered[..registered.IndexOf("  - id: participant", StringComparison.Ordinal)]);
            var missingParticipant = Refresh("--check");
            Assert.Equal(5, missingParticipant.ExitCode);
            Assert.Contains("A participant retained by the change is absent", missingParticipant.StandardOutput, StringComparison.Ordinal);
            File.WriteAllText(registry, registered);

            var closed = Close();
            Assert.True(closed.ExitCode == 0, closed.StandardOutput + closed.StandardError);
        }
        finally { DeleteTemporaryRepository(root); }
    }

    [Fact]
    public void BaseOnlyGateRequiresDossierEvidenceAndRejectsUnresolvedLocators()
    {
        var root = Directory.CreateTempSubdirectory("cis-docs-authored-base-").FullName;
        try
        {
            InitializeAuthoredFixture(root, "fixture");
            WriteAuthoredFixture(root, "src/PreviousPolicy.cs", "// Original retry policy.\n");
            CommitAuthoredFixture(root);
            var baseline = AuthoredFixtureGit(root, "rev-parse", "HEAD").Trim();
            var probe = new CaptureProbeModule();
            using var host = CreateAuthoredFixtureHost(probe);
            var dispatch = probe.Dispatcher!;
            PrepareAuthoredChange(dispatch, root);

            WriteAuthoredFixture(root, "src/Policy.cs", "public static class Policy { public const int RetryCount = 5; }\n");
            File.Delete(Path.Combine(root, "src/PreviousPolicy.cs"));
            CisCommandCapture Refresh(params string[] args) =>
                dispatch.Capture(["docs", "refresh", "--repo", root, "--format", "json", .. args]);
            var stale = Refresh("--base", baseline, "--check");
            Assert.Equal(5, stale.ExitCode);
            Assert.Contains("CIS-DOC-MAINT-009", stale.StandardOutput, StringComparison.Ordinal);
            Assert.Equal(5, Refresh("--check").ExitCode);

            WriteAuthoredFixture(root, "docs/retries.md", RetryGuide(5));
            var obligation = ReadAuthoredObligation(Refresh("--base", baseline, "--check"), "fixture");
            var resolution = Path.Combine(root, ".cis/local/resolution-input.json");
            var saved = Path.Combine(root, "docs/changes/CIS-0001/documentation-resolutions.json");
            var unacceptable = AuthoredResolution(obligation, "fixture",
                new { repository = "fixture", path = "src/Policy.cs", locator = "L100-L110" });
            File.WriteAllText(resolution, unacceptable);
            Assert.Equal(2, Refresh("--change", "CIS-0001", "--resolutions", resolution).ExitCode);
            Assert.Equal(2, Refresh("--change", "CIS-0001", "--resolutions", resolution, "--yes", "--plan-hash", "invalid").ExitCode);
            File.WriteAllText(saved, AuthoredResolution(obligation, "fixture",
                new { repository = "fixture", path = "not-present/evidence.cs", locator = "L1" }));
            Assert.Equal(5, Refresh("--base", baseline, "--check").ExitCode);

            WriteAuthoredFixture(root, ".cis/local/private-evidence.md", "An untracked local claim.\n");
            File.WriteAllText(resolution, AuthoredResolution(obligation, "fixture",
                new { repository = "fixture", path = "src/Policy.cs", locator = "L1" },
                new { repository = "fixture", path = ".cis/local/private-evidence.md", locator = "L1" }));
            Assert.Equal(2, Refresh("--change", "CIS-0001", "--resolutions", resolution).ExitCode);

            // A valid submitted receipt can replace malformed retained bytes. The
            // historical locator resolves at the retained baseline after deletion.
            File.WriteAllText(saved, "{");
            File.WriteAllText(resolution, AuthoredResolution(obligation, "fixture",
                new { repository = "fixture", path = "src/PreviousPolicy.cs", locator = "L1", revision = baseline }));
            ApplyAuthoredResolution(args => Refresh(["--change", "CIS-0001", .. args]), resolution);
            var ready = Refresh("--base", baseline, "--check");
            Assert.True(ready.ExitCode == 0, ready.StandardOutput + ready.StandardError);
            Assert.Equal("current", ReadAuthoredObligation(ready, "fixture").GetProperty("currency").GetString());

            AuthoredFixtureGit(root, "-c", "user.name=CIS fixture", "-c", "user.email=fixture@example.test",
                "-c", "commit.gpgsign=false", "commit", "--allow-empty", "--quiet", "-m", "Alternate CI baseline");
            var ciBase = AuthoredFixtureGit(root, "rev-parse", "HEAD").Trim();
            ApplyAuthoredResolution(args => Refresh(["--base", ciBase, "--change", "CIS-0001", .. args]), resolution);
            Assert.True(File.Exists(Path.Combine(root, "docs/changes/CIS-0001/documentation-resolutions", ciBase + ".json")));
            Assert.Equal(0, Refresh("--change", "CIS-0001", "--check").ExitCode);
            Assert.Equal(0, Refresh("--base", ciBase, "--check").ExitCode);

            WriteAuthoredFixture(root, "docs/changes/CIS-0002/proposal.md", "---\nchange_id: CIS-9999\nbaseline_kind: git\n---\n");
            var invalidDossier = Refresh("--base", ciBase, "--check");
            Assert.Equal(5, invalidDossier.ExitCode);
            Assert.Contains("A recorded Git change could not be read", invalidDossier.StandardOutput, StringComparison.Ordinal);
        }
        finally { DeleteTemporaryRepository(root); }
    }

    [Fact]
    public void ComprehensiveCheckKeepsTheAuthoredObligationAfterSourceDriftIsCommitted()
    {
        var root = Directory.CreateTempSubdirectory("cis-docs-committed-drift-").FullName;
        try
        {
            InitializeAuthoredFixture(root, "fixture");
            var baseline = AuthoredFixtureGit(root, "rev-parse", "HEAD").Trim();
            var probe = new CaptureProbeModule();
            using var host = CreateAuthoredFixtureHost(probe);
            var dispatch = probe.Dispatcher!;
            PrepareAuthoredChange(dispatch, root);
            CisCommandCapture Refresh(params string[] args) =>
                dispatch.Capture(["docs", "refresh", "--repo", root, "--format", "json", .. args]);

            WriteAuthoredFixture(root, "src/Policy.cs", "public static class Policy { public const int RetryCount = 5; }\n");
            WriteAuthoredFixture(root, "docs/retries.md", RetryGuide(5));
            var resolution = Path.Combine(root, ".cis/local/resolution-input.json");
            File.WriteAllText(resolution, AuthoredResolution(ReadAuthoredObligation(Refresh("--change", "CIS-0001", "--check"), "fixture"),
                "fixture", new { repository = "fixture", path = "src/Policy.cs", locator = "RetryCount = 5" }));
            ApplyAuthoredResolution(args => Refresh(["--change", "CIS-0001", .. args]), resolution);
            CommitAuthoredFixture(root);
            Assert.Equal(0, Refresh("--check").ExitCode);

            WriteAuthoredFixture(root, "src/Policy.cs", "public static class Policy { public const int RetryCount = 6; }\n");
            Assert.Equal(5, Refresh("--check").ExitCode);
            CommitAuthoredFixture(root);
            Assert.Equal("", AuthoredFixtureGit(root, "status", "--porcelain"));
            var committed = Refresh("--check");
            Assert.Equal(5, committed.ExitCode);
            Assert.Equal("review-required", ReadAuthoredObligation(committed, "fixture").GetProperty("currency").GetString());
            Assert.Equal(5, Refresh("--base", baseline, "--check").ExitCode);
            Assert.Equal(5, Refresh("--change", "CIS-0001", "--check").ExitCode);
        }
        finally { DeleteTemporaryRepository(root); }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ComprehensiveCheckRetainsClosedHistoryAndAcceptsExactSuccessorCoverage(bool deletePriorReceipt, bool comparisonSpecific)
    {
        var root = Directory.CreateTempSubdirectory("cis-docs-closed-history-").FullName;
        try
        {
            InitializeAuthoredFixture(root, "fixture");
            var probe = new CaptureProbeModule();
            using var host = CreateAuthoredFixtureHost(probe);
            var dispatch = probe.Dispatcher!;
            PrepareAuthoredChange(dispatch, root);
            string? comparisonBase = null;
            if (comparisonSpecific)
            {
                AuthoredFixtureGit(root, "-c", "user.name=CIS fixture", "-c", "user.email=fixture@example.test",
                    "-c", "commit.gpgsign=false", "commit", "--allow-empty", "--quiet", "-m", "Alternate receipt comparison");
                comparisonBase = AuthoredFixtureGit(root, "rev-parse", "HEAD").Trim();
            }
            Record("CIS-0001", 5);
            if (comparisonBase is not null) Record("CIS-0001", 5, comparisonBase);
            CommitAuthoredFixture(root);
            var closed = dispatch.Capture(["change", "close", "CIS-0001", "--repo", root, "--format", "json"]);
            Assert.True(closed.ExitCode == 0, closed.StandardOutput + closed.StandardError);
            CommitAuthoredFixture(root);
            Assert.Equal(0, Refresh("--check").ExitCode);
            var firstReceipt = Path.Combine(root, "docs/changes/CIS-0001/documentation-resolutions.json");
            var historicalReceipt = File.ReadAllText(firstReceipt);
            if (deletePriorReceipt)
            {
                var missingPath = comparisonBase is null ? "docs/changes/CIS-0001/documentation-resolutions.json"
                    : $"docs/changes/CIS-0001/documentation-resolutions/{comparisonBase}.json";
                File.Delete(Path.Combine(root, missingPath));
                SetPolicy(6);
                Assert.Equal(5, Refresh("--check").ExitCode);
                CommitAuthoredFixture(root);
                AssertMissingReceipt(missingPath);
                Assert.Equal(5, Refresh("--change", "CIS-0001", "--check").ExitCode);

                File.Delete(Path.Combine(root, "docs/changes/CIS-0001/creation-inputs.json"));
                CommitAuthoredFixture(root);
                AssertMissingReceipt(missingPath);

                File.Delete(Path.Combine(root, "docs/changes/CIS-0001/proposal.md"));
                CommitAuthoredFixture(root);
                AssertMissingReceipt(missingPath);
            }
            else
            {
                var successorBase = AuthoredFixtureGit(root, "rev-parse", "HEAD").Trim();
                PrepareAuthoredChange(dispatch, root, "CIS-0002");
                Record("CIS-0002", 6);
                CommitAuthoredFixture(root);
                Assert.Equal(0, Refresh("--change", "CIS-0002", "--check").ExitCode);
                Assert.Equal(0, Refresh("--base", successorBase, "--check").ExitCode);
                var current = Refresh("--check");
                Assert.True(current.ExitCode == 0, current.StandardOutput + current.StandardError);
                Assert.Equal("docs/changes/CIS-0002/documentation-resolutions.json",
                    ReadAuthoredObligation(current, "fixture").GetProperty("artifact").GetString());
                Assert.Equal(historicalReceipt, File.ReadAllText(firstReceipt));

                SetPolicy(7);
                CommitAuthoredFixture(root);
                Assert.Equal(5, Refresh("--check").ExitCode);
            }
            Assert.Equal("", AuthoredFixtureGit(root, "status", "--porcelain"));
            Assert.Equal(deletePriorReceipt ? 2 : 5, Refresh("--change", "CIS-0001", "--check").ExitCode);

            CisCommandCapture Refresh(params string[] args) =>
                dispatch.Capture(["docs", "refresh", "--repo", root, "--format", "json", .. args]);

            void AssertMissingReceipt(string missingPath)
            {
                var missing = Refresh("--check");
                Assert.Equal(5, missing.ExitCode);
                using var report = JsonDocument.Parse(missing.StandardOutput);
                Assert.Contains(report.RootElement.GetProperty("diagnostics").EnumerateArray(), diagnostic =>
                    diagnostic.GetProperty("artifact").GetString() == missingPath
                    && diagnostic.GetProperty("code").GetString() == "CIS-DOC-MAINT-009"
                    && diagnostic.GetProperty("blocking").GetBoolean());
                Assert.Contains(report.RootElement.GetProperty("obligations").EnumerateArray(), obligation =>
                    obligation.GetProperty("id").GetString() == "authored-impact"
                    && obligation.GetProperty("currency").GetString() == "review-required");
            }

            void SetPolicy(int count) =>
                WriteAuthoredFixture(root, "src/Policy.cs", $"public static class Policy {{ public const int RetryCount = {count}; }}\n");

            void Record(string changeId, int count, string? baseline = null)
            {
                SetPolicy(count);
                WriteAuthoredFixture(root, "docs/retries.md", RetryGuide(count));
                var input = Path.Combine(root, ".cis/local/resolution-input.json");
                string[] scope = baseline is null ? ["--change", changeId] : ["--change", changeId, "--base", baseline];
                var obligation = ReadAuthoredObligation(Refresh([.. scope, "--check"]), "fixture");
                File.WriteAllText(input, AuthoredResolution(obligation, "fixture", changeId,
                    new { repository = "fixture", path = "src/Policy.cs", locator = $"RetryCount = {count}" }));
                ApplyAuthoredResolution(args => Refresh([.. scope, .. args]), input);
            }
        }
        finally { DeleteTemporaryRepository(root); }
    }

    [Fact]
    public void BaseOnlyCheckReportsUnrelatedForeignAuthorityAndBlocksWhenItsDossierChanges()
    {
        var root = Directory.CreateTempSubdirectory("cis-docs-foreign-dossier-").FullName;
        try
        {
            InitializeAuthoredFixture(root, "fixture");
            var probe = new CaptureProbeModule();
            using var host = CreateAuthoredFixtureHost(probe);
            var dispatch = probe.Dispatcher!;
            PrepareAuthoredChange(dispatch, root, "CIS-0002");
            var foreignPath = OperatingSystem.IsWindows() ? "/srv/other-checkout" : @"C:\other-checkout";
            const string authority = "docs/changes/CIS-0002/authorization.json";
            WriteAuthoredFixtureAuthority(root, "CIS-0002", foreignPath);
            CommitAuthoredFixture(root);
            var ciBase = AuthoredFixtureGit(root, "rev-parse", "HEAD").Trim();
            PrepareAuthoredChange(dispatch, root);
            CisCommandCapture Refresh(params string[] args) =>
                dispatch.Capture(["docs", "refresh", "--repo", root, "--format", "json", .. args]);

            WriteAuthoredFixture(root, "src/Policy.cs", "public static class Policy { public const int RetryCount = 5; }\n");
            WriteAuthoredFixture(root, "docs/retries.md", RetryGuide(5));
            var resolution = Path.Combine(root, ".cis/local/resolution-input.json");
            File.WriteAllText(resolution, AuthoredResolution(ReadAuthoredObligation(Refresh("--base", ciBase, "--check"), "fixture"),
                "fixture", new { repository = "fixture", path = "src/Policy.cs", locator = "L1" }));
            ApplyAuthoredResolution(args => Refresh(["--change", "CIS-0001", .. args]), resolution);
            var ready = Refresh("--base", ciBase, "--check");
            Assert.True(ready.ExitCode == 0, ready.StandardOutput + ready.StandardError);
            using (var report = JsonDocument.Parse(ready.StandardOutput))
                Assert.Contains(report.RootElement.GetProperty("diagnostics").EnumerateArray(), item =>
                    item.GetProperty("artifact").GetString() == "docs/changes/CIS-0002" && !item.GetProperty("blocking").GetBoolean());

            Assert.Equal(2, Refresh("--change", "CIS-0002", "--check").ExitCode);
            File.AppendAllText(Path.Combine(root, authority), "\n");
            Assert.Equal(5, Refresh("--base", ciBase, "--check").ExitCode);
        }
        finally { DeleteTemporaryRepository(root); }
    }

    [Fact]
    public void GraphBackedChangeChecksGuidesLinkingToAnAdoptedContract()
    {
        var root = Directory.CreateTempSubdirectory("cis-docs-authored-graph-").FullName;
        try
        {
            InitializeAuthoredFixture(root, "fixture", initializeGit: false);
            File.AppendAllText(Path.Combine(root, "docs/retries.md"), "\n[Retry contract](policy.md)\n");
            File.AppendAllText(Path.Combine(root, "docs/catalog.yml"), """
                  - id: fixture:spec:retry
                    path: docs/policy.md
                    type: specification
                    status: active
                    authority: canonical
                """ + "\n");
            const string policy = "---\ntitle: Retry contract\ntype: specification\nstatus: Active\n---\n\n# Retry contract\n\n";
            WriteAuthoredFixture(root, "docs/policy.md", policy + "Retry at most three times.\n");
            var probe = new CaptureProbeModule();
            using var host = CreateAuthoredFixtureHost(probe);
            var dispatch = probe.Dispatcher!;
            PrepareAuthoredChange(dispatch, root);

            WriteAuthoredFixture(root, "docs/policy.md", policy + "Retry at most five times.\n");
            CisCommandCapture Refresh(params string[] args) =>
                dispatch.Capture(["docs", "refresh", "--repo", root, "--change", "CIS-0001", "--format", "json", .. args]);
            CisCommandCapture Close() => dispatch.Capture(["change", "close", "CIS-0001", "--repo", root, "--format", "json"]);
            var stale = Refresh("--check");
            Assert.Equal(5, stale.ExitCode);
            Assert.NotEqual(0, Close().ExitCode);
            var obligation = ReadAuthoredObligation(stale, "fixture");
            Assert.Contains(obligation.GetProperty("artifactIds").EnumerateArray(), item => item.GetString() == "fixture:guide:retry");

            var resolution = Path.Combine(root, ".cis/local/resolution-input.json");
            WriteAuthoredFixture(root, "docs/retries.md", RetryGuide(5) + "\n[Retry contract](policy.md)\n");
            File.WriteAllText(resolution, AuthoredResolution(ReadAuthoredObligation(Refresh("--check"), "fixture"), "fixture",
                new { repository = "fixture", path = "docs/policy.md", locator = "Retry at most five times." }));
            ApplyAuthoredResolution(Refresh, resolution);
            var closed = Close();
            Assert.True(closed.ExitCode == 0, closed.StandardOutput + closed.StandardError);
        }
        finally { DeleteTemporaryRepository(root); }
    }

    [Fact]
    public void GraphScopeAcceptsGeneratedCatalogAndReferencesAndProvesAnInputDeletion()
    {
        var root = Directory.CreateTempSubdirectory("cis-docs-graph-scope-").FullName;
        try
        {
            InitializeAuthoredFixture(root, "fixture", withGuide: false, initializeGit: false);
            const string obsolete = "src/Obsolete.cs";
            WriteAuthoredFixture(root, obsolete, "public class ObsoletePolicy;\n");
            var digest = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(root, obsolete))));
            var probe = new CaptureProbeModule();
            using var host = CreateAuthoredFixtureHost(probe);
            var dispatch = probe.Dispatcher!;
            PrepareAuthoredChange(dispatch, root);
            var catalogPath = Path.Combine(root, "docs/catalog.yml");
            const string proposalId = "fixture:change:cis-0001:proposal";
            File.WriteAllText(catalogPath, File.ReadAllText(catalogPath).Replace("id: " + proposalId, $"id: '{proposalId}'", StringComparison.Ordinal));
            Assert.Equal(0, dispatch.Capture(["graph", "build", "--repo", root]).ExitCode);
            var rebaseline = dispatch.Capture(["change", "rebaseline", "CIS-0001", "--repo", root, "--actor", "Fixture reviewer",
                "--reason", "Retain the catalog with its quoted registration", "--format", "json"]);
            Assert.True(rebaseline.ExitCode == 0, rebaseline.StandardOutput + rebaseline.StandardError);
            WriteAuthoredFixtureAuthority(root, "CIS-0001", root);
            var proposal = File.ReadAllText(Path.Combine(root, "docs/changes/CIS-0001/proposal.md"));
            var revision = CisFrontMatter.Read(proposal, "baseline")!.Trim('"');

            File.Delete(Path.Combine(root, obsolete));
            WriteAuthoredFixture(root, "src/NewEvent.cs", "public record NewEvent;\n");
            CisCommandCapture Refresh(params string[] args) =>
                dispatch.Capture(["docs", "refresh", "--repo", root, "--change", "CIS-0001", "--format", "json", .. args]);
            var firstPreview = Refresh();
            Assert.True(firstPreview.ExitCode == 0, firstPreview.StandardOutput + firstPreview.StandardError);
            using (var first = JsonDocument.Parse(firstPreview.StandardOutput))
            {
                var firstApply = Refresh("--yes", "--plan-hash", first.RootElement.GetProperty("planHash").GetString()!);
                Assert.Equal(5, firstApply.ExitCode);
                Assert.True(File.Exists(Path.Combine(root, "docs/references/event-dictionary.md")), firstApply.StandardOutput);
            }

            const string authorityRequestPath = ".cis/local/manual-test-authority.json";
            var authorityRequest = AuthoredFixtureAuthorityRequest(root) with
            {
                ManualTestCatalogue = true,
                DecisionReference = "Fixture manual test decision",
            };
            WriteAuthoredFixture(root, authorityRequestPath, JsonSerializer.Serialize(authorityRequest,
                new JsonSerializerOptions(JsonSerializerDefaults.Web)));
            var authorized = dispatch.Capture(["change", "authorize", "CIS-0001", "--repo", root, "--input", authorityRequestPath,
                "--reviewer", "Fixture reviewer", "--reason", "Include a manual test catalogue", "--format", "json"]);
            Assert.True(authorized.ExitCode == 0, authorized.StandardOutput + authorized.StandardError);

            WriteAuthoredFixture(root, "src/appsettings.json", """{"NewSetting":true}""");
            var obligation = ReadAuthoredObligation(Refresh("--check"), "fixture");
            var resolution = Path.Combine(root, ".cis/local/resolution-input.json");
            File.WriteAllText(resolution, AuthoredResolution(obligation, "fixture",
                new { repository = "fixture", path = obsolete, revision, locator = "sha256:" + new string('0', 64) }));
            Assert.Equal(2, Refresh("--resolutions", resolution).ExitCode);
            File.WriteAllText(resolution, AuthoredResolution(obligation, "fixture",
                new { repository = "fixture", path = obsolete, revision, locator = "sha256:" + digest }));
            ApplyAuthoredResolution(Refresh, resolution);
            Assert.Equal(0, Refresh("--check").ExitCode);
            var catalog = File.ReadAllText(catalogPath);
            Assert.Contains($"id: '{proposalId}'", catalog, StringComparison.Ordinal);
            const string manualTestCases = "docs/changes/CIS-0001/test-cases.md";
            Assert.Contains(manualTestCases, catalog, StringComparison.Ordinal);
            Assert.True(catalog.IndexOf("docs/references/event-dictionary.md", StringComparison.Ordinal)
                < catalog.IndexOf(manualTestCases, StringComparison.Ordinal));
            Assert.True(catalog.IndexOf(manualTestCases, StringComparison.Ordinal)
                < catalog.IndexOf("docs/references/configuration-dictionary.md", StringComparison.Ordinal));

            File.AppendAllText(catalogPath, "\n# An authored change outside the declared paths.\n");
            Assert.Equal(2, Refresh("--check").ExitCode);
            File.WriteAllText(catalogPath, catalog);

            var reference = Path.Combine(root, "docs/references/configuration-dictionary.md");
            Assert.Contains("NewSetting", File.ReadAllText(reference), StringComparison.Ordinal);
            File.AppendAllText(reference, "\nAn authored edit outside the selected source paths.\n");
            Assert.Equal(2, Refresh("--check").ExitCode);
        }
        finally { DeleteTemporaryRepository(root); }
    }

    [Fact]
    public void ParticipantScopeVerifiesGeneratedCatalogAgainstDigestOnlyGraphBaseline()
    {
        var root = Directory.CreateTempSubdirectory("cis-docs-participant-catalog-").FullName;
        try
        {
            var authority = Path.Combine(root, "authority");
            var participant = Path.Combine(root, "participant");
            InitializeAuthoredFixture(authority, "authority", withGuide: false, initializeGit: false);
            InitializeAuthoredFixture(participant, "participant", withGuide: false, initializeGit: false);
            RegisterAuthoredWorkspace(authority);
            const string catalog = "docs/catalog.yml";
            var participantCatalog = Path.Combine(participant, catalog);
            File.WriteAllText(participantCatalog, File.ReadAllText(participantCatalog).TrimEnd().ReplaceLineEndings("\r\n"));
            var authorityBaseline = Capture(authority);
            var participantBaseline = Capture(participant);
            var retained = Assert.Single(participantBaseline.Inputs, input => input.Path == catalog);
            Assert.Null(retained.RetainedDocumentationBase64);
            var scope = new DocumentationScopeProbe
            {
                Scope = new(true, null, new Dictionary<string, string>(StringComparer.Ordinal), [], "docs/changes/CIS-0001", null)
                {
                    RetainedRepositoryIds = ["authority", "participant"],
                    RepositoryDeclaredPaths = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["participant"] = ["src"] },
                    RepositoryGraphBaselines = new Dictionary<string, CisDocumentationGraphBasis>(StringComparer.Ordinal)
                    {
                        ["authority"] = authorityBaseline,
                        ["participant"] = participantBaseline,
                    },
                },
            };
            const string eventSource = "src/OpenedEvent.cs";
            WriteAuthoredFixture(participant, eventSource, "public record OpenedEvent;\n");
            var probe = new CaptureProbeModule();
            using var host = new CisHostBuilder().AddModule(new RepositoryModule()).AddModule(new ReferencesModule())
                .AddModule(new DocsModule()).AddModule(new GraphModule()).AddModule(scope).AddModule(probe).Build();
            var dispatch = probe.Dispatcher!;
            var resolution = Path.Combine(root, "participant-resolution.json");
            File.WriteAllText(resolution, AuthoredResolution(ReadAuthoredObligation(Refresh("--check"), "participant"), "participant",
                new { repository = "participant", path = eventSource, locator = "L1" }));
            ApplyAuthoredResolution(Refresh, resolution);
            Assert.Contains("docs/references/event-dictionary.md", File.ReadAllText(participantCatalog), StringComparison.Ordinal);
            Assert.Equal(0, Refresh("--check").ExitCode);

            File.AppendAllText(participantCatalog, "# Outside the declared source scope.\r\n");
            var altered = Refresh("--check");
            Assert.Equal(2, altered.ExitCode);
            Assert.Contains("outside the declared scope", altered.StandardOutput, StringComparison.Ordinal);

            CisCommandCapture Refresh(params string[] args) =>
                dispatch.Capture(["docs", "refresh", "--workspace", authority, "--change", "CIS-0001", "--format", "json", .. args]);

            static CisDocumentationGraphBasis Capture(string repository)
            {
                var context = new CisRepositoryContextResolver().Resolve(repository).Context!;
                return new("sha256:" + new string('a', 64), CisExecutionIdentity.CaptureInputs(context, includeDossiers: true));
            }
        }
        finally { DeleteTemporaryRepository(root); }
    }

    [Fact]
    public void ScopedRefreshRepairsManagedCrLfOutputAndChecksBothBaselines()
    {
        var root = Directory.CreateTempSubdirectory("cis-docs-managed-scope-").FullName;
        try
        {
            InitializeAuthoredFixture(root, "fixture", withGuide: false, initializeGit: false);
            WriteAuthoredFixture(root, "src/appsettings.json", """{"OriginalSetting":true}""");
            var probe = new CaptureProbeModule();
            var scope = new DocumentationScopeProbe();
            using var host = new CisHostBuilder().AddModule(new RepositoryModule()).AddModule(new ReferencesModule())
                .AddModule(new DocsModule()).AddModule(scope).AddModule(probe).Build();
            var dispatch = probe.Dispatcher!;
            CisCommandCapture Refresh(params string[] args) => dispatch.Capture(["docs", "refresh", "--repo", root, "--format", "json", .. args]);
            static string PlanHash(CisCommandCapture preview)
            {
                Assert.True(preview.ExitCode == 0, preview.StandardOutput + preview.StandardError);
                using var report = JsonDocument.Parse(preview.StandardOutput);
                return report.RootElement.GetProperty("planHash").GetString()!;
            }

            Assert.Equal(0, Refresh("--yes", "--plan-hash", PlanHash(Refresh())).ExitCode);
            AuthoredFixtureGit(root, "init", "--quiet");
            CommitAuthoredFixture(root);
            scope.Baseline = AuthoredFixtureGit(root, "rev-parse", "HEAD").Trim();

            WriteAuthoredFixture(root, "src/appsettings.json", """{"FirstSetting":true}""");
            var firstHash = PlanHash(Refresh("--change", "CIS-0001"));
            var firstApply = Refresh("--change", "CIS-0001", "--yes", "--plan-hash", firstHash);
            Assert.Equal(5, firstApply.ExitCode);
            const string reference = "docs/references/configuration-dictionary.md";
            var path = Path.Combine(root, reference);
            Assert.Contains("FirstSetting", File.ReadAllText(path), StringComparison.Ordinal);

            WriteAuthoredFixture(root, reference, File.ReadAllText(path).ReplaceLineEndings("\r\n"));
            WriteAuthoredFixture(root, "src/appsettings.json", """{"FinalSetting":true}""");
            var repair = Refresh("--change", "CIS-0001");
            PlanHash(repair);
            using (var report = JsonDocument.Parse(repair.StandardOutput))
                Assert.Contains(report.RootElement.GetProperty("plannedFiles").EnumerateArray(), item => item.GetProperty("path").GetString() == reference);

            // A newer CI base already contains this authored edit. The retained
            // change baseline must still identify it as outside the scope.
            File.AppendAllText(path, "\r\nA prose edit outside the declared paths.\r\n");
            CommitAuthoredFixture(root);
            var ciBase = AuthoredFixtureGit(root, "rev-parse", "HEAD").Trim();
            var outOfScope = Refresh("--change", "CIS-0001", "--base", ciBase);
            Assert.Equal(2, outOfScope.ExitCode);
            Assert.Contains("outside the declared scope", outOfScope.StandardOutput, StringComparison.Ordinal);
        }
        finally { DeleteTemporaryRepository(root); }
    }

    private sealed class DocumentationScopeProbe : ICisModule, ICisDocumentationChangeScopeReader
    {
        public string Baseline { get; set; } = "";
        public CisDocumentationChangeScope? Scope { get; init; }
        public string Name => "documentation-scope-probe";
        public string Description => "Provides a retained scope for documentation command tests.";

        public void RegisterServices(IServiceCollection services) => services.AddSingleton<ICisDocumentationChangeScopeReader>(this);

        public void RegisterCommands(ICisCommandRegistry commands, IServiceProvider services) { }

        public CisDocumentationChangeScope Read(string authorityRepository, string changeId) =>
            Scope ?? new(true, Baseline, new Dictionary<string, string>(StringComparer.Ordinal), ["src"], "docs/changes/CIS-0001", null);
    }

    private static CisApplication CreateAuthoredFixtureHost(CaptureProbeModule probe) => new CisHostBuilder()
        .AddModule(new RepositoryModule()).AddModule(new ReferencesModule()).AddModule(new DocsModule())
        .AddModule(new GraphModule()).AddModule(new ChangeModule()).AddModule(probe).Build();

    private static void PrepareAuthoredChange(ICisCommandDispatcher dispatch, string authority, string changeId = "CIS-0001")
    {
        var graph = dispatch.Capture(["graph", "build", "--repo", authority, "--format", "agent"]);
        Assert.True(graph.ExitCode == 0, graph.StandardOutput + graph.StandardError);
        var change = dispatch.Capture(["change", "create", "--repo", authority, "--id", changeId,
            "--title", "Update retry policy", "--outcome", "Keep the guide consistent with the retry policy", "--format", "json"]);
        Assert.True(change.ExitCode == 0, change.StandardOutput + change.StandardError);
    }

    private static void WriteAuthoredFixtureAuthority(string root, string changeId, string storageRoot)
    {
        var request = AuthoredFixtureAuthorityRequest(storageRoot);
        var digest = Path.IsPathFullyQualified(storageRoot) ? CisOutcomeAuthority.Digest(request) : "foreign-authority-digest";
        var authority = new CisOutcomeAuthorization("fixture-authority", changeId, request, "Fixture reviewer", "Test agreed scope",
            "2025-01-01T00:00:00Z", digest);
        WriteAuthoredFixture(root, $"docs/changes/{changeId}/authorization.json", JsonSerializer.Serialize(authority, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }

    private static CisOutcomeAuthorizationRequest AuthoredFixtureAuthorityRequest(string storageRoot) =>
        new("Update the retry policy", [new("source", "Source change", ["src"])], [], 120, 2, 0,
            new(1024 * 1024, [new(storageRoot, ".cis/local")]), [], false, false, false, false, "Fixture decision");

    private static JsonElement ReadAuthoredObligation(CisCommandCapture result, string repository)
    {
        using var report = JsonDocument.Parse(result.StandardOutput);
        return Assert.Single(report.RootElement.GetProperty("obligations").EnumerateArray(),
            item => item.GetProperty("id").GetString() == "authored-impact"
                && item.GetProperty("repositoryId").GetString() == repository).Clone();
    }

    private static string AuthoredResolution(JsonElement obligation, string repository, params object[] evidence) =>
        AuthoredResolution(obligation, repository, "CIS-0001", evidence);

    private static string AuthoredResolution(JsonElement obligation, string repository, string changeId, params object[] evidence) =>
        JsonSerializer.Serialize(new
    {
        schemaVersion = 1,
        changeId,
        repositoryId = repository,
        resolutions = new[]
        {
            new
            {
                obligationId = "authored-impact",
                artifactIds = obligation.GetProperty("artifactIds"),
                disposition = "updated",
                sourceBasisDigest = obligation.GetProperty("semanticDigest").GetString(),
                documentContentDigest = obligation.GetProperty("sourceDigest").GetString(),
                rationale = "The guide reflects the current retry limit for the policy.",
                evidence,
                actor = "CIS fixture maintainer",
            },
        },
    });

    private static void ApplyAuthoredResolution(Func<string[], CisCommandCapture> refresh, string input)
    {
        var preview = refresh(["--resolutions", input]);
        Assert.True(preview.ExitCode == 0, preview.StandardOutput + preview.StandardError);
        using var report = JsonDocument.Parse(preview.StandardOutput);
        var hash = report.RootElement.GetProperty("planHash").GetString()!;
        var applied = refresh(["--resolutions", input, "--yes", "--plan-hash", hash]);
        Assert.True(applied.ExitCode == 0, applied.StandardOutput + applied.StandardError);
    }

    private static void InitializeAuthoredFixture(string root, string id, bool withGuide = true, bool initializeGit = true)
    {
        WriteAuthoredFixture(root, ".cis/repository.yml", $"schema_version: 1\nrepository:\n  id: {id}\ndocumentation_root: docs\n");
        WriteAuthoredFixture(root, ".gitignore", ".cis/local/\n");
        WriteAuthoredFixture(root, "docs/catalog.yml", withGuide
            ? $"schema_version: 1\nrepository: {id}\ndocuments:\n  - id: {id}:guide:retry\n    path: docs/retries.md\n    type: guide\n    status: active\n    authority: canonical\n"
            : $"schema_version: 1\nrepository: {id}\ndocuments: []\n");
        if (withGuide)
        {
            WriteAuthoredFixture(root, "docs/retries.md", RetryGuide(3));
            WriteAuthoredFixture(root, "src/Policy.cs", "public static class Policy { public const int RetryCount = 3; }\n");
        }
        if (initializeGit)
        {
            AuthoredFixtureGit(root, "init", "--quiet");
            CommitAuthoredFixture(root);
        }
    }

    private static void RegisterAuthoredWorkspace(string authority) => WriteAuthoredFixture(authority, ".cis/workspace.yml", """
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

    private static string RetryGuide(int count) =>
        $"---\ntitle: Retry policy\ntype: guide\nstatus: Active\n---\n\n# Retry policy\n\nThe policy in src/Policy.cs allows {count} retry attempts.\n";

    private static void WriteAuthoredFixture(string root, string path, string content)
    {
        var absolute = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(absolute)!);
        File.WriteAllText(absolute, content);
    }

    private static void CommitAuthoredFixture(string root)
    {
        AuthoredFixtureGit(root, "add", "-A");
        AuthoredFixtureGit(root, "-c", "user.name=CIS fixture", "-c", "user.email=fixture@example.test",
            "-c", "commit.gpgsign=false", "commit", "--quiet", "-m", "Record the fixture state");
    }

    private static string AuthoredFixtureGit(string root, params string[] args)
    {
        var command = new ProcessStartInfo("git") { WorkingDirectory = root };
        foreach (var argument in args) command.ArgumentList.Add(argument);
        var result = CisProcessSafety.Run(command, TimeSpan.FromSeconds(15), cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.ExitCode == 0 && !result.TimedOut && !result.OutputTruncated, result.StandardError);
        return result.StandardOutput;
    }
}
