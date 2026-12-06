using System.CommandLine;
using System.Text.Json;
using Cis.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace Cis.Modules.Repository;

public sealed class RepositoryModule : ICisModule
{
    private static readonly string[] SupportedFormats = ["human", "json", "agent"];

    public string Name => "repo";

    public string Description => "Initialize, inspect, and maintain CIS repository state.";

    public void RegisterServices(IServiceCollection services)
    {
        services.AddSingleton<ICisRepositoryContextResolver, CisRepositoryContextResolver>();
        services.AddSingleton<WorkspaceRegistry>();
        services.AddSingleton<ICisWorkspaceRegistry>(services =>
            services.GetRequiredService<WorkspaceRegistry>());
        services.AddSingleton<RepositoryInitializer>();
        services.AddSingleton<ICisEngineeringAssessment, EngineeringAssessmentService>();
        services.AddSingleton<RepositoryImporter>();
        services.AddSingleton<IOllamaProbe, OllamaProbe>();
        services.AddSingleton<ICisRepositoryDoctorCheck, JavaScriptToolingDoctorCheck>();
        services.AddSingleton<ICisRepositoryDoctorCheck, TestSuiteProfileDoctorCheck>();
        services.AddSingleton<ICisRepositoryDoctorCheck, EngineeringAlignmentDoctorCheck>();
        services.AddSingleton<ICisRepositoryDoctorCheck, SecuritySuiteProfileDoctorCheck>();
        services.AddSingleton<ICisRepositoryDoctorCheck, WorkspaceBoundaryDoctorCheck>();
        services.AddSingleton<RepositoryDoctor>();
    }

    public void RegisterCommands(ICisCommandRegistry commands, IServiceProvider services)
    {
        var initializer = services.GetRequiredService<RepositoryInitializer>();
        var doctorService = services.GetRequiredService<RepositoryDoctor>();
        var savingsCollector = services.GetService<ICisTokenSavingsCollector>();
        var repository = new Command(Name, Description);
        var init = new Command("init", "Initialize CIS in a target repository.");
        var root = new Option<string>("--root")
        {
            Description = "Required repository-relative documentation root.",
            Required = true,
        };
        var repo = new Option<string>("--repo")
        {
            Description = "Repository path. Defaults to the current directory.",
            DefaultValueFactory = _ => Directory.GetCurrentDirectory(),
        };
        var dryRun = new Option<bool>("--dry-run")
        {
            Description = "Plan and report changes without writing files.",
        };
        var yes = new Option<bool>("--yes")
        {
            Description = "Confirm the displayed classification and repository artifact changes.",
        };
        var acceptCurrent = new Option<bool>("--accept-current")
        {
            Description = "After review, retain conflicting current files as human-owned canonical artifacts.",
        };
        var quarantineObsolete = new Option<bool>("--quarantine-obsolete")
        {
            Description = "Move unchanged, obsolete CIS-managed artifacts into a recoverable .cis/quarantine tree.",
        };
        var format = new Option<string>("--format")
        {
            Description = "Output format: human, json, or agent.",
            DefaultValueFactory = _ => "human",
        };
        var details = new Option<bool>("--details")
        {
            Description = "Include component, starter, and retained-path detail in agent output.",
        };
        var stack = new Option<string?>("--stack") { Description = "Optional intended stack for an empty repository: csharp. Selects guidance without claiming an installed harness." };
        var adoptEngineering = new Option<bool>("--adopt-engineering-defaults") { Description = "Explicitly adopt required completion gates for an existing repository; inspect the dry-run first." };
        var examples = new Option<string?>("--examples") { Description = "Persist local reference installation: auto (default) or off. Copies only; never runs examples." };

        init.Options.Add(root);
        init.Options.Add(repo);
        init.Options.Add(dryRun);
        init.Options.Add(yes);
        init.Options.Add(acceptCurrent);
        init.Options.Add(quarantineObsolete);
        init.Options.Add(format);
        init.Options.Add(details);
        init.Options.Add(stack);
        init.Options.Add(adoptEngineering);
        init.Options.Add(examples);
        init.SetAction(parseResult =>
        {
            var selectedFormat = (parseResult.GetValue(format) ?? "human").ToLowerInvariant();
            if (!SupportedFormats.Contains(selectedFormat, StringComparer.Ordinal))
            {
                Console.Error.WriteLine(
                    $"Unsupported format '{selectedFormat}'. Expected human, json, or agent.");
                return 2;
            }

            var request = new RepositoryInitRequest(
                parseResult.GetValue(repo) ?? Directory.GetCurrentDirectory(),
                parseResult.GetValue(root) ?? string.Empty,
                parseResult.GetValue(dryRun),
                parseResult.GetValue(yes),
                parseResult.GetValue(acceptCurrent),
                parseResult.GetValue(quarantineObsolete), DeclaredStack: parseResult.GetValue(stack), AdoptEngineeringDefaults: parseResult.GetValue(adoptEngineering), Examples: parseResult.GetValue(examples));
            var result = initializer.Initialize(request);
            if (selectedFormat == "agent" && !parseResult.GetValue(details))
                savingsCollector?.Add(new CisTokenSavingsCandidate(
                    EstimateDetailedAgentTokens(result),
                    null,
                    "deterministic compact repo-init output versus the same result with --details",
                    "high", "repo init"));
            Render(result, selectedFormat, parseResult.GetValue(details));
            return result.ExitCode;
        });

        repository.Subcommands.Add(init);
        repository.Subcommands.Add(CreateImportCommand(
            services.GetRequiredService<RepositoryImporter>()));
        repository.Subcommands.Add(CreateListCommand(
            services.GetRequiredService<ICisWorkspaceRegistry>()));
        repository.Subcommands.Add(CreateDoctorCommand(doctorService));
        repository.Subcommands.Add(RepositoryExampleCommand.Create());
        commands.Add(repository);
    }

