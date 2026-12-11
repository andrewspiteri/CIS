namespace Cis.Abstractions;

/// <summary>Projects physical schema facts into the established CIS reference table columns.</summary>
public static class CisSchemaReferenceRows
{
    private const string PhysicalTableRelationship = "physical table";
    private const string PhysicalDataLifecycle = "Selected schema target";
    private const string EncodedColumnPrefix = "column:";

    public static bool IsPhysical(CisReferenceObservation observation)
        => observation.Properties is { } properties
           && (properties.ContainsKey("tableIdentity") || properties.ContainsKey("schemaObjectIdentity"));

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
        var entity = Get("tableIdentity", Get("schemaObjectIdentity"));
        var target = Get("target");
        var evidence = observation.Line is null ? observation.SourcePath : $"{observation.SourcePath}:{observation.Line}";
        if (observation.Kind == "erd")
        {
            if (type == "table") return [entity, PhysicalTableRelationship, "—", "—", target, "Draft", evidence];
            var cardinality = $"{Get("minimum", "?")}..{Get("maximum", "?")} to {Get("inverseMinimum", "?")}..{Get("inverseMaximum", "?")}";
            if (Get("validation") == "not valid") cardinality += " (not validated)";
            return [entity, $"foreign-key {Get("name")}", Get("referencedTableIdentity"), cardinality, target, "Draft", evidence];
        }

        var detail = string.Join("; ", new[]
        {
            ("columns", "columns"), ("referencedTable", "references"), ("referencedColumns", "referenced columns"),
            ("onDelete", "on delete"), ("onUpdate", "on update"), ("default", "default"),
            ("generated", "generated"), ("identity", "identity"), ("collation", "collation"), ("definition", "definition"),
            ("match", "match"), ("validation", "validation"), ("unique", "unique"), ("partial", "partial"),
            ("baseType", "base type"), ("enumLabels", "enum labels"), ("partitionKey", "partition key"),
            ("partitionParent", "partition parent"), ("partitionBound", "partition bound"),
            ("parentIndex", "parent index"), ("indexValid", "index valid"), ("indexHasExpressions", "index has expressions"),
        }.Where(item => !string.IsNullOrEmpty(Get(item.Item1))).Select(item => $"{item.Item2}: {Get(item.Item1)}"));
        var field = type switch
        {
            "table" => "(table)",
            "column" => ColumnField(Get("column")),
            _ => $"({type}) {Get("name")}",
        };
        var required = Get("nullable") switch { "true" => "no", "false" => "yes", _ => "—" };
        return [entity, field, Get("type", type), required, detail, Get("sensitive", "unassessed"), target, PhysicalDataLifecycle, "Draft", evidence];
    }

    public static bool IsPhysicalRow(string kind, IReadOnlyDictionary<string, string> cells)
        => kind == "erd" && (IsPhysicalTableRow(cells)
                            || cells.GetValueOrDefault("Relationship")?.StartsWith("foreign-key ", StringComparison.Ordinal) == true)
           || kind == "data-dictionary" && cells.GetValueOrDefault("Lifecycle") == PhysicalDataLifecycle;

    public static bool IsPhysicalTableRow(IReadOnlyDictionary<string, string> cells)
        => cells.GetValueOrDefault("Relationship") is PhysicalTableRelationship or "entity"
           && cells.GetValueOrDefault("Entity")?.StartsWith("postgresql/", StringComparison.Ordinal) == true
           && cells.GetValueOrDefault("Target") == "—";

    private static string ColumnField(string name)
        => name.StartsWith('(') || name.StartsWith(EncodedColumnPrefix, StringComparison.Ordinal)
            || name.Trim() != name || name.Any(ch => char.IsControl(ch) || ch is '|' or '`' or '<' or '>' or '&')
            ? EncodedColumnPrefix + Uri.EscapeDataString(name) : name;
}
