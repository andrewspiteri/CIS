using System.Text.Json;
using System.Text.Json.Nodes;
using Cis.Abstractions;

namespace Cis.Modules.Agent;

public sealed partial class AgentService
{
    private const string LocalStoryCoverageSelector = ".cis/coverage-scope.json";

    private sealed record PinnedLocalStoryCandidate(CisWorkspaceRepository Repository, string WorkingDirectory,
        string BaselineRevision, string BaselineTree, string CandidateRevision, string CandidateTree, string InputDigest,
        IReadOnlyList<string> ChangedPaths, StoryNativeVerification NativeVerification, bool OperatorCoverageRebound);

    private PinnedLocalStoryCandidate PinLocalStoryCandidate(CisRepositoryContext context, CisStoryTaskWork work,
        StoryWorkBinding binding, CisWorkspaceRepository target, string sourcePath, string expectedInputDigest,
        List<string> diagnostics, string? retainedNativeScope = null)
    {
        if (binding is not { ScopedExecution: { } scoped, Identity: { } owner }
            || work.Repositories.Count != 1 || work.Repositories[0].Id != target.Id
            || !SameLocalStoryPath(work.Repositories[0].RepositoryPath, target.RepositoryPath) || target.Role != "participant" || !target.IsProductOwned
            || _resolver.Resolve(target.RepositoryPath).Context is not { } targetContext || targetContext.RepositoryId != target.Id
            || !SameLocalStoryPath(targetContext.RepositoryPath, target.RepositoryPath))
            throw new InvalidDataException("A retained candidate requires one exact scoped, product-owned story participant.");
        var findings = ValidateScopedNativeStory(binding.Authority, targetContext, owner.ChangeId, owner.TaskId, scoped);
        if (findings.Count > 0) throw new InvalidDataException(string.Join("\n", findings));

        var authorization = CisOutcomeAuthority.Read(binding.Authority, owner.ChangeId)
            ?? throw new InvalidDataException("The exact outcome authorization for the local candidate is unavailable.");
        var task = ReadOutcomeTask(binding.Authority, authorization, owner.TaskId);
        ValidateOutcomeTaskScope(authorization, task);
        var taskScopes = OutcomeTaskScopes(task);
        var comparer = StringComparer.FromComparison(CisPathSafety.PlatformComparison);
        var approvedPaths = authorization.Request.Scope.Where(scope => taskScopes.Contains(scope.Id, StringComparer.Ordinal))
            .SelectMany(scope => scope.Paths);
        var workPaths = task.TryGetProperty("workPaths", out var paths) && paths.ValueKind == JsonValueKind.Array
            ? paths.EnumerateArray().Select(path => path.GetString() ?? "").ToArray() : [];
        var approvedOutputs = approvedPaths.Intersect(workPaths, comparer).Intersect(work.Task.RequiredOutputs, comparer).ToHashSet(comparer);
        var operatorCoverageAuthorized = authorization.Request.Scope.Any(scope => !taskScopes.Contains(scope.Id, StringComparer.Ordinal)
            && scope.Paths.Count == 1 && scope.Paths[0] == LocalStoryCoverageSelector);

        if (!Path.IsPathFullyQualified(sourcePath)) throw new InvalidDataException("Supply the absolute directory of the retained local Git worktree.");
        sourcePath = Path.GetFullPath(sourcePath);
        if (!LocalStoryStorageContains(authorization.Request.Storage, target.RepositoryPath, sourcePath)
            || !File.Exists(StorySafePath(sourcePath, ".git"))
            || !SameLocalStoryPath(StoryGit(sourcePath, ["rev-parse", "--show-toplevel"]).Trim(), sourcePath)
            || !SameLocalStoryPath(StoryGit(sourcePath, ["rev-parse", "--path-format=absolute", "--git-common-dir"]).Trim(),
                StoryGit(target.RepositoryPath, ["rev-parse", "--path-format=absolute", "--git-common-dir"]).Trim()))
            throw new InvalidDataException("The candidate must be a Git worktree of the participant under its authorized local storage.");

        var baseline = StoryGit(target.RepositoryPath, ["rev-parse", "--verify", "HEAD^{commit}"]).Trim();
        if (!TryReadChangedFiles(target.RepositoryPath, out var targetChanges) || targetChanges.Count != 0
            || !TryReadChangedFiles(sourcePath, out var sourceChanges) || sourceChanges.Count is 0 or > 200)
            throw new InvalidDataException("The registered participant must be clean and the retained candidate must have bounded changes.");
        long changedBytes = 0;
        foreach (var path in sourceChanges)
        {
            if (path != LocalStoryCoverageSelector || !operatorCoverageAuthorized)
            {
                ValidateStoryOutput(path);
                if (!approvedOutputs.Contains(path)) throw new InvalidDataException("The retained candidate changes a path outside the approved task: " + path);
            }
            var file = new FileInfo(StorySafePath(sourcePath, path));
            if (!file.Exists || file.Length > 10_485_760 || (changedBytes += file.Length) > 52_428_800)
                throw new InvalidDataException("The retained candidate's approved outputs must be bounded regular files.");
        }
        var sourceContext = targetContext with { RepositoryPath = sourcePath,
            DocumentationPath = StorySafePath(sourcePath, target.DocumentationRoot),
            CatalogPath = StorySafePath(sourcePath, target.DocumentationRoot.TrimEnd('/') + "/catalog.yml") };
        bool SourceStillMatches() => StoryGit(sourcePath, ["rev-parse", "--verify", "HEAD^{commit}"]).Trim() == baseline
            && CisExecutionIdentity.Capture(sourceContext) == expectedInputDigest;
        if (!SourceStillMatches()) throw new InvalidDataException("The retained candidate differs from the verified input digest or participant baseline.");

        var pinId = NewRunId();
        var snapshotDirectory = StorySafePath(context.RepositoryPath, $"{RootPath}/snapshots/{pinId}");
        var frozenDirectory = StorySafePath(context.RepositoryPath, $"{RootPath}/worktrees/{pinId}/{SafeFile(target.Id)}");
        if (!LocalStoryStorageContains(authorization.Request.Storage, context.RepositoryPath, snapshotDirectory)
            || !LocalStoryStorageContains(authorization.Request.Storage, context.RepositoryPath, frozenDirectory))
            throw new InvalidDataException("The authority does not have approved local storage for a frozen story candidate.");
        var revision = CreateIsolatedSnapshot(context, target with { RepositoryPath = sourcePath }, pinId, diagnostics)
            ?? throw new InvalidDataException("The retained candidate could not be frozen.");
        var baselineTree = StoryGit(sourcePath, ["rev-parse", baseline + "^{tree}"]).Trim();
        var candidateTree = StoryGit(sourcePath, ["rev-parse", revision + "^{tree}"]).Trim();
        var changed = StoryGit(sourcePath, ["diff", "--name-only", "--no-renames", "-z", baseline, revision])
            .Split('\0', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal).ToArray();
        if (StoryGit(sourcePath, ["rev-parse", revision + "^1"]).Trim() != baseline
            || !sourceChanges.SequenceEqual(changed, StringComparer.Ordinal) || !SourceStillMatches())
            throw new InvalidDataException("The worktree changed while CIS froze its approved files.");

        var coverageRebound = changed.Contains(LocalStoryCoverageSelector, StringComparer.Ordinal);
        foreach (var relative in changed)
        {
            CheckLocalStoryBlob(sourcePath, baseline, relative, required: false);
            CheckLocalStoryBlob(sourcePath, revision, relative, required: true);
            if (relative == LocalStoryCoverageSelector && coverageRebound)
            {
                if (!IsStoryCoverageBaseRebind(ReadFrozenStoryDocument(sourcePath, baseline, relative),
                        ReadFrozenStoryDocument(sourcePath, revision, relative), baseline))
                    throw new InvalidDataException("The operator coverage selector may only bind its unchanged production scope to the verified participant baseline.");
            }
            else if (relative.StartsWith(target.DocumentationRoot.TrimEnd('/') + "/", CisPathSafety.PlatformComparison))
            {
                var exactPaths = AuthorizedStoryDocumentPaths(binding, target, relative);
                if (!StoryDocumentPathAuthorized(target, relative, work.Task.RequiredOutputs, exactPaths)
                    || !StoryDocumentContentsAuthorized(target, relative, ReadFrozenStoryDocument(sourcePath, baseline, relative),
                        ReadFrozenStoryDocument(sourcePath, revision, relative))) throw ProtectedStoryDocument(relative);
            }
        }
        if (changed.All(path => path == LocalStoryCoverageSelector))
            throw new InvalidDataException("The retained candidate must contain an approved story output.");

        var proof = ReadStoryNativeUnitEvidence(work, binding,
            new(target, sourcePath, baseline, revision, baseline, expectedInputDigest, binding.ContractDigest),
            "local candidate", SourceStillMatches, retainedNativeScope) ?? throw new InvalidDataException("The approved task has no matching native unit verification for its local candidate.");
        if (coverageRebound && (proof.CoverageSha256 is null || proof.Suite.Coverage?.BaseRevision != baseline))
            throw new InvalidDataException("The re-bound coverage selector requires native changed-production proof at the verified participant baseline.");

        Directory.CreateDirectory(Path.GetDirectoryName(frozenDirectory)!);
        StoryGit(sourcePath, ["worktree", "add", "--detach", frozenDirectory, revision]);
        var frozenContext = sourceContext with { RepositoryPath = frozenDirectory,
            DocumentationPath = StorySafePath(frozenDirectory, target.DocumentationRoot),
            CatalogPath = StorySafePath(frozenDirectory, target.DocumentationRoot.TrimEnd('/') + "/catalog.yml") };
        if (CisExecutionIdentity.Capture(frozenContext) != expectedInputDigest
            || StoryGit(frozenDirectory, ["rev-parse", "HEAD^{tree}"]).Trim() != candidateTree
            || StoryGit(target.RepositoryPath, ["rev-parse", "HEAD"]).Trim() != baseline
            || !TryReadChangedFiles(target.RepositoryPath, out targetChanges) || targetChanges.Count != 0)
            throw new InvalidDataException("The frozen review inputs or the registered participant baseline changed while preparing the candidate.");
        return new(target, frozenDirectory, baseline, baselineTree, revision, candidateTree, expectedInputDigest,
            changed, proof, coverageRebound);
    }

