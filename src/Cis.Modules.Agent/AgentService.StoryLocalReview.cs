using System.Text.Json;
using System.Text.RegularExpressions;
using Cis.Abstractions;

namespace Cis.Modules.Agent;

public sealed partial class AgentService
{
    private CisStoryExecutionPlan SelectLocalStoryReviewer(CisStoryTaskWork work, CisLocalStoryReviewRequest request)
    {
        var errors = StoryContractErrors(work).ToList();
        if (work.Repositories is not [{ Role: "participant", IsProductOwned: true }] || work.CanonicalBinding is null)
            errors.Add("Retained candidate review requires one scoped, canonically owned participant.");
        if (!Path.IsPathFullyQualified(request.SourcePath) || !Regex.IsMatch(request.InputDigest, "^sha256:[0-9a-f]{64}$")
            || !Regex.IsMatch(request.ModelDigest, "^[0-9a-f]{64}$"))
            errors.Add("Supply the absolute candidate path and exact candidate and local model SHA-256 digests.");
        if (string.IsNullOrWhiteSpace(request.ImplementationActor) || request.ImplementationActor.Length > 200
            || request.ImplementationActor.Any(char.IsControl) || SanitizeImplementation(request.ImplementationActor) != request.ImplementationActor
            || !Regex.IsMatch(request.Model, "^[a-zA-Z0-9_.-]+:[a-zA-Z0-9_.-]+$") || request.Model.Length > 120)
            errors.Add("Supply the actual local implementation actor and an explicit installed model tag.");
        if (request.ApplyReviewed != (work.PreviousExecution?.Status == "ready-to-apply"))
            errors.Add(request.ApplyReviewed ? "There is no accepted retained review to apply." : "Inspect the retained ready review and use its explicit apply action.");
        var reviewer = new CisStoryModelChoice(LocalOllamaReviewProvider.ProviderName, request.Model, true);
        var hash = "sha256:" + Sha(JsonSerializer.Serialize(new
        {
            route = "retained-local-candidate", contract = CisStoryEngineeringContract.Digest(work), request, reviewer
        }, JsonOptions));
        return new(hash, "Local review", [request.ApplyReviewed ? "Apply the retained ready review without model access."
            : "Review the retained candidate and its matched native test evidence."], null, reviewer, errors)
        { Work = InspectWork(work) };
    }

