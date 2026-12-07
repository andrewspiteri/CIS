namespace Cis.Modules.References;

internal sealed partial class PostgreSqlSchemaParser
{
    private void AlterSequenceOwnership(PostgreSqlReader reader)
    {
        var sequence = TableName(reader);
        reader.Require("owned");
        reader.Require("by");
        if (!reader.Try("none"))
        {
            var first = reader.Identifier();
            reader.Require(".");
            var second = reader.Identifier();
            var qualified = reader.Try(".");
            var owner = qualified ? new PostgreSqlTableName(SchemaName(first), second) : new PostgreSqlTableName(defaultSchema, first);
            var column = qualified ? reader.Identifier() : second;
            if (owner.Schema != sequence.Schema)
                throw new InvalidDataException("A sequence and its owning column must be in the same schema.");
            _ = model.Table(owner).Column(column);
        }
        reader.RequireEnd();
        // The table model records the column default. It does not inventory separate sequences.
    }

    private void AlterTable(PostgreSqlReader reader, PostgreSqlLocation source)
    {
        var guarded = IfExists(reader);
        reader.Try("only");
        var name = TableName(reader);
        if (guarded && !model.Tables.ContainsKey(name)) return;
        var table = model.Table(name);
        if (reader.Try("rename"))
        {
            Rename(table, reader, source);
            return;
        }
        if (reader.Try("set"))
        {
            reader.Require("schema");
            RenameTable(table, name with { Schema = SchemaName(reader.Identifier()) }, source);
            reader.RequireEnd();
            return;
        }

        var actions = PostgreSqlTokens.Split(reader.Remaining, ",").ToArray();
        if (actions.Length == 0) throw new InvalidDataException("A SQL ALTER TABLE declaration is missing its action.");
        foreach (var item in actions)
        {
            var action = new PostgreSqlReader(item);
            var location = source with { Line = action.Current.Line };
            if (action.Try("add"))
            {
                if (IsConstraint(action)) table.AddConstraint(TableConstraint(action, location));
                else
                {
                    action.Try("column");
                    AddColumn(table, action, location, IfNotExists(action));
                }
            }
            else if (action.Try("alter")) AlterColumn(table, action, location);
            else if (action.Try("validate"))
            {
                action.Require("constraint");
                var constraint = action.Identifier();
                if (!table.Constraints.TryGetValue(constraint, out var validated) || validated.Kind is not ("check" or "foreign-key"))
                    throw new InvalidDataException("VALIDATE CONSTRAINT refers to an unsupported or absent constraint.");
                validated.NotValid = false;
            }
            else if (action.Try("drop"))
            {
                if (action.Try("constraint")) DropConstraint(table, action);
                else
                {
                    action.Try("column");
                    DropColumn(table, action);
                }
            }
            else throw new InvalidDataException("A SQL ALTER TABLE action is unsupported.");
            action.RequireEnd();
        }
    }

    private static void AlterColumn(PostgreSqlTable table, PostgreSqlReader reader, PostgreSqlLocation source)
    {
        reader.Try("column");
        var column = table.Column(reader.Identifier());
        var set = reader.Try("set");
        var drop = !set && reader.Try("drop");
        if (!set && !drop && reader.Try("add"))
        {
            reader.Require("generated");
            var (definition, isIdentity) = Generated(reader);
            if (!isIdentity || !column.NotNull || column.Default is not null || column.Generated is not null)
                throw new InvalidDataException("ADD GENERATED requires an identity on a non-null column without an existing default or generation clause.");
            column.Generated = definition;
            column.IsIdentity = true;
        }
        else if (reader.Try("type") || set && reader.Try("data") && reader.Try("type"))
        {
            column.Type = ColumnType(reader.TakeExpression("using"));
            if (reader.Try("using")) _ = reader.TakeExpression();
        }
        else if ((set || drop) && reader.Try("not"))
        {
            reader.Require("null");
            if (drop && column.IsIdentity)
                throw new InvalidDataException("DROP NOT NULL affects an identity column.");
            if (drop && table.HasPrimaryKeyColumn(column.Name))
                throw new InvalidDataException("DROP NOT NULL affects a column in a primary key.");
            column.NotNull = set;
        }
        else if ((set || drop) && reader.Try("default"))
        {
            if (column.IsIdentity)
                throw new InvalidDataException("An ordinary default cannot be changed on an identity column.");
            column.Default = set ? PostgreSqlTokens.Format(reader.TakeExpression()) : null;
        }
        else throw new InvalidDataException("A SQL ALTER COLUMN action is unsupported.");
        column.Source = source;
    }

