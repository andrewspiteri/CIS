using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace Cis.Abstractions.Tests;

public sealed class CisProcessSafetyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DelayedStreamsAreCapturedWithoutASpareWorker(bool constrained)
    {
        using var observation = await RunFixture(constrained ? "one-worker" : "normal");
        var root = observation.RootElement;
        Assert.Equal(constrained, root.GetProperty("constrained").GetBoolean());
        Assert.False(root.GetProperty("mainIsThreadPoolThread").GetBoolean());
        Assert.True(root.GetProperty("workerIsThreadPoolThread").GetBoolean());
        if (constrained)
        {
            Assert.Equal(1, root.GetProperty("minimumWorkers").GetInt32());
            Assert.Equal(1, root.GetProperty("maximumWorkers").GetInt32());
        }
        var result = root.GetProperty("result");
        Assert.Equal(0, result.GetProperty("exitCode").GetInt32());
        Assert.False(result.GetProperty("timedOut").GetBoolean());
        Assert.Equal("process-capture-stdout" + Environment.NewLine, result.GetProperty("standardOutput").GetString());
        Assert.Equal("process-capture-stderr" + Environment.NewLine, result.GetProperty("standardError").GetString());
        Assert.False(result.GetProperty("outputTruncated").GetBoolean());
    }

    [Fact]
    public async Task BothStreamsAreDrainedAfterTheirRetentionLimit()
    {
        using var observation = await RunFixture("large");
        var result = observation.RootElement.GetProperty("result");
        Assert.Equal(0, result.GetProperty("exitCode").GetInt32());
        Assert.False(result.GetProperty("timedOut").GetBoolean());
        Assert.Equal(new string('x', 128), result.GetProperty("standardOutput").GetString());
        Assert.Equal(new string('y', 128), result.GetProperty("standardError").GetString());
        Assert.True(result.GetProperty("outputTruncated").GetBoolean());
    }

    [Fact]
    public void TimeoutStopsTheOwnedChildBeforeItCompletes()
    {
        var result = CisProcessSafety.Run(StartFixture("finish-delayed"), TimeSpan.FromMilliseconds(100),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.TimedOut);
        Assert.False(result.Cancelled);
        Assert.True(result.SafelyStopped);
        Assert.Null(result.ExitCode);
        Assert.Empty(result.StandardOutput);
    }

    [Fact]
    public void CancellationReportsOwnedStartAndStopsTheChild()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var observed = 0;
        var result = CisProcessSafety.Run(StartFixture("finish-delayed"), TimeSpan.FromSeconds(10), processStarted: process =>
        {
            observed = process.Id;
            if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
                Assert.True(CisProcessSafety.IsSameOrDescendant(process.Id, Environment.ProcessId));
            Assert.False(CisProcessSafety.IsSameOrDescendant(process.Id, 0));
            cancellation.Cancel();
        }, cancellationToken: cancellation.Token);

        Assert.True(observed > 1);
        Assert.True(result.Cancelled);
        Assert.False(result.TimedOut);
        Assert.True(result.SafelyStopped);
        Assert.Null(result.ExitCode);
        Assert.Empty(result.StandardOutput);
    }

    [Fact]
    public void StartCallbackFailureRethrowsAfterStoppingTheChild()
    {
        var failure = new InvalidOperationException("Controlled start callback failure.");
        Process? child = null;
        try
        {
            var observed = Assert.Throws<InvalidOperationException>(() =>
                CisProcessSafety.Run(StartFixture("finish-delayed"), TimeSpan.FromSeconds(10), processStarted: process =>
                {
                    child = Process.GetProcessById(process.Id);
                    throw failure;
                }, cancellationToken: TestContext.Current.CancellationToken));

            Assert.Same(failure, observed);
            Assert.NotNull(child);
            Assert.True(child.HasExited, "The owned process was still running after the start callback failed.");
        }
        finally
        {
            child?.Dispose();
        }
    }

    [Fact]
    public void DirectLaunchPreservesLongChildPathAndTheNextInvocation()
    {
        var before = Environment.GetEnvironmentVariable("PATH");
        var first = StartFixture("path-length");
        first.Environment.Remove(CisChildEnvironment.SdkFlag);
        first.Environment["PATH"] = new string('a', 8192);
        var result = CisProcessSafety.Run(first, TimeSpan.FromSeconds(15), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("0-8192", result.StandardOutput.Trim());
        var next = CisProcessSafety.Run(StartFixture("path-length"), TimeSpan.FromSeconds(15),
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal($"0-{before?.Length}", next.StandardOutput.Trim());
        Assert.Equal(before, Environment.GetEnvironmentVariable("PATH"));
    }

    [Fact]
    public void MissingExecutableAndPrecancelledLaunchLeaveTheEnvironmentAlone()
    {
        var before = Environment.GetEnvironmentVariable("PATH");
        var flag = Environment.GetEnvironmentVariable(CisChildEnvironment.SdkFlag);
        var start = new ProcessStartInfo(Path.GetFullPath($"missing-{Guid.NewGuid():N}"));
        start.Environment["PATH"] = "child-only";
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var result = CisProcessSafety.Run(start, TimeSpan.FromSeconds(1), cancellationToken: cancelled.Token);
        Assert.True(result.Cancelled);
        Assert.True(result.SafelyStopped);
        Assert.Throws<System.ComponentModel.Win32Exception>(() => CisProcessSafety.Run(start, TimeSpan.FromSeconds(1),
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(before, Environment.GetEnvironmentVariable("PATH"));
        Assert.Equal(flag, Environment.GetEnvironmentVariable(CisChildEnvironment.SdkFlag));
    }

    private static ProcessStartInfo StartFixture(string mode)
    {
        var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
        // The fixture uses the same helper DLL as the test host, including coverage instrumentation.
        var fixture = Path.Combine(AppContext.BaseDirectory, "Cis.ProcessSafety.NativeFixture.dll");
        var start = new ProcessStartInfo(dotnet)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add(fixture);
        start.ArgumentList.Add(mode);
        return start;
    }

    private static async Task<JsonDocument> RunFixture(string mode)
    {
        using var process = new Process { StartInfo = StartFixture(mode) };
        CisChildEnvironment.Apply(process.StartInfo);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        Assert.True(process.Start());
        var stdout = process.StandardOutput.ReadToEndAsync(deadline.Token);
        var stderr = process.StandardError.ReadToEndAsync(deadline.Token);
        try
        {
            await process.WaitForExitAsync(deadline.Token);
            var output = await stdout;
            var error = await stderr;
            Assert.Equal(0, process.ExitCode);
            Assert.Empty(error);
            var observation = JsonDocument.Parse(output);
            Assert.Equal(JsonValueKind.Null, observation.RootElement.GetProperty("failure").ValueKind);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(typeof(CisProcessSafety).Assembly.Location))),
                observation.RootElement.GetProperty("helperSha256").GetString());
            return observation;
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                Assert.True(process.WaitForExit(2_000), "The bounded fixture did not exit after termination.");
            }
        }
    }
}