    private static Command CreateImportCommand(RepositoryImporter importer)
    {
        var command = new Command(
            "import",
            "Register existing repositories as product-owned implementation or directional dependency context.");
        var workspace = new Option<string>("--workspace")
        {
            Description = "Workspace path. Defaults to the current directory.",
            DefaultValueFactory = _ => Directory.GetCurrentDirectory(),
        };
        var source = new Option<string[]>("--source")
        {
            Description = "Existing repository path. Repeat or provide several values, up to 20.",
            Arity = ArgumentArity.OneOrMore,
            AllowMultipleArgumentsPerToken = true,
            Required = true,
        };
        var root = new Option<string>("--root")
        {
            Description = "Required repository-relative documentation root used for every imported repository.",
            Required = true,
        };
        var participation = new Option<string>("--participation")
        {
            Description = "Required product participation: owned or dependency.",
            Required = true,
        };
        var relationship = new Option<string>("--relationship")
        {
            Description = "Required direction relative to the product: none, producer, consumer, or bidirectional.",
            Required = true,
        };
        var components = new Option<string[]>("--component")
        {
            Description = "Optional component identity limiting dependency scope. Repeat as needed.",
            Arity = ArgumentArity.ZeroOrMore,
            AllowMultipleArgumentsPerToken = true,
        };
        var ecosystem = new Option<string?>("--ecosystem")
        {
            Description = "Ecosystem identity required only when self-import bootstraps a workspace authority.",
        };
        var product = new Option<string?>("--product")
        {
            Description = "Product identity required only when self-import bootstraps a workspace authority.",
        };
        var ecosystemName = new Option<string?>("--ecosystem-name");
        var productName = new Option<string?>("--product-name");
        var guidanceMode = new Option<string>("--guidance-mode")
        {
            Description = "minimal (default): preserve directives, add CIS essentials and report gaps. reconcile: full starters and editable semantic migration.",
            DefaultValueFactory = _ => "minimal",
        };
        var mergeReview = new Option<string?>("--merge-review")
        {
            Description = "Input review hash from the dry-run guidance proposals and reference evidence. Apply with --merge-edits and --yes.",
        };
        var mergeEdits = new Option<string?>("--merge-edits")
        {
            Description = "JSON file containing every reviewed guidance file. Requires --merge-review.",
        };
        var mergeProvider = new Option<string?>("--merge-provider") { Description = "Explicit provider for a whole-document guidance review." };
        var mergeModel = new Option<string?>("--merge-model") { Description = "Explicit model for both guidance review passes; no automatic fallback." };
        var allowRemoteMerge = new Option<bool>("--allow-remote-merge") { Description = "Authorize sending the listed guidance files, read-only reference evidence and proposed CIS guidance to the selected remote model." };
        var dryRun = new Option<bool>("--dry-run")
        {
            Description = "Plan initialization and workspace registration without changing canonical files. Model reviews may save local checkpoints.",
        };
        var yes = new Option<bool>("--yes")
        {
            Description = "Confirm all repository initialization and workspace registry changes.",
        };
        var format = new Option<string>("--format")
        {
            Description = "Output format: human, json, or agent.",
            DefaultValueFactory = _ => "human",
        };
        command.Options.Add(workspace);
        command.Options.Add(source);
        command.Options.Add(root);
        command.Options.Add(participation);
        command.Options.Add(relationship);
        command.Options.Add(components);
        command.Options.Add(ecosystem);
        command.Options.Add(product);
        command.Options.Add(ecosystemName);
        command.Options.Add(productName);
        command.Options.Add(guidanceMode);
        command.Options.Add(mergeReview);
        command.Options.Add(mergeEdits);
        command.Options.Add(mergeProvider);
        command.Options.Add(mergeModel);
        command.Options.Add(allowRemoteMerge);
        command.Options.Add(dryRun);
        command.Options.Add(yes);
        command.Options.Add(format);
        command.SetAction(parseResult =>
        {
            var selectedFormat = (parseResult.GetValue(format) ?? "human").ToLowerInvariant();
            if (!SupportedFormats.Contains(selectedFormat, StringComparer.Ordinal))
            {
                Console.Error.WriteLine(
                    $"Unsupported format '{selectedFormat}'. Expected human, json, or agent.");
                return 2;
            }

            var mode = parseResult.GetValue(guidanceMode);
            if (mode is not ("minimal" or "reconcile")) { Console.Error.WriteLine("Guidance mode must be minimal or reconcile."); return 2; }
            var result = importer.Import(new RepositoryImportRequest(
                parseResult.GetValue(workspace) ?? Directory.GetCurrentDirectory(),
                parseResult.GetValue(root) ?? string.Empty,
                parseResult.GetValue(source) ?? [],
                parseResult.GetValue(dryRun),
                parseResult.GetValue(yes),
                parseResult.GetValue(participation) ?? string.Empty,
                parseResult.GetValue(relationship) ?? string.Empty,
                parseResult.GetValue(components) ?? [],
                parseResult.GetValue(ecosystem),
                parseResult.GetValue(product),
                parseResult.GetValue(ecosystemName),
                parseResult.GetValue(productName),
                parseResult.GetValue(mergeReview),
                parseResult.GetValue(mergeEdits),
                parseResult.GetValue(mergeProvider) is not null || parseResult.GetValue(mergeModel) is not null || parseResult.GetValue(allowRemoteMerge)
                    ? new RepositoryGuidanceModel(parseResult.GetValue(mergeProvider) ?? "", parseResult.GetValue(mergeModel) ?? "", parseResult.GetValue(allowRemoteMerge)) : null,
                MinimalImport: mode == "minimal"),
                message => Console.Error.WriteLine("[guidance-review] " + message));
            RenderImport(result, selectedFormat);
            return result.ExitCode;
        });
        return command;
    }

