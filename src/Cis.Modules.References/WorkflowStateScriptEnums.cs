using System.Text.RegularExpressions;

namespace Cis.Modules.References;

internal static class WorkflowStateScriptEnums
{
    private static readonly Regex Token = new("""
        (?<comment> //[^\r\n]* | /\*[\s\S]*?(?:\*/|\z) )
        | (?<string> "(?:\\(?:\r\n|[\s\S])|[^"\\\r\n])*" | '(?:\\(?:\r\n|[\s\S])|[^'\\\r\n])*' )
        | (?<template> \x60(?:\\[\s\S]|[^\x60\\])*(?:\x60|\z) )
        | (?<word> [A-Za-z0-9_$]+ )
        | (?<symbol> \+\+ | -- | \?\. | [^\s] )
        """, RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace | RegexOptions.NonBacktracking);
    private static readonly Regex RegularExpression = new("""
        \G/(?:\\[^\r\n] | \[(?:\\[^\r\n]|[^\r\n\\\]])*\] | [^\r\n/\\\[])+/[A-Za-z]*
        """, RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace);
    private static readonly Regex EnumKeyword = new(@"(?:^|[^\w$])enum(?:$|[^\w$])",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex Declaration = new(@"\benum\s+(?<name>[A-Za-z_$][A-Za-z0-9_$]*)",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex Body = new(@"\G\s*(?::\s*[A-Za-z_][A-Za-z0-9_.]*\s*)?\{(?<members>[^{}]*)\}",
        RegexOptions.CultureInvariant);
    private static readonly Regex Member = new(@"\A(?<name>[A-Za-z_$][A-Za-z0-9_$]*)\s*(?:=\s*(?:\x00|[A-Za-z0-9_$.+\-~!|&^*<>% \t\r\n]+))?\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal sealed record Enum(string Name, int Position, IReadOnlyList<string> Members);

    internal static IReadOnlyList<Enum> Discover(string source, out string? limitation)
    {
        limitation = null;
        var result = new List<Enum>();
        if (!EnumKeyword.IsMatch(source)) return result;
        var masked = MaskNonCode(source, out var complete);
        if (!complete) limitation = "Workflow enum coverage could not establish script token boundaries.";
        foreach (Match declaration in Declaration.Matches(masked))
        {
            if (!IsWorkflow(declaration)) continue;
            var name = declaration.Groups["name"].Value;
            var body = Body.Match(masked, declaration.Index + declaration.Length);
            if (!body.Success || !TryReadMembers(body.Groups["members"].Value, out var members))
            {
                limitation ??= "A workflow enum declaration uses syntax outside the supported member forms.";
                continue;
            }
            result.Add(new(name, declaration.Index, members));
        }
        return result;
    }

    private static bool IsWorkflow(Match declaration)
    {
        var name = declaration.Groups["name"].Value;
        return name.EndsWith("State", StringComparison.Ordinal) || name.EndsWith("Status", StringComparison.Ordinal);
    }

    private static string MaskNonCode(string source, out bool complete)
    {
        complete = true;
        var masked = source.ToCharArray();
        var controlParentheses = new Stack<bool>();
        var previousControl = false;
        var afterMemberAccess = false;
        bool? startsExpression = true;
        for (var index = 0; index < source.Length;)
        {
            var token = Token.Match(source, index);
            if (!token.Success) break;
            index = token.Index + token.Length;
            if (token.Groups["comment"].Success)
            {
                Mask(token, ' ');
                continue;
            }

            var wasControl = previousControl;
            previousControl = false;
            if (token.Value == "/" && startsExpression != false)
            {
                // A regex body may contain quotes, braces, comment delimiters, and backticks.
                // Consume it atomically before those tokens can change the lexical context.
                var regex = RegularExpression.Match(source, token.Index);
                if (regex.Success)
                {
                    if (startsExpression is null) complete = false;
                    Mask(regex, '\x60');
                    index = regex.Index + regex.Length;
                    startsExpression = false;
                    afterMemberAccess = false;
                    continue;
                }
                if (startsExpression == true) complete = false;
            }

            if (token.Groups["string"].Success || token.Groups["template"].Success)
            {
                var template = token.Groups["template"].Success;
                if (template && (token.Length < 2 || token.Value[^1] != '\x60')) complete = false;
                Mask(token, template ? '\x60' : '\0');
                startsExpression = false;
            }
            else if (token.Groups["word"].Success)
            {
                previousControl = !afterMemberAccess && token.Value is "if" or "while" or "for" or "with" or "switch" or "catch";
                startsExpression = !afterMemberAccess && token.Value is "return" or "throw" or "yield" or "case" or "delete"
                    or "void" or "typeof" or "new" or "in" or "instanceof" or "await" or "of" or "else" or "do";
            }
            else
            {
                if (token.Value == "(") controlParentheses.Push(wasControl);
                startsExpression = token.Value switch
                {
                    ")" => controlParentheses.TryPop(out var control) && control,
                    "}" => null,
                    "]" or "." or "?." or "++" or "--" => false,
                    _ => true
                };
            }
            afterMemberAccess = token.Value is "." or "?.";
        }
        return new(masked);

        void Mask(Match token, char marker)
        {
            Array.Fill(masked, ' ', token.Index, token.Length);
            masked[token.Index] = marker;
        }
    }

    private static bool TryReadMembers(string body, out IReadOnlyList<string> members)
    {
        var names = new List<string>();
        members = names;
        var entries = body.Split(',');
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = entries[index].Trim();
            if (entry.Length == 0 && index == entries.Length - 1) break;
            var member = Member.Match(entry);
            if (!member.Success) return false;
            names.Add(member.Groups["name"].Value);
        }
        return true;
    }
}
