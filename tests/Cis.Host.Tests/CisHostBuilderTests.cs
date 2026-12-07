using Cis.Abstractions;
using Cis.Host;
using Cis.Modules.Host;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using System.CommandLine;

namespace Cis.Host.Tests;

public sealed partial class CisHostBuilderTests
{
    [Fact]
    public void ExampleRecipeMatchesReviewableGitInventory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "ChangeImpactStudio.slnx"))) directory = directory.Parent;
        Assert.NotNull(directory);
        var root = directory.FullName;
        var recipe = System.Xml.Linq.XDocument.Load(Path.Combine(root, "src/Cis.Host/ExampleRecipe.props"));
        var included = recipe.Descendants("Content").Select(item => item.Attribute("Include")!.Value.Replace("../../", "", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToArray();
        var command = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = root };
        foreach (var argument in new[] { "-c", "safe.directory=" + root.Replace('\\', '/'), "ls-files", "--cached", "--others", "--exclude-standard", "--", "examples/dotnet-engineering/" }) command.ArgumentList.Add(argument);
        var files = CisProcessSafety.Run(command, TimeSpan.FromSeconds(15), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(0, files.ExitCode);
        Assert.False(files.TimedOut || files.OutputTruncated);
        Assert.Equal(files.StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal), included);
        Assert.DoesNotContain(included, path => path.Contains("TestResults/", StringComparison.Ordinal) || path.Contains("BenchmarkDotNet.Artifacts/", StringComparison.Ordinal) || path.EndsWith(".user", StringComparison.Ordinal));
    }

    [Fact]
    public void AddModule_RejectsDuplicateModuleNames()
    {
        var builder = new CisHostBuilder().AddModule(new HostModule());

        var exception = Assert.Throws<InvalidOperationException>(
            () => builder.AddModule(new DuplicateHostModule()));

        Assert.Contains("already registered", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Build_RegistersCommandsFromExplicitModules()
    {
        using var application = new CisHostBuilder()
            .AddModule(new TestModule())
            .Build();

        var exitCode = application.Invoke(["test", "ping"]);

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public void HostModules_RejectsUnsupportedOutputFormat()
    {
        using var application = new CisHostBuilder()
            .AddModule(new HostModule())
            .Build();

        var exitCode = application.Invoke(["host", "modules", "--format", "xml"]);

        Assert.Equal(2, exitCode);
    }

    [Fact]
    public void RepositoryExampleCommandIsRegisteredAndRejectsUnknownFormat()
    {
        using var application = new CisHostBuilder().AddModule(new Cis.Modules.Repository.RepositoryModule()).Build();
        Assert.Equal(0, application.Invoke(["repo", "example", "--help"]));
        Assert.Equal(2, application.Invoke(["repo", "example", "--format", "xml"]));
    }

    [Fact]
    public void DocumentationReadinessCommandFailsAfterSourceChangesUntilTheReferenceIsRefreshed()
    {
        var root = Directory.CreateTempSubdirectory("cis-docs-check-").FullName;
        try
        {
            Write(".cis/repository.yml", "schema_version: 1\nrepository:\n  id: example\ndocumentation_root: docs\n");
            Write("docs/catalog.yml", "schema_version: 1\nrepository: example\ndocuments: []\n");
            Write("src/appsettings.json", """{"OriginalSetting":true}""");

            var probe = new CaptureProbeModule();
            using var application = new CisHostBuilder()
                .AddModule(new Cis.Modules.Repository.RepositoryModule())
                .AddModule(new Cis.Modules.References.ReferencesModule())
                .AddModule(new Cis.Modules.Docs.DocsModule())
                .AddModule(probe)
                .Build();
            var dispatch = probe.Dispatcher!;
            var reference = Path.Combine(root, "docs/references/configuration-dictionary.md");
            ApplyPreview();
            var catalog = Path.Combine(root, "docs/catalog.yml");
            File.WriteAllText(catalog, File.ReadAllText(catalog).Replace("type: 'reference'", "type: 'contract-reference'", StringComparison.Ordinal));
            AssertReady();
            var before = File.ReadAllText(reference);
            Assert.Contains("OriginalSetting", before, StringComparison.Ordinal);
            Git("init", "--quiet");
            Git("add", ".cis/repository.yml", "docs", "src");
            Git("-c", "user.name=CIS fixture", "-c", "user.email=fixture@example.test",
                "-c", "commit.gpgsign=false", "commit", "--quiet", "-m", "Record the documented source basis");

            Write("src/appsettings.json", """{"RenamedSetting":true}""");
            var stale = dispatch.Capture(["docs", "refresh", "--repo", root, "--base", "HEAD", "--check", "--format", "agent"]);
            Assert.Equal(5, stale.ExitCode);
            Assert.Contains("CIS-DOC-MAINT-005", stale.StandardOutput + stale.StandardError, StringComparison.Ordinal);
            Assert.Equal(before, File.ReadAllText(reference));

            Write("scripts/tune.py", "batch_size = 12\n");
            var authoredPlan = Preview();
            Write("scripts/tune.py", "batch_size = 24\n");
            var rejectedAuthoredPlan = Apply(authoredPlan);
            Assert.Equal(5, rejectedAuthoredPlan.ExitCode);
            Assert.Contains("stale-plan", rejectedAuthoredPlan.StandardOutput, StringComparison.Ordinal);
            Assert.Equal(before, File.ReadAllText(reference));

            var stalePlan = Preview();
            Write("src/appsettings.json", """{"RenamedSetting":"changed shape"}""");
            var rejected = Apply(stalePlan);
            Assert.Equal(5, rejected.ExitCode);
            Assert.Contains("stale-plan", rejected.StandardOutput, StringComparison.Ordinal);
            Assert.Equal(before, File.ReadAllText(reference));

            ApplyPreview(expectedExit: 5);
            var after = File.ReadAllText(reference);
            Assert.Contains("RenamedSetting", after, StringComparison.Ordinal);
            Assert.DoesNotContain("OriginalSetting", after, StringComparison.Ordinal);
            Git("add", "docs", "src", "scripts");
            Git("-c", "user.name=CIS fixture", "-c", "user.email=fixture@example.test",
                "-c", "commit.gpgsign=false", "commit", "--quiet", "-m", "Record the refreshed reference");
            AssertReady();
            ApplyPreview(noWrites: true);
            Assert.Equal(after, File.ReadAllText(reference));

            var edited = after.Replace("RenamedSetting", "MaintainerEdit", StringComparison.Ordinal);
            File.WriteAllText(reference, edited);
            var conflict = Apply(Preview());
            Assert.Equal(5, conflict.ExitCode);
            Assert.Contains("CIS-DOC-MAINT-007", conflict.StandardOutput, StringComparison.Ordinal);
            Assert.Equal(edited, File.ReadAllText(reference));

            void ApplyPreview(int expectedExit = 0, bool noWrites = false)
            {
                var apply = Apply(Preview());
                Assert.True(apply.ExitCode == expectedExit, apply.StandardOutput + apply.StandardError);
                if (noWrites)
                {
                    using var report = JsonDocument.Parse(apply.StandardOutput);
                    Assert.Empty(report.RootElement.GetProperty("appliedFiles").EnumerateArray());
                }
            }

            string Preview()
            {
                var preview = dispatch.Capture(["docs", "refresh", "--repo", root, "--format", "json"]);
                Assert.True(preview.ExitCode == 0, preview.StandardOutput + preview.StandardError);
                using var report = JsonDocument.Parse(preview.StandardOutput);
                var hash = report.RootElement.GetProperty("planHash").GetString();
                Assert.False(string.IsNullOrWhiteSpace(hash));
                return hash!;
            }

            CisCommandCapture Apply(string hash) => dispatch.Capture(
                ["docs", "refresh", "--repo", root, "--yes", "--plan-hash", hash, "--format", "json"]);

            void AssertReady()
            {
                var check = dispatch.Capture(["docs", "refresh", "--repo", root, "--check", "--format", "agent"]);
                Assert.True(check.ExitCode == 0, check.StandardOutput + check.StandardError);
            }
        }
        finally
        {
            DeleteTemporaryRepository(root);
        }

        void Write(string relative, string content)
        {
            var path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        void Git(params string[] args)
        {
            var command = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = root };
            foreach (var argument in args) command.ArgumentList.Add(argument);
            var result = CisProcessSafety.Run(command, TimeSpan.FromSeconds(15), cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(result.ExitCode == 0 && !result.TimedOut && !result.OutputTruncated, result.StandardError);
        }
    }

    private static void DeleteTemporaryRepository(string root)
    {
        if (!CisPathSafety.IsUnderRoot(Path.GetTempPath(), root) || CisPathSafety.IsReparsePoint(root)) return;
        foreach (var file in CisPathSafety.EnumerateFiles(root, "*", recursive: true))
        {
            var attributes = File.GetAttributes(file);
            if (attributes.HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
        }
        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public void DispatcherPreservesStructuredFailuresAndRestoresOutputAfterExceptions()
    {
        var module = new CaptureProbeModule();
        using var application = new CisHostBuilder().AddModule(module).Build();
        var failed = module.Dispatcher!.Capture(["capture-probe", "blocked"]);
        Assert.Equal(5, failed.ExitCode);
        Assert.Equal("{\"status\":\"blocked\"}", failed.StandardOutput.Trim());
        Assert.Equal("existing finding", failed.StandardError.Trim());
        var thrown = module.Dispatcher.Capture(["capture-probe", "throw"]);
        Assert.Equal(1, thrown.ExitCode);
        Assert.Contains("InvalidOperationException", thrown.StandardError);
        Assert.DoesNotContain("sensitive exception detail", thrown.StandardError);
        Assert.Equal(failed, module.Dispatcher.Capture(["capture-probe", "blocked"]));
        Assert.NotEqual(0, module.Dispatcher.Capture(["not-loaded"]).ExitCode);
    }

    private sealed class CaptureProbeModule : ICisModule
    {
        public string Name => "capture-probe";
        public string Description => "Capture test.";
        public ICisCommandDispatcher? Dispatcher { get; private set; }
        public void RegisterServices(IServiceCollection services) { }
        public void RegisterCommands(ICisCommandRegistry commands, IServiceProvider services)
        {
            Dispatcher = services.GetRequiredService<ICisCommandDispatcher>();
            var command = new Command(Name);
            var blocked = new Command("blocked");
            blocked.SetAction(_ => { Console.WriteLine("{\"status\":\"blocked\"}"); Console.Error.WriteLine("existing finding"); return 5; });
            var throws = new Command("throw");
            throws.SetAction((Func<ParseResult, int>)(_ => throw new InvalidOperationException("sensitive exception detail")));
            command.Subcommands.Add(blocked);
            command.Subcommands.Add(throws);
            commands.Add(command);
        }
    }

    private sealed class DuplicateHostModule : ICisModule
    {
        public string Name => "HOST";
        public string Description => "Duplicate.";
        public void RegisterServices(IServiceCollection services) { }
        public void RegisterCommands(ICisCommandRegistry commands, IServiceProvider services) { }
    }

    private sealed class TestModule : ICisModule
    {
        public string Name => "test";
        public string Description => "Test module.";
        public void RegisterServices(IServiceCollection services) { }

        public void RegisterCommands(ICisCommandRegistry commands, IServiceProvider services)
        {
            var module = new Command(Name, Description);
            var ping = new Command("ping", "Return success.");
            ping.SetAction(_ => 0);
            module.Subcommands.Add(ping);
            commands.Add(module);
        }
    }
}
