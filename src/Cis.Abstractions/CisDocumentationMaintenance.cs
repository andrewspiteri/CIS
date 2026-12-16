namespace Cis.Abstractions;

public interface ICisDocumentationMaintenance
{
    CisDocumentationMaintenanceReport Check(string repositoryPath, string? baseRevision = null, string? changeId = null);

    CisDocumentationMaintenanceReport PrepareInitializedRepository(string repositoryPath) => Check(repositoryPath);

    CisDocumentationMaintenanceReport CheckWorkspace(string workspacePath, string? changeId = null,
        IReadOnlyList<string>? repositoryIds = null);
    CisDocumentationMaintenanceReport CheckScopedStoryWorkspace(string workspacePath, string? changeId,
        IReadOnlyList<string> repositoryIds, IReadOnlyList<string> requiredOutputs)
        => CheckWorkspace(workspacePath, changeId, repositoryIds);
    CisDocumentationMaintenanceReport CheckWorkspacePublication(string workspacePath, string changeId)
        => CheckWorkspace(workspacePath, changeId);
}

public sealed record CisDocumentationMaintenanceDiagnostic(
    string Code, string RepositoryId, string Artifact, string Message, string Remediation, bool Blocking = true);

public sealed record CisDocumentationMaintenanceObligation(
    string RepositoryId, string Id, string Artifact, string Applicability, string Coverage, string Currency,
    string Lifecycle, int Facts, IReadOnlyList<string> Sources, string SemanticDigest, string SourceDigest)
{
    public int ExaminedSources { get; init; }

    public int ReusedSources { get; init; }

    public IReadOnlyList<string> ArtifactIds { get; init; } = [];
}

public sealed record CisDocumentationMaintenanceFile(
    string RepositoryId, string Path, string Action, string? PriorDigest, string? ProposedDigest);

public sealed record CisDocumentationLegacyDebt(
    string RepositoryId, string ObligationId, string Artifact, string SourceDigest, string Owner,
    string RemediationChange, bool MatchesCurrentBasis);

public sealed record CisDocumentationMaintenanceReport(
    string Mode, string Operation, string Scope, bool Comprehensive, bool DocumentationReady, int ExitCode,
    string? PlanHash, IReadOnlyList<CisDocumentationMaintenanceObligation> Obligations,
    IReadOnlyList<CisDocumentationMaintenanceDiagnostic> Diagnostics,
    IReadOnlyList<CisDocumentationMaintenanceFile> PlannedFiles,
    IReadOnlyList<CisDocumentationMaintenanceFile> AppliedFiles)
{
    public int SchemaVersion => 1;

    public string ProviderVersion => "1";

    public string ViewPurpose => "current-implementation";

    public string VerificationStage { get; init; } = "effective-working-tree";

    public IReadOnlyList<string> SelectedRepositoryIds { get; init; } = [];

    public IReadOnlyDictionary<string, string> SelectedGitBases { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    public IReadOnlyList<CisDocumentationLegacyDebt> LegacyDebt { get; init; } = [];
}
