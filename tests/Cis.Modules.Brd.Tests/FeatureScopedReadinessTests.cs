using System.Text.Json;
using Cis.Abstractions;

namespace Cis.Modules.Brd.Tests;

public sealed partial class FeatureIntakeTests
{
    private const string ScopeReviewer = "Scope reviewer";
    private const string ScopeEvidencePath = "docs/cis/specs/technical-intent-spec.md";
    private const string NativeScopeEvidencePath = "docs/cis/specs/owner-evidence.md";
    private const string ScopeEvidenceText = """
        ---
        title: Platform controls
        status: Active
        cis:
          stable_id: fixture:spec:platform-controls
        ---

        # Platform controls

        ## Access controls

        | ID | Rule |
        | --- | --- |
        | ACCESS-01 | Verified operators may read the submitted record. |
        | ACCESS-02 | Reports are produced daily. |

        ## Reporting

        Publish the summaries on the agreed schedule.
        """;

    [Fact]
    public void ScopedDefinitionReviewPreservesSixPageRecordsAndLeavesProductInactive()
    {
        using var f = new Fixture();
        var savedPages = PrepareScopedWizard(f);
        var requestPath = Path.Combine(f.Authority, savedPages.Plan!.RequestPath);
        var originalPages = ReadScopeTestReview(requestPath).GetProperty("pages");
        Assert.Equal(6, originalPages.EnumerateObject().Count());
        Assert.Single(originalPages.GetProperty("business").GetProperty("history").EnumerateArray());
        var product = f.Snapshot();
        Assert.NotEmpty(SaveScopedConclusion(f, savedPages).Errors);
        var proposal = ScopeRequest(savedPages, AccessObligation(savedPages));
        var preview = f.Service.SaveScope(f.Authority, proposal, preview: true);
        Assert.Empty(preview.Errors);
        Assert.True(preview.ScopeReadiness!.ReviewReady);
        Assert.False(preview.Reviewed);
        Assert.Equal(product, f.Snapshot());

        var recorded = f.Service.SaveScope(f.Authority, proposal);
        Assert.Empty(recorded.Errors);
        Assert.All(recorded.Pages.Where(page => page.Id != "review"), page => Assert.True(page.Complete));
        Assert.True(recorded.ScopeReadiness!.ReviewReady);
        Assert.False(recorded.ScopeReadiness.PlanningReady);
        Assert.False(recorded.Reviewed);
        Assert.False(recorded.BaselineCurrent);
        Assert.Equal(originalPages.GetRawText(), ReadScopeTestReview(requestPath).GetProperty("pages").GetRawText());

        var final = SaveScopedConclusion(f, recorded);
        Assert.Empty(final.Errors);
        Assert.True(final.Reviewed);
        Assert.True(final.ScopeReadiness!.PlanningReady);
        Assert.False(final.BaselineCurrent);
        var finalPages = ReadScopeTestReview(requestPath).GetProperty("pages");
        foreach (var original in originalPages.EnumerateObject())
            Assert.Equal(original.Value.GetRawText(), finalPages.GetProperty(original.Name).GetRawText());
        Assert.Equal(ScopeReviewer, finalPages.GetProperty("review").GetProperty("actor").GetString());
        Assert.Equal(product.Where(entry => !entry.StartsWith(savedPages.Plan.RequestPath.Replace('/', Path.DirectorySeparatorChar) + ":", StringComparison.Ordinal)),
            f.Snapshot().Where(entry => !entry.StartsWith(savedPages.Plan.RequestPath.Replace('/', Path.DirectorySeparatorChar) + ":", StringComparison.Ordinal)));
    }

