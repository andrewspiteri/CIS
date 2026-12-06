using System.Text;
using System.Text.Json;
using Cis.Abstractions;

namespace Cis.Modules.Docs;

internal sealed partial class DocumentationMaintenanceService
{
    private const string RecoveryRoot = ".cis/local/documentation-maintenance";
    private const string Pending = RecoveryRoot + "/pending";

    private CisDocumentationMaintenanceReport Apply(Plan plan)
    {
        if (plan.Authority is not { } authority || Interrupted(authority)
            || plan.Diagnostics.Any(item => item.Blocking && item.Code == "CIS-DOC-MAINT-007"))
            return plan.Report("conflict", 5);

        if (plan.Writes.Count == 0)
        {
            if (plan.Ready) PersistReusableAssessments(plan);
            return plan.Report("unchanged", plan.Ready ? 0 : 5);
        }
        var lockPath = SafePath(authority, RecoveryRoot + "/apply.lock");
        Directory.CreateDirectory(Path.GetDirectoryName(lockPath)!);
        using var operationLock = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var verified = new Plan(plan.Request);
        Inspect(verified);
        if (verified.Invalid || verified.Hash != plan.Hash || Interrupted(authority))
        {
            Add(plan, authority.RepositoryId, "CIS-DOC-MAINT-007", "", "The plan inputs changed before publication.",
                "Preview the current plan and use its hash.");
            return plan.Report("stale-plan", 5);
        }

        var pending = SafePath(authority, Pending);
        Directory.CreateDirectory(pending);
        var path = SafePath(authority, Pending + "/inventory.json");
        var attempted = new List<(Write Write, byte[]? Original)>();
        var originals = new List<(Write Write, byte[]? Original)>();
        var applied = new List<CisDocumentationMaintenanceFile>();
        Plan? final = null;
        try
        {
            foreach (var write in verified.Writes)
            {
                var current = File.Exists(write.Absolute) ? File.ReadAllBytes(write.Absolute) : null;
                if (Read(write.Context, write.Path) != write.Before)
                    throw new InvalidDataException("A publication target changed before its recovery copy was stored.");
                originals.Add((write, current));
            }
            File.WriteAllText(path, JsonSerializer.Serialize(originals.Select((item, index) => new
            {
                item.Write.Context.RepositoryId,
                item.Write.Path,
                Original = item.Original is null ? null : $"{index}.original",
                ProposedDigest = Digest(item.Write.After),
            }), ResolutionJson));
            for (var index = 0; index < originals.Count; index++)
                if (originals[index].Original is { } original)
                    File.WriteAllBytes(SafePath(authority, Pending + $"/{index}.original"), original);

            foreach (var original in originals)
            {
                var absolute = original.Write.Absolute;
                var current = File.Exists(absolute) ? File.ReadAllBytes(absolute) : null;
                if (!SameBytes(current, original.Original))
                    throw new InvalidDataException("A publication target changed while the plan was being written.");
                attempted.Add(original);
                Replace(absolute, Encoding.UTF8.GetBytes(original.Write.After));
                applied.Add(original.Write.Describe());
            }

            // The same scope is assessed after canonical outputs are present. While final inspection
            // runs, other processes still see the recovery marker and cannot report readiness.
            final = new Plan(plan.Request);
            Inspect(final);
            final.Diagnostics.RemoveAll(item => item.Artifact == Pending && item.Code == "CIS-DOC-MAINT-010");
            if (!SourceBasis(verified).SequenceEqual(SourceBasis(final), StringComparer.Ordinal))
                throw new InvalidDataException("The selected source basis changed during publication.");
            ClearJournal(authority, originals.Count);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            var pendingRestore = new List<string>();
            foreach (var (write, original) in attempted.AsEnumerable().Reverse())
            {
                try
                {
                    var absolute = write.Absolute;
                    var current = File.Exists(absolute) ? File.ReadAllBytes(absolute) : null;
                    if (SameBytes(current, original)) continue;
                    if (!SameBytes(current, Encoding.UTF8.GetBytes(write.After)))
                    {
                        pendingRestore.Add(write.Context.RepositoryId + ":" + write.Path);
                        continue;
                    }
                    if (original is null) File.Delete(absolute);
                    else Replace(absolute, original);
                }
                catch (Exception restoreException) when (restoreException is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    pendingRestore.Add(write.Context.RepositoryId + ":" + write.Path);
                }
            }

            if (pendingRestore.Count == 0) ClearJournal(authority, originals.Count);
            Add(plan, authority.RepositoryId, "CIS-DOC-MAINT-010", Pending,
                pendingRestore.Count == 0 ? $"Publication failed ({exception.GetType().Name}). All attempted writes were restored."
                    : "Publication recovery is required for " + string.Join(", ", pendingRestore) + ".",
                pendingRestore.Count == 0 ? "Preview and apply again." : "Use the recovery inventory to restore the prior file set.");
            return plan.Report(pendingRestore.Count == 0 ? "restored" : "recovery-required", 5);
        }

        if (graphRefresh is not null)
        {
            try
            {
                if (!graphRefresh.Refresh(plan.Request.Path, plan.Request.Workspace))
                    AddGraphPublicationFailure(final!, authority);
                else if (plan.Request.ChangeId is not null)
                {
                    var withFinalGraph = new Plan(plan.Request with { ResolutionsPath = null });
                    Inspect(withFinalGraph);
                    final = withFinalGraph;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                AddGraphPublicationFailure(final!, authority);
            }
        }
        if (final!.Ready) PersistReusableAssessments(final);
        var finalReport = final!.Report("applied", final.Ready ? 0 : 5, applied);
        return finalReport with { PlanHash = plan.Hash, PlannedFiles = verified.Writes.Select(item => item.Describe()).ToArray() };
    }

    private void PersistReusableAssessments(Plan plan)
    {
        foreach (var context in plan.RepositoryContexts.Values)
            references?.PersistReusableAssessment(context.RepositoryPath);
    }

    private static IEnumerable<string> SourceBasis(Plan plan) => plan.Obligations
        .Where(item => item.Id != "authored-impact")
        .Select(item => $"{item.RepositoryId}:{item.Id}:{item.SourceDigest}:{item.SemanticDigest}")
        .Order(StringComparer.Ordinal);

    private static void AddGraphPublicationFailure(Plan final, CisRepositoryContext authority)
        => Add(final, authority.RepositoryId, "CIS-DOC-MAINT-010", "",
            "Canonical files were applied, but the final graph did not build.",
            "Resolve the graph diagnostics and rebuild the final graph before completion.");

    private static bool SameBytes(byte[]? first, byte[]? second) => first is null ? second is null
        : second is not null && first.AsSpan().SequenceEqual(second);

    private static bool Interrupted(CisRepositoryContext context) => Directory.Exists(SafePath(context, Pending));

    private static void ClearJournal(CisRepositoryContext context, int count)
    {
        var archive = RecoveryRoot + "/settled-" + Guid.NewGuid().ToString("N");
        Directory.Move(SafePath(context, Pending), SafePath(context, archive));
        try
        {
            for (var index = 0; index < count; index++) File.Delete(SafePath(context, archive + $"/{index}.original"));
            File.Delete(SafePath(context, archive + "/inventory.json"));
            Directory.Delete(SafePath(context, archive), recursive: false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The committed settlement is visible. The local retention process can clear the recovery copies.
        }
    }

    private static void Replace(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    private void InspectProjections(Plan plan, CisRepositoryContext context,
        IReadOnlyList<CisWorkspaceRepository> participants, IReadOnlyList<CisReferenceAssessment> assessments)
    {
        plan.Basis.Add("participants:" + string.Join(",", participants.Select(item => item.Id).Order(StringComparer.Ordinal)));
        var catalog = plan.Writes.Find(item => item.Context == context && item.Path == Relative(context, context.CatalogPath));
        if (catalog is not null && catalog.Before is null) return;
        var prefix = context.DocumentationRoot.TrimEnd('/') + "/references/workspace-observed-";
        var entries = new List<DocumentationCatalogEntry>();
        var scopes = assessments.Where(item => participants.Any(participant => participant.Id == item.RepositoryId)).ToArray();
        var workingBases = scopes.ToDictionary(scope => scope.RepositoryId!, ReadParticipantWorkingBasis, StringComparer.Ordinal);
        var groups = scopes.SelectMany(scope => scope.Families.Where(family => family.Applicability is "required" or "undetermined")
                .Select(family => (RepositoryId: scope.RepositoryId!, Family: family)))
            .GroupBy(item => item.Family.Kind, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.OrderBy(item => item.RepositoryId, StringComparer.Ordinal).ToArray(),
                StringComparer.Ordinal);
        var referencesRoot = SafePath(context, context.DocumentationRoot.TrimEnd('/') + "/references");
        var existingProjections = Directory.Exists(referencesRoot)
            ? CisPathSafety.EnumerateFiles(referencesRoot, "workspace-observed-*.md", recursive: false)
            : [];
        foreach (var existing in existingProjections)
        {
            var name = Path.GetFileNameWithoutExtension(existing)["workspace-observed-".Length..];
            groups.TryAdd(name, []);
        }

        foreach (var (kind, group) in groups.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            var path = prefix + kind + ".md";
            var before = Read(context, path);
            var missing = scopes.Length != participants.Count;
            var required = plan.Comprehensive || plan.WorkspaceMembershipChanged
                || group.Any(item => plan.SelectedFamilies.GetValueOrDefault(item.RepositoryId)?.Contains(kind) == true);
            var complete = !missing && group.All(item => item.Family.Coverage == "complete" && item.Family.Facts.Count != 0);
            var members = group.SelectMany(item => item.Family.SourcePaths.Select(source => item.RepositoryId + ":" + source)).ToArray();
            var semantic = Digest(string.Join("\n", group.Select(item => item.RepositoryId + ":" + item.Family.SemanticDigest)));
            var sources = Digest(string.Join("\n", group.Select(item => item.RepositoryId + ":" + item.Family.SourceDigest)));
            var title = "Workspace observed " + kind.Replace('-', ' ');
            var body = new StringBuilder("\n\nThis view summarizes the effective working-tree scope of owned participants.\n\n");
            if (group.Length == 0) body.Append("No owned participants contributed facts in the selected workspace.\n\n");
            foreach (var item in group)
            {
                var basis = workingBases[item.RepositoryId];
                var revision = ResolveContributorRevision(basis, item.Family);
                body.Append("Source basis for ").Append(Cell(item.RepositoryId)).Append(": ")
                    .Append(revision is null ? "effective working tree (provisional for publication)" : "Git revision " + revision)
                    .Append(".\n\n");
                body.Append(RenderFacts(item.RepositoryId, item.Family, includeRepository: true));
                if (required && plan.Request.Publication && !HasCommittedReference(basis, item.Family, revision))
                    Add(plan, item.RepositoryId, "CIS-DOC-MAINT-002", path,
                        "A selected participant source or reference has no verified committed basis.",
                        "Commit the participant changes and refresh the authority projection before closing the change.");
            }
            var currency = "unassessed";
            if (!complete)
            {
                Add(plan, context.RepositoryId, missing ? "CIS-DOC-MAINT-002" : "CIS-DOC-MAINT-003", path,
                    "The workspace projection does not have complete participant coverage.", "Restore required sources and reconcile their extraction findings.", required);
            }
            else
            {
                string? after = null;
                if (before is null)
                {
                    var id = $"{context.RepositoryId}:reference:workspace-observed-{kind}";
                    if (required) entries.Add(new(id, path, "reference", "draft", "derived"));
                    after = NewDocument(title, id, "reference") + Marked(body.ToString()) + "\n";
                }
                else if (TryManagedRegion(before, out var start, out var end))
                    after = before[..start] + MatchNewline(before, Marked(body.ToString())) + before[end..];
                if (after is null)
                {
                    Add(plan, context.RepositoryId, "CIS-DOC-MAINT-007", path, "The workspace projection contains an unowned or edited generated region.",
                        "Reconcile the edit before applying workspace maintenance.", required);
                    currency = "review-required";
                }
                else
                {
                    currency = before == after ? "current" : "stale";
                    if (currency == "stale")
                    {
                        Add(plan, context.RepositoryId, "CIS-DOC-MAINT-005", path, "Owned participant facts changed or the workspace projection is missing.",
                            "Preview and apply workspace documentation maintenance.", required);
                        if (required) plan.Writes.Add(new(context, path, before, after));
                    }
                }
            }
            plan.Obligations.Add(new(context.RepositoryId, "workspace-observed-" + kind, path, "required",
                complete ? "complete" : missing ? "unavailable" : "partial", currency,
                before is null ? "missing" : Metadata(before, "status") ?? "unassessed", group.Sum(item => item.Family.Facts.Count),
                members, semantic, sources));
        }

        if (catalogs.Read(context.CatalogPath).Catalog is { } existingCatalog)
        {
            PlanReferenceNavigation(plan, context, existingCatalog, entries);
            PlanCatalog(plan, context, existingCatalog, entries);
        }
    }

    private sealed record ParticipantWorkingBasis(CisRepositoryContext? Context, IReadOnlyDictionary<string, string>? Changes);

    private ParticipantWorkingBasis ReadParticipantWorkingBasis(CisReferenceAssessment assessment)
    {
        var context = assessment.RepositoryPath is { } path ? repositories.Resolve(path).Context : null;
        var head = context is null ? null : ResolveCommit(context, "HEAD");
        return new(context, head is null ? null : ReadDelta(context!, head));
    }

    private static string? ResolveContributorRevision(ParticipantWorkingBasis basis, CisReferenceFamilyAssessment family)
    {
        if (basis is not { Context: { } context, Changes: { } delta }) return null;
        var paths = (family.Kind is "erd" or "data-dictionary" or "conceptual-model"
                ? family.SourcePaths : family.Facts.Select(item => item.SourcePath))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (paths.Length == 0 || paths.Sum(path => path.Length + 4) > 16_000 || paths.Any(delta.ContainsKey)
            || Git(context.RepositoryPath, ["--literal-pathspecs", "ls-files", "--error-unmatch", "--", .. paths]) is null)
            return null;
        var revision = Git(context.RepositoryPath, ["--literal-pathspecs", "log", "-1", "--format=%H", "--", .. paths])?.Trim();
        return revision is not null && CommitId().IsMatch(revision) ? revision : null;
    }

    private static bool HasCommittedReference(ParticipantWorkingBasis basis, CisReferenceFamilyAssessment family, string? revision)
    {
        if (revision is null || basis is not { Context: { } context, Changes: { } delta }) return false;
        var artifact = Path.IsPathRooted(family.CanonicalPath) ? Relative(context, family.CanonicalPath) : family.CanonicalPath;
        return !delta.ContainsKey(artifact) && !delta.ContainsKey(Relative(context, context.CatalogPath))
            && Git(context.RepositoryPath, "--literal-pathspecs", "ls-files", "--error-unmatch", "--", artifact) is not null;
    }
}
