using System.Text.Json;
using Cis.Abstractions;

namespace Cis.Modules.Repository;

internal sealed record RepositoryTestingStarterContent(
    string Workflow,
    string SecurityWorkflow,
    string Profile,
    string SecurityProfile,
    string AcceptedSecurityFindings);

internal static class RepositoryTestingStarter
{
    internal static string? CreateImportProfile(string repositoryPath, RepositoryClassification classification)
    {
        var suites = new List<Suite>();
        var steps = new List<Step>();
        AddDotNet(repositoryPath, classification, suites, steps);
        AddNode(repositoryPath, classification, suites, steps);
        // An empty repository must not acquire a fictitious documentation test runner.
        return suites.Count == 0 ? null : CreateProfile(suites.Select(suite => suite with { CoveragePath = "-", MutationPath = "-" }))
            + "\n\nImport inferred these bindings from test projects and declared package scripts. Commands, prerequisites and output paths have not been executed or verified. Preserve the adopted harness and existing CI gates; review these bindings before running them.\n";
    }

    public static RepositoryTestingStarterContent Create(
        string repositoryPath,
        string documentationRoot,
        RepositoryClassification classification)
    {
        var suites = new List<Suite>();
        var steps = new List<Step>();
        AddDotNet(repositoryPath, classification, suites, steps);
        AddNode(repositoryPath, classification, suites, steps);
        AddInfrastructure(repositoryPath, classification, steps);
        // Browser journeys follow the actual lower-level test/build steps. Keep
        // the table in execution order as well as declaring its dependencies.
        var browserIds = suites.Where(suite => suite.Layer == "browser").Select(suite => suite.Id).ToHashSet(StringComparer.Ordinal);
        var preceding = steps.Where(step => suites.Any(suite => suite.Id == step.Suites && suite.Layer != "browser")
            || step.Id == "build" || step.Id.EndsWith("-build", StringComparison.Ordinal)).Select(step => step.Id).ToArray();
        steps = steps.Select(step => browserIds.Contains(step.Suites) ? step with
        {
            DependsOn = string.Join(",",
                preceding.Concat(step.DependsOn.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                    .Where(id => id != "-").Distinct(StringComparer.Ordinal))
        } : step)
            .OrderBy(step => browserIds.Contains(step.Suites) ? 1 : 0).ToList();
        var security = RepositorySecurityStarter.Create(repositoryPath, classification);
        foreach (var step in security.Steps)
            steps.Add(new(step.Id, step.Command, step.WorkingDirectory, step.SuiteId, step.DependsOn, "no", step.TimeoutSeconds));

        steps.Add(new("docs", "cis docs validate --repo . --strict", ".", "-", "-", "no", 600));
        steps.Add(new("docs-maintenance", "cis docs refresh --repo . --check --format agent", ".", "-", "docs", "no", 600));
        return new(
            CreateWorkflow(steps),
            CreateSecurityWorkflow(security.Steps),
            CreateProfile(suites),
            security.Profile,
            RepositorySecurityStarter.AcceptedFindings());
    }

    private static void AddDotNet(string repositoryPath, RepositoryClassification classification,
        ICollection<Suite> suites, ICollection<Step> steps)
    {
        var solution = Directory.EnumerateFiles(repositoryPath, "*.slnx", SearchOption.TopDirectoryOnly)
            .Concat(Directory.EnumerateFiles(repositoryPath, "*.sln", SearchOption.TopDirectoryOnly)).FirstOrDefault();
        var hasBrowser = classification.Components.Any(item => item.Frameworks.Contains("playwright-dotnet", StringComparer.Ordinal));
        foreach (var component in classification.Components.Where(item => item.Frameworks.Contains("dotnet-test", StringComparer.Ordinal)))
        {
            // MTP requires its own qualified reporter extensions/options. Preserve adoption without
            // emitting VSTest arguments that cannot run this harness.
            if (component.Frameworks.Contains("microsoft-testing-platform", StringComparer.Ordinal)
                || component.Frameworks.Contains("test-runner-unverified", StringComparer.Ordinal)) continue;
            var project = component.Evidence.FirstOrDefault(item => item.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase));
            if (project is null) continue;
            var browser = component.Frameworks.Contains("playwright-dotnet", StringComparer.Ordinal);
            var layer = browser ? "browser" : ImportTestLayer(project);
            var id = SafeId(component.Id + "-" + layer);
            var result = $".cis/local/testing/results/{id}.trx";
            var command = $"dotnet test {Quote(project)} --logger trx;LogFileName={id}.trx --results-directory .cis/local/testing/results";
            suites.Add(new(id, component.Id, layer, "dotnet-test", command, ".", "trx", result,
                "-", "-",
                browser ? ".NET SDK, matching Playwright browsers, approved app/container composition and isolated seeded data; review repository setup command" : ".NET SDK",
                browser ? "critical frontend journeys" : "C# production changes", browser ? "release" : "pr", "retain-on-failure"));
            steps.Add(new(id, command, ".", id, "-", "no", browser ? 2400 : 1800));
        }

        if (hasBrowser)
        {
            var lowerLayers = suites.Where(suite => suite.Framework == "dotnet-test" && suite.Layer != "browser").Select(suite => suite.Id).ToArray();
            var ordered = steps.Select(step => suites.Any(suite => suite.Id == step.Suites && suite.Layer == "browser") && lowerLayers.Length > 0
                ? step with { DependsOn = string.Join(",", lowerLayers) } : step).ToArray();
            steps.Clear();
            foreach (var step in ordered) steps.Add(step);
        }

        if (classification.Components.Any(item => item.Languages.Contains("csharp", StringComparer.Ordinal)) && suites.All(item => item.Framework != "dotnet-test"))
        {
            var target = solution is null ? string.Empty : " " + Quote(Path.GetFileName(solution));
            steps.Add(new("build", $"dotnet build{target} --no-restore", ".", "-", "-", "no", 1200));
        }
    }