    [Fact]
    public void ScopedCurrencyIgnoresUnconsumedRowsButProtectsRawWritesAndAffectedPages()
    {
        using var f = new Fixture();
        var savedPages = PrepareScopedWizard(f);
        var scope = f.Service.SaveScope(f.Authority, ScopeRequest(savedPages, AccessObligation(savedPages)));
        var final = SaveScopedConclusion(f, scope);
        Assert.Empty(final.Errors);
        var requestPath = Path.Combine(f.Authority, final.Plan!.RequestPath);
        var priorBytes = File.ReadAllBytes(requestPath);
        var evidencePath = Path.Combine(f.Authority, ScopeEvidencePath);
        var unrelated = ScopeEvidenceText.Replace("Reports are produced daily.", "Reports are produced weekly.", StringComparison.Ordinal);
        File.WriteAllText(evidencePath, unrelated);
        var compatible = f.Service.Wizard(f.Authority, "referrals");
        Assert.True(compatible.Reviewed);
        Assert.True(compatible.ScopeReadiness!.ReviewReady);
        Assert.NotEqual(final.Revision, compatible.Revision);
        var staleSave = SaveScopedConclusion(f, final);
        Assert.Contains(staleSave.Errors, error => error.Contains("Refresh", StringComparison.Ordinal));
        Assert.Equal(priorBytes, File.ReadAllBytes(requestPath));

        File.WriteAllText(evidencePath, unrelated.Replace("Verified operators may read the submitted record.",
            "Only designated reviewers may read the submitted record.", StringComparison.Ordinal));
        var changed = f.Service.Wizard(f.Authority, "referrals");
        Assert.False(changed.Reviewed);
        Assert.False(changed.ScopeReadiness!.ReviewReady);
        var technical = changed.Pages.Single(page => page.Id == "technical");
        Assert.False(technical.Complete);
        Assert.Contains(technical.Attention, item => item.Contains("ACCESS-01", StringComparison.Ordinal));
        Assert.All(changed.Pages.Where(page => page.Id is not ("technical" or "review")), page => Assert.True(page.Complete));
        var finding = Assert.Single(changed.ScopeReadiness.Findings);
        Assert.Equal("ACCESS-01", finding.Id);
        Assert.Equal(ScopeAuthorityId(changed), finding.Owner);
        Assert.Equal("review", finding.Stage);
        Assert.Contains("# Access controls / row ACCESS-01", finding.Evidence, StringComparison.Ordinal);
        Assert.Equal(priorBytes, File.ReadAllBytes(requestPath));
    }

    [Theory]
    [InlineData("approved_content_hash")]
    [InlineData("approved_by")]
    [InlineData("approved_at")]
    [InlineData("approval_reason")]
    public void ScopedNativeBrdEvidenceRequiresCurrentOwnerApproval(string missingField)
    {
        using var f = new Fixture();
        var savedPages = PrepareScopedWizard(f);
        var path = Path.Combine(f.Authority, NativeScopeEvidencePath);
        var evidence = ApproveScopeOwnerBrd(ScopeEvidenceText, "Owner reviewer");
        File.WriteAllText(path, evidence);
        var scope = f.Service.SaveScope(f.Authority, ScopeRequest(savedPages, AccessObligation(savedPages) with { Path = NativeScopeEvidencePath }));
        var final = SaveScopedConclusion(f, scope);
        Assert.Empty(final.Errors);
        Assert.True(final.Reviewed);
        var requestPath = Path.Combine(f.Authority, final.Plan!.RequestPath);
        var priorBytes = File.ReadAllBytes(requestPath);

        File.WriteAllText(path, CisFrontMatter.Set(evidence, missingField, "null", nested: true));
        var invalid = f.Service.Wizard(f.Authority, "referrals");
        Assert.False(invalid.Reviewed);
        Assert.False(invalid.ScopeReadiness!.ReviewReady);
        Assert.False(invalid.ScopeReadiness.ExecutionReady);
        var finding = Assert.Single(invalid.ScopeReadiness.Findings);
        Assert.Equal("ACCESS-01", finding.Id);
        Assert.Contains("native owner evidence", finding.Message, StringComparison.Ordinal);
        Assert.NotEmpty(SaveScopedConclusion(f, invalid).Errors);
        Assert.Equal(priorBytes, File.ReadAllBytes(requestPath));
    }

