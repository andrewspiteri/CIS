using Cis.Modules.Host;

namespace Cis.Host.Tests;

public sealed class HostEnvironmentTests
{
    [Fact]
    public void MissingEmptyAndDeniedHaveDifferentStatesWithoutLeakingPaths()
    {
        Assert.Equal("absent", HostEnvironment.Inspect("user", () => null, true).State);
        Assert.Equal("empty", HostEnvironment.Inspect("machine", () => "", true).State);
        var denied = HostEnvironment.Inspect("user", () => throw new UnauthorizedAccessException("private marker"), true);
        Assert.Equal("unavailable", denied.State);
        Assert.Null(denied.Length);
        Assert.DoesNotContain("private marker", denied.ToString());
        var summary = HostEnvironment.Inspect("process", () => "private marker;PRIVATE MARKER;;a/.dotnet/tools;b/.dotnet/tools", true);
        Assert.DoesNotContain("private marker", summary.ToString());
        Assert.Equal(5, summary.Entries);
        Assert.Equal(1, summary.Duplicates);
        Assert.Equal(2, summary.ToolDirectories);
        Assert.Equal(0, HostEnvironment.Inspect("process", () => "A:a", false).Duplicates);
        Assert.Equal("exceeds-limit-for-cmd", HostEnvironment.Inspect("process", () => new string('x', 8192), true).State);
        Assert.Equal("exceeds-windows-limit", HostEnvironment.Inspect("process", () => new string('x', 32767), true).State);
    }

    [Theory]
    [InlineData(4096, 4094, "review")]
    [InlineData(4096, 4095, "exceeds-limit-for-cmd")]
    [InlineData(16383, 16383, "exceeds-windows-limit")]
    public void PersistedEstimateWarnsEvenWhenTheProcessReceivedOnlyAShortPath(int machine, int user, string state)
    {
        var process = HostEnvironment.Inspect("process", () => "short", true);
        var scopes = HostEnvironment.WindowsScopes(process, () => (new string('u', user), false),
            () => (new string('m', machine), false));
        var combined = scopes.Single(s => s.Scope == "combined");
        Assert.Equal(machine + user + 1, combined.Length);
        Assert.Null(combined.RawLength);
        Assert.Equal(2, combined.Entries);
        Assert.Equal(state, combined.State);
        Assert.Contains("shorter", combined.Guidance);
        Assert.DoesNotContain("uuuu", combined.ToString());
    }

    [Fact]
    public void PersistedEstimateRespectsExpansionMissingValuesAndReadFailures()
    {
        var process = HostEnvironment.Inspect("process", () => "current", true);
        PathSummary Combine(Func<(string?, bool)> user, string? machine) =>
            HostEnvironment.WindowsScopes(process, user, () => (machine, false))[^1];

        Assert.Equal("unavailable", Combine(() => throw new UnauthorizedAccessException(), "private").State);
        Assert.Equal("absent", Combine(() => (null, false), null).State);
        Assert.Equal("empty", Combine(() => ("", false), null).State);
        Assert.Equal(4, Combine(() => (null, false), "only").Length);
        Assert.Equal(1, Combine(() => ("VALUE", false), "value;").Duplicates);
        Assert.Equal(11, Combine(() => ("VALUE", false), "value;").Length);
        var token = OperatingSystem.IsWindows() ? "%SystemRoot%" : "%HOME%";
        Assert.Equal(Environment.ExpandEnvironmentVariables(token).Length + 2,
            Combine(() => (token, true), "a").Length);
        Assert.Equal(token.Length, Combine(() => (token, false), "").Length);
    }

    [Theory]
    [InlineData("human", 0)]
    [InlineData("json", 0)]
    [InlineData("agent", 0)]
    [InlineData("xml", 2)]
    public void RegisteredCommandSupportsHostFormats(string format, int expected)
    {
        using var app = new CisHostBuilder().AddModule(new HostModule()).Build();
        Assert.Equal(expected, app.Invoke(["host", "environment", "--format", format]));
    }
}
