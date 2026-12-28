using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cis.Abstractions;
using Cis.Modules.Change;
using Cis.Modules.Decision;
using Cis.Modules.Graph;
using Cis.Modules.Impact;
using Cis.Modules.Plan;
using Cis.Modules.Repository;
using Cis.Modules.Testing;

namespace Cis.Modules.Agent.Tests;

public sealed partial class AgentExecutionTests
{
    [Theory]
    [InlineData("Complete", false)]
    [InlineData("Complete", true)]
    [InlineData("Decomposed", false)]
    [InlineData("Decomposed", true)]
    public void HistoricalAccountingOwner_CurrentGrantUpdatesTheExistingRootWithoutReopeningExecution(string state, bool changeScope)
    {
        using var fixture = new HistoricalAccountingFixture(state, changeScope);
        var original = fixture.Status(fixture.Root.Id);
        var sibling = fixture.Status(fixture.Sibling.Id);
        byte[] contract = File.ReadAllBytes(fixture.TaskPath(fixture.Root));
        var allocated = fixture.Allocate(fixture.Increase());
        Assert.True(allocated.ExitCode == 0, string.Join("; ", allocated.Errors));
        var current = fixture.Status(fixture.Root.Id);
        Assert.Equal(fixture.Root.Id, current.OwnerTaskId);
        Assert.Equal(180_000, current.Task!.AllocatedMilliseconds);
        Assert.Equal(4, current.Task.AllocatedAttempts);
        Assert.Equal(original.Task!.ConsumedMilliseconds, current.Task.ConsumedMilliseconds);
        Assert.Equal(original.Task.UsedAttempts, current.Task.UsedAttempts);
        Assert.Equal(original.Task.RestorationMilliseconds, current.Task.RestorationMilliseconds);
        Assert.Equal(original.OriginalAuthorizationDigest, current.OriginalAuthorizationDigest);
        Assert.Equal(fixture.CurrentAuthority.Digest, current.AllocationAuthorizationDigest);
        Assert.Equal(360_000, current.Change.AllocatedMilliseconds);
        Assert.Equal(sibling.Task, fixture.Status(fixture.Sibling.Id).Task);
        Assert.Equal(contract, File.ReadAllBytes(fixture.TaskPath(fixture.Root)));
        Assert.Throws<InvalidDataException>(() => fixture.Planner.ReadTaskDigest(fixture.Repository.Path, "CIS-0001", fixture.Root.Id));
        var historical = fixture.Controller.Inspect(fixture.Repository.Path,
            new("CIS-0001", fixture.Root.Id, AuthorityPath: fixture.Repository.Path, Actor: HistoricalAccountingFixture.Actor));
        Assert.NotEmpty(historical.Errors);

        byte[] beforeDelegate = fixture.LedgerBytes();
        var amendment = new CisAgentWorkTaskTimeAmendmentRequest(200, "fixture:explicit-root-time", current.Revision);
        var denied = fixture.Controller.AmendWorkTaskTime(fixture.Repository.Path, "CIS-0001", fixture.Root.Id,
            WriteWorkInput(fixture.Repository, "delegate-time.json", amendment), HistoricalAccountingFixture.Actor,
            "A delegated controller is not the original time-amendment authority.");
        Assert.NotEqual(0, denied.ExitCode);
        Assert.Equal(beforeDelegate, fixture.LedgerBytes());
        var amended = fixture.Controller.AmendWorkTaskTime(fixture.Repository.Path, "CIS-0001", fixture.Root.Id,
            WriteWorkInput(fixture.Repository, "original-time.json", amendment), "Maintainer",
            "Apply a distinct explicit synthetic original-authority time decision.");
        Assert.True(amended.ExitCode == 0, string.Join("; ", amended.Errors));
        Assert.Equal(200_000, fixture.Status(fixture.Root.Id).Task!.AllocatedMilliseconds);

        if (state == "Decomposed")
        {
            var child = fixture.Children[0];
            var started = fixture.Planner.TransitionTask(new(fixture.Repository.Path, "CIS-0001", child.Id,
                "InProgress", HistoricalAccountingFixture.Actor, "The current-bound child remains eligible under its inherited owner."));
            Assert.True(started.ExitCode == 0, string.Join("; ", started.Errors));
            var inspection = fixture.Controller.Inspect(fixture.Repository.Path,
                new("CIS-0001", child.Id, AuthorityPath: fixture.Repository.Path, Actor: HistoricalAccountingFixture.Actor));
            Assert.Empty(inspection.Errors);
            Assert.Equal(fixture.Root.Id, inspection.Control!.Work!.OwnerTaskId);
        }
    }

