using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Cis.Modules.References;

internal static class PostgreSqlEmbeddedSource
{
    public static bool HasDdlStrings(string source)
        => PostgreSqlTokens.CouldContainSchemaCommand(source) && CSharpSyntaxTree.ParseText(source).GetRoot()
            .DescendantNodes().OfType<ExpressionSyntax>().Any(HasSchemaEvidence);

    public static (string Sql, int Line) Read(string contents, string methodName, string? identifierHelper,
        string? schemaArgument, string schema)
    {
        var root = CSharpSyntaxTree.ParseText(contents).GetRoot();
        var methods = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(item => item.Identifier.ValueText == methodName || MethodIdentity(item) == methodName)
            .ToArray();
        if (methods.Length != 1)
            throw new InvalidDataException("A bound C# schema method is missing or ambiguous.");
        var method = methods[0];
        if (method.GetDiagnostics().Any(item => item.Severity == DiagnosticSeverity.Error)
            || method.DescendantTrivia().Any(item => item.IsDirective)
            || method.DescendantNodes().Any(item => item is IfStatementSyntax or ConditionalExpressionSyntax
                or SwitchExpressionSyntax or SwitchStatementSyntax or ForStatementSyntax or CommonForEachStatementSyntax
                or WhileStatementSyntax or DoStatementSyntax or GotoStatementSyntax))
            throw new InvalidDataException("A bound C# schema method has errors or unresolved conditional execution.");
        if (schemaArgument is not null && WritesParameter(method, schemaArgument))
            throw new InvalidDataException("A bound C# schema method may change its schema parameter. Bind a current schema export.");

        var candidates = method.DescendantNodes().OfType<ExpressionSyntax>()
            .Where(item => item is InterpolatedStringExpressionSyntax
                || item is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression))
            .Where(ContainsDdl).ToArray();
        if (candidates.Length != 1 || !IsDeclarativeLiteral(candidates[0]))
            throw new InvalidDataException("A bound C# schema method must contain one declarative SQL literal. A computed schema needs a current export.");

        var expression = candidates[0];
        var line = expression.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        if (expression is LiteralExpressionSyntax literalSource)
            return (literalSource.Token.ValueText, line + (literalSource.Token.IsKind(SyntaxKind.MultiLineRawStringLiteralToken) ? 1 : 0));
        var interpolatedSource = (InterpolatedStringExpressionSyntax)expression;
        if (interpolatedSource.StringStartToken.Text.Contains('\n')) line += interpolatedSource.StringStartToken.Text.AsSpan().Count('\n');
        if (string.IsNullOrWhiteSpace(identifierHelper) || string.IsNullOrWhiteSpace(schemaArgument)
            || !method.ParameterList.Parameters.Any(parameter => parameter.Identifier.ValueText == schemaArgument
                && parameter.Type is PredefinedTypeSyntax type && type.Keyword.IsKind(SyntaxKind.StringKeyword)))
            throw new InvalidDataException("An interpolated C# schema requires a declared identifier helper and string schema parameter.");

