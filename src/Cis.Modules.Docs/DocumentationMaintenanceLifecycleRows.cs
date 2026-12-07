using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Cis.Abstractions;

namespace Cis.Modules.Docs;

internal sealed partial class DocumentationMaintenanceService
{
    private static string? RenderLifecycleRows(StringBuilder output, string kind, IReadOnlyList<CisReferenceObservation> facts,
        string? previous, Func<IEnumerable<string>, IReadOnlyList<string>> qualify)
    {
        var events = kind == "event-dictionary";
        var headers = events
            ? new[] { "Event ID", "Event name", "Event type", "Producer", "Consumers", "Triggering command", "Payload summary",
                "Ordering / idempotency", "Sensitivity", "Status", "Evidence" }
            : new[] { "Workflow ID", "Workflow", "State", "Meaning", "Allowed transitions", "Triggering commands", "Blocking rules",
                "Terminal", "Visibility / search behavior", "Status", "Evidence" };
        var historical = ReadReferenceRows(previous, headers[0], headers[1]);
        var workflowIds = new Dictionary<(string Name, string Source), string>();
        if (!events && MatchWorkflowOwners(facts, historical, workflowIds) is { } conflict) return conflict;
        var reserved = historical.Select(row => row[headers[0]])
            .Concat(facts.Where(fact => HasExplicitLifecycleId(events, fact.Identity)).Select(fact => fact.Identity))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var generated = new Dictionary<(string Source, string Name), string>();
        var emitted = new HashSet<(string Id, string State)>();
        var ambiguousEventNames = events ? facts.Where(fact => !HasExplicitLifecycleId(events, fact.Identity))
            .GroupBy(fact => fact.DisplayName, StringComparer.Ordinal)
            .Where(group => group.Select(fact => fact.SourcePath).Distinct(StringComparer.Ordinal).Skip(1).Any())
            .Select(group => group.Key).ToHashSet(StringComparer.Ordinal) : null;
        TableHeader(output, qualify(headers));
        foreach (var fact in facts.OrderBy(fact => HasExplicitLifecycleId(events, fact.Identity)))
        {
            var explicitId = HasExplicitLifecycleId(events, fact.Identity);
            var workflow = Property(fact, "workflow");
            var name = events || workflow.Length == 0 ? fact.DisplayName : workflow;
            var state = Property(fact, "state");
            if (!events && state.Length == 0) state = "unknown";
            var workflowId = workflowIds.GetValueOrDefault((name, fact.SourcePath));
            var matches = historical.Where(row => explicitId
                ? row[headers[0]].Equals(fact.Identity, StringComparison.OrdinalIgnoreCase)
                : row.GetValueOrDefault(headers[1]) == name
                    && (events || row[headers[0]].Equals(workflowId, StringComparison.OrdinalIgnoreCase))).ToArray();
            var states = matches.Where(row => events || row.GetValueOrDefault("State") == state).ToArray();
            var permitUnlocated = ambiguousEventNames?.Contains(name) != true;
            var known = events ? FindLifecycleRow(states, fact.SourcePath, headers[0], "Evidence", !explicitId, permitUnlocated)
                : states.FirstOrDefault();
            var retained = known ?? (events ? FindLifecycleRow(matches, fact.SourcePath, headers[0], "Evidence", !explicitId, permitUnlocated)
                : matches.FirstOrDefault());
            if (explicitId && retained?.GetValueOrDefault(headers[1]) is { Length: > 0 } retainedName) name = retainedName;
            var id = retained?.GetValueOrDefault(headers[0])
                ?? (explicitId ? fact.Identity : AllocateLifecycleId(events, fact, name, reserved, generated));
            if (!emitted.Add((id.ToUpperInvariant(), state))) continue;

            string Keep(string header, string fallback = "unknown") => known?.GetValueOrDefault(header) is { Length: > 0 } value ? value : fallback;
            string[] values = events
                ? [id, name, Keep("Event type"), Keep("Producer"), Keep("Consumers"), Keep("Triggering command"), Keep("Payload summary"),
                    Keep("Ordering / idempotency"), Keep("Sensitivity"), Keep("Status", "Draft"), fact.SourcePath]
                : [id, name, state, WorkflowMeaning(known),
                    Keep("Allowed transitions"), Keep("Triggering commands"), Keep("Blocking rules"), Keep("Terminal"),
                    Keep("Visibility / search behavior"), Keep("Status", "Draft"), fact.SourcePath];
            TableRow(output, qualify(values));
        }
        foreach (var row in historical.Where(row => IsRetiredStatus(row.GetValueOrDefault("Status"))))
            if (emitted.Add((row[headers[0]].ToUpperInvariant(), events ? "" : row.GetValueOrDefault("State", "unknown"))))
                TableRow(output, qualify(headers.Select(header => row.GetValueOrDefault(header, "unknown"))));
        return null;
    }

