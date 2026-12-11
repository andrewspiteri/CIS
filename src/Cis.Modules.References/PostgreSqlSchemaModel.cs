using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Cis.Abstractions;

namespace Cis.Modules.References;

internal readonly record struct PostgreSqlTableName(string Schema, string Table)
{
    public string Qualified => PostgreSqlTokens.Quote(Schema) + "." + PostgreSqlTokens.Quote(Table);
}

internal readonly record struct PostgreSqlLocation(string Path, int Line)
{
    public string Evidence => $"{Path}:{Line}";
}

internal sealed record PostgreSqlCatalogType(string Kind, string? BaseType, bool? Nullable, string? Default,
    IReadOnlyList<string> Labels, IReadOnlyList<PostgreSqlCatalogTypeConstraint> Constraints, PostgreSqlLocation Source);

internal sealed record PostgreSqlCatalogTypeConstraint(string Name, string Definition, bool NotValid);

internal sealed class PostgreSqlColumn(string name, string type, PostgreSqlLocation source)
{
    public string Name { get; set; } = name;
    public string Type { get; set; } = type;
    public bool NotNull { get; set; }
    public string? Default { get; set; }
    public string? Generated { get; set; }
    public bool IsIdentity { get; set; }
    public string? Identity { get; set; }
    public string? Collation { get; set; }
    public PostgreSqlLocation Source { get; set; } = source;

    public PostgreSqlColumn Copy() => (PostgreSqlColumn)MemberwiseClone();
}

internal sealed class PostgreSqlConstraint(string kind, string? name, IReadOnlyList<string> columns, PostgreSqlLocation source)
{
    public string Kind { get; } = kind;
    public string? Name { get; set; } = name;
    public IReadOnlyList<string> Columns { get; set; } = columns;
    public PostgreSqlLocation Source { get; } = source;
    public string? Definition { get; set; }
    public PostgreSqlTableName? ReferencedTable { get; set; }
    public IReadOnlyList<string> ReferencedColumns { get; set; } = [];
    public string OnDelete { get; set; } = "no action";
    public string OnUpdate { get; set; } = "no action";
    public string Match { get; set; } = "simple";
    public bool UniqueIndex { get; set; }
    public bool PartialIndex { get; set; }
    public bool IndexValid { get; set; } = true;
    public bool IndexHasExpressions { get; set; }
    public PostgreSqlTableName? ParentIndex { get; set; }
    public bool NotValid { get; set; }

    // Column lists are replaced rather than mutated when a declaration changes.
    public PostgreSqlConstraint Copy() => (PostgreSqlConstraint)MemberwiseClone();
}

