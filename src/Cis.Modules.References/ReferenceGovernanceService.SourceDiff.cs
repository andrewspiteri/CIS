using System.Security.Cryptography;
using System.Text;
using Cis.Abstractions;
using Microsoft.CodeAnalysis.CSharp;

namespace Cis.Modules.References;

public sealed partial class ReferenceGovernanceService
{
    private sealed record SourceComparison(IReadOnlyList<ICisReferenceProvider> Providers, HashSet<string> ChangedPaths,
        Dictionary<string, ProviderFacts> Prior, Dictionary<string, ProviderFacts> Current, bool SourcesAvailable,
        SourceSnapshot PriorFiles, SourceSnapshot CurrentFiles);

    public IReadOnlySet<string>? ChangedFamilies(string repositoryPath, string baseRevision)
    {
        var resolution = _resolver.Resolve(repositoryPath);
        if (!resolution.IsSuccess || resolution.Context is not { } context) return null;
        var revision = Git(context.RepositoryPath, "rev-parse", "--verify", "--end-of-options", $"{baseRevision}^{{commit}}");
        if (revision.ExitCode != 0) return null;
        var comparison = CompareSources(new(context.RepositoryPath, context.DocumentationPath, context.RepositoryId), revision.Output, []);
        if (!comparison.SourcesAvailable) return null;
        return comparison.Providers.Where(provider =>
        {
            var previous = comparison.Prior[provider.Kind];
            var current = comparison.Current[provider.Kind];
            if (previous.Applicability != current.Applicability || previous.Coverage != current.Coverage
                || SemanticDigest(previous.Observations) != SemanticDigest(current.Observations)) return true;
            if (!IsSchemaFamily(provider.Kind) && provider is not DeclaredApiReferenceProvider
                && current.Coverage is not ("failed" or "unavailable")) return false;
            return previous.Sources.Concat(current.Sources).Distinct(StringComparer.Ordinal)
                .Where(comparison.ChangedPaths.Contains)
                .Any(path => provider is not DataReferenceProvider || !UnchangedRecordDeclarations(path, previous, current, comparison));
        }).Select(provider => provider.Kind).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    // The data dictionary combines C# records with physical schema evidence.
    // A method edit in a record-bearing file need not change either. Always
    // recheck SQL, ORM and export inputs, even when their observed names match.
    private static bool UnchangedRecordDeclarations(string path, ProviderFacts previous, ProviderFacts current, SourceComparison comparison)
    {
        if (!path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
            || previous.SchemaInputs is null || current.SchemaInputs is null
            || previous.SchemaInputs.Contains(path, StringComparer.Ordinal) || current.SchemaInputs.Contains(path, StringComparer.Ordinal)
            || current.Coverage is "failed" or "unavailable") return false;
        var before = comparison.PriorFiles.Files.FirstOrDefault(source => source.RelativePath == path);
        var after = comparison.CurrentFiles.Files.FirstOrDefault(source => source.RelativePath == path);
        if (before is null || after is null) return false;
        var priorTree = CSharpSyntaxTree.ParseText(before.Content);
        var currentTree = CSharpSyntaxTree.ParseText(after.Content);
        return !priorTree.GetRoot().ContainsDiagnostics && !currentTree.GetRoot().ContainsDiagnostics
            && priorTree.IsEquivalentTo(currentTree, topLevel: true);
    }

    private SourceComparison CompareSources(CisReferenceDiscoveryContext context, string revision, List<ReferenceDiagnostic> diagnostics)
    {
        var providers = SelectedProviders();
        var (changed, previous, current) = CompareSourceScope(context, providers, revision);
        diagnostics.AddRange(previous.Findings.Concat(current.Findings));
        return new(providers, changed, DiscoverProviders(providers, context, previous, diagnostics),
            DiscoverProviders(providers, context, current, diagnostics), previous.Findings.Count == 0 && current.Findings.Count == 0,
            previous, current);
    }

    private (HashSet<string> Changed, SourceSnapshot Prior, SourceSnapshot Current) CompareSourceScope(
        CisReferenceDiscoveryContext context, IReadOnlyList<ICisReferenceProvider> providers, string revision)
    {
        var includeSchema = _schema is not null;
        var current = ReadSources(context, providers, includeSchema);
        var changed = GitRaw(context.RepositoryPath, "diff", "--name-only", "-z", "--no-renames", revision, "--");
        var untracked = GitRaw(context.RepositoryPath, "ls-files", "-z", "--others", "--exclude-standard");
        var tree = GitRaw(context.RepositoryPath, "ls-tree", "-r", "-z", revision);
        var paths = SplitGitPaths(changed.Output).Concat(SplitGitPaths(untracked.Output)).ToHashSet(StringComparer.Ordinal);
        if (changed.ExitCode != 0 || untracked.ExitCode != 0 || tree.ExitCode != 0)
            return (paths, new([], [SourceUnavailable(".", "Git could not enumerate the requested source basis.")]), current);

        var snapshot = current.Files.ToDictionary(file => file.RelativePath, StringComparer.Ordinal);
        var previous = new List<CisReferenceSourceFile>();
        var findings = new List<ReferenceDiagnostic>();
        var documentationPath = Relative(context.RepositoryPath, context.DocumentationPath).TrimEnd('/') + "/";
        long length = 0;
        var regularTreeFiles = new List<(string Path, string BlobId)>();
        foreach (var record in SplitGitPaths(tree.Output))
        {
            var tab = record.IndexOf('\t');
            if (tab < 0 || !record.StartsWith("100", StringComparison.Ordinal)) continue;
            var space = record.LastIndexOf(' ', tab - 1);
            if (space >= 0) regularTreeFiles.Add((record[(tab + 1)..], record[(space + 1)..tab]));
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (path, blobId) in regularTreeFiles)
        {
            if (!SourceSelected(path, providers, includeSchema) || path.StartsWith(documentationPath, StringComparison.OrdinalIgnoreCase)
                || !IncludedTreePath(path)) continue;
            if (!ReadSource(path, blobId)) return (paths, new(previous, findings), current);
        }

        if (includeSchema)
        {
            var declared = PostgreSqlSchemaDiscovery.DeclaredBasisPaths(previous);
            foreach (var (path, blobId) in regularTreeFiles.Where(file => declared.Contains(file.Path)))
                if (!ReadSource(path, blobId)) break;
        }
        return (paths, new(previous, findings), current);

        bool ReadSource(string path, string blobId)
        {
            if (!seen.Add(path)) return true;
            // The diff's path list cannot prove that the earlier working-tree read captured this blob.
            var content = snapshot.TryGetValue(path, out var source) ? VerifiedGitBlob(source.Content, blobId) : null;
            if (content is null)
            {
                var blob = GitRaw(context.RepositoryPath, "cat-file", "blob", blobId);
                if (blob.ExitCode != 0)
                {
                    findings.Add(SourceUnavailable(path, blob.ExitCode == TruncatedGitOutput
                        ? "Selected Git source exceeds the assessment limit." : "Selected Git source could not be read."));
                    return true;
                }
                content = blob.Output;
            }
            if (content.Length > MaximumSourceFileBytes)
            {
                findings.Add(SourceUnavailable(path, "Selected Git source exceeds the assessment limit."));
                return true;
            }
            if (length + content.Length > MaximumSourceScopeBytes)
            {
                findings.Add(SourceUnavailable(path, "Selected Git source scope exceeds the assessment size limit."));
                return false;
            }
            length += content.Length;
            previous.Add(new(path, content));
            return true;
        }
    }

    private static string? VerifiedGitBlob(string content, string blobId)
    {
        var algorithm = blobId.Length switch
        {
            40 => HashAlgorithmName.SHA1,
            64 => HashAlgorithmName.SHA256,
            _ => default,
        };
        if (algorithm == default) return null;
        using var hash = IncrementalHash.CreateHash(algorithm);
        if (Matches(content)) return content;
        // A checkout with CRLF conversion can still prove the exact stored UTF-8 bytes.
        var normalized = content.Replace("\r\n", "\n", StringComparison.Ordinal);
        return normalized != content && Matches(normalized) ? normalized : null;

        bool Matches(string candidate)
        {
            var bytes = Encoding.UTF8.GetBytes(candidate);
            hash.AppendData(Encoding.ASCII.GetBytes(FormattableString.Invariant($"blob {bytes.Length}\0")));
            hash.AppendData(bytes);
            return blobId.Equals(Convert.ToHexString(hash.GetHashAndReset()), StringComparison.OrdinalIgnoreCase);
        }
    }

    private static bool IncludedTreePath(string path)
        => path is SchemaBindingPath or RepositoryBindingPath
           || !path.StartsWith(".github/copilot-runtime/", StringComparison.OrdinalIgnoreCase)
           && !path.Split('/').SkipLast(1).Any(segment => ExcludedSegments.Contains(segment, StringComparer.OrdinalIgnoreCase));

    private static string[] SplitGitPaths(string output)
        => output.Split('\0', StringSplitOptions.RemoveEmptyEntries);

    private static bool CompareSourceFacts(string kind, ProviderFacts previous, ProviderFacts current,
        List<ReferenceDiffItem> changes)
    {
        if (SemanticDigest(previous.Observations) == SemanticDigest(current.Observations)) return false;
        var before = previous.Observations.GroupBy(item => item.Identity, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
        var after = current.Observations.GroupBy(item => item.Identity, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
        foreach (var identity in before.Keys.Concat(after.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var old = before.GetValueOrDefault(identity, []);
            var latest = after.GetValueOrDefault(identity, []);
            if (SemanticDigest(old) == SemanticDigest(latest)) continue;
            var change = old.Length == 0 ? "source-added" : latest.Length == 0 ? "source-removed" : "source-changed";
            changes.Add(new(kind, change, identity, "Discovered source fact changed.",
                (latest.Length == 0 ? old : latest).Select(item => Location(item.SourcePath, item.Line))
                .Distinct(StringComparer.Ordinal).ToArray()));
        }
        return true;
    }
}
