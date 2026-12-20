using System.Text.Json;
using Cis.Abstractions;
using Cis.Modules.Agent;
using Cis.Modules.Change;
using Cis.Modules.Decision;
using Cis.Modules.Graph;
using Cis.Modules.Impact;
using Cis.Modules.Plan;
using Cis.Modules.Repository;

namespace Cis.Modules.Agent.Tests;

public sealed partial class AgentExecutionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void StoryOutputRecovery_RetriesAfterReplacementFailureWithTheOriginalRejection(bool oversized, bool legacyRejection)
    {
        const string changeId = "CIS-0002";
        const string protectedPath = "docs/cis/references/protected.md";
        using var authority = AgentRepository.Create(git: true, shortPath: true);
        using var participant = AgentRepository.Create(git: true, shortPath: true);
        ConfigureParticipantTask(authority, participant);
        authority.Write("docs/cis/" + TaskTypeCapabilityStore.RelativePath, """
            <!-- cis:task-type-capability-selections:start -->
            | Capability | Selected type | Replaces | Reviewer | Timestamp UTC | Rationale |
            |---|---|---|---|---|---|
            | None | None | None | Pending | Pending | No explicit selections. |
            <!-- cis:task-type-capability-selections:end -->
            """);
        participant.Git("config", "core.autocrlf", "false");
        participant.Write(CisEngineeringPolicy.RelativePath, """{"schemaVersion":1,"requireTaskCompletion":true,"additionalGates":[]}""");
        participant.Write(protectedPath, "retained documentation");
        participant.Write("app.txt", "original");
        participant.CommitAll("Participant baseline");
        authority.Write(".cis/local/graph/manifest.json", JsonSerializer.Serialize(new CisGraphManifest(6,
            "fixture:story-output-graph", "agent-fixture", "docs/cis", null, true, [], ["fixture/1"]), JsonOptions));

        var resolver = new CisRepositoryContextResolver();
        var registry = new WorkspaceRegistry(resolver);
        var changes = new ChangeDossierStore(resolver, workspaceRegistry: registry);
        var planner = new PlanningService(changes, new ImpactAnalysisService(changes, new GraphQueryService(resolver)),
            new DecisionService(changes, resolver), resolver, workspaceRegistry: registry);
        var storage = new CisOwnedStoragePolicy(128 * 1024 * 1024, [new(authority.Path, ".cis/local")]);
        var outcome = new CisOutcomeAuthorizationRequest("Update the selected participant application output.",
            [new("app", "Implement the application change.", ["app.txt"])], ["Keep the protected documentation unchanged."],
            300, 6, 30, storage, [WorkActor], true, true, false, false, "fixture:story-output-recovery");
        var created = changes.Create(new(authority.Path, "Participant application output", outcome.Outcome, [], changeId)
        { OutcomeAuthorization = outcome });
        Assert.True(created.ExitCode == 0, string.Join("; ", created.Errors));
        var authorized = changes.Authorize(new(authority.Path, changeId, outcome, "Fixture maintainer", "Authorize synthetic story recovery."));
        Assert.True(authorized.ExitCode == 0, string.Join("; ", authorized.Errors));
        var draft = planner.Build(authority.Path, changeId);
        Assert.True(draft.ExitCode == 0, string.Join("; ", draft.Errors));
        var owner = Assert.Single(draft.WorkItems).Id;
        var planned = planner.OrganizeOutcomeTasks(new(authority.Path, changeId,
            [new("Update the application output", ["app"], "The participant retains the new application output.",
                "Review the exact application file against the accepted output.") { Paths = ["app.txt"] }],
            WorkActor, "Record concrete acceptance for the application change.", owner), "update");
        Assert.True(planned.ExitCode == 0, string.Join("; ", planned.Errors));
        var started = planner.TransitionTask(new(authority.Path, changeId, owner, "InProgress", WorkActor, "Start the approved application change."));
        Assert.True(started.ExitCode == 0, string.Join("; ", started.Errors));
        authority.CommitAll("Approved authority baseline");
        var authorization = authority.Read($"docs/cis/changes/{changeId}/authorization.json");

        var clock = new WorkControlClock();
        var source = oversized ? new string('x', CisProcessSafety.DefaultMaximumCharactersPerStream * 5) : "Prior safe output";
        var provider = new StoryExecutionProvider
        {
            FailImplementationNumber = 2,
            DuringExecution = () => clock.Advance(2),
            InspectRequest = request =>
            {
                if (request.Mode == "implement" && !request.Prompt.Contains("A prior implementation", StringComparison.Ordinal))
                {
                    File.WriteAllText(Path.Combine(request.WorkingDirectory, "app.txt"), source);
                    File.WriteAllText(Path.Combine(request.WorkingDirectory, protectedPath), "Rejected documentation");
                }
            }
        };
        AgentService Controller() => new(resolver, [provider], registry, clock: clock.Read,
            textGeneration: new StoryExecutionModels(), taskContracts: planner)
        { ScopedStoryVerification = () => new StoryOutputRecoveryVerification() };
        var firstController = Controller();
        var allocation = new CisAgentWorkAllocationRequest(300, 6, 30, [new(owner, 240, 4, 30)],
            outcome.DecisionReference, "fixture:story-output-storage", AcknowledgeHistoricalUnknown: true)
        { Storage = storage, Controllers = [WorkActor] };
        var allocated = firstController.AllocateWork(authority.Path, changeId,
            WriteWorkInput(authority, "story-output-allocation.json", allocation), WorkActor, "Allocate the original bounded work.");
        Assert.True(allocated.ExitCode == 0, string.Join("; ", allocated.Errors));

        var work = GovernedStoryWork(authority.Path);
        work = work with
        {
            Task = work.Task with { ChangeId = changeId, WorkOwnerTaskId = owner, RepositoryIds = ["participant"], RequiredOutputs = ["app.txt"] },
            Repositories = [new("participant", participant.Path, "docs/cis", "participant")]
        };
        work = work with { Task = planner.ResolveStoryTask(authority.Path, work.Task) };
        work = work with { ScopedExecution = new(work.Slug, work.StoryId, work.Task.Id, work.PlanHash,
            "fixture:story-revision", "fixture:approved-execution-basis", CisStoryEngineeringContract.Digest(work)) };
        CisStoryExecutionResult Execute(AgentService service, CisStoryTaskWork current)
            => service.Execute(current, service.SelectModels(current), true, () => true, TestContext.Current.CancellationToken, null);

        var rejected = Execute(firstController, work);
        Assert.True(rejected.Status == "failed", string.Join("; ", rejected.Errors.Prepend(rejected.Status)));
        Assert.Contains("Agent changes include a protected path: " + protectedPath, rejected.Errors);
        var firstRun = Assert.Single(rejected.Runs);
        Assert.Equal(CisAgentRunStates.Succeeded, firstRun.Status);
        var marker = Path.Combine(authority.Path, AgentService.RootPath, "runs", firstRun.RunId, "story-output-rejection.json");
        Assert.True(File.Exists(marker));
        if (legacyRejection) File.Delete(marker); // Simulate a persisted story result from the older execution controller.

        var replacement = Execute(Controller(), work with { PreviousExecution = rejected });
        Assert.Equal("failed", replacement.Status);
        Assert.Contains(replacement.Errors, error => error.Contains("Provider unavailable", StringComparison.Ordinal));
        Assert.DoesNotContain("Agent changes include a protected path: " + protectedPath, replacement.Errors);
        Assert.Equal(CisAgentRunStates.Failed, replacement.Runs.Last().Status);
        Assert.True(File.Exists(marker));

        var controller = Controller();
        var recovered = Execute(controller, work with { PreviousExecution = replacement });
        Assert.True(recovered.Applied, string.Join("; ", recovered.Errors));
        Assert.Equal(["implement", "implement", "implement", "review"], provider.Requests.Select(request => request.Mode));
        foreach (var request in provider.Requests.Skip(1).Take(2))
        {
            Assert.Contains("A prior implementation", request.Prompt, StringComparison.Ordinal);
            Assert.DoesNotContain("Rejected documentation", request.Prompt, StringComparison.Ordinal);
            if (oversized) Assert.DoesNotContain("prior source diff is authorized evidence", request.Prompt, StringComparison.Ordinal);
            else Assert.Contains(source, request.Prompt, StringComparison.Ordinal);
        }
        Assert.Equal("implemented", participant.Read("app.txt"));
        Assert.Equal("retained documentation", participant.Read(protectedPath));
        Assert.Equal(authorization, authority.Read($"docs/cis/changes/{changeId}/authorization.json"));
        var recorded = controller.WorkStatus(authority.Path, changeId, owner).Work!;
        Assert.Equal(240_000, recorded.Task!.AllocatedMilliseconds);
        Assert.Equal(4, recorded.Task.AllocatedAttempts);
        Assert.Equal(8_000, recorded.Task.ConsumedMilliseconds);
        Assert.InRange(recorded.Task.UsedAttempts, 1, 4);
        Assert.All(recorded.Executions, execution => Assert.Equal(owner, execution.OwnerTaskId));
        Assert.All(firstController.Show(authority.Path, firstRun.RunId).Run!.Artifacts, artifact => Assert.True(artifact.Valid));
    }

    [Fact]
    public void StoryOutputRecovery_UnexpectedGitFailureIsNotAnOmittedDiff()
    {
        using var repository = AgentRepository.Create(git: true, shortPath: true);
        var error = Assert.Throws<InvalidDataException>(() => AgentService.ReadRejectedStorySourceDiff(
            repository.Path, "HEAD", "unknown-fixture-revision", ["app.txt"]));
        Assert.Contains("Git task operation failed", error.Message, StringComparison.Ordinal);
    }

    private sealed class StoryOutputRecoveryVerification : ICisScopedStoryVerification
    {
        public IReadOnlyList<string> Validate(string authorityPath, CisScopedStoryExecution execution, CisStoryWorkBinding owner, string targetRepositoryId)
            => owner.ChangeId == "CIS-0002" && execution.StoryRevision == "fixture:story-revision" && targetRepositoryId == "participant"
                ? [] : ["Unexpected scoped recovery authority in the fixture."];
    }
}
