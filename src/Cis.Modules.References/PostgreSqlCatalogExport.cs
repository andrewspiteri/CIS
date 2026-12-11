using System.Text.Json.Serialization;

namespace Cis.Modules.References;

/// <summary>Reads structural facts captured from a provisioned PostgreSQL target.</summary>
internal static class PostgreSqlCatalogExport
{
    internal sealed record Catalog(Table[] Tables, SchemaType[] Types);

    internal sealed record Table(string Schema, string Name, string? PartitionKey, string? ParentSchema, string? ParentTable,
        string? PartitionBound, Column[] Columns, Constraint[] Constraints, Index[] Indexes);

    internal sealed record Column(string Name, string Type, [property: JsonRequired] bool Nullable, string? Default,
        string? Generated, string? Identity, string? Collation);

    internal sealed record Constraint(string Name, string Kind, string[] Columns, string Definition,
        string? ReferencedSchema, string? ReferencedTable, string[]? ReferencedColumns,
        string? OnDelete, string? OnUpdate, string? Match, bool NotValid);

    internal sealed record Index(string Name, string[] Columns, string Definition,
        [property: JsonRequired] bool Unique, [property: JsonRequired] bool Partial, [property: JsonRequired] bool Valid,
        [property: JsonRequired] bool HasExpressions, string? ParentSchema, string? ParentIndex);

    internal sealed record SchemaType(string Schema, string Name, string Kind, string? BaseType, bool? Nullable,
        string? Default, string[]? Labels, TypeConstraint[]? Constraints);

    internal sealed record TypeConstraint(string Name, string Definition, bool NotValid);

    internal static void Apply(Catalog catalog, PostgreSqlSchemaModel model, string defaultSchema, PostgreSqlLocation source)
    {
        if (catalog.Tables is not { Length: > 0 } || catalog.Types is null
            || !catalog.Tables.Any(row => row?.Schema == defaultSchema))
            throw Invalid("the table and type inventories or the selected default schema are missing");

        var captured = model.Copy();
        foreach (var row in catalog.Tables)
        {
            if (row is null || row.Columns is null || row.Constraints is null || row.Indexes is null)
                throw Invalid("a table is missing its column, constraint, or index inventory");
            var name = Name(row.Schema, row.Name);
            var parent = OptionalName(row.ParentSchema, row.ParentTable);
            if ((parent is null) != (row.PartitionBound is null))
                throw Invalid("a partition must identify both its parent table and bound");
            var table = new PostgreSqlTable(name, source)
            {
                PartitionKey = OptionalText(row.PartitionKey),
                PartitionParent = parent,
                PartitionBound = OptionalText(row.PartitionBound),
            };
            if (!captured.Tables.TryAdd(name, table))
                throw Invalid("a table appears more than once");
            foreach (var column in row.Columns) AddColumn(table, column, source);
            foreach (var constraint in row.Constraints) AddConstraint(table, constraint, source);
            foreach (var index in row.Indexes) AddIndex(table, index, source);
        }

        foreach (var row in catalog.Types) AddType(captured, row, source);
        model.Commit(captured);
    }

    private static void AddColumn(PostgreSqlTable table, Column? column, PostgreSqlLocation source)
    {
        if (column is null || !PostgreSqlSchemaDiscovery.ValidIdentifier(column.Name)
            || column.Identity is not (null or "always" or "by default")
            || column.Generated is not null && (column.Default is not null || column.Identity is not null)
            || column.Default is not null && column.Identity is not null)
            throw Invalid("a column has an invalid name or conflicting default, generation, or identity facts");
        if (!table.Columns.TryAdd(column.Name, new PostgreSqlColumn(column.Name, Text(column.Type), source)
        {
            NotNull = !column.Nullable,
            Default = OptionalText(column.Default),
            Generated = OptionalText(column.Generated),
            Identity = column.Identity,
            IsIdentity = column.Identity is not null,
            Collation = OptionalText(column.Collation),
        }))
            throw Invalid("a column appears more than once in a table");
    }

