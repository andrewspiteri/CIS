using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cis.Abstractions;
using Cis.Modules.Repository;

namespace Cis.Modules.References;

public sealed partial class ReferenceGovernanceService : ICisReferenceAssessment, ICisSchemaReferenceDiscovery
{
    internal const int InventorySchemaVersion = 3;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static readonly string[] ExcludedSegments =
    [".git", ".codex-tmp", "node_modules", "bin", "obj", ".next", "dist", "coverage", ".terraform", "artifacts", ".artifacts", "out", ".cis",
        "tmp", "temp", ".tmp", ".temp", ".cache", "__pycache__", ".pytest_cache", ".mypy_cache", ".ruff_cache",
        ".stryker-tmp", "TestResults", "test-results", "playwright-report", "blob-report"];

    private readonly ICisRepositoryContextResolver _resolver;
    private readonly IReadOnlyList<ICisReferenceProvider> _providers;
    private readonly ICisWorkspaceRegistry _workspaces;
    private readonly ICisSchemaReferenceProvider? _schema;

    public ReferenceGovernanceService(
        ICisRepositoryContextResolver resolver,
        IEnumerable<ICisReferenceProvider> providers,
        ICisWorkspaceRegistry? workspaces = null,
        ICisSchemaReferenceProvider? schema = null)
    {
        _resolver = resolver;
        _workspaces = workspaces ?? new WorkspaceRegistry(resolver);
        _schema = schema;
        _providers = providers.OrderBy(item => item.Kind, StringComparer.Ordinal).ThenBy(item => item.GetType().FullName, StringComparer.Ordinal).ToArray();
    }

    public ReferenceDiscoveryResult Discover(string repositoryPath)
    {
        using var timing = CisPerformanceTrace.Start("references.discover");
        var resolution = _resolver.Resolve(repositoryPath);
        if (!resolution.IsSuccess || resolution.Context is null)
            return DiscoveryError(repositoryPath, resolution.Errors);

        var context = resolution.Context;
        var (families, _, diagnostics) = ReadLive(context);
        timing.Mark("sources");
        var document = CreateDocument(context, families, diagnostics);
        var output = StatePath(context.RepositoryPath);
        if (CisPathSafety.ContainsReparsePoint(context.RepositoryPath, output))
            return new("unsafe-state", context.RepositoryPath, null, null, families,
                diagnostics.Append(Diagnostic("CIS-REF-STATE-002", "error", "state",
                    "Reference inventory path crosses a symbolic link or reparse point.", "Restore the local inventory directory inside the repository.")).ToArray(),
                false, true);
        var prior = ReadState(context.RepositoryPath, out _);
        if (prior is not null && prior.Digest == document.Digest
            && prior.RepositoryRevision == document.RepositoryRevision)
            document = document with { CreatedAtUtc = prior.CreatedAtUtc };
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var rendered = JsonSerializer.Serialize(document, JsonOptions) + Environment.NewLine;
        var applied = !File.Exists(output) || !string.Equals(File.ReadAllText(output), rendered, StringComparison.Ordinal);
        if (applied) AtomicWrite(output, rendered);
        PersistReusableAssessment(context.RepositoryPath);
        return new("discovered", context.RepositoryPath, output, document.Digest, families, diagnostics, applied, true);
    }

    public CisReferenceAssessment Assess(string repositoryPath)
    {
        var resolution = _resolver.Resolve(repositoryPath);
        if (!resolution.IsSuccess || resolution.Context is null)
            return new(repositoryPath, null, false, [], resolution.Errors
                .Select(error => new CisReferenceCoverageFinding("CIS-REF-REPO-001", error,
                    "Run cis repo doctor and repair repository configuration.", [], Kind: "repository")).ToArray());
        var context = resolution.Context;
        var (families, facts, diagnostics) = ReadLive(context);
        return new(context.RepositoryPath, context.RepositoryId, true,
            families.Select(family => new CisReferenceFamilyAssessment(family.Kind, family.CanonicalPath,
                family.Applicability, family.Coverage, family.SourcePaths!, family.SourceDigest!, family.SemanticDigest!,
                facts[family.Kind].Observations, family.CanonicalAvailable, family.CanonicalEntries.Count,
                facts[family.Kind].Examined, facts[family.Kind].Reused)).ToArray(),
            diagnostics.Select(ToCoverageFinding).ToArray());
    }

    private (IReadOnlyList<ReferenceFamilyState> Families, Dictionary<string, ProviderFacts> Facts,
        IReadOnlyList<ReferenceDiagnostic> Diagnostics) ReadLive(CisRepositoryContext context)
    {
        var diagnostics = ProviderDiagnostics().ToList();
        var discoveryContext = new CisReferenceDiscoveryContext(context.RepositoryPath, context.DocumentationPath, context.RepositoryId);
        var providers = SelectedProviders();
        var source = ReadSources(discoveryContext, providers, includeSchema: _schema is not null);
        diagnostics.AddRange(source.Findings);
        var discovered = DiscoverProviders(providers, discoveryContext, source, diagnostics);
        var families = new List<ReferenceFamilyState>();
        foreach (var provider in providers)
        {
            var facts = discovered[provider.Kind];
            var canonicalPath = Path.Combine(context.DocumentationPath, "references", provider.CanonicalFileName);
            var available = File.Exists(canonicalPath) && !CisPathSafety.ContainsReparsePoint(context.RepositoryPath, canonicalPath);
            if (provider is DeclaredApiReferenceProvider && facts.Applicability == "optional" && !available) continue;
            var canonicalContent = available ? File.ReadAllText(canonicalPath) : null;
            var canonical = canonicalContent is not null
                ? ParseCanonicalContent(provider.Kind, Relative(context.RepositoryPath, canonicalPath), canonicalContent, context.RepositoryId, diagnostics)
                : [];
            var canRetirePackages = provider.Kind == "package-catalogue" && facts.Coverage == "complete" && facts.Sources.Count > 0
                && canonicalContent is not null && ManagedTableBounds(canonicalContent.Replace("\r\n", "\n", StringComparison.Ordinal)) is not null;
            if (provider is BuiltInReferenceProvider && facts.Applicability == "optional"
                && !canRetirePackages && IsSourceBackedFamily(provider.Kind)
                && canonical.Any(entry => !entry.Historical && IsLocal(entry, context.RepositoryId)
                    && (entry.Status.Equals("Active", StringComparison.OrdinalIgnoreCase) || entry.Status.Equals("Verified", StringComparison.OrdinalIgnoreCase))
                    && entry.Evidence.Any(LooksLikePath)))
            {
                facts = facts with { Applicability = "required", Coverage = facts.Coverage == "complete" ? "partial" : facts.Coverage };
                discovered[provider.Kind] = facts;
            }
            var correlated = Correlate(facts.Observations, canonical.Where(entry => IsLocal(entry, context.RepositoryId)).ToArray(), context.RepositoryId);
            families.Add(new(
                provider.Kind,
                provider.GetType().FullName ?? provider.GetType().Name,
                Relative(context.RepositoryPath, canonicalPath),
                available,
                canonical,
                correlated, facts.Applicability, facts.Coverage, facts.Sources,
                SourceDigest(facts, source.Fingerprints), SemanticDigest(facts.Observations)));
        }

        return (families, discovered, diagnostics);
    }

