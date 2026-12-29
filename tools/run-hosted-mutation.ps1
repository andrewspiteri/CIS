$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# The hosted release gate launches its own bounded verification processes. It
# does not allocate or produce governed CIS work receipts on a clean runner.
$root = Split-Path -Parent $PSScriptRoot
$head = & git -C $root rev-parse --verify HEAD
if ($LASTEXITCODE -ne 0 -or $env:GITHUB_ACTIONS -cne 'true' -or $head -cne $env:GITHUB_SHA) {
    throw 'Hosted mutation must verify the exact GitHub Actions checkout.'
}
$cli = Join-Path $root 'src/Cis.Host/bin/Release/net10.0/cis.dll'
$library = Join-Path $root 'src/Cis.Abstractions/bin/Release/net10.0/Cis.Abstractions.dll'
if (-not [IO.File]::Exists($cli) -or -not [IO.File]::Exists($library)) {
    throw 'Build the current CIS Host and Abstractions in Release before running mutation.'
}
[void][Reflection.Assembly]::Load([IO.File]::ReadAllBytes($library))
Import-Module (Join-Path $PSScriptRoot 'MutationRunner.psm1') -Force

function Resolve-HostedInput([string]$Relative) {
    $resolved = ''
    if (-not [Cis.Abstractions.CisPathSafety]::TryResolveUnderRoot($root, $Relative, [ref]$resolved) -or
        [Cis.Abstractions.CisPathSafety]::ContainsReparsePoint($root, $resolved)) {
        throw "Hosted mutation path is unsafe: $Relative"
    }
    return $resolved
}

function Assert-Candidate([string]$Revision) {
    $currentHead = & git -C $root rev-parse --verify HEAD
    if ($LASTEXITCODE -ne 0 -or $currentHead -cne $Revision) { throw 'The hosted mutation revision changed.' }
    $changes = @(& git -C $root status --porcelain=v1 --untracked-files=all)
    if ($LASTEXITCODE -ne 0 -or $changes.Count -gt 0) { throw 'Hosted mutation requires a clean checkout before and after each run.' }
}