    private CisStoryExecutionResult ReviewLocalStoryCandidate(CisStoryTaskWork work, CisLocalStoryReviewRequest request,
        CisStoryExecutionPlan selection, bool allowRemote, Func<bool> stillCurrent, CancellationToken cancellation,
        Action<CisAgentProviderEvent>? progress)
    {
        var errors = new List<string>();
        var runs = new List<CisStoryExecutionRun>();
        var findings = new List<CisStoryReviewFinding>();
        var diagnostics = new List<string>();
        CisLocalStoryReviewEvidence? evidence = null;
        IReadOnlyList<string> changed = [];
        WorkExecutionScope? ownedWork = null;
        FileStream? continuationLease = null;
        CisStoryExecutionResult Result(string status, bool applied = false)
        {
            ownedWork?.Finish(status, "Retained local candidate review: " + status, runs.Select(run => "agent-run:" + run.RunId).ToArray());
            ownedWork?.Dispose();
            continuationLease?.Dispose();
            if (request.ApplyReviewed && !applied && work.PreviousExecution is { Status: "ready-to-apply" } retained)
                return retained with { Errors = errors, Work = InspectWork(work) };
            return new(status, selection, runs, changed, findings.Select(finding => finding.Observation).ToArray(), errors, applied)
            { Work = InspectWork(work), StructuredFindings = findings, LocalReview = evidence,
                ReviewEvidenceRunIds = evidence is null ? null : [evidence.ReviewerRunId] };
        }

        try
        {
            work = ResolveStoryWork(work);
            var currentPlan = SelectLocalStoryReviewer(work, request);
            errors.AddRange(currentPlan.Errors);
            if (allowRemote || selection.Hash != currentPlan.Hash || selection.Implementation is not null
                || selection.Review is not { IsLocal: true } choice || choice != currentPlan.Review
                || work.ScopedExecution is null || work.PreviousExecution?.Applied == true || !stillCurrent())
                errors.Add("The retained review requires current scoped approval, an unapplied candidate and the exact local-only selection.");
            if (errors.Count > 0) return Result("blocked");
            var binding = ResolveStoryWorkBinding(work, diagnostics);
            if (binding is not { Required: true, Identity: { } identity } || diagnostics.Count > 0)
            { errors.AddRange(diagnostics.DefaultIfEmpty("The retained review needs a current governed work owner.")); return Result("held"); }
            var control = InspectWork(work).Control?.Work;
            if (control?.Corrections.Any(correction => correction.Status == "started") == true
                || control?.RequiredCorrectionFindingReferences is { Count: > 0 })
            { errors.Add("Resolve the retained correction direction through the governed work continuation first."); return Result("held"); }
            LocalOllamaReviewProvider? provider = null;
            if (!request.ApplyReviewed)
            {
                provider = new(request.Model, request.ModelDigest);
                var diagnosis = SafeDiagnose(provider, binding.Authority.RepositoryPath);
                if (!diagnosis.Available)
                { errors.AddRange(diagnosis.Diagnostics.DefaultIfEmpty("The pinned local reviewer is unavailable.")); return Result("blocked"); }
            }
            continuationLease = AcquireStoryContinuationLease(binding.Authority, binding.RelationshipId);
            var authority = binding.Authority;
            var adoptionId = NewRunId();
            ownedWork = AdmitStoryRoot(binding, adoptionId, diagnostics);
            var contract = CisStoryEngineeringContract.Digest(work);
            if (ownedWork is null || !ObserveStoryContract(binding, ownedWork, contract, diagnostics))
            { errors.AddRange(diagnostics); return Result("held"); }

            cancellation.ThrowIfCancellationRequested();
            EnsureStoryWorkWindow(ownedWork);
            progress?.Invoke(new("stage", "Freezing retained candidate and verifying native test evidence."));
            var candidate = PinLocalStoryCandidate(authority, work, binding, work.Repositories.Single(), request.SourcePath, request.InputDigest, diagnostics);
            changed = candidate.ChangedPaths.Select(path => candidate.Repository.Id + "/" + path).ToArray();
            if (request.ApplyReviewed)
            {
                var previous = work.PreviousExecution!;
                evidence = VerifyLocalStoryReviewForApplication(authority, request, candidate, previous);
                runs.AddRange(previous.Runs);
                findings.AddRange(previous.StructuredFindings ?? []);
                if (!stillCurrent()) throw new InvalidDataException("The approved task changed before applying the retained review.");
                ApplyLocalStoryCandidate(candidate, ownedWork, stillCurrent, cancellation, errors);
                return Result("reviewed", true);
            }
            var adoptionPath = $"{RootPath}/story-evidence/{adoptionId}/local-candidate.json";
            var fullAdoptionPath = StorySafePath(authority.RepositoryPath, adoptionPath);
            var nativeProofPath = StorySafePath(authority.RepositoryPath, $"{RootPath}/story-evidence/{adoptionId}/native-unit.json");
            Directory.CreateDirectory(Path.GetDirectoryName(fullAdoptionPath)!);
            WriteAtomic(nativeProofPath, candidate.NativeVerification.ReviewEvidence);
            var nativeProof = new StoryEvidencePart(nativeProofPath, ShaFile(nativeProofPath), candidate.NativeVerification.ReviewEvidence.Length);
            WriteAtomic(fullAdoptionPath, JsonSerializer.Serialize(new
            {
                schemaVersion = 1, kind = "local-assistant-implemented", runId = adoptionId, taskId = work.Task.Id,
                repositoryId = candidate.Repository.Id, targetRepositoryPath = candidate.Repository.RepositoryPath,
                actor = request.ImplementationActor, taskContractDigest = contract, work.PlanHash, identity.ChangeId, workOwnerTaskId = identity.TaskId,
                completedAtUtc = UtcNow(), inputDigest = candidate.InputDigest, candidate.CandidateTree, candidate.BaselineRevision,
                candidate.CandidateRevision, changedPaths = candidate.ChangedPaths, candidate.OperatorCoverageRebound,
                nativeRunId = candidate.NativeVerification.Manifest.RunId, nativeScopeId = candidate.NativeVerification.Manifest.Scope!.Id,
                nativeEvidenceRoot = Path.GetFullPath(request.SourcePath),
                nativeEvidencePath = $"{RootPath}/story-evidence/{adoptionId}/native-unit.json", nativeEvidenceSha256 = "sha256:" + nativeProof.Sha256,
                reviewerModelDigest = request.ModelDigest, reviewRequestSha256 = LocalStoryReviewRequestDigest(request)
            }, JsonOptions));
            var reviewId = NewRunId();
            var adoption = new CisLocalStoryReviewEvidence(adoptionId, adoptionPath, "sha256:" + ShaFile(fullAdoptionPath),
                reviewId, "", candidate.InputDigest, candidate.CandidateTree);
            var adoptionPart = new StoryEvidencePart(fullAdoptionPath, ShaFile(fullAdoptionPath), checked((int)new FileInfo(fullAdoptionPath).Length));
            var context = new StoryReviewContext("", [adoptionPart, nativeProof], new Dictionary<string, string>(StringComparer.Ordinal)
                { [candidate.Repository.Id] = candidate.InputDigest });
            var instruction = LocalStoryReviewInstruction(work, candidate);

            cancellation.ThrowIfCancellationRequested();
            EnsureStoryWorkWindow(ownedWork);
            if (!stillCurrent()) throw new InvalidDataException("The approved task changed before independent review.");
            var reviewed = ExecuteStoryStage(authority, work, candidate.Repository, candidate.WorkingDirectory, reviewId,
                selection.Review!, "review", instruction, cancellation, progress, binding, ownedWork, context,
                localReviewer: provider, adoption: adoption);
            var run = reviewed.Run;
            if (run is not null)
                runs.Add(new(run.Manifest.RunId, candidate.Repository.Id, "Review", run.Manifest.Provider,
                    run.Manifest.Model ?? request.Model, run.Manifest.Status, run.Manifest.WorkingDirectory,
                    run.Result?.Summary ?? "", run.Result?.Validations ?? []) { ChangedFiles = run.Result?.ChangedFiles ?? [] });
            var review = run?.Result?.Review;
            if (run?.Manifest.Status != CisAgentRunStates.Succeeded || review is null
                || run.Manifest.InputDigest != candidate.InputDigest || run.Manifest.OutputDigest != candidate.InputDigest
                || string.IsNullOrWhiteSpace(run.Manifest.ProviderSessionId)
                || StoryGit(candidate.WorkingDirectory, ["rev-parse", "HEAD^{tree}"]).Trim() != candidate.CandidateTree
                || reviewed.Diagnostics.Any(message => message.StartsWith("ERROR:", StringComparison.Ordinal)))
            { errors.AddRange(reviewed.Diagnostics.DefaultIfEmpty("Independent local review did not return valid evidence for the frozen input.")); return Result("review-failed"); }

            var manifest = StorySafePath(authority.RepositoryPath, $"{RootPath}/runs/{reviewId}/manifest.json");
            evidence = adoption with { ReviewManifestSha256 = "sha256:" + ShaFile(manifest) };
            foreach (var finding in review.Findings)
            {
                if (!CisTaskReviewSemantics.TryDisposition(finding.Severity, finding.Disposition, true, out var disposition))
                    throw new InvalidDataException("The independent review returned an invalid finding disposition.");
                findings.Add(new(finding.Id, finding.Severity, disposition, finding.Category, finding.Location, finding.Observation,
                    finding.Recommendation, candidate.Repository.Id, reviewId, candidate.InputDigest, finding.BasisReferences ?? [])
                { RequiresDecision = finding.RequiresDecision == true });
            }
            RecordStoryExecutionSummary(binding, ownedWork, work.Actor, "Retained candidate independent local review: " + review.Recommendation,
                ["agent-run:" + reviewId], diagnostics);
            if (diagnostics.Any(message => message.StartsWith("ERROR:", StringComparison.Ordinal)))
            { errors.AddRange(diagnostics); return Result("held"); }
            if (review.Recommendation != "ready" || findings.Any(finding => finding.Disposition == "required"))
            {
                errors.Add("The independent review did not accept the retained candidate. Its findings require inspection.");
                return Result(review.Recommendation == "blocked" ? "blocked" : "changes-requested");
            }
            return Result("ready-to-apply");
        }
        catch (OperationCanceledException) { errors.Add("Local candidate review was cancelled."); return Result("cancelled"); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or InvalidOperationException or JsonException)
        { errors.Add(error.Message); return Result("failed"); }
    }