    private ICisReferenceProvider[] SelectedProviders()
        => _providers.GroupBy(item => item.Kind, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1).OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => group.Single()).ToArray();

    public ReferenceInventoryResult Inventory(string repositoryPath, string? kind = null)
    {
        var resolution = _resolver.Resolve(repositoryPath);
        if (!resolution.IsSuccess || resolution.Context is null)
            return new("invalid-repository", null, null, [], resolution.Errors);
        var state = ReadState(resolution.Context.RepositoryPath, out var errors);
        if (state is null) return new("missing-state", resolution.Context.RepositoryPath, null, [], errors);
        var families = string.IsNullOrWhiteSpace(kind) ? state.Families
            : state.Families.Where(item => item.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (!string.IsNullOrWhiteSpace(kind) && families.Count == 0)
            errors.Add($"Reference kind is not available in normalized state: {kind}");
        return new(errors.Count == 0 ? "available" : "invalid", resolution.Context.RepositoryPath, state.Digest, families, errors);
    }

    public ReferenceValidationResult Validate(string repositoryPath, bool strict, bool refresh = true)
    {
        if (refresh)
        {
            var discovery = Discover(repositoryPath);
            if (!discovery.RepositoryConfigurationValid)
                return new("invalid-repository", discovery.RepositoryPath, strict, discovery.Diagnostics, false);
        }
        var resolution = _resolver.Resolve(repositoryPath);
        if (!resolution.IsSuccess || resolution.Context is null)
            return new("invalid-repository", null, strict,
                resolution.Errors.Select(error => Diagnostic("CIS-REF-REPO-001", "error", "repository", error, "Run cis repo doctor and repair repository configuration.")).ToArray(), false);
        var state = ReadState(resolution.Context.RepositoryPath, out var readErrors);
        if (state is null)
            return new("missing-state", resolution.Context.RepositoryPath, strict,
                readErrors.Select(error => Diagnostic("CIS-REF-STATE-001", "error", "state", error, "Run cis references discover.")).ToArray(), true);

        var diagnostics = state.Diagnostics.ToList();
        var evidenceRoots = ResolveEvidenceRoots(resolution.Context, state.Families, diagnostics);
        // A read-only validation may cite one file hundreds of times. The root is part
        // of the identity, and this cache is discarded before the next validation.
        var checkedEvidence = new Dictionary<string, bool>(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var family in state.Families)
        {
            if ((IsSchemaFamily(family.Kind) || family.Kind == "api-dictionary") && family.Applicability is "required" or "undetermined")
            {
                if (family.Coverage != "complete")
                    diagnostics.Add(Diagnostic("CIS-DOC-MAINT-003", "warning", family.Kind,
                        $"Required source coverage is {family.Coverage}.", "Resolve the supported source scope and examine discovery findings.",
                        family.SourcePaths ?? []));
                if (family.Applicability == "required" && family.CanonicalEntries.Count == 0)
                    diagnostics.Add(Diagnostic("CIS-DOC-MAINT-004", "warning", family.Kind,
                        $"Required reference is missing or empty: {family.CanonicalPath}",
                        "Prepare the selected reference family through cis docs refresh.", [family.CanonicalPath]));
            }
            if (!family.CanonicalAvailable) continue;

            foreach (var duplicate in family.CanonicalEntries.GroupBy(EntryKey, StringComparer.Ordinal).Where(item => item.Count() > 1))
                diagnostics.Add(Diagnostic("CIS-REF-CANON-001", "error", family.Kind,
                    $"Canonical identity is duplicated: {duplicate.First().Identity} (repository: {duplicate.First().RepositoryId ?? state.RepositoryId})", "Keep one row per complete identity within its repository.", duplicate.Select(item => $"{item.Path}:{item.Line}").ToArray()));

            foreach (var observation in family.Observations.Where(item => !item.CanonicalDeclared))
                diagnostics.Add(Diagnostic("CIS-REF-DRIFT-001", "warning", family.Kind,
                    $"Source identity is missing from the canonical reference: {observation.Identity}",
                    $"Review and add or explicitly exclude the identity in {family.CanonicalPath}.", [Location(observation.SourcePath, observation.Line)]));

            var physicalEntries = family.CanonicalEntries.Where(entry => entry.PhysicalDigest is not null)
                .GroupBy(EntryKey, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
            foreach (var observation in family.Observations.Where(item => item.CanonicalKey is not null))
            {
                if (!physicalEntries.TryGetValue(observation.CanonicalKey!, out var entry)) continue;
                var observed = AsObservation(observation);
                if (!CisSchemaReferenceRows.IsPhysical(observed)) continue;
                var cells = SchemaCells(observed);
                if (PhysicalDigest(family.Kind, cells) == entry.PhysicalDigest) continue;
                diagnostics.Add(Diagnostic("CIS-REF-DRIFT-003", "warning", family.Kind,
                    $"Physical schema properties changed for {observation.Identity}.", "Reconcile the affected row through cis docs refresh.",
                    [$"{entry.Path}:{entry.Line}", Location(observation.SourcePath, observation.Line)]));
            }

            foreach (var entry in family.CanonicalEntries.Where(entry => family.Provider != typeof(DeclaredApiReferenceProvider).FullName
                         && (IsCurrent(entry) || entry.PhysicalDigest is not null && entry.Status == "Draft"))
                         .Where(entry => IsLocal(entry, state.RepositoryId)).Where(entry =>
                         !family.Observations.Any(observation => observation.CanonicalKey == entry.CanonicalKey)))
                diagnostics.Add(Diagnostic("CIS-REF-DRIFT-002", "warning", family.Kind,
                    $"Current canonical identity has no discovered source evidence: {entry.Identity}",
                    "Update its evidence/status or restore the corresponding implementation.", [$"{entry.Path}:{entry.Line}"]));

            foreach (var scope in family.CanonicalEntries.Where(IsCurrent).Where(entry => !IsLocal(entry, state.RepositoryId))
                         .GroupBy(entry => entry.RepositoryId, StringComparer.OrdinalIgnoreCase))
                diagnostics.Add(Diagnostic("CIS-REF-SCOPE-002", "warning", family.Kind,
                    $"Source correlation for current rows in repository '{scope.Key}' is outside this repository's source scan.",
                    "Validate source correlation in the owning participant repository; this command checks the authority rows' identities and evidence paths.",
                    scope.Select(entry => $"{entry.Path}:{entry.Line}").ToArray()));

            foreach (var entry in family.CanonicalEntries)
            {
                if (!evidenceRoots.TryGetValue(entry.RepositoryId ?? state.RepositoryId, out var evidenceRoot)) continue;
                foreach (var evidence in entry.Evidence.Where(LooksLikePath))
                {
                    if (Uri.TryCreate(evidence, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https") continue;
                    var relative = Regex.Replace(evidence.Split('#')[0].Trim('`', ' '), @":\d+(?:-\d+)?$", "");
                    if (relative.Length == 0) continue;
                    if (CisPathSafety.TryResolveUnderRoot(evidenceRoot, relative, out var evidencePath))
                    {
                        var key = evidenceRoot + "\0" + evidencePath;
                        if (!checkedEvidence.TryGetValue(key, out var valid))
                        {
                            valid = !CisPathSafety.ContainsReparsePoint(evidenceRoot, evidencePath) && File.Exists(evidencePath);
                            checkedEvidence.Add(key, valid);
                        }
                        if (valid) continue;
                    }
                    diagnostics.Add(Diagnostic("CIS-REF-EVIDENCE-001", "warning", family.Kind,
                        $"Canonical evidence path is missing or unsafe in repository '{entry.RepositoryId ?? state.RepositoryId}': {relative}", "Repair or retire the evidence locator.", [$"{entry.Path}:{entry.Line}"]));
                }
            }
        }

        diagnostics = diagnostics.DistinctBy(item => $"{item.Code}|{item.Kind}|{item.Message}", StringComparer.Ordinal).ToList();
        var errors = diagnostics.Count(item => item.Severity == "error");
        var warnings = diagnostics.Count(item => item.Severity == "warning");
        return new(errors > 0 || strict && warnings > 0 ? "invalid" : "valid", resolution.Context.RepositoryPath, strict, diagnostics, true);
    }

    public ReferenceReconcileResult Reconcile(string repositoryPath, IReadOnlyList<string> selectedKinds, bool yes)
    {
        var discovery = Discover(repositoryPath);
        if (discovery.ExitCode != 0 || discovery.RepositoryPath is null)
            return new("invalid-repository", discovery.RepositoryPath, selectedKinds, 0, [], [],
                discovery.Diagnostics.Select(item => "ERROR: " + item.Message).ToArray(), false, false);
        string[] defaultKinds = ["configuration-dictionary", "module-ownership-map", "package-catalogue", "screen-route-map"];
        var supported = new HashSet<string>(defaultKinds.Concat(["data-dictionary", "erd"]), StringComparer.OrdinalIgnoreCase);
        var kinds = selectedKinds.Count == 0 ? defaultKinds
            : selectedKinds.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToArray();
        var diagnostics = kinds.Where(kind => !supported.Contains(kind)).Select(kind => $"ERROR: Reconciliation is not supported for reference kind '{kind}'.").ToList();
        var plans = discovery.Families.Where(family => kinds.Contains(family.Kind, StringComparer.OrdinalIgnoreCase))
            .Select(family => (Family: family, Missing: family.Observations
                .Where(item => !item.CanonicalDeclared && (!IsSchemaFamily(family.Kind)
                    || CisSchemaReferenceRows.IsPhysical(AsObservation(item))))
                .DistinctBy(item => item.Identity, IsSchemaFamily(family.Kind) ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase)
                .ToArray()))
            .Where(item => item.Missing.Length > 0).ToArray();
        var repositoryId = _resolver.Resolve(discovery.RepositoryPath).Context!.RepositoryId;
        var changes = new List<(string AbsolutePath, string RelativePath, string Original, int Header, string[] Rows)>();
        foreach (var plan in plans)
        {
            if (!plan.Family.CanonicalAvailable)
            {
                diagnostics.Add($"ERROR: {plan.Family.CanonicalPath} is absent. Prepare the required artifact with cis docs refresh.");
                continue;
            }
            if (IsSchemaFamily(plan.Family.Kind) && plan.Family.Coverage != "complete")
            {
                diagnostics.Add($"ERROR: Source coverage for {plan.Family.Kind} is {plan.Family.Coverage}. Resolve the schema scope before preparing additive rows.");
                continue;
            }
            var absolute = Path.Combine(discovery.RepositoryPath, plan.Family.CanonicalPath);
            var content = File.ReadAllText(absolute);
            if (HasMaintenanceRegion(content))
            {
                diagnostics.Add($"ERROR: {plan.Family.CanonicalPath} has a generated maintenance block. Use cis docs refresh to preserve its ownership metadata.");
                continue;
            }
            var lines = content.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            var table = FindCanonicalTable(plan.Family.Kind, lines, null);
            if (table is null || table.Headers.Distinct(StringComparer.OrdinalIgnoreCase).Count() != table.Headers.Count
                || !CompatibleSchemaHeaders(plan.Family.Kind, table.Headers))
            {
                diagnostics.Add($"ERROR: {plan.Family.CanonicalPath} has an unsupported table layout for additive reconciliation.");
                continue;
            }
            changes.Add((absolute, plan.Family.CanonicalPath, content, table.Index,
                plan.Missing.Select(item => RenderRow(plan.Family.Kind, item, table.Headers, repositoryId)).ToArray()));
        }
        if (diagnostics.Count > 0) return new("invalid", discovery.RepositoryPath, kinds, 0, [], [], diagnostics, false, false);
        var proposedRows = changes.SelectMany(change => change.Rows.Select(row => $"{change.RelativePath}: {row}")).ToArray();
        var total = proposedRows.Length;
        if (total == 0) return new("unchanged", discovery.RepositoryPath, kinds, 0, [], [], [], false, false);
        if (!yes) return new("confirmation-required", discovery.RepositoryPath, kinds, total,
            changes.Select(change => change.RelativePath).ToArray(), proposedRows, ["Review proposed additive rows and rerun with --yes."], false, true);

        var updated = new List<string>();
        foreach (var change in changes)
        {
            if (File.ReadAllText(change.AbsolutePath) != change.Original)
            {
                diagnostics.Add($"ERROR: {change.RelativePath} changed during reconciliation. Review its current contents and retry.");
                continue;
            }
            AtomicWrite(change.AbsolutePath, AppendTableRows(change.Original, change.Header, change.Rows));
            updated.Add(change.RelativePath);
        }
        if (diagnostics.Count > 0) return new("partial", discovery.RepositoryPath, kinds, total, updated, proposedRows, diagnostics, updated.Count > 0, false);
        Discover(discovery.RepositoryPath);
        return new("reconciled", discovery.RepositoryPath, kinds, total, updated, proposedRows, [], updated.Count > 0, false);
    }

    private static bool CompatibleSchemaHeaders(string kind, List<string> headers)
        => !IsSchemaFamily(kind) || CisSchemaReferenceRows.Headers(kind).ToHashSet(StringComparer.OrdinalIgnoreCase)
            .SetEquals(headers.Where(header => !header.Equals("Repository", StringComparison.OrdinalIgnoreCase)));

    private static string RenderRow(string kind, ReferenceObservationState item, List<string> headers, string repositoryId)
    {
        if (IsSchemaFamily(kind))
        {
            var values = CisSchemaReferenceRows.Headers(kind).Zip(CisSchemaReferenceRows.Render(AsObservation(item)))
                .ToDictionary(item => item.First, item => item.Second, StringComparer.OrdinalIgnoreCase);
            values["Repository"] = repositoryId;
            return MarkdownRow(headers.Select(header => values[header]));
        }

        var rendered = RenderReconcileRow(kind, item);
        var scopeColumn = headers.FindIndex(header => header.Equals("Repository", StringComparison.OrdinalIgnoreCase));
        if (scopeColumn < 0) return rendered;
        var cells = Cells(rendered);
        cells.Insert(scopeColumn, repositoryId);
        return MarkdownRow(cells);
    }

    private static string MarkdownRow(IEnumerable<string> cells)
        => "| " + string.Join(" | ", cells.Select(cell => cell.Replace("|", "\\|", StringComparison.Ordinal)
            .Replace('\r', ' ').Replace('\n', ' '))) + " |";

    public ReferenceDiffResult Diff(string repositoryPath, string baseline)
    {
        var resolution = _resolver.Resolve(repositoryPath);
        if (!resolution.IsSuccess || resolution.Context is null)
            return new("invalid-repository", null, baseline, null, [],
                resolution.Errors.Select(error => Diagnostic("CIS-REF-REPO-001", "error", "repository", error, "Run cis repo doctor.")).ToArray(), false);
        var context = resolution.Context;
        if (string.IsNullOrWhiteSpace(baseline))
            return new("invalid-request", context.RepositoryPath, baseline, Git(context.RepositoryPath, "rev-parse", "HEAD").Output, [],
                [Diagnostic("CIS-REF-DIFF-001", "error", "git", "Baseline revision is required.", "Supply a commit, tag, or branch.")], true);
        var verify = Git(context.RepositoryPath, "rev-parse", "--verify", "--end-of-options", $"{baseline}^{{commit}}");
        if (verify.ExitCode != 0)
            return new("invalid-baseline", context.RepositoryPath, baseline, Git(context.RepositoryPath, "rev-parse", "HEAD").Output, [],
                [Diagnostic("CIS-REF-DIFF-002", "error", "git", $"Baseline does not resolve to a commit: {baseline}", "Supply a valid commit, tag, or branch.")], true);

        var diagnostics = ProviderDiagnostics().ToList();
        var changes = new List<ReferenceDiffItem>();
        var discoveryContext = new CisReferenceDiscoveryContext(context.RepositoryPath, context.DocumentationPath, context.RepositoryId);
        var comparison = CompareSources(discoveryContext, verify.Output, diagnostics);
        foreach (var provider in comparison.Providers)
        {
            var formerFacts = comparison.Prior[provider.Kind];
            var latestFacts = comparison.Current[provider.Kind];
            var canonicalAbsolute = Path.Combine(context.DocumentationPath, "references", provider.CanonicalFileName);
            var canonicalRelative = Relative(context.RepositoryPath, canonicalAbsolute);
            var current = File.Exists(canonicalAbsolute) && !CisPathSafety.ContainsReparsePoint(context.RepositoryPath, canonicalAbsolute)
                ? ParseCanonical(provider.Kind, canonicalAbsolute, context, diagnostics) : [];
            var priorContent = Git(context.RepositoryPath, "show", $"{verify.Output}:{canonicalRelative}");
            if (priorContent.ExitCode == TruncatedGitOutput)
                diagnostics.Add(SourceUnavailable(canonicalRelative, "The baseline reference exceeded the bounded Git output."));
            var prior = priorContent.ExitCode == 0 ? ParseCanonicalContent(provider.Kind, canonicalRelative, priorContent.Output, context.RepositoryId, diagnostics) : [];
            CompareCanonical(provider.Kind, prior, current, changes, diagnostics);

            var sourceDrift = CompareSourceFacts(provider.Kind, formerFacts, latestFacts, changes);
            if (sourceDrift && !comparison.ChangedPaths.Contains(canonicalRelative))
                diagnostics.Add(Diagnostic("CIS-REF-DIFF-003", "warning", provider.Kind,
                    $"Source facts changed without updating {canonicalRelative}.",
                    "Review the source delta and co-update or explicitly confirm the canonical reference.",
                    formerFacts.Sources.Concat(latestFacts.Sources).Where(comparison.ChangedPaths.Contains).Distinct(StringComparer.Ordinal).ToArray()));
        }
        return new(diagnostics.Any(item => item.Severity == "error") ? "invalid" : "compared", context.RepositoryPath,
            verify.Output, Git(context.RepositoryPath, "rev-parse", "HEAD").Output, changes, diagnostics, true);
    }

    private IReadOnlyList<ReferenceDiagnostic> ProviderDiagnostics()
        => _providers.GroupBy(item => item.Kind, StringComparer.OrdinalIgnoreCase).Where(item => item.Count() > 1)
            .Select(group => Diagnostic("CIS-REF-PROVIDER-001", "error", group.Key,
                $"Multiple providers register reference kind '{group.Key}'.", "Remove the conflict or select a distinct stable kind.",
                group.Select(item => item.GetType().FullName ?? item.GetType().Name).ToArray())).ToArray();

    private static IEnumerable<string> EnumerateSourceFiles(string repositoryPath, string documentationPath,
        HashSet<string>? gitMembers, List<ReferenceDiagnostic> findings)
    {
        var pending = new Stack<string>();
        pending.Push(repositoryPath);
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            string[] files;
            string[] directories;
            try
            {
                files = Directory.GetFiles(directory);
                directories = Directory.GetDirectories(directory);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                findings.Add(SourceUnavailable(Relative(repositoryPath, directory), "Source directory could not be enumerated."));
                continue;
            }

            foreach (var file in files)
                yield return file;

            foreach (var child in directories)
            {
                if (CisPathSafety.IsUnderRoot(documentationPath, child, allowRoot: true)
                    || ExcludedSegments.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase)
                    || Relative(repositoryPath, child).Equals(".github/copilot-runtime", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (CisPathSafety.IsReparsePoint(child))
                {
                    var relative = Relative(repositoryPath, child);
                    if (gitMembers is null || gitMembers.Contains(relative)
                        || gitMembers.Any(path => path.StartsWith(relative + "/", StringComparison.Ordinal)))
                        findings.Add(SourceUnavailable(relative, "Source directory is a symbolic link or reparse point."));
                    continue;
                }
                pending.Push(child);
            }
        }
    }

    private static IReadOnlyList<ReferenceObservationState> Correlate(
        IReadOnlyList<CisReferenceObservation> observations,
        IReadOnlyList<CanonicalReferenceEntry> canonical,
        string repositoryId)
    {
        var lookup = new Dictionary<string, CanonicalReferenceEntry>(StringComparer.Ordinal);
        foreach (var entry in canonical.Where(item => !item.Historical))
            foreach (var alias in entry.Aliases.Append(entry.Identity).Select(Normalize).Where(item => item.Length > 0))
                lookup.TryAdd(alias, entry);
        var exact = canonical.Where(item => !item.Historical).GroupBy(EntryKey, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        return observations.Select(item =>
        {
            CanonicalReferenceEntry? match;
            if (CisSchemaReferenceRows.IsPhysical(item))
            {
                var cells = SchemaCells(item);
                var dimensions = IdentityDimensions(item.Kind, cells, item.Identity);
                match = exact.GetValueOrDefault(EncodeIdentity(repositoryId, dimensions, physical: true));
            }
            else
            {
                match = item.Aliases.Append(item.Identity).Select(Normalize)
                    .Where(lookup.ContainsKey).Select(key => lookup[key]).FirstOrDefault();
            }
            return new ReferenceObservationState(item.Kind, item.Identity, item.DisplayName, item.SourcePath, item.Line,
                item.Aliases, match is not null, match?.Identity, match?.CanonicalKey, item.Properties, ObservationSemanticDigest(item));
        }).ToArray();
    }

    private static IReadOnlyList<CanonicalReferenceEntry> ParseCanonical(
        string kind, string path, CisRepositoryContext context, List<ReferenceDiagnostic> diagnostics)
        => ParseCanonicalContent(kind, Relative(context.RepositoryPath, path), File.ReadAllText(path), context.RepositoryId, diagnostics);

    private sealed record CanonicalTable(int Index, List<string> Headers, string[] Aliases, string IdentityHeader, bool ManagedGeneric);

    private static CanonicalTable? FindCanonicalTable(string kind, string[] lines, (int Start, int End)? managed)
    {
        var firstLine = managed?.Start ?? 0;
        var lastLine = managed?.End ?? lines.Length;
        for (var index = firstLine; index + 1 < lastLine; index++)
        {
            if (!lines[index].TrimStart().StartsWith('|') || !IsSeparator(lines[index + 1])) continue;
            var headers = Cells(lines[index]);
            var aliases = AliasColumns(kind);
            var identityHeader = aliases.FirstOrDefault(header => headers.Contains(header, StringComparer.OrdinalIgnoreCase));
            var managedGeneric = managed is not null && identityHeader is null
                && headers.SequenceEqual(new[] { "ID", "Name", "Status", "Evidence" }, StringComparer.OrdinalIgnoreCase);
            if (managedGeneric)
            {
                aliases = ["ID", "Name"];
                identityHeader = "ID";
            }
            if (identityHeader is not null)
                return new(index, headers, aliases, identityHeader, managedGeneric);
        }
        return null;
    }

    private static IReadOnlyList<CanonicalReferenceEntry> ParseCanonicalContent(
        string kind, string relativePath, string content, string repositoryId, List<ReferenceDiagnostic> diagnostics)
    {
        var normalized = content.Replace("\r\n", "\n", StringComparison.Ordinal);
        var lines = normalized.Split('\n');
        var managed = ManagedTableBounds(normalized);
        var lastLine = managed?.End ?? lines.Length;
        var result = new List<CanonicalReferenceEntry>();
        if (FindCanonicalTable(kind, lines, managed) is { } table)
        {
            ReadRows(table, historical: false);
            if (kind == "package-catalogue" && managed is not null
                && FindCanonicalTable(kind, lines, (table.Index + 2, lastLine)) is { } retained
                && retained.Headers.Contains("Inventory", StringComparer.OrdinalIgnoreCase))
                ReadRows(retained, historical: true);
            return result;
        }
        if (managed is not null) return [];
        diagnostics.Add(Diagnostic("CIS-REF-CANON-002", "error", kind,
            $"Canonical reference has no recognized table: {relativePath}", "Restore the seeded table headers or migrate the document explicitly.", [relativePath]));
        return [];

        void ReadRows(CanonicalTable section, bool historical)
        {
            var (index, headers, aliases, identityHeader, managedGeneric) = section;
            if (headers.Distinct(StringComparer.OrdinalIgnoreCase).Count() != headers.Count)
            {
                diagnostics.Add(Diagnostic("CIS-REF-CANON-004", "error", kind, $"Canonical table has duplicate headers: {relativePath}",
                    "Use one column per header before reconciling the reference.", [relativePath]));
                return;
            }
            for (var row = index + 2; row < lastLine && lines[row].TrimStart().StartsWith('|'); row++)
            {
                var cells = Cells(lines[row]);
                if (cells.Count != headers.Count)
                {
                    diagnostics.Add(Diagnostic("CIS-REF-CANON-003", "error", kind,
                        $"Canonical row has {cells.Count} cells; expected {headers.Count}: {relativePath}:{row + 1}",
                        "Repair the row or escape literal pipes as \\|.", [$"{relativePath}:{row + 1}"]));
                    continue;
                }
                var values = headers.Select((header, cell) => (header, value: managed is null
                        ? CleanCell(cells[cell]) : System.Net.WebUtility.HtmlDecode(CleanCell(cells[cell]))))
                    .ToDictionary(item => item.header, item => item.value, StringComparer.OrdinalIgnoreCase);
                var identity = values[identityHeader];
                if (string.IsNullOrWhiteSpace(identity) || identity.Equals("TODO", StringComparison.OrdinalIgnoreCase)) continue;
                var entryAliases = aliases.Where(values.ContainsKey).Select(header => values[header]).Where(value => !string.IsNullOrWhiteSpace(value)).ToList();
                AddCompositeAliases(kind, values, entryAliases);
                if (kind == "package-catalogue" && values.TryGetValue("Component", out var packageComponent))
                {
                    identity = $"{identity}@{packageComponent}";
                    entryAliases = [identity];
                }
                string[] dimensions = managedGeneric ? [identity] : IdentityDimensions(kind, values, identity);
                if (!managedGeneric) identity = DisplayIdentity(kind, dimensions, identity);
                var scope = values.GetValueOrDefault("Repository");
                var physical = CisSchemaReferenceRows.IsPhysicalRow(kind, values);
                var key = EncodeIdentity(scope ?? repositoryId, dimensions, physical);
                var display = entryAliases.Skip(1).FirstOrDefault() ?? identity;
                var evidence = values.Where(item => item.Key.Contains("Evidence", StringComparison.OrdinalIgnoreCase)
                                                     || item.Key.Contains("Source location", StringComparison.OrdinalIgnoreCase)
                                                     || item.Key.Equals("Enforcement point", StringComparison.OrdinalIgnoreCase))
                    .SelectMany(item => item.Value.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToArray();
                var status = values.FirstOrDefault(item => item.Key.Equals("Status", StringComparison.OrdinalIgnoreCase)).Value ?? "unknown";
                result.Add(new(kind, identity, display, status, Hash(lines[row]), entryAliases.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                    evidence, relativePath, row + 1, scope, key, physical ? PhysicalDigest(kind, values) : null) { Historical = historical });
            }
        }
    }

    private static (int Start, int End)? ManagedTableBounds(string content)
    {
        const string prefix = "<!-- cis:documentation-maintenance:v1 sha256=";
        const string closing = "<!-- cis:documentation-maintenance:end -->";
        const string openingEnd = " -->";
        var start = content.IndexOf(prefix, StringComparison.Ordinal);
        if (start < 0 || content.IndexOf(prefix, start + prefix.Length, StringComparison.Ordinal) >= 0) return null;
        var hashStart = start + prefix.Length;
        var hashEnd = content.IndexOf(openingEnd, hashStart, StringComparison.Ordinal);
        if (hashEnd != hashStart + 64) return null;
        var bodyStart = hashEnd + openingEnd.Length;
        var end = content.IndexOf(closing, bodyStart, StringComparison.Ordinal);
        if (end < 0 || content.IndexOf(closing, end + closing.Length, StringComparison.Ordinal) >= 0
            || content[hashStart..hashEnd] != Hash(content[bodyStart..end])) return null;
        return (content.AsSpan(0, bodyStart).Count('\n'), content.AsSpan(0, end).Count('\n'));
    }

    private static bool HasMaintenanceRegion(string content)
        => content.Contains("<!-- cis:documentation-maintenance:v1 ", StringComparison.Ordinal)
           || content.Contains("<!-- cis:documentation-maintenance:end -->", StringComparison.Ordinal);

    private static string EncodeIdentity(string repositoryId, string[] dimensions, bool physical)
        => JsonSerializer.Serialize(new[] { repositoryId.ToUpperInvariant() }.Concat(
            physical ? dimensions : dimensions.Select(value => value.ToUpperInvariant())));

    private static CisReferenceObservation AsObservation(ReferenceObservationState item)
        => new(item.Kind, item.Identity, item.DisplayName, item.SourcePath, item.Line, item.Aliases, item.Properties);

    private static IReadOnlyDictionary<string, string> SchemaCells(CisReferenceObservation item)
        => CisSchemaReferenceRows.Headers(item.Kind).Zip(CisSchemaReferenceRows.Render(item))
            .ToDictionary(pair => pair.First, pair => CleanCell(pair.Second), StringComparer.OrdinalIgnoreCase);

    private static string PhysicalDigest(string kind, IReadOnlyDictionary<string, string> cells)
    {
        string[] columns = kind == "erd" ? ["Cardinality"] : ["Type", "Required", "Constraints"];
        return Hash(JsonSerializer.Serialize(columns.Select(column => cells.GetValueOrDefault(column, ""))));
    }

    private static string[] AliasColumns(string kind) => kind switch
    {
        "api-dictionary" => ["API ID", "Path"],
        "command-dictionary" => ["Command ID", "Command name"],
        "event-dictionary" => ["Event ID", "Event name"],
        "workflow-state-dictionary" => ["Workflow ID", "Workflow", "State"],
        "business-invariant-catalogue" => ["Invariant ID", "Rule"],
        "projection-dictionary" => ["Projection ID", "Projection / read model"],
        "permissions-dictionary" => ["Permission code", "Permission name"],
        "configuration-dictionary" => ["Name", "Path"],
        "package-catalogue" => ["Package"],
        "screen-route-map" => ["Screen or route", "Destination"],
        "problem-details-catalogue" => ["Problem ID", "Problem type / reason"],
        "module-ownership-map" => ["Module ID", "Module / context", "Code area"],
        "data-dictionary" => ["Entity", "Field"],
        "erd" => ["Entity", "Target"],
        _ => ["ID", "Name"],
    };

    private static bool IsSourceBackedFamily(string kind)
        => kind is "package-catalogue" or "module-ownership-map" or "screen-route-map"
            or "configuration-dictionary" or "permissions-dictionary";

    private static void AddCompositeAliases(string kind, IReadOnlyDictionary<string, string> values, List<string> aliases)
    {
        if (kind == "workflow-state-dictionary" && values.TryGetValue("Workflow", out var workflow) && values.TryGetValue("State", out var state)) aliases.Add($"{workflow}.{state}");
        if (kind == "data-dictionary" && values.TryGetValue("Entity", out var entity) && values.TryGetValue("Field", out var field)) aliases.Add($"{entity}.{field}");
        if (kind == "erd" && values.TryGetValue("Entity", out var owner) && values.TryGetValue("Target", out var target)) aliases.Add($"{owner}->{target}");
    }

    private static string RenderReconcileRow(string kind, ReferenceObservationState item)
    {
        var evidence = item.Line is null ? item.SourcePath : $"{item.SourcePath}:{item.Line}";
        static string Cell(string value) => value.Replace('|', '/').Replace('\r', ' ').Replace('\n', ' ').Trim();
        return kind switch
        {
            "configuration-dictionary" => $"| `{Cell(item.Identity)}` | `environment:{Cell(item.Identity)}` | Runtime-configured value | process start | Repository maintainer | {(SensitiveName(item.Identity) ? "yes" : "no")} | Discovered runtime configuration identity. | Active | `{Cell(evidence)}` |",
            "module-ownership-map" => $"| MOD-{Slug(item.Identity).ToUpperInvariant()} | {Cell(item.Identity)} | {Cell(Path.GetDirectoryName(item.SourcePath)?.Replace('\\', '/') ?? item.SourcePath)} | {(item.SourcePath.StartsWith("tests/", StringComparison.OrdinalIgnoreCase) ? "test automation" : "module implementation")} | governed by module CLI or library surface | module-owned state | none detected | dependency direction follows project references | repository profile; module catalog | Active | {Cell(evidence)} |",
            "package-catalogue" => PackageRow(item, evidence),
            "screen-route-map" => ScreenRouteRow(item, evidence),
            _ => throw new InvalidOperationException($"Unsupported reference kind: {kind}"),
        };
    }

    private static string PackageRow(ReferenceObservationState item, string evidence)
    {
        var split = item.Identity.LastIndexOf('@'); var package = split > 0 ? item.Identity[..split] : item.DisplayName;
        var component = split > 0 ? item.Identity[(split + 1)..] : "root";
        var version = item.Properties?.GetValueOrDefault("version");
        var dependencyClass = item.Properties?.GetValueOrDefault("dependencyClass");
        return $"| {package.Replace('|', '/')} | {component.Replace('|', '/')} | Declared package dependency | {(string.IsNullOrWhiteSpace(version) ? "See dependency manifest" : version.Replace('|', '/'))} | {(string.IsNullOrWhiteSpace(dependencyClass) ? "unknown" : dependencyClass.Replace('|', '/'))} | Draft | {evidence.Replace('|', '/')} |";
    }

    private static string ScreenRouteRow(ReferenceObservationState item, string evidence)
    {
        var normalized = item.SourcePath.Replace('\\', '/');
        var component = normalized.Contains('/') ? normalized[..normalized.IndexOf('/')] : "root";
        var extension = Path.GetExtension(item.SourcePath);
        var platform = extension is ".swift" or ".kt" or ".kts" ? "native" : "web";
        var route = item.Identity.Replace('|', '/');
        return $"| {route} | {component.Replace('|', '/')} | {platform} | application-defined | {route} | Active | {evidence.Replace('|', '/')} | Deterministically discovered route; access semantics require review. |";
    }

    private static string AppendTableRows(string content, int header, IReadOnlyList<string> rows)
    {
        var normalized = content.Replace("\r\n", "\n", StringComparison.Ordinal); var lines = normalized.Split('\n').ToList();
        var insert = header + 2; while (insert < lines.Count && lines[insert].TrimStart().StartsWith('|')) insert++;
        lines.InsertRange(insert, rows); var rendered = string.Join("\n", lines);
        return content.Contains("\r\n", StringComparison.Ordinal) ? rendered.Replace("\n", "\r\n", StringComparison.Ordinal) : rendered;
    }

    private static bool SensitiveName(string value) => value.Contains("secret", StringComparison.OrdinalIgnoreCase)
        || value.Contains("password", StringComparison.OrdinalIgnoreCase) || value.Contains("token", StringComparison.OrdinalIgnoreCase)
        || value.Contains("api_key", StringComparison.OrdinalIgnoreCase);
    private static string Slug(string value) => new(value.Select(character => char.IsLetterOrDigit(character) ? character : '-').ToArray());

    private static void CompareCanonical(string kind, IReadOnlyList<CanonicalReferenceEntry> prior, IReadOnlyList<CanonicalReferenceEntry> current, List<ReferenceDiffItem> changes, List<ReferenceDiagnostic> diagnostics)
    {
        var duplicates = prior.GroupBy(EntryKey).Concat(current.GroupBy(EntryKey)).Where(group => group.Count() > 1).ToArray();
        if (duplicates.Length > 0)
        {
            foreach (var duplicate in duplicates) diagnostics.Add(Diagnostic("CIS-REF-CANON-001", "error", kind,
                $"Canonical identity is duplicated: {duplicate.First().Identity}", "Repair duplicate rows before comparing references.", duplicate.Select(item => $"{item.Path}:{item.Line}").ToArray()));
            return;
        }
        var old = prior.ToDictionary(EntryKey, StringComparer.Ordinal);
        var latest = current.ToDictionary(EntryKey, StringComparer.Ordinal);
        foreach (var item in latest.Where(item => !old.ContainsKey(item.Key))) changes.Add(new(kind, "added", item.Value.Identity, "Canonical reference identity was added.", [$"{item.Value.Path}:{item.Value.Line}"]));
        foreach (var item in old.Where(item => !latest.ContainsKey(item.Key))) changes.Add(new(kind, "removed", item.Value.Identity, "Canonical reference identity was removed.", [$"{item.Value.Path}:{item.Value.Line}"]));
        foreach (var item in latest.Where(item => old.TryGetValue(item.Key, out var before) && before.RowDigest != item.Value.RowDigest)) changes.Add(new(kind, "changed", item.Value.Identity, "Canonical reference row changed.", [$"{item.Value.Path}:{item.Value.Line}"]));
    }

    private static ReferenceInventoryDocument CreateDocument(CisRepositoryContext context, IReadOnlyList<ReferenceFamilyState> families, IReadOnlyList<ReferenceDiagnostic> diagnostics)
    {
        var revision = Git(context.RepositoryPath, "rev-parse", "HEAD").Output;
        var material = JsonSerializer.Serialize(new { families, diagnostics }, JsonOptions);
        return new(InventorySchemaVersion, context.RepositoryId, revision, DateTimeOffset.UtcNow, Hash(material), families, diagnostics);
    }

    private static ReferenceInventoryDocument? ReadState(string repositoryPath, out List<string> errors)
    {
        errors = [];
        var path = StatePath(repositoryPath);
        if (CisPathSafety.ContainsReparsePoint(repositoryPath, path)) { errors.Add("Reference state path is unsafe."); return null; }
        if (!File.Exists(path)) { errors.Add("Reference state is unavailable. Run cis references discover."); return null; }
        try
        {
            var state = JsonSerializer.Deserialize<ReferenceInventoryDocument>(File.ReadAllText(path), JsonOptions);
            if (state is null) errors.Add("Reference state is empty.");
            else if (state.SchemaVersion != InventorySchemaVersion) errors.Add($"Unsupported reference-state schema: {state.SchemaVersion}. Run cis references discover to refresh it.");
            return errors.Count == 0 ? state : null;
        }
        catch (JsonException exception) { errors.Add($"Reference state is invalid JSON: {exception.Message}"); return null; }
    }

    private static bool IsCurrent(CanonicalReferenceEntry entry) => !entry.Historical
        && entry.Status is not ("Planned" or "Draft" or "Deprecated" or "Withdrawn" or "Archived" or "Retired");
    private static bool LooksLikePath(string value)
        // Repository classification also records package-detection labels in Evidence.
        => !Regex.IsMatch(value, @"^@[a-zA-Z0-9._-]+/[a-zA-Z0-9._-]+ package dependency$", RegexOptions.CultureInvariant)
           && (value.Contains('/') || value.Contains('\\') || value.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || value.EndsWith(".ts", StringComparison.OrdinalIgnoreCase));
    private static bool IsSeparator(string line) => Cells(line).Count > 0 && Cells(line).All(cell => cell.Trim().Trim(':').All(character => character == '-'));
    private static List<string> Cells(string line) => Regex.Split(line.Trim().Trim('|'), @"(?<!\\)\|").Select(item => item.Replace("\\|", "|", StringComparison.Ordinal).Trim()).ToList();
    private static string CleanCell(string value) => value.Trim().Trim('`').Replace("<br>", ";", StringComparison.OrdinalIgnoreCase);
    private static string Normalize(string value)
    {
        var alphanumeric = new string(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        return alphanumeric.Length > 0 ? alphanumeric : value.Trim().ToLowerInvariant();
    }
    private static string ObservationKey(CisReferenceObservation item)
        => JsonSerializer.Serialize(new[] { item.SourcePath, item.Line?.ToString(System.Globalization.CultureInfo.InvariantCulture), ObservationSemanticDigest(item) });
    private static string Location(string path, int? line) => line is null ? path : $"{path}:{line}";
    private static string Hash(string content) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant();
    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');
    private static string StatePath(string repositoryPath) => Path.Combine(repositoryPath, ".cis", "local", "references", "inventory.json");
    private static void AtomicWrite(string path, string content)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, content);
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
    }
    private static ReferenceDiagnostic Diagnostic(string code, string severity, string kind, string message, string remediation, IReadOnlyList<string>? evidence = null)
        => new(code, severity, kind, message, remediation, evidence ?? []);
    private static ReferenceDiscoveryResult DiscoveryError(string repositoryPath, IReadOnlyList<string> errors)
        => new("invalid-repository", repositoryPath, null, null, [], errors.Select(error => Diagnostic("CIS-REF-REPO-001", "error", "repository", error, "Run cis repo doctor.")).ToArray(), false, false);

    private static (int ExitCode, string Output) Git(string repositoryPath, params string[] arguments)
    {
        var result = GitRaw(repositoryPath, arguments);
        return (result.ExitCode, result.Output.Trim());
    }

    private const int TruncatedGitOutput = -2;

    private static (int ExitCode, string Output) GitRaw(string repositoryPath, params string[] arguments)
    {
        try
        {
            var start = new ProcessStartInfo("git") { WorkingDirectory = repositoryPath, StandardOutputEncoding = Encoding.UTF8 };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            var result = CisProcessSafety.Run(start, TimeSpan.FromSeconds(30), (int)MaximumSourceFileBytes);
            return result.OutputTruncated ? (TruncatedGitOutput, "") : (result.ExitCode ?? 1, result.StandardOutput);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return (1, string.Empty);
        }
    }
}
