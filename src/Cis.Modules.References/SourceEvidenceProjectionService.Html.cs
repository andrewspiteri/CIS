using System.Net;
using System.Text;
using System.Text.Json;

namespace Cis.Modules.References;

public sealed partial class SourceEvidenceProjectionService
{
    private static Projection RenderSuppliedHtml(IReadOnlyList<SuppliedHtmlDocument> documents, SourceEvidenceEntry entry)
    {
        var output = Header(entry);
        var anchors = new List<SourceEvidenceAnchor>();
        var limitations = new List<string>();
        var conceptual = new ConceptualProjection();
        var used = new HashSet<string>(StringComparer.Ordinal);
        var declarations = new Dictionary<(string Entity, string Relation, string Target), (string Cardinality, string Anchor)>();
        foreach (var document in documents)
        {
            var prefix = "document-" + ShaText(document.Id)["sha256:".Length..][..12];
            var part = "records/" + document.Id;
            var section = prefix;
            AddAnchor(output, anchors, prefix, part, document.Id, section, document.Title);
            output.AppendLine("## " + SafeSourceText(document.Title)).AppendLine();
            if (document.Omitted.Count > 0)
                limitations.Add("Text projection omitted these content types: " + string.Join(", ", document.Omitted) + ".");

            var ordinal = 0;
            var blocks = document.Blocks;
            for (var index = 0; index < blocks.Count; index++)
            {
                var block = blocks[index];
                var locator = block.ElementId is null ? $"block-{++ordinal:0000}" : "id-" + Slug(block.ElementId);
                var anchor = Unique(prefix + "--" + locator, used);
                if (block.Table != 0)
                {
                    var end = index + 1;
                    while (end < blocks.Count && blocks[end].Table == block.Table) end++;
                    RenderSuppliedTable(output, anchors, used, declarations, limitations, conceptual,
                        document.Tables[block.Table], blocks.Skip(index).Take(end - index).ToArray(), part, section, prefix, anchor);
                    index = end - 1;
                    continue;
                }
                if (block.HeadingLevel > 0) section = anchor;
                AddAnchor(output, anchors, anchor, part, block.ElementId, section, block.Text);
                if (block.HeadingLevel > 0) output.Append('#', Math.Min(6, block.HeadingLevel + 2)).Append(' ');
                output.AppendLine(SafeSourceText(block.Text)).AppendLine();
            }
            foreach (var (number, table) in document.Tables)
            {
                if (!table.Conceptual || table.HasRows) continue;
                var anchor = Unique($"{prefix}--table-{number:0000}", used);
                AddAnchor(output, anchors, anchor, part, null, prefix, string.Empty);
                conceptual.HasDeclarations = true;
                AddConceptualIssue(limitations, conceptual, anchor, "The conceptual table has no readable rows.");
            }
        }
        if (limitations.Count > 0)
        {
            output.AppendLine("## Projection limits").AppendLine();
            foreach (var limitation in limitations.Distinct(StringComparer.Ordinal)) output.AppendLine("- " + SafeSourceText(limitation));
        }
        return new Projection(output.ToString(), anchors, limitations.Distinct(StringComparer.Ordinal).ToArray(), conceptual);
    }

