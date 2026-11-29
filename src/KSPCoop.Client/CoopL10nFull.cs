using System;

namespace KSPCoop.Client
{
    public static partial class CoopL10n
    {
        private static void InitFullTranslations()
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

            Set("ACTION_STAGE", "Stage", "Ступень", "Etapa", "Stufe", "Étage", "Stadio", "ステージ", "级", "Estágio");
            Set("ACTION_TOGGLE_SAS", "Toggle SAS", "Переключить SAS", "Alternar SAS", "SAS umschalten", "Activer/désactiver SAS", "Attiva/disattiva SAS", "SAS切替", "切换SAS", "Alternar SAS");
            Set("ACTION_TOGGLE_RCS", "Toggle RCS", "Переключить RCS", "Alternar RCS", "RCS umschalten", "Activer/désactiver RCS", "Attiva/disattiva RCS", "RCS切替", "切换RCS", "Alternar RCS");
            Set("ACTION_TOGGLE_GEAR", "Toggle Gear", "Шасси", "Tren de aterrizaje", "Fahrwerk", "Train d'atterrissage", "Carrello", "ギア", "起落架", "Trem de pouso");
            Set("ACTION_TOGGLE_LIGHTS", "Toggle Lights", "Свет", "Luces", "Lichter", "Lumières", "Luci", "ライト", "灯光", "Luzes");
            Set("ACTION_TOGGLE_BRAKES", "Toggle Brakes", "Тормоза", "Frenos", "Bremsen", "Freins", "Freno", "ブレーキ", "刹车", "Freios");
            Set("ACTION_GROUP", "Action Group", "Группа действий", "Grupo de acciones", "Aktionsgruppe", "Groupe d'action", "Gruppo azioni", "アクショングループ", "动作组", "Grupo de ação");
            Set("ACTION_SET_SAS_MODE", "Set SAS Mode", "Режим SAS", "Modo SAS", "SAS-Modus", "Mode SAS", "Modalità SAS", "SASモード", "SAS模式", "Modo SAS");

            Set("VESSEL_DEBRIS", "Debris", "Обломки", "Restos", "Trümmer", "Débris", "Detriti", "残骸", "残骸", "Destroços");
            Set("VESSEL_SPACEOBJECT", "Space Object", "Космический объект", "Objeto espacial", "Weltraumobjekt", "Objet spatial", "Oggetto spaziale", "宇宙物体", "太空物体", "Objeto espacial");
            Set("VESSEL_UNKNOWN", "Unknown", "Неизвестно", "Desconocido", "Unbekannt", "Inconnu", "Sconosciuto", "不明", "未知", "Desconhecido");
            Set("VESSEL_PROBE", "Probe", "Зонд", "Sonda", "Sonde", "Sonde", "Sonda", "探査機", "探测器", "Sonda");
            Set("VESSEL_RELAY", "Relay", "Ретранслятор", "Repetidor", "Relais", "Relais", "Relè", "中継機", "中继器", "Retransmissor");
            Set("VESSEL_ROVER", "Rover", "Ровер", "Rover", "Rover", "Rover", "Rover", "ローバー", "巡视器", "Rover");
            Set("VESSEL_LANDER", "Lander", "Посадочный модуль", "Módulo de aterrizaje", "Lander", "Atterrisseur", "Lander", "着陸機", "着陆器", "Módulo de pouso");
            Set("VESSEL_SHIP", "Ship", "Корабль", "Nave", "Schiff", "Vaisseau", "Nave", "宇宙船", "飞船", "Nave");
            Set("VESSEL_PLANE", "Plane", "Самолёт", "Avión", "Flugzeug", "Avion", "Aereo", "航空機", "飞机", "Avião");
            Set("VESSEL_STATION", "Station", "Станция", "Estación", "Station", "Station", "Stazione", "ステーション", "空间站", "Estação");
            Set("VESSEL_BASE", "Base", "База", "Base", "Basis", "Base", "Base", "基地", "基地", "Base");
            Set("VESSEL_EVA", "EVA", "Выход в космос", "EVA", "EVA", "EVA", "EVA", "EVA", "EVA", "EVA");
            Set("VESSEL_FLAG", "Flag", "Флаг", "Bandera", "Flagge", "Drapeau", "Bandiera", "旗", "旗帜", "Bandeira");
            Set("VESSEL_DEPLOYED_SCIENCE", "Deployed Science", "Развёрнутая наука", "Ciencia desplegada", "Ausgebrachte Wissenschaft", "Science déployée", "Scienza dispiegata", "展開科学", "已部署科学", "Ciência implantada");
            Set("VESSEL_DEPLOYED_SCIENCE_PART", "Science Part", "Научный прибор", "Instrumento científico", "Wissenschaftsgerät", "Instrument scientifique", "Strumento scientifico", "科学装置", "科学仪器", "Instrumento científico");
            Set("VESSEL_DROPPED_PART", "Dropped Part", "Отброшенная деталь", "Pieza desprendida", "Abgeworfenes Teil", "Pièce larguée", "Parte sganciata", "投棄パーツ", "已抛弃部件", "Peça descartada");
            Set("VESSEL_DEPLOYED_GROUND_PART", "Ground Part", "Наземный прибор", "Instrumento terrestre", "Bodengerät", "Instrument au sol", "Strumento a terra", "地上装置", "地面仪器", "Instrumento terrestre");