internal sealed class PostgreSqlTable(PostgreSqlTableName name, PostgreSqlLocation source)
{
    public PostgreSqlTableName Name { get; set; } = name;
    public PostgreSqlLocation Source { get; set; } = source;
    public PostgreSqlTableName? RenamedFrom { get; set; }
    public string? PartitionKey { get; set; }
    public PostgreSqlTableName? PartitionParent { get; set; }
    public string? PartitionBound { get; set; }
    public Dictionary<string, PostgreSqlColumn> Columns { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, PostgreSqlConstraint> Constraints { get; } = new(StringComparer.Ordinal);
    // A native primary or unique key normally has an index with the same name as its constraint.
    public Dictionary<string, PostgreSqlConstraint> Indexes { get; } = new(StringComparer.Ordinal);
    public IEnumerable<PostgreSqlConstraint> KeysAndIndexes => Constraints.Values.Concat(Indexes.Values);

    public bool NotNull(string column) => Columns.TryGetValue(column, out var value) && value.NotNull;

    public bool HasPrimaryKeyColumn(string column)
        => Constraints.Values.Any(item => item.Kind == "primary-key" && item.Columns.Contains(column));

    public void AddConstraint(PostgreSqlConstraint value)
    {
        var name = value.Name;
        if (name is null)
        {
            var suffix = value.Kind switch
            {
                "primary-key" => "pkey",
                "unique" => "key",
                "foreign-key" => "fkey",
                "check" => "check",
                _ => throw new InvalidDataException("A PostgreSQL constraint name could not be determined."),
            };
            var columns = value.Kind == "primary-key" || value.Columns.Count == 0 ? null : string.Join("_", value.Columns);
            name = ImplicitName(Name.Table, columns, suffix);
            for (var duplicate = 1; Constraints.ContainsKey(name); duplicate++)
                name = ImplicitName(Name.Table, columns, suffix + duplicate.ToString(CultureInfo.InvariantCulture));
            value.Name = name;
        }
        if (!Constraints.TryAdd(name, value))
            throw new InvalidDataException("A PostgreSQL table has conflicting constraint or index names.");
        if (value.Kind == "primary-key")
        {
            foreach (var column in value.Columns)
                if (Columns.TryGetValue(column, out var field)) field.NotNull = true;
        }
    }

    public PostgreSqlColumn Column(string name) => Columns.TryGetValue(name, out var column) ? column
        : throw new InvalidDataException("An alteration refers to a column absent from the selected target.");

    public PostgreSqlTable Copy()
    {
        var copy = new PostgreSqlTable(Name, Source)
        {
            RenamedFrom = RenamedFrom,
            PartitionKey = PartitionKey,
            PartitionParent = PartitionParent,
            PartitionBound = PartitionBound,
        };
        foreach (var (name, column) in Columns) copy.Columns.Add(name, column.Copy());
        foreach (var (name, constraint) in Constraints) copy.Constraints.Add(name, constraint.Copy());
        foreach (var (name, index) in Indexes) copy.Indexes.Add(name, index.Copy());
        return copy;
    }

    private static string ImplicitName(string table, string? columns, string suffix)
    {
        // PostgreSQL retains the suffix and truncates the longer name component first.
        var tableLength = Encoding.UTF8.GetByteCount(table);
        var columnsLength = columns is null ? 0 : Encoding.UTF8.GetByteCount(columns);
        var limit = 63 - suffix.Length - (columns is null ? 1 : 2);
        while (tableLength + columnsLength > limit)
        {
            if (tableLength > columnsLength) tableLength--;
            else columnsLength--;
        }

        return Prefix(table, tableLength) + (columns is null ? string.Empty : "_" + Prefix(columns, columnsLength))
            + "_" + suffix;
    }

    private static string Prefix(string value, int bytes)
    {
        var result = new StringBuilder();
        foreach (var rune in value.EnumerateRunes())
        {
            if (rune.Utf8SequenceLength > bytes) break;
            result.Append(rune.ToString());
            bytes -= rune.Utf8SequenceLength;
        }
        return result.ToString();
    }
}

internal sealed partial class PostgreSqlSchemaModel(string repositoryId, string target)
{
    [GeneratedRegex(@"(?:^|[^a-z0-9])(?:password|passwd|passphrase|pwd|credential[s]?|secret|token|apikey|privatekey)(?:$|[^a-z0-9])|(?:^|[^a-z0-9])(?:api|private)[_-]key(?:$|[^a-z0-9])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CredentialColumn();

    [GeneratedRegex(@"([a-z0-9])([A-Z])", RegexOptions.CultureInvariant)]
    private static partial Regex WordBoundary();

    [GeneratedRegex(@"(?:postgres(?:ql)?|mysql|mongodb(?:\+srv)?|redis)://[^\s'@]+:[^\s'@]+@|\b(?:password|pwd|accountkey)\s*=|-----BEGIN [A-Z ]*PRIVATE KEY-----|\b(?:github_pat_|ghp_|sk-[A-Za-z0-9_-]{12,})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CredentialValue();

    public Dictionary<PostgreSqlTableName, PostgreSqlTable> Tables { get; private set; } = [];
    public Dictionary<PostgreSqlTableName, PostgreSqlCatalogType> Types { get; private set; } = [];

    public PostgreSqlTable Table(PostgreSqlTableName name) => Tables.TryGetValue(name, out var table) ? table
        : throw new InvalidDataException("A SQL declaration refers to a table absent from the selected target.");

    public bool HasRelationName(string schema, string name)
        => Tables.ContainsKey(new(schema, name)) || Tables.Values.Any(table => table.Name.Schema == schema
            && (table.Indexes.ContainsKey(name) || table.Constraints.TryGetValue(name, out var constraint)
                && constraint.Kind is "index" or "primary-key" or "unique"));

    public PostgreSqlSchemaModel Copy()
        => new(repositoryId, target) { Tables = Tables.ToDictionary(item => item.Key, item => item.Value.Copy()), Types = new(Types) };

    public void Commit(PostgreSqlSchemaModel model)
    {
        Tables = model.Tables;
        Types = model.Types;
    }

    public IEnumerable<(PostgreSqlTable Table, PostgreSqlConstraint ForeignKey)> References(PostgreSqlTableName name)
        => Tables.Values.SelectMany(table => table.Constraints.Values
            .Where(item => item.ReferencedTable == name)
            .Select(item => (table, item)));

    public IEnumerable<CisReferenceCoverageFinding> Validate()
    {
        var indexNames = new HashSet<PostgreSqlTableName>();
        foreach (var table in Tables.Values)
        {
            if (table.Constraints.Values.Count(item => item.Kind == "primary-key") > 1)
                yield return Finding("A table has more than one primary key.", table.Source);
            if (!HasValidPartitionParent(table))
                yield return Finding("A table partition has an unresolved parent, bound or ancestry in the selected target.", table.Source);
            foreach (var index in table.Indexes.Values)
            {
                var name = new PostgreSqlTableName(table.Name.Schema, index.Name!);
                if (!indexNames.Add(name) || Tables.ContainsKey(name))
                    yield return Finding("An index name conflicts with a relation in the selected target.", index.Source);
            }
            foreach (var constraint in table.KeysAndIndexes)
            {
                if (constraint.Columns.Any(column => !table.Columns.ContainsKey(column)))
                    yield return Finding("A constraint refers to a source column absent from the selected target.", constraint.Source);
                if (constraint.Kind == "not-null" && !constraint.Columns.All(table.NotNull))
                    yield return Finding("A named nullability constraint disagrees with its column in the selected target.", constraint.Source);
                if (constraint.ParentIndex is { } parent && !HasCompatibleParentIndex(table, constraint, parent))
                    yield return Finding("An index attachment does not resolve to an index on the partition parent.", constraint.Source);
                if (constraint.ReferencedTable is not { } targetName) continue;
                if (!Tables.TryGetValue(targetName, out var referenced))
                {
                    yield return Finding("A foreign key refers to a table absent from the selected target.", constraint.Source);
                    continue;
                }

                if (constraint.ReferencedColumns.Count == 0)
                    constraint.ReferencedColumns = referenced.Constraints.Values.FirstOrDefault(item => item.Kind == "primary-key")?.Columns ?? [];
                var matchingKey = referenced.KeysAndIndexes.Any(item => IsUnique(item)
                    && item.Columns.Count == constraint.ReferencedColumns.Count
                    && item.Columns.ToHashSet(StringComparer.Ordinal).SetEquals(constraint.ReferencedColumns));
                if (constraint.Columns.Count != constraint.ReferencedColumns.Count || !matchingKey
                    || constraint.ReferencedColumns.Any(column => !referenced.Columns.ContainsKey(column)))
                    yield return Finding("A foreign key's referenced key is unresolved in the selected target.", constraint.Source);
            }
        }
    }

    private bool HasValidPartitionParent(PostgreSqlTable table)
    {
        if (table.PartitionParent is null) return table.PartitionBound is null;
        if (string.IsNullOrWhiteSpace(table.PartitionBound)) return false;
        var ancestors = new HashSet<PostgreSqlTableName> { table.Name };
        var parentName = table.PartitionParent;
        while (parentName is { } name)
        {
            if (!ancestors.Add(name) || !Tables.TryGetValue(name, out var parent)
                || string.IsNullOrWhiteSpace(parent.PartitionKey)) return false;
            parentName = parent.PartitionParent;
        }
        return true;
    }

    private bool HasCompatibleParentIndex(PostgreSqlTable table, PostgreSqlConstraint index, PostgreSqlTableName name)
        => table.PartitionParent is { } parentName && parentName.Schema == name.Schema
            && Tables.TryGetValue(parentName, out var parent) && parent.Indexes.TryGetValue(name.Table, out var parentIndex)
            && index.UniqueIndex == parentIndex.UniqueIndex && index.PartialIndex == parentIndex.PartialIndex
            && index.IndexHasExpressions == parentIndex.IndexHasExpressions
            && index.Columns.SequenceEqual(parentIndex.Columns, StringComparer.Ordinal);

    public IEnumerable<CisReferenceObservation> Observations()
    {
        foreach (var table in Tables.Values.OrderBy(table => table.Name.Qualified, StringComparer.Ordinal))
        {
            var tableIdentity = TableIdentity(table.Name);
            var tableProperties = Properties(table.Name, "table");
            if (table.RenamedFrom is { } renamedFrom) tableProperties["renamedFrom"] = TableIdentity(renamedFrom);
            AddIfPresent(tableProperties, "partitionKey", PublicExpression(table.PartitionKey, ContainsCredential(table.PartitionKey)));
            if (table.PartitionParent is { } partitionParent)
            {
                tableProperties["partitionParent"] = partitionParent.Qualified;
                tableProperties["partitionParentIdentity"] = TableIdentity(partitionParent);
                var sensitiveBound = ContainsCredential(table.PartitionBound)
                    || Tables.TryGetValue(partitionParent, out var parent) && parent.Columns.Keys.Any(column =>
                        IsSensitiveColumn(column) && DefinitionUses(parent.PartitionKey, column));
                AddIfPresent(tableProperties, "partitionBound", PublicExpression(table.PartitionBound, sensitiveBound));
            }
            tableProperties["physicalRelationshipCount"] = table.Constraints.Values.Count(item => item.Kind == "foreign-key")
                .ToString(System.Globalization.CultureInfo.InvariantCulture);
            yield return Observe("erd", tableIdentity, table.Name.Qualified, table.Source, tableProperties, table.Name.Qualified);
            yield return Observe("data-dictionary", tableIdentity, table.Name.Qualified, table.Source, tableProperties, table.Name.Qualified);

            foreach (var column in table.Columns.Values.OrderBy(item => item.Name, StringComparer.Ordinal))
            {
                var identity = tableIdentity + "/column/" + Part(column.Name);
                var displayName = table.Name.Qualified + "." + PostgreSqlTokens.Quote(column.Name);
                var properties = Properties(table.Name, "column");
                properties["column"] = column.Name;
                properties["type"] = column.Type;
                properties["nullable"] = table.NotNull(column.Name) ? "false" : "true";
                var sensitive = IsSensitiveColumn(column.Name) || ContainsCredential(column.Default) || ContainsCredential(column.Generated);
                if (sensitive) properties["sensitive"] = "yes";
                AddIfPresent(properties, "default", PublicExpression(column.Default, sensitive));
                AddIfPresent(properties, "generated", PublicExpression(column.Generated, sensitive));
                AddIfPresent(properties, "collation", column.Collation);
                AddIfPresent(properties, "identity", column.Identity);
                yield return Observe("data-dictionary", identity, displayName, column.Source, properties, displayName);
            }

            foreach (var item in table.KeysAndIndexes.OrderBy(item => item.Kind, StringComparer.Ordinal).ThenBy(item => item.Name, StringComparer.Ordinal))
            {
                var name = item.Name!;
                var identity = tableIdentity + "/" + item.Kind + "/" + Part(name);
                var displayName = table.Name.Qualified + "." + PostgreSqlTokens.Quote(name);
                var properties = Properties(table.Name, item.Kind);
                properties["name"] = name;
                properties["columns"] = string.Join(", ", item.Columns.Select(PostgreSqlTokens.Quote));
                var sensitive = ContainsCredential(item.Definition) || HasStringLiteral(item.Definition)
                    && (item.Columns.Any(IsSensitiveColumn) || table.Columns.Keys.Any(column =>
                        IsSensitiveColumn(column) && DefinitionUses(item.Definition, column)));
                if (sensitive) properties["sensitive"] = "yes";
                AddIfPresent(properties, "definition", PublicExpression(item.Definition, sensitive));
                if (item.NotValid) properties["validation"] = "not valid";
                if (item.Kind == "index")
                {
                    properties["unique"] = item.UniqueIndex ? "true" : "false";
                    properties["partial"] = item.PartialIndex ? "true" : "false";
                    if (!item.IndexValid) properties["indexValid"] = "false";
                    if (item.IndexHasExpressions) properties["indexHasExpressions"] = "true";
                    if (item.ParentIndex is { } parentIndex) properties["parentIndex"] = parentIndex.Qualified;
                }
                if (item.ReferencedTable is { } referenced)
                {
                    properties["referencedTable"] = referenced.Qualified;
                    properties["referencedTableIdentity"] = TableIdentity(referenced);
                    properties["referencedColumns"] = string.Join(", ", item.ReferencedColumns.Select(PostgreSqlTokens.Quote));
                    properties["relationshipKind"] = "physical";
                    properties["onDelete"] = item.OnDelete;
                    properties["onUpdate"] = item.OnUpdate;
                    properties["match"] = item.Match;
                    var required = item.Match == "full" ? item.Columns.Any(table.NotNull) : item.Columns.All(table.NotNull);
                    properties["minimum"] = required && !item.NotValid ? "1" : "0";
                    properties["maximum"] = "1";
                    properties["inverseMinimum"] = "0";
                    var unique = table.KeysAndIndexes.Any(key => IsUnique(key) && key.Columns.Count > 0
                        && key.Columns.All(item.Columns.Contains));
                    properties["inverseMaximum"] = unique ? "1" : "many";
                    yield return Observe("erd", identity, displayName, item.Source, properties, displayName);
                }
                yield return Observe("data-dictionary", identity, displayName, item.Source, properties, displayName);
            }
        }
        foreach (var (name, type) in Types.OrderBy(item => item.Key.Qualified, StringComparer.Ordinal))
        {
            var objectIdentity = TableIdentity(name) + "/type";
            var properties = TypeProperties(name, type.Kind, objectIdentity);
            AddIfPresent(properties, "baseType", type.BaseType);
            if (type.Nullable is { } nullable) properties["nullable"] = nullable ? "true" : "false";
            var sensitive = IsSensitiveColumn(name.Table) || ContainsCredential(type.Default) || type.Labels.Any(ContainsCredential);
            if (sensitive) properties["sensitive"] = "yes";
            AddIfPresent(properties, "default", PublicExpression(type.Default, sensitive));
            if (type.Labels.Count > 0)
            {
                var labels = string.Join(", ", type.Labels.Select(label => "'" + label.Replace("'", "''", StringComparison.Ordinal) + "'"));
                properties["enumLabels"] = PublicExpression(labels, sensitive)!;
            }
            yield return Observe("data-dictionary", objectIdentity, name.Qualified, type.Source, properties, name.Qualified);

            foreach (var check in type.Constraints.OrderBy(item => item.Name, StringComparer.Ordinal))
            {
                var identity = objectIdentity + "/check/" + Part(check.Name);
                var displayName = name.Qualified + "." + PostgreSqlTokens.Quote(check.Name);
                var constraint = TypeProperties(name, "domain-check", objectIdentity);
                constraint["name"] = check.Name;
                var sensitiveCheck = ContainsCredential(check.Definition) || sensitive && HasStringLiteral(check.Definition);
                if (sensitiveCheck) constraint["sensitive"] = "yes";
                constraint["definition"] = PublicExpression(check.Definition, sensitiveCheck)!;
                if (check.NotValid) constraint["validation"] = "not valid";
                yield return Observe("data-dictionary", identity, displayName, type.Source, constraint, displayName);
            }
        }
    }

    private static bool IsUnique(PostgreSqlConstraint item)
        => item.Kind is "primary-key" or "unique"
           || item.Kind == "index" && item.UniqueIndex && !item.PartialIndex && !item.IndexHasExpressions && item.IndexValid;

    internal static bool DefinitionUses(string? definition, string column)
        => definition is not null && PostgreSqlTokens.Read(definition, 1)
            .Any(token => token.IsIdentifier && (token.Kind == PostgreSqlTokenKind.Word
                ? PostgreSqlTokens.FoldIdentifier(token.Text) : token.Text) == column);

    private static bool IsSensitiveColumn(string name) => CredentialColumn().IsMatch(WordBoundary().Replace(name, "$1_$2"));

    private static bool ContainsCredential(string? value) => value is not null && CredentialValue().IsMatch(value);

    private static bool HasStringLiteral(string? expression)
        => expression is not null && PostgreSqlTokens.Read(expression, 1)
            .Any(token => token.Kind is PostgreSqlTokenKind.Literal or PostgreSqlTokenKind.DollarString);

    private static string? PublicExpression(string? value, bool sensitive)
        => value is not null && sensitive ? "[redacted]" : value;

    private Dictionary<string, string> Properties(PostgreSqlTableName name, string kind)
        => new(StringComparer.Ordinal)
        {
            ["factKind"] = kind,
            ["target"] = target,
            ["schema"] = name.Schema,
            ["table"] = name.Table,
            ["tableIdentity"] = TableIdentity(name),
        };

    private Dictionary<string, string> TypeProperties(PostgreSqlTableName name, string kind, string identity)
        => new(StringComparer.Ordinal)
        {
            ["factKind"] = kind,
            ["target"] = target,
            ["schema"] = name.Schema,
            ["table"] = name.Table,
            ["schemaObjectIdentity"] = identity,
            ["name"] = name.Table,
        };

    private string TableIdentity(PostgreSqlTableName name)
        => $"postgresql/{Part(repositoryId)}/{Part(target)}/{Part(name.Schema)}/{Part(name.Table)}";

    private static string Part(string value)
        => string.Concat(value.EnumerateRunes().Select(rune => rune.Value switch
        {
            >= 'A' and <= 'Z' => $"%{rune.Value:X2}",
            '.' => "%2E",
            _ => Uri.EscapeDataString(rune.ToString()),
        }));

    private static void AddIfPresent(Dictionary<string, string> properties, string key, string? value)
    {
        if (value is not null) properties[key] = value;
    }

    private static CisReferenceObservation Observe(string kind, string identity, string name, PostgreSqlLocation source,
        Dictionary<string, string> properties, string alias)
        => new(kind, identity, name, source.Path, source.Line, [identity, alias], properties);

    private static CisReferenceCoverageFinding Finding(string issue, PostgreSqlLocation source)
        => new("CIS-DOC-MAINT-003", issue, "Bind the complete ordered schema target or supply a current schema export.", [source.Evidence]);
}
