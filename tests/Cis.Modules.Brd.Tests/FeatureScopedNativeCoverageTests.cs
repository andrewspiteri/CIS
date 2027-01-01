using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Cis.Abstractions;
using Cis.Modules.Agent;
using Cis.Modules.Plan;
using Cis.Modules.Repository;
using Cis.Modules.Testing;
using Cis.Modules.Workflow;

namespace Cis.Modules.Brd.Tests;

public sealed partial class FeatureIntakeTests
{
    private sealed class ScopedNativeCoverage : ICisAgentProvider
    {
        public const string SuiteId = "envelope-unit";
        private const string WorkflowId = "coverage-fixture";
        private const string Results = ".cis/local/testing/results/envelope";
        private const string ConcreteReport = Results + "/collector/coverage.cobertura.xml";
        private const string Trx = Results + "/unit.trx";
        private const string Seed = ".cis/local/coverage-fixture.xml";
        private const string Source = "static class Envelope\n{\n    public static bool Versioned => true;\n    public static int Capacity => 1;\n}\n";
        private static readonly JsonSerializerOptions Formats = new(JsonSerializerDefaults.Web);
        private readonly LegacyRetryProvider _reviewer = new();
        private readonly string _scenario;
        private readonly string _repository;
        private readonly string _sourceFile;
        private readonly string _testFile;
        private readonly WorkflowService _workflow = new(new CisRepositoryContextResolver());
        private TestRunManifest? _manifest;
        private string? _manifestPath;
        private string? _implementationDirectory;
        private int _reviewCalls;

        public string Profile { get; }
        public IReadOnlyList<string> RequiredOutputs { get; }
        private bool TestOnly => _scenario == "test-only";
        private bool InvalidEvidence => _scenario is "wrong-path" or "ambiguous" or "forged-zero";

        public ScopedNativeCoverage(string scenario, string repository, string slug, string docs,
            string sourceFile, string testFile, string dotnet, string nativeFixture)
        {
            _scenario = scenario;
            _repository = repository;
            _sourceFile = sourceFile;
            _testFile = testFile;
            Profile = docs + "/references/test-suite-profile.md";
            RequiredOutputs = TestOnly ? [testFile, Profile] : [sourceFile, testFile, Profile];
            WriteFixtureFile(repository, sourceFile, Source);
            WriteFixtureFile(repository, CisEngineeringPolicy.RelativePath,
                """{"schemaVersion":1,"requireTaskCompletion":true,"additionalGates":[]}""");
            var unit = $"\"{dotnet}\" \"{nativeFixture}\" unit-with-coverage {Results} {sourceFile} {Seed} {ConcreteReport}";
            WriteFixtureFile(repository, Profile, $"""
                ---
                title: Envelope test suite profile
                type: test-suite-profile
                status: Active
                ---

                | Suite ID | Component | Layer | Framework | Command | Working directory | Result format | Result path | Coverage path |
                | --- | --- | --- | --- | --- | --- | --- | --- | --- |
                | {SuiteId} | {slug} | unit | fixture | {unit} | . | trx | {Trx} | {Results}/*/coverage.cobertura.xml |

                """);
            WriteFixtureFile(repository, docs + "/workflows/" + WorkflowId + ".md", $"""
                | Step | Command | Working directory | Test suites | Depends on | Continue on failure | Timeout seconds |
                | --- | --- | --- | --- | --- | --- | --- |
                | build | "{dotnet}" --version | . | - | - | no | 45 |
                | unit | {unit} | . | {SuiteId} | build | no | 45 |

                """);
        }

        public void SaveBaseline()
        {
            var baseline = FixtureGit(_repository, "rev-parse", "HEAD");
            WriteFixtureFile(_repository, ".cis/coverage-scope.json",
                JsonSerializer.Serialize(new { schemaVersion = 1, baseRevision = baseline, productionPaths = new[] { "src" } }, Formats));
            FixtureGit(_repository, "add", ".cis/coverage-scope.json");
            FixtureGit(_repository, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid",
                "-c", "commit.gpgsign=false", "commit", "--quiet", "-m", "Bind coverage to the retained baseline");
        }