    private static Command CreateListCommand(ICisWorkspaceRegistry registry)
    {
        var command = new Command("list", "List repositories registered in a CIS workspace.");
        var workspace = new Option<string>("--workspace")
        {
            Description = "Workspace path. Defaults to the current directory.",
            DefaultValueFactory = _ => Directory.GetCurrentDirectory(),
        };
        var format = new Option<string>("--format")
        {
            Description = "Output format: human, json, or agent.",
            DefaultValueFactory = _ => "human",
        };
        command.Options.Add(workspace);
        command.Options.Add(format);
        command.SetAction(parseResult =>
        {
            var selectedFormat = (parseResult.GetValue(format) ?? "human").ToLowerInvariant();
            if (!SupportedFormats.Contains(selectedFormat, StringComparer.Ordinal))
            {
                Console.Error.WriteLine(
                    $"Unsupported format '{selectedFormat}'. Expected human, json, or agent.");
                return 2;
            }

            var result = registry.Resolve(
                parseResult.GetValue(workspace) ?? Directory.GetCurrentDirectory());
            RenderWorkspace(result, selectedFormat);
            return result.IsSuccess ? 0 : 2;
        });
        return command;
    }

    private static Command CreateDoctorCommand(RepositoryDoctor doctor)
    {
        var command = new Command(
            "doctor",
            "Inspect CIS repository readiness and report evidence-backed suggested fixes.");
        var repo = new Option<string>("--repo")
        {
            Description = "Repository path. Defaults to the current directory.",
            DefaultValueFactory = _ => Directory.GetCurrentDirectory(),
        };
        var root = new Option<string>("--root")
        {
            Description = "Optional documentation-root hint when diagnosing a failed initialization.",
        };
        var format = new Option<string>("--format")
        {
            Description = "Output format: human, json, or agent.",
            DefaultValueFactory = _ => "human",
        };
        var refresh = new Option<bool>("--refresh")
        {
            Description = "Bypass the content-aware initialization reconciliation cache; live Doctor checks always run.",
        };
        command.Options.Add(repo);
        command.Options.Add(root);
        command.Options.Add(format);
        command.Options.Add(refresh);
        command.SetAction(parseResult =>
        {
            var selectedFormat = (parseResult.GetValue(format) ?? "human").ToLowerInvariant();
            if (!SupportedFormats.Contains(selectedFormat, StringComparer.Ordinal))
            {
                Console.Error.WriteLine(
                    $"Unsupported format '{selectedFormat}'. Expected human, json, or agent.");
                return 2;
            }

            var result = doctor.Inspect(
                parseResult.GetValue(repo) ?? Directory.GetCurrentDirectory(),
                parseResult.GetValue(root),
                parseResult.GetValue(refresh));
            RenderDoctor(result, selectedFormat);
            return result.ExitCode;
        });
        return command;
    }

