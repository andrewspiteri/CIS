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
        if (request.ApplyReviewed && work.PreviousExecution?.Status != "ready-to-apply")
            errors.Add("There is no accepted retained review to apply.");
        else if (request.ApplyReviewed && work.PreviousExecution?.LocalReview?.CandidateInputDigest != request.InputDigest)
            errors.Add("The application must use the exact independently reviewed candidate input digest.");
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
        IReadOnlyList<CisStoryExecutionRun> recoveredFindingRuns = [];
        CisLocalStoryReviewEvidence? evidence = null;
        IReadOnlyList<string> changed = [];
        WorkExecutionScope? ownedWork = null;
        FileStream? continuationLease = null;
        CisStoryExecutionResult Result(string status, bool applied = false)
        {
            ownedWork?.Finish(status, "Retained local candidate review: " + status, runs.Select(run => "agent-run:" + run.RunId).ToArray());
            ownedWork?.Dispose();
            continuationLease?.Dispose();
            var previous = work.PreviousExecution is { Applied: false } retained ? retained : null;
            if (request.ApplyReviewed && !applied && previous is { Status: "ready-to-apply" })
                return previous with { Status = status == "review-stale" ? status : previous.Status, Errors = errors, Work = InspectWork(work) };
            var reviewFindings = evidence is null ? previous?.StructuredFindings ?? [] : findings;
            var reviewEvidence = evidence is null ? previous?.ReviewEvidenceRunIds
                ?? (previous?.LocalReview is { } local ? [local.ReviewerRunId] : previous is { Findings.Count: > 0 }
                    ? previous.Runs.Select(run => run.RunId).ToArray() : null)
                : reviewFindings.Select(finding => finding.RunId).Append(evidence.ReviewerRunId).Distinct(StringComparer.Ordinal).ToArray();
            var retainedRuns = (previous?.Runs ?? []).Concat(recoveredFindingRuns)
                .Where(run => reviewEvidence?.Contains(run.RunId, StringComparer.Ordinal) == true);
            var retainedStatus = evidence is null && previous is { Status: "ready-to-apply" } && status != "review-stale"
                ? previous.Status : status;
            return new(retainedStatus, selection, retainedRuns.Concat(runs).DistinctBy(run => run.RunId, StringComparer.Ordinal).ToArray(),
                evidence is null && previous is not null ? previous.ChangedFiles : changed,
                evidence is null && previous is not null ? previous.Findings : reviewFindings.Select(finding => finding.Observation).ToArray(), errors, applied)
            { Work = InspectWork(work), StructuredFindings = evidence is null && previous is not null ? previous.StructuredFindings : reviewFindings,
                LocalReview = evidence ?? previous?.LocalReview, ReviewEvidenceRunIds = reviewEvidence };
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
            continuationLease = AcquireStoryContinuationLease(binding.Authority, binding.RelationshipId);
            var control = InspectWork(work).Control?.Work;
            var contract = CisStoryEngineeringContract.Digest(work);
            var activeCorrection = control?.Corrections.LastOrDefault(correction => correction.Status == "started"
                && (correction.Context is null || correction.Context.ContractDigest == contract));
            var priorFindings = LocalStoryPriorFindings(work, control);
            if (request.ApplyReviewed && (activeCorrection is not null || control?.RequiredCorrectionFindingReferences is { Count: > 0 }
                || priorFindings.Any(item => item.Finding.Disposition == "required")))
            { errors.Add("Resolve the retained required findings through independent local review before application."); return Result("held"); }
            var authorization = CisOutcomeAuthority.Read(binding.Authority, identity.ChangeId)
                ?? throw new InvalidDataException("The selected canonical task has no outcome authorization for local review.");
            work = work with { ReviewResponses = work.ReviewResponses.Where(response =>
                response.ApplicabilityState == "current" && response.Actor is { } actor && CisOutcomeAuthority.IsController(authorization, actor)).ToArray() };
            recoveredFindingRuns = RecoverLocalFindingRuns(work, binding, priorFindings);
            var findingContinuation = request.ApplyReviewed ? "" : LocalStoryFindingInstruction(priorFindings, control, activeCorrection);
            string ReviewPrerequisites() => LocalStoryReviewPrerequisites(work, binding, findingContinuation);
            var reviewPrerequisites = request.ApplyReviewed ? null : ReviewPrerequisites();
            LocalOllamaReviewProvider? provider = null;
            if (!request.ApplyReviewed)
            {
                provider = new(request.Model, request.ModelDigest, LocalStoryReviewTransport);
                var diagnosis = SafeDiagnose(provider, binding.Authority.RepositoryPath);
                if (!diagnosis.Available)
                { errors.AddRange(diagnosis.Diagnostics.DefaultIfEmpty("The pinned local reviewer is unavailable.")); return Result("blocked"); }
            }
            var authority = binding.Authority;
            var adoptionId = NewRunId();
            ownedWork = AdmitStoryRoot(binding, adoptionId, diagnostics);
            if (ownedWork is null || !ObserveStoryContract(binding, ownedWork, contract, diagnostics))
            { errors.AddRange(diagnostics); return Result("held"); }

            cancellation.ThrowIfCancellationRequested();
            EnsureStoryWorkWindow(ownedWork);
            using var retainedAdoption = request.ApplyReviewed ? ReadRetainedLocalStoryAdoption(authority, work.PreviousExecution!) : null;
            var retainedNativeScope = LocalAdoptionText(retainedAdoption?.RootElement ?? default, "nativeScopeId");
            var decisionActors = retainedAdoption is null
                ? work.ReviewResponses.Where(response => response is { RequiresDecision: true, Disposition: "required" })
                    .Select(response => response.Actor!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray()
                : ReadLocalAdoptionDecisionActors(retainedAdoption.RootElement);
            var repository = work.Repositories.Single();
            if (retainedAdoption is not null)
            {
                var record = retainedAdoption.RootElement;
                if (!SafeStoryNativeId(retainedNativeScope))
                    throw new InvalidDataException("The original adoption does not identify a safe native verification scope.");
                var coverageRebound = record.TryGetProperty("operatorCoverageRebound", out var coverage) && coverage.ValueKind == JsonValueKind.True;
                VerifyLocalStoryAdoptionAuthority(work, binding, record, CaptureLocalStoryReviewBasis(work, binding, ownedWork.Reference, repository,
                    request.SourcePath, coverageRebound, decisionActors));
            }
            progress?.Invoke(new("stage", "Freezing retained candidate and verifying native test evidence."));
            var candidate = PinLocalStoryCandidate(authority, work, binding, repository, request.SourcePath, request.InputDigest,
                diagnostics, retainedNativeScope);
            changed = candidate.ChangedPaths.Select(path => candidate.Repository.Id + "/" + path).ToArray();
            string CaptureReviewBasis() => CaptureLocalStoryReviewBasis(work, binding, ownedWork.Reference, repository, request.SourcePath,
                candidate.OperatorCoverageRebound, decisionActors, candidate.WorkingDirectory);
            var reviewBasis = CaptureReviewBasis();
            void EnsureCurrentReviewBasis()
            {
                if (!stillCurrent() || CaptureReviewBasis() != reviewBasis)
                    throw new LocalStoryReviewStaleException("The selected task contract or execution authority changed. Retain the evidence and renew independent review.");
            }
            if (request.ApplyReviewed)
            {
                var previous = work.PreviousExecution!;
                evidence = VerifyLocalStoryReviewForApplication(work, binding, ownedWork.Reference, request, candidate, previous, reviewBasis,
                    retainedAdoption!.RootElement);
                runs.AddRange(previous.Runs);
                findings.AddRange(previous.StructuredFindings ?? []);
                ApplyLocalStoryCandidate(candidate, ownedWork, EnsureCurrentReviewBasis, cancellation, errors);
                return Result("reviewed", true);
            }
            if (reviewPrerequisites != ReviewPrerequisites())
                throw new LocalStoryReviewStaleException("The selected review context changed while freezing the candidate. Retain the candidate and renew independent review.");
            var instruction = LocalStoryReviewInstruction(reviewPrerequisites!, work, candidate);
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
                scopedExecutionBasis = work.ScopedExecution!.ExecutionBasis, reviewBasis, decisionActors,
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

            cancellation.ThrowIfCancellationRequested();
            EnsureStoryWorkWindow(ownedWork);
            EnsureCurrentReviewBasis();
            if (activeCorrection is not null || control?.CorrectionContinuation is not null)
            {
                activeCorrection = ResumeLocalStoryCorrection(binding, ownedWork, control, activeCorrection, diagnostics);
                if (activeCorrection is null) { errors.AddRange(diagnostics); return Result("held"); }
            }
            var reviewed = ExecuteStoryStage(authority, work, candidate.Repository, candidate.WorkingDirectory, reviewId,
                selection.Review!, "review", instruction, cancellation, progress, binding, ownedWork, context,
                correctionRoundId: activeCorrection?.Id, localReviewer: provider, adoption: adoption);
            var run = reviewed.Run;
            if (run is not null)
                runs.Add(new(run.Manifest.RunId, candidate.Repository.Id, "Review", run.Manifest.Provider,
                    run.Manifest.Model ?? request.Model, run.Manifest.Status, run.Manifest.WorkingDirectory,
                    run.Result?.Summary ?? "", run.Result?.Validations ?? [])
                { ChangedFiles = run.Result?.ChangedFiles ?? [], CorrectionRoundId = activeCorrection?.Id, Round = (activeCorrection?.Number ?? 0) + 1 });
            var review = run?.Result?.Review;
            if (run?.Manifest.Status != CisAgentRunStates.Succeeded || review is null
                || run.Manifest.InputDigest != candidate.InputDigest || run.Manifest.OutputDigest != candidate.InputDigest
                || string.IsNullOrWhiteSpace(run.Manifest.ProviderSessionId)
                || StoryGit(candidate.WorkingDirectory, ["rev-parse", "HEAD^{tree}"]).Trim() != candidate.CandidateTree
                || reviewed.Diagnostics.Any(message => message.StartsWith("ERROR:", StringComparison.Ordinal)))
            { errors.AddRange(reviewed.Diagnostics.DefaultIfEmpty("Independent local review did not return valid evidence for the frozen input.")); return Result("review-failed"); }

            var manifest = StorySafePath(authority.RepositoryPath, $"{RootPath}/runs/{reviewId}/manifest.json");
            var materialBasis = "sha256:" + Sha(JsonSerializer.Serialize(new
            {
                reviewBasis, candidate.BaselineTree, candidate.CandidateTree, candidate.InputDigest, nativeProof.Sha256
            }, JsonOptions));
            foreach (var finding in review.Findings)
            {
                if (!CisTaskReviewSemantics.TryDisposition(finding.Severity, finding.Disposition, true, out var disposition))
                    throw new InvalidDataException("The independent review returned an invalid finding disposition.");
                findings.Add(new(finding.Id, finding.Severity, disposition, finding.Category, finding.Location, finding.Observation,
                    finding.Recommendation, candidate.Repository.Id, reviewId, materialBasis, finding.BasisReferences ?? [])
                { RequiresDecision = finding.RequiresDecision == true });
            }
            IReadOnlyList<CisStoryReviewFinding> validFindings;
            try { validFindings = ResolveLocalStoryFindings(work, review, priorFindings, findings, materialBasis); }
            catch (InvalidDataException error) { errors.Add(error.Message); return Result("review-failed"); }
            EnsureCurrentReviewBasis();
            evidence = adoption with { ReviewManifestSha256 = "sha256:" + ShaFile(manifest) };
            findings.Clear();
            findings.AddRange(validFindings);
            if (activeCorrection is not null && !CompleteStoryCorrection(binding, ownedWork, activeCorrection.Id, diagnostics))
            { errors.AddRange(diagnostics); return Result("held"); }
            RecordStoryExecutionSummary(binding, ownedWork, work.Actor, "Retained candidate independent local review: " + review.Recommendation,
                ["agent-run:" + reviewId], diagnostics);
            if (diagnostics.Any(message => message.StartsWith("ERROR:", StringComparison.Ordinal)))
            { errors.AddRange(diagnostics); return Result("held"); }
            if (review.Recommendation != "ready" || findings.Any(finding => finding.Disposition == "required"))
            {
                var required = findings.Where(finding => finding.Disposition == "required").ToArray();
                StartOrResumeStoryCorrection(binding, ownedWork, required.Select(StoryFindingReference).ToArray(), diagnostics,
                    contract, materialBasis, required, [new(candidate.Repository.Id, candidate.BaselineTree, candidate.CandidateTree)]);
                errors.AddRange(diagnostics);
                errors.Add("The independent review did not accept the retained candidate. Its findings require inspection.");
                return Result(review.Recommendation == "blocked" ? "blocked" : "changes-requested");
            }
            return Result("ready-to-apply");
        }
        catch (LocalStoryReviewStaleException error) { errors.Add(error.Message); return Result("review-stale"); }
        catch (OperationCanceledException) { errors.Add("Local candidate review was cancelled."); return Result("cancelled"); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or InvalidOperationException or JsonException)
        { errors.Add(error.Message); return Result("failed"); }
    }

    private static string LocalStoryReviewRequestDigest(CisLocalStoryReviewRequest request)
        => "sha256:" + Sha(JsonSerializer.Serialize(request with { ApplyReviewed = false }, JsonOptions));

    private static string? LocalAdoptionText(JsonElement record, string name)
        => record.ValueKind == JsonValueKind.Object && record.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    private static string[] ReadLocalAdoptionDecisionActors(JsonElement record)
    {
        if (record.ValueKind != JsonValueKind.Object || !record.TryGetProperty("decisionActors", out var actors)) return [];
        if (actors.ValueKind != JsonValueKind.Array || actors.GetArrayLength() > 100
            || actors.EnumerateArray().Any(actor => actor.ValueKind != JsonValueKind.String || actor.GetString() is not { Length: > 0 and <= 200 }))
            throw new InvalidDataException("The retained review's decision authorities are invalid.");
        return actors.EnumerateArray().Select(actor => actor.GetString()!).ToArray();
    }

    private static JsonDocument ReadRetainedLocalStoryAdoption(CisRepositoryContext authority, CisStoryExecutionResult previous)
    {
        if (previous is not { Status: "ready-to-apply", Applied: false, LocalReview: { } evidence }
            || !SafeStoryNativeId(evidence.AdoptionId) || !SafeStoryNativeId(evidence.ReviewerRunId)
            || evidence.AdoptionPath != $"{RootPath}/story-evidence/{evidence.AdoptionId}/local-candidate.json")
            throw new InvalidDataException("The retained ready review does not identify a safe original adoption.");
        var path = StorySafePath(authority.RepositoryPath, evidence.AdoptionPath);
        if (!File.Exists(path)) throw new InvalidDataException("The authority's original candidate adoption is missing.");
        using var stream = File.OpenRead(path);
        var length = stream.Length;
        if (length is <= 0 or > StoryNativeEvidenceMaxBytes) throw new InvalidDataException("The adoption exceeds its evidence bound.");
        var bytes = new byte[(int)length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1 || "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)) != evidence.AdoptionSha256)
            throw new InvalidDataException("The authority's original candidate adoption changed.");
        return JsonDocument.Parse(bytes);
    }

    private sealed class LocalStoryReviewStaleException(string message) : IOException(message);

    private string CaptureLocalStoryReviewBasis(CisStoryTaskWork work, StoryWorkBinding binding, CisAgentWorkReference accounting,
        CisWorkspaceRepository repository,
        string sourcePath, bool coverageRebound, IReadOnlyList<string> decisionActors, string? frozenPath = null)
    {
        var target = _resolver.Resolve(repository.RepositoryPath).Context;
        var current = ResolveStoryWorkBinding(ResolveStoryWork(work), []);
        if (target is null || target.RepositoryId != repository.Id || target.DocumentationRoot != repository.DocumentationRoot
            || current is not { Required: true, Identity: { } owner, ScopedExecution: { } scoped }
            || !SameLocalStoryPath(current.Authority.RepositoryPath, binding.Authority.RepositoryPath)
            || !SameLocalStoryPath(target.RepositoryPath, repository.RepositoryPath)
            || ValidateScopedNativeStory(current.Authority, target, owner.ChangeId, owner.TaskId, scoped).Count > 0)
            throw new LocalStoryReviewStaleException("The running task's exact scoped authority or canonically owned participant could not be verified.");

        var authority = CisOutcomeAuthority.Read(current.Authority, owner.ChangeId)
            ?? throw new LocalStoryReviewStaleException("The canonical outcome authorization is missing.");
        if (!CisOutcomeAuthority.IsController(authority, work.Actor) || decisionActors.Any(actor => !CisOutcomeAuthority.IsController(authority, actor))
            || !LocalStoryStorageContains(authority.Request.Storage, target.RepositoryPath, sourcePath)
            || frozenPath is not null && !LocalStoryStorageContains(authority.Request.Storage, current.Authority.RepositoryPath, frozenPath))
            throw new LocalStoryReviewStaleException("The controller or retained candidate storage is outside current outcome authority.");
        var task = ReadOutcomeTask(current.Authority, authority, owner.TaskId, requireReadiness: true);
        ValidateOutcomeTaskScope(authority, task);
        var scopeIds = OutcomeTaskScopes(task);
        var reviewedScopeIds = scopeIds;
        if (coverageRebound)
        {
            var coverage = authority.Request.Scope.Where(scope => !scopeIds.Contains(scope.Id, StringComparer.Ordinal)
                && scope.Paths.Count == 1 && scope.Paths[0] == LocalStoryCoverageSelector).Select(scope => scope.Id).ToArray();
            if (coverage.Length == 0)
                throw new LocalStoryReviewStaleException("The reviewed coverage selector no longer has scoped authority.");
            reviewedScopeIds = [.. scopeIds, .. coverage];
        }
        var canonicalContract = System.Text.Json.Nodes.JsonNode.Parse(task.GetRawText())!.AsObject();
        foreach (var administrative in new[] { "status", "assignee", "contractErrors" }) canonicalContract.Remove(administrative);
        return "sha256:" + Sha(JsonSerializer.Serialize(new
        {
            current.ContractDigest, scoped.ExecutionBasis, current.RelationshipId, owner, work.ScopedReviewAnswers,
            accounting.AdoptionId, accounting.OwnerTaskId,
            authority.Id, scope = CisOutcomeAuthority.ScopeBasis(authority, reviewedScopeIds), authority.Request.VisualUi,
            canonicalContract, repository = new { target.RepositoryId, target.RepositoryPath, target.DocumentationRoot }
        }, JsonOptions));
    }

    private static void VerifyLocalStoryAdoptionAuthority(CisStoryTaskWork work, StoryWorkBinding binding, JsonElement record, string reviewBasis)
    {
        var identity = binding.Identity!;
        string? Recorded(string name) => LocalAdoptionText(record, name);
        if (Recorded("reviewBasis") != reviewBasis || Recorded("scopedExecutionBasis") != work.ScopedExecution!.ExecutionBasis
            || Recorded("taskContractDigest") != binding.ContractDigest || Recorded("taskId") != work.Task.Id
            || Recorded("changeId") != identity.ChangeId || Recorded("workOwnerTaskId") != identity.TaskId)
            throw new LocalStoryReviewStaleException("The retained review does not match the current task contract, consumed scope and canonical owner. Renew independent review.");
    }

    private CisLocalStoryReviewEvidence VerifyLocalStoryReviewForApplication(CisStoryTaskWork work, StoryWorkBinding binding, CisAgentWorkReference accounting,
        CisLocalStoryReviewRequest request, PinnedLocalStoryCandidate candidate, CisStoryExecutionResult previous, string reviewBasis, JsonElement record)
    {
        if (previous is not { Status: "ready-to-apply", Applied: false, LocalReview: { } evidence }
            || evidence.CandidateInputDigest != candidate.InputDigest || evidence.CandidateTree != candidate.CandidateTree
            || evidence.AdoptionPath != $"{RootPath}/story-evidence/{evidence.AdoptionId}/local-candidate.json")
            throw new InvalidDataException("The retained ready review does not identify this exact candidate.");
        var authority = binding.Authority;
        var identity = binding.Identity!;
        string? Recorded(string name) => LocalAdoptionText(record, name);
        VerifyLocalStoryAdoptionAuthority(work, binding, record, reviewBasis);
        if (Recorded("runId") != evidence.AdoptionId || Recorded("kind") != "local-assistant-implemented"
            || Recorded("repositoryId") != candidate.Repository.Id || Recorded("targetRepositoryPath") is not { } targetPath
            || !SameLocalStoryPath(targetPath, candidate.Repository.RepositoryPath) || Recorded("inputDigest") != candidate.InputDigest
            || Recorded("candidateTree") != candidate.CandidateTree || Recorded("baselineRevision") != candidate.BaselineRevision)
            throw new InvalidDataException("The original adoption does not identify this exact candidate or participant baseline.");
        var nativeProofFile = StorySafePath(authority.RepositoryPath, $"{RootPath}/story-evidence/{evidence.AdoptionId}/native-unit.json");
        var expectedNativeDigest = "sha256:" + Sha(candidate.NativeVerification.ReviewEvidence);
        if (Recorded("reviewRequestSha256") != LocalStoryReviewRequestDigest(request)
            || Recorded("nativeRunId") != candidate.NativeVerification.Manifest.RunId
            || Recorded("nativeScopeId") != candidate.NativeVerification.Manifest.Scope!.Id
            || Recorded("nativeEvidenceSha256") != expectedNativeDigest
            || !File.Exists(nativeProofFile) || "sha256:" + ShaFile(nativeProofFile) != expectedNativeDigest)
            throw new InvalidDataException("The original request or native selected-test evidence changed after review.");
        var manifestFile = StorySafePath(authority.RepositoryPath, $"{RootPath}/runs/{evidence.ReviewerRunId}/manifest.json");
        if (!File.Exists(manifestFile) || "sha256:" + ShaFile(manifestFile) != evidence.ReviewManifestSha256)
            throw new InvalidDataException("The authority's original local review manifest is missing or changed.");
        var run = ReadRun(authority, evidence.ReviewerRunId, []);
        var resultFile = StorySafePath(authority.RepositoryPath, $"{RootPath}/runs/{evidence.ReviewerRunId}/result.json");
        if (run is not { Manifest.Status: CisAgentRunStates.Succeeded, Result.Review.Recommendation: "ready" }
            || run.Manifest.LocalCandidateAdoptionId != evidence.AdoptionId || run.Manifest.LocalCandidateAdoptionSha256 != evidence.AdoptionSha256
            || run.Manifest.RunId != evidence.ReviewerRunId || run.Manifest.TaskContractDigest != binding.ContractDigest
            || run.Manifest.TaskDigest != Recorded("planHash") || run.Manifest.RepositoryRevision != Recorded("candidateRevision")
            || run.Manifest.StoryRelationshipId != binding.RelationshipId || run.Manifest.ExecutionRoute != "story-task"
            || run.Manifest.ChangeId != "STORY-" + work.StoryId || run.Manifest.TaskId != work.Task.Id + "-REVIEW"
            || run.Manifest.AuthorityRepositoryId != authority.RepositoryId || run.Manifest.TargetRepositoryId != candidate.Repository.Id
            || !SameLocalStoryPath(run.Manifest.TargetRepositoryPath, candidate.Repository.RepositoryPath)
            || run.Manifest.Mode != "review" || run.Manifest.Permission != "read-only" || !run.Manifest.IsolatedWorktree
            || run.Manifest.Work is not { } accounted || accounted.AuthorityRepositoryId != identity.AuthorityRepositoryId
            || accounted.ChangeId != identity.ChangeId || accounted.TaskId != identity.TaskId
            || accounted.AdoptionId != accounting.AdoptionId || accounted.OwnerTaskId != accounting.OwnerTaskId
            || string.IsNullOrWhiteSpace(run.Manifest.ProviderSessionId)
            || run.Manifest.InputDigest != candidate.InputDigest || run.Manifest.OutputDigest != candidate.InputDigest
            || run.Manifest.LocalCandidateTree != candidate.CandidateTree || run.Manifest.Provider != LocalOllamaReviewProvider.ProviderName
            || run.Manifest.Model != request.Model || !File.Exists(resultFile) || ShaFile(resultFile) != run.Manifest.ResultDigest
            || !ValidBrdReview(run.Result.Review, taskReview: true))
            throw new InvalidDataException("The retained native review no longer establishes readiness for these exact inputs.");
        return evidence;
    }

    private static void ApplyLocalStoryCandidate(PinnedLocalStoryCandidate candidate, WorkExecutionScope ownedWork,
        Action ensureCurrentReviewBasis, CancellationToken cancellation, List<string> errors)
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
        ensureCurrentReviewBasis();
        ApplyStoryFileUpdates(updates, ownedWork, cancellation, errors, () =>
        {
            cancellation.ThrowIfCancellationRequested();
            ensureCurrentReviewBasis();
            if (StoryGit(target, ["rev-parse", "HEAD"]).Trim() != candidate.BaselineRevision
                || !TryReadChangedFiles(target, out var currentChanges) || !currentChanges.SequenceEqual(candidate.ChangedPaths, StringComparer.Ordinal)
                || CisExecutionIdentity.Capture(targetContext) != candidate.InputDigest)
                throw new InvalidDataException("Application does not reproduce the independently reviewed input identity.");
        });
    }
}
