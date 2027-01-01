using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cis.Abstractions;

namespace Cis.Modules.Brd;

public sealed partial class FeatureIntakeService
{
    private static readonly string[] ScopeStages = ["review", "planning", "execution", "activation"];

    private sealed record ScopeEvidence(string? Text, string? Digest, string? Issue);
    private sealed record ScopePageCarry(string ReviewHash, IReadOnlyDictionary<string, string> Basis);
    private sealed record ScopeDecision(string Actor, DateTimeOffset RecordedAt, IReadOnlyList<string> Capabilities,
        IReadOnlyList<CisFeatureScopeObligation> Obligations, IReadOnlyDictionary<string, string?> Evidence, string Grant,
        string SourceHash, DateTimeOffset? ExpiresAt, bool Withdrawn, string? Reason);
    private sealed record FeatureScope(ScopeDecision Decision, IReadOnlyList<ScopeDecision> History,
        IReadOnlyDictionary<string, ScopePageCarry> Carries);

    public CisFeatureWizardResult SaveScope(string workspacePath, CisFeatureScopeRequest request, bool preview = false)
    {
        try
        {
            if (request is null || !ScopeText(request.Actor, 200) || request.Reason is not null && !ScopeText(request.Reason, 800))
                return WizardError("Provide the human scope reviewer and bounded review text.");
            var before = ReadWizard(workspacePath, request.Slug);
            var current = ProjectWizard(before);
            if (request.ExpectedRevision != current.Revision)
                return WizardError("The feature or its inputs changed. Refresh feature status before recording scoped readiness.");
            var prior = before.Review.Scope;
            if (prior?.History.Count >= 200) return WizardError("Preserve and inspect the retained scope history before saving another decision.");
            var now = DateTimeOffset.UtcNow;
            ScopeDecision decision;
            if (request.Withdraw)
            {
                if (prior is null || prior.Decision.Withdrawn || request.Reason is null || request.Capabilities is not null
                    || request.Obligations is not null || request.ExpiresAt is not null)
                    return WizardError("Withdraw an existing scope with a reason and no replacement scope fields.");
                decision = prior.Decision with { Actor = request.Actor.Trim(), RecordedAt = now, Withdrawn = true, Reason = request.Reason };
            }
            else
            {
                if (request.ExpiresAt <= now) return WizardError("Scoped review expiry must be in the future.");
                var (capabilities, obligations) = CheckScope(before, request);
                var grant = prior is not null && ScopeAuthorityCurrent(prior.Decision, now) ? prior.Decision.Grant : Guid.NewGuid().ToString("N");
                decision = new(request.Actor.Trim(), now, capabilities, obligations, new Dictionary<string, string?>(), grant,
                    before.Record.Plan.SourceHash, request.ExpiresAt, false, request.Reason);
            }
            var scope = new FeatureScope(decision, prior is null ? [] : [.. prior.History, prior.Decision], new Dictionary<string, ScopePageCarry>());
            var review = before.Review with { Scope = scope };
            var candidate = ReadScopeInputs(before with { Review = review, Inputs = new(before.Inputs, StringComparer.Ordinal) });
            if (!request.Withdraw)
            {
                decision = decision with { Evidence = candidate.ScopeEvidence.ToDictionary(pair => pair.Key,
                    pair => pair.Value.Issue is null ? pair.Value.Digest : null, StringComparer.Ordinal) };
                if (prior is not null && ScopeSaveIdentity(prior.Decision) == ScopeSaveIdentity(decision))
                    return current with { Status = "unchanged" };
                scope = scope with { Decision = decision };
                candidate = candidate with { Review = review with { Scope = scope } };
                scope = scope with { Carries = CompatibleScopePages(before, candidate, decision.Actor) };
            }
            else scope = scope with { Carries = prior!.Carries };
            review = review with { Scope = scope };
            candidate = candidate with { Review = review, Content = ReplaceFeatureReview(before, review) };
            if (preview) return ProjectWizard(candidate) with { Status = "preview", Revision = current.Revision };

            var lockPath = Path.Combine(before.Authority.RepositoryPath, ".cis/local/feature-intake.lock");
            if (!SafeAbsolutePath(lockPath)) return WizardError("The feature lock uses an unsafe path.");
            Directory.CreateDirectory(Path.GetDirectoryName(lockPath)!);
            using var held = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var temporary = before.RequestPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, candidate.Content, new UTF8Encoding(false));
                if (File.ReadAllText(before.RequestPath).Replace("\r\n", "\n", StringComparison.Ordinal) != before.Content
                    || before.Inputs.Any(input => FileHash(input.Key) != input.Value)
                    || candidate.Inputs.Any(input => FileHash(input.Key) != input.Value))
                    return WizardError("The feature or scope evidence changed while saving. Refresh before retrying.");
                File.Move(temporary, before.RequestPath, true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            return ProjectWizard(ReadWizard(workspacePath, request.Slug)) with { Status = "saved", Applied = true };
        }
        catch (Exception e) when (e is ArgumentException or IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        { return WizardError(e.Message); }
    }

    private static (string[] Capabilities, CisFeatureScopeObligation[] Obligations) CheckScope(WizardState state, CisFeatureScopeRequest request)
    {
        if (request.Capabilities is not { Count: > 0 and <= 100 } capabilities || capabilities.Any(value => !ScopeText(value, 160))
            || request.Obligations is not { Count: > 0 and <= 200 } obligations)
            throw new InvalidDataException("Declare enabled capabilities and their exact applicable requirement and contract identities.");
        var featureRepository = state.Workspace.Repositories.SingleOrDefault(repository => SamePath(repository.RepositoryPath, state.Record.Plan.RepositoryPath));
        if (featureRepository?.IsProductOwned != true)
            throw new InvalidDataException("The feature implementation repository must be product owned.");
        var repositories = state.Workspace.Repositories.Select(repository => repository.Id).ToHashSet(StringComparer.Ordinal);
        var pages = ReviewPages.Select(page => page.Id).ToHashSet(StringComparer.Ordinal);
        var checkedObligations = new Dictionary<string, CisFeatureScopeObligation>(StringComparer.Ordinal);
        foreach (var item in obligations)
        {
            if (item is null || !ScopeId(item.Id) || !repositories.Contains(item.OwnerRepositoryId)
                || !repositories.Contains(item.EvidenceRepositoryId ?? item.OwnerRepositoryId) || !ScopeStages.Contains(item.Stage, StringComparer.Ordinal)
                || !ScopeText(item.Reason, 800) || item.Pages is null || item.Pages.Any(page => !pages.Contains(page))
                || item.DependsOn is not { Count: <= 100 } || item.DependsOn.Any(id => !ScopeId(id))
                || item.ActivationTrigger is not null && !ScopeText(item.ActivationTrigger, 400)
                || item.Heading is not null && !ScopeText(item.Heading, 250) || item.Row is not null && !ScopeText(item.Row, 250))
                throw new InvalidDataException("Each obligation needs a stable ID, registered owner, stage, applicability reason and valid page and dependency IDs.");
            if ((item.Path is null) != (item.Heading is null && item.Row is null) || item.Path is not null && !ScopeText(item.Path, 450))
                throw new InvalidDataException($"{item.Id} needs a repository-relative Markdown path and an exact heading or table row, or neither when the obligation is unresolved.");
            if (item.PlanWork && (item.OwnerRepositoryId != featureRepository.Id || item.Path is null || item.Stage is not ("review" or "planning")))
                throw new InvalidDataException($"{item.Id} must select requirement evidence and belong to the feature repository to propose work.");
            if (item.Path is not null && ScopePath(state, item) is null)
                throw new InvalidDataException($"{item.Id} uses an unsafe or non-Markdown evidence path.");
            if (!checkedObligations.TryAdd(item.Id, item with
                { Pages = item.Pages.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
                  DependsOn = item.DependsOn.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray() }))
                throw new InvalidDataException($"The scope contains a duplicate obligation ID: {item.Id}.");
        }
        if (!checkedObligations.Values.Any(item => item.Stage == "review" && item.ActivationTrigger is null && item.Path is not null && item.Pages.Count > 0))
            throw new InvalidDataException("Select exact applicable definition evidence and the review pages that consume it.");
        if (checkedObligations.Values.Count(item => item.PlanWork && item.ActivationTrigger is null) > 80)
            throw new InvalidDataException("Scope supports at most 80 enabled native story requirements. Split the work before recording a larger scope.");
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in checkedObligations.Keys) CheckCycle(id);
        return (capabilities.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
            checkedObligations.Values.OrderBy(item => item.Id, StringComparer.Ordinal).ToArray());

        void CheckCycle(string id)
        {
            if (visited.Contains(id) || !checkedObligations.TryGetValue(id, out var item)) return;
            if (!visiting.Add(id)) throw new InvalidDataException($"The scoped dependency graph contains a cycle at {id}.");
            foreach (var child in item.DependsOn) CheckCycle(child);
            visiting.Remove(id);
            visited.Add(id);
        }
    }

