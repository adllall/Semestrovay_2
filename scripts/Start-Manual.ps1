param(
    [switch] $NoBuild,
    [ValidateRange(-1, 4)] [int] $Window = -1
)

$ErrorActionPreference = 'Stop'
$kotikiRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'Find-DotNet.ps1')
$kotikiDotNet = Get-KotikiDotNet
$kotikiServerProject = Join-Path $kotikiRoot 'src/Server/Server.csproj'
$kotikiClientProject = Join-Path $kotikiRoot 'src/Client.Maui/Client.Maui.csproj'
$kotikiClientFramework = 'net9.0-windows10.0.19041.0'
$kotikiServer = Join-Path $kotikiRoot 'src/Server/bin/Debug/net9.0/Server.dll'
$kotikiClient = Join-Path $kotikiRoot "src/Client.Maui/bin/Debug/$kotikiClientFramework/win-x64/Client.Maui.exe"

if ($Window -eq -1) {
    if (!$NoBuild) {
        & $kotikiDotNet build (Join-Path $kotikiRoot 'Kotiki.sln') --nologo
        if ($LASTEXITCODE -ne 0) { throw 'Сборка Sem2 завершилась с ошибкой.' }
    }

    if (!(Test-Path -LiteralPath $kotikiServer) -or !(Test-Path -LiteralPath $kotikiClient)) {
        throw 'Сначала соберите Kotiki.sln в конфигурации Debug.'
    }

    $shell = (Get-Command powershell.exe -CommandType Application).Source
    foreach ($number in 0..4) {
        $arguments = @('-NoLogo', '-NoProfile', '-NoExit', '-ExecutionPolicy', 'RemoteSigned',
            '-File', ('"{0}"' -f $PSCommandPath), '-Window', $number)
        Start-Process -FilePath $shell -ArgumentList $arguments -WorkingDirectory $kotikiRoot -WindowStyle Normal
    }
    return
}

if ($Window -eq 0) {
    $Host.UI.RawUI.WindowTitle = 'Sem2 — Сервер'
    Write-Host 'dotnet run --project src/Server --no-build --no-launch-profile'
    [void](Read-Host 'Нажмите Enter, чтобы запустить сервер. После появления адреса 127.0.0.1:7331 откройте клиентов по очереди')
    & $kotikiDotNet run --project $kotikiServerProject --no-build --no-launch-profile
    return
}

$Host.UI.RawUI.WindowTitle = "Sem2 — Клиент $Window"
Write-Host "dotnet run --project src/Client.Maui --framework $kotikiClientFramework --no-build --no-launch-profile"
[void](Read-Host "После запуска сервера нажмите Enter, чтобы открыть клиент $Window")
$env:DOTNET_ROOT_X64 = Split-Path -Parent $kotikiDotNet
$env:KOTIKI_HOST = '127.0.0.1'
$env:KOTIKI_PORT = '7331'
$env:KOTIKI_AUTO = '0'
foreach ($setting in 'KOTIKI_NICK', 'KOTIKI_EMAIL', 'KOTIKI_PIN') {
    [Environment]::SetEnvironmentVariable($setting, $null, 'Process')
}
& $kotikiDotNet run --project $kotikiClientProject --framework $kotikiClientFramework --no-build --no-launch-profile
