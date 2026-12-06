using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Cis.Abstractions;
using YamlDotNet.RepresentationModel;

namespace Cis.Modules.Docs;

internal sealed partial class DocumentationMaintenanceService
{
    private const string RegionStart = "<!-- cis:documentation-maintenance:v1 ";
    private const string RegionEnd = "<!-- cis:documentation-maintenance:end -->";
    private const string AdoptRegion = "<!-- cis:documentation-maintenance:adopt -->";

    private static bool HasManagedRegion(string? content) =>
        content?.Contains(RegionStart, StringComparison.Ordinal) == true
        || content?.Contains(RegionEnd, StringComparison.Ordinal) == true;

    private static string InspectFamilyOutput(Plan plan, CisRepositoryContext context, CisReferenceFamilyAssessment family,
        string path, string? before, bool selected, bool required, List<DocumentationCatalogEntry> entries)
    {
        var title = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(family.Kind.Replace('-', ' '));
        var body = RenderFacts(context.RepositoryId, family);
        string after;
        if (before is null)
        {
            var id = $"{context.RepositoryId}:reference:{family.Kind}";
            entries.Add(new(id, path, "reference", "draft", "derived"));
            after = NewDocument(title, id, "reference") + Marked(body) + "\n";
        }
        else if (HasManagedRegion(before))
        {
            if (!TryManagedRegion(before, out var start, out var end))
            {
                Add(plan, context.RepositoryId, "CIS-DOC-MAINT-007", path, "The committed managed block was edited or is malformed.",
                    "Reconcile the edit and restore the managed block before applying changes.", required);
                return "review-required";
            }
            after = before[..start] + MatchNewline(before, Marked(body)) + before[end..];
        }
        else if (AdoptionMarker().Matches(before) is { Count: 1 } markers)
        {
            var marker = markers[0];
            after = before[..marker.Index] + MatchNewline(before, Marked(body)) + before[(marker.Index + marker.Length)..];
        }
        else if (IsUneditedStarter(context, path, before))
        {
            var markdown = before.Replace("\r\n", "\n", StringComparison.Ordinal);
            var statement = markdown.IndexOf("\n## ", StringComparison.Ordinal);
            var firstTable = markdown.IndexOf("\n|", StringComparison.Ordinal);
            var regionBegin = statement >= 0 && (firstTable < 0 || statement < firstTable) ? statement : firstTable;
            if (regionBegin < 0) regionBegin = markdown.Length;
            after = MatchNewline(before, markdown[..regionBegin].TrimEnd() + "\n\n" + Marked(body) + "\n");
        }
        else
        {
            Add(plan, context.RepositoryId, "CIS-DOC-MAINT-006", path, "The reference contains content without declared generated ownership.",
                "Review observed facts and adopt a managed section while preserving authored material and lifecycle.", required);
            return "review-required";
        }

        if (after == before) return "current";
        Add(plan, context.RepositoryId, before is null ? "CIS-DOC-MAINT-004" : "CIS-DOC-MAINT-005", path,
            before is null ? "The observed reference is missing." : "The managed reference has a newer observed basis.",
            "Preview and apply the documentation maintenance plan.", required);
        if (selected) plan.Writes.Add(new(context, path, before, after));
        return "stale";
    }