            Set("SCENE_FLIGHT", "Flight", "Полёт", "Vuelo", "Flug", "Vol", "Volo", "飛行", "飞行", "Voo");
            Set("SCENE_SPACECENTER", "Space Center", "ЦУП", "Centro Espacial", "Raumfahrtzentrum", "Centre spatial", "Centro spaziale", "宇宙センター", "航天中心", "Centro Espacial");
            Set("SCENE_TRACKSTATION", "Tracking Station", "Центр слежения", "Estación de seguimiento", "Tracking-Station", "Station de suivi", "Stazione di tracciamento", "追跡ステーション", "追踪站", "Estação de rastreamento");
            Set("SCENE_EDITOR", "Editor", "Редактор", "Editor", "Editor", "Éditeur", "Editor", "エディター", "编辑器", "Editor");
            Set("SCENE_MAINMENU", "Main Menu", "Главное меню", "Menú principal", "Hauptmenü", "Menu principal", "Menu principale", "メインメニュー", "主菜单", "Menu principal");
            Set("SCENE_LOADING", "Loading", "Загрузка", "Cargando", "Laden", "Chargement", "Caricamento", "読み込み中", "加载中", "Carregando");
            Set("SCENE_UNKNOWN", "Unknown", "Неизвестно", "Desconocido", "Unbekannt", "Inconnu", "Sconosciuto", "不明", "未知", "Desconhecido");

