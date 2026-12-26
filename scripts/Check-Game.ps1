param(
    [ValidateRange(1, 65535)] [int] $TcpPort = 17331,
    [ValidateRange(1, 65535)] [int] $HttpPort = 17330
)

$ErrorActionPreference = 'Stop'
$kotikiRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'Find-DotNet.ps1')
$kotikiDotNet = Get-KotikiDotNet
$kotikiServer = Join-Path $kotikiRoot 'src/Server/bin/Debug/net9.0/Server.dll'
$kotikiCheck = Join-Path $kotikiRoot 'tests/Kotiki.Check/bin/Debug/net9.0/Kotiki.Check.dll'
if (-not (Test-Path -LiteralPath $kotikiServer) -or -not (Test-Path -LiteralPath $kotikiCheck)) {
    throw 'Run dotnet build Kotiki.sln first.'
}
$kotikiRun = New-Item -ItemType Directory -Force -Path (
    Join-Path $kotikiRoot ('.runtime/check-' + [Guid]::NewGuid().ToString('N')))
$kotikiPin = Join-Path $kotikiRun.FullName 'pin.txt'
$kotikiLog = Join-Path $kotikiRun.FullName 'server.log'
$kotikiError = Join-Path $kotikiRun.FullName 'server-error.log'
$kotikiServerArgs = @(
    ('"{0}"' -f $kotikiServer), '--tcp-port', $TcpPort, '--http-port', $HttpPort, '--pin-file', ('"{0}"' -f $kotikiPin)
)
$kotikiProcess = Start-Process -FilePath $kotikiDotNet -ArgumentList $kotikiServerArgs -WorkingDirectory $kotikiRoot -WindowStyle Hidden -RedirectStandardOutput $kotikiLog -RedirectStandardError $kotikiError -PassThru
try {
    for ($kotikiAttempt = 0; $kotikiAttempt -lt 100; $kotikiAttempt++) {
        if ($kotikiProcess.HasExited) { throw "Server failed. See $kotikiLog and $kotikiError." }
        if (Test-Path -LiteralPath $kotikiPin) {
            try {
                $kotikiStatus = Invoke-RestMethod -Uri "http://127.0.0.1:$HttpPort/api/status" -TimeoutSec 1
                if ($kotikiStatus.seats -eq 4) { break }
            }
            catch { }
        }
        Start-Sleep -Milliseconds 100
    }
    if ($kotikiAttempt -eq 100) { throw "Server startup timed out. See $kotikiLog." }
    & $kotikiDotNet $kotikiCheck $TcpPort $kotikiPin $HttpPort
    if ($LASTEXITCODE -ne 0) { throw "Integration check failed. See $kotikiLog and $kotikiError." }
}
finally {
    if (-not $kotikiProcess.HasExited) { Stop-Process -Id $kotikiProcess.Id }
}