Assert-Candidate $head
$profilePath = Resolve-HostedInput 'tools/mutation-profile.json'
$profile = Get-Content -LiteralPath $profilePath -Raw | ConvertFrom-Json -AsHashtable
if ($profile.schemaVersion -ne 1 -or $profile.id -cne 'cis-safety' -or $profile.sourceFiles.Count -eq 0 -or
    $profile.minimumCanaryKills -lt 1 -or $profile.ContainsKey('healthCheckCommand') -or
    $profile.ContainsKey('correctnessPilot') -or $profile.ContainsKey('correctnessPilotProfile')) {
    throw 'Review the hosted runner when adding new execution requirements to the release mutation profile.'
}
$working = Resolve-HostedInput $profile.workingDirectory
$storage = Resolve-HostedInput '.cis/local/testing/mutation'
$runRoot = Join-Path $storage ('hosted-' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($runRoot)
$inputs = [ordered]@{}
foreach ($relative in @('tools/mutation-profile.json') + $profile.sourceFiles + $profile.configFiles) {
    $inputs[$relative] = (Get-FileHash -LiteralPath (Resolve-HostedInput $relative) -Algorithm SHA256).Hash.ToLowerInvariant()
}
$pathComparison = if ($IsWindows) { [StringComparer]::OrdinalIgnoreCase } else { [StringComparer]::Ordinal }
$declared = [Collections.Generic.HashSet[string]]::new($pathComparison)
foreach ($relative in $profile.sourceFiles) { [void]$declared.Add((Resolve-HostedInput $relative)) }

function Assert-ReportScope($Report, [bool]$Exact) {
    $observed = [Collections.Generic.HashSet[string]]::new($pathComparison)
    foreach ($entry in $Report.files.GetEnumerator()) {
        $path = [IO.Path]::GetFullPath($entry.Key.Replace('\', '/'), $working)
        $file = $entry.Value
        if (-not $declared.Contains($path)) {
            if ($file.mutants | Where-Object { $_.status -cnotin @('Ignored', 'CompileError') }) {
                throw "Mutation outcomes outside the declared source scope: $($entry.Key)"
            }
            continue
        }
        if (-not $Exact -and $file.source -ceq 'File ignored by mutate filter' -and $file.mutants.Count -eq 0) { continue }
        if ([Cis.Abstractions.CisPathSafety]::ContainsReparsePoint($root, $path) -or
            $file.source -cne [IO.File]::ReadAllText($path) -or -not $observed.Add($path)) {
            throw "Mutation report does not match the declared source: $($entry.Key)"
        }
    }
    if ($Exact -and -not $observed.SetEquals($declared)) { throw 'Mutation report does not cover the full declared source scope.' }
}

function Assert-EvidenceBudget([string]$Output, [long]$AdditionalBytes) {
    $free = [IO.DriveInfo]::new($storage).AvailableFreeSpace
    if ($AdditionalBytes -ge $profile.maxRunBytes - (Get-MutationTreeBytes $Output) -or
        $AdditionalBytes -ge $profile.maxRetainedBytes - (Get-MutationTreeBytes $storage) -or
        $AdditionalBytes -gt $free - $profile.minFreeBytes) {
        throw 'Mutation storage or free-space limits prevent publishing the hosted evidence.'
    }
}

function Invoke-HostedMutation([string]$Kind, [string[]]$Command, [double]$BreakThreshold) {
    $output = Join-Path $runRoot $Kind
    $scratch = Join-Path $runRoot ('scratch-' + $Kind)
    [void][IO.Directory]::CreateDirectory($scratch)
    [void][IO.Directory]::CreateDirectory($output)
    $nativeEnvironment = @{ TEMP = $scratch; TMP = $scratch; TMPDIR = $scratch }
    foreach ($entry in $profile.environment.GetEnumerator()) { $nativeEnvironment[$entry.Key] = $entry.Value }
    $arguments = @($Command | Select-Object -Skip 1 | ForEach-Object { $_.Replace('{output}', $output) })
    $limits = @{
        TimeoutSeconds = [int]$profile.timeoutSeconds
        MaximumRunBytes = [long]$profile.maxRunBytes
        MaximumRetainedBytes = [long]$profile.maxRetainedBytes
        MinimumFreeBytes = [long]$profile.minFreeBytes
    }
    $record = [ordered]@{
        revision = $head; profile = $profile.id; scope = $Kind; status = 'running'
        command = $Command; inputs = $inputs; limits = $limits
    }
    $recordPath = Join-Path $output 'hosted-run.json'
    $record | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $recordPath
    try {
        $execution = Invoke-BoundedMutationProcess -FilePath $Command[0] -Arguments $arguments -WorkingDirectory $working `
            -RunRoot $output -StorageRoot $storage -ScratchRoot $scratch -Environment $nativeEnvironment @limits
        $record.execution = $execution
        if (-not $execution.safelyStopped -or $execution.status -cne 'exited' -or $null -ne $execution.error -or
            $execution.exitCode -notin @(0, 2)) {
            throw "Hosted $Kind did not complete successfully. See $recordPath."
        }
        # Delete only the newly allocated, fully inspected scratch tree after native process closure.
        $scratchTarget = [IO.Path]::GetFullPath($scratch)
        if (-not [Cis.Abstractions.CisPathSafety]::IsUnderRoot($runRoot, $scratchTarget, $false) -or
            [Cis.Abstractions.CisPathSafety]::ContainsReparsePoint($root, $scratchTarget)) {
            throw 'The hosted mutation scratch directory changed ownership.'
        }
        [void](Get-MutationTreeBytes $scratchTarget)
        Remove-Item -LiteralPath $scratchTarget -Recurse -Force
        Assert-Candidate $head
        foreach ($input in $inputs.GetEnumerator()) {
            if ((Get-FileHash -LiteralPath (Resolve-HostedInput $input.Key) -Algorithm SHA256).Hash -ine $input.Value) {
                throw "Declared mutation input changed: $($input.Key)"
            }
        }
        $reportFile = Join-Path $output $profile.reportPath
        if (-not [Cis.Abstractions.CisPathSafety]::IsUnderRoot($output, $reportFile, $false) -or
            [Cis.Abstractions.CisPathSafety]::ContainsReparsePoint($root, $reportFile)) {
            throw 'The mutation report path is outside the run or contains a link.'
        }
        $reportSize = [IO.FileInfo]::new($reportFile).Length
        if ($reportSize -le 0 -or $reportSize -gt 100MB) { throw 'The native mutation report must contain between 1 byte and 100 MiB.' }
        $reportHash = (Get-FileHash -LiteralPath $reportFile -Algorithm SHA256).Hash.ToLowerInvariant()
        $rawAssessment = & dotnet $cli test mutation assess --repo $root --report $reportFile --break $BreakThreshold --format json
        $assessorExit = $LASTEXITCODE
        $assessmentJson = ($rawAssessment -join "`n") + "`n"
        Assert-EvidenceBudget $output ([Text.Encoding]::UTF8.GetByteCount($assessmentJson))
        [IO.File]::WriteAllText((Join-Path $output 'assessment.json'), $assessmentJson)
        $assessment = $assessmentJson | ConvertFrom-Json -AsHashtable
        if ($assessorExit -ne 0 -or $assessment.mutation.validEvidence -ne $true -or $assessment.mutation.qualified -ne $true -or
            $assessment.mutation.reportSha256 -cne $reportHash -or
            ($Kind -eq 'canary' -and $assessment.mutation.killed -lt $profile.minimumCanaryKills)) {
            throw "Hosted $Kind did not pass the conservative mutation check. See $recordPath."
        }
        Assert-ReportScope (Get-Content -LiteralPath $reportFile -Raw | ConvertFrom-Json -AsHashtable) ($Kind -eq 'qualification')
        if ((Get-FileHash -LiteralPath $reportFile -Algorithm SHA256).Hash -ine $reportHash) {
            throw 'The native mutation report changed during assessment.'
        }
        $record.reportSha256 = $reportHash
        $record.status = 'passed'
        $accepted = ($record | ConvertTo-Json -Depth 8) + "`n"
        Assert-EvidenceBudget $output ([Text.Encoding]::UTF8.GetByteCount($accepted))
        [IO.File]::WriteAllText($recordPath + '.tmp', $accepted)
        [IO.File]::Move($recordPath + '.tmp', $recordPath, $true)
        Write-Host "Hosted mutation $Kind passed. Conservative score $($assessment.mutation.score)% ($($assessment.mutation.killed)/$($assessment.mutation.denominator))."
    }
    catch {
        $record.status = 'failed'
        $record.diagnostic = $_.Exception.Message
        throw
    }
    finally {
        if ($record.status -ne 'passed') { $record | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $recordPath }
    }
}

$previousSdkPathFlag = $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH
try {
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
    Invoke-HostedMutation 'canary' $profile.canaryCommand 0
    Invoke-HostedMutation 'qualification' $profile.command $profile.breakThreshold
} finally {
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = $previousSdkPathFlag
}