    private static void Render(RepositoryInitResult result, string format, bool details = false)
    {
        if (format == "json")
        {
            Console.WriteLine(JsonSerializer.Serialize(
                result,
                new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    WriteIndented = true,
                }));
            return;
        }

        if (format == "agent")
        {
            Console.WriteLine(
                $"status={result.Status};exitCode={result.ExitCode};applied={result.Applied.ToString().ToLowerInvariant()};" +
                $"confirmationRequired={result.ConfirmationRequired.ToString().ToLowerInvariant()}");
            Console.WriteLine($"repository={result.RepositoryPath ?? string.Empty}");
            Console.WriteLine($"documentationRoot={result.DocumentationRoot ?? string.Empty}");
            if (result.Classification is not null)
            {
                Console.WriteLine(
                    $"classification={result.Classification.Shape};components={result.Classification.Components.Count}");
                foreach (var component in details ? result.Classification.Components : [])
                {
                    Console.WriteLine(
                        $"component={component.Id};root={component.Root};languages={string.Join(',', component.Languages)};" +
                        $"frameworks={string.Join(',', component.Frameworks)};roles={string.Join(',', component.Roles)};" +
                        $"capabilities={string.Join(',', component.Capabilities)};confidence={component.Confidence}");
                    RenderAgentItems($"evidence.{component.Id}", component.Evidence);
                }
            }

            const int starterLimit = 20;
            foreach (var selection in details ? result.StarterSelections.Take(starterLimit) : [])
            {
                Console.WriteLine($"starter={selection.Definition};reason={selection.Reason}");
            }
            if (result.StarterSelections.Count > starterLimit)
            {
                Console.WriteLine($"starter.omitted={result.StarterSelections.Count - starterLimit}");
            }

            RenderAgentItems("createDirectory", result.DirectoriesToCreate);
            RenderAgentItems("createFile", result.FilesToCreate);
            RenderAgentItems("updateFile", result.FilesToUpdate);
            RenderAgentItems("quarantine", result.QuarantinedPaths);
            if (details) RenderAgentItems("retain", result.RetainedPaths);
            RenderAgentItems("warning", result.Warnings);
            RenderAgentItems("collision", result.Collisions);
            RenderAgentItems("error", result.Errors);
            if (result.DocumentationMaintenance is { } maintenance)
            {
                Console.WriteLine($"documentationReady={maintenance.DocumentationReady.ToString().ToLowerInvariant()};" +
                    $"documentationExitCode={maintenance.ExitCode};documentationFindings={maintenance.Diagnostics.Count}");
            }
            return;
        }

        Console.WriteLine($"Repository initialization: {result.Status}");
        if (result.RepositoryPath is not null)
        {
            Console.WriteLine($"Repository: {result.RepositoryPath}");
        }

