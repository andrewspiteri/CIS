using Cis.Host;
using Cis.Modules.References;
using Cis.Modules.Repository;

namespace Cis.Modules.References.Tests;

public sealed class ReferenceGovernanceTests
{
    [Fact]
    public void Commands_AreRegistered()
    {
        using var application = new CisHostBuilder()
            .AddModule(new RepositoryModule())
            .AddModule(new ReferencesModule())
            .Build();
        Assert.Equal(0, application.Invoke(["references", "discover", "--help"]));
        Assert.Equal(0, application.Invoke(["references", "inventory", "--help"]));
        Assert.Equal(0, application.Invoke(["references", "validate", "--help"]));
        Assert.Equal(0, application.Invoke(["references", "reconcile", "--help"]));
        Assert.Equal(0, application.Invoke(["references", "diff", "--help"]));
    }

    [Fact]
    public void Discover_CorrelatesMultipleReferenceFamiliesAndIsIdempotent()
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        using var application = new CisHostBuilder()
            .AddModule(new RepositoryModule())
            .AddModule(new ReferencesModule())
            .Build();

        Assert.Equal(0, application.Invoke(["references", "discover", "--repo", repository.Path, "--format", "agent"]));
        var statePath = System.IO.Path.Combine(repository.Path, ".cis", "local", "references", "inventory.json");
        Assert.True(File.Exists(statePath));
        var first = File.ReadAllText(statePath);
        Assert.Equal(0, application.Invoke(["references", "discover", "--repo", repository.Path, "--format", "agent"]));
        var second = File.ReadAllText(statePath);
        Assert.Equal(first, second);
        Assert.Contains("PERM-LISTS-READ", first, StringComparison.Ordinal);
        Assert.Contains("CreateListCommand", first, StringComparison.Ordinal);
        Assert.Contains("ListCreatedEvent", first, StringComparison.Ordinal);
        Assert.Contains("Features:MaximumLists", first, StringComparison.Ordinal);
        Assert.Contains("schema_version", first, StringComparison.Ordinal);
        Assert.Contains("documentation_root", first, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateStrict_RejectsUndeclaredSourceIdentity()
    {
        using var repository = ReferenceRepository.Create(aligned: false);
        using var application = new CisHostBuilder()
            .AddModule(new RepositoryModule())
            .AddModule(new ReferencesModule())
            .Build();

        Assert.Equal(5, application.Invoke(["references", "validate", "--repo", repository.Path, "--strict", "--format", "agent"]));
        var state = File.ReadAllText(System.IO.Path.Combine(repository.Path, ".cis", "local", "references", "inventory.json"));
        Assert.Contains("PERM-LISTS-DELETE", state, StringComparison.Ordinal);
        Assert.Contains("\"canonicalDeclared\": false", state, StringComparison.Ordinal);
    }

    [Fact]
    public void Diff_ReportsCanonicalAndUnaccompaniedSourceChanges()
    {
        using var repository = ReferenceRepository.Create(aligned: true, initializeGit: true);
        repository.Append("src/ListFeature.cs", "\n[Authorize(Policy = \"PERM-LISTS-DELETE\")] public void Delete() { }\n");
        using var application = new CisHostBuilder()
            .AddModule(new RepositoryModule())
            .AddModule(new ReferencesModule())
            .Build();

        Assert.Equal(0, application.Invoke(["references", "diff", "--repo", repository.Path, "--base", "HEAD", "--format", "agent"]));
    }

    [Fact]
    public void Reconcile_IsConfirmedAdditiveAndMakesSupportedDriftStrictlyValid()
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        repository.Replace("docs/cis/references/configuration-dictionary.md", ReferenceRepository.Table("Configuration Dictionary",
            "Name | Path | Allowed values | Refresh class | Owner | Sensitive | Description | Status | Evidence",
            "Features:MaximumLists | appsettings.json#Features:MaximumLists | integer | startup | maintainer | no | limit | Active | appsettings.json"));
        repository.Append("src/ListFeature.cs", "\nvar endpoint = Environment.GetEnvironmentVariable(\"CIS_NEW_ENDPOINT\");\n");
        using var application = new CisHostBuilder().AddModule(new RepositoryModule()).AddModule(new ReferencesModule()).Build();

        Assert.Equal(3, application.Invoke(["references", "reconcile", "--repo", repository.Path, "--kind", "configuration-dictionary", "--format", "agent"]));
        Assert.Equal(0, application.Invoke(["references", "reconcile", "--repo", repository.Path, "--kind", "configuration-dictionary", "--yes", "--format", "agent"]));
        Assert.Contains("CIS_NEW_ENDPOINT", File.ReadAllText(System.IO.Path.Combine(repository.Path, "docs", "cis", "references", "configuration-dictionary.md")), StringComparison.Ordinal);
        Assert.Equal(0, application.Invoke(["references", "validate", "--repo", repository.Path, "--strict", "--format", "agent"]));
    }

