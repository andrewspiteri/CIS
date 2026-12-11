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
    // Leave room for qualified labels within Mermaid's diagram text limit as well as its edge limit.
    private const int MaximumDiagramRelationships = 125;
    private const int MaximumDiagramTables = 250;

    private static bool HasManagedRegion(string? content) =>
        content?.Contains(RegionStart, StringComparison.Ordinal) == true
        || content?.Contains(RegionEnd, StringComparison.Ordinal) == true;

    private static string InspectFamilyOutput(Plan plan, CisRepositoryContext context, CisReferenceFamilyAssessment family,
        string path, string? before, bool selected, bool required, List<DocumentationCatalogEntry> entries)
    {
        var title = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(family.Kind.Replace('-', ' '));
        var body = RenderFacts(context.RepositoryId, family, out var workflowConflict, previous: before);
        if (workflowConflict is not null)
        {
            AddWorkflowOwnershipConflict(plan, context.RepositoryId, path, workflowConflict, required);
            return "review-required";
        }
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
            plan.VerifiedManagedOutputs.Add((context.RepositoryId, path));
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

    private static void AddWorkflowOwnershipConflict(Plan plan, string repositoryId, string path, string conflict, bool required)
        => Add(plan, repositoryId, "CIS-DOC-MAINT-007", path, conflict,
            "Identify the owner of the retained workflow ID with an exact source path in its Evidence column.", required);

    private static string RenderFacts(string repoId, CisReferenceFamilyAssessment family, out string? workflowConflict, bool includeRepository = false,
        string? previous = null)
    {
        workflowConflict = null;
        var heading = family.Kind == "conceptual-model" ? "Supplied conceptual relationships" : "Observed implementation";
        var result = new StringBuilder($"\n\n## {heading}\n\n");
        result.Append("Repository `").Append(Cell(repoId)).Append("`. Semantic basis `").Append(family.SemanticDigest).Append("`.\n\n");
        var facts = family.Facts.OrderBy(item => item.Identity, StringComparer.Ordinal)
            .ThenBy(item => item.SourcePath, StringComparer.Ordinal).ToArray();
        if (facts.Length == 0)
            result.Append("No observed facts remain in the selected source scope.\n\n");

        var physical = facts.Where(CisSchemaReferenceRows.IsPhysical).ToArray();
        if (family.Kind == "erd" && physical.Length == 0)
            result.Append("No physical foreign keys were found in the selected source scope.\n\n");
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
            foreach (var group in facts.GroupBy(fact => fact.Identity, StringComparer.Ordinal))
            {
                var fact = group.First();
                TableRow(result, Qualified([Property(fact, "entity"), Property(fact, "relationship"), Property(fact, "target"),
                    string.Join("; ", group.Select(item => Property(item, "cardinality")).Where(value => value.Length > 0)
                        .Distinct(StringComparer.Ordinal)),
                    Property(fact, "assessment"), "Draft",
                    string.Join("; ", group.Select(item => $"{item.SourcePath} {Property(item, "recordId")} {Property(item, "sourceAnchor")}")
                        .Distinct(StringComparer.Ordinal))]));
            }
        }
        else if (family.Kind is "event-dictionary" or "workflow-state-dictionary")
        {
            workflowConflict = RenderLifecycleRows(result, family.Kind, facts, previous, Qualified);
        }
        else if (family.Kind == "package-catalogue")
        {
            RenderPackageRows(result, facts, previous, Qualified);
        }
        else
        {
            TableHeader(result, includeRepository ? ["ID", "Name", "Status", "Evidence", "Repository"] : ["ID", "Name", "Status", "Evidence"]);
            foreach (var group in facts.GroupBy(fact => fact.Identity, StringComparer.Ordinal))
                TableRow(result, Qualified([group.Key, group.First().DisplayName, "Draft", group.First().SourcePath]));
        }

        if (family.Kind == "erd") AppendPhysicalDiagrams(result, physical);
        return result.Append('\n').ToString();
    }

    private static void AppendPhysicalDiagrams(StringBuilder result, IReadOnlyList<CisReferenceObservation> facts)
    {
        foreach (var target in facts.GroupBy(fact => Property(fact, "target"), StringComparer.Ordinal))
        {
            var tables = target.Where(fact => Property(fact, "factKind") == "table").ToArray();
            if (tables.Length == 0) continue;

            var labels = tables.DistinctBy(fact => Property(fact, "tableIdentity"), StringComparer.Ordinal)
                .ToDictionary(fact => Property(fact, "tableIdentity"),
                    fact => DiagramLabel(Property(fact, "schema") + "." + Property(fact, "table")), StringComparer.Ordinal);
            var foreignKeys = target.Where(fact => Property(fact, "factKind") == "foreign-key")
                .Select(fact => new SchemaDiagramLink(Property(fact, "tableIdentity"), Property(fact, "referencedTableIdentity"), false))
                .Where(link => labels.ContainsKey(link.From) && labels.ContainsKey(link.To)).Distinct().ToArray();
            var partitions = tables.Select(fact => new SchemaDiagramLink(Property(fact, "tableIdentity"), Property(fact, "partitionParentIdentity"), true))
                .Where(link => labels.ContainsKey(link.To)).Distinct().ToArray();
            var links = partitions.Concat(foreignKeys).ToArray();
            result.Append("\n### Physical schema diagram for selected target `").Append(Cell(target.Key)).Append("`\n\n");
            if (foreignKeys.Length == 0)
                result.Append("No physical foreign keys were found in this schema target.\n\n");
            if (partitions.Length > 0)
                result.Append("Dashed arrows connect partitions to their parent tables.\n\n");

            if (links.Length <= MaximumDiagramRelationships && labels.Count <= MaximumDiagramTables)
            {
                AppendDiagram(result, labels, labels.Keys, links);
                continue;
            }

            var displayed = new HashSet<string>(StringComparer.Ordinal);
            var page = 0;
            foreach (var relationships in links.Chunk(MaximumDiagramRelationships))
            {
                var endpoints = relationships.SelectMany(link => new[] { link.From, link.To }).Distinct(StringComparer.Ordinal).ToArray();
                displayed.UnionWith(endpoints);
                result.Append("\n#### Relationships ").Append(++page).Append("\n\n");
                AppendDiagram(result, labels, endpoints, relationships);
            }
            page = 0;
            foreach (var isolated in labels.Keys.Where(table => !displayed.Contains(table)).Chunk(MaximumDiagramTables))
            {
                result.Append("\n#### Tables without relationships ").Append(++page).Append("\n\n");
                AppendDiagram(result, labels, isolated, []);
            }
        }
    }

    private static void AppendDiagram(StringBuilder result, IReadOnlyDictionary<string, string> labels,
        IEnumerable<string> tables, IReadOnlyList<SchemaDiagramLink> links)
    {
        var ids = tables.Select((key, index) => (Key: key, Id: $"table{index + 1}"))
            .ToDictionary(item => item.Key, item => item.Id, StringComparer.Ordinal);
        result.Append("```mermaid\nflowchart LR\n");
        foreach (var (key, id) in ids)
            result.Append("    ").Append(id).Append("[\"").Append(labels[key]).Append("\"]\n");
        foreach (var link in links)
            result.Append("    ").Append(ids[link.From]).Append(link.IsPartition ? " -.-> " : " --> ").Append(ids[link.To]).Append('\n');
        result.Append("```\n");
    }

    private readonly record struct SchemaDiagramLink(string From, string To, bool IsPartition);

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

    private static string Cell(string value) => value.Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("\r", " ", StringComparison.Ordinal)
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

    private void PlanCatalog(Plan plan, CisRepositoryContext context, DocumentationCatalog catalog,
        IReadOnlyList<DocumentationCatalogEntry> entries)
    {
        var path = Relative(context, context.CatalogPath);
        var priorWrite = plan.Writes.FindIndex(item => item.Context == context && item.Path == path);
        var before = priorWrite >= 0 ? plan.Writes[priorWrite].Before : Read(context, path);
        if (before is null) return;
        plan.Basis.Add($"catalog:{context.RepositoryId}:{Digest(before)}");
        if (entries.Count == 0) return;
        var existing = priorWrite >= 0 ? plan.Writes[priorWrite].After : before;
        var parsed = priorWrite >= 0 ? catalogs.ReadContent(existing).Catalog : catalog;
        var lines = existing.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
        var start = lines.FindIndex(line => CatalogDocumentsKey().IsMatch(line));
        if (parsed is not { SchemaVersion: 1 } || start < 0)
        {
            Add(plan, context.RepositoryId, "CIS-DOC-MAINT-007", path,
                "The proposed documents cannot be registered in the current catalog.",
                "Use a top-level documents block sequence or an empty list in the version-1 catalog.");
            return;
        }
        var key = CatalogDocumentsKey().Match(lines[start]);
        if (key.Groups["empty"].Success)
        {
            var comment = key.Groups["trailing"].Value.Trim();
            lines[start] = comment.Length == 0 ? "documents:" : "documents: " + comment;
        }
        var end = CatalogDocumentEnd(lines, start);
        var entryLine = lines.Skip(start + 1).Take(end - start - 1)
            .FirstOrDefault(line => line.TrimStart(' ').StartsWith("- ", StringComparison.Ordinal));
        var entryIndent = entryLine is null ? "  " : entryLine[..entryLine.IndexOf('-')];
        var known = parsed.Documents.ToList();
        var after = new StringBuilder();
        foreach (var entry in entries)
        {
            var collisions = known.Where(prior =>
                prior.Id.Equals(entry.Id, StringComparison.OrdinalIgnoreCase)
                || prior.Path.Equals(entry.Path, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (collisions.Length > 0)
            {
                if (collisions.Length != 1 || collisions[0].Id != entry.Id || collisions[0].Path != entry.Path)
                    Add(plan, context.RepositoryId, "CIS-DOC-MAINT-007", entry.Path,
                        "The proposed artifact would collide with an existing catalog identity or path.",
                        "Reconcile the existing entry and verify its stable ID before applying.");
                continue;
            }
            known.Add(entry);
            after.Append(CatalogRegistration(entry, entryIndent));
        }
        if (after.Length == 0) return;
        lines.Insert(end, after.ToString().TrimEnd('\n'));
        var result = string.Join('\n', lines);
        if (catalogs.ReadContent(result).Catalog is not { SchemaVersion: 1 } updated || !known.SequenceEqual(updated.Documents))
        {
            Add(plan, context.RepositoryId, "CIS-DOC-MAINT-007", path,
                "Registering the proposed documents would invalidate the version-1 catalog.",
                "Repair the catalog structure before publishing the artifacts.");
            return;
        }
        var write = new Write(context, path, before, MatchNewline(before, result.EndsWith('\n') ? result : result + "\n"));
        if (priorWrite >= 0) plan.Writes[priorWrite] = write;
        else plan.Writes.Add(write);
    }

    private static int CatalogDocumentEnd(List<string> lines, int start)
    {
        var end = lines.FindIndex(start + 1, line => line.Length > 0 && !char.IsWhiteSpace(line[0])
            && line[0] != '#' && !line.StartsWith("- ", StringComparison.Ordinal));
        return end >= 0 ? end : lines[^1].Length == 0 ? lines.Count - 1 : lines.Count;
    }

    private static string CatalogRegistration(DocumentationCatalogEntry entry, string indent) =>
        $"{indent}- id: {Quote(entry.Id)}\n{indent}  path: {Quote(entry.Path)}\n" +
        $"{indent}  type: {Quote(entry.Type)}\n{indent}  status: {Quote(entry.Status)}\n{indent}  authority: {Quote(entry.Authority)}\n";

    private void InspectPlannedCatalog(Plan plan)
    {
        var createdDocuments = plan.Writes.Where(item => item.Before is null
            && string.Equals(Path.GetExtension(item.Path), ".md", StringComparison.OrdinalIgnoreCase));
        foreach (var group in createdDocuments.GroupBy(item => item.Context))
        {
            var context = group.Key;
            var catalogPath = Relative(context, context.CatalogPath);
            var write = plan.Writes.Find(item => item.Context == context && item.Path == catalogPath);
            var catalog = (write is null ? catalogs.Read(context.CatalogPath) : catalogs.ReadContent(write.After)).Catalog;
            foreach (var document in group)
            {
                var id = Metadata(document.After, "stable_id", nested: true);
                var matches = catalog?.Documents.Where(entry => entry.Path.Equals(document.Path, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (id is not null && matches is [{ } match] && match.Id == id && match.Path == document.Path) continue;
                Add(plan, context.RepositoryId, "CIS-DOC-MAINT-007", document.Path,
                    "The proposed document has no matching catalog entry.",
                    "Repair the catalog plan before publishing the document.");
            }
        }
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

        if (before is not null && TryManagedRegion(before, out _, out _))
            plan.VerifiedManagedOutputs.Add((context.RepositoryId, path));
        if (after == planned) return;
        Add(plan, context.RepositoryId, "CIS-DOC-MAINT-008", path, "Reference navigation needs to reflect the observed documents.",
            "Apply the proposed managed navigation update.");
        var write = new Write(context, path, before, after);
        if (current < 0) plan.Writes.Add(write);
        else plan.Writes[current] = write;
    }

    [GeneratedRegex(@"^[a-z0-9][a-z0-9:._-]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StableId();

    [GeneratedRegex(@"^documents:[ \t]*(?<empty>\[\])?(?<trailing>[ \t]*(?:#.*)?)$", RegexOptions.CultureInvariant)]
    private static partial Regex CatalogDocumentsKey();

    [GeneratedRegex("(?m)^" + AdoptRegion + "(?=\r?$)", RegexOptions.CultureInvariant)]
    private static partial Regex AdoptionMarker();
}
