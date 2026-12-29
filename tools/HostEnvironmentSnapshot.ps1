# Keep exact values in memory only. Only the comparison outcome may leave the runner.
function Get-CisHostSnapshot {
    $values = [ordered]@{ processPath = [Environment]::GetEnvironmentVariable('PATH', 'Process') }
    if ($IsWindows) {
        $scopes = @(
            @{ hive = [Microsoft.Win32.Registry]::CurrentUser; key = 'Environment'; scope = 'user' },
            @{ hive = [Microsoft.Win32.Registry]::LocalMachine; key = 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment'; scope = 'machine' }
        )
        foreach ($scope in $scopes) {
            $key = $scope.hive.OpenSubKey($scope.key, $false)
            if ($null -eq $key) { throw "Cannot inspect $($scope.scope) environment." }
            try {
                # An absent name produces no row. Empty values still have a kind and a row.
                $names = $key.GetValueNames()
                [Array]::Sort($names, [StringComparer]::Ordinal)
                $values[$scope.scope] = @(foreach ($name in $names) {
                    [ordered]@{ name = $name; kind = [int]$key.GetValueKind($name)
                        value = $key.GetValue($name, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames) }
                })
            } finally { $key.Dispose() }
        }
    } else {
        foreach ($file in @("$HOME/.profile", "$HOME/.bashrc", "$HOME/.zshrc", "$HOME/.bash_profile", '/etc/environment', '/etc/profile')) {
            $values[$file] = if ([IO.File]::Exists($file)) { (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash } else { $null }
        }
    }
    ConvertTo-Json -InputObject $values -Depth 6 -Compress
}

function Assert-CisHostSnapshot([string]$Before, [string]$Phase) {
    if (-not [string]::Equals($Before, (Get-CisHostSnapshot), [StringComparison]::Ordinal)) {
        throw "Host environment changed during $Phase. Stop and investigate on the disposable runner."
    }
    Write-Host "Environment unchanged after $Phase."
}
