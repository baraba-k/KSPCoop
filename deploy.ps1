param(
    [string]$KspDir = "",
    [switch]$SkipLinux
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$deployDir = Join-Path $root "deploy"
$stageDir = Join-Path $deployDir "_stage"
$clientStage = Join-Path $stageDir "client"
$serverWinStage = Join-Path $stageDir "server-win"
$serverLinuxStage = Join-Path $stageDir "server-linux"

$clientBin = Join-Path $root "src\KSPCoop.Client\bin\Release\net472"
$serverBin = Join-Path $root "src\KSPCoop.Server\bin\Release\net472"
$sharedBin = Join-Path $root "src\KSPCoop.Shared\bin\Release\net472"
$linuxPublish = Join-Path $root "src\KSPCoop.Server\bin\Release\net8.0\linux-x64\publish"

if (Test-Path $stageDir) { Remove-Item $stageDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $clientStage, $serverWinStage, $serverLinuxStage | Out-Null

function Copy-ClientFiles([string]$targetPlugins) {
    New-Item -ItemType Directory -Force -Path $targetPlugins | Out-Null
    Copy-Item (Join-Path $clientBin "KSPCoop.Client.dll") -Destination $targetPlugins -Force
    Copy-Item (Join-Path $sharedBin "KSPCoop.Shared.dll") -Destination $targetPlugins -Force
    $cfg = Join-Path $targetPlugins "KSPCoop.cfg"
    if (-not (Test-Path $cfg)) {
        Copy-Item (Join-Path $root "config\KSPCoop.cfg") -Destination $cfg
    }
}

$clientPlugins = Join-Path $clientStage "GameData\KSPCoop\Plugins"
Copy-ClientFiles $clientPlugins
Copy-Item (Join-Path $root "README.md") -Destination $clientStage -Force
if (Test-Path (Join-Path $root "README_RU.md")) {
    Copy-Item (Join-Path $root "README_RU.md") -Destination $clientStage -Force
}
$versionSource = Join-Path $deployDir "GameData\KSPCoop\KSPCoop.version"
if (Test-Path $versionSource) {
    Copy-Item $versionSource -Destination (Join-Path $clientStage "GameData\KSPCoop\KSPCoop.version") -Force
}

Copy-Item (Join-Path $serverBin "KSPCoop.Server.exe") -Destination $serverWinStage -Force
Copy-Item (Join-Path $serverBin "KSPCoop.Server.exe.config") -Destination $serverWinStage -Force
Copy-Item (Join-Path $sharedBin "KSPCoop.Shared.dll") -Destination $serverWinStage -Force
Copy-Item (Join-Path $root "config\KSPCoop.cfg") -Destination $serverWinStage -Force
Copy-Item (Join-Path $root "README.md") -Destination $serverWinStage -Force
if (Test-Path (Join-Path $root "README_RU.md")) {
    Copy-Item (Join-Path $root "README_RU.md") -Destination $serverWinStage -Force
}

if (-not $SkipLinux) {
    if (-not (Test-Path (Join-Path $linuxPublish "KSPCoop.Server"))) {
        throw "Linux server publish not found. Run: dotnet publish src\KSPCoop.Server\KSPCoop.Server.csproj -c Release -f net8.0 -r linux-x64 --self-contained true /p:PublishSingleFile=true"
    }
    Copy-Item (Join-Path $linuxPublish "*") -Destination $serverLinuxStage -Recurse -Force
    Copy-Item (Join-Path $root "config\KSPCoop.cfg") -Destination $serverLinuxStage -Force
    Copy-Item (Join-Path $root "README.md") -Destination $serverLinuxStage -Force
    if (Test-Path (Join-Path $root "README_RU.md")) {
        Copy-Item (Join-Path $root "README_RU.md") -Destination $serverLinuxStage -Force
    }
    $startScript = @"
#!/usr/bin/env bash
set -e
cd "`$(dirname "`$0")"
chmod +x KSPCoop.Server
exec ./KSPCoop.Server "`$@"
"@
    $startScript = $startScript.Replace("`r`n", "`n")
    [System.IO.File]::WriteAllText((Join-Path $serverLinuxStage "start-server.sh"), $startScript, (New-Object System.Text.UTF8Encoding($false)))
}

# Local deploy used by the existing installer and the embedded server.
$localPlugins = Join-Path $deployDir "GameData\KSPCoop\Plugins"
Copy-ClientFiles $localPlugins
$localServer = Join-Path $deployDir "Server"
New-Item -ItemType Directory -Force -Path $localServer | Out-Null
Copy-Item (Join-Path $serverBin "KSPCoop.Server.exe") -Destination $localServer -Force
Copy-Item (Join-Path $serverBin "KSPCoop.Server.exe.config") -Destination $localServer -Force
Copy-Item (Join-Path $sharedBin "KSPCoop.Shared.dll") -Destination $localServer -Force
$localCfg = Join-Path $localServer "KSPCoop.cfg"
if (-not (Test-Path $localCfg)) {
    Copy-Item (Join-Path $root "config\KSPCoop.cfg") -Destination $localCfg
}

if (-not [string]::IsNullOrWhiteSpace($KspDir) -and (Test-Path $KspDir)) {
    $kspPlugins = Join-Path $KspDir "GameData\KSPCoop\Plugins"
    Copy-ClientFiles $kspPlugins
    Write-Host "Updated KSP client: $kspPlugins"
}

if (Test-Path (Join-Path $root "README.md")) {
    Copy-Item (Join-Path $root "README.md") -Destination $deployDir -Force
}
if (Test-Path (Join-Path $root "README_RU.md")) {
    Copy-Item (Join-Path $root "README_RU.md") -Destination $deployDir -Force
}

$clientZip = Join-Path $deployDir "KSPCoop_Client.zip"
$serverWinZip = Join-Path $deployDir "KSPCoop_Server_Windows.zip"
$serverLinuxZip = Join-Path $deployDir "KSPCoop_Server_Linux.zip"
foreach ($zip in @($clientZip, $serverWinZip, $serverLinuxZip)) {
    if (Test-Path $zip) { Remove-Item $zip -Force }
}
Compress-Archive -Path (Join-Path $clientStage "*") -DestinationPath $clientZip -Force
Compress-Archive -Path (Join-Path $serverWinStage "*") -DestinationPath $serverWinZip -Force
if (-not $SkipLinux) {
    Compress-Archive -Path (Join-Path $serverLinuxStage "*") -DestinationPath $serverLinuxZip -Force
}

Remove-Item $stageDir -Recurse -Force
Write-Host "Client archive: $clientZip"
Write-Host "Windows server archive: $serverWinZip"
if (-not $SkipLinux) { Write-Host "Linux server archive: $serverLinuxZip" }
