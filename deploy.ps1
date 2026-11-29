param(
    [string]$KspDir = ""
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$deployDir = Join-Path $root "deploy"
$pluginsOut = Join-Path $deployDir "GameData\KSPCoop\Plugins"
$serverOut = Join-Path $deployDir "Server"

$clientBin = Join-Path $root "src\KSPCoop.Client\bin\Release\net472"
$serverBin = Join-Path $root "src\KSPCoop.Server\bin\Release\net472"
$sharedBin = Join-Path $root "src\KSPCoop.Shared\bin\Release\net472"

$pluginTargets = @($pluginsOut)
if (-not [string]::IsNullOrWhiteSpace($KspDir) -and (Test-Path $KspDir)) {
    $pluginTargets += (Join-Path $KspDir "GameData\KSPCoop\Plugins")
}

foreach ($t in $pluginTargets) {
    New-Item -ItemType Directory -Force -Path $t | Out-Null
    Copy-Item (Join-Path $clientBin "KSPCoop.Client.dll") -Destination $t -Force
    Copy-Item (Join-Path $sharedBin "KSPCoop.Shared.dll") -Destination $t -Force
    Write-Host "Deployed client DLLs to: $t"
}

New-Item -ItemType Directory -Force -Path $serverOut | Out-Null
Copy-Item (Join-Path $serverBin "KSPCoop.Server.exe") -Destination $serverOut -Force
Copy-Item (Join-Path $sharedBin "KSPCoop.Shared.dll") -Destination $serverOut -Force
$configSource = Join-Path $root "config\KSPCoop.cfg"
if (Test-Path $configSource) {
    foreach ($target in @($serverOut, $pluginsOut)) {
        $configTarget = Join-Path $target "KSPCoop.cfg"
        if (-not (Test-Path $configTarget)) {
            Copy-Item $configSource -Destination $configTarget
        }
    }
}
Write-Host "Deployed standalone server to: $serverOut"

if (Test-Path (Join-Path $root "README.md")) {
    Copy-Item (Join-Path $root "README.md") -Destination (Join-Path $deployDir "README.md") -Force
}
if (Test-Path (Join-Path $root "README_RU.md")) {
    Copy-Item (Join-Path $root "README_RU.md") -Destination (Join-Path $deployDir "README_RU.md") -Force
}

$zipPath = Join-Path $deployDir "KSPCoop_Release.zip"
if (Test-Path $zipPath) {
    Remove-Item $zipPath -Force
}
Compress-Archive -Path (Join-Path $deployDir "*") -DestinationPath $zipPath -Force
Write-Host "Created release archive at: $zipPath"
