using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cis.Abstractions;
using Cis.Modules.Agent;
using Cis.Modules.Repository;

namespace Cis.Modules.Brd.Tests;

public sealed partial class FeatureIntakeTests
{
    [Theory]
    [InlineData("unchanged")]
    [InlineData("unrelated-product-decision")]
    [InlineData("consumed-prerequisite")]
    [InlineData("owner-task-contract")]
    [InlineData("candidate-substitution")]
    [InlineData("native-evidence-substitution")]
    [InlineData("finding-continuation")]
    public void RetainedLocalReviewAppliesOnlyCurrentAndIndependentlyAcceptedEvidence(string scenario)
        => VerifyScopedNativeStory("wildcard", scenario);

    private static void VerifyRetainedLocalCandidate(string scenario, Fixture fixture, FeatureIntakeService feature,
        ScopedNativeCoverage native, RetainedFixtureReviewer reviewer, CisWorkspaceRepository participant,
        string storyId, string actor, CisFeatureScopeRequest scope, string controlFile, string approvedControl, Action amendOwnerContract)
    {
        const string taskId = "T1";
        const string sourcePath = "src/Envelope.cs";
        const string testPath = "tests/EnvelopeTests.cs";
        var target = participant.RepositoryPath;
        var baseline = FixtureGit(target, "rev-parse", "HEAD");
        var baselineSource = File.ReadAllText(Path.Combine(target, sourcePath));
        var baselineTests = File.ReadAllText(Path.Combine(target, testPath));
        var candidate = Path.Combine(target, ".cis", "local", "candidate");
        FixtureGit(target, "worktree", "add", "--detach", candidate, baseline);
        var nativeManifest = Path.Combine(candidate, native.WriteVerifiedCandidate(candidate));
        var candidateContext = new CisRepositoryContextResolver().Resolve(candidate).Context!;
        var request = new CisLocalStoryReviewRequest(candidate, CisExecutionIdentity.Capture(candidateContext)!,
            "Fixture local implementer", RetainedFixtureReviewer.Model, RetainedFixtureReviewer.ModelDigest);
        var cancellation = TestContext.Current.CancellationToken;

        CisFeatureStoryResult Preview(CisLocalStoryReviewRequest local) =>
            feature.ExecuteStoryTask(fixture.Authority, scope.Slug, storyId, taskId, cancellation: cancellation, localCandidate: local);
        CisFeatureStoryResult Execute(CisLocalStoryReviewRequest local)
        {
            var preview = Preview(local);
            return preview.Errors.Count > 0 ? preview : feature.ExecuteStoryTask(fixture.Authority, scope.Slug, storyId, taskId,
                true, preview.PlanHash, preview.Revision, preview.ExecutionPlan!.Hash, actor, cancellation: cancellation, localCandidate: local);
        }
        void AssertParticipantUnchanged()
        {
            Assert.Equal(baseline, FixtureGit(target, "rev-parse", "HEAD"));
            Assert.Empty(FixtureGit(target, "status", "--porcelain"));
            Assert.Equal(baselineSource, File.ReadAllText(Path.Combine(target, sourcePath)));
            Assert.Equal(baselineTests, File.ReadAllText(Path.Combine(target, testPath)));
        }

        var preview = Preview(request);
        Assert.Empty(preview.Errors);
        Assert.Null(preview.ExecutionPlan!.Implementation);
        Assert.True(preview.ExecutionPlan.Review!.IsLocal);
        Assert.Empty(reviewer.Prompts);

        if (scenario == "finding-continuation") reviewer.Answers.Enqueue(_ => RetainedFixtureReviewer.Blocked);
        var initial = Execute(request);
        Assert.True(reviewer.Prompts.Count == 1, string.Join("; ", initial.Errors));
        var prompt = Assert.Single(reviewer.Prompts);
        Assert.Contains("Keep retained envelopes versioned.", prompt, StringComparison.Ordinal);
        Assert.Contains("Keep accepted envelopes versioned and verify their handling.", prompt, StringComparison.Ordinal);
        Assert.Contains("OWNER-CONTROL", prompt, StringComparison.Ordinal);
        Assert.Contains("The envelope work and its verification.", prompt, StringComparison.Ordinal);
        Assert.Contains("src/Envelope.cs", prompt, StringComparison.Ordinal);
        Assert.Contains("envelope-unit", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("directly staffed desk", prompt, StringComparison.Ordinal);
        AssertParticipantUnchanged();

        var reviewed = Assert.IsType<CisStoryExecutionResult>(Assert.Single(initial.TaskProgress).Execution);
        var evidence = Assert.IsType<CisLocalStoryReviewEvidence>(reviewed.LocalReview);
        var apply = request with { ApplyReviewed = true };
        if (scenario == "finding-continuation")
        {
            Assert.Equal("blocked", reviewed.Status);
            var feedback = Assert.Single(Assert.Single(initial.TaskProgress).ReviewFeedback!, answer => answer.Disposition == "required");
            Assert.True(feedback.RequiresDecision);
            Assert.Contains(Assert.Single(initial.TaskProgress).ReviewFeedback!, answer => answer.Disposition == "optional");
            Assert.NotEmpty(Preview(apply).Errors);

            reviewer.Answers.Enqueue(_ => "{}");
            var invalidAttempt = Execute(request);
            Assert.NotEmpty(invalidAttempt.Errors);
            var retained = Assert.Single(invalidAttempt.TaskProgress);
            Assert.Equal(evidence, retained.Execution!.LocalReview);
            Assert.Contains(retained.ReviewFeedback!, answer => answer.Disposition == "required" && answer.BasisHash == feedback.BasisHash);
            Assert.Contains(retained.ReviewFeedback!, answer => answer.Disposition == "optional");
            Assert.NotEmpty(Preview(apply).Errors);
            AssertParticipantUnchanged();

            // A well-formed recommendation still needs to address the outstanding material finding.
            var omitted = Execute(request);
            Assert.NotEmpty(omitted.Errors);
            Assert.Equal(evidence, Assert.Single(omitted.TaskProgress).Execution!.LocalReview);
            Assert.NotEmpty(Preview(apply).Errors);
            AssertParticipantUnchanged();

            const string response = "The fixture owner confirms that the envelope capacity remains bounded at two.";
            var answered = feature.SaveStoryFeedback(fixture.Authority, new(scope.Slug, storyId, taskId, omitted.PlanHash!,
                omitted.Revision!, actor, new() { [feedback.Id] = response })
            { ExpectedBasisHashes = new Dictionary<string, string> { [feedback.Id] = feedback.BasisHash! } });
            Assert.Empty(answered.Errors);
            var current = Assert.Single(answered.TaskProgress);
            Assert.Contains(current.ReviewFeedback!, answer => answer.Answer == response && answer.Actor == actor);
            var reference = Assert.Single(current.Work!.Control!.Work!.RequiredCorrectionFindingReferences!);
            reviewer.Answers.Enqueue(reviewPrompt =>
            {
                Assert.Contains(reference, reviewPrompt, StringComparison.Ordinal);
                Assert.Contains(response, reviewPrompt, StringComparison.Ordinal);
                Assert.Contains("Confirm the accepted capacity boundary", reviewPrompt, StringComparison.Ordinal);
                return RetainedFixtureReviewer.Resolve(reference);
            });
            var renewed = Execute(request);
            Assert.Empty(renewed.Errors);
            var ready = Assert.Single(renewed.TaskProgress);
            Assert.Equal("ready-to-apply", ready.Execution!.Status);
            Assert.Single(ready.ReviewFeedback!, answer => answer.Disposition == "optional");
            Assert.DoesNotContain(ready.ReviewFeedback!, answer => answer.Disposition == "required");
            AssertParticipantUnchanged();
        }
        else
        {
            Assert.Empty(initial.Errors);
            Assert.Equal("ready-to-apply", reviewed.Status);
        }

        if (scenario == "consumed-prerequisite")
        {
            File.WriteAllText(controlFile, approvedControl.Replace("Keep retained envelopes versioned.",
                "Keep retained envelopes versioned under the amended storage direction.", StringComparison.Ordinal));
            var renewed = feature.SaveScope(fixture.Authority, scope with
                { ExpectedRevision = feature.Wizard(fixture.Authority, scope.Slug).Revision! });
            Assert.Empty(renewed.Errors);
            // The execution-only authority renewal leaves the original task approval current.
            var current = feature.Story(fixture.Authority, scope.Slug, storyId, false);
            Assert.Equal(initial.PlanHash, current.PlanHash);
            Assert.True(Assert.Single(current.TaskProgress).CanExecute);
        }
        else if (scenario == "owner-task-contract")
        {
            amendOwnerContract();
            var current = feature.Story(fixture.Authority, scope.Slug, storyId, false);
            Assert.Equal(initial.PlanHash, current.PlanHash);
            Assert.True(Assert.Single(current.TaskProgress).CanExecute);
        }
        else if (scenario == "unrelated-product-decision")
        {
            fixture.Baseline.Digest = "sha256:revised-product-decision";
            WriteFixtureFile(fixture.Authority, Assert.Single(scope.Obligations!, item => item.Id == "PRODUCT-CHANNEL").Path!,
                "# Product channel\n\nThe unrelated intake channel changes to a staffed counter.\n");
            var renewed = feature.SaveScope(fixture.Authority, scope with
                { ExpectedRevision = feature.Wizard(fixture.Authority, scope.Slug).Revision! });
            Assert.Empty(renewed.Errors);
        }
        else if (scenario == "candidate-substitution")
        {
            native.WriteVerifiedCandidate(candidate, replacement: true);
            apply = apply with { InputDigest = CisExecutionIdentity.Capture(candidateContext)! };
            Assert.NotEqual(request.InputDigest, apply.InputDigest);
        }
        else if (scenario == "native-evidence-substitution")
        {
            // The parser still accepts this manifest, but it no longer has the reviewed bytes.
            File.AppendAllText(nativeManifest, "\n");
        }

        var calls = reviewer.RequestCount;
        var attempted = Execute(apply);
        Assert.Equal(calls, reviewer.RequestCount);
        var final = Assert.Single(feature.Story(fixture.Authority, scope.Slug, storyId, false).TaskProgress);
        if (scenario is "consumed-prerequisite" or "owner-task-contract" or "candidate-substitution" or "native-evidence-substitution")
        {
            Assert.NotEmpty(attempted.Errors);
            Assert.False(final.Execution!.Applied);
            Assert.Equal(evidence, final.Execution.LocalReview);
            if (scenario is "consumed-prerequisite" or "owner-task-contract") Assert.Equal("review-stale", final.Execution.Status);
            if (scenario == "native-evidence-substitution")
                Assert.Contains(attempted.Errors, error => error.Contains("native selected-test evidence changed", StringComparison.Ordinal));
            AssertParticipantUnchanged();
        }
        else
        {
            Assert.Empty(attempted.Errors);
            Assert.True(final.Execution!.Applied);
            Assert.Equal("reviewed", final.Execution.Status);
            Assert.Equal(request.InputDigest, CisExecutionIdentity.Capture(new CisRepositoryContextResolver().Resolve(target).Context!));
            Assert.Equal(File.ReadAllText(Path.Combine(candidate, sourcePath)), File.ReadAllText(Path.Combine(target, sourcePath)));
            Assert.Equal(File.ReadAllText(Path.Combine(candidate, testPath)), File.ReadAllText(Path.Combine(target, testPath)));
        }
    }

    private static void AmendRetainedReviewOwnerContract(string authority, string changeId, string taskId, ICisEngineeringTaskContractReader planner)
    {
        var digest = planner.ReadTaskDigest(authority, changeId, taskId);
        var directory = Path.Combine(authority, "docs", "cis", "changes", changeId);
        var planPath = Path.Combine(directory, "plan.json");
        var plan = JsonNode.Parse(File.ReadAllText(planPath))!;
        var task = Assert.Single(plan["workItems"]!.AsArray(), item => item!["id"]!.GetValue<string>() == taskId)!;
        var oldCriterion = task["acceptanceCriteria"]!.GetValue<string>();
        var newCriterion = oldCriterion + " Record the accepted capacity boundary.";
        task["acceptanceCriteria"] = newCriterion;
        var taskPath = Path.Combine(directory, task["taskPath"]!.GetValue<string>());
        var document = File.ReadAllText(taskPath);
        Assert.Contains(oldCriterion, document, StringComparison.Ordinal);
        // Model a consistent canonical amendment without reopening the local review or the story plan.
        File.WriteAllText(taskPath, document.Replace(oldCriterion, newCriterion, StringComparison.Ordinal));
        File.WriteAllText(planPath, plan.ToJsonString());
        Assert.NotEqual(digest, planner.ReadTaskDigest(authority, changeId, taskId));
    }

    private sealed class RetainedFixtureReviewer
    {
        public const string Model = "fixture-review:local";
        public static string ModelDigest { get; } = new('a', 64);
        public List<string> Prompts { get; } = [];
        public Queue<Func<string, string>> Answers { get; } = [];
        public int RequestCount { get; private set; }

        private const string Ready = """
            {"summary":"Accepted the versioned envelope change.","changedFiles":[],
             "validations":["Checked Envelope.cs capacity and the native test result."],"evidence":["src/Envelope.cs","envelope-unit"],
             "review":{"recommendation":"ready","strengths":["The unchanged version flag remains true."],"findings":[],
                       "necessityAssessment":{"applicable":false,"decision":"The candidate adjusts an existing capacity."}}}
            """;

        public const string Blocked = """
            {"summary":"Envelope capacity requires its owner's direction.","changedFiles":[],
             "validations":["Checked the versioned envelope and the native test result."],"evidence":["src/Envelope.cs","envelope-unit"],
             "review":{"recommendation":"blocked","strengths":["The unchanged version flag remains true."],"findings":[
                 {"id":"TASK-REV-001","severity":"major","disposition":"required","category":"authority","location":"src/Envelope.cs:4",
                  "observation":"Confirm the accepted capacity boundary for retained envelopes.","recommendation":"Record the owner's bounded capacity decision.","basisReferences":["E01"],"requiresDecision":true},
                 {"id":"TASK-REV-002","severity":"minor","disposition":"optional","category":"readability","location":"tests/EnvelopeTests.cs:2",
                  "observation":"The test comment could name the version flag.","recommendation":"Consider a more specific description.","basisReferences":["E01"]}],
                 "necessityAssessment":{"applicable":false,"decision":"The candidate adjusts an existing capacity."}}}
            """;

        public static string Resolve(string reference) => Ready.Replace("\"findings\":[]",
            "\"findings\":[],\"findingResolutions\":" + JsonSerializer.Serialize(new[]
            {
                new { reference, evidence = "The owner's recorded answer permits two; src/Envelope.cs:4 stays at two and the native envelope-unit result passed." }
            }), StringComparison.Ordinal);

        public HttpMessageHandler CreateTransport() => new Transport(this);

        private sealed class Transport(RetainedFixtureReviewer reviewer) : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var uri = Assert.IsType<Uri>(request.RequestUri);
                Assert.Equal("http://127.0.0.1:11434", uri.GetLeftPart(UriPartial.Authority));
                reviewer.RequestCount++;
                var body = uri.AbsolutePath switch
                {
                    "/api/status" => """{"cloud":{"disabled":true}}""",
                    "/api/version" => """{"version":"0.40.26"}""",
                    "/api/tags" => JsonSerializer.Serialize(new
                    {
                        models = new[] { new { name = Model, digest = ModelDigest, details = new { format = "gguf", context_length = 32768 } } }
                    }),
                    "/api/generate" => await Generate(request, cancellationToken),
                    _ => throw new InvalidOperationException(uri.AbsolutePath)
                };
                return new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            }

            private async Task<string> Generate(HttpRequestMessage request, CancellationToken token)
            {
                Assert.Equal(HttpMethod.Post, request.Method);
                using var generation = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
                Assert.Equal(Model, generation.RootElement.GetProperty("model").GetString());
                Assert.False(generation.RootElement.TryGetProperty("tools", out _));
                var prompt = generation.RootElement.GetProperty("prompt").GetString()!;
                reviewer.Prompts.Add(prompt);
                return JsonSerializer.Serialize(new
                {
                    model = Model, created_at = "2026-01-01T10:00:00Z",
                    response = reviewer.Answers.TryDequeue(out var answer) ? answer(prompt) : Ready,
                    done = true, done_reason = "stop", prompt_eval_count = 300, eval_count = 90
                });
            }
        }
    }
}
