# Execute only on an isolated Windows worker. All settings belong to its temporary profile.
param([string]$ExtensionRoot, [string]$Executable, [string]$Repository, [string]$Root)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'HostEnvironmentSnapshot.ps1')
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
foreach ($cycle in 1..2) {
    $info = [Diagnostics.ProcessStartInfo]::new($editor)
    $info.UseShellExecute = $false
    $info.WindowStyle = 'Hidden'
    $info.Environment['DOTNET_ADD_GLOBAL_TOOLS_TO_PATH'] = '0'
    foreach ($arg in @("--user-data-dir=$userData", "--extensions-dir=$Root/editor-extensions",
        "--extensionDevelopmentPath=$ExtensionRoot", "--extensionTestsPath=$runner",
        '--skip-welcome', '--skip-release-notes', '--disable-updates', '--disable-gpu', $Repository)) {
        $info.ArgumentList.Add($arg)
    }
    $process = [Diagnostics.Process]::Start($info)
    try {
        if (-not $process.WaitForExit(120000)) { $process.Kill($true); throw 'Editor test timed out.' }
        if ($process.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $receipt)) { throw "Editor session $cycle did not complete." }
        Remove-Item -LiteralPath $receipt
    } finally { $process.Dispose() }
    if ((Get-Content $settings -Raw | ConvertFrom-Json).'cis.executablePath' -cne $Executable) {
        throw 'The packaged extension changed its configured executable.'
    }
    Assert-CisHostSnapshot $editorSnapshot "editor session $cycle"
}