    private void Rename(PostgreSqlTable table, PostgreSqlReader reader, PostgreSqlLocation source)
    {
        if (reader.Try("to"))
        {
            RenameTable(table, table.Name with { Table = reader.Identifier() }, source);
        }
        else if (reader.Try("constraint"))
        {
            var previous = reader.Identifier();
            reader.Require("to");
            var name = reader.Identifier();
            if (!table.Constraints.TryGetValue(previous, out var constraint) || table.Constraints.ContainsKey(name))
                throw new InvalidDataException("A constraint rename cannot be resolved in the selected target.");
            table.Constraints.Remove(previous);
            constraint.Name = name;
            table.Constraints.Add(name, constraint);
        }
        else
        {
            reader.Try("column");
            var previous = reader.Identifier();
            reader.Require("to");
            RenameColumn(table, previous, reader.Identifier(), source);
        }
        reader.RequireEnd();
    }

    private void RenameTable(PostgreSqlTable table, PostgreSqlTableName name, PostgreSqlLocation source)
    {
        if (model.Tables.ContainsKey(name))
            throw new InvalidDataException("A table rename collides with an existing table in the selected target.");
        foreach (var (_, foreignKey) in model.References(table.Name))
            foreignKey.ReferencedTable = name;
        model.Tables.Remove(table.Name);
        table.RenamedFrom = table.Name;
        table.Name = name;
        table.Source = source;
        model.Tables.Add(name, table);
    }

    private void RenameColumn(PostgreSqlTable table, string previous, string name, PostgreSqlLocation source)
    {
        var column = table.Column(previous);
        if (table.Columns.ContainsKey(name))
            throw new InvalidDataException("A column rename collides with an existing column in the selected target.");
        // The small grammar does not resolve identifier binding inside arbitrary expressions.
        // Reject expression-bearing dependencies rather than publish an outdated definition.
        if (table.Constraints.Values.Any(item => PostgreSqlSchemaModel.DefinitionUses(item.Definition, previous))
            || table.Columns.Values.Any(item => PostgreSqlSchemaModel.DefinitionUses(item.Generated, previous)))
            throw new InvalidDataException("A column rename touches an expression-bearing dependency. Supply a current schema export.");

        table.Columns.Remove(previous);
        table.Columns.Add(name, column);
        column.Name = name;
        column.Source = source;
        foreach (var item in table.Constraints.Values) item.Columns = Replace(item.Columns, previous, name);
        foreach (var (_, foreignKey) in model.References(table.Name))
            foreignKey.ReferencedColumns = Replace(foreignKey.ReferencedColumns, previous, name);
    }

    private static IReadOnlyList<string> Replace(IReadOnlyList<string> names, string previous, string replacement)
        => names.Select(name => name == previous ? replacement : name).ToArray();

    private void Drop(PostgreSqlReader reader, PostgreSqlLocation source)
    {
        if (reader.Try("table"))
        {
            var guarded = IfExists(reader);
            var name = TableName(reader);
            var cascade = RemoveBehavior(reader);
            reader.RequireEnd();
            if (guarded && !model.Tables.ContainsKey(name)) return;
            _ = model.Table(name);
            var references = model.References(name).Where(item => item.Table.Name != name).ToArray();
            if (!cascade && references.Length > 0)
                throw new InvalidDataException("DROP TABLE has foreign key dependents in the selected target.");
            foreach (var (table, key) in references) table.Constraints.Remove(key.Name!);
            model.Tables.Remove(name);
            return;
        }
        if (reader.Try("index"))
        {
            reader.Try("concurrently");
            var guarded = IfExists(reader);
            var name = TableName(reader);
            var cascade = RemoveBehavior(reader);
            reader.RequireEnd();
            var owners = model.Tables.Values.Where(table => table.Name.Schema == name.Schema
                && table.Constraints.TryGetValue(name.Table, out var item) && item.Kind == "index").ToArray();
            if (guarded && owners.Length == 0) return;
            if (owners.Length != 1 || cascade)
                throw new InvalidDataException("The selected target does not resolve the DROP INDEX dependencies.");
            owners[0].Constraints.Remove(name.Table);
            return;
        }
        throw new InvalidDataException($"The SQL DROP declaration at line {source.Line} is outside the supported schema grammar.");
    }

