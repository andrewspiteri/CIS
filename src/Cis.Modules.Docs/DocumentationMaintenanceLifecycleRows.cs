using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Cis.Abstractions;

namespace Cis.Modules.Docs;

internal sealed partial class DocumentationMaintenanceService
{
    private static void RenderLifecycleRows(StringBuilder output, string kind, IReadOnlyList<CisReferenceObservation> facts,
        string? previous, Func<IEnumerable<string>, IReadOnlyList<string>> qualify)
    {
        var events = kind == "event-dictionary";
        var headers = events
            ? new[] { "Event ID", "Event name", "Event type", "Producer", "Consumers", "Triggering command", "Payload summary",
                "Ordering / idempotency", "Sensitivity", "Status", "Evidence" }
            : new[] { "Workflow ID", "Workflow", "State", "Meaning", "Allowed transitions", "Triggering commands", "Blocking rules",
                "Terminal", "Visibility / search behavior", "Status" };
        var historical = ReadLifecycleRows(previous, headers[0], headers[1]);
        var emitted = new HashSet<(string Id, string State)>();
        TableHeader(output, qualify(headers));
        foreach (var fact in facts)
        {
            var workflow = Property(fact, "workflow");
            var name = events || workflow.Length == 0 ? fact.DisplayName : workflow;
            var state = Property(fact, "state");
            if (!events && state.Length == 0) state = "unknown";
            var matches = historical.Where(row => row.GetValueOrDefault(headers[1]) == name).ToArray();
            var states = matches.Where(row => events || row.GetValueOrDefault("State") == state).ToArray();
            var provenance = events ? "Evidence" : "Meaning";
            var known = FindLifecycleRow(states, fact.SourcePath, headers[0], provenance);
            var retained = known ?? FindLifecycleRow(matches, fact.SourcePath, headers[0], provenance);
            var id = retained?.GetValueOrDefault(headers[0]) ?? ObservedLifecycleId(events, fact, name);
            if (!emitted.Add((id, state))) continue;

            string Keep(string header, string fallback = "unknown") => known?.GetValueOrDefault(header) is { Length: > 0 } value ? value : fallback;
            string[] values = events
                ? [id, name, Keep("Event type"), Keep("Producer"), Keep("Consumers"), Keep("Triggering command"), Keep("Payload summary"),
                    Keep("Ordering / idempotency"), Keep("Sensitivity"), Keep("Status", "Draft"), fact.SourcePath]
                : [id, name, state, Keep("Meaning", $"Declared state; evidence: {fact.SourcePath}. Transition semantics require review."),
                    Keep("Allowed transitions"), Keep("Triggering commands"), Keep("Blocking rules"), Keep("Terminal"),
                    Keep("Visibility / search behavior"), Keep("Status", "Draft")];
            TableRow(output, qualify(values));
        }
    }

    private static IReadOnlyDictionary<string, string>? FindLifecycleRow(IReadOnlyList<IReadOnlyDictionary<string, string>> rows,
        string source, string idHeader, string provenance)
    {
        var matches = rows.Where(row => row.GetValueOrDefault(provenance)?.Contains(source, StringComparison.Ordinal) == true).ToArray();
        var candidates = matches.Length > 0 ? matches : rows;
        return candidates.Select(row => row[idHeader]).Distinct(StringComparer.Ordinal).Take(2).Count() == 1 ? candidates[0] : null;
    }

    private static string ObservedLifecycleId(bool events, CisReferenceObservation fact, string name)
    {
        var prefix = events ? "EVT-" : "WF-";
        if (fact.Identity.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || !events && fact.Identity.StartsWith("STATE-", StringComparison.OrdinalIgnoreCase))
            return fact.Identity;
        var directory = Path.GetDirectoryName(fact.SourcePath)?.Replace('\\', '/').Split('/').LastOrDefault();
        var stem = LifecycleWordBoundary().Replace(directory + "-" + name, "-").ToUpperInvariant();
        return prefix + LifecycleIdSeparators().Replace(stem, "-").Trim('-');
    }

    private static IReadOnlyList<IReadOnlyDictionary<string, string>> ReadLifecycleRows(string? document, string idHeader, string nameHeader)
    {
        if (document is null) return [];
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
}
