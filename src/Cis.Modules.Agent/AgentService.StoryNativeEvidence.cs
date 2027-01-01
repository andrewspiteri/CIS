using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Cis.Abstractions;

namespace Cis.Modules.Agent;

public sealed partial class AgentService
{
    private const string SelectedStoryTestRuns = ".cis/local/testing/scoped-runs/";
    private const string StoryNativeWorkflows = ".cis/local/workflows/";
    private const string StoryNativeTestResults = ".cis/local/testing/results/";
    private const string StoryNativeCoverageResults = ".cis/local/";
    private const string StoryNativeUnitSuiteExpectation = "Native unit suite: ";
    private const int StoryNativeEvidenceMaxBytes = 256 * 1024;
    private static readonly UTF8Encoding StrictStoryEvidenceUtf8 = new(false, true);

    private sealed record StoryNativeVerification(TestRunManifest Manifest, TestSuiteExecution Suite,
        string? CoverageSha256, string ReviewEvidence);

    private sealed record StoryNativeCandidate(CisWorkspaceRepository Repository, string WorkingDirectory,
        string BaselineRevision, string CandidateRevision, string NativeRevision, string? InputDigest, string? ContractDigest);

    internal sealed record StoryVerifiedTestCase(string Id, string Name, string Status);

    internal sealed record StoryTrxCaseProjection(string ReportSha256, IReadOnlyList<StoryVerifiedTestCase> Cases);

    internal sealed record StorySuiteReports(string TrxPath, string? CoveragePath);

    private sealed record StoryNativeWorkflowState(int SchemaVersion, string RunId, string WorkflowId, string WorkflowDigest,
        string Status, string CreatedAtUtc, string UpdatedAtUtc, string InputDigest, IReadOnlyList<StoryNativeWorkflowStep> Steps);

    private sealed record StoryNativeWorkflowStep(string Id, string Status, int? ExitCode, int Attempt, string OutputPath);

    private StoryNativeVerification? ReadStoryNativeUnitEvidence(CisStoryTaskWork work, StoryWorkBinding binding, StoryCandidate candidate)
    {
        var implementation = candidate.Implementation.Run!.Manifest;
        return ReadStoryNativeUnitEvidence(work, binding,
            new(candidate.Repository, candidate.WorkingDirectory, candidate.Baseline, candidate.Candidate,
                implementation.RepositoryRevision, implementation.OutputDigest, implementation.TaskContractDigest),
            "implementation " + implementation.RunId, () => HasRetainedStoryOutputDigest(implementation));
    }