    [Fact]
    public void Discover_IgnoresCisInternalManifestAndReconcileSupportsScreenRoutes()
    {
        using var repository = ReferenceRepository.Create(aligned: true);
        repository.Replace(".cis/starter-manifest.yml", "definition: STATE-INTERNAL-MANIFEST\n");
        repository.Replace("docs/cis/internal.md", "Internal canonical identifier STATE-DOCUMENTATION-ONLY.\n");
        repository.Replace("web/app/page.tsx", "export default function Page() { return null; }\n");
        repository.Replace("web/package.json", "{\"name\":\"sample-web\",\"dependencies\":{\"next\":\"16.0.0\"}}\n");
        repository.Replace("docs/cis/references/package-catalogue.md", ReferenceRepository.Table("Package Catalogue",
            "Package | Component | Purpose | Version policy | Dependency class | Status | Evidence",
            "next | sample-web | runtime | pinned | dependency | Draft | web/package.json"));
        repository.Replace("docs/cis/references/screen-route-map.md", ReferenceRepository.Table("Screen Route Map",
            "Screen or route | Component | Platform | Access / permission | Destination | Status | Evidence | Notes",
            "TODO | TODO | web | TODO | TODO | Draft | TODO | TODO"));
        using var application = new CisHostBuilder().AddModule(new RepositoryModule()).AddModule(new ReferencesModule()).Build();

        Assert.Equal(0, application.Invoke(["references", "discover", "--repo", repository.Path, "--format", "agent"]));
        var state = File.ReadAllText(System.IO.Path.Combine(repository.Path, ".cis", "local", "references", "inventory.json"));
        Assert.DoesNotContain("STATE-INTERNAL-MANIFEST", state, StringComparison.Ordinal);
        Assert.DoesNotContain("STATE-DOCUMENTATION-ONLY", state, StringComparison.Ordinal);
        Assert.Contains("\"identity\": \"/\"", state, StringComparison.Ordinal);
        Assert.Contains("\"canonicalIdentity\": \"next@sample-web\"", state, StringComparison.Ordinal);
        Assert.Equal(0, application.Invoke(["references", "reconcile", "--repo", repository.Path,
            "--kind", "screen-route-map", "--yes", "--format", "agent"]));
        var routes = File.ReadAllText(System.IO.Path.Combine(repository.Path, "docs", "cis", "references", "screen-route-map.md"));
        Assert.Contains("| / | web | web | application-defined | / | Active | web/app/page.tsx:1 |", routes, StringComparison.Ordinal);
    }

    private sealed class ReferenceRepository : IDisposable
    {
        public string Path { get; }
        private ReferenceRepository(string path) => Path = path;
        public static ReferenceRepository Create(bool aligned, bool initializeGit = false)
        {
            var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cis-reference-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            Write(root, ".cis/repository.yml", "schema_version: 1\nrepository:\n  id: references-fixture\ndocumentation_root: docs/cis\n");
            Write(root, "docs/cis/references/configuration-dictionary.md", Table("Configuration Dictionary", "Name | Path | Status | Evidence", "Features:MaximumLists | appsettings.json#Features:MaximumLists | Active | appsettings.json"));
            Write(root, "docs/cis/references/permissions-dictionary.md", Table("Permissions Dictionary", "Permission code | Permission name | Status | Source location", "PERM-LISTS-READ | Read lists | Active | src/ListFeature.cs"));
            Write(root, "docs/cis/references/command-dictionary.md", Table("Command Dictionary", "Command ID | Command name | Status | Evidence", "CMD-LISTS-CREATE | CreateListCommand | Active | src/ListFeature.cs"));
            Write(root, "docs/cis/references/event-dictionary.md", Table("Event Dictionary", "Event ID | Event name | Status | Evidence", "EVT-LISTS-CREATED | ListCreatedEvent | Active | src/ListFeature.cs"));
            Write(root, "appsettings.json", "{\"Features\":{\"MaximumLists\":100}}");
            Write(root, "src/ListFeature.cs", "[Authorize(Policy = \"PERM-LISTS-READ\")] public sealed record CreateListCommand; public sealed record ListCreatedEvent;");
            if (!aligned) Append(root, "src/ListFeature.cs", "\n[Authorize(Policy = \"PERM-LISTS-DELETE\")] public void Delete() { }\n");
            if (initializeGit)
            {
                Git(root, "init"); Git(root, "config", "user.email", "tests@cis.local"); Git(root, "config", "user.name", "CIS Tests");
                Git(root, "add", "."); Git(root, "commit", "-m", "baseline");
            }
            return new(root);
        }
        public void Append(string relative, string content) => Append(Path, relative, content);
        public void Replace(string relative, string content) => Write(Path, relative, content);
        public void Dispose() { try { Directory.Delete(Path, true); } catch { } }
        public static string Table(string title, string headers, string row)
        {
            var count = headers.Split('|').Length;
            return $"# {title}\n\n| {headers} |\n| {string.Join(" | ", Enumerable.Repeat("---", count))} |\n| {row} |\n";
        }
        private static void Write(string root, string relative, string content)
        {
            var path = System.IO.Path.Combine(root, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!); File.WriteAllText(path, content);
        }
        private static void Append(string root, string relative, string content) => File.AppendAllText(System.IO.Path.Combine(root, relative.Replace('/', System.IO.Path.DirectorySeparatorChar)), content);
        private static void Git(string root, params string[] arguments)
        {
            var start = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = root, UseShellExecute = false };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = System.Diagnostics.Process.Start(start)!; process.WaitForExit(); Assert.Equal(0, process.ExitCode);
        }
    }
}
