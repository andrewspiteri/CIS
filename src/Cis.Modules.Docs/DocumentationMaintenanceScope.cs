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

    private static bool HasUnavailableGitHead(CisRepositoryContext context)
    {
        var gitPath = Path.Combine(context.RepositoryPath, ".git");
        if (!Directory.Exists(gitPath) && !File.Exists(gitPath)) return false;
        // A symbolic HEAD with no refs is the ordinary state of an unborn repository.
        var head = Git(context.RepositoryPath, "symbolic-ref", "-q", "HEAD");
        return head?.StartsWith("refs/heads/", StringComparison.Ordinal) != true
            || Git(context.RepositoryPath, "for-each-ref", "--format=%(refname)", "refs/heads") is not "";
    }

    private sealed record GraphAuthoredInputs(IReadOnlyDictionary<string, CisRepositoryInput> Retained,
        IReadOnlySet<string> Current);

    private static Dictionary<string, string> ReadGraphDelta(IReadOnlyDictionary<string, CisRepositoryInput> previous,
        IReadOnlyDictionary<string, string> current)
    {
        return previous.Keys.Concat(current.Keys).Distinct(StringComparer.Ordinal)
            .Where(path => previous.GetValueOrDefault(path)?.Digest != current.GetValueOrDefault(path))
            .ToDictionary(path => path, path => current.GetValueOrDefault(path) ?? "removed", StringComparer.Ordinal);
    }

    private static Dictionary<string, string>? ReadDelta(CisRepositoryContext context, string commit,
        Dictionary<string, string>? portable = null)
    {
        var tracked = Git(context.RepositoryPath, "diff", "--name-only", "-z", "--no-renames", commit, "--");
        var untracked = Git(context.RepositoryPath, "ls-files", "--others", "--exclude-standard", "-z");
        if (tracked is null || untracked is null) return null;

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in (tracked + untracked).Split('\0', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal))
        {
            if (path.StartsWith(".cis/local/", StringComparison.Ordinal)) continue;
            var absolute = SafePath(context, path);
            if (!File.Exists(absolute))
            {
                result[path] = "removed";
                if (portable is not null) portable[path] = "removed";
                continue;
            }
            using var stream = File.OpenRead(absolute);
            if (portable is null || stream.Length > 4L * CisProcessSafety.DefaultMaximumCharactersPerStream)
            {
                result[path] = Convert.ToHexStringLower(SHA256.HashData(stream));
                if (portable is not null) portable[path] = result[path];
                continue;
            }
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            var raw = Convert.ToHexStringLower(SHA256.HashData(buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length))));
            buffer.Position = 0;
            using var reader = new StreamReader(buffer);
            var text = reader.ReadToEnd();
            result[path] = raw;
            portable[path] = text.Contains('\0') || text.Contains('\uFFFD') ? raw : Digest(NormalizeReceiptText(text));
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
        IReadOnlyList<string> declared, IReadOnlyDictionary<string, HashSet<string>> bases,
        IReadOnlyDictionary<string, string> delta, DocumentationCatalog? catalog, GraphAuthoredInputs? graphInputs)
    {
        var evidencePrefix = context == plan.Authority && change.EvidenceRoot is { } dossier ? dossier.TrimEnd('/') + "/" : null;
        var catalogPath = Relative(context, context.CatalogPath);
        foreach (var path in delta.Keys)
        {
            if (declared.Any(prefix => prefix == "." || path == prefix || path.StartsWith(prefix.TrimEnd('/') + "/", StringComparison.Ordinal))
                || evidencePrefix is not null && path.StartsWith(evidencePrefix, StringComparison.Ordinal)) continue;
            var contributing = bases.Where(basis => basis.Value.Contains(path)).Select(basis => basis.Key).ToArray();
            if (graphInputs is not null)
            {
                var input = graphInputs.Retained.GetValueOrDefault(path);
                if (Verified(ReadRetainedDocument(input), input is null, entry =>
                    IsVerifiedManagedUpdate(plan, context, entry, ReadRetainedDocument(graphInputs.Retained.GetValueOrDefault(entry)),
                        !graphInputs.Retained.ContainsKey(entry)), input?.Digest)) continue;
            }
            else if (contributing.Length > 0 && contributing.All(commit =>
            {
                var existing = ReadGitFile(context, commit, path);
                return Verified(existing, existing is null && IsAbsentFromGit(context, commit, path), entry =>
                {
                    var written = ReadGitFile(context, commit, entry);
                    return IsVerifiedManagedUpdate(plan, context, entry, written, written is null && IsAbsentFromGit(context, commit, entry));
                });
            }))
                continue;
            Add(plan, context.RepositoryId, "CIS-DOC-MAINT-001", path, "The actual change includes this path outside the declared scope.",
                "Reconcile the change scope against the working tree.");
            plan.Invalid = true;

            bool Verified(string? before, bool absent, Func<string, bool> verifiedEntry, string? retainedDigest = null)
            {
                if (path != catalogPath || catalog is null)
                    return IsVerifiedManagedUpdate(plan, context, path, before, absent);
                Func<string, string, string>? dossierRegistration = evidencePrefix is not null
                    && plan.Request.ChangeId is { } changeId && changes is not null
                    ? (input, entry) => changes.ReplayCatalogRegistration(context.RepositoryPath, changeId, input, entry)
                    : null;
                var content = Read(context, path);
                if (content is null) return false;
                if (before is null && retainedDigest is not null)
                    before = RecoverRetainedCatalog(content, retainedDigest, catalog, verifiedEntry);
                return IsVerifiedCatalogUpdate(plan, context, path, before, content, catalog, verifiedEntry, dossierRegistration);
            }
        }
    }

    private static bool IsAbsentFromGit(CisRepositoryContext context, string commit, string path)
        => Git(context.RepositoryPath, "--literal-pathspecs", "ls-tree", "-z", commit, "--", path) is "";

    private static string? ReadRetainedDocument(CisRepositoryInput? input)
    {
        const int maxEncodedLength = 4 * ((CisExecutionIdentity.MaximumRetainedDocumentationBytes + 2) / 3);
        if (input?.RetainedDocumentationBase64 is not { Length: <= maxEncodedLength } encoded) return null;
        byte[] bytes;
        try { bytes = Convert.FromBase64String(encoded); }
        catch (FormatException) { return null; }
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != input.Digest) return null;
        using var reader = new StreamReader(new MemoryStream(bytes));
        return reader.ReadToEnd();
    }

    private static bool IsVerifiedManagedUpdate(Plan plan, CisRepositoryContext context, string path, string? prior, bool absent)
    {
        if (!plan.VerifiedManagedOutputs.Contains((context.RepositoryId, path))) return false;
        var document = Read(context, path);
        if (document is null || !TryManagedRegion(document, out var start, out var end)) return false;
        var preserved = document.Remove(start, end - start);
        if (prior is null)
        {
            if (!absent) return false;
            var title = Metadata(document, "title");
            var id = Metadata(document, "stable_id", nested: true);
            var type = Metadata(document, "type");
            return title is not null && id is not null && type is "reference" or "navigation"
                && NormalizeReceiptText(preserved).TrimEnd() == NewDocument(title, id, type).TrimEnd();
        }
        if (TryManagedRegion(prior, out var priorStart, out var priorEnd))
            return SamePortableText(preserved, prior.Remove(priorStart, priorEnd - priorStart));
        if (AdoptionMarker().Matches(prior) is { Count: 1 } markers)
            return SamePortableText(preserved, prior.Remove(markers[0].Index, markers[0].Length));
        if (path == context.DocumentationRoot.TrimEnd('/') + "/references/README.md")
            return SamePortableText(preserved.TrimEnd(), prior.TrimEnd());
        if (!IsUneditedStarter(context, path, prior)) return false;
        var normalized = prior.Replace("\r\n", "\n", StringComparison.Ordinal);
        var section = normalized.IndexOf("\n## ", StringComparison.Ordinal);
        var table = normalized.IndexOf("\n|", StringComparison.Ordinal);
        var cut = section >= 0 && (table < 0 || section < table) ? section : table;
        return NormalizeReceiptText(preserved).TrimEnd() == (cut < 0 ? normalized : normalized[..cut]).TrimEnd();
    }

    private static string? RecoverRetainedCatalog(string content, string retainedDigest,
        DocumentationCatalog current, Func<string, bool> verifiedEntry)
    {
        var lines = NormalizeReceiptText(content).Split('\n').ToList();
        var start = lines.FindIndex(line => CatalogDocumentsKey().IsMatch(line));
        if (start < 0) return null;
        var end = CatalogDocumentEnd(lines, start);
        const int registrationLines = 5;

        // A digest-only participant may prove its previous catalog by removing a
        // contiguous suffix of verified generated registrations. Exact forward
        // replay still has to reproduce the current catalog's text.
        foreach (var entry in current.Documents.Reverse())
        {
            var row = end - registrationLines;
            if (row <= start || !verifiedEntry(entry.Path)) return null;
            var indent = lines[row][..(lines[row].Length - lines[row].TrimStart(' ').Length)];
            var expected = CatalogRegistration(entry, indent).TrimEnd('\n').Split('\n');
            if (!lines.Skip(row).Take(registrationLines).SequenceEqual(expected, StringComparer.Ordinal)) return null;
            lines.RemoveRange(row, registrationLines);
            end = row;
            if (MatchesRetainedCatalog(lines) is { } retained) return retained;
            if (current.Documents[0] != entry) continue;

            var trailing = CatalogDocumentsKey().Match(lines[start]).Groups["trailing"].Value.Trim();
            lines[start] = trailing.Length == 0 ? "documents: []" : "documents: [] " + trailing;
            return MatchesRetainedCatalog(lines);
        }
        return null;

        string? MatchesRetainedCatalog(List<string> candidate)
        {
            var text = MatchNewline(content, string.Join('\n', candidate));
            if (Matches(text)) return text;
            if (!text.EndsWith('\n')) return null;
            var withoutFinalNewline = text.EndsWith("\r\n", StringComparison.Ordinal) ? text[..^2] : text[..^1];
            return Matches(withoutFinalNewline) ? withoutFinalNewline : null;
        }

        bool Matches(string text) => Digest(text) == retainedDigest || Digest("\uFEFF" + text) == retainedDigest;
    }

    private bool IsVerifiedCatalogUpdate(Plan plan, CisRepositoryContext context, string path, string? before, string content,
        DocumentationCatalog current, Func<string, bool> verifiedEntry, Func<string, string, string>? dossierRegistration)
    {
        if (before is null || catalogs.ReadContent(before).Catalog is not { SchemaVersion: 1 } prior) return false;
        if (SamePortableText(before, content)) return true;
        var additions = current.Documents.Where(entry => !prior.Documents.Contains(entry)).ToArray();
        if (additions.Length == 0 || prior.Documents.Except(current.Documents).Any()) return false;
        var replay = new Plan(plan.Request);
        replay.Writes.Add(new(context, path, before, before));
        foreach (var entry in additions)
        {
            if (verifiedEntry(entry.Path))
            {
                PlanCatalog(replay, context, prior, [entry]);
                continue;
            }
            if (dossierRegistration is null) return false;
            var draft = replay.Writes[0];
            var registered = dossierRegistration(draft.After, entry.Path);
            if (registered == draft.After) return false;
            replay.Writes[0] = draft with { After = registered };
        }
        return replay.Diagnostics.Count == 0 && SamePortableText(replay.Writes.Single().After, content);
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
    private sealed record AuthoredComparisonResult(CisDocumentationMaintenanceObligation Obligation,
        CisDocumentationMaintenanceDiagnostic? RequiredReview);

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

    private void InspectComprehensiveAuthoredResolutions(Plan plan, CisRepositoryContext context, string head,
        IReadOnlyDictionary<string, string> workingDelta, IReadOnlyDictionary<string, string> workingAuthoredDelta,
        DocumentationCatalog? catalog)
    {
        var owner = plan.Authority!;
        var candidates = changes?.ListGitChanges(owner.RepositoryPath) ?? [];
        var filename = ResolutionFilename(owner, context);
        var comparisons = new SortedDictionary<string, bool>(StringComparer.Ordinal);
        var ownerHead = owner == context ? head : ResolveCommit(owner, "HEAD");
        var knownReceiptBases = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var candidate in candidates)
        {
            if (candidate.Scope.EvidenceRoot is not { } root) continue;
            var relative = $"{root.TrimEnd('/')}/{filename}";
            var baseline = CandidateGitBaseline(candidate, owner, context);
            if (baseline is not null) knownReceiptBases[relative] = baseline;
            var open = !string.Equals(candidate.Status, "Closed", StringComparison.OrdinalIgnoreCase);
            var hasReceipt = false;
            if (ReadOptionalReceipt(owner, relative) is { } content)
                hasReceipt = AddComparison(ReadRetainedResolution(content)?.ComparisonBase ?? baseline, open);
            if (CisPathSafety.TryResolveUnderRoot(owner.RepositoryPath, relative[..^5], out var directory)
                && Directory.Exists(directory) && !CisPathSafety.ContainsReparsePoint(owner.RepositoryPath, directory))
                foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
                    hasReceipt |= AddComparison(Path.GetFileNameWithoutExtension(path), open);
            if (candidate.Scope.Valid && open && !hasReceipt) AddComparison(baseline, true);
        }

        // A deletion proven by Git remains evidence even when its dossier no longer resolves.
        if (ownerHead is not null)
        {
            var changesRoot = owner.DocumentationRoot.TrimEnd('/') + "/changes";
            var changesPrefix = changesRoot + "/";
            var deletedReceipts = DeletedReceiptPaths(owner, ownerHead, changesRoot);
            if (deletedReceipts is null)
                Add(plan, context.RepositoryId, "CIS-DOC-MAINT-002", changesRoot,
                    "Git history could not be inspected for retired documentation receipts.",
                    "Restore access to the retained receipt history before checking comprehensive readiness.");
            else
                foreach (var path in deletedReceipts.Order(StringComparer.Ordinal))
                {
                    if (!IsChangeReceipt(path, changesPrefix, filename, out var comparison)
                        || ReadOptionalReceipt(owner, path) is not null) continue;
                    var basis = comparison ?? PreviousReceipt(owner, ownerHead, path)?.ComparisonBase
                        ?? knownReceiptBases.GetValueOrDefault(path);
                    AddMissingReceipt(path, basis);
                }
        }

        var assessed = new HashSet<string>(StringComparer.Ordinal);
        var reviewed = new List<(string Basis, bool RequiresCurrent, AuthoredComparisonResult Assessment)>();
        foreach (var (basis, requiresCurrent) in comparisons)
        {
            var portable = new Dictionary<string, string>(StringComparer.Ordinal);
            var revision = ResolveCommit(context, basis);
            var delta = revision == basis ? ReadDelta(context, basis, portable) : null;
            if (delta is null)
            {
                Add(plan, context.RepositoryId, "CIS-DOC-MAINT-002", basis,
                    "A retained comparison for authored documentation is unavailable.",
                    "Restore its Git revision before relying on comprehensive readiness.");
                continue;
            }
            plan.Basis.Add($"retained-base:{context.RepositoryId}:{basis}");
            plan.Basis.AddRange(delta.Select(pair => $"retained-delta:{context.RepositoryId}:{basis}:{pair.Key}:{pair.Value}"));
            assessed.UnionWith(delta.Keys);
            if (InspectAuthoredResolutions(plan, context, null, basis, basis, portable, catalog, candidates: candidates) is { } assessment)
                reviewed.Add((basis, requiresCurrent, assessment));
        }

        // A closed comparison can be superseded only by an exact current assessment
        // on a later Git basis. Active or missing evidence must remain accountable.
        foreach (var (basis, _, assessment) in reviewed.Where(item => !item.RequiresCurrent && item.Assessment.RequiredReview is not null))
        {
            var equivalent = reviewed.Any(item => item.Assessment.RequiredReview is null && item.Basis != basis
                && item.Assessment.Obligation.SemanticDigest == assessment.Obligation.SemanticDigest
                && item.Assessment.Obligation.SourceDigest == assessment.Obligation.SourceDigest
                && Git(context.RepositoryPath, "merge-base", "--is-ancestor", basis, item.Basis) is not null);
            if (!equivalent) continue;
            plan.Diagnostics.Remove(assessment.RequiredReview!);
            plan.Obligations.Remove(assessment.Obligation);
        }

        plan.Basis.Add($"base:{context.RepositoryId}:{head}");
        plan.Basis.AddRange(workingDelta.Select(pair => $"delta:{context.RepositoryId}:{pair.Key}:{pair.Value}"));
        var remaining = workingAuthoredDelta.Where(pair => !assessed.Contains(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        InspectAuthoredResolutions(plan, context, null, head, head, remaining, catalog, candidates: candidates);

        bool AddComparison(string? basis, bool requiresCurrent)
        {
            if (basis is null || !CommitId().IsMatch(basis)) return false;
            comparisons[basis] = comparisons.GetValueOrDefault(basis) || requiresCurrent;
            return true;
        }

        void AddMissingReceipt(string path, string? basis)
        {
            AddComparison(basis, true);
            plan.Basis.Add($"missing-disposition:{owner.RepositoryId}:{path}:{basis}");
            Add(plan, context.RepositoryId, "CIS-DOC-MAINT-009", path,
                "A recorded authored-document disposition is missing.",
                "Restore the recorded disposition and review any implementation changes since its comparison.");
        }
    }

    private static bool IsChangeReceipt(string path, string changesPrefix, string filename, out string? comparison)
    {
        comparison = null;
        if (!path.StartsWith(changesPrefix, StringComparison.Ordinal)) return false;
        var dossierEnd = path.IndexOf('/', changesPrefix.Length);
        if (dossierEnd < 0 || !ReceiptDossierId().IsMatch(path.AsSpan(changesPrefix.Length, dossierEnd - changesPrefix.Length)))
            return false;

        var receipt = path[(dossierEnd + 1)..];
        if (receipt == filename) return true;
        var comparisonPrefix = filename[..^5] + "/";
        if (!receipt.StartsWith(comparisonPrefix, StringComparison.Ordinal) || !receipt.EndsWith(".json", StringComparison.Ordinal))
            return false;
        comparison = receipt[comparisonPrefix.Length..^5];
        return comparison.Length is 40 or 64 && CommitId().IsMatch(comparison);
    }

    private static HashSet<string>? DeletedReceiptPaths(CisRepositoryContext owner, string head, string root)
    {
        var history = Git(owner.RepositoryPath, "--literal-pathspecs", "log", "--full-history", "--format=", "--name-only",
            "--diff-filter=D", "--no-renames", "-z", head, "--", root);
        var working = Git(owner.RepositoryPath, "--literal-pathspecs", "diff", "--name-only", "--diff-filter=D",
            "--no-renames", "-z", head, "--", root);
        return history is null || working is null ? null
            : (history + working).Split('\0', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
    }

    private static ResolutionFile? PreviousReceipt(CisRepositoryContext owner, string head, string path)
    {
        var revision = Git(owner.RepositoryPath, "--literal-pathspecs", "log", "-1", "--format=%H", "--diff-filter=AM",
            "--no-renames", head, "--", path)?.Trim();
        return revision is not null && CommitId().IsMatch(revision)
            ? ReadRetainedResolution(ReadGitFile(owner, revision, path)) : null;
    }

    private AuthoredComparisonResult? InspectAuthoredResolutions(Plan plan, CisRepositoryContext context, CisDocumentationChangeScope? change,
        string comparisonBase, string historicalBasis, IReadOnlyDictionary<string, string> delta, DocumentationCatalog? catalog,
        GraphAuthoredInputs? graphInputs = null, IReadOnlyList<CisDocumentationChangeCandidate>? candidates = null)
    {
        var authority = plan.Authority!;
        var docs = context.DocumentationRoot.TrimEnd('/') + "/";
        var participants = authority.RepositoryId != context.RepositoryId;
        var filename = ResolutionFilename(authority, context);
        candidates ??= change is null ? changes?.ListGitChanges(authority.RepositoryPath) ?? []
            : [new CisDocumentationChangeCandidate(plan.Request.ChangeId!, change)];
        foreach (var invalid in candidates.Where(item => !item.Scope.Valid && item.Scope.EvidenceRoot is not null))
        {
            var invalidDossier = invalid.Scope.EvidenceRoot!;
            var relative = $"{invalidDossier.TrimEnd('/')}/{filename}";
            var blocking = CandidateGitBaseline(invalid, authority, context) == comparisonBase
                || ReadOptionalReceipt(authority, $"{relative[..^5]}/{comparisonBase}.json") is not null
                || ReadRetainedResolution(ReadOptionalReceipt(authority, relative))?.ComparisonBase == comparisonBase
                || authority == context && delta.Keys.Any(candidatePath => candidatePath.StartsWith(invalidDossier.TrimEnd('/') + "/", StringComparison.Ordinal));
            var prior = plan.Diagnostics.FindIndex(item => item.Code == "CIS-DOC-MAINT-002"
                && item.RepositoryId == context.RepositoryId && item.Artifact == invalidDossier);
            if (prior >= 0)
            {
                if (blocking) plan.Diagnostics[prior] = plan.Diagnostics[prior] with { Blocking = true };
                continue;
            }
            Add(plan, context.RepositoryId, "CIS-DOC-MAINT-002", invalidDossier,
                "A recorded Git change could not be read for the authored-impact check.",
                "Restore its dossier and retained repository basis before relying on that comparison.", blocking);
        }
        var adoptedContracts = (catalog?.Documents ?? []).Where(item =>
                item.Type is "feature-specification" or "specification" or "api-contract" or "technical-intent" or "standard"
                && item.Status.ToLowerInvariant() is "active" or "adopted" or "approved")
            .Select(item => item.Path).ToHashSet(StringComparer.Ordinal);
        var sources = delta.Where(pair => adoptedContracts.Contains(pair.Key)
            || !pair.Key.StartsWith(docs, StringComparison.Ordinal) && !pair.Key.StartsWith(".cis/", StringComparison.Ordinal))
            .OrderBy(item => item.Key, StringComparer.Ordinal).ToArray();
        if (sources.Length == 0) return null;

        var sourcePaths = sources.Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
        // Use the effective source and authored text for a portable receipt. A local
        // graph can be absent, rebuilt or stale on another checkout of the same patch.
        var impacted = (catalog?.Documents ?? []).Where(item => !item.Path.StartsWith(docs + "changes/", StringComparison.Ordinal)
                && item.Type is not ("navigation" or "feature-specification"))
            .Select(item => (item.Id, item.Path, Content: AuthoredContent(Read(context, item.Path))))
            .Where(item => item.Content is not null && (delta.ContainsKey(item.Path)
                || MentionsAnySource(item.Content, sourcePaths) || LinksToSource(context, item.Path, item.Content, sourcePaths)))
            .OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
        var ids = impacted.Select(item => item.Id).ToArray();
        var sourceBasis = Digest(JsonSerializer.Serialize(sources));
        var docBasis = Digest(JsonSerializer.Serialize(impacted.Select(item => new
        {
            item.Id,
            Content = NormalizeReceiptText(item.Content!),
        })));
        var evidencePaths = impacted.Select(item => item.Path).Concat(sourcePaths).ToHashSet(StringComparer.Ordinal);
        plan.Basis.Add($"authored:{context.RepositoryId}:{comparisonBase}:{sourceBasis}:{docBasis}");
        var owner = authority;
        var path = change?.EvidenceRoot is { } dossier ? $"{dossier.TrimEnd('/')}/{filename}" : docs + "changes";
        ResolutionFile? priorRecord = null;
        string? priorText = null;
        var current = false;
        foreach (var item in candidates.Where(item => item.Scope.Valid))
        {
            if (item.Scope.EvidenceRoot is not { } root) continue;
            var candidateBaseline = change is null ? CandidateGitBaseline(item, owner, context) : historicalBasis;
            if (candidateBaseline is null || graphInputs is null && !CommitId().IsMatch(candidateBaseline)) continue;
            var legacyPath = $"{root.TrimEnd('/')}/{filename}";
            var scopedPath = $"{legacyPath[..^5]}/{comparisonBase.Replace(':', '-')}.json";
            var (legacyText, legacyRecord) = ReadReceipt(legacyPath);
            var (scopedText, scopedRecord) = ReadReceipt(scopedPath);
            var legacyComparison = legacyRecord?.ComparisonBase ?? candidateBaseline;
            var useScoped = scopedText is not null || legacyComparison != comparisonBase;
            var candidatePath = useScoped ? scopedPath : legacyPath;
            var (content, record) = useScoped ? (scopedText, scopedRecord) : (legacyText, legacyRecord);
            if (change is not null)
            {
                path = candidatePath;
                priorRecord = record;
                priorText = content;
            }
            if (!ValidResolutions(record, item.ChangeId, context, participants, ids, sourceBasis, docBasis,
                    comparisonBase, candidateBaseline, evidencePaths, graphInputs))
                continue;
            path = candidatePath;
            current = true;
            break;
        }

        if (current && plan.Request.Publication && participants)
        {
            var head = ResolveCommit(context, "HEAD");
            var unpublished = head is null ? null : ReadDelta(context, head);
            var currentEvidence = priorRecord!.Resolutions!.SelectMany(entry => entry.Evidence!)
                .Where(evidence => evidence.Revision is null).Select(evidence => evidence.Path);
            if (unpublished is null || evidencePaths.Concat(currentEvidence).Any(unpublished.ContainsKey))
                Add(plan, context.RepositoryId, "CIS-DOC-MAINT-002", path,
                    "Participant implementation and authored documents used for this disposition must be committed.",
                    "Commit the assessed participant files before closing the coordinated change.");
        }

        var obligation = new CisDocumentationMaintenanceObligation(context.RepositoryId, "authored-impact", path, "required", "complete",
            current ? "current" : "review-required", "unassessed", 0, sources.Select(item => item.Key).ToArray(), sourceBasis, docBasis)
        {
            ArtifactIds = ids,
        };
        plan.Obligations.Add(obligation);
        CisDocumentationMaintenanceDiagnostic? requiredReview = null;
        if (!current)
        {
            requiredReview = new("CIS-DOC-MAINT-009", context.RepositoryId, path,
                "The effective implementation delta needs a current authored-document or no-impact disposition.",
                change is null
                    ? "Record a change disposition for this Git comparison and the reported digests."
                    : "Inspect the affected source and documents, then submit a version-1 resolution with the reported digests.");
            plan.Diagnostics.Add(requiredReview);
        }
        var assessment = new AuthoredComparisonResult(obligation, requiredReview);

        if (plan.SubmittedResolution is not { } candidate || change?.EvidenceRoot is null
            || (candidate.RepositoryId ?? authority.RepositoryId) != context.RepositoryId) return assessment;
        plan.ResolutionMatched = true;
        if (!ValidResolutions(candidate with { ComparisonBase = candidate.ComparisonBase ?? comparisonBase },
                plan.Request.ChangeId, context, participants, ids, sourceBasis, docBasis,
                comparisonBase, historicalBasis, evidencePaths, graphInputs, permitDecision: true))
        {
            Invalid(plan, "The resolution must identify the selected repository, current digests, affected artifacts and resolvable actor evidence.");
            return assessment;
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
        return assessment;

        (string? Content, ResolutionFile? Record) ReadReceipt(string receiptPath)
        {
            var content = Read(owner, receiptPath);
            plan.Basis.Add($"disposition:{owner.RepositoryId}:{receiptPath}:{(content is null ? "missing" : Digest(content))}");
            var record = ReadRetainedResolution(content);
            if (content is not null && record is null)
                plan.MalformedResolutionPaths.Add((owner.RepositoryId, receiptPath));
            return (content, record);
        }
    }

    private static string? CandidateGitBaseline(CisDocumentationChangeCandidate candidate, CisRepositoryContext authority,
        CisRepositoryContext context) => authority == context ? candidate.Scope.BaseRevision
            : candidate.Scope.RepositoryBaselines.GetValueOrDefault(context.RepositoryId);

    private static string ResolutionFilename(CisRepositoryContext authority, CisRepositoryContext context)
        => authority == context ? "documentation-resolutions.json"
            : $"documentation-resolutions/{Uri.EscapeDataString(context.RepositoryId)}.json";

    private static string? ReadOptionalReceipt(CisRepositoryContext authority, string relative)
        => CisPathSafety.TryResolveUnderRoot(authority.RepositoryPath, relative, out var path)
            && File.Exists(path) && !CisPathSafety.ContainsReparsePoint(authority.RepositoryPath, path)
            ? ReadEvidenceFile(path) : null;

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
        HashSet<string> evidencePaths, GraphAuthoredInputs? graphInputs, bool permitDecision = false)
    {
        if (file is not { SchemaVersion: 1, Resolutions.Count: > 0 }
            || !string.Equals(file.ChangeId, changeId, StringComparison.OrdinalIgnoreCase)
            || (file.ComparisonBase ?? historicalBasis) != comparisonBase
            || (file.RepositoryId ?? (participant ? null : context.RepositoryId)) != context.RepositoryId) return false;
        if (ids.Length == 0 && file.Resolutions.Count != 1) return false;
        return file.Resolutions.All(entry => entry is not null && ValidResolution(entry, context, ids.Length == 0,
                sourceBasis, docBasis, historicalBasis, evidencePaths, graphInputs, permitDecision))
            && file.Resolutions.SelectMany(entry => entry.ArtifactIds!).Order(StringComparer.Ordinal).SequenceEqual(ids);
    }

    private static bool ValidResolution(Resolution entry, CisRepositoryContext context, bool noImpact,
        string sourceBasis, string docBasis, string historicalBasis, HashSet<string> evidencePaths,
        GraphAuthoredInputs? graphInputs, bool permitDecision)
        => entry.ObligationId == "authored-impact"
            && (entry.Disposition is "updated" or "unchanged" or "superseded" || permitDecision && entry.Disposition == "decision-required")
            && entry.ArtifactIds is not null && (noImpact ? entry.ArtifactIds.Count == 0 : entry.ArtifactIds.Count != 0)
            && entry.SectionIds?.Any(string.IsNullOrWhiteSpace) != true
            && entry.SourceBasisDigest == sourceBasis && entry.DocumentContentDigest == docBasis
            && !string.IsNullOrWhiteSpace(entry.Rationale) && !string.IsNullOrWhiteSpace(entry.Actor)
            && entry.Evidence is { Count: > 0 } && entry.Evidence.All(item => item is not null && ResolvesEvidence(context, item, historicalBasis, graphInputs))
            && entry.Evidence.Any(item => evidencePaths.Contains(item.Path));

    private static bool ResolvesEvidence(CisRepositoryContext context, ResolutionEvidence item, string historicalBasis, GraphAuthoredInputs? graphInputs)
    {
        if (item.Repository != context.RepositoryId || string.IsNullOrWhiteSpace(item.Locator)
            || !CisPathSafety.TryResolveUnderRoot(context.RepositoryPath, item.Path, out var absolute)
            || CisPathSafety.ContainsReparsePoint(context.RepositoryPath, absolute)) return false;
        string? content;
        if (graphInputs is not null)
        {
            if (item.Revision is not null)
                return item.Revision == historicalBasis && !graphInputs.Current.Contains(item.Path) && !File.Exists(absolute)
                    && graphInputs.Retained.TryGetValue(item.Path, out var retained) && item.Locator == "sha256:" + retained.Digest;
            if (!graphInputs.Current.Contains(item.Path)) return false;
            content = ReadEvidenceFile(absolute);
        }
        else if (item.Revision is null)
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

    private static string NormalizeReceiptText(string content) => content.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static bool SamePortableText(string left, string right) => NormalizeReceiptText(left) == NormalizeReceiptText(right);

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

    [GeneratedRegex(@"\ACIS-[0-9]{4,}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ReceiptDossierId();

    [GeneratedRegex(@"\A\uFEFF?---[ \t]*\r?\n[\s\S]*?\r?\n---[ \t]*\r?\n", RegexOptions.CultureInvariant)]
    private static partial Regex FrontMatter();
}
