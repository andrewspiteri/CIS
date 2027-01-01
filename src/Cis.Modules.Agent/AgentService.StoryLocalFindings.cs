using System.Text.Json;
using Cis.Abstractions;

namespace Cis.Modules.Agent;

public sealed partial class AgentService
{
    private sealed record LocalStoryPriorFinding(string Reference, CisStoryReviewFinding Finding);

    private static string StoryFindingReference(CisStoryReviewFinding finding)
        => "sha256:" + Sha(JsonSerializer.Serialize(new
        {
            repository = finding.RepositoryId,
            materialBasis = finding.MaterialBasis,
            disposition = finding.Disposition,
            finding.Severity,
            finding.Category,
            finding.Location,
            finding.Observation,
            finding.Recommendation,
            basis = finding.BasisReferences?.Order(StringComparer.Ordinal).ToArray()
        }, JsonOptions));

    private static IReadOnlyList<LocalStoryPriorFinding> LocalStoryPriorFindings(CisStoryTaskWork work, CisAgentWorkView? control)
        => (work.PreviousExecution?.StructuredFindings ?? [])
            .Concat(control?.RequiredCorrectionContext?.Findings ?? [])
            .Select(finding => new LocalStoryPriorFinding(StoryFindingReference(finding), finding))
            .DistinctBy(item => item.Reference, StringComparer.Ordinal).ToArray();

    private static IReadOnlyList<CisStoryExecutionRun> RecoverLocalFindingRuns(CisStoryTaskWork work, StoryWorkBinding binding,
        IReadOnlyList<LocalStoryPriorFinding> prior)
    {
        var known = (work.PreviousExecution?.Runs ?? []).Select(run => run.RunId).ToHashSet(StringComparer.Ordinal);
        var recovered = new List<CisStoryExecutionRun>();
        foreach (var item in prior.Where(item => !known.Contains(item.Finding.RunId)).DistinctBy(item => item.Finding.RunId, StringComparer.Ordinal))
        {
            var finding = item.Finding;
            var repository = binding.Authority.RepositoryPath;
            if (string.IsNullOrWhiteSpace(finding.RunId) || !SafeRunId(finding.RunId))
                throw new InvalidDataException("A retained finding references an unsafe review run.");
            var result = StorySafePath(repository, $"{RootPath}/runs/{finding.RunId}/result.json");
            _ = StorySafePath(repository, $"{RootPath}/runs/{finding.RunId}/manifest.json");
            var diagnostics = new List<string>();
            var run = ReadRun(binding.Authority, finding.RunId, diagnostics);
            if (run is not { Manifest.Status: CisAgentRunStates.Succeeded, Manifest.Mode: "review", Result.Review: { } review }
                || run.Manifest.StoryRelationshipId != binding.RelationshipId || run.Manifest.TargetRepositoryId != finding.RepositoryId
                || !File.Exists(result) || ShaFile(result) != run.Manifest.ResultDigest || !ValidBrdReview(review, taskReview: true)
                || diagnostics.Count > 0)
                throw new InvalidDataException("Restore the original independently reviewed evidence for the retained finding before continuing.");
            recovered.Add(new(finding.RunId, finding.RepositoryId, "Review", run.Manifest.Provider, run.Manifest.Model ?? "",
                run.Manifest.Status, run.Manifest.WorkingDirectory, run.Result.Summary, run.Result.Validations)
            { CorrectionRoundId = run.Manifest.StoryCorrectionRoundId });
        }
        return recovered;
    }

