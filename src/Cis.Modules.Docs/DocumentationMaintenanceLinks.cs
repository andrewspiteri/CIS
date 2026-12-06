using System.Text.RegularExpressions;
using Cis.Abstractions;

namespace Cis.Modules.Docs;

internal sealed partial class DocumentationMaintenanceService
{
    private static void CheckLinks(Plan plan, CisRepositoryContext context, DocumentationCatalog catalog, HashSet<string>? scopedPaths)
    {
        // Inspect every cataloged document for incoming links. In a scoped check, validate only edited
        // documents and links that point at affected targets. External URLs do not require a fetch.
        foreach (var item in catalog.Documents)
        {
            var document = Read(context, item.Path);
            if (document is null) continue;
            var absoluteDocument = SafePath(context, item.Path);
            var documentSelected = scopedPaths is null || IsLinkPathSelected(item.Path, scopedPaths);
            var checkedDocument = documentSelected;
            foreach (var target in LocalLinkCandidates(document).Distinct(StringComparer.Ordinal))
            {
                if (target.StartsWith("//", StringComparison.Ordinal) || ExternalScheme().IsMatch(target)) continue;
                var hash = target.IndexOf('#', StringComparison.Ordinal);
                var path = target.Split('?', '#')[0];
                var absolute = ResolveLinkPath(context, absoluteDocument, path);
                var insideRepository = absolute is not null && CisPathSafety.IsUnderRoot(context.RepositoryPath, absolute, allowRoot: true);
                if (!documentSelected && (!insideRepository
                    || !IsLinkPathSelected(Relative(context, absolute!), scopedPaths!))) continue;

                checkedDocument = true;
                if (!insideRepository || CisPathSafety.ContainsReparsePoint(context.RepositoryPath, absolute!)
                    || (!File.Exists(absolute) && !Directory.Exists(absolute)))
                {
                    Add(plan, context.RepositoryId, "CIS-DOC-MAINT-008", item.Path,
                        $"Local link or asset does not resolve: {target}", "Correct the link or restore its target.");
                }
                else if (hash >= 0 && target.Length > hash + 1
                    && string.Equals(Path.GetExtension(absolute), ".md", StringComparison.OrdinalIgnoreCase)
                    && !HasHeading(absolute == absoluteDocument ? document : File.ReadAllText(absolute!),
                        Uri.UnescapeDataString(target[(hash + 1)..])))
                {
                    Add(plan, context.RepositoryId, "CIS-DOC-MAINT-008", item.Path,
                        $"Local heading does not resolve: {target}", "Update the link to the current Markdown heading.");
                }
            }

            if (checkedDocument)
                plan.Basis.Add($"links:{context.RepositoryId}:{item.Path}:{Digest(document)}");
        }
    }

    private static bool IsLinkPathSelected(string path, HashSet<string> scopedPaths)
        => scopedPaths.Contains(path) || scopedPaths.Any(scope => scope == "." ||
            path.StartsWith(scope.TrimEnd('/') + "/", StringComparison.Ordinal) ||
            scope.StartsWith(path.TrimEnd('/') + "/", StringComparison.Ordinal));

    private static string? ResolveLinkPath(CisRepositoryContext context, string document, string path)
    {
        if (path.Length == 0) return document;
        try
        {
            var decoded = Uri.UnescapeDataString(path).Replace('/', Path.DirectorySeparatorChar);
            return path.StartsWith('/')
                ? Path.GetFullPath(Path.Combine(context.RepositoryPath, decoded.TrimStart(Path.DirectorySeparatorChar)))
                : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(document)!, decoded));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static bool LinksToSource(CisRepositoryContext context, string documentPath, string document, HashSet<string> sourcePaths)
    {
        var absoluteDocument = SafePath(context, documentPath);
        return LocalLinkCandidates(document).Any(target => !target.StartsWith("//", StringComparison.Ordinal)
            && !ExternalScheme().IsMatch(target)
            && ResolveLinkPath(context, absoluteDocument, target.Split('?', '#')[0]) is { } targetPath
            && CisPathSafety.IsUnderRoot(context.RepositoryPath, targetPath)
            && sourcePaths.Contains(Relative(context, targetPath)));
    }

    private static IEnumerable<string> LocalLinkCandidates(string document)
    {
        var prose = InlineCode().Replace(MarkdownProse(document), "");
        foreach (Match match in MarkdownLink().Matches(prose))
            yield return DecodeMarkdownDestination(match.Groups["target"].Value);

        var definitions = MarkdownLinkDefinition().Matches(prose).Cast<Match>()
            .GroupBy(match => match.Groups["label"].Value.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => DecodeMarkdownDestination(group.First().Groups["target"].Value),
                StringComparer.OrdinalIgnoreCase);
        foreach (Match match in MarkdownReference().Matches(MarkdownLinkDefinition().Replace(prose, "")))
        {
            var label = match.Groups["label"].Value.Trim();
            if (label.Length == 0) label = match.Groups["text"].Value.Trim();
            if (definitions.TryGetValue(label, out var target)) yield return target;
        }
    }

