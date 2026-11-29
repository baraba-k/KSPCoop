# KSPCoop - кооперативный мультиплеер для Kerbal Space Program

[English version (README.md)](README.md)

**KSPCoop** - мод для совместного прохождения карьеры в Kerbal Space Program по локальной сети или через интернет.

## Основные возможности

- **Совместная карьера**: средства, наука, репутация, технологии, уровни зданий КЦ, активные контракты и достижения.
- **Встроенный и выделенный сервер**: хост прямо из игры по `F10` или отдельный сервер для Windows и Linux.
- **Синхронизация кораблей и мира**: орбитальные траектории, физические пузыри рядом с игроком, стыковки, расстыковки, крушения и возврат кораблей.
- **Совместное управление**: роли Pilot, Co-Pilot, Engineer и Observer на одном корабле.
- **Согласованный варп**: голосование за ускорение времени и мгновенный сброс до 1x в экстренных случаях.
- **Защита от рассинхрона и гриферства**: проверка протокола и DLC, блокировка занятой стартовой площадки, защита чужих кораблей от удаления.
- **Полная локализация**: русский, английский, испанский, немецкий, французский, итальянский, японский, упрощённый китайский и бразильский португальский.
- **Автообновление**: клиент проверяет GitHub из окна F10, сервер автоматически проверяет и устанавливает обновления.

---

## Загрузки

В каждом релизе три отдельных архива:

| Архив | Назначение |
| --- | --- |
| `KSPCoop_Client.zip` | Клиентский мод и встроенный хост |
| `KSPCoop_Server_Windows.zip` | Отдельный сервер для Windows |
| `KSPCoop_Server_Linux.zip` | Автономный сервер для Linux x64 |

Скачать последние файлы: [**Releases**](https://github.com/baraba-k/KSPCoop/releases/latest).

---

## Установка клиента

1. Скачайте `KSPCoop_Client.zip`.
2. Распакуйте папку `GameData` в корневую папку Kerbal Space Program:
   ```text
   <Папка KSP>/GameData/KSPCoop/Plugins/KSPCoop.Client.dll
   <Папка KSP>/GameData/KSPCoop/Plugins/KSPCoop.Shared.dll
   ```
3. Запустите KSP и нажмите **`F10`**, чтобы открыть или скрыть окно мода.

---

## Выделенный сервер

### Windows

1. Распакуйте `KSPCoop_Server_Windows.zip` в отдельную папку.
2. При необходимости измените `KSPCoop.cfg`.
3. Запустите `KSPCoop.Server.exe`.

### Linux

1. Распакуйте `KSPCoop_Server_Linux.zip` в отдельную папку.
2. Выполните:
   ```bash
   chmod +x start-server.sh KSPCoop.Server
   ./start-server.sh
   ```
3. Сервер автономный, отдельный .NET устанавливать не нужно.

Состояние сервера хранится в `coop_server_state.dat` рядом с исполняемым файлом. Встроенный хост использует тот же формат конфигурации.

### Автообновление сервера

Секция `[update]` в `KSPCoop.cfg`:

```ini
[update]
auto = true
checkHours = 6
repo = baraba-k/KSPCoop
```

Если доступен новый релиз, сервер скачивает нужный архив для Windows или Linux, подготавливает его и перезапускается через вспомогательный скрипт. Рабочий конфиг и сохранённое состояние сохраняются.

---

## Как играть вместе

### Хост из игры

1. Загрузите карьеру и нажмите **`F10`**.
2. Откройте вкладку **Сеть**, выберите **Создать сервер**, укажите ник и пароль.
3. Нажмите **Создать сервер (Открыть для сети)** и передайте другу IP и порт (по умолчанию `25565`).

### Подключение к другу

1. Нажмите **`F10`** и откройте вкладку **Сеть**.
2. Выберите **Подключиться**, укажите IP, порт и пароль.
3. Нажмите **Подключиться к серверу**.

Для игры через интернет откройте TCP-порт `25565` или используйте Radmin VPN, ZeroTier либо Tailscale.

---

## Сборка из исходников

### Клиент и сервер Windows

Нужны Windows, .NET Framework 4.7.2, Visual Studio 2019+ / MSBuild и файлы KSP.

```powershell
msbuild src\KSPCoop.Shared\KSPCoop.Shared.csproj /p:Configuration=Release /p:TargetFramework=net472
msbuild src\KSPCoop.Server\KSPCoop.Server.csproj /p:Configuration=Release /p:TargetFramework=net472
msbuild src\KSPCoop.Client\KSPCoop.Client.csproj /p:Configuration=Release
msbuild src\KSPCoop.Tests\KSPCoop.Tests.csproj /p:Configuration=Release

.\src\KSPCoop.Tests\bin\Release\net472\KSPCoop.Tests.exe
```

### Сервер Linux

Нужен .NET 8 SDK:

```powershell
dotnet publish src\KSPCoop.Server\KSPCoop.Server.csproj `
  -c Release -f net8.0 -r linux-x64 --self-contained true `
  /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true
```

Затем соберите все три архива:

```powershell
.\deploy.ps1 -KspDir "C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program"
```

Архитектура описана в [ARCHITECTURE.md](ARCHITECTURE.md). Проект распространяется по [лицензии MIT](LICENSE).
