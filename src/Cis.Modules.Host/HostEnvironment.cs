using System.Text.Json;
using Cis.Abstractions;
using Microsoft.Win32;

namespace Cis.Modules.Host;

internal sealed record PathSummary(string Scope, string State, int? RawLength, int? Length,
    int? Entries, int? Duplicates, int? ToolDirectories, string Guidance);

internal static class HostEnvironment
{
    internal static PathSummary Inspect(string scope, Func<string?> read, bool windows) =>
        InspectValue(scope, () => (read(), false), windows, out _);

    private static PathSummary InspectValue(string scope, Func<(string? Raw, bool Expand)> read, bool windows, out string? expanded)
    {
        expanded = null;
        try
        {
            var (raw, expand) = read();
            if (raw is null) return new(scope, "absent", null, null, null, null, null,
                "Use a configured executable if discovery fails.");
            var value = expand ? Environment.ExpandEnvironmentVariables(raw) : raw;
            expanded = value;
            var parts = value.Length == 0 ? [] : value.Split(windows ? ';' : ':');
            var comparer = windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            var duplicates = parts.Length - parts.Distinct(comparer).Count();
            var tools = parts.Count(part => part.Replace('\\', '/').TrimEnd('/').EndsWith("/.dotnet/tools",
                windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
            var state = value.Length switch
            {
                0 => "empty",
                > CisChildEnvironment.WindowsLimit when windows => "exceeds-windows-limit",
                > CisChildEnvironment.CmdLimit when windows => "exceeds-limit-for-cmd",
                _ when duplicates > 0 || tools > 1 => "review",
                _ => "ok"
            };
            var guidance = state switch
            {
                "empty" => "Configure a direct executable if needed.",
                "exceeds-windows-limit" => "Back up the affected scope and review obsolete entries before launching tools.",
                "exceeds-limit-for-cmd" => "Prefer direct native launches. Review obsolete entries before using CMD.",
                "review" => "Check repeated or temporary tool directories before considering any cleanup.",
                _ => "No action suggested."
            };
            return new(scope, state, raw.Length, value.Length, parts.Length, duplicates, tools, guidance);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException
            or System.ComponentModel.Win32Exception or ArgumentException)
        {
            return new(scope, "unavailable", null, null, null, null, null, "Check read access before drawing conclusions.");
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static (string? Raw, bool Expand) Persistent(RegistryKey hive, string subkey)
    {
        using var key = hive.OpenSubKey(subkey, writable: false) ?? throw new IOException();
        var raw = key.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (raw is null) return (null, false);
        return (raw as string ?? throw new IOException(), key.GetValueKind("Path") == RegistryValueKind.ExpandString);
    }

    internal static PathSummary[] WindowsScopes(PathSummary process,
        Func<(string? Raw, bool Expand)> readUser, Func<(string? Raw, bool Expand)> readMachine)
    {
        var user = InspectValue("user", readUser, true, out var suffix);
        var machine = InspectValue("machine", readMachine, true, out var prefix);
        if (user.State == "unavailable" || machine.State == "unavailable")
            return [process, user, machine, new("combined", "unavailable", null, null, null, null, null,
                "Both persisted scopes must be readable to estimate the combined PATH.")];

        // A running process can have an older or incomplete copy. Estimate from
        // the two reads above, keeping expanded strings out of the report.
        var value = string.IsNullOrEmpty(prefix) ? suffix ?? prefix
            : string.IsNullOrEmpty(suffix) ? prefix
            : prefix + (prefix.EndsWith(';') ? "" : ";") + suffix;
        var combined = Inspect("combined", () => value, true) with { RawLength = null };
        if (process.State != "unavailable" && combined.Length > (process.Length ?? 0))
        {
            var warning = "The process PATH is shorter than the persisted estimate. Check for stale or filtered settings.";
            combined = combined.State == "ok" ? combined with { State = "review", Guidance = warning }
                : combined with { Guidance = combined.Guidance + " " + warning };
        }
        return [process, user, machine, combined];
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static PathSummary[] ReadWindowsScopes(PathSummary process) =>
        WindowsScopes(process, () => Persistent(Registry.CurrentUser, "Environment"),
            () => Persistent(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment"));

    internal static int Render(string format)
    {
        var windows = OperatingSystem.IsWindows();
        var platform = windows ? "windows" : OperatingSystem.IsLinux() ? "linux" : "other";
        var process = Inspect("process", () => Environment.GetEnvironmentVariable("PATH"), windows);
        PathSummary[] scopes = OperatingSystem.IsWindows() ? ReadWindowsScopes(process) : [process];
        const string policy = CisChildEnvironment.PolicyVersion;
        switch (format.ToLowerInvariant())
        {
            case "json":
                Console.WriteLine(JsonSerializer.Serialize(new { platform, policy, scopes }, JsonSerializerOptions.Web));
                return 0;
            case "agent":
                foreach (var s in scopes)
                    Console.WriteLine($"platform={platform};policy={policy};scope={s.Scope};state={s.State};rawLength={s.RawLength};length={s.Length};entries={s.Entries};duplicates={s.Duplicates};toolDirectories={s.ToolDirectories};guidance={s.Guidance}");
                return 0;
            case "human":
                Console.WriteLine($"PATH on {platform}");
                foreach (var s in scopes)
                {
                    var detail = s.Length is null ? "" : $" ({s.Length} characters, {s.Entries} entries, {s.Duplicates} duplicates, {s.ToolDirectories} .NET tool directories)";
                    Console.WriteLine($"{s.Scope} {s.State}{detail}. {s.Guidance}");
                }
                return 0;
            default:
                Console.Error.WriteLine("Choose human, json or agent for --format.");
                return 2;
        }
    }
}