    private static string LocalStoryFindingInstruction(IReadOnlyList<LocalStoryPriorFinding> prior, CisAgentWorkView? control,
        CisAgentWorkCorrectionRound? active)
    {
        if (prior.Count(item => item.Finding.Disposition == "required") > LocalOllamaReviewProvider.MaximumFindingResolutions)
            throw new InvalidDataException("This local review route is unsuitable for the number of retained required findings. Retain the findings for a review route with sufficient output capacity.");
        var direction = StoryCorrectionDirectionInstruction(active, reviewing: true, SerializeLocalStoryReviewData);
        if (control?.CorrectionContinuation is { } continuation)
        {
            var authorized = continuation.AuthorizedDirection
                ?? throw new InvalidDataException("Restore the exact retained correction disposition before local review.");
            direction += "\n<authorized-correction-direction>\n" + SerializeLocalStoryReviewData(authorized)
                + "\n</authorized-correction-direction>\n";
        }
        if (prior.Count == 0) return direction;
        return direction + """

            Reassess the prior findings against the current candidate, verification and authorized responses. Optional advice has no closure requirement.
            For each required finding you resolve, add its exact reference and concrete supporting evidence to review.findingResolutions.
            An owner's response can supply an authorized decision, but it does not waive defects or change the task. Cite how the current evidence resolves each finding.
            A ready recommendation must account for every prior required finding. Leave unresolved required findings open.
            <prior-findings>
            """ + "\n" + SerializeLocalStoryReviewData(prior) + "\n</prior-findings>\n";
    }

    private CisAgentWorkCorrectionRound? ResumeLocalStoryCorrection(StoryWorkBinding binding, WorkExecutionScope root,
        CisAgentWorkView? control, CisAgentWorkCorrectionRound? active, List<string> diagnostics)
    {
        if (active is null && control?.CorrectionContinuation is null) return null;
        var context = active?.Context ?? control!.CorrectionContinuation?.Context
            ?? throw new InvalidDataException("The retained correction lacks its exact task, finding and candidate context.");
        return StartOrResumeStoryCorrection(binding, root, active?.FindingReferences ?? control!.RequiredCorrectionFindingReferences,
            diagnostics, context.ContractDigest, context.MaterialBasis, context.Findings, context.Candidates);
    }

    private static IReadOnlyList<CisStoryReviewFinding> ResolveLocalStoryFindings(CisStoryTaskWork work, AgentBrdReview review,
        IReadOnlyList<LocalStoryPriorFinding> prior, IReadOnlyList<CisStoryReviewFinding> current, string materialBasis)
    {
        var required = prior.Where(item => item.Finding.Disposition == "required")
            .ToDictionary(item => item.Reference, item => item.Finding, StringComparer.Ordinal);
        var resolutions = review.FindingResolutions ?? [];
        if (resolutions.Count > required.Count) throw InvalidFindingResolution();
        foreach (var resolution in resolutions)
        {
            if (resolution is null || string.IsNullOrWhiteSpace(resolution.Reference)
                || !required.Remove(resolution.Reference, out var finding)
                || string.IsNullOrWhiteSpace(resolution.Evidence) || resolution.Evidence.Length > 320
                || resolution.Evidence.Any(char.IsControl) || SanitizeImplementation(resolution.Evidence) != resolution.Evidence)
                throw InvalidFindingResolution();
            if (finding.RequiresDecision && !work.ReviewResponses.Any(response =>
                    response is { ApplicabilityState: "current", RequiresDecision: true, Disposition: "required" }
                    && !string.IsNullOrWhiteSpace(response.BasisHash) && !string.IsNullOrWhiteSpace(response.Answer)
                    && !string.IsNullOrWhiteSpace(response.Actor) && DateTimeOffset.TryParse(response.SavedAt, out _)
                    && response.RunIds.Contains(finding.RunId, StringComparer.Ordinal)
                    && response.Finding == $"{finding.RepositoryId}: {finding.Severity} ({finding.Disposition}) — {finding.Observation} {finding.Recommendation}"))
                throw new InvalidDataException("A required finding still needs its current authorized decision. Record the response through story review feedback and obtain independent review of its effect.");
        }
        if (review.Recommendation == "ready" && required.Count > 0) throw InvalidFindingResolution();
        var applicableAdvice = prior.Select(item => item.Finding)
            .Where(finding => finding.Disposition == "optional" && finding.MaterialBasis == materialBasis);
        return current.Concat(required.Values).Concat(applicableAdvice).DistinctBy(StoryFindingReference, StringComparer.Ordinal).ToArray();

        static InvalidDataException InvalidFindingResolution()
            => new("Independent local review must account for each required finding with its exact retained reference and concrete evidence before application.");
    }
}