    private static void RenderSuppliedTable(StringBuilder output, List<SourceEvidenceAnchor> anchors, HashSet<string> used,
        Dictionary<(string Entity, string Relation, string Target), (string Cardinality, string Anchor)> declarations,
        List<string> limitations, ConceptualProjection conceptualModel, SuppliedHtmlTable table,
        IReadOnlyList<SuppliedHtmlBlock> rows, string part, string section, string documentAnchor, string tableAnchor)
    {
        var width = rows.Max(row => row.Cells.Count);
        var header = rows[0].Header ? rows[0].Cells : Enumerable.Range(1, width).Select(number => $"Column {number}").ToArray();
        var entityIndex = FindColumn(header, "Entity", "Concept");
        var relationIndex = FindColumn(header, "Relationship");
        var targetIndex = FindColumn(header, "Target");
        var cardinalityIndex = FindColumn(header, "Cardinality");
        var additionalHeader = rows.Skip(1).Any(row => row.Header);
        var supportedColumns = rows[0].Header && !additionalHeader && rows.Count > 1
            && entityIndex >= 0 && relationIndex >= 0 && targetIndex >= 0;
        if (table.Conceptual)
        {
            conceptualModel.HasDeclarations = true;
            if (table.UnsupportedLayout)
                AddConceptualIssue(limitations, conceptualModel, tableAnchor, "The conceptual table has an unsupported layout.");
            else if (rows[0].Header && additionalHeader)
                AddConceptualIssue(limitations, conceptualModel, tableAnchor, "The conceptual table has more than one header row.");
            else if (!supportedColumns)
                AddConceptualIssue(limitations, conceptualModel, tableAnchor, "The conceptual table has no supported entity, relationship and target rows.");
            output.AppendLine("> Draft conceptual source evidence. Review the source and its precedence before adoption.").AppendLine();
        }
        output.AppendLine($"<a id=\"{tableAnchor}\"></a>");
        string? headerAnchor = null;
        if (rows[0].Header)
        {
            if (rows[0].ElementId is { } headerId)
                headerAnchor = ExplicitRowAnchor(documentAnchor, headerId, used, limitations);
            RecordAnchor(anchors, headerAnchor ?? tableAnchor, part, rows[0].ElementId, section, rows[0].Text);
        }
        WriteRow(output, header, width, rowAnchor: headerAnchor);
        WriteRow(output, [], width, fill: "---");
        for (var index = rows[0].Header ? 1 : 0; index < rows.Count; index++)
        {
            var row = rows[index];
            var anchor = row.ElementId is { } rowId
                ? ExplicitRowAnchor(documentAnchor, rowId, used, limitations)
                : Unique($"{tableAnchor}--row-{index + 1:0000}", used);
            RecordAnchor(anchors, anchor, part, row.ElementId, section, row.Text);
            WriteRow(output, row.Cells, width, rowAnchor: anchor);
            if (!table.Conceptual || table.UnsupportedLayout || !supportedColumns) continue;

            var entity = row.Cells.ElementAtOrDefault(entityIndex);
            var relation = row.Cells.ElementAtOrDefault(relationIndex);
            var target = row.Cells.ElementAtOrDefault(targetIndex);
            if (string.IsNullOrWhiteSpace(entity) || string.IsNullOrWhiteSpace(relation) || string.IsNullOrWhiteSpace(target))
            {
                AddConceptualIssue(limitations, conceptualModel, anchor, "The conceptual row lacks an entity, relationship or target.");
                continue;
            }
            var cardinality = cardinalityIndex < 0 ? null : row.Cells.ElementAtOrDefault(cardinalityIndex);
            conceptualModel.Claims.Add(new(entity, relation, target, cardinality, part["records/".Length..], row.ElementId, anchor));
            if (string.IsNullOrWhiteSpace(cardinality)) continue;
            var key = (entity, relation, target);
            if (!declarations.TryAdd(key, (cardinality, anchor)) && declarations[key].Cardinality != cardinality)
                limitations.Add($"Conceptual rows {declarations[key].Anchor} and {anchor} disagree on cardinality and require precedence review.");
        }
        output.AppendLine();
    }

    private static string ExplicitRowAnchor(string documentAnchor, string elementId, HashSet<string> used, List<string> limitations)
    {
        var digest = ShaText(elementId)["sha256:".Length..][..12];
        var requested = $"{documentAnchor}--row-id-{Slug(elementId)}-{digest}";
        var anchor = Unique(requested, used);
        if (anchor != requested)
            limitations.Add($"Duplicate explicit row ID '{elementId}' in document '{documentAnchor}'. Source locator `{anchor}`.");
        return anchor;
    }

    private static void AddConceptualIssue(List<string> limitations, ConceptualProjection model, string anchor, string reason)
    {
        model.Issues.Add((anchor, reason));
        limitations.Add($"{reason} Source locator `{anchor}`.");
    }

    private static int FindColumn(IReadOnlyList<string> header, params string[] names)
    {
        for (var index = 0; index < header.Count; index++)
            if (names.Contains(header[index], StringComparer.OrdinalIgnoreCase)) return index;
        return -1;
    }

    private static void WriteRow(StringBuilder output, IReadOnlyList<string> cells, int width, string fill = "", string? rowAnchor = null)
    {
        output.Append('|');
        for (var index = 0; index < width; index++)
        {
            output.Append(' ');
            if (index == 0 && rowAnchor is not null) output.Append($"<a id=\"{rowAnchor}\"></a>");
            output.Append(index < cells.Count ? SafeSourceText(cells[index]) : fill).Append(" |");
        }
        output.AppendLine();
    }

    private static void AddAnchor(StringBuilder output, List<SourceEvidenceAnchor> anchors, string anchor,
        string part, string? elementId, string section, string text)
    {
        output.AppendLine($"<a id=\"{anchor}\"></a>");
        RecordAnchor(anchors, anchor, part, elementId, section, text);
    }

    private static void RecordAnchor(List<SourceEvidenceAnchor> anchors, string anchor, string part, string? elementId,
        string section, string text)
        => anchors.Add(new SourceEvidenceAnchor(anchor, part, elementId, anchors.Count + 1, section, ShaText(text), text));

    private static IReadOnlyList<string> ReadProjectionLimitations(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > 8 * 1024 * 1024) return ["Projection limitations exceed the read limit. Rebuild the local source projection."];
            using var manifest = JsonDocument.Parse(stream);
            if (manifest.RootElement.ValueKind != JsonValueKind.Object
                || !manifest.RootElement.TryGetProperty("projectionLimitations", out var limitations)
                || limitations.ValueKind != JsonValueKind.Array) return [];
            return limitations.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString()!).ToArray();
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return ["Projection limitations are unavailable. Rebuild the local source projection."];
        }
    }

    private static string SafeSourceText(string value)
    {
        const string markdownPunctuation = "\\`*_{}[]#!|~:+-.";
        var result = new StringBuilder();
        foreach (var character in WebUtility.HtmlEncode(value))
        {
            if (markdownPunctuation.Contains(character)) result.Append('\\');
            result.Append(character);
        }
        return result.ToString();
    }
}