    [Fact]
    public void ScopedNativeBrdEvidenceCarriesForwardOnlyThroughValidUnrelatedReapproval()
    {
        using var f = new Fixture();
        var savedPages = PrepareScopedWizard(f);
        var path = Path.Combine(f.Authority, NativeScopeEvidencePath);
        var evidence = ApproveScopeOwnerBrd(ScopeEvidenceText, "Owner reviewer");
        File.WriteAllText(path, evidence);
        var scope = f.Service.SaveScope(f.Authority, ScopeRequest(savedPages, AccessObligation(savedPages) with { Path = NativeScopeEvidencePath }));
        var final = SaveScopedConclusion(f, scope);
        Assert.Empty(final.Errors);
        Assert.True(final.Reviewed);

        var unrelated = evidence.Replace("Reports are produced daily.", "Reports are produced weekly.", StringComparison.Ordinal);
        File.WriteAllText(path, unrelated);
        Assert.False(f.Service.Wizard(f.Authority, "referrals").ScopeReadiness!.ReviewReady);

        File.WriteAllText(path, ApproveScopeOwnerBrd(unrelated, "Renewing owner reviewer"));
        var compatible = f.Service.Wizard(f.Authority, "referrals");
        Assert.True(compatible.Reviewed);
        Assert.True(compatible.ScopeReadiness!.ExecutionReady);
        Assert.NotEqual(final.Revision, compatible.Revision);
        Assert.NotEmpty(SaveScopedConclusion(f, final).Errors);

        File.WriteAllText(path, ScopeEvidenceText);
        var replacedApproval = f.Service.Wizard(f.Authority, "referrals");
        Assert.False(replacedApproval.Reviewed);
        Assert.False(replacedApproval.ScopeReadiness!.ReviewReady);
    }

    [Theory]
    [InlineData("duplicate heading", "The required heading is missing or ambiguous.")]
    [InlineData("missing heading", "The required heading is missing or ambiguous.")]
    [InlineData("duplicate row", "The required table row is missing or ambiguous.")]
    [InlineData("missing row", "The required table row is missing or ambiguous.")]
    public void ScopedEvidenceRequiresAnExactUniqueLocator(string change, string expectedFinding)
    {
        using var f = new Fixture();
        var savedPages = PrepareScopedWizard(f);
        var scope = f.Service.SaveScope(f.Authority, ScopeRequest(savedPages, AccessObligation(savedPages)));
        Assert.Empty(scope.Errors);
        Assert.True(scope.ScopeReadiness!.ReviewReady);
        File.WriteAllText(Path.Combine(f.Authority, ScopeEvidencePath), change switch
        {
            "duplicate heading" => ScopeEvidenceText + "\n\n## Access controls\n\nAnother access section.\n",
            "missing heading" => ScopeEvidenceText.Replace("## Access controls", "## Revised access controls", StringComparison.Ordinal),
            "duplicate row" => ScopeEvidenceText.Replace("ACCESS-02 |", "ACCESS-01 |", StringComparison.Ordinal),
            _ => ScopeEvidenceText.Replace("ACCESS-01 |", "ACCESS-03 |", StringComparison.Ordinal)
        });
        var status = f.Service.Wizard(f.Authority, "referrals");
        Assert.False(status.ScopeReadiness!.ReviewReady);
        Assert.Equal(expectedFinding, Assert.Single(status.ScopeReadiness.Findings).Message);
        Assert.NotEmpty(SaveScopedConclusion(f, status).Errors);
    }

