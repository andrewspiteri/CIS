using Cis.Abstractions;

namespace Cis.Modules.Repository;

/// <summary>Reuses the ownership-aware initializer as a read-only alignment assessment.</summary>
public sealed class EngineeringAlignmentDoctorCheck(RepositoryInitializer initializer) : ICisRepositoryDoctorCheck
{
    private readonly RepositoryInitializer _initializer = initializer ?? throw new ArgumentNullException(nameof(initializer));
    private static readonly HashSet<string> RepositoryGuidanceDocuments = new(StringComparer.FromComparison(CisPathSafety.PlatformComparison))
    {
        "references/module-ownership-map.md",
        "references/repository-profile.md",
        "references/standards-conformance-matrix.md",
        "references/traceability-matrix.md",
        "specs/delivery-and-assurance-spec.md",
        "specs/module-ownership-map-spec.md",
        "specs/system-context-spec.md",
        "specs/technical-intent-spec.md",
        "specs/traceability-matrix-spec.md",
        "standards/agent-interface-standard.md",
        "standards/code-quality-standard.md",
    };

    private static readonly HashSet<string> BackendStarterGuidance = new(StringComparer.FromComparison(CisPathSafety.PlatformComparison))
    {
        "references/configuration-dictionary.md",
        "references/implementation-skill-packs.md",
        "references/package-catalogue.md",
        "specs/configuration-dictionary-spec.md",
        "specs/package-catalogue-spec.md",
        "standards/security-testing-standard.md",
        "standards/testing-standard.md",
    };

    private sealed record StoryScope(string[] Outputs, bool Backend, bool VerifiedNativeUnit = false);

    public EngineeringAlignmentDoctorCheck() : this(new RepositoryInitializer())
    {
    }

    public string Name => "engineering-alignment";

    public IReadOnlyList<CisRepositoryDoctorFinding> Inspect(CisRepositoryContext context) => Inspect(context, null);

    public IReadOnlyList<CisRepositoryDoctorFinding> InspectScopedDocumentationStory(CisRepositoryContext context,
        IReadOnlyList<string> requiredOutputs)
    {
        var outputs = requiredOutputs.Select(path => path.Replace('\\', '/')).ToArray();
        var documentationPrefix = context.DocumentationRoot.TrimEnd('/') + "/";
        var valid = outputs.Length > 0 && outputs.All(path => path.StartsWith(documentationPrefix, CisPathSafety.PlatformComparison)
            && path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
            && CisPathSafety.TryResolveUnderRoot(context.RepositoryPath, path, out var absolute)
            && !CisPathSafety.ContainsReparsePoint(context.RepositoryPath, absolute));
        return Inspect(context, valid ? new StoryScope(outputs, Backend: false) : null);
    }