    private static string RenderFacts(string repoId, CisReferenceFamilyAssessment family, bool includeRepository = false)
    {
        var heading = family.Kind == "conceptual-model" ? "Supplied conceptual relationships" : "Observed implementation";
        var result = new StringBuilder($"\n\n## {heading}\n\n");
        result.Append("Repository `").Append(Cell(repoId)).Append("`. Semantic basis `").Append(family.SemanticDigest).Append("`.\n\n");
        var facts = family.Facts.OrderBy(item => item.Identity, StringComparer.Ordinal)
            .ThenBy(item => item.SourcePath, StringComparer.Ordinal).ToArray();
        if (facts.Length == 0)
            result.Append("No observed facts remain in the selected source scope.\n\n");

        if (family.Kind == "erd" && facts.All(fact => Property(fact, "factKind") != "foreign-key"))
            result.Append("No physical foreign keys were found in the selected source scope.\n\n");

        var physical = facts.Where(CisSchemaReferenceRows.IsPhysical).ToArray();
        var schemaHeaders = physical.Length > 0 ? CisSchemaReferenceRows.Headers(family.Kind) : [];
        IReadOnlyList<string> Qualified(IEnumerable<string> cells)
            => includeRepository ? cells.Append(repoId).ToArray() : cells.ToArray();
        if (schemaHeaders.Count > 0)
        {
            TableHeader(result, includeRepository ? schemaHeaders.Append("Repository").ToArray() : schemaHeaders);
            foreach (var fact in physical)
            {
                var cells = CisSchemaReferenceRows.Render(fact with { Line = null });
                TableRow(result, Qualified(cells));
            }
        }
        else if (family.Kind == "conceptual-model")
        {
            result.Append("These relationships describe supplied design evidence. Their lifecycle is Draft.\n\n");
            string[] headers = ["Concept", "Relationship", "Target", "Declared cardinality", "Source assessment", "Status", "Evidence"];
            TableHeader(result, includeRepository ? headers.Append("Repository").ToArray() : headers);
            foreach (var fact in facts)
                TableRow(result, Qualified([Property(fact, "entity"), Property(fact, "relationship"), Property(fact, "target"),
                    Property(fact, "cardinality"), Property(fact, "assessment"), "Draft",
                    $"{fact.SourcePath} {Property(fact, "recordId")} {Property(fact, "sourceAnchor")}"]));
        }
        else if (family.Kind == "package-catalogue")
        {
            string[] headers = ["Package", "Component", "Version declaration", "Dependency class", "Status", "Evidence"];
            TableHeader(result, includeRepository ? headers.Append("Repository").ToArray() : headers);
            foreach (var group in facts.GroupBy(fact => fact.Identity, StringComparer.Ordinal))
            {
                var fact = group.First();
                var separator = group.Key.LastIndexOf('@');
                var component = separator > 0 ? group.Key[(separator + 1)..] : "root";
                var versions = group.Select(item => Property(item, "version")).Where(item => item.Length > 0).Distinct(StringComparer.Ordinal);
                var dependencyTypes = group.Select(item => Property(item, "dependencyClass")).Distinct(StringComparer.Ordinal);
                var version = string.Join(", ", versions);
                TableRow(result, Qualified([fact.DisplayName, component,
                    version.Length > 0 ? version : "See dependency manifest",
                    string.Join(", ", dependencyTypes), "Draft", fact.SourcePath]));
            }
        }
        else
        {
            TableHeader(result, includeRepository ? ["ID", "Name", "Status", "Evidence", "Repository"] : ["ID", "Name", "Status", "Evidence"]);
            foreach (var group in facts.GroupBy(fact => fact.Identity, StringComparer.Ordinal))
                TableRow(result, Qualified([group.Key, group.First().DisplayName, "Draft", group.First().SourcePath]));
        }

        if (family.Kind == "erd") AppendPhysicalDiagram(result, facts);
        return result.Append('\n').ToString();
    }

    private static void AppendPhysicalDiagram(StringBuilder result, IReadOnlyList<CisReferenceObservation> facts)
    {
        var entities = facts.Where(fact => Property(fact, "factKind") == "table").ToArray();
        if (entities.Length == 0) return;
        var ids = entities.Select((fact, index) => (Key: Property(fact, "tableIdentity"), Id: $"table{index + 1}"))
            .DistinctBy(item => item.Key, StringComparer.Ordinal).ToDictionary(item => item.Key, item => item.Id, StringComparer.Ordinal);
        result.Append("\n### Physical schema diagram\n\n```mermaid\nflowchart LR\n");
        foreach (var (key, id) in ids)
            result.Append("    ").Append(id).Append("[\"").Append(DiagramLabel(key)).Append("\"]\n");
        foreach (var fact in facts.Where(item => Property(item, "factKind") == "foreign-key"))
        {
            if (ids.TryGetValue(Property(fact, "tableIdentity"), out var source)
                && ids.TryGetValue(Property(fact, "referencedTableIdentity"), out var target))
                result.Append("    ").Append(source).Append(" --> ").Append(target).Append('\n');
        }
        result.Append("```\n");
    }

