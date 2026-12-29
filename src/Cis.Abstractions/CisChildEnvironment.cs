using System.Diagnostics;

namespace Cis.Abstractions;

/// <summary>Protects the final environment of one direct launch, including a rebuilt allowlist.</summary>
public static class CisChildEnvironment
{
    public const string SdkFlag = "DOTNET_ADD_GLOBAL_TOOLS_TO_PATH";
    public const string PolicyVersion = "child-environment-v1";
    public const int CmdLimit = 8191;
    // The Win32 limit includes the terminating NUL.
    public const int WindowsLimit = 32766;

    public static void ValidateOverrides(IEnumerable<KeyValuePair<string, string>> declared)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var names = new HashSet<string>(comparer);
        foreach (var (key, value) in declared)
        {
            if (!names.Add(key))
                throw new InvalidOperationException("Environment names collide on this platform. Specify each name once.");
            if (comparer.Equals(key, SdkFlag)
                && value != "0" && !string.Equals(value, "false", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(value, "no", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Remove the conflicting environment override. CIS requires {SdkFlag}=0.");
        }
    }

    // For toolchains that discover a nested tool by name. Never canonicalize
    // inherited entries or replace an earlier spelling of the approved directory.
    public static void EnsureToolDirectory(ProcessStartInfo start, string directory)
    {
        if (!Path.IsPathFullyQualified(directory) || directory.Contains(Path.PathSeparator))
            throw new ArgumentException("Supply one absolute tool directory.", nameof(directory));
        var candidate = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        start.Environment.TryGetValue("PATH", out var original);
        foreach (var item in original?.Split(Path.PathSeparator) ?? [])
        {
            if (!Path.IsPathFullyQualified(item)) continue;
            try
            {
                var spelling = Path.TrimEndingDirectorySeparator(Path.GetFullPath(item));
                if (string.Equals(spelling, candidate, comparison)) return;
            }
            catch (Exception error) when (error is ArgumentException or IOException or NotSupportedException)
            {
                // An unusable inherited entry is neither a match nor ours to rewrite.
            }
        }
        start.Environment["PATH"] = original is null ? candidate : candidate + Path.PathSeparator + original;
    }

    public static void Apply(ProcessStartInfo start)
    {
        // Ambient settings are outside the execution contract. Explicit inputs are
        // checked separately, before they can overwrite a protected value or alias.
        start.Environment[SdkFlag] = "0";
        if (!OperatingSystem.IsWindows() || !start.Environment.TryGetValue("PATH", out var path)) return;
        var name = Path.GetFileName(start.FileName);
        var cmd = name.Equals("cmd.exe", StringComparison.OrdinalIgnoreCase)
            || name.Equals("cmd", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);
        if (path?.Length > WindowsLimit)
            throw new InvalidOperationException("The child PATH exceeds the Windows limit. Review its source or supply a shorter child PATH.");
        if (cmd && path?.Length > CmdLimit)
            throw new InvalidOperationException("The child PATH exceeds the CMD limit. Run the native executable directly or supply a shorter child PATH.");
    }

    public static void UseAllowlist(ProcessStartInfo start, IReadOnlyDictionary<string, string> environment)
    {
        ValidateOverrides(environment);
        start.Environment.Clear();
        foreach (var (key, value) in environment) start.Environment[key] = value;
        Apply(start);
    }
}
