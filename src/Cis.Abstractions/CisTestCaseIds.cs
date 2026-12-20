using System.Text.RegularExpressions;

namespace Cis.Abstractions;

/// <summary>Extracts the case identifiers reported by native test adapters.</summary>
public static partial class CisTestCaseIds
{
    public static IReadOnlyList<string> FromName(string name)
    {
        var ids = CasePattern().Matches(name).Select(match => match.Value.ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return ids.Length == 0 ? [string.Empty] : ids;
    }

    [GeneratedRegex(@"\bTC-[A-Z0-9]+(?:-[A-Z0-9]+)*\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CasePattern();
}