    [Fact]
    public void ScopedStageGatesFollowTransitiveRequirementsAndDeferredCapabilityExpansion()
    {
        using var f = new Fixture();
        var savedPages = PrepareScopedWizard(f);
        var owner = ScopeAuthorityId(savedPages);
        var access = AccessObligation(savedPages);
        var route = new CisFeatureScopeObligation("PLAN-01", owner, "planning", [], ["API-01"], "Use the approved delivery direction.")
            { Path = ScopeEvidencePath, Heading = "Reporting" };
        var api = new CisFeatureScopeObligation("API-01", owner, "planning", [], ["STORE-01"], "Consume the selected storage contract.")
            { Path = ScopeEvidencePath, Heading = "Reporting" };
        var store = new CisFeatureScopeObligation("STORE-01", owner, "planning", [], [], "Verify the storage contract for task planning.")
            { ActivationTrigger = "Select storage for the approved reporting route." };
        var provider = new CisFeatureScopeObligation("PROVIDER-01", owner, "activation", [], [], "Production use needs provider qualification.")
            { ActivationTrigger = "Enable the external reporting route." };
        var first = f.Service.SaveScope(f.Authority, ScopeRequest(savedPages, access, route, api, store, provider));
        Assert.Empty(first.Errors);
        var reviewed = SaveScopedConclusion(f, first);
        Assert.Empty(reviewed.Errors);
        Assert.True(reviewed.Reviewed);
        Assert.True(reviewed.ScopeReadiness!.ReviewReady);
        Assert.False(reviewed.ScopeReadiness.PlanningReady);
        var missing = Assert.Single(reviewed.ScopeReadiness.Findings);
        Assert.Equal("STORE-01", missing.Id);
        Assert.Equal("planning", missing.Stage);
        Assert.Equal(owner, missing.Owner);
        Assert.Contains("selected requirement depends on this deferred capability", missing.Message, StringComparison.Ordinal);

        var supplied = store with { ActivationTrigger = null, Path = ScopeEvidencePath, Heading = "Reporting" };
        var expanded = f.Service.SaveScope(f.Authority, ScopeRequest(reviewed, access, route, api, supplied,
            provider with { ActivationTrigger = null }) with { Capabilities = ["Record intake", "External reporting"] });
        Assert.Empty(expanded.Errors);
        Assert.False(expanded.Reviewed);
        Assert.All(expanded.Pages.Where(page => page.Id != "review"), page => Assert.True(page.Complete));
        Assert.False(expanded.ScopeReadiness!.PlanningReady);
        var reapproved = SaveScopedConclusion(f, expanded);
        Assert.Empty(reapproved.Errors);
        Assert.True(reapproved.Reviewed);
        Assert.True(reapproved.ScopeReadiness!.PlanningReady);
        Assert.True(reapproved.ScopeReadiness.ExecutionReady);
        Assert.False(reapproved.ScopeReadiness.ActivationReady);
        var qualification = Assert.Single(reapproved.ScopeReadiness.Findings);
        Assert.Equal("PROVIDER-01", qualification.Id);
        Assert.Equal("activation", qualification.Stage);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ScopedReadinessRequiresCurrentAuthorityEvenWhenEvidenceMeaningIsUnchanged(bool withdrawScope)
    {
        using var f = new Fixture();
        var savedPages = PrepareScopedWizard(f);
        var initial = f.Service.SaveScope(f.Authority, ScopeRequest(savedPages, AccessObligation(savedPages)));
        Assert.Empty(initial.Errors);
        var final = SaveScopedConclusion(f, initial);
        Assert.Empty(final.Errors);
        Assert.True(final.Reviewed);
        var requestPath = Path.Combine(f.Authority, final.Plan!.RequestPath);
        var recordedPages = ReadScopeTestReview(requestPath).GetProperty("pages").GetRawText();

        if (withdrawScope)
        {
            var withdrawal = f.Service.SaveScope(f.Authority, new("referrals", ScopeReviewer, final.Revision!, null, null)
                { Withdraw = true, Reason = "The accountable owner withdrew this scope." });
            Assert.Empty(withdrawal.Errors);
            Assert.Single(ReadScopeTestReview(requestPath).GetProperty("scope").GetProperty("history").EnumerateArray());
        }
        else
        {
            File.WriteAllText(Path.Combine(f.Authority, ScopeEvidencePath),
                ScopeEvidenceText.Replace("status: Active", "status: Revoked", StringComparison.Ordinal));
        }
        var status = f.Service.Wizard(f.Authority, "referrals");
        Assert.False(status.Reviewed);
        Assert.False(status.ScopeReadiness!.ReviewReady);
        Assert.False(status.ScopeReadiness.ExecutionReady);
        var finding = Assert.Single(status.ScopeReadiness.Findings);
        Assert.Equal(withdrawScope ? "scope-authority" : "ACCESS-01", finding.Id);
        Assert.Contains(withdrawScope ? "withdrawn" : "Revoked", finding.Message, StringComparison.Ordinal);
        Assert.NotEmpty(SaveScopedConclusion(f, status).Errors);
        Assert.Equal(recordedPages, ReadScopeTestReview(requestPath).GetProperty("pages").GetRawText());
    }

    private static CisFeatureWizardResult PrepareScopedWizard(Fixture f)
    {
        CreateIntake(f);
        f.Baseline.Active = false;
        File.WriteAllText(Path.Combine(f.Authority, ScopeEvidencePath), ScopeEvidenceText);
        var status = f.Service.Wizard(f.Authority, "referrals");
        foreach (var page in status.Pages.Where(page => page.Id is not ("foundation" or "review")))
        {
            status = f.Service.SaveWizard(f.Authority, new("referrals", page.Id,
                page.Fields.ToDictionary(field => field.Id, field => "Review input for " + field.Label), ScopeReviewer, status.Revision!));
            Assert.Empty(status.Errors);
            if (page.Id != "business") continue;
            status = f.Service.SaveWizard(f.Authority, new("referrals", page.Id, new() { ["summary"] = "Record verified custody." },
                ScopeReviewer, status.Revision!));
            Assert.Empty(status.Errors);
        }
        Assert.All(status.Pages.Where(page => page.Id != "review"), page => Assert.True(page.Complete));
        return status;
    }

    private static string ApproveScopeOwnerBrd(string content, string reviewer)
    {
        content = CisFrontMatter.Set(content, "brd_schema", "1", nested: true);
        content = CisFrontMatter.Set(content, "approved_by", JsonSerializer.Serialize(reviewer), nested: true);
        content = CisFrontMatter.Set(content, "approved_at", "\"2025-01-01T10:00:00+00:00\"", nested: true);
        content = CisFrontMatter.Set(content, "approval_reason", "\"Review the owner requirements.\"", nested: true);
        content = CisFrontMatter.Set(content, "approved_content_hash", "null", nested: true);
        return CisFrontMatter.Set(content, "approved_content_hash", JsonSerializer.Serialize(BrdDocumentDigest.Compute(content)), nested: true);
    }

    private static string ScopeAuthorityId(CisFeatureWizardResult status)
        => Assert.Single(status.Repositories, repo => repo.Role == "authority").Id;

    private static CisFeatureScopeObligation AccessObligation(CisFeatureWizardResult status)
        => new("ACCESS-01", ScopeAuthorityId(status), "review", ["technical"], [], "Establish the current access rule.")
            { Path = ScopeEvidencePath, Heading = "Access controls", Row = "ACCESS-01", RequireActive = true };

    private static CisFeatureScopeRequest ScopeRequest(CisFeatureWizardResult status, params CisFeatureScopeObligation[] obligations)
        => new("referrals", ScopeReviewer, status.Revision!, ["Record intake"], obligations);

    private static CisFeatureWizardResult SaveScopedConclusion(Fixture f, CisFeatureWizardResult status)
        => f.Service.SaveWizard(f.Authority, new("referrals", "review", new() { ["summary"] = "Reviewed the bounded feature scope." },
            ScopeReviewer, status.Revision!));

    private static JsonElement ReadScopeTestReview(string path)
    {
        const string marker = "<!-- cis:feature-review-data\n";
        var content = File.ReadAllText(path);
        var start = content.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        var end = content.IndexOf("-->", start, StringComparison.Ordinal);
        using var json = JsonDocument.Parse(content[start..end]);
        return json.RootElement.Clone();
    }
}