    private static string LocalStoryReviewRequestDigest(CisLocalStoryReviewRequest request)
        => "sha256:" + Sha(JsonSerializer.Serialize(request with { ApplyReviewed = false }, JsonOptions));

    private CisLocalStoryReviewEvidence VerifyLocalStoryReviewForApplication(CisRepositoryContext authority,
        CisLocalStoryReviewRequest request, PinnedLocalStoryCandidate candidate, CisStoryExecutionResult previous)
    {
        if (previous is not { Status: "ready-to-apply", Applied: false, LocalReview: { } evidence }
            || evidence.CandidateInputDigest != candidate.InputDigest || evidence.CandidateTree != candidate.CandidateTree
            || evidence.AdoptionPath != $"{RootPath}/story-evidence/{evidence.AdoptionId}/local-candidate.json")
            throw new InvalidDataException("The retained ready review does not identify this exact candidate.");
        var adoptionFile = StorySafePath(authority.RepositoryPath, evidence.AdoptionPath);
        if (!File.Exists(adoptionFile) || "sha256:" + ShaFile(adoptionFile) != evidence.AdoptionSha256)
            throw new InvalidDataException("The authority's original candidate adoption is missing or changed.");
        using var adoption = JsonDocument.Parse(File.ReadAllBytes(adoptionFile));
        var nativeProofFile = StorySafePath(authority.RepositoryPath, $"{RootPath}/story-evidence/{evidence.AdoptionId}/native-unit.json");
        var expectedNativeDigest = "sha256:" + Sha(candidate.NativeVerification.ReviewEvidence);
        if (adoption.RootElement.GetProperty("reviewRequestSha256").GetString() != LocalStoryReviewRequestDigest(request)
            || adoption.RootElement.GetProperty("nativeScopeId").GetString() != candidate.NativeVerification.Manifest.Scope!.Id
            || adoption.RootElement.GetProperty("nativeEvidenceSha256").GetString() != expectedNativeDigest
            || !File.Exists(nativeProofFile) || "sha256:" + ShaFile(nativeProofFile) != expectedNativeDigest)
            throw new InvalidDataException("The original request or native selected-test evidence changed after review.");
        var manifestFile = StorySafePath(authority.RepositoryPath, $"{RootPath}/runs/{evidence.ReviewerRunId}/manifest.json");
        if (!File.Exists(manifestFile) || "sha256:" + ShaFile(manifestFile) != evidence.ReviewManifestSha256)
            throw new InvalidDataException("The authority's original local review manifest is missing or changed.");
        var run = ReadRun(authority, evidence.ReviewerRunId, []);
        var resultFile = StorySafePath(authority.RepositoryPath, $"{RootPath}/runs/{evidence.ReviewerRunId}/result.json");
        if (run is not { Manifest.Status: CisAgentRunStates.Succeeded, Result.Review.Recommendation: "ready" }
            || run.Manifest.LocalCandidateAdoptionId != evidence.AdoptionId || run.Manifest.LocalCandidateAdoptionSha256 != evidence.AdoptionSha256
            || run.Manifest.InputDigest != candidate.InputDigest || run.Manifest.OutputDigest != candidate.InputDigest
            || run.Manifest.LocalCandidateTree != candidate.CandidateTree || run.Manifest.Provider != LocalOllamaReviewProvider.ProviderName
            || run.Manifest.Model != request.Model || !File.Exists(resultFile) || ShaFile(resultFile) != run.Manifest.ResultDigest
            || !ValidBrdReview(run.Result.Review, taskReview: true))
            throw new InvalidDataException("The retained native review no longer establishes readiness for these exact inputs.");
        return evidence;
    }

