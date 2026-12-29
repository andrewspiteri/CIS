using System.Text.Json;
using System.Text.RegularExpressions;
using Cis.Abstractions;
using Cis.Modules.Repository;

namespace Cis.Modules.References;

public sealed partial class ReferenceGovernanceService
{
    private const string SchemaBindingPath = ".cis/schema-targets.json";
    private const string RepositoryBindingPath = ".cis/repository.yml";
    private const string DiscoveryVersion = "cis.references/3";
    private const long MaximumSourceFileBytes = 8 * 1024 * 1024;
    private const long MaximumSourceScopeBytes = 256 * 1024 * 1024;
    private static readonly Regex EfModelEvidence = new(@"\b(?:DbSet\s*<\s*[A-Za-z_]|class\s+[A-Za-z_]\w*\s*:\s*DbContext\b)",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private sealed record SourceSnapshot(IReadOnlyList<CisReferenceSourceFile> Files,
        IReadOnlyList<ReferenceDiagnostic> Findings)
    {
        public IReadOnlyDictionary<string, string> Fingerprints { get; }
            = Files.ToDictionary(file => file.RelativePath, file => Hash(file.Content), StringComparer.Ordinal);
    }

    private sealed record ProviderFacts(IReadOnlyList<CisReferenceObservation> Observations,
        IReadOnlyList<string> Sources, string Applicability, string Coverage, int Examined, int Reused,
        IReadOnlyList<string>? SchemaInputs);

    private readonly object _discoveryCacheLock = new();
    private readonly Dictionary<(CisReferenceDiscoveryContext Context, string Provider, string Path),
        (string Fingerprint, IReadOnlyList<CisReferenceObservation> Facts)> _fileFacts = new();
    private readonly Dictionary<CisReferenceDiscoveryContext, (string Fingerprint, CisSchemaReferenceDiscovery Result)> _schemaFacts = new();

    public CisSchemaReferenceDiscovery DiscoverSchema(CisReferenceDiscoveryContext context)
    {
        TryWarmExtractionCache(context);
        var source = ReadSources(context, [], includeSchema: true);
        var schema = AssessSchema(context, source, out _);
        return source.Findings.Count == 0 ? schema : schema with
        {
            Applicability = schema.Applicability == "not-applicable" ? "undetermined" : schema.Applicability,
            Coverage = "unavailable",
            Findings = schema.Findings.Concat(source.Findings.Select(ToCoverageFinding)).ToArray(),
        };
    }

    private CisSchemaReferenceDiscovery AssessSchema(CisReferenceDiscoveryContext context, SourceSnapshot sources, out bool reused)
    {
        reused = false;
        var declared = PostgreSqlSchemaDiscovery.DeclaredBasisPaths(sources.Files);
        var applicable = sources.Files.Where(source => IsSchemaCandidate(source.RelativePath) || declared.Contains(source.RelativePath)).ToArray();
        if (_schema is null)
            return new([], [], "undetermined", "unsupported",
                [new("CIS-DOC-MAINT-003", "Schema discovery is unavailable.", "Load the CIS schema reference provider.", [])]);
        try
        {
            var fingerprint = Hash(JsonSerializer.Serialize(applicable.OrderBy(file => file.RelativePath, StringComparer.Ordinal)
                .Select(file => new { file.RelativePath, Digest = sources.Fingerprints[file.RelativePath] })));
            if (_schema is PostgreSqlSchemaDiscovery)
            {
                lock (_discoveryCacheLock)
                {
                    if (_schemaFacts.TryGetValue(context, out var cached) && cached.Fingerprint == fingerprint)
                    {
                        reused = true;
                        return cached.Result;
                    }
                }
            }
            var result = WithObservedOrm(context, applicable, _schema.Discover(context, applicable));
            if (_schema is PostgreSqlSchemaDiscovery && result.Observations.Count <= 5_000)
            {
                lock (_discoveryCacheLock)
                {
                    if (_schemaFacts.Count >= 12) _schemaFacts.Clear();
                    _schemaFacts[context] = (fingerprint, result);
                }
            }
            return result;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or FormatException or JsonException or RegexMatchTimeoutException)
        {
            return new([], applicable.Select(source => source.RelativePath).ToArray(), "undetermined", "failed",
                [new("CIS-DOC-MAINT-010", $"Schema discovery failed ({exception.GetType().Name}).",
                    "Correct the source input or provider and rerun discovery.", [])]);
        }
    }

    private static CisSchemaReferenceDiscovery WithObservedOrm(CisReferenceDiscoveryContext context,
        IReadOnlyList<CisReferenceSourceFile> sources, CisSchemaReferenceDiscovery schema)
    {
        var typeOrm = sources.Where(source => source.Content.Contains("typeorm", StringComparison.Ordinal))
            .SelectMany(source => TypeOrmReferenceDiscovery.Discover(context, source)).ToArray();
        var ef = sources.Where(source => source.RelativePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
            && EfModelEvidence.IsMatch(source.Content)).Select(source => source.RelativePath);
        var paths = typeOrm.Select(observation => observation.SourcePath).Concat(ef)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (paths.Length == 0) return schema;
        var unresolved = paths.Except(schema.VerifiedExportSources, StringComparer.Ordinal).ToArray();
        if (unresolved.Length == 0 && schema.Applicability == "required") return schema;
        var findings = schema.Findings.Append(new CisReferenceCoverageFinding("CIS-DOC-MAINT-003",
            "Observed ORM declarations do not establish the effective physical schema.",
            "Bind the applicable migration sources or a current source-bound schema export.", unresolved, "warning")).ToArray();
        return schema with
        {
            Observations = schema.Observations.Concat(typeOrm).ToArray(),
            Applicability = "required",
            Coverage = schema.Coverage is "complete" or "unassessed" ? "partial" : schema.Coverage,
            SourcePaths = schema.SourcePaths.Concat(paths).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
            Findings = findings,
        };
    }

    private IReadOnlyList<CisReferenceObservation> DiscoverFile(ICisReferenceProvider provider,
        CisReferenceDiscoveryContext context, CisReferenceSourceFile source, string fingerprint, out bool reused, out string? limitation)
    {
        reused = false;
        limitation = null;
        if (provider is not BuiltInReferenceProvider) return provider.Discover(context, source);
        var key = (context, provider.Kind, source.RelativePath);
        lock (_discoveryCacheLock)
        {
            if (_fileFacts.TryGetValue(key, out var cached) && cached.Fingerprint == fingerprint)
            {
                reused = true;
                return cached.Facts;
            }
        }
        var observations = provider is WorkflowStateReferenceProvider workflow
            ? workflow.Discover(source, out limitation)
            : provider.Discover(context, source);
        if (limitation is null && observations.Count <= 64)
        {
            lock (_discoveryCacheLock)
            {
                if (_fileFacts.Count >= 32_768) _fileFacts.Clear();
                _fileFacts[key] = (fingerprint, observations);
            }
        }
        return observations;
    }

    private Dictionary<string, ProviderFacts> DiscoverProviders(
        IReadOnlyList<ICisReferenceProvider> providers, CisReferenceDiscoveryContext context,
        SourceSnapshot snapshot, List<ReferenceDiagnostic> diagnostics)
    {
        TryWarmExtractionCache(context);
        var results = new Dictionary<string, ProviderFacts>(StringComparer.OrdinalIgnoreCase);
        var schemaReused = false;
        var schema = _schema is not null && providers.Any(provider => IsSchemaFamily(provider.Kind))
            ? AssessSchema(context, snapshot, out schemaReused) : null;
        if (schema is not null)
            diagnostics.AddRange(schema.Findings.Select(finding => Diagnostic(finding.Code,
                finding.Severity, finding.Kind, finding.Message, finding.Remediation, finding.Evidence)));

        foreach (var provider in providers)
        {
            var supported = snapshot.Files.Where(source => IsReferenceSource(source.RelativePath, provider)).ToArray();
            var facts = new Dictionary<string, CisReferenceObservation>(StringComparer.Ordinal);
            var failed = false;
            var incomplete = false;
            var reused = 0;
            foreach (var source in supported)
            {
                try
                {
                    var observations = DiscoverFile(provider, context, source, snapshot.Fingerprints[source.RelativePath],
                        out var fileReused, out var limitation);
                    if (fileReused) reused++;
                    if (limitation is not null)
                    {
                        incomplete = true;
                        diagnostics.Add(Diagnostic("CIS-DOC-MAINT-003", "warning", provider.Kind, limitation,
                            "Review the workflow state declarations before relying on the generated reference.", [source.RelativePath]));
                    }
                    foreach (var item in observations)
                        facts.TryAdd(ObservationKey(item), item);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                    or FormatException or JsonException or System.Xml.XmlException or RegexMatchTimeoutException)
                {
                    failed = true;
                    diagnostics.Add(Diagnostic("CIS-DOC-MAINT-010", "error", provider.Kind,
                        $"Reference extraction failed ({exception.GetType().Name}).",
                        "Correct the source input or provider and rerun discovery.", [source.RelativePath]));
                }
            }

            var paths = supported.Select(source => source.RelativePath);
            var examined = supported.Length - reused;
            var applicability = facts.Count > 0 || incomplete ? "required" : "optional";
            var coverage = failed ? "failed" : snapshot.Findings.Count > 0 ? "unavailable" : incomplete ? "partial" : "complete";
            if (provider is DeclaredApiReferenceProvider)
            {
                var declared = supported.Where(DeclaredApiReferenceProvider.IsDeclaredContract).Select(source => source.RelativePath).ToArray();
                paths = declared;
                if (declared.Length > 0)
                {
                    applicability = "required";
                    coverage = snapshot.Findings.Count == 0 ? "unsupported" : "unavailable";
                    diagnostics.Add(Diagnostic("CIS-DOC-MAINT-003", "warning", provider.Kind,
                        "A declared OpenAPI contract requires API documentation coverage.",
                        "Reconcile the contract through the API module and record the coverage limitation in documentation maintenance.", declared));
                }
            }
            if (schema is not null && IsSchemaFamily(provider.Kind))
            {
                foreach (var observation in schema.Observations.Where(item => item.Kind == provider.Kind))
                    facts.TryAdd(ObservationKey(observation), observation);
                applicability = schema.Applicability;
                coverage = snapshot.Findings.Count > 0 ? "unavailable" : schema.Coverage;
                if (schema.Applicability == "not-applicable" && provider.Kind == "erd" && facts.Count > 0)
                {
                    applicability = "required";
                    coverage = "partial";
                }
                if (applicability == "not-applicable" && snapshot.Findings.Count > 0) applicability = "undetermined";
                paths = schema.SourcePaths.Concat(facts.Values.Select(item => item.SourcePath));
                if (schemaReused) reused += schema.SourcePaths.Count;
                else examined += schema.SourcePaths.Count;
            }

            results.Add(provider.Kind, new(facts.Values
                .OrderBy(item => item.Identity, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Identity, StringComparer.Ordinal)
                .ThenBy(item => item.SourcePath, StringComparer.Ordinal).ThenBy(item => item.Line).ToArray(),
                paths.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(), applicability, coverage, examined, reused,
                schema?.SourcePaths));
        }
        return results;
    }

    private static SourceSnapshot ReadSources(CisReferenceDiscoveryContext context,
        IReadOnlyList<ICisReferenceProvider> providers, bool includeSchema)
    {
        var findings = new List<ReferenceDiagnostic>();
        var files = new List<CisReferenceSourceFile>();
        long bytes = 0;
        var gitPath = Path.Combine(context.RepositoryPath, ".git");
        HashSet<string>? gitMembers = null;
        if (Directory.Exists(gitPath) || File.Exists(gitPath))
        {
            var membership = GitRaw(context.RepositoryPath, "ls-files", "-z", "--cached", "--others", "--exclude-standard");
            if (membership.ExitCode == 0) gitMembers = SplitGitPaths(membership.Output).ToHashSet(StringComparer.Ordinal);
            else findings.Add(SourceUnavailable(".", "Git source membership could not be enumerated."));
        }
        var explicitPaths = new[] { RepositoryBindingPath, SchemaBindingPath };
        var candidates = explicitPaths.Select(relative => Path.Combine(context.RepositoryPath, relative))
            .Where(File.Exists).Concat(EnumerateSourceFiles(context.RepositoryPath, context.DocumentationPath, gitMembers, findings));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in candidates.Order(StringComparer.Ordinal))
        {
            var relative = Relative(context.RepositoryPath, path);
            if (!SourceSelected(relative, providers, includeSchema)
                || gitMembers is not null && !gitMembers.Contains(relative) && !explicitPaths.Contains(relative, StringComparer.Ordinal))
                continue;
            if (!ReadSource(path, relative, explicitPath: relative.StartsWith(".cis/", StringComparison.Ordinal))) return new(files, findings);
        }

        if (includeSchema)
        {
            foreach (var relative in PostgreSqlSchemaDiscovery.DeclaredBasisPaths(files).Order(StringComparer.Ordinal))
            {
                if (seen.Contains(relative) || gitMembers is not null && !gitMembers.Contains(relative)
                    || !CisPathSafety.TryResolveUnderRoot(context.RepositoryPath, relative, out var path) || !File.Exists(path))
                    continue;
                if (!ReadSource(path, relative, explicitPath: true)) break;
            }
        }
        return new(files, findings);

        bool ReadSource(string path, string relative, bool explicitPath)
        {
            if (!seen.Add(relative)) return true;
            if (CisPathSafety.IsReparsePoint(path)
                || explicitPath && CisPathSafety.ContainsReparsePoint(context.RepositoryPath, path))
            {
                findings.Add(SourceUnavailable(relative, "Source path crosses a symbolic link or reparse point."));
                return true;
            }

            try
            {
                var length = new FileInfo(path).Length;
                if (length > MaximumSourceFileBytes)
                {
                    findings.Add(SourceUnavailable(relative, "Source exceeds the per-file assessment limit."));
                    return true;
                }
                if (bytes + length > MaximumSourceScopeBytes)
                {
                    findings.Add(SourceUnavailable(relative, "Source scope exceeds the assessment size limit."));
                    return false;
                }
                var content = File.ReadAllText(path);
                files.Add(new(relative, content));
                bytes += length;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                findings.Add(SourceUnavailable(relative, "Source could not be read."));
            }
            return true;
        }
    }

