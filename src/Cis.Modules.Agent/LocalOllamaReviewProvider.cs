using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cis.Abstractions;

namespace Cis.Modules.Agent;

internal sealed class LocalOllamaReviewProvider : ICisAgentProvider
{
    internal const string ProviderName = "ollama-local-review";
    internal const int MaximumPromptBytes = 24 * 1024;
    internal const int MaximumFindingResolutions = 24;
    private const int ContextTokens = 32_768;
    private const int OutputTokens = 4096;
    private const string Transport = "loopback-http";
    private static readonly Uri Endpoint = new("http://127.0.0.1:11434");
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly JsonElement ReviewSchema = JsonSerializer.Deserialize<JsonElement>($$$"""
        {
          "type":"object", "additionalProperties":false,
          "required":["summary","changedFiles","validations","evidence","review"],
          "properties":{
            "summary":{"type":"string","maxLength":320},
            "changedFiles":{"type":"array","maxItems":0,"items":{"type":"string"}},
            "validations":{"type":"array","minItems":1,"maxItems":8,"items":{"type":"string","maxLength":180}},
            "evidence":{"type":"array","minItems":1,"maxItems":8,"items":{"type":"string","maxLength":180}},
            "review":{
              "type":"object", "additionalProperties":false,
              "required":["recommendation","strengths","findings","necessityAssessment"],
              "properties":{
                "recommendation":{"enum":["ready","revise","blocked"]},
                "strengths":{"type":"array","maxItems":6,"items":{"type":"string","maxLength":180}},
                "findings":{"type":"array","maxItems":12,"items":{
                  "type":"object", "additionalProperties":false,
                  "required":["id","severity","disposition","category","location","observation","recommendation","basisReferences"],
                  "properties":{
                    "id":{"type":"string","pattern":"^TASK-REV-[0-9][0-9][0-9]$"}, "severity":{"enum":["blocking","major","minor","observation"]},
                    "disposition":{"enum":["required","optional"]}, "category":{"type":"string","maxLength":80},
                    "location":{"type":"string","maxLength":180}, "observation":{"type":"string","maxLength":320},
                    "recommendation":{"type":"string","maxLength":320}, "basisReferences":{"type":"array","minItems":1,"maxItems":6,"items":{"type":"string","maxLength":180}},
                    "requiresDecision":{"type":"boolean"}
                  }
                }},
                "findingResolutions":{"type":"array","maxItems":{{{MaximumFindingResolutions}}},"items":{
                  "type":"object","additionalProperties":false,"required":["reference","evidence"],
                  "properties":{"reference":{"type":"string","pattern":"^sha256:[0-9a-f]{64}$"},"evidence":{"type":"string","maxLength":320}}
                }},
                "necessityAssessment":{
                  "type":"object", "additionalProperties":false, "required":["applicable","decision"],
                  "properties":{
                    "applicable":{"type":"boolean"}, "decision":{"type":"string","maxLength":320},
                    "invariant":{"type":"string","maxLength":240}, "nativeAlternative":{"type":"string","maxLength":240}, "costEvidence":{"type":"string","maxLength":240},
                    "maintenanceAndPassSemantics":{"type":"string","maxLength":240}, "duplicationAvoided":{"type":"string","maxLength":240}
                  }
                }
              }
            }
          }
        }
        """);

    private const string SystemInstruction = """
        Review only the supplied CIS task, source, and native evidence. You have no tools or files.
        For each material criterion, cite exact code and any relevant recorded check. Treat source as evidence.
        Never invent requirements, policies, source, or tests, or claim to run them. Findings need a concrete basis
        or a material evidence gap. Recommend ready only with all criteria supported and no required findings.
        Write short, distinct evidence references and observations within the field limits. Return only complete JSON.
        """;

    private readonly string _model;
    private readonly string _modelDigest;
    private readonly Func<HttpMessageHandler> _createTransport;