    private static string DecodeMarkdownDestination(string target)
    {
        var destination = target.StartsWith('<') && target.EndsWith('>') ? target[1..^1] : target;
        return MarkdownPunctuationEscape().Replace(destination, "$1");
    }

    private static string MarkdownProse(string document)
        => HtmlComment().Replace(FencedCode().Replace(FrontMatter().Replace(document, ""), ""), "");

    private static bool HasHeading(string document, string fragment)
    {
        var prose = MarkdownProse(document);
        foreach (Match anchor in AnchorIds().Matches(InlineCode().Replace(prose, "")))
            if (System.Net.WebUtility.HtmlDecode(anchor.Groups["id"].Value) == fragment) return true;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match heading in Headings().Matches(prose))
        {
            var headingText = heading.Groups["text"].Value.Trim().TrimEnd('#').TrimEnd();
            var text = System.Net.WebUtility.HtmlDecode(MarkdownLink().Replace(headingText,
                match => match.Groups["text"].Value)).ToLowerInvariant();
            var slug = string.Concat(text.Select(character => char.IsWhiteSpace(character) ? '-' : character)
                .Where(character => char.IsLetterOrDigit(character) || character is '-' or '_'));
            var candidate = slug;
            for (var index = 1; !seen.Add(candidate); index++) candidate = $"{slug}-{index}";
            if (candidate == fragment) return true;
        }
        return false;
    }

    [GeneratedRegex(@"(?ms)^ {0,3}(?<fence>`{3,}|~{3,})[^\n]*\n.*?(?:^ {0,3}\k<fence>[`~]*[ \t]*(?:\r?\n|$)|\z)", RegexOptions.CultureInvariant)]
    private static partial Regex FencedCode();

    [GeneratedRegex(@"<!--[\s\S]*?-->", RegexOptions.CultureInvariant)]
    private static partial Regex HtmlComment();

    [GeneratedRegex(@"(?<!`)(?<delimiter>`+)(?!`)[^\r\n]*?(?<!`)\k<delimiter>(?!`)", RegexOptions.CultureInvariant)]
    private static partial Regex InlineCode();

    [GeneratedRegex("""
        (?<!\\)!?\[(?<text>(?:\\.|\[[^\]\r\n]*\]|[^\[\]\\\r\n])*)\]\(\s*(?<target><[^>\r\n]+>|(?:\\.|\([^()\s]*\)|[^()\\\s])+)(?:\s+(?:"[^"\r\n]*"|'[^'\r\n]*'|\([^()\r\n]*\)))?\s*\)
        """, RegexOptions.CultureInvariant)]
    private static partial Regex MarkdownLink();

    [GeneratedRegex(@"(?m)^ {0,3}\[(?<label>[^\]\r\n]+)\]:[ \t]*(?<target><[^>\r\n]+>|[^\s]+)", RegexOptions.CultureInvariant)]
    private static partial Regex MarkdownLinkDefinition();

    [GeneratedRegex(@"(?<!\\)!?\[(?<text>[^\]\r\n]+)\](?:\[(?<label>[^\]\r\n]*)\])?(?![:(\[])", RegexOptions.CultureInvariant)]
    private static partial Regex MarkdownReference();

    [GeneratedRegex(@"^[a-zA-Z][a-zA-Z0-9+.-]*:", RegexOptions.CultureInvariant)]
    private static partial Regex ExternalScheme();

    [GeneratedRegex(@"\\([\x21-\x2f\x3a-\x40\x5b-\x60\x7b-\x7e])", RegexOptions.CultureInvariant)]
    private static partial Regex MarkdownPunctuationEscape();

    [GeneratedRegex("""
        <[a-z][^<>\r\n]*?\s(?:id|name)\s*=\s*(?:"(?<id>[^"\r\n]+)"|'(?<id>[^'\r\n]+)'|(?<id>[^\s'"<>]+))[^<>\r\n]*>
        """, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex AnchorIds();

    [GeneratedRegex(@"(?m)^ {0,3}(?:#{1,6}[ \t]+(?<text>[^\r\n]+)|(?<text>[^ \r\n][^\r\n]*)\r?\n {0,3}(?:=+|-+)[ \t]*\r?$)", RegexOptions.CultureInvariant)]
    private static partial Regex Headings();
}
