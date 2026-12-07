using System.Text.Json;
using Cis.Abstractions;

namespace Cis.Modules.References;

public sealed partial class SourceEvidenceProjectionService
{
    private const string ConceptualModelKind = "conceptual-model";

    public CisConceptualModelAssessment AssessConceptualModel(string repositoryPath)
    {
        var resolution = _resolver.Resolve(repositoryPath);
        if (!resolution.IsSuccess || resolution.Context is not { } context)
            return new(null, []);

        var registry = RegistryPath(context);
        var registryRelative = Relative(context, registry);
        var canonical = CisProductDocumentPaths.Resolve(context.DocumentationPath, "references", "conceptual-model.md");
        var canonicalAvailable = !CisPathSafety.ContainsReparsePoint(context.RepositoryPath, canonical) && File.Exists(canonical);
        var paths = new HashSet<string>(StringComparer.Ordinal);
        var basis = new List<string>();
        var findings = new List<CisReferenceCoverageFinding>();
        var candidates = new List<ConceptualEvidence>();
        var required = false;
        var optional = false;
        var examined = 0;
        if (CisPathSafety.ContainsReparsePoint(context.RepositoryPath, registry))
        {
            findings.Add(ConceptualFinding("CIS-DOC-MAINT-002", "The conceptual source registry cannot be read safely.",
                "Restore the registry inside the repository documentation root.", true, registryRelative));
            required = true;
        }
        else
        {
            var diagnostics = new List<string>();
            try
            {
                var sources = ReadRegistry(context, diagnostics).Where(entry => entry.Format == "html-wrapper" && entry.Assessment != "Rejected")
                    .OrderBy(entry => entry.Id, StringComparer.Ordinal).ToArray();
                var remainingBytes = 32L * 1024 * 1024;
                foreach (var entry in sources)
                {
                    if (examined == 128 || remainingBytes <= 0)
                    {
                        findings.Add(ConceptualFinding("CIS-DOC-MAINT-003", "The registered conceptual evidence exceeds the assessment limit.",
                            "Reduce the selected source set or consolidate the registered design evidence.", true, registryRelative));
                        required = true;
                        break;
                    }
                    var sourceRequired = entry.Assessment is "Adopted" or "Reference";
                    var selected = ReadConceptualSource(context, entry, registryRelative, sourceRequired, paths, basis, findings,
                        ref remainingBytes, out var claims);
                    examined++;
                    if (!selected) continue;
                    required |= sourceRequired;
                    optional |= !sourceRequired;
                    candidates.AddRange(claims.Select(claim => new ConceptualEvidence(entry, claim)));
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                diagnostics.Add("Registered sources could not be enumerated.");
            }
            if (diagnostics.Count > 0)
            {
                findings.Add(ConceptualFinding("CIS-DOC-MAINT-002", "The conceptual source registry is unreadable or has invalid entries.",
                    "Repair the source registry and inspect the registered design evidence.", true, registryRelative));
                required = true;
            }
        }

        if (!required && !optional && !canonicalAvailable) return new(null, []);
        paths.Add(registryRelative);
        var facts = SelectConceptualClaims(context.RepositoryId, candidates, findings, out var conflicts);
        var semanticBasis = facts.Select(fact => new
        {
            fact.Identity,
            fact.DisplayName,
            Cardinality = fact.Properties?.GetValueOrDefault("cardinality"),
            Assessment = fact.Properties?.GetValueOrDefault("assessment"),
        }).Distinct().ToArray();
        var errors = findings.Where(item => item.Severity == "error").ToArray();
        var coverage = errors.Any(item => item.Code == "CIS-DOC-MAINT-002") ? "unavailable"
            : conflicts || errors.Length > 0 || findings.Any(item => item.Code is "CIS-DOC-MAINT-003" or "CIS-DOC-MAINT-002") ? "partial"
            : "complete";
        var applicability = required ? "required" : optional ? "optional" : "not-applicable";
        var family = new CisReferenceFamilyAssessment(ConceptualModelKind, Relative(context, canonical), applicability, coverage,
            paths.Order(StringComparer.Ordinal).ToArray(), ShaText(JsonSerializer.Serialize(basis.Order(StringComparer.Ordinal))),
            ShaText(JsonSerializer.Serialize(semanticBasis)), facts, canonicalAvailable, 0, examined);
        return new(family, findings);
    }

    private static bool ReadConceptualSource(CisRepositoryContext context, SourceEvidenceEntry entry, string registryPath,
        bool required, HashSet<string> paths, List<string> basis, List<CisReferenceCoverageFinding> findings,
        ref long remainingBytes, out IReadOnlyList<DeclaredConceptualClaim> claims)
    {
        claims = [];
        if (!TryResolveSource(context, entry.SourcePath, out var path, out var relative, [])
            || path is null || relative is null)
        {
            if (CisPathSafety.TryResolveUnderRoot(context.RepositoryPath, entry.SourcePath, out var selectedPath))
                paths.Add(Relative(context, selectedPath));
            basis.Add($"{entry.Id}:{entry.Assessment}:{entry.RegisteredDigest}:unavailable");
            findings.Add(ConceptualFinding("CIS-DOC-MAINT-002", "A registered design source is missing or unsafe.",
                "Restore the registered wrapper at its declared repository path.", required, registryPath + "#" + entry.Id));
            return true;
        }
        ConceptualProjection model;
        string digest;
        try
        {
            var size = new FileInfo(path).Length;
            if (size > remainingBytes)
            {
                remainingBytes = 0;
                throw new InvalidDataException("The wrapper is outside the bounded conceptual source assessment.");
            }
            remainingBytes -= size;
            var inspected = SuppliedHtmlDocumentReader.ReadWithDigest(path);
            digest = inspected.Digest;
            model = RenderSuppliedHtml(inspected.Documents, entry).ConceptualModel!;
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            paths.Add(relative);
            basis.Add($"{entry.Id}:{relative}:{entry.Assessment}:{entry.RegisteredDigest}:unavailable");
            findings.Add(ConceptualFinding(exception is InvalidDataException ? "CIS-DOC-MAINT-003" : "CIS-DOC-MAINT-002",
                "A registered design wrapper could not be assessed.",
                "Restore readable UTF-8 documents with explicit conceptual tables or reconcile the registered scope.", required, relative));
            return true;
        }

        var staleAdoption = entry.Assessment == "Adopted" && entry.RegisteredDigest != digest;
        if (!model.HasDeclarations && !staleAdoption) return false;
        paths.Add(relative);
        basis.Add($"{entry.Id}:{relative}:{entry.Assessment}:{entry.RegisteredDigest}:{digest}");
        if (staleAdoption)
        {
            findings.Add(ConceptualFinding("CIS-DOC-MAINT-005", "An adopted design wrapper changed after its registered revision.",
                "Inspect the new evidence and reconcile the adopted source revision through the existing approval process.", true, relative));
            return true;
        }
        foreach (var (anchor, reason) in model.Issues)
            findings.Add(ConceptualFinding("CIS-DOC-MAINT-003", reason, "Correct the declared conceptual table and rebuild its source evidence.",
                required, relative + "#" + anchor));
        claims = model.Claims;
        return true;
    }

    private static IReadOnlyList<CisReferenceObservation> SelectConceptualClaims(string repositoryId,
        IEnumerable<ConceptualEvidence> candidates, List<CisReferenceCoverageFinding> findings, out bool conflicts)
    {
        conflicts = false;
        var result = new List<CisReferenceObservation>();
        foreach (var group in candidates.GroupBy(item => Identity(repositoryId, item.Claim), StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            var priority = group.Max(item => Authority(item.Source.Assessment));
            var selected = group.Where(item => Authority(item.Source.Assessment) == priority).ToArray();
            var cardinalities = selected.Select(item => item.Claim.Cardinality)
                .Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.Ordinal).ToArray();
            if (cardinalities.Length > 1)
            {
                conflicts = true;
                findings.Add(ConceptualFinding("CIS-DOC-MAINT-006", "Conceptual claims at the same authority level disagree on cardinality.",
                    "Reconcile the conflicting declarations under their existing design authority.", priority > 0,
                    selected.Select(Locator).Distinct(StringComparer.Ordinal).ToArray()));
            }
            else if (cardinalities.Length == 1)
            {
                var superseded = group.Where(item => Authority(item.Source.Assessment) < priority
                    && !string.IsNullOrWhiteSpace(item.Claim.Cardinality) && item.Claim.Cardinality != cardinalities[0]).ToArray();
                if (superseded.Length > 0)
                    findings.Add(ConceptualFinding("CIS-DOC-MAINT-006", "A lower-authority conceptual claim differs from the selected source.",
                        "Consult the selected source and retain the other declaration as review evidence.", false,
                        selected.Concat(superseded).Select(Locator).Distinct(StringComparer.Ordinal).ToArray()));
            }
            foreach (var item in selected.OrderBy(item => item.Source.SourcePath, StringComparer.Ordinal)
                .ThenBy(item => item.Claim.Anchor, StringComparer.Ordinal))
            {
                var claim = item.Claim;
                var facts = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["factKind"] = "conceptual-relationship",
                    ["entity"] = claim.Entity,
                    ["relationship"] = claim.Relationship,
                    ["target"] = claim.Target,
                    ["sourceId"] = item.Source.Id,
                    ["recordId"] = claim.RecordId,
                    ["sourceAnchor"] = claim.Anchor,
                    ["assessment"] = item.Source.Assessment,
                };
                if (!string.IsNullOrWhiteSpace(claim.Cardinality)) facts["cardinality"] = claim.Cardinality;
                if (claim.ElementId is { } elementId) facts["elementId"] = elementId;
                result.Add(new(ConceptualModelKind, group.Key, $"{claim.Entity} {claim.Relationship} {claim.Target}",
                    item.Source.SourcePath, null, [], facts));
            }
        }
        return result;
    }