            Set("MSG_CAREER_SYNCED",
                "[Co-op] Career synced (rev {0}: {1:N0} funds, {2:N1} science)",
                "[Co-op] Карьера синхронизирована (ревизия {0}: {1:N0} средств, {2:N1} науки)",
                "[Co-op] Carrera sincronizada (rev {0}: {1:N0} fondos, {2:N1} ciencia)",
                "[Co-op] Karriere synchronisiert (Rev {0}: {1:N0} Credits, {2:N1} Wissenschaft)",
                "[Co-op] Carrière synchronisée (rév. {0} : {1:N0} crédits, {2:N1} science)",
                "[Co-op] Carriera sincronizzata (rev {0}: {1:N0} fondi, {2:N1} scienza)",
                "[Co-op] キャリアを同期しました (改訂 {0}: 資金 {1:N0}、科学 {2:N1})",
                "[Co-op] 生涯已同步（版本 {0}：资金 {1:N0}，科学 {2:N1}）",
                "[Co-op] Carreira sincronizada (rev {0}: {1:N0} fundos, {2:N1} ciência)");
            Set("MSG_PARTNER_TECH",
                "[Co-op] Partner unlocked tech: {0}",
                "[Co-op] Напарник открыл технологию: {0}",
                "[Co-op] El compañero desbloqueó: {0}",
                "[Co-op] Partner hat Technologie freigeschaltet: {0}",
                "[Co-op] Le coéquipier a débloqué : {0}",
                "[Co-op] Il compagno ha sbloccato: {0}",
                "[Co-op] 相方が技術を解放しました: {0}",
                "[Co-op] 队友解锁了科技：{0}",
                "[Co-op] O parceiro desbloqueou: {0}");
            Set("MSG_FACILITY_UPGRADED",
                "[Co-op] Facility upgraded: {0}",
                "[Co-op] Здание улучшено: {0}",
                "[Co-op] Instalación mejorada: {0}",
                "[Co-op] Gebäude verbessert: {0}",
                "[Co-op] Bâtiment amélioré : {0}",
                "[Co-op] Struttura migliorata: {0}",
                "[Co-op] 施設をアップグレードしました: {0}",
                "[Co-op] 设施已升级：{0}",
                "[Co-op] Instalação melhorada: {0}");
            Set("MSG_KERBAL_IN_FLIGHT",
                "[Co-op] That kerbal is already flying with another player.",
                "[Co-op] Выбранный кербонавт уже в полёте с другим игроком.",
                "[Co-op] Ese kerbal ya está volando con otro jugador.",
                "[Co-op] Dieser Kerbal fliegt bereits mit einem anderen Spieler.",
                "[Co-op] Ce kerbal vole déjà avec un autre joueur.",
                "[Co-op] Quel kerbal sta già volando con un altro giocatore.",
                "[Co-op] そのケルバルは別のプレイヤーと飛行中です。",
                "[Co-op] 该宇航员已在与其他玩家飞行。",
                "[Co-op] Esse kerbal já está voando com outro jogador.");
            Set("MSG_SCIENCE_MAIN_PILOT",
                "[Co-op] Science is collected by the main pilot.",
                "[Co-op] Научные данные собирает основной пилот.",
                "[Co-op] El piloto principal recoge la ciencia.",
                "[Co-op] Die Wissenschaft wird vom Hauptpiloten gesammelt.",
                "[Co-op] La science est collectée par le pilote principal.",
                "[Co-op] La scienza viene raccolta dal pilota principale.",
                "[Co-op] 科学データはメインパイロットが収集します。",
                "[Co-op] 科学数据由主驾驶员收集。",
                "[Co-op] A ciência é coletada pelo piloto principal.");
            Set("MSG_ALREADY_RECOVERED",
                "[Co-op] This vessel has already been recovered.",
                "[Co-op] Этот корабль уже был возвращён.",
                "[Co-op] Esta nave ya fue recuperada.",
                "[Co-op] Dieses Schiff wurde bereits geborgen.",
                "[Co-op] Ce vaisseau a déjà été récupéré.",
                "[Co-op] Questo veicolo è già stato recuperato.",
                "[Co-op] この機体は回収済みです。",
                "[Co-op] 该飞行器已被回收。",
                "[Co-op] Esta nave já foi recuperada.");
            Set("MSG_CONNECTION_CLOSED",
                "Connection closed by server.",
                "Соединение закрыто сервером.",
                "Conexión cerrada por el servidor.",
                "Verbindung vom Server geschlossen.",
                "Connexion fermée par le serveur.",
                "Connessione chiusa dal server.",
                "サーバーにより接続が閉じられました。",
                "服务器已关闭连接。",
                "Conexão encerrada pelo servidor.");
            Set("MSG_DESYNC_ALERT",
                "[Co-op] Career resync requested by the server.",
                "[Co-op] Сервер запросил повторную синхронизацию карьеры.",
                "[Co-op] El servidor solicitó resincronizar la carrera.",
                "[Co-op] Der Server hat eine erneute Karriere-Synchronisierung angefordert.",
                "[Co-op] Le serveur a demandé une resynchronisation de la carrière.",
                "[Co-op] Il server ha richiesto una risincronizzazione della carriera.",
                "[Co-op] サーバーがキャリアの再同期を要求しました。",
                "[Co-op] 服务器请求重新同步生涯。",
                "[Co-op] O servidor solicitou ressincronização da carreira.");
            Set("MSG_SERVER_SHUTDOWN",
                "[Co-op] The host stopped the server.",
                "[Co-op] Хост остановил сервер.",
                "[Co-op] El anfitrión detuvo el servidor.",
                "[Co-op] Der Host hat den Server gestoppt.",
                "[Co-op] L'hôte a arrêté le serveur.",
                "[Co-op] L'host ha fermato il server.",
                "[Co-op] ホストがサーバーを停止しました。",
                "[Co-op] 主机已停止服务器。",
                "[Co-op] O anfitrião parou o servidor.");
            Set("STATUS_ERROR_GENERIC",
                "Error: {0}",
                "Ошибка: {0}",
                "Error: {0}",
                "Fehler: {0}",
                "Erreur : {0}",
                "Errore: {0}",
                "エラー: {0}",
                "错误：{0}",
                "Erro: {0}");

