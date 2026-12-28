using System.Text.Json;
using System.Text.RegularExpressions;
using Cis.Abstractions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Cis.Modules.Agent;

public sealed partial class AgentService
{
    private static string[] StoryCandidatePaths(StoryCandidate candidate)
        => StoryGit(candidate.WorkingDirectory, ["diff", "--name-only", "--no-renames", "-z", candidate.Baseline, candidate.Candidate])
            .Split('\0', StringSplitOptions.RemoveEmptyEntries);

    private void ValidateStoryCandidateOutputs(CisStoryTaskWork work, StoryWorkBinding binding, StoryCandidate candidate,
        IReadOnlyList<string> paths)
    {
        foreach (var path in paths) ValidateStoryOutput(path);
        var documentationPrefix = candidate.Repository.DocumentationRoot.TrimEnd('/') + "/";
        var documents = paths.Where(path => path.StartsWith(documentationPrefix, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (documents.Length == 0) return;

        var exactPaths = AuthorizedStoryDocumentPaths(binding, candidate.Repository, documents[0]);
        foreach (var document in documents)
        {
            if (!StoryDocumentPathAuthorized(candidate.Repository, document, work.Task.RequiredOutputs, exactPaths))
                throw new StoryDocumentOutputException(document);
            var before = ReadFrozenStoryDocument(candidate.WorkingDirectory, candidate.Baseline, document);
            var after = ReadFrozenStoryDocument(candidate.WorkingDirectory, candidate.Candidate, document);
            if (!StoryDocumentContentsAuthorized(candidate.Repository, document, before, after))
                throw new StoryDocumentOutputException(document);
        }
    }

    private string[] AuthorizedStoryDocumentPaths(StoryWorkBinding binding, CisWorkspaceRepository repository, string path)
    {
        if (binding is not { ScopedExecution: { } scoped, Identity: { } owner } || repository.Role != "participant" || !repository.IsProductOwned)
            throw ProtectedStoryDocument(path);
        var target = _resolver.Resolve(repository.RepositoryPath).Context;
        if (target is null || target.RepositoryId != repository.Id
            || !Path.GetFullPath(target.RepositoryPath).Equals(Path.GetFullPath(repository.RepositoryPath), CisPathSafety.PlatformComparison))
            throw ProtectedStoryDocument(path);
        var findings = ValidateScopedNativeStory(binding.Authority, target, owner.ChangeId, owner.TaskId, scoped);
        if (findings.Count > 0) throw new InvalidDataException(string.Join("\n", findings));

        var authorization = CisOutcomeAuthority.Read(binding.Authority, owner.ChangeId)
            ?? throw ProtectedStoryDocument(path);
        var task = ReadOutcomeTask(binding.Authority, authorization, owner.TaskId);
        ValidateOutcomeTaskScope(authorization, task);
        var scopeIds = OutcomeTaskScopes(task);
        var authorizedPaths = authorization.Request.Scope.Where(scope => scopeIds.Contains(scope.Id, StringComparer.Ordinal))
            .SelectMany(scope => scope.Paths);
        var workPaths = task.TryGetProperty("workPaths", out var pathsField) && pathsField.ValueKind == JsonValueKind.Array
            ? pathsField.EnumerateArray().Select(path => path.GetString() ?? "").ToArray() : [];
        return authorizedPaths.Intersect(workPaths, StringComparer.FromComparison(CisPathSafety.PlatformComparison)).ToArray();
    }

    internal static bool StoryDocumentPathAuthorized(CisWorkspaceRepository repository, string path,
        IReadOnlyList<string> outputs, IReadOnlyList<string> exactPaths)
    {
        var prefix = repository.DocumentationRoot.TrimEnd('/') + "/references/";
        var comparison = CisPathSafety.PlatformComparison;
        if (!path.StartsWith(prefix, comparison) || !path.EndsWith(".md", comparison)) return false;
        var name = path[prefix.Length..^3];
        var comparer = StringComparer.FromComparison(comparison);
        return name.Length > 0 && name.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.')
            && outputs.Contains(path, comparer) && exactPaths.Contains(path, comparer);
    }

    internal static bool StoryDocumentContentsAuthorized(CisWorkspaceRepository repository, string path, string? before, string? after)
    {
        if (after is null) return false;
        var current = StoryDocumentHeader(after);
        if (current is null) return false;
        if (before is not null && StoryDocumentHeader(before)?.Text != current.Text) return false;

        return current is { Type: "reference", Status: "Draft" }
                && current.StableId?.StartsWith(repository.Id + ":reference:", StringComparison.Ordinal) == true
            || before is not null && current is { Type: "test-suite-profile", Status: "Active" }
                && path.Equals(repository.DocumentationRoot.TrimEnd('/') + "/references/test-suite-profile.md", CisPathSafety.PlatformComparison)
                && StoryAppendedTrxSuites(before, after) is not null;
    }

    private sealed record StoryTestSuiteAddition(string[] Header, IReadOnlyList<string[]> Rows);

    private static StoryTestSuiteAddition? StoryAppendedTestSuiteRows(string before, string after)
    {
        var existing = ProfileLines(before);
        var proposed = ProfileLines(after);
        var added = proposed.Length - existing.Length;
        if (added <= 0) return null;

        var cells = existing.Select(StoryMarkdownCells).ToArray();
        var headerIndex = Array.FindIndex(cells, IsStorySuiteHeader);
        if (headerIndex < 0 || headerIndex + 1 >= cells.Length
            || Array.FindIndex(cells, headerIndex + 1, IsStorySuiteHeader) >= 0) return null;
        var header = cells[headerIndex];
        var separator = cells[headerIndex + 1];
        if (header.Length < 5 || header.Distinct(StringComparer.OrdinalIgnoreCase).Count() != header.Length
            || separator.Length != header.Length || !separator.All(cell =>
                cell.Contains('-') && cell.All(character => character is '-' or ':'))) return null;

        var insertion = headerIndex + 2;
        while (insertion < cells.Length && cells[insertion].Length > 0) insertion++;
        if (!existing.AsSpan(0, insertion).SequenceEqual(proposed.AsSpan(0, insertion))
            || !existing.AsSpan(insertion).SequenceEqual(proposed.AsSpan(insertion + added))) return null;

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in cells.Skip(headerIndex + 2).Where(row => row.Length >= 5))
        {
            if (row.All(cell => cell.All(character => character is '-' or ':' or ' '))) continue;
            if (!ids.Add(row[0])) return null;
        }

        var rows = new List<string[]>(added);
        foreach (var line in proposed.AsSpan(insertion, added))
        {
            var row = StoryMarkdownCells(line);
            if (!line.TrimEnd().EndsWith('|') || row.Length != header.Length || !SafeStoryNativeId(row[0])
                || !ids.Add(row[0])) return null;
            rows.Add(row);
        }
        return new(header, rows);

        static string[] ProfileLines(string content)
        {
            var normalized = content.Replace("\r\n", "\n", StringComparison.Ordinal);
            return (normalized.EndsWith('\n') ? normalized[..^1] : normalized).Split('\n');
        }
    }

    private sealed record StoryDocumentMetadata(string Text, string Type, string Status, string? StableId);

    private static StoryDocumentMetadata? StoryDocumentHeader(string content)
    {
        if (content.IndexOfAny(['\0', '\uFFFD']) >= 0) return null;
        var normalized = content.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (!normalized.StartsWith("---\n", StringComparison.Ordinal)
            || Regex.IsMatch(normalized, @"<!--\s*cis\s*:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
            return null;
        var end = normalized.IndexOf("\n---\n", 4, StringComparison.Ordinal);
        if (end < 0 || end > 16_384) return null;
        var header = normalized[4..end];
        try
        {
            var yaml = new YamlStream();
            yaml.Load(new StringReader(header));
            if (yaml.Documents.Count != 1 || yaml.Documents[0].RootNode is not YamlMappingNode fields
                || fields.Children.Any(field => field.Key is not YamlScalarNode key
                    || key.Value is not ("title" or "type" or "status" or "scope" or "owner" or "review_cadence" or "last_reviewed" or "cis")
                    || key.Value != "cis" && field.Value is not YamlScalarNode))
                return null;
            string? stableId = null;
            if (fields.Children.TryGetValue(new YamlScalarNode("cis"), out var metadata))
            {
                if (metadata is not YamlMappingNode cis || cis.Children.Count != 1
                    || !cis.Children.TryGetValue(new YamlScalarNode("stable_id"), out var id) || id is not YamlScalarNode value)
                    return null;
                stableId = value.Value;
            }
            return new(header, Scalar("type"), Scalar("status"), stableId);

            string Scalar(string key)
                => fields.Children.TryGetValue(new YamlScalarNode(key), out var node) && node is YamlScalarNode scalar ? scalar.Value ?? "" : "";
        }
        catch (YamlException) { return null; }
    }

    private static string? ReadFrozenStoryDocument(string directory, string tree, string path)
    {
        var entry = StoryGit(directory, ["--literal-pathspecs", "ls-tree", tree, "--", path]).TrimEnd('\r', '\n');
        if (entry.Length == 0) return null;
        var fields = entry.Split([' ', '\t'], 4, StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != 4 || fields[0] != "100644" || fields[1] != "blob" || fields[3] != path
            || !long.TryParse(StoryGit(directory, ["cat-file", "-s", fields[2]]).Trim(), out var length) || length > 1_048_576)
            throw ProtectedStoryDocument(path);
        return StoryGit(directory, ["cat-file", "blob", fields[2]]);
    }

    private static InvalidDataException ProtectedStoryDocument(string path)
        => new("Agent changes include a protected path: " + path);

    private sealed class StoryDocumentOutputException(string path) : IOException("Agent changes include a protected path: " + path);
}