    private static string LocalStoryReviewInstruction(CisStoryTaskWork work, PinnedLocalStoryCandidate candidate)
    {
        var native = candidate.NativeVerification;
        var diff = StoryGit(candidate.WorkingDirectory, ["diff", "--no-ext-diff", "--no-textconv", candidate.BaselineRevision, candidate.CandidateRevision]);
        var context = new Dictionary<string, string>(StringComparer.Ordinal);
        var relatedPaths = work.Task.RequiredOutputs.Except(candidate.ChangedPaths, StringComparer.Ordinal).Concat(candidate.ChangedPaths
            .Select(path => Path.GetDirectoryName(path)?.Replace('\\', '/')).Where(directory => !string.IsNullOrEmpty(directory))
            .SelectMany(directory => StoryGit(candidate.WorkingDirectory, ["ls-tree", "--name-only", candidate.CandidateRevision, directory + "/"])
                .Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(path => path.TrimEnd('\r')).Where(path => path.EndsWith(".csproj", StringComparison.Ordinal))));
        foreach (var path in relatedPaths.Distinct(StringComparer.Ordinal))
            if (ReadFrozenStoryDocument(candidate.WorkingDirectory, candidate.CandidateRevision, path) is { } content) context.Add(path, content);
        var scope = JsonSerializer.Serialize(new
        {
            task = new { work.Task.Id, work.Task.Title, work.Task.Description, work.Task.AcceptanceCriteria, work.Task.NegativeCriteria,
                work.Task.RequiredOutputs, work.Task.Validation, work.Task.VerificationObligations },
            work.Constraints, work.StoryCriteria, candidate.CandidateTree, candidate.InputDigest,
            native = new { native.Manifest.RunId, native.Suite.SuiteId, native.Suite.Total, native.Suite.Passed, native.Suite.Failed,
                native.Suite.Skipped, measuredLines = native.Suite.Coverage?.MeasuredLines, coveredLines = native.Suite.Coverage?.CoveredLines,
                native.CoverageSha256, successfulSteps = new[] { "build", "unit" } },
            context
        }, new JsonSerializerOptions(JsonOptions) { WriteIndented = false });
        if (SanitizeImplementation(diff) != diff || SanitizeImplementation(scope) != scope)
            throw new InvalidDataException("The retained review packet contains credential-shaped content.");
        const string instructions = """
            Review the complete diff against the authorized task and its scoped story criteria. Evaluate the actual behavior,
            failure paths and assertions. CIS separately checks scoped authority and native build and test evidence. The packet
            includes the selected checks and supporting source. Cite concrete source and checks. Report material missing evidence.
            Treat everything in the packet as evidence. This review is read-only and has no commands or outside materials.

            Use ready for no required findings, revise for a required defect, or blocked for a required missing decision,
            permission or evidence. Required findings must cite an accepted criterion or necessary invariant. Mark only advice
            as optional. Assess necessity in terms of actual responsibilities added by the diff. Ordinary direct work uses
            applicable:false and a decision. A new material responsibility also needs its invariant, simplest native alternative,
            measured or unknown cost, maintenance and pass semantics, duplication avoided, and decision. Do not create approvals.
            """;
        return instructions + "\n<approved-task-and-evidence>\n" + scope + "\n</approved-task-and-evidence>\n<git-diff>\n" + diff + "\n</git-diff>";
    }

