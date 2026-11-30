# KSPCoop

**Кооперативный мультиплеер для Kerbal Space Program в режимах Career и Sandbox.**  
Хост запускается прямо из игры или отдельным сервером; играть можно по локальной сети или через интернет.

[English version](README.md) · [Документация](https://github.com/baraba-k/KSPCoop/wiki) · [Релизы](https://github.com/baraba-k/KSPCoop/releases/latest) · [Совместимость с модами](https://github.com/baraba-k/KSPCoop/blob/main/MOD_COMPATIBILITY.md)

---

## Что нужно

- Kerbal Space Program **1.12.x** (Windows).
- **Одинаковые версия KSP, DLC и моды** у всех игроков. Разные версии модов — самая частая причина пропавших кораблей и деталей.
- Для игры через интернет: TCP-порт хоста (по умолчанию `25565`) должен быть доступен снаружи, либо используйте Radmin VPN, ZeroTier или Tailscale.
- Аккаунт и центральный сервис не нужны: один игрок хостит, остальные подключаются к нему.

---

## Установка клиента (5 минут)

1. Откройте [Releases](https://github.com/baraba-k/KSPCoop/releases/latest) и скачайте `KSPCoop_Client.zip`.
2. Распакуйте папку `GameData` в корневую папку Kerbal Space Program.
3. Проверьте, что файлы на месте:
   ```text
   <KSP>/GameData/KSPCoop/Plugins/KSPCoop.Client.dll
   <KSP>/GameData/KSPCoop/Plugins/KSPCoop.Shared.dll
   ```
4. Запустите KSP и нажмите **F10**.

В этом же архиве есть встроенный хост. Отдельный сервер для игры с другом по локальной сети **не нужен**.

---

## Как играть с другом

### Хост

1. Загрузите сохранение **Career** или **Sandbox**.
2. Нажмите **F10** → **Сеть**.
3. Выберите **Создать сервер**, укажите ник и при желании пароль.
4. Нажмите **Создать сервер (Открыть для сети)**.
5. Передайте другу свой IP и порт (по умолчанию `25565`).

### Подключение

1. Нажмите **F10** → **Сеть**.
2. Выберите **Подключиться**.
3. Укажите IP хоста, порт и пароль.
4. Нажмите **Подключиться к серверу**.

Если хост в Sandbox, подключение из главного меню создаст Sandbox-сессию. Если хост в Career — Career-сессию. Смешивать Career и Sandbox в одной сессии нельзя.

### Игра через интернет

- Пробросьте **TCP 25565** на роутере хоста, либо
- используйте частную сеть Radmin VPN, ZeroTier или Tailscale.
- UDP пробрасывать не нужно: KSPCoop работает по TCP.

---

## Что синхронизируется

- Корабли, детали, орбиты, ступени, стыковка/расстыковка, EVA, ремонт, ресурсы и научные модули.
- Career: средства, наука, репутация, дерево технологий, здания КЦ, контракты и достижения.
- Sandbox: корабли, детали, ресурсы, научные модули, authority и взаимодействие.
- Роли на одном корабле: Pilot, Co-Pilot, Engineer, Observer.
- Варп по согласованию с экстренным сбросом до 1x.
- Чат, список игроков, пинг, автопереподключение и администрирование сервера.
- Научные subject и прогресс параметров контрактов.
- Ресурсы каждой детали, включая Ore, Metal, RocketParts и ресурсы модов.

---

## Управление

| Клавиша / UI | Действие |
| --- | --- |
| **F10** | Открыть или закрыть окно KSPCoop |
| Вкладка **Сеть** | Хостинг, подключение, чат, список игроков, автопереподключение |
| Вкладка **CoPilot** | Сесть на чужой корабль как Co-Pilot, Engineer или Observer |
| Вкладка **Карьера** | Состояние карьеры и отправка snapshot |
| **Alt + . / Alt + ,** | Физический варп (с ограничениями кооператива) |

---

## Выделенный сервер

Нужен, если хост должен работать без запущенного KSP.

- Windows: `KSPCoop_Server_Windows.zip` → `KSPCoop.Server.exe`.
- Linux: `KSPCoop_Server_Linux.zip` → `./start-server.sh`.
- Linux-сборка автономная, отдельный .NET устанавливать не нужно.
- Сервер хранит `coop_server_state.dat` и читает `KSPCoop.cfg`.

Полная инструкция, все настройки, systemd, бэкапы, обновления и администрирование:
**[Server](https://github.com/baraba-k/KSPCoop/wiki/Server)** · **[Configuration](https://github.com/baraba-k/KSPCoop/wiki/Configuration)**.

---

## Если что-то не работает

| Проблема | Что проверить |
| --- | --- |
| Не подключается | IP, TCP-порт, сервер запущен, версии протокола совпадают |
| `Incompatible mod version` | Обновите **и клиент, и сервер** |
| Не видно корабль друга | Одинаковые KSP, DLC и моды; нет ли отсутствующих деталей |
| Career/Sandbox mismatch | У хоста и клиента должен быть один режим |
| Рывки и rubber-banding | Уменьшите `sync.activeSendHz`, проверьте пинг и потери пакетов |
| Сервер не стартует | Смотрите консоль и `KSPCoop.cfg`; порт не занят |

Подробнее: **[Troubleshooting](https://github.com/baraba-k/KSPCoop/wiki/Troubleshooting)**.

---

## Документация

| Страница | Содержание |
| --- | --- |
| [Documentation](https://github.com/baraba-k/KSPCoop/wiki) | Оглавление документации |
| [Server](https://github.com/baraba-k/KSPCoop/wiki/Server) | Сервер, порты, systemd, бэкапы, админ-команды |
| [Configuration](https://github.com/baraba-k/KSPCoop/wiki/Configuration) | Все ключи конфига, типы, значения по умолчанию |
| [Architecture](https://github.com/baraba-k/KSPCoop/wiki/Architecture) | Сеть, authority, синхронизация, хранение |
| [Troubleshooting](https://github.com/baraba-k/KSPCoop/wiki/Troubleshooting) | Симптомы и решения |
| [Development](https://github.com/baraba-k/KSPCoop/wiki/Development) | Сборка, тесты и релизы |
| [Mod API](https://github.com/baraba-k/KSPCoop/wiki/Mod-API) | `CoopKspApi` для других модов |
| [MOD_COMPATIBILITY.md](https://github.com/baraba-k/KSPCoop/blob/main/MOD_COMPATIBILITY.md) | Проверенные, best-effort и неподдерживаемые моды |

---

## Статус проекта

KSPCoop — открытый community-проект. Он не связан с Squad, Private Division или Intercept Games. Kerbal Space Program — товарный знак соответствующих владельцев.

Лицензия: [MIT](LICENSE).
