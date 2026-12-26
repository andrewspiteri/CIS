using System.Text.Json;
using Cis.Abstractions;

namespace Cis.Modules.Artifacts;

public sealed partial class ArtifactRetentionService : ICisNativeArtifactRetention
{
    private const string MutationPath = ".cis/local/testing/mutation";
    private const string IncrementalPath = ".cis/local/testing/incremental";

    // Called after successful native postflight, under the producer's existing run.lock.
    // Reuse the normal deletion plan, delegated reservation and receipts. No second attempt.
    public IReadOnlyList<string> RetireSupersededRuns(string repository, string profileId,
        ICisNativeWorkScope owner, FileStream lease)
    {
        try
        {
            var context = Resolve(repository, out var errors);
            if (context is null) return errors;
            if (!lease.CanWrite || !string.Equals(lease.Name, Path.GetFullPath(Path.Combine(repository, MutationPath, "run.lock")),
                CisPathSafety.PlatformComparison)) return ["Retention held. Missing the original testing lease."];
            var rule = ReadRules(context, errors).SingleOrDefault(item =>
                item.Path == MutationPath + "/" + profileId + "/runs" && item.Action == "delete");
            if (errors.Count != 0 || rule is null) return errors;
            var association = new CisNativeWorkOptions(owner.Reference.ChangeId, owner.Reference.TaskId,
                AuthorityPath: owner.AuthorityPath, Actor: owner.Actor);
            var plan = InspectFamilies(repository, rule.Family, association);
            if (plan.Errors.Count != 0) return plan.Errors;
            var eligible = new HashSet<string>(StringComparer.Ordinal);
            var held = new List<string>();
            foreach (var entry in plan.Entries.Reverse().Where(item => item.Candidate).Take(4))
            {
                if (owner.Remaining < TimeSpan.FromSeconds(2)) break;
                var summary = Path.Combine(repository, entry.Path, "summary.json");
                if (!File.Exists(summary) || CisPathSafety.ContainsReparsePoint(repository, summary)
                    || new FileInfo(summary).Length is <= 0 or > 1048576
                    || !OnlyNativeEvidence(Path.GetDirectoryName(summary)!))
                {
                    held.Add("Retained unverified run " + entry.Path);
                    continue;
                }
                using var record = JsonDocument.Parse(File.ReadAllBytes(summary));
                var root = record.RootElement;
                if (root.GetProperty("profileId").GetString() != profileId
                    || root.GetProperty("runId").GetString() != Path.GetFileName(entry.Path)
                    || root.GetProperty("summaryPath").GetString() != entry.Path + "/summary.json"
                    || !root.TryGetProperty("workReference", out var reference)
                    || reference.Deserialize<CisAgentWorkReference>(JsonOptions) is not { } prior
                    || prior.AdoptionId != owner.Reference.AdoptionId || prior.AuthorityRepositoryId != owner.Reference.AuthorityRepositoryId
                    || prior.ChangeId != owner.Reference.ChangeId || prior.OwnerTaskId != owner.Reference.OwnerTaskId
                    || prior.TaskId != owner.Reference.TaskId || prior.ExecutionId == owner.Reference.ExecutionId
                    || NativeWorkController is not { } controller
                    || !CisNativeWorkSettlement.Complete(controller.InspectSettlement(owner.AuthorityPath, prior), prior))
                {
                    held.Add("Retained run without matching owner and settlement " + entry.Path);
                    continue;
                }
                eligible.Add(entry.Path);
            }
            if (eligible.Count == 0) return held;
            var result = GovernedOperation(repository, "clean", association, true,
                () => EstimateGrowth(plan with { Entries = plan.Entries.Where(item => eligible.Contains(item.Path)).ToArray() }, false),
                () => CleanCore(repository, rule.Family, true, eligible), rule.Family, producer: owner);
            return [.. held, .. result.Errors.Select(message => "Superseded native retention held. " + message)];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
            or InvalidOperationException or JsonException or KeyNotFoundException or ArgumentException or OverflowException)
        { return ["Superseded native retention held. " + error.Message]; }
    }

