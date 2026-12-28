using Cis.Abstractions;

namespace Cis.Modules.Testing;

public sealed partial class TestingService
{
    private static string? CoveragePath(string repository, string relative, ICollection<string> diagnostics, string suite, bool resolve)
    {
        if (!relative.Contains('*', StringComparison.Ordinal)) return SafePath(repository, relative, diagnostics, suite, required: false);
        try
        {
            return !resolve && CisCoverageSelector.TryResolveRoot(repository, relative, out var root, out _)
                ? root : CisCoverageSelector.ResolveReport(repository, relative);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            diagnostics.Add($"ERROR: Test suite '{suite}' coverage: {exception.Message}");
            return null;
        }
    }
}