    private static string? MatchWorkflowOwners(IReadOnlyList<CisReferenceObservation> facts,
        IReadOnlyList<IReadOnlyDictionary<string, string>> historical, Dictionary<(string Name, string Source), string> ids)
    {
        var ownedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var workflow in facts.Where(fact => !HasExplicitLifecycleId(false, fact.Identity))
                     .GroupBy(fact => Property(fact, "workflow") is { Length: > 0 } name ? name : fact.DisplayName, StringComparer.Ordinal))
        {
            var sourceGroups = workflow.GroupBy(fact => fact.SourcePath, StringComparer.Ordinal).ToArray();
            if (sourceGroups.Any(group => group.Select(fact => fact.Line).Distinct().Skip(1).Any()))
                return $"Workflow '{workflow.Key}' has more than one declaration in a source file.";
            var sources = sourceGroups.Select(group => group.Key).ToArray();
            foreach (var rows in historical.Where(row => row["Workflow"] == workflow.Key)
                         .GroupBy(row => row["Workflow ID"], StringComparer.OrdinalIgnoreCase))
            {
                var locations = rows.SelectMany(WorkflowEvidence).Distinct(StringComparer.Ordinal).ToArray();
                if (locations.Length == 0 && rows.All(row => IsRetiredStatus(row.GetValueOrDefault("Status")))) continue;
                var candidates = locations.Length == 0 ? sources
                    : sources.Where(source => locations.Any(location => MatchesLifecycleSource(location, source))).ToArray();
                if (candidates.Length == 0) continue;
                if (candidates.Length > 1)
                    return $"Workflow '{workflow.Key}' has ambiguous source ownership for '{rows.Key}'.";
                if (!ids.TryAdd((workflow.Key, candidates[0]), rows.Key) || !ownedIds.Add(rows.Key))
                    return $"Workflow '{workflow.Key}' has conflicting source ownership for '{rows.Key}'.";
            }
        }
        return null;
    }

    private const string LegacyWorkflowMeaningStart = "Declared state; evidence: ";
    private const string LegacyWorkflowMeaningEnd = ". Transition semantics require review.";

    private static string WorkflowMeaning(IReadOnlyDictionary<string, string>? row)
        => row?.GetValueOrDefault("Meaning") is { Length: > 0 } meaning && LegacyWorkflowSource(meaning) is null
            ? meaning : "Declared state. Transition semantics require review.";

    private static IEnumerable<string> WorkflowEvidence(IReadOnlyDictionary<string, string> row)
    {
        var evidence = LifecycleEvidenceLocations(row.GetValueOrDefault("Evidence")).Where(HasSourceLocator).ToArray();
        if (evidence.Length > 0) return evidence;
        return LegacyWorkflowSource(row.GetValueOrDefault("Meaning")) is { } source ? [source] : [];
    }

    private static string? LegacyWorkflowSource(string? meaning)
        => meaning?.StartsWith(LegacyWorkflowMeaningStart, StringComparison.Ordinal) == true
            && meaning.EndsWith(LegacyWorkflowMeaningEnd, StringComparison.Ordinal)
            ? meaning[LegacyWorkflowMeaningStart.Length..^LegacyWorkflowMeaningEnd.Length].Replace('\\', '/') : null;

    private static void RenderPackageRows(StringBuilder output, IReadOnlyList<CisReferenceObservation> facts,
        string? previous, Func<IEnumerable<string>, IReadOnlyList<string>> qualify)
    {
        string[] headers = ["Package", "Component", "Purpose", "Version policy", "Dependency class", "Status", "Evidence"];
        static string PackageIdentity(IReadOnlyDictionary<string, string> row) => row["Package"] + "@" + row["Component"];

        var historical = ReadReferenceRows(previous, "Package", "Component")
            .GroupBy(PackageIdentity, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        TableHeader(output, qualify(headers));
        foreach (var group in facts.GroupBy(fact => fact.Identity, StringComparer.OrdinalIgnoreCase))
        {
            var fact = group.First();
            var separator = group.Key.LastIndexOf('@');
            var component = separator > 0 ? group.Key[(separator + 1)..] : "root";
            var known = historical.GetValueOrDefault(fact.DisplayName + "@" + component);
            string Keep(string header, string fallback) => known?.GetValueOrDefault(header) is { Length: > 0 } value ? value : fallback;

            var version = string.Join(", ", group.Select(item => Property(item, "version")).Where(value => value.Length > 0)
                .Distinct(StringComparer.Ordinal));
            var dependencyClass = string.Join(", ", group.Select(item => Property(item, "dependencyClass")).Where(value => value.Length > 0)
                .Distinct(StringComparer.Ordinal));
            var evidence = Keep("Evidence", "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            foreach (var source in group.Select(item => item.SourcePath).Distinct(StringComparer.Ordinal))
                if (!evidence.Any(location => location == source || location.StartsWith(source + ":", StringComparison.Ordinal)))
                    evidence.Add(source);

            var package = Keep("Package", fact.DisplayName);
            var owner = Keep("Component", component);
            if (!emitted.Add(package + "@" + owner)) continue;
            TableRow(output, qualify([package, owner, Keep("Purpose", "Declared package dependency"),
                version.Length > 0 ? version : Keep("Version policy", "See dependency manifest"),
                dependencyClass.Length > 0 ? dependencyClass : Keep("Dependency class", "unknown"),
                PackageLifecycle(known?.GetValueOrDefault("Status")), string.Join("; ", evidence)]));
        }
        var retained = historical.Where(item => !emitted.Contains(item.Key)).Select(item => item.Value).ToArray();
        if (retained.Length == 0) return;
        output.Append("\n### Retained package records\n\n");
        TableHeader(output, qualify(headers.Append("Inventory")));
        foreach (var row in retained)
            TableRow(output, qualify(headers.Select(header => header == "Status" ? PackageLifecycle(row.GetValueOrDefault(header))
                : row.GetValueOrDefault(header, "unknown")).Append("Historical")));
    }

    private static string PackageLifecycle(string? status) => status?.ToLowerInvariant() switch
    {
        "planned" => "Planned",
        "verified" => "Verified",
        "deprecated" => "Deprecated",
        "withdrawn" => "Withdrawn",
        _ => "Draft",
    };

    private static IReadOnlyDictionary<string, string>? FindLifecycleRow(IReadOnlyList<IReadOnlyDictionary<string, string>> rows,
        string source, string idHeader, string provenance, bool requireMatchingSource, bool permitUnlocated)
    {
        var matches = rows.Where(row => requireMatchingSource
            ? LifecycleEvidenceLocations(row.GetValueOrDefault(provenance)).Any(location => MatchesLifecycleSource(location, source))
            : row.GetValueOrDefault(provenance)?.Contains(source, StringComparison.Ordinal) == true).ToArray();
        if (matches.Length == 0 && requireMatchingSource
            && (!permitUnlocated || rows.Any(row => LifecycleEvidenceLocations(row.GetValueOrDefault(provenance)).Any(HasSourceLocator)))) return null;
        var candidates = matches.Length > 0 ? matches : rows;
        return candidates.Select(row => row[idHeader]).Distinct(StringComparer.Ordinal).Take(2).Count() == 1 ? candidates[0] : null;
    }

    private static IEnumerable<string> LifecycleEvidenceLocations(string? evidence)
        => (evidence ?? "").Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(location => location.Trim('`', ' ').Replace('\\', '/'));

    private static bool MatchesLifecycleSource(string location, string source)
        => location == source || location.StartsWith(source + ":", StringComparison.Ordinal)
            || location.StartsWith(source + "#", StringComparison.Ordinal);

    private static bool HasSourceLocator(string location)
        => location.Contains('/') || location.Contains('\\') || LifecycleSourceFile().IsMatch(location);

    private static bool HasExplicitLifecycleId(bool events, string identity)
        => identity.StartsWith(events ? "EVT-" : "WF-", StringComparison.OrdinalIgnoreCase)
            || !events && identity.StartsWith("STATE-", StringComparison.OrdinalIgnoreCase);

    private static string AllocateLifecycleId(bool events, CisReferenceObservation fact, string name, HashSet<string> reserved,
        Dictionary<(string Source, string Name), string> generated)
    {
        var key = (fact.SourcePath, name);
        if (generated.TryGetValue(key, out var existing)) return existing;
        var prefix = events ? "EVT-" : "WF-";
        var directory = Path.GetDirectoryName(fact.SourcePath)?.Replace('\\', '/').Split('/').LastOrDefault();
        var stem = LifecycleWordBoundary().Replace(directory + "-" + name, "-").ToUpperInvariant();
        var id = prefix + LifecycleIdSeparators().Replace(stem, "-").Trim('-');
        if (!reserved.Add(id))
        {
            var qualified = id + "-" + Digest(fact.SourcePath + "\n" + name)[..12].ToUpperInvariant();
            id = qualified;
            for (var index = 2; !reserved.Add(id); index++) id = $"{qualified}-{index}";
        }
        generated.Add(key, id);
        return id;
    }

    private static bool IsRetiredStatus(string? status)
        => status is not null && new[] { "Deprecated", "Withdrawn", "Archived", "Retired" }.Contains(status, StringComparer.OrdinalIgnoreCase);

    private static IReadOnlyList<IReadOnlyDictionary<string, string>> ReadReferenceRows(string? document, string idHeader, string nameHeader)
    {
        if (document is null) return [];
        if (!TryManagedRegion(document, out var start, out var end)) return ReadReferenceTables(document, idHeader, nameHeader);
        return ReadReferenceTables(document.Remove(start, end - start), idHeader, nameHeader)
            .Concat(ReadReferenceTables(document[start..end], idHeader, nameHeader)).ToArray();
    }

    private static IReadOnlyList<IReadOnlyDictionary<string, string>> ReadReferenceTables(string document, string idHeader, string nameHeader)
    {
        var rows = new List<IReadOnlyDictionary<string, string>>();
        var lines = document.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        for (var index = 0; index + 1 < lines.Length; index++)
        {
            if (!lines[index].TrimStart().StartsWith('|') || !lines[index + 1].TrimStart().StartsWith('|')) continue;
            var headers = LifecycleCells(lines[index]);
            if (!headers.Contains(idHeader, StringComparer.Ordinal) || !headers.Contains(nameHeader, StringComparer.Ordinal)
                || headers.Length != headers.Distinct(StringComparer.Ordinal).Count()) continue;
            for (var row = index + 2; row < lines.Length && lines[row].TrimStart().StartsWith('|'); row++)
            {
                var values = LifecycleCells(lines[row]);
                if (values.Length != headers.Length) continue;
                var entry = headers.Zip(values).ToDictionary(cell => cell.First, cell => cell.Second, StringComparer.Ordinal);
                if (!string.IsNullOrWhiteSpace(entry[idHeader]) && entry[idHeader] != "TODO") rows.Add(entry);
            }
        }
        return rows;
    }

    private static string[] LifecycleCells(string line) => LifecycleTableSeparator()
        .Split(line.Trim().Trim('|')).Select(cell => WebUtility.HtmlDecode(cell.Trim().Replace("\\|", "|", StringComparison.Ordinal))).ToArray();

    [GeneratedRegex(@"(?<!\\)\|", RegexOptions.CultureInvariant)]
    private static partial Regex LifecycleTableSeparator();

    [GeneratedRegex(@"(?<=[a-z0-9])(?=[A-Z])", RegexOptions.CultureInvariant)]
    private static partial Regex LifecycleWordBoundary();

    [GeneratedRegex(@"[^A-Z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex LifecycleIdSeparators();

    [GeneratedRegex(@"\.[A-Za-z0-9]{1,12}(?::[0-9]+(?:-[0-9]+)?|#.*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex LifecycleSourceFile();
}
