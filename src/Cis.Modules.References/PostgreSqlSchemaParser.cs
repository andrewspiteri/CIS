using Cis.Abstractions;

namespace Cis.Modules.References;

internal sealed partial class PostgreSqlSchemaParser(
    PostgreSqlSchemaModel model,
    string defaultSchema,
    IReadOnlyDictionary<string, string> schemaIdentifiers,
    bool ordered)
{
    private static readonly string[] ColumnClauses =
    [
        "constraint", "null", "not", "primary", "unique", "check", "references",
        "default", "generated", "collate",
    ];

    public void Apply(string sql, string path, int line, List<CisReferenceCoverageFinding> findings)
    {
        try
        {
            ApplyStatements(PostgreSqlTokens.Read(sql, line), path, findings, allowBlock: true);
        }
        catch (InvalidDataException exception)
        {
            findings.Add(Finding(exception.Message, new PostgreSqlLocation(path, line)));
        }
    }

    private void ApplyStatements(IReadOnlyList<PostgreSqlToken> tokens, string path,
        List<CisReferenceCoverageFinding> findings, bool allowBlock)
    {
        foreach (var statement in PostgreSqlTokens.Split(tokens, ";").Where(item => item.Count > 0))
        {
            var source = new PostgreSqlLocation(path, statement[0].Line);
            try
            {
                var reader = new PostgreSqlReader(statement);
                if (reader.Try("create")) Create(reader, source);
                else if (reader.Try("alter"))
                {
                    if (!ordered) throw new InvalidDataException("A SQL alteration requires an explicitly ordered schema target.");
                    if (reader.Try("sequence")) AlterSequenceOwnership(reader);
                    else
                    {
                        reader.Require("table");
                        if (allowBlock)
                        {
                            var staged = model.Copy();
                            new PostgreSqlSchemaParser(staged, defaultSchema, schemaIdentifiers, ordered).AlterTable(reader, source);
                            model.Commit(staged);
                        }
                        else AlterTable(reader, source);
                    }
                }
                else if (reader.Try("drop"))
                {
                    if (!ordered) throw new InvalidDataException("A SQL removal requires an explicitly ordered schema target.");
                    Drop(reader, source);
                }
                else if (reader.Try("do") && allowBlock)
                    ApplyBlock(reader, path, findings);
                else if (!new[] { "insert", "update", "delete", "truncate", "lock", "comment", "grant", "revoke",
                    "begin", "commit" }.Any(reader.Has))
                    throw new InvalidDataException("The selected source contains SQL outside the supported declarative schema grammar.");
            }
            catch (InvalidDataException exception)
            {
                findings.Add(Finding(exception.Message, source));
            }
        }
    }

    private void ApplyBlock(PostgreSqlReader reader, string path, List<CisReferenceCoverageFinding> findings)
    {
        var body = reader.Take();
        if (body.Kind != PostgreSqlTokenKind.DollarString)
            throw new InvalidDataException("A SQL installation block does not have a supported dollar-quoted body.");
        if (reader.Try("language")) reader.Require("plpgsql");
        reader.RequireEnd();
        var declaration = new PostgreSqlReader(PostgreSqlTokens.Read(body.Text, body.Line));
        declaration.Require("begin");
        var remaining = declaration.Remaining;
        var end = remaining.Count;
        if (end > 0 && remaining[end - 1].Is(";")) end--;
        if (end == 0 || !remaining[end - 1].Is("end"))
            throw new InvalidDataException("A SQL installation block has an unsupported control flow.");

        var statements = PostgreSqlTokens.Split(remaining.Take(end - 1).ToArray(), ";")
            .Where(item => item.Count > 0).ToArray();
        var declarative = new List<PostgreSqlToken>();
        for (var index = 0; index < statements.Length; index++)
        {
            var statement = statements[index];
            if (statement[0].Is("if"))
            {
                if (index + 1 == statements.Length || !IsGuard(statement, statements[index + 1], out var then))
                    throw new InvalidDataException("A conditional SQL installation step requires a selected declarative target or schema export.");
                if (!IsUnreachableGuard(statement.Take(then).Skip(1).ToArray()))
                    throw new InvalidDataException("A potentially aborting SQL installation guard cannot be resolved in the selected target.");
                index++;
                continue;
            }
            declarative.AddRange(statement);
            declarative.Add(new PostgreSqlToken(";", PostgreSqlTokenKind.Symbol, statement[0].Line));
        }
        var staged = model.Copy();
        var findingsBefore = findings.Count;
        new PostgreSqlSchemaParser(staged, defaultSchema, schemaIdentifiers, ordered)
            .ApplyStatements(declarative, path, findings, allowBlock: false);
        if (findings.Count == findingsBefore) model.Commit(staged);
    }

    private static bool IsGuard(IReadOnlyList<PostgreSqlToken> statement, IReadOnlyList<PostgreSqlToken> trailing, out int then)
    {
        then = -1;
        if (trailing.Count != 2 || !trailing[0].Is("end") || !trailing[1].Is("if")) return false;
        then = Array.FindIndex(statement.ToArray(), token => token.Is("then"));
        return then > 1 && statement.Count == then + 4
            && statement[then + 1].Is("raise") && statement[then + 2].Is("exception")
            && statement[then + 3].Kind == PostgreSqlTokenKind.Literal;
    }

    private static bool IsUnreachableGuard(IReadOnlyList<PostgreSqlToken> condition)
    {
        var first = 0;
        var last = condition.Count - 1;
        while (first < last && condition[first].Is("(") && condition[last].Is(")"))
        {
            first++;
            last--;
        }
        return first == last && (condition[first].Is("false") || condition[first].Is("null"));
    }

    private void Create(PostgreSqlReader reader, PostgreSqlLocation source)
    {
        if (reader.Try("table")) CreateTable(reader, source);
        else if (reader.Try("schema"))
        {
            IfNotExists(reader);
            _ = SchemaName(reader.Identifier());
            reader.RequireEnd();
        }
        else if (reader.Try("unique"))
        {
            reader.Require("index");
            CreateIndex(reader, source, unique: true);
        }
        else if (reader.Try("index")) CreateIndex(reader, source, unique: false);
        // The selected model covers declarative table structure. These definitions are
        // separate PostgreSQL object kinds and their bodies are never interpreted.
        else if (!reader.Has("function") && !reader.Has("trigger") && !reader.Has("sequence"))
            throw new InvalidDataException("The selected SQL contains an unsupported CREATE declaration.");
    }

    private void CreateTable(PostgreSqlReader reader, PostgreSqlLocation source)
    {
        var guarded = IfNotExists(reader);
        var name = TableName(reader);
        var columns = reader.Group();
        reader.RequireEnd();
        if (guarded && model.Tables.ContainsKey(name)) return;
        var table = new PostgreSqlTable(name, source);
        foreach (var item in PostgreSqlTokens.Split(columns, ","))
        {
            var part = new PostgreSqlReader(item);
            var location = source with { Line = part.Current.Line };
            if (part.Has("like") || part.Has("exclude"))
                throw new InvalidDataException("A table uses unsupported inherited columns or exclusion constraints.");
            if (IsConstraint(part)) table.AddConstraint(TableConstraint(part, location));
            else AddColumn(table, part, location, guarded: false);
            part.RequireEnd();
        }
        if (!model.Tables.TryAdd(name, table))
            throw new InvalidDataException("The selected target contains conflicting CREATE TABLE declarations.");
    }

    private void CreateIndex(PostgreSqlReader reader, PostgreSqlLocation source, bool unique)
    {
        reader.Try("concurrently");
        var guarded = IfNotExists(reader);
        var name = reader.Identifier();
        reader.Require("on");
        reader.Try("only");
        var table = model.Table(TableName(reader));
        var method = reader.Try("using") ? reader.Identifier() : "btree";
        var columns = reader.Group();
        var included = reader.Try("include") ? reader.Group() : [];
        var partial = reader.Try("where");
        var predicate = partial ? reader.TakeExpression() : [];
        reader.RequireEnd();
        if (model.HasRelationName(table.Name.Schema, name))
        {
            if (guarded) return;
            throw new InvalidDataException("A SQL index name conflicts with a relation in the target schema.");
        }

        var constraint = new PostgreSqlConstraint("index", name,
            IndexColumns(columns), source)
        {
            Definition = $"using {method} ({PostgreSqlTokens.Format(columns)})"
                + (included.Count > 0 ? $" include ({PostgreSqlTokens.Format(included)})" : string.Empty)
                + (partial ? $" where {PostgreSqlTokens.Format(predicate)}" : string.Empty),
            UniqueIndex = unique,
            PartialIndex = partial,
        };
        table.AddConstraint(constraint);
    }

    private static IReadOnlyList<string> IndexColumns(IReadOnlyList<PostgreSqlToken> tokens)
    {
        var columns = new List<string>();
        foreach (var part in PostgreSqlTokens.Split(tokens, ","))
        {
            var column = new PostgreSqlReader(part);
            if (!column.Current.IsIdentifier)
                throw new InvalidDataException("A SQL index key uses an expression or modifier outside the supported grammar.");
            columns.Add(column.Identifier());
            if (!column.Try("asc")) column.Try("desc");
            if (column.Try("nulls") && !column.Try("first")) column.Require("last");
            if (!column.End)
                throw new InvalidDataException("A SQL index key uses an expression or modifier outside the supported grammar.");
        }
        if (columns.Count == 0) throw new InvalidDataException("A SQL index does not declare any key columns.");
        return columns;
    }

    private void AddColumn(PostgreSqlTable table, PostgreSqlReader reader, PostgreSqlLocation source, bool guarded)
    {
        var name = reader.Identifier();
        if (ColumnClauses.Any(reader.Has))
            throw new InvalidDataException("A column does not declare a supported type.");
        var type = ColumnType(reader.TakeExpression(ColumnClauses));
        var column = new PostgreSqlColumn(name, type, source);
        if (type is "smallserial" or "serial" or "bigserial" or "serial2" or "serial4" or "serial8") column.NotNull = true;
        var constraints = new List<PostgreSqlConstraint>();
        while (!reader.End)
        {
            var clause = source with { Line = reader.Current.Line };
            var constraintName = reader.Try("constraint") ? reader.Identifier() : null;
            if (reader.Try("not"))
            {
                reader.Require("null");
                column.NotNull = true;
                if (constraintName is not null) throw new InvalidDataException("A named NOT NULL declaration requires a schema export.");
            }
            else if (reader.Try("null"))
            {
                column.NotNull = false;
                if (constraintName is not null) throw new InvalidDataException("A named NULL declaration is unsupported.");
            }
            else if (reader.Try("default"))
            {
                if (constraintName is not null) throw new InvalidDataException("A named default declaration is unsupported.");
                column.Default = PostgreSqlTokens.Format(reader.TakeExpression(ColumnClauses));
            }
            else if (reader.Try("collate"))
            {
                if (constraintName is not null) throw new InvalidDataException("A named collation declaration is unsupported.");
                column.Collation = QualifiedIdentifier(reader);
            }
            else if (reader.Try("generated"))
            {
                if (constraintName is not null) throw new InvalidDataException("A named generated declaration is unsupported.");
                (column.Generated, column.IsIdentity) = Generated(reader);
                if (column.IsIdentity) column.NotNull = true;
            }
            else if (reader.Try("primary"))
            {
                reader.Require("key");
                constraints.Add(new PostgreSqlConstraint("primary-key", constraintName, [name], clause));
            }
            else if (reader.Try("unique"))
                constraints.Add(new PostgreSqlConstraint("unique", constraintName, [name], clause));
            else if (reader.Try("references"))
                constraints.Add(ForeignKey(reader, constraintName, [name], clause));
            else if (reader.Try("check"))
                constraints.Add(Check(reader, constraintName, [name], clause));
            else
                throw new InvalidDataException("A column contains an unsupported PostgreSQL clause.");
        }
        if (guarded && table.Columns.ContainsKey(name)) return;
        if (!table.Columns.TryAdd(name, column)) throw new InvalidDataException("A table has conflicting column declarations.");
        // A table-level PRIMARY KEY may have been declared before this column.
        if (table.HasPrimaryKeyColumn(name)) column.NotNull = true;
        foreach (var constraint in constraints) table.AddConstraint(constraint);
    }

    private PostgreSqlConstraint TableConstraint(PostgreSqlReader reader, PostgreSqlLocation source)
    {
        var name = reader.Try("constraint") ? reader.Identifier() : null;
        if (reader.Try("primary"))
        {
            reader.Require("key");
            return new PostgreSqlConstraint("primary-key", name, Columns(reader), source);
        }
        if (reader.Try("unique"))
        {
            var definition = string.Empty;
            if (reader.Try("nulls"))
            {
                definition = reader.Try("not") ? "nulls not distinct" : "nulls distinct";
                reader.Require("distinct");
            }
            return new PostgreSqlConstraint("unique", name, Columns(reader), source)
            {
                Definition = definition.Length == 0 ? null : definition,
            };
        }
        if (reader.Try("check")) return Check(reader, name, [], source);
        reader.Require("foreign");
        reader.Require("key");
        var columns = Columns(reader);
        reader.Require("references");
        return ForeignKey(reader, name, columns, source);
    }

    private PostgreSqlConstraint ForeignKey(PostgreSqlReader reader, string? name, IReadOnlyList<string> columns, PostgreSqlLocation source)
    {
        var result = new PostgreSqlConstraint("foreign-key", name, columns, source)
        {
            ReferencedTable = TableName(reader),
            ReferencedColumns = reader.Has("(") ? Columns(reader) : [],
        };
        if (reader.Try("match"))
        {
            if (reader.Try("full")) result.Match = "full";
            else reader.Require("simple");
        }
        var actions = new HashSet<string>(StringComparer.Ordinal);
        while (reader.Try("on"))
        {
            var operation = reader.Try("delete") ? "delete" : DefaultAction(reader, "update");
            if (!actions.Add(operation)) throw new InvalidDataException("A foreign key repeats an update or delete action.");
            var action = ReferentialAction(reader);
            if (operation == "delete") result.OnDelete = action;
            else result.OnUpdate = action;
        }
        var modifiers = new List<string>();
        if (reader.Has("not") && reader.NextIs("deferrable"))
        {
            reader.Require("not");
            reader.Require("deferrable");
            modifiers.Add("not deferrable");
        }
        else if (reader.Try("deferrable")) modifiers.Add("deferrable");
        if (reader.Try("initially"))
            modifiers.Add(reader.Try("deferred") ? "initially deferred" : "initially " + DefaultAction(reader, "immediate"));
        if (modifiers.Count > 0) result.Definition = string.Join(" ", modifiers);
        result.NotValid = ReadNotValid(reader);
        return result;
    }

    private static PostgreSqlConstraint Check(PostgreSqlReader reader, string? name,
        IReadOnlyList<string> columns, PostgreSqlLocation source)
        => new("check", name, columns, source)
        {
            Definition = PostgreSqlTokens.Format(reader.Group()),
            NotValid = ReadNotValid(reader),
        };

    private static bool ReadNotValid(PostgreSqlReader reader)
    {
        if (!reader.Has("not") || !reader.NextIs("valid")) return false;
        reader.Require("not");
        reader.Require("valid");
        return true;
    }

    private static (string Definition, bool IsIdentity) Generated(PostgreSqlReader reader)
    {
        var mode = reader.Try("always") ? "always" : DefaultAction(reader, "by") + " " + DefaultAction(reader, "default");
        reader.Require("as");
        if (reader.Try("identity"))
        {
            var options = reader.Has("(") ? $" ({PostgreSqlTokens.Format(reader.Group())})" : string.Empty;
            return ($"{mode} as identity{options}", true);
        }
        var expression = PostgreSqlTokens.Format(reader.Group());
        var storage = reader.Try("stored") ? "stored" : DefaultAction(reader, "virtual");
        return ($"{mode} as ({expression}) {storage}", false);
    }

    private static string ReferentialAction(PostgreSqlReader reader)
    {
        if (reader.Try("cascade")) return "cascade";
        if (reader.Try("restrict")) return "restrict";
        if (reader.Try("no")) return "no " + DefaultAction(reader, "action");
        reader.Require("set");
        return reader.Try("null") ? "set null" : "set " + DefaultAction(reader, "default");
    }

    private PostgreSqlTableName TableName(PostgreSqlReader reader)
    {
        var first = reader.Identifier();
        return reader.Try(".") ? new PostgreSqlTableName(SchemaName(first), reader.Identifier())
            : new PostgreSqlTableName(defaultSchema, first);
    }

    private string SchemaName(string name)
    {
        if (schemaIdentifiers.TryGetValue(name.ToLowerInvariant(), out var resolved)) return resolved;
        if (name.StartsWith("__", StringComparison.Ordinal) && name.EndsWith("__", StringComparison.Ordinal))
            throw new InvalidDataException("A schema identifier placeholder has no selected target binding.");
        return name;
    }

    private static string ColumnType(IReadOnlyList<PostgreSqlToken> tokens)
    {
        var reader = new PostgreSqlReader(tokens);
        var keyword = reader.Current.Kind == PostgreSqlTokenKind.Word;
        var type = reader.Identifier();
        if (reader.Try(".")) _ = reader.Identifier();
        else if (keyword && type == "double") reader.Require("precision");
        else if (keyword && type is "character" or "char" or "bit") reader.Try("varying");
        if (reader.Has("("))
        {
            var modifier = reader.Group();
            if (modifier.Count == 0) throw new InvalidDataException("A PostgreSQL column type modifier is empty.");
        }
        if (keyword && type is "time" or "timestamp" && (reader.Try("with") || reader.Try("without")))
        {
            reader.Require("time");
            reader.Require("zone");
        }
        while (reader.Try("["))
        {
            if (!reader.Has("]") && !int.TryParse(reader.Take().Text, out _))
                throw new InvalidDataException("A PostgreSQL array dimension is unsupported.");
            reader.Require("]");
        }
        reader.RequireEnd();
        return PostgreSqlTokens.Format(tokens);
    }

    private static IReadOnlyList<string> Columns(PostgreSqlReader reader)
        => PostgreSqlTokens.Split(reader.Group(), ",").Select(part =>
        {
            var column = new PostgreSqlReader(part);
            var name = column.Identifier();
            column.RequireEnd();
            return name;
        }).ToArray();

    private static string QualifiedIdentifier(PostgreSqlReader reader)
    {
        var first = PostgreSqlTokens.Quote(reader.Identifier());
        return reader.Try(".") ? first + "." + PostgreSqlTokens.Quote(reader.Identifier()) : first;
    }

    private static bool IsConstraint(PostgreSqlReader reader)
        => reader.Has("constraint") || reader.Has("primary") || reader.Has("unique") || reader.Has("check") || reader.Has("foreign");

    private static bool IfNotExists(PostgreSqlReader reader)
    {
        if (!reader.Try("if")) return false;
        reader.Require("not");
        reader.Require("exists");
        return true;
    }

    private static string DefaultAction(PostgreSqlReader reader, string action)
    {
        reader.Require(action);
        return action;
    }

    private static CisReferenceCoverageFinding Finding(string issue, PostgreSqlLocation source)
        => new("CIS-DOC-MAINT-003", issue, "Bind a supported ordered schema target or supply a current schema export.", [source.Evidence]);
}