    private static bool OnlyNativeEvidence(string folder)
    {
        if (CisPathSafety.ContainsReparsePointInTree(folder)) return false;
        foreach (var file in CisPathSafety.EnumerateFiles(folder))
        {
            var name = Path.GetRelativePath(folder, file).Replace('\\', '/');
            if (name is "summary.json" or "stdout.log" or "stderr.log" or "native-result.json"
                or "native-result.json.assessment.json" or "health/stdout.log" or "health/stderr.log") continue;
            if (name.StartsWith("logs/", StringComparison.Ordinal)
                && Path.GetExtension(name).ToLowerInvariant() is ".txt" or ".log") continue;
            return false;
        }
        return true;
    }

    // Only the two supported layouts may be expanded. Each profile is ranked independently,
    // including retired profiles no longer in the active testing catalog.
    private static void ExpandProfiles(CisRepositoryContext context, ArtifactRetentionRule template,
        List<ArtifactRetentionRule> rules, List<string> errors)
    {
        var mutation = template.Path == MutationPath + "/*/runs";
        if (!mutation && (template.Path != IncrementalPath + "/*/reports" || template.Action != "preserve"))
        {
            errors.Add($"Unsupported profile retention path: {template.Path}");
            return;
        }
        var root = FullLocalPath(context, mutation ? MutationPath : IncrementalPath, errors);
        if (root is null || !Directory.Exists(root)) return;
        try
        {
            foreach (var profile in new DirectoryInfo(root).EnumerateDirectories("*", MetadataOptions(false)).OrderBy(dir => dir.Name, StringComparer.Ordinal))
            {
                if (!ValidArchiveId(profile.Name) || profile.Name.StartsWith('.') || profile.Name == "runs") continue;
                var path = template.Path.Replace("/*/", "/" + profile.Name + "/", StringComparison.Ordinal);
                var full = FullLocalPath(context, path, errors);
                if (full is not null && Directory.Exists(full)
                    && !rules.Any(item => string.Equals(item.Path, path, CisPathSafety.PlatformComparison)))
                    rules.Add(template with { Family = template.Family + "-" + profile.Name, Path = path });
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { errors.Add($"Incomplete profile inventory: {ex.Message}"); }
    }

    private static string? CurrentNativeRun(CisRepositoryContext context, ArtifactRetentionRule rule, List<string> errors)
    {
        if (!rule.Path.StartsWith(MutationPath + "/", StringComparison.Ordinal)
            || !rule.Path.EndsWith("/runs", StringComparison.Ordinal) || rule.Path == MutationPath + "/runs") return null;
        var runs = Path.GetFullPath(Path.Combine(context.RepositoryPath, rule.Path));
        var profile = Path.GetDirectoryName(runs)!;
        var marker = Path.Combine(profile, "latest-run.json");
        try
        {
            if (!File.Exists(marker) || File.Exists(Path.Combine(context.RepositoryPath, MutationPath, "native-scratch.json")))
                return runs;
            if (CisPathSafety.ContainsReparsePoint(context.RepositoryPath, marker) || new FileInfo(marker).Length is <= 0 or > 16384)
                throw new InvalidDataException("Unsafe or oversized current-run marker.");
            using var json = JsonDocument.Parse(File.ReadAllBytes(marker));
            var root = json.RootElement;
            if (root.GetProperty("profileId").GetString() != Path.GetFileName(profile))
                throw new InvalidDataException("Unexpected profile identity.");
            if (root.TryGetProperty("status", out var state) && state.GetString() is "running" or "held" or "settlement-required") return runs;
            if (!root.TryGetProperty("summaryPath", out var value) || value.ValueKind == JsonValueKind.Null) return runs;
            var relative = value.GetString() ?? "";
            var full = FullLocalPath(context, relative, errors);
            if (full is null || !File.Exists(full) || Path.GetFileName(full) != "summary.json"
                || !string.Equals(Path.GetDirectoryName(Path.GetDirectoryName(full)), runs, CisPathSafety.PlatformComparison))
                throw new InvalidDataException("Missing or invalid current summary.");
            return Path.GetDirectoryName(full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or
            JsonException or InvalidOperationException or KeyNotFoundException)
        {
            errors.Add($"Cannot establish current evidence for {rule.Family}: {ex.Message}");
            return runs;
        }
    }
}
