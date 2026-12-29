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
