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

    private void CheckDeclaredScope(Plan plan, CisRepositoryContext context, CisDocumentationChangeScope change,
        IReadOnlyList<string> declared, string commit, IReadOnlyDictionary<string, string> delta, DocumentationCatalog? catalog)
    {
        var evidencePrefix = context == plan.Authority && change.EvidenceRoot is { } dossier ? dossier.TrimEnd('/') + "/" : null;
        var catalogPath = Relative(context, context.CatalogPath);
        foreach (var path in delta.Keys)
        {
            if (declared.Any(prefix => prefix == "." || path == prefix || path.StartsWith(prefix.TrimEnd('/') + "/", StringComparison.Ordinal))
                || evidencePrefix is not null && path.StartsWith(evidencePrefix, StringComparison.Ordinal)) continue;
            if (plan.AppliedScopeOutputs.Any(write => write.Context == context && write.Path == path && write.After == Read(context, path)))
                continue;
            if (path == catalogPath && catalog is not null && IsVerifiedCatalogUpdate(plan, context, path, commit, catalog)
                || IsVerifiedManagedUpdate(plan, context, path, commit)) continue;
            Add(plan, context.RepositoryId, "CIS-DOC-MAINT-001", path, "The actual change includes this path outside the declared scope.",
                "Reconcile the change scope against the working tree.");
            plan.Invalid = true;
        }
    }

    private static bool IsVerifiedManagedUpdate(Plan plan, CisRepositoryContext context, string path, string commit)
    {
        if (!plan.VerifiedManagedOutputs.Contains((context.RepositoryId, path))) return false;
        var document = Read(context, path);
        if (document is null || !TryManagedRegion(document, out var start, out var end)) return false;
        var preserved = document.Remove(start, end - start);
        var prior = ReadGitFile(context, commit, path);
        if (prior is null)
        {
            if (Git(context.RepositoryPath, "--literal-pathspecs", "ls-tree", "-z", commit, "--", path) is not "") return false;
            var title = Metadata(document, "title");
            var id = Metadata(document, "stable_id", nested: true);
            var type = Metadata(document, "type");
            return title is not null && id is not null && type is "reference" or "navigation"
                && preserved.TrimEnd() == MatchNewline(document, NewDocument(title, id, type)).TrimEnd();
        }
        if (TryManagedRegion(prior, out var priorStart, out var priorEnd))
            return preserved == prior.Remove(priorStart, priorEnd - priorStart);
        if (AdoptionMarker().Matches(prior) is { Count: 1 } markers)
            return preserved == prior.Remove(markers[0].Index, markers[0].Length);
        if (path == context.DocumentationRoot.TrimEnd('/') + "/references/README.md")
            return preserved.TrimEnd() == prior.TrimEnd();
        if (!IsUneditedStarter(context, path, prior)) return false;
        var normalized = prior.Replace("\r\n", "\n", StringComparison.Ordinal);
        var section = normalized.IndexOf("\n## ", StringComparison.Ordinal);
        var table = normalized.IndexOf("\n|", StringComparison.Ordinal);
        var cut = section >= 0 && (table < 0 || section < table) ? section : table;
        return preserved.TrimEnd() == MatchNewline(prior, (cut < 0 ? normalized : normalized[..cut]).TrimEnd());
    }

    private bool IsVerifiedCatalogUpdate(Plan plan, CisRepositoryContext context, string path, string commit, DocumentationCatalog current)
    {
        var before = ReadGitFile(context, commit, path);
        if (before is null || catalogs.ReadContent(before).Catalog is not { SchemaVersion: 1 } prior) return false;
        var additions = current.Documents.Except(prior.Documents).ToArray();
        if (additions.Length == 0 || prior.Documents.Except(current.Documents).Any()
            || additions.Any(entry => !IsVerifiedManagedUpdate(plan, context, entry.Path, commit))) return false;
        var replay = new Plan(plan.Request);
        replay.Writes.Add(new(context, path, before, before));
        PlanCatalog(replay, context, prior, additions);
        return replay.Diagnostics.Count == 0 && replay.Writes.Single().After == Read(context, path);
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

    private sealed record ResolutionEvidence(string Repository, string Path, string? Locator, string? Revision = null);
    private sealed record Resolution(string ObligationId, IReadOnlyList<string>? ArtifactIds, IReadOnlyList<string>? SectionIds,
        string Disposition, string SourceBasisDigest, string DocumentContentDigest, string Rationale,
        IReadOnlyList<ResolutionEvidence>? Evidence, string Actor, string? AuthorityRef);
    private sealed record ResolutionFile(int SchemaVersion, string ChangeId, IReadOnlyList<Resolution>? Resolutions,
        IReadOnlyList<Resolution>? History = null, string? RepositoryId = null, string? ComparisonBase = null);

    private static bool ReadSubmittedResolution(Plan plan, string inputPath)
    {
        try { plan.SubmittedResolution = JsonSerializer.Deserialize<ResolutionFile>(File.ReadAllText(inputPath), ResolutionJson); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            Invalid(plan, "The resolution input could not be read as version-1 JSON.");
            return false;
        }
        if (plan.SubmittedResolution is { SchemaVersion: 1, Resolutions.Count: > 0 } candidate
            && string.Equals(candidate.ChangeId, plan.Request.ChangeId, StringComparison.OrdinalIgnoreCase)) return true;
        Invalid(plan, "The resolution input must identify the selected change and contain version-1 resolution entries.");
        return false;
    }

    private void InspectAuthoredResolutions(Plan plan, CisRepositoryContext context, CisDocumentationChangeScope? change,
        string comparisonBase, string historicalBasis, IReadOnlyDictionary<string, string> delta, DocumentationCatalog? catalog)
    {
        var authority = plan.Authority!;
        var docs = context.DocumentationRoot.TrimEnd('/') + "/";
        var adoptedContracts = (catalog?.Documents ?? []).Where(item =>
                item.Type is "feature-specification" or "specification" or "api-contract" or "technical-intent" or "standard"
                && item.Status.ToLowerInvariant() is "active" or "adopted" or "approved")
            .Select(item => item.Path).ToHashSet(StringComparer.Ordinal);
        var sources = delta.Where(pair => adoptedContracts.Contains(pair.Key)
            || !pair.Key.StartsWith(docs, StringComparison.Ordinal) && !pair.Key.StartsWith(".cis/", StringComparison.Ordinal))
            .OrderBy(item => item.Key, StringComparer.Ordinal).ToArray();
        if (sources.Length == 0) return;

        var sourcePaths = sources.Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
        // Use the effective source and authored text for a portable receipt. A local
        // graph can be absent, rebuilt or stale on another checkout of the same patch.
        var impacted = (catalog?.Documents ?? []).Where(item => !item.Path.StartsWith(docs + "changes/", StringComparison.Ordinal)
                && item.Type is not ("navigation" or "feature-specification"))
            .Select(item => (item.Id, item.Path, Content: AuthoredContent(Read(context, item.Path))))
            .Where(item => item.Content is not null
                && (delta.ContainsKey(item.Path) || MentionsAnySource(item.Content, sourcePaths)))
            .OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
        var ids = impacted.Select(item => item.Id).ToArray();
        var sourceBasis = Digest(JsonSerializer.Serialize(sources.Select(item => new
        {
            item.Key,
            Value = ReceiptSourceDigest(context, item.Key, item.Value),
        })));
        var docBasis = Digest(JsonSerializer.Serialize(impacted.Select(item => new
        {
            item.Id,
            Content = NormalizeReceiptText(item.Content!),
        })));
        var evidencePaths = impacted.Select(item => item.Path).Concat(sourcePaths).ToHashSet(StringComparer.Ordinal);
        var owner = change is null ? context : authority;
        var participants = change is not null && owner.RepositoryId != context.RepositoryId;
        var filename = participants ? $"documentation-resolutions/{Uri.EscapeDataString(context.RepositoryId)}.json"
            : "documentation-resolutions.json";
        var candidates = change is null ? changes?.ListGitChanges(context.RepositoryPath) ?? []
            : [new CisDocumentationChangeCandidate(plan.Request.ChangeId!, change)];
        var path = change?.EvidenceRoot is { } dossier ? $"{dossier.TrimEnd('/')}/{filename}" : docs + "changes";
        ResolutionFile? priorRecord = null;
        string? priorText = null;
        var current = false;
        foreach (var item in candidates)
        {
            if (item.Scope.EvidenceRoot is not { } root) continue;
            var candidateBaseline = change is null ? item.Scope.BaseRevision : historicalBasis;
            if (candidateBaseline is null || !CommitId().IsMatch(candidateBaseline)) continue;
            var candidatePath = $"{root.TrimEnd('/')}/{filename}";
            var content = Read(owner, candidatePath);
            plan.Basis.Add($"disposition:{owner.RepositoryId}:{candidatePath}:{(content is null ? "missing" : Digest(content))}");
            var record = ReadRetainedResolution(content);
            if (content is not null && record is null)
                plan.MalformedResolutionPaths.Add((owner.RepositoryId, candidatePath));
            if (change is not null)
            {
                priorRecord = record;
                priorText = content;
            }
            if (!ValidResolutions(record, item.ChangeId, context, participants, ids, sourceBasis, docBasis,
                    comparisonBase, candidateBaseline, evidencePaths))
                continue;
            path = candidatePath;
            current = true;
            break;
        }

        plan.Obligations.Add(new(context.RepositoryId, "authored-impact", path, "required", "complete",
            current ? "current" : "review-required", "unassessed", 0, sources.Select(item => item.Key).ToArray(), sourceBasis, docBasis)
        {
            ArtifactIds = ids,
        });
        if (!current)
            Add(plan, context.RepositoryId, "CIS-DOC-MAINT-009", path,
                "The effective implementation delta needs a current authored-document or no-impact disposition.",
                change is null
                    ? "Record a change disposition for this Git comparison and the reported digests."
                    : "Inspect the affected source and documents, then submit a version-1 resolution with the reported digests.");

        if (plan.SubmittedResolution is not { } candidate || change?.EvidenceRoot is null
            || (candidate.RepositoryId ?? authority.RepositoryId) != context.RepositoryId) return;
        plan.ResolutionMatched = true;
        if (!ValidResolutions(candidate with { ComparisonBase = candidate.ComparisonBase ?? comparisonBase },
                plan.Request.ChangeId, context, participants, ids, sourceBasis, docBasis,
                comparisonBase, historicalBasis, evidencePaths, permitDecision: true))
        {
            Invalid(plan, "The resolution must identify the selected repository, current digests, affected artifacts and resolvable actor evidence.");
            return;
        }
        var previous = priorRecord?.Resolutions ?? [];
        var history = (priorRecord?.History ?? []).Concat(previous).TakeLast(32).ToArray();
        var unchanged = current && JsonSerializer.Serialize(previous, ResolutionJson) == JsonSerializer.Serialize(candidate.Resolutions, ResolutionJson);
        if (!unchanged)
        {
            var after = JsonSerializer.Serialize(candidate with
            {
                ChangeId = plan.Request.ChangeId!,
                History = history,
                ComparisonBase = comparisonBase,
            }, ResolutionJson) + "\n";
            plan.Writes.Add(new(owner, path, priorText, after));
        }
    }

    private static ResolutionFile? ReadRetainedResolution(string? content)
    {
        if (content is null) return null;
        try { return JsonSerializer.Deserialize<ResolutionFile>(content, ResolutionJson) is { SchemaVersion: 1 } file ? file : null; }
        catch (JsonException) { return null; }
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

    private static bool ValidResolutions(ResolutionFile? file, string? changeId, CisRepositoryContext context, bool participant,
        string[] ids, string sourceBasis, string docBasis, string comparisonBase, string historicalBasis,
        HashSet<string> evidencePaths, bool permitDecision = false)
    {
        if (file is not { SchemaVersion: 1, Resolutions.Count: > 0 }
            || !string.Equals(file.ChangeId, changeId, StringComparison.OrdinalIgnoreCase)
            || (file.ComparisonBase ?? historicalBasis) != comparisonBase
            || (file.RepositoryId ?? (participant ? null : context.RepositoryId)) != context.RepositoryId) return false;
        if (ids.Length == 0 && file.Resolutions.Count != 1) return false;
        return file.Resolutions.All(entry => entry is not null && ValidResolution(entry, context, ids.Length == 0,
                sourceBasis, docBasis, historicalBasis, evidencePaths, permitDecision))
            && file.Resolutions.SelectMany(entry => entry.ArtifactIds!).Order(StringComparer.Ordinal).SequenceEqual(ids);
    }

    private static bool ValidResolution(Resolution entry, CisRepositoryContext context, bool noImpact,
        string sourceBasis, string docBasis, string historicalBasis, HashSet<string> evidencePaths, bool permitDecision)
        => entry.ObligationId == "authored-impact"
            && (entry.Disposition is "updated" or "unchanged" or "superseded" || permitDecision && entry.Disposition == "decision-required")
            && entry.ArtifactIds is not null && (noImpact ? entry.ArtifactIds.Count == 0 : entry.ArtifactIds.Count != 0)
            && entry.SectionIds?.Any(string.IsNullOrWhiteSpace) != true
            && entry.SourceBasisDigest == sourceBasis && entry.DocumentContentDigest == docBasis
            && !string.IsNullOrWhiteSpace(entry.Rationale) && !string.IsNullOrWhiteSpace(entry.Actor)
            && entry.Evidence is { Count: > 0 } && entry.Evidence.All(item => item is not null && ResolvesEvidence(context, item, historicalBasis))
            && entry.Evidence.Any(item => evidencePaths.Contains(item.Path));

    private static bool ResolvesEvidence(CisRepositoryContext context, ResolutionEvidence item, string historicalBasis)
    {
        if (item.Repository != context.RepositoryId || string.IsNullOrWhiteSpace(item.Locator)
            || !CisPathSafety.TryResolveUnderRoot(context.RepositoryPath, item.Path, out var absolute)
            || CisPathSafety.ContainsReparsePoint(context.RepositoryPath, absolute)) return false;
        string? content;
        if (item.Revision is null)
        {
            var membership = Git(context.RepositoryPath, "--literal-pathspecs", "ls-files", "-z",
                "--cached", "--others", "--exclude-standard", "--", item.Path);
            if (membership?.Split('\0', StringSplitOptions.RemoveEmptyEntries).Contains(item.Path, StringComparer.Ordinal) != true)
                return false;
            content = ReadEvidenceFile(absolute);
        }
        else
        {
            if (!string.Equals(item.Revision, historicalBasis, StringComparison.OrdinalIgnoreCase)) return false;
            content = ReadGitFile(context, historicalBasis, item.Path);
        }
        if (content is null || content.Contains('\0') || content.Contains('\uFFFD')) return false;
        if (item.Locator.StartsWith('#')) return HasHeading(content, item.Locator[1..]);
        var lines = EvidenceLines().Match(item.Locator);
        if (!lines.Success) return content.Contains(item.Locator, StringComparison.Ordinal);
        if (!int.TryParse(lines.Groups["start"].Value, out var start) || start < 1) return false;
        var last = lines.Groups["end"];
        var end = start;
        if (last.Success && !int.TryParse(last.Value, out end)) return false;
        var count = content.AsSpan().Count('\n') + (content.Length > 0 && !content.EndsWith('\n') ? 1 : 0);
        return end >= start && end <= count;
    }

    private static string? ReadEvidenceFile(string absolute) =>
        File.Exists(absolute) && new FileInfo(absolute).Length <= 4L * CisProcessSafety.DefaultMaximumCharactersPerStream
            ? File.ReadAllText(absolute) : null;

    private static string ReceiptSourceDigest(CisRepositoryContext context, string path, string raw)
    {
        if (raw == "removed") return raw;
        var content = ReadEvidenceFile(SafePath(context, path));
        return content is null || content.Contains('\0') || content.Contains('\uFFFD') ? raw : Digest(NormalizeReceiptText(content));
    }

    private static string NormalizeReceiptText(string content) => content.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string? ReadGitFile(CisRepositoryContext context, string commit, string path)
    {
        var entry = Git(context.RepositoryPath, "--literal-pathspecs", "ls-tree", "-z", commit, "--", path);
        return entry is not null && (entry.StartsWith("100644 blob ", StringComparison.Ordinal)
                || entry.StartsWith("100755 blob ", StringComparison.Ordinal))
            ? Git(context.RepositoryPath, "show", $"{commit}:{path}") : null;
    }

    [GeneratedRegex(@"\AL(?<start>[0-9]+)(?:-L?(?<end>[0-9]+))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex EvidenceLines();

    [GeneratedRegex(@"^(?:[a-f0-9]{40}|[a-f0-9]{64})$", RegexOptions.CultureInvariant)]
    private static partial Regex CommitId();

    [GeneratedRegex(@"\A\uFEFF?---[ \t]*\r?\n[\s\S]*?\r?\n---[ \t]*\r?\n", RegexOptions.CultureInvariant)]
    private static partial Regex FrontMatter();
}
