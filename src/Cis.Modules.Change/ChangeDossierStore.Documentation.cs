using System.Text.Json;
using Cis.Abstractions;

namespace Cis.Modules.Change;

public sealed partial class ChangeDossierStore
{
    IReadOnlyList<CisDocumentationChangeCandidate> ICisDocumentationChangeScopeReader.ListGitChanges(string authorityRepository)
    {
        var reader = (ICisDocumentationChangeScopeReader)this;
        return List(authorityRepository).Changes
            .Where(item => item.BaselineKind == "git")
            .Select(item => new CisDocumentationChangeCandidate(item.Id, reader.Read(authorityRepository, item.Id)))
            .Where(item => item.Scope.Valid).ToArray();
    }

    CisDocumentationChangeScope ICisDocumentationChangeScopeReader.Read(string authorityRepository, string changeId)
    {
        try
        {
            var change = Read(authorityRepository, changeId);
            if (change is null || !change.Id.Equals(changeId, StringComparison.OrdinalIgnoreCase))
                return Unavailable("The requested change dossier is missing or invalid.");

            var retained = change.RepositoryBaselines ?? [];
            if (retained.Any(basis => basis is null || string.IsNullOrWhiteSpace(basis.RepositoryId)
                || string.IsNullOrWhiteSpace(basis.Baseline) || basis.BaselineKind is not ("git" or "graph")))
                return Unavailable("The requested change contains an invalid repository baseline.");
            var baselines = retained
                .Where(basis => basis.BaselineKind == "git")
                .ToDictionary(basis => basis.RepositoryId, basis => basis.Baseline, StringComparer.Ordinal);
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
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException)
        {
            return Unavailable("The requested change scope could not be read. Inspect the dossier, baseline and authorization records.");
        }
    }

    private static CisDocumentationChangeScope Unavailable(string error)
        => new(false, null, new Dictionary<string, string>(StringComparer.Ordinal), [], null, error);
}
