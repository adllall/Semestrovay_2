function Get-KotikiDotNet {
    $candidates = @(Join-Path $env:ProgramFiles 'dotnet\dotnet.exe')
    $candidates += @(Get-Command dotnet.exe -CommandType Application -All -ErrorAction SilentlyContinue |
        Select-Object -ExpandProperty Source)

    foreach ($candidate in ($candidates | Select-Object -Unique)) {
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            $sdks = & $candidate --list-sdks
            if ($LASTEXITCODE -eq 0 -and ($sdks -match '^9\.0\.\d+ \[')) {
                return $candidate
            }
        }
    }

    throw '.NET 9 SDK was not found. Install .NET 9 SDK and the maui-windows workload.'
}
