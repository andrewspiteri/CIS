using Cis.Abstractions;
using Cis.Modules.Agent;

namespace Cis.Modules.Agent.Tests;

public sealed class StoryDocumentationOutputTests
{
    private const string ReferencePath = "docs/references/subject-contract.md";
    private const string ProfilePath = "docs/references/test-suite-profile.md";
    private static readonly CisWorkspaceRepository Repository = new("fixture", "/fixture", "docs");
    private const string DraftHeader = """
        ---
        title: Subject contract
        type: reference
        status: Draft
        cis:
          stable_id: fixture:reference:subject-contract
        ---

        """;
    private const string ProfileHeader = """
        ---
        title: Test suite profile
        type: test-suite-profile
        status: Active
        ---

        """;
    private const string SuiteTable = "| Suite ID | Layer | Result format | Result path | Command |\n"
        + "| --- | --- | --- | --- | --- |\n"
        + "| existing | unit | junit | .cis/local/testing/results/existing.xml | dotnet test tests/Existing |\n";

    [Fact]
    public void DocumentationOutputNeedsBothExactAuthorizationsAndAnAllowedPath()
    {
        Assert.True(AgentService.StoryDocumentPathAuthorized(Repository, ReferencePath, [ReferencePath], [ReferencePath]));
        Assert.False(AgentService.StoryDocumentPathAuthorized(Repository, ReferencePath, [], [ReferencePath]));
        Assert.False(AgentService.StoryDocumentPathAuthorized(Repository, ReferencePath, [ReferencePath], ["docs/references"]));
        foreach (var path in new[] { "docs/specs/product.md", "docs/changes/CIS-0001/approval.md", "docs/catalog.yml", "docs/references/AGENTS.md/sub.md" })
            Assert.False(AgentService.StoryDocumentPathAuthorized(Repository, path, [path], [path]));
    }

    [Fact]
    public void DraftReferenceCanBeAuthoredWithoutGrantingAuthorityToMetadataOrManagedBlocks()
    {
        var existing = DraftHeader + "Original contract.";
        var proposed = DraftHeader + "Reviewed contract.";
        Assert.True(AgentService.StoryDocumentContentsAuthorized(Repository, ReferencePath, existing, proposed));
        Assert.True(AgentService.StoryDocumentContentsAuthorized(Repository, ReferencePath, null, proposed));
        Assert.False(AgentService.StoryDocumentContentsAuthorized(Repository, ReferencePath, existing, null));
        Assert.False(AgentService.StoryDocumentContentsAuthorized(Repository, ReferencePath, existing, proposed.Replace("Draft", "Active")));
        Assert.False(AgentService.StoryDocumentContentsAuthorized(Repository, ReferencePath, null, proposed.Replace("Draft", "Draft\nstatus: Active")));
        Assert.False(AgentService.StoryDocumentContentsAuthorized(Repository, ReferencePath, null, proposed.Replace("  stable_id:", "  approved_by: Reviewer\n  stable_id:")));
        Assert.False(AgentService.StoryDocumentContentsAuthorized(Repository, ReferencePath, existing, proposed + "\n<!-- cis:review:start -->"));
        Assert.False(AgentService.StoryDocumentContentsAuthorized(Repository, ReferencePath, existing, proposed + "\0"));
    }

    [Fact]
    public void AdoptedTestProfileAllowsAppendingSuitesWithThePublishedContentPreserved()
    {
        const string notes = "\n## Selected scope\n\nThese test suites keep their declared scope.\n";
        const string appended = "| new | unit | junit | .cis/local/testing/results/new.xml | dotnet test tests/New |\n";
        var existing = ProfileHeader + "# Native tests\n\n" + SuiteTable + notes;
        var proposed = ProfileHeader + "# Native tests\n\n" + SuiteTable + appended + notes;
        Assert.True(AgentService.StoryDocumentContentsAuthorized(Repository, ProfilePath, existing, proposed));
        Assert.True(AgentService.StoryDocumentContentsAuthorized(Repository, ProfilePath, existing[..^notes.Length], proposed[..^notes.Length]));
        Assert.Empty(AgentService.StoryAppendedTrxSuites(existing, proposed)!);
        Assert.False(AgentService.StoryDocumentContentsAuthorized(Repository, ProfilePath, null, proposed));
        Assert.False(AgentService.StoryDocumentContentsAuthorized(Repository, ReferencePath, existing, proposed));
        Assert.False(AgentService.StoryDocumentContentsAuthorized(Repository, ProfilePath, existing, proposed.Replace("Active", "Draft")));
        Assert.False(AgentService.StoryDocumentContentsAuthorized(Repository, ProfilePath, existing, proposed.Replace("tests/Existing", "tests/Other")));
        Assert.False(AgentService.StoryDocumentContentsAuthorized(Repository, ProfilePath, existing, proposed + "Other prose."));
        Assert.False(AgentService.StoryDocumentContentsAuthorized(Repository, ProfilePath, existing, existing + appended));
        Assert.False(AgentService.StoryDocumentContentsAuthorized(Repository, ProfilePath, existing,
            existing.Replace("| existing", appended + "| existing")));
    }

