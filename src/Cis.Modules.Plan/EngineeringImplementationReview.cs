using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cis.Abstractions;
using static Cis.Modules.Plan.EngineeringEvidenceJson;

namespace Cis.Modules.Plan;

/// <summary>Validates implementation provenance and binds it to the assigned independent review.</summary>
internal static class EngineeringImplementationReview
{
    internal sealed record LocalNativeEvidence(string Root, EngineeringEvidenceArtifact Workflow, EngineeringEvidenceArtifact SelectedSuite)
    {
        internal EngineeringEvidenceArtifact? ForGate(string id, EngineeringGateState state) => (id, state) switch
        {
            ("build" or "format", EngineeringGateState.Passed) => Workflow,
            ("unit", EngineeringGateState.Passed) or ("coverage", EngineeringGateState.Passed or EngineeringGateState.Inapplicable) => SelectedSuite,
            _ => null
        };

        internal bool Retains(EngineeringEvidenceArtifact artifact)
            => Matches(artifact, Workflow) || Matches(artifact, SelectedSuite);

        internal static bool Matches(EngineeringEvidenceArtifact actual, EngineeringEvidenceArtifact expected)
            => ArtifactMatches(actual, expected.Path, expected.Sha256);
    }

    internal static IReadOnlyList<string> ReviewLocalCandidate(string repository, EngineeringCompletionReceipt receipt,
        CisStoryTaskWork work, CisRepositoryContext authority, string repositoryId, string contract, string inputs,
        string documentationRoot, out LocalNativeEvidence? nativeEvidence)
    {
        nativeEvidence = null;
        try
        {
            if (work.PreviousExecution is not { Status: "reviewed", Applied: true, LocalReview: { } evidence,
                    Selection.Review: { IsLocal: true } reviewer } execution
                || !SafeNativeRun(evidence.AdoptionId) || !SafeNativeRun(evidence.ReviewerRunId)
                || evidence.AdoptionId == evidence.ReviewerRunId
                || evidence.AdoptionPath != $".cis/local/agents/story-evidence/{evidence.AdoptionId}/local-candidate.json"
                || !ContentDigest(evidence.AdoptionSha256) || !ContentDigest(evidence.ReviewManifestSha256)
                || !GitObjectId(evidence.CandidateTree) || evidence.CandidateInputDigest != inputs
                || execution.Runs.Count(run => run.RunId == evidence.ReviewerRunId && run.RepositoryId == repositoryId
                    && run.Stage == "Review" && run.Status == CisAgentRunStates.Succeeded && run.Provider == reviewer.Provider
                    && run.Model == reviewer.Model) != 1)
                return ["Story completion requires the retained applied local candidate and its successful independent local review for the current inputs."];

            if (receipt.ImplementerRunId != evidence.AdoptionId || receipt.ReviewerRunId != evidence.ReviewerRunId
                || receipt.Implementation is not { } implementation || !ArtifactMatches(implementation, evidence.AdoptionPath, evidence.AdoptionSha256))
                return ["Implementation and reviewer evidence must match the authority's applied local story record."];

            using var adoption = Read(authority.RepositoryPath, implementation);
            var candidate = adoption.RootElement;
            var owner = work.ForCanonicalGate();
            var candidateRevision = Text(candidate, "candidateRevision");
            if (Number(candidate, "schemaVersion") != 1 || Text(candidate, "kind") != "local-assistant-implemented"
                || Text(candidate, "runId") != evidence.AdoptionId || Text(candidate, "taskId") != work.Task.Id
                || Text(candidate, "repositoryId") != repositoryId || !MatchesRepository(candidate, repository)
                || Text(candidate, "taskContractDigest") != contract || Text(candidate, "planHash") != work.PlanHash
                || string.IsNullOrWhiteSpace(owner.ChangeId) || Text(candidate, "changeId") != owner.ChangeId
                || string.IsNullOrWhiteSpace(owner.WorkOwnerTaskId) || Text(candidate, "workOwnerTaskId") != owner.WorkOwnerTaskId
                || string.IsNullOrWhiteSpace(Text(candidate, "actor")) || Text(candidate, "inputDigest") != inputs
                || Text(candidate, "candidateTree") != evidence.CandidateTree || !GitObjectId(candidateRevision)
                || !GitObjectId(Text(candidate, "baselineRevision"))
                || !DateTimeOffset.TryParse(Text(candidate, "completedAtUtc"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var completed)
                || completed > DateTimeOffset.UtcNow)
                return ["Local implementation provenance does not identify the approved work, participant and applied candidate."];

            var reviewPath = $".cis/local/agents/runs/{evidence.ReviewerRunId}";
            var gate = receipt.Gates.SingleOrDefault(gate => gate.Id == "review");
            var manifestPath = $"{reviewPath}/manifest.json";
            if (gate is not { State: EngineeringGateState.Passed, Artifacts: { } artifacts }
                || !artifacts.Any(artifact => ArtifactMatches(artifact, manifestPath, evidence.ReviewManifestSha256)))
                return ["The review gate must retain the authority's assigned independent review manifest."];

            using var manifest = Read(authority.RepositoryPath, new(manifestPath, evidence.ReviewManifestSha256));
            var review = manifest.RootElement;
            if (Number(review, "schemaVersion") != 1 || Text(review, "authorityRepositoryId") != authority.RepositoryId
                || Text(review, "targetRepositoryId") != repositoryId || !MatchesRepository(review, repository)
                || Text(review, "changeId") != "STORY-" + work.StoryId || Text(review, "taskDigest") != work.PlanHash
                || Text(review, "repositoryRevision") != candidateRevision
                || Text(review, "inputDigest") != inputs || Text(review, "outputDigest") != inputs
                || Text(review, "provider") != reviewer.Provider || Text(review, "model") != reviewer.Model
                || string.IsNullOrWhiteSpace(Text(review, "providerSessionId")) || Text(review, "executionRoute") != "story-task"
                || !review.TryGetProperty("isolatedWorktree", out var isolated) || isolated.ValueKind != JsonValueKind.True
                || Text(review, "localCandidateAdoptionId") != evidence.AdoptionId
                || Text(review, "localCandidateAdoptionSha256") != evidence.AdoptionSha256
                || Text(review, "localCandidateTree") != evidence.CandidateTree
                || !DateTimeOffset.TryParse(Text(review, "startedAtUtc"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var started)
                || started < completed)
                return ["The assigned independent local review does not bind the same approved candidate and participant."];

            var resultDigest = Text(review, "resultDigest");
            if (!resultDigest.StartsWith("sha256:", StringComparison.Ordinal)) resultDigest = "sha256:" + resultDigest;
            var resultPath = $"{reviewPath}/result.json";
            if (!ContentDigest(resultDigest) || !artifacts.Any(artifact => ArtifactMatches(artifact, resultPath, resultDigest)))
                return ["The review gate must retain the independent result from the authority's assigned native run."];

            var rejection = EngineeringReviewEvidence.Rejection(authority.RepositoryPath, gate, review, evidence.ReviewerRunId,
                work.Task.Id + "-REVIEW", contract, nativeResultPath: resultPath);
            if (rejection is not null) return ["The independent local review did not pass: " + rejection + "."];
            nativeEvidence = ReadLocalNativeEvidence(repository, repositoryId, documentationRoot, authority.RepositoryPath, evidence, candidate);
            return [];
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException)
        { return ["Invalid local story candidate evidence: " + error.Message]; }
    }

    private static LocalNativeEvidence ReadLocalNativeEvidence(string repository, string repositoryId, string documentationRoot,
        string authority, CisLocalStoryReviewEvidence evidence, JsonElement candidate)
    {
        var nativeRoot = Text(candidate, "nativeEvidenceRoot");
        var nativeProofPath = Text(candidate, "nativeEvidencePath");
        var nativeProofDigest = Text(candidate, "nativeEvidenceSha256");
        var runId = Text(candidate, "nativeRunId");
        var scopeId = Text(candidate, "nativeScopeId");
        if (!Path.IsPathFullyQualified(nativeRoot) || !CisPathSafety.IsUnderRoot(Path.Combine(repository, ".cis", "local"), nativeRoot)
            || !Directory.Exists(nativeRoot) || CisPathSafety.ContainsReparsePoint(repository, nativeRoot)
            || nativeProofPath != $".cis/local/agents/story-evidence/{evidence.AdoptionId}/native-unit.json" || !ContentDigest(nativeProofDigest)
            || !Regex.IsMatch(runId, @"\A[A-Za-z0-9][A-Za-z0-9._-]{0,99}\z", RegexOptions.CultureInvariant)
            || !Regex.IsMatch(scopeId, @"\ARUN-SUITES-[a-f0-9]{64}\z", RegexOptions.CultureInvariant))
            throw new InvalidDataException("The adopted candidate's retained native verification repository or run is missing or unsafe.");

        var docs = Path.Combine(nativeRoot, documentationRoot);
        var context = new CisRepositoryContext(nativeRoot, repositoryId, documentationRoot, docs, Path.Combine(docs, "catalog.yml"));
        if (CisExecutionIdentity.Capture(context) != evidence.CandidateInputDigest)
            throw new InvalidDataException("The retained native verification checkout no longer matches the applied candidate inputs.");
        using var nativeProof = Read(authority, new(nativeProofPath, nativeProofDigest));
        var proof = nativeProof.RootElement;
        var workflow = new EngineeringEvidenceArtifact($".cis/local/workflows/{runId}/state.json", "sha256:" + Text(proof, "workflowStateSha256"));
        var suite = new EngineeringEvidenceArtifact($".cis/local/testing/scoped-runs/{scopeId}/manifest.json",
            "sha256:" + Text(proof, "reconciliationManifestSha256"));
        if (!ContentDigest(workflow.Sha256) || !ContentDigest(suite.Sha256))
            throw new InvalidDataException("The native workflow and selected test suite are not bound to the reviewed candidate.");
        return new(nativeRoot, workflow, suite);
    }

    private static bool SafeNativeRun(string value) => value is not null && Regex.IsMatch(value, @"\ARUN-[0-9]{14}-[A-F0-9]{10}\z", RegexOptions.CultureInvariant);

    private static bool ContentDigest(string value) => value is not null && Regex.IsMatch(value, @"\Asha256:[a-f0-9]{64}\z", RegexOptions.CultureInvariant);

    private static bool GitObjectId(string value) => value is not null && Regex.IsMatch(value, @"\A(?:[a-f0-9]{40}|[a-f0-9]{64})\z", RegexOptions.CultureInvariant);

    private static bool ArtifactMatches(EngineeringEvidenceArtifact artifact, string path, string digest)
        => artifact.Path?.Replace('\\', '/') == path && artifact.Sha256 == digest;

    private static bool MatchesRepository(JsonElement record, string repository)
    {
        var target = Text(record, "targetRepositoryPath");
        return Path.IsPathFullyQualified(target)
            && Path.TrimEndingDirectorySeparator(Path.GetFullPath(target)).Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(repository)),
                CisPathSafety.PlatformComparison);
    }

