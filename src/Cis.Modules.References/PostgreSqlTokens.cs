namespace Cis.Modules.References;

internal enum PostgreSqlTokenKind
{
    Word,
    Identifier,
    Literal,
    Number,
    DollarString,
    Symbol,
}

internal readonly record struct PostgreSqlToken(string Text, PostgreSqlTokenKind Kind, int Line)
{
    public bool Is(string text) => Kind is PostgreSqlTokenKind.Word or PostgreSqlTokenKind.Symbol
        && Text.Equals(text, StringComparison.OrdinalIgnoreCase);

    public bool IsIdentifier => Kind is PostgreSqlTokenKind.Word or PostgreSqlTokenKind.Identifier;

    public string Sql => Kind switch
    {
        PostgreSqlTokenKind.Identifier => PostgreSqlTokens.Quote(Text),
        PostgreSqlTokenKind.DollarString => "$sql$" + Text + "$sql$",
        PostgreSqlTokenKind.Word => Text.ToLowerInvariant(),
        _ => Text,
    };
}

internal static class PostgreSqlTokens
{
    public static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";

    public static string Format(IEnumerable<PostgreSqlToken> tokens)
        => string.Join(" ", tokens.Select(token => token.Sql));

    public static bool ContainsSchemaDeclaration(string sql)
    {
        try
        {
            return ContainsSchemaDeclaration(Read(sql, 1), includeBlock: true);
        }
        catch (InvalidDataException)
        {
            // The caller has already seen a DDL signal. Keep malformed candidates
            // in the assessed scope so failure cannot become a no-persistence claim.
            return true;
        }
    }

    private static bool ContainsSchemaDeclaration(IReadOnlyList<PostgreSqlToken> tokens, bool includeBlock)
    {
        for (var index = 0; index + 1 < tokens.Count; index++)
        {
            var token = tokens[index];
            var next = tokens[index + 1];
            if ((token.Is("create") || token.Is("alter") || token.Is("drop"))
                && (next.Is("table") || next.Is("schema") || next.Is("index")))
                return true;
            if (includeBlock && token.Is("do") && next.Kind == PostgreSqlTokenKind.DollarString
                && ContainsSchemaDeclaration(Read(next.Text, next.Line), includeBlock: false))
                return true;
        }
        return false;
    }

    public static IReadOnlyList<PostgreSqlToken> Read(string sql, int firstLine)
    {
        var tokens = new List<PostgreSqlToken>();
        var line = firstLine;
        var index = 0;
        while (index < sql.Length)
        {
            var c = sql[index];
            var startLine = line;
            if (char.IsWhiteSpace(c))
            {
                if (c == '\n') line++;
                index++;
                continue;
            }

            if (sql.AsSpan(index).StartsWith("--", StringComparison.Ordinal))
            {
                var newline = sql.IndexOf('\n', index + 2);
                index = newline < 0 ? sql.Length : newline;
                continue;
            }

            if (sql.AsSpan(index).StartsWith("/*", StringComparison.Ordinal))
            {
                SkipComment(sql, ref index, ref line);
                continue;
            }

            if (c == '$' && TryReadDollarString(sql, ref index, ref line, out var body))
            {
                tokens.Add(new PostgreSqlToken(body, PostgreSqlTokenKind.DollarString, startLine));
                continue;
            }

            if (c is '\'' or '"')
            {
                var start = index;
                var escaped = c == '\'' && index > 0 && sql[index - 1] is 'E' or 'e'
                    && (index == 1 || !IsWord(sql[index - 2]));
                ReadQuoted(sql, c, escaped, ref index, ref line);
                var text = sql[start..index];
                tokens.Add(c == '"'
                    ? new PostgreSqlToken(text[1..^1].Replace("\"\"", "\""), PostgreSqlTokenKind.Identifier, startLine)
                    : new PostgreSqlToken(text, PostgreSqlTokenKind.Literal, startLine));
                continue;
            }

            if (char.IsAsciiDigit(c) || c == '.' && index + 1 < sql.Length && char.IsAsciiDigit(sql[index + 1]))
            {
                var start = index;
                ReadNumber(sql, ref index);
                tokens.Add(new PostgreSqlToken(sql[start..index], PostgreSqlTokenKind.Number, startLine));
                continue;
            }

            if (IsWord(c))
            {
                var start = index++;
                while (index < sql.Length && (IsWord(sql[index]) || sql[index] == '$')) index++;
                if (index + 1 < sql.Length && sql[index] == '\''
                    && sql.AsSpan(start, index - start).Equals("E", StringComparison.OrdinalIgnoreCase))
                {
                    ReadQuoted(sql, '\'', escaped: true, ref index, ref line);
                    tokens.Add(new PostgreSqlToken(sql[start..index], PostgreSqlTokenKind.Literal, startLine));
                }
                else
                {
                    tokens.Add(new PostgreSqlToken(sql[start..index], PostgreSqlTokenKind.Word, startLine));
                }
                continue;
            }

            var symbolStart = index++;
            if (c == ':' && index < sql.Length && sql[index] == ':') index++;
            else if (IsOperator(c)) ReadOperator(sql, symbolStart, ref index);
            tokens.Add(new PostgreSqlToken(sql[symbolStart..index], PostgreSqlTokenKind.Symbol, startLine));
        }
        return tokens;
    }

