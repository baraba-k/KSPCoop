using System;
using System.Collections.Generic;
using KSPCoop.Shared;

namespace KSPCoop.Client
{
    /// <summary>
    /// Multi-language localization provider supporting all official KSP languages.
    /// Detects KSP.Localization.Localizer.CurrentLanguage or falls back to English.
    /// </summary>
    public static partial class CoopL10n
    {
        private static readonly Dictionary<string, Dictionary<string, string>> Translations = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        static CoopL10n()
        {
            InitTranslations();
        }

        public static string CurrentLanguageCode
        {
            get
            {
                try
                {
                    string lang = KSP.Localization.Localizer.CurrentLanguage;
                    if (!string.IsNullOrEmpty(lang))
                    {
                        lang = lang.Trim().ToLowerInvariant();
                        if (lang.StartsWith("ru")) return "ru";
                        if (lang.StartsWith("es")) return "es-es";
                        if (lang.StartsWith("de")) return "de-de";
                        if (lang.StartsWith("fr")) return "fr-fr";
                        if (lang.StartsWith("it")) return "it-it";
                        if (lang.StartsWith("ja")) return "ja";
                        if (lang.StartsWith("zh")) return "zh-cn";
                        if (lang.StartsWith("pt")) return "pt-br";
                        if (lang.StartsWith("en")) return "en-us";
                        return lang;
                    }
                }
                catch
                {
                }
                return "en-us";
            }
        }

        public static string Tr(string key)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;

            string lang = CurrentLanguageCode;
            if (Translations.TryGetValue(lang, out var dict) && dict.TryGetValue(key, out var val))
            {
                return val;
            }

            if (Translations.TryGetValue("en-us", out var enDict) && enDict.TryGetValue(key, out var enVal))
            {
                return enVal;
            }

            return key;
        }

        public static string Tr(string key, params object[] args)
        {
            string template = Tr(key);
            if (args == null || args.Length == 0) return template;
            try
            {
                return string.Format(template, args);
            }
            catch
            {
                return template;
            }
        }

        public static string RoleName(CoPilotRole role)
        {
            switch (role)
            {
                case CoPilotRole.Pilot: return Tr("ROLE_PILOT");
                case CoPilotRole.CoPilot: return Tr("ROLE_COPILOT");
                case CoPilotRole.Engineer: return Tr("ROLE_ENGINEER");
                case CoPilotRole.Observer: return Tr("ROLE_OBSERVER");
                default: return role.ToString();
            }
        }

        public static string ActionName(DiscreteVesselAction action)
        {
            switch (action)
            {
                case DiscreteVesselAction.Stage: return Tr("ACTION_STAGE");
                case DiscreteVesselAction.ToggleSAS: return Tr("ACTION_TOGGLE_SAS");
                case DiscreteVesselAction.ToggleRCS: return Tr("ACTION_TOGGLE_RCS");
                case DiscreteVesselAction.ToggleGear: return Tr("ACTION_TOGGLE_GEAR");
                case DiscreteVesselAction.ToggleLights: return Tr("ACTION_TOGGLE_LIGHTS");
                case DiscreteVesselAction.ToggleBrakes: return Tr("ACTION_TOGGLE_BRAKES");
                case DiscreteVesselAction.ActionGroup: return Tr("ACTION_GROUP");
                case DiscreteVesselAction.SetSASMode: return Tr("ACTION_SET_SAS_MODE");
                default: return action.ToString();
            }
        }

        public static string VesselTypeName(VesselType type)
        {
            switch (type)
            {
                case VesselType.Debris: return Tr("VESSEL_DEBRIS");
                case VesselType.SpaceObject: return Tr("VESSEL_SPACEOBJECT");
                case VesselType.Probe: return Tr("VESSEL_PROBE");
                case VesselType.Relay: return Tr("VESSEL_RELAY");
                case VesselType.Rover: return Tr("VESSEL_ROVER");
                case VesselType.Lander: return Tr("VESSEL_LANDER");
                case VesselType.Ship: return Tr("VESSEL_SHIP");
                case VesselType.Plane: return Tr("VESSEL_PLANE");
                case VesselType.Station: return Tr("VESSEL_STATION");
                case VesselType.Base: return Tr("VESSEL_BASE");
                case VesselType.EVA: return Tr("VESSEL_EVA");
                case VesselType.Flag: return Tr("VESSEL_FLAG");
                case VesselType.DeployedScienceController: return Tr("VESSEL_DEPLOYED_SCIENCE");
                case VesselType.DeployedSciencePart: return Tr("VESSEL_DEPLOYED_SCIENCE_PART");
                case VesselType.DroppedPart: return Tr("VESSEL_DROPPED_PART");
                case VesselType.DeployedGroundPart: return Tr("VESSEL_DEPLOYED_GROUND_PART");
                default: return Tr("VESSEL_UNKNOWN");
            }
        }

        public static string SceneName(string scene)
        {
            if (string.IsNullOrEmpty(scene)) return Tr("SCENE_UNKNOWN");
            switch (scene.Trim().ToLowerInvariant())
            {
                case "flight": return Tr("SCENE_FLIGHT");
                case "spacecenter": return Tr("SCENE_SPACECENTER");
                case "trackstation": return Tr("SCENE_TRACKSTATION");
                case "editor":
                case "vab":
                case "sph": return Tr("SCENE_EDITOR");
                case "mainmenu": return Tr("SCENE_MAINMENU");
                case "loading":
                case "loadingbuffer": return Tr("SCENE_LOADING");
                default: return Tr("SCENE_UNKNOWN");
            }
        }

        private static void Add(string lang, string key, string value)
        {
            if (!Translations.TryGetValue(lang, out var dict))
            {
                dict = new Dictionary<string, string>(StringComparer.Ordinal);
                Translations[lang] = dict;
            }
            dict[key] = value;
        }

