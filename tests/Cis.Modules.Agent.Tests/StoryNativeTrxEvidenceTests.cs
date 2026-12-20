using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Cis.Abstractions;
using Cis.Modules.Agent;

namespace Cis.Modules.Agent.Tests;

public sealed class StoryNativeTrxEvidenceTests
{
    [Fact]
    public void NativeProjectionExpandsCaseIdsAndKeepsOnlyVerifiedCaseFields()
    {
        const string name = "TC-A-001 tc-a-002 TC-A-001";
        const string diagnostic = "fixture process output should stay in the checkout";
        var result = Result(name);
        result.Add(new XElement("Output", new XElement("StdOut", diagnostic)));
        var report = Report(result);
        var projection = Assert.IsType<AgentService.StoryTrxCaseProjection>(AgentService.ProjectStoryTrxCases(report,
            [Passed("TC-A-002", name) with { Failure = diagnostic, Source = "fixture/local-only.cs" }, Passed("TC-A-001", name)]));

        Assert.Equal(["TC-A-001", "TC-A-002"], projection.Cases.Select(test => test.Id));
        Assert.All(projection.Cases, test => Assert.Equal("passed", test.Status));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(report))), projection.ReportSha256);
        var retained = JsonSerializer.Serialize(projection);
        Assert.DoesNotContain(diagnostic, retained);
        Assert.DoesNotContain("fixture/local-only.cs", retained);
    }

    [Theory]
    [InlineData("TC-A-002", "Passed", false)]
    [InlineData("TC-A-001", "Failed", false)]
    [InlineData("TC-A-001", "Passed", true)]
    public void NativeProjectionRejectsMismatchedFailedOrExtraResults(string id, string outcome, bool extraResult)
    {
        var results = new List<XElement> { Result(id, outcome) };
        if (extraResult) results.Add(Result(id, outcome));
        Assert.Null(AgentService.ProjectStoryTrxCases(Report(results.ToArray()), [Passed("TC-A-001", "TC-A-001")]));
    }

    [Fact]
    public void NativeProjectionRejectsMissingResultsAndCredentialsInDecodedCaseNames()
    {
        Assert.Null(AgentService.ProjectStoryTrxCases(Report(Result("TC-A-001")),
            [Passed("TC-A-001", "TC-A-001"), Passed("TC-A-002", "TC-A-002")]));

        const string name = "TC-A-001 password=\"synthetic-fixture\"";
        Assert.Null(AgentService.ProjectStoryTrxCases(Report(Result(name)), [Passed("TC-A-001", name)]));
    }

    [Fact]
    public void NativeProjectionAdmitsMoreThanOneHundredCasesWithinTheAggregateNameBudget()
    {
        var ids = Enumerable.Range(1, 101).Select(index => $"TC-A-{index:D3}").ToArray();
        var cases = ids.Select(id => Passed(id, id)).ToArray();
        var report = Report(ids.Select(id => Result(id)).ToArray());
        Assert.Equal(cases.Length, AgentService.ProjectStoryTrxCases(report, cases)?.Cases.Count);

        var overBudget = cases.Select(test => test with { Name = test.Name + " " + new string('a', 160) }).ToArray();
        var largerReport = Report(overBudget.Select(test => Result(test.Name)).ToArray());
        Assert.Null(AgentService.ProjectStoryTrxCases(largerReport, overBudget));
    }

    private static TestCaseExecution Passed(string id, string name) => new(id, name, "passed", 0, null, null);

    private static XElement Result(string name, string outcome = "Passed")
        => new("UnitTestResult", new XAttribute("testName", name), new XAttribute("outcome", outcome));

    private static string Report(params XElement[] results)
        => new XElement("TestRun", new XElement("Results", results)).ToString(SaveOptions.DisableFormatting);
}
