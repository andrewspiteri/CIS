namespace Cis.Abstractions;

public sealed record ChangeReadinessResult(
    string Check,
    bool Applicable,
    bool Ready,
    IReadOnlyList<string> Errors);

public interface IChangeReadinessCheck
{
    ChangeReadinessResult Evaluate(string repositoryPath);
}

/// <summary>Readiness of an aggregate product artifact. Scoped work needs its own validated authority.</summary>
public interface IProductBaselineReadinessCheck : IChangeReadinessCheck
{
}

public sealed record ChangeDocumentApplicability(
    bool? VisualUi,
    bool ManualTestCatalogue,
    IReadOnlyList<string> Errors);

public sealed record ChangeDocumentApplicabilitySource(
    bool Applicable,
    bool? VisualUi,
    IReadOnlyList<string> Errors);

public interface IChangeDocumentApplicabilitySource
{
    ChangeDocumentApplicabilitySource DocumentApplicability(string repositoryPath);
}
