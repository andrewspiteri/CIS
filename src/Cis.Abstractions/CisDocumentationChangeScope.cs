namespace Cis.Abstractions;

public interface ICisDocumentationChangeScopeReader
{
    CisDocumentationChangeScope Read(string authorityRepository, string changeId);

    IReadOnlyList<CisDocumentationChangeCandidate> ListGitChanges(string authorityRepository) => [];

    string ReplayCatalogRegistration(string authorityRepository, string changeId, string catalog) => catalog;

    string ReplayCatalogRegistration(string authorityRepository, string changeId, string catalog, string relativePath) => catalog;
}

public sealed record CisDocumentationChangeCandidate(string ChangeId, CisDocumentationChangeScope Scope)
{
    public string? Status { get; init; }
}

public sealed record CisDocumentationGraphBasis(string BuildId, IReadOnlyList<CisRepositoryInput> Inputs);

public sealed record CisDocumentationChangeScope(
    bool Valid,
    string? BaseRevision,
    IReadOnlyDictionary<string, string> RepositoryBaselines,
    IReadOnlyList<string> DeclaredPaths,
    string? EvidenceRoot,
    string? Error)
{
    public IReadOnlyDictionary<string, IReadOnlyList<string>> RepositoryDeclaredPaths { get; init; }
        = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    public IReadOnlyList<string> RetainedRepositoryIds { get; init; } = [];

    public IReadOnlyDictionary<string, CisDocumentationGraphBasis> RepositoryGraphBaselines { get; init; }
        = new Dictionary<string, CisDocumentationGraphBasis>(StringComparer.Ordinal);
}

public static class CisDocumentationCompletion
{
    public const string GateId = "documentation-maintenance";

    public static IReadOnlyList<string> BlockingErrors(CisDocumentationMaintenanceReport report)
    {
        var errors = report.Diagnostics.Where(diagnostic => diagnostic.Blocking)
            .Select(diagnostic => $"{diagnostic.Code} {diagnostic.RepositoryId} {diagnostic.Artifact}: {diagnostic.Message} {diagnostic.Remediation}")
            .ToArray();
        if (errors.Length > 0) return errors;
        return report is { DocumentationReady: true, ExitCode: 0 }
            ? [] : ["The selected scope did not pass the documentation readiness check."];
    }
}