        public CisAgentProviderDescriptor Descriptor => _reviewer.Descriptor;
        public CisAgentProviderDiagnosis Diagnose(string path) => _reviewer.Diagnose(path);

        public CisAgentProviderExecutionResult Execute(CisAgentExecutionRequest request, Action<CisAgentProviderEvent> onEvent,
            CancellationToken cancellationToken)
        {
            if (request.Mode == "review")
            {
                _reviewCalls++;
                Assert.True(request.TaskReview);
                Assert.Equal("read-only", request.Permission);
                Assert.Contains("CIS verified the following native build and selected-unit evidence", request.Prompt, StringComparison.Ordinal);
                Assert.Contains(_manifest!.Scope!.Id, request.Prompt, StringComparison.Ordinal);
                Assert.Contains(_manifest.Artifacts.Single(artifact => artifact.Kind == "coverage-result").Digest,
                    request.Prompt, StringComparison.Ordinal);
                var evidenceDirectory = Assert.Single(request.EvidenceDirectories);
                var evidence = Assert.Single(Directory.GetFiles(evidenceDirectory));
                Assert.EndsWith("-verified-unit.json", evidence, StringComparison.Ordinal);
                using var proof = JsonDocument.Parse(File.ReadAllBytes(evidence));
                Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(_implementationDirectory!, _manifestPath!)))),
                    proof.RootElement.GetProperty("reconciliationManifestSha256").GetString());
                Assert.Equal(_manifest.Artifacts.Single(artifact => artifact.Kind == "test-result").Digest,
                    proof.RootElement.GetProperty("reportSha256").GetString());
                var projected = Assert.Single(proof.RootElement.GetProperty("cases").EnumerateArray());
                var native = Assert.Single(Assert.Single(_manifest.Suites).Cases);
                Assert.Equal((native.Id, native.Name, native.Status), (projected.GetProperty("id").GetString(),
                    projected.GetProperty("name").GetString(), projected.GetProperty("status").GetString()));
                return new(CisAgentRunStates.Succeeded, 0, "envelope-review", JsonSerializer.Serialize(new
                {
                    summary = "Reviewed the scoped envelope result and its native evidence.",
                    changedFiles = Array.Empty<string>(),
                    validations = new[] { "Checked the bound native workflow, suite and artifact outcomes." },
                    evidence = new[] { _manifestPath },
                    review = new AgentBrdReview("ready", ["Checked the accepted envelope scope."], [])
                    {
                        NecessityAssessment = new(Decision: "The bounded envelope verification retains the approved behavior.")
                        { Applicable = false }
                    }
                }, Formats), [], [], [], null, null, null, null, []);
            }

            WriteVerifiedCandidate(request.WorkingDirectory);
            var changed = TestOnly ? new[] { _testFile } : [_sourceFile, _testFile];
            return new(CisAgentRunStates.Succeeded, 0, "envelope-implementation", JsonSerializer.Serialize(new
            {
                summary = "Run native verification for the scoped envelope change.",
                changedFiles = changed,
                validations = new[] { "Ran the declared workflow and reconciled the selected unit suite." },
                evidence = new[] { _manifestPath }
            }, Formats), changed, [], [], null, null, null, null, []);
        }

        public string WriteVerifiedCandidate(string root, bool replacement = false)
        {
            _implementationDirectory = root;
            var test = File.ReadAllText(Path.Combine(root, _testFile));
            WriteFixtureFile(root, _testFile, test + "\n// Native envelope regression.\n");
            if (!TestOnly) WriteFixtureFile(root, _sourceFile, Source.Replace("Capacity => 1",
                replacement ? "Capacity => 3" : "Capacity => 2", StringComparison.Ordinal));
            var nativeLine = new XElement("line", new XAttribute("number", 4), new XAttribute("hits", _scenario == "uncovered" ? 0 : 1));
            var nativeClass = new XElement("class", new XAttribute("filename", _sourceFile), new XElement("lines", nativeLine));
            WriteFixtureFile(root, Seed, new XElement("coverage", new XElement("packages",
                new XElement("package", new XElement("classes", nativeClass)))).ToString());

            var run = _workflow.Run(root, WorkflowId, replacement ? "REPLACEMENT-WORKFLOW" : "COVERAGE-WORKFLOW");
            Assert.True(run.ExitCode == 0, string.Join("; ", run.Diagnostics.Concat(
                run.Run?.Steps.Where(step => step.Status != "succeeded").Select(step => step.Id + ": " + step.Error) ?? [])));
            Assert.Collection(run.Run!.Steps, step => Assert.Equal(("build", "succeeded"), (step.Id, step.Status)),
                step => Assert.Equal(("unit", "succeeded"), (step.Id, step.Status)));
            var testing = new TestingService(new CisRepositoryContextResolver(), _workflow, [new TrxTestResultAdapter()]);
            var reconciled = testing.Reconcile(root, run.RunId!, [SuiteId]);
            Assert.True(reconciled.ExitCode == 0, string.Join("; ", reconciled.Diagnostics));
            var manifest = _manifest = Assert.IsType<TestRunManifest>(reconciled.Manifest);
            _manifestPath = ".cis/local/testing/scoped-runs/" + manifest.Scope!.Id + "/manifest.json";
            Assert.Equal("scope-passed", manifest.Status);
            Assert.Equal(run.Run.InputDigest, manifest.InputDigest);
            Assert.Equal(ConcreteReport, Assert.Single(manifest.Suites).Coverage!.SourcePath);
            Assert.Equal(1, Assert.Single(manifest.Suites).Passed);
            if (InvalidEvidence) AlterRetainedCoverage(root, manifest);

            return _manifestPath;
        }

        private void AlterRetainedCoverage(string root, TestRunManifest manifest)
        {
            var suite = Assert.Single(manifest.Suites);
            if (_scenario == "forged-zero")
            {
                Assert.Equal(1, suite.Coverage!.MeasuredLines);
                Assert.Equal(1, suite.Coverage.CoveredLines);
                Assert.Equal(1, suite.Coverage.ChangedProductionLines);
                var forged = manifest with
                {
                    Suites = [suite with { Coverage = suite.Coverage with
                        { Lines = 0, MeasuredLines = 0, CoveredLines = 0, ChangedProductionLines = 0 } }]
                };
                SaveAlteredManifest(forged);
                return;
            }

            var wrongPath = _scenario == "ambiguous" ? Results + "/second/coverage.cobertura.xml"
                : ".cis/local/testing/results/unrelated/coverage.cobertura.xml";
            var destination = Path.Combine(root, wrongPath);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(Path.Combine(root, ConcreteReport), destination);
            if (_scenario == "ambiguous") return;
            // The alternate report has identical bytes, and the altered manifest retains
            // valid scope, suite, workflow, and artifact bindings. Only its path is wrong.
            TestArtifact ReplaceCoverage(TestArtifact artifact) =>
                artifact.Kind == "coverage-result" ? artifact with { Path = wrongPath } : artifact;
            var redirected = manifest with
            {
                Artifacts = manifest.Artifacts.Select(ReplaceCoverage).ToArray(),
                Suites = [suite with { Artifacts = suite.Artifacts.Select(ReplaceCoverage).ToArray(),
                    Coverage = suite.Coverage! with { SourcePath = wrongPath } }]
            };
            SaveAlteredManifest(redirected);

            void SaveAlteredManifest(TestRunManifest altered)
            {
                Assert.True(altered.Scope!.Matches(altered));
                WriteFixtureFile(root, _manifestPath!, JsonSerializer.Serialize(altered, Formats));
            }
        }

        public void AssertReviewAndCompletionEvidence(CisFeatureStoryResult story, CisWorkspaceRepository participant,
            string authority, ICisGraphSnapshotReader graph)
        {
            var execution = Assert.Single(story.TaskProgress).Execution!;
            if (InvalidEvidence)
            {
                Assert.False(execution.Applied);
                Assert.Equal(0, _reviewCalls);
                Assert.Contains(story.Errors, error => error.Contains("Native build and selected-unit evidence is missing, invalid or stale",
                    StringComparison.Ordinal));
                return;
            }

            Assert.True(execution.Applied, string.Join("; ", story.Errors));
            Assert.Equal(1, _reviewCalls);
            var manifest = _manifest!;
            var suite = Assert.Single(manifest.Suites);
            Assert.Equal(TestOnly ? 0 : 1, suite.Coverage!.MeasuredLines);
            Assert.Equal(TestOnly || _scenario == "uncovered" ? 0 : 1, suite.Coverage.CoveredLines);
            Assert.Equal(TestOnly ? 0 : 1, suite.Coverage.ChangedProductionLines);
            Assert.Equal(0, suite.Coverage.UninstrumentedChangedFiles);

            foreach (var path in manifest.Artifacts.Select(artifact => artifact.Path).Append(_manifestPath!).Distinct(StringComparer.Ordinal))
            {
                var to = Path.Combine(_repository, path);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(Path.Combine(_implementationDirectory!, path), to);
            }
            var context = new CisRepositoryContextResolver().Resolve(_repository).Context!;
            Assert.Equal(manifest.InputDigest, CisExecutionIdentity.Capture(context));
            var implementer = Assert.Single(execution.Runs, run => run.Stage == "Implementation").RunId;
            var reviewer = Assert.Single(execution.Runs, run => run.Stage == "Review").RunId;
            var implementation = Artifact(authority, AgentService.RootPath + "/runs/" + implementer + "/manifest.json");
            using var runManifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(authority, implementation.Path)));
            var contract = runManifest.RootElement.GetProperty("taskContractDigest").GetString()!;
            var task = new PlanWorkItem("T1", "backend", "medium", null, null, "Verify envelope changes", ["E01"], [], [],
                "The focused envelope check verifies the accepted behavior.", "Run the scoped unit workflow.", "InProgress");
            var assessment = new EngineeringAssessment(1, true, [new("coverage", "Assess changed executable lines", true)], []);
            var policyPath = Path.Combine(_repository, CisEngineeringPolicy.RelativePath);
            var graphMetadata = graph.ReadMetadata(_repository);
            var receipt = EngineeringCompletionReview.Template("STORY-" + story.StoryId, task, policyPath, graphMetadata, assessment,
                manifest.InputDigest!, taskContractDigest: contract) with
            {
                ImplementerRunId = implementer,
                ReviewerRunId = reviewer,
                Implementation = implementation
            };
            IReadOnlyList<string> ReviewCoverage(EngineeringGateState state)
            {
                var path = Path.Combine(_repository, ".cis/local/envelope-coverage-receipt.json");
                File.WriteAllText(path, EngineeringCompletionReview.Serialize(receipt with
                {
                    Gates = [new("coverage", state, "Use the untouched scoped workflow coverage manifest.",
                        [Artifact(_repository, _manifestPath!)])]
                }));
                return EngineeringCompletionReview.Review(_repository, path, receipt.ChangeId, task, policyPath,
                    graphMetadata, assessment, manifest.InputDigest!, participant.DocumentationRoot, taskContractDigest: contract,
                    implementationTaskId: "T1-IMPLEMENT", implementationRepository: authority);
            }

            if (_scenario == "wildcard") Assert.Empty(ReviewCoverage(EngineeringGateState.Passed));
            else Assert.Contains("Gate 'coverage' lacks current successful native evidence", Assert.Single(ReviewCoverage(EngineeringGateState.Passed)),
                StringComparison.Ordinal);
            if (TestOnly) Assert.Empty(ReviewCoverage(EngineeringGateState.Inapplicable));
            else Assert.Contains("Gate 'coverage' lacks current successful native evidence", Assert.Single(ReviewCoverage(EngineeringGateState.Inapplicable)),
                StringComparison.Ordinal);
        }

        private static EngineeringEvidenceArtifact Artifact(string root, string path) =>
            new(path, "sha256:" + Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(root, path)))));
    }
}
