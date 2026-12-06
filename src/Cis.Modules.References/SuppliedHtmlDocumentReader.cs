using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cis.Modules.References;

internal sealed record SuppliedHtmlBlock(string Text, string? ElementId, int HeadingLevel, int Table,
    IReadOnlyList<string> Cells, bool Header);

internal sealed record SuppliedHtmlTable(bool Conceptual, bool UnsupportedLayout, bool HasRows = false);

internal sealed record SuppliedHtmlDocument(string Id, string Title, IReadOnlyList<SuppliedHtmlBlock> Blocks,
    IReadOnlyDictionary<int, SuppliedHtmlTable> Tables, IReadOnlyList<string> Omitted);

internal sealed record SuppliedHtmlWrapper(IReadOnlyList<SuppliedHtmlDocument> Documents, string Digest);

/// <summary>Reads the text structure of a declared HTML wrapper. It performs no rendering or resource loading.</summary>
internal static partial class SuppliedHtmlDocumentReader
{
    private const int MaximumBytes = 4 * 1024 * 1024;
    private const int MaximumBlocks = 10_000;
    private static readonly HashSet<string> ParagraphTags = new(StringComparer.Ordinal)
    {
        "p", "div", "section", "article", "aside", "main", "li", "blockquote", "pre", "dt", "dd", "caption", "figcaption",
    };
    private static readonly HashSet<string> OmittedContainers = new(StringComparer.Ordinal)
    {
        "script", "style", "head", "svg", "math", "iframe", "object", "template", "noscript", "video", "audio",
    };
    private static readonly HashSet<string> OmittedElements = new(StringComparer.Ordinal) { "img", "embed", "input" };

