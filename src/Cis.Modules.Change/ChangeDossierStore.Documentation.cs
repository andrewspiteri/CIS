using System.Text.Json;
using System.Text.RegularExpressions;
using Cis.Abstractions;

namespace Cis.Modules.Change;

public sealed partial class ChangeDossierStore
{
    string ICisDocumentationChangeScopeReader.ReplayCatalogRegistration(string authorityRepository, string changeId, string catalog)
        => ReplayCatalogRegistration(authorityRepository, changeId, catalog, null);

    string ICisDocumentationChangeScopeReader.ReplayCatalogRegistration(string authorityRepository, string changeId, string catalog,
        string relativePath) => ReplayCatalogRegistration(authorityRepository, changeId, catalog, relativePath);

    private string ReplayCatalogRegistration(string authorityRepository, string changeId, string catalog, string? relativePath)
    {
        var change = Read(authorityRepository, changeId);
        var context = change is null ? null : _resolver.Resolve(change.RepositoryPath).Context;
        return context is null || change is null ? catalog : CatalogWithChangeEntries(context, change, catalog, onlyPath: relativePath);
    }

    IReadOnlyList<CisDocumentationChangeCandidate> ICisDocumentationChangeScopeReader.ListGitChanges(string authorityRepository)
    {
        var reader = (ICisDocumentationChangeScopeReader)this;
        var context = _resolver.Resolve(authorityRepository).Context;
        if (context is null) return [];
        var directory = Path.Combine(context.DocumentationPath, "changes");
        if (!Directory.Exists(directory)) return [];
        var candidates = new List<CisDocumentationChangeCandidate>();
        foreach (var dossier in Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal))
        {
            var id = Path.GetFileName(dossier);
            if (!ChangeIdPattern().IsMatch(id)) continue;
            var proposal = Path.Combine(dossier, "proposal.md");
            var metadata = File.Exists(proposal) && !CisPathSafety.ContainsReparsePoint(context.RepositoryPath, proposal)
                ? ReadFrontMatter(proposal) : null;
            if (metadata?.GetValueOrDefault("baseline_kind") == "graph") continue;
            var scope = reader.Read(authorityRepository, id);
            // A failed authorization or creation-input read does not erase the
            // metadata needed to determine whether the candidate is in scope.
            if (!scope.Valid)
                scope = scope with
                {
                    BaseRevision = metadata?.GetValueOrDefault("baseline"),
                    EvidenceRoot = NormalizePath(Path.GetRelativePath(context.RepositoryPath, dossier)),
                };
            candidates.Add(new(id, scope) { Status = metadata?.GetValueOrDefault("status") });
        }
        return candidates;
    }

    CisDocumentationChangeScope ICisDocumentationChangeScopeReader.Read(string authorityRepository, string changeId)
    {
        try
        {
            var change = Read(authorityRepository, changeId);
            if (change is null || !change.Id.Equals(changeId, StringComparison.OrdinalIgnoreCase)
                || change.BaselineKind is not ("git" or "graph"))
                return Unavailable("The requested change dossier is missing or invalid.");

            var retained = change.RepositoryBaselines ?? [];
            if (retained.Any(basis => basis is null || string.IsNullOrWhiteSpace(basis.RepositoryId)
                || string.IsNullOrWhiteSpace(basis.Baseline) || basis.BaselineKind is not ("git" or "graph"))
                || retained.Select(basis => basis.RepositoryId).Distinct(StringComparer.Ordinal).Count() != retained.Count)
                return Unavailable("The requested change contains an invalid repository baseline.");
            var baselines = retained
                .Where(basis => basis.BaselineKind == "git")
                .ToDictionary(basis => basis.RepositoryId, basis => basis.Baseline, StringComparer.Ordinal);
            var graphBaselines = retained.Where(basis => basis.BaselineKind == "graph" && basis.CreationInputs is not null)
                .ToDictionary(basis => basis.RepositoryId,
                    basis => new CisDocumentationGraphBasis(basis.Baseline, basis.CreationInputs!), StringComparer.Ordinal);
            if (graphBaselines.Values.Any(basis => !GraphBasisId().IsMatch(basis.BuildId)
                || basis.Inputs.Any(input => input is null || string.IsNullOrWhiteSpace(input.Path) || string.IsNullOrWhiteSpace(input.Digest))))
                return Unavailable("The requested change contains an invalid retained graph identity.");
            var context = _resolver.Resolve(change.RepositoryPath).Context;
            if (context is null) return Unavailable("The requested change authority could not be resolved.");
            var authorization = CisOutcomeAuthority.Read(context, change.Id);
            var paths = (authorization?.Request.Scope.SelectMany(scope => scope.Paths) ?? [])
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            var repositoryPaths = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            // The outcome contract carries no participant repository binding for these prefixes.
            if (paths.Length > 0) repositoryPaths.Add(context.RepositoryId, paths);
            return new(true, change.BaselineKind == "git" ? change.Baseline : null, baselines, paths, change.RelativePath, null)
            {
                RepositoryDeclaredPaths = repositoryPaths,
                RetainedRepositoryIds = retained.Select(item => item.RepositoryId).Distinct(StringComparer.Ordinal).ToArray(),
                RepositoryGraphBaselines = graphBaselines,
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException)
        {
            return Unavailable("The requested change scope could not be read. Inspect the dossier, baseline and authorization records.");
        }
    }

    private static CisDocumentationChangeScope Unavailable(string error)
        => new(false, null, new Dictionary<string, string>(StringComparer.Ordinal), [], null, error);

    [GeneratedRegex(@"\Asha256:[a-f0-9]{64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex GraphBasisId();
}
