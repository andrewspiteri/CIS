using Cis.Abstractions;

namespace Cis.Modules.Agent;

public sealed partial class AgentService
{
    // Keep the latest review workspace and the original review artifacts. A prior
    // successful, byte-equivalent read-only copy needs no independent recovery tree.
    private static AgentResult RetireSupersededReview(CisRepositoryContext context, AgentResult reviewed)
    {
        if (reviewed.Run is not { Manifest.Status: CisAgentRunStates.Succeeded } current
            || current.Result?.Review is null || current.Artifacts.Any(item => !item.Valid)) return reviewed;
        try
        {
            foreach (var prior in reviewed.Runs.Where(item => item.RunId != current.Manifest.RunId
                && item.TaskId == BrdReviewTask && item.ChangeId == ProductAuthoringChange && item.IsolatedWorktree
                && item.Status == CisAgentRunStates.Succeeded && item.Permission == CisAgentPermissions.ReadOnly
                && item.AcceptedScopeDigest == current.Manifest.AcceptedScopeDigest && item.Work is null
                && SafeRunId(item.RunId)).Take(2))
            {
                var root = Path.GetFullPath(Path.Combine(context.RepositoryPath, RootPath, "workspaces", prior.RunId, SafeFile(context.RepositoryId)));
                if (!Directory.Exists(root) || !string.Equals(root, prior.WorkingDirectory, CisPathSafety.PlatformComparison)
                    || CisPathSafety.ContainsReparsePoint(context.RepositoryPath, root) || CisPathSafety.ContainsReparsePointInTree(root)
                    || !Directory.Exists(Path.Combine(root, ".git"))) continue;
                var issues = new List<string>();
                var view = ReadRun(context, prior.RunId, issues);
                if (issues.Count > 0 || view?.Result?.Review is null || view.Result.ChangedFiles.Count != 0
                    || !view.Artifacts.Any(item => item.Path == "brd-review.md") || view.Artifacts.Any(item => !item.Valid)
                    || StoryGit(root, ["status", "--porcelain", "--untracked-files=all", "--ignored=matching"]).Length != 0
                    || StoryGit(root, ["rev-list", "--all", "--count"]).Trim() != "1"
                    || StoryGit(root, ["rev-parse", "HEAD^{tree}"]).Trim() != StoryGit(current.Manifest.WorkingDirectory, ["rev-parse", "HEAD^{tree}"]).Trim())
                    continue;
                // The independent repo was initialized locally by CreateScratchWorkspace.
                // Recheck the raw copies too, because Git can normalize text on checkout.
                var files = StoryGit(root, ["ls-files", "-z"]).Split('\0', StringSplitOptions.RemoveEmptyEntries);
                if (files.Length == 0 || files.Any(path => DigestOptional(StorySafePath(root, path))
                    != DigestOptional(StorySafePath(current.Manifest.WorkingDirectory, path)))) continue;
                if (OperatingSystem.IsWindows())
                    foreach (var file in Directory.EnumerateFiles(Path.Combine(root, ".git", "objects"), "*", SearchOption.AllDirectories))
                        File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
                Directory.Delete(root, recursive: true);
                var parent = Path.GetDirectoryName(root)!;
                if (!Directory.EnumerateFileSystemEntries(parent).Any()) Directory.Delete(parent);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        { return reviewed with { Diagnostics = [.. reviewed.Diagnostics, "INFO: Review workspace held. " + Limit(error.Message)] }; }
        return reviewed;
    }

    private static void RetireStoryTree(CisRepositoryContext context, StoryCandidate candidate, string runId,
        string path, string expectedHead)
    {
        var repository = candidate.Repository.RepositoryPath;
        var expected = Path.GetFullPath(Path.Combine(context.RepositoryPath, RootPath, "worktrees", runId, SafeFile(candidate.Repository.Id)));
        if (runId != SafeFile(runId) || !string.Equals(expected, Path.GetFullPath(path), CisPathSafety.PlatformComparison)
            || !CisPathSafety.IsUnderRoot(context.RepositoryPath, expected)
            || CisPathSafety.ContainsReparsePoint(context.RepositoryPath, expected) || CisPathSafety.ContainsReparsePointInTree(expected)
            || !File.Exists(Path.Combine(expected, ".git"))
            || !string.Equals(Path.GetFullPath(StoryGit(path, ["rev-parse", "--show-toplevel"]).Trim()), expected, CisPathSafety.PlatformComparison)
            || StoryGit(path, ["rev-parse", "--path-format=absolute", "--git-common-dir"]).Trim()
                != StoryGit(repository, ["rev-parse", "--path-format=absolute", "--git-common-dir"]).Trim()
            || StoryGit(path, ["rev-parse", "HEAD"]).Trim() != expectedHead
            || StoryGit(path, ["rev-parse", "--abbrev-ref", "HEAD"]).Trim() != "HEAD")
            throw new InvalidDataException("The detached worktree no longer matches the original run.");

        if (expectedHead != candidate.Candidate)
        {
            // Compare the entire worktree, including additions, to the adopted tree with an
            // independent index. Never reset files, discard staged edits or force a removal.
            StoryGit(path, ["diff", "--cached", "--quiet", expectedHead, "--"]);
            var index = Path.Combine(Path.GetDirectoryName(expected)!, ".verify-" + Guid.NewGuid().ToString("N"));
            var environment = new Dictionary<string, string> { ["GIT_INDEX_FILE"] = index };
            try
            {
                foreach (var args in new[]
                {
                    new[] { "read-tree", candidate.Candidate },
                    new[] { "diff", "--quiet", candidate.Candidate, "--" },
                    new[] { "ls-files", "--others", "-z" }
                })
                {
                    var result = Git(path, args, environment);
                    if (result.ExitCode != 0 || result.TimedOut || result.OutputTruncated || result.StandardOutput.Length != 0)
                        throw new InvalidDataException("The implementation has extra or changed files.");
                }
            }
            finally { if (File.Exists(index)) File.Delete(index); }
            // Only move the detached HEAD of this exact private checkout. The real branch,
            // source files and the caller's index are never touched.
            StoryGit(path, ["update-ref", "--no-deref", "HEAD", candidate.Candidate, expectedHead]);
            StoryGit(path, ["read-tree", candidate.Candidate]);
        }
        if (StoryGit(path, ["status", "--porcelain", "--untracked-files=all", "--ignored=matching"]).Length != 0)
            throw new InvalidDataException("The isolated worktree has remaining changes or ignored output.");
        StoryGit(repository, ["worktree", "remove", "--", expected]);
        var parent = Path.GetDirectoryName(expected)!;
        if (!Directory.EnumerateFileSystemEntries(parent).Any()) Directory.Delete(parent);
    }
}