        if (result.DocumentationRoot is not null)
        {
            Console.WriteLine($"Documentation root: {result.DocumentationRoot}");
        }

        if (result.Classification is not null)
        {
            Console.WriteLine(
                $"Classification: {result.Classification.Shape} ({result.Classification.Components.Count} components)");
            foreach (var component in result.Classification.Components)
            {
                Console.WriteLine(
                    $"Component: {component.Id} [{string.Join(", ", component.Languages)}; " +
                    $"{string.Join(", ", component.Frameworks)}; {string.Join(", ", component.Roles)}]");
                RenderHumanItems("  Evidence", component.Evidence);
            }
        }

        foreach (var selection in result.StarterSelections)
        {
            Console.WriteLine($"Selected starter: {selection.Definition} - {selection.Reason}");
        }

        RenderHumanItems("Create directory", result.DirectoriesToCreate);
        RenderHumanItems("Create file", result.FilesToCreate);
        RenderHumanItems("Update file", result.FilesToUpdate);
        RenderHumanItems("Quarantine", result.QuarantinedPaths);
        RenderHumanItems("Retain", result.RetainedPaths);
        RenderHumanItems("Warning", result.Warnings);
        RenderHumanItems("Collision", result.Collisions);
        RenderHumanItems("Error", result.Errors);
        if (result.DocumentationMaintenance is { } readiness)
        {
            Console.WriteLine(readiness.DocumentationReady
                ? "Documentation is ready for the inspected scope."
                : $"Documentation maintenance has {readiness.Diagnostics.Count} findings. Run cis docs refresh to review them.");
        }