    public static IEnumerable<IReadOnlyList<PostgreSqlToken>> Split(
        IReadOnlyList<PostgreSqlToken> tokens,
        string delimiter)
    {
        var depth = 0;
        var start = 0;
        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (token.Is("(") || token.Is("[")) depth++;
            else if (token.Is(")") || token.Is("]")) depth--;
            if (depth < 0) throw new InvalidDataException("A SQL group closes without an opening delimiter.");
            if (depth != 0 || !token.Is(delimiter)) continue;
            yield return tokens.Skip(start).Take(index - start).ToArray();
            start = index + 1;
        }
        if (depth != 0) throw new InvalidDataException("A SQL group is not closed.");
        if (start < tokens.Count) yield return tokens.Skip(start).ToArray();
    }

    private static bool IsWord(char value) => char.IsLetterOrDigit(value) || value == '_';

    private static bool IsOperator(char value) => "~!@#^&|`?+-*/%<>=".Contains(value);

    private static void ReadOperator(string sql, int start, ref int index)
    {
        while (index < sql.Length && IsOperator(sql[index])
            && !sql.AsSpan(index).StartsWith("--", StringComparison.Ordinal)
            && !sql.AsSpan(index).StartsWith("/*", StringComparison.Ordinal))
            index++;
        if (sql.AsSpan(start, index - start).IndexOfAny("~!@#%^&|`?") >= 0) return;
        while (index > start + 1 && sql[index - 1] is '+' or '-') index--;
    }

    private static void ReadNumber(string sql, ref int index)
    {
        while (index < sql.Length && (char.IsAsciiDigit(sql[index]) || sql[index] == '_')) index++;
        if (index < sql.Length && sql[index] == '.' && (index + 1 == sql.Length || sql[index + 1] != '.'))
        {
            index++;
            while (index < sql.Length && (char.IsAsciiDigit(sql[index]) || sql[index] == '_')) index++;
        }
        if (index >= sql.Length || sql[index] is not ('e' or 'E')) return;
        var exponent = index + 1;
        if (exponent < sql.Length && sql[exponent] is '+' or '-') exponent++;
        var firstDigit = exponent;
        while (exponent < sql.Length && (char.IsAsciiDigit(sql[exponent]) || sql[exponent] == '_')) exponent++;
        if (exponent > firstDigit) index = exponent;
    }

    private static void SkipComment(string sql, ref int index, ref int line)
    {
        var depth = 1;
        index += 2;
        while (index < sql.Length && depth > 0)
        {
            if (sql.AsSpan(index).StartsWith("/*", StringComparison.Ordinal))
            {
                depth++;
                index += 2;
            }
            else if (sql.AsSpan(index).StartsWith("*/", StringComparison.Ordinal))
            {
                depth--;
                index += 2;
            }
            else if (sql[index++] == '\n') line++;
        }
        if (depth != 0) throw new InvalidDataException("A SQL block comment is not closed.");
    }

    private static void ReadQuoted(string sql, char quote, bool escaped, ref int index, ref int line)
    {
        index++;
        while (index < sql.Length)
        {
            var c = sql[index++];
            if (c == '\n') line++;
            if (escaped && c == '\\' && index < sql.Length)
            {
                if (sql[index++] == '\n') line++;
                continue;
            }
            if (c != quote) continue;
            if (index >= sql.Length || sql[index] != quote) return;
            index++;
        }
        throw new InvalidDataException("A SQL quoted value is not closed.");
    }

    private static bool TryReadDollarString(string sql, ref int index, ref int line, out string body)
    {
        body = string.Empty;
        var separatorEnd = index + 1;
        if (separatorEnd < sql.Length && char.IsDigit(sql[separatorEnd])) return false;
        while (separatorEnd < sql.Length && IsWord(sql[separatorEnd])) separatorEnd++;
        if (separatorEnd == sql.Length || sql[separatorEnd] != '$') return false;
        var separator = sql[index..(separatorEnd + 1)];
        var close = sql.IndexOf(separator, separatorEnd + 1, StringComparison.Ordinal);
        if (close < 0) throw new InvalidDataException("A SQL dollar-quoted value is not closed.");
        body = sql[(separatorEnd + 1)..close];
        line += body.AsSpan().Count('\n');
        index = close + separator.Length;
        return true;
    }
}

