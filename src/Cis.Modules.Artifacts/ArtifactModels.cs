namespace Cis.Modules.Artifacts;

public sealed record ArtifactRetentionRule(
    string Family,
    string Path,
    int RetainDays,
    int KeepLatest,
    string Action,
    long? MaximumBytes = null)
{
    public long? MaximumFiles { get; init; }
}

public sealed record ArtifactFamilyStorage(
    string Family,
    long LiveBytes,
    long ProtectedBytes,
    long CandidateBytes,
    long PlannedLiveBytes,
    long? MaximumBytes,
    bool BudgetExceeded,
    bool BudgetBlocked)
{
    public long LiveFiles { get; init; }
    public long CandidateFiles { get; init; }
    public long? MaximumFiles { get; init; }
}

public sealed record ArtifactUsage(string Root, string? Family, string Disposition, long Files, long Bytes);
public sealed record ArtifactCensus(string Scope, IReadOnlyList<ArtifactUsage> Usage,
    IReadOnlyList<string> Warnings, int SkippedLinks, long? AvailableFreeBytes)
{
    public bool Complete => Warnings.Count == 0;
    public long Files => Usage.Sum(item => item.Files);
    public long Bytes => Usage.Sum(item => item.Bytes);
    public long UnknownBytes => Usage.Where(item => item.Disposition == "unknown").Sum(item => item.Bytes);
}

public sealed record ArtifactStorageTotals(
    long ConfiguredLiveBytes,
    long ArchiveBytes,
    long ManagementBytes,
    long TotalReportedBytes);

public sealed record LocalArtifactEntry(
    string Family,
    string Path,
    string Kind,
    long SizeBytes,
    string Digest,
    string LastWriteUtc,
    bool Candidate,
    string Action)
{
    public bool Protected { get; init; }
    public long FileCount { get; init; }
}

public sealed record ArtifactArchiveManifest(
    int SchemaVersion,
    string ArchiveId,
    string CreatedUtc,
    string Family,
    string ZipPath,
    string ZipDigest,
    IReadOnlyList<LocalArtifactEntry> Entries);

public sealed record ArtifactOperationResult(
    string Status,
    string? RepositoryPath,
    IReadOnlyList<ArtifactRetentionRule> Rules,
    IReadOnlyList<LocalArtifactEntry> Entries,
    IReadOnlyList<ArtifactArchiveManifest> Archives,
    IReadOnlyList<string> Outputs,
    IReadOnlyList<string> Errors,
    bool Applied)
{
    public IReadOnlyList<ArtifactFamilyStorage> FamilyStorage { get; init; } = [];
    public ArtifactStorageTotals? Storage { get; init; }
    public ArtifactCensus? Census { get; init; }
    public bool DigestsIncluded { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public IReadOnlyList<string> Removed { get; init; } = [];
    public Cis.Abstractions.CisOwnedStorageResult? OwnedStorage { get; init; }
    public Cis.Abstractions.CisAgentWorkResult? Work { get; init; }
    public int ExitCode => Errors.Count > 0 ? 4 : 0;
}
