using System.Diagnostics;

namespace Cis.Abstractions.Tests;

public sealed class CisChildEnvironmentTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("one")]
    [InlineData("one;;two;one;%LOCALAPPDATA%;Ω folder;")]
    public void GuardPreservesExactlyTheSuppliedPath(string? original)
    {
        var parent = Environment.GetEnvironmentVariable("PATH");
        var start = new ProcessStartInfo("native");
        start.Environment.Clear();
        if (original is not null) start.Environment["PATH"] = original;
        start.Environment[CisChildEnvironment.SdkFlag] = "1";
        CisChildEnvironment.Apply(start);
        Assert.Equal("0", start.Environment[CisChildEnvironment.SdkFlag]);
        Assert.Equal(original is not null, start.Environment.TryGetValue("PATH", out var actual));
        Assert.Equal(original, actual);
        Assert.Equal(parent, Environment.GetEnvironmentVariable("PATH"));
    }

    [Fact]
    public void NestedToolLookupIsIdempotentAndDoesNotNormalizeUnrelatedEntries()
    {
        var start = new ProcessStartInfo("native");
        var directory = Path.GetFullPath("Tool Ω");
        var differentCase = directory.ToUpperInvariant() + Path.DirectorySeparatorChar;
        var inherited = string.Join(Path.PathSeparator, "other", "", differentCase, "other", "%ROOT%", "");
        start.Environment["PATH"] = inherited;
        for (var i = 0; i < 1000; i++)
            CisChildEnvironment.EnsureToolDirectory(start, directory);
        Assert.Equal(OperatingSystem.IsWindows() ? inherited : directory + Path.PathSeparator + inherited, start.Environment["PATH"]);
        start.Environment.Remove("PATH");
        for (var i = 0; i < 1000; i++)
            CisChildEnvironment.EnsureToolDirectory(start, directory);
        Assert.Equal(directory, start.Environment["PATH"]);
        Assert.Throws<ArgumentException>(() => CisChildEnvironment.EnsureToolDirectory(start, "relative"));
    }

    [Fact]
    public void EquivalentAbsoluteSpellingsKeepInheritedPathByteForByte()
    {
        var start = new ProcessStartInfo("native");
        var directory = Path.GetFullPath("Tool Ω");
        var separator = Path.DirectorySeparatorChar;
        var variant = Path.Combine(Path.GetDirectoryName(directory)!, ".", "old", "..", "Tool Ω")
            + separator + separator;
        if (OperatingSystem.IsWindows()) variant = variant.ToUpperInvariant().Replace('\\', '/');
        var inherited = string.Join(Path.PathSeparator, "other", "", variant, "%ROOT%", "");
        start.Environment["PATH"] = inherited;
        CisChildEnvironment.EnsureToolDirectory(start, directory);
        Assert.Equal(inherited, start.Environment["PATH"]);

        start.Environment["PATH"] = "Tool Ω";
        CisChildEnvironment.EnsureToolDirectory(start, directory);
        Assert.Equal(directory + Path.PathSeparator + "Tool Ω", start.Environment["PATH"]);
    }

    [Theory]
    [InlineData("cmd.exe", 8191, false)]
    [InlineData("CMD.EXE", 8192, true)]
    [InlineData("build.cmd", 8192, true)]
    [InlineData("native.exe", 8192, false)]
    [InlineData("native.exe", 32766, false)]
    [InlineData("native.exe", 32767, true)]
    public void LimitDependsOnPlatformAndActualLauncher(string file, int length, bool rejected)
    {
        var start = new ProcessStartInfo(file);
        var path = new string('x', length);
        start.Environment["PATH"] = path;
        if (OperatingSystem.IsWindows() && rejected)
        {
            var error = Assert.Throws<InvalidOperationException>(() => CisChildEnvironment.Apply(start));
            Assert.DoesNotContain(path, error.Message);
        }
        else CisChildEnvironment.Apply(start);
        Assert.Equal(path, start.Environment["PATH"]);
    }

    [Fact]
    public void ValidateFinalLengthAfterAugmentation()
    {
        var start = new ProcessStartInfo("native.exe");
        start.Environment["PATH"] = new string('a', CisChildEnvironment.WindowsLimit);
        CisChildEnvironment.EnsureToolDirectory(start, Path.GetFullPath("owned"));
        if (OperatingSystem.IsWindows()) Assert.Throws<InvalidOperationException>(() => CisChildEnvironment.Apply(start));
        else CisChildEnvironment.Apply(start);
    }

    [Fact]
    public void RebuildRetainsOnlyAllowlistedValuesAndProtectsSdkOverrides()
    {
        var start = new ProcessStartInfo("agent");
        start.Environment["UNLISTED"] = "filtered";
        var allowed = new Dictionary<string, string> { ["PATH"] = "owned", [CisChildEnvironment.SdkFlag] = "false" };
        CisChildEnvironment.UseAllowlist(start, allowed);
        Assert.Equal(2, start.Environment.Count);
        Assert.Equal("0", start.Environment[CisChildEnvironment.SdkFlag]);
        Assert.Equal("owned", start.Environment["PATH"]);
        Assert.Equal("false", allowed[CisChildEnvironment.SdkFlag]);
        allowed[CisChildEnvironment.SdkFlag] = "1";
        Assert.Throws<InvalidOperationException>(() => CisChildEnvironment.UseAllowlist(start, allowed));
        var aliases = new Dictionary<string, string> { ["Path"] = "a", ["PATH"] = "b", ["dotnet_add_global_tools_to_path"] = "true" };
        if (OperatingSystem.IsWindows()) Assert.Throws<InvalidOperationException>(() => CisChildEnvironment.UseAllowlist(start, aliases));
        else
        {
            CisChildEnvironment.UseAllowlist(start, aliases);
            Assert.Equal("true", start.Environment["dotnet_add_global_tools_to_path"]);
            Assert.Equal("0", start.Environment[CisChildEnvironment.SdkFlag]);
        }
    }

    [Fact]
    public async Task ParallelNativeLaunchesSeeTheirOwnValuesAndLeaveTheCallerUnchanged()
    {
        var before = Environment.GetEnvironmentVariable("PATH");
        var flag = Environment.GetEnvironmentVariable(CisChildEnvironment.SdkFlag);
        var token = TestContext.Current.CancellationToken;
        await Task.WhenAll(Enumerable.Range(0, 10).Select(i => Task.Run(() =>
        {
            var win = OperatingSystem.IsWindows();
            var start = new ProcessStartInfo(win ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : "/bin/sh");
            if (win)
            {
                start.ArgumentList.Add("/d");
                start.ArgumentList.Add("/c");
                start.ArgumentList.Add("echo %DOTNET_ADD_GLOBAL_TOOLS_TO_PATH%-%PATH%");
            }
            else
            {
                start.ArgumentList.Add("-c");
                start.ArgumentList.Add("echo $DOTNET_ADD_GLOBAL_TOOLS_TO_PATH-$PATH");
            }
            start.Environment["PATH"] = $"child-{i}";
            start.Environment.Remove(CisChildEnvironment.SdkFlag);
            var result = CisProcessSafety.Run(start, TimeSpan.FromSeconds(15), cancellationToken: token);
            Assert.Equal(0, result.ExitCode);
            Assert.Equal($"0-child-{i}", result.StandardOutput.Trim());
        }, token)));
        Assert.Equal(before, Environment.GetEnvironmentVariable("PATH"));
        Assert.Equal(flag, Environment.GetEnvironmentVariable(CisChildEnvironment.SdkFlag));
    }
}