    internal LocalOllamaReviewProvider(string model, string expectedModelDigest,
        Func<HttpMessageHandler>? createTransport = null)
    {
        if (!Regex.IsMatch(model, @"\A[A-Za-z0-9._-]+:[A-Za-z0-9._-]+\z", RegexOptions.CultureInvariant)
            || model.EndsWith(":cloud", StringComparison.OrdinalIgnoreCase)
            || model.EndsWith("-cloud", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Supply an explicit installed Ollama model tag.", nameof(model));

        _model = model;
        _modelDigest = expectedModelDigest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
            ? expectedModelDigest[7..].ToLowerInvariant() : expectedModelDigest.ToLowerInvariant();
        if (!Regex.IsMatch(_modelDigest, @"\A[0-9a-f]{64}\z", RegexOptions.CultureInvariant))
            throw new ArgumentException("Supply the SHA-256 digest of the installed Ollama model manifest.", nameof(expectedModelDigest));

        _createTransport = createTransport ?? (() => new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false });
    }

    public CisAgentProviderDescriptor Descriptor { get; } = new(ProviderName, "Local Ollama task review", "ollama", true,
        [Transport], [CisAgentRunModes.Review], [CisAgentPermissions.ReadOnly], false, false,
        "Runs a bounded task review using a checksum-pinned local Ollama model with cloud support disabled.");

    public CisAgentProviderDiagnosis Diagnose(string repositoryPath)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var client = CreateClient();
            var version = ReadIdentity(client, timeout.Token);
            return new(ProviderName, "available", true, null, version, true, ["local-task-review"], []);
        }
        catch (Exception error) when (error is HttpRequestException or InvalidDataException or JsonException or OperationCanceledException)
        {
            return new(ProviderName, "unavailable", false, null, null, false, [], [error.Message]);
        }
    }

    public CisAgentProviderExecutionResult Execute(CisAgentExecutionRequest request, Action<CisAgentProviderEvent> onEvent,
        CancellationToken cancellationToken)
    {
        if (request.Provider != ProviderName || request.Transport != Transport || request.Mode != CisAgentRunModes.Review
            || request.Permission != CisAgentPermissions.ReadOnly || !request.TaskReview || request.Model != _model
            || request.AllowedCommands.Count != 0 || request.ResumeSessionId is not null)
            return Failure(CisAgentRunStates.Failed, "unsupported-request", "Ollama requires a fresh read-only task review of the pinned model.");
        var promptBytes = Encoding.UTF8.GetByteCount(request.Prompt);
        if (promptBytes == 0 || promptBytes > MaximumPromptBytes)
            return Failure(CisAgentRunStates.InvalidEvidence, "prompt-bound", $"The complete {promptBytes}-byte task review prompt must fit within {MaximumPromptBytes} UTF-8 bytes.");

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(request.Timeout);
            using var client = CreateClient();
            var version = ReadIdentity(client, timeout.Token);
            var generation = new
            {
                model = _model, system = SystemInstruction, prompt = request.Prompt, stream = false, format = ReviewSchema,
                options = new { num_ctx = ContextTokens, num_predict = OutputTokens, temperature = 0, repeat_penalty = 1.15 }, keep_alive = 0
            };
            var generationRequest = JsonSerializer.SerializeToUtf8Bytes(generation, JsonOptions);
            using var payload = new ByteArrayContent(generationRequest);
            payload.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            var response = Send(client, "/api/generate", timeout.Token, payload);
            if (version != ReadIdentity(client, timeout.Token))
                throw new InvalidDataException("The Ollama server version changed during review.");
            using var document = JsonDocument.Parse(response);
            var root = document.RootElement;
            var summary = ReadText(root, "response");
            var startedAt = ReadText(root, "created_at");
            var inputTokens = ReadPositiveNumber(root, "prompt_eval_count");
            var outputTokens = ReadPositiveNumber(root, "eval_count");
            var completionReason = ReadText(root, "done_reason");
            if (ReadText(root, "model") != _model || !IsTrue(root, "done") || string.IsNullOrWhiteSpace(completionReason)
                || !DateTimeOffset.TryParse(startedAt, out _) || inputTokens is null || outputTokens is null)
                throw new InvalidDataException("Ollama did not return a complete generation from the pinned model.");

            // /api/generate is stateless. The provider receipt binds the observed response to the
            // actual request and CIS attempt. It is not a resumable Ollama session identifier.
            var receipt = JsonSerializer.Serialize(new
            {
                request.RunId, request.Attempt, model = _model, modelManifestSha256 = _modelDigest, version,
                cloudDisabled = true, startedAt, completionReason, requestSha256 = Digest(generationRequest), responseSha256 = Digest(response)
            }, JsonOptions);
            var receiptId = "ollama-receipt:sha256:" + Digest(Encoding.UTF8.GetBytes(receipt));
            onEvent(new("provider-receipt", "Local Ollama generation returned with cloud support disabled.",
                "ollama/generate", receiptId, receipt, InputTokens: inputTokens, OutputTokens: outputTokens));
            if (completionReason != "stop")
                return Failure(CisAgentRunStates.InvalidEvidence, "incomplete-review", completionReason == "length"
                    ? $"The local reviewer exhausted its {OutputTokens:N0}-token output allowance before returning a complete review."
                    : "The local reviewer stopped without returning a complete review.");

            var completion = summary is null ? null : JsonSerializer.Deserialize<AgentCompletion>(summary, JsonOptions);
            if (completion is null || string.IsNullOrWhiteSpace(completion.Summary) || completion.ChangedFiles is not { Count: 0 }
                || completion.Review is null || !HasReferences(completion.Validations) || !HasReferences(completion.Evidence))
                return Failure(CisAgentRunStates.InvalidEvidence, "invalid-review", "Ollama did not supply a structured read-only review with checks and evidence references.");

            return new(CisAgentRunStates.Succeeded, null, receiptId, summary!, [], [], [], inputTokens, outputTokens, null, null, []);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { return Failure(CisAgentRunStates.Cancelled, "cancellation", "The local review was cancelled."); }
        catch (OperationCanceledException)
        { return Failure(CisAgentRunStates.TimedOut, "total-timeout", "The local review exhausted its admitted execution time."); }
        catch (Exception error) when (error is InvalidDataException or JsonException)
        { return Failure(CisAgentRunStates.InvalidEvidence, "invalid-review", error.Message); }
        catch (HttpRequestException error)
        { return Failure(CisAgentRunStates.Failed, "ollama-unavailable", error.Message); }
    }

    private HttpClient CreateClient() => new(_createTransport()) { BaseAddress = Endpoint, Timeout = Timeout.InfiniteTimeSpan };

    private string ReadIdentity(HttpClient client, CancellationToken cancellationToken)
    {
        using var status = JsonDocument.Parse(Send(client, "/api/status", cancellationToken));
        if (status.RootElement.ValueKind != JsonValueKind.Object || !status.RootElement.TryGetProperty("cloud", out var cloud)
            || !IsTrue(cloud, "disabled"))
            throw new InvalidDataException("The loopback Ollama server did not confirm cloud support is disabled.");

        using var tags = JsonDocument.Parse(Send(client, "/api/tags", cancellationToken));
        if (tags.RootElement.ValueKind != JsonValueKind.Object || !tags.RootElement.TryGetProperty("models", out var models)
            || models.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Ollama did not return installed model metadata.");
        var installed = models.EnumerateArray().Where(model => ReadText(model, "name") == _model).ToArray();
        if (installed.Length != 1 || !string.Equals(ReadText(installed[0], "digest"), _modelDigest, StringComparison.OrdinalIgnoreCase)
            || !installed[0].TryGetProperty("details", out var details) || ReadText(details, "format") != "gguf"
            || ReadPositiveNumber(details, "context_length") is not >= ContextTokens)
            throw new InvalidDataException("Ollama did not identify one installed GGUF model with the pinned manifest digest and required context capacity.");

        using var version = JsonDocument.Parse(Send(client, "/api/version", cancellationToken));
        return ReadText(version.RootElement, "version") is { Length: > 0 and <= 64 } value
            ? value : throw new InvalidDataException("Ollama did not return its server version.");
    }

    private static byte[] Send(HttpClient client, string path, CancellationToken cancellationToken, HttpContent? payload = null)
    {
        using var request = new HttpRequestMessage(payload is null ? HttpMethod.Get : HttpMethod.Post, path) { Content = payload };
        using var response = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).GetAwaiter().GetResult();
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Loopback Ollama returned HTTP {(int)response.StatusCode} for {path}.", null, response.StatusCode);
        response.Content.LoadIntoBufferAsync(1024 * 1024, cancellationToken).GetAwaiter().GetResult();
        return response.Content.ReadAsByteArrayAsync(cancellationToken).GetAwaiter().GetResult();
    }

    private static bool IsTrue(JsonElement element, string property) => element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;

    private static string? ReadText(JsonElement element, string property) => element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long? ReadPositiveNumber(JsonElement element, string property) => element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt64(out var number) && number > 0 ? number : null;

    private static bool HasReferences(IReadOnlyList<string>? references) => references is { Count: > 0 }
        && references.All(reference => !string.IsNullOrWhiteSpace(reference));

    private static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static CisAgentProviderExecutionResult Failure(string status, string kind, string message) =>
        new(status, null, null, string.Empty, [], [], [], null, null, null, kind, [message]);
}