    private StoryNativeVerification? ReadStoryNativeUnitEvidence(CisStoryTaskWork work, StoryWorkBinding binding,
        StoryNativeCandidate candidate, string provenance, Func<bool> inputsStillMatch, string? retainedNativeScope = null)
    {
        var root = candidate.WorkingDirectory;
        var profile = candidate.Repository.DocumentationRoot.TrimEnd('/') + "/references/test-suite-profile.md";
        if (binding is not { ScopedExecution: not null, Identity: not null } || !candidate.Repository.IsProductOwned
            || candidate.Repository.Role != "participant"
            || !work.Task.VerificationObligations.Any(obligation => obligation.EvidenceRoute == "native"
                && obligation.SharedGateIds.Contains("unit", StringComparer.Ordinal))) return null;

        var existingSuite = DeclaredStoryNativeUnitSuite(work.Task.VerificationObligations);
        if (!work.Task.RequiredOutputs.Contains(profile, StringComparer.FromComparison(CisPathSafety.PlatformComparison)))
        {
            if (existingSuite is not null)
                throw new InvalidDataException("Existing native unit evidence requires the test-suite profile as an approved task output.");
            return null;
        }
        var before = ReadFrozenStoryDocument(root, candidate.BaselineRevision, profile);
        var after = ReadFrozenStoryDocument(root, candidate.CandidateRevision, profile);
        IReadOnlyDictionary<string, StorySuiteReports> suites;
        if (existingSuite is not null)
        {
            var exactPaths = AuthorizedStoryDocumentPaths(binding, candidate.Repository, profile);
            if (!StoryDocumentPathAuthorized(candidate.Repository, profile, work.Task.RequiredOutputs, exactPaths))
                throw ProtectedStoryDocument(profile);
            suites = StoryExistingTrxSuite(before, after, existingSuite);
            if (suites.Count != 1)
                throw new InvalidDataException("The approved native unit suite requires one exact TRX row in the unchanged Active test-suite profile: " + existingSuite + ".");
        }
        else
        {
            if (before == after) return null;
            if (before is null || after is null || StoryAppendedTrxSuites(before, after) is not { } appended)
                throw ProtectedStoryDocument(profile);
            suites = appended;
        }
        if (suites.Count == 0) return null;
        if (candidate.ContractDigest != CisStoryEngineeringContract.Digest(work))
            throw new InvalidDataException("Native unit evidence requires the exact approved task contract.");
        var missing = "Native build and selected-unit evidence is missing, invalid or stale for " + candidate.Repository.Id
            + " " + provenance + ". The candidate is retained. In its native worktree, run the authorized workflow "
            + "with successful build and unit steps, then use cis test reconcile --run <workflow-run-id> --suite <suite-id> "
            + "for the approved suite (" + string.Join(", ", suites.Keys.Order(StringComparer.Ordinal)) + "). "
            + "Retain the workflow state, selected-suite manifest and native result files before retrying story execution.";
        if (candidate.InputDigest is not { Length: > 0 } outputDigest || !inputsStillMatch())
            throw new InvalidDataException(missing);

        var retainedProfile = ReadStoryNativeText(root, profile, candidate.Repository.DocumentationRoot.TrimEnd('/') + "/references/");
        if (retainedProfile is null || !CisPathSafety.TryResolveUnderRoot(root, SelectedStoryTestRuns.TrimEnd('/'), out var runsDirectory)
            || !Directory.Exists(runsDirectory) || CisPathSafety.ContainsReparsePoint(root, runsDirectory)) throw new InvalidDataException(missing);

        var runs = Directory.EnumerateDirectories(runsDirectory).Take(65).ToArray();
        if (runs.Length > 64) throw new InvalidDataException(missing);
        var proof = runs.Select(run => Path.GetFileName(run))
            .Where(id => id.StartsWith("RUN-SUITES-", StringComparison.Ordinal) && SafeStoryNativeId(id)
                && (retainedNativeScope is null || id == retainedNativeScope))
            .Select(id => ReadStorySelectedUnitRun(candidate, id, suites, Sha(retainedProfile), outputDigest))
            .OfType<StoryNativeVerification>()
            .OrderByDescending(item => item.Manifest.CompletedAtUtc, StringComparer.Ordinal)
            .FirstOrDefault();
        return proof is not null && inputsStillMatch() ? proof : throw new InvalidDataException(missing);
    }

    internal static string? DeclaredStoryNativeUnitSuite(IReadOnlyList<CisTaskVerificationObligation> obligations)
    {
        var declared = obligations.Where(obligation => obligation.EvidenceRoute == "native"
                && obligation.SharedGateIds.Contains("unit", StringComparer.Ordinal))
            .SelectMany(obligation => obligation.EvidenceExpectations)
            .Where(expectation => expectation.StartsWith(StoryNativeUnitSuiteExpectation, StringComparison.Ordinal))
            .Select(expectation => expectation[StoryNativeUnitSuiteExpectation.Length..]).Distinct(StringComparer.Ordinal).ToArray();
        if (declared.Length == 0) return null;
        if (declared.Length != 1 || !SafeStoryNativeId(declared[0]))
            throw new InvalidDataException("Declare one exact native unit suite identifier in the scoped verification contract.");
        return declared[0];
    }

    internal static IReadOnlyDictionary<string, StorySuiteReports> StoryExistingTrxSuite(string? before, string? after, string suiteId)
    {
        if (before is null || before != after || StoryDocumentHeader(before) is not { Type: "test-suite-profile", Status: "Active" }
            || !SafeStoryNativeId(suiteId)) return new Dictionary<string, StorySuiteReports>();
        var rows = before.Split('\n').Select(StoryMarkdownCells).Where(row => row.Length > 0).ToArray();
        var headers = rows.Where(IsStorySuiteHeader).ToArray();
        if (headers.Length != 1) return new Dictionary<string, StorySuiteReports>();
        var selected = rows.Skip(Array.IndexOf(rows, headers[0]) + 1)
            .Where(row => row[0].Equals(suiteId, StringComparison.OrdinalIgnoreCase)).ToArray();
        return selected.Length == 1 && selected[0][0] == suiteId && ReadStoryTrxSuites(headers[0], selected) is { } suites
            ? suites : new Dictionary<string, StorySuiteReports>();
    }

