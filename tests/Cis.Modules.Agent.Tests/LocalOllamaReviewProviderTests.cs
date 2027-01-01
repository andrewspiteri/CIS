using System.Net;
using System.Text;
using System.Text.Json;
using Cis.Abstractions;

namespace Cis.Modules.Agent.Tests;

public sealed class LocalOllamaReviewProviderTests
{
    private const string Model = "local-coder:1.5b";
    private const string Digest = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string Status = """{"cloud":{"disabled":true}}""";
    private const string Review = """
        {"summary":"The normalized value is tested.","changedFiles":[],
         "validations":["Read the trim branch and its reported unit case"],"evidence":["Normalize.cs Trim"],
         "review":{"recommendation":"ready","strengths":["Trims the complete value"],"findings":[],
                   "necessityAssessment":{"applicable":false,"decision":"Direct correction to an existing helper"}}}
        """;

    [Fact]
    public void FreshReadOnlyReviewUsesThePinnedLocalModelAndRetainsGenerationReceipt()
    {
        var requests = new List<string>();
        var events = new List<CisAgentProviderEvent>();
        var provider = Provider(async (request, cancellation) =>
        {
            var uri = Assert.IsType<Uri>(request.RequestUri);
            Assert.Equal("http://127.0.0.1:11434", uri.GetLeftPart(UriPartial.Authority));
            requests.Add(uri.AbsolutePath);
            if (uri.AbsolutePath != "/api/generate") return IdentityResponse(uri.AbsolutePath);

            Assert.Equal(HttpMethod.Post, request.Method);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellation));
            Assert.Equal(Model, body.RootElement.GetProperty("model").GetString());
            Assert.Equal("Inspect the bounded synthetic review packet.", body.RootElement.GetProperty("prompt").GetString());
            Assert.Equal(JsonValueKind.Object, body.RootElement.GetProperty("format").ValueKind);
            Assert.False(body.RootElement.GetProperty("stream").GetBoolean());
            Assert.False(body.RootElement.TryGetProperty("tools", out _));
            return Generation();
        });

        var result = provider.Execute(Request(), events.Add, TestContext.Current.CancellationToken);

        Assert.Equal(CisAgentRunStates.Succeeded, result.Status);
        Assert.Equal(Review, result.Summary);
        Assert.StartsWith("ollama-receipt:sha256:", result.SessionId);
        var receipt = Assert.Single(events);
        Assert.Equal(result.SessionId, receipt.ProviderSessionId);
        using var entry = JsonDocument.Parse(receipt.RawJson!);
        Assert.True(entry.RootElement.GetProperty("cloudDisabled").GetBoolean());
        Assert.Equal(Digest, entry.RootElement.GetProperty("modelManifestSha256").GetString());
        Assert.Equal(64, entry.RootElement.GetProperty("responseSha256").GetString()!.Length);
        Assert.Equal(new[] { "/api/status", "/api/tags", "/api/version", "/api/generate", "/api/status", "/api/tags", "/api/version" }, requests);
    }

    [Theory]
    [InlineData("cloud-enabled")]
    [InlineData("no-cloud-proof")]
    [InlineData("different-digest")]
    [InlineData("no-context-proof")]
    public void UnverifiedDaemonOrModelNeverReceivesTaskPrompt(string reason)
    {
        var provider = Provider((request, _) => Task.FromResult(request.RequestUri!.AbsolutePath switch
        {
            "/api/status" when reason == "cloud-enabled" => Json("""{"cloud":{"disabled":false}}"""),
            "/api/status" when reason == "no-cloud-proof" => Json("{}"),
            "/api/tags" when reason == "different-digest" => Tags(new string('f', 64)),
            "/api/tags" when reason == "no-context-proof" => Tags(Digest, 4096),
            "/api/generate" => throw new InvalidOperationException("Task input must remain undisclosed."),
            var path => IdentityResponse(path)
        }));

        Assert.False(provider.Diagnose("unused").Available);
        var result = provider.Execute(Request(), _ => { }, TestContext.Current.CancellationToken);
        Assert.Equal(CisAgentRunStates.InvalidEvidence, result.Status);
        Assert.Null(result.SessionId);
    }

    [Fact]
    public void ModelChangeDuringGenerationInvalidatesTheReceipt()
    {
        var generated = false;
        var provider = Provider((request, _) =>
        {
            if (request.RequestUri!.AbsolutePath == "/api/generate")
            {
                generated = true;
                return Task.FromResult(Generation());
            }
            return Task.FromResult(request.RequestUri.AbsolutePath == "/api/tags" && generated
                ? Tags(new string('f', 64)) : IdentityResponse(request.RequestUri.AbsolutePath));
        });

        var result = provider.Execute(Request(), _ => throw new InvalidOperationException("A changed model has no valid receipt."),
            TestContext.Current.CancellationToken);

        Assert.True(generated);
        Assert.Equal(CisAgentRunStates.InvalidEvidence, result.Status);
        Assert.Null(result.SessionId);
    }

    [Theory]
    [InlineData("length", Review)]
    [InlineData("stop", "{}")]
    public void IncompleteOrMalformedGenerationCannotPass(string reason, string content)
    {
        var events = new List<CisAgentProviderEvent>();
        var provider = Provider((request, _) => Task.FromResult(request.RequestUri!.AbsolutePath == "/api/generate"
            ? Generation(reason, content) : IdentityResponse(request.RequestUri.AbsolutePath)));

        var result = provider.Execute(Request(), events.Add, TestContext.Current.CancellationToken);

        Assert.Equal(CisAgentRunStates.InvalidEvidence, result.Status);
        using var receipt = JsonDocument.Parse(Assert.Single(events).RawJson!);
        Assert.Equal(reason, receipt.RootElement.GetProperty("completionReason").GetString());
    }

    [Fact]
    public void OutOfScopeOrOversizeRequestsDoNotReachLoopback()
    {
        var provider = Provider((_, _) => throw new InvalidOperationException("Invalid input must never be sent."));
        var request = Request();

        Assert.Equal(CisAgentRunStates.Failed, provider.Execute(request with { Mode = CisAgentRunModes.Implement },
            _ => { }, TestContext.Current.CancellationToken).Status);
        Assert.Equal(CisAgentRunStates.Failed, provider.Execute(request with { AllowedCommands = ["git"] },
            _ => { }, TestContext.Current.CancellationToken).Status);
        Assert.Equal(CisAgentRunStates.InvalidEvidence, provider.Execute(request with { Prompt = new string('é', LocalOllamaReviewProvider.MaximumPromptBytes) },
            _ => { }, TestContext.Current.CancellationToken).Status);
    }

    private static LocalOllamaReviewProvider Provider(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        => new(Model, "sha256:" + Digest, () => new TestTransport(send));

    private static CisAgentExecutionRequest Request() => new("test-run", 1, LocalOllamaReviewProvider.ProviderName,
        "loopback-http", CisAgentRunModes.Review, CisAgentPermissions.ReadOnly, "unused",
        "Inspect the bounded synthetic review packet.", TimeSpan.FromSeconds(10), null, false, "test",
        new Dictionary<string, string>()) { Model = Model, TaskReview = true };

    private static HttpResponseMessage IdentityResponse(string path) => path switch
    {
        "/api/status" => Json(Status),
        "/api/version" => Json("""{"version":"0.40.26"}"""),
        "/api/tags" => Tags(Digest),
        _ => throw new InvalidOperationException(path)
    };

    private static HttpResponseMessage Tags(string digest, int contextLength = 32768) => Json(JsonSerializer.Serialize(new
    {
        models = new[] { new { name = Model, digest, details = new { format = "gguf", context_length = contextLength } } }
    }));

    private static HttpResponseMessage Generation(string reason = "stop", string content = Review) => Json(JsonSerializer.Serialize(new
    {
        model = Model, created_at = "2026-01-01T10:00:00Z", response = content, done = true, done_reason = reason,
        prompt_eval_count = 300, eval_count = 90
    }));

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class TestTransport(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => send(request, cancellationToken);
    }
}