        private static void InitTranslations()
        {
            // === ENGLISH (Default) ===
            string l = "en-us";
            Add(l, "TAB_NETWORK", "Network");
            Add(l, "TAB_CAREER", "Career");
            Add(l, "TAB_COPILOT", "Crew");
            Add(l, "TAB_UNIVERSE", "Universe");
            Add(l, "NET_MODE_HOST", "Host Server");
            Add(l, "NET_MODE_JOIN", "Connect");
            Add(l, "STATUS_NOT_CONNECTED", "Not connected");
            Add(l, "STATUS_DISCONNECTED", "Disconnected");
            Add(l, "STATUS_CONNECTING", "Connecting...");
            Add(l, "STATUS_SERVER_STOPPED", "Server stopped");
            Add(l, "YOUR_NICKNAME", "Your nickname:");
            Add(l, "HOST_IP_LABEL", "Server IP (0.0.0.0 = listen all):");
            Add(l, "PORT_LABEL", "Port (default 25565):");
            Add(l, "PASSWORD_OPTIONAL", "Password (optional, can be empty):");
            Add(l, "PASSWORD_JOIN", "Password (if required):");
            Add(l, "JOIN_IP_LABEL", "Server IP address:");
            Add(l, "BTN_START_SERVER", "Start Server (Open to Network)");
            Add(l, "BTN_STOP_SERVER", "Stop Server");
            Add(l, "BTN_CONNECT", "Connect to Server");
            Add(l, "BTN_DISCONNECT", "Disconnect");
            Add(l, "SERVER_RUNNING_INGAME", "<b>Server is running directly in game!</b>");
            Add(l, "SERVER_INFO", "Port: <b>{0}</b> | Password: {1}");
            Add(l, "YES", "Yes");
            Add(l, "NO", "No");
            Add(l, "FRIEND_IPS", "IP addresses for friend to connect:");
            Add(l, "CONNECTED_TO", "Connected to {0}:{1}");
            Add(l, "COOP_SAVES", "Cooperative saves:");
            Add(l, "PLAYERS_ON_SERVER", "Players on server ({0}):");
            Add(l, "PLAYERS_IN_SESSION", "Players in session ({0}):");
            Add(l, "CAREER_FUNDS", "Funds: {0:N0}");
            Add(l, "CAREER_SCIENCE", "Science: {0:N1}");
            Add(l, "CAREER_REPUTATION", "Reputation: {0:N0}");
            Add(l, "CAREER_REVISION", "Career Revision: {0}");
            Add(l, "BTN_CHECK_SYNC", "Verify sync (Checksum)");
            Add(l, "BTN_SEND_CAREER", "Send career snapshot to server");
            Add(l, "CREW_NOT_CONNECTED", "Connect to a server or start a host to see friends' vessels and manage crew roles.");
            Add(l, "OTHER_VESSELS_HEADER", "<b>Other players' vessels:</b>");
            Add(l, "NO_OTHER_VESSELS", "No other players are currently flying vessels.");
            Add(l, "FLYING_VESSEL", "<b>{0}</b> is flying: {1}");
            Add(l, "ROLE_PILOT", "Pilot");
            Add(l, "ROLE_COPILOT", "Co-Pilot");
            Add(l, "ROLE_ENGINEER", "Engineer");
            Add(l, "ROLE_OBSERVER", "Observer");
            Add(l, "CURRENT_ACTIVE_VESSEL", "Current active vessel: <b>{0}</b>");
            Add(l, "YOUR_ROLE", "Your role: <b>{0}</b>");
            Add(l, "MODE_MAIN_PILOT", "<color=green>Mode: You are piloting the vessel (Main Pilot)</color>");
            Add(l, "MODE_CREW_MEMBER", "<color=yellow>Mode: You are in a friend's vessel crew</color>");
            Add(l, "CHANGE_ROLE_HEADER", "Change role on current vessel:");
            Add(l, "CREW_COMMANDS", "Crew commands:");
            Add(l, "CMD_GEAR", "Gear");
            Add(l, "CMD_LIGHTS", "Lights");
            Add(l, "CMD_BRAKES", "Brakes");
            Add(l, "CMD_STAGE", "STAGE");
            Add(l, "BTN_BOARD_COPILOT", "Board as Co-Pilot");
            Add(l, "BTN_BOARD_ENGINEER", "Board as Engineer");
            Add(l, "BTN_BOARD_OBSERVER", "Observer");
            Add(l, "MY_VESSELS_HEADER", "<b>My vessels:</b>");
            Add(l, "BTN_RETURN_MY_VESSEL", "Return to my vessel");
            Add(l, "NO_MY_VESSELS", "No other own vessels.");
            Add(l, "WARP_VOTE_TITLE", "<b>Warp Request: Player {0} -> {1:N0}x</b>");
            Add(l, "WARP_VOTES", "Votes: {0} / {1}");
            Add(l, "WARP_ACCEPT", "Accept [Y]");
            Add(l, "WARP_DECLINE", "Decline [N]");
            Add(l, "PAUSE_LOCAL_WARNING", "<color=yellow>[Co-op] Pause is local only - server time continues to advance.</color>");
            Add(l, "LAUNCH_BLOCKED_TITLE", "<color=red><b>[Co-op] LAUNCH BLOCKED!</b></color> Launch site is occupied: <b>{0}</b>");
            Add(l, "LAUNCH_BLOCKED_SUB", "Wait for the player to launch or clear the launch site.");
            Add(l, "WINDOW_FOOTER_TOGGLE", "Hide / show window: [F10]");
            Add(l, "STATUS_PREFIX", "Status: {0}");
            Add(l, "MOD_VERSION_LABEL", "Mod version: v{0}");
            Add(l, "BTN_CHECK_UPDATES", "Check for updates");
            Add(l, "BTN_UPDATE_AVAILABLE", "Update available {0} - Download and restart KSP");
            Add(l, "MSG_CREW_CRASHED", "[Co-op] Crew vessel has crashed!");
            Add(l, "MSG_CREW_RECOVERED", "[Co-op] Crew vessel recovered. Returning to Space Center...");
            Add(l, "MSG_JOINED_OBSERVER", "[Co-op] You switched to friend's vessel in spectator mode (Observer).");
            Add(l, "MSG_DISCONNECTED_PREFIX", "[Co-op] Disconnected: {0}");
            Add(l, "MSG_LOST_CONNECTION", "[Co-op] Connection to server lost. Returning to main menu...");
            Add(l, "MSG_LOW_FPS", "[Co-op] Low physics FPS near another player - movement may stutter.");
            Add(l, "MSG_SERVER_STARTED", "[Co-op] Server started! Port: {0}");
            Add(l, "MSG_CONNECT_ERROR", "[Co-op] Connection error: {0}");
            Add(l, "MSG_DOCKING_COMPLETE", "[Co-op] Docking complete! Vessels merged into a single crew.");
            Add(l, "MSG_VESSEL_TOO_LARGE", "[Co-op] Vessel '{0}' is too large to transmit ({1} MB).");
            Add(l, "MSG_VESSEL_APPEARED", "[Co-op] Vessel appeared: {0}");
            Add(l, "MSG_CANNOT_RECOVER_REMOTE", "[Co-op] You cannot recover another player's vessel!");
            Add(l, "MSG_VESSEL_SYNCING", "[Co-op] Vessel is still syncing. Please wait a few seconds...");
            Add(l, "MSG_BOARDED_VESSEL", "[Co-op] You boarded vessel {0} (Role: {1})");
            Add(l, "MSG_LOADING_CREW_VESSEL", "[Co-op] Loading crew vessel...");
            Add(l, "MSG_ATMO_WARP_BLOCKED", "[Co-op] Standard warp is unavailable in atmosphere! Use physics warp (Alt + .)");
            Add(l, "MSG_VOTED_YES", "[Co-op] You voted YES to warp.");
            Add(l, "MSG_VOTED_NO", "[Co-op] You declined the warp.");
            Add(l, "MSG_WARP_REJECTED", "[Co-op] Warp request rejected: {0}!");
            Add(l, "MSG_WARP_STARTED", "[Co-op] Time warp -> {0:N0}x");
            Add(l, "MSG_WARP_DECLINED_ALL", "[Co-op] Time warp request declined.");
            Add(l, "MSG_TIME_DRIFT", "[Co-op] Your time drifted by {0:F0} s from server (pause). Will resync upon entering Space Center.");
            Add(l, "MSG_WARP_PROPOSAL", "[Co-op] Warp request: Player {0} proposes {1:N0}x! [Y] - Yes, [N] - No.");
            Add(l, "MSG_MILESTONE", "[Co-op] Milestone: {0}");
            Add(l, "MSG_CHECKSUM_SENT", "[Co-op] Checksum verification sent...");
            Add(l, "MSG_CAREER_SENT", "[Co-op] Local career snapshot sent.");

            // === RUSSIAN ===
            l = "ru";
            Add(l, "TAB_NETWORK", "Сеть");
            Add(l, "TAB_CAREER", "Карьера");
            Add(l, "TAB_COPILOT", "Экипаж");
            Add(l, "TAB_UNIVERSE", "Мир");
            Add(l, "NET_MODE_HOST", "Создать сервер");
            Add(l, "NET_MODE_JOIN", "Подключиться");
            Add(l, "STATUS_NOT_CONNECTED", "Не подключено");
            Add(l, "STATUS_DISCONNECTED", "Отключено");
            Add(l, "STATUS_CONNECTING", "Подключение...");
            Add(l, "STATUS_SERVER_STOPPED", "Сервер остановлен");
            Add(l, "YOUR_NICKNAME", "Ваш ник:");
            Add(l, "HOST_IP_LABEL", "IP сервера (0.0.0.0 = слушать все сети):");
            Add(l, "PORT_LABEL", "Порт (по умолчанию 25565):");
            Add(l, "PASSWORD_OPTIONAL", "Пароль (опционально, можно пустым):");
            Add(l, "PASSWORD_JOIN", "Пароль (если установлен на сервере):");
            Add(l, "JOIN_IP_LABEL", "IP-адрес сервера:");
            Add(l, "BTN_START_SERVER", "Создать сервер (Открыть для сети)");
            Add(l, "BTN_STOP_SERVER", "Остановить сервер");
            Add(l, "BTN_CONNECT", "Подключиться к серверу");
            Add(l, "BTN_DISCONNECT", "Отключиться");
            Add(l, "SERVER_RUNNING_INGAME", "<b>Сервер запущен прямо в игре!</b>");
            Add(l, "SERVER_INFO", "Порт: <b>{0}</b> | Пароль: {1}");
            Add(l, "YES", "Да");
            Add(l, "NO", "Нет");
            Add(l, "FRIEND_IPS", "IP-адреса для подключения друга:");
            Add(l, "CONNECTED_TO", "Подключено к {0}:{1}");
            Add(l, "COOP_SAVES", "Кооперативные сохранения:");
            Add(l, "PLAYERS_ON_SERVER", "Игроки на сервере ({0}):");
            Add(l, "PLAYERS_IN_SESSION", "Игроки в сессии ({0}):");
            Add(l, "CAREER_FUNDS", "Средства (Funds): {0:N0}");
            Add(l, "CAREER_SCIENCE", "Наука (Science): {0:N1}");
            Add(l, "CAREER_REPUTATION", "Репутация: {0:N0}");
            Add(l, "CAREER_REVISION", "Ревизия карьеры: {0}");
            Add(l, "BTN_CHECK_SYNC", "Проверить синхронизацию (Checksum)");
            Add(l, "BTN_SEND_CAREER", "Отправить снимок карьеры на сервер");
            Add(l, "CREW_NOT_CONNECTED", "Подключитесь к серверу или запустите хост, чтобы видеть корабли друзей и управлять ролью экипажа.");
            Add(l, "OTHER_VESSELS_HEADER", "<b>Корабли других игроков:</b>");
            Add(l, "NO_OTHER_VESSELS", "Другие игроки сейчас не управляют кораблями.");
            Add(l, "FLYING_VESSEL", "<b>{0}</b> летит на: {1}");
            Add(l, "ROLE_PILOT", "Пилот");
            Add(l, "ROLE_COPILOT", "2-й пилот");
            Add(l, "ROLE_ENGINEER", "Инженер");
            Add(l, "ROLE_OBSERVER", "Зритель");
            Add(l, "CURRENT_ACTIVE_VESSEL", "Текущий активный корабль: <b>{0}</b>");
            Add(l, "YOUR_ROLE", "Ваша роль: <b>{0}</b>");
            Add(l, "MODE_MAIN_PILOT", "<color=green>Режим: Вы ведёте корабль (Основной пилот)</color>");
            Add(l, "MODE_CREW_MEMBER", "<color=yellow>Режим: Вы в экипаже корабля друга</color>");
            Add(l, "CHANGE_ROLE_HEADER", "Сменить роль на текущем корабле:");
            Add(l, "CREW_COMMANDS", "Команды экипажа:");
            Add(l, "CMD_GEAR", "Шасси");
            Add(l, "CMD_LIGHTS", "Свет");
            Add(l, "CMD_BRAKES", "Тормоз");
            Add(l, "CMD_STAGE", "СТУПЕНЬ");
            Add(l, "BTN_BOARD_COPILOT", "Сесть 2-м пилотом");
            Add(l, "BTN_BOARD_ENGINEER", "Сесть инженером");
            Add(l, "BTN_BOARD_OBSERVER", "Зритель");
            Add(l, "MY_VESSELS_HEADER", "<b>Мои корабли:</b>");
            Add(l, "BTN_RETURN_MY_VESSEL", "Вернуться на свой корабль");
            Add(l, "NO_MY_VESSELS", "Других своих кораблей нет.");
            Add(l, "WARP_VOTE_TITLE", "<b>Запрос варпа: Игрок {0} -> {1:N0}x</b>");
            Add(l, "WARP_VOTES", "Голоса: {0} / {1}");
            Add(l, "WARP_ACCEPT", "Согласиться [Y]");
            Add(l, "WARP_DECLINE", "Отклонить [N]");
            Add(l, "PAUSE_LOCAL_WARNING", "<color=yellow>[Co-op] Пауза работает только локально - время сервера продолжает идти.</color>");
            Add(l, "LAUNCH_BLOCKED_TITLE", "<color=red><b>[Co-op] СТАРТ ЗАБЛОКИРОВАН!</b></color> Площадка занята: <b>{0}</b>");
            Add(l, "LAUNCH_BLOCKED_SUB", "Подождите, пока игрок взлетит или освободит стартовую площадку.");
            Add(l, "WINDOW_FOOTER_TOGGLE", "Скрыть / показать окно: [F10]");
            Add(l, "STATUS_PREFIX", "Статус: {0}");
            Add(l, "MOD_VERSION_LABEL", "Версия мода: v{0}");
            Add(l, "BTN_CHECK_UPDATES", "Проверить обновления");
            Add(l, "BTN_UPDATE_AVAILABLE", "Доступно обновление {0} - Скачать и перезапустить KSP");
            Add(l, "MSG_CREW_CRASHED", "[Co-op] Корабль экипажа потерпел крушение!");
            Add(l, "MSG_CREW_RECOVERED", "[Co-op] Корабль экипажа убран / эвакуирован. Возврат в ЦУП...");
            Add(l, "MSG_JOINED_OBSERVER", "[Co-op] Вы перешли на корабль друга в режиме наблюдателя (Зритель).");
            Add(l, "MSG_DISCONNECTED_PREFIX", "[Co-op] Отключено: {0}");
            Add(l, "MSG_LOST_CONNECTION", "[Co-op] Связь с сервером потеряна. Возврат в главное меню...");
            Add(l, "MSG_LOW_FPS", "[Co-op] Низкий физический FPS рядом с другим игроком - возможны рывки при сближении.");
            Add(l, "MSG_SERVER_STARTED", "[Co-op] Сервер запущен! Порт: {0}");
            Add(l, "MSG_CONNECT_ERROR", "[Co-op] Ошибка подключения: {0}");
            Add(l, "MSG_DOCKING_COMPLETE", "[Co-op] Стыковка завершена! Корабли объединены в единый экипаж.");
            Add(l, "MSG_VESSEL_TOO_LARGE", "[Co-op] Корабль '{0}' слишком велик для передачи ({1} МБ).");
            Add(l, "MSG_VESSEL_APPEARED", "[Co-op] Появился корабль: {0}");
            Add(l, "MSG_CANNOT_RECOVER_REMOTE", "[Co-op] Вы не можете эвакуировать чужой корабль!");
            Add(l, "MSG_VESSEL_SYNCING", "[Co-op] Корабль ещё синхронизируется. Подождите пару секунд...");
            Add(l, "MSG_BOARDED_VESSEL", "[Co-op] Вы перешли на борт корабля {0} (Роль: {1})");
            Add(l, "MSG_LOADING_CREW_VESSEL", "[Co-op] Загрузка корабля экипажа...");
            Add(l, "MSG_ATMO_WARP_BLOCKED", "[Co-op] Обычный варп недоступен в атмосфере! Используйте физ-варп (Alt + .)");
            Add(l, "MSG_VOTED_YES", "[Co-op] Вы проголосовали ЗА ускорение.");
            Add(l, "MSG_VOTED_NO", "[Co-op] Вы отклонили ускорение.");
            Add(l, "MSG_WARP_REJECTED", "[Co-op] Запрос варпа отклонён: {0}!");
            Add(l, "MSG_WARP_STARTED", "[Co-op] Ускорение времени -> {0:N0}x");
            Add(l, "MSG_WARP_DECLINED_ALL", "[Co-op] Запрос ускорения времени отклонён.");
            Add(l, "MSG_TIME_DRIFT", "[Co-op] Ваше время отстало от сервера на {0:F0} с (пауза). При выходе в ЦК оно синхронизируется.");
            Add(l, "MSG_WARP_PROPOSAL", "[Co-op] Запрос варпа: Игрок {0} предлагает {1:N0}x! [Y] - Да, [N] - Нет.");
            Add(l, "MSG_MILESTONE", "[Co-op] Достижение: {0}");
            Add(l, "MSG_CHECKSUM_SENT", "[Co-op] Проверка контрольной суммы отправлена...");
            Add(l, "MSG_CAREER_SENT", "[Co-op] Локальная карьера отправлена.");

            // === SPANISH ===
            l = "es-es";
            Add(l, "TAB_NETWORK", "Red");
            Add(l, "TAB_CAREER", "Carrera");
            Add(l, "TAB_COPILOT", "Tripulación");
            Add(l, "TAB_UNIVERSE", "Universo");
            Add(l, "NET_MODE_HOST", "Crear servidor");
            Add(l, "NET_MODE_JOIN", "Conectarse");
            Add(l, "STATUS_NOT_CONNECTED", "No conectado");
            Add(l, "STATUS_DISCONNECTED", "Desconectado");
            Add(l, "STATUS_CONNECTING", "Conectando...");
            Add(l, "STATUS_SERVER_STOPPED", "Servidor detenido");
            Add(l, "YOUR_NICKNAME", "Tu apodo:");
            Add(l, "HOST_IP_LABEL", "IP del servidor (0.0.0.0 = escuchar todo):");
            Add(l, "PORT_LABEL", "Puerto (por defecto 25565):");
            Add(l, "PASSWORD_OPTIONAL", "Contraseña (opcional, puede estar vacía):");
            Add(l, "PASSWORD_JOIN", "Contraseña (si el servidor la requiere):");
            Add(l, "JOIN_IP_LABEL", "Dirección IP del servidor:");
            Add(l, "BTN_START_SERVER", "Crear servidor (Abrir a la red)");
            Add(l, "BTN_STOP_SERVER", "Detener servidor");
            Add(l, "BTN_CONNECT", "Conectarse al servidor");
            Add(l, "BTN_DISCONNECT", "Desconectarse");
            Add(l, "SERVER_RUNNING_INGAME", "<b>¡El servidor se está ejecutando directamente en el juego!</b>");
            Add(l, "SERVER_INFO", "Puerto: <b>{0}</b> | Contraseña: {1}");
            Add(l, "YES", "Sí");
            Add(l, "NO", "No");
            Add(l, "FRIEND_IPS", "Direcciones IP para que tu amigo se conecte:");
            Add(l, "CONNECTED_TO", "Conectado a {0}:{1}");
            Add(l, "COOP_SAVES", "Guardados cooperativos:");
            Add(l, "PLAYERS_ON_SERVER", "Jugadores en el servidor ({0}):");
            Add(l, "PLAYERS_IN_SESSION", "Jugadores en la sesión ({0}):");
            Add(l, "CAREER_FUNDS", "Fondos: {0:N0}");
            Add(l, "CAREER_SCIENCE", "Ciencia: {0:N1}");
            Add(l, "CAREER_REPUTATION", "Reputación: {0:N0}");
            Add(l, "CAREER_REVISION", "Revisión de carrera: {0}");
            Add(l, "BTN_CHECK_SYNC", "Verificar sincronización (Checksum)");
            Add(l, "BTN_SEND_CAREER", "Enviar captura de carrera al servidor");
            Add(l, "CREW_NOT_CONNECTED", "Conéctate a un servidor o inicia un host para ver las naves de amigos y gestionar roles de tripulación.");
            Add(l, "OTHER_VESSELS_HEADER", "<b>Naves de otros jugadores:</b>");
            Add(l, "NO_OTHER_VESSELS", "Ningún otro jugador está pilotando naves actualmente.");
            Add(l, "FLYING_VESSEL", "<b>{0}</b> está volando: {1}");
            Add(l, "ROLE_PILOT", "Piloto");
            Add(l, "ROLE_COPILOT", "Copiloto");
            Add(l, "ROLE_ENGINEER", "Ingeniero");
            Add(l, "ROLE_OBSERVER", "Observador");
            Add(l, "CURRENT_ACTIVE_VESSEL", "Nave activa actual: <b>{0}</b>");
            Add(l, "YOUR_ROLE", "Tu rol: <b>{0}</b>");
            Add(l, "MODE_MAIN_PILOT", "<color=green>Modo: Estás pilotando la nave (Piloto principal)</color>");
            Add(l, "MODE_CREW_MEMBER", "<color=yellow>Modo: Estás en la tripulación de la nave de un amigo</color>");
            Add(l, "CHANGE_ROLE_HEADER", "Cambiar rol en la nave actual:");
            Add(l, "CREW_COMMANDS", "Comandos de tripulación:");
            Add(l, "CMD_GEAR", "Tren");
            Add(l, "CMD_LIGHTS", "Luces");
            Add(l, "CMD_BRAKES", "Frenos");
            Add(l, "CMD_STAGE", "ETAPA");
            Add(l, "BTN_BOARD_COPILOT", "Subir como Copiloto");
            Add(l, "BTN_BOARD_ENGINEER", "Subir como Ingeniero");
            Add(l, "BTN_BOARD_OBSERVER", "Observador");
            Add(l, "WARP_VOTE_TITLE", "<b>Solicitud de avance temporal: Jugador {0} -> {1:N0}x</b>");
            Add(l, "WARP_VOTES", "Votos: {0} / {1}");
            Add(l, "WARP_ACCEPT", "Aceptar [Y]");
            Add(l, "WARP_DECLINE", "Rechazar [N]");
            Add(l, "PAUSE_LOCAL_WARNING", "<color=yellow>[Co-op] La pausa es solo local - el tiempo del servidor sigue corriendo.</color>");
            Add(l, "LAUNCH_BLOCKED_TITLE", "<color=red><b>[Co-op] ¡LANZAMIENTO BLOQUEADO!</b></color> Plataforma ocupada: <b>{0}</b>");
            Add(l, "LAUNCH_BLOCKED_SUB", "Espera a que el jugador despegue o libere la plataforma.");
            Add(l, "WINDOW_FOOTER_TOGGLE", "Ocultar / mostrar ventana: [F10]");
            Add(l, "STATUS_PREFIX", "Estado: {0}");
            Add(l, "MOD_VERSION_LABEL", "Versión del mod: v{0}");
            Add(l, "BTN_CHECK_UPDATES", "Buscar actualizaciones");
            Add(l, "BTN_UPDATE_AVAILABLE", "Actualización disponible {0} - Descargar y reiniciar KSP");
            Add(l, "MSG_CREW_CRASHED", "[Co-op] ¡La nave de la tripulación se ha estrellado!");
            Add(l, "MSG_CREW_RECOVERED", "[Co-op] Nave de tripulación recuperada. Volviendo al Centro Espacial...");
            Add(l, "MSG_JOINED_OBSERVER", "[Co-op] Has pasado a la nave de tu amigo en modo espectador (Observador).");
            Add(l, "MSG_DISCONNECTED_PREFIX", "[Co-op] Desconectado: {0}");
            Add(l, "MSG_LOST_CONNECTION", "[Co-op] Se perdió la conexión con el servidor. Volviendo al menú principal...");
            Add(l, "MSG_LOW_FPS", "[Co-op] FPS de física bajo cerca de otro jugador - el movimiento puede dar tirones.");
            Add(l, "MSG_SERVER_STARTED", "[Co-op] ¡Servidor iniciado! Puerto: {0}");
            Add(l, "MSG_CONNECT_ERROR", "[Co-op] Error de conexión: {0}");
            Add(l, "MSG_DOCKING_COMPLETE", "[Co-op] ¡Acoplamiento completado! Las naves se unieron en una tripulación.");
            Add(l, "MSG_VESSEL_TOO_LARGE", "[Co-op] La nave '{0}' es demasiado grande para transmitir ({1} MB).");
            Add(l, "MSG_VESSEL_APPEARED", "[Co-op] Nave detectada: {0}");
            Add(l, "MSG_CANNOT_RECOVER_REMOTE", "[Co-op] ¡No puedes recuperar la nave de otro jugador!");
            Add(l, "MSG_VESSEL_SYNCING", "[Co-op] La nave todavía se está sincronizando. Espera unos segundos...");
            Add(l, "MSG_BOARDED_VESSEL", "[Co-op] Has subido a bordo de la nave {0} (Rol: {1})");
            Add(l, "MSG_LOADING_CREW_VESSEL", "[Co-op] Cargando nave de tripulación...");
            Add(l, "MSG_ATMO_WARP_BLOCKED", "[Co-op] ¡El avance normal no está disponible en la atmósfera! Usa el avance físico (Alt + .)");
            Add(l, "MSG_VOTED_YES", "[Co-op] Has votado SÍ al avance.");
            Add(l, "MSG_VOTED_NO", "[Co-op] Has rechazado el avance.");
            Add(l, "MSG_WARP_REJECTED", "[Co-op] Solicitud de avance rechazada: {0}!");
            Add(l, "MSG_WARP_STARTED", "[Co-op] Avance en el tiempo -> {0:N0}x");
            Add(l, "MSG_WARP_DECLINED_ALL", "[Co-op] Solicitud de avance temporal rechazada.");
            Add(l, "MSG_TIME_DRIFT", "[Co-op] Tu tiempo se retrasó {0:F0} s respecto al servidor (pausa). Se sincronizará al entrar al Centro Espacial.");
            Add(l, "MSG_WARP_PROPOSAL", "[Co-op] Solicitud de avance: ¡Jugador {0} propone {1:N0}x! [Y] - Sí, [N] - No.");
            Add(l, "MSG_MILESTONE", "[Co-op] Logro: {0}");
            Add(l, "MSG_CHECKSUM_SENT", "[Co-op] Verificación de checksum enviada...");
            Add(l, "MSG_CAREER_SENT", "[Co-op] Captura de carrera enviada.");

            // === GERMAN ===
            l = "de-de";
            Add(l, "TAB_NETWORK", "Netzwerk");
            Add(l, "TAB_CAREER", "Karriere");
            Add(l, "TAB_COPILOT", "Besatzung");
            Add(l, "TAB_UNIVERSE", "Universum");
            Add(l, "NET_MODE_HOST", "Server erstellen");
            Add(l, "NET_MODE_JOIN", "Verbinden");
            Add(l, "STATUS_NOT_CONNECTED", "Nicht verbunden");
            Add(l, "STATUS_DISCONNECTED", "Getrennt");
            Add(l, "STATUS_CONNECTING", "Verbinde...");
            Add(l, "STATUS_SERVER_STOPPED", "Server gestoppt");
            Add(l, "YOUR_NICKNAME", "Dein Nickname:");
            Add(l, "HOST_IP_LABEL", "Server-IP (0.0.0.0 = alle):");
            Add(l, "PORT_LABEL", "Port (Standard 25565):");
            Add(l, "PASSWORD_OPTIONAL", "Passwort (optional, kann leer sein):");
            Add(l, "PASSWORD_JOIN", "Passwort (falls vom Server benötigt):");
            Add(l, "JOIN_IP_LABEL", "Server-IP-Adresse:");
            Add(l, "BTN_START_SERVER", "Server starten (Netzwerk öffnen)");
            Add(l, "BTN_STOP_SERVER", "Server stoppen");
            Add(l, "BTN_CONNECT", "Mit Server verbinden");
            Add(l, "BTN_DISCONNECT", "Trennen");
            Add(l, "SERVER_RUNNING_INGAME", "<b>Server läuft direkt im Spiel!</b>");
            Add(l, "SERVER_INFO", "Port: <b>{0}</b> | Passwort: {1}");
            Add(l, "YES", "Ja");
            Add(l, "NO", "Nein");
            Add(l, "FRIEND_IPS", "IP-Adressen für Freunde zum Verbinden:");
            Add(l, "CONNECTED_TO", "Verbunden mit {0}:{1}");
            Add(l, "COOP_SAVES", "Kooperative Speicherstände:");
            Add(l, "PLAYERS_ON_SERVER", "Spieler auf dem Server ({0}):");
            Add(l, "PLAYERS_IN_SESSION", "Spieler in der Sitzung ({0}):");
            Add(l, "CAREER_FUNDS", "Gelder: {0:N0}");
            Add(l, "CAREER_SCIENCE", "Wissenschaft: {0:N1}");
            Add(l, "CAREER_REPUTATION", "Ruf: {0:N0}");
            Add(l, "CAREER_REVISION", "Karriere-Revision: {0}");
            Add(l, "BTN_CHECK_SYNC", "Synchronisation prüfen (Checksum)");
            Add(l, "BTN_SEND_CAREER", "Karriere-Snapshot an Server senden");
            Add(l, "CREW_NOT_CONNECTED", "Verbinde dich mit einem Server oder starte einen Host, um Schiffe von Freunden zu sehen und Rollen zu verwalten.");
            Add(l, "OTHER_VESSELS_HEADER", "<b>Schiffe anderer Spieler:</b>");
            Add(l, "NO_OTHER_VESSELS", "Andere Spieler steuern derzeit keine Schiffe.");
            Add(l, "FLYING_VESSEL", "<b>{0}</b> fliegt: {1}");
            Add(l, "ROLE_PILOT", "Pilot");
            Add(l, "ROLE_COPILOT", "Co-Pilot");
            Add(l, "ROLE_ENGINEER", "Ingenieur");
            Add(l, "ROLE_OBSERVER", "Beobachter");
            Add(l, "CURRENT_ACTIVE_VESSEL", "Aktuelles Schiff: <b>{0}</b>");
            Add(l, "YOUR_ROLE", "Deine Rolle: <b>{0}</b>");
            Add(l, "MODE_MAIN_PILOT", "<color=green>Modus: Du steuerst das Schiff (Hauptpilot)</color>");
            Add(l, "MODE_CREW_MEMBER", "<color=yellow>Modus: Du bist in der Crew des Schiffes eines Freundes</color>");
            Add(l, "CHANGE_ROLE_HEADER", "Rolle auf aktuellem Schiff ändern:");
            Add(l, "CREW_COMMANDS", "Crew-Befehle:");
            Add(l, "CMD_GEAR", "Fahrwerk");
            Add(l, "CMD_LIGHTS", "Lichter");
            Add(l, "CMD_BRAKES", "Bremsen");
            Add(l, "CMD_STAGE", "STUFE");
            Add(l, "BTN_BOARD_COPILOT", "Als Co-Pilot einsteigen");
            Add(l, "BTN_BOARD_ENGINEER", "Als Ingenieur einsteigen");
            Add(l, "BTN_BOARD_OBSERVER", "Beobachter");
            Add(l, "WARP_VOTE_TITLE", "<b>Zeitsprung-Anfrage: Spieler {0} -> {1:N0}x</b>");
            Add(l, "WARP_VOTES", "Stimmen: {0} / {1}");
            Add(l, "WARP_ACCEPT", "Zustimmen [Y]");
            Add(l, "WARP_DECLINE", "Ablehnen [N]");
            Add(l, "PAUSE_LOCAL_WARNING", "<color=yellow>[Co-op] Pause ist nur lokal - Serverzeit läuft weiter.</color>");
            Add(l, "LAUNCH_BLOCKED_TITLE", "<color=red><b>[Co-op] START BLOCKIERT!</b></color> Startplatz besetzt: <b>{0}</b>");
            Add(l, "LAUNCH_BLOCKED_SUB", "Warte, bis der Spieler gestartet ist oder den Platz freigibt.");
            Add(l, "WINDOW_FOOTER_TOGGLE", "Fenster ausblenden / einblenden: [F10]");
            Add(l, "STATUS_PREFIX", "Status: {0}");
            Add(l, "MOD_VERSION_LABEL", "Mod-Version: v{0}");
            Add(l, "BTN_CHECK_UPDATES", "Nach Updates suchen");
            Add(l, "BTN_UPDATE_AVAILABLE", "Update verfügbar {0} - Herunterladen und KSP neu starten");
            Add(l, "MSG_CREW_CRASHED", "[Co-op] Crew-Schiff ist abgestürzt!");
            Add(l, "MSG_CREW_RECOVERED", "[Co-op] Crew-Schiff geborgen. Rückkehr zum Raumfahrtzentrum...");
            Add(l, "MSG_JOINED_OBSERVER", "[Co-op] Du bist dem Schiff deines Freundes als Beobachter beigetreten.");
            Add(l, "MSG_DISCONNECTED_PREFIX", "[Co-op] Getrennt: {0}");
            Add(l, "MSG_LOST_CONNECTION", "[Co-op] Verbindung zum Server verloren. Rückkehr zum Hauptmenü...");
            Add(l, "MSG_LOW_FPS", "[Co-op] Niedrige Physik-FPS in der Nähe eines anderen Spielers - Ruckler möglich.");
            Add(l, "MSG_SERVER_STARTED", "[Co-op] Server gestartet! Port: {0}");
            Add(l, "MSG_CONNECT_ERROR", "[Co-op] Verbindungsfehler: {0}");
            Add(l, "MSG_DOCKING_COMPLETE", "[Co-op] Kopplung abgeschlossen! Schiffe zu einer Crew zusammengeführt.");
            Add(l, "MSG_VESSEL_TOO_LARGE", "[Co-op] Schiff '{0}' ist zu groß zum Übertragen ({1} MB).");
            Add(l, "MSG_VESSEL_APPEARED", "[Co-op] Schiff aufgetaucht: {0}");
            Add(l, "MSG_CANNOT_RECOVER_REMOTE", "[Co-op] Du kannst das Schiff eines anderen Spielers nicht bergen!");
            Add(l, "MSG_VESSEL_SYNCING", "[Co-op] Schiff synchronisiert noch. Bitte einige Sekunden warten...");
            Add(l, "MSG_BOARDED_VESSEL", "[Co-op] Du bist an Bord des Schiffes {0} gegangen (Rolle: {1})");
            Add(l, "MSG_LOADING_CREW_VESSEL", "[Co-op] Lade Crew-Schiff...");
            Add(l, "MSG_ATMO_WARP_BLOCKED", "[Co-op] Normaler Zeitsprung in der Atmosphäre nicht verfügbar! Nutze Physik-Warp (Alt + .)");
            Add(l, "MSG_VOTED_YES", "[Co-op] Du hast FÜR den Zeitsprung gestimmt.");
            Add(l, "MSG_VOTED_NO", "[Co-op] Du hast den Zeitsprung abgelehnt.");
            Add(l, "MSG_WARP_REJECTED", "[Co-op] Zeitsprung abgelehnt: {0}!");
            Add(l, "MSG_WARP_STARTED", "[Co-op] Zeitbeschleunigung -> {0:N0}x");
            Add(l, "MSG_WARP_DECLINED_ALL", "[Co-op] Zeitsprung-Anfrage abgelehnt.");
            Add(l, "MSG_TIME_DRIFT", "[Co-op] Deine Zeit weicht um {0:F0} s vom Server ab (Pause). Wird beim Betreten des Raumfahrtzentrums synchronisiert.");
            Add(l, "MSG_WARP_PROPOSAL", "[Co-op] Zeitsprung: Spieler {0} schlägt {1:N0}x vor! [Y] - Ja, [N] - Nein.");
            Add(l, "MSG_MILESTONE", "[Co-op] Meilenstein: {0}");
            Add(l, "MSG_CHECKSUM_SENT", "[Co-op] Prüfsummenüberprüfung gesendet...");
            Add(l, "MSG_CAREER_SENT", "[Co-op] Lokaler Karriere-Snapshot gesendet.");

            // === FRENCH ===
            l = "fr-fr";
            Add(l, "TAB_NETWORK", "Réseau");
            Add(l, "TAB_CAREER", "Carrière");
            Add(l, "TAB_COPILOT", "Équipage");
            Add(l, "TAB_UNIVERSE", "Univers");
            Add(l, "NET_MODE_HOST", "Créer serveur");
            Add(l, "NET_MODE_JOIN", "Se connecter");
            Add(l, "STATUS_NOT_CONNECTED", "Non connecté");
            Add(l, "STATUS_DISCONNECTED", "Déconnecté");
            Add(l, "STATUS_CONNECTING", "Connexion...");
            Add(l, "STATUS_SERVER_STOPPED", "Serveur arrêté");
            Add(l, "YOUR_NICKNAME", "Votre pseudo :");
            Add(l, "HOST_IP_LABEL", "IP serveur (0.0.0.0 = tous) :");
            Add(l, "PORT_LABEL", "Port (par défaut 25565) :");
            Add(l, "PASSWORD_OPTIONAL", "Mot de passe (optionnel, peut être vide) :");
            Add(l, "PASSWORD_JOIN", "Mot de passe (si requis par le serveur) :");
            Add(l, "JOIN_IP_LABEL", "Adresse IP du serveur :");
            Add(l, "BTN_START_SERVER", "Démarrer serveur (Ouvrir au réseau)");
            Add(l, "BTN_STOP_SERVER", "Arrêter le serveur");
            Add(l, "BTN_CONNECT", "Se connecter au serveur");
            Add(l, "BTN_DISCONNECT", "Se déconnecter");
            Add(l, "SERVER_RUNNING_INGAME", "<b>Le serveur fonctionne directement dans le jeu !</b>");
            Add(l, "SERVER_INFO", "Port : <b>{0}</b> | Mot de passe : {1}");
            Add(l, "YES", "Oui");
            Add(l, "NO", "Non");
            Add(l, "FRIEND_IPS", "Adresses IP pour la connexion d'amis :");
            Add(l, "CONNECTED_TO", "Connecté à {0}:{1}");
            Add(l, "COOP_SAVES", "Sauvegardes coopératives :");
            Add(l, "PLAYERS_ON_SERVER", "Joueurs sur le serveur ({0}) :");
            Add(l, "PLAYERS_IN_SESSION", "Joueurs dans la session ({0}) :");
            Add(l, "CAREER_FUNDS", "Fonds : {0:N0}");
            Add(l, "CAREER_SCIENCE", "Science : {0:N1}");
            Add(l, "CAREER_REPUTATION", "Réputation : {0:N0}");
            Add(l, "CAREER_REVISION", "Révision de carrière : {0}");
            Add(l, "BTN_CHECK_SYNC", "Vérifier synchronisation (Checksum)");
            Add(l, "BTN_SEND_CAREER", "Envoyer aperçu de carrière au serveur");
            Add(l, "CREW_NOT_CONNECTED", "Connectez-vous à un serveur ou lancez un hôte pour voir les vaisseaux d'amis et gérer les rôles.");
            Add(l, "OTHER_VESSELS_HEADER", "<b>Vaisseaux des autres joueurs :</b>");
            Add(l, "NO_OTHER_VESSELS", "Aucun autre joueur ne pilote de vaisseau actuellement.");
            Add(l, "FLYING_VESSEL", "<b>{0}</b> pilote : {1}");
            Add(l, "ROLE_PILOT", "Pilote");
            Add(l, "ROLE_COPILOT", "Copilote");
            Add(l, "ROLE_ENGINEER", "Ingénieur");
            Add(l, "ROLE_OBSERVER", "Observateur");
            Add(l, "CURRENT_ACTIVE_VESSEL", "Vaisseau actif actuel : <b>{0}</b>");
            Add(l, "YOUR_ROLE", "Votre rôle : <b>{0}</b>");
            Add(l, "MODE_MAIN_PILOT", "<color=green>Mode : Vous pilotez le vaisseau (Pilote principal)</color>");
            Add(l, "MODE_CREW_MEMBER", "<color=yellow>Mode : Vous êtes dans l'équipage d'un ami</color>");
            Add(l, "CHANGE_ROLE_HEADER", "Changer de rôle sur le vaisseau actuel :");
            Add(l, "CREW_COMMANDS", "Commandes d'équipage :");
            Add(l, "CMD_GEAR", "Train");
            Add(l, "CMD_LIGHTS", "Lumières");
            Add(l, "CMD_BRAKES", "Freins");
            Add(l, "CMD_STAGE", "ÉTAGE");
            Add(l, "BTN_BOARD_COPILOT", "Monter comme copilote");
            Add(l, "BTN_BOARD_ENGINEER", "Monter comme ingénieur");
            Add(l, "BTN_BOARD_OBSERVER", "Observateur");
            Add(l, "WARP_VOTE_TITLE", "<b>Demande d'avance temporelle : Joueur {0} -> {1:N0}x</b>");
            Add(l, "WARP_VOTES", "Votes : {0} / {1}");
            Add(l, "WARP_ACCEPT", "Accepter [Y]");
            Add(l, "WARP_DECLINE", "Refuser [N]");
            Add(l, "PAUSE_LOCAL_WARNING", "<color=yellow>[Co-op] La pause est locale uniquement - le temps du serveur continue.</color>");
            Add(l, "LAUNCH_BLOCKED_TITLE", "<color=red><b>[Co-op] LANCEMENT BLOQUÉ !</b></color> Pas de tir occupé : <b>{0}</b>");
            Add(l, "LAUNCH_BLOCKED_SUB", "Attendez que le joueur décolle ou libère le pas de tir.");
            Add(l, "WINDOW_FOOTER_TOGGLE", "Masquer / afficher la fenêtre : [F10]");
            Add(l, "STATUS_PREFIX", "Statut : {0}");
            Add(l, "MOD_VERSION_LABEL", "Version du mod : v{0}");
            Add(l, "BTN_CHECK_UPDATES", "Vérifier les mises à jour");
            Add(l, "BTN_UPDATE_AVAILABLE", "Mise à jour disponible {0} - Télécharger et redémarrer KSP");
            Add(l, "MSG_CREW_CRASHED", "[Co-op] Le vaisseau de l'équipage s'est écrasé !");
            Add(l, "MSG_CREW_RECOVERED", "[Co-op] Vaisseau récupéré. Retour au Centre Spatial...");
            Add(l, "MSG_JOINED_OBSERVER", "[Co-op] Vous avez rejoint le vaisseau de votre ami en spectateur (Observateur).");
            Add(l, "MSG_DISCONNECTED_PREFIX", "[Co-op] Déconnecté : {0}");
            Add(l, "MSG_LOST_CONNECTION", "[Co-op] Connexion au serveur perdue. Retour au menu principal...");
            Add(l, "MSG_LOW_FPS", "[Co-op] Faible FPS physique près d'un autre joueur - saccades possibles.");
            Add(l, "MSG_SERVER_STARTED", "[Co-op] Serveur démarré ! Port : {0}");
            Add(l, "MSG_CONNECT_ERROR", "[Co-op] Erreur de connexion : {0}");
            Add(l, "MSG_DOCKING_COMPLETE", "[Co-op] Amarrage terminé ! Vaisseaux fusionnés en un seul équipage.");
            Add(l, "MSG_VESSEL_TOO_LARGE", "[Co-op] Le vaisseau '{0}' est trop volumineux pour être transmis ({1} Mo).");
            Add(l, "MSG_VESSEL_APPEARED", "[Co-op] Vaisseau apparu : {0}");
            Add(l, "MSG_CANNOT_RECOVER_REMOTE", "[Co-op] Vous ne pouvez pas récupérer le vaisseau d'un autre joueur !");
            Add(l, "MSG_VESSEL_SYNCING", "[Co-op] Le vaisseau se synchronise encore. Veuillez patienter quelques secondes...");
            Add(l, "MSG_BOARDED_VESSEL", "[Co-op] Vous êtes monté à bord du vaisseau {0} (Rôle : {1})");
            Add(l, "MSG_LOADING_CREW_VESSEL", "[Co-op] Chargement du vaisseau d'équipage...");
            Add(l, "MSG_ATMO_WARP_BLOCKED", "[Co-op] Avance temporelle normale indisponible dans l'atmosphère ! Utilisez le warp physique (Alt + .)");
            Add(l, "MSG_VOTED_YES", "[Co-op] Vous avez voté OUI pour l'accélération.");
            Add(l, "MSG_VOTED_NO", "[Co-op] Vous avez refusé l'accélération.");
            Add(l, "MSG_WARP_REJECTED", "[Co-op] Demande d'accélération rejetée : {0} !");
            Add(l, "MSG_WARP_STARTED", "[Co-op] Avance rapide -> {0:N0}x");
            Add(l, "MSG_WARP_DECLINED_ALL", "[Co-op] Demande d'accélération refusée.");
            Add(l, "MSG_TIME_DRIFT", "[Co-op] Votre temps a dévié de {0:F0} s du serveur (pause). Synchronisation au retour au Centre Spatial.");
            Add(l, "MSG_WARP_PROPOSAL", "[Co-op] Demande d'accélération : Joueur {0} propose {1:N0}x ! [Y] - Oui, [N] - Non.");
            Add(l, "MSG_MILESTONE", "[Co-op] Étape clé : {0}");
            Add(l, "MSG_CHECKSUM_SENT", "[Co-op] Vérification de la somme de contrôle envoyée...");
            Add(l, "MSG_CAREER_SENT", "[Co-op] Aperçu de carrière locale envoyé.");

            // === ITALIAN ===
            l = "it-it";
            Add(l, "TAB_NETWORK", "Rete");
            Add(l, "TAB_CAREER", "Carriera");
            Add(l, "TAB_COPILOT", "Equipaggio");
            Add(l, "TAB_UNIVERSE", "Universo");
            Add(l, "NET_MODE_HOST", "Crea server");
            Add(l, "NET_MODE_JOIN", "Connettiti");
            Add(l, "STATUS_NOT_CONNECTED", "Non connesso");
            Add(l, "STATUS_DISCONNECTED", "Disconnesso");
            Add(l, "STATUS_CONNECTING", "Connessione...");
            Add(l, "STATUS_SERVER_STOPPED", "Server fermato");
            Add(l, "YOUR_NICKNAME", "Il tuo nickname:");
            Add(l, "HOST_IP_LABEL", "IP server (0.0.0.0 = ascolta tutti):");
            Add(l, "PORT_LABEL", "Porta (predefinita 25565):");
            Add(l, "PASSWORD_OPTIONAL", "Password (opzionale, può essere vuota):");
            Add(l, "PASSWORD_JOIN", "Password (se richiesta dal server):");
            Add(l, "JOIN_IP_LABEL", "Indirizzo IP del server:");
            Add(l, "BTN_START_SERVER", "Avvia server (Apri alla rete)");
            Add(l, "BTN_STOP_SERVER", "Ferma server");
            Add(l, "BTN_CONNECT", "Connettiti al server");
            Add(l, "BTN_DISCONNECT", "Disconnettiti");
            Add(l, "SERVER_RUNNING_INGAME", "<b>Il server è attivo direttamente nel gioco!</b>");
            Add(l, "SERVER_INFO", "Porta: <b>{0}</b> | Password: {1}");
            Add(l, "YES", "Sì");
            Add(l, "NO", "No");
            Add(l, "FRIEND_IPS", "Indirizzi IP per la connessione di un amico:");
            Add(l, "CONNECTED_TO", "Connesso a {0}:{1}");
            Add(l, "COOP_SAVES", "Salvataggi cooperativi:");
            Add(l, "PLAYERS_ON_SERVER", "Giocatori sul server ({0}):");
            Add(l, "PLAYERS_IN_SESSION", "Giocatori nella sessione ({0}):");
            Add(l, "CAREER_FUNDS", "Fondi: {0:N0}");
            Add(l, "CAREER_SCIENCE", "Scienza: {0:N1}");
            Add(l, "CAREER_REPUTATION", "Reputazione: {0:N0}");
            Add(l, "CAREER_REVISION", "Revisione carriera: {0}");
            Add(l, "BTN_CHECK_SYNC", "Verifica sincronizzazione (Checksum)");
            Add(l, "BTN_SEND_CAREER", "Invia snapshot carriera al server");
            Add(l, "CREW_NOT_CONNECTED", "Connettiti a un server o avvia un host per vedere i veicoli degli amici e gestire i ruoli.");
            Add(l, "OTHER_VESSELS_HEADER", "<b>Veicoli degli altri giocatori:</b>");
            Add(l, "NO_OTHER_VESSELS", "Nessun altro giocatore sta pilotando veicoli al momento.");
            Add(l, "FLYING_VESSEL", "<b>{0}</b> sta pilotando: {1}");
            Add(l, "ROLE_PILOT", "Pilota");
            Add(l, "ROLE_COPILOT", "Copilota");
            Add(l, "ROLE_ENGINEER", "Ingegnere");
            Add(l, "ROLE_OBSERVER", "Osservatore");
            Add(l, "CURRENT_ACTIVE_VESSEL", "Veicolo attivo attuale: <b>{0}</b>");
            Add(l, "YOUR_ROLE", "Il tuo ruolo: <b>{0}</b>");
            Add(l, "MODE_MAIN_PILOT", "<color=green>Modalità: Stai pilotando il veicolo (Pilota principale)</color>");
            Add(l, "MODE_CREW_MEMBER", "<color=yellow>Modalità: Sei nell'equipaggio dell'amico</color>");
            Add(l, "CHANGE_ROLE_HEADER", "Cambia ruolo sul veicolo attuale:");
            Add(l, "CREW_COMMANDS", "Comandi equipaggio:");
            Add(l, "CMD_GEAR", "Carrello");
            Add(l, "CMD_LIGHTS", "Luci");
            Add(l, "CMD_BRAKES", "Freni");
            Add(l, "CMD_STAGE", "STADIO");
            Add(l, "BTN_BOARD_COPILOT", "Sali come copilota");
            Add(l, "BTN_BOARD_ENGINEER", "Sali come ingegnere");
            Add(l, "BTN_BOARD_OBSERVER", "Osservatore");
            Add(l, "WARP_VOTE_TITLE", "<b>Richiesta time warp: Giocatore {0} -> {1:N0}x</b>");
            Add(l, "WARP_VOTES", "Voti: {0} / {1}");
            Add(l, "WARP_ACCEPT", "Accetta [Y]");
            Add(l, "WARP_DECLINE", "Rifiuta [N]");
            Add(l, "PAUSE_LOCAL_WARNING", "<color=yellow>[Co-op] La pausa è solo locale - il tempo del server continua a scorrere.</color>");
            Add(l, "LAUNCH_BLOCKED_TITLE", "<color=red><b>[Co-op] LANCIO BLOCCATO!</b></color> Piattaforma occupata: <b>{0}</b>");
            Add(l, "LAUNCH_BLOCKED_SUB", "Attendi che il giocatore decolli o liberi la piattaforma.");
            Add(l, "WINDOW_FOOTER_TOGGLE", "Nascondi / mostra finestra: [F10]");
            Add(l, "STATUS_PREFIX", "Stato: {0}");
            Add(l, "MOD_VERSION_LABEL", "Versione mod: v{0}");
            Add(l, "BTN_CHECK_UPDATES", "Controlla aggiornamenti");
            Add(l, "BTN_UPDATE_AVAILABLE", "Aggiornamento disponibile {0} - Scarica e riavvia KSP");
            Add(l, "MSG_CREW_CRASHED", "[Co-op] Il veicolo dell'equipaggio si è schiantato!");
            Add(l, "MSG_CREW_RECOVERED", "[Co-op] Veicolo recuperato. Ritorno al Centro Spaziale...");
            Add(l, "MSG_JOINED_OBSERVER", "[Co-op] Sei passato al veicolo del tuo amico come spettatore (Osservatore).");
            Add(l, "MSG_DISCONNECTED_PREFIX", "[Co-op] Disconnesso: {0}");
            Add(l, "MSG_LOST_CONNECTION", "[Co-op] Connessione al server persa. Ritorno al menu principale...");
            Add(l, "MSG_LOW_FPS", "[Co-op] Basso FPS fisico vicino a un altro giocatore - possibili scatti.");
            Add(l, "MSG_SERVER_STARTED", "[Co-op] Server avviato! Porta: {0}");
            Add(l, "MSG_CONNECT_ERROR", "[Co-op] Errore di connessione: {0}");
            Add(l, "MSG_DOCKING_COMPLETE", "[Co-op] Aggancio completato! Veicoli uniti in un unico equipaggio.");
            Add(l, "MSG_VESSEL_TOO_LARGE", "[Co-op] Il veicolo '{0}' è troppo grande per essere trasmesso ({1} MB).");
            Add(l, "MSG_VESSEL_APPEARED", "[Co-op] Veicolo apparso: {0}");
            Add(l, "MSG_CANNOT_RECOVER_REMOTE", "[Co-op] Non puoi recuperare il veicolo di un altro giocatore!");
            Add(l, "MSG_VESSEL_SYNCING", "[Co-op] Il veicolo si sta ancora sincronizzando. Attendi qualche secondo...");
            Add(l, "MSG_BOARDED_VESSEL", "[Co-op] Sei salito a bordo del veicolo {0} (Ruolo: {1})");
            Add(l, "MSG_LOADING_CREW_VESSEL", "[Co-op] Caricamento veicolo equipaggio...");
            Add(l, "MSG_ATMO_WARP_BLOCKED", "[Co-op] Time warp standard non disponibile nell'atmosfera! Usa il warp fisico (Alt + .)");
            Add(l, "MSG_VOTED_YES", "[Co-op] Hai votato SÌ all'accelerazione.");
            Add(l, "MSG_VOTED_NO", "[Co-op] Hai rifiutato l'accelerazione.");
            Add(l, "MSG_WARP_REJECTED", "[Co-op] Richiesta time warp rifiutata: {0}!");
            Add(l, "MSG_WARP_STARTED", "[Co-op] Accelerazione temporale -> {0:N0}x");
            Add(l, "MSG_WARP_DECLINED_ALL", "[Co-op] Richiesta time warp rifiutata.");
            Add(l, "MSG_TIME_DRIFT", "[Co-op] Il tuo tempo ha deviato di {0:F0} s rispetto al server (pausa). Si risincronizzerà al Centro Spaziale.");
            Add(l, "MSG_WARP_PROPOSAL", "[Co-op] Richiesta warp: Giocatore {0} propone {1:N0}x! [Y] - Sì, [N] - No.");
            Add(l, "MSG_MILESTONE", "[Co-op] Traguardo: {0}");
            Add(l, "MSG_CHECKSUM_SENT", "[Co-op] Invio verifica checksum...");
            Add(l, "MSG_CAREER_SENT", "[Co-op] Snapshot carriera inviato.");

            // === JAPANESE ===
            l = "ja";
            Add(l, "TAB_NETWORK", "ネットワーク");
            Add(l, "TAB_CAREER", "キャリア");
            Add(l, "TAB_COPILOT", "乗組員");
            Add(l, "TAB_UNIVERSE", "宇宙");
            Add(l, "NET_MODE_HOST", "サーバー作成");
            Add(l, "NET_MODE_JOIN", "接続");
            Add(l, "STATUS_NOT_CONNECTED", "未接続");
            Add(l, "STATUS_DISCONNECTED", "切断");
            Add(l, "STATUS_CONNECTING", "接続中...");
            Add(l, "STATUS_SERVER_STOPPED", "サーバー停止");
            Add(l, "YOUR_NICKNAME", "ニックネーム:");
            Add(l, "HOST_IP_LABEL", "サーバーIP (0.0.0.0 = すべて):");
            Add(l, "PORT_LABEL", "ポート (デフォルト 25565):");
            Add(l, "PASSWORD_OPTIONAL", "パスワード (任意、空欄可):");
            Add(l, "PASSWORD_JOIN", "パスワード (サーバーで設定されている場合):");
            Add(l, "JOIN_IP_LABEL", "サーバーIPアドレス:");
            Add(l, "BTN_START_SERVER", "サーバー起動 (ネットワーク公開)");
            Add(l, "BTN_STOP_SERVER", "サーバー停止");
            Add(l, "BTN_CONNECT", "サーバーに接続");
            Add(l, "BTN_DISCONNECT", "切断");
            Add(l, "SERVER_RUNNING_INGAME", "<b>ゲーム内でサーバーが起動しています！</b>");
            Add(l, "SERVER_INFO", "ポート: <b>{0}</b> | パスワード: {1}");
            Add(l, "YES", "はい");
            Add(l, "NO", "いいえ");
            Add(l, "FRIEND_IPS", "友達が接続するためのIPアドレス:");
            Add(l, "CONNECTED_TO", "接続先: {0}:{1}");
            Add(l, "COOP_SAVES", "協力プレイのセーブ:");
            Add(l, "PLAYERS_ON_SERVER", "サーバー上のプレイヤー ({0}):");
            Add(l, "PLAYERS_IN_SESSION", "セッション内のプレイヤー ({0}):");
            Add(l, "CAREER_FUNDS", "資金: {0:N0}");
            Add(l, "CAREER_SCIENCE", "科学: {0:N1}");
            Add(l, "CAREER_REPUTATION", "名声: {0:N0}");
            Add(l, "CAREER_REVISION", "キャリアリビジョン: {0}");
            Add(l, "BTN_CHECK_SYNC", "同期確認 (チェックサム)");
            Add(l, "BTN_SEND_CAREER", "キャリアのスナップショットをサーバーに送信");
            Add(l, "CREW_NOT_CONNECTED", "友達の宇宙船を確認して乗組員の役割を管理するには、サーバーに接続するかホストを開始してください。");
            Add(l, "OTHER_VESSELS_HEADER", "<b>他のプレイヤーの宇宙船:</b>");
            Add(l, "NO_OTHER_VESSELS", "現在、他のプレイヤーは宇宙船を操縦していません。");
            Add(l, "FLYING_VESSEL", "<b>{0}</b> が飛行中: {1}");
            Add(l, "ROLE_PILOT", "パイロット");
            Add(l, "ROLE_COPILOT", "副操縦士");
            Add(l, "ROLE_ENGINEER", "エンジニア");
            Add(l, "ROLE_OBSERVER", "観客");
            Add(l, "CURRENT_ACTIVE_VESSEL", "現在のアクティブな宇宙船: <b>{0}</b>");
            Add(l, "YOUR_ROLE", "あなたの役割: <b>{0}</b>");
            Add(l, "MODE_MAIN_PILOT", "<color=green>モード: あなたが操縦しています (メインパイロット)</color>");
            Add(l, "MODE_CREW_MEMBER", "<color=yellow>モード: 友達の宇宙船の乗組員です</color>");
            Add(l, "CHANGE_ROLE_HEADER", "現在の宇宙船での役割を変更:");
            Add(l, "CREW_COMMANDS", "乗組員コマンド:");
            Add(l, "CMD_GEAR", "着陸脚");
            Add(l, "CMD_LIGHTS", "ライト");
            Add(l, "CMD_BRAKES", "ブレーキ");
            Add(l, "CMD_STAGE", "ステージ");
            Add(l, "BTN_BOARD_COPILOT", "副操縦士として乗船");
            Add(l, "BTN_BOARD_ENGINEER", "エンジニアとして乗船");
            Add(l, "BTN_BOARD_OBSERVER", "観客");
            Add(l, "WARP_VOTE_TITLE", "<b>ワープ要求: プレイヤー {0} -> {1:N0}x</b>");
            Add(l, "WARP_VOTES", "投票: {0} / {1}");
            Add(l, "WARP_ACCEPT", "同意する [Y]");
            Add(l, "WARP_DECLINE", "拒否する [N]");
            Add(l, "PAUSE_LOCAL_WARNING", "<color=yellow>[Co-op] ポーズはローカルのみです - サーバー時間は進み続けます。</color>");
            Add(l, "LAUNCH_BLOCKED_TITLE", "<color=red><b>[Co-op] 発射がブロックされました！</b></color> 発射場が使用中: <b>{0}</b>");
            Add(l, "LAUNCH_BLOCKED_SUB", "プレイヤーが発射するか発射場を空けるまでお待ちください。");
            Add(l, "WINDOW_FOOTER_TOGGLE", "ウィンドウの表示 / 非表示: [F10]");
            Add(l, "STATUS_PREFIX", "ステータス: {0}");
            Add(l, "MOD_VERSION_LABEL", "Modのバージョン: v{0}");
            Add(l, "BTN_CHECK_UPDATES", "更新を確認");
            Add(l, "BTN_UPDATE_AVAILABLE", "アップデート利用可能 {0} - ダウンロードしてKSPを再起動");
            Add(l, "MSG_CREW_CRASHED", "[Co-op] 乗組員の宇宙船が墜落しました！");
            Add(l, "MSG_CREW_RECOVERED", "[Co-op] 乗組員の宇宙船が回収されました。宇宙センターへ戻ります...");
            Add(l, "MSG_JOINED_OBSERVER", "[Co-op] 友達の宇宙船に観客モードで参加しました。");
            Add(l, "MSG_DISCONNECTED_PREFIX", "[Co-op] 切断: {0}");
            Add(l, "MSG_LOST_CONNECTION", "[Co-op] サーバーとの接続が切断されました。メインメニューに戻ります...");
            Add(l, "MSG_LOW_FPS", "[Co-op] 他のプレイヤーの近くで物理FPSが低下しています - カクつく可能性があります。");
            Add(l, "MSG_SERVER_STARTED", "[Co-op] サーバーが起動しました！ポート: {0}");
            Add(l, "MSG_CONNECT_ERROR", "[Co-op] 接続エラー: {0}");
            Add(l, "MSG_DOCKING_COMPLETE", "[Co-op] ドッキング完了！宇宙船が1つの乗組員に統合されました。");
            Add(l, "MSG_VESSEL_TOO_LARGE", "[Co-op] 宇宙船 '{0}' は送信するには大きすぎます ({1} MB)。");
            Add(l, "MSG_VESSEL_APPEARED", "[Co-op] 宇宙船が出現しました: {0}");
            Add(l, "MSG_CANNOT_RECOVER_REMOTE", "[Co-op] 他のプレイヤーの宇宙船を回収することはできません！");
            Add(l, "MSG_VESSEL_SYNCING", "[Co-op] 宇宙船は同期中です。数秒お待ちください...");
            Add(l, "MSG_BOARDED_VESSEL", "[Co-op] 宇宙船 {0} に搭乗しました (役割: {1})");
            Add(l, "MSG_LOADING_CREW_VESSEL", "[Co-op] 乗組員の宇宙船をロード中...");
            Add(l, "MSG_ATMO_WARP_BLOCKED", "[Co-op] 大気圏内では通常のワープは使用できません！物理ワープ (Alt + .) を使用してください");
            Add(l, "MSG_VOTED_YES", "[Co-op] 時間加速に「賛成」と投票しました。");
            Add(l, "MSG_VOTED_NO", "[Co-op] 時間加速を拒否しました。");
            Add(l, "MSG_WARP_REJECTED", "[Co-op] ワープ要求が拒否されました: {0}！");
            Add(l, "MSG_WARP_STARTED", "[Co-op] 時間加速 -> {0:N0}x");
            Add(l, "MSG_WARP_DECLINED_ALL", "[Co-op] 時間加速要求が拒否されました。");
            Add(l, "MSG_TIME_DRIFT", "[Co-op] サーバーと時間が {0:F0} 秒ズレています (ポーズ)。宇宙センター移動時に同期されます。");
            Add(l, "MSG_WARP_PROPOSAL", "[Co-op] ワープ要求: プレイヤー {0} が {1:N0}x を提案！ [Y] - はい, [N] - いいえ");
            Add(l, "MSG_MILESTONE", "[Co-op] 達成記録: {0}");
            Add(l, "MSG_CHECKSUM_SENT", "[Co-op] チェックサム確認を送信しました...");
            Add(l, "MSG_CAREER_SENT", "[Co-op] ローカルキャリアデータを送信しました。");

            // === SIMPLIFIED CHINESE ===
            l = "zh-cn";
            Add(l, "TAB_NETWORK", "网络");
            Add(l, "TAB_CAREER", "生涯");
            Add(l, "TAB_COPILOT", "乘员");
            Add(l, "TAB_UNIVERSE", "宇宙");
            Add(l, "NET_MODE_HOST", "创建服务器");
            Add(l, "NET_MODE_JOIN", "连接");
            Add(l, "STATUS_NOT_CONNECTED", "未连接");
            Add(l, "STATUS_DISCONNECTED", "已断开");
            Add(l, "STATUS_CONNECTING", "连接中...");
            Add(l, "STATUS_SERVER_STOPPED", "服务器已停止");
            Add(l, "YOUR_NICKNAME", "你的昵称:");
            Add(l, "HOST_IP_LABEL", "服务器IP (0.0.0.0 = 监听全部):");
            Add(l, "PORT_LABEL", "端口 (默认 25565):");
            Add(l, "PASSWORD_OPTIONAL", "密码 (可选，可留空):");
            Add(l, "PASSWORD_JOIN", "密码 (如果服务器需要):");
            Add(l, "JOIN_IP_LABEL", "服务器IP地址:");
            Add(l, "BTN_START_SERVER", "启动服务器 (对网络开放)");
            Add(l, "BTN_STOP_SERVER", "停止服务器");
            Add(l, "BTN_CONNECT", "连接到服务器");
            Add(l, "BTN_DISCONNECT", "断开连接");
            Add(l, "SERVER_RUNNING_INGAME", "<b>服务器正在游戏内运行！</b>");
            Add(l, "SERVER_INFO", "端口: <b>{0}</b> | 密码: {1}");
            Add(l, "YES", "是");
            Add(l, "NO", "否");
            Add(l, "FRIEND_IPS", "朋友连接的IP地址:");
            Add(l, "CONNECTED_TO", "已连接到 {0}:{1}");
            Add(l, "COOP_SAVES", "合作存档:");
            Add(l, "PLAYERS_ON_SERVER", "服务器上的玩家 ({0}):");
            Add(l, "PLAYERS_IN_SESSION", "会话中的玩家 ({0}):");
            Add(l, "CAREER_FUNDS", "资金: {0:N0}");
            Add(l, "CAREER_SCIENCE", "科学: {0:N1}");
            Add(l, "CAREER_REPUTATION", "声望: {0:N0}");
            Add(l, "CAREER_REVISION", "生涯修订版本: {0}");
            Add(l, "BTN_CHECK_SYNC", "验证同步 (校验和)");
            Add(l, "BTN_SEND_CAREER", "发生涯快照到服务器");
            Add(l, "CREW_NOT_CONNECTED", "连接到服务器或启动主机以查看好友的载具并管理乘员角色。");
            Add(l, "OTHER_VESSELS_HEADER", "<b>其他玩家的载具:</b>");
            Add(l, "NO_OTHER_VESSELS", "目前没有其他玩家在驾驶载具。");
            Add(l, "FLYING_VESSEL", "<b>{0}</b> 正在驾驶: {1}");
            Add(l, "ROLE_PILOT", "驾驶员");
            Add(l, "ROLE_COPILOT", "副驾驶");
            Add(l, "ROLE_ENGINEER", "工程师");
            Add(l, "ROLE_OBSERVER", "观察者");
            Add(l, "CURRENT_ACTIVE_VESSEL", "当前活动载具: <b>{0}</b>");
            Add(l, "YOUR_ROLE", "你的角色: <b>{0}</b>");
            Add(l, "MODE_MAIN_PILOT", "<color=green>模式: 你正在驾驶载具 (主驾驶员)</color>");
            Add(l, "MODE_CREW_MEMBER", "<color=yellow>模式: 你在好友的载具乘员组中</color>");
            Add(l, "CHANGE_ROLE_HEADER", "更改当前载具上的角色:");
            Add(l, "CREW_COMMANDS", "乘员指令:");
            Add(l, "CMD_GEAR", "起落架");
            Add(l, "CMD_LIGHTS", "灯光");
            Add(l, "CMD_BRAKES", "刹车");
            Add(l, "CMD_STAGE", "分级");
            Add(l, "BTN_BOARD_COPILOT", "作为副驾驶登机");
            Add(l, "BTN_BOARD_ENGINEER", "作为工程师登机");
            Add(l, "BTN_BOARD_OBSERVER", "观察者");
            Add(l, "WARP_VOTE_TITLE", "<b>时间加速请求: 玩家 {0} -> {1:N0}x</b>");
            Add(l, "WARP_VOTES", "投票: {0} / {1}");
            Add(l, "WARP_ACCEPT", "接受 [Y]");
            Add(l, "WARP_DECLINE", "拒绝 [N]");
            Add(l, "PAUSE_LOCAL_WARNING", "<color=yellow>[Co-op] 暂停仅在本地生效 - 服务器时间继续推进。</color>");
            Add(l, "LAUNCH_BLOCKED_TITLE", "<color=red><b>[Co-op] 发射已阻止！</b></color> 发射场地被占用: <b>{0}</b>");
            Add(l, "LAUNCH_BLOCKED_SUB", "请等待玩家起飞或清理发射台。");
            Add(l, "WINDOW_FOOTER_TOGGLE", "隐藏 / 显示窗口: [F10]");
            Add(l, "STATUS_PREFIX", "状态: {0}");
            Add(l, "MOD_VERSION_LABEL", "Mod版本: v{0}");
            Add(l, "BTN_CHECK_UPDATES", "检查更新");
            Add(l, "BTN_UPDATE_AVAILABLE", "有可用更新 {0} - 下载并重启KSP");
            Add(l, "MSG_CREW_CRASHED", "[Co-op] 乘员载具已坠毁！");
            Add(l, "MSG_CREW_RECOVERED", "[Co-op] 乘员载具已回收。返回航天中心...");
            Add(l, "MSG_JOINED_OBSERVER", "[Co-op] 你已以旁观者模式 (观察者) 进入好友的载具。");
            Add(l, "MSG_DISCONNECTED_PREFIX", "[Co-op] 已断开: {0}");
            Add(l, "MSG_LOST_CONNECTION", "[Co-op] 与服务器的连接已丢失。正在返回主菜单...");
            Add(l, "MSG_LOW_FPS", "[Co-op] 在其他玩家附近物理FPS较低 - 接近时可能会出现顿挫。");
            Add(l, "MSG_SERVER_STARTED", "[Co-op] 服务器已启动！端口: {0}");
            Add(l, "MSG_CONNECT_ERROR", "[Co-op] 连接错误: {0}");
            Add(l, "MSG_DOCKING_COMPLETE", "[Co-op] 对接完成！载具已合并为一个乘员组。");
            Add(l, "MSG_VESSEL_TOO_LARGE", "[Co-op] 载具 '{0}' 太大无法传输 ({1} MB)。");
            Add(l, "MSG_VESSEL_APPEARED", "[Co-op] 载具已出现: {0}");
            Add(l, "MSG_CANNOT_RECOVER_REMOTE", "[Co-op] 你不能回收其他玩家的载具！");
            Add(l, "MSG_VESSEL_SYNCING", "[Co-op] 载具仍在同步中。请等待几秒...");
            Add(l, "MSG_BOARDED_VESSEL", "[Co-op] 你已登上载具 {0} (角色: {1})");
            Add(l, "MSG_LOADING_CREW_VESSEL", "[Co-op] 正在加载乘员载具...");
            Add(l, "MSG_ATMO_WARP_BLOCKED", "[Co-op] 大气层内不可使用标准加速！请使用物理加速 (Alt + .)");
            Add(l, "MSG_VOTED_YES", "[Co-op] 你投票赞成时间加速。");
            Add(l, "MSG_VOTED_NO", "[Co-op] 你拒绝了时间加速。");
            Add(l, "MSG_WARP_REJECTED", "[Co-op] 时间加速请求被拒绝: {0}！");
            Add(l, "MSG_WARP_STARTED", "[Co-op] 时间加速 -> {0:N0}x");
            Add(l, "MSG_WARP_DECLINED_ALL", "[Co-op] 时间加速请求已被拒绝。");
            Add(l, "MSG_TIME_DRIFT", "[Co-op] 你的时间与服务器相差 {0:F0} 秒 (暂停)。返回航天中心时将重新同步。");
            Add(l, "MSG_WARP_PROPOSAL", "[Co-op] 时间加速请求: 玩家 {0} 提议 {1:N0}x！ [Y] - 是, [N] - 否");
            Add(l, "MSG_MILESTONE", "[Co-op] 里程碑: {0}");
            Add(l, "MSG_CHECKSUM_SENT", "[Co-op] 校验和验证已发送...");
            Add(l, "MSG_CAREER_SENT", "[Co-op] 本地生涯数据已发送。");

            // === BRAZILIAN PORTUGUESE ===
            l = "pt-br";
            Add(l, "TAB_NETWORK", "Rede");
            Add(l, "TAB_CAREER", "Carreira");
            Add(l, "TAB_COPILOT", "Tripulação");
            Add(l, "TAB_UNIVERSE", "Universo");
            Add(l, "NET_MODE_HOST", "Criar servidor");
            Add(l, "NET_MODE_JOIN", "Conectar");
            Add(l, "STATUS_NOT_CONNECTED", "Não conectado");
            Add(l, "STATUS_DISCONNECTED", "Desconectado");
            Add(l, "STATUS_CONNECTING", "Conectando...");
            Add(l, "STATUS_SERVER_STOPPED", "Servidor parado");
            Add(l, "YOUR_NICKNAME", "Seu apelido:");
            Add(l, "HOST_IP_LABEL", "IP do servidor (0.0.0.0 = ouvir tudo):");
            Add(l, "PORT_LABEL", "Porta (padrão 25565):");
            Add(l, "PASSWORD_OPTIONAL", "Senha (opcional, pode ser vazia):");
            Add(l, "PASSWORD_JOIN", "Senha (se exigida pelo servidor):");
            Add(l, "JOIN_IP_LABEL", "Endereço IP do servidor:");
            Add(l, "BTN_START_SERVER", "Iniciar servidor (Abrir para rede)");
            Add(l, "BTN_STOP_SERVER", "Parar servidor");
            Add(l, "BTN_CONNECT", "Conectar ao servidor");
            Add(l, "BTN_DISCONNECT", "Desconectar");
            Add(l, "SERVER_RUNNING_INGAME", "<b>O servidor está rodando diretamente no jogo!</b>");
            Add(l, "SERVER_INFO", "Porta: <b>{0}</b> | Senha: {1}");
            Add(l, "YES", "Sim");
            Add(l, "NO", "Não");
            Add(l, "FRIEND_IPS", "Endereços IP para amigos conectarem:");
            Add(l, "CONNECTED_TO", "Conectado a {0}:{1}");
            Add(l, "COOP_SAVES", "Salvamentos cooperativos:");
            Add(l, "PLAYERS_ON_SERVER", "Jogadores no servidor ({0}):");
            Add(l, "PLAYERS_IN_SESSION", "Jogadores na sessão ({0}):");
            Add(l, "CAREER_FUNDS", "Fundos: {0:N0}");
            Add(l, "CAREER_SCIENCE", "Ciência: {0:N1}");
            Add(l, "CAREER_REPUTATION", "Reputação: {0:N0}");
            Add(l, "CAREER_REVISION", "Revisão da carreira: {0}");
            Add(l, "BTN_CHECK_SYNC", "Verificar sincronização (Checksum)");
            Add(l, "BTN_SEND_CAREER", "Enviar captura de carreira ao servidor");
            Add(l, "CREW_NOT_CONNECTED", "Conecte-se a um servidor ou inicie um host para ver as naves de amigos e gerenciar as funções da tripulação.");
            Add(l, "OTHER_VESSELS_HEADER", "<b>Naves de outros jogadores:</b>");
            Add(l, "NO_OTHER_VESSELS", "Nenhum outro jogador está pilotando naves atualmente.");
            Add(l, "FLYING_VESSEL", "<b>{0}</b> está voando: {1}");
            Add(l, "ROLE_PILOT", "Piloto");
            Add(l, "ROLE_COPILOT", "Copiloto");
            Add(l, "ROLE_ENGINEER", "Engenheiro");
            Add(l, "ROLE_OBSERVER", "Observador");
            Add(l, "CURRENT_ACTIVE_VESSEL", "Nave ativa atual: <b>{0}</b>");
            Add(l, "YOUR_ROLE", "Sua função: <b>{0}</b>");
            Add(l, "MODE_MAIN_PILOT", "<color=green>Modo: Você está pilotando a nave (Piloto principal)</color>");
            Add(l, "MODE_CREW_MEMBER", "<color=yellow>Modo: Você está na tripulação da nave de um amigo</color>");
            Add(l, "CHANGE_ROLE_HEADER", "Mudar função na nave atual:");
            Add(l, "CREW_COMMANDS", "Comandos da tripulação:");
            Add(l, "CMD_GEAR", "Trem");
            Add(l, "CMD_LIGHTS", "Luzes");
            Add(l, "CMD_BRAKES", "Freios");
            Add(l, "CMD_STAGE", "ESTÁGIO");
            Add(l, "BTN_BOARD_COPILOT", "Embarcar como Copiloto");
            Add(l, "BTN_BOARD_ENGINEER", "Embarcar como Engenheiro");
            Add(l, "BTN_BOARD_OBSERVER", "Observador");
            Add(l, "WARP_VOTE_TITLE", "<b>Pedido de avanço no tempo: Jogador {0} -> {1:N0}x</b>");
            Add(l, "WARP_VOTES", "Votos: {0} / {1}");
            Add(l, "WARP_ACCEPT", "Aceitar [Y]");
            Add(l, "WARP_DECLINE", "Recusar [N]");
            Add(l, "PAUSE_LOCAL_WARNING", "<color=yellow>[Co-op] A pausa é apenas local - o tempo do servidor continua avançando.</color>");
            Add(l, "LAUNCH_BLOCKED_TITLE", "<color=red><b>[Co-op] LANÇAMENTO BLOQUEADO!</b></color> Plataforma ocupada: <b>{0}</b>");
            Add(l, "LAUNCH_BLOCKED_SUB", "Aguarde o jogador decolar ou liberar a plataforma.");
            Add(l, "WINDOW_FOOTER_TOGGLE", "Ocultar / mostrar janela: [F10]");
            Add(l, "STATUS_PREFIX", "Status: {0}");
            Add(l, "MOD_VERSION_LABEL", "Versão do mod: v{0}");
            Add(l, "BTN_CHECK_UPDATES", "Verificar atualizações");
            Add(l, "BTN_UPDATE_AVAILABLE", "Atualização disponível {0} - Baixar e reiniciar o KSP");
            Add(l, "MSG_CREW_CRASHED", "[Co-op] A nave da tripulação caiu!");
            Add(l, "MSG_CREW_RECOVERED", "[Co-op] Nave recuperada. Retornando ao Centro Espacial...");
            Add(l, "MSG_JOINED_OBSERVER", "[Co-op] Você entrou na nave do amigo em modo espectador (Observador).");
            Add(l, "MSG_DISCONNECTED_PREFIX", "[Co-op] Desconectado: {0}");
            Add(l, "MSG_LOST_CONNECTION", "[Co-op] Conexão com o servidor perdida. Retornando ao menu principal...");
            Add(l, "MSG_LOW_FPS", "[Co-op] FPS de física baixo perto de outro jogador - movimentos bruscos são possíveis.");
            Add(l, "MSG_SERVER_STARTED", "[Co-op] Servidor iniciado! Porta: {0}");
            Add(l, "MSG_CONNECT_ERROR", "[Co-op] Erro de conexão: {0}");
            Add(l, "MSG_DOCKING_COMPLETE", "[Co-op] Acoplamento concluído! As naves foram fundidas em uma única tripulação.");
            Add(l, "MSG_VESSEL_TOO_LARGE", "[Co-op] A nave '{0}' é grande demais para transmitir ({1} MB).");
            Add(l, "MSG_VESSEL_APPEARED", "[Co-op] Nave apareceu: {0}");
            Add(l, "MSG_CANNOT_RECOVER_REMOTE", "[Co-op] Você não pode recuperar a nave de outro jogador!");
            Add(l, "MSG_VESSEL_SYNCING", "[Co-op] A nave ainda está sincronizando. Aguarde alguns segundos...");
            Add(l, "MSG_BOARDED_VESSEL", "[Co-op] Você embarcou na nave {0} (Função: {1})");
            Add(l, "MSG_LOADING_CREW_VESSEL", "[Co-op] Carregando nave da tripulação...");
            Add(l, "MSG_ATMO_WARP_BLOCKED", "[Co-op] O avanço normal não está disponível na atmosfera! Use o avanço de física (Alt + .)");
            Add(l, "MSG_VOTED_YES", "[Co-op] Você votou SIM para o avanço no tempo.");
            Add(l, "MSG_VOTED_NO", "[Co-op] Você recusou o avanço no tempo.");
            Add(l, "MSG_WARP_REJECTED", "[Co-op] Pedido de avanço recusado: {0}!");
            Add(l, "MSG_WARP_STARTED", "[Co-op] Avanço no tempo -> {0:N0}x");
            Add(l, "MSG_WARP_DECLINED_ALL", "[Co-op] Pedido de avanço recusado.");
            Add(l, "MSG_TIME_DRIFT", "[Co-op] Seu tempo desviou {0:F0} s do servidor (pausa). Será sincronizado ao entrar no Centro Espacial.");
            Add(l, "MSG_WARP_PROPOSAL", "[Co-op] Pedido de avanço: Jogador {0} propõe {1:N0}x! [Y] - Sim, [N] - Não.");
            Add(l, "MSG_MILESTONE", "[Co-op] Marco: {0}");
            Add(l, "MSG_CHECKSUM_SENT", "[Co-op] Verificação de checksum enviada...");
            Add(l, "MSG_CAREER_SENT", "[Co-op] Captura de carreira local enviada.");

            InitExtraTranslations();
            InitFullTranslations();
        }

