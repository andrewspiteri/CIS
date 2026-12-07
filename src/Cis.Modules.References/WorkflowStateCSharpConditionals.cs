using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Cis.Modules.References;

internal static class WorkflowStateCSharpConditionals
{
    private sealed record Branch(bool? Parent, bool? Remaining);

    internal static IReadOnlyList<TextSpan> UnresolvedRanges(IReadOnlyList<SyntaxTrivia> trivia, int length)
    {
        var symbols = new Dictionary<string, bool?>(StringComparer.Ordinal);
        var branches = new Stack<Branch>();
        var ranges = new List<TextSpan>();
        bool? active = true;
        var since = 0;
        foreach (var item in trivia)
        {
            if (!item.IsDirective) continue;
            if (active is null && item.SpanStart > since)
                ranges.Add(TextSpan.FromBounds(since, item.SpanStart));
            since = item.Span.End;
            switch (item.GetStructure())
            {
                case DefineDirectiveTriviaSyntax define:
                    SetSymbol(define.Name.ValueText, true);
                    break;
                case UndefDirectiveTriviaSyntax undefine:
                    SetSymbol(undefine.Name.ValueText, false);
                    break;
                case IfDirectiveTriviaSyntax start:
                    var condition = Evaluate(start.Condition, symbols);
                    branches.Push(new(active, !condition));
                    active &= condition;
                    break;
                case ElifDirectiveTriviaSyntax next when branches.TryPop(out var branch):
                    var nextCondition = Evaluate(next.Condition, symbols);
                    active = branch.Parent & branch.Remaining & nextCondition;
                    branches.Push(branch with { Remaining = branch.Remaining & !nextCondition });
                    break;
                case ElseDirectiveTriviaSyntax when branches.TryPop(out var prior):
                    active = prior.Parent & prior.Remaining;
                    branches.Push(prior with { Remaining = false });
                    break;
                case EndIfDirectiveTriviaSyntax when branches.TryPop(out var ended):
                    active = ended.Parent;
                    break;
            }
        }
        if (active is null && length > since) ranges.Add(TextSpan.FromBounds(since, length));
        return ranges;

        void SetSymbol(string name, bool value)
        {
            if (active == true) symbols[name] = value;
            else if (active is null && symbols.GetValueOrDefault(name) != value) symbols[name] = null;
        }
    }

    private static bool? Evaluate(ExpressionSyntax expression, IReadOnlyDictionary<string, bool?> symbols)
        => expression.Kind() switch
        {
            SyntaxKind.TrueLiteralExpression => true,
            SyntaxKind.FalseLiteralExpression => false,
            SyntaxKind.IdentifierName => symbols.GetValueOrDefault(((IdentifierNameSyntax)expression).Identifier.ValueText),
            SyntaxKind.ParenthesizedExpression => Evaluate(((ParenthesizedExpressionSyntax)expression).Expression, symbols),
            SyntaxKind.LogicalNotExpression => !Evaluate(((PrefixUnaryExpressionSyntax)expression).Operand, symbols),
            _ when expression is BinaryExpressionSyntax binary => EvaluateBinary(binary, symbols),
            _ => null
        };

    private static bool? EvaluateBinary(BinaryExpressionSyntax expression, IReadOnlyDictionary<string, bool?> symbols)
    {
        var left = Evaluate(expression.Left, symbols);
        var right = Evaluate(expression.Right, symbols);
        return expression.Kind() switch
        {
            SyntaxKind.LogicalAndExpression => left & right,
            SyntaxKind.LogicalOrExpression => left | right,
            SyntaxKind.EqualsExpression when left.HasValue && right.HasValue => left == right,
            SyntaxKind.NotEqualsExpression when left.HasValue && right.HasValue => left != right,
            _ => null
        };
    }
}
