using System.Text.Json;
using Cis.Abstractions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Cis.Modules.References;

/// <summary>Recognizes declared API contracts so missing extraction remains visible in maintenance.</summary>
internal sealed class DeclaredApiReferenceProvider : BuiltInReferenceProvider
{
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
            return IsDeclaredYamlContract(source.Content);
        try
        {
            using var document = JsonDocument.Parse(source.Content);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            var version = ReadVersion(root, "openapi");
            return IsDeclaration(version, ReadVersion(root, "swagger"), IsObjectProperty(root, "paths"), IsObjectProperty(root, "webhooks"));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsDeclaredYamlContract(string content)
    {
        try
        {
            using var reader = new StringReader(content);
            var yaml = new YamlStream();
            yaml.Load(reader);
            if (yaml.Documents.Count != 1 || yaml.Documents[0].RootNode is not YamlMappingNode root) return false;

            YamlNode? Property(string name) => root.Children.TryGetValue(new YamlScalarNode(name), out var node) ? node : null;
            return IsDeclaration((Property("openapi") as YamlScalarNode)?.Value, (Property("swagger") as YamlScalarNode)?.Value,
                Property("paths") is YamlMappingNode, Property("webhooks") is YamlMappingNode);
        }
        catch (YamlException)
        {
            return false;
        }
    }

    private static bool IsDeclaration(string? version, string? swaggerVersion, bool paths, bool webhooks)
    {
        var modern = TryOpenApiMinor(version, out var minor);
        return paths && (modern || swaggerVersion == "2.0") || webhooks && modern && minor >= 1;
    }

    private static string? ReadVersion(JsonElement root, string property)
        => root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool IsObjectProperty(JsonElement root, string property)
        => root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Object;

    private static bool TryOpenApiMinor(string? version, out int minor)
    {
        minor = 0;
        var parts = version?.Split('.');
        return parts is ["3", var versionMinor, var patch]
            && int.TryParse(versionMinor, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out minor)
            && int.TryParse(patch, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _);
    }
}
