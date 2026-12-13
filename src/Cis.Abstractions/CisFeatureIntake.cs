namespace Cis.Abstractions;

public sealed record CisFeatureIntakeRequest(
    string Title, string Slug, string SourcePath, string RepositoryMode, string RepositoryPath,
    string DocumentationRoot, IReadOnlyList<string> IntegrationRepositories, string Actor);

public sealed record CisFeatureIntakePlan(
    string Title, string Slug, string RepositoryPath, string RepositoryMode, string DocumentationRoot,
    string RequestPath, string SourcePath, string SourceHash, IReadOnlyList<string> IntegrationRepositories,
    IReadOnlyList<string> OpenDecisions, string? ProductDefinitionHash, string PlanHash)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? BacklogItemId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CisFeatureBrdSource>? SourceBrds { get; init; }
}

public sealed record CisFeatureBrdSource(string Title, string OriginalPath, string Path, string Hash,
    IReadOnlyList<string> RequirementIds);

public sealed record CisFeatureIntakeResult(
    string Status, CisFeatureIntakePlan? Plan, IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings, bool Applied, bool ConfirmationRequired = false)
{
    public int ExitCode => Errors.Count > 0 ? 5 : ConfirmationRequired ? 3 : 0;
}

public sealed record CisFeatureWizardField(string Id, string Label, string SuggestedAnswer, string? Answer, bool Required)
{
    public bool Inherited { get; init; }
    public IReadOnlyList<string> SourceReferences { get; init; } = [];
}
public sealed record CisFeatureWizardDocument(string Title, string Path, bool Exists);
public sealed record CisFeatureWizardPage(string Id, string Title, string Status, bool Complete,
    IReadOnlyList<string> Attention, IReadOnlyList<CisFeatureWizardField> Fields, IReadOnlyList<CisFeatureWizardDocument> Documents);
public sealed record CisFeatureWizardResult(string Status, CisFeatureIntakePlan? Plan, string? Revision,
    bool Reviewed, bool BaselineCurrent, IReadOnlyList<CisFeatureWizardPage> Pages, IReadOnlyList<string> Errors, bool Applied)
{
    public IReadOnlyList<CisFeatureRepositoryWork> RepositoryWork { get; init; } = [];
    public IReadOnlyList<CisWorkspaceRepository> Repositories { get; init; } = [];
    public IReadOnlyList<CisFeatureWizardDocument> SourceHistory { get; init; } = [];
    public IReadOnlyList<CisFeatureBrdSource> SourceBrds { get; init; } = [];
    public string Description { get; init; } = "";
    public string PlanningContext { get; init; } = "";
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CisFeatureScopeReadiness? ScopeReadiness { get; init; }
    public int ExitCode => Errors.Count == 0 ? 0 : 5;
}

public sealed record CisFeatureScopeRequest(string Slug, string Actor, string ExpectedRevision,
    IReadOnlyList<string>? Capabilities, IReadOnlyList<CisFeatureScopeObligation>? Obligations)
{
    public bool Withdraw { get; init; }
    public string? Reason { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
}

public sealed record CisFeatureScopeObligation(string Id, string OwnerRepositoryId, string Stage,
    IReadOnlyList<string> Pages, IReadOnlyList<string> DependsOn, string Reason)
{
    public string? EvidenceRepositoryId { get; init; }
    public string? Path { get; init; }
    public string? Heading { get; init; }
    public string? Row { get; init; }
    public string? ActivationTrigger { get; init; }
    public bool RequireActive { get; init; }
    public bool PlanWork { get; init; }
}

public sealed record CisFeatureScopeFinding(string Id, string Owner, string Evidence, string Stage, string Message);

public sealed record CisFeatureScopeReadiness(bool ReviewReady, bool PlanningReady, bool ExecutionReady,
    bool ActivationReady, string Actor, DateTimeOffset RecordedAt, IReadOnlyList<string> Capabilities,
    IReadOnlyList<CisFeatureScopeFinding> Findings);
public sealed record CisFeatureWizardAnswer(string Slug, string Page, Dictionary<string, string> Answers, string Actor, string ExpectedRevision)
{
    public IReadOnlyList<CisFeatureRepositoryWork>? RepositoryWork { get; init; }
    public CisFeatureScreenReviewRequest? ScreenReview { get; init; }
    public CisFeatureDeliveryReviewRequest? DeliveryReview { get; init; }
}

public sealed record CisFeatureRepositoryWork(string Id, string RepositoryId, string Title, string Scope,
    IReadOnlyList<string> DependsOn, IReadOnlyList<string> ChangeIds);
public sealed record CisFeatureNavigationEntry(CisFeatureIntakePlan Plan, string Status, int ReviewedPages,
    int TotalPages, string NextPage, IReadOnlyList<CisFeatureRepositoryWork> RepositoryWork, IReadOnlyList<string> Errors)
{
    public IReadOnlyList<CisFeatureStoryLink> Stories { get; init; } = [];
}
public sealed record CisFeatureStoryLink(string Id, string Title, string Phase, IReadOnlyList<string> RepositoryIds, string Status)
{
    public IReadOnlyList<CisFeatureStoryTaskLink> Tasks { get; init; } = [];
}
public sealed record CisFeatureNavigationResult(CisWorkspace? Workspace, IReadOnlyList<CisFeatureNavigationEntry> Features,
    IReadOnlyList<string> Errors)
{
    public IReadOnlyList<CisBacklogFeature> BacklogFeatures { get; init; } = [];
    public int ExitCode => Errors.Count == 0 ? 0 : 5;
}

public sealed record CisBacklogFeature(string Id, string RequirementId, string Title, string Status,
    IReadOnlyList<string> DependsOn, IReadOnlyList<string> Issues, bool CanStart, string InputHash);

public sealed record CisFeatureSourceUpdatePlan(string Slug, string Title, string IncomingPath,
    string PreviousSourcePath, string SourcePath, string PreviousRequestPath, string PreviousSourceHash,
    string SourceHash, string PlanHash, long PreviousBytes, long IncomingBytes,
    IReadOnlyList<string> AddedDecisions, IReadOnlyList<string> RemovedDecisions,
    int RetainedDecisionAnswers, IReadOnlyList<string> PagesRequiringReview);

public sealed record CisFeatureSourceUpdateResult(string Status, CisFeatureSourceUpdatePlan? Plan,
    IReadOnlyList<string> Errors, bool Applied, bool ConfirmationRequired = false)
{
    public int ExitCode => Errors.Count > 0 ? 5 : ConfirmationRequired ? 3 : 0;
}
