using Cis.Modules.Agent;

namespace Cis.Modules.Agent.Tests;

public sealed class StoryLocalCandidateTests
{
    private const string PreviousBase = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string CandidateBase = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string Original = $$"""{"schemaVersion":1,"baseRevision":"{{PreviousBase}}","productionPaths":["src/Contracts"]}""";
    private const string Rebound = $$"""{"schemaVersion":1,"baseRevision":"{{CandidateBase}}","productionPaths":["src/Contracts"]}""";

    [Fact]
    public void OperatorCoverageCanRebindOnlyAnExistingSelectorToTheVerifiedBase()
    {
        Assert.True(AgentService.IsStoryCoverageBaseRebind(Original, Rebound, CandidateBase));
        Assert.False(AgentService.IsStoryCoverageBaseRebind(null, Rebound, CandidateBase));
        Assert.False(AgentService.IsStoryCoverageBaseRebind(Original, Original, PreviousBase));
        Assert.False(AgentService.IsStoryCoverageBaseRebind(Original, Rebound, PreviousBase));
    }

    [Theory]
    [InlineData("\"schemaVersion\":1", "\"schemaVersion\":2")]
    [InlineData("\"productionPaths\":[\"src/Contracts\"]", "\"productionPaths\":[\"src/Narrower\"]")]
    [InlineData("\"productionPaths\":[\"src/Contracts\"]", "\"productionPaths\":[\"src/Contracts\"],\"additional\":true")]
    [InlineData("\"productionPaths\":[\"src/Contracts\"]", "\"productionPaths\":[\"src/Contracts\"],\"schemaVersion\":1")]
    public void OperatorCoverageCannotModifyOtherSelectorFields(string originalField, string replacementField)
    {
        var proposed = Rebound.Replace(originalField, replacementField, StringComparison.Ordinal);
        Assert.False(AgentService.IsStoryCoverageBaseRebind(Original, proposed, CandidateBase));
    }
}