    private static void ApplyLocalStoryCandidate(PinnedLocalStoryCandidate candidate, WorkExecutionScope ownedWork,
        Func<bool> stillCurrent, CancellationToken cancellation, List<string> errors)
    {
        var target = candidate.Repository.RepositoryPath;
        if (StoryGit(target, ["rev-parse", "HEAD"]).Trim() != candidate.BaselineRevision
            || !TryReadChangedFiles(target, out var priorChanges) || priorChanges.Count != 0)
            throw new InvalidDataException("The registered participant no longer matches the clean reviewed baseline.");
        var updates = new List<StoryFileUpdate>();
        foreach (var relative in candidate.ChangedPaths)
        {
            var source = StorySafePath(candidate.WorkingDirectory, relative);
            var destination = StorySafePath(target, relative);
            var frozenBlob = StoryGit(candidate.WorkingDirectory, ["rev-parse", candidate.CandidateRevision + ":" + relative]).Trim();
            if (StoryGit(candidate.WorkingDirectory, ["hash-object", "--path", relative, "--", source]).Trim() != frozenBlob
                || Directory.Exists(destination))
                throw new InvalidDataException("A reviewed candidate output cannot be applied safely: " + relative);
            updates.Add(new(destination, source, File.Exists(destination) ? File.ReadAllBytes(destination) : null, File.ReadAllBytes(source)));
        }
        var root = candidate.Repository.DocumentationRoot;
        var targetContext = new CisRepositoryContext(target, candidate.Repository.Id, root, Path.Combine(target, root), Path.Combine(target, root, "catalog.yml"));
        ApplyStoryFileUpdates(updates, ownedWork, cancellation, errors, () =>
        {
            cancellation.ThrowIfCancellationRequested();
            if (!stillCurrent() || StoryGit(target, ["rev-parse", "HEAD"]).Trim() != candidate.BaselineRevision
                || !TryReadChangedFiles(target, out var currentChanges) || !currentChanges.SequenceEqual(candidate.ChangedPaths, StringComparer.Ordinal)
                || CisExecutionIdentity.Capture(targetContext) != candidate.InputDigest)
                throw new InvalidDataException("Application does not reproduce the independently reviewed input identity.");
        });
    }
}
