$targets = @(
    "C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program\GameData\KSPCoop\Plugins",
    "C:\Users\kiril\Desktop\KSPCoop\GameData\KSPCoop\Plugins",
    "c:\Users\kiril\Downloads\ksp\deploy\GameData\KSPCoop\Plugins"
)

foreach ($t in $targets) {
    if (-not (Test-Path $t)) {
        New-Item -ItemType Directory -Force -Path $t | Out-Null
    }
    Copy-Item "c:\Users\kiril\Downloads\ksp\src\KSPCoop.Client\bin\Release\net472\KSPCoop.Client.dll" -Destination $t -Force
    Copy-Item "c:\Users\kiril\Downloads\ksp\src\KSPCoop.Client\bin\Release\net472\KSPCoop.Client.pdb" -Destination $t -Force
    Copy-Item "c:\Users\kiril\Downloads\ksp\src\KSPCoop.Shared\bin\Release\net472\KSPCoop.Shared.dll" -Destination $t -Force
    Copy-Item "c:\Users\kiril\Downloads\ksp\src\KSPCoop.Shared\bin\Release\net472\KSPCoop.Shared.pdb" -Destination $t -Force
    Write-Host "Deployed client DLLs to: $t"
}

$serverTargets = @(
    "C:\Users\kiril\Desktop\KSPCoop\Server",
    "c:\Users\kiril\Downloads\ksp\deploy\Server"
)

foreach ($st in $serverTargets) {
    if (-not (Test-Path $st)) {
        New-Item -ItemType Directory -Force -Path $st | Out-Null
    }
    Copy-Item "c:\Users\kiril\Downloads\ksp\src\KSPCoop.Server\bin\Release\net472\KSPCoop.Server.exe" -Destination $st -Force
    Copy-Item "c:\Users\kiril\Downloads\ksp\src\KSPCoop.Server\bin\Release\net472\KSPCoop.Server.pdb" -Destination $st -Force
    Copy-Item "c:\Users\kiril\Downloads\ksp\src\KSPCoop.Shared\bin\Release\net472\KSPCoop.Shared.dll" -Destination $st -Force
    Copy-Item "c:\Users\kiril\Downloads\ksp\src\KSPCoop.Shared\bin\Release\net472\KSPCoop.Shared.pdb" -Destination $st -Force
    Write-Host "Deployed standalone server to: $st"
}

$readmeContent = @"
================================================================================
           KSP CAREER CO-OP MULTIPLAYER (v1.12.5) - ИНСТРУКЦИЯ ПО УСТАНОВКЕ
================================================================================

1. УСТАНОВКА КЛИЕНТА (ИГРОКАМ):
   - Папку "GameData\KSPCoop" скопируйте в корневую папку игры:
     "Kerbal Space Program\GameData\"
   - В итоге путь к DLL должен выглядеть так:
     "Kerbal Space Program\GameData\KSPCoop\Plugins\KSPCoop.Client.dll"
     "Kerbal Space Program\GameData\KSPCoop\Plugins\KSPCoop.Shared.dll"

2. ВХОД В СЕТЕВУЮ ИГРУ:
   - Запустите KSP и откройте/создайте сохранение Карьеры (или Науки / Песочницы).
   - В правом верхнем углу (или по нажатию F11) появится окно мода "KSP Co-op".
   - Хост может запустить сервер прямо из игры (кнопка "Запустить сервер в игре") 
     или через отдельную консоль из папки "Server\KSPCoop.Server.exe".
   - Друг вводит IP хоста (или Radmin VPN / Hamachi / Локальный IP), порт (по умолчанию 9050) и ник, 
     затем нажимает "Подключиться".

3. СОВМЕСТНОЕ УПРАВЛЕНИЕ (ВТОРОЙ ПИЛОТ):
   - Во вкладке "Экипаж / Ко-пилот" выберите корабль друга и роль:
     * 2-й пилот: полное управление осями (крен, тангаж, рыскание, тяга, SAS, RCS, шасси, свет, тормоза).
     * Инженер: управление ступенями, группами действий (Action Groups), шасси, светом.
     * Зритель: свободная камера вокруг корабля без вмешательства в управление.

4. ОСНОВНЫЕ УЛУЧШЕНИЯ И ФИКСЫ:
   - Радиус симуляции и физики расширен до 100 км.
   - Плавное руление без перегрузок (Dead Reckoning) и авто-отстрел стартовых мачт (Launch Clamps).
   - Синхронизация зданий KSC, науки, контрактов и деталей кораблей без рассинхрона.
   - Защита от случайного удаления кораблей при спавне на стартовом столе.
================================================================================
"@

$readmeDesktop = "C:\Users\kiril\Desktop\KSPCoop\README_ИНСТРУКЦИЯ.txt"
$readmeDeploy = "c:\Users\kiril\Downloads\ksp\deploy\README_ИНСТРУКЦИЯ.txt"
Set-Content -Path $readmeDesktop -Value $readmeContent -Encoding UTF8
Set-Content -Path $readmeDeploy -Value $readmeContent -Encoding UTF8
Write-Host "Created README at $readmeDesktop"

# Create a single ZIP archive on Desktop for easy sharing with a friend
$zipPath = "C:\Users\kiril\Desktop\KSPCoop_Release.zip"
if (Test-Path $zipPath) {
    Remove-Item $zipPath -Force
}
Compress-Archive -Path "C:\Users\kiril\Desktop\KSPCoop\*" -DestinationPath $zipPath -Force
Write-Host "Created ZIP archive at: $zipPath"

Write-Host "ALL DEPLOYMENTS COMPLETE!"
