using System.Security.Cryptography;
using System.Text;

namespace Cis.Abstractions;

/// <summary>Computes the approval digests shared by native document writers and scoped evidence readers.</summary>
public static class CisDocumentApprovalDigest
{
    public static string TechnicalIntent(string content)
    {
        const string start = "<!-- cis:technical-intent-baseline:start -->";
        const string end = "<!-- cis:technical-intent-baseline:end -->";
        var normalized = CisFrontMatter.NormalizeApproval(Normalize(CisTechnicalIntentPresentation.RestoreManagedEvidence(content)));
        var first = normalized.IndexOf(start, StringComparison.Ordinal);
        var last = normalized.IndexOf(end, StringComparison.Ordinal);
        if (first >= 0 && last >= first)
        {
            var after = last + end.Length;
            while (after < normalized.Length && normalized[after] == '\n') after++;
            normalized = normalized[..first] + normalized[after..];
        }
        return Hash(normalized.TrimEnd());
    }

    public static string LegacySemantic(string content)
        => Hash(CisFrontMatter.NormalizeApproval(Normalize(content)).TrimEnd());

    public static string UiDirection(string content)
        => Hash(WithoutApprovalHash(content, "approved_content_hash").TrimEnd());

    public static string DefinitionArtifact(string content)
        => Hash(WithoutApprovalHash(content, "approved_content_hash"));

    public static string SolutionDesignBundle(string design, string components)
        => Hash(WithoutApprovalHash(design, "approved_bundle_hash").Trim()
            + "\n--- component-sheet ---\n" + WithoutApprovalHash(components, "approved_bundle_hash").Trim());

    private static string WithoutApprovalHash(string content, string key)
        => CisFrontMatter.Set(Normalize(content), key, "null", nested: true, insert: false);

    private static string Normalize(string content) => content.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string Hash(string content)
        => "sha256:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant();
}