    [Theory]
    [InlineData("unallocated")]
    [InlineData("history")]
    [InlineData("provider")]
    [InlineData("legacy-provider")]
    [InlineData("authored-contract")]
    [InlineData("hydrated-contract")]
    [InlineData("owner")]
    [InlineData("path")]
    [InlineData("deferred")]
    [InlineData("stale-revision")]
    [InlineData("stale-authority")]
    [InlineData("actor")]
    [InlineData("restoration")]
    [InlineData("child")]
    public void HistoricalAccountingOwner_InvalidContinuationPreservesEveryLedgerByte(string invalid)
    {
        using var fixture = new HistoricalAccountingFixture("Decomposed", false, allocateRoot: invalid != "unallocated");
        var request = fixture.Increase();
        var controller = fixture.Controller;
        string actor = HistoricalAccountingFixture.Actor;
        switch (invalid)
        {
            case "history":
                fixture.WriteAuthority(fixture.CurrentAuthority with { History = [] });
                break;
            case "provider":
                controller = new AgentService(fixture.Resolver, []);
                break;
            case "legacy-provider":
                controller = new AgentService(fixture.Resolver, [], taskContracts: new HistoricalCurrentOnlyContractReader());
                break;
            case "authored-contract":
                fixture.WriteTask(fixture.Root, File.ReadAllText(fixture.TaskPath(fixture.Root))
                    .Replace(fixture.Root.AcceptanceCriteria, "Another unaccepted contract.", StringComparison.Ordinal));
                break;
            case "hydrated-contract":
                fixture.EditRoot(row => row["instanceKey"] = "neutral-imported-root");
                fixture.WriteTask(fixture.Root, File.ReadAllText(fixture.TaskPath(fixture.Root))
                    .Replace("instance_key: " + JsonSerializer.Serialize(fixture.Root.InstanceKey), "instance_key: \"neutral-imported-root\"", StringComparison.Ordinal)
                    + "\n## Required outputs\n\n- An unaccepted additional output.\n");
                break;
            case "owner":
                fixture.EditRoot(row => row["workOwnerTaskId"] = "WORK-OTHER");
                fixture.WriteTask(fixture.Root, File.ReadAllText(fixture.TaskPath(fixture.Root))
                    .Replace("work_owner_task_id: null", "work_owner_task_id: \"WORK-OTHER\"", StringComparison.Ordinal));
                break;
            case "path":
                fixture.EditRoot(row => row["workPaths"] = new JsonArray("outside/subject.cs"));
                break;
            case "deferred":
                var deferred = fixture.Planner.TransitionTask(new(fixture.Repository.Path, "CIS-0001", fixture.Root.Id,
                    "Deferred", HistoricalAccountingFixture.Actor, "Retain historical unfinished work without accounting expansion."));
                Assert.True(deferred.ExitCode == 0, string.Join("; ", deferred.Errors));
                break;
            case "stale-revision":
                request = request with { ExpectedRevision = "not-the-current-revision" };
                break;
            case "stale-authority":
                request = request with { AuthorizationDigest = fixture.OriginalAuthority.Digest };
                break;
            case "actor":
                actor = "Not a controller";
                break;
            case "restoration":
                request = request with { Tasks = [new(fixture.Root.Id, 180, 4)] };
                break;
            case "child":
                request = request with { Tasks = [new(fixture.Children[0].Id, 60, 1)] };
                break;
        }
        byte[] before = fixture.LedgerBytes();
        var denied = controller.AllocateWork(fixture.Repository.Path, "CIS-0001",
            WriteWorkInput(fixture.Repository, "invalid-historical-allocation.json", request), actor,
            "Invalid accounting continuation must preserve the original allocation and all prior work.");
        Assert.NotEqual(0, denied.ExitCode);
        Assert.Equal(before, fixture.LedgerBytes());
        if (invalid == "child")
        {
            Assert.Contains(denied.Errors, error => error.Contains("inherits accounting owner", StringComparison.Ordinal));
        }
        if (invalid == "legacy-provider")
        {
            Assert.Contains(denied.Errors, error => error.Contains("Retained accounting contract validation is unavailable", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void HistoricalAccountingOwner_SameIdReplacementCannotLoseTheOriginalLedgerGrantOnEitherRoute()
    {
        using var fixture = new HistoricalAccountingFixture("Decomposed", false, intermediateBinding: true);
        fixture.WriteAuthority(fixture.CurrentAuthority with
        {
            History = fixture.CurrentAuthority.History.Where(revision => revision.Digest != fixture.OriginalAuthority.Digest).ToArray()
        });
        byte[] before = fixture.LedgerBytes();
        var allocation = fixture.Allocate(fixture.Increase());
        Assert.NotEqual(0, allocation.ExitCode);
        Assert.Contains(allocation.Errors, error => error.Contains("original approved outcome revision", StringComparison.Ordinal));
        Assert.Equal(before, fixture.LedgerBytes());
        var amendment = new CisAgentWorkTaskTimeAmendmentRequest(200, "fixture:missing-original-time", fixture.Status(fixture.Root.Id).Revision);
        var time = fixture.Controller.AmendWorkTaskTime(fixture.Repository.Path, "CIS-0001", fixture.Root.Id,
            WriteWorkInput(fixture.Repository, "missing-original-time.json", amendment), "Maintainer",
            "A matching later task revision cannot replace the original owning grant.");
        Assert.NotEqual(0, time.ExitCode);
        Assert.Contains(time.Errors, error => error.Contains("original approved outcome revision", StringComparison.Ordinal));
        Assert.Equal(before, fixture.LedgerBytes());
    }

    private sealed class HistoricalCurrentOnlyContractReader : ICisEngineeringTaskContractReader
    {
        public string ReadTaskDigest(string repositoryPath, string changeId, string taskId) => "fixture:current-only-contract";
    }

    private sealed class HistoricalAccountingFixture : IDisposable
    {
        internal const string Actor = "Historical accounting controller";
        internal AgentRepository Repository { get; } = AgentRepository.Create();
        internal CisRepositoryContextResolver Resolver { get; } = new();
        internal PlanningService Planner { get; }
        internal AgentService Controller { get; }
        internal CisRepositoryContext Context { get; }
        internal PlanWorkItem Root { get; private set; }
        internal PlanWorkItem Sibling { get; }
        internal PlanWorkItem[] Children { get; } = [];
        internal CisOutcomeAuthorization OriginalAuthority { get; }
        internal CisOutcomeAuthorization CurrentAuthority { get; private set; }
        private readonly ChangeDossierStore changes;
        private readonly CisOutcomeAuthorizationRequest grant;
        private string PlanPath => Path.Combine(Context.DocumentationPath, "changes/CIS-0001/plan.json");

        internal HistoricalAccountingFixture(string state, bool changeScope, bool allocateRoot = true, bool intermediateBinding = false)
        {
            try
            {
                Repository.Write("src/subject.cs", "public sealed class Subject { }");
                Repository.Write("src/X.cs", "public sealed class X { }");
                Repository.Write("src/Y.cs", "public sealed class Y { }");
                Repository.Write("tests/XTests.cs", "class XTests { }");
                Repository.Write("tests/YTests.cs", "class YTests { }");
                Repository.Write("config.json", "{}");
                var graph = new ProtectedEvidenceGraph(Repository.Path);
                Repository.Write(".cis/local/graph/manifest.json", JsonSerializer.Serialize(graph.Read(Repository.Path).Manifest, JsonOptions));
                changes = new ChangeDossierStore(Resolver);
                var storage = new CisOwnedStoragePolicy(128 * 1024 * 1024, [new(Repository.Path, ".cis/local")]);
                grant = new("Preserve the neutral existing accounting owner through its approved amendment.",
                    [new("subject", "The neutral bounded subject and its review.", ["src"])], ["No publication or unrelated work."],
                    300, 10, 30, storage, [Actor], true, true, false, false, "fixture:original-accounting-outcome");
                var created = changes.Create(new(Repository.Path, "Historical accounting fixture", grant.Outcome, [], "CIS-0001")
                { OutcomeAuthorization = grant });
                Assert.True(created.ExitCode == 0, string.Join("; ", created.Errors));
                var authorized = changes.Authorize(new(Repository.Path, "CIS-0001", grant, "Maintainer", "Authorize one neutral finite fixture."));
                Assert.True(authorized.ExitCode == 0, string.Join("; ", authorized.Errors));
                OriginalAuthority = authorized.Authorization!;
                Context = Resolver.Resolve(Repository.Path).Context!;
                Planner = new(changes, new ImpactAnalysisService(changes, new GraphQueryService(Resolver)), new DecisionService(changes, Resolver), Resolver);
                var built = Planner.Build(Repository.Path, "CIS-0001");
                Assert.True(built.ExitCode == 0, string.Join("; ", built.Errors));
                var seed = Assert.Single(built.WorkItems);
                var specified = Planner.OrganizeOutcomeTasks(new(Repository.Path, "CIS-0001", [Definition("Retained subject", "subject")], Actor,
                    "Specify the existing owner before allocating it.", seed.Id), "update");
                Assert.True(specified.ExitCode == 0, string.Join("; ", specified.Errors));
                Root = Assert.Single(specified.WorkItems);
                var support = Planner.OrganizeOutcomeTasks(new(Repository.Path, "CIS-0001", [Definition("Separate supporting subject", "subject")], Actor,
                    "Retain a separate sibling allocation as an invariant."));
                Assert.True(support.ExitCode == 0, string.Join("; ", support.Errors));
                Sibling = Assert.Single(support.WorkItems, item => item.Id != Root.Id);
                Controller = new(Resolver, [], taskContracts: Planner);
                var initial = new CisAgentWorkAllocationRequest(300, 10, 30,
                    allocateRoot ? [new(Root.Id, 120, 3, 10), new(Sibling.Id, 60, 2)] : [new(Sibling.Id, 60, 2)],
                    grant.DecisionReference, "fixture:shared-storage", AcknowledgeHistoricalUnknown: true)
                { Storage = storage, Controllers = [Actor] };
                var allocated = Controller.AllocateWork(Repository.Path, "CIS-0001", WriteWorkInput(Repository, "original-allocation.json", initial), Actor,
                    "Distribute the existing bounded fixture authority.");
                Assert.True(allocated.ExitCode == 0, string.Join("; ", allocated.Errors));
                if (intermediateBinding)
                {
                    var intermediate = changes.Authorize(new(Repository.Path, "CIS-0001", grant with
                    {
                        Constraints = ["No publication or unrelated work.", "Retain the specifically revised subject."],
                        DecisionReference = "fixture:intermediate-accounting-outcome"
                    }, "Maintainer", "Bind the unfinished fixture task to a genuine intermediate revision."));
                    Assert.True(intermediate.ExitCode == 0, string.Join("; ", intermediate.Errors));
                    var rebound = Planner.OrganizeOutcomeTasks(new(Repository.Path, "CIS-0001", [Definition(Root.Title, "subject")], Actor,
                        "Rebind only the unstarted task before its historical disposition.", Root.Id), "update");
                    Assert.True(rebound.ExitCode == 0, string.Join("; ", rebound.Errors));
                    Root = Assert.Single(rebound.WorkItems, item => item.Id == Root.Id);
                }
                if (state == "Complete")
                {
                    var started = Planner.TransitionTask(new(Repository.Path, "CIS-0001", Root.Id, "InProgress", Actor, "Perform the fixture's bounded metadata review."));
                    Assert.True(started.ExitCode == 0, string.Join("; ", started.Errors));
                    WriteTask(Root, File.ReadAllText(TaskPath(Root)).Replace("- [ ]", "- [x]", StringComparison.Ordinal)
                        + "\n| Neutral metadata review | Reviewed | Synthetic metadata fixture |\n");
                    var completed = Planner.TransitionTask(new(Repository.Path, "CIS-0001", Root.Id, "Complete", Actor, "Retain the actually checked fixture contract."));
                    Assert.True(completed.ExitCode == 0, string.Join("; ", completed.Errors));
                }
                else
                {
                    var split = Planner.OrganizeOutcomeTasks(new(Repository.Path, "CIS-0001",
                        [Definition("First bounded continuation", "subject"), Definition("Second bounded continuation", "subject")], Actor,
                        "Retain the original owner while decomposing its unfinished work.", Root.Id), "split");
                    Assert.True(split.ExitCode == 0, string.Join("; ", split.Errors));
                    Children = split.WorkItems.Where(item => item.ParentId == Root.Id).ToArray();
                }
                string scope = changeScope ? "subject-v2" : "subject";
                var amended = changes.Authorize(new(Repository.Path, "CIS-0001", grant with
                {
                    Scope = [new(scope, "The neutral bounded subject and its review.", ["src"])],
                    Constraints = changeScope ? grant.Constraints : ["No publication or unrelated work.", "Preserve the specific amended accounting boundary."],
                    Seconds = 360,
                    Attempts = 12,
                    DecisionReference = "fixture:current-accounting-outcome"
                }, "Maintainer", "Approve the specific finite amendment without replacing historical work."));
                Assert.True(amended.ExitCode == 0, string.Join("; ", amended.Errors));
                CurrentAuthority = amended.Authorization!;
                foreach (var task in Planner.Show(Repository.Path, "CIS-0001").WorkItems.Where(item => item.Status == "Draft"))
                {
                    var current = Planner.OrganizeOutcomeTasks(new(Repository.Path, "CIS-0001", [Definition(task.Title, scope)], Actor,
                        "Reconcile only the unstarted leaf with the current approved scope.", task.Id), "update");
                    Assert.True(current.ExitCode == 0, string.Join("; ", current.Errors));
                }
            }
            catch
            {
                Repository.Dispose();
                throw;
            }
        }

        internal CisAgentWorkView Status(string taskId) => Controller.WorkStatus(Repository.Path, "CIS-0001", taskId).Work!;
        internal byte[] LedgerBytes() => File.ReadAllBytes(Path.Combine(Repository.Path, CisAgentWorkPaths.Ledger));
        internal string TaskPath(PlanWorkItem task) => Path.Combine(Context.DocumentationPath, "changes/CIS-0001", task.TaskPath!);
        internal void WriteTask(PlanWorkItem task, string text) => File.WriteAllText(TaskPath(task), text);
        internal void WriteAuthority(CisOutcomeAuthorization value) => File.WriteAllText(CisOutcomeAuthority.Path(Context, "CIS-0001"), JsonSerializer.Serialize(value, JsonOptions));
        internal CisAgentWorkAllocationRequest Increase() => new(360, 12, 30, [new(Root.Id, 180, 4, 10)],
            CurrentAuthority.Request.DecisionReference, "fixture:shared-storage", Status(Root.Id).Revision)
        { Storage = CurrentAuthority.Request.Storage, Controllers = [Actor], AuthorizationId = CurrentAuthority.Id, AuthorizationDigest = CurrentAuthority.Digest };
        internal CisAgentWorkResult Allocate(CisAgentWorkAllocationRequest request) => Controller.AllocateWork(Repository.Path, "CIS-0001",
            WriteWorkInput(Repository, "historical-allocation.json", request), Actor, "Distribute the current approved cap to the same existing root.");
        internal void EditRoot(Action<JsonObject> edit)
        {
            var plan = JsonNode.Parse(File.ReadAllBytes(PlanPath))!.AsObject();
            edit(plan["workItems"]!.AsArray().Select(item => item!.AsObject()).Single(item => item["id"]!.GetValue<string>() == Root.Id));
            File.WriteAllText(PlanPath, plan.ToJsonString(JsonOptions));
        }
        private static OutcomeTaskDefinition Definition(string title, string scope) => new(title, [scope],
            "The specific bounded metadata contract is reviewed and retained.", "Review the exact neutral fixture metadata.")
        { Paths = ["src/subject.cs"] };
        public void Dispose() => Repository.Dispose();
    }

    [Fact]
    public void OutcomeWorkflow_NativeReportsSurviveSupportingWorkSplitRefreshAndNormalCompletionUnderOneGrant()
    {
        using var repository = AgentRepository.Create();
        const string actor = "Outcome controller";
        repository.Write("src/X.cs", "public static class X { public static bool Value => true; }");
        repository.Write("src/Y.cs", "public static class Y { public static bool Value => true; }");
        repository.Write("tests/XTests.cs", "class XTests { }");
        repository.Write("tests/YTests.cs", "class YTests { }");
        repository.Write("config.json", "{}");
        var graph = new ProtectedEvidenceGraph(repository.Path);
        repository.Write(".cis/local/graph/manifest.json", JsonSerializer.Serialize(graph.Read(repository.Path).Manifest, JsonOptions));
        var resolver = new CisRepositoryContextResolver();
        var changes = new ChangeDossierStore(resolver);
        var storage = new CisOwnedStoragePolicy(256 * 1024 * 1024, [new(repository.Path, ".cis/local")])
        { RestorationBytes = 16 * 1024 * 1024 };
        var grant = new CisOutcomeAuthorizationRequest("Deliver the neutral native fixture outcome.",
            [new("native", "The neutral X/Y behaviors and their supporting verification.", ["src", "tests", "config.json"])],
            ["No publication or unrelated product scope."], 600, 12, 60, storage, [actor], true, true, false, false,
            "fixture:one-human-outcome-decision");
        var created = changes.Create(new(repository.Path, "Neutral native outcome", grant.Outcome, [], "CIS-0001")
        { OutcomeAuthorization = grant });
        Assert.True(created.ExitCode == 0, string.Join("; ", created.Errors));
        var authorized = changes.Authorize(new(repository.Path, "CIS-0001", grant, "Maintainer", "One explicit synthetic decision covers this complete bounded outcome."));
        Assert.True(authorized.ExitCode == 0, string.Join("; ", authorized.Errors));
        var context = resolver.Resolve(repository.Path).Context!;
        var authorization = CisOutcomeAuthority.Read(context, "CIS-0001")!;
        var authorityBytes = File.ReadAllBytes(CisOutcomeAuthority.Path(context, "CIS-0001"));
        var planner = new PlanningService(changes, new ImpactAnalysisService(changes, new GraphQueryService(resolver)),
            new DecisionService(changes, resolver), resolver);
        var built = planner.Build(repository.Path, "CIS-0001");
        Assert.True(built.ExitCode == 0, string.Join("; ", built.Errors));
        var seed = Assert.Single(built.WorkItems);
        var specified = planner.OrganizeOutcomeTasks(new(repository.Path, "CIS-0001",
            [Definition("Verify and retain the accepted X behavior", "X")], actor,
            "Supply the accepted native behavior and its actual check before execution.", seed.Id), "update");
        Assert.True(specified.ExitCode == 0, string.Join("; ", specified.Errors));
        var first = Assert.Single(specified.WorkItems);
        var exampleDirectory = Path.Combine(context.DocumentationPath, "changes/CIS-0001");
        var exampleFiles = Directory.GetFiles(exampleDirectory, "*", SearchOption.AllDirectories);
        var humanFiles = exampleFiles.Where(path => path.EndsWith(".md", StringComparison.Ordinal)).ToArray();
        TestContext.Current.TestOutputHelper?.WriteLine($"One-task example: human decisions=1; human-facing Markdown files={humanFiles.Length}; human-facing bytes={humanFiles.Sum(path => new FileInfo(path).Length)}; machine files={exampleFiles.Length - humanFiles.Length}; machine bytes={exampleFiles.Except(humanFiles).Sum(path => new FileInfo(path).Length)}.");
        Start(first.Id);
        var controller = new AgentService(resolver, [], taskContracts: planner);
        var request = new CisAgentWorkAllocationRequest(600, 12, 60, [new(first.Id, 300, 4, 30)],
            grant.DecisionReference, "fixture:native-shared-storage", AcknowledgeHistoricalUnknown: true)
        { Storage = storage, Controllers = [actor] };
        var initial = controller.AllocateWork(repository.Path, "CIS-0001", WriteWorkInput(repository, "outcome-initial.json", request),
            actor, "Controller distribution under the existing outcome; no further human approval.");
        Assert.True(initial.ExitCode == 0, string.Join("; ", initial.Errors));
        var testing = new IncrementalTestService(graph, controller, controller);
        var xProfile = WriteProfile("outcome-x", "X");
        var firstResult = testing.Run(Options(first.Id, xProfile), 0, TestContext.Current.CancellationToken);
        Assert.True(firstResult.ExitCode == 0, JsonSerializer.Serialize(firstResult, JsonOptions));
        Assert.Equal(1, firstResult.ExecutedUnitBatches);
        Assert.True(firstResult.ScopeComplete);
        var firstStatePath = Path.Combine(repository.Path, firstResult.StatePath!);
        var state = JsonSerializer.Deserialize<IncrementalTestState>(File.ReadAllBytes(firstStatePath), JsonOptions)!;
        var accepted = Assert.Single(state.Batches.Values).Unit!;
        Assert.Equal(1, accepted.Passed);
        var reportPath = Path.Combine(Path.GetDirectoryName(firstStatePath)!, accepted.ReportPath);
        var report = File.ReadAllBytes(reportPath);
        var acceptedFingerprint = accepted.Fingerprint;

        var support = planner.OrganizeOutcomeTasks(new(repository.Path, "CIS-0001",
            [Definition("Verify the separate Y behavior", "Y")], actor, "Necessary supporting work stays inside the existing outcome."));
        Assert.True(support.ExitCode == 0, string.Join("; ", support.Errors));
        var supporting = Assert.Single(support.WorkItems, item => item.Id != first.Id);
        Start(supporting.Id);
        var beforeSupport = controller.WorkStatus(repository.Path, "CIS-0001", first.Id).Work!;
        var added = controller.AllocateWork(repository.Path, "CIS-0001", WriteWorkInput(repository, "outcome-support.json", request with
        {
            Tasks = [new(supporting.Id, 180, 3, 30)],
            ExpectedRevision = beforeSupport.Revision
        }), actor, "Distribute unused overall capacity without another decision.");
        Assert.True(added.ExitCode == 0, string.Join("; ", added.Errors));
        var supportingResult = testing.Run(Options(supporting.Id, WriteProfile("outcome-y", "Y")), 0, TestContext.Current.CancellationToken);
        Assert.True(supportingResult.ExitCode == 0, JsonSerializer.Serialize(supportingResult, JsonOptions));
        Assert.Equal(1, supportingResult.ExecutedUnitBatches);

        var split = planner.OrganizeOutcomeTasks(new(repository.Path, "CIS-0001",
            [Definition("Finish the first bounded X check", "X"), Definition("Retain the second bounded X obligation", "X")],
            actor, "Split unfinished work without replacing its owner or prior result.", first.Id), "split");
        Assert.True(split.ExitCode == 0, string.Join("; ", split.Errors));
        var children = split.WorkItems.Where(item => item.ParentId == first.Id).ToArray();
        Assert.Equal(2, children.Length);
        Assert.All(children, child => Assert.Equal(first.Id, child.WorkOwnerTaskId));
        Start(children[0].Id);
        var refreshed = planner.Build(repository.Path, "CIS-0001");
        Assert.True(refreshed.ExitCode == 0, string.Join("; ", refreshed.Errors));
        var callsPath = Path.Combine(repository.Path, ".cis/native-calls.log");
        var calls = File.ReadAllLines(callsPath);
        Assert.Equal(2, calls.Length);
        var ledgerPath = Path.Combine(repository.Path, CisAgentWorkPaths.Ledger);
        var beforeProjection = File.ReadAllBytes(ledgerPath);
        var beforeReuse = controller.WorkStatus(repository.Path, "CIS-0001", children[0].Id).Work!;
        Assert.Equal(first.Id, beforeReuse.OwnerTaskId);
        var inspection = controller.Inspect(repository.Path, Options(children[0].Id, xProfile).Work);
        Assert.Empty(inspection.Errors);
        Assert.Equal(first.Id, inspection.Control!.Work!.OwnerTaskId);
        Assert.Equal(beforeProjection, File.ReadAllBytes(ledgerPath));
        var reused = testing.Run(Options(children[0].Id, xProfile), 0, TestContext.Current.CancellationToken);
        Assert.True(reused.ExitCode == 0, JsonSerializer.Serialize(reused, JsonOptions));
        Assert.Equal(0, reused.ExecutedUnitBatches);
        Assert.Equal(1, reused.ReusedUnitBatches);
        Assert.Equal(calls, File.ReadAllLines(callsPath));
        Assert.Equal(report, File.ReadAllBytes(reportPath));

        Assert.Equal(0, planner.TransitionTask(new(repository.Path, "CIS-0001", children[0].Id, "ReadyForReview", actor,
            "Review the same authorized work without invalidating its passing result.")).ExitCode);
        var duringReview = testing.Run(Options(children[0].Id, xProfile), 0, TestContext.Current.CancellationToken);
        Assert.True(duringReview.ExitCode == 0, JsonSerializer.Serialize(duringReview, JsonOptions));
        Assert.Equal(0, duringReview.ExecutedUnitBatches);
        Assert.Equal(calls, File.ReadAllLines(callsPath));
        Start(children[0].Id);
        var childPath = Path.Combine(context.DocumentationPath, "changes/CIS-0001", children[0].TaskPath!);
        File.WriteAllText(childPath, File.ReadAllText(childPath).Replace("- [ ]", "- [x]", StringComparison.Ordinal)
            + "\n| Native fixture | Passed: one current X case | " + Path.GetRelativePath(repository.Path, reportPath).Replace('\\', '/') + " |\n");
        var completed = planner.TransitionTask(new(repository.Path, "CIS-0001", children[0].Id, "Complete", actor,
            "Complete through normal checks with retained native evidence; no human completion approval."));
        Assert.True(completed.ExitCode == 0, string.Join("; ", completed.Errors));
        var afterCompletion = testing.Run(Options(children[0].Id, xProfile), 0, TestContext.Current.CancellationToken);
        Assert.True(afterCompletion.ExitCode == 0, JsonSerializer.Serialize(afterCompletion, JsonOptions));
        Assert.Equal(0, afterCompletion.ExecutedUnitBatches);
        Assert.Equal(1, afterCompletion.ReusedUnitBatches);
        Assert.Equal(calls, File.ReadAllLines(callsPath));
        state = JsonSerializer.Deserialize<IncrementalTestState>(File.ReadAllBytes(firstStatePath), JsonOptions)!;
        Assert.Equal(acceptedFingerprint, Assert.Single(state.Batches.Values).Unit!.Fingerprint);
        Assert.Equal(SHA256.HashData(report), SHA256.HashData(File.ReadAllBytes(reportPath)));
        var final = controller.WorkStatus(repository.Path, "CIS-0001", children[0].Id).Work!;
        Assert.Equal(first.Id, final.OwnerTaskId);
        Assert.Equal(600_000, final.Change.AllocatedMilliseconds);
        Assert.Equal(beforeReuse.Task!.UsedAttempts, final.Task!.UsedAttempts);
        Assert.True(final.Task.ConsumedMilliseconds >= beforeReuse.Task.ConsumedMilliseconds);
        Assert.Equal(0, final.Change.ReservedMilliseconds);
        var ledger = JsonNode.Parse(File.ReadAllBytes(Path.Combine(repository.Path, CisAgentWorkPaths.Ledger)))!;
        var owners = ledger["changes"]!["CIS-0001"]!["owners"]!.AsObject();
        Assert.Equal(2, owners.Count);
        Assert.True(owners.Sum(owner => owner.Value!["milliseconds"]!.GetValue<long>()) <= 600_000);
        Assert.Equal(authorityBytes, File.ReadAllBytes(CisOutcomeAuthority.Path(context, "CIS-0001")));
        Assert.Empty(CisOutcomeAuthority.Read(context, "CIS-0001")!.History);
        var completedDocument = File.ReadAllText(childPath);
        File.WriteAllText(childPath, completedDocument.Replace(children[0].AcceptanceCriteria,
            "A different unaccepted behavior.", StringComparison.Ordinal));
        var heldContract = controller.Inspect(repository.Path,
            new("CIS-0001", children[0].Id, AuthorityPath: repository.Path, Actor: actor));
        Assert.Contains(heldContract.Errors, error => error.Contains("canonical contract", StringComparison.Ordinal));
        Assert.Equal(calls, File.ReadAllLines(callsPath));
        Assert.Equal(report, File.ReadAllBytes(reportPath));
        File.WriteAllText(childPath, completedDocument);

        // An actual approved amendment must not strand the settled result or
        // turn replacement children into fresh accounting owners.
        var beforeAmendment = controller.WorkStatus(repository.Path, "CIS-0001", children[0].Id).Work!;
        var beforeAmendmentLedger = File.ReadAllBytes(ledgerPath);
        var amended = changes.Authorize(new(repository.Path, "CIS-0001", grant with
        {
            Scope = [new("native-v2", "Deliver the specifically revised neutral X/Y scope.", ["src", "tests", "config.json"])],
            DecisionReference = "fixture:approved-native-scope-amendment"
        }, "Maintainer", "Authorize this specific replacement scope without changing the total limits."));
        Assert.True(amended.ExitCode == 0, string.Join("; ", amended.Errors));
        Assert.NotEqual(0, planner.Validate(repository.Path, "CIS-0001").ExitCode);
        foreach (var staleTask in new[] { supporting.Id, children[1].Id })
        {
            var cancelled = planner.TransitionTask(new(repository.Path, "CIS-0001", staleTask, "Cancelled", actor,
                "Preserve the original task and costs while closing superseded scope."));
            Assert.True(cancelled.ExitCode == 0, string.Join("; ", cancelled.Errors));
        }
        var replacement = planner.OrganizeOutcomeTasks(new(repository.Path, "CIS-0001",
            [Definition("Reconcile the revised X behavior", "X") with { ScopeIds = ["native-v2"] },
             Definition("Retain the revised supporting X obligation", "X") with { ScopeIds = ["native-v2"] }],
            actor, "Reconcile the retained owner into explicit current-scope children.", first.Id), "split");
        Assert.True(replacement.ExitCode == 0, string.Join("; ", replacement.Errors.Concat(replacement.Validation?.Errors ?? [])));
        var replacementChildren = replacement.WorkItems.Where(item => item.AuthorizationScopeIds.Contains("native-v2", StringComparer.Ordinal)).ToArray();
        Assert.Equal(2, replacementChildren.Length);
        Assert.All(replacementChildren, child => Assert.Equal(first.Id, child.WorkOwnerTaskId));
        Assert.Equal("Complete", Assert.Single(replacement.WorkItems, item => item.Id == children[0].Id).Status);
        Start(replacementChildren[0].Id);
        Assert.Equal(0, planner.Validate(repository.Path, "CIS-0001").ExitCode);
        Assert.Equal(completedDocument, File.ReadAllText(childPath));
        Assert.Equal(report, File.ReadAllBytes(reportPath));
        Assert.Equal(calls, File.ReadAllLines(callsPath));
        Assert.Equal(beforeAmendmentLedger, File.ReadAllBytes(ledgerPath));
        var currentAssociation = new CisNativeWorkOptions("CIS-0001", replacementChildren[0].Id,
            AuthorityPath: repository.Path, Actor: actor);
        var currentInspection = controller.Inspect(repository.Path, currentAssociation);
        Assert.Empty(currentInspection.Errors);
        Assert.Equal(first.Id, currentInspection.Control!.Work!.OwnerTaskId);
        // An approved amendment can raise the existing historical root's accounting
        // cap without rewriting that contract or treating the current child as a new owner.
        var retainedRootPath = Path.Combine(context.DocumentationPath, "changes/CIS-0001", first.TaskPath!);
        var retainedRootDocument = File.ReadAllText(retainedRootPath);
        var currentAuthority = CisOutcomeAuthority.Read(context, "CIS-0001")!;
        var currentRoot = controller.WorkStatus(repository.Path, "CIS-0001", first.Id).Work!;
        var rootIncrease = request with
        {
            Tasks = [new(first.Id, 330, 5, 30)],
            ExpectedRevision = currentRoot.Revision,
            DecisionReference = currentAuthority.Request.DecisionReference
        };
        File.WriteAllText(retainedRootPath, retainedRootDocument.Replace(first.AcceptanceCriteria,
            "An unauthorized replacement contract.", StringComparison.Ordinal));
        var beforeRejectedRoot = File.ReadAllBytes(ledgerPath);
        var alteredRoot = controller.AllocateWork(repository.Path, "CIS-0001",
            WriteWorkInput(repository, "outcome-altered-root.json", rootIncrease), actor,
            "A changed retained contract cannot acquire historical accounting authority.");
        Assert.NotEqual(0, alteredRoot.ExitCode);
        Assert.Equal(beforeRejectedRoot, File.ReadAllBytes(ledgerPath));
        File.WriteAllText(retainedRootPath, retainedRootDocument);
        var reallocated = controller.AllocateWork(repository.Path, "CIS-0001",
            WriteWorkInput(repository, "outcome-retained-root.json", rootIncrease), actor,
            "Distribute current approved capacity to the same retained root, preserving all historical work.");
        Assert.True(reallocated.ExitCode == 0, string.Join("; ", reallocated.Errors));
        var allocatedRoot = controller.WorkStatus(repository.Path, "CIS-0001", first.Id).Work!;
        Assert.Equal(first.Id, allocatedRoot.OwnerTaskId);
        Assert.Equal(330_000, allocatedRoot.Task!.AllocatedMilliseconds);
        Assert.Equal(5, allocatedRoot.Task.AllocatedAttempts);
        Assert.Equal(currentRoot.Task!.ConsumedMilliseconds, allocatedRoot.Task.ConsumedMilliseconds);
        Assert.Equal(currentRoot.Task.UsedAttempts, allocatedRoot.Task.UsedAttempts);
        Assert.Equal(currentRoot.Task.RestorationMilliseconds, allocatedRoot.Task.RestorationMilliseconds);
        Assert.Equal(currentRoot.OriginalAuthorizationDigest, allocatedRoot.OriginalAuthorizationDigest);
        Assert.Equal(currentAuthority.Digest, allocatedRoot.AllocationAuthorizationDigest);
        Assert.Equal(retainedRootDocument, File.ReadAllText(retainedRootPath));
        var historicalExecution = controller.Inspect(repository.Path,
            new("CIS-0001", first.Id, AuthorityPath: repository.Path, Actor: actor));
        Assert.Contains(historicalExecution.Errors, error => error.Contains("scope", StringComparison.OrdinalIgnoreCase));
        var beforeChildAllocation = File.ReadAllBytes(ledgerPath);
        var childAllocation = controller.AllocateWork(repository.Path, "CIS-0001",
            WriteWorkInput(repository, "outcome-no-fresh-child-capacity.json", request with
            {
                Tasks = [new(replacementChildren[0].Id, 60, 1)],
                ExpectedRevision = allocatedRoot.Revision,
                DecisionReference = currentAuthority.Request.DecisionReference
            }), actor, "A current child cannot create another accounting owner.");
        Assert.NotEqual(0, childAllocation.ExitCode);
        Assert.Contains(childAllocation.Errors, error => error.Contains("inherits accounting owner", StringComparison.Ordinal));
        Assert.Equal(beforeChildAllocation, File.ReadAllBytes(ledgerPath));
        var timeAmendment = new CisAgentWorkTaskTimeAmendmentRequest(360,
            "fixture:explicit-retained-root-time-amendment", allocatedRoot.Revision);
        var amendedTime = controller.AmendWorkTaskTime(repository.Path, "CIS-0001", first.Id,
            WriteWorkInput(repository, "outcome-retained-root-time.json", timeAmendment), "Maintainer",
            "Apply the fixture's distinct explicit original-authority time decision to the same root.");
        Assert.True(amendedTime.ExitCode == 0, string.Join("; ", amendedTime.Errors));
        var afterRootAllocation = controller.WorkStatus(repository.Path, "CIS-0001", first.Id).Work!;
        Assert.Equal(360_000, afterRootAllocation.Task!.AllocatedMilliseconds);
        Assert.Equal(first.Id, Assert.Single(afterRootAllocation.TaskTimeAmendments).OwnerTaskId);
        var currentAdmission = controller.Admit(new(repository.Path, "native/approved-amendment-preparation", "incremental-unit", 30, currentAssociation));
        Assert.True(currentAdmission.Allowed, string.Join("; ", currentAdmission.Errors));
        using (var preparation = currentAdmission.Scope!)
            Assert.Equal(first.Id, preparation.Reference.OwnerTaskId);
        var afterAmendment = controller.WorkStatus(repository.Path, "CIS-0001", replacementChildren[0].Id).Work!;
        Assert.Equal(beforeAmendment.Change.AllocatedMilliseconds, afterAmendment.Change.AllocatedMilliseconds);
        Assert.Equal(beforeAmendment.Change.AllocatedAttempts, afterAmendment.Change.AllocatedAttempts);
        Assert.True(afterAmendment.Change.ConsumedMilliseconds >= beforeAmendment.Change.ConsumedMilliseconds);
        Assert.True(afterAmendment.Change.UsedAttempts >= beforeAmendment.Change.UsedAttempts);
        Assert.Equal(afterRootAllocation.Task!.AllocatedMilliseconds, afterAmendment.Task!.AllocatedMilliseconds);
        Assert.Equal(afterRootAllocation.Task.AllocatedAttempts, afterAmendment.Task.AllocatedAttempts);
        Assert.Equal(0, afterAmendment.Change.ReservedMilliseconds);
        Assert.Equal(2, JsonNode.Parse(File.ReadAllBytes(ledgerPath))!["changes"]!["CIS-0001"]!["owners"]!.AsObject().Count);
        Assert.Equal(report, File.ReadAllBytes(reportPath));
        Assert.Equal(calls, File.ReadAllLines(callsPath));

        void Start(string task)
        {
            var result = planner.TransitionTask(new(repository.Path, "CIS-0001", task, "InProgress", actor, "Start this in-scope task under its existing outcome."));
            Assert.True(result.ExitCode == 0, string.Join("; ", result.Errors));
        }

        static OutcomeTaskDefinition Definition(string title, string source) => new(title, ["native"],
            "The bounded native case passes and its current result is retained.", "Use the existing native unit fixture.")
        { Paths = ["src/" + source + ".cs", "tests/" + source + "Tests.cs"] };

        IncrementalTestOptions Options(string task, string profile) => new(repository.Path, profile, "unit", 1, 60)
        { Work = new("CIS-0001", task, AuthorityPath: repository.Path, Actor: actor) };

        string WriteProfile(string id, string source)
        {
            var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
            if (dotnet is null || !File.Exists(dotnet))
                dotnet = Path.GetFullPath("../../../dotnet" + (OperatingSystem.IsWindows() ? ".exe" : ""), RuntimeEnvironment.GetRuntimeDirectory());
            var fixture = Path.Combine(AppContext.BaseDirectory, "native-fixture", "Cis.Testing.NativeFixture.dll");
            var profile = new IncrementalTestProfile
            {
                SchemaVersion = 1,
                Id = id,
                SourceFiles = ["src/" + source + ".cs"],
                TestFiles = ["tests/" + source + "Tests.cs"],
                ConfigFiles = ["config.json"],
                ToolFiles = [dotnet, fixture],
                FullTestFilter = "FullyQualifiedName~Fixture." + source + "Tests",
                UnitCommand = [dotnet, fixture, "unit", "{output}", "{sourceFile}", "{testFilter}"],
                UnitReportPath = "unit.trx",
                TimeoutSeconds = 10,
                MaxRunBytes = 8 * 1024 * 1024,
                MaxRetainedBytes = 32 * 1024 * 1024,
                MinFreeBytes = 0
            };
            var relative = id + ".json";
            repository.Write(relative, JsonSerializer.Serialize(profile, JsonOptions));
            return relative;
        }
    }
}
