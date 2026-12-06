using System.Text.Json;
using System.Text.RegularExpressions;
using Cis.Abstractions;

namespace Cis.Modules.References;

/// <summary>Recognizes declared API contracts so missing extraction remains visible in maintenance.</summary>
internal sealed class DeclaredApiReferenceProvider : BuiltInReferenceProvider
{
    private static readonly Regex YamlVersion = new(@"(?m)^(?:openapi:\s*['""]?3\.\d+\.\d+|swagger:\s*['""]?2\.0)['""]?\s*(?:#.*)?$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex YamlPaths = new(@"(?m)^paths:\s*(?:\{|$)", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public override string Kind => "api-dictionary";
    public override string Description => "Declared OpenAPI contracts and their required API reference.";
    public override bool Supports(string relativePath)
        => base.Supports(relativePath) && Path.GetExtension(relativePath).ToLowerInvariant() is ".json" or ".yaml" or ".yml";

    public override IReadOnlyList<CisReferenceObservation> Discover(CisReferenceDiscoveryContext context, CisReferenceSourceFile source)
        => [];

    public static bool IsDeclaredContract(CisReferenceSourceFile source)
    {
        if (!source.Content.Contains("openapi", StringComparison.Ordinal) && !source.Content.Contains("swagger", StringComparison.Ordinal)) return false;
        if (!source.RelativePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            return YamlVersion.IsMatch(source.Content) && YamlPaths.IsMatch(source.Content);
        try
        {
            using var document = JsonDocument.Parse(source.Content);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("paths", out var paths) && paths.ValueKind == JsonValueKind.Object
                && (Matches(root, "openapi", "3.") || Matches(root, "swagger", "2.0"));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool Matches(JsonElement root, string property, string version)
        => root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
           && value.GetString()!.StartsWith(version, StringComparison.Ordinal);
}