    public IReadOnlyList<CisRepositoryDoctorFinding> InspectScopedBackendStory(CisRepositoryContext context,
        IReadOnlyList<string> requiredOutputs, bool hasVerifiedNativeUnitWorkflow = false)
    {
        var outputs = requiredOutputs.Select(path => path.Replace('\\', '/')).ToArray();
        if (outputs.Length == 0 || outputs.Any(path => !CisPathSafety.TryResolveUnderRoot(context.RepositoryPath, path, out var absolute)
            || CisPathSafety.ContainsReparsePoint(context.RepositoryPath, absolute)))
            return Inspect(context);
        var projects = new RepositoryClassifier().Classify(context.RepositoryPath).Components
            .Where(component => component.Languages.Contains("csharp", StringComparer.Ordinal)
                && component.Evidence.Any(path => path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        var storyProjects = projects.Where(component => component.Evidence.Any(path =>
                path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) && IsStoryOutput(path, outputs)))
            .Concat(outputs.Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                .Select(path => FindSourceProject(context, path, projects))
                .OfType<RepositoryComponentClassification>())
            .ToArray();
        if (!storyProjects.Any(component => component.Roles.Contains("test-automation", StringComparer.Ordinal))
            || !storyProjects.Any(component => component.Roles.Contains("shared-library", StringComparer.Ordinal)))
            return Inspect(context);
        var hasUnitProfile = hasVerifiedNativeUnitWorkflow && HasActiveStoryTestProfile(context, outputs);
        return Inspect(context, new StoryScope(outputs, Backend: true, VerifiedNativeUnit: hasUnitProfile));
    }

    private static RepositoryComponentClassification? FindSourceProject(CisRepositoryContext context, string path,
        IReadOnlyList<RepositoryComponentClassification> projects)
    {
        if (!IsRegularExistingFile(context, path)) return null;
        var source = Path.GetFullPath(path, context.RepositoryPath);
        // Containing roots form an ancestry chain. Two projects at the closest root leave ownership ambiguous.
        var closest = projects.Where(project =>
                CisPathSafety.TryResolveUnderRoot(context.RepositoryPath, project.Root, out var root, allowRoot: true)
                && CisPathSafety.IsUnderRoot(root, source))
            .GroupBy(project => project.Root, StringComparer.FromComparison(CisPathSafety.PlatformComparison))
            .MaxBy(group => group.Key.Length);
        return closest?.Count() == 1 ? closest.Single() : null;
    }

    private IReadOnlyList<CisRepositoryDoctorFinding> Inspect(CisRepositoryContext context, StoryScope? scope)
    {
        var assessment = new EngineeringAssessmentService().Assess(context, "documentation");
        if (!assessment.Adopted) return [];
        var findings = assessment.Diagnostics.Select(message => Finding("CIS-ENGINEERING-001", message, [], "Review the adopted engineering policy.")).ToList();
        var preview = _initializer.Initialize(new(context.RepositoryPath, context.DocumentationRoot, DryRun: true, Confirmed: false));
        var conflicts = preview.Collisions.Where(collision => !IsUnrelatedGuidanceCollision(collision, context, scope))
            .Concat(preview.Errors).ToArray();
        if (conflicts.Length > 0)
            findings.Add(Finding("CIS-ENGINEERING-002", "Engineering alignment has unresolved reconciliation conflicts.",
                conflicts, "Review the reconciliation preview; preserve human-owned guidance and adopted alternatives."));
        var pending = preview.FilesToCreate.Concat(preview.FilesToUpdate).ToArray();
        if (scope is not null)
        {
            var relevant = pending.Where(path => !IsUnrelatedGuidance(path, context, scope)).ToArray();
            // These are derived alongside the starter artifacts. Preserve standalone state drift, any
            // conflict and all pending changes when there is a relevant file to reconcile.
            if (conflicts.Length == 0 && assessment.Diagnostics.Count == 0 && relevant.Length < pending.Length
                && relevant.All(path => IsGeneratedState(path, context, scope)))
                relevant = [];
            pending = relevant;
        }
        if (pending.Length > 0)
            findings.Add(Finding("CIS-ENGINEERING-003", "Current source or starter definitions require reviewed reconciliation across standards, profiles and skills.",
                pending, "Preview cis repo init with this repository and documentation root, apply authorized updates, then rebuild graph and affected evidence."));
        var profile = Path.Combine(context.DocumentationPath, "references", "repository-profile.md");
        var regularProfile = File.Exists(profile) && (scope?.Backend != true || !CisPathSafety.ContainsReparsePoint(context.RepositoryPath, profile));
        if (regularProfile || scope?.Backend == true)
        {
            var roots = (regularProfile ? ReadComponentRoots(File.ReadAllText(profile)) : [])
                .Select(relative => CisPathSafety.TryResolveUnderRoot(context.RepositoryPath, relative, out var root, allowRoot: true) ? root : null)
                .OfType<string>().ToArray();
            var unowned = new RepositoryClassifier().Classify(context.RepositoryPath).Components
                .Where(component => !roots.Any(root => OwnsComponent(context.RepositoryPath, root, component.Root)))
                .Where(component => scope is null || AffectsStoryOutput(context, component.Root, scope.Outputs))
                .Select(component => component.Id + ": " + component.Root).ToArray();
            if (unowned.Length > 0)
                findings.Add(Finding("CIS-ENGINEERING-004", "Discovered components have no declared ownership root in the repository profile.",
                    unowned, "Review current classification and add the missing component ownership to repository-profile.md; retain intentional custom guidance."));
        }
        return findings;
    }

    private static bool IsUnrelatedGuidanceCollision(string collision, CisRepositoryContext context, StoryScope? scope)
    {
        const string edited = " was edited and also requires a generated update; merge it manually.";
        if (scope is null || !collision.EndsWith(edited, StringComparison.Ordinal)) return false;
        var path = collision[..^edited.Length].Replace('\\', '/');
        if (!scope.Backend) return IsUnrelatedGuidance(path, context, scope);
        var relative = DocumentationRelativePath(path, context);
        if (relative == "references/test-suite-profile.md") return scope.VerifiedNativeUnit;
        return !IsStoryOutput(path, scope.Outputs)
            && relative is "references/repository-profile.md" or "specs/product-intent-spec.md" or "specs/technical-intent-spec.md";
    }

    private static bool IsUnrelatedGuidance(string path, CisRepositoryContext context, StoryScope scope)
    {
        var normalized = path.Replace('\\', '/');
        if (IsStoryOutput(normalized, scope.Outputs)) return false;
        var relative = DocumentationRelativePath(normalized, context);
        if (relative is not null && RepositoryGuidanceDocuments.Contains(relative)
            && (!scope.Backend || !relative.StartsWith("standards/", StringComparison.Ordinal) || !IsRegularExistingFile(context, normalized)))
            return true;
        if (!scope.Backend) return false;

        if (relative is not null && BackendStarterGuidance.Contains(relative)
            && (!relative.StartsWith("standards/", StringComparison.Ordinal) || !IsRegularExistingFile(context, normalized)))
            return true;
        if (relative is "references/security-suite-profile.md" or "workflows/security-verification.md"
            || relative == "workflows/standard-delivery.md" && scope.VerifiedNativeUnit)
            return IsRegularExistingFile(context, normalized);
        if (normalized.StartsWith(".cis/local/examples/", CisPathSafety.PlatformComparison)) return true;
        var generatedProjectGuidance = normalized.StartsWith(".github/instructions/", CisPathSafety.PlatformComparison)
                && normalized.EndsWith("-csharp.instructions.md", CisPathSafety.PlatformComparison)
            || normalized is ".github/skills/cis-add-architecture-tests/SKILL.md"
                or ".github/skills/cis-add-mutation-tests/SKILL.md" or ".github/skills/cis-add-unit-tests/SKILL.md"
                or ".github/skills/cis-dotnet-test/SKILL.md";
        return generatedProjectGuidance && !IsRegularExistingFile(context, normalized);
    }

    private static bool HasActiveStoryTestProfile(CisRepositoryContext context, string[] outputs)
    {
        var relative = context.DocumentationRoot.TrimEnd('/') + "/references/test-suite-profile.md";
        if (!IsStoryOutput(relative, outputs) || !IsRegularExistingFile(context, relative)) return false;
        var path = Path.Combine(context.RepositoryPath, relative);
        if (new FileInfo(path).Length > 1024 * 1024) return false;
        var profile = File.ReadAllText(path);
        return HasValue("type", "test-suite-profile") && HasValue("status", "Active");

        bool HasValue(string key, string expected)
        {
            var value = CisFrontMatter.Read(profile, key);
            return value == expected || value == "\"" + expected + "\"" || value == "'" + expected + "'";
        }
    }

    private static bool IsRegularExistingFile(CisRepositoryContext context, string path)
        => CisPathSafety.TryResolveUnderRoot(context.RepositoryPath, path, out var absolute)
            && File.Exists(absolute) && !CisPathSafety.ContainsReparsePoint(context.RepositoryPath, absolute);

    private static bool IsStoryOutput(string path, string[] outputs)
        => outputs.Contains(path, StringComparer.FromComparison(CisPathSafety.PlatformComparison));

    private static string? DocumentationRelativePath(string path, CisRepositoryContext context)
    {
        var prefix = context.DocumentationRoot.TrimEnd('/') + "/";
        return path.StartsWith(prefix, CisPathSafety.PlatformComparison) ? path[prefix.Length..] : null;
    }

    private static bool IsGeneratedState(string path, CisRepositoryContext context, StoryScope scope)
    {
        var normalized = path.Replace('\\', '/');
        var comparison = CisPathSafety.PlatformComparison;
        if (scope.Backend && IsStoryOutput(normalized, scope.Outputs)) return false;
        if (normalized.Equals(".cis/local/init/scan.json", comparison)) return true;
        var catalogOrManifest = normalized.Equals(context.DocumentationRoot.TrimEnd('/') + "/catalog.yml", comparison)
            || normalized.Equals(".cis/starter-manifest.yml", comparison);
        return catalogOrManifest && (!scope.Backend || IsRegularExistingFile(context, normalized));
    }

    private static bool AffectsStoryOutput(CisRepositoryContext context, string componentRoot, string[] storyOutputs)
    {
        if (!CisPathSafety.TryResolveUnderRoot(context.RepositoryPath, componentRoot, out var root, allowRoot: true))
            return true;
        return storyOutputs.Any(path => !CisPathSafety.TryResolveUnderRoot(context.RepositoryPath, path, out var output)
            || CisPathSafety.IsUnderRoot(root, output, allowRoot: true));
    }

    private static bool OwnsComponent(string repository, string declaredRoot, string componentRoot)
    {
        var componentPath = Path.GetFullPath(Path.Combine(repository, componentRoot));
        // Root-level infrastructure must not silently adopt every project added later.
        if (!CisPathSafety.IsUnderRoot(repository, declaredRoot))
            return CisPathSafety.IsUnderRoot(componentPath, declaredRoot, allowRoot: true);
        return CisPathSafety.IsUnderRoot(declaredRoot, componentPath, allowRoot: true);
    }

    private static IEnumerable<string> ReadComponentRoots(string content)
    {
        var components = new List<(string Id, string Root)>();
        string? id = null;
        var root = string.Empty;
        foreach (var rawLine in content.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n'))
        {
            var line = rawLine.TrimEnd();
            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                if (id is not null) components.Add((id, root));
                id = line[4..].Trim();
                root = string.Empty;
            }
            else if (id is not null && line.StartsWith("- Root:", StringComparison.OrdinalIgnoreCase))
            {
                root = line[7..].Trim();
                if (root.Length >= 2 && root[0] == '`' && root[^1] == '`') root = root[1..^1];
            }
        }
        if (id is not null) components.Add((id, root));
        return components.Where(component => !string.IsNullOrWhiteSpace(component.Id))
            .GroupBy(component => component.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First().Root).Where(value => !string.IsNullOrWhiteSpace(value));
    }

    private static CisRepositoryDoctorFinding Finding(string code, string message, IReadOnlyList<string> evidence, string fix)
        => new(code, "error", "engineering", message, evidence, fix, null, "review-required");
}
