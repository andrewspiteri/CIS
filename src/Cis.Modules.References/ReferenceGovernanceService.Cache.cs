using System.Text;
using System.Text.Json;
using Cis.Abstractions;
using Cis.Modules.Repository;

namespace Cis.Modules.References;

public sealed partial class ReferenceGovernanceService
{
    private const string ExtractionCachePath = ".cis/local/references/extraction-cache.json";
    private const int ExtractionCacheVersion = 1;
    private const int MaximumExtractionCacheBytes = 2 * 1024 * 1024;
    private static readonly JsonSerializerOptions ExtractionCacheJson = new(JsonSerializerDefaults.Web);
    private static readonly string ExtractionBuild = $"{DiscoveryVersion}:{typeof(ReferenceGovernanceService).Module.ModuleVersionId}:{typeof(TypeOrmReferenceDiscovery).Module.ModuleVersionId}";
    private readonly HashSet<CisReferenceDiscoveryContext> _loadedExtractionCaches = [];

    private sealed record CachedProviderFacts(string Provider, CisReferenceObservation[] Observations);
    private sealed record CachedSourceFacts(string Path, string Fingerprint, CachedProviderFacts[] Providers);
    private sealed record CachedSchemaFacts(string Fingerprint, CisSchemaReferenceDiscovery Result);
    private sealed record ExtractionCachePayload(int Version, string Build, string RepositoryId, string DocumentationRoot,
        CachedSourceFacts[] Sources, CachedSchemaFacts? Schema);
    private sealed record ExtractionCacheEnvelope(string Digest, ExtractionCachePayload Payload);

    public void PersistReusableAssessment(string repositoryPath)
    {
        try
        {
            var resolution = _resolver.Resolve(repositoryPath);
            if (!resolution.IsSuccess || resolution.Context is not { } repository) return;
            var context = new CisReferenceDiscoveryContext(repository.RepositoryPath, repository.DocumentationPath, repository.RepositoryId);
            if (!TryResolveExtractionCache(context, out var path)) return;

            var payload = CollectCache(context);
            if (payload.Sources.Length == 0 && payload.Schema is null) return;
            var serialized = JsonSerializer.Serialize(payload, ExtractionCacheJson);
            if (Encoding.UTF8.GetByteCount(serialized) > MaximumExtractionCacheBytes - 256) return;
            var content = JsonSerializer.Serialize(new ExtractionCacheEnvelope(Hash(serialized), payload), ExtractionCacheJson);
            if (content == ReadExtractionCache(path)) return;

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AtomicWrite(path, content);
        }
        catch (Exception exception) when (IsCacheFailure(exception))
        {
            // Disposable extraction evidence does not control successful publication.
        }
    }

    private ExtractionCachePayload CollectCache(CisReferenceDiscoveryContext context)
    {
        lock (_discoveryCacheLock)
        {
            var sources = _fileFacts.Where(entry => entry.Key.Context == context)
                .GroupBy(entry => (entry.Key.Path, entry.Value.Fingerprint))
                .OrderBy(group => group.Key.Path, StringComparer.Ordinal).ThenBy(group => group.Key.Fingerprint, StringComparer.Ordinal)
                .Select(group => new CachedSourceFacts(group.Key.Path, group.Key.Fingerprint,
                    group.OrderBy(entry => entry.Key.Provider, StringComparer.Ordinal)
                        .Select(entry => new CachedProviderFacts(entry.Key.Provider, entry.Value.Facts.ToArray())).ToArray()))
                .ToArray();
            CachedSchemaFacts? schema = null;
            if (_schemaFacts.TryGetValue(context, out var cached) && cached.Result.Coverage is "complete" or "partial" or "unsupported")
                schema = new(cached.Fingerprint, cached.Result);
            return new(ExtractionCacheVersion, ExtractionBuild, context.RepositoryId,
                Relative(context.RepositoryPath, context.DocumentationPath), sources, schema);
        }
    }