        private static void InitExtraTranslations()
        {
            void Set(string key, string en, string ru, string es, string de, string fr, string it, string ja, string zh, string pt)
            {
                Add("en-us", key, en);
                Add("ru", key, ru);
                Add("es-es", key, es);
                Add("de-de", key, de);
                Add("fr-fr", key, fr);
                Add("it-it", key, it);
                Add("ja", key, ja);
                Add("zh-cn", key, zh);
                Add("pt-br", key, pt);
            }

            Set("WINDOW_TITLE",
                "KSP Co-op Career Multiplayer",
                "KSP Co-op Мультиплеер карьеры",
                "KSP Co-op Multijugador de Carrera",
                "KSP Co-op Karriere-Mehrspieler",
                "KSP Co-op Multijoueur Carrière",
                "KSP Co-op Multigiocatore Carriera",
                "KSP Co-op キャリアマルチプレイ",
                "KSP Co-op 生涯多人联机",
                "KSP Co-op Multijogador de Carreira");

            Set("BTN_QUICKSAVE",
                "Quicksave (F5)",
                "Быстрое сохранение (F5)",
                "Guardado rápido (F5)",
                "Schnellspeichern (F5)",
                "Sauvegarde rapide (F5)",
                "Salvataggio rapido (F5)",
                "クイックセーブ (F5)",
                "快速保存 (F5)",
                "Salvamento rápido (F5)");

            Set("BTN_QUICKLOAD",
                "Quickload (F9)",
                "Быстрая загрузка (F9)",
                "Carga rápida (F9)",
                "Schnellladen (F9)",
                "Chargement rapide (F9)",
                "Caricamento rapido (F9)",
                "クイックロード (F9)",
                "快速加载 (F9)",
                "Carregamento rápido (F9)");

            Set("MSG_COMPAT_KSP_VER",
                "KSP {0}.{1}.{2} (expected 1.12.5)",
                "KSP {0}.{1}.{2} (ожидалась 1.12.5)",
                "KSP {0}.{1}.{2} (se esperaba 1.12.5)",
                "KSP {0}.{1}.{2} (erwartet 1.12.5)",
                "KSP {0}.{1}.{2} (attendu 1.12.5)",
                "KSP {0}.{1}.{2} (atteso 1.12.5)",
                "KSP {0}.{1}.{2} (推奨 1.12.5)",
                "KSP {0}.{1}.{2} (预期 1.12.5)",
                "KSP {0}.{1}.{2} (esperado 1.12.5)");

            Set("MSG_COMPAT_MOD",
                "conflicting mod {0}",
                "конфликтный мод {0}",
                "mod conflictivo {0}",
                "Konflikt-Mod {0}",
                "mod conflictuel {0}",
                "mod in conflitto {0}",
                "競合するMod {0}",
                "冲突的Mod {0}",
                "mod conflitante {0}");

            Set("MSG_PAD_OCCUPIED",
                "[Co-op] LAUNCH BLOCKED: Pad ({0}) is occupied by '{1}'!",
                "[Co-op] СТАРТ ЗАБЛОКИРОВАН: Площадка ({0}) занята кораблём '{1}'!",
                "[Co-op] LANZAMIENTO BLOQUEADO: Plataforma ({0}) ocupada por '{1}'!",
                "[Co-op] START BLOCKIERT: Startplatz ({0}) belegt durch '{1}'!",
                "[Co-op] LANCEMENT BLOQUÉ : Pas de tir ({0}) occupé par '{1}' !",
                "[Co-op] LANCIO BLOCCATO: Piattaforma ({0}) occupata da '{1}'!",
                "[Co-op] 発射がブロックされました: 発射場 ({0}) は '{1}' が使用中です！",
                "[Co-op] 发射已阻止: 发射台 ({0}) 已被 '{1}' 占用！",
                "[Co-op] LANÇAMENTO BLOQUEADO: Plataforma ({0}) ocupada por '{1}'!");

            Set("STATUS_DISCONNECTED_REASON",
                "Disconnected: {0}",
                "Отключено: {0}",
                "Desconectado: {0}",
                "Getrennt: {0}",
                "Déconnecté : {0}",
                "Disconnesso: {0}",
                "切断: {0}",
                "已断开: {0}",
                "Desconectado: {0}");

            Set("STATUS_ERROR_GAME_JOIN",
                "Game join error: {0}",
                "Ошибка входа в игру: {0}",
                "Error al entrar al juego: {0}",
                "Fehler beim Spielbeitritt: {0}",
                "Erreur d'entrée en jeu : {0}",
                "Errore di accesso al gioco: {0}",
                "ゲーム参加エラー: {0}",
                "进入游戏错误: {0}",
                "Erro ao entrar no jogo: {0}");

            Set("STATUS_SERVER_BOUND",
                "Server running on port {0}",
                "Сервер запущен на порту {0}",
                "Servidor en ejecución en puerto {0}",
                "Server läuft auf Port {0}",
                "Serveur lancé sur le port {0}",
                "Server avviato sulla porta {0}",
                "サーバー起動中 (ポート {0})",
                "服务器已在端口 {0} 启动",
                "Servidor rodando na porta {0}");

            Set("STATUS_SERVER_START_FAIL",
                "Server start error: {0}",
                "Ошибка запуска сервера: {0}",
                "Error al iniciar servidor: {0}",
                "Server-Startfehler: {0}",
                "Erreur de démarrage du serveur : {0}",
                "Errore avvio server: {0}",
                "サーバー起動エラー: {0}",
                "服务器启动错误: {0}",
                "Erro ao iniciar servidor: {0}");

            Set("STATUS_AUTH_REJECT",
                "Join rejected: {0}",
                "Отказ входа: {0}",
                "Acceso denegado: {0}",
                "Beitritt abgelehnt: {0}",
                "Connexion refusée : {0}",
                "Accesso rifiutato: {0}",
                "参加拒否: {0}",
                "拒绝加入: {0}",
                "Entrada recusada: {0}");

            Set("STATUS_HOSTING",
                "Host: {0} (ID {1}) | Port {2}",
                "Хост: {0} (ID {1}) | Порт {2}",
                "Host: {0} (ID {1}) | Puerto {2}",
                "Host: {0} (ID {1}) | Port {2}",
                "Hôte : {0} (ID {1}) | Port {2}",
                "Host: {0} (ID {1}) | Porta {2}",
                "ホスト: {0} (ID {1}) | ポート {2}",
                "主机: {0} (ID {1}) | 端口 {2}",
                "Host: {0} (ID {1}) | Porta {2}");

            Set("STATUS_CONNECTED_CLIENT",
                "Connected: {0} (ID {1})",
                "Подключено: {0} (ID {1})",
                "Conectado: {0} (ID {1})",
                "Verbunden: {0} (ID {1})",
                "Connecté : {0} (ID {1})",
                "Connesso: {0} (ID {1})",
                "接続済み: {0} (ID {1})",
                "已连接: {0} (ID {1})",
                "Conectado: {0} (ID {1})");

            Set("STATUS_SERVER_STOPPED_REASON",
                "Server stopped: {0}",
                "Сервер остановлен: {0}",
                "Servidor detenido: {0}",
                "Server gestoppt: {0}",
                "Serveur arrêté : {0}",
                "Server fermato: {0}",
                "サーバー停止: {0}",
                "服务器已停止: {0}",
                "Servidor parado: {0}");

            Set("STATUS_INVALID_PORT",
                "Invalid port (1-65535)",
                "Некорректный порт (1-65535)",
                "Puerto inválido (1-65535)",
                "Ungültiger Port (1-65535)",
                "Port invalide (1-65535)",
                "Porta non valida (1-65535)",
                "無効なポート (1-65535)",
                "无效端口 (1-65535)",
                "Porta inválida (1-65535)");

            Set("MSG_CONNECTED_ID",
                "[Co-op] Connected to server! (ID: {0})",
                "[Co-op] Подключено к серверу! (ID: {0})",
                "[Co-op] ¡Conectado al servidor! (ID: {0})",
                "[Co-op] Mit Server verbunden! (ID: {0})",
                "[Co-op] Connecté au serveur ! (ID : {0})",
                "[Co-op] Connesso al server! (ID: {0})",
                "[Co-op] サーバーに接続しました！ (ID: {0})",
                "[Co-op] 已连接到服务器！ (ID: {0})",
                "[Co-op] Conectado ao servidor! (ID: {0})");

            Set("MSG_DLC_MISMATCH",
                "[Co-op] Warning: DLC mismatch ({0}). Vessels with missing DLC parts will be hidden.",
                "[Co-op] Внимание: несовпадение DLC ({0}). Корабли с деталями отсутствующих DLC будут скрыты.",
                "[Co-op] Aviso: discrepancia de DLC ({0}). Se ocultarán las naves con piezas faltantes.",
                "[Co-op] Warnung: DLC-Abweichung ({0}). Schiffe mit fehlenden DLC-Teilen werden ausgeblendet.",
                "[Co-op] Attention : différence de DLC ({0}). Les vaisseaux avec des pièces manquantes seront masqués.",
                "[Co-op] Attenzione: mismatch DLC ({0}). I veicoli con parti mancanti saranno nascosti.",
                "[Co-op] 警告: DLCの不一致 ({0})。不足しているDLCパーツを含む宇宙船は非表示になります。",
                "[Co-op] 警告: DLC不匹配 ({0})。缺少DLC部件的载具将被隐藏。",
                "[Co-op] Aviso: incompatibilidade de DLC ({0}). Naves com peças ausentes serão ocultadas.");

            Set("MSG_COMPAT_WARN",
                "[Co-op] Compatibility: {0}",
                "[Co-op] Совместимость: {0}",
                "[Co-op] Compatibilidad: {0}",
                "[Co-op] Kompatibilität: {0}",
                "[Co-op] Compatibilité : {0}",
                "[Co-op] Compatibilità: {0}",
                "[Co-op] 互換性: {0}",
                "[Co-op] 兼容性: {0}",
                "[Co-op] Compatibilidade: {0}");

            Set("MSG_QUICKSAVE_DONE",
                "[Co-op] Quicksave '{0}' (UT={1:F0})",
                "[Co-op] Быстрое сохранение '{0}' (UT={1:F0})",
                "[Co-op] Guardado rápido '{0}' (UT={1:F0})",
                "[Co-op] Schnellspeicherung '{0}' (UT={1:F0})",
                "[Co-op] Sauvegarde rapide '{0}' (UT={1:F0})",
                "[Co-op] Salvataggio rapido '{0}' (UT={1:F0})",
                "[Co-op] クイックセーブ '{0}' (UT={1:F0})",
                "[Co-op] 快速保存 '{0}' (UT={1:F0})",
                "[Co-op] Salvamento rápido '{0}' (UT={1:F0})");

            Set("MSG_QUICKLOAD_DONE",
                "[Co-op] Quickload '{0}' -> UT={1:F0}",
                "[Co-op] Быстрая загрузка '{0}' -> UT={1:F0}",
                "[Co-op] Carga rápida '{0}' -> UT={1:F0}",
                "[Co-op] Schnellladen '{0}' -> UT={1:F0}",
                "[Co-op] Chargement rapide '{0}' -> UT={1:F0}",
                "[Co-op] Caricamento rapido '{0}' -> UT={1:F0}",
                "[Co-op] クイックロード '{0}' -> UT={1:F0}",
                "[Co-op] 快速加载 '{0}' -> UT={1:F0}",
                "[Co-op] Carregamento rápido '{0}' -> UT={1:F0}");

            Set("MSG_SERVER_STOPPED_RETURN",
                "[Co-op] {0} Returning to main menu...",
                "[Co-op] {0} Возврат в главное меню...",
                "[Co-op] {0} Volviendo al menú principal...",
                "[Co-op] {0} Rückkehr zum Hauptmenü...",
                "[Co-op] {0} Retour au menu principal...",
                "[Co-op] {0} Ritorno al menu principale...",
                "[Co-op] {0} メインメニューに戻ります...",
                "[Co-op] {0} 正在返回主菜单...",
                "[Co-op] {0} Retornando ao menu principal...");

            Set("MSG_PLAYER_JOINED",
                "[Co-op] Player {0} joined the server!",
                "[Co-op] Игрок {0} зашёл на сервер!",
                "[Co-op] ¡El jugador {0} se unió al servidor!",
                "[Co-op] Spieler {0} ist dem Server beigetreten!",
                "[Co-op] Le joueur {0} a rejoint le serveur !",
                "[Co-op] Il giocatore {0} si è unito al server!",
                "[Co-op] プレイヤー {0} がサーバーに参加しました！",
                "[Co-op] 玩家 {0} 加入了服务器！",
                "[Co-op] O jogador {0} entrou no servidor!");

            Set("MSG_PLAYER_LEFT",
                "[Co-op] Player {0} left the server.",
                "[Co-op] Игрок {0} вышел с сервера.",
                "[Co-op] El jugador {0} salió del servidor.",
                "[Co-op] Spieler {0} hat den Server verlassen.",
                "[Co-op] Le joueur {0} a quitté le serveur.",
                "[Co-op] Il giocatore {0} ha lasciato il server.",
                "[Co-op] プレイヤー {0} がサーバーから退出しました。",
                "[Co-op] 玩家 {0} 离开了服务器。",
                "[Co-op] O jogador {0} saiu do servidor.");

            Set("MSG_ROLE_ASSIGNED",
                "[Co-op] Your role on vessel: {0}",
                "[Co-op] Ваша роль на корабле: {0}",
                "[Co-op] Tu rol en la nave: {0}",
                "[Co-op] Deine Rolle auf dem Schiff: {0}",
                "[Co-op] Votre rôle sur le vaisseau : {0}",
                "[Co-op] Il tuo ruolo sul veicolo: {0}",
                "[Co-op] 宇宙船での役割: {0}",
                "[Co-op] 你在载具上的角色: {0}",
                "[Co-op] Sua função na nave: {0}");

            Set("MSG_ACTION_BLOCKED",
                "[Co-op] Action {0} is not available for role {1}",
                "[Co-op] Действие {0} недоступно для роли {1}",
                "[Co-op] Acción {0} no disponible para el rol {1}",
                "[Co-op] Aktion {0} ist für Rolle {1} nicht verfügbar",
                "[Co-op] Action {0} indisponible pour le rôle {1}",
                "[Co-op] Azione {0} non disponibile per il ruolo {1}",
                "[Co-op] 操作 {0} は役割 {1} では使用できません",
                "[Co-op] 操作 {0} 对角色 {1} 不可用",
                "[Co-op] Ação {0} não disponível para a função {1}");

            Set("MSG_STAGE_ACTIVATED",
                "[Co-op] Stage activated!",
                "[Co-op] Активирована ступень!",
                "[Co-op] ¡Etapa activada!",
                "[Co-op] Stufe aktiviert!",
                "[Co-op] Étage activé !",
                "[Co-op] Stadio attivato!",
                "[Co-op] ステージが作動しました！",
                "[Co-op] 分级已激活！",
                "[Co-op] Estágio ativado!");

            Set("MSG_PART_MISSING",
                "[Co-op] Vessel '{0}' skipped: missing part '{1}' (missing mod/DLC).",
                "[Co-op] Корабль '{0}' пропущен: отсутствует деталь '{1}' (нет мода/DLC).",
                "[Co-op] Nave '{0}' omitida: falta la pieza '{1}' (falta mod/DLC).",
                "[Co-op] Schiff '{0}' übersprungen: Teil '{1}' fehlt (Mod/DLC fehlt).",
                "[Co-op] Vaisseau '{0}' ignoré : pièce '{1}' manquante (mod/DLC manquant).",
                "[Co-op] Veicolo '{0}' saltato: parte '{1}' mancante (mod/DLC mancante).",
                "[Co-op] 宇宙船 '{0}' をスキップ: パーツ '{1}' が不足しています (Mod/DLC不足)。",
                "[Co-op] 已跳过载具 '{0}': 缺少部件 '{1}' (缺少Mod/DLC)。",
                "[Co-op] Nave '{0}' ignorada: peça '{1}' ausente (falta mod/DLC).");

            Set("MSG_VESSELS_DOCKED",
                "[Co-op] Vessels docked: {0}",
                "[Co-op] Корабли состыкованы: {0}",
                "[Co-op] Naves acopladas: {0}",
                "[Co-op] Schiffe gekoppelt: {0}",
                "[Co-op] Vaisseaux amarrés : {0}",
                "[Co-op] Veicoli agganciati: {0}",
                "[Co-op] 宇宙船がドッキングしました: {0}",
                "[Co-op] 载具已对接: {0}",
                "[Co-op] Naves acopladas: {0}");

            Set("UPDATER_CHECKING",
                "Checking for updates...",
                "Проверка обновлений...",
                "Buscando actualizaciones...",
                "Suche nach Updates...",
                "Vérification des mises à jour...",
                "Controllo aggiornamenti...",
                "アップデートを確認中...",
                "正在检查更新...",
                "Verificando atualizações...");

            Set("UPDATER_AVAILABLE",
                "New version available: {0} (current v{1})",
                "Доступна новая версия: {0} (текущая v{1})",
                "Nueva versión disponible: {0} (actual v{1})",
                "Neue Version verfügbar: {0} (aktuell v{1})",
                "Nouvelle version disponible : {0} (actuelle v{1})",
                "Nuova versione disponibile: {0} (attuale v{1})",
                "新しいバージョンが利用可能: {0} (現在 v{1})",
                "发现新版本: {0} (当前 v{1})",
                "Nova versão disponível: {0} (atual v{1})");

            Set("UPDATER_LATEST",
                "You have the latest version (v{0}).",
                "У вас актуальная версия (v{0}).",
                "Tienes la última versión (v{0}).",
                "Du hast die neueste Version (v{0}).",
                "Vous avez la dernière version (v{0}).",
                "Hai l'ultima versione (v{0}).",
                "最新バージョンです (v{0})。",
                "你已是最新版本 (v{0})。",
                "Você já tem a versão mais recente (v{0}).");

            Set("UPDATER_NOT_FOUND",
                "Could not find release KSPCoop_Release.zip.",
                "Не удалось найти релиз KSPCoop_Release.zip.",
                "No se encontró KSPCoop_Release.zip.",
                "Release KSPCoop_Release.zip nicht gefunden.",
                "Archive KSPCoop_Release.zip introuvable.",
                "Archivio KSPCoop_Release.zip non trovato.",
                "リリース KSPCoop_Release.zip が見つかりませんでした。",
                "未找到发布文件 KSPCoop_Release.zip。",
                "Não foi possível encontrar KSPCoop_Release.zip.");

            Set("UPDATER_NO_RELEASES",
                "GitHub releases are not published yet.",
                "Релизы на GitHub ещё не опубликованы.",
                "Aún no hay lanzamientos publicados en GitHub.",
                "Noch keine GitHub-Releases veröffentlicht.",
                "Aucune version publiée sur GitHub pour l'instant.",
                "Nessuna release pubblicata su GitHub.",
                "GitHubにまだリリースが公開されていません。",
                "GitHub 尚未发布任何版本。",
                "Nenhum lançamento publicado no GitHub ainda.");

            Set("UPDATER_CHECK_ERROR",
                "Check error: {0}",
                "Ошибка проверки: {0}",
                "Error de verificación: {0}",
                "Prüffehler: {0}",
                "Erreur de vérification : {0}",
                "Errore controllo: {0}",
                "確認エラー: {0}",
                "检查出错: {0}",
                "Erro ao verificar: {0}");

            Set("UPDATER_NO_URL",
                "No download link available.",
                "Нет ссылки для скачивания.",
                "No hay enlace de descarga.",
                "Kein Download-Link vorhanden.",
                "Aucun lien de téléchargement.",
                "Nessun link di download.",
                "ダウンロードリンクがありません。",
                "没有可用的下载链接。",
                "Nenhum link de download disponível.");

            Set("UPDATER_DOWNLOADING",
                "Downloading update...",
                "Скачивание обновления...",
                "Descargando actualización...",
                "Lade Update herunter...",
                "Téléchargement de la mise à jour...",
                "Download aggiornamento...",
                "アップデートをダウンロード中...",
                "正在下载更新...",
                "Baixando atualização...");

            Set("UPDATER_PROGRESS",
                "Downloading: {0}%",
                "Скачивание: {0}%",
                "Descargando: {0}%",
                "Herunterladen: {0}%",
                "Téléchargement : {0}%",
                "Download: {0}%",
                "ダウンロード中: {0}%",
                "正在下载: {0}%",
                "Baixando: {0}%");

            Set("UPDATER_CORRUPT",
                "Downloaded archive is corrupted or empty.",
                "Скачанный архив повреждён или пуст.",
                "El archivo descargado está dañado o vacío.",
                "Heruntergeladenes Archiv ist beschädigt oder leer.",
                "L'archive téléchargée est corrompue ou vide.",
                "L'archivio scaricato è danneggiato o vuoto.",
                "ダウンロードしたアーカイブが破損しているか空です。",
                "下载的压缩包已损坏或为空。",
                "O arquivo baixado está corrompido ou vazio.");

            Set("UPDATER_APPLYING",
                "Applying update, KSP is closing...",
                "Применение обновления, KSP закрывается...",
                "Aplicando actualización, cerrando KSP...",
                "Update wird angewendet, KSP schließt...",
                "Application de la mise à jour, fermeture de KSP...",
                "Applicazione aggiornamento, chiusura di KSP...",
                "アップデートを適用中、KSPを終了しています...",
                "正在应用更新，KSP即将关闭...",
                "Aplicando atualização, fechando o KSP...");

            Set("UPDATER_DOWNLOAD_ERROR",
                "Download error: {0}",
                "Ошибка загрузки: {0}",
                "Error de descarga: {0}",
                "Download-Fehler: {0}",
                "Erreur de téléchargement : {0}",
                "Errore di download: {0}",
                "ダウンロードエラー: {0}",
                "下载错误: {0}",
                "Erro ao baixar: {0}");

            Set("NET_ERR_TIMEOUT",
                "Connection timed out (4.5 s). Check IP, port, firewall, VPN, or port forwarding.",
                "Тайм-аут подключения (4.5 с). Проверьте IP, порт, брандмауэр, Radmin VPN или проброс портов (NAT).",
                "Tiempo de espera agotado (4.5 s). Revisa IP, puerto, firewall o VPN.",
                "Zeitüberschreitung (4.5 s). Prüfe IP, Port, Firewall oder VPN.",
                "Délai expiré (4.5 s). Vérifiez l'IP, le port, le pare-feu ou le VPN.",
                "Timeout connessione (4.5 s). Controlla IP, porta, firewall o VPN.",
                "接続タイムアウト (4.5秒)。IP、ポート、ファイアウォール、VPNを確認してください。",
                "连接超时 (4.5秒)。请检查IP、端口、防火墙或VPN。",
                "Tempo esgotado (4.5 s). Verifique IP, porta, firewall ou VPN.");

            Set("NET_ERR_REFUSED",
                "Server refused connection. Verify the host started the server and the port is correct.",
                "Сервер отклонил подключение. Убедитесь, что хост запустил сервер и указан верный порт.",
                "El servidor rechazó la conexión. Verifica que el host esté activo y el puerto sea correcto.",
                "Server hat Verbindung abgelehnt. Prüfe ob der Host läuft und der Port stimmt.",
                "Le serveur a refusé la connexion. Vérifiez que l'hôte est lancé et que le port est correct.",
                "Il server ha rifiutato la connessione. Verifica che l'host sia avviato e la porta sia corretta.",
                "サーバーに接続を拒否されました。ホストが起動しているか、ポートが正しいか確認してください。",
                "服务器拒绝连接。请确认主机已启动服务器且端口正确。",
                "O servidor recusou a conexão. Verifique se o host iniciou o servidor e se a porta está correta.");

            Set("NET_ERR_NOT_FOUND",
                "Server address not found. Verify the IP or domain name.",
                "Адрес сервера не найден. Проверьте правильность IP или домена.",
                "Dirección del servidor no encontrada. Verifica la IP o dominio.",
                "Server-Adresse nicht gefunden. Prüfe IP oder Domain.",
                "Adresse du serveur introuvable. Vérifiez l'IP ou le domaine.",
                "Indirizzo server non trovato. Verifica l'IP o il dominio.",
                "サーバーアドレスが見つかりません。IPまたはドメインを確認してください。",
                "找不到服务器地址。请检查IP或域名。",
                "Endereço do servidor não encontrado. Verifique o IP ou domínio.");

            Set("NET_ERR_GENERIC",
                "Network error ({0}): {1}",
                "Ошибка сети ({0}): {1}",
                "Error de red ({0}): {1}",
                "Netzwerkfehler ({0}): {1}",
                "Erreur réseau ({0}) : {1}",
                "Errore di rete ({0}): {1}",
                "ネットワークエラー ({0}): {1}",
                "网络错误 ({0}): {1}",
                "Erro de rede ({0}): {1}");

            Set("GAME_LOADING_WAIT",
                "Wait, the game is still loading...",
                "Подождите, игра ещё загружается...",
                "Espera, el juego aún se está cargando...",
                "Warte, das Spiel lädt noch...",
                "Patientez, le jeu est en cours de chargement...",
                "Attendi, il gioco si sta ancora caricando...",
                "ゲームのロード中です。お待ちください...",
                "游戏仍在加载中，请稍候...",
                "Aguarde, o jogo ainda está carregando...");
        }
    }
}