    [Fact]
    public void RejectedImplementationOnlySuppliesSourceWithinExplicitApprovedPaths()
    {
        const string contract = "src/Contracts/OnboardingEvidence.cs";
        const string projectProperties = "Directory.Build.props";
        var changed = new[]
        {
            "docs/catalog.yml", "docs/workflows/focused-unit.md", ProfilePath,
            contract, "src/Contracts.Utility/Other.cs", projectProperties, "README.md"
        };
        var approved = new[] { ".", "docs", "src/Contracts", projectProperties };

        Assert.Equal(new[] { contract, projectProperties }, AgentService.RejectedStorySourcePaths(changed, approved, "docs"));
    }

    [Fact]
    public void NativeReviewSelectsAppendedUnitTrxRowsBeforeUnchangedProse()
    {
        const string profile = "| Suite ID | Layer | Result format | Result path | Coverage path |\n"
            + "| --- | --- | --- | --- | --- |\n"
            + "| existing | unit | trx | .cis/local/testing/results/existing.trx | |\n";
        const string result = ".cis/local/testing/results/{run-id}/candidate.trx";
        const string coverage = ".cis/local/testing/results/candidate-coverage.xml";
        const string notes = "\nExisting profile prose.\n";
        var proposed = profile + $"| candidate | unit | trx | {result} | {coverage} |\n"
            + "| unrelated | frontend-component | trx | .cis/local/testing/results/unrelated.trx | |\n"
            + "| unsupported | unit | junit | .cis/local/testing/results/unsupported.xml | |\n"
            + notes;

        var suite = Assert.Single(AgentService.StoryAppendedTrxSuites(profile + notes, proposed)!);
        Assert.Equal("candidate", suite.Key);
        Assert.Equal(new AgentService.StorySuiteReports(result, coverage), suite.Value);
        Assert.Null(AgentService.StoryAppendedTrxSuites(profile + notes, proposed.Replace("existing.trx", "changed.trx")));
    }

    [Theory]
    [InlineData("EXISTING", "junit", ".cis/local/testing/results/duplicate.xml")]
    [InlineData("CANDIDATE", "junit", ".cis/local/testing/results/duplicate.xml")]
    [InlineData("CANDIDATE", "trx", ".cis/local/testing/results/duplicate.trx")]
    [InlineData("invalid id", "junit", ".cis/local/testing/results/invalid.xml")]
    [InlineData("outside", "trx", ".cis/local/other/outside.trx")]
    [InlineData("invalid-result", "trx", ".cis/local/testing/results/invalid.xml")]
    public void InvalidSuiteRegistrationCannotBecomeAnEmptyNativeProofSelection(string id, string format, string path)
    {
        var existing = ProfileHeader + SuiteTable;
        var proposed = existing + "| candidate | unit | trx | .cis/local/testing/results/candidate.trx | dotnet test |\n"
            + $"| {id} | unit | {format} | {path} | dotnet test |\n";

        Assert.False(AgentService.StoryDocumentContentsAuthorized(Repository, ProfilePath, existing, proposed));
        Assert.Null(AgentService.StoryAppendedTrxSuites(existing, proposed));
    }

    [Fact]
    public void NativeReviewCanVerifyAnExactDeclaredSuiteInAnUnchangedActiveProfile()
    {
        const string suiteId = "custody-unit";
        const string report = ".cis/local/testing/results/{run-id}/{attempt}/custody.trx";
        var obligation = new CisTaskVerificationObligation("custody", ["Verify the existing custody cases."],
            "Renew native verification.", "native", [$"Native unit suite: {suiteId}"]) { SharedGateIds = ["unit"] };
        var profile = ProfileHeader + "| Suite ID | Layer | Result format | Result path |\n"
            + "| --- | --- | --- | --- |\n"
            + $"| {suiteId} | unit | trx | {report} |\n"
            + "| unrelated | unit | trx | .cis/local/testing/results/unrelated.trx |\n";

        Assert.Equal(suiteId, AgentService.DeclaredStoryNativeUnitSuite([obligation]));
        Assert.Null(AgentService.DeclaredStoryNativeUnitSuite([obligation with { EvidenceRoute = "review" }]));
        Assert.Null(AgentService.DeclaredStoryNativeUnitSuite([obligation with { EvidenceExpectations = [$"native unit suite: {suiteId}"] }]));
        Assert.Throws<InvalidDataException>(() => AgentService.DeclaredStoryNativeUnitSuite(
            [obligation with { EvidenceExpectations = ["Native unit suite: ../other"] }]));

        var suite = Assert.Single(AgentService.StoryExistingTrxSuite(profile, profile, suiteId));
        Assert.Equal(suiteId, suite.Key);
        Assert.Equal(new AgentService.StorySuiteReports(report, null), suite.Value);
        Assert.Empty(AgentService.StoryExistingTrxSuite(profile, profile + "An edit.", suiteId));
        Assert.Empty(AgentService.StoryExistingTrxSuite(profile, profile, "Custody-Unit"));
        var draft = profile.Replace("status: Active", "status: Draft", StringComparison.Ordinal);
        Assert.Empty(AgentService.StoryExistingTrxSuite(draft, draft, suiteId));
        var duplicate = profile + $"| Custody-Unit | unit | trx | {report} |\n";
        Assert.Empty(AgentService.StoryExistingTrxSuite(duplicate, duplicate, suiteId));
    }
}
