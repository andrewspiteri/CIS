using System.Diagnostics;
using System.Text.Json;
using Cis.Abstractions;

namespace Cis.Modules.Agent;

public sealed class AgentProviderDoctorCheck(IEnumerable<ICisAgentProvider> providers) : ICisRepositoryDoctorCheck
{
    public string Name => "agent-provider";

    public IReadOnlyList<CisRepositoryDoctorFinding> Inspect(CisRepositoryContext context)
    {
        var findings = new List<CisRepositoryDoctorFinding>();
        var profile = Path.Combine(context.DocumentationPath, "references", "agent-provider-profile.md");
        if (!File.Exists(profile))
            findings.Add(Finding("CIS-AGENT-DOCTOR-001", "warning", "The canonical agent-provider profile is missing.",
                [Relative(context, profile)], "Rerun repository initialization, then review the seeded provider and isolation policy."));

        foreach (var duplicate in providers.GroupBy(item => item.Descriptor.Id, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
            findings.Add(Finding("CIS-AGENT-DOCTOR-002", "error", $"Agent provider identifier '{duplicate.Key}' is registered more than once.",
                duplicate.Select(item => item.GetType().AssemblyQualifiedName ?? item.GetType().FullName ?? duplicate.Key).ToArray(),
                "Remove or rename the conflicting provider assembly; module registration order is not a conflict policy."));

        var declaredDefault = ReadDefault(profile);
        if (declaredDefault is not null)
        {
            var provider = providers.SingleOrDefault(item => item.Descriptor.Id.Equals(declaredDefault, StringComparison.OrdinalIgnoreCase));
            if (provider is null)
                findings.Add(Finding("CIS-AGENT-DOCTOR-003", "error", $"Declared default agent provider '{declaredDefault}' is not registered.",
                    [declaredDefault], "Install the provider assembly or select a registered provider in the canonical profile."));
            else
            {
                CisAgentProviderDiagnosis? diagnosis = null;
                try { diagnosis = provider.Diagnose(context.RepositoryPath); }
                catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                {
                    findings.Add(Finding("CIS-AGENT-DOCTOR-004", "warning", $"Declared default agent provider '{declaredDefault}' failed diagnosis.",
                        [exception.GetType().Name], $"Run `cis agent provider diagnose {declaredDefault}` and repair the provider boundary before execution."));
                }
                if (diagnosis is not null && !diagnosis.Available)
                    findings.Add(Finding("CIS-AGENT-DOCTOR-004", "warning", $"Declared default agent provider '{declaredDefault}' is unavailable: {diagnosis.Status}.",
                        diagnosis.Diagnostics, $"Run `cis agent provider diagnose {declaredDefault}` and restore only the reported prerequisite or authentication state."));
            }
        }

        var runsRoot = Path.Combine(context.RepositoryPath, AgentService.RootPath.Replace('/', Path.DirectorySeparatorChar), "runs");
        if (Directory.Exists(runsRoot))
        {
            foreach (var runDirectory in Directory.EnumerateDirectories(runsRoot))
            {
                var manifestPath = Path.Combine(runDirectory, "manifest.json");
                if (!File.Exists(manifestPath))
                {
                    findings.Add(Finding("CIS-AGENT-DOCTOR-005", "error", "An agent run directory has no current manifest.",
                        [Relative(context, runDirectory)], "Preserve the directory for investigation and do not infer run success."));
                    continue;
                }
                AgentRunManifest? manifest;
                try { manifest = JsonSerializer.Deserialize<AgentRunManifest>(File.ReadAllText(manifestPath), new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
                catch (JsonException) { manifest = null; }
                if (manifest is null)
                { findings.Add(Finding("CIS-AGENT-DOCTOR-005", "error", "An agent run manifest is malformed.", [Relative(context, manifestPath)], "Preserve the file for investigation and do not infer run success.")); continue; }
                if (CisAgentRunStates.IsTerminal(manifest.Status)) continue;
                if (manifest.ProcessId is null || !MatchesProcess(manifest.ProcessId.Value, manifest.ProcessStartedAtUtc))
                    findings.Add(Finding("CIS-AGENT-DOCTOR-006", "warning", $"Agent run '{manifest.RunId}' is non-terminal but its owned process is absent or stale.",
                        [manifest.RunId, manifest.Status, manifest.ProcessId?.ToString() ?? "no-process"],
                        "Inspect the run and append-only events, then resume it explicitly or retain it as interrupted evidence."));
            }
        }
        return findings;
    }

    private static string? ReadDefault(string profile)
    {
        if (!File.Exists(profile)) return null;
        foreach (var line in File.ReadLines(profile))
        {
            var cells = line.Trim().Trim('|').Split('|').Select(item => item.Trim()).ToArray();
            if (cells.Length >= 2 && cells[0].Equals("default-provider", StringComparison.OrdinalIgnoreCase)) return cells[1] is "-" or "none" ? null : cells[1];
        }
        return null;
    }
    private static bool MatchesProcess(int id, string? started)
    {
        if (!DateTimeOffset.TryParse(started, out var expected)) return false;
        try { using var process = Process.GetProcessById(id); return Math.Abs((process.StartTime.ToUniversalTime() - expected).TotalSeconds) <= 2; }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }
    private static string Relative(CisRepositoryContext context, string path) => Path.GetRelativePath(context.RepositoryPath, path).Replace('\\', '/');
    private static CisRepositoryDoctorFinding Finding(string code, string severity, string message, IReadOnlyList<string> evidence, string fix)
        => new(code, severity, "agent", message, evidence, fix, "cis agent status", "review-required");
}
