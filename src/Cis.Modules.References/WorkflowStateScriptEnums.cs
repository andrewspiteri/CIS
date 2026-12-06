using System.Text.RegularExpressions;

namespace Cis.Modules.References;

internal static class WorkflowStateScriptEnums
{
    private static readonly Regex NonCode = new("""
        (?<comment> //[^\r\n]* | /\*[\s\S]*?(?:\*/|\z) )
        | (?<literal> "(?:\\(?:\r\n|[\s\S])|[^"\\\r\n])*" | '(?:\\(?:\r\n|[\s\S])|[^'\\\r\n])*' )
        | `(?:\\[\s\S]|[^`\\])*(?:`|\z)
        """, RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace | RegexOptions.NonBacktracking);
    private static readonly Regex Declaration = new(@"\benum\s+(?<name>[A-Za-z_$][A-Za-z0-9_$]*)",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex Body = new(@"\G\s*(?::\s*[A-Za-z_][A-Za-z0-9_.]*\s*)?\{(?<members>[^{}]*)\}",
        RegexOptions.CultureInvariant);
    private static readonly Regex Member = new(@"\A(?<name>[A-Za-z_$][A-Za-z0-9_$]*)\s*(?:=\s*(?:\x00|[A-Za-z0-9_$.+\-~!|&^*<>% \t\r\n]+))?\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal sealed record Enum(string Name, int Position, IReadOnlyList<string> Members);

    internal static IReadOnlyList<Enum> Discover(string source, out bool complete)
    {
        complete = true;
        var result = new List<Enum>();
        // Preserve offsets and leave a token for a quoted value. Comments are whitespace.
        // A backtick remains visible so a template initializer cannot masquerade as an ordinary string.
        var masked = NonCode.Replace(source, item => item.Groups["comment"].Success ? new string(' ', item.Length)
            : (item.Groups["literal"].Success ? '\0' : '`') + new string(' ', item.Length - 1));
        foreach (Match declaration in Declaration.Matches(masked))
        {
            var name = declaration.Groups["name"].Value;
            if (!name.EndsWith("State", StringComparison.Ordinal) && !name.EndsWith("Status", StringComparison.Ordinal)) continue;
            var body = Body.Match(masked, declaration.Index + declaration.Length);
            if (!body.Success || !TryReadMembers(body.Groups["members"].Value, out var members))
            {
                complete = false;
                continue;
            }
            result.Add(new(name, declaration.Index, members));
        }
        return result;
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
