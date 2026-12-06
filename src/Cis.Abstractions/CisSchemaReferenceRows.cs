namespace Cis.Abstractions;

/// <summary>Projects physical schema facts into the established CIS reference table columns.</summary>
public static class CisSchemaReferenceRows
{
    public static bool IsPhysical(CisReferenceObservation observation)
        => observation.Properties?.ContainsKey("tableIdentity") == true;

    public static IReadOnlyList<string> Headers(string kind) => kind switch
    {
        "erd" => ["Entity", "Relationship", "Target", "Cardinality", "Owner", "Status", "Evidence"],
        "data-dictionary" =>
        [
            "Entity", "Field", "Type", "Required", "Constraints", "Sensitive", "Owner", "Lifecycle", "Status", "Evidence",
        ],
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static IReadOnlyList<string> Render(CisReferenceObservation observation)
    {
        var properties = observation.Properties ?? throw new ArgumentException("Expected a physical schema fact.", nameof(observation));
        string Get(string name, string fallback = "") => properties.GetValueOrDefault(name, fallback);
        var type = Get("factKind");
        var entity = Get("tableIdentity");
        var target = Get("target");
        var evidence = observation.Line is null ? observation.SourcePath : $"{observation.SourcePath}:{observation.Line}";
        if (observation.Kind == "erd")
        {
            if (type == "table") return [entity, "entity", "—", "—", target, "Draft", evidence];
            var cardinality = $"{Get("minimum", "?")}..{Get("maximum", "?")} to {Get("inverseMinimum", "?")}..{Get("inverseMaximum", "?")}";
            return [entity, $"foreign-key {Get("name")}", Get("referencedTableIdentity"), cardinality, target, "Draft", evidence];
        }

        var detail = string.Join("; ", new[]
        {
            ("columns", "columns"), ("referencedTable", "references"), ("referencedColumns", "referenced columns"),
            ("onDelete", "on delete"), ("onUpdate", "on update"), ("default", "default"),
            ("generated", "generated"), ("collation", "collation"), ("definition", "definition"),
            ("match", "match"), ("validation", "validation"), ("unique", "unique"), ("partial", "partial"),
        }.Where(item => !string.IsNullOrEmpty(Get(item.Item1))).Select(item => $"{item.Item2}: {Get(item.Item1)}"));
        var field = type switch
        {
            "table" => "(table)",
            "column" => Get("column"),
            _ => $"({type}) {Get("name")}",
        };
        var required = Get("nullable") switch { "true" => "no", "false" => "yes", _ => "—" };
        return [entity, field, Get("type", type), required, detail, Get("sensitive", "unassessed"), target, "Selected schema target", "Draft", evidence];
    }

    public static bool IsPhysicalRow(string kind, IReadOnlyDictionary<string, string> cells)
        => kind == "erd" && (cells.GetValueOrDefault("Relationship") == "entity"
                            || cells.GetValueOrDefault("Relationship")?.StartsWith("foreign-key ", StringComparison.Ordinal) == true)
           || kind == "data-dictionary" && cells.GetValueOrDefault("Lifecycle") == "Selected schema target";
}
