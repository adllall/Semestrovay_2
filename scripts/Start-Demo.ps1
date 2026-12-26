param(
    [ValidateRange(1, 65535)] [int] $TcpPort = 7331,
    [ValidateRange(1, 65535)] [int] $HttpPort = 7330,
    [switch] $NoBuild
)

$ErrorActionPreference = 'Stop'
$kotikiRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'Find-DotNet.ps1')
$kotikiDotNet = Get-KotikiDotNet
Push-Location -LiteralPath $kotikiRoot
try {
    if (-not $NoBuild) {
        & $kotikiDotNet build Kotiki.sln --nologo
        if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    }

    $kotikiServer = Join-Path $kotikiRoot 'src/Server/bin/Debug/net9.0/Server.dll'
    $kotikiClient = Join-Path $kotikiRoot 'src/Client.Maui/bin/Debug/net9.0-windows10.0.19041.0/win-x64/Client.Maui.exe'
    if (-not (Test-Path -LiteralPath $kotikiServer) -or -not (Test-Path -LiteralPath $kotikiClient)) {
        throw 'Run dotnet build Kotiki.sln first.'
    }
    $kotikiRun = New-Item -ItemType Directory -Force -Path (
        Join-Path $kotikiRoot ('.runtime/demo-' + [Guid]::NewGuid().ToString('N')))
    $kotikiPin = Join-Path $kotikiRun.FullName 'pin.txt'
    $kotikiLog = Join-Path $kotikiRun.FullName 'server.log'
    $kotikiError = Join-Path $kotikiRun.FullName 'server-error.log'
    $kotikiServerArgs = @(
        ('"{0}"' -f $kotikiServer), '--tcp-port', $TcpPort, '--http-port', $HttpPort, '--pin-file', ('"{0}"' -f $kotikiPin)
    )
    $kotikiServerProcess = Start-Process -FilePath $kotikiDotNet -ArgumentList $kotikiServerArgs -WorkingDirectory $kotikiRoot -WindowStyle Hidden -RedirectStandardOutput $kotikiLog -RedirectStandardError $kotikiError -PassThru

    $kotikiPreviousRuntime = [Environment]::GetEnvironmentVariable("DOTNET_ROOT_X64")
    $kotikiClients = @()
    $kotikiEnvNames = 'HOST', 'PORT', 'PIN', 'AUTO', 'NICK', 'EMAIL'
    $kotikiPrevious = @{}
    foreach ($kotikiKey in $kotikiEnvNames) { $kotikiPrevious[$kotikiKey] = [Environment]::GetEnvironmentVariable("KOTIKI_$kotikiKey") }
    try {
        $kotikiReady = $false
        for ($kotikiAttempt = 0; $kotikiAttempt -lt 100; $kotikiAttempt++) {
            if ($kotikiServerProcess.HasExited) { throw "Server failed. See $kotikiLog and $kotikiError." }
            if (Test-Path -LiteralPath $kotikiPin) {
                $kotikiFingerprint = (Get-Content -LiteralPath $kotikiPin -Raw).Trim()
                if ($kotikiFingerprint -match '^[A-F0-9]{64}$') {
                    $kotikiReady = $true
                    break
                }
            }
            Start-Sleep -Milliseconds 100
        }
        if (-not $kotikiReady) { throw "Server startup timed out. See $kotikiLog." }

        $env:DOTNET_ROOT_X64 = Split-Path -Parent $kotikiDotNet
        $env:KOTIKI_HOST = '127.0.0.1'
        $env:KOTIKI_PORT = [string]$TcpPort
        $env:KOTIKI_PIN = $kotikiFingerprint
        $env:KOTIKI_AUTO = '1'
        foreach ($kotikiNumber in 1..4) {
            $env:KOTIKI_NICK = "Игрок$kotikiNumber"
            $env:KOTIKI_EMAIL = "gamer$kotikiNumber@kotik.ru"
            $kotikiWindow = Start-Process -FilePath $kotikiClient -WorkingDirectory $kotikiRoot -PassThru
            $kotikiClients += $kotikiWindow
            $kotikiJoined = $false
            for ($kotikiAttempt = 0; $kotikiAttempt -lt 80; $kotikiAttempt++) {
                if ($kotikiWindow.HasExited -or $kotikiServerProcess.HasExited) { break }
                try {
                    $kotikiStatus = Invoke-RestMethod -Uri "http://127.0.0.1:$HttpPort/api/status" -TimeoutSec 1
                    if ($kotikiStatus.connected -eq $kotikiNumber) {
                        $kotikiJoined = $true
                        break
                    }
                }
                catch { }
                Start-Sleep -Milliseconds 150
            }
            if (!$kotikiJoined) { throw "Player $kotikiNumber did not connect. Server logs: $kotikiRun." }
        }
        Write-Host "Room status: http://127.0.0.1:$HttpPort/api/status"
        Write-Host 'Use the window with the Start button. Close all four windows to stop the demo server.'
        foreach ($kotikiWindow in $kotikiClients) { $kotikiWindow.WaitForExit() }
        if ($kotikiClients | Where-Object ExitCode -NE 0) {
            throw "A client exited with an error. Server logs: $kotikiRun."
        }
    }
    catch {
        foreach ($kotikiWindow in $kotikiClients) {
            if (!$kotikiWindow.HasExited) { $kotikiWindow.CloseMainWindow() | Out-Null }
        }
        throw
    }
    finally {
        foreach ($kotikiKey in $kotikiEnvNames) {
            [Environment]::SetEnvironmentVariable("KOTIKI_$kotikiKey", $kotikiPrevious[$kotikiKey])
        }
        [Environment]::SetEnvironmentVariable("DOTNET_ROOT_X64", $kotikiPreviousRuntime)
        if (-not $kotikiServerProcess.HasExited) { Stop-Process -Id $kotikiServerProcess.Id }
    }
}
finally { Pop-Location }
