# Execute only on an isolated Windows worker. All settings belong to its temporary profile.
param([string]$ExtensionRoot, [string]$Executable, [string]$Repository, [string]$Root)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'HostEnvironmentSnapshot.ps1')
# Only the disposable qualification fixture may exercise the trusted sessions.
$temporary = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath([IO.Path]::GetTempPath()))
if ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($Root)) -ne $temporary -or
    [IO.Path]::GetFileName($Root) -notlike 'cis-environment-*' -or
    [IO.Path]::GetFullPath($Repository) -ne (Join-Path $Root 'sample') -or
    [IO.Path]::GetFullPath($ExtensionRoot) -ne (Join-Path $Root 'vsix/extension') -or
    [IO.Path]::GetFullPath($Executable) -ne (Join-Path $Root 'private tools/cis.exe')) {
    throw 'Editor checks require the generated temporary sample and packaged tools.'
}
$editorSnapshot = Get-CisHostSnapshot
$launcher = Get-Command code.cmd -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if ($launcher) {
    $editor = Join-Path (Split-Path (Split-Path $launcher.Source)) 'Code.exe'
} else {
    $archive = Join-Path $Root 'editor.zip'
    Invoke-WebRequest 'https://update.code.visualstudio.com/latest/win32-x64-archive/stable' -OutFile $archive
    Expand-Archive -LiteralPath $archive -DestinationPath (Join-Path $Root 'editor')
    $editor = Join-Path $Root 'editor/Code.exe'
    $signature = Get-AuthenticodeSignature -LiteralPath $editor
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '(^|, )O=Microsoft Corporation(,|$)') {
        throw 'Cannot verify the test editor.'
    }
}
$userData = Join-Path $Root 'editor-profile'
[void][IO.Directory]::CreateDirectory((Join-Path $userData 'User'))
$settings = Join-Path $userData 'User/settings.json'
@{ 'cis.executablePath' = $Executable; 'telemetry.telemetryLevel' = 'off'; 'update.mode' = 'none'
   'extensions.autoUpdate' = $false } | ConvertTo-Json | Set-Content -LiteralPath $settings
$runner = Join-Path $PSScriptRoot 'test-packaged-extension.cjs'
$receipt = Join-Path $Repository 'editor-check.ok'
foreach ($cycle in 0..2) {
    $expected = if ($cycle -eq 0) { 'restricted' } else { 'passed' }
    $info = [Diagnostics.ProcessStartInfo]::new($editor)
    $info.UseShellExecute = $false
    $info.WindowStyle = 'Hidden'
    $info.Environment['DOTNET_ADD_GLOBAL_TOOLS_TO_PATH'] = '0'
    # First prove Restricted Mode blocks execution. For the two positive tests
    # only, opt the synthetic workspace in for this session without saving trust.
    if ($cycle -gt 0) { $info.ArgumentList.Add('--disable-workspace-trust') }
    foreach ($arg in @("--user-data-dir=$userData", "--extensions-dir=$Root/editor-extensions",
        "--extensionDevelopmentPath=$ExtensionRoot", "--extensionTestsPath=$runner",
        '--skip-welcome', '--skip-release-notes', '--disable-updates', '--disable-gpu', $Repository)) {
        $info.ArgumentList.Add($arg)
    }
    $process = [Diagnostics.Process]::Start($info)
    try {
        if (-not $process.WaitForExit(120000)) { $process.Kill($true); throw 'Editor test timed out.' }
        if ($process.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $receipt)) { throw "Editor session $cycle did not complete." }
        if ([IO.File]::ReadAllText($receipt) -cne $expected) { throw "Editor session $cycle did not exercise the expected trust state." }
        Remove-Item -LiteralPath $receipt
    } finally { $process.Dispose() }
    if ((Get-Content $settings -Raw | ConvertFrom-Json).'cis.executablePath' -cne $Executable) {
        throw 'The packaged extension changed its configured executable.'
    }
    Assert-CisHostSnapshot $editorSnapshot "editor session $cycle ($expected)"
}
