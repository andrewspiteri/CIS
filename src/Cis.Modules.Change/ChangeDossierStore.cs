using System.Globalization;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cis.Abstractions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Cis.Modules.Change;

public sealed partial class ChangeDossierStore : ICisDocumentationChangeScopeReader
{
    private const string CreationInputsFileName = "creation-inputs.json";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly ICisRepositoryContextResolver _resolver;
    private readonly Func<DateTimeOffset> _clock;
    private readonly IReadOnlyList<IChangeReadinessCheck> _readinessChecks;
    private readonly ICisWorkspaceRegistry? _workspaceRegistry;
    private readonly IReadOnlyList<IChangeDocumentApplicabilitySource> _documentApplicabilitySources;
    private readonly Func<ICisDocumentationMaintenance?>? _documentation;

    public ChangeDossierStore(
        ICisRepositoryContextResolver resolver,
        Func<DateTimeOffset>? clock = null,
        IEnumerable<IChangeReadinessCheck>? readinessChecks = null,
        ICisWorkspaceRegistry? workspaceRegistry = null,
        IEnumerable<IChangeDocumentApplicabilitySource>? documentApplicabilitySources = null,
        Func<ICisDocumentationMaintenance?>? documentation = null)
    {
        _resolver = resolver;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _readinessChecks = (readinessChecks ?? []).ToArray();
        _workspaceRegistry = workspaceRegistry;
        _documentApplicabilitySources = (documentApplicabilitySources
            ?? _readinessChecks.OfType<IChangeDocumentApplicabilitySource>()).ToArray();
        _documentation = documentation;
    }

    public ChangeResult Create(ChangeCreateRequest request)
    {
        var resolution = _resolver.Resolve(request.RepositoryPath);
        if (!resolution.IsSuccess || resolution.Context is null)
        {
            return Failure(resolution.Errors);
        }

        if (string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.Outcome))
        {
            return Failure(["Title and outcome are required."]);
        }

        var context = resolution.Context;
        var manifest = ReadGraphManifest(context.RepositoryPath);
        if (manifest is null)
        {
            return Failure(["A built context graph is required. Run `cis graph build` first."]);
        }

        var changesPath = Path.Combine(context.DocumentationPath, "changes");
        var id = string.IsNullOrWhiteSpace(request.RequestedId)
            ? NextId(changesPath)
            : NormalizeRequestedId(request.RequestedId);
        if (id is null)
        {
            return Failure(["The requested change ID must match CIS-0001."]);
        }

        var dossierPath = Path.Combine(changesPath, id);
        if (Directory.Exists(dossierPath))
        {
            return Failure([$"Change dossier already exists: {id}"]);
        }

