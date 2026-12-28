using System.Text.Json;
using System.Text.Json.Nodes;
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
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ParticipantGraphPublicationRequiresItsOriginalParticipantAndChange(bool legacyParticipantMarker)
    {
        const string changeId = "CIS-0001";
        const string differentChangeId = "CIS-0002";
        var root = Directory.CreateTempSubdirectory("cis-participant-graph-recovery-").FullName;
        try
        {
            var authority = Path.Combine(root, "authority");
            var participant = Path.Combine(root, "participant");
            InitializeAuthoredFixture(authority, "authority", withGuide: false);
            InitializeAuthoredFixture(participant, "participant");
            RegisterAuthoredWorkspace(authority);
            CommitAuthoredFixture(authority);

            var graph = new ParticipantRecoveryGraph();
            var capture = new CaptureProbeModule();
            using var host = new CisHostBuilder().AddModule(new RepositoryModule()).AddModule(new ReferencesModule())
                .AddModule(new DocsModule()).AddModule(new GraphModule()).AddModule(new ChangeModule())
                .AddModule(graph).AddModule(capture).Build();
            var dispatch = capture.Dispatcher!;
            PrepareAuthoredChange(dispatch, authority, changeId);
            PrepareAuthoredChange(dispatch, authority, differentChangeId);
            WriteAuthoredFixture(participant, "src/Policy.cs", "public static class Policy { public const int RetryCount = 5; }\n");
            WriteAuthoredFixture(participant, "docs/retries.md", RetryGuide(5));

            var resolutionPath = Path.Combine(root, "participant-resolution.json");
            var check = Run(changeId, "--participant", "participant", "--check");
            File.WriteAllText(resolutionPath, AuthoredResolution(ReadAuthoredObligation(check, "participant"), "participant",
                new { repository = "participant", path = "src/Policy.cs", locator = "RetryCount = 5" }));
            var applied = Apply(changeId, "--participant", "participant", "--resolutions", resolutionPath);
            Assert.Equal(5, applied.ExitCode);
            Assert.Contains("final graph did not build", applied.StandardOutput, StringComparison.Ordinal);
            Assert.Equal((participant, false), Assert.Single(graph.Refreshes));

            var markerPath = Path.Combine(authority, ".cis/local/documentation-maintenance/graph-pending.json");
            var markerJson = File.ReadAllText(markerPath);
            var marker = JsonNode.Parse(markerJson)!.AsObject();
            Assert.True(marker.ContainsKey("workspace"));
            Assert.Null(marker["workspace"]);
            Assert.Equal("participant", marker["participantId"]!.GetValue<string>());
            Assert.Equal(changeId, marker["participantChangeId"]!.GetValue<string>());
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<LegacyGraphMode>(markerJson,
                new JsonSerializerOptions(JsonSerializerDefaults.Web)));

            if (legacyParticipantMarker)
            {
                // A previous writer persisted the same participant ownership with Boolean workspace mode.
                marker["workspace"] = true;
                markerJson = marker.ToJsonString();
                File.WriteAllText(markerPath, markerJson);
            }
            graph.BuildSucceeds = true;

            Assert.Equal(5, Apply(changeId).ExitCode);
            Assert.Equal(markerJson, File.ReadAllText(markerPath));
            Assert.Equal(5, Apply(differentChangeId, "--participant", "participant").ExitCode);
            Assert.Equal(markerJson, File.ReadAllText(markerPath));
            Assert.Single(graph.Refreshes);

            var retry = Apply(changeId, "--participant", "participant");
            Assert.True(retry.ExitCode == 0, retry.StandardOutput + retry.StandardError);
            Assert.False(File.Exists(markerPath));
            Assert.Equal(2, graph.Refreshes.Count);
            Assert.All(graph.Refreshes, refresh => Assert.Equal((participant, false), refresh));

            CisCommandCapture Run(string id, params string[] arguments) => dispatch.Capture(
                ["docs", "refresh", "--workspace", authority, "--change", id, "--format", "json", .. arguments]);

            CisCommandCapture Apply(string id, params string[] arguments)
            {
                var preview = Run(id, [.. arguments, "--dry-run"]);
                Assert.True(preview.ExitCode == 0, preview.StandardOutput + preview.StandardError);
                using var report = JsonDocument.Parse(preview.StandardOutput);
                var hash = report.RootElement.GetProperty("planHash").GetString()!;
                return Run(id, [.. arguments, "--yes", "--plan-hash", hash]);
            }
        }
        finally { DeleteTemporaryRepository(root); }
    }

    private sealed record LegacyGraphMode(bool Workspace);

    private sealed class ParticipantRecoveryGraph : ICisModule, ICisDocumentationGraphRefresh
    {
        public string Name => "participant-graph-recovery-fixture";
        public string Description => "Records which graph the publication refreshes.";
        public bool BuildSucceeds { get; set; }
        public List<(string Path, bool Workspace)> Refreshes { get; } = [];

        public void RegisterServices(IServiceCollection services) => services.AddSingleton<ICisDocumentationGraphRefresh>(this);

        public void RegisterCommands(ICisCommandRegistry commands, IServiceProvider services) { }

        public bool Refresh(string path, bool workspace)
        {
            Refreshes.Add((path, workspace));
            return BuildSucceeds;
        }
    }
}