    private static bool ScopeText(string value, int maximum) => SingleLine(value, maximum)
        && !value.Contains("<!--", StringComparison.Ordinal) && !value.Contains("-->", StringComparison.Ordinal);

    private static bool ScopeId(string value) => value is not null && Regex.IsMatch(value, "^[A-Za-z0-9][A-Za-z0-9._:-]{0,79}$",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static string? ScopePath(WizardState state, CisFeatureScopeObligation item)
    {
        var repo = state.Workspace.Repositories.SingleOrDefault(repository => repository.Id == (item.EvidenceRepositoryId ?? item.OwnerRepositoryId));
        return repo is not null && item.Path is not null && Path.GetExtension(item.Path).Equals(".md", StringComparison.OrdinalIgnoreCase)
            && CisPathSafety.TryResolveUnderRoot(repo.RepositoryPath, item.Path, out var path) && SafeAbsolutePath(path) ? path : null;
    }

    private static WizardState ReadScopeInputs(WizardState state)
    {
        var scope = state.Review.Scope;
        if (scope is null) return state;
        var evidence = new Dictionary<string, ScopeEvidence>(StringComparer.Ordinal);
        var contents = new Dictionary<string, string?>(StringComparer.Ordinal);
        var approvals = new Dictionary<string, ScopeNativeApproval?>(StringComparer.Ordinal);
        foreach (var item in scope.Decision.Obligations)
        {
            var path = ScopePath(state, item);
            if (path is null)
            {
                evidence[item.Id] = new(null, null, item.Path is null ? "Required evidence has not been supplied." : "The evidence repository or safe Markdown path is unavailable.");
                continue;
            }
            var content = ReadScopeFile(state, path, contents);
            if (content is null)
            {
                evidence[item.Id] = new(null, null, "The evidence file is missing or exceeds 4 MiB.");
                continue;
            }
            ScopeNativeApproval? approval = null;
            if (item.RequireActive && ScopeEvidenceStatus(content) == "Active" && !approvals.TryGetValue(path, out approval))
            {
                approval = ReadScopeNativeApproval(content, () => ScopeSolutionDesignApproval(state, item, path, contents));
                approvals.Add(path, approval);
            }
            evidence[item.Id] = ReadScopeEvidence(content, item, approval);
        }
        return state with { ScopeEvidence = evidence };
    }

    private static string? ReadScopeFile(WizardState state, string path, Dictionary<string, string?> contents)
    {
        if (contents.TryGetValue(path, out var content)) return content;
        if (File.Exists(path) && new FileInfo(path).Length <= 4_194_304)
        {
            var bytes = File.ReadAllBytes(path);
            state.Inputs[path] = Hash(bytes);
            content = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        }
        else state.Inputs[path] = FileHash(path);
        contents.Add(path, content);
        return content;
    }

    private static ScopeEvidence ReadScopeEvidence(string content, CisFeatureScopeObligation obligation, ScopeNativeApproval? approval)
    {
        var status = ScopeEvidenceStatus(content);
        if (obligation.RequireActive && status != "Active" || status is "Withdrawn" or "Revoked" or "Superseded" or "Retired" or "Stale")
            return new(null, null, $"The owner evidence is {status ?? "unclassified"} and its authority is not current.");
        if (approval is { Current: false })
            return new(null, null, "The native owner evidence has missing or invalid approval metadata or an approval digest that does not match its current content.");
        content = content.Replace("\r\n", "\n", StringComparison.Ordinal);
        var visible = BrdDocumentLayout.Visible(content);
        var start = 0;
        var end = content.Length;
        if (obligation.Heading is { } title)
        {
            var headings = Regex.Matches(visible, @"(?m)^(?<level>#{1,6})[ \t]+(?<title>[^\r\n]+)$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)).ToArray();
            var matches = headings.Where(item => item.Groups["title"].Value.Trim().TrimEnd('#').TrimEnd() == title).ToArray();
            if (matches.Length != 1) return new(null, null, "The required heading is missing or ambiguous.");
            var heading = matches[0];
            start = heading.Index;
            end = headings.FirstOrDefault(item => item.Index > start && item.Groups["level"].Length <= heading.Groups["level"].Length)?.Index ?? end;
        }
        string? text;
        if (obligation.Row is { } row)
        {
            var lines = visible[start..end].Split('\n');
            var actual = content[start..end].Split('\n');
            var matched = new List<string>();
            for (var index = 2; index < lines.Length; index++)
            {
                var cells = ScopeCells(lines[index]);
                if (cells.Length < 2 || cells[0].Trim('`', '*', '_') != row) continue;
                var separator = index - 1;
                while (separator > 0 && ScopeCells(lines[separator]).Length > 1 && !ScopeSeparator(lines[separator])) separator--;
                if (separator <= 0 || !ScopeSeparator(lines[separator]) || ScopeCells(lines[separator - 1]).Length != cells.Length) continue;
                matched.Add(actual[separator - 1].Trim() + "\n" + actual[index].Trim());
            }
            if (matched.Count != 1) return new(null, null, "The required table row is missing or ambiguous.");
            text = matched[0];
        }
        else text = content[start..end].Trim();
        if (string.IsNullOrWhiteSpace(text)) return new(null, null, "The required evidence has no substantive material.");
        if (text.Length > 64_000) return new(null, null, "The required evidence exceeds 64,000 characters. Select a narrower exact heading or table row.");
        var identity = CisFrontMatter.Read(content, "stable_id", nested: true);
        // The native approval is checked on every read. Only its kind and the selected
        // document identity belong to the semantic basis, so unrelated reapprovals can carry forward.
        var digest = approval is null ? ScopeHash(new { Text = text, Document = identity, status })
            : ScopeHash(new { Text = text, Document = identity, status, NativeApproval = approval.Kind });
        return new(text, digest, null);
    }

    private static string[] ScopeCells(string value) => !value.Contains('|') ? []
        : Regex.Split(value.Trim().Trim('|'), @"(?<!\\)\|").Select(cell => cell.Trim()).ToArray();

    private static bool ScopeSeparator(string line) => ScopeCells(line) is { Length: > 1 } cells
        && cells.All(cell => Regex.IsMatch(cell, "^:?-{3,}:?$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)));

    private static string ScopeHash(object value) => Hash(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, Json)));

    private static string ScopeSaveIdentity(ScopeDecision decision) => ScopeHash(decision with { RecordedAt = default });

    private static bool ScopeAuthorityCurrent(ScopeDecision decision, DateTimeOffset now)
        => !decision.Withdrawn && (decision.ExpiresAt is null || decision.ExpiresAt > now);

    private static IReadOnlyDictionary<string, ScopePageCarry> CompatibleScopePages(WizardState previous, WizardState candidate, string actor)
    {
        var carries = new Dictionary<string, ScopePageCarry>(StringComparer.Ordinal);
        foreach (var definition in ReviewPages)
        {
            if (previous.Review.Pages.GetValueOrDefault(definition.Id) is not { } page
                || PageBasisReason(page, previous, definition.Id) is not null) continue;
            var nextBasis = PageBasis(candidate, definition.Id);
            // First adoption selects explicit evidence for already-current answers by the same reviewer.
            // Later scope revisions retain a carry only when its semantic page basis is unchanged.
            if (previous.Review.Scope is null ? page.Actor == actor && page.Basis is not null
                : ScopeHash(PageBasis(previous, definition.Id)) == ScopeHash(nextBasis))
                carries[definition.Id] = new(ScopeHash(page), nextBasis);
        }
        return carries;
    }

    private static IReadOnlyList<CisFeatureScopeObligation> ScopeSelection(ScopeDecision decision, IReadOnlyList<string>? requirementIds)
    {
        var referenced = decision.Obligations.Where(item => item.ActivationTrigger is null)
            .SelectMany(item => item.DependsOn).ToHashSet(StringComparer.Ordinal);
        var roots = decision.Obligations.Where(item => item.ActivationTrigger is null && (requirementIds is null
            || !item.PlanWork && !referenced.Contains(item.Id) || requirementIds.Contains(item.Id, StringComparer.Ordinal)));
        return ScopeClosure(decision, roots);
    }

    private static IReadOnlyList<CisFeatureScopeObligation> ScopeClosure(ScopeDecision decision, IEnumerable<CisFeatureScopeObligation> roots)
    {
        var items = decision.Obligations.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var selected = new List<CisFeatureScopeObligation>();
        foreach (var root in roots) Visit(root);
        return selected.OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();

        void Visit(CisFeatureScopeObligation item)
        {
            if (!visited.Add(item.Id)) return;
            selected.Add(item);
            foreach (var child in item.DependsOn)
                if (items.TryGetValue(child, out var dependency)) Visit(dependency);
        }
    }

    private static bool AtScopeStage(string obligationStage, string requestedStage)
        => Array.IndexOf(ScopeStages, obligationStage) <= Array.IndexOf(ScopeStages, requestedStage);

    private static string ScopeEvidenceLabel(CisFeatureScopeObligation item) => item.Path is null ? "no owner evidence recorded"
        : (item.EvidenceRepositoryId ?? item.OwnerRepositoryId) + ":" + item.Path
            + (item.Heading is null ? "" : " # " + item.Heading) + (item.Row is null ? "" : " / row " + item.Row);

    private static IReadOnlyList<CisFeatureScopeFinding> ScopeFindings(WizardState state, string stage, IReadOnlyList<string>? requirementIds = null)
    {
        if (state.Review.Scope?.Decision is not { } decision) return [];
        var findings = new List<CisFeatureScopeFinding>();
        if (!ScopeAuthorityCurrent(decision, DateTimeOffset.UtcNow))
            findings.Add(new("scope-authority", state.Authority.Id, state.Record.Plan.RequestPath, "review",
                decision.Withdrawn ? "The scoped review was withdrawn." : "The scoped review has expired."));
        if (decision.SourceHash != state.Record.Plan.SourceHash)
            findings.Add(new("retained-feature-source", state.Authority.Id, state.Record.Plan.SourcePath, "review",
                "Review the applicability of the recorded scope against the new retained source revision."));
        if (requirementIds is not null && (requirementIds.Count == 0 || requirementIds.Any(id => !decision.Obligations.Any(item =>
            item.Id == id && item.PlanWork && item.ActivationTrigger is null))))
            findings.Add(new("work-scope", state.Authority.Id, state.Record.Plan.RequestPath, "planning", "Select current enabled requirement IDs for this story."));
        foreach (var item in ScopeSelection(decision, requirementIds).Where(item => AtScopeStage(item.Stage, stage)))
        {
            var evidence = state.ScopeEvidence.GetValueOrDefault(item.Id);
            string? issue = !state.Workspace.Repositories.Any(repository => repository.Id == item.OwnerRepositoryId)
                ? "The responsible owner is no longer registered in the workspace."
                : item.ActivationTrigger is not null ? "A selected requirement depends on this deferred capability. " + item.ActivationTrigger
                : evidence?.Issue ?? (evidence?.Digest is null || evidence.Digest != decision.Evidence.GetValueOrDefault(item.Id)
                    ? "The required evidence differs from the reviewed scope. Review the changed contract or restore the recorded evidence." : null);
            if (issue is not null) findings.Add(new(item.Id, item.OwnerRepositoryId, ScopeEvidenceLabel(item), item.Stage, issue));
            foreach (var missing in item.DependsOn.Where(child => !decision.Obligations.Any(other => other.Id == child)))
                findings.Add(new(missing, item.OwnerRepositoryId, ScopeEvidenceLabel(item), item.Stage, $"{item.Id} requires {missing}, which has no recorded owner evidence."));
        }
        return findings.Distinct().ToArray();
    }

    private static string ScopeFindingText(CisFeatureScopeFinding finding)
        => $"{finding.Id} ({finding.Owner}, {finding.Stage}, {finding.Evidence}) — {finding.Message}";

    private static IReadOnlyList<(string Id, string Text)>? ScopedStoryRequirements(WizardState state)
        => state.Review.Scope?.Decision is not { } decision ? null : decision.Obligations
            .Where(item => item.PlanWork && item.ActivationTrigger is null)
            .Select(item => (item.Id, state.ScopeEvidence.GetValueOrDefault(item.Id)?.Text ?? "Required source evidence is unavailable.")).ToArray();

    private static string? ScopedStoryContext(WizardState state, string stage, IReadOnlyList<string>? requirementIds = null)
        => state.Review.Scope?.Decision is not { } decision ? null : string.Join("\n\n", ScopeSelection(decision, requirementIds)
            .Where(item => AtScopeStage(item.Stage, stage)).Select(item =>
                $"{item.Id} · {item.OwnerRepositoryId} · {item.Reason}\n{state.ScopeEvidence.GetValueOrDefault(item.Id)?.Text ?? "Owner evidence pending."}"));

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ScopedStoryReviewAnswers(
        WizardState state, IReadOnlyList<string> requirementIds)
        => ScopedStoryAnswerPages(ScopedStoryBasisObligations(state.Review.Scope!.Decision, "execution", requirementIds))
            .ToDictionary(page => page, page => PageAnswerScope(state, page), StringComparer.Ordinal);

    private static IReadOnlyCollection<string> ScopedStoryAnswerPages(IEnumerable<CisFeatureScopeObligation> obligations)
        => ReviewAnswerClosure(obligations.SelectMany(item => item.Pages));

    private static CisFeatureScopeObligation[] ScopedStoryBasisObligations(ScopeDecision decision,
        string stage, IReadOnlyList<string>? requirementIds)
        => ScopeSelection(decision, requirementIds).Where(item => AtScopeStage(item.Stage, stage)
            || (requirementIds?.Contains(item.Id, StringComparer.Ordinal) ?? false)).ToArray();

    private static string? ScopedStoryBasis(WizardState state, string stage, IReadOnlyList<string>? requirementIds = null)
    {
        if (state.Review.Scope?.Decision is not { } decision) return null;
        var selected = ScopedStoryBasisObligations(decision, stage, requirementIds);
        return ScopeHash(new
        {
            decision.Grant,
            state.Record.Plan.SourceHash,
            state.Record.Plan.RepositoryPath,
            Subject = FeatureRequestMaterial(state),
            RequirementIds = requirementIds?.Order(StringComparer.Ordinal),
            Obligations = selected.Select(item => new { item, Evidence = state.ScopeEvidence.GetValueOrDefault(item.Id)?.Digest,
                Owner = state.Workspace.Repositories.SingleOrDefault(repository => repository.Id == item.OwnerRepositoryId) }),
            Answers = ScopedStoryAnswerPages(selected)
                .Select(page => new { page, Answers = PageAnswerScope(state, page) })
        });
    }

    private static IReadOnlyList<string> ScopedStoryFindings(WizardState state, string stage, IReadOnlyList<string>? requirementIds = null)
    {
        if (state.Review.Scope is null) return [];
        var reasons = ScopeFindings(state, stage, requirementIds).Select(ScopeFindingText).ToList();
        var final = state.Review.Pages.GetValueOrDefault("review");
        var scopedFinal = final?.ScopedStoryReviews;
        var approved = final is not null && HasAnswer(final.Answers.GetValueOrDefault("summary")) && (requirementIds is { Count: > 0 }
            ? scopedFinal is not null && requirementIds.All(id => scopedFinal.TryGetValue(id, out var basis) && basis == ScopedStoryBasis(state, "review", [id]))
            : PageBasisReason(final, state, "review") is null);
        if (!approved) reasons.Add("Record a current final feature review for these scoped requirements before authorising this work.");
        return reasons;
    }
}