    private void DropColumn(PostgreSqlTable table, PostgreSqlReader reader)
    {
        var guarded = IfExists(reader);
        var name = reader.Identifier();
        var cascade = RemoveBehavior(reader);
        if (guarded && !table.Columns.ContainsKey(name)) return;
        _ = table.Column(name);
        var primaryKey = table.Constraints.Values.FirstOrDefault(item => item.Kind == "primary-key");
        var references = model.References(table.Name).Where(item => item.ForeignKey.ReferencedColumns.Contains(name)
            || item.ForeignKey.ReferencedColumns.Count == 0 && primaryKey?.Columns.Contains(name) == true).ToArray();
        if (!cascade && references.Length > 0)
            throw new InvalidDataException("DROP COLUMN has foreign key dependents in the selected target.");
        if (table.Columns.Values.Any(item => item.Name != name && PostgreSqlSchemaModel.DefinitionUses(item.Generated, name)))
            throw new InvalidDataException("DROP COLUMN touches a generated column dependency. Supply a current schema export.");
        if (table.Constraints.Values.Any(item => !item.Columns.Contains(name) && PostgreSqlSchemaModel.DefinitionUses(item.Definition, name)))
            throw new InvalidDataException("DROP COLUMN touches an expression-bearing constraint. Supply a current schema export.");
        foreach (var (owner, key) in references) owner.Constraints.Remove(key.Name!);
        var owned = table.Constraints.Where(item => item.Value.Columns.Contains(name)).Select(item => item.Key).ToArray();
        foreach (var key in owned) table.Constraints.Remove(key);
        table.Columns.Remove(name);
    }

    private void DropConstraint(PostgreSqlTable table, PostgreSqlReader reader)
    {
        var guarded = IfExists(reader);
        var name = reader.Identifier();
        var cascade = RemoveBehavior(reader);
        if (!table.Constraints.TryGetValue(name, out var constraint) || constraint.Kind == "index")
        {
            if (guarded) return;
            throw new InvalidDataException("DROP CONSTRAINT refers to an absent constraint in the selected target.");
        }
        if (constraint.Kind is "primary-key" or "unique")
        {
            var references = model.References(table.Name).Where(item =>
                item.ForeignKey.ReferencedColumns.Count == 0 && constraint.Kind == "primary-key"
                || item.ForeignKey.ReferencedColumns.ToHashSet(StringComparer.Ordinal).SetEquals(constraint.Columns)).ToArray();
            if (references.Length > 0)
            {
                if (!cascade)
                    throw new InvalidDataException("DROP CONSTRAINT has foreign key dependents in the selected target.");
                if (table.Constraints.Values.Any(item => item != constraint && item.Kind is "primary-key" or "unique"
                    && item.Columns.ToHashSet(StringComparer.Ordinal).SetEquals(constraint.Columns)))
                    throw new InvalidDataException("DROP CONSTRAINT has multiple possible foreign key dependency bases.");
                foreach (var (owner, key) in references) owner.Constraints.Remove(key.Name!);
            }
        }
        table.Constraints.Remove(name);
    }

    private static bool IfExists(PostgreSqlReader reader)
    {
        if (!reader.Try("if")) return false;
        reader.Require("exists");
        return true;
    }

    private static bool RemoveBehavior(PostgreSqlReader reader)
    {
        if (reader.Try("cascade")) return true;
        reader.Try("restrict");
        return false;
    }
}
