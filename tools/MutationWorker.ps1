param(
    [Parameter(Mandatory)][string]$InputPath,
    [Parameter(Mandatory)][string]$GatePath,
    [ValidateRange(1, 60)][int]$GateTimeoutSeconds = 15
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
# The parent owns these run-local files. No application process is created until
# the parent has assigned this trusted worker to its job/session and opens the gate.
$command = Get-Content -LiteralPath $InputPath -Raw | ConvertFrom-Json -AsHashtable
$watch = [Diagnostics.Stopwatch]::StartNew()
while (-not [IO.File]::Exists($GatePath)) {
    if ($watch.Elapsed.TotalSeconds -ge $GateTimeoutSeconds) { throw 'Mutation launch gate was not released.' }
    Start-Sleep -Milliseconds 10
}
$info = [Diagnostics.ProcessStartInfo]::new([string]$command.FilePath)
$info.WorkingDirectory = [string]$command.WorkingDirectory
$info.UseShellExecute = $false
$info.CreateNoWindow = $true
$info.RedirectStandardOutput = $true
$info.RedirectStandardError = $true
foreach ($argument in $command.Arguments) { $info.ArgumentList.Add([string]$argument) }
if ($command.ContainsKey('ClearEnvironmentPrefixes') -and $null -ne $command.ClearEnvironmentPrefixes) {
    $comparison = if ($IsWindows) { [StringComparison]::OrdinalIgnoreCase } else { [StringComparison]::Ordinal }
    foreach ($name in @($info.Environment.Keys)) {
        foreach ($prefix in $command.ClearEnvironmentPrefixes) {
            if ($name.StartsWith([string]$prefix, $comparison)) {
                [void]$info.Environment.Remove($name)
                break
            }
        }
    }
}
if ($command.ContainsKey('Environment') -and $null -ne $command.Environment) {
    $comparer = if ($IsWindows) { [StringComparer]::OrdinalIgnoreCase } else { [StringComparer]::Ordinal }
    $seen = [Collections.Generic.HashSet[string]]::new($comparer)
    foreach ($entry in $command.Environment.GetEnumerator()) {
        if (-not $seen.Add($entry.Key)) { throw 'Duplicate environment names for this platform.' }
        if ($comparer.Equals($entry.Key, 'DOTNET_ADD_GLOBAL_TOOLS_TO_PATH') -and $entry.Value -notin @('0', 'false', 'no')) {
            throw 'Remove the conflicting override. CIS requires DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=0.'
        }
        $info.Environment[[string]$entry.Key] = [string]$entry.Value
    }
}
$info.Environment['DOTNET_ADD_GLOBAL_TOOLS_TO_PATH'] = '0'
if ($IsWindows) {
    $cmd = [IO.Path]::GetFileName($info.FileName) -match '^(cmd(\.exe)?|.*\.(cmd|bat))$'
    $limit = if ($cmd) { 8191 } else { 32766 }
    if (([string]$info.Environment['PATH']).Length -gt $limit) {
        throw 'Child PATH exceeds the launch limit. Use a direct executable or a shorter child PATH.'
    }
}
$process = [Diagnostics.Process]::new()
$process.StartInfo = $info
try {
    if (-not $process.Start()) { throw 'Mutation command did not start.' }
    $stdout = $process.StandardOutput.BaseStream.CopyToAsync([Console]::OpenStandardOutput())
    $stderr = $process.StandardError.BaseStream.CopyToAsync([Console]::OpenStandardError())
    $process.WaitForExit()
    if (-not [Threading.Tasks.Task]::WaitAll([Threading.Tasks.Task[]]@($stdout, $stderr), 2000)) {
        [Console]::Error.WriteLine('CIS capture failure: command streams remained open after exit.')
        exit 125
    }
    exit $process.ExitCode
}
finally { $process.Dispose() }
