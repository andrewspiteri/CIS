using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Cis.Abstractions;
using Cis.Modules.Agent;
using Cis.Modules.Change;
using Cis.Modules.Decision;
using Cis.Modules.Graph;
using Cis.Modules.Impact;
using Cis.Modules.Plan;
using Cis.Modules.Repository;
using Cis.Modules.Testing;

namespace Cis.Modules.Brd.Tests;

public sealed partial class FeatureIntakeTests
{
    [Fact]
    public void ScopedStoryUsesRealNativeVerificationAndCompletionWhileProductRemainsInactive()
        => VerifyScopedNativeStory(null);

    [Theory]
    [InlineData("wildcard")]
    [InlineData("test-only")]
    [InlineData("wrong-path")]
    [InlineData("ambiguous")]
    [InlineData("forged-zero")]
    [InlineData("uncovered")]
    public void ScopedStoryReviewsReconciledNativeCoverageWithoutChangingCompletionPolicy(string scenario)
        => VerifyScopedNativeStory(scenario);

    private static void VerifyScopedNativeStory(string? coverageScenario, string? retainedScenario = null)
    {
        using var f = new Fixture(shortWorktreePath: retainedScenario is not null);
        f.Baseline.Active = false;
        const string actor = "Fixture controller";
        const string changeId = "CIS-0001";
        const string sourceFile = "src/Envelope.cs";
        const string testFile = "tests/EnvelopeTests.cs";
        const string profilePath = "verification-profile.json";
        const string controlPath = "docs/cis/envelope-control.md";
        const string approvedControl = "---\nstatus: Active\n---\n\n## Envelope handling\n\nKeep retained envelopes versioned.\n";
        const string productDecisionPath = "docs/cis/unrelated-decision.md";
        var target = f.Request.RepositoryPath;
        var controlRoot = retainedScenario is null ? target : f.Authority;
        var controlFile = Path.Combine(controlRoot, controlPath);
        var formats = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var cancellation = TestContext.Current.CancellationToken;
        var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        if (dotnet is null || !File.Exists(dotnet))
            dotnet = Path.GetFullPath("../../../dotnet" + (OperatingSystem.IsWindows() ? ".exe" : ""), RuntimeEnvironment.GetRuntimeDirectory());
        var nativeFixture = Path.Combine(AppContext.BaseDirectory, "native-fixture", "Cis.Testing.NativeFixture.dll");
        Assert.True(File.Exists(nativeFixture), nativeFixture);

        File.WriteAllText(f.Request.SourcePath, """
            # Envelope feature

            ## Custody requirements

            | ID | Accepted requirement |
            | --- | --- |
            | E01 | Keep accepted envelopes versioned and verify their handling. |
            """);
        WriteFixtureFile(target, "README.md", "# Envelope verification fixture");
        WriteFixtureFile(target, sourceFile, "static class Envelope { public static bool Versioned => true; }");
        WriteFixtureFile(target, testFile, "class EnvelopeTests { }");
        WriteFixtureFile(controlRoot, controlPath, approvedControl);
        if (retainedScenario is not null)
            WriteFixtureFile(f.Authority, productDecisionPath, "# Product channel\n\nThe unrelated intake channel is a directly staffed desk.\n");
        WriteFixtureFile(target, profilePath, JsonSerializer.Serialize(new IncrementalTestProfile
        {
            SchemaVersion = 1, Id = "envelope", SourceFiles = [sourceFile], TestFiles = [testFile],
            ToolFiles = [dotnet, nativeFixture], FullTestFilter = "FullyQualifiedName~Fixture.EnvelopeTests",
            UnitCommand = [dotnet, nativeFixture, "unit", "{output}", "{sourceFile}", "{testFilter}"], UnitReportPath = "unit.trx",
            TimeoutSeconds = 15, MinFreeBytes = 0, MaxRunBytes = 4 * 1024 * 1024, MaxRetainedBytes = 32 * 1024 * 1024
        }, formats));
        FixtureGit(target, "init", "--quiet");
        // Keep synthetic inputs byte-identical across the implementation and detached review checkouts.
        FixtureGit(target, "config", "--local", "core.autocrlf", "false");
        var request = f.Request with { RepositoryMode = "existing" };
        var intake = f.Service.Import(f.Authority, request, true, false);
        Assert.Empty(intake.Errors);
        Assert.Equal("created", f.Service.Import(f.Authority, request, false, true, intake.Plan!.PlanHash).Status);
        var coverage = coverageScenario is null ? null
            : new ScopedNativeCoverage(coverageScenario, target, request.Slug, request.DocumentationRoot, sourceFile, testFile, dotnet, nativeFixture);
        // The deterministic runner logs actual launches, but its log is not part of the feature work.
        File.AppendAllText(Path.Combine(target, ".gitignore"), "\n.cis/native-calls.log\n");
        FixtureGit(target, "add", ".");
        FixtureGit(target, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid",
            "-c", "commit.gpgsign=false", "commit", "--quiet", "-m", "Establish the exact native verification fixture");
        coverage?.SaveBaseline();

        var resolver = new CisRepositoryContextResolver();
        var workspace = f.Registry.Resolve(f.Authority).Workspace!;
        var participant = Assert.Single(workspace.DeliveryRepositories);
        var authority = workspace.AuthorityRepository!;
        var graph = new ScopedNativeGraph(participant.Id, sourceFile, testFile);
        WriteFixtureFile(f.Authority, ".cis/local/graph/manifest.json", JsonSerializer.Serialize(
            new CisGraphManifest(6, "fixture-change-graph", authority.Id, authority.DocumentationRoot, null, true, [], ["fixture/1"]), formats));
        var aggregate = new InactiveNativeFixtureProduct();
        var changes = new ChangeDossierStore(resolver, readinessChecks: [aggregate]);
        var planner = new PlanningService(changes, new ImpactAnalysisService(changes, new GraphQueryService(resolver)),
            new DecisionService(changes, resolver), resolver, workspaceRegistry: f.Registry, readinessChecks: [aggregate]);
        var storage = new CisOwnedStoragePolicy(256 * 1024 * 1024, retainedScenario is null
            ? [new(f.Authority, ".cis/local")] : [new(f.Authority, ".cis/local"), new(target, ".cis/local")])
        { RestorationBytes = 1024 * 1024 };
        var paths = coverage is null ? new[] { "src", "tests", "task-report.md" } : retainedScenario is null
            ? ["src", "tests", coverage.Profile] : [sourceFile, testFile, coverage.Profile];
        var outcome = new CisOutcomeAuthorizationRequest("Verify and retain versioned envelopes.",
            [new("envelope", "The envelope work and its verification.", paths)],
            ["No other feature work."], 300, 6, 30, storage, [actor], true, true, false, false, "fixture:envelope-outcome");
        var created = changes.Create(new(f.Authority, "Envelope verification", outcome.Outcome, [], changeId)
        { OutcomeAuthorization = outcome });
        Assert.True(created.ExitCode == 0, string.Join("; ", created.Errors));
        var authorized = changes.Authorize(new(f.Authority, changeId, outcome, "Fixture reviewer", "Authorise bounded envelope verification."));
        Assert.True(authorized.ExitCode == 0, string.Join("; ", authorized.Errors));
        var draft = planner.Build(f.Authority, changeId);
        Assert.True(draft.ExitCode == 0, string.Join("; ", draft.Errors));
        var owner = Assert.Single(draft.WorkItems).Id;
        var organized = planner.OrganizeOutcomeTasks(new(f.Authority, changeId,
            [new("Verify retained envelopes", ["envelope"], "The selected envelope handling preserves versioning.",
                "Run the scoped native unit check and review its result.") { Paths = paths }], actor, "Record the accepted verification contract.", owner), "update");
        Assert.True(organized.ExitCode == 0, string.Join("; ", organized.Errors));
        var ready = planner.TransitionTask(new(f.Authority, changeId, owner, "ReadyForReview", actor,
            "The canonical unit contract is available for scoped verification."));
        Assert.True(ready.ExitCode == 0, string.Join("; ", ready.Errors));

        FeatureIntakeService? feature = null;
        var verifier = new AgentService(resolver, [], workspaceRegistry: f.Registry, taskContracts: planner, readinessChecks: [aggregate])
            { ScopedStoryVerification = () => feature };
        var runner = new IncrementalTestService(graph, verifier, verifier);
        var provider = new ScopedNativeProvider((execution, token) =>
        {
            var environment = execution.Environment;
            Assert.Equal(changeId, environment[CisNativeWorkEnvironment.Change]);
            Assert.Equal(owner, environment[CisNativeWorkEnvironment.Task]);
            var association = new CisNativeWorkOptions(changeId, owner, ParentExecutionId: environment[CisNativeWorkEnvironment.ParentExecution],
                AuthorityPath: environment[CisNativeWorkEnvironment.Authority], Actor: environment[CisNativeWorkEnvironment.Actor]);
            var options = new IncrementalTestOptions(execution.WorkingDirectory, profilePath, "unit", 1, 45) { Work = association };
            var calls = Path.Combine(execution.WorkingDirectory, ".cis", "native-calls.log");
            var wrongTask = runner.Run(options with { Work = association with { TaskId = "WORK-999" } }, 0, token);
            Assert.True(wrongTask.Status == "held", string.Join("; ", wrongTask.Diagnostics));
            Assert.Contains(wrongTask.Diagnostics, message => message.Contains("exact repository, contract and canonical change/task", StringComparison.Ordinal));
            Assert.False(File.Exists(calls));

            var result = runner.Run(options, 0, token);
            Assert.True(result.ExitCode == 0, string.Join("; ", result.Diagnostics));
            Assert.True(result.ScopeComplete);
            Assert.Equal(1, result.ExecutedUnitBatches);
            Assert.Equal(owner, result.WorkReference!.TaskId);
            Assert.Single(File.ReadAllLines(calls));

            File.WriteAllText(controlFile, approvedControl.Replace("Keep retained envelopes versioned.", "Use the revised envelope protocol.", StringComparison.Ordinal));
            try
            {
                var invalidated = runner.Run(options with { Force = true }, 0, token);
                Assert.True(invalidated.Status == "held", string.Join("; ", invalidated.Diagnostics));
                Assert.Contains(invalidated.Diagnostics, message => message.Contains("OWNER-CONTROL", StringComparison.Ordinal));
                Assert.DoesNotContain(invalidated.Diagnostics, message => message.Contains(InactiveNativeFixtureProduct.Hold, StringComparison.Ordinal));
                Assert.Single(File.ReadAllLines(calls));
            }
            finally { File.WriteAllText(controlFile, approvedControl); }
            return result;
        });
        var localReviewer = retainedScenario is null ? null : new RetainedFixtureReviewer();
        var agent = new AgentService(resolver, retainedScenario is not null ? [] : [coverage is null ? provider : coverage],
            workspaceRegistry: f.Registry, textGeneration: new LegacyRetryModels(), taskContracts: planner, readinessChecks: [aggregate])
        {
            ScopedStoryVerification = () => feature,
            LocalStoryReviewTransport = localReviewer is null ? null : localReviewer.CreateTransport
        };
        var completion = new StoryEngineeringCompletion(resolver, new EngineeringAssessmentService(), graph, [], planner);
        feature = new FeatureIntakeService(f.Registry, f.Importer, new DocumentationCatalogMerger(), [f.Baseline],
            storyExecutor: agent, storyCompletion: completion, taskContracts: planner);
        var allocation = new CisAgentWorkAllocationRequest(300, 6, 30, [new(owner, 240, retainedScenario is null ? 4 : 6, 30)],
            outcome.DecisionReference, "fixture:envelope-storage", AcknowledgeHistoricalUnknown: true)
        { Storage = storage, Controllers = [actor] };
        const string allocationPath = ".cis/local/envelope-allocation.json";
        WriteFixtureFile(f.Authority, allocationPath, JsonSerializer.Serialize(allocation, formats));
        var allocated = agent.AllocateWork(f.Authority, changeId, allocationPath, actor, "Apply the authorised finite allowance.");
        Assert.True(allocated.ExitCode == 0, string.Join("; ", allocated.Errors));

        var wizard = feature.Wizard(f.Authority, request.Slug);
        List<CisFeatureScopeObligation> obligations =
            [new("E01", participant.Id, "review", ["business"], ["OWNER-CONTROL"], "Deliver the accepted envelope requirement.")
            {
                PlanWork = true, EvidenceRepositoryId = authority.Id, Path = wizard.Plan!.SourcePath, Heading = "Custody requirements", Row = "E01"
            },
            new("OWNER-CONTROL", participant.Id, "execution", [], [], "The selected operation consumes the approved handling contract.")
            {
                Path = controlPath, Heading = "Envelope handling", RequireActive = true,
                EvidenceRepositoryId = retainedScenario is null ? null : authority.Id
            }];
        if (retainedScenario is not null)
            obligations.Add(new("PRODUCT-CHANNEL", participant.Id, "activation", [], [], "The unrelated intake channel is a later product decision.")
            {
                EvidenceRepositoryId = authority.Id, Path = productDecisionPath, Heading = "Product channel"
            });
        var selection = new CisFeatureScopeRequest(request.Slug, actor, wizard.Revision!, ["Versioned envelopes"], obligations);
        wizard = feature.SaveScope(f.Authority, selection);
        Assert.Empty(wizard.Errors);
        foreach (var page in wizard.Pages.Where(page => page.Id is not ("foundation" or "review")))
        {
            wizard = feature.SaveWizard(f.Authority, new(request.Slug, page.Id, page.Fields.Where(field => field.Required)
                .ToDictionary(field => field.Id, field => "Reviewed the applicable envelope evidence for " + field.Label), actor, wizard.Revision!));
            Assert.Empty(wizard.Errors);
        }
        wizard = feature.SaveWizard(f.Authority, new(request.Slug, "review",
            new() { ["summary"] = "Review the independently scoped envelope behavior." }, actor, wizard.Revision!));
        Assert.Empty(wizard.Errors);
        Assert.True(wizard.Reviewed);
        Assert.False(wizard.BaselineCurrent);

        var id = Assert.Single(Assert.Single(feature.Navigation(f.Authority).Features).Stories).Id;
        var story = feature.Story(f.Authority, request.Slug, id, false);
        var assessed = feature.AssessStory(f.Authority, new(request.Slug, id, story.PlanningBasisHash!, story.PlanningRevision, actor, FixtureSize("medium")));
        Assert.Empty(assessed.Errors);
        story = feature.Story(f.Authority, request.Slug, id, false);
        const string criterion = "The selected unit check confirms that accepted envelopes stay versioned.";
        var task = FixtureContract("T1", [1], documentation: coverage is null) with
        {
            Title = "Verify the versioned envelope contract", Description = "Retain the scoped native verification for the versioned envelopes.",
            AcceptanceCriteria = [criterion], RequiredOutputs = coverage?.RequiredOutputs ?? ["task-report.md"], RepositoryIds = [participant.Id],
            Validation = "Run the selected envelope unit profile, inspect its durable native result and review the report.",
            VerificationObligations = [new("envelope-unit", [criterion], "Run the selected envelope test.", "native",
                [coverage is null ? "Current governed unit result" : "Native unit suite: " + ScopedNativeCoverage.SuiteId])
            { SharedGateIds = ["unit"], BasisReferences = ["E01"] }]
        };
        var prepared = feature.PrepareStory(f.Authority, new(request.Slug, id, story.InputHash!, story.Revision!, actor, [task]));
        Assert.Empty(prepared.Errors);
        var approved = feature.UpdateStoryWorkflow(f.Authority, request.Slug, id, "approve", prepared.PlanHash!, prepared.Revision!,
            "Fixture reviewer", "Approve the exact bound envelope task.");
        Assert.Empty(approved.Errors);
        var bound = feature.BindStoryWork(f.Authority, new(request.Slug, id, "T1", approved.PlanHash!, approved.Revision!, changeId, owner,
            actor, "Retain the approved canonical envelope work owner."));
        Assert.Empty(bound.Errors);

        if (retainedScenario is not null)
        {
            VerifyRetainedLocalCandidate(retainedScenario, f, feature, coverage!, localReviewer!, participant, id, actor,
                selection, controlFile, approvedControl, () => AmendRetainedReviewOwnerContract(f.Authority, changeId, owner, planner));
            return;
        }

        var unscoped = verifier.Admit(new(f.Authority, "native/fixture/unscoped", "incremental-unit", 45,
            new(changeId, owner, AuthorityPath: f.Authority, Actor: actor)));
        Assert.False(unscoped.Allowed);
        Assert.Null(unscoped.Scope);
        Assert.Contains(unscoped.Errors, message => message.Contains(InactiveNativeFixtureProduct.Hold, StringComparison.Ordinal));
        var preview = feature.ExecuteStoryTask(f.Authority, request.Slug, id, "T1", cancellation: cancellation);
        Assert.True(preview.Errors.Count == 0, string.Join("; ", preview.Errors));
        var executed = feature.ExecuteStoryTask(f.Authority, request.Slug, id, "T1", true, preview.PlanHash, preview.Revision,
            preview.ExecutionPlan!.Hash, actor, cancellation: cancellation);
        if (coverage is not null)
        {
            coverage.AssertReviewAndCompletionEvidence(executed, participant, f.Authority, graph);
            return;
        }
        Assert.True(executed.Errors.Count == 0, string.Join("; ", executed.Errors));
        Assert.True(Assert.Single(executed.TaskProgress).Execution!.Applied);
        Assert.NotNull(provider.Verification);
        var retained = agent.WorkStatus(f.Authority, changeId, owner).Work!;
        Assert.Contains(retained.Executions, item => item.Stage?.NativeOperation == "native-unit" && item.Finalized && item.ProcessId is not null);
        var closed = feature.UpdateStoryWorkflow(f.Authority, request.Slug, id, "complete", executed.PlanHash!, executed.Revision!, actor,
            taskId: "T1", evidence: "Verified the governed unit result and the independent review for the accepted envelope contract.", criteriaVerified: true);
        Assert.True(closed.Errors.Count == 0, string.Join("; ", closed.Errors));
        Assert.Equal("Complete", closed.PlanState);
        Assert.False(feature.Wizard(f.Authority, request.Slug).BaselineCurrent);
    }