    private static void AddConstraint(PostgreSqlTable table, Constraint? row, PostgreSqlLocation source)
    {
        if (row is null || !PostgreSqlSchemaDiscovery.ValidIdentifier(row.Name)
            || row.Kind is not ("primary-key" or "foreign-key" or "unique" or "check" or "not-null" or "exclusion" or "constraint-trigger"))
            throw Invalid("a constraint has an invalid name or unsupported kind");
        var columns = ColumnNames(row.Columns);
        if ((row.Kind is "primary-key" or "unique" && columns.Length == 0)
            || (row.Kind == "not-null" && columns.Length != 1)
            || (row.Kind == "primary-key" && columns.Any(column => !table.NotNull(column))))
            throw Invalid("a key or nullability constraint has inconsistent column facts");

        var target = OptionalName(row.ReferencedSchema, row.ReferencedTable);
        var referencedColumns = row.ReferencedColumns is null ? [] : ColumnNames(row.ReferencedColumns);
        if (row.Kind == "foreign-key")
        {
            if (target is null || columns.Length == 0 || referencedColumns.Length != columns.Length
                || !ValidAction(row.OnDelete) || !ValidAction(row.OnUpdate)
                || row.Match is not (null or "simple" or "full" or "partial"))
                throw Invalid("a foreign key has an incomplete reference or invalid action");
        }
        else if (target is not null || referencedColumns.Length != 0 || row.OnDelete is not null
            || row.OnUpdate is not null || row.Match is not null)
        {
            throw Invalid("foreign-key facts occur on a different kind of constraint");
        }

        table.AddConstraint(new(row.Kind, row.Name, columns, source)
        {
            Definition = Text(row.Definition),
            ReferencedTable = target,
            ReferencedColumns = referencedColumns,
            OnDelete = row.OnDelete ?? "no action",
            OnUpdate = row.OnUpdate ?? "no action",
            Match = row.Match ?? "simple",
            NotValid = row.NotValid,
        });
    }

    private static void AddIndex(PostgreSqlTable table, Index? row, PostgreSqlLocation source)
    {
        if (row is null || !PostgreSqlSchemaDiscovery.ValidIdentifier(row.Name))
            throw Invalid("an index has an invalid name");
        var columns = ColumnNames(row.Columns, allowDuplicates: true);
        if (!row.HasExpressions && columns.Length == 0)
            throw Invalid("an index without expressions must identify its key columns");
        if (!table.Indexes.TryAdd(row.Name, new("index", row.Name, columns, source)
        {
            Definition = Text(row.Definition),
            UniqueIndex = row.Unique,
            PartialIndex = row.Partial,
            IndexValid = row.Valid,
            IndexHasExpressions = row.HasExpressions,
            ParentIndex = OptionalName(row.ParentSchema, row.ParentIndex),
        }))
            throw Invalid("an index appears more than once on a table");
    }

    private static void AddType(PostgreSqlSchemaModel model, SchemaType? row, PostgreSqlLocation source)
    {
        if (row is null) throw Invalid("a schema type is missing");
        var name = Name(row.Schema, row.Name);
        PostgreSqlCatalogType type;
        switch (row.Kind)
        {
            case "domain" when row.Nullable is not null && row.Labels is null && row.Constraints is not null:
                var constraints = row.Constraints.Select(item => item is not null && PostgreSqlSchemaDiscovery.ValidIdentifier(item.Name)
                    ? new PostgreSqlCatalogTypeConstraint(item.Name, Text(item.Definition), item.NotValid)
                    : throw Invalid("a domain constraint is missing its name")).ToArray();
                if (constraints.Select(item => item.Name).Distinct(StringComparer.Ordinal).Count() != constraints.Length)
                    throw Invalid("a domain constraint appears more than once");
                type = new(row.Kind, Text(row.BaseType), row.Nullable, OptionalText(row.Default), [], constraints, source);
                break;
            case "enum" when row.BaseType is null && row.Nullable is null && row.Default is null && row.Constraints is null
                && row.Labels is not null && row.Labels.All(label => label is not null && !label.Contains('\0'))
                && row.Labels.Distinct(StringComparer.Ordinal).Count() == row.Labels.Length:
                type = new(row.Kind, null, null, null, row.Labels, [], source);
                break;
            default:
                throw Invalid("a domain or enum has missing or incompatible facts");
        }
        if (!model.Types.TryAdd(name, type)) throw Invalid("a schema type appears more than once");
    }

    private static string[] ColumnNames(string[]? names, bool allowDuplicates = false)
        => names is not null && names.All(PostgreSqlSchemaDiscovery.ValidIdentifier)
            && (allowDuplicates || names.Distinct(StringComparer.Ordinal).Count() == names.Length)
            ? names : throw Invalid("an ordered column list contains an invalid or repeated name");

    private static PostgreSqlTableName Name(string? schema, string? name)
        => PostgreSqlSchemaDiscovery.ValidIdentifier(schema) && PostgreSqlSchemaDiscovery.ValidIdentifier(name)
            ? new(schema!, name!) : throw Invalid("a qualified schema identity has an invalid or missing name");

    private static PostgreSqlTableName? OptionalName(string? schema, string? name)
        => schema is null && name is null ? null : Name(schema, name);

    private static bool ValidAction(string? action) => action is null or "no action" or "restrict" or "cascade" or "set null" or "set default";

    private static string Text(string? value)
        => !string.IsNullOrWhiteSpace(value) && !value.Contains('\0') ? value : throw Invalid("a structural expression is missing or invalid");

    private static string? OptionalText(string? value) => value is null ? null : Text(value);

    private static InvalidDataException Invalid(string issue) => new($"The native PostgreSQL catalog export is invalid: {issue}.");
}
