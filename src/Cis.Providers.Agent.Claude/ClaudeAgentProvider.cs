using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cis.Abstractions;

namespace Cis.Providers.Agent.Claude;

public sealed class ClaudeAgentProvider : ICisAgentProvider
{
    private const int MaximumRawJsonCharacters = 64 * 1024;
    private readonly string _executable;

    public ClaudeAgentProvider() : this("claude") { }
    public ClaudeAgentProvider(string executable) => _executable = executable;

    public CisAgentProviderDescriptor Descriptor { get; } = new(
        "claude", "Claude Code", "local-cli", true,
        ["stream-json"],
        [CisAgentRunModes.Plan, CisAgentRunModes.Implement, CisAgentRunModes.Review],
        [CisAgentPermissions.ReadOnly, CisAgentPermissions.WorkspaceWrite],
        true, false,
        "Uses Claude Code print mode with structured streaming JSON and an explicit predeclared permission mode.");

    public CisAgentProviderDiagnosis Diagnose(string repositoryPath)
    {
        var version = Probe(["--version"], repositoryPath);
        if (version is null)
            return new(Descriptor.Id, "executable-missing", false, _executable, null, false, [],
                [$"Claude executable '{_executable}' is unavailable or did not return a version."]);
        var auth = Probe(["auth", "status", "--json"], repositoryPath);
        var authenticated = auth is not null && (auth.Contains("loggedIn\":true", StringComparison.OrdinalIgnoreCase)
            || auth.Contains("authenticated\":true", StringComparison.OrdinalIgnoreCase));
        return new(Descriptor.Id, authenticated ? "ready" : "authentication-unavailable", authenticated,
            _executable, FirstLine(version), authenticated,
            ["stream-json", "resume", "predeclared-permissions"],
            authenticated ? [] : ["Claude Code is installed but no provider-native authenticated session was confirmed."]);
    }