        var aliases = method.DescendantNodes().OfType<LocalFunctionStatementSyntax>()
            .Where(item => HelperAlias(item, identifierHelper, schemaArgument))
            .Select(item => item.Identifier.ValueText).ToHashSet(StringComparer.Ordinal);
        var result = new StringBuilder();
        foreach (var part in interpolatedSource.Contents)
        {
            if (part is InterpolatedStringTextSyntax text)
            {
                result.Append(text.TextToken.ValueText);
                continue;
            }
            if (part is not InterpolationSyntax { Expression: InvocationExpressionSyntax invocation, AlignmentClause: null, FormatClause: null })
                throw new InvalidDataException("A C# schema interpolation cannot be resolved without executing code.");
            var arguments = invocation.ArgumentList.Arguments;
            var tableArgument = invocation.Expression switch
            {
                IdentifierNameSyntax alias when aliases.Contains(alias.Identifier.ValueText) && arguments.Count == 1 => arguments[0],
                MemberAccessExpressionSyntax helper when helper.ToString() == identifierHelper && arguments.Count == 2
                    && IsIdentifier(arguments[0], schemaArgument) => arguments[1],
                _ => null,
            };
            if (tableArgument is not { NameColon: null, Expression: LiteralExpressionSyntax table }
                || !table.IsKind(SyntaxKind.StringLiteralExpression) || string.IsNullOrWhiteSpace(table.Token.ValueText)
                || Encoding.UTF8.GetByteCount(table.Token.ValueText) > 63 || table.Token.ValueText.Any(char.IsControl))
                throw new InvalidDataException("A C# schema identifier helper must receive a literal table name.");
            result.Append(PostgreSqlTokens.Quote(schema)).Append('.').Append(PostgreSqlTokens.Quote(table.Token.ValueText));
        }
        return (result.ToString(), line);
    }

    private static string MethodIdentity(MethodDeclarationSyntax method)
        => string.Join(".", method.Ancestors().Reverse().Select(item => item switch
        {
            BaseNamespaceDeclarationSyntax scope => scope.Name.ToString(),
            TypeDeclarationSyntax type => type.Identifier.ValueText,
            _ => null,
        }).OfType<string>().Append(method.Identifier.ValueText));

    private static bool WritesParameter(MethodDeclarationSyntax method, string name)
        => method.DescendantNodes().Select(node => node switch
        {
            AssignmentExpressionSyntax assignment => assignment.Left,
            PrefixUnaryExpressionSyntax prefix when prefix.IsKind(SyntaxKind.PreIncrementExpression)
                || prefix.IsKind(SyntaxKind.PreDecrementExpression) => prefix.Operand,
            PostfixUnaryExpressionSyntax postfix when postfix.IsKind(SyntaxKind.PostIncrementExpression)
                || postfix.IsKind(SyntaxKind.PostDecrementExpression) => postfix.Operand,
            ArgumentSyntax argument when argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
                || argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword) => argument.Expression,
            RefExpressionSyntax reference => reference.Expression,
            _ => null,
        }).OfType<ExpressionSyntax>().Any(expression => expression.DescendantNodesAndSelf()
            .OfType<IdentifierNameSyntax>().Any(identifier => identifier.Identifier.ValueText == name));

    private static bool ContainsDdl(ExpressionSyntax expression)
        => SqlCandidate(expression) is { } sql && PostgreSqlTokens.ContainsSchemaDeclaration(sql);

    private static string? SqlCandidate(ExpressionSyntax expression) => expression switch
    {
        InterpolatedStringExpressionSyntax interpolated => string.Concat(interpolated.Contents.Select(part =>
            part is InterpolatedStringTextSyntax text ? text.TextToken.ValueText : "bound_identifier")),
        LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression) => literal.Token.ValueText,
        _ => null,
    };

    private static bool HasSchemaEvidence(ExpressionSyntax expression)
    {
        if (SqlCandidate(expression) is not { } sql || !PostgreSqlTokens.CouldContainSchemaCommand(sql)
            || expression.Ancestors().Any(node => node is ThrowStatementSyntax or ThrowExpressionSyntax))
            return false;
        return LooksLikeSql(sql, expression.Parent is BinaryExpressionSyntax
            || IsCommandArgument(expression, ["Command", "CreateCommand", "Execute", "ExecuteSqlRaw", "ExecuteNonQuery", "Format", "Concat"]));
    }

    private static bool LooksLikeSql(string value, bool commandContext)
    {
        try
        {
            var tokens = PostgreSqlTokens.Read(value, 1);
            if (tokens.Count < 2 || !new[] { "create", "alter", "drop", "begin", "do", "insert", "update", "delete", "lock", "set" }
                    .Any(tokens[0].Is)) return false;
            if (tokens[0].Is("do")) return PostgreSqlTokens.ContainsSchemaDeclaration(value);
            for (var index = 0; index + 1 < tokens.Count; index++)
            {
                if (index > 0 && !tokens[index - 1].Is(";")) continue;
                var kindIndex = PostgreSqlTokens.SchemaObjectIndex(tokens, index);
                if (kindIndex < 0) continue;
                if (commandContext) return true;
                if (kindIndex + 1 >= tokens.Count || !tokens[kindIndex + 1].IsIdentifier) continue;

                var statement = tokens[index];
                var kind = tokens[kindIndex];
                if (statement.Is("drop") || kind.Is("schema")) return true;
                var tail = tokens.Skip(kindIndex + 2).TakeWhile(token => !token.Is(";"));
                if (statement.Is("create") && tail.Any(token => token.Is("(") || token.Is("as") || kind.Is("index") && token.Is("on"))
                    || statement.Is("alter") && tail.Any(token => token.Is("add") || token.Is("drop") || token.Is("alter")
                        || token.Is("set") || token.Is("rename") || token.Is("validate")))
                    return true;
            }
        }
        catch (InvalidDataException)
        {
            return PostgreSqlTokens.BeginsWithSchemaDeclaration(value)
                || commandContext && PostgreSqlTokens.ContainsSchemaDeclaration(value);
        }
        return false;
    }

    private static bool IsDeclarativeLiteral(ExpressionSyntax expression)
        => expression.Parent is ReturnStatementSyntax or ArrowExpressionClauseSyntax
           || IsCommandArgument(expression, ["Command", "CreateCommand", "ExecuteSqlRaw", "ExecuteNonQuery"]);

    private static bool IsCommandArgument(ExpressionSyntax expression, IReadOnlyList<string> names)
        => expression.Parent is ArgumentSyntax && expression.Parent.Parent?.Parent is InvocationExpressionSyntax invocation
           && (invocation.Expression is MemberAccessExpressionSyntax member && names.Contains(member.Name.Identifier.ValueText)
               || invocation.Expression is IdentifierNameSyntax name && names.Contains(name.Identifier.ValueText));

    private static bool HelperAlias(LocalFunctionStatementSyntax local, string helper, string schema)
        => local.ParameterList.Parameters.Count == 1
           && local.ExpressionBody?.Expression is InvocationExpressionSyntax call
           && call.Expression.ToString() == helper
           && call.ArgumentList.Arguments.Count == 2
           && IsIdentifier(call.ArgumentList.Arguments[0], schema)
           && IsIdentifier(call.ArgumentList.Arguments[1], local.ParameterList.Parameters[0].Identifier.ValueText);

    private static bool IsIdentifier(ArgumentSyntax argument, string name)
        => argument.NameColon is null
           && argument.Expression is IdentifierNameSyntax identifier
           && identifier.Identifier.ValueText == name;
}
