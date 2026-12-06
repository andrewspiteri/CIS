using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cis.Abstractions;

namespace Cis.Modules.Docs;

internal sealed partial class DocumentationMaintenanceService
{
    private static readonly JsonSerializerOptions ResolutionJson = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private static string? ResolveCommit(CisRepositoryContext context, string revision)
    {
        if (revision.IndexOf('\0', StringComparison.Ordinal) >= 0) return null;
        var root = Git(context.RepositoryPath, "rev-parse", "--show-toplevel")?.Trim();
        if (string.IsNullOrEmpty(root) || !Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)).Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(context.RepositoryPath)), CisPathSafety.PlatformComparison))
            return null;
        var commit = Git(context.RepositoryPath, "rev-parse", "--verify", "--end-of-options", revision + "^{commit}")?.Trim();
        return commit is not null && CommitId().IsMatch(commit) ? commit : null;
    }

    private static Dictionary<string, string>? ReadDelta(CisRepositoryContext context, string commit)
    {
        var tracked = Git(context.RepositoryPath, "diff", "--name-only", "-z", "--no-renames", commit, "--");
        var untracked = Git(context.RepositoryPath, "ls-files", "--others", "--exclude-standard", "-z");
        if (tracked is null || untracked is null) return null;

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in (tracked + untracked).Split('\0', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal))
        {
            if (path.StartsWith(".cis/local/", StringComparison.Ordinal)) continue;
            var absolute = SafePath(context, path);
            if (!File.Exists(absolute)) { result[path] = "removed"; continue; }
            using var stream = File.OpenRead(absolute);
            result[path] = Convert.ToHexStringLower(SHA256.HashData(stream));
        }
        return result;
    }

    private static string? Git(string root, params string[] arguments)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = root, StandardOutputEncoding = Encoding.UTF8 };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        try
        {
            var result = CisProcessSafety.Run(info, TimeSpan.FromSeconds(20));
            return result is { ExitCode: 0, OutputTruncated: false } ? result.StandardOutput : null;
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }

    private static void CheckLinks(Plan plan, CisRepositoryContext context, DocumentationCatalog catalog, HashSet<string>? scopedPaths)
    {
        // Check relevant Markdown links and local assets. Do not fetch external targets.
        foreach (var item in catalog.Documents.Where(item => scopedPaths is not null
                     ? scopedPaths.Contains(item.Path)
                     : item.Id.EndsWith(":reference:erd", StringComparison.Ordinal)
                       || item.Id.EndsWith(":docs:references", StringComparison.Ordinal)))
        {
            var document = Read(context, item.Path);
            if (document is null) continue;
            plan.Basis.Add($"links:{context.RepositoryId}:{item.Path}:{Digest(document)}");
            var directory = Path.GetDirectoryName(SafePath(context, item.Path))!;
            var prose = FencedCode().Replace(document, "");
            foreach (Match match in MarkdownLink().Matches(prose))
            {
                var target = match.Groups["target"].Value.Trim('<', '>');
                if (target.StartsWith("//", StringComparison.Ordinal) || ExternalScheme().IsMatch(target)) continue;
                var hash = target.IndexOf('#', StringComparison.Ordinal);
                var local = Uri.UnescapeDataString(hash >= 0 ? target[..hash] : target);
                if (local.Length > 0 && !local.Contains('.') && !local.Contains('/')) continue;
                var absolute = local.Length == 0 ? SafePath(context, item.Path)
                    : Path.GetFullPath(Path.Combine(directory, local));
                if (!CisPathSafety.IsUnderRoot(context.RepositoryPath, absolute, allowRoot: true)
                    || CisPathSafety.ContainsReparsePoint(context.RepositoryPath, absolute)
                    || (!File.Exists(absolute) && !Directory.Exists(absolute)))
                {
                    Add(plan, context.RepositoryId, "CIS-DOC-MAINT-008", item.Path,
                        $"Local link or asset does not resolve: {target}", "Correct the link or restore its target.");
                }
                else if (hash >= 0 && target.Length > hash + 1 && Path.GetExtension(absolute) == ".md"
                    && !HasHeading(File.ReadAllText(absolute), Uri.UnescapeDataString(target[(hash + 1)..])))
                {
                    Add(plan, context.RepositoryId, "CIS-DOC-MAINT-008", item.Path,
                        $"Local heading does not resolve: {target}", "Update the link to the current Markdown heading.");
                }
            }
        }
    }

    private static bool HasHeading(string document, string fragment)
    {
        if (document.Contains($"id=\"{fragment}\"", StringComparison.Ordinal)
            || document.Contains($"name=\"{fragment}\"", StringComparison.Ordinal)) return true;
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (Match heading in Headings().Matches(FencedCode().Replace(document, "")))
        {
            var text = heading.Groups["text"].Value.Trim().TrimEnd('#').TrimEnd().ToLowerInvariant();
            var slug = string.Concat(text.Select(character => char.IsWhiteSpace(character) ? '-' : character)
                .Where(character => char.IsLetterOrDigit(character) || character is '-' or '_'));
            var index = counts.GetValueOrDefault(slug);
            counts[slug] = index + 1;
            if ((index == 0 ? slug : $"{slug}-{index}") == fragment) return true;
        }
        return false;
    }

    private sealed record DebtEntry(string ObligationId, string Artifact, string SourceDigest, string Owner, string RemediationChange);

    private static void InspectLegacyDebt(Plan plan, CisRepositoryContext context)
    {
        const string policy = ".cis/engineering-adoption.json";
        var content = Read(context, policy);
        if (content is null) return;
        try
        {
            using var document = JsonDocument.Parse(content);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("documentationDebt", out var debt)) return;
            var entries = debt.Deserialize<DebtEntry[]>(ResolutionJson) ?? [];
            plan.Basis.Add($"debt:{context.RepositoryId}:{Digest(debt.GetRawText())}");
            foreach (var entry in entries)
            {
                if (entry is null || string.IsNullOrWhiteSpace(entry.Owner) || string.IsNullOrWhiteSpace(entry.RemediationChange)
                    || string.IsNullOrWhiteSpace(entry.ObligationId) || string.IsNullOrWhiteSpace(entry.SourceDigest)
                    || !CisPathSafety.TryResolveUnderRoot(context.RepositoryPath, entry.Artifact, out _))
                {
                    Add(plan, context.RepositoryId, "CIS-DOC-MAINT-001", policy, "A legacy documentation debt record is incomplete.",
                        "Bind the record to the exact obligation, artifact, source digest, owner and remediation change.");
                    continue;
                }
                var matching = plan.Obligations.Any(item => item.RepositoryId == context.RepositoryId
                    && item.Id == entry.ObligationId && item.Artifact == entry.Artifact && item.SourceDigest == entry.SourceDigest);
                plan.LegacyDebt.Add(new(context.RepositoryId, entry.ObligationId, entry.Artifact, entry.SourceDigest,
                    entry.Owner, entry.RemediationChange, matching));
            }
        }
        catch (JsonException)
        {
            Add(plan, context.RepositoryId, "CIS-DOC-MAINT-001", policy, "The adopted engineering policy could not be read as JSON.",
                "Correct the engineering adoption record.");
        }
    }

    private sealed record ResolutionEvidence(string Repository, string Path, string? Locator);
    private sealed record Resolution(string ObligationId, IReadOnlyList<string>? ArtifactIds, IReadOnlyList<string>? SectionIds,
        string Disposition, string SourceBasisDigest, string DocumentContentDigest, string Rationale,
        IReadOnlyList<ResolutionEvidence>? Evidence, string Actor, string? AuthorityRef);
    private sealed record ResolutionFile(int SchemaVersion, string ChangeId, IReadOnlyList<Resolution>? Resolutions,
        IReadOnlyList<Resolution>? History = null);

    private void InspectAuthoredResolutions(Plan plan, CisRepositoryContext context, CisDocumentationChangeScope change,
        IReadOnlyDictionary<string, string> delta, DocumentationCatalog? catalog)
    {
        var dossier = change.EvidenceRoot?.TrimEnd('/');
        if (string.IsNullOrEmpty(dossier)) return;
        var docs = context.DocumentationRoot.TrimEnd('/') + "/";
        var adoptedContracts = (catalog?.Documents ?? []).Where(item =>
                item.Type is "feature-specification" or "specification" or "api-contract" or "technical-intent" or "standard"
                && item.Status.ToLowerInvariant() is "active" or "adopted" or "approved")
            .Select(item => item.Path).ToHashSet(StringComparer.Ordinal);
        var sources = delta.Where(pair => adoptedContracts.Contains(pair.Key)
            || !pair.Key.StartsWith(docs, StringComparison.Ordinal) && !pair.Key.StartsWith(".cis/", StringComparison.Ordinal)).ToArray();
        if (sources.Length == 0)
        {
            if (plan.Request.ResolutionsPath is not null)
                Invalid(plan, "The selected effective change has no implementation delta for the submitted disposition.");
            return;
        }

        var path = dossier + "/documentation-resolutions.json";
        var prior = Read(context, path);
        var persisted = prior is null ? null : JsonSerializer.Deserialize<ResolutionFile>(prior, ResolutionJson);
        var sourcePaths = sources.Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
        var graph = graphSnapshots?.Read(context.RepositoryPath).Graph;
        var sourceNodes = graph?.Nodes.Where(node => node.Locations.Any(location => sourcePaths.Contains(location.Path)))
            .Select(node => node.Key).ToHashSet(StringComparer.Ordinal) ?? [];
        var adjacent = graph?.Edges.Where(edge => sourceNodes.Contains(edge.From) || sourceNodes.Contains(edge.To))
            .SelectMany(edge => new[] { edge.From, edge.To }).ToHashSet(StringComparer.Ordinal) ?? [];
        var relatedPaths = graph?.Nodes.Where(node => adjacent.Contains(node.Key))
            .SelectMany(node => node.Locations).Select(location => location.Path).ToHashSet(StringComparer.Ordinal) ?? [];
        var impacted = (catalog?.Documents ?? []).Where(item => !item.Path.StartsWith(docs + "changes/", StringComparison.Ordinal)
                && item.Type is not ("navigation" or "feature-specification"))
            .Select(item => (item.Id, item.Path, Content: AuthoredContent(Read(context, item.Path))))
            .Where(item => item.Content is not null
                && (delta.ContainsKey(item.Path) || relatedPaths.Contains(item.Path) || MentionsAnySource(item.Content, sourcePaths)))
            .OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
        var ids = impacted.Select(item => item.Id).ToArray();
        var sourceBasis = Digest(JsonSerializer.Serialize(sources));
        var docBasis = Digest(JsonSerializer.Serialize(impacted.Select(item => new { item.Id, item.Content })));
        plan.Obligations.Add(new(context.RepositoryId, "authored-impact", path, "required", "complete",
            "review-required", "unassessed", 0, sources.Select(item => item.Key).ToArray(), sourceBasis, docBasis)
        {
            ArtifactIds = ids,
        });
        if (ValidResolutions(persisted, plan.Request.ChangeId, context, ids, sourceBasis, docBasis))
        {
            plan.Obligations[^1] = plan.Obligations[^1] with { Currency = "current" };
        }
        else
        {
            Add(plan, context.RepositoryId, "CIS-DOC-MAINT-009", path,
                "The effective implementation delta needs a current authored-document or no-impact disposition.",
                "Inspect the affected source and documents, then submit a version-1 resolution with the reported digests.");
        }

        if (plan.Request.ResolutionsPath is not { } inputPath) return;
        ResolutionFile? proposed;
        try { proposed = JsonSerializer.Deserialize<ResolutionFile>(File.ReadAllText(inputPath), ResolutionJson); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            Invalid(plan, "The resolution input could not be read as version-1 JSON.");
            return;
        }
        if (!ValidResolutions(proposed, plan.Request.ChangeId, context, ids, sourceBasis, docBasis, permitDecision: true))
        {
            Invalid(plan, "The resolution must identify the selected change and current obligation, artifacts, source and document digests, and actor evidence.");
            return;
        }
        var candidate = proposed!;
        var previous = persisted?.Resolutions ?? [];
        var history = (persisted?.History ?? []).Concat(previous).TakeLast(32).ToArray();
        var unchanged = JsonSerializer.Serialize(previous, ResolutionJson) == JsonSerializer.Serialize(candidate.Resolutions, ResolutionJson);
        if (!unchanged)
        {
            var after = JsonSerializer.Serialize(candidate with { History = history }, ResolutionJson) + "\n";
            plan.Writes.Add(new(context, path, prior, after));
        }
    }

    private static bool MentionsAnySource(string? document, IEnumerable<string> sources)
        => document is not null && sources.Any(source => document.Contains(source, StringComparison.Ordinal));

    private static string? AuthoredContent(string? document)
    {
        if (document is null) return null;
        if (!TryManagedRegion(document, out var start, out var end)) return document;
        var preserved = document.Remove(start, end - start);
        var body = FrontMatter().Replace(preserved, "").Trim();
        return body.StartsWith("# ", StringComparison.Ordinal) && !body.Contains('\n') ? null : preserved;
    }

    private static bool ValidResolutions(ResolutionFile? file, string? changeId, CisRepositoryContext context, string[] ids,
        string sourceBasis, string docBasis, bool permitDecision = false)
    {
        if (file is not { SchemaVersion: 1, Resolutions.Count: > 0 } || file.ChangeId != changeId) return false;
        if (ids.Length == 0 && file.Resolutions.Count != 1) return false;
        return file.Resolutions.All(entry => entry is not null && ValidResolution(entry, context, ids.Length == 0,
                sourceBasis, docBasis, permitDecision))
            && file.Resolutions.SelectMany(entry => entry.ArtifactIds!).Order(StringComparer.Ordinal).SequenceEqual(ids);
    }

    private static bool ValidResolution(Resolution entry, CisRepositoryContext context, bool noImpact,
        string sourceBasis, string docBasis, bool permitDecision)
        => entry.ObligationId == "authored-impact"
            && (entry.Disposition is "updated" or "unchanged" or "superseded" || permitDecision && entry.Disposition == "decision-required")
            && entry.ArtifactIds is not null && (noImpact ? entry.ArtifactIds.Count == 0 : entry.ArtifactIds.Count != 0)
            && entry.SectionIds?.Any(string.IsNullOrWhiteSpace) != true
            && entry.SourceBasisDigest == sourceBasis && entry.DocumentContentDigest == docBasis
            && !string.IsNullOrWhiteSpace(entry.Rationale) && !string.IsNullOrWhiteSpace(entry.Actor)
            && entry.Evidence is { Count: > 0 } && entry.Evidence.All(item => item.Repository == context.RepositoryId
                && CisPathSafety.TryResolveUnderRoot(context.RepositoryPath, item.Path, out var absolute)
                && !CisPathSafety.ContainsReparsePoint(context.RepositoryPath, absolute));

    [GeneratedRegex(@"^(?:[a-f0-9]{40}|[a-f0-9]{64})$", RegexOptions.CultureInvariant)]
    private static partial Regex CommitId();

    [GeneratedRegex(@"(?ms)^ {0,3}(?:```|~~~)[^\n]*\n.*?^ {0,3}(?:```|~~~)[^\n]*(?:\n|$)", RegexOptions.CultureInvariant)]
    private static partial Regex FencedCode();

    [GeneratedRegex(@"!?\[[^\]\n]*\]\(\s*(?<target><[^>\n]+>|[^\s)]+)", RegexOptions.CultureInvariant)]
    private static partial Regex MarkdownLink();

    [GeneratedRegex(@"^[a-zA-Z][a-zA-Z0-9+.-]*:", RegexOptions.CultureInvariant)]
    private static partial Regex ExternalScheme();

    [GeneratedRegex(@"(?m)^ {0,3}#{1,6}\s+(?<text>[^\r\n]+)", RegexOptions.CultureInvariant)]
    private static partial Regex Headings();

    [GeneratedRegex(@"\A\uFEFF?---[ \t]*\r?\n[\s\S]*?\r?\n---[ \t]*\r?\n", RegexOptions.CultureInvariant)]
    private static partial Regex FrontMatter();
}
