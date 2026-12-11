using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cis.Abstractions;

namespace Cis.Modules.References;

/// <summary>Projects selected repository-defined PostgreSQL schema targets without running application or database code.</summary>
public sealed class PostgreSqlSchemaDiscovery : ICisSchemaReferenceProvider
{
    public const string BindingsPath = ".cis/schema-targets.json";
    private const int MaximumCharacters = 4_000_000;
    private static readonly JsonSerializerOptions BindingJson = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
    };

    internal static IReadOnlySet<string> DeclaredBasisPaths(IReadOnlyList<CisReferenceSourceFile> sources)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var bindingFile = sources.FirstOrDefault(source => source.RelativePath == BindingsPath);
        if (bindingFile is null) return result;
        TargetBindings bindings;
        try { bindings = ReadJson<TargetBindings>(bindingFile.Content); }
        catch (Exception exception) when (exception is JsonException or InvalidDataException)
        {
            return result; // The provider reports binding diagnostics at assessment.
        }
        if (bindings.SchemaVersion != 1 || bindings.Targets is not { Length: > 0 and <= 128 }) return result;

        var exports = sources.Where(source => source.RelativePath.EndsWith(".schema-export.json", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(source => source.RelativePath, StringComparer.Ordinal);
        foreach (var target in bindings.Targets)
        {
            if (target?.Sources is not { Length: > 0 and <= 1000 }) continue;
            foreach (var binding in target.Sources)
            {
                if (binding?.Format != "export" || !SafePath(binding.Path) || !exports.TryGetValue(binding.Path, out var file)) continue;
                try
                {
                    var export = ReadJson<SchemaExport>(file.Content);
                    if (export.SchemaVersion is 1 or 2 && export.Target == target.Id && export.SourceDigests is { Count: > 0 and <= 1000 })
                        result.UnionWith(export.SourceDigests.Keys.Where(path => IsExportBasisPath(path, binding.Path)));
                }
                catch (Exception exception) when (exception is JsonException or InvalidDataException)
                {
                    // Invalid declarations are handled by the provider's assessment.
                }
            }
        }
        return result;
    }

    public CisSchemaReferenceDiscovery Discover(CisReferenceDiscoveryContext context, IReadOnlyList<CisReferenceSourceFile> sources)
    {
        var files = new Dictionary<string, CisReferenceSourceFile>(StringComparer.Ordinal);
        foreach (var source in sources)
            files.TryAdd(source.RelativePath.Replace('\\', '/'), source);
        var candidates = files.Where(item => LooksLikeSchema(item.Key, item.Value.Content)).Select(item => item.Key)
            .Order(StringComparer.Ordinal).ToArray();
        var membership = new HashSet<string>(candidates, StringComparer.Ordinal);
        var observations = new List<CisReferenceObservation>();
        var findings = new List<CisReferenceCoverageFinding>();
        var verifiedExportSources = new HashSet<string>(StringComparer.Ordinal);
        if (files.TryGetValue(BindingsPath, out var bindings))
        {
            membership.Add(BindingsPath);
            try
            {
                var targets = ReadJson<TargetBindings>(bindings.Content);
                if (targets.SchemaVersion != 1 || targets.Targets is not { Length: > 0 and <= 128 }
                    || targets.Targets.Any(target => target is null || !ValidId(target.Id))
                    || targets.Targets.Select(target => target.Id).Distinct(StringComparer.Ordinal).Count() != targets.Targets.Length)
                    throw new InvalidDataException("A version-1 schema binding must identify distinct selected targets.");

                var declared = new HashSet<string>(StringComparer.Ordinal);
                foreach (var target in targets.Targets.OrderBy(item => item.Id, StringComparer.Ordinal))
                    DiscoverTarget(context.RepositoryId, target, files, membership, declared, observations, findings, verifiedExportSources);
                foreach (var omitted in candidates.Where(path => !declared.Contains(path)))
                    findings.Add(Finding("CIS-DOC-MAINT-003", "A relevant schema source is outside the configured target bindings.", omitted));
            }
            catch (Exception exception) when (exception is JsonException or InvalidDataException)
            {
                findings.Add(Finding("CIS-DOC-MAINT-001", exception is JsonException
                    ? "The PostgreSQL target binding is invalid JSON or contains unknown fields."
                    : exception.Message, BindingsPath));
            }
        }
        else if (candidates.Length == 1 && candidates[0].EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
        {
            var path = candidates[0];
            var model = new PostgreSqlSchemaModel(context.RepositoryId, "standalone");
            ApplySql(model, new PostgreSqlSchemaParser(model, "public", new Dictionary<string, string>(), ordered: false),
                files[path].Content, path, 1, observations, findings);
        }
        else if (candidates.Length > 0)
        {
            findings.Add(Finding("CIS-DOC-MAINT-001",
                "The repository has embedded or multiple schema sources. Their selected target and application order require an explicit binding.",
                candidates.Take(20).ToArray()));
        }
        else
        {
            return new CisSchemaReferenceDiscovery([], [], "not-applicable", "complete", []);
        }

        var coverage = findings.Any(item => item.Code == "CIS-DOC-MAINT-002") ? "unavailable"
            : findings.Count == 0 ? "complete"
            : observations.Count == 0 ? "unsupported"
            : "partial";
        return new CisSchemaReferenceDiscovery(observations, membership.Order(StringComparer.Ordinal).ToArray(),
            "required", coverage, findings)
        {
            VerifiedExportSources = verifiedExportSources.Order(StringComparer.Ordinal).ToArray(),
        };
    }

    private static void DiscoverTarget(string repositoryId, TargetBinding target,
        IReadOnlyDictionary<string, CisReferenceSourceFile> files, HashSet<string> membership, HashSet<string> declared,
        List<CisReferenceObservation> observations, List<CisReferenceCoverageFinding> findings, HashSet<string> verifiedExportSources)
    {
        var schema = target.DefaultSchema ?? "public";
        if (!ValidIdentifier(schema) || target.Sources is not { Length: > 0 and <= 1000 }
            || target.Sources.Any(source => source is null || !SafePath(source.Path))
            || target.Sources.Select(source => (source.Path, source.Method)).Distinct().Count() != target.Sources.Length
            || target.SchemaIdentifiers?.Any(item => !ValidIdentifier(item.Key) || !ValidIdentifier(item.Value)) == true
            || target.SchemaIdentifiers is { } identifiers
            && identifiers.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != identifiers.Count)
        {
            findings.Add(Finding("CIS-DOC-MAINT-001",
                "A PostgreSQL target has an invalid schema, duplicate binding, unsafe path or missing ordered sources.", BindingsPath));
            return;
        }

        var model = new PostgreSqlSchemaModel(repositoryId, target.Id);
        var replacements = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (identifier, value) in target.SchemaIdentifiers ?? [])
            replacements[identifier.ToLowerInvariant()] = value;
        var parser = new PostgreSqlSchemaParser(model, schema, replacements, ordered: true);
        var targetFindingsBefore = findings.Count;
        IEnumerable<string>? nativeSources = null;
        foreach (var binding in target.Sources)
        {
            var path = binding.Path;
            declared.Add(path);
            membership.Add(path);
            if (!files.TryGetValue(path, out var file))
            {
                findings.Add(Finding("CIS-DOC-MAINT-002", "A required schema input is unavailable in the selected source snapshot.", path));
                continue;
            }
            if (file.Content.Length > MaximumCharacters)
            {
                findings.Add(Finding("CIS-DOC-MAINT-003", "A schema input exceeds the bounded provider size.", path));
                continue;
            }
            try
            {
                switch (binding.Format)
                {
                    case "sql" when path.EndsWith(".sql", StringComparison.OrdinalIgnoreCase):
                        parser.Apply(file.Content, path, 1, findings);
                        break;
                    case "csharp" when path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(binding.Method):
                    {
                        var (sql, line) = PostgreSqlEmbeddedSource.Read(file.Content, binding.Method,
                            binding.IdentifierHelper, binding.SchemaArgument, schema);
                        parser.Apply(sql, path, line, findings);
                        break;
                    }
                    case "export" when path.EndsWith(".schema-export.json", StringComparison.OrdinalIgnoreCase):
                    {
                        var export = ReadExport(target.Id, file.Content, path, files, membership, declared, findings);
                        if (export is not null)
                        {
                            var findingsBefore = findings.Count;
                            if (export.Catalog is { } catalog)
                            {
                                if (target.Sources.Length != 1)
                                    throw new InvalidDataException("A native PostgreSQL catalog export must be the target's sole schema input.");
                                PostgreSqlCatalogExport.Apply(catalog, model, schema, new(path, 1));
                                nativeSources = export.SourceDigests.Keys;
                            }
                            else
                            {
                                parser.Apply(export.Sql!, path, 1, findings);
                                if (findings.Count == findingsBefore)
                                    verifiedExportSources.UnionWith(export.SourceDigests.Keys);
                            }
                        }
                        break;
                    }
                    default:
                        throw new InvalidDataException("A selected schema input has an unsupported format or lacks a C# method binding.");
                }
            }
            catch (Exception exception) when (exception is JsonException or InvalidDataException)
            {
                findings.Add(Finding("CIS-DOC-MAINT-003", exception is JsonException
                    ? "The selected schema export is invalid or contains unknown fields." : exception.Message, path));
            }
        }
        Finish(model, BindingsPath, observations, findings);
        if (nativeSources is not null && findings.Count == targetFindingsBefore)
            verifiedExportSources.UnionWith(nativeSources);
    }

    private static SchemaExport? ReadExport(string target, string content, string exportPath,
        IReadOnlyDictionary<string, CisReferenceSourceFile> files, HashSet<string> membership, HashSet<string> declared,
        List<CisReferenceCoverageFinding> findings)
    {
        var export = ReadJson<SchemaExport>(content);
        var supportedPayload = export.SchemaVersion switch
        {
            1 => export.Catalog is null && !string.IsNullOrWhiteSpace(export.Sql),
            2 => export.Catalog is not null && export.Sql is null,
            _ => false,
        };
        if (!supportedPayload || export.Target != target || string.IsNullOrWhiteSpace(export.Generator)
            || export.SourceDigests is not { Count: > 0 and <= 1000 })
            throw new InvalidDataException("The selected schema export lacks its version, target, generator, expected payload or source basis.");
        if (export.SourceDigests.Keys.Any(path => !IsExportBasisPath(path, exportPath)))
            throw new InvalidDataException("The schema export contains an unsafe or recursive input path.");
        var findingsBefore = findings.Count;
        foreach (var (path, expected) in export.SourceDigests.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            declared.Add(path);
            membership.Add(path);
            if (!files.TryGetValue(path, out var file))
                findings.Add(Finding("CIS-DOC-MAINT-002", "A source required to verify the schema export is unavailable.", path, exportPath));
            else if (file.Content.Length > MaximumCharacters
                || !string.Equals(expected, SourceDigest(file.Content), StringComparison.OrdinalIgnoreCase))
                findings.Add(Finding("CIS-DOC-MAINT-005", "The schema export source basis is stale or exceeds the verification limit.", path, exportPath));
        }
        return findings.Count == findingsBefore ? export : null;
    }

    private static void ApplySql(PostgreSqlSchemaModel model, PostgreSqlSchemaParser parser, string sql, string path, int line,
        List<CisReferenceObservation> observations, List<CisReferenceCoverageFinding> findings)
    {
        if (sql.Length > MaximumCharacters)
            findings.Add(Finding("CIS-DOC-MAINT-003", "A schema input exceeds the bounded provider size.", path));
        else
            parser.Apply(sql, path, line, findings);
        Finish(model, path, observations, findings);
    }

    private static void Finish(PostgreSqlSchemaModel model, string path, List<CisReferenceObservation> observations,
        List<CisReferenceCoverageFinding> findings)
    {
        findings.AddRange(model.Validate());
        if (model.Tables.Count == 0)
            findings.Add(Finding("CIS-DOC-MAINT-003", "The required selected target has no supported table inventory.", path));
        observations.AddRange(model.Observations());
    }

    private static bool LooksLikeSchema(string path, string content)
        => (path.EndsWith(".sql", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            && LooksLikeSupportedSource(path, content);

    private static bool LooksLikeSupportedSource(string path, string content)
        => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
            ? PostgreSqlEmbeddedSource.HasDdlStrings(content)
            : PostgreSqlTokens.ContainsSchemaDeclaration(content);

    private static bool IsExportBasisPath(string path, string exportPath)
        => SafePath(path) && path != exportPath && path != BindingsPath
           && !path.EndsWith(".schema-export.json", StringComparison.OrdinalIgnoreCase);

    private static bool SafePath(string path)
        => !string.IsNullOrWhiteSpace(path) && !path.Contains('\\') && !path.Contains(':')
           && !path.Any(char.IsControl) && !path.Split('/').Any(part => part is "" or "." or "..")
           && !path.StartsWith(".git/", StringComparison.OrdinalIgnoreCase)
           && !path.StartsWith(".cis/local/", StringComparison.OrdinalIgnoreCase);

    private static bool ValidId(string? value) => value is { Length: > 0 and <= 128 }
        && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.');

    internal static bool ValidIdentifier(string? value) => value is { Length: > 0 }
        && Encoding.UTF8.GetByteCount(value) <= 63 && !value.Any(char.IsControl);

    private static T ReadJson<T>(string text) where T : class
        => text.Length <= MaximumCharacters ? JsonSerializer.Deserialize<T>(text, BindingJson)
            ?? throw new InvalidDataException("The selected schema declaration is empty.")
            : throw new InvalidDataException("The selected schema declaration exceeds the bounded provider size.");

    private static string SourceDigest(string content)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content.ReplaceLineEndings("\n"))));

    private static CisReferenceCoverageFinding Finding(string code, string issue, params string[] evidence)
        => new(code, issue, $"Review the source and selected entries in {BindingsPath}.", evidence);

    private sealed record TargetBindings(int SchemaVersion, TargetBinding[] Targets);
    private sealed record TargetBinding(string Id, string? DefaultSchema, Dictionary<string, string>? SchemaIdentifiers, SourceBinding[] Sources);
    private sealed record SourceBinding(string Path, string Format, string? Method, string? IdentifierHelper, string? SchemaArgument);
    private sealed record SchemaExport(int SchemaVersion, string Target, string Generator, Dictionary<string, string> SourceDigests,
        string? Sql, PostgreSqlCatalogExport.Catalog? Catalog);
}
