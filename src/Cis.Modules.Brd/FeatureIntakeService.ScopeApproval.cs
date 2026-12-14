using System.Text.Json;
using Cis.Abstractions;

namespace Cis.Modules.Brd;

public sealed partial class FeatureIntakeService
{
    private static readonly string[] ScopeApprovalSchemas =
    [
        "brd_schema", "technical_intent_schema", "backlog_schema", "feature_spec_schema", "solution_design_schema",
        "ui_direction_schema", "diagram_schema", "dictionary_index_schema", "preview_schema"
    ];

    private sealed record ScopeNativeApproval(string Kind, bool Current);

    private static string? ScopeEvidenceStatus(string content) => CisFrontMatter.Read(content, "status")?.Trim('"', '\'');

    private static ScopeNativeApproval? ReadScopeNativeApproval(string content, Func<bool> solutionDesignApproval)
    {
        var schemas = ScopeApprovalSchemas.Where(key => CisFrontMatter.Read(content, key, nested: true) is not null).ToArray();
        if (schemas.Length == 0 && CisFrontMatter.Read(content, "approved_content_hash", nested: true) is null
            && CisFrontMatter.Read(content, "approved_bundle_hash", nested: true) is null)
            return null;
        if (schemas.Length != 1) return new("unknown", false);

        var kind = schemas[0];
        var current = HasScopeApprovalMetadata(content) && (kind switch
        {
            "brd_schema" => BrdService.HasCurrentApproval(content),
            "technical_intent_schema" => ScopeApprovalField(content, "approved_content_hash") is { } digest
                && (digest == CisDocumentApprovalDigest.TechnicalIntent(content) || digest == CisDocumentApprovalDigest.LegacySemantic(content)),
            "backlog_schema" => ScopeApprovalField(content, "approved_content_hash") is { } digest
                && BrdBacklogService.ApprovalDigestMatches(content, digest),
            "feature_spec_schema" => ScopeApprovalField(content, "approved_content_hash") == BrdBacklogService.ContentDigest(content),
            "solution_design_schema" => solutionDesignApproval(),
            "ui_direction_schema" => ScopeApprovalField(content, "approved_content_hash") == CisDocumentApprovalDigest.UiDirection(content),
            "diagram_schema" or "dictionary_index_schema" or "preview_schema"
                => ScopeApprovalField(content, "approved_content_hash") == CisDocumentApprovalDigest.DefinitionArtifact(content),
            _ => false
        });
        return new(kind, current);
    }

    private static string? ScopeApprovalField(string content, string key)
    {
        var value = CisFrontMatter.Read(content, key, nested: true)?.Trim('"', '\'').Trim();
        return string.IsNullOrEmpty(value) || value.Equals("null", StringComparison.OrdinalIgnoreCase) ? null : value;
    }

    private static bool HasScopeApprovalMetadata(string content)
        => ScopeApprovalField(content, "stable_id") is not null && ScopeApprovalField(content, "approved_by") is not null
            && ScopeApprovalField(content, "approved_at") is not null && ScopeApprovalField(content, "approval_reason") is not null;

    private static bool ScopeSolutionDesignApproval(WizardState state, CisFeatureScopeObligation obligation, string path,
        Dictionary<string, string?> contents)
    {
        var repository = state.Workspace.Repositories.Single(item => item.Id == (obligation.EvidenceRepositoryId ?? obligation.OwnerRepositoryId));
        var root = repository.RepositoryPath;
        try
        {
            var selectionPath = Path.Combine(root, CisProductDocumentPaths.SelectionFile);
            if (!SafeAbsolutePath(selectionPath)) return false;
            state.Inputs[selectionPath] = FileHash(selectionPath);
            var selections = CisProductDocumentPaths.Read(root);
            var designPath = ResolveScopeArtifact("architecture");
            var componentsPath = ResolveScopeArtifact("components");
            if (!SafeAbsolutePath(designPath) || !SafeAbsolutePath(componentsPath)
                || !SamePath(path, designPath) && !SamePath(path, componentsPath)) return false;
            var design = ReadScopeFile(state, designPath, contents);
            var components = ReadScopeFile(state, componentsPath, contents);
            if (design is null || components is null || !HasScopeApprovalMetadata(design) || !HasScopeApprovalMetadata(components)
                || ScopeEvidenceStatus(design) != "Active" || ScopeEvidenceStatus(components) != "Active"
                || ScopeApprovalField(design, "stable_id") != $"{repository.Id}:architecture:overall-solution-design"
                || ScopeApprovalField(components, "stable_id") != $"{repository.Id}:reference:component-sheet"
                || ScopeApprovalField(design, "approved_by") != ScopeApprovalField(components, "approved_by")
                || ScopeApprovalField(design, "approval_reason") != ScopeApprovalField(components, "approval_reason")) return false;
            var digest = CisDocumentApprovalDigest.SolutionDesignBundle(design, components);
            return ScopeApprovalField(design, "approved_bundle_hash") == digest
                && ScopeApprovalField(components, "approved_bundle_hash") == digest;

            string ResolveScopeArtifact(string role) => CisProductDocumentPaths.ValidatePath(root,
                selections.GetValueOrDefault(role) ?? Path.Combine(repository.DocumentationRoot, CisProductDocumentPaths.Defaults[role]));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or JsonException or InvalidDataException)
        {
            return false;
        }
    }
}
