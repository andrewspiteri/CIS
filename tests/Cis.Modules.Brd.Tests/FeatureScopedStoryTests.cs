using Cis.Abstractions;
using Cis.Host;
using Cis.Modules.Change;
using Cis.Modules.Docs;
using Cis.Modules.Graph;
using Cis.Modules.Plan;
using Cis.Modules.Repository;

namespace Cis.Modules.Brd.Tests;

public sealed partial class FeatureIntakeTests
{
    [Fact]
    public void ScopedStoryAuthorityAllowsIndependentWorkAndFencesTheExactExecutionDependency()
    {
        using var f = new Fixture();
        f.Baseline.Active = false;
        File.WriteAllText(f.Request.SourcePath, """
            # Prepared requirements

            ## Custody decisions

            | ID | Accepted requirement |
            | --- | --- |
            | E01 | Preserve versioned evidence. |
            | E02 | Verify isolated document envelopes. |
            """);
        CreateIntake(f);
        var executor = new PlanningContractCapture();
        var resolver = new CisRepositoryContextResolver();
        var planReader = new PlanningService(new ChangeDossierStore(resolver), null!, null!, resolver, workspaceRegistry: f.Registry);
        var service = new FeatureIntakeService(f.Registry, f.Importer, new DocumentationCatalogMerger(), [f.Baseline],
            storyExecutor: executor, taskContracts: planReader);
        var current = service.Wizard(f.Authority, "referrals");
        var source = current.Plan!.SourcePath;
        var workspace = f.Registry.Resolve(f.Authority).Workspace!;
        var authority = workspace.AuthorityRepository!.Id;
        var repository = workspace.DeliveryRepositories.Single().Id;
        const string control = "docs/cis/approved-control.md";
        var controlPath = Path.Combine(f.Request.RepositoryPath, control);
        WriteControl("Draft");

        var work = new CisFeatureScopeObligation("E01", repository, "review", ["business"], ["CONTROL"], "Evidence custody is enabled.")
        {
            PlanWork = true, EvidenceRepositoryId = authority, Path = source, Heading = "Custody decisions", Row = "E01"
        };
        var independent = work with { Id = "E02", Row = "E02", DependsOn = [], Reason = "The isolated envelope check needs no provider." };
        var dependency = new CisFeatureScopeObligation("CONTROL", repository, "execution", [], [], "The protected path requires qualified custody.")
        {
            Path = control, Heading = "Custody authority", RequireActive = true
        };
        var production = new CisFeatureScopeObligation("PRODUCTION", repository, "activation", [], [], "Production qualification is a later acceptance gate.");
        var request = new CisFeatureScopeRequest("referrals", "Fixture reviewer", current.Revision!, ["Evidence custody"],
            [work, independent, dependency, production]);
        current = service.SaveScope(f.Authority, request);
        Assert.Empty(current.Errors);
        Assert.False(current.BaselineCurrent);
        Assert.False(current.Reviewed);
        var links = service.Navigation(f.Authority).Features.Single().Stories;
        var protectedId = Assert.Single(links, link => link.Title == "E01").Id;
        var independentId = Assert.Single(links, link => link.Title == "E02").Id;

        var proposed = Prepare(protectedId);
        Assert.Equal("Proposed", proposed.PlanState);
        var blockedApproval = Approve(proposed);
        Assert.Contains(blockedApproval.Errors, error => error.Contains("current final feature review", StringComparison.Ordinal));
        Assert.NotEmpty(service.ExecuteStoryTask(f.Authority, "referrals", protectedId, "T1",
            cancellation: TestContext.Current.CancellationToken).Errors);
        Assert.Null(executor.Observed);

        current = service.Wizard(f.Authority, "referrals");
        foreach (var page in current.Pages.Where(page => page.Id is not ("foundation" or "review")))
        {
            current = service.SaveWizard(f.Authority, new("referrals", page.Id, page.Fields.Where(field => field.Required)
                .ToDictionary(field => field.Id, field => "Review the applicable evidence for " + field.Label), "Fixture reviewer", current.Revision!));
            Assert.Empty(current.Errors);
        }
        current = service.SaveWizard(f.Authority, new("referrals", "review", new() { ["summary"] = "The scoped evidence workflows are reviewed." },
            "Fixture reviewer", current.Revision!));
        Assert.Empty(current.Errors);
        Assert.True(current.Reviewed);
        Assert.False(current.BaselineCurrent);

        var approved = Approve(Prepare(protectedId));
        Assert.Empty(approved.Errors);
        Assert.Equal("Approved", approved.PlanState);
        Assert.Contains("CONTROL", Assert.Single(approved.TaskProgress).BlockedReason);
        Assert.False(Assert.Single(approved.TaskProgress).CanExecute);

        var isolatedPlan = Approve(Prepare(independentId));
        Assert.Empty(isolatedPlan.Errors);
        var heldTask = Assert.Single(isolatedPlan.TaskProgress);
        Assert.False(heldTask.CanExecute);
        Assert.Contains("exact owner and allowance", heldTask.BlockedReason, StringComparison.Ordinal);

        // The adopted participant must retain its separate work gate. This double supplies
        // bounded work inspection only while exercising the native scoped story route.
        var allowance = new CisAgentWorkAllowance(60_000, 1_000, 0, 5_000, 2, 1);
        var controlView = new CisAgentWorkView("fixture-authority", "FIXTURE-CHANGE", "FIXTURE-OWNER", "FIXTURE-OWNER",
            "fixture-revision", "fixture-adoption", "fixture-bounded-control", "clear", null,
            "Continue bounded verification.", 1_000, allowance, allowance, "fixture-attempt", 0,
            "fixture:bounded-scope", "Fixture operator", "fixture:local-bound", [], []);
        executor.WorkInspection = new("fixture-authorized", true, true,
            new("fixture-authority", "FIXTURE-CHANGE", "FIXTURE-OWNER", [], []),
            new("fixture-authorized", controlView, [], false), controlView.NextAction, []);

        isolatedPlan = service.Story(f.Authority, "referrals", independentId, false);
        AssertExecutable(isolatedPlan);
        var local = new CisLocalStoryReviewRequest(Path.Combine(f.Root, "retained-candidate"), "sha256:" + new string('1', 64),
            "Fixture local assistant", "fixture-review:local", new string('2', 64));
        string[] localOptions = ["--local-candidate", local.SourcePath, "--candidate-input-digest", local.InputDigest,
            "--implementation-actor", local.ImplementationActor, "--local-review-model", local.Model, "--local-review-model-digest", local.ModelDigest];
        using var app = new CisHostBuilder().AddModule(new RepositoryModule()).AddModule(new WorkspaceModule()).AddModule(new DocsModule())
            .AddModule(new GraphModule()).AddModule(new BrdModule()).AddModule(new StoryPlanningFixtureModule(service)).Build();
        string[] preview = ["brd", "feature", "wizard", "story", "execution-plan", "--workspace", f.Authority,
            "--slug", "referrals", "--story", independentId, "--task", "T1"];
        Assert.Equal(2, app.Invoke([.. preview, .. localOptions.Take(2)]));
        Assert.Equal(2, app.Invoke([.. preview, .. localOptions, "--allow-remote"]));
        Assert.Equal(0, app.Invoke([.. preview, .. localOptions]));
        Assert.Equal(local, executor.SelectedLocalCandidate);
        Assert.Null(executor.Observed);
        var execution = service.ExecuteStoryTask(f.Authority, "referrals", independentId, "T1",
            cancellation: TestContext.Current.CancellationToken, localCandidate: local);
        Assert.Empty(execution.Errors);
        Assert.Null(execution.ExecutionPlan!.Implementation);
        Assert.True(execution.ExecutionPlan.Review!.IsLocal);
        var stale = service.ExecuteStoryTask(f.Authority, "referrals", independentId, "T1", true,
            isolatedPlan.PlanHash, isolatedPlan.Revision, "stale-selection", "Fixture operator",
            cancellation: TestContext.Current.CancellationToken, localCandidate: local);
        Assert.NotEmpty(stale.Errors);
        Assert.Null(executor.Observed);
        var executed = service.ExecuteStoryTask(f.Authority, "referrals", independentId, "T1", true,
            isolatedPlan.PlanHash, isolatedPlan.Revision, execution.ExecutionPlan.Hash, "Fixture operator",
            cancellation: TestContext.Current.CancellationToken, localCandidate: local);
        Assert.Empty(executed.Errors);
        Assert.True(Assert.Single(executed.TaskProgress).Execution!.Applied);
        Assert.Equal(local, executor.Observed!.LocalCandidate);
        Assert.NotNull(executor.Observed.ScopedExecution);
        Assert.Equal(repository, Assert.Single(executor.Observed!.Repositories).Id);
        Assert.DoesNotContain("Custody authority", executor.Observed.Direction, StringComparison.Ordinal);

        WriteControl("Active");
        current = service.Wizard(f.Authority, "referrals");
        var qualified = service.SaveScope(f.Authority, request with { ExpectedRevision = current.Revision! });
        Assert.Empty(qualified.Errors);
        var released = service.Story(f.Authority, "referrals", protectedId, false);
        Assert.Equal(approved.PlanHash, released.PlanHash);
        AssertExecutable(released);
        var protectedSelection = service.ExecuteStoryTask(f.Authority, "referrals", protectedId, "T1",
            cancellation: TestContext.Current.CancellationToken);
        Assert.Empty(protectedSelection.Errors);
        var applied = service.ExecuteStoryTask(f.Authority, "referrals", protectedId, "T1", true,
            released.PlanHash, released.Revision, protectedSelection.ExecutionPlan!.Hash, "Fixture operator",
            cancellation: TestContext.Current.CancellationToken);
        Assert.Empty(applied.Errors);
        Assert.True(Assert.Single(applied.TaskProgress).Execution!.Applied);

        WriteControl("Withdrawn");
        var revoked = service.ExecuteStoryTask(f.Authority, "referrals", protectedId, "T1",
            cancellation: TestContext.Current.CancellationToken);
        Assert.Contains(revoked.Errors, error => error.Contains("CONTROL", StringComparison.Ordinal));
        var stillIndependent = service.Story(f.Authority, "referrals", independentId, false);
        Assert.Equal(executed.PlanHash, stillIndependent.PlanHash);
        Assert.True(Assert.Single(stillIndependent.TaskProgress).Execution!.Applied);
        Assert.False(service.Wizard(f.Authority, "referrals").BaselineCurrent);

        WriteControl("Active", " The replacement control requires verification against its current protocol.");
        current = service.Wizard(f.Authority, "referrals");
        var updated = service.SaveScope(f.Authority, request with { ExpectedRevision = current.Revision! });
        Assert.Empty(updated.Errors);
        var retained = service.Story(f.Authority, "referrals", protectedId, false);
        Assert.Equal(applied.PlanHash, retained.PlanHash);
        var verification = Assert.Single(retained.TaskProgress);
        Assert.True(verification.Execution!.Applied);
        Assert.True(verification.NeedsVerificationRenewal);
        AssertExecutable(retained);

        static void AssertExecutable(CisFeatureStoryResult story)
        {
            var task = Assert.Single(story.TaskProgress);
            Assert.True(task.CanExecute, $"Story {story.StoryId}, plan {story.PlanState}, task {task.Status}: "
                + (task.BlockedReason ?? string.Join("; ", story.Errors)));
        }

        CisFeatureStoryResult Prepare(string storyId)
        {
            var read = service.Story(f.Authority, "referrals", storyId, false);
            Assert.Empty(read.Errors);
            if (read.DeliverySizeState != "current")
            {
                var assessed = service.AssessStory(f.Authority, new("referrals", storyId, read.PlanningBasisHash!, read.PlanningRevision,
                    "Fixture controller", FixtureSize("medium")));
                Assert.Empty(assessed.Errors);
                read = service.Story(f.Authority, "referrals", storyId, false);
            }
            var task = FixtureContract("T1", [1], documentation: true) with { RepositoryIds = [repository] };
            var result = service.PrepareStory(f.Authority, new("referrals", storyId, read.InputHash!, read.Revision!, "Fixture controller", [task]));
            Assert.Empty(result.Errors);
            return result;
        }

        CisFeatureStoryResult Approve(CisFeatureStoryResult plan) => service.UpdateStoryWorkflow(f.Authority, "referrals", plan.StoryId,
            "approve", plan.PlanHash!, plan.Revision!, "Fixture reviewer", "Accepted one bounded task for the scoped requirement.");

        void WriteControl(string status, string adjustment = "") => File.WriteAllText(controlPath,
            $"---\nstatus: {status}\n---\n\n## Custody authority\n\nThe controller authorises protected document handling for the selected scope.{adjustment}\n");
    }
}
