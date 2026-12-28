namespace Cis.Abstractions;

public interface ICisRepositoryDoctorCheck
{
    string Name { get; }

    IReadOnlyList<CisRepositoryDoctorFinding> Inspect(CisRepositoryContext context);
    IReadOnlyList<CisRepositoryDoctorFinding> InspectScopedDocumentationStory(CisRepositoryContext context,
        IReadOnlyList<string> requiredOutputs) => Inspect(context);
    IReadOnlyList<CisRepositoryDoctorFinding> InspectScopedBackendStory(CisRepositoryContext context,
        IReadOnlyList<string> requiredOutputs, bool hasVerifiedNativeUnitWorkflow = false) => Inspect(context);
}
