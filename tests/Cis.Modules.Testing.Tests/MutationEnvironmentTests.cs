using System.Diagnostics;
using System.Text.Json;
using Cis.Abstractions;
using Xunit;

namespace Cis.Modules.Testing.Tests;

public sealed partial class MutationRunServiceTests
{
    [Fact]
    public void MaskedSearchPathRequiresLiteralExecutablesBeforeAnyMutationLaunch()
    {
        using var fixture = new Target();
        var windows = OperatingSystem.IsWindows();
        var shell = windows ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : "/bin/sh";
        var name = Path.GetFileName(shell);
        var directory = Directory.CreateDirectory(fixture.Full("child[1]")).FullName;
        var copy = Path.Combine(directory, name);
        File.Copy(shell, copy);
        if (!windows) File.SetUnixFileMode(copy, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var inherited = Environment.GetEnvironmentVariable("PATH");
        // The system shell and the private copy have the same name. The brackets
        // in the literal path must never be treated as a PowerShell wildcard.
        string[] Command(string executable) => windows
            ? [executable, "/d", "/c", "echo {output}>selected.txt"]
            : [executable, "-c", "echo '{output}' >selected.txt"];
        var profile = fixture.Profile with
        {
            Command = Command(copy),
            CanaryCommand = null,
            Environment = new() { [windows ? "Path" : "PATH"] = directory },
        };

        foreach (var invalid in new[]
        {
            profile with { Command = Command(name) },
            profile with { CanaryCommand = Command(name) },
            profile with { HealthCheckCommand = [name] },
            profile with { Command = Command(name), Environment = new() { ["PATH"] = "" } },
        })
        {
            fixture.Save(invalid);
            var held = fixture.Run();
            Assert.Contains(held.Diagnostics, message => message.Contains("absolute executable", StringComparison.Ordinal));
            Assert.Null(held.NativeExecution);
            Assert.False(File.Exists(fixture.Full("selected.txt")));
        }

        fixture.Save(profile);
        var result = fixture.Run();
        // These shells deliberately emit only a marker, never a mutation report.
        Assert.Equal(copy, result.NativeExecution?.ExecutablePath);
        Assert.Equal(copy, result.NativeExecution?.Command?[0]);
        Assert.Equal(0, result.NativeExecution?.ExitCode);
        Assert.True(File.Exists(fixture.Full("selected.txt")));
        Assert.True(inherited == Environment.GetEnvironmentVariable("PATH"), "A mutation launch changed its parent PATH.");
    }

    [Fact]
    public void NativeLaunchesShareCanonicalSessionEnvironmentWithoutChangingDeclaredIdentity()
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        var pathDigest = path is null ? null : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path)));
        var parentFlag = Environment.GetEnvironmentVariable(CisChildEnvironment.SdkFlag);
        const string name = "SSH_CLIENT";
        var sessionNames = new[] { name, "CODEX_SESSION_ID", "BROWSER_USE_ACCESS_SYNTHETIC_TRANSPORT" };
        var previous = sessionNames.Append("PSModulePath").Concat(CisNativeWorkEnvironment.Keys)
            .ToDictionary(key => key, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var sessionName in sessionNames) Environment.SetEnvironmentVariable(sessionName, "ignored-ambient-session-one");
            using var fixture = new Target();
            var inheritedModulePath = fixture.Full("synthetic-inherited-modules");
            Environment.SetEnvironmentVariable("PSModulePath", inheritedModulePath);
            fixture.Write(".cis/environment-probe.json", JsonSerializer.Serialize(sessionNames.Append("PSModulePath").Append("PATH").Append(CisChildEnvironment.SdkFlag)));
            // PowerShell, when it is the actual target, expands its own module
            // path at startup. Compare it with one direct target startup, while
            // .NET targets must receive the exact captured controller value.
            var shell = new ProcessStartInfo(fixture.Profile.Command[0])
            { WorkingDirectory = fixture.Path, UseShellExecute = false, CreateNoWindow = true };
            foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-Command", "[Environment]::GetEnvironmentVariable('PSModulePath')" })
                shell.ArgumentList.Add(argument);
            shell.Environment["PSModulePath"] = inheritedModulePath;
            var directShell = CisProcessSafety.Run(shell, TimeSpan.FromSeconds(10), 8192,
                cancellationToken: TestContext.Current.CancellationToken);
            Assert.False(directShell.TimedOut);
            Assert.False(directShell.OutputTruncated);
            Assert.True(directShell.SafelyStopped);
            Assert.Equal(0, directShell.ExitCode);
            var shellModulePath = directShell.StandardOutput.TrimEnd('\r', '\n');
            var profile = PrepareQualification(fixture);
            var declaredProfile = File.ReadAllBytes(fixture.Full("profile.json"));
            var result = fixture.Run("qualification");
            Assert.True(result.Qualified, JsonSerializer.Serialize(result, Target.Json));
            Assert.Equal(declaredProfile, File.ReadAllBytes(fixture.Full("profile.json")));
            Assert.True(result.SourceIdentity!.Unchanged);
            NativeEnvironmentProbe[] Captures() => File.ReadAllLines(fixture.Full(".cis/environment-launches.jsonl"))
                .Select(line => JsonSerializer.Deserialize<NativeEnvironmentProbe>(line, Target.Json)!).ToArray();
            var observed = Captures();
            Assert.All(observed, launch =>
            {
                Assert.Equal(pathDigest, launch.Values["PATH"]);
                Assert.Equal("0", launch.Values[CisChildEnvironment.SdkFlag]);
                Assert.All(sessionNames, sessionName => Assert.True(string.IsNullOrEmpty(launch.Values[sessionName]),
                    "Ignored session input reached native " + launch.Kind + "/" + launch.Output));
                Assert.Equal(launch.Kind is "unit" or "recovery" ? inheritedModulePath : shellModulePath,
                    launch.Values["PSModulePath"]);
            });
            Assert.Contains(observed, launch => launch.Output == "baseline" && launch.Kind == "unit");
            Assert.Contains(observed, launch => launch.Output == "postflight" && launch.Kind == "unit");
            Assert.Contains(observed, launch => launch.Output == "restoration" && launch.Kind == "recovery");
            Assert.Contains(observed, launch => launch.Output == "mutation" && launch.Kind == "mutation");
            Assert.Contains(observed, launch => launch.Output == result.RunId && launch.Kind == "mutation");
            Assert.Contains(observed, launch => launch.Output == result.Canary!.RunId && launch.Kind == "canary");
            var currentReport = File.ReadAllBytes(fixture.Latest);
            foreach (var sessionName in sessionNames) Environment.SetEnvironmentVariable(sessionName, "ignored-ambient-session-two");
            var reused = MutationRunService.InspectCorrectnessPilot(fixture.Path, "representative.json");
            Assert.True(reused.Ready, JsonSerializer.Serialize(reused, Target.Json));
            Assert.Equal(result.Pilot!.BasisSha256, reused.BasisSha256);
            foreach (var key in CisNativeWorkEnvironment.Keys) Environment.SetEnvironmentVariable(key, "bookkeeping-only-currentness-probe");
            var authorityHeld = MutationRunService.InspectCorrectnessPilot(fixture.Path, "representative.json");
            // Invocation coordinates cannot supply this ungoverned pilot's missing authority provenance.
            Assert.False(authorityHeld.Ready); Assert.False(authorityHeld.NativeReady);
            Assert.Equal("pilot-required", authorityHeld.Status);
            Assert.Equal(reused.BasisSha256, authorityHeld.BasisSha256);
            Assert.Equal(currentReport, File.ReadAllBytes(fixture.Latest));
            Assert.Equal(observed.Length, Captures().Length);
            foreach (var key in CisNativeWorkEnvironment.Keys) Environment.SetEnvironmentVariable(key, previous[key]);
            Assert.True(MutationRunService.InspectCorrectnessPilot(fixture.Path, "representative.json").Ready);
            var explicitProfile = profile with { Environment = new() { [name] = "declared-session-input" } };
            fixture.Save(explicitProfile);
            var incompatible = fixture.Run("qualification");
            Assert.Equal(4, incompatible.ExitCode); Assert.False(incompatible.Qualified);
            Assert.Equal("pilot-path-mismatch", incompatible.Pilot!.Status);
            Assert.Equal(observed.Length, Captures().Length);
            Assert.Equal(currentReport, File.ReadAllBytes(fixture.Latest));
            fixture.Save(explicitProfile with { CorrectnessPilotProfile = null });
            var explicitResult = fixture.Run();
            Assert.Equal(0, explicitResult.ExitCode); Assert.True(explicitResult.SourceIdentity!.Unchanged);
            Assert.Contains(Captures().Skip(observed.Length), launch => launch.Output == explicitResult.RunId
                && launch.Values[name] == "declared-session-input");
            Assert.NotEqual(result.SourceIdentity.Digest, explicitResult.SourceIdentity.Digest);
            Assert.Equal("ignored-ambient-session-two", Environment.GetEnvironmentVariable(name));
            Assert.True(path == Environment.GetEnvironmentVariable("PATH"), "A mutation launch changed its parent PATH.");
            Assert.Equal(parentFlag, Environment.GetEnvironmentVariable(CisChildEnvironment.SdkFlag));
        }
        finally
        {
            foreach (var pair in previous) Environment.SetEnvironmentVariable(pair.Key, pair.Value);
        }
    }

    private sealed record NativeEnvironmentProbe(string Kind, string Output, Dictionary<string, string?> Values);
}
