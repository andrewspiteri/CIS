namespace Cis.Abstractions;

/// <summary>Assesses explicit conceptual relationships from registered design evidence without changing source authority.</summary>
public interface ICisConceptualModelAssessment
{
    CisConceptualModelAssessment AssessConceptualModel(string repositoryPath);
}

public sealed record CisConceptualModelAssessment(
    CisReferenceFamilyAssessment? Family,
    IReadOnlyList<CisReferenceCoverageFinding> Findings);