    private void TryWarmExtractionCache(CisReferenceDiscoveryContext context)
    {
        lock (_discoveryCacheLock)
        {
            if (_loadedExtractionCaches.Count >= 64) _loadedExtractionCaches.Clear();
            if (!_loadedExtractionCaches.Add(context)) return;
        }

        try
        {
            if (!TryResolveExtractionCache(context, out var path) || ReadExtractionCache(path) is not { } content) return;
            var envelope = JsonSerializer.Deserialize<ExtractionCacheEnvelope>(content, ExtractionCacheJson);
            if (envelope?.Payload is not { } payload
                || payload.Version != ExtractionCacheVersion || payload.Build != ExtractionBuild
                || payload.RepositoryId != context.RepositoryId
                || payload.DocumentationRoot != Relative(context.RepositoryPath, context.DocumentationPath)
                || envelope.Digest != Hash(JsonSerializer.Serialize(payload, ExtractionCacheJson))
                || !ValidPayload(context, payload))
                return;

            var builtIn = SelectedProviders().OfType<BuiltInReferenceProvider>()
                .ToDictionary(provider => provider.Kind, StringComparer.Ordinal);
            lock (_discoveryCacheLock)
            {
                foreach (var source in payload.Sources)
                    foreach (var result in source.Providers)
                    {
                        if (_fileFacts.Count >= 32_768) break;
                        if (builtIn.TryGetValue(result.Provider, out var provider) && IsReferenceSource(source.Path, provider))
                            _fileFacts.TryAdd((context, result.Provider, source.Path), (source.Fingerprint, result.Observations));
                    }
                if (_schema is PostgreSqlSchemaDiscovery && _schemaFacts.Count < 12 && payload.Schema is { } schema)
                    _schemaFacts.TryAdd(context, (schema.Fingerprint, schema.Result));
            }
        }
        catch (Exception exception) when (IsCacheFailure(exception))
        {
            // An unreadable or outdated cache leaves the live source scan authoritative.
        }
    }

    private static bool ValidPayload(CisReferenceDiscoveryContext context, ExtractionCachePayload payload)
    {
        if (payload.Sources is null || payload.Sources.Length > 32_768) return false;
        foreach (var source in payload.Sources)
        {
            if (source is null || !ValidDigest(source.Fingerprint) || !ValidEvidencePath(context, source.Path)
                || source.Providers is not { Length: > 0 and <= 32 }) return false;
            foreach (var provider in source.Providers)
                if (provider is null || string.IsNullOrWhiteSpace(provider.Provider) || provider.Observations is not { Length: <= 64 }
                    || provider.Observations.Any(item => !ValidObservation(item) || item.Kind != provider.Provider || item.SourcePath != source.Path))
                    return false;
        }

        return payload.Schema is not { } schema
            || ValidDigest(schema.Fingerprint) && schema.Result is { } result
            && result.Coverage is "complete" or "partial" or "unsupported"
            && result.Applicability is "required" or "not-applicable" or "undetermined"
            && result.Observations is { Count: <= 5_000 }
            && result.Observations.All(item => ValidObservation(item) && IsSchemaFamily(item.Kind) && ValidEvidencePath(context, item.SourcePath))
            && result.SourcePaths is not null && result.SourcePaths.All(path => ValidEvidencePath(context, path))
            && result.Findings is not null && result.Findings.All(finding => finding is not null && finding.Evidence is not null);
    }

    private static bool ValidObservation(CisReferenceObservation? item)
        => item is { Identity.Length: > 0, DisplayName: not null, Aliases: not null }
           && item.Aliases.All(alias => alias is not null)
           && (item.Properties is null || item.Properties.Values.All(property => property is not null));

    private static bool ValidEvidencePath(CisReferenceDiscoveryContext context, string? path)
        => !string.IsNullOrWhiteSpace(path) && !path.Contains('\\') && !path.Any(char.IsControl)
           && !path.Split('/').Any(part => part is "" or "." or "..")
           && CisPathSafety.TryResolveUnderRoot(context.RepositoryPath, path, out _);

    private static bool ValidDigest(string? digest)
        => digest is { Length: 64 } && digest.All(char.IsAsciiHexDigit);

    private static bool TryResolveExtractionCache(CisReferenceDiscoveryContext context, out string path)
    {
        if (!CisPathSafety.TryResolveUnderRoot(context.RepositoryPath, ExtractionCachePath, out path)
            || CisPathSafety.ContainsReparsePoint(context.RepositoryPath, path)) return false;
        var gitPath = Path.Combine(context.RepositoryPath, ".git");
        if (!Directory.Exists(gitPath) && !File.Exists(gitPath)) return true;
        var tracked = GitRaw(context.RepositoryPath, "ls-files", "-z", "--cached", "--", ExtractionCachePath);
        return tracked.ExitCode == 0 && tracked.Output.Length == 0;
    }

    private static string? ReadExtractionCache(string path)
    {
        if (!File.Exists(path)) return null;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length is 0 or > MaximumExtractionCacheBytes) return null;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static bool IsCacheFailure(Exception exception)
        => exception is IOException or UnauthorizedAccessException or ArgumentException or JsonException or NotSupportedException;
}