    internal static IReadOnlyList<string> Review(string repository, EngineeringCompletionReceipt receipt, string taskId, string contract, string inputs,
        string? implementationTaskId = null, string? implementationRepository = null, string? reviewRepository = null)
    {
        try
        {
            if (receipt.Implementation is null) return ["Implementation provenance is missing; an arbitrary implementer run ID is insufficient."];
            var nativePath = $".cis/local/agents/runs/{receipt.ImplementerRunId}/manifest.json";
            var native = receipt.Implementation.Path.Replace('\\', '/') == nativePath;
            var recordRepository = native ? implementationRepository ?? repository : repository;
            using var document = Read(recordRepository, receipt.Implementation);
            var run = document.RootElement;
            var human = Text(run, "kind") == "human-implemented";
            if (Number(run, "schemaVersion") != 1 || Text(run, "runId") != receipt.ImplementerRunId
                || Text(run, "taskId") != (human ? taskId : implementationTaskId ?? taskId) || Text(run, "taskContractDigest") != contract
                || !DateTimeOffset.TryParse(Text(run, "completedAtUtc"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var completed)
                || completed > DateTimeOffset.UtcNow)
                return ["Implementation provenance does not identify the completed current task contract."];
            if (human)
            {
                if (string.IsNullOrWhiteSpace(Text(run, "actor")) || Text(run, "inputDigest") != inputs)
                    return ["Human implementation must explicitly name its author and the reviewed final input identity."];
            }
            else if (Text(run, "mode") != CisAgentRunModes.Implement || Text(run, "status") != CisAgentRunStates.Succeeded
                     || Text(run, "outputDigest") != inputs || string.IsNullOrWhiteSpace(Text(run, "providerSessionId"))
                     || string.IsNullOrWhiteSpace(Text(run, "provider")))
                return ["Implementation evidence must be a successful native implementation run bound to the final source and a provider session."];

            if (!human)
            {
                if (!native)
                    return ["Implementation evidence must resolve to its retained native run manifest."];
                if (implementationRepository is not null && (!Path.IsPathFullyQualified(Text(run, "targetRepositoryPath"))
                    || !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Text(run, "targetRepositoryPath"))),
                        Path.TrimEndingDirectorySeparator(Path.GetFullPath(repository)), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)))
                    return ["Implementation run targets a different participant repository."];
                var resultDigest = Text(run, "resultDigest");
                if (!resultDigest.StartsWith("sha256:", StringComparison.Ordinal)) resultDigest = "sha256:" + resultDigest;
                using var result = Read(recordRepository, new(nativePath.Replace("/manifest.json", "/result.json", StringComparison.Ordinal), resultDigest));
                if (Number(result.RootElement, "schemaVersion") is not (1 or 2)
                    || Text(result.RootElement, "status") != CisAgentRunStates.Succeeded
                    || string.IsNullOrWhiteSpace(Text(run, "envelopeId")) || Text(result.RootElement, "envelopeId") != Text(run, "envelopeId"))
                    return ["Implementation native result does not match its successful run and envelope."];
            }