    [GeneratedRegex("""(?<comment><!--[\s\S]*?-->)|<![a-zA-Z][^>]*>|<(?<close>/)?(?<tag>[a-zA-Z][a-zA-Z0-9:-]*)(?<attrs>(?:[^<>"']|"[^"]*"|'[^']*')*)>""",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Tag();

    [GeneratedRegex("""(?:^|\s)(?<key>[^\s<>"'/=]+)(?:\s*=\s*(?:"(?<value>[^"]*)"|'(?<value>[^']*)'|(?<value>[^\s<>"']+)))?""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex AttributeToken();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Whitespace();

    public static SuppliedHtmlWrapper ReadWithDigest(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length is 0 or > MaximumBytes)
            throw new InvalidDataException("A supplied HTML wrapper must be nonempty and at most 4 MiB.");
        var buffer = new byte[stream.Length];
        stream.ReadExactly(buffer);
        if (stream.ReadByte() >= 0)
            throw new InvalidDataException("The supplied HTML wrapper changed while it was read.");
        return new(Read(buffer), "sha256:" + Convert.ToHexString(SHA256.HashData(buffer)).ToLowerInvariant());
    }

    private static IReadOnlyList<SuppliedHtmlDocument> Read(ReadOnlyMemory<byte> buffer)
    {
        try
        {
            if (buffer.Span.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) buffer = buffer[3..];
            using var json = JsonDocument.Parse(buffer, new JsonDocumentOptions { MaxDepth = 8 });
            var root = json.RootElement;
            var records = root.ValueKind == JsonValueKind.Array ? root.EnumerateArray().ToArray() : [root];
            if (records.Length is 0 or > 128)
                throw new InvalidDataException("A supplied HTML wrapper must contain between 1 and 128 document records.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var documents = new List<SuppliedHtmlDocument>(records.Length);
            var totalBlocks = 0;
            foreach (var record in records)
            {
                if (record.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("A supplied HTML wrapper must contain a document record or array of records.");
                if (record.EnumerateObject().GroupBy(property => property.Name, StringComparer.Ordinal).Any(group => group.Count() > 1))
                    throw new InvalidDataException("A supplied HTML wrapper contains duplicate document fields.");
                var id = RequiredString(record, "id");
                var title = Clean(RequiredString(record, "title"));
                var html = RequiredString(record, "html");
                if (id.Length > 256 || id.Any(char.IsControl) || title.Length is 0 or > 1000 || !ids.Add(id))
                    throw new InvalidDataException("A supplied HTML wrapper contains an invalid title or a duplicate or invalid document ID.");
                var parser = new Reader();
                parser.Read(html);
                var projections = parser.Blocks.Count + parser.Tables.Values.Count(table => table.Conceptual && !table.HasRows);
                if (projections == 0)
                    throw new InvalidDataException("A supplied HTML document contains no readable body text, table rows or conceptual table declarations.");
                totalBlocks += projections;
                if (totalBlocks > MaximumBlocks)
                    throw new InvalidDataException("The wrapper exceeds the limit of 10,000 text blocks and table rows.");
                documents.Add(new SuppliedHtmlDocument(id, title, parser.Blocks, parser.Tables,
                    parser.Omitted.Order(StringComparer.Ordinal).ToArray()));
            }
            return documents;
        }
        catch (JsonException)
        {
            throw new InvalidDataException("A supplied HTML wrapper must be UTF-8 JSON with textual id, title and html fields.");
        }
    }

    private static string RequiredString(JsonElement record, string name)
        => record.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
           && value.GetString() is { } text && !string.IsNullOrWhiteSpace(text)
            ? text : throw new InvalidDataException($"A supplied HTML wrapper is missing the required text field '{name}'.");

    private static string Clean(string text)
    {
        var decoded = WebUtility.HtmlDecode(text);
        return Whitespace().Replace(string.Concat(decoded.Select(character => char.IsControl(character) ? ' ' : character)), " ").Trim();
    }

    private sealed class Reader
    {
        private readonly StringBuilder _text = new();
        private readonly List<string> _cells = [];
        private string? _elementId;
        private int _heading;
        private int _table;
        private int _tableCount;
        private bool _inCell;
        private bool _inRow;
        private bool _header;

        public List<SuppliedHtmlBlock> Blocks { get; } = [];
        public Dictionary<int, SuppliedHtmlTable> Tables { get; } = [];
        public HashSet<string> Omitted { get; } = new(StringComparer.Ordinal);

        public void Read(string html)
        {
            var position = 0;
            while (position < html.Length)
            {
                var token = Tag().Match(html, position);
                var text = html.AsSpan(position, token.Success ? token.Index - position : html.Length - position);
                if (text.Contains("<!--", StringComparison.Ordinal))
                    throw new InvalidDataException("A supplied HTML document has an unclosed comment.");
                _text.Append(text);
                if (!token.Success) break;
                position = token.Index + token.Length;
                if (token.Groups["comment"].Success) continue;

                var name = token.Groups["tag"].Value.ToLowerInvariant();
                var closing = token.Groups["close"].Success;
                var attributes = token.Groups["attrs"].Value;
                if (name == "table" && !closing && _table != 0)
                {
                    Omitted.Add("nested table");
                    Tables[_table] = Tables[_table] with { UnsupportedLayout = true };
                    position = SkipContainer(html, position, "table");
                }
                else if (!closing && OmittedContainers.Contains(name))
                {
                    Omitted.Add(name);
                    if (name is "script" or "style" || !attributes.TrimEnd().EndsWith('/'))
                        position = SkipContainer(html, position, name);
                }
                else if (OmittedElements.Contains(name))
                {
                    Omitted.Add(name);
                }
                else
                {
                    ConsumeTag(name, attributes, closing);
                }
            }
            if (_table > 0) FlushRow();
            else FlushText();
        }

        private static int SkipContainer(string html, int position, string name)
        {
            if (name is not ("script" or "style" or "iframe" or "noscript"))
                return SkipMarkupContainer(html, position, name);
            var closing = "</" + name;
            while (position < html.Length)
            {
                var index = html.IndexOf(closing, position, StringComparison.OrdinalIgnoreCase);
                if (index < 0) break;
                position = index + closing.Length;
                if (position == html.Length || html[position] != '>' && !char.IsWhiteSpace(html[position])) continue;
                var end = html.IndexOf('>', position);
                if (end >= 0) return end + 1;
            }
            throw new InvalidDataException("A supplied HTML document has an unclosed omitted element.");
        }

        private static int SkipMarkupContainer(string html, int position, string name)
        {
            var depth = 1;
            while (position < html.Length)
            {
                var match = Tag().Match(html, position);
                if (!match.Success) break;
                position = match.Index + match.Length;
                var tag = match.Groups["tag"].Value.ToLowerInvariant();
                if (match.Groups["close"].Success)
                {
                    if (tag == name && --depth == 0) return position;
                }
                else if (tag is "script" or "style" or "iframe" or "noscript")
                {
                    position = SkipContainer(html, position, tag);
                }
                else if (tag == name && !match.Groups["attrs"].Value.TrimEnd().EndsWith('/'))
                {
                    depth++;
                }
            }
            throw new InvalidDataException("A supplied HTML document has an unclosed omitted element.");
        }

        private void ConsumeTag(string name, string attributes, bool closing)
        {
            var heading = name.Length == 2 && name[0] == 'h' && name[1] is >= '1' and <= '6' ? name[1] - '0' : 0;
            if (name == "table")
            {
                if (closing)
                {
                    if (_table > 0) FlushRow();
                    _table = 0;
                }
                else
                {
                    FlushText();
                    if (_tableCount == MaximumBlocks)
                        throw new InvalidDataException("A supplied HTML document exceeds the limit of 10,000 tables.");
                    _table = ++_tableCount;
                    Tables.Add(_table, new(AttributeValue(attributes, "data-cis-model")?.Trim() == "conceptual", false));
                }
            }
            else if (_table > 0)
            {
                if (name == "tr")
                {
                    FlushRow();
                    _inRow = !closing;
                    _elementId = closing ? null : ElementId(attributes);
                }
                else if (name is "td" or "th")
                {
                    FlushCell();
                    _inCell = !closing;
                    _inRow |= !closing;
                    if (!closing && _cells.Count == 0) _header = name == "th";
                    _header &= name == "th";
                    if (!closing && (AttributeValue(attributes, "rowspan")?.Trim() is not (null or "1")
                        || AttributeValue(attributes, "colspan")?.Trim() is not (null or "1")))
                    {
                        Omitted.Add("table spanning layout");
                        Tables[_table] = Tables[_table] with { UnsupportedLayout = true };
                    }
                }
                else if (name is "br" || ParagraphTags.Contains(name)) _text.Append(' ');
            }
            else if (heading > 0 || ParagraphTags.Contains(name))
            {
                FlushText();
                if (!closing)
                {
                    _heading = heading;
                    _elementId = ElementId(attributes);
                }
            }
            else if (name == "br") _text.Append(' ');
        }

        private void FlushText()
        {
            var text = TakeText();
            if (text.Length > 0)
                Add(new SuppliedHtmlBlock(text, _elementId, _heading, 0, [], false));
            _elementId = null;
            _heading = 0;
        }

        private void FlushCell()
        {
            var text = TakeText();
            if (_inCell)
            {
                if (_cells.Count == 128)
                    throw new InvalidDataException("A supplied HTML table row exceeds the limit of 128 cells.");
                _cells.Add(text);
            }
            _inCell = false;
        }

        private void FlushRow()
        {
            FlushCell();
            if (_inRow && _cells.Count > 0 && _cells.Any(cell => cell.Length > 0))
            {
                Add(new SuppliedHtmlBlock(string.Join(" | ", _cells), _elementId, 0, _table, _cells.ToArray(), _header));
                if (!Tables[_table].HasRows) Tables[_table] = Tables[_table] with { HasRows = true };
            }
            _cells.Clear();
            _elementId = null;
            _inRow = _header = false;
        }

        private string TakeText()
        {
            var text = Clean(_text.ToString());
            _text.Clear();
            return text;
        }

        private void Add(SuppliedHtmlBlock block)
        {
            if (Blocks.Count == MaximumBlocks)
                throw new InvalidDataException("A supplied HTML document exceeds the limit of 10,000 text blocks and table rows.");
            Blocks.Add(block);
        }

        private static string? ElementId(string attributes)
        {
            var value = AttributeValue(attributes, "id");
            return value is { Length: > 0 and <= 256 } && !value.Any(char.IsControl) ? value : null;
        }

        private static string? AttributeValue(string attributes, string requested)
        {
            var match = AttributeToken().Matches(attributes).FirstOrDefault(item =>
                item.Groups["key"].Value.Equals(requested, StringComparison.OrdinalIgnoreCase));
            return match is null ? null : WebUtility.HtmlDecode(match.Groups["value"].Value);
        }
    }
}