    private static string ImportTestLayer(string project)
    {
        var segments = project.Replace('\\', '/').Split('/');
        foreach (var layer in new[] { "business", "integration", "architecture", "component", "security", "unit", "regression", "api-compatibility" })
            if (segments.Contains(layer, StringComparer.OrdinalIgnoreCase)) return layer;
        return "operational"; // Unknown test purpose must not be advertised as unit-test coverage.
    }

    private static void AddNode(string repositoryPath, RepositoryClassification classification,
        ICollection<Suite> suites, ICollection<Step> steps)
    {
        foreach (var component in classification.Components.Where(item => item.Languages.Any(language => language is "typescript" or "javascript")))
        {
            var root = Path.GetFullPath(Path.Combine(repositoryPath, component.Root.Replace('/', Path.DirectorySeparatorChar)));
            var package = Path.Combine(root, "package.json");
            if (!File.Exists(package)) continue;
            using var document = JsonDocument.Parse(File.ReadAllText(package));
            var scripts = document.RootElement.TryGetProperty("scripts", out var value) && value.ValueKind == JsonValueKind.Object
                ? value.EnumerateObject().ToDictionary(item => item.Name, item => item.Value.GetString() ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var packages = PackageNames(document.RootElement);
            var prefix = PackageRunner(repositoryPath, root);

            var testScript = FirstScript(scripts, "test:unit", "test", "unit");
            if (testScript is not null && packages.Contains("vitest"))
            {
                var id = SafeId(component.Id + "-unit");
                var result = $".cis/local/testing/results/{id}.json";
                var output = Relative(root, Path.Combine(repositoryPath, result.Replace('/', Path.DirectorySeparatorChar)));
                var command = $"{prefix} run {testScript} -- --reporter=json --outputFile={output}";
                suites.Add(new(id, component.Id, "unit", "vitest", command, component.Root, "vitest-json", result,
                    "-", "-", "Node.js and installed dependencies", "TypeScript or JavaScript production changes", "pr", "retain-on-failure"));
                steps.Add(new(id, command, component.Root, id, "-", "no", 1200));
            }

            var cucumber = FirstScript(scripts, "test:business", "test:cucumber", "cucumber");
            if (cucumber is not null && packages.Contains("@cucumber/cucumber"))
            {
                var id = SafeId(component.Id + "-business");
                var result = $".cis/local/testing/results/{id}.xml";
                var output = Relative(root, Path.Combine(repositoryPath, result.Replace('/', Path.DirectorySeparatorChar)));
                var command = $"{prefix} run {cucumber} -- --format junit:{output}";
                suites.Add(new(id, component.Id, "business", "cucumber", command, component.Root, "cucumber-junit", result,
                    "-", "-", "Node.js and installed dependencies", "business behavior changes", "pr", "retain-on-failure"));
                steps.Add(new(id, command, component.Root, id, "-", "no", 1800));
            }

            var browser = FirstScript(scripts, "test:e2e", "test:browser", "e2e");
            if (browser is not null && packages.Contains("@playwright/test"))
            {
                var id = SafeId(component.Id + "-browser");
                var prerequisiteId = SafeId(component.Id + "-browser-prerequisite");
                var result = $".cis/local/testing/results/{id}/{{run-id}}/attempt-{{attempt}}/playwright.json";
                var output = Relative(root, Path.Combine(repositoryPath, result.Replace('/', Path.DirectorySeparatorChar)));
                var artifacts = Relative(root, Path.Combine(repositoryPath, Path.GetDirectoryName(result)!, "artifacts"));
                var command = $"{prefix} run {browser}{(prefix == "npm" ? " --" : string.Empty)} --reporter=line,json {Quote("--output=" + artifacts)}";
                var environment = $"PLAYWRIGHT_JSON_OUTPUT_FILE={Quote(output)}";
                suites.Add(new(id, component.Id, "browser", "playwright", command, component.Root, "playwright-json", result,
                    "-", "-", "Node.js, installed browsers, application runtime, and a browser script that forwards Playwright options", "critical frontend journeys", "release", "retain-on-failure"));
                steps.Add(new(prerequisiteId, $"{prefix} exec playwright install chromium", component.Root, "-", "-", "no", 1200));
                steps.Add(new(id, command, component.Root, id, prerequisiteId, "no", 2400, environment));
            }

            if (scripts.ContainsKey("build")) steps.Add(new(SafeId(component.Id + "-build"), $"{prefix} run build", component.Root, "-", "-", "no", 1200));
        }
    }

    private static void AddInfrastructure(string repositoryPath, RepositoryClassification classification, ICollection<Step> steps)
    {
        if (classification.Components.Any(item => item.Frameworks.Contains("docker-compose", StringComparer.Ordinal)))
            steps.Add(new("compose-validate", "docker compose config --quiet", ".", "-", "-", "no", 300));
        if (classification.Components.Any(item => item.Frameworks.Contains("terraform", StringComparer.Ordinal)))
        {
            // Classification already reports unreadable directories as warnings.
            // Use the same traversal rules when selecting the workflow directory.
            var root = RepositoryClassifier.EnumerateRepositoryFiles(repositoryPath, new List<string>())
                .Where(path => path.EndsWith(".tf", StringComparison.OrdinalIgnoreCase))
                .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}.terraform{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                .Select(Path.GetDirectoryName).FirstOrDefault() ?? repositoryPath;
            steps.Add(new("terraform-fmt", "terraform fmt -check", Relative(repositoryPath, root), "-", "-", "no", 300));
            steps.Add(new("terraform-validate", "terraform validate", Relative(repositoryPath, root), "-", "terraform-fmt", "no", 600));
        }
    }

    private static string CreateWorkflow(IEnumerable<Step> steps)
    {
        var body = string.Join(Environment.NewLine, steps.DistinctBy(item => item.Id).Select(item =>
            $"| {item.Id} | {item.Command} | {item.WorkingDirectory} | {item.Suites} | {item.DependsOn} | {item.ContinueOnFailure} | {item.Timeout} | {item.Environment} |"));
        return $$"""
        ---
        title: "Standard Delivery Verification Workflow"
        type: workflow-definition
        status: Active
        owner: "Repository maintainers"
        last_reviewed: "2026-08-26"
        review_cadence: "on build, test, runtime, or classification change"
        ---

        # Standard delivery verification workflow

        Commands are selected from repository classification and declared package scripts. Reinitialization preserves reviewed commands.
        The documentation maintenance step verifies the final checkout. Run it in CI after applying authorized documentation changes locally and include it when adapting this workflow to an existing pipeline.
        Environment entries are non-secret NAME=value assignments; quote values containing spaces. CIS replaces {run-id} and {attempt} in arguments and environment values for each step execution.

        | Step | Command | Working directory | Test suites | Depends on | Continue on failure | Timeout seconds | Environment |
        |---|---|---|---|---|---|---:|---|
        {{body}}
        """;
    }

    private static string CreateSecurityWorkflow(IEnumerable<RepositorySecurityStep> steps)
    {
        var body = string.Join(Environment.NewLine, steps.DistinctBy(item => item.Id).Select(item =>
            $"| {item.Id} | {item.Command} | {item.WorkingDirectory} | {item.SuiteId} | {item.DependsOn} | no | {item.TimeoutSeconds} |"));
        return $$"""
        ---
        title: "Security Verification Workflow"
        type: workflow-definition
        status: Active
        owner: "Repository maintainers"
        last_reviewed: "2026-08-27"
        review_cadence: "on scanner, target, policy, or evidence change"
        ---

        # Security verification workflow

        This focused workflow executes applicable governed scanners without rerunning unrelated delivery suites.

        | Step | Command | Working directory | Test suites | Depends on | Continue on failure | Timeout seconds |
        |---|---|---|---|---|---|---:|
        {{body}}
        """;
    }

    private static string CreateProfile(IEnumerable<Suite> suites)
    {
        var body = string.Join(Environment.NewLine, suites.Select(item =>
            $"| {item.Id} | {item.Component} | {item.Layer} | {item.Framework} | {item.Command} | {item.WorkingDirectory} | {item.ResultFormat} | {item.ResultPath} | {item.CoveragePath} | {item.MutationPath} | {item.Prerequisites} | {item.AppliesWhen} | {item.CiTier} | {item.Artifacts} |"));
        return $$"""
        ---
        title: "Test Suite Profile"
        type: test-suite-profile
        status: Active
        owner: "Repository maintainers"
        last_reviewed: "2026-08-26"
        review_cadence: "on test framework, command, classification, or CI-tier change"
        ---

        # Test suite profile

        Bindings are inferred, not execution evidence. An empty table means no native suite was discovered;
        documentation validation remains a workflow check and does not stand in for application tests.
        Review unknown purposes (provisionally `operational`), runner options and multi-target result paths before adoption.
        Select and verify coverage/mutation collectors before declaring their actual report paths.

        Result, coverage, mutation, and retained artifact paths are derived state under `.cis/local/`.
        Suite-specific sanitized runtime evidence belongs under `.cis/local/testing/diagnostics/<suite-id>/<run-id>/attempt-<number>/` and is hash-correlated during `cis test reconcile`.
        Browser result paths use {run-id} and {attempt} to retain each execution separately. Bind PLAYWRIGHT_JSON_OUTPUT_FILE to that path in the workflow Environment column, relative to its working directory; the generated workflow includes this binding. Imported profiles require the same binding in their adopted workflow.

        | Suite ID | Component | Layer | Framework | Command | Working directory | Result format | Result path | Coverage path | Mutation path | Prerequisites | Applies when | CI tier | Artifacts |
        |---|---|---|---|---|---|---|---|---|---|---|---|---|---|
        {{body}}
        """;
    }

    private static HashSet<string> PackageNames(JsonElement root)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in new[] { "dependencies", "devDependencies" })
            if (root.TryGetProperty(group, out var dependencies) && dependencies.ValueKind == JsonValueKind.Object)
                foreach (var item in dependencies.EnumerateObject()) names.Add(item.Name);
        return names;
    }

    private static string PackageRunner(string repository, string root)
        => File.Exists(Path.Combine(root, "pnpm-lock.yaml")) || File.Exists(Path.Combine(repository, "pnpm-lock.yaml")) ? "corepack pnpm"
            : File.Exists(Path.Combine(root, "yarn.lock")) || File.Exists(Path.Combine(repository, "yarn.lock")) ? "corepack yarn"
            : "npm";

    private static string? FirstScript(IReadOnlyDictionary<string, string> scripts, params string[] names)
        => names.FirstOrDefault(scripts.ContainsKey);
    private static string Quote(string value) => value.Contains(' ') ? $"\"{value}\"" : value;
    private static string SafeId(string value) => new string(value.ToLowerInvariant().Select(character => char.IsAsciiLetterOrDigit(character) ? character : '-').ToArray()).Trim('-');
    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    private sealed record Suite(string Id, string Component, string Layer, string Framework, string Command,
        string WorkingDirectory, string ResultFormat, string ResultPath, string CoveragePath, string MutationPath,
        string Prerequisites, string AppliesWhen, string CiTier, string Artifacts);
    private sealed record Step(string Id, string Command, string WorkingDirectory, string Suites, string DependsOn,
        string ContinueOnFailure, int Timeout, string Environment = "-");
}