            var reviewGate = receipt.Gates.FirstOrDefault(gate => gate.Id == "review");
            if (reviewGate is null) return []; // Inventory enforcement separately requires review in production assessments.
            foreach (var artifact in reviewGate.Artifacts ?? [])
            {
                using var candidate = Read(reviewRepository ?? repository, artifact);
                var reviewer = candidate.RootElement;
                if (Text(reviewer, "runId") != receipt.ReviewerRunId) continue;
                if (!DateTimeOffset.TryParse(Text(reviewer, "startedAtUtc"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var started) || started < completed)
                    return ["The assigned review must start after the identified implementation completes."];
                if (!human && (Text(run, "runId") == Text(reviewer, "runId")
                    || Text(run, "provider") == Text(reviewer, "provider") && Text(run, "providerSessionId") == Text(reviewer, "providerSessionId")))
                    return ["Implementation and review must use separate native runs and provider sessions."];
                return [];
            }
            return ["Implementation provenance cannot be linked to the assigned review run."];
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException)
        { return ["Invalid implementation provenance: " + error.Message]; }
    }

    private static JsonDocument Read(string repository, EngineeringEvidenceArtifact artifact)
    {
        if (!CisPathSafety.TryResolveUnderRoot(repository, artifact.Path, out var path) || CisPathSafety.ContainsReparsePoint(repository, path)
            || !File.Exists(path) || new FileInfo(path).Length > 2 * 1024 * 1024)
            throw new InvalidDataException("Implementation/review records must be bounded regular repository artifacts.");
        var bytes = File.ReadAllBytes(path);
        if ("sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes)) != artifact.Sha256)
            throw new InvalidDataException("Implementation/review record hash does not match.");
        return JsonDocument.Parse(bytes);
    }
}