    private sealed class InactiveNativeFixtureProduct : IProductBaselineReadinessCheck
    {
        public const string Hold = "The unrelated product technical direction is not active.";
        public ChangeReadinessResult Evaluate(string repositoryPath) => new("technical-intent", true, false, [Hold]);
    }

    private sealed class ScopedNativeProvider(Func<CisAgentExecutionRequest, CancellationToken, IncrementalTestResult> verify) : ICisAgentProvider
    {
        private readonly LegacyRetryProvider _provider = new() { FailImplementation = false };
        public IncrementalTestResult? Verification { get; private set; }
        public CisAgentProviderDescriptor Descriptor => _provider.Descriptor;
        public CisAgentProviderDiagnosis Diagnose(string repositoryPath) => _provider.Diagnose(repositoryPath);
        public CisAgentProviderExecutionResult Execute(CisAgentExecutionRequest request, Action<CisAgentProviderEvent> onEvent, CancellationToken cancellationToken)
        {
            if (request.Mode == "implement") Verification = verify(request, cancellationToken);
            return _provider.Execute(request, onEvent, cancellationToken);
        }
    }

    private sealed class ScopedNativeGraph(string repositoryId, string source, string tests) : ICisGraphSnapshotReader
    {
        public CisGraphSnapshotReadResult Read(string repositoryPath)
        {
            var metadata = new CisGraphBuildMetadata("fixture-envelope-graph", repositoryId, null, true, "complete");
            var nodes = new[] { Node("envelope", "method", source, []), Node("test", "class", tests, new()
            { ["qualifiedName"] = "Fixture.EnvelopeTests", ["component"] = "fixture-tests" }) };
            var graph = new CisGraphDocument(6, metadata, nodes,
                [new("verified-call", "calls", "test", "envelope", "discovered", "high", [], new Dictionary<string, string>())], new(0, 0, 0));
            var manifest = new CisGraphManifest(6, metadata.Id, repositoryId, "docs/cis", null, true,
                new[] { source, tests }.Select(file => new CisGraphInput(file, Convert.ToHexStringLower(
                    SHA256.HashData(File.ReadAllBytes(Path.Combine(repositoryPath, file)))))).ToArray(), ["fixture/1"]);
            return new("available", 0, repositoryPath, "fresh", graph, manifest, ["compiler.calls"], [], []);
        }

        private CisGraphNode Node(string id, string kind, string path, Dictionary<string, string> properties)
            => new(id, repositoryId, "symbol", kind, id, id, ["compiler-bound", "csharp"], "derived", "active",
                [new(path, "line", "1")], properties, []);
    }

    private static void WriteFixtureFile(string root, string relative, string content)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static string FixtureGit(string root, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = root };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        var result = CisProcessSafety.Run(start, TimeSpan.FromSeconds(10),
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(result.TimedOut, $"Git '{arguments[0]}' did not finish preparing the fixture. {result.StandardError}");
        Assert.False(result.OutputTruncated, $"Git '{arguments[0]}' returned incomplete fixture output.");
        Assert.True(result.ExitCode == 0, result.StandardOutput + result.StandardError);
        return result.StandardOutput.Trim();
    }
}