    private static bool SourceSelected(string path, IReadOnlyList<ICisReferenceProvider> providers, bool includeSchema)
        => path == RepositoryBindingPath || providers.Any(provider => IsReferenceSource(path, provider))
           || includeSchema && IsSchemaCandidate(path);

    private static bool IsReferenceSource(string path, ICisReferenceProvider provider)
        => !path.StartsWith(".cis/", StringComparison.OrdinalIgnoreCase) && provider.Supports(path);

    private static bool IsSchemaCandidate(string path) => path == SchemaBindingPath
        || !path.Replace('\\', '/').Split('/').Any(segment =>
            segment.Equals("tests", StringComparison.OrdinalIgnoreCase) || segment.Equals("test", StringComparison.OrdinalIgnoreCase)
            || segment.Equals("fixtures", StringComparison.OrdinalIgnoreCase) || segment.Equals("__tests__", StringComparison.OrdinalIgnoreCase))
        && (Path.GetExtension(path).ToLowerInvariant() is ".sql" or ".cs" or ".csproj" or ".props" or ".targets" or ".json"
            || TypeOrmReferenceDiscovery.Supports(path));

    private static bool IsSchemaFamily(string kind) => kind is "erd" or "data-dictionary";

    private static ReferenceDiagnostic SourceUnavailable(string path, string reason)
        => Diagnostic("CIS-DOC-MAINT-002", "error", "sources", reason,
            "Restore access or select a smaller supported source scope.", [path]);

    private static CisReferenceCoverageFinding ToCoverageFinding(ReferenceDiagnostic item)
        => new(item.Code, item.Message, item.Remediation, item.Evidence, item.Severity, item.Kind);

    private static string ObservationSemanticDigest(CisReferenceObservation item)
        => Hash(JsonSerializer.Serialize(new
        {
            item.Kind, item.Identity, item.DisplayName,
            Aliases = item.Aliases.Order(StringComparer.Ordinal),
            Properties = item.Properties?.OrderBy(pair => pair.Key, StringComparer.Ordinal),
        }));

    private static string SemanticDigest(IEnumerable<CisReferenceObservation> observations)
        => Hash(JsonSerializer.Serialize(observations.Select(ObservationSemanticDigest).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)));

    private static string SourceDigest(ProviderFacts facts, IReadOnlyDictionary<string, string> fingerprints)
        => Hash(JsonSerializer.Serialize(new
        {
            Version = DiscoveryVersion, facts.Applicability, facts.Coverage,
            RepositoryScopeDigest = fingerprints.GetValueOrDefault(RepositoryBindingPath),
            Sources = facts.Sources.Select(path => new { Path = path, Digest = fingerprints.GetValueOrDefault(path) }),
        }));
}