    internal static IReadOnlyDictionary<string, StorySuiteReports>? StoryAppendedTrxSuites(string before, string after)
        => StoryAppendedTestSuiteRows(before, after) is { } addition ? ReadStoryTrxSuites(addition.Header, addition.Rows) : null;

    private static bool IsStorySuiteHeader(string[] cells)
        => cells.Length > 0 && cells[0].Equals("Suite ID", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyDictionary<string, StorySuiteReports>? ReadStoryTrxSuites(string[] header, IEnumerable<string[]> rows)
    {
        var suites = new Dictionary<string, StorySuiteReports>(StringComparer.Ordinal);
        var layer = Array.FindIndex(header, cell => cell.Equals("Layer", StringComparison.OrdinalIgnoreCase));
        var format = Array.FindIndex(header, cell => cell.Equals("Result format", StringComparison.OrdinalIgnoreCase));
        var path = Array.FindIndex(header, cell => cell.Equals("Result path", StringComparison.OrdinalIgnoreCase));
        var coverage = Array.FindIndex(header, cell => cell.Equals("Coverage path", StringComparison.OrdinalIgnoreCase));
        if (layer < 0 || format < 0 || path < 0) return null;
        foreach (var row in rows)
        {
            if (row.Length != header.Length || !SafeStoryNativeId(row[0])) return null;
            if (!row[layer].Equals("unit", StringComparison.OrdinalIgnoreCase)
                || !row[format].Equals("trx", StringComparison.OrdinalIgnoreCase)) continue;
            if (!row[path].EndsWith(".trx", StringComparison.OrdinalIgnoreCase)
                || !row[path].StartsWith(StoryNativeTestResults, CisPathSafety.PlatformComparison) || !SafeRelative(row[path])) return null;
            var coveragePath = coverage >= 0 && row[coverage].StartsWith(StoryNativeCoverageResults, CisPathSafety.PlatformComparison)
                && row[coverage].EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ? row[coverage] : null;
            if (coveragePath is not null && !SafeRelative(coveragePath)) return null;
            if (!suites.TryAdd(row[0], new(row[path], coveragePath))) return null;
        }
        return suites;
    }

    private static StoryNativeVerification? ReadStorySelectedUnitRun(StoryNativeCandidate candidate, string scopeId,
        IReadOnlyDictionary<string, StorySuiteReports> suites, string profileDigest, string outputDigest)
    {
        var root = candidate.WorkingDirectory;
        try
        {
            var manifestText = ReadStoryNativeText(root, SelectedStoryTestRuns + scopeId + "/manifest.json", SelectedStoryTestRuns);
            var manifest = manifestText is null ? null : JsonSerializer.Deserialize<TestRunManifest>(manifestText.TrimStart('\uFEFF'), JsonOptions);
            if (manifest is not { SchemaVersion: 2, Status: "scope-passed", Suites.Count: 1 } || manifest.Scope is not { } scope
                || scope.Id != scopeId || !scope.Matches(manifest) || manifest.RepositoryId != candidate.Repository.Id
                || manifest.RepositoryRevision != candidate.NativeRevision
                || manifest.InputDigest != outputDigest || manifest.SuiteProfileDigest != profileDigest
                || !SafeStoryNativeId(manifest.RunId) || !SafeStoryNativeId(manifest.WorkflowId)) return null;
            var suite = manifest.Suites[0];
            if (!suites.TryGetValue(suite.SuiteId, out var reports) || suite is not { Layer: "unit", Status: "passed", Failed: 0, Skipped: 0 }
                || suite.Total <= 0 || suite.Total != suite.Passed || suite.Cases?.Count != suite.Total) return null;

            var workflowRoot = StoryNativeWorkflows + manifest.RunId + "/";
            var workflowText = ReadStoryNativeText(root, workflowRoot + "state.json", workflowRoot);
            var workflow = workflowText is null ? null : JsonSerializer.Deserialize<StoryNativeWorkflowState>(workflowText.TrimStart('\uFEFF'), JsonOptions);
            var workflowDefinitionPath = candidate.Repository.DocumentationRoot.TrimEnd('/') + "/workflows/";
            var definition = ReadStoryNativeText(root, workflowDefinitionPath + manifest.WorkflowId + ".md", workflowDefinitionPath);
            if (workflow is not { SchemaVersion: 2, Status: "succeeded", Steps: not null } || workflow.RunId != manifest.RunId
                || workflow.WorkflowId != manifest.WorkflowId || workflow.InputDigest != outputDigest
                || workflow.WorkflowDigest != manifest.WorkflowDigest || workflow.CreatedAtUtc != manifest.StartedAtUtc
                || workflow.UpdatedAtUtc != manifest.CompletedAtUtc || definition is null
                || Sha(definition.TrimStart('\uFEFF')) != workflow.WorkflowDigest || !StoryNativeWorkflowBindsSuite(definition, suite.SuiteId)
                || SuccessfulStoryNativeStep(workflow.Steps, "build") is not { } build
                || SuccessfulStoryNativeStep(workflow.Steps, "unit") is not { } unit) return null;

            var resultPath = reports.TrxPath.Replace("{run-id}", workflow.RunId, StringComparison.Ordinal)
                .Replace("{attempt}", unit.Attempt.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
            var nativeResult = ReadStoryBoundArtifact(root, manifest, suite, unit, "test-result", resultPath, StoryNativeTestResults);
            if (nativeResult is null || ReadStoryBoundArtifact(root, manifest, suite, unit, "workflow-log",
                workflowRoot + unit.OutputPath, workflowRoot) is null
                || ProjectStoryTrxCases(nativeResult, suite.Cases) is not { } nativeCases) return null;
            var coverageHash = reports.CoveragePath is { } coveragePath
                ? ReadStoryCoverageDigest(root, coveragePath, manifest, suite, unit) : null;
            if (reports.CoveragePath is not null && coverageHash is null) return null;
            var evidence = JsonSerializer.Serialize(new
            {
                workflowStateSha256 = Sha(workflowText!),
                reconciliationManifestSha256 = Sha(manifestText!),
                steps = new[] { build, unit }.Select(step => new { step.Id, step.Status, step.ExitCode, step.Attempt }),
                nativeCases.ReportSha256,
                nativeCases.Cases
            }, JsonOptions);
            return new(manifest, suite, coverageHash, evidence);
        }
        catch (Exception error) when (error is JsonException or IOException or InvalidDataException or UnauthorizedAccessException
            or ArgumentException or XmlException)
        { return null; }
    }

    private static string? ReadStoryCoverageDigest(string root, string declaration, TestRunManifest manifest,
        TestSuiteExecution suite, StoryNativeWorkflowStep step)
    {
        var path = declaration.Contains('*', StringComparison.Ordinal)
            ? Path.GetRelativePath(root, CisCoverageSelector.ResolveReport(root, declaration)).Replace('\\', '/')
            : declaration;
        if (suite.Coverage is not { Scope: "changed-production" } coverage || path != coverage.SourcePath) return null;
        var text = ReadStoryBoundArtifact(root, manifest, suite, step, "coverage-result", path, StoryNativeCoverageResults);
        if (text is null) return null;
        using var content = new StringReader(text.TrimStart('\uFEFF'));
        using var reader = XmlReader.Create(content, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        var projected = ChangedCoverageProjection.Read(root, path, XDocument.Load(reader));
        return coverage == projected ? Sha(text) : null;
    }

    private static string? ReadStoryBoundArtifact(string root, TestRunManifest manifest, TestSuiteExecution suite,
        StoryNativeWorkflowStep step, string kind, string path, string allowedPrefix)
    {
        var native = suite.Artifacts.Where(artifact => artifact.Kind == kind && artifact.Path == path).ToArray();
        if (native.Length != 1 || native[0] is not { } artifact || artifact.RunId != manifest.RunId || artifact.SuiteId != suite.SuiteId
            || artifact.Attempt != step.Attempt || artifact.RepositoryRevision != manifest.RepositoryRevision
            || !manifest.Artifacts.Any(retained => retained.Kind == kind && retained.Path == path && retained.Digest == artifact.Digest
                && retained.Bytes == artifact.Bytes && retained.RunId == artifact.RunId && retained.SuiteId == artifact.SuiteId
                && retained.Attempt == artifact.Attempt && retained.RepositoryRevision == artifact.RepositoryRevision)) return null;
        var text = ReadStoryNativeText(root, path, allowedPrefix);
        return text is not null && StrictStoryEvidenceUtf8.GetByteCount(text) == artifact.Bytes && Sha(text) == artifact.Digest ? text : null;
    }

    private static StoryNativeWorkflowStep? SuccessfulStoryNativeStep(IEnumerable<StoryNativeWorkflowStep> steps, string id)
    {
        var matches = steps.Where(step => step?.Id == id).ToArray();
        return matches.Length == 1 && matches[0] is { Status: "succeeded", ExitCode: 0, Attempt: > 0 } step
            && SafeStoryNativeId(step.OutputPath) ? step : null;
    }

    private static bool StoryNativeWorkflowBindsSuite(string workflow, string suite)
    {
        var rows = workflow.Split('\n').Select(StoryMarkdownCells).Where(row => row.Length > 0).ToArray();
        var header = rows.FirstOrDefault(row => row[0].Equals("Step", StringComparison.OrdinalIgnoreCase));
        var column = header is null ? -1 : Array.FindIndex(header, cell => cell.Equals("Test suites", StringComparison.OrdinalIgnoreCase));
        var unit = rows.Where(row => row[0] == "unit").ToArray();
        return column >= 0 && unit.Length == 1 && unit[0].Length > column
            && unit[0][column].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(suite, StringComparer.Ordinal);
    }

    internal static StoryTrxCaseProjection? ProjectStoryTrxCases(string report, IReadOnlyList<TestCaseExecution> cases)
    {
        if (cases.Count == 0 || cases.Any(test => test is null || test.Status != "passed" || test.Id is not { Length: <= 200 }
            || test.Name is not { Length: > 0 and <= 500 }) || cases.Sum(test => test.Id.Length + test.Name.Length) > 16_000) return null;

        using var content = new StringReader(report.TrimStart('\uFEFF'));
        using var reader = XmlReader.Create(content, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        var results = XDocument.Load(reader).Descendants().Where(node => node.Name.LocalName == "UnitTestResult");
        var nativeCases = new List<StoryVerifiedTestCase>();
        foreach (var result in results)
        {
            if ((string?)result.Attribute("testName") is not { Length: > 0 and <= 500 } name
                || !string.Equals((string?)result.Attribute("outcome"), "Passed", StringComparison.OrdinalIgnoreCase)
                || SanitizeImplementation(name) != name) return null;
            nativeCases.AddRange(CisTestCaseIds.FromName(name).Select(id => new StoryVerifiedTestCase(id, name, "passed")));
            if (nativeCases.Count > cases.Count) return null;
        }

        var expected = cases.Select(test => new StoryVerifiedTestCase(test.Id, test.Name, test.Status))
            .OrderBy(test => test.Name, StringComparer.Ordinal).ThenBy(test => test.Id, StringComparer.Ordinal);
        return nativeCases.OrderBy(test => test.Name, StringComparer.Ordinal).ThenBy(test => test.Id, StringComparer.Ordinal)
            .SequenceEqual(expected) ? new(Sha(report), nativeCases) : null;
    }

    private static string? ReadStoryNativeText(string root, string relative, string allowedPrefix)
    {
        if (!relative.StartsWith(allowedPrefix, CisPathSafety.PlatformComparison) || !SafeRelative(relative)
            || !CisPathSafety.TryResolveUnderRoot(root, relative, out var path) || !File.Exists(path)
            || CisPathSafety.ContainsReparsePoint(root, path)) return null;
        using var stream = File.OpenRead(path);
        if (stream.Length is <= 0 or > StoryNativeEvidenceMaxBytes) return null;
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) return null;
        var text = StrictStoryEvidenceUtf8.GetString(bytes);
        return !text.Contains('\0') && SanitizeImplementation(text) == text ? text : null;
    }

    private static string[] StoryMarkdownCells(string line)
        => line.Trim().StartsWith('|') ? line.Trim().Trim('|').Split('|').Select(cell => cell.Trim()).ToArray() : [];

    private static bool SafeStoryNativeId(string? value)
        => value is { Length: > 0 and <= 100 } && char.IsAsciiLetterOrDigit(value[0])
            && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-');
}
