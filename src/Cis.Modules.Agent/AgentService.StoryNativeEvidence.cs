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
        string? CoverageSha256, IReadOnlyList<(string Name, string Content)> Files);

    internal sealed record StorySuiteReports(string TrxPath, string? CoveragePath);

    private sealed record StoryNativeWorkflowState(int SchemaVersion, string RunId, string WorkflowId, string WorkflowDigest,
        string Status, string CreatedAtUtc, string UpdatedAtUtc, string InputDigest, IReadOnlyList<StoryNativeWorkflowStep> Steps);

    private sealed record StoryNativeWorkflowStep(string Id, string Status, int? ExitCode, int Attempt, string OutputPath);

    private StoryNativeVerification? ReadStoryNativeUnitEvidence(CisStoryTaskWork work, StoryWorkBinding binding, StoryCandidate candidate)
    {
        var implementation = candidate.Implementation.Run!.Manifest;
        var root = candidate.WorkingDirectory;
        var profile = candidate.Repository.DocumentationRoot.TrimEnd('/') + "/references/test-suite-profile.md";
        if (binding is not { ScopedExecution: not null, Identity: not null } || !candidate.Repository.IsProductOwned
            || candidate.Repository.Role != "participant"
            || !work.Task.VerificationObligations.Any(obligation => obligation.EvidenceRoute == "native"
                && obligation.SharedGateIds.Contains("unit", StringComparer.Ordinal))) return null;

        var existingSuite = DeclaredStoryNativeUnitSuite(work.Task.VerificationObligations);
        if (implementation.TaskContractDigest != CisStoryEngineeringContract.Digest(work)
            || !work.Task.RequiredOutputs.Contains(profile, StringComparer.FromComparison(CisPathSafety.PlatformComparison)))
        {
            if (existingSuite is not null)
                throw new InvalidDataException("Existing native unit evidence requires the exact approved task contract and its test-suite profile output.");
            return null;
        }
        var before = ReadFrozenStoryDocument(root, candidate.Baseline, profile);
        var after = ReadFrozenStoryDocument(root, candidate.Candidate, profile);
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
            if (before is null || after is null || !AppendsStoryTestSuiteRows(before, after)) return null;
            suites = StoryAppendedTrxSuites(before, after);
        }
        if (suites.Count == 0) return null;
        var missing = "Native build and selected-unit evidence is missing, invalid or stale for " + candidate.Repository.Id
            + " implementation " + implementation.RunId + ". The candidate is retained. In its native worktree, run the authorized workflow "
            + "with successful build and unit steps, then use cis test reconcile --run <workflow-run-id> --suite <suite-id> "
            + "for the approved suite (" + string.Join(", ", suites.Keys.Order(StringComparer.Ordinal)) + "). "
            + "Retain the workflow state, selected-suite manifest and native result files before retrying story execution.";
        if (implementation.OutputDigest is not { Length: > 0 } outputDigest || !HasRetainedStoryOutputDigest(implementation))
            throw new InvalidDataException(missing);

        var retainedProfile = ReadStoryNativeText(root, profile, candidate.Repository.DocumentationRoot.TrimEnd('/') + "/references/");
        if (retainedProfile is null || !CisPathSafety.TryResolveUnderRoot(root, SelectedStoryTestRuns.TrimEnd('/'), out var runsDirectory)
            || !Directory.Exists(runsDirectory) || CisPathSafety.ContainsReparsePoint(root, runsDirectory)) throw new InvalidDataException(missing);

        var runs = Directory.EnumerateDirectories(runsDirectory).Take(65).ToArray();
        if (runs.Length > 64) throw new InvalidDataException(missing);
        var proof = runs.Select(run => Path.GetFileName(run))
            .Where(id => id.StartsWith("RUN-SUITES-", StringComparison.Ordinal) && SafeStoryNativeId(id))
            .Select(id => ReadStorySelectedUnitRun(candidate, id, suites, Sha(retainedProfile), outputDigest))
            .OfType<StoryNativeVerification>()
            .OrderByDescending(item => item.Manifest.CompletedAtUtc, StringComparer.Ordinal)
            .FirstOrDefault();
        return proof is not null && HasRetainedStoryOutputDigest(implementation) ? proof : throw new InvalidDataException(missing);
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
        return selected.Length == 1 && selected[0][0] == suiteId
            ? ReadStoryTrxSuites(headers[0], selected) : new Dictionary<string, StorySuiteReports>();
    }

    internal static IReadOnlyDictionary<string, StorySuiteReports> StoryAppendedTrxSuites(string before, string after)
    {
        var retained = before.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');
        var updated = after.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');
        if (!updated.StartsWith(retained + "\n", StringComparison.Ordinal)) return new Dictionary<string, StorySuiteReports>();
        var header = retained.Split('\n').Select(StoryMarkdownCells).LastOrDefault(IsStorySuiteHeader);
        return header is null ? new Dictionary<string, StorySuiteReports>()
            : ReadStoryTrxSuites(header, updated[(retained.Length + 1)..].Split('\n').Select(StoryMarkdownCells));
    }

    private static bool IsStorySuiteHeader(string[] cells)
        => cells.Length > 0 && cells[0].Equals("Suite ID", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyDictionary<string, StorySuiteReports> ReadStoryTrxSuites(string[] header, IEnumerable<string[]> rows)
    {
        var suites = new Dictionary<string, StorySuiteReports>(StringComparer.Ordinal);
        var layer = Array.FindIndex(header, cell => cell.Equals("Layer", StringComparison.OrdinalIgnoreCase));
        var format = Array.FindIndex(header, cell => cell.Equals("Result format", StringComparison.OrdinalIgnoreCase));
        var path = Array.FindIndex(header, cell => cell.Equals("Result path", StringComparison.OrdinalIgnoreCase));
        var coverage = Array.FindIndex(header, cell => cell.Equals("Coverage path", StringComparison.OrdinalIgnoreCase));
        if (layer < 0 || format < 0 || path < 0) return suites;
        foreach (var row in rows)
        {
            if (row.Length != header.Length || !SafeStoryNativeId(row[0]) || !row[layer].Equals("unit", StringComparison.OrdinalIgnoreCase)
                || !row[format].Equals("trx", StringComparison.OrdinalIgnoreCase) || !row[path].EndsWith(".trx", StringComparison.OrdinalIgnoreCase)
                || !row[path].StartsWith(StoryNativeTestResults, StringComparison.OrdinalIgnoreCase)) continue;
            var coveragePath = coverage >= 0 && row[coverage].StartsWith(StoryNativeCoverageResults, StringComparison.OrdinalIgnoreCase)
                && row[coverage].EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ? row[coverage] : null;
            if (!suites.TryAdd(row[0], new(row[path], coveragePath))) return new Dictionary<string, StorySuiteReports>();
        }
        return suites;
    }

    private static StoryNativeVerification? ReadStorySelectedUnitRun(StoryCandidate candidate, string scopeId,
        IReadOnlyDictionary<string, StorySuiteReports> suites, string profileDigest, string outputDigest)
    {
        var root = candidate.WorkingDirectory;
        try
        {
            var manifestText = ReadStoryNativeText(root, SelectedStoryTestRuns + scopeId + "/manifest.json", SelectedStoryTestRuns);
            var manifest = manifestText is null ? null : JsonSerializer.Deserialize<TestRunManifest>(manifestText.TrimStart('\uFEFF'), JsonOptions);
            if (manifest is not { SchemaVersion: 2, Status: "scope-passed", Suites.Count: 1 } || manifest.Scope is not { } scope
                || scope.Id != scopeId || !scope.Matches(manifest) || manifest.RepositoryId != candidate.Repository.Id
                || manifest.RepositoryRevision != candidate.Implementation.Run!.Manifest.RepositoryRevision
                || manifest.InputDigest != outputDigest || manifest.SuiteProfileDigest != profileDigest
                || !SafeStoryNativeId(manifest.RunId) || !SafeStoryNativeId(manifest.WorkflowId)) return null;
            var suite = manifest.Suites[0];
            if (!suites.TryGetValue(suite.SuiteId, out var reports) || suite is not { Layer: "unit", Status: "passed", Failed: 0, Skipped: 0 }
                || suite.Total is <= 0 or > 100 || suite.Total != suite.Passed || suite.Cases?.Count != suite.Total
                || suite.Cases.Any(test => test is null || test.Status != "passed" || test.Id is not { Length: <= 200 }
                    || test.Name is not { Length: > 0 and <= 500 }) || suite.Cases.Sum(test => test.Id.Length + test.Name.Length) > 16_000) return null;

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
                || SuccessfulStoryNativeStep(workflow.Steps, "build") is null
                || SuccessfulStoryNativeStep(workflow.Steps, "unit") is not { } unit) return null;

            var resultPath = reports.TrxPath.Replace("{run-id}", workflow.RunId, StringComparison.Ordinal)
                .Replace("{attempt}", unit.Attempt.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
            var nativeResult = ReadStoryBoundArtifact(root, manifest, suite, unit, "test-result", resultPath, StoryNativeTestResults);
            if (nativeResult is null || ReadStoryBoundArtifact(root, manifest, suite, unit, "workflow-log",
                workflowRoot + unit.OutputPath, workflowRoot) is null || !StoryTrxCasesMatch(nativeResult, suite.Cases)) return null;
            var coverageHash = reports.CoveragePath is { } coveragePath
                ? ReadStoryCoverageDigest(root, coveragePath, manifest, suite, unit) : null;
            if (reports.CoveragePath is not null && coverageHash is null) return null;
            return new(manifest, suite, coverageHash,
                [("workflow-state.json", workflowText!), ("test-manifest.json", manifestText!), ("unit-result.trx", nativeResult)]);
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

    private static bool StoryTrxCasesMatch(string report, IReadOnlyList<TestCaseExecution> cases)
    {
        using var content = new StringReader(report.TrimStart('\uFEFF'));
        using var reader = XmlReader.Create(content, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        var results = XDocument.Load(reader).Descendants().Where(node => node.Name.LocalName == "UnitTestResult").ToArray();
        return results.Length == cases.Count && results.All(node => (string?)node.Attribute("outcome") == "Passed")
            && results.Select(node => (string?)node.Attribute("testName")).Order(StringComparer.Ordinal)
                .SequenceEqual(cases.Select(test => test.Name).Order(StringComparer.Ordinal), StringComparer.Ordinal);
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