    private static bool LocalStoryStorageContains(CisOwnedStoragePolicy storage, string repository, string path)
        => storage.Roots.Any(root => SameLocalStoryPath(root.RepositoryPath, repository)
            && CisPathSafety.TryResolveUnderRoot(repository, root.Path, out var directory)
            && CisPathSafety.IsUnderRoot(directory, path) && !CisPathSafety.IsReparsePoint(repository)
            && !CisPathSafety.ContainsReparsePoint(repository, path));

    private static bool SameLocalStoryPath(string left, string right)
        => Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)).Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)), CisPathSafety.PlatformComparison);

    private static void CheckLocalStoryBlob(string worktree, string revision, string relative, bool required)
    {
        var entry = StoryGit(worktree, ["--literal-pathspecs", "ls-tree", revision, "--", relative]).TrimEnd('\r', '\n');
        if (entry.Length == 0 && !required) return;
        var fields = entry.Split([' ', '\t'], 4, StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != 4 || fields[0] != "100644" || fields[1] != "blob" || fields[3] != relative
            || !long.TryParse(StoryGit(worktree, ["cat-file", "-s", fields[2]]).Trim(), out var length) || length > 10_485_760)
            throw new InvalidDataException("A retained task output must be a bounded regular Git file: " + relative);
    }

    internal static bool IsStoryCoverageBaseRebind(string? before, string? after, string baselineRevision)
    {
        if (before is null || after is null || before.Length > 65_536 || after.Length > 65_536) return false;
        try
        {
            if (JsonNode.Parse(before) is not JsonObject previous || JsonNode.Parse(after) is not JsonObject current
                || previous["schemaVersion"]?.GetValue<int>() != 1 || previous["baseRevision"]?.GetValue<string>() is not { Length: 40 or 64 }
                || current["baseRevision"]?.GetValue<string>() != baselineRevision || previous["baseRevision"]?.GetValue<string>() == baselineRevision
                || previous["productionPaths"] is not JsonArray { Count: > 0 }) return false;
            previous.Remove("baseRevision");
            current.Remove("baseRevision");
            return JsonNode.DeepEquals(previous, current);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException or FormatException) { return false; }
    }
}
