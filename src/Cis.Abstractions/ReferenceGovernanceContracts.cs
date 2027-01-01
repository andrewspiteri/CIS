namespace Cis.Abstractions;

public sealed record CisReferenceDiscoveryContext(
    string RepositoryPath,
    string DocumentationPath,
    string RepositoryId);

public sealed record CisReferenceSourceFile(
    string RelativePath,
    string Content);

public sealed record CisReferenceObservation(
    string Kind,
    string Identity,
    string DisplayName,
    string SourcePath,
    int? Line,
    IReadOnlyList<string> Aliases,
    IReadOnlyDictionary<string, string>? Properties = null);

/// <summary>
/// Discovers one governed reference family from repository source. Providers are
/// deterministic and may not mutate canonical documentation.
/// </summary>
public interface ICisReferenceProvider
{
    string Kind { get; }

    string CanonicalFileName { get; }

    string Description { get; }

    bool Supports(string relativePath);

    IReadOnlyList<CisReferenceObservation> Discover(
        CisReferenceDiscoveryContext context,
        CisReferenceSourceFile source);
}

/// <summary>Assesses live source and canonical reference state without writing inventory or documentation.</summary>
public interface ICisReferenceAssessment
{
    CisReferenceAssessment Assess(string repositoryPath);
    IReadOnlySet<string>? ChangedFamilies(string repositoryPath, string baseRevision) => null;
    CisReferenceChangeScope? CompareScope(string repositoryPath, string baseRevision, IReadOnlyCollection<string> declaredPaths)
        => ChangedFamilies(repositoryPath, baseRevision) is { } families ? new(families, null) : null;
    void PersistReusableAssessment(string repositoryPath) { }
}

/// <summary>Reports changed reference families and the independently assessed physical schema scope.</summary>
public sealed record CisReferenceChangeScope(IReadOnlySet<string> Families, bool? PhysicalSchemaChanged);

public sealed record CisReferenceAssessment(string? RepositoryPath, string? RepositoryId,
    bool RepositoryConfigurationValid, IReadOnlyList<CisReferenceFamilyAssessment> Families,
    IReadOnlyList<CisReferenceCoverageFinding> Findings);

public sealed record CisReferenceFamilyAssessment(string Kind, string CanonicalPath, string Applicability,
    string Coverage, IReadOnlyList<string> SourcePaths, string SourceDigest, string SemanticDigest,
    IReadOnlyList<CisReferenceObservation> Facts, bool CanonicalAvailable, int CanonicalEntries,
    int ExaminedSources = 0, int ReusedSources = 0);

public sealed record CisReferenceCoverageFinding(string Code, string Message, string Remediation,
    IReadOnlyList<string> Evidence, string Severity = "error", string Kind = "schema");

/// <summary>Discovers a selected schema across a single bounded source snapshot without executing the target.</summary>
public interface ICisSchemaReferenceProvider
{
    CisSchemaReferenceDiscovery Discover(CisReferenceDiscoveryContext context, IReadOnlyList<CisReferenceSourceFile> sources);
}

public sealed record CisSchemaReferenceDiscovery(IReadOnlyList<CisReferenceObservation> Observations,
    IReadOnlyList<string> SourcePaths, string Applicability, string Coverage, IReadOnlyList<CisReferenceCoverageFinding> Findings)
{
    public IReadOnlyList<string> VerifiedExportSources { get; init; } = [];
}

/// <summary>Uses the shared source discovery scope before the repository has a documentation catalog.</summary>
public interface ICisSchemaReferenceDiscovery
{
    CisSchemaReferenceDiscovery DiscoverSchema(CisReferenceDiscoveryContext context);
}
