using Cis.Abstractions;

namespace Cis.Modules.Artifacts;

public sealed partial class ArtifactRetentionService
{
    // A census never grants eligibility. Walk each directory once and aggregate in memory
    // by immediate child and disposition. No payload reads or per-file output.
    private static ArtifactCensus Census(CisRepositoryContext context, string? under,
        IReadOnlyList<LocalArtifactEntry> entries, CisOwnedStorageResult owned, IReadOnlyList<ArtifactRetentionRule> rules)
    {
        var warnings = new List<string>();
        var scope = string.IsNullOrEmpty(under) ? ".cis/local" : under.Replace('\\', '/').TrimEnd('/');
        if (scope != ".cis/local" && (!scope.StartsWith(".cis/local/", StringComparison.Ordinal)
            || scope.Split('/').Any(piece => piece is "" or "." or ".." || piece.Contains(':'))))
            return new(scope, [], ["Select a directory below .cis/local."], 0, null);
        var root = Path.GetFullPath(Path.Combine(context.RepositoryPath, scope));
        if (CisPathSafety.ContainsReparsePoint(context.RepositoryPath, root))
            return new(scope, [], ["The census root is linked or inaccessible."], 1, null);
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var selected = entries.GroupBy(entry => entry.Path, comparer).ToDictionary(group => group.Key, group => group.First(), comparer);
        // A family filter limits detailed ranking only. Keep other known families visible
        // without assigning them eligibility or re-reading their payloads.
        foreach (var rule in rules)
            if (!entries.Any(entry => entry.Family == rule.Family))
                selected.TryAdd(rule.Path, new(rule.Family, rule.Path, "directory", 0, "", "", false, "retain") { Protected = true });
        var totals = new Dictionary<(string Root, string? Family, string Disposition), (long Files, long Bytes)>();
        int links = 0;
        long? free = null;
        try { free = new DriveInfo(Path.GetPathRoot(root)!).AvailableFreeSpace; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false };
        var local = new DirectoryInfo(root);
        var stack = new Stack<(DirectoryInfo Directory, string Prefix, string? Root, LocalArtifactEntry? Entry)>();
        LocalArtifactEntry? inherited = null;
        for (var prefix = scope; prefix.Contains('/'); prefix = prefix[..prefix.LastIndexOf('/')])
            if (selected.TryGetValue(prefix, out inherited)) break;
        stack.Push((local, scope, null, inherited));
        while (stack.TryPop(out var folder))
        {
            try
            {
                foreach (var item in folder.Directory.EnumerateFileSystemInfos("*", options))
                {
                    if ((item.Attributes & FileAttributes.ReparsePoint) != 0) { links++; continue; }
                    var relative = folder.Prefix + "/" + item.Name;
                    var childRoot = folder.Root ?? relative;
                    var entry = folder.Entry ?? selected.GetValueOrDefault(relative);
                    if (item is DirectoryInfo directory)
                    {
                        stack.Push((directory, relative, childRoot, entry));
                        continue;
                    }
                    var file = (FileInfo)item;
                    var group = (folder.Root ?? scope, entry?.Family, Disposition(relative, file, entry, owned));
                    var prior = totals.GetValueOrDefault(group);
                    totals[group] = (prior.Files + 1, checked(prior.Bytes + file.Length));
                }
            }
            catch (DirectoryNotFoundException) when (folder.Directory == local && scope == ".cis/local") { }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                if (warnings.Count < 32) warnings.Add($"Incomplete scan of {folder.Prefix}: {ex.Message}");
            }
        }
        return new(scope, totals.Select(pair => new ArtifactUsage(pair.Key.Root, pair.Key.Family, pair.Key.Disposition,
            pair.Value.Files, pair.Value.Bytes)).OrderByDescending(item => item.Bytes).ThenBy(item => item.Root, comparer).ToArray(),
            warnings, links, free);
    }

    private static string Disposition(string relative, FileInfo file, LocalArtifactEntry? entry, CisOwnedStorageResult owned)
    {
        if (relative is CisAgentWorkPaths.Ledger or CisAgentWorkPaths.Lock or CisAgentWorkPaths.Adoption or StateRoot + "/operation.lock")
            return "protected";
        if (owned.Storage is { } storage && storage.ProtectedPaths.Any(path => UnderStoragePath(path, file.FullName))) return "protected";
        if (entry?.Candidate == true) return entry.Action == "delete" ? "reclaimable" : "archivable";
        if (relative.StartsWith(StateRoot + "/archive/", StringComparison.Ordinal)) return "archived";
        if (relative.StartsWith(StateRoot + "/", StringComparison.Ordinal)) return "management";
        if (entry?.Family is "graph" or "index-cards" or "ai-cache" or "build-cache") return "reusable";
        if (entry is not null) return entry.Protected ? "protected" : "retained";
        if (owned.Storage?.OwnedPaths.Any(path => UnderStoragePath(path, file.FullName)) == true) return "owned";
        return "unknown";
    }
}
