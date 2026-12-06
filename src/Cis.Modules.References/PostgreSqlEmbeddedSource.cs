using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Cis.Modules.References;

internal static partial class PostgreSqlEmbeddedSource
{
    [GeneratedRegex(@"\b(?:CREATE\s+(?:TABLE|SCHEMA)|ALTER\s+TABLE|DROP\s+TABLE)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DdlHint();

    [GeneratedRegex(@"^\s*(?:CREATE\s+(?:TABLE|SCHEMA)|ALTER\s+TABLE|DROP\s+TABLE)\s+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DdlPrefix();

    public static bool CouldContainDdl(string source) => DdlHint().IsMatch(source);

    public static bool HasDdlStrings(string source)
        => CouldContainDdl(source) && CSharpSyntaxTree.ParseText(source).GetRoot()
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

    private static bool ContainsDdl(ExpressionSyntax expression) => expression switch
    {
        InterpolatedStringExpressionSyntax interpolated => interpolated.Contents.OfType<InterpolatedStringTextSyntax>()
            .Any(part => CouldContainDdl(part.TextToken.ValueText)),
        LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression) => CouldContainDdl(literal.Token.ValueText),
        _ => false,
    };

    private static bool HasSchemaEvidence(ExpressionSyntax expression)
    {
        if (expression.Ancestors().Any(node => node is ThrowStatementSyntax or ThrowExpressionSyntax))
            return false;
        switch (expression)
        {
            case InterpolatedStringExpressionSyntax interpolated when ContainsDdl(interpolated):
                return LooksLikeSql(string.Concat(interpolated.Contents.Select(part =>
                    part is InterpolatedStringTextSyntax text ? text.TextToken.ValueText : "bound_identifier")));
            case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression):
            {
                var value = literal.Token.ValueText;
                if (!CouldContainDdl(value)) return false;
                if (LooksLikeSql(value)) return true;
                return DdlPrefix().IsMatch(value) && (literal.Parent is BinaryExpressionSyntax
                    || IsCommandArgument(literal, ["Command", "CreateCommand", "Execute", "ExecuteSqlRaw", "ExecuteNonQuery", "Format", "Concat"]));
            }
            default:
                return false;
        }
    }

    private static bool LooksLikeSql(string value)
    {
        try
        {
            var tokens = PostgreSqlTokens.Read(value, 1);
            if (tokens.Count < 3 || !new[] { "create", "alter", "drop", "begin", "do", "insert", "update", "delete", "lock", "set" }
                    .Any(tokens[0].Is)) return false;
            if (tokens[0].Is("do")) return PostgreSqlTokens.ContainsSchemaDeclaration(value);
            for (var index = 0; index + 2 < tokens.Count; index++)
            {
                if (index > 0 && !tokens[index - 1].Is(";")) continue;
                var statement = tokens[index];
                var kind = tokens[index + 1];
                if ((!statement.Is("create") && !statement.Is("alter") && !statement.Is("drop"))
                    || !kind.Is("table") && !kind.Is("schema") || !tokens[index + 2].IsIdentifier)
                    continue;
                if (statement.Is("drop") || kind.Is("schema")) return true;
                var tail = tokens.Skip(index + 3).TakeWhile(token => !token.Is(";"));
                if (statement.Is("create") && tail.Any(token => token.Is("(") || token.Is("as"))
                    || statement.Is("alter") && tail.Any(token => token.Is("add") || token.Is("drop") || token.Is("alter")
                        || token.Is("set") || token.Is("rename") || token.Is("validate")))
                    return true;
            }
        }
        catch (InvalidDataException)
        {
            return DdlPrefix().IsMatch(value);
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
