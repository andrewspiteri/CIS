using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cis.Abstractions;

namespace Cis.Modules.Docs;

internal sealed partial class DocumentationMaintenanceService(
    ICisRepositoryContextResolver repositories,
    DocumentationCatalogReader catalogs,
    DocumentationValidationService validation,
    ICisReferenceAssessment? references = null,
    ICisWorkspaceRegistry? workspaces = null,
    ICisDocumentationChangeScopeReader? changes = null,
    ICisDocumentationGraphRefresh? graphRefresh = null,
    ICisBrdSourceEvidenceProvider? suppliedEvidence = null,
    ICisConceptualModelAssessment? conceptualModels = null) : ICisDocumentationMaintenance
{
    internal sealed record Request(string Path, bool Workspace, string Mode,
        string? BaseRevision = null, string? ChangeId = null, string? PlanHash = null, string? ResolutionsPath = null,
        IReadOnlyList<string>? RepositoryIds = null, bool Publication = false, IReadOnlyList<string>? StoryOutputs = null,
        bool ParticipantOnly = false);

    private sealed record Write(CisRepositoryContext Context, string Path, string? Before, string After)
    {
        public CisDocumentationMaintenanceFile Describe() =>
            new(Context.RepositoryId, Path, Before is null ? "create" : "update", Before is null ? null : Digest(Before), Digest(After));

        public string Absolute => SafePath(Context, Path);
    }

    private sealed class Plan(Request request)
    {
        public Request Request { get; } = request;
        public List<CisDocumentationMaintenanceDiagnostic> Diagnostics { get; } = [];
        public List<CisDocumentationMaintenanceObligation> Obligations { get; } = [];
        public List<Write> Writes { get; } = [];
        public HashSet<(string Repository, string Path)> VerifiedManagedOutputs { get; } = [];
        public HashSet<(string Repository, string Path)> MalformedResolutionPaths { get; } = [];
        public List<Action> ScopeChecks { get; } = [];
        public List<CisDocumentationLegacyDebt> LegacyDebt { get; } = [];
        public Dictionary<string, CisRepositoryContext> RepositoryContexts { get; } = new(StringComparer.Ordinal);
        public IReadOnlyList<string> WorkspaceRoots { get; set; } = [];
        public IReadOnlyDictionary<string, string> WorkspaceParticipants { get; set; } = new Dictionary<string, string>();
        public List<string> Basis { get; } = [];
        public Dictionary<string, string> SelectedGitBases { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, HashSet<string>> SelectedFamilies { get; } = new(StringComparer.Ordinal);
        public HashSet<string> UnsettledParticipants { get; } = new(StringComparer.Ordinal);
        public bool WorkspaceMembershipChanged { get; set; }
        public ResolutionFile? SubmittedResolution { get; set; }
        public bool ResolutionMatched { get; set; }
        public string? PublicationTransactionId { get; init; }
        public CisRepositoryContext? Authority { get; set; }
        public bool Invalid { get; set; }
        public bool Comprehensive => Request.BaseRevision is null && Request.ChangeId is null && Request.RepositoryIds is null;
        public bool Ready => !Invalid && Diagnostics.All(item => !item.Blocking);
        public string Scope => Request.Workspace ? "workspace" : Authority?.RepositoryId ?? "repository";
        public string Hash => Digest(JsonSerializer.Serialize(new
        {
            Version = 1, Scope, Request.BaseRevision, Request.ChangeId, Request.RepositoryIds, Request.Publication,
            Basis = Basis.Order(StringComparer.Ordinal),
            Writes = Writes.Select(item => item.Describe()),
        }));

        public CisDocumentationMaintenanceReport Report(string operation, int exitCode,
            IReadOnlyList<CisDocumentationMaintenanceFile>? applied = null) =>
            new(Request.Mode, operation, Scope, Comprehensive, Ready && exitCode == 0, exitCode,
                Invalid || Request.Mode == "check" ? null : Hash, Obligations, Diagnostics,
                Writes.Select(item => item.Describe()).ToArray(), applied ?? [])
            {
                SelectedGitBases = SelectedGitBases,
                LegacyDebt = LegacyDebt,
                VerificationStage = Request.Publication ? "committed-participants" : "effective-working-tree",
                SelectedRepositoryIds = Request.RepositoryIds ?? SelectedFamilies.Keys.Order(StringComparer.Ordinal).ToArray(),
            };
    }

    public CisDocumentationMaintenanceReport Check(string repositoryPath, string? baseRevision = null, string? changeId = null)
        => Run(new(repositoryPath, false, "check", baseRevision, changeId));

    public CisDocumentationMaintenanceReport CheckWorkspace(string workspacePath, string? changeId = null, IReadOnlyList<string>? repositoryIds = null)
        => Run(new(workspacePath, true, "check", ChangeId: changeId, RepositoryIds: repositoryIds));

    public CisDocumentationMaintenanceReport CheckScopedStoryWorkspace(string workspacePath, string? changeId,
        IReadOnlyList<string> repositoryIds, IReadOnlyList<string> requiredOutputs)
        => Run(new(workspacePath, true, "check", ChangeId: changeId, RepositoryIds: repositoryIds, StoryOutputs: requiredOutputs ?? []));

    public CisDocumentationMaintenanceReport CheckWorkspacePublication(string workspacePath, string changeId)
        => Run(new(workspacePath, true, "check", ChangeId: changeId, Publication: true));

    public CisDocumentationMaintenanceReport PrepareInitializedRepository(string repositoryPath)
    {
        var request = new Request(repositoryPath, false, "preview");
        var preview = Run(request);
        return preview.ExitCode == 0 && preview.PlanHash is not null && preview.PlannedFiles.Count > 0
            ? Run(request with { Mode = "apply", PlanHash = preview.PlanHash })
            : Check(repositoryPath);
    }

    internal CisDocumentationMaintenanceReport Run(Request request)
    {
        var plan = new Plan(request);
        try
        {
            Inspect(plan);
            if (plan.Invalid) return plan.Report("invalid-scope", 2);
            if (request.Mode == "preview") return plan.Report("planned", 0);
            if (request.Mode == "check") return plan.Report("checked", plan.Ready ? 0 : 5);
            if (!string.Equals(request.PlanHash, plan.Hash, StringComparison.Ordinal))
            {
                Add(plan, plan.Authority?.RepositoryId ?? "", "CIS-DOC-MAINT-007", "",
                    "The selected sources or proposed outputs changed after preview.", "Preview the current plan and use its hash.");
                return plan.Report("stale-plan", 5);
            }

            return Apply(plan);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException
            or ArgumentException or JsonException or InvalidOperationException)
        {
            Add(plan, plan.Authority?.RepositoryId ?? "", "CIS-DOC-MAINT-010", "",
                $"Documentation maintenance failed ({exception.GetType().Name}).", "Check repository access and documentation configuration.");
            return plan.Report("failed", 5);
        }
    }

    private void Inspect(Plan plan)
    {
        var request = plan.Request;
        var workspace = request.Workspace ? workspaces?.ResolveForMaintenance(request.Path) : null;
        if (request.Workspace && workspace?.Workspace?.AuthorityRepository is null)
        {
            Invalid(plan, "The selected workspace has no resolvable authority repository.");
            return;
        }

        var authority = repositories.Resolve(workspace?.Workspace?.AuthorityRepository?.RepositoryPath ?? request.Path);
        if (!authority.IsSuccess || authority.Context is null)
        {
            Invalid(plan, "The repository has no usable CIS documentation configuration.");
            return;
        }

        var context = plan.Authority = authority.Context;
        var interruptedAtStart = InspectAuthorityInterruption(plan, context);
        var awaitingWorkspaceRecovery = InspectWorkspaceParticipantRecovery(plan, context);
        InspectGraphPublication(plan, context);

        CisDocumentationChangeScope? change = null;
        if (request.ChangeId is { } changeId)
        {
            change = changes?.Read(context.RepositoryPath, changeId);
            if (change?.Valid != true)
            {
                Invalid(plan, $"CIS could not resolve the declared change {changeId}.");
                return;
            }
        }
        if (request.ResolutionsPath is { } submission && !ReadSubmittedResolution(plan, submission))
        {
            return;
        }

        var participants = workspace?.Workspace?.DeliveryRepositories ?? [];
        var scopedStory = request.StoryOutputs is not null;
        if (request.ParticipantOnly)
        {
            if (!request.Workspace || change is null || request.Publication || request.BaseRevision is not null
                || request.StoryOutputs is not { Count: 0 } || request.RepositoryIds is not { Count: 1 } ids
                || participants.All(member => member.Id != ids[0]))
            {
                Invalid(plan, "Select one registered owned participant for effective workspace change maintenance.");
                return;
            }
            if (!change.RepositoryBaselines.ContainsKey(ids[0]) && !change.RepositoryGraphBaselines.ContainsKey(ids[0]))
            {
                Invalid(plan, "The selected participant has no retained baseline in this change.");
                return;
            }
        }
        plan.WorkspaceRoots = workspace?.Workspace?.Repositories.Select(member => member.RepositoryPath).ToArray() ?? [];
        plan.WorkspaceParticipants = participants.ToDictionary(member => member.Id,
            member => Path.TrimEndingDirectorySeparator(Path.GetFullPath(member.RepositoryPath)), StringComparer.Ordinal);
        if (scopedStory && request.RepositoryIds is not { Count: > 0 }
            || request.RepositoryIds?.Any(id => id != context.RepositoryId && participants.All(member => member.Id != id)) == true)
        {
            Invalid(plan, "The selected scope includes an unregistered owned repository.");
            return;
        }
        if (request.Workspace && change is not null)
        {
            foreach (var id in change.RetainedRepositoryIds.Concat(change.RepositoryBaselines.Keys)
                         .Distinct(StringComparer.Ordinal).Where(id => id != context.RepositoryId
                             && participants.All(member => member.Id != id)))
            {
                var required = request.Publication || request.RepositoryIds is null || request.RepositoryIds.Contains(id, StringComparer.Ordinal);
                Add(plan, id, "CIS-DOC-MAINT-002", "", "A participant retained by the change is absent from the workspace.",
                    "Restore the participant registration or reconcile the recorded change scope.", required);
            }
        }
        var inspectAuthority = !scopedStory || request.RepositoryIds!.Contains(context.RepositoryId, StringComparer.Ordinal);
        var projectionPrefix = context.DocumentationRoot.TrimEnd('/') + "/references/workspace-observed-";
        string[]? storyProjections = inspectAuthority ? request.StoryOutputs?.Where(path => path.StartsWith(projectionPrefix, StringComparison.Ordinal)
            && path.EndsWith(".md", StringComparison.Ordinal) && path.IndexOfAny(['/', '\\'], projectionPrefix.Length) < 0).ToArray() : [];
        var inspectProjections = request.Workspace && (!scopedStory || storyProjections is { Length: > 0 });
        var assessments = new List<CisReferenceAssessment>();
        if (inspectAuthority)
            InspectRepository(plan, context, request.BaseRevision ?? change?.BaseRevision, change, assessments);
        if (plan.Invalid) return;

        var inspectedParticipants = new List<(CisRepositoryContext Context, bool Required)>();
        foreach (var member in participants.OrderBy(item => item.Id, StringComparer.Ordinal))
        {
            var selected = request.RepositoryIds is not { Count: > 0 } selectedIds || selectedIds.Contains(member.Id, StringComparer.Ordinal);
            if (scopedStory && !selected && !inspectProjections) continue;
            var participant = repositories.Resolve(member.RepositoryPath);
            if (participant.Context is not { } owned || !participant.IsSuccess || owned.RepositoryId != member.Id)
            {
                var requiredMember = plan.WorkspaceMembershipChanged || ((request.RepositoryIds is { Count: > 0 } ids && !request.Publication)
                    ? ids.Contains(member.Id, StringComparer.Ordinal)
                    : change is null || change.RetainedRepositoryIds.Contains(member.Id, StringComparer.Ordinal)
                        || change.RepositoryBaselines.ContainsKey(member.Id));
                Add(plan, member.Id, "CIS-DOC-MAINT-002", "", "The registered owned repository is unavailable.",
                    "Restore the checkout and verify its registered repository identity.", requiredMember);
                continue;
            }

            var required = selected || request.Publication || plan.WorkspaceMembershipChanged;
            InspectParticipantPublication(plan, owned, required);
            inspectedParticipants.Add((owned, required));
            if (!selected)
            {
                if (references?.Assess(owned.RepositoryPath) is { RepositoryConfigurationValid: true } assessment)
                    assessments.Add(assessment);
                continue;
            }

            var basis = change?.RepositoryBaselines.GetValueOrDefault(member.Id);
            InspectRepository(plan, owned, basis, change, assessments);
        }

        if (!interruptedAtStart) InspectAuthorityInterruption(plan, context);
        if (!awaitingWorkspaceRecovery) InspectWorkspaceParticipantRecovery(plan, context);
        foreach (var (participant, required) in inspectedParticipants)
            if (!plan.UnsettledParticipants.Contains(participant.RepositoryId)) InspectParticipantPublication(plan, participant, required);
        if (inspectProjections && !plan.Invalid)
            InspectProjections(plan, context, participants, assessments, storyProjections);
        foreach (var check in plan.ScopeChecks) check();
        InspectPlannedCatalog(plan);
        if (plan.SubmittedResolution is not null && !plan.ResolutionMatched && !plan.Invalid)
            Invalid(plan, "The submitted disposition does not identify a selected repository with an authored-impact obligation.");
    }

    private void InspectRepository(Plan plan, CisRepositoryContext context, string? revision,
        CisDocumentationChangeScope? change, List<CisReferenceAssessment> assessments)
    {
        plan.RepositoryContexts[context.RepositoryId] = context;
        var isAuthority = context == plan.Authority;
        var commit = revision is null ? null : ResolveCommit(context, revision);
        var authoredDelta = new Dictionary<string, string>(StringComparer.Ordinal);
        var delta = commit is null ? null : ReadDelta(context, commit, authoredDelta);
        var bases = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        if (revision is not null && delta is null)
        {
            if (plan.Request.Workspace && context != plan.Authority)
                Add(plan, context.RepositoryId, "CIS-DOC-MAINT-002", "", "The selected participant Git basis is unavailable.",
                    "Restore the required revision and inspect its workspace projection.");
            else
                Invalid(plan, $"The selected Git base for {context.RepositoryId} does not resolve or could not be compared.");
            return;
        }

        if (commit is not null)
        {
            bases[commit] = delta!.Keys.ToHashSet(StringComparer.Ordinal);
            plan.SelectedGitBases[context.RepositoryId] = commit;
            plan.Basis.Add($"base:{context.RepositoryId}:{commit}");
        }

        string? declaredCommit = null;
        if (isAuthority && change?.BaseRevision is { } declaredRevision && revision != declaredRevision)
        {
            declaredCommit = ResolveCommit(context, declaredRevision);
            var authoredDeclaredDelta = new Dictionary<string, string>(StringComparer.Ordinal);
            var declaredDelta = declaredCommit is null ? null : ReadDelta(context, declaredCommit, authoredDeclaredDelta);
            if (declaredDelta is null)
            {
                Invalid(plan, $"The declared change baseline for {context.RepositoryId} cannot be compared.");
                return;
            }
            plan.Basis.Add($"change-base:{context.RepositoryId}:{declaredCommit}");
            bases[declaredCommit!] = declaredDelta.Keys.ToHashSet(StringComparer.Ordinal);
            foreach (var item in declaredDelta)
                if (delta!.TryAdd(item.Key, item.Value)) authoredDelta[item.Key] = authoredDeclaredDelta[item.Key];
        }

        var graphBasis = revision is null ? change?.RepositoryGraphBaselines.GetValueOrDefault(context.RepositoryId) : null;
        GraphAuthoredInputs? graphInputs = null;
        if (graphBasis is not null)
        {
            var nested = plan.WorkspaceRoots.Where(path => CisPathSafety.IsUnderRoot(context.RepositoryPath, path)).ToArray();
            var current = CisExecutionIdentity.CaptureInputs(context, includeDossiers: true, excludedRepositoryRoots: nested)
                .ToDictionary(item => item.Path, item => item.Digest, StringComparer.Ordinal);
            var retained = graphBasis.Inputs.ToDictionary(item => item.Path, StringComparer.Ordinal);
            graphInputs = new(retained, current.Keys.ToHashSet(StringComparer.Ordinal));
            delta = ReadGraphDelta(retained, current);
            authoredDelta = delta;
            plan.Basis.Add($"graph-base:{context.RepositoryId}:{graphBasis.BuildId}");
        }

        var declared = change?.RepositoryDeclaredPaths.GetValueOrDefault(context.RepositoryId)
            ?? (isAuthority ? change?.DeclaredPaths : null) ?? [];

        if (references?.Assess(context.RepositoryPath) is not { RepositoryConfigurationValid: true } assessment)
        {
            Add(plan, context.RepositoryId, "CIS-DOC-MAINT-003", "", "No reference assessment is available.",
                "Load the built-in reference providers and check the repository configuration.");
            return;
        }

        var conceptual = conceptualModels?.AssessConceptualModel(context.RepositoryPath);
        var families = conceptual?.Family is { } designModel ? assessment.Families.Append(designModel).ToArray() : assessment.Families;
        assessments.Add(assessment with { Families = families });
        var scopedPaths = delta?.Keys.Concat(declared).ToHashSet(StringComparer.Ordinal);
        if (context == plan.Authority && scopedPaths?.Contains(".cis/workspace.yml") == true)
            plan.WorkspaceMembershipChanged = true;
        var comparison = commit is null ? null : references.CompareScope(context.RepositoryPath, commit, declared);
        var affected = comparison?.Families;
        var physicalSchemaChanged = comparison?.PhysicalSchemaChanged == true;
        var physicalSchemaUnchanged = comparison?.PhysicalSchemaChanged == false;
        if (comparison is not null && declaredCommit is not null)
        {
            var declaredComparison = references.CompareScope(context.RepositoryPath, declaredCommit, declared);
            affected = declaredComparison is null ? null : comparison.Families.Concat(declaredComparison.Families).ToHashSet(StringComparer.Ordinal);
            physicalSchemaChanged |= declaredComparison?.PhysicalSchemaChanged == true;
            physicalSchemaUnchanged &= declaredComparison?.PhysicalSchemaChanged == false;
        }
        var documentationPrefix = context.DocumentationRoot.TrimEnd('/') + "/";
        var physicalSchemaOutsideScope = physicalSchemaUnchanged && scopedPaths is not null
            && !families.Any(family => family.Kind is "erd" or "data-dictionary"
                && IsLinkPathSelected(ReferencePath(family), scopedPaths));
        var catalogPath = Relative(context, context.CatalogPath);
        var structural = validation.Validate(context.RepositoryPath, strict: true);
        foreach (var message in structural.Errors.Concat(structural.Warnings).Distinct(StringComparer.Ordinal))
        {
            var published = message.Replace(context.RepositoryPath, ".", CisPathSafety.PlatformComparison);
            var blocking = scopedPaths is null || !published.StartsWith("Markdown document is not cataloged: ", StringComparison.Ordinal)
                || scopedPaths.Any(path => published.EndsWith(": " + path, StringComparison.Ordinal));
            Add(plan, context.RepositoryId, "CIS-DOC-MAINT-008", catalogPath, published,
                "Reconcile the Markdown inventory and catalog.", blocking);
        }

        var catalog = catalogs.Read(context.CatalogPath).Catalog;
        var newEntries = new List<DocumentationCatalogEntry>();
        var selectedKinds = new HashSet<string>(StringComparer.Ordinal);
        plan.SelectedFamilies[context.RepositoryId] = selectedKinds;
        foreach (var family in families)
        {
            var relative = ReferencePath(family);
            var selected = scopedPaths is null || scopedPaths.Contains(relative)
                || affected?.Contains(family.Kind) == true
                || physicalSchemaChanged && family.Kind is "erd" or "data-dictionary"
                || family.Kind == "conceptual-model" && family.SourcePaths.Any(scopedPaths.Contains)
                || affected is null && (family.SourcePaths.Any(scopedPaths.Contains)
                    || FamilyMayBeAffected(family.Kind, scopedPaths, documentationPrefix));
            if (selected) selectedKinds.Add(family.Kind);
            InspectFamily(plan, context, family, relative, selected, physicalSchemaOutsideScope, newEntries);
        }

        foreach (var finding in assessment.Findings.Concat(conceptual?.Findings ?? []))
        {
            var blocking = finding.Severity == "error" &&
                (scopedPaths is null || selectedKinds.Contains(finding.Kind)
                    || finding.Kind == "schema" && (selectedKinds.Contains("erd")
                        || !physicalSchemaOutsideScope && selectedKinds.Contains("data-dictionary"))
                    || finding.Evidence.Any(path => IsLinkPathSelected(path, scopedPaths)));
            Add(plan, context.RepositoryId, finding.Code, string.Join(", ", finding.Evidence),
                finding.Message, finding.Remediation, blocking);
        }

        InspectSuppliedEvidence(plan, context, scopedPaths);
        if (catalog is not null)
        {
            RegisterDiscoveredDocuments(plan, context, catalog, scopedPaths, newEntries);
            PlanReferenceNavigation(plan, context, catalog, newEntries);
            PlanCatalog(plan, context, catalog, newEntries.OrderBy(entry => entry.Path, StringComparer.Ordinal).ToArray());
            CheckLinks(plan, context, catalog, scopedPaths);
        }

        if (delta is not null)
        {
            plan.Basis.AddRange(delta.Select(pair => $"delta:{context.RepositoryId}:{pair.Key}:{pair.Value}"));
            if (declared.Count > 0) plan.ScopeChecks.Add(() => CheckDeclaredScope(plan, context, change!, declared, bases, delta, catalog, graphInputs));
            var comparisonBase = commit ?? graphBasis!.BuildId;
            if (!plan.Invalid)
                InspectAuthoredResolutions(plan, context, change, comparisonBase, declaredCommit ?? comparisonBase, authoredDelta, catalog, graphInputs);
        }
        else if (change is null && ResolveCommit(context, "HEAD") is { } head)
        {
            if (ReadDelta(context, head, authoredDelta) is { } workingDelta)
                InspectComprehensiveAuthoredResolutions(plan, context, head, workingDelta, authoredDelta, catalog);
            else
                Add(plan, context.RepositoryId, "CIS-DOC-MAINT-002", "", "The working-tree delta could not be inspected.",
                    "Restore access to the repository and retry documentation verification.");
        }
        else if (change is not null && (isAuthority || change.RetainedRepositoryIds.Contains(context.RepositoryId, StringComparer.Ordinal)))
        {
            Add(plan, context.RepositoryId, "CIS-DOC-MAINT-002", "", "The recorded change has no retained Git or graph basis for assessing authored impact.",
                "Record a comparable implementation basis before completing the change.");
        }
        else if (HasUnavailableGitHead(context))
        {
            Add(plan, context.RepositoryId, "CIS-DOC-MAINT-002", "", "The Git working-tree basis for authored impact is unavailable.",
                "Restore access to the repository and retry documentation verification.");
        }
        InspectLegacyDebt(plan, context);

        string ReferencePath(CisReferenceFamilyAssessment family) => Path.IsPathRooted(family.CanonicalPath)
            ? Relative(context, family.CanonicalPath) : family.CanonicalPath;
    }

    private void InspectSuppliedEvidence(Plan plan, CisRepositoryContext context, HashSet<string>? scopedPaths)
    {
        foreach (var source in (suppliedEvidence?.Discover(context) ?? []).OrderBy(item => item.Id, StringComparer.Ordinal))
        {
            if (source.Assessment.Equals("Rejected", StringComparison.OrdinalIgnoreCase)) continue;
            var required = source.Assessment.Equals("Adopted", StringComparison.OrdinalIgnoreCase);
            var selected = scopedPaths is null || scopedPaths.Contains(source.SourcePath)
                || scopedPaths.Contains(context.DocumentationRoot.TrimEnd('/') + "/references/source-evidence.md");
            var available = source.DetectedDigest is not null;
            var current = available && source.RegisteredDigest == source.DetectedDigest;
            var obligation = "supplied-source:" + source.Id;
            plan.Basis.Add($"{context.RepositoryId}:{obligation}:{source.RegisteredDigest}:{source.DetectedDigest}");
            plan.Obligations.Add(new(context.RepositoryId, obligation, source.SourcePath, required ? "required" : "optional",
                available ? "complete" : "unavailable", current ? "current" : "review-required", source.Assessment, 0,
                [source.SourcePath], source.RegisteredDigest, source.DetectedDigest ?? ""));
            if (!current)
                Add(plan, context.RepositoryId, available ? "CIS-DOC-MAINT-006" : "CIS-DOC-MAINT-002", source.SourcePath,
                    available ? "Registered design evidence changed after assessment." : "Registered design evidence is unavailable.",
                    "Inspect the source evidence and reconcile the relevant design interpretation under the existing authority.", required && selected);
        }
    }

    private static void InspectFamily(Plan plan, CisRepositoryContext context, CisReferenceFamilyAssessment family,
        string path, bool selected, bool physicalSchemaOutsideScope, List<DocumentationCatalogEntry> entries)
    {
        var before = Read(context, path);
        var lifecycle = before is null ? "missing" : Metadata(before, "status") ?? "unassessed";
        var currency = "unassessed";
        var required = selected && (family.Applicability is "required" or "undetermined"
            || family.Kind == "package-catalogue" && HasManagedRegion(before));
        plan.Basis.Add($"{context.RepositoryId}:{family.Kind}:{family.SourceDigest}:{family.SemanticDigest}:{(before is null ? "missing" : Digest(before))}");
        if (family.Applicability == "undetermined")
        {
            Add(plan, context.RepositoryId, "CIS-DOC-MAINT-001", path, "Reference applicability could not be established.",
                "Resolve the family source scope or ownership.", required);
        }
        else if (family.Applicability == "required" || family.Applicability == "optional" && family.Facts.Count > 0
                 || HasManagedRegion(before))
        {
            if (family.Coverage != "complete" && family.Applicability != "not-applicable")
            {
                // Logical records and physical schema share one reference. Keep incomplete physical
                // coverage visible without treating it as a new requirement for a proven record-only delta.
                var schemaCoverageOutsideScope = physicalSchemaOutsideScope && family.Kind == "data-dictionary"
                    && family.Coverage is "unsupported" or "partial";
                Add(plan, context.RepositoryId, CoverageCode(family.Coverage), path,
                    $"{family.Kind} coverage is {family.Coverage}.", "Resolve the source binding or extraction findings.", required && !schemaCoverageOutsideScope);
            }
            else if (family.Facts.Count == 0 && family.Applicability == "required")
            {
                Add(plan, context.RepositoryId, "CIS-DOC-MAINT-004", path, "Required reference has no meaningful observed facts.",
                    "Confirm the relevant source coverage and applicable implementation.", required);
            }
            else if (selected || HasManagedRegion(before))
            {
                currency = InspectFamilyOutput(plan, context, family, path, before, selected, required, entries);
            }
        }

        plan.Obligations.Add(new(context.RepositoryId, family.Kind, path, family.Applicability, family.Coverage,
            currency, lifecycle, family.Facts.Count, family.SourcePaths, family.SemanticDigest, family.SourceDigest)
        {
            ExaminedSources = family.ExaminedSources,
            ReusedSources = family.ReusedSources,
        });
    }

    private static string CoverageCode(string coverage) => coverage switch
    {
        "unavailable" => "CIS-DOC-MAINT-002",
        "failed" => "CIS-DOC-MAINT-010",
        _ => "CIS-DOC-MAINT-003",
    };

    private static bool FamilyMayBeAffected(string kind, IEnumerable<string> paths, string docsPrefix)
        => paths.Any(path => path.StartsWith(".cis/", StringComparison.Ordinal) && !path.StartsWith(".cis/local/", StringComparison.Ordinal)
            || (kind is "erd" or "data-dictionary" && Path.GetExtension(path) is ".sql")
            || (kind is "package-catalogue" or "module-ownership-map" && Path.GetExtension(path) is ".csproj")
            || (!path.StartsWith(docsPrefix, StringComparison.Ordinal) && kind is "erd" or "data-dictionary"
                && Path.GetExtension(path).ToLowerInvariant() is ".cs" or ".prisma"
                    or ".ts" or ".tsx" or ".js" or ".jsx" or ".mjs" or ".cjs"));

    private static void Invalid(Plan plan, string message)
    {
        plan.Invalid = true;
        Add(plan, plan.Authority?.RepositoryId ?? "", "CIS-DOC-MAINT-001", "", message,
            "Select a configured repository or workspace and a valid change basis.");
    }

    private static void Add(Plan plan, string repo, string code, string path, string message, string action, bool blocking = true)
        => plan.Diagnostics.Add(new(code, repo, path, message, action, blocking));

    private static string SafePath(CisRepositoryContext context, string path)
    {
        if (!CisPathSafety.TryResolveUnderRoot(context.RepositoryPath, path, out var absolute)
            || CisPathSafety.ContainsReparsePoint(context.RepositoryPath, absolute))
            throw new InvalidDataException("A documentation path is unsafe.");
        return absolute;
    }

    private static string Relative(CisRepositoryContext context, string path)
        => Path.GetRelativePath(context.RepositoryPath, path).Replace('\\', '/');

    private static string? Read(CisRepositoryContext context, string path)
    {
        var absolute = SafePath(context, path);
        return File.Exists(absolute) ? File.ReadAllText(absolute) : null;
    }

    private static string? Metadata(string document, string key, bool nested = false)
        => CisFrontMatter.Read(document, key, nested)?.Trim('"', '\'');

    private static string Digest(string value)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