    public CisAgentProviderExecutionResult Execute(CisAgentExecutionRequest request, Action<CisAgentProviderEvent> onEvent, CancellationToken cancellationToken)
    {
        if (request.Transport != "stream-json") return Failure("unsupported-transport", $"Claude transport '{request.Transport}' is unsupported.");
        var start = new ProcessStartInfo(_executable) { WorkingDirectory = request.WorkingDirectory, UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("-p");
        start.ArgumentList.Add("--input-format"); start.ArgumentList.Add("text");
        start.ArgumentList.Add("--output-format"); start.ArgumentList.Add("stream-json");
        start.ArgumentList.Add("--verbose");
        start.ArgumentList.Add("--permission-mode");
        start.ArgumentList.Add(request.Permission == CisAgentPermissions.WorkspaceWrite ? "acceptEdits" : "plan");
        if (request.ResumeSessionId is not null) { start.ArgumentList.Add("--resume"); start.ArgumentList.Add(request.ResumeSessionId); }
        start.Environment.Clear();
        foreach (var pair in request.Environment) start.Environment[pair.Key] = pair.Value;

        string? session = null;
        var summary = new StringBuilder();
        long? input = null, output = null;
        decimal? cost = null;
        var diagnostics = new List<string>();
        var invalid = false;
        CisAgentProcessResult process;
        try
        {
            process = CisAgentProcessRunner.RunLines(start, request.Prompt, request.Timeout, line =>
            {
                var parsed = ParseEvent(line, ref session, summary, ref input, ref output, ref cost);
                if (parsed.Kind == "invalid-provider-event") invalid = true;
                onEvent(parsed);
            }, line => onEvent(new("provider-stderr", Redact(line))), cancellationToken,
                onStarted: (id, started) => onEvent(new("process-started", $"Claude process {id} started.", ProcessId: id, ProcessStartedAtUtc: started.ToString("O"))),
                startupTimeout: request.StartupTimeout, idleTimeout: request.IdleTimeout);
        }
        catch (Win32Exception exception) { return Failure("missing-prerequisite", Redact(exception.Message)); }

        if (process.OutputTruncated) diagnostics.Add("Provider output exceeded the configured bound.");
        if (!string.IsNullOrWhiteSpace(process.StandardError)) diagnostics.Add(Redact(process.StandardError));
        var status = process.Cancelled ? CisAgentRunStates.Cancelled
            : process.TimedOut ? CisAgentRunStates.TimedOut
            : process.OutputTruncated || invalid ? CisAgentRunStates.InvalidEvidence
            : process.ExitCode == 0 ? CisAgentRunStates.Succeeded : CisAgentRunStates.Failed;
        return new(status, process.ExitCode, session, summary.ToString().Trim(), [], [], [], input, output, cost,
            process.Cancelled ? "cancellation" : process.TimedOut ? process.TimeoutKind ?? "timeout" : process.OutputTruncated || invalid ? "invalid-evidence" : process.ExitCode == 0 ? null
                : process.StandardError.Contains("permission", StringComparison.OrdinalIgnoreCase) || process.StandardError.Contains("approval", StringComparison.OrdinalIgnoreCase)
                    ? "permission-required" : "provider-failure",
            diagnostics);
    }

    internal static CisAgentProviderEvent ParseEvent(string line, ref string? session, StringBuilder summary, ref long? input, ref long? output, ref decimal? cost)
    {
        if (line.Length > MaximumRawJsonCharacters) return new("invalid-provider-event", "Claude streaming event exceeded the size limit.");
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            var type = Text(root, "type") ?? "unknown";
            session ??= Text(root, "session_id") ?? Text(root, "sessionId");
            if (root.TryGetProperty("usage", out var usage))
            {
                input = Number(usage, "input_tokens") ?? input;
                output = Number(usage, "output_tokens") ?? output;
            }
            if (root.TryGetProperty("total_cost_usd", out var total) && total.TryGetDecimal(out var amount)) cost = amount;
            if (type == "result")
            {
                var result = Text(root, "result");
                if (!string.IsNullOrWhiteSpace(result)) { summary.Clear(); summary.Append(result); }
            }
            else if (type == "assistant" && root.TryGetProperty("message", out var message) && message.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in content.EnumerateArray())
                    if (Text(item, "type") == "text" && Text(item, "text") is { Length: > 0 } text)
                    { if (summary.Length > 0) summary.AppendLine(); summary.Append(text); }
            }
            return new("provider-event", type, type, session, Limit(line), InputTokens: input, OutputTokens: output, Cost: cost);
        }
        catch (JsonException) { return new("invalid-provider-event", "Claude emitted malformed streaming JSON."); }
    }

    private string? Probe(string[] arguments, string repositoryPath)
    {
        try
        {
            var start = new ProcessStartInfo(_executable) { WorkingDirectory = repositoryPath, UseShellExecute = false, CreateNoWindow = true };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            var result = CisProcessSafety.Run(start, TimeSpan.FromSeconds(8), 16_384);
            if (result.TimedOut || result.OutputTruncated || result.ExitCode != 0) return null;
            return string.IsNullOrWhiteSpace(result.StandardOutput) ? result.StandardError.Trim() : result.StandardOutput.Trim();
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException) { return null; }
    }

    private static string? Text(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static long? Number(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.TryGetInt64(out var number) ? number : null;
    private static string FirstLine(string value) => value.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? value.Trim();
    private static string Limit(string value) => value.Length <= MaximumRawJsonCharacters ? value : value[..MaximumRawJsonCharacters];
    private static string Redact(string value)
    {
        var redacted = Regex.Replace(value,
            "(?i)([\\\"']?(?:api[-_ ]?key|token|authorization|password)[\\\"']?\\s*[:=]\\s*)[^\\r\\n,;}]+",
            "$1[REDACTED]");
        return Limit(Regex.Replace(redacted, "(?i)(bearer\\s+)[A-Za-z0-9._~+/-]+=*", "$1[REDACTED]"));
    }
    private static CisAgentProviderExecutionResult Failure(string kind, string message)
        => new(CisAgentRunStates.Failed, null, null, string.Empty, [], [], [], null, null, null, kind, [message]);
}
