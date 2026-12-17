namespace Cis.Abstractions;

/// <summary>Shared grammar and containment checks for native collector report selectors.</summary>
public static class CisCoverageSelector
{
    public static bool TryResolveRoot(string repository, string selector, out string root, out bool recursive)
    {
        root = string.Empty;
        recursive = selector.Contains("/**/", StringComparison.Ordinal);
        var parts = selector.Split(recursive ? "/**/" : "/*/", StringSplitOptions.None);
        return parts.Length == 2 && !parts[0].Contains('*', StringComparison.Ordinal)
            && parts[1] == "coverage.cobertura.xml"
            && CisPathSafety.TryResolveUnderRoot(repository, parts[0], out root)
            && CisPathSafety.IsUnderRoot(Path.Combine(repository, ".cis/local"), root)
            && !CisPathSafety.ContainsReparsePoint(repository, root);
    }

    public static string ResolveReport(string repository, string selector)
    {
        if (!TryResolveRoot(repository, selector, out var root, out var recursive))
            throw new InvalidDataException("Coverage selector must be a scoped .cis/local/<run>/*/coverage.cobertura.xml (or ** descendant) path without linked parents.");
        var files = Directory.Exists(root) ? CisPathSafety.EnumerateFiles(root).Take(10_001).ToArray() : [];
        if (files.Length > 10_000) throw new InvalidDataException("Coverage selection exceeds 10,000 files.");
        var matches = files.Where(path => Path.GetFileName(path) == "coverage.cobertura.xml"
            && (recursive || Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar).Length == 2)).ToArray();
        if (matches.Length != 1 || CisPathSafety.ContainsReparsePoint(repository, matches[0]))
            throw new InvalidDataException("Coverage selector must match exactly one native report; retain separate run/target directories.");
        return matches[0];
    }
}