            Set("MY_VESSELS_HEADER",
                "<b>My vessels:</b>",
                "<b>Мои корабли:</b>",
                "<b>Mis naves:</b>",
                "<b>Meine Schiffe:</b>",
                "<b>Mes vaisseaux :</b>",
                "<b>I miei veicoli:</b>",
                "<b>自分の機体:</b>",
                "<b>我的飞行器：</b>",
                "<b>Minhas naves:</b>");
            Set("BTN_RETURN_MY_VESSEL",
                "Return to my vessel",
                "Вернуться на свой корабль",
                "Volver a mi nave",
                "Zu meinem Schiff zurückkehren",
                "Revenir à mon vaisseau",
                "Torna al mio veicolo",
                "自分の機体に戻る",
                "返回我的飞行器",
                "Voltar para minha nave");
            Set("NO_MY_VESSELS",
                "No other own vessels.",
                "Других своих кораблей нет.",
                "No hay otras naves propias.",
                "Keine weiteren eigenen Schiffe.",
                "Aucun autre vaisseau à vous.",
                "Nessun altro veicolo tuo.",
                "他に自分の機体はありません。",
                "没有其他自己的飞行器。",
                "Nenhuma outra nave sua.");

            Set("AUTO_RECONNECT", "Auto-reconnect", "Автопереподключение", "Reconexión automática", "Automatisch neu verbinden", "Reconnexion auto", "Riconnessione automatica", "自動再接続", "自动重连", "Reconexão automática");
            Set("STATUS_RECONNECTING", "Reconnecting ({0}/5)...", "Переподключение ({0}/5)...", "Reconectando ({0}/5)...", "Verbinde neu ({0}/5)...", "Reconnexion ({0}/5)...", "Riconnessione ({0}/5)...", "再接続中 ({0}/5)...", "正在重连（{0}/5）...", "Reconectando ({0}/5)...");
            Set("AUTO_ACCEPT_WARP", "Auto-accept warp", "Автосогласие на варп", "Aceptar warp automáticamente", "Warp automatisch akzeptieren", "Accepter le warp automatiquement", "Accetta warp automaticamente", "ワープを自動承認", "自动同意时间加速", "Aceitar warp automaticamente");
            Set("CHAT_TITLE", "Chat", "Чат", "Chat", "Chat", "Chat", "Chat", "チャット", "聊天", "Bate-papo");
            Set("CHAT_SEND", "Send", "Отправить", "Enviar", "Senden", "Envoyer", "Invia", "送信", "发送", "Enviar");
            Set("CHAT_HINT", "Message...", "Сообщение...", "Mensaje...", "Nachricht...", "Message...", "Messaggio...", "メッセージ...", "消息...", "Mensagem...");
        }
    }
}
