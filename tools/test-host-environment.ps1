#requires -Version 7.4
[CmdletBinding()]
param([string]$Distribution = 'artifacts/release', [switch]$DisposableRunner)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (-not $IsWindows) { throw 'Packaged registry checks require a Windows worker.' }
. (Join-Path $PSScriptRoot 'HostEnvironmentSnapshot.ps1')
$before = Get-CisHostSnapshot
$source = Split-Path -Parent $PSScriptRoot
$folder = (Resolve-Path -LiteralPath $Distribution).Path
$version = ([xml](Get-Content (Join-Path $source 'Version.props') -Raw)).Project.PropertyGroup.VersionPrefix
$bundle = Join-Path $folder "change-impact-studio-$version-win-x64.zip"
$package = Join-Path $folder "AndrewSpiteri.ChangeImpactStudio.$version.nupkg"
$extension = Join-Path $folder "change-impact-studio-$version.vsix"
foreach ($item in @($bundle, $package, $extension)) {
    Write-Host "$([IO.Path]::GetFileName($item)) SHA256 $((Get-FileHash -LiteralPath $item).Hash)"
}
$root = [IO.Directory]::CreateTempSubdirectory('cis-environment-').FullName
$savedFlag = $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH
$savedCache = $env:NUGET_PACKAGES
try {
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
    $sdk = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
    $shell = (Get-Process -Id $PID).Path
    $sdkVersion = & $sdk --version
    Write-Host "Windows $([Environment]::OSVersion.Version) SDK $sdkVersion"
    if ($DisposableRunner) {
        & (Join-Path $PSScriptRoot 'test-native-host-environment.ps1') -ResultsRoot (Join-Path $root 'native-results')
        Assert-CisHostSnapshot $before 'HE-W05 and HE-W07 native fixtures'
    }
    $tools = Join-Path $root 'private tools'
    Expand-Archive -LiteralPath $bundle -DestinationPath $tools
    $cis = Join-Path $tools 'cis.exe'
    $repo = Join-Path $root 'sample'
    [void][IO.Directory]::CreateDirectory($repo)
    Copy-Item -LiteralPath (Join-Path $source 'global.json') -Destination $repo
    Push-Location $repo
    try {
        & $cis repo init --repo $repo --root docs --yes --format agent | Out-Null
        Assert-CisHostSnapshot $before 'HE-W01 init'
        $workflow = Join-Path $repo 'docs/workflows'
        [void][IO.Directory]::CreateDirectory($workflow)
        # Verify the policy in the actual native child before touching an SDK.
        $probe = Join-Path $repo 'probe.ps1'
        @'
param($Sdk)
$ErrorActionPreference = 'Stop'
if ($env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH -cne '0') { throw 'Unprotected SDK child.' }
if ($env:CIS_HE_MARKER -ne 'workflow') { throw 'Missing workflow override.' }
$path = [Environment]::GetEnvironmentVariable('PATH', 'Process')
$digest = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::Unicode.GetBytes($path)))
if ($digest -cne $env:CIS_HE_EXPECTED) { throw 'Unexpected child PATH.' }
if ($env:CIS_HE_FRESH -eq 'yes') {
    if (Test-Path -LiteralPath $env:DOTNET_CLI_HOME) { throw 'Expected a fresh SDK home.' }
    & $Sdk new console --no-restore -o (Join-Path $env:DOTNET_CLI_HOME 'project') | Out-Null
    if ($LASTEXITCODE) { throw 'First-use SDK command failed.' }
}
'@ | Set-Content -LiteralPath $probe
        $expected = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::Unicode.GetBytes($env:PATH)))
        $fresh = if ($DisposableRunner) { 'yes' } else { 'no' }
        foreach ($cycle in 1..3) {
            $import = Join-Path $root "import-$cycle"
            [void][IO.Directory]::CreateDirectory($import)
            'Sample application' | Set-Content -LiteralPath (Join-Path $import 'README.md')
            & $cis repo import --workspace $import --source $import --root docs --participation owned --relationship none --ecosystem fixture --product example --dry-run --format agent | Out-Null
            Assert-CisHostSnapshot $before "HE-W01 import preview $cycle"
            $cliHome = Join-Path $root "home-$cycle"
            $rows = @(
                '| Step | Command | Depends on | Continue on failure | Timeout seconds | Environment |'
                '|---|---|---|---|---:|---|'
                ('| probe | "{0}" -NoProfile -NonInteractive -File "{1}" "{2}" | - | no | 90 | CIS_HE_MARKER=workflow CIS_HE_FRESH={3} CIS_HE_EXPECTED={4} DOTNET_CLI_HOME="{5}" |' -f $shell,$probe,$sdk,$fresh,$expected,$cliHome)
            )
            $rows | Set-Content -LiteralPath (Join-Path $workflow 'host-check.md')
            # The packaged launcher must supply its own guard.
            $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = $null
            try {
                & $cis workflow run host-check --repo $repo --run-id "CHECK-$cycle" --format agent
            } finally { $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0' }
            Assert-CisHostSnapshot $before "HE-W02 workflow $cycle (fresh SDK $fresh)"
            & $cis graph build --repo $repo --format agent | Out-Null
            & $cis repo doctor --repo $repo --root docs --format agent | Out-Null
            foreach ($repeat in 1..3) {
                & $cis --help | Out-Null
                & $cis host modules --format agent | Out-Null
                $report = & $cis host environment --format json | ConvertFrom-Json
                if ($report.policy -ne 'child-environment-v1' -or ($report.scopes.scope -join ',') -cne 'process,user,machine,combined' -or
                    'unavailable' -in $report.scopes.state) { throw 'Incomplete Windows environment report.' }
            }
            Assert-CisHostSnapshot $before "HE-W01 cycle $cycle"
        }
        $env:NUGET_PACKAGES = Join-Path $root 'nuget'
        $config = Join-Path $root 'NuGet.Config'
        $feed = [Security.SecurityElement]::Escape($folder)
        '<configuration><packageSources><clear/><add key="local" value="{0}"/></packageSources></configuration>' -f $feed | Set-Content $config
        foreach ($cycle in 1..3) {
            $private = Join-Path $root "tools-$cycle"
            # A missing version in the private feed must fail without leaving a registered tool.
            $PSNativeCommandUseErrorActionPreference = $false
            try {
                & $sdk tool install AndrewSpiteri.ChangeImpactStudio --version 0.0.0-missing --tool-path $private --configfile $config *> $null
                if ($LASTEXITCODE -eq 0 -or (Test-Path -LiteralPath (Join-Path $private 'cis.exe'))) {
                    throw 'Unexpected success installing the unavailable tool version.'
                }
            } finally { $PSNativeCommandUseErrorActionPreference = $true }
            Assert-CisHostSnapshot $before "HE-W03 failed install $cycle"
            foreach ($operation in 'install','update') {
                & $sdk tool $operation AndrewSpiteri.ChangeImpactStudio --version $version --tool-path $private --configfile $config | Out-Null
                Assert-CisHostSnapshot $before "HE-W03 $operation $cycle"
                & (Join-Path $private 'cis.exe') host environment --format agent | Out-Null
                Assert-CisHostSnapshot $before "HE-W03 tool launch $cycle"
            }
            & $sdk tool uninstall AndrewSpiteri.ChangeImpactStudio --tool-path $private | Out-Null
            Assert-CisHostSnapshot $before "HE-W03 uninstall $cycle"
        }
        [IO.Compression.ZipFile]::ExtractToDirectory($extension, (Join-Path $root 'vsix'))
        $extensionRoot = Join-Path $root 'vsix/extension'
        & node (Join-Path $PSScriptRoot 'test-packaged-extension.cjs') $extensionRoot $cis $repo
        Assert-CisHostSnapshot $before 'HE-W06 packaged VSIX adapter'
        if ($DisposableRunner) {
            & (Join-Path $PSScriptRoot 'test-editor-environment.ps1') -ExtensionRoot $extensionRoot -Executable $cis -Repository $repo -Root $root
            Assert-CisHostSnapshot $before 'HE-W06 isolated editor sessions'
        } else {
            Write-Host 'Local smoke only. Fresh SDK bootstrap and the real editor gate require a disposable Windows runner.'
        }
    } finally { Pop-Location }
} finally {
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = $savedFlag
    $env:NUGET_PACKAGES = $savedCache
    Assert-CisHostSnapshot $before 'packaged checks'
    $temp = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath([IO.Path]::GetTempPath()))
    if ([IO.Path]::GetDirectoryName($root) -ne $temp -or [IO.Path]::GetFileName($root) -notlike 'cis-environment-*') {
        throw 'Unexpected temporary root.'
    }
    Remove-Item -LiteralPath $root -Recurse -Force
}
