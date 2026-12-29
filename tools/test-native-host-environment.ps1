#requires -Version 7.4
[CmdletBinding()]
param([Parameter(Mandatory)][string]$ResultsRoot)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
. (Join-Path $PSScriptRoot 'HostEnvironmentSnapshot.ps1')
$before = Get-CisHostSnapshot
$source = Split-Path -Parent $PSScriptRoot
$priorFlag = $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH

# Run each existing Release fixture alone so an empty selection or a skipped
# case cannot stand in for the required native behavior and PATH comparison.
function Test-NativeHostCase([string]$Id, [string]$Project, [string]$Case) {
    $projectFile = Join-Path $source "tests/$Project/$Project.csproj"
    $method = $Case.Split('.')[-1]
    $report = Join-Path $ResultsRoot "$method.trx"
    if (Test-Path -LiteralPath $report) { throw 'Native host checks require a fresh result directory.' }
    try {
        dotnet test $projectFile -c Release --no-build --no-restore --filter "FullyQualifiedName=$Project.$Case" --logger "trx;LogFileName=$method.trx" --results-directory $ResultsRoot
        $result = ([xml](Get-Content -LiteralPath $report -Raw)).TestRun
        $cases = @($result.Results.UnitTestResult)
        if ($cases.Count -ne 1 -or $cases[0].outcome -cne 'Passed' -or
            $cases[0].testName -notlike "*$method" -or $result.ResultSummary.Counters.passed -ne '1') {
            throw "$Id requires one passing case for $method."
        }
    } finally {
        Assert-CisHostSnapshot $before "$Id $method"
    }
}

try {
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
    Test-NativeHostCase HE-W05 Cis.Modules.Delivery.Tests ExecutionModulesTests.PathOverrideAndSdkPolicyAreLocalToEachStep
    Test-NativeHostCase HE-W05 Cis.Modules.Testing.Tests IncrementalEnvironmentTests.DeclaredPathAndFixedSdkPolicyDetermineReusedEvidence
    Test-NativeHostCase HE-W05 Cis.Modules.Testing.Tests MutationRunServiceTests.NativeLaunchesShareCanonicalSessionEnvironmentWithoutChangingDeclaredIdentity
    Test-NativeHostCase HE-W05 Cis.Modules.Testing.Tests MutationRunServiceTests.FailedNativeCommandPublishesItsReadableReportWithoutPublishingQualification
    Test-NativeHostCase HE-W05 Cis.Modules.Testing.Tests MutationRunServiceTests.ControlledNativeCancellationReturnsActualStoppedJobEvidence
    Test-NativeHostCase HE-W05 Cis.Modules.Testing.Tests IncrementalTestServiceTests.TimeoutRecoversBaselineAndKeepsEarlierCompletedBatches
    Test-NativeHostCase HE-W07 Cis.Abstractions.Tests CisChildEnvironmentTests.ParallelNativeLaunchesSeeTheirOwnValuesAndLeaveTheCallerUnchanged
    Test-NativeHostCase HE-W07 Cis.Abstractions.Tests CisProcessSafetyTests.DirectLaunchPreservesLongChildPathAndTheNextInvocation
} finally {
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = $priorFlag
}