        if (result.ConfirmationRequired)
        {
            Console.WriteLine("No files were changed. Review the plan and rerun with --yes to confirm.");
        }
    }

    private static int EstimateDetailedAgentTokens(RepositoryInitResult result)
    {
        var characters = 400;
        if (result.Classification is not null)
            characters += result.Classification.Components.Sum(component =>
                120 + component.Id.Length + component.Root.Length
                + component.Languages.Sum(x => x.Length) + component.Frameworks.Sum(x => x.Length)
                + component.Roles.Sum(x => x.Length) + component.Capabilities.Sum(x => x.Length)
                + component.Evidence.Sum(x => x.Length + 20));
        characters += result.StarterSelections.Sum(x => x.Definition.Length + x.Reason.Length + 25);
        characters += result.RetainedPaths.Sum(x => x.Length + 10);
        characters += result.FilesToCreate.Concat(result.FilesToUpdate).Concat(result.DirectoriesToCreate)
            .Concat(result.QuarantinedPaths).Concat(result.Warnings).Concat(result.Collisions).Concat(result.Errors)
            .Sum(x => x.Length + 15);
        return Math.Max(1, (int)Math.Ceiling(characters / 4d));
    }

    private static void RenderImport(RepositoryImportResult result, string format)
    {
        if (format == "json")
        {
            Console.WriteLine(JsonSerializer.Serialize(
                result,
                new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    WriteIndented = true,
                }));
            return;
        }

        if (format == "agent")
        {
            Console.WriteLine(
                $"status={result.Status};exitCode={result.ExitCode};applied={result.Applied.ToString().ToLowerInvariant()};" +
                $"confirmationRequired={result.ConfirmationRequired.ToString().ToLowerInvariant()};" +
                $"repositories={result.Repositories.Count}");
            Console.WriteLine($"workspace={result.WorkspacePath ?? string.Empty}");
            Console.WriteLine($"configuration={result.ConfigurationPath ?? string.Empty}");
            foreach (var repository in result.Repositories)
            {
                Console.WriteLine(
                    $"repository={repository.Id};path={NormalizeAgentValue(repository.RepositoryPath)};" +
                    $"documentationRoot={repository.DocumentationRoot};participation={repository.Participation};" +
                    $"relationship={repository.Relationship};components={string.Join(',', repository.ComponentScope)};status={repository.Status}");
                RenderAgentItems($"createFile.{repository.Id}", repository.FilesToCreate);
                RenderAgentItems($"updateFile.{repository.Id}", repository.FilesToUpdate);
            }

            RenderAgentItems("warning", result.Warnings.Select(NormalizeAgentValue));
            RenderAgentItems("collision", result.Collisions.Select(NormalizeAgentValue));
            RenderAgentItems("error", result.Errors.Select(NormalizeAgentValue));
            if (result.MergeReviewHash is not null)
                Console.WriteLine($"mergeReviewHash={result.MergeReviewHash};fileMerges={result.FileMerges.Count}");
            return;
        }

        Console.WriteLine($"Repository import: {result.Status}");
        if (result.MergeReviewHash is not null)
            Console.WriteLine(result.GuidanceMode == "minimal"
                ? $"Review the gap report and file previews with --format json, then apply with --yes --merge-review {result.MergeReviewHash}. Existing directives are preserved."
                : $"Review the guidance proposals and reference inputs with --format json, then supply every reviewed file with --merge-edits <json-file> --yes --merge-review {result.MergeReviewHash}.");
        foreach (var assessment in result.Assessments)
        {
            Console.WriteLine($"Gap inventory: {assessment.RepositoryPath} ({assessment.Inventory.Count} inputs; local topic matching, enforcement unverified)");
            foreach (var item in assessment.Coverage) Console.WriteLine($"  {item.Title}: {item.Status}; {item.Action}");
            Console.WriteLine($"  Follow-up candidates: {assessment.Findings.Count}. Report saved on import to .cis/local/import/report.json.");
        }
        Console.WriteLine($"Workspace: {result.WorkspacePath ?? string.Empty}");
        Console.WriteLine($"Configuration: {result.ConfigurationPath ?? string.Empty}");
        foreach (var repository in result.Repositories)
        {
            Console.WriteLine(
                $"Repository: {repository.Id} [{repository.Status}] {repository.RepositoryPath} " +
                $"(docs: {repository.DocumentationRoot}; participation: {repository.Participation}; " +
                $"relationship: {repository.Relationship}; components: {string.Join(", ", repository.ComponentScope)})");
        }

        RenderHumanItems("Warning", result.Warnings);
        RenderHumanItems("Collision", result.Collisions);
        RenderHumanItems("Error", result.Errors);
        if (result.ConfirmationRequired)
        {
            Console.WriteLine("No files were changed. Review the plan and rerun with --yes to confirm all imports.");
        }
    }

    private static void RenderWorkspace(CisWorkspaceResolution result, string format)
    {
        if (format == "json")
        {
            Console.WriteLine(JsonSerializer.Serialize(
                result,
                new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    WriteIndented = true,
                }));
            return;
        }

        if (format == "agent")
        {
            Console.WriteLine(
                $"status={(result.IsSuccess ? "valid" : "invalid")};exitCode={(result.IsSuccess ? 0 : 2)};" +
                $"repositories={result.Workspace?.Repositories.Count ?? 0}");
            Console.WriteLine($"workspace={result.Workspace?.WorkspacePath ?? string.Empty}");
            Console.WriteLine($"configuration={result.Workspace?.ConfigurationPath ?? string.Empty}");
            Console.WriteLine($"ecosystem={result.Workspace?.Ecosystem?.Id ?? string.Empty};name={NormalizeAgentValue(result.Workspace?.Ecosystem?.Name ?? string.Empty)}");
            Console.WriteLine($"product={result.Workspace?.Product?.Id ?? string.Empty};name={NormalizeAgentValue(result.Workspace?.Product?.Name ?? string.Empty)}");
            foreach (var repository in result.Workspace?.Repositories ?? [])
            {
                Console.WriteLine(
                    $"repository={repository.Id};path={NormalizeAgentValue(repository.RepositoryPath)};" +
                    $"documentationRoot={repository.DocumentationRoot};role={repository.Role};" +
                    $"participation={repository.Participation};relationship={repository.Relationship};" +
                    $"components={string.Join(',', repository.Components)}");
            }

            RenderAgentItems("error", result.Errors.Select(NormalizeAgentValue));
            return;
        }

        Console.WriteLine($"CIS workspace: {(result.IsSuccess ? "valid" : "invalid")}");
        if (result.Workspace is not null)
        {
            Console.WriteLine($"Workspace: {result.Workspace.WorkspacePath}");
            Console.WriteLine($"Ecosystem: {result.Workspace.Ecosystem?.Name} [{result.Workspace.Ecosystem?.Id}]");
            Console.WriteLine($"Product: {result.Workspace.Product?.Name} [{result.Workspace.Product?.Id}]");
            foreach (var repository in result.Workspace.Repositories)
            {
                Console.WriteLine(
                    $"Repository: {repository.Id} - {repository.RepositoryPath} " +
                    $"(docs: {repository.DocumentationRoot}; role: {repository.Role}; " +
                    $"participation: {repository.Participation}; relationship: {repository.Relationship}; " +
                    $"components: {string.Join(", ", repository.Components)})");
            }
        }

        RenderHumanItems("Error", result.Errors);
    }

    private static void RenderDoctor(RepositoryDoctorResult result, string format)
    {
        if (format == "json")
        {
            Console.WriteLine(JsonSerializer.Serialize(
                result,
                new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    WriteIndented = true,
                }));
            return;
        }

        if (format == "agent")
        {
            Console.WriteLine(
                $"status={result.Status};exitCode={result.ExitCode};errors={result.ErrorCount};" +
                $"warnings={result.WarningCount};information={result.InformationCount};" +
                $"initializationStatusCached={result.InitializationStatusCached.ToString().ToLowerInvariant()}");
            Console.WriteLine($"repository={result.RepositoryPath ?? string.Empty}");
            Console.WriteLine($"documentationRoot={result.DocumentationRoot ?? string.Empty}");
            Console.WriteLine(
                $"ollama={result.Ollama.Status};endpoint={NormalizeAgentValue(result.Ollama.Endpoint)};" +
                $"models={string.Join(',', result.Ollama.Models.Select(NormalizeAgentValue))}");
            foreach (var finding in result.Findings)
            {
                Console.WriteLine(
                    $"finding={finding.Code};severity={finding.Severity};category={finding.Category};" +
                    $"fixability={finding.Fixability};message={NormalizeAgentValue(finding.Message)}");
                RenderAgentItems(
                    $"evidence.{finding.Code}",
                    finding.Evidence.Select(NormalizeAgentValue));
                Console.WriteLine(
                    $"suggestedFix.{finding.Code}={NormalizeAgentValue(finding.SuggestedFix)}");
                if (!string.IsNullOrWhiteSpace(finding.FixCommand))
                {
                    Console.WriteLine(
                        $"fixCommand.{finding.Code}={NormalizeAgentValue(finding.FixCommand)}");
                }
            }

            return;
        }

        Console.WriteLine($"Repository doctor: {result.Status}");
        if (result.RepositoryPath is not null)
        {
            Console.WriteLine($"Repository: {result.RepositoryPath}");
        }

        if (result.DocumentationRoot is not null)
        {
            Console.WriteLine($"Documentation root: {result.DocumentationRoot}");
        }

        Console.WriteLine(
            $"Ollama: {result.Ollama.Status} ({result.Ollama.Endpoint})" +
            (result.Ollama.Models.Count > 0
                ? $" - {string.Join(", ", result.Ollama.Models)}"
                : string.Empty));
        Console.WriteLine(
            $"Summary: {result.ErrorCount} error(s), {result.WarningCount} warning(s), " +
            $"{result.InformationCount} information item(s)");
        Console.WriteLine($"Initialization status: {(result.InitializationStatusCached ? "cached" : "recomputed")}");
        foreach (var finding in result.Findings)
        {
            Console.WriteLine();
            Console.WriteLine($"[{finding.Severity.ToUpperInvariant()}] {finding.Code} - {finding.Message}");
            RenderHumanItems("  Evidence", finding.Evidence);
            Console.WriteLine($"  Suggested fix: {finding.SuggestedFix}");
            if (!string.IsNullOrWhiteSpace(finding.FixCommand))
            {
                Console.WriteLine($"  Command: {finding.FixCommand}");
            }
        }
    }

    private static string NormalizeAgentValue(string value)
        => value.Replace('\r', ' ').Replace('\n', ' ').Replace(';', ',').Trim();

    private static void RenderAgentItems(string name, IEnumerable<string> values)
    {
        const int limit = 10;
        var materialized = values.ToArray();
        foreach (var value in materialized.Take(limit))
        {
            Console.WriteLine($"{name}={value}");
        }

        if (materialized.Length > limit)
        {
            Console.WriteLine($"{name}.omitted={materialized.Length - limit}");
        }
    }

    private static void RenderHumanItems(string label, IEnumerable<string> values)
    {
        foreach (var value in values)
        {
            Console.WriteLine($"{label}: {value}");
        }
    }
}