        var repositoryHead = ReadGitHead(context.RepositoryPath);
        var baselineKind = repositoryHead is null ? "graph" : "git";
        var baseline = repositoryHead ?? manifest.BuildId;
        var relativePath = NormalizePath(Path.GetRelativePath(context.RepositoryPath, dossierPath));
        var roots = request.Roots
            .Where(root => !string.IsNullOrWhiteSpace(root.Id))
            .DistinctBy(root => $"{root.Id}\u001f{root.Kind}", StringComparer.Ordinal)
            .ToArray();
        IReadOnlyList<ChangeRepositoryBaseline> repositoryBaselines;
        try { repositoryBaselines = CaptureRepositoryBaselines(context, baselineKind, baseline); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        { return Failure([$"Cannot retain repository creation inputs: {error.Message}"]); }
        var change = new ChangeDossier(
            id,
            request.Title.Trim(),
            request.Outcome.Trim(),
            "Proposed",
            baselineKind,
            baseline,
            manifest.BuildId,
            context.RepositoryPath,
            context.DocumentationRoot,
            relativePath,
            roots,
            repositoryBaselines);

        try { _ = CatalogWithChangeEntries(context, change, File.ReadAllText(context.CatalogPath), includeProspectiveProposal: true); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        { return Failure([$"Cannot register the new change in the documentation catalog: {error.Message}"]); }

        Directory.CreateDirectory(dossierPath);
        Directory.CreateDirectory(Path.Combine(dossierPath, "agent-tasks"));
        Directory.CreateDirectory(Path.Combine(dossierPath, "assets"));
        WriteNew(Path.Combine(dossierPath, CreationInputsFileName), JsonSerializer.Serialize(change.RepositoryBaselines ?? []));
        WriteNew(Path.Combine(dossierPath, "proposal.md"), RenderProposal(change));
        WriteNew(Path.Combine(dossierPath, "events.jsonl"), string.Empty);
        AppendEvent(change, "change-created", new Dictionary<string, string>
        {
            ["title"] = change.Title,
            ["baseline"] = change.Baseline,
            ["graphBuildId"] = change.GraphBuildId,
        });
        RegisterCatalogEntries(context, change);
        return new ChangeResult("created", change, [change], [], Applied: true);
    }

    public bool IsProportionate(ChangeDossier change)
        => ReadFrontMatter(AbsoluteDossierFile(change, "proposal.md"))
            .TryGetValue("record_format", out var format) && format == "proportionate";

    public void RegisterExistingDocuments(ChangeDossier change)
    {
        var context = _resolver.Resolve(change.RepositoryPath).Context;
        if (context is not null) RegisterCatalogEntries(context, change);
    }

    public ChangeDocumentApplicability DocumentApplicability(ChangeDossier change,
        bool? visualUi = null, bool? manualTestCatalogue = null, bool supersedesAuthorization = false)
    {
        var context = _resolver.Resolve(change.RepositoryPath).Context;
        CisOutcomeAuthorization? authority;
        try { authority = context is null || supersedesAuthorization ? null : CisOutcomeAuthority.Read(context, change.Id); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        { return new(null, false, [$"Cannot establish document applicability from the retained outcome authorization: {error.Message}"]); }
        var declaredVisualUi = authority?.Request.VisualUi;
        var conflictsWithAuthority = visualUi.HasValue && declaredVisualUi.HasValue && visualUi != declaredVisualUi;
        visualUi ??= authority?.Request.VisualUi;
        manualTestCatalogue = manualTestCatalogue == true || authority?.Request.ManualTestCatalogue == true;
        var sources = _documentApplicabilitySources.Select(source => source.DocumentApplicability(change.RepositoryPath))
            .Where(source => source.Applicable).ToArray();
        List<string> errors = visualUi == false ? [] : sources.SelectMany(source => source.Errors).ToList();
        if (conflictsWithAuthority)
            errors.Add("Clarify visual UI applicability that conflicts with the authorized outcome before continuing.");
        var values = sources.Where(source => source.VisualUi.HasValue).Select(source => source.VisualUi!.Value).Distinct().ToArray();
        if (values.Length > 1)
            errors.Add("Clarify conflicting approved visual UI applicability sources before continuing.");
        if (visualUi == true && values.Contains(false))
            errors.Add("The declared visual UI outcome conflicts with accepted no-UI scope. Review that scope change explicitly.");
        return new(visualUi ?? (values.Length == 1 ? values[0] : null), manualTestCatalogue ?? false,
            errors.Distinct(StringComparer.Ordinal).ToArray());
    }

    public IReadOnlyList<string> EnsureApplicableDocuments(ChangeDossier change,
        bool? visualUi = null, bool? manualTestCatalogue = null)
    {
        var applicability = DocumentApplicability(change, visualUi, manualTestCatalogue);
        if (applicability.Errors.Count > 0) return applicability.Errors;
        if (applicability.VisualUi == true)
        {
            Ensure("wireframes.md", RenderEmptyWireframes(change));
            Ensure("design.md", RenderEmptyDesign(change));
        }
        if (applicability.ManualTestCatalogue)
        {
            Ensure("test-cases.md", RenderEmptyManualTestCases(change));
            Ensure("test-cases.csv", RenderEmptyManualTestCasesCsv());
        }
        RegisterExistingDocuments(change);
        return [];

        void Ensure(string name, string content)
        {
            var path = AbsoluteDossierFile(change, name);
            if (!File.Exists(path)) WriteNew(path, content);
        }
    }

    public ChangeResult List(string repositoryPath)
    {
        var resolution = _resolver.Resolve(repositoryPath);
        if (!resolution.IsSuccess || resolution.Context is null)
        {
            return Failure(resolution.Errors);
        }

        var changesPath = Path.Combine(resolution.Context.DocumentationPath, "changes");
        var changes = Directory.Exists(changesPath)
            ? Directory.EnumerateDirectories(changesPath, "CIS-*", SearchOption.TopDirectoryOnly)
                .Select(path => Read(repositoryPath, Path.GetFileName(path)))
                .Where(change => change is not null)
                .Cast<ChangeDossier>()
                .OrderBy(change => change.Id, StringComparer.Ordinal)
                .ToArray()
            : [];
        return new ChangeResult("listed", null, changes, [], Applied: false);
    }

    public ChangeDossier? Read(string repositoryPath, string changeId)
    {
        var resolution = _resolver.Resolve(repositoryPath);
        if (!resolution.IsSuccess || resolution.Context is null || !ChangeIdPattern().IsMatch(changeId))
        {
            return null;
        }

        var proposalPath = Path.Combine(
            resolution.Context.DocumentationPath,
            "changes",
            changeId,
            "proposal.md");
        if (!File.Exists(proposalPath) || CisPathSafety.ContainsReparsePoint(resolution.Context.RepositoryPath, proposalPath))
        {
            return null;
        }

        var metadata = ReadFrontMatter(proposalPath);
        if (!metadata.TryGetValue("change_id", out var id)
            || !string.Equals(id, changeId, StringComparison.OrdinalIgnoreCase)
            || !metadata.TryGetValue("title", out var title)
            || !metadata.TryGetValue("outcome", out var outcome)
            || !metadata.TryGetValue("status", out var status)
            || !metadata.TryGetValue("baseline_kind", out var baselineKind)
            || !metadata.TryGetValue("baseline", out var baseline)
            || !metadata.TryGetValue("graph_build_id", out var graphBuildId))
        {
            return null;
        }

        var roots = Array.Empty<ChangeRoot>();
        if (metadata.TryGetValue("impact_roots", out var rootsJson))
        {
            try
            {
                roots = JsonSerializer.Deserialize<ChangeRoot[]>(rootsJson, JsonOptions) ?? [];
            }
            catch (JsonException)
            {
                return null;
            }
        }

        var repositoryBaselines = Array.Empty<ChangeRepositoryBaseline>();
        if (metadata.TryGetValue("repository_baselines_path", out var inputsPath))
        {
            try
            {
                if (inputsPath != CreationInputsFileName
                    || !metadata.TryGetValue("repository_baselines_sha256", out var expectedDigest)) return null;
                var path = Path.Combine(Path.GetDirectoryName(proposalPath)!, CreationInputsFileName);
                if (CisPathSafety.ContainsReparsePoint(resolution.Context.RepositoryPath, path)) return null;
                var bytes = File.ReadAllBytes(path);
                if (CreationInputsDigest(bytes) != expectedDigest) return null;
                repositoryBaselines = JsonSerializer.Deserialize<ChangeRepositoryBaseline[]>(bytes, JsonOptions) ?? [];
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
            { return null; }
        }
        else if (metadata.TryGetValue("repository_baselines", out var baselinesJson))
        {
            try
            {
                repositoryBaselines = JsonSerializer.Deserialize<ChangeRepositoryBaseline[]>(baselinesJson, JsonOptions) ?? [];
            }
            catch (JsonException)
            {
                return null;
            }
        }

        var dossierPath = Path.GetDirectoryName(proposalPath)!;
        return new ChangeDossier(
            id,
            title,
            outcome,
            status,
            baselineKind,
            baseline,
            graphBuildId,
            resolution.Context.RepositoryPath,
            resolution.Context.DocumentationRoot,
            NormalizePath(Path.GetRelativePath(resolution.Context.RepositoryPath, dossierPath)),
            roots,
            repositoryBaselines);
    }

    public ChangeResult Close(string repositoryPath, string changeId)
    {
        var change = Read(repositoryPath, changeId);
        if (change is null)
        {
            return Failure([$"Change dossier was not found or is invalid: {changeId}"]);
        }

        if (string.Equals(change.Status, "Closed", StringComparison.OrdinalIgnoreCase))
        {
            return new ChangeResult("unchanged", change, [change], [], Applied: false);
        }

        if (_documentation?.Invoke() is { } documentation)
        {
            var workspaceScoped = change.RepositoryBaselines is { Count: > 1 }
                || File.Exists(Path.Combine(change.RepositoryPath, ".cis/workspace.yml"));
            var report = workspaceScoped
                ? documentation.CheckWorkspacePublication(change.RepositoryPath, change.Id)
                : documentation.Check(change.RepositoryPath, change.BaselineKind == "git" ? change.Baseline : null, change.Id);
            var errors = CisDocumentationCompletion.BlockingErrors(report);
            if (errors.Count > 0) return new ChangeResult("blocked", change, [change], errors, Applied: false);
        }

        var proposalPath = AbsoluteDossierFile(change, "proposal.md");
        var content = File.ReadAllText(proposalPath);
        File.WriteAllText(proposalPath, ReplaceFrontMatterValue(content, "status", "Closed"));
        var closed = change with { Status = "Closed" };
        AppendEvent(closed, "change-closed", new Dictionary<string, string>());
        return new ChangeResult("closed", closed, [closed], [], Applied: true);
    }

    public ChangeResult Rebaseline(ChangeRebaselineRequest request)
    {
        var change = Read(request.RepositoryPath, request.ChangeId);
        if (change is null)
            return Failure([$"Change dossier was not found or is invalid: {request.ChangeId}"]);
        if (string.Equals(change.Status, "Closed", StringComparison.OrdinalIgnoreCase))
            return Failure(["A closed change cannot be rebaselined."]);
        if (string.IsNullOrWhiteSpace(request.Actor) || string.IsNullOrWhiteSpace(request.Reason))
            return Failure(["Actor and reason are required for an audited rebaseline."]);

        var impactPath = AbsoluteDossierFile(change, "impact.md");
        var planPath = AbsoluteDossierFile(change, "plan.md");
        var impact = File.Exists(impactPath) ? File.ReadAllText(impactPath) : string.Empty;
        var plan = File.Exists(planPath) ? File.ReadAllText(planPath) : string.Empty;
        var impactFindingStates = Regex.Matches(
                impact,
                @"(?m)^\|\s*IMPACT-[^|]+\|.*$",
                RegexOptions.CultureInvariant,
                TimeSpan.FromSeconds(1))
            .Select(match => match.Value.Split('|').Select(cell => cell.Trim()).ToArray())
            .Where(cells => cells.Length >= 6)
            .Select(cells => cells[5])
            .ToArray();
        var hasReviewedImpact = impactFindingStates.Any(state =>
            !string.Equals(state, "proposed", StringComparison.OrdinalIgnoreCase));
        if (hasReviewedImpact
            || Regex.IsMatch(plan, @"(?m)^\|\s*WORK-\d+\s*\|", RegexOptions.CultureInvariant,
                TimeSpan.FromSeconds(1)))
            return Failure([
                "Safe rebaseline is limited to a dossier with no reviewed impact findings or generated work items. " +
                "Unreviewed proposed findings may be regenerated, but accepted, rejected, deferred, or planned evidence must be preserved by creating a new change or explicitly revising scope instead.",
            ]);

        var manifest = ReadGraphManifest(change.RepositoryPath);
        if (manifest is null)
            return Failure(["A built context graph is required. Run `cis graph build` first."]);
        var repositoryHead = ReadGitHead(change.RepositoryPath);
        var baselineKind = repositoryHead is null ? "graph" : "git";
        var baseline = repositoryHead ?? manifest.BuildId;
        var repositoryContext = _resolver.Resolve(change.RepositoryPath).Context!;
        IReadOnlyList<ChangeRepositoryBaseline> repositoryBaselines;
        try { repositoryBaselines = CaptureRepositoryBaselines(repositoryContext, baselineKind, baseline); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        { return Failure([$"Cannot retain repository creation inputs: {error.Message}"]); }
        if (string.Equals(change.BaselineKind, baselineKind, StringComparison.Ordinal)
            && string.Equals(change.Baseline, baseline, StringComparison.Ordinal)
            && string.Equals(change.GraphBuildId, manifest.BuildId, StringComparison.Ordinal))
            return new ChangeResult("unchanged", change, [change], [], Applied: false);

        var proposalPath = AbsoluteDossierFile(change, "proposal.md");
        var proposal = File.ReadAllText(proposalPath);
        proposal = ReplaceFrontMatterValue(proposal, "baseline_kind", baselineKind);
        proposal = ReplaceFrontMatterValue(proposal, "baseline", baseline);
        proposal = ReplaceFrontMatterValue(proposal, "graph_build_id", manifest.BuildId);
        if (ReadFrontMatter(proposalPath).ContainsKey("repository_baselines_path"))
        {
            var content = JsonSerializer.Serialize(repositoryBaselines);
            File.WriteAllText(AbsoluteDossierFile(change, CreationInputsFileName), content, new UTF8Encoding(false));
            proposal = ReplaceFrontMatterValue(proposal, "repository_baselines_sha256", CreationInputsDigest(Encoding.UTF8.GetBytes(content)));
        }
        else proposal = ReplaceFrontMatterValue(proposal, "repository_baselines", JsonSerializer.Serialize(repositoryBaselines));
        File.WriteAllText(proposalPath, proposal);

        var updated = change with
        {
            BaselineKind = baselineKind,
            Baseline = baseline,
            GraphBuildId = manifest.BuildId,
            RepositoryBaselines = repositoryBaselines,
        };
        if (File.Exists(impactPath))
        {
            File.WriteAllText(
                impactPath,
                impactFindingStates.Length > 0
                    ? RenderEmptyImpact(updated)
                    : ReplaceFrontMatterValue(impact, "graph_build_id", manifest.BuildId));
        }
        if (File.Exists(planPath))
            File.WriteAllText(planPath, ReplaceFrontMatterValue(plan, "graph_build_id", manifest.BuildId));

        AppendEvent(updated, "change-rebaselined", new Dictionary<string, string>
        {
            ["actor"] = request.Actor.Trim(),
            ["reason"] = request.Reason.Trim(),
            ["previousBaseline"] = change.Baseline,
            ["previousGraphBuildId"] = change.GraphBuildId,
            ["baseline"] = baseline,
            ["graphBuildId"] = manifest.BuildId,
            ["discardedProposedFindings"] = impactFindingStates.Length.ToString(CultureInfo.InvariantCulture),
            ["previousImpactSha256"] = Sha256(impact),
        });
        return new ChangeResult("rebaselined", updated, [updated], [], Applied: true);
    }

    private static string Sha256(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    public string DossierFile(ChangeDossier change, string fileName)
        => AbsoluteDossierFile(change, fileName);

    public void AppendEvent(ChangeDossier change, string eventType, IReadOnlyDictionary<string, string> data)
    {
        var eventPath = AbsoluteDossierFile(change, "events.jsonl");
        var item = new
        {
            timestamp = _clock().ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            changeId = change.Id,
            type = eventType,
            data,
        };
        File.AppendAllText(eventPath, JsonSerializer.Serialize(item) + Environment.NewLine);
    }

    private static CisGraphManifest? ReadGraphManifest(string repositoryPath)
    {
        var manifestPath = Path.Combine(repositoryPath, ".cis", "local", "graph", "manifest.json");
        if (!File.Exists(manifestPath))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<CisGraphManifest>(File.ReadAllText(manifestPath), JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? NormalizeRequestedId(string? requested)
    {
        if (string.IsNullOrWhiteSpace(requested))
        {
            return null;
        }

        var value = requested.Trim().ToUpperInvariant();
        return ChangeIdPattern().IsMatch(value) ? value : null;
    }

    private static string NextId(string changesPath)
    {
        var maximum = Directory.Exists(changesPath)
            ? Directory.EnumerateDirectories(changesPath, "CIS-*", SearchOption.TopDirectoryOnly)
                .Select(Path.GetFileName)
                .Where(name => name is not null && ChangeIdPattern().IsMatch(name))
                .Select(name => int.Parse(name![4..], CultureInfo.InvariantCulture))
                .DefaultIfEmpty(0)
                .Max()
            : 0;
        return $"CIS-{maximum + 1:0000}";
    }

    private static string RenderProposal(ChangeDossier change)
    {
        var rootsJson = JsonSerializer.Serialize(change.Roots);
        var builder = new StringBuilder();
        builder.AppendLine("---");
        builder.AppendLine($"title: {Yaml(change.Title)}");
        builder.AppendLine("type: change-proposal");
        builder.AppendLine("record_format: proportionate");
        builder.AppendLine($"status: {change.Status}");
        builder.AppendLine($"change_id: {change.Id}");
        builder.AppendLine($"outcome: {Yaml(change.Outcome)}");
        builder.AppendLine($"baseline_kind: {change.BaselineKind}");
        builder.AppendLine($"baseline: {Yaml(change.Baseline)}");
        builder.AppendLine($"graph_build_id: {Yaml(change.GraphBuildId)}");
        builder.AppendLine($"impact_roots: {Yaml(rootsJson)}");
        builder.AppendLine($"repository_baselines_path: {CreationInputsFileName}");
        builder.AppendLine($"repository_baselines_sha256: {Yaml(CreationInputsDigest(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(change.RepositoryBaselines ?? []))))}");
        builder.AppendLine("authority: proposed");
        builder.AppendLine("---");
        builder.AppendLine();
        builder.AppendLine($"# {change.Id}: {change.Title}");
        builder.AppendLine();
        builder.AppendLine("## Outcome");
        builder.AppendLine();
        builder.AppendLine(change.Outcome);
        builder.AppendLine();
        builder.AppendLine("## Impact roots");
        builder.AppendLine();
        if (change.Roots.Count == 0)
        {
            builder.AppendLine("No roots declared. Supply roots to `cis impact analyse`.");
        }
        else
        {
            foreach (var root in change.Roots)
            {
                builder.AppendLine($"- `{root.Id}` ({root.Kind ?? "any kind"})");
            }
        }

        builder.AppendLine();
        builder.AppendLine("## Constraints");
        builder.AppendLine();
        builder.AppendLine("- Necessary tasks and supporting work derive from the recorded outcome authorization.");
        builder.AppendLine("- Changes outside its scope or overall limits require a specific decision.");
        builder.AppendLine();
        builder.AppendLine("## Acceptance criteria");
        builder.AppendLine();
        builder.AppendLine("- TODO: define outcome-level acceptance criteria before plan approval.");
        return builder.ToString();
    }

    private IReadOnlyList<ChangeRepositoryBaseline> CaptureRepositoryBaselines(
        CisRepositoryContext context,
        string authorityBaselineKind,
        string authorityBaseline)
    {
        var resolution = _workspaceRegistry?.Resolve(context.RepositoryPath);
        if (resolution is { IsSuccess: false } && File.Exists(Path.Combine(context.RepositoryPath, ".cis/workspace.yml")))
            throw new InvalidDataException("Cannot resolve creation scope: " + string.Join("; ", resolution.Errors));
        var repositories = resolution?.Workspace?.Repositories
            ?? [new CisWorkspaceRepository(context.RepositoryId, context.RepositoryPath, context.DocumentationRoot, "authority")];
        var baselines = new List<ChangeRepositoryBaseline>();
        foreach (var repository in repositories.Where(item => item.IsProductOwned).OrderBy(item => item.Id, StringComparer.Ordinal))
        {
            var nestedRoots = repositories.Where(other => CisPathSafety.IsUnderRoot(repository.RepositoryPath, other.RepositoryPath))
                .Select(other => other.RepositoryPath).ToArray();
            var head = ReadGitHead(repository.RepositoryPath);
            if (head is not null)
            {
                baselines.Add(new ChangeRepositoryBaseline(
                    repository.Id,
                    "git",
                    head,
                    CaptureWorkingTree(repository.RepositoryPath, head, nestedRoots)));
                continue;
            }

            var isAuthority = string.Equals(repository.Id, context.RepositoryId, StringComparison.Ordinal);
            var graph = ReadGraphManifest(repository.RepositoryPath);
            if (!isAuthority && graph is null)
                throw new InvalidDataException($"Build the participant graph before creating a change: {repository.Id}");
            var participantContext = _resolver.Resolve(repository.RepositoryPath).Context
                ?? throw new InvalidDataException($"Repository context is unavailable: {repository.Id}");
            baselines.Add(new ChangeRepositoryBaseline(repository.Id,
                isAuthority ? authorityBaselineKind : "graph", isAuthority ? authorityBaseline : graph!.BuildId,
                CreationInputs: CisExecutionIdentity.CaptureInputs(participantContext, includeDossiers: true, excludedRepositoryRoots: nestedRoots,
                    retainDocumentation: isAuthority)));
        }

        return baselines;
    }

    private static IReadOnlyList<ChangeRepositoryWorkingFile> CaptureWorkingTree(string repositoryPath, string baseline, IReadOnlyList<string> nestedRoots)
    {
        if (!TryGit(repositoryPath, ["diff", "--name-status", "--find-renames", "-z", baseline], out var tracked)
            || !TryGit(repositoryPath, ["ls-files", "--others", "--exclude-standard", "-z"], out var untracked))
            throw new InvalidDataException("Cannot retain a complete Git creation inventory.");

        var files = CisGitChangeScope.Read(tracked, Included)
            .Select(change => WorkingFile(repositoryPath, change.Status, change.Path))
            .Concat(untracked.Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Where(Included)
                .Select(path => WorkingFile(repositoryPath, "??", path)))
            .Where(file => !file.Path.StartsWith(".cis/local/", StringComparison.OrdinalIgnoreCase))
            .DistinctBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
            .OrderBy(file => file.Path, StringComparer.Ordinal)
            .ToArray();
        return files;

        bool Included(string path) => !path.Replace('\\', '/').StartsWith(".cis/local/", StringComparison.OrdinalIgnoreCase)
            && !nestedRoots.Any(nested => CisPathSafety.IsUnderRoot(nested, Path.Combine(repositoryPath, path), allowRoot: true));
    }

    private static ChangeRepositoryWorkingFile WorkingFile(string repositoryPath, string status, string path)
    {
        var normalized = path.Replace('\\', '/');
        var absolute = Path.Combine(repositoryPath, normalized.Replace('/', Path.DirectorySeparatorChar));
        var digest = File.Exists(absolute)
            ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(absolute))).ToLowerInvariant()
            : "missing";
        return new(status, normalized, digest);
    }

    private static bool TryGit(string repositoryPath, IReadOnlyList<string> arguments, out string output)
    {
        output = string.Empty;
        try
        {
            var start = new ProcessStartInfo("git") { WorkingDirectory = repositoryPath };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            var result = CisProcessSafety.Run(start, TimeSpan.FromSeconds(30));
            output = result.StandardOutput;
            return !result.TimedOut && !result.OutputTruncated && result.ExitCode == 0;
        }
        catch (Exception exception) when (exception is IOException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static string? ReadGitHead(string repositoryPath)
    {
        if (!File.Exists(Path.Combine(repositoryPath, ".git")) && !Directory.Exists(Path.Combine(repositoryPath, ".git")))
            return null;
        try
        {
            var start = new ProcessStartInfo("git") { WorkingDirectory = repositoryPath };
            start.ArgumentList.Add("rev-parse");
            start.ArgumentList.Add("HEAD");
            var result = CisProcessSafety.Run(start, TimeSpan.FromSeconds(10));
            var output = result.StandardOutput.Trim();
            return !result.TimedOut && result.ExitCode == 0 && output.Length > 0 ? output : null;
        }
        catch (Exception exception) when (exception is IOException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static string RenderEmptyImpact(ChangeDossier change)
        => $"""
---
title: {Yaml(change.Id + " impact analysis")}
type: impact-analysis
status: Draft
change_id: {change.Id}
graph_build_id: {Yaml(change.GraphBuildId)}
authority: human-reviewed
---

# Impact analysis

## Findings

| ID | Category | Target | Label | State | Confidence | Evidence | Rationale | Review reason |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |

## Coverage

Run `cis impact completeness {change.Id}` for the current coverage result.
""";

    private static string RenderEmptyDecisions(ChangeDossier change)
        => $"""
---
title: {Yaml(change.Id + " decisions")}
type: change-decisions
status: Draft
change_id: {change.Id}
authority: human-reviewed
---

# Decisions

| ID | Category | Question | Blocking | Required before | Status | Options | Resolution | Rationale | Evidence | Promoted ADR |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
""";

    private static string RenderEmptyPlan(ChangeDossier change)
        => $"""
---
title: {Yaml(change.Id + " delivery plan")}
type: delivery-plan
status: NotBuilt
change_id: {change.Id}
graph_build_id: {Yaml(change.GraphBuildId)}
authority: human-approved
---

# Delivery plan

Run `cis plan build {change.Id}` after reviewing impact findings.
""";

    private static string RenderEmptyVerification(ChangeDossier change)
        => $"""
---
title: {Yaml(change.Id + " verification evidence")}
type: verification-record
status: Draft
change_id: {change.Id}
authority: human-reviewed
---

# Verification evidence

Record exact commands, artifacts, results, blockers, deferrals, coverage, and
independent-assurance findings as agent tasks are completed.

| Task ID | Check | Command or artifact | Result | Notes |
| --- | --- | --- | --- | --- |
""";

    private static string RenderEmptyManualTestCases(ChangeDossier change)
        => $"""
---
title: {Yaml(change.Id + " manual test cases")}
type: manual-test-cases
status: NotGenerated
change_id: {change.Id}
test_case_count: 0
automated_test_case_count: 0
automation_pending_count: 0
csv_path: test-cases.csv
generation: deterministic
authority: derived
---

# Manual test cases

Run `cis plan import-spec {change.Id} --file <feature-specification>` or
`cis plan derive {change.Id} --file <approved-feature-specification>` to generate
the human-readable catalogue and synchronized CSV import projection.
""";

    private static string RenderEmptyManualTestCasesCsv()
        => "\"ID\",\"Title\",\"Section\",\"Priority\",\"Type\",\"Preconditions\",\"Steps\",\"Expected Result\",\"References\",\"Frontend Type\",\"Automation Status\",\"Automated Test References\"\r\n";

    private static string RenderEmptyWireframes(ChangeDossier change)
        => $"""
---
title: {Yaml(change.Id + " textual wireframes")}
type: textual-wireframes
status: Draft
change_id: {change.Id}
approval_status: NotReviewed
authority: human-reviewed
---

# Textual wireframes

Use one screen section per screen or materially different state. Every action must
record its availability, result, destination path, destination screen, and denied or
failure behavior. Visual design remains blocked until this behavioral/navigation
contract is approved.

## Screen inventory

| Screen ID | Frontend type | Name | Route/path | Platform | Actors/access | Entry points | Purpose |
| --- | --- | --- | --- | --- | --- | --- | --- |

## Screen definitions

### TODO-SCREEN-ID: TODO screen name

#### Description

TODO: Describe shell/navigation context, visible regions, fields, controls, states,
responsive behavior, and accessibility intent in reading order.

#### Actions and paths

| Action ID | Label/control | Available when | User action | Result/side effect | Destination path | Destination screen | Failure/denied behavior |
| --- | --- | --- | --- | --- | --- | --- | --- |

#### States

- [ ] Primary/populated
- [ ] Empty
- [ ] Loading/pending
- [ ] Validation failure
- [ ] Error and recovery
- [ ] Permission denied
- [ ] Lifecycle/read-only/archived
- [ ] Destructive confirmation/result
- [ ] Responsive/platform variants
- [ ] Accessibility behavior

## Journey and requirement coverage

| Requirement/exclusion | Screen IDs | Action IDs | States | Notes |
| --- | --- | --- | --- | --- |

## Approval decision

| Decision | Reviewer | Date | Wireframe SHA-256 | Rationale |
| --- | --- | --- | --- | --- |
| Not reviewed | TODO | TODO | TODO | TODO |
""";

    private static string RenderEmptyDesign(ChangeDossier change)
        => $"""
---
title: {Yaml(change.Id + " design approval")}
type: design-approval
status: Draft
change_id: {change.Id}
approval_status: NotReviewed
gate_status: Inactive
authority: human-reviewed
---

# Design approval

For UI-bearing work, a completed renderer and PNG pack set `gate_status` to
`PausedForReview`. All non-review work stops until an explicit approval sets the gate
to `Approved`. Rejection keeps the global pause active and permits only wireframe and
design revision.

## Inputs and renderer

| Wireframe path | Wireframe SHA-256 | Guideline path | Guideline SHA-256 | Renderer path | Renderer SHA-256 | Node | Sharp | libvips |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |

## Application shell and component templates

## Frontend surface coverage

| Frontend type | Screen IDs | Shell/context | Status |
| --- | --- | --- | --- |

| Template ID | Version | Kind | Source | Purpose | Status |
| --- | --- | --- | --- | --- | --- |

## Required states

- [ ] Primary flow
- [ ] Empty state
- [ ] Loading state
- [ ] Error state
- [ ] Permission-denied state
- [ ] Responsive states
- [ ] Relevant workflow and lifecycle states
- [ ] Accessibility intent

## Reused approved PNGs

These exact PNGs remain owned by their approved source change. CIS verifies the source
approval digests and current file hashes before rendering or approving this pack.

| Target screen ID | Frontend type | Source change | Source screen ID | State | Viewport | Path | Compatibility | Dimensions | SHA-256 | Source wireframe approval SHA-256 | Source wireframe content SHA-256 | Source renderer SHA-256 | Source manifest SHA-256 | Reason |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |

## PNG manifest

| Screen ID | Frontend type | State | Viewport | Path | Dimensions | SHA-256 | Render validation | Status |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |

## Guideline conformance and deviations

| Rule/token | Renderer mapping | Result | Deviation approval |
| --- | --- | --- | --- |

## Rejected revisions

Rejected PNG files are removed. Preserve their manifest hashes and review evidence.

| Renderer revision/digest | PNG hashes | Reviewer | Date | Findings | Rationale |
| --- | --- | --- | --- | --- | --- |

## Approval decision

| Decision | Reviewer | Date | Wireframe SHA-256 | Renderer SHA-256 | PNG manifest SHA-256 | Rationale |
| --- | --- | --- | --- | --- | --- | --- |
| Not reviewed | TODO | TODO | TODO | TODO | TODO | TODO |
""";

    private static void RegisterCatalogEntries(CisRepositoryContext context, ChangeDossier change)
    {
        var catalog = File.ReadAllText(context.CatalogPath);
        var updated = CatalogWithChangeEntries(context, change, catalog);
        if (updated != catalog) File.WriteAllText(context.CatalogPath, updated);
    }

    private static string CatalogWithChangeEntries(CisRepositoryContext context, ChangeDossier change, string catalog,
        bool includeProspectiveProposal = false, string? onlyPath = null)
    {
        var known = CatalogRegistrations(catalog);
        var additions = new StringBuilder();
        foreach (var (file, type, suffix) in new[]
        {
            ("proposal.md", "change-proposal", "proposal"),
            ("impact.md", "impact-analysis", "impact"),
            ("decisions.md", "change-decisions", "decisions"),
            ("plan.md", "delivery-plan", "plan"),
            ("wireframes.md", "textual-wireframes", "wireframes"),
            ("design.md", "design-approval", "design"),
            ("test-cases.md", "manual-test-cases", "manual-test-cases"),
            ("verification.md", "verification-record", "verification"),
        })
        {
            var path = $"{change.RelativePath}/{file}";
            if (onlyPath is not null && onlyPath != path
                || !(includeProspectiveProposal && file == "proposal.md") && !File.Exists(AbsoluteDossierFile(change, file)))
                continue;
            var stableId = $"{context.RepositoryId}:change:{change.Id.ToLowerInvariant()}:{suffix}";
            var existing = known.Where(item => item.Id.Equals(stableId, StringComparison.OrdinalIgnoreCase)
                || item.Path.Equals(path, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (existing.Length != 0)
            {
                if (existing.Length != 1 || !existing[0].Id.Equals(stableId, StringComparison.OrdinalIgnoreCase)
                    || !existing[0].Path.Equals(path, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"The catalog has a conflicting registration for {stableId}.");
                continue;
            }

            additions.AppendLine($"  - id: {stableId}");
            additions.AppendLine($"    path: {path}");
            additions.AppendLine($"    type: {type}");
            additions.AppendLine("    status: draft");
            additions.AppendLine("    authority: canonical");
        }

        if (additions.Length > 0)
        {
            var newline = catalog.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var rows = additions.ToString().ReplaceLineEndings(newline);
            var emptyDocuments = EmptyCatalogDocuments().Match(catalog);
            return emptyDocuments.Success
                ? catalog[..emptyDocuments.Index] + "documents:" + emptyDocuments.Groups["comment"].Value + newline
                    + rows + catalog[(emptyDocuments.Index + emptyDocuments.Length)..]
                : catalog + (catalog.EndsWith('\n') ? string.Empty : newline) + rows;
        }
        return catalog;
    }

    private static IReadOnlyList<(string Id, string Path)> CatalogRegistrations(string catalog)
    {
        try
        {
            using var reader = new StringReader(catalog);
            var yaml = new YamlStream();
            yaml.Load(reader);
            if (yaml.Documents.Count != 1 || yaml.Documents[0].RootNode is not YamlMappingNode root
                || !root.Children.TryGetValue(new YamlScalarNode("documents"), out var documents))
                throw new InvalidDataException("The documentation catalog has no documents list.");
            if (documents is YamlScalarNode { Value: null or "" }) return [];
            if (documents is not YamlSequenceNode entries)
                throw new InvalidDataException("The documentation catalog documents value must be a sequence.");
            return entries.Children.OfType<YamlMappingNode>()
                .Select(entry => (Scalar(entry, "id"), Scalar(entry, "path").Replace('\\', '/'))).ToArray();
        }
        catch (YamlException exception) { throw new InvalidDataException("The documentation catalog is invalid YAML.", exception); }

        static string Scalar(YamlMappingNode node, string key)
            => node.Children.TryGetValue(new YamlScalarNode(key), out var field) && field is YamlScalarNode { Value: { } value }
                ? value.Trim() : "";
    }

    [GeneratedRegex(@"(?m)^documents:[ \t]*\[[ \t]*\](?<comment>[ \t]+#[^\r\n]*)?[ \t]*(?:\r?\n|\z)", RegexOptions.CultureInvariant)]
    private static partial Regex EmptyCatalogDocuments();

    private static Dictionary<string, string> ReadFrontMatter(string path)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var lines = File.ReadAllLines(path);
        if (lines.Length == 0 || lines[0] != "---")
        {
            return values;
        }

        foreach (var line in lines.Skip(1).TakeWhile(line => line != "---"))
        {
            var separator = line.IndexOf(':');
            if (separator <= 0)
            {
                continue;
            }

            var key = line[..separator].Trim();
            var raw = line[(separator + 1)..].Trim();
            values[key] = Unquote(raw);
        }

        return values;
    }

    private static string ReplaceFrontMatterValue(string content, string key, string value)
        => Regex.Replace(
            content,
            $"(?m)^{Regex.Escape(key)}:.*$",
            $"{key}: {Yaml(value)}",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));

    private static string AbsoluteDossierFile(ChangeDossier change, string fileName)
        => Path.Combine(
            change.RepositoryPath,
            change.RelativePath.Replace('/', Path.DirectorySeparatorChar),
            fileName);

    private static string Yaml(string value) => JsonSerializer.Serialize(value);

    private static string CreationInputsDigest(byte[] bytes)
        => "sha256:" + Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static string Unquote(string value)
    {
        if (value.StartsWith('"'))
        {
            try
            {
                return JsonSerializer.Deserialize<string>(value) ?? string.Empty;
            }
            catch (JsonException)
            {
                return value;
            }
        }

        return value;
    }

    private static string NormalizePath(string path) => path.Replace('\\', '/');

    private static void WriteNew(string path, string content)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }

    private static ChangeResult Failure(IReadOnlyList<string> errors)
        => new("invalid", null, [], errors, Applied: false);

    [GeneratedRegex("^CIS-[0-9]{4,}$", RegexOptions.CultureInvariant)]
    private static partial Regex ChangeIdPattern();
}