internal sealed class PostgreSqlReader(IReadOnlyList<PostgreSqlToken> tokens)
{
    private int _position;

    public bool End => _position >= tokens.Count;
    public int Position => _position;
    public PostgreSqlToken Current => !End ? tokens[_position] : default;
    public bool Has(string value) => !End && Current.Is(value);
    public bool NextIs(string value) => _position + 1 < tokens.Count && tokens[_position + 1].Is(value);
    public IReadOnlyList<PostgreSqlToken> Remaining => tokens.Skip(_position).ToArray();

    public bool Try(string value)
    {
        if (!Has(value)) return false;
        _position++;
        return true;
    }

    public void Require(string value)
    {
        if (!Try(value)) throw new InvalidDataException($"Expected SQL syntax '{value}'.");
    }

    public void RequireEnd()
    {
        if (!End) throw new InvalidDataException("A SQL declaration contains an unsupported clause.");
    }

    public PostgreSqlToken Take()
    {
        if (End) throw new InvalidDataException("A SQL declaration ends unexpectedly.");
        return tokens[_position++];
    }

    public string Identifier()
    {
        var token = Take();
        if (!token.IsIdentifier || token.Text.Length == 0 || char.IsDigit(token.Text[0]) && token.Kind == PostgreSqlTokenKind.Word
            || System.Text.Encoding.UTF8.GetByteCount(token.Text) > 63 || token.Text.Any(char.IsControl))
            throw new InvalidDataException("Expected a PostgreSQL identifier.");
        return token.Kind == PostgreSqlTokenKind.Identifier ? token.Text : token.Text.ToLowerInvariant();
    }

    public IReadOnlyList<PostgreSqlToken> Group()
    {
        Require("(");
        var start = _position;
        var depth = 1;
        while (!End)
        {
            var token = Take();
            if (token.Is("(")) depth++;
            if (token.Is(")")) depth--;
            if (depth == 0) return tokens.Skip(start).Take(_position - start - 1).ToArray();
        }
        throw new InvalidDataException("A SQL declaration has an unclosed parenthesized expression.");
    }

    public IReadOnlyList<PostgreSqlToken> TakeExpression(params string[] terminators)
    {
        var start = _position;
        var depth = 0;
        while (!End)
        {
            if (depth == 0 && _position > start && terminators.Any(Has)) break;
            var token = Take();
            if (token.Is("(") || token.Is("[")) depth++;
            if (token.Is(")") || token.Is("]")) depth--;
        }
        if (depth != 0 || _position == start) throw new InvalidDataException("A SQL expression is incomplete.");
        return tokens.Skip(start).Take(_position - start).ToArray();
    }
}