    private static string Identity(string repositoryId, DeclaredConceptualClaim claim)
        => "conceptual/" + string.Join('/', new[] { repositoryId, claim.Entity.ToUpperInvariant(),
            claim.Relationship.ToUpperInvariant(), claim.Target.ToUpperInvariant() }.Select(Uri.EscapeDataString));

    private static int Authority(string assessment) => assessment switch { "Adopted" => 2, "Reference" => 1, _ => 0 };

    private static string Locator(ConceptualEvidence evidence) => evidence.Source.SourcePath + "#" + evidence.Claim.Anchor;

    private static CisReferenceCoverageFinding ConceptualFinding(string code, string message, string remediation, bool required,
        params string[] evidence)
        => new(code, message, remediation, evidence, required ? "error" : "warning", ConceptualModelKind);

    private sealed class ConceptualProjection
    {
        public bool HasDeclarations { get; set; }
        public List<DeclaredConceptualClaim> Claims { get; } = [];
        public List<(string Anchor, string Reason)> Issues { get; } = [];
    }

    private sealed record DeclaredConceptualClaim(string Entity, string Relationship, string Target, string? Cardinality,
        string RecordId, string? ElementId, string Anchor);

    private sealed record ConceptualEvidence(SourceEvidenceEntry Source, DeclaredConceptualClaim Claim);
}
