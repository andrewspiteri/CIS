using System.Text.Json.Nodes;
using Cis.Abstractions;
using Cis.Modules.Change;
using Cis.Modules.Plan;
using Cis.Modules.Repository;

namespace Cis.Modules.Brd.Tests;

public sealed partial class FeatureIntakeTests
{
    [Fact]
    public void ChangedTechnicalAnswerHoldsContractsStoryAndPreservesIndependentBusinessApproval()
    {
        using var f = new Fixture();
        f.Baseline.Active = false;
        File.WriteAllText(f.Request.SourcePath, """
            # Prepared requirements

            ## Evidence decisions

            | ID | Accepted requirement |
            | --- | --- |
            | E01 | Validate the versioned export contract. |
            | E02 | Record independent reviewer references. |
            """);
        CreateIntake(f);
        var resolver = new CisRepositoryContextResolver();
        var planReader = new PlanningService(new ChangeDossierStore(resolver), null!, null!, resolver, workspaceRegistry: f.Registry);
        var service = new FeatureIntakeService(f.Registry, f.Importer, new DocumentationCatalogMerger(), [f.Baseline], taskContracts: planReader);
        var workspace = f.Registry.Resolve(f.Authority).Workspace!;
        var repository = workspace.DeliveryRepositories.Single().Id;
        var current = service.Wizard(f.Authority, "referrals");
        var contract = new CisFeatureScopeObligation("E01", repository, "review", ["contracts"], [], "Export validation consumes the reviewed integration contract.")
        {
            PlanWork = true, EvidenceRepositoryId = workspace.AuthorityRepository!.Id, Path = current.Plan!.SourcePath,
            Heading = "Evidence decisions", Row = "E01"
        };
        var independent = contract with
        {
            Id = "E02", Pages = ["business"], Row = "E02", Reason = "Reviewer references use the independent business direction."
        };
        const string reviewer = "Reviewer";
        const string reason = "Accepted one bounded task for the scoped requirement.";
        var scoped = service.SaveScope(f.Authority, new("referrals", reviewer, current.Revision!, ["Evidence workflow"], [contract, independent]));
        Assert.Empty(scoped.Errors);
        var reviewed = CompleteWizard(f);
        Assert.False(reviewed.BaselineCurrent);

        var stories = service.Navigation(f.Authority).Features.Single().Stories;
        var contractPlan = PrepareAndApprove(Assert.Single(stories, story => story.Title == "E01").Id);
        var businessPlan = PrepareAndApprove(Assert.Single(stories, story => story.Title == "E02").Id);

        // Simulate a final record with an earlier per-requirement hash and a current page basis.
        var path = Path.Combine(f.Authority, reviewed.Plan!.RequestPath);
        var content = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);
        const string marker = "<!-- cis:feature-review-data\n";
        var start = content.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        var end = content.IndexOf("\n-->", start, StringComparison.Ordinal);
        var reviewJson = content[start..end];
        var metadata = JsonNode.Parse(reviewJson)!;
        var originalHash = metadata["pages"]!["review"]!["scopedStoryReviews"]!["E01"]!.GetValue<string>();
        var hashIndex = reviewJson.IndexOf(originalHash, StringComparison.Ordinal);
        Assert.True(hashIndex >= 0);
        Assert.Equal(hashIndex, reviewJson.LastIndexOf(originalHash, StringComparison.Ordinal));
        var hashStart = start + hashIndex;
        File.WriteAllText(path, content[..hashStart] + new string('0', originalHash.Length) + content[(hashStart + originalHash.Length)..]);

        var stale = service.Wizard(f.Authority, "referrals");
        Assert.Empty(stale.Errors);
        Assert.False(stale.Reviewed);
        Assert.All(stale.Pages.Where(page => page.Id != "review"), page => Assert.True(page.Complete));
        var final = stale.Pages.Single(page => page.Id == "review");
        Assert.Contains(final.Attention, message => message.Contains("scoped basis for E01", StringComparison.Ordinal));
        Assert.Equal("Needs review", service.Story(f.Authority, "referrals", contractPlan.StoryId, false).PlanState);
        Assert.Equal(businessPlan.PlanHash, service.Story(f.Authority, "referrals", businessPlan.StoryId, false).PlanHash);
        var renewed = service.SaveWizard(f.Authority, new("referrals", "review",
            new() { ["summary"] = final.Fields.Single(field => field.Id == "summary").Answer! }, reviewer, stale.Revision!));
        Assert.Empty(renewed.Errors);
        Assert.True(renewed.Applied);
        Assert.True(renewed.Reviewed);
        Assert.Equal(contractPlan.PlanHash, service.Story(f.Authority, "referrals", contractPlan.StoryId, false).PlanHash);

        current = service.Wizard(f.Authority, "referrals");
        var changed = service.SaveWizard(f.Authority, new("referrals", "technical",
            new() { ["technical-security"] = "Require an isolated identity for all versioned exports." }, reviewer, current.Revision!));
        Assert.Empty(changed.Errors);
        Assert.True(changed.Pages.Single(page => page.Id == "technical").Complete);
        Assert.False(changed.Pages.Single(page => page.Id == "contracts").Complete);
        Assert.True(changed.Pages.Single(page => page.Id == "business").Complete);
        Assert.False(changed.Reviewed);

        var held = service.Story(f.Authority, "referrals", contractPlan.StoryId, false);
        Assert.Empty(held.Errors);
        Assert.Equal("Needs review", held.PlanState);
        Assert.Equal(reviewer, held.ApprovedBy);
        Assert.Equal(contractPlan.Revision, held.Revision);
        Assert.Contains(held.Warnings, warning => warning.Contains("current final feature review", StringComparison.Ordinal));
        var task = Assert.Single(held.TaskProgress);
        Assert.False(task.CanStart);
        Assert.False(task.CanExecute);
        Assert.False(task.CanComplete);

        var retained = service.Story(f.Authority, "referrals", businessPlan.StoryId, false);
        Assert.Empty(retained.Errors);
        Assert.Equal("Approved", retained.PlanState);
        Assert.Equal(reviewer, retained.ApprovedBy);
        Assert.Equal(businessPlan.PlanHash, retained.PlanHash);
        Assert.Equal(businessPlan.Revision, retained.Revision);
        var confirmed = Approve(retained);
        Assert.Empty(confirmed.Errors);
        Assert.False(confirmed.Applied);

        CisFeatureStoryResult PrepareAndApprove(string storyId)
        {
            var read = service.Story(f.Authority, "referrals", storyId, false);
            Assert.Empty(read.Errors);
            var assessed = service.AssessStory(f.Authority, new("referrals", storyId, read.PlanningBasisHash!, read.PlanningRevision,
                "Fixture controller", FixtureSize("medium")));
            Assert.Empty(assessed.Errors);
            read = service.Story(f.Authority, "referrals", storyId, false);
            var task = FixtureContract("T1", [1], documentation: true) with { RepositoryIds = [repository] };
            var proposed = service.PrepareStory(f.Authority, new("referrals", storyId, read.InputHash!, read.Revision!, "Fixture controller", [task]));
            Assert.Empty(proposed.Errors);
            var approved = Approve(proposed);
            Assert.Empty(approved.Errors);
            Assert.Equal("Approved", approved.PlanState);
            return approved;
        }

        CisFeatureStoryResult Approve(CisFeatureStoryResult plan) => service.UpdateStoryWorkflow(f.Authority, "referrals", plan.StoryId,
            "approve", plan.PlanHash!, plan.Revision!, reviewer, reason);
    }
}
