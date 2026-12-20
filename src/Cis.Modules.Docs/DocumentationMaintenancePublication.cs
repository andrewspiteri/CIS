using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cis.Abstractions;

namespace Cis.Modules.Docs;

internal sealed partial class DocumentationMaintenanceService
{
    private const string RecoveryRoot = ".cis/local/documentation-maintenance";
    private const string Pending = RecoveryRoot + "/pending";
    private const string RecoveryMetadata = Pending + "/publication.json";
    private const string PendingGraph = RecoveryRoot + "/graph-pending.json";
    private const string PendingWorkspace = RecoveryRoot + "/workspace-pending.json";
    private const string StagedSuffix = ".new";
    private const string RollbackSuffix = ".rollback";

    private sealed record PublicationTarget(Write Write, byte[]? Original, string Displaced);
    private sealed record GraphPublication(string RepositoryId,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] bool? Workspace, string ScopePath, string PlanHash,
        string? TransactionId = null, IReadOnlyDictionary<string, string>? WorkspaceParticipants = null,
        string? ParticipantId = null, string? ParticipantChangeId = null);
    private sealed record PublicationRecovery(string TransactionId, bool OwnsNewGraphMarker, string? InheritedGraphMarkerDigest,
        IReadOnlyList<string> ParticipantRepositoryIds);
    private sealed record WorkspaceParticipantRecovery(string TransactionId, string AuthorityRepositoryId, string ParticipantRepositoryId);

    private sealed class PublicationLocks : IDisposable
    {
        private readonly List<FileStream> _locks = [];

        public void Acquire(string lockPath)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(lockPath)!);
            _locks.Add(new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
        }

        public void Dispose()
        {
            foreach (var lease in _locks) lease.Dispose();
        }
    }

    private CisDocumentationMaintenanceReport Apply(Plan plan)
    {
        if (plan.Authority is not { } authority || Interrupted(authority) || ParticipantHasRecovery(plan)
            || plan.Diagnostics.Any(item => item.Blocking && item.Code == "CIS-DOC-MAINT-007"))
            return plan.Report("conflict", 5);

        if (plan.Writes.Count == 0 && !File.Exists(SafePath(authority, PendingGraph)))
        {
            if (plan.Ready) PersistReusableAssessments(plan);
            return plan.Report("unchanged", plan.Ready ? 0 : 5);
        }
        var locks = PublicationLockPaths(plan);
        using var operationLocks = new PublicationLocks();
        try
        {
            foreach (var lockPath in locks) operationLocks.Acquire(lockPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Add(plan, authority.RepositoryId, "CIS-DOC-MAINT-010", RecoveryRoot,
                "A repository publication lock could not be acquired.",
                "Allow active repository or workspace publication to finish and verify lock access before retrying.");
            return plan.Report("conflict", 5);
        }
        var verified = new Plan(plan.Request);
        Inspect(verified);
        if (ParticipantHasRecovery(verified)) return verified.Report("conflict", 5);
        if (verified.Invalid || verified.Hash != plan.Hash || Interrupted(authority)
            || !locks.SequenceEqual(PublicationLockPaths(verified), PublicationPathComparer)
            || verified.Diagnostics.Any(item => item.Blocking && item.Code == "CIS-DOC-MAINT-007"))
        {
            Add(plan, authority.RepositoryId, "CIS-DOC-MAINT-007", "", "The plan inputs changed before publication.",
                "Preview the current plan and use its hash.");
            return plan.Report("stale-plan", 5);
        }

        if (verified.Writes.Count == 0)
        {
            var retry = FinishGraphPublication(verified);
            if (retry.Ready) PersistReusableAssessments(retry);
            return retry.Report("unchanged", retry.Ready ? 0 : 5) with { PlanHash = plan.Hash };
        }

        var existingGraph = Read(authority, PendingGraph);
        if (existingGraph is not null)
        {
            try { ReadGraphPublication(verified, SafePath(authority, PendingGraph)); }
            catch (Exception exception) when (IsPublicationFailure(exception))
            {
                Add(verified, authority.RepositoryId, "CIS-DOC-MAINT-010", PendingGraph,
                    "The pending graph publication cannot be verified for the selected scope.",
                    "Reconcile the pending marker and retry the original publication scope before applying more files.");
                return verified.Report("conflict", 5);
            }
        }

        Directory.CreateDirectory(SafePath(authority, Pending));
        var originals = new List<PublicationTarget>();
        var applied = new List<PublicationTarget>();
        var marked = new List<CisRepositoryContext>();
        var participants = verified.Writes.Select(write => write.Context)
            .Where(context => context.RepositoryId != authority.RepositoryId)
            .DistinctBy(context => context.RepositoryId, StringComparer.Ordinal).ToArray();
        var createdGraphMarker = false;
        var recovery = new PublicationRecovery(Guid.NewGuid().ToString("N"), graphRefresh is not null && existingGraph is null,
            existingGraph is null ? null : Digest(existingGraph),
            participants.Select(context => context.RepositoryId).Order(StringComparer.Ordinal).ToArray());
        Plan final;
        try
        {
            File.WriteAllText(SafePath(authority, RecoveryMetadata), JsonSerializer.Serialize(recovery, ResolutionJson));
            foreach (var write in verified.Writes)
            {
                var current = File.Exists(write.Absolute) ? File.ReadAllBytes(write.Absolute) : null;
                if (TextOf(current) != write.Before)
                    throw new InvalidDataException("A publication target changed before its recovery copy was stored.");
                originals.Add(new(write, current, write.Absolute + "." + Guid.NewGuid().ToString("N") + ".tmp"));
            }
            File.WriteAllText(SafePath(authority, Pending + "/inventory.json"), JsonSerializer.Serialize(originals.Select((item, index) => new
            {
                item.Write.Context.RepositoryId,
                item.Write.Path,
                Original = item.Original is null ? null : $"{index}.original",
                Displaced = Relative(item.Write.Context, item.Displaced),
                Staged = Relative(item.Write.Context, item.Displaced + StagedSuffix),
                RollbackDisplaced = Relative(item.Write.Context, item.Displaced + RollbackSuffix),
                RollbackStaged = Relative(item.Write.Context, item.Displaced + RollbackSuffix + StagedSuffix),
                ProposedDigest = Digest(item.Write.After),
            }), ResolutionJson));
            for (var index = 0; index < originals.Count; index++)
                if (originals[index].Original is { } original)
                    File.WriteAllBytes(SafePath(authority, Pending + $"/{index}.original"), original);

            // Write the participant markers before replacing any canonical file.
            foreach (var participant in participants)
            {
                var path = SafePath(participant, PendingWorkspace);
                ReplaceIfCurrent(path, expected: null, WorkspaceMarker(participant, recovery.TransactionId, authority.RepositoryId),
                    path + "." + recovery.TransactionId + ".tmp", durable: true);
                marked.Add(participant);
            }

            foreach (var original in originals)
            {
                ReplaceIfCurrent(original.Write.Absolute, original.Original, Encoding.UTF8.GetBytes(original.Write.After), original.Displaced);
                applied.Add(original);
            }
            foreach (var original in applied.Where(item => item.Original is not null))
            {
                if (!SameBytes(File.ReadAllBytes(original.Displaced), original.Original))
                    throw new InvalidDataException("A displaced publication target was edited.");
                File.Delete(original.Displaced);
            }

            // Other processes still see the recovery marker while the final canonical state is inspected.
            final = new Plan(plan.Request) { PublicationTransactionId = recovery.TransactionId };
            Inspect(final);
            final.Diagnostics.RemoveAll(item => item.Artifact == Pending && item.Code == "CIS-DOC-MAINT-010");
            if (final.Invalid || final.MalformedResolutionPaths.Except(verified.MalformedResolutionPaths).Any()
                || !SourceBasis(verified).SequenceEqual(SourceBasis(final), StringComparer.Ordinal))
                throw new InvalidDataException("The selected source basis or scope changed during publication.");
            if (graphRefresh is not null)
                createdGraphMarker = BeginGraphPublication(authority, verified, recovery.TransactionId);
            ClearJournal(final, authority, originals.Count, recovery, marked);
        }
        catch (Exception exception) when (IsPublicationFailure(exception))
        {
            var pendingRestore = RollBackPublication(originals, applied);
            if (pendingRestore.Count == 0)
            {
                if (createdGraphMarker) File.Delete(SafePath(authority, PendingGraph));
                ClearJournal(plan, authority, originals.Count, recovery, marked);
            }
            Add(plan, authority.RepositoryId, "CIS-DOC-MAINT-010", Pending,
                pendingRestore.Count == 0 ? $"Publication failed ({exception.GetType().Name}). All attempted writes were restored."
                    : "Publication recovery is required for " + string.Join(", ", pendingRestore) + ".",
                pendingRestore.Count == 0 ? "Preview and apply again."
                    : "Compare the recovery inventory with the current files and reconcile concurrent edits before retrying.");
            return plan.Report(pendingRestore.Count == 0 ? "restored" : "recovery-required", 5,
                applied.Where(item => pendingRestore.Contains(PublicationIdentity(item.Write))).Select(item => item.Write.Describe()).ToArray());
        }

        final = FinishGraphPublication(final);
        if (final.Ready) PersistReusableAssessments(final);
        var finalReport = final.Report("applied", final.Ready ? 0 : 5, applied.Select(item => item.Write.Describe()).ToArray());
        return finalReport with { PlanHash = plan.Hash, PlannedFiles = verified.Writes.Select(item => item.Describe()).ToArray() };
    }

    private static StringComparer PublicationPathComparer => OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static string[] PublicationLockPaths(Plan plan) => plan.RepositoryContexts.Values.Append(plan.Authority!)
        .Select(context => SafePath(context, RecoveryRoot + "/apply.lock"))
        .Distinct(PublicationPathComparer).Order(PublicationPathComparer).ToArray();

    private static bool ParticipantHasRecovery(Plan plan)
        => plan.Authority is { } authority && HasWorkspaceParticipantRecovery(authority)
           || plan.Request.Workspace && plan.RepositoryContexts.Values.Any(context => context.RepositoryId != plan.Authority?.RepositoryId
               && (Interrupted(context) || File.Exists(SafePath(context, PendingGraph)) || HasWorkspaceParticipantRecovery(context)));

    private static byte[] WorkspaceMarker(CisRepositoryContext participant, string transactionId, string authorityId)
        => JsonSerializer.SerializeToUtf8Bytes(new WorkspaceParticipantRecovery(transactionId, authorityId, participant.RepositoryId), ResolutionJson);

    private static bool HasWorkspaceParticipantRecovery(CisRepositoryContext participant, byte[]? ownMarker = null)
    {
        var path = SafePath(participant, PendingWorkspace);
        try
        {
            var attributes = File.GetAttributes(path);
            return ownMarker is null || attributes.HasFlag(FileAttributes.Directory) || !WorkspaceMarkerMatches(path, ownMarker);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException) { return false; }
    }

    private static bool WorkspaceMarkerMatches(string path, byte[] expected)
    {
        using var content = File.OpenRead(path);
        if (content.Length != expected.Length) return false;
        var bytes = new byte[expected.Length];
        content.ReadExactly(bytes);
        return bytes.AsSpan().SequenceEqual(expected);
    }

    private static HashSet<string> RollBackPublication(List<PublicationTarget> originals, List<PublicationTarget> applied)
    {
        var pendingRestore = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in applied.AsEnumerable().Reverse())
        {
            try
            {
                var path = item.Write.Absolute;
                var original = File.Exists(item.Displaced) ? File.ReadAllBytes(item.Displaced) : item.Original;
                var current = File.Exists(path) ? File.ReadAllBytes(path) : null;
                if (!SameBytes(current, original))
                {
                    var proposed = Encoding.UTF8.GetBytes(item.Write.After);
                    // The claim-and-compare also protects an editor racing with restoration.
                    ReplaceIfCurrent(path, proposed, original, item.Displaced + RollbackSuffix);
                    File.Delete(item.Displaced + RollbackSuffix);
                }
                File.Delete(item.Displaced);
            }
            catch (Exception exception) when (IsPublicationFailure(exception))
            {
                pendingRestore.Add(PublicationIdentity(item.Write));
            }
        }
        foreach (var item in originals)
            if (File.Exists(item.Displaced) || File.Exists(item.Displaced + RollbackSuffix)
                || File.Exists(item.Displaced + StagedSuffix) || File.Exists(item.Displaced + RollbackSuffix + StagedSuffix))
                pendingRestore.Add(PublicationIdentity(item.Write));
        return pendingRestore;
    }

    private static string PublicationIdentity(Write write) => write.Context.RepositoryId + ":" + write.Path;

    private static string? TextOf(byte[]? bytes)
    {
        if (bytes is null) return null;
        using var reader = new StreamReader(new MemoryStream(bytes));
        return reader.ReadToEnd();
    }

    private static bool IsPublicationFailure(Exception exception) => exception is IOException or UnauthorizedAccessException
        or InvalidDataException or ArgumentException or JsonException or InvalidOperationException;

    private void PersistReusableAssessments(Plan plan)
    {
        foreach (var context in plan.RepositoryContexts.Values)
            references?.PersistReusableAssessment(context.RepositoryPath);
    }

    private static IEnumerable<string> SourceBasis(Plan plan) => plan.Obligations
        .Where(item => item.Id != "authored-impact")
        .Select(item => $"{item.RepositoryId}:{item.Id}:{item.SourceDigest}:{item.SemanticDigest}")
        .Order(StringComparer.Ordinal);

    private static void InspectGraphPublication(Plan plan, CisRepositoryContext authority)
    {
        // The canonical journal owns recovery until the file set is settled.
        if (Interrupted(authority) || Read(authority, PendingGraph) is not { } pending) return;
        plan.Basis.Add("graph-publication:" + Digest(pending));
        Add(plan, authority.RepositoryId, "CIS-DOC-MAINT-010", PendingGraph,
            "The graph refresh for a settled documentation publication is pending.",
            "Preview and apply documentation maintenance again in the publication's original repository or workspace scope.");
    }

    private static bool InspectAuthorityInterruption(Plan plan, CisRepositoryContext authority)
    {
        if (!Interrupted(authority)) return false;
        Add(plan, authority.RepositoryId, "CIS-DOC-MAINT-010", Pending,
            "A documentation publication was interrupted.", "Inspect the recovery inventory and restore the listed files before retrying.");
        return true;
    }

    private static void InspectParticipantPublication(Plan plan, CisRepositoryContext participant, bool blocking = true)
    {
        if (InspectWorkspaceParticipantRecovery(plan, participant, blocking)) return;
        if (Interrupted(participant))
        {
            plan.UnsettledParticipants.Add(participant.RepositoryId);
            plan.Basis.Add($"participant-publication:{participant.RepositoryId}:interrupted");
            Add(plan, participant.RepositoryId, "CIS-DOC-MAINT-010", Pending,
                "The participant has an interrupted documentation publication.",
                "Resolve the participant's canonical recovery journal before relying on its workspace projection.", blocking);
        }
        else if (Read(participant, PendingGraph) is { } pending)
        {
            plan.UnsettledParticipants.Add(participant.RepositoryId);
            plan.Basis.Add($"participant-publication:{participant.RepositoryId}:{Digest(pending)}");
            Add(plan, participant.RepositoryId, "CIS-DOC-MAINT-010", PendingGraph,
                "The participant has a settled documentation publication awaiting its graph refresh.",
                "Retry the participant's publication in its original scope before relying on its workspace projection.", blocking);
        }
    }

    private static bool InspectWorkspaceParticipantRecovery(Plan plan, CisRepositoryContext participant, bool blocking = true)
    {
        var ownMarker = plan.PublicationTransactionId is { } transactionId && plan.Authority is { } authority
            ? WorkspaceMarker(participant, transactionId, authority.RepositoryId) : null;
        if (!HasWorkspaceParticipantRecovery(participant, ownMarker)) return false;
        plan.UnsettledParticipants.Add(participant.RepositoryId);
        plan.Basis.Add($"workspace-participant-publication:{participant.RepositoryId}:interrupted");
        Add(plan, participant.RepositoryId, "CIS-DOC-MAINT-010", PendingWorkspace,
            "The participant has a workspace publication awaiting authority recovery.",
            "Resolve the matching publication in its workspace authority before refreshing this participant.", blocking);
        return true;
    }

    private static bool BeginGraphPublication(CisRepositoryContext authority, Plan verified, string transactionId)
    {
        var path = SafePath(authority, PendingGraph);
        if (File.Exists(path)) return false;
        var participantId = PublicationParticipant(verified);
        var participantPaths = participantId is null ? verified.WorkspaceParticipants
            : new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [participantId] = verified.WorkspaceParticipants[participantId],
            };
        // A participant marker must be rejected by readers that only understand Boolean
        // repository and workspace modes. Those readers accept a subset participant map.
        var marker = new GraphPublication(authority.RepositoryId, participantId is null ? verified.Request.Workspace : null,
            PublicationScopePath(verified), verified.Hash, transactionId,
            verified.Request.Workspace ? participantPaths : null, participantId,
            participantId is null ? null : verified.Request.ChangeId);
        ReplaceIfCurrent(path, expected: null, JsonSerializer.SerializeToUtf8Bytes(marker, ResolutionJson),
            path + "." + Guid.NewGuid().ToString("N") + ".tmp");
        return true;
    }

    private static string PublicationScopePath(Plan plan) => Path.TrimEndingDirectorySeparator(
        Path.GetFullPath(plan.Request.Workspace ? plan.Request.Path : plan.Authority!.RepositoryPath));

    private static string? PublicationParticipant(Plan plan)
        => plan.Request.ParticipantOnly ? plan.Request.RepositoryIds!.Single() : null;

    private static GraphPublication ReadGraphPublication(Plan plan, string marker)
    {
        var publication = JsonSerializer.Deserialize<GraphPublication>(File.ReadAllText(marker), ResolutionJson);
        var participant = PublicationParticipant(plan);
        if (publication is null || publication.RepositoryId != plan.Authority!.RepositoryId
            || publication.Workspace != plan.Request.Workspace && !(participant is not null && publication.Workspace is null)
            || publication.ParticipantId != participant
            || !string.Equals(publication.ParticipantChangeId, participant is null ? null : plan.Request.ChangeId,
                StringComparison.OrdinalIgnoreCase)
            || !string.Equals(publication.ScopePath, PublicationScopePath(plan), CisPathSafety.PlatformComparison))
            throw new InvalidDataException("The pending graph publication does not match the selected repository or workspace scope.");
        if (plan.Request.Workspace && (publication.WorkspaceParticipants is null
            || publication.WorkspaceParticipants.Any(member => !plan.WorkspaceParticipants.TryGetValue(member.Key, out var path)
                || !string.Equals(member.Value, path, CisPathSafety.PlatformComparison))))
            throw new InvalidDataException("The pending graph publication still requires its original workspace participants.");
        if (publication.ParticipantId is { } participantId && (publication.WorkspaceParticipants is not { Count: 1 } registered
            || !registered.ContainsKey(participantId)))
            throw new InvalidDataException("The pending graph publication has lost its selected participant.");
        return publication;
    }

    private Plan FinishGraphPublication(Plan final)
    {
        var authority = final.Authority!;
        var marker = SafePath(authority, PendingGraph);
        if (!File.Exists(marker)) return final;
        try
        {
            var publication = ReadGraphPublication(final, marker);
            var refreshPath = publication.ParticipantId is { } participant
                ? publication.WorkspaceParticipants![participant] : publication.ScopePath;
            if (graphRefresh is null || !graphRefresh.Refresh(refreshPath, publication.Workspace == true && publication.ParticipantId is null))
            {
                Add(final, authority.RepositoryId, "CIS-DOC-MAINT-010", PendingGraph,
                    "Canonical files are settled, but the final graph did not build.",
                    "Resolve the graph diagnostics, then preview and apply again.");
                return final;
            }
        }
        catch (Exception exception) when (IsPublicationFailure(exception))
        {
            Add(final, authority.RepositoryId, "CIS-DOC-MAINT-010", PendingGraph,
                $"The settled publication's graph refresh could not finish ({exception.GetType().Name}).",
                "Resolve the graph or publication diagnostics and retry the original publication scope.");
            return final;
        }

        // Reinspection can fail after commit. Keep the retry marker and keep reporting applied files.
        try
        {
            var reinspected = new Plan(final.Request with { ResolutionsPath = null });
            Inspect(reinspected);
            if (reinspected.Invalid || reinspected.MalformedResolutionPaths.Except(final.MalformedResolutionPaths).Any())
                throw new InvalidDataException("The settled publication could not be verified against the refreshed graph.");
            _ = ReadGraphPublication(reinspected, marker);
            File.Delete(marker);
            reinspected.Diagnostics.RemoveAll(item => item.Artifact == PendingGraph && item.Code == "CIS-DOC-MAINT-010");
            return reinspected;
        }
        catch (Exception exception) when (IsPublicationFailure(exception))
        {
            Add(final, authority.RepositoryId, "CIS-DOC-MAINT-010", PendingGraph,
                $"Canonical files are settled, but final inspection failed ({exception.GetType().Name}).",
                "Correct the inspection inputs, then preview and apply again.");
            return final;
        }
    }

    private static bool SameBytes(byte[]? first, byte[]? second) => first is null ? second is null
        : second is not null && first.AsSpan().SequenceEqual(second);

    private static bool Interrupted(CisRepositoryContext context) => Directory.Exists(SafePath(context, Pending));

    private static void ClearJournal(Plan plan, CisRepositoryContext context, int count, PublicationRecovery recovery,
        IReadOnlyList<CisRepositoryContext> marked)
    {
        var archive = RecoveryRoot + "/settled-" + recovery.TransactionId;
        Directory.Move(SafePath(context, Pending), SafePath(context, archive));
        var markersSettled = true;
        foreach (var participant in marked)
        {
            try
            {
                var path = SafePath(participant, PendingWorkspace);
                var expected = WorkspaceMarker(participant, recovery.TransactionId, context.RepositoryId);
                if (!WorkspaceMarkerMatches(path, expected))
                    throw new InvalidDataException("A workspace participant marker no longer matches this publication.");
                File.Delete(path);
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException) { }
            catch (Exception exception) when (IsPublicationFailure(exception))
            {
                markersSettled = false;
                Add(plan, participant.RepositoryId, "CIS-DOC-MAINT-010", PendingWorkspace,
                    "Canonical files are settled, but the participant's workspace publication marker could not be retired.",
                    "Verify the matching settled journal in the workspace authority before removing this marker.");
            }
        }
        if (!markersSettled) return;
        try
        {
            for (var index = 0; index < count; index++) File.Delete(SafePath(context, archive + $"/{index}.original"));
            File.Delete(SafePath(context, archive + "/inventory.json"));
            File.Delete(SafePath(context, archive + "/publication.json"));
            Directory.Delete(SafePath(context, archive), recursive: false);
        }
        catch (Exception exception) when (IsPublicationFailure(exception))
        {
            // The committed settlement is visible. The local retention process can clear the recovery copies.
        }
    }

    private static void ReplaceIfCurrent(string path, byte[]? expected, byte[]? replacement, string displaced, bool durable = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var staged = displaced + StagedSuffix;
        var claimed = false;
        var ownsStaged = false;
        try
        {
            if (replacement is not null)
            {
                using var output = new FileStream(staged, FileMode.CreateNew);
                ownsStaged = true;
                output.Write(replacement);
                if (durable) output.Flush(flushToDisk: true);
            }
            if (expected is not null)
            {
                // Claim the file by renaming it in place. Compare the bytes claimed by the
                // rename so an earlier pathname read cannot authorize overwriting a newer edit.
                File.Move(path, displaced);
                claimed = true;
                if (!SameBytes(File.ReadAllBytes(displaced), expected))
                    throw new InvalidDataException("The publication target no longer matches the reviewed bytes.");
            }
            // No-overwrite moves protect an editor that recreates the path while it is claimed.
            if (replacement is not null)
            {
                File.Move(staged, path);
                ownsStaged = false;
            }
        }
        catch
        {
            if (claimed && !File.Exists(path)) File.Move(displaced, path);
            throw;
        }
        finally { if (ownsStaged) File.Delete(staged); }
    }

    private void InspectProjections(Plan plan, CisRepositoryContext context,
        IReadOnlyList<CisWorkspaceRepository> participants, IReadOnlyList<CisReferenceAssessment> assessments,
        IReadOnlyList<string>? storyProjections)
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
        foreach (var output in storyProjections ?? [])
            groups.TryAdd(Path.GetFileNameWithoutExtension(output)["workspace-observed-".Length..], []);

        foreach (var (kind, group) in groups.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            var path = prefix + kind + ".md";
            if (storyProjections is not null && !storyProjections.Contains(path, StringComparer.Ordinal)) continue;
            var before = Read(context, path);
            var start = 0;
            var end = 0;
            var previousBody = before is not null && TryManagedRegion(before, out start, out end) ? before[start..end] : null;
            var priorContributors = participants.Where(member => HasProjectionContributor(previousBody, member.Id))
                .Select(member => member.Id).ToHashSet(StringComparer.Ordinal);
            var missing = participants.Any(member => !workingBases.ContainsKey(member.Id)
                && (plan.Comprehensive || plan.WorkspaceMembershipChanged || previousBody is null || priorContributors.Contains(member.Id)
                    || plan.Request.RepositoryIds?.Contains(member.Id, StringComparer.Ordinal) == true));
            var required = storyProjections is not null || plan.Comprehensive || plan.WorkspaceMembershipChanged
                || group.Any(item => plan.SelectedFamilies.GetValueOrDefault(item.RepositoryId)?.Contains(kind) == true)
                || priorContributors.Any(id => plan.SelectedFamilies.GetValueOrDefault(id)?.Contains(kind) == true)
                || before is not null && previousBody is null && plan.SelectedFamilies.Values.Any(kinds => kinds.Contains(kind));
            var unsettled = group.Any(item => plan.UnsettledParticipants.Contains(item.RepositoryId))
                || priorContributors.Overlaps(plan.UnsettledParticipants);
            var complete = !missing && !unsettled && group.All(item => item.Family.Coverage == "complete" && item.Family.Facts.Count != 0);
            var members = group.SelectMany(item => item.Family.SourcePaths.Select(source => item.RepositoryId + ":" + source)).ToArray();
            var semantic = Digest(string.Join("\n", group.Select(item => item.RepositoryId + ":" + item.Family.SemanticDigest)));
            var sources = Digest(string.Join("\n", group.Select(item => item.RepositoryId + ":" + item.Family.SourceDigest)));
            var title = "Workspace observed " + kind.Replace('-', ' ');
            var body = new StringBuilder("\n\nThis view summarizes the effective working-tree scope of owned participants.\n\n");
            if (group.Length == 0) body.Append("No owned participants contributed facts in the selected workspace.\n\n");
            var ownershipConflict = false;
            foreach (var item in group)
            {
                var basis = workingBases[item.RepositoryId];
                var revision = ResolveContributorRevision(basis, item.Family);
                body.Append("Source basis for ").Append(Cell(item.RepositoryId)).Append(": ")
                    .Append(revision is null ? "effective working tree (provisional for publication)" : "Git revision " + revision)
                    .Append(".\n\n");
                string? previous = null;
                if (kind is "event-dictionary" or "workflow-state-dictionary" or "package-catalogue" && basis.Context is { } contributor)
                {
                    var artifact = Path.IsPathRooted(item.Family.CanonicalPath)
                        ? Relative(contributor, item.Family.CanonicalPath) : item.Family.CanonicalPath;
                    previous = Read(contributor, artifact);
                }
                body.Append(RenderFacts(item.RepositoryId, item.Family, out var workflowConflict, includeRepository: true, previous: previous));
                if (workflowConflict is not null)
                {
                    ownershipConflict = true;
                    AddWorkflowOwnershipConflict(plan, item.RepositoryId, path, workflowConflict, required);
                }
                if (required && plan.Request.Publication && !HasCommittedReference(basis, item.Family, revision))
                    Add(plan, item.RepositoryId, "CIS-DOC-MAINT-002", path,
                        "A selected participant source or reference has no verified committed basis.",
                        "Commit the participant changes and refresh the authority projection before closing the change.");
            }
            var currency = "unassessed";
            if (unsettled)
            {
                Add(plan, context.RepositoryId, "CIS-DOC-MAINT-010", path,
                    "The workspace projection depends on an unsettled participant publication.",
                    "Finish the participant publication before relying on or refreshing the projection.", required);
            }
            else if (!complete)
            {
                Add(plan, context.RepositoryId, missing ? "CIS-DOC-MAINT-002" : "CIS-DOC-MAINT-003", path,
                    "The workspace projection does not have complete participant coverage.", "Restore required sources and reconcile their extraction findings.", required);
            }
            else if (ownershipConflict)
                currency = "review-required";
            else
            {
                string? after = null;
                if (before is null)
                {
                    var id = $"{context.RepositoryId}:reference:workspace-observed-{kind}";
                    if (required) entries.Add(new(id, path, "reference", "draft", "derived"));
                    after = NewDocument(title, id, "reference") + Marked(body.ToString()) + "\n";
                }
                else if (previousBody is not null)
                    after = before[..start] + MatchNewline(before, Marked(body.ToString())) + before[end..];
                if (after is null)
                {
                    Add(plan, context.RepositoryId, "CIS-DOC-MAINT-007", path, "The workspace projection contains an unowned or edited generated region.",
                        "Reconcile the edit before applying workspace maintenance.", required);
                    currency = "review-required";
                }
                else
                {
                    if (previousBody is not null) plan.VerifiedManagedOutputs.Add((context.RepositoryId, path));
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
                complete ? "complete" : missing || unsettled ? "unavailable" : "partial", currency,
                before is null ? "missing" : Metadata(before, "status") ?? "unassessed", group.Sum(item => item.Family.Facts.Count),
                members, semantic, sources));
        }

        if (catalogs.Read(context.CatalogPath).Catalog is { } existingCatalog)
        {
            PlanReferenceNavigation(plan, context, existingCatalog, entries);
            PlanCatalog(plan, context, existingCatalog, entries.OrderBy(entry => entry.Path, StringComparer.Ordinal).ToArray());
        }
    }

    private static bool HasProjectionContributor(string? body, string repositoryId)
        => body?.Contains($"\nSource basis for {Cell(repositoryId)}: ", StringComparison.Ordinal) == true;

    private sealed record ParticipantWorkingBasis(CisRepositoryContext? Context, string? Head, IReadOnlyDictionary<string, string>? Changes);

    private ParticipantWorkingBasis ReadParticipantWorkingBasis(CisReferenceAssessment assessment)
    {
        var context = assessment.RepositoryPath is { } path ? repositories.Resolve(path).Context : null;
        var head = context is null ? null : ResolveCommit(context, "HEAD");
        return new(context, head, head is null ? null : ReadDelta(context!, head));
    }

    private static string? ResolveContributorRevision(ParticipantWorkingBasis basis, CisReferenceFamilyAssessment family)
    {
        if (basis is not { Context: { } context, Head: { } head, Changes: { } delta }) return null;
        var paths = (family.Kind is "erd" or "data-dictionary" or "conceptual-model"
                ? family.SourcePaths : family.Facts.Select(item => item.SourcePath))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (paths.Length == 0 || paths.Sum(path => path.Length + 4) > 16_000 || paths.Any(delta.ContainsKey)
            || !PathsInRevision(context, head, paths))
            return null;
        var revision = Git(context.RepositoryPath, ["--literal-pathspecs", "log", "-1", "--format=%H", head, "--", .. paths])?.Trim();
        return revision is not null && CommitId().IsMatch(revision) ? revision : null;
    }

    private static bool HasCommittedReference(ParticipantWorkingBasis basis, CisReferenceFamilyAssessment family, string? revision)
    {
        if (revision is null || basis is not { Context: { } context, Head: { } head, Changes: { } delta }) return false;
        var artifact = Path.IsPathRooted(family.CanonicalPath) ? Relative(context, family.CanonicalPath) : family.CanonicalPath;
        return !delta.ContainsKey(artifact) && !delta.ContainsKey(Relative(context, context.CatalogPath))
            && PathsInRevision(context, head, [artifact]);
    }

    private static bool PathsInRevision(CisRepositoryContext context, string head, string[] paths)
    {
        var tracked = Git(context.RepositoryPath, ["--literal-pathspecs", "ls-tree", "-r", "--name-only", "-z", head, "--", .. paths]);
        return tracked is not null && tracked.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.Ordinal).IsSupersetOf(paths);
    }
}