    private static string DiagramLabel(string label)
        => new(label.Select(character => char.IsLetterOrDigit(character) || character is '.' or '_' or '-'
            ? character : ' ').ToArray());

    private static string Property(CisReferenceObservation fact, string key) => fact.Properties?.GetValueOrDefault(key) ?? "";

    private static void TableHeader(StringBuilder result, IReadOnlyList<string> columns)
    {
        TableRow(result, columns);
        TableRow(result, columns.Select(_ => "---"));
    }

    private static void TableRow(StringBuilder result, IEnumerable<string> values)
        => result.Append("| ").AppendJoin(" | ", values.Select(Cell)).Append(" |\n");

    private static string Cell(string value) => value.Replace("\r", " ", StringComparison.Ordinal)
        .Replace("\n", " ", StringComparison.Ordinal).Replace("|", "&#124;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);

    private static string Marked(string body) => $"{RegionStart}sha256={Digest(body)} -->{body}{RegionEnd}";
    private static string MatchNewline(string before, string content) => before.Contains("\r\n", StringComparison.Ordinal)
        ? content.Replace("\n", "\r\n", StringComparison.Ordinal) : content;

    private static bool TryManagedRegion(string content, out int start, out int end)
    {
        start = content.IndexOf(RegionStart, StringComparison.Ordinal);
        end = content.IndexOf(RegionEnd, StringComparison.Ordinal);
        if (start < 0 || end < start || content.IndexOf(RegionStart, start + RegionStart.Length, StringComparison.Ordinal) >= 0
            || content.IndexOf(RegionEnd, end + RegionEnd.Length, StringComparison.Ordinal) >= 0) return false;
        var digestStart = start + RegionStart.Length;
        var bodyStart = content.IndexOf(" -->", digestStart, StringComparison.Ordinal);
        if (bodyStart < digestStart || bodyStart >= end) return false;
        var hash = content[digestStart..bodyStart];
        var actual = Digest(content[(bodyStart + 4)..end].Replace("\r\n", "\n", StringComparison.Ordinal));
        end += RegionEnd.Length;
        return hash == "sha256=" + actual;
    }

    private static bool IsUneditedStarter(CisRepositoryContext context, string path, string before)
    {
        if (!string.Equals(Metadata(before, "status"), "Draft", StringComparison.OrdinalIgnoreCase)) return false;
        var manifest = Read(context, ".cis/starter-manifest.yml");
        if (manifest is null) return false;
        try
        {
            using var reader = new StringReader(manifest);
            var yaml = new YamlStream();
            yaml.Load(reader);
            if (yaml.Documents.Count != 1 || yaml.Documents[0].RootNode is not YamlMappingNode root
                || !root.Children.TryGetValue(new YamlScalarNode("managed_artifacts"), out var managed)
                || managed is not YamlSequenceNode rows) return false;
            static string? Value(YamlMappingNode row, string name) =>
                row.Children.TryGetValue(new YamlScalarNode(name), out var value) ? (value as YamlScalarNode)?.Value : null;
            return rows.Children.OfType<YamlMappingNode>().Any(row => Value(row, "path") == path
                && Value(row, "ownership") is null or "managed"
                && (Value(row, "applied_hash") == "sha256:" + Digest(before)
                    || Value(row, "applied_hash") == "sha256:" + Digest(before.Replace("\r\n", "\n", StringComparison.Ordinal))));
        }
        catch (YamlDotNet.Core.YamlException) { return false; }
    }

    private static string NewDocument(string title, string id, string type) =>
        $"---\ntitle: {Quote(title)}\ntype: {type}\nstatus: Draft\nowner: Repository maintainers\ncis:\n  stable_id: {Quote(id)}\n---\n\n# {title}\n\n";

    private static string Quote(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static void RegisterDiscoveredDocuments(Plan plan, CisRepositoryContext context, DocumentationCatalog catalog,
        HashSet<string>? scopedPaths, List<DocumentationCatalogEntry> newEntries)
    {
        foreach (var absolute in CisPathSafety.EnumerateFiles(context.DocumentationPath, "*.md").Order(StringComparer.Ordinal))
        {
            var path = Relative(context, absolute);
            if (scopedPaths is not null && !scopedPaths.Contains(path)
                || catalog.Documents.Any(entry => entry.Path.Equals(path, StringComparison.OrdinalIgnoreCase))
                || newEntries.Any(entry => entry.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) continue;
            var document = Read(context, path)!;
            var id = Metadata(document, "stable_id", nested: true);
            var type = Metadata(document, "type");
            var status = Metadata(document, "status");
            plan.Basis.Add($"uncataloged:{context.RepositoryId}:{path}:{Digest(document)}");
            if (string.IsNullOrEmpty(id) || !StableId().IsMatch(id) || string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(status))
                continue;
            if (catalog.Documents.Concat(newEntries).Any(entry => entry.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))
            {
                Add(plan, context.RepositoryId, "CIS-DOC-MAINT-007", path, "This document's stable ID is already cataloged.",
                    "Reconcile its move or duplicate identity before applying a catalog update.");
                continue;
            }
            var authority = type == "navigation" ? "routing" : status.Equals("draft", StringComparison.OrdinalIgnoreCase) ? "proposal" : "canonical";
            newEntries.Add(new(id, path, type, status.ToLowerInvariant(), authority));
        }
    }

    private static void PlanCatalog(Plan plan, CisRepositoryContext context, DocumentationCatalog catalog,
        IReadOnlyList<DocumentationCatalogEntry> entries)
    {
        var path = Relative(context, context.CatalogPath);
        var priorWrite = plan.Writes.FindIndex(item => item.Context == context && item.Path == path);
        var before = priorWrite >= 0 ? plan.Writes[priorWrite].Before : Read(context, path);
        if (before is null) return;
        plan.Basis.Add($"catalog:{context.RepositoryId}:{Digest(before)}");
        if (entries.Count == 0 || catalog.SchemaVersion != 1) return;
        var existing = priorWrite >= 0 ? plan.Writes[priorWrite].After : before;
        var normalized = EmptyCatalog().Replace(existing.Replace("\r\n", "\n", StringComparison.Ordinal), "documents:");
        if (!normalized.Contains("\ndocuments:\n", StringComparison.Ordinal) && !normalized.EndsWith("\ndocuments:", StringComparison.Ordinal)) return;
        var after = new StringBuilder();
        foreach (var entry in entries.OrderBy(item => item.Path, StringComparer.Ordinal))
        {
            var collision = catalog.Documents.FirstOrDefault(prior =>
                prior.Id.Equals(entry.Id, StringComparison.OrdinalIgnoreCase)
                || prior.Path.Equals(entry.Path, StringComparison.OrdinalIgnoreCase));
            if (collision is not null)
            {
                if (collision.Id != entry.Id || collision.Path != entry.Path)
                    Add(plan, context.RepositoryId, "CIS-DOC-MAINT-007", entry.Path,
                        "The proposed artifact would collide with an existing catalog identity or path.",
                        "Reconcile the existing entry and verify its stable ID before applying.");
                continue;
            }
            after.Append("  - id: ").Append(Quote(entry.Id)).Append('\n');
            after.Append("    path: ").Append(Quote(entry.Path)).Append('\n');
            after.Append("    type: ").Append(Quote(entry.Type)).Append('\n');
            after.Append("    status: ").Append(Quote(entry.Status)).Append('\n');
            after.Append("    authority: ").Append(Quote(entry.Authority)).Append('\n');
        }
        if (after.Length == 0) return;
        var lines = normalized.Split('\n').ToList();
        var start = lines.IndexOf("documents:");
        if (start < 0) return;
        var end = lines.FindIndex(start + 1, line => line.Length > 0 && !char.IsWhiteSpace(line[0])
            && line[0] != '#' && !line.StartsWith("- ", StringComparison.Ordinal));
        if (end < 0) end = lines.Count;
        if (end == lines.Count && lines[^1].Length == 0) end--;
        var neighbors = lines.Skip(start + 1).Take(end - start - 1);
        var indentless = neighbors.Any(line => line.StartsWith("- ", StringComparison.Ordinal));
        if (indentless)
        {
            // Sequence entries must use the same indentation as the existing catalog.
            after = new StringBuilder(string.Join('\n', after.ToString().TrimEnd('\n').Split('\n').Select(line => line[2..])) + "\n");
        }
        lines.Insert(end, after.ToString().TrimEnd('\n'));
        var result = string.Join('\n', lines);
        var write = new Write(context, path, before, MatchNewline(before, result.EndsWith('\n') ? result : result + "\n"));
        if (priorWrite >= 0) plan.Writes[priorWrite] = write;
        else plan.Writes.Add(write);
    }

    private static void PlanReferenceNavigation(Plan plan, CisRepositoryContext context, DocumentationCatalog catalog,
        List<DocumentationCatalogEntry> entries)
    {
        var root = context.DocumentationRoot.TrimEnd('/') + "/references/";
        var path = root + "README.md";
        var current = plan.Writes.FindIndex(item => item.Context == context && item.Path == path);
        var before = current < 0 ? Read(context, path) : plan.Writes[current].Before;
        var planned = current < 0 ? before : plan.Writes[current].After;
        var documents = catalog.Documents.Concat(entries)
            .Concat(plan.Writes.Where(item => item.Context == context && HasManagedRegion(item.After)
                && item.Path.StartsWith(root, StringComparison.Ordinal) && item.Path != path)
                .Select(item => new DocumentationCatalogEntry("", item.Path, "reference", "draft", "derived")))
            .Where(item => item.Type.Contains("reference", StringComparison.OrdinalIgnoreCase)
                && item.Path.StartsWith(root, StringComparison.Ordinal)
                && (HasManagedRegion(Read(context, item.Path)) || plan.Writes.Any(write => write.Context == context
                    && write.Path == item.Path && HasManagedRegion(write.After))))
            .Select(item => item.Path[root.Length..]).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (documents.Length == 0 && !HasManagedRegion(planned)) return;
        var body = new StringBuilder("\n\n## Observed references\n\n");
        foreach (var document in documents)
        {
            var title = Path.GetFileNameWithoutExtension(document).Replace('-', ' ');
            body.Append("- [").Append(Cell(title)).Append("](<").Append(document).Append(">)\n");
        }
        body.Append('\n');

        string after;
        if (planned is null)
        {
            var id = $"{context.RepositoryId}:docs:references";
            entries.Add(new(id, path, "navigation", "draft", "routing"));
            after = NewDocument("References", id, "navigation") + Marked(body.ToString()) + "\n";
        }
        else if (!HasManagedRegion(planned))
            after = planned.TrimEnd() + MatchNewline(planned, "\n\n" + Marked(body.ToString()) + "\n");
        else if (TryManagedRegion(planned, out var start, out var end))
            after = planned[..start] + MatchNewline(planned, Marked(body.ToString())) + planned[end..];
        else
        {
            Add(plan, context.RepositoryId, "CIS-DOC-MAINT-007", path, "The generated navigation region was edited.",
                "Reconcile the edit so source-backed references can be listed safely.");
            return;
        }

        if (after == planned) return;
        Add(plan, context.RepositoryId, "CIS-DOC-MAINT-008", path, "Reference navigation needs to reflect the observed documents.",
            "Apply the proposed managed navigation update.");
        var write = new Write(context, path, before, after);
        if (current < 0) plan.Writes.Add(write);
        else plan.Writes[current] = write;
    }

    [GeneratedRegex(@"^[a-z0-9][a-z0-9:._-]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StableId();

    [GeneratedRegex(@"(?m)^documents:\s*\[\][ \t]*$", RegexOptions.CultureInvariant)]
    private static partial Regex EmptyCatalog();

    [GeneratedRegex("(?m)^" + AdoptRegion + "(?=\r?$)", RegexOptions.CultureInvariant)]
    private static partial Regex AdoptionMarker();
}
