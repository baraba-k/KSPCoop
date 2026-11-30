using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using KSPCoop.Shared;

[assembly: KSPAssembly("KSPCoop.Client", 1, 0)]

namespace KSPCoop.Client
{
    [KSPAddon(KSPAddon.Startup.EveryScene, false)]
    public class CoopModMain : MonoBehaviour
    {
        public static CoopModMain Instance { get; private set; }

        // Embedded Server (when local player hosts inside KSP, Minecraft-style)
        public CoopServer EmbeddedServer { get; private set; }
        public bool IsHosting => EmbeddedServer != null && EmbeddedServer.IsRunning;

        // Core Client Subsystems
        public CoopNetworkClient Net { get; private set; }
        public CareerSyncManager CareerSync { get; private set; }
        public VesselSyncManager VesselSync { get; private set; }
        public CoPilotInputManager CoPilotInput { get; private set; }
        public TimeSyncManager TimeSync { get; private set; }
        public ScienceModuleSync ScienceSync { get; private set; }
        public ResourceSync ResourceSyncManager { get; private set; }

        private static readonly System.Collections.Concurrent.ConcurrentQueue<string> _serverLogQueue =
            new System.Collections.Concurrent.ConcurrentQueue<string>();

        // UI State
        private bool _guiVisible = true;
        private Rect _windowRect = new Rect(40, 100, 400, 540);
        private int _selectedTab = 0;
        private string _cachedLangForTitles = string.Empty;
        private string[] _cachedTabTitles;
        private string[] _cachedNetworkModeTitles;
        private GUIStyle _updateButtonStyle;
        private GUIStyle _wrappedLabelStyle;
        private string _pendingBoardVesselId = string.Empty;
        private CoPilotRole _pendingBoardRole = CoPilotRole.Observer;
        private bool _pendingBoardForceNow = false;
        private float _pendingBoardSince = 0f;
        private string _intendedBoardVesselId = string.Empty;
        private CoPilotRole _intendedBoardRole = CoPilotRole.Observer;

        private string[] TabTitles
        {
            get
            {
                string lang = CoopL10n.CurrentLanguageCode;
                if (_cachedTabTitles == null || _cachedLangForTitles != lang)
                {
                    RefreshCachedUiTitles(lang);
                }
                return _cachedTabTitles;
            }
        }

        // Host vs Join sub-mode (0 = Host, 1 = Join)
        private int _networkMode = 0;
        private string[] NetworkModeTitles
        {
            get
            {
                string lang = CoopL10n.CurrentLanguageCode;
                if (_cachedNetworkModeTitles == null || _cachedLangForTitles != lang)
                {
                    RefreshCachedUiTitles(lang);
                }
                return _cachedNetworkModeTitles;
            }
        }

        private void RefreshCachedUiTitles(string lang)
        {
            _cachedLangForTitles = lang;
            _cachedTabTitles = new[]
            {
                CoopL10n.Tr("TAB_NETWORK"),
                CoopL10n.Tr("TAB_CAREER"),
                CoopL10n.Tr("TAB_COPILOT"),
                CoopL10n.Tr("TAB_UNIVERSE")
            };
            _cachedNetworkModeTitles = new[]
            {
                CoopL10n.Tr("NET_MODE_HOST"),
                CoopL10n.Tr("NET_MODE_JOIN")
            };
        }

        // Settings persistence & foolproof lock
        private readonly CoopSettings _settings = new CoopSettings();
        private bool _isInputLocked = false;
        private const string LockId = "KSPCoop_GUI_Lock";
        private Guid _hookedVesselId = Guid.Empty;

        // Host settings
        private string _hostBindIp = "0.0.0.0";
        private string _hostPort = "25565";
        private string _hostPassword = "";
        private List<string> _localIps = new List<string>();

        // Join settings
        private string _joinIp = "127.0.0.1";
        private string _joinPort = "25565";
        private string _joinPassword = "";

        private string _playerName = "Jebediah";
        private string _statusMessage = string.Empty;
        public static CoopUpdater Updater { get; private set; }
        private static bool _updateCheckedThisSession;

        // Tracking scene/vessel changes & periodic checksums
        private GameScenes _lastSentScene = GameScenes.MAINMENU;
        private string _lastSentVesselId = string.Empty;
        private float _checksumTimer = 0f;
        private float _cheatPollTimer = 0f;
        private string _editorLaunchBlockedBy = string.Empty;
        private string _lastFlightCoPilotVesselId = string.Empty;

        // Buffered state received while client is in MainMenu / transitioning into SpaceCenter
        private CareerStateSnapshot _pendingCareerSnapshot;
        private readonly List<VesselProtoPacket> _pendingProtoVessels = new List<VesselProtoPacket>();
        private bool _waitingForInitialSync;
        private bool _initialSnapshotReceived;
        private bool _initialSyncHasCareer;
        private int _initialSyncExpectedProtos = -1;
        private int _initialSyncReceivedProtos;
        private float _initialSyncDeadline;
        private bool _initialSnapshotApplied;
        private readonly List<(string vid, bool isDestroyed)> _pendingVesselRemoves = new List<(string, bool)>();
        private double? _pendingUtc;
        private int _pendingWarpIndex = 0;
        private bool _pendingWarpIsPhysics = false;
        private float _pendingQuickloadFocusAt = -1f;
        private string _pendingQuickloadVesselId = string.Empty;
        private bool _transitioningToCareer = false;
        private bool _hostNeedsInitialSeed = false;

        // Cached players in session
        private List<PlayerInfo> _players = new List<PlayerInfo>();
        private readonly List<string> _chatLines = new List<string>();
        private string _chatInput = string.Empty;
        private Vector2 _chatScroll;
        private bool _autoReconnect = true;
        private bool _autoAcceptWarp = false;
        private int _reconnectAttempt;
        private float _reconnectAt;
        private bool _serverShutdownReceived;
        private CoopGameMode _serverGameMode = CoopGameMode.Unknown;
        private string _localDlcInfo = string.Empty;
        private string _compatWarning = string.Empty;
        private float _lastLowFpsWarnUnscaledTime = -30f;

        private static string DetectInstalledDlcs()
        {
            var dlcs = new List<string>();
            try
            {
                if (Expansions.ExpansionsLoader.IsExpansionInstalled("MakingHistory")) dlcs.Add("MH");
                if (Expansions.ExpansionsLoader.IsExpansionInstalled("Serenity")) dlcs.Add("BG");
            }
            catch { }
            return string.Join(",", dlcs);
        }

        private void CheckKspVersionAndModCompatibility()
        {
            var warnings = new List<string>();
            try
            {
                if (Versioning.version_major != 1 || Versioning.version_minor != 12)
                {
                    warnings.Add(CoopL10n.Tr("MSG_COMPAT_KSP_VER", Versioning.version_major, Versioning.version_minor, Versioning.Revision));
                }
            }
            catch { }

            try
            {
                if (AssemblyLoader.loadedAssemblies != null)
                {
                    string[] riskyMods = { "ProceduralParts", "VesselMover", "KSPRecall", "LunaMultiplayer", "DarkMultiPlayer" };
                    for (int i = 0; i < AssemblyLoader.loadedAssemblies.Count; i++)
                    {
                        string asmName = AssemblyLoader.loadedAssemblies[i]?.name ?? string.Empty;
                        for (int r = 0; r < riskyMods.Length; r++)
                        {
                            if (asmName.IndexOf(riskyMods[r], StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                warnings.Add(CoopL10n.Tr("MSG_COMPAT_MOD", asmName));
                            }
                        }
                    }
                }
            }
            catch { }

            if (warnings.Count > 0)
            {
                _compatWarning = string.Join("; ", warnings);
                Debug.LogWarning($"[KSPCoop] Compatibility notice: {_compatWarning}");
            }
        }

        private void Awake()
        {
            if (Instance != null)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);

            _settings.Load();
            _playerName = !string.IsNullOrWhiteSpace(_settings.PlayerName) ? _settings.PlayerName : "Jebediah";
            _hostBindIp = !string.IsNullOrWhiteSpace(_settings.HostBindIp) ? _settings.HostBindIp : "0.0.0.0";
            _hostPort = !string.IsNullOrWhiteSpace(_settings.HostPort) ? _settings.HostPort : "25565";
            _hostPassword = _settings.HostPassword ?? "";
            _joinIp = !string.IsNullOrWhiteSpace(_settings.JoinIp) ? _settings.JoinIp : "127.0.0.1";
            _joinPort = !string.IsNullOrWhiteSpace(_settings.JoinPort) ? _settings.JoinPort : "25565";
            _joinPassword = _settings.JoinPassword ?? "";

            Net = new CoopNetworkClient();
            CareerSync = new CareerSyncManager(Net);
            VesselSync = new VesselSyncManager(Net);
            CoPilotInput = new CoPilotInputManager(Net);
            TimeSync = new TimeSyncManager(Net);
            ScienceSync = new ScienceModuleSync(Net, VesselSync);
            ResourceSyncManager = new ResourceSync(Net, VesselSync);
            TimeSync.IsAnyRemoteVesselWithin = meters => VesselSync.IsAnyRemoteVesselWithin(meters);
            TimeSync.IsHostFunc = () => IsHosting;

            VesselSync.IsLocalCoPilotAdjustingThrottle = () => CoPilotInput.IsAdjustingThrottle();
            VesselSync.ApplyAuthoritativeThrottleToInput = t => CoPilotInput.ApplyThrottleToFlightInput(t);
            CoPilotInput.IsVesselAuthority = vid => VesselSync == null || !VesselSync.IsActingAsCoPilotOn(vid);
            VesselSync.OnCoPilotVesselLost = (vid, isDestroyed) =>
            {
                VesselSync.SetCoPilotTarget(string.Empty);
                _lastFlightCoPilotVesselId = string.Empty;
                _pendingBoardVesselId = string.Empty;
                _pendingBoardForceNow = false;
                CoPilotInput.LeaveCurrentVessel();
                if (isDestroyed)
                {
                    ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_CREW_CRASHED"), 4f, ScreenMessageStyle.UPPER_CENTER);
                }
                else
                {
                    ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_CREW_RECOVERED"), 4f, ScreenMessageStyle.UPPER_CENTER);
                    if (HighLogic.LoadedScene == GameScenes.FLIGHT)
                    {
                        try { KSP.UI.Dialogs.FlightResultsDialog.Close(); } catch { }
                        HighLogic.LoadScene(GameScenes.SPACECENTER);
                    }
                }
            };
            VesselSync.OnJoinedDockedVesselAsCoPilot = survVid =>
            {
                CoPilotInput.JoinVesselAsCoPilot(survVid, CoPilotRole.CoPilot);
            };
            VesselSync.OnAutoJoinedRemoteVessel = vid =>
            {
                CoPilotRole role = (!string.IsNullOrEmpty(_intendedBoardVesselId) && _intendedBoardVesselId == vid)
                    ? _intendedBoardRole
                    : (CoPilotInput != null && CoPilotInput.LocalRole != CoPilotRole.Pilot && CoPilotInput.LocalRole != CoPilotRole.Observer
                        ? CoPilotInput.LocalRole
                        : CoPilotRole.CoPilot);
                CoPilotInput.JoinVesselAsCoPilot(vid, role);
                if (role == CoPilotRole.Observer)
                    ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_JOINED_OBSERVER"), 4f, ScreenMessageStyle.UPPER_CENTER);
                else
                    ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_ROLE_ASSIGNED", CoopL10n.RoleName(role)), 3f, ScreenMessageStyle.UPPER_CENTER);
            };
            VesselSync.OnLocalPilotReady = () =>
            {
                CoPilotInput.SetLocalRole(CoPilotRole.Pilot);
                CoPilotInput.RemoveCoPilotLocks();
            };
            VesselSync.ShouldSuppressRemoteActionGroup = grp => CoPilotInput != null && CoPilotInput.ShouldSuppressRemoteGroup(grp);
            VesselSync.OnActionGroupsApplied = v => CoPilotInput?.SyncObservedActionGroups(v);
            VesselSync.OnCoPilotStagePressed = () => CoPilotInput?.SendDiscreteAction(DiscreteVesselAction.Stage, 0, false, false);
            VesselSync.OnLocalFlightStarted = () => CareerSync?.BroadcastKerbalRosterNow();
            VesselSync.OnCoPilotExitedOnEva = podVid =>
            {
                _intendedBoardVesselId = podVid;
                _intendedBoardRole = (CoPilotInput != null && CoPilotInput.LocalRole != CoPilotRole.Pilot && CoPilotInput.LocalRole != CoPilotRole.Observer)
                    ? CoPilotInput.LocalRole
                    : CoPilotRole.CoPilot;
            };
            VesselSync.OnProtoArrived = vid =>
            {
                if (!string.IsNullOrEmpty(_pendingBoardVesselId) && _pendingBoardVesselId == vid)
                {
                    string target = _pendingBoardVesselId;
                    CoPilotRole targetRole = _pendingBoardRole;
                    _pendingBoardVesselId = string.Empty;
                    _pendingBoardForceNow = true;
                    SwitchToVesselAsCoPilot(target, targetRole);
                }
            };

            _statusMessage = CoopL10n.Tr("STATUS_NOT_CONNECTED");
            _localDlcInfo = DetectInstalledDlcs();
            CheckKspVersionAndModCompatibility();
            if (Updater == null)
            {
                Updater = new CoopUpdater();
            }
            if (!_updateCheckedThisSession)
            {
                _updateCheckedThisSession = true;
                Updater.CheckForUpdatesAsync(false);
            }

            Net.OnPacketReceived += HandlePacket;
            Net.OnConnectError += err =>
            {
                _statusMessage = err;
                ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_CONNECT_ERROR", err), 5f, ScreenMessageStyle.UPPER_CENTER);
                if (_reconnectAttempt > 0)
                {
                    if (TryScheduleAutoReconnect()) return;
                    GiveUpAutoReconnect();
                }
            };
            Net.OnDisconnected += reason =>
            {
                CoopKspApi.RaiseDisconnected(reason);
                UnlockControls();
                CoPilotInput?.LeaveCurrentVessel();
                VesselSync?.ResetSessionState();
                CareerSync?.ResetSessionState();
                TimeSync?.ResetSceneState();
                ScienceSync?.Reset();
                ResourceSyncManager?.Reset();
                _players.Clear();
                _pendingCareerSnapshot = null;
                _waitingForInitialSync = false;
                _initialSnapshotApplied = false;
                _editorLaunchBlockedBy = string.Empty;
                InputLockManager.RemoveControlLock("KSPCoop_PadOccupied");
                InputLockManager.RemoveControlLock("KSPCoop_SaveLoadLock");
                _statusMessage = CoopL10n.Tr("STATUS_DISCONNECTED_REASON", reason);
                _transitioningToCareer = false;
                CoopDiagnostics.Info("Net", 0, string.Empty, $"Disconnected: {reason}");
                ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_DISCONNECTED_PREFIX", reason), 4f, ScreenMessageStyle.UPPER_CENTER);

                if (TryScheduleAutoReconnect()) return;

                if (!IsHosting && HighLogic.LoadedScene != GameScenes.MAINMENU)
                {
                    ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_LOST_CONNECTION"), 4f, ScreenMessageStyle.UPPER_CENTER);
                    HighLogic.LoadScene(GameScenes.MAINMENU);
                }
            };

            CareerSync.RegisterHooks();
            VesselSync.RegisterHooks();
            GameEvents.onLevelWasLoadedGUIReady.Add(OnLevelLoaded);
            GameEvents.onGameSceneLoadRequested.Add(OnSceneLoadRequested);
            GameEvents.onGUILaunchScreenSpawn.Add(OnLaunchScreenSpawn);
            _localIps = CoopServer.GetLocalIPv4Addresses();
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            UnlockControls();
            CoPilotInput?.RemoveCoPilotLocks();
            SaveSettings();
            GameEvents.onLevelWasLoadedGUIReady.Remove(OnLevelLoaded);
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneLoadRequested);
            GameEvents.onGUILaunchScreenSpawn.Remove(OnLaunchScreenSpawn);
            CareerSync?.UnregisterHooks();
            VesselSync?.UnregisterHooks();
            Net?.Disconnect();
            StopEmbeddedServer();
        }

        private void OnLaunchScreenSpawn(GameEvents.VesselSpawnInfo info)
        {
            if (Net == null || !Net.IsConnected || VesselSync == null) return;
            string siteName = !string.IsNullOrEmpty(info.callingFacility?.launchSiteName) ? info.callingFacility.launchSiteName : "LaunchPad";
            if (VesselSync.IsLaunchSiteOccupied(siteName, out string occupiedBy))
            {
                ScreenMessages.PostScreenMessage(
                    CoopL10n.Tr("MSG_PAD_OCCUPIED", siteName, occupiedBy),
                    5f, ScreenMessageStyle.UPPER_CENTER);
                try
                {
                    if (info.callingFacility != null)
                    {
                        var cancelMi = typeof(LaunchSiteFacility).GetMethod("Cancel", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                        cancelMi?.Invoke(info.callingFacility, null);
                    }
                    var dlg = UnityEngine.Object.FindObjectOfType<KSP.UI.Screens.VesselSpawnDialog>();
                    if (dlg != null) Destroy(dlg.gameObject);
                }
                catch { }
            }
        }

        private void OnSceneLoadRequested(GameScenes scene)
        {
            if (scene == GameScenes.MAINMENU)
            {
                if (IsHosting)
                {
                    StopEmbeddedServer();
                }
                else if (Net != null && Net.IsConnected)
                {
                    Net.Disconnect();
                }
            }
        }

        private void SyncSettingsFromFields()
        {
            _settings.PlayerName = _playerName;
            _settings.HostBindIp = _hostBindIp;
            _settings.HostPort = _hostPort;
            _settings.HostPassword = _hostPassword;
            _settings.JoinIp = _joinIp;
            _settings.JoinPort = _joinPort;
            _settings.JoinPassword = _joinPassword;
        }

        private void SaveSettings()
        {
            SyncSettingsFromFields();
            _settings.Save();
        }

        private void UpdateInputLocks()
        {
            if (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1))
            {
                Vector2 mousePos = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
                if (!_guiVisible || !_windowRect.Contains(mousePos))
                {
                    GUIUtility.keyboardControl = 0;
                }
            }

            if (Updater != null && Updater.PendingQuit)
            {
                Application.Quit();
                return;
            }

            bool needLock = _guiVisible && (GUIUtility.keyboardControl != 0);
            if (needLock && !_isInputLocked)
            {
                // CRITICAL FIX: Lock only flight inputs and keyboard typing (never Editor building or AUTOPILOT/ALL_SHIP_CONTROLS).
                ControlTypes mask = HighLogic.LoadedSceneIsEditor
                    ? ControlTypes.KEYBOARDINPUT
                    : (ControlTypes.KEYBOARDINPUT | ControlTypes.PITCH | ControlTypes.YAW | ControlTypes.ROLL | ControlTypes.THROTTLE | ControlTypes.STAGING);
                InputLockManager.SetControlLock(mask, LockId);
                _isInputLocked = true;
            }
            else if (!needLock && _isInputLocked)
            {
                UnlockControls();
            }
        }

        private void UnlockControls()
        {
            GUIUtility.keyboardControl = 0;
            if (_isInputLocked)
            {
                InputLockManager.RemoveControlLock(LockId);
                _isInputLocked = false;
            }
        }

        private void OnLevelLoaded(GameScenes scene)
        {
            _transitioningToCareer = false;
            TimeSync?.ResetSceneState();
            ScienceSync?.Reset();
            ResourceSyncManager?.Reset();
            if (scene != GameScenes.FLIGHT)
            {
                CoPilotInput?.LeaveCurrentVessel();
                CoPilotInput?.SetLocalRole(CoPilotRole.Pilot);
                UnlockControls();
                InputLockManager.RemoveControlLock("KSPCoop_CoPilot_Lock");
                _pendingBoardVesselId = string.Empty;
                _pendingBoardForceNow = false;
                _intendedBoardVesselId = string.Empty;
                _lastFlightCoPilotVesselId = string.Empty;
            }
            if (scene == GameScenes.MAINMENU || HighLogic.CurrentGame == null)
                return;

            CareerSync.RefreshTrackedBaselines();

            if (_hostNeedsInitialSeed && IsHosting && IsCareerSession())
            {
                _hostNeedsInitialSeed = false;
                EmbeddedServer.SeedInitialState(
                    CareerSync.CaptureLocalSnapshot(),
                    Planetarium.GetUniversalTime(),
                    VesselSync.CaptureAllLocalProtoVessels());
            }

            if (_pendingCareerSnapshot != null)
            {
                bool authoritative = !_initialSnapshotApplied;
                CareerSync.ApplyRemoteSnapshot(_pendingCareerSnapshot, authoritative);
                _initialSnapshotApplied = true;
                _pendingCareerSnapshot = null;
            }

            if (_pendingProtoVessels.Count > 0)
            {
                for (int i = 0; i < _pendingProtoVessels.Count; i++)
                {
                    VesselSync.HandleRemoteProtoVessel(_pendingProtoVessels[i]);
                }
                _pendingProtoVessels.Clear();
            }

            if (_pendingVesselRemoves.Count > 0)
            {
                for (int i = 0; i < _pendingVesselRemoves.Count; i++)
                {
                    VesselSync.HandleRemoteVesselRemove(_pendingVesselRemoves[i].vid, _pendingVesselRemoves[i].isDestroyed);
                }
                _pendingVesselRemoves.Clear();
            }

            if (_pendingUtc.HasValue)
            {
                Planetarium.SetUniversalTime(_pendingUtc.Value);
                _pendingUtc = null;
            }

            if (_pendingWarpIndex > 0)
            {
                TimeSync.ApplyInitialServerWarp(_pendingWarpIndex, _pendingWarpIsPhysics);
                _pendingWarpIndex = 0;
            }

            if (Net != null && Net.IsConnected)
            {
                _lastSentScene = scene;
                _lastSentVesselId = FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.id.ToString() : string.Empty;
                SendSceneUpdate();
            }
        }

        private CoopGameMode GetLocalGameMode()
        {
            if (HighLogic.CurrentGame == null) return CoopGameMode.Unknown;
            if (HighLogic.CurrentGame.Mode == Game.Modes.SANDBOX) return CoopGameMode.Sandbox;
            if (HighLogic.CurrentGame.Mode == Game.Modes.SCIENCE_SANDBOX) return CoopGameMode.Science;
            if (HighLogic.CurrentGame.Mode == Game.Modes.CAREER) return CoopGameMode.Career;
            return CoopGameMode.Unknown;
        }

        private bool IsCareerSession()
        {
            return HighLogic.CurrentGame != null && HighLogic.CurrentGame.Mode == Game.Modes.CAREER;
        }

        private bool IsScienceSession()
        {
            return HighLogic.CurrentGame != null && HighLogic.CurrentGame.Mode == Game.Modes.SCIENCE_SANDBOX;
        }

        private bool IsInCareerScene()
        {
            return HighLogic.LoadedScene != GameScenes.MAINMENU
                && HighLogic.CurrentGame != null
                && (HighLogic.CurrentGame.Mode == Game.Modes.CAREER
                    || HighLogic.CurrentGame.Mode == Game.Modes.SANDBOX);
        }

        private void EnterCoopCareerScene(string folderName)
        {
            if (_transitioningToCareer) return;
            _transitioningToCareer = true;

            try
            {
                string saveDir = Path.Combine(KSPUtil.ApplicationRootPath, "saves", folderName);
                Directory.CreateDirectory(saveDir);

                Game.Modes mode = _serverGameMode == CoopGameMode.Sandbox ? Game.Modes.SANDBOX : Game.Modes.CAREER;
                GameParameters parameters = GameParameters.GetDefaultParameters(mode, GameParameters.Preset.Normal);
                HighLogic.SaveFolder = folderName;
                HighLogic.CurrentGame = GamePersistence.CreateNewGame(
                    folderName,
                    mode,
                    parameters,
                    "Squad/Flags/default",
                    GameScenes.SPACECENTER,
                    EditorFacility.None);
                GamePersistence.SaveGame(HighLogic.CurrentGame, "persistent", folderName, SaveMode.OVERWRITE);
                HighLogic.CurrentGame.Start();
            }
            catch (Exception ex)
            {
                _transitioningToCareer = false;
                _statusMessage = CoopL10n.Tr("STATUS_ERROR_GAME_JOIN", ex.Message);
                Debug.LogError($"[KSPCoop] Failed to enter career scene: {ex}");
            }
        }

        private void TryFinishInitialSync()
        {
            if (!_waitingForInitialSync) return;
            bool careerReady = !_initialSyncHasCareer || _initialSnapshotReceived;
            bool vesselsReady = _initialSyncExpectedProtos < 0 || _initialSyncReceivedProtos >= _initialSyncExpectedProtos;
            if (!careerReady)
            {
                _statusMessage = "Синхронизация: ожидание состояния карьеры...";
                return;
            }
            if (!vesselsReady)
            {
                _statusMessage = $"Синхронизация: ожидание кораблей {_initialSyncReceivedProtos}/{_initialSyncExpectedProtos}";
                return;
            }
            _waitingForInitialSync = false;
            _statusMessage = "Синхронизация завершена, вход в игру...";
            ScreenMessages.PostScreenMessage("Синхронизация завершена", 3f, ScreenMessageStyle.UPPER_CENTER);
            EnterCoopCareerScene("KSPCoop_Client");
        }

        private void Update()
        {
            for (int i = 0; i < 50 && _serverLogQueue.TryDequeue(out string serverLogLine); i++)
                Debug.Log(serverLogLine);

            UpdateInputLocks();

            if (_reconnectAt > 0f && Time.unscaledTime >= _reconnectAt)
            {
                _reconnectAt = 0f;
                TryAutoReconnect();
            }

            if (_waitingForInitialSync && Time.unscaledTime > _initialSyncDeadline)
            {
                _waitingForInitialSync = false;
                _statusMessage = "Сервер не прислал полное состояние. Переподключись.";
                ScreenMessages.PostScreenMessage("Сервер не прислал полное состояние. Переподключись.", 6f, ScreenMessageStyle.UPPER_CENTER);
                Net?.Disconnect();
            }

            if (Input.GetKeyDown(KeyCode.F10))
            {
                _guiVisible = !_guiVisible;
                if (!_guiVisible)
                {
                    UnlockControls();
                    SaveSettings();
                }
            }

            Net?.DrainMainThreadQueue();
            TimeSync?.Update();
            VesselSync?.Update();
            CareerSync?.Update();
            ScienceSync?.Poll();
            MechJebCompat.Update(VesselSync);
            ResourceSyncManager?.Poll();

            // Pending co-pilot board: stay on the current ship until the remote pose is fresh.
            // This prevents loading a stale ProtoVessel on the ground.
            if (!string.IsNullOrEmpty(_pendingBoardVesselId)
                && HighLogic.LoadedScene == GameScenes.FLIGHT
                && VesselSync != null
                && Time.unscaledTime - _pendingBoardSince > 5.0f
                && !VesselSync.HasFreshInterpolationTarget(_pendingBoardVesselId, 5.0f))
            {
                // Do not drop the request forever. Ask for a fresh proto and keep waiting;
                // a landed/pad ship can still be loaded safely from its proto.
                VesselSync.RequestFreshProto(_pendingBoardVesselId);
                _pendingBoardSince = Time.unscaledTime;
            }
            if (!string.IsNullOrEmpty(_pendingBoardVesselId)
                && HighLogic.LoadedScene == GameScenes.FLIGHT
                && VesselSync != null
                && VesselSync.HasFreshInterpolationTarget(_pendingBoardVesselId, 5.0f))
            {
                string boardTarget = _pendingBoardVesselId;
                CoPilotRole boardRole = _pendingBoardRole;
                _pendingBoardVesselId = string.Empty;
                SwitchToVesselAsCoPilot(boardTarget, boardRole);
            }

            // Delayed quickload reload in Flight so incoming ProtoVessels finish applying first
            if (_pendingQuickloadFocusAt > 0f && Time.unscaledTime >= _pendingQuickloadFocusAt)
            {
                _pendingQuickloadFocusAt = -1f;
                if (HighLogic.LoadedScene == GameScenes.FLIGHT && HighLogic.CurrentGame?.flightState?.protoVessels != null)
                {
                    int idx = -1;
                    if (Guid.TryParse(_pendingQuickloadVesselId, out Guid qGuid))
                    {
                        idx = HighLogic.CurrentGame.flightState.protoVessels.FindIndex(p => p != null && p.vesselID == qGuid);
                    }
                    if (idx >= 0)
                        FlightDriver.StartAndFocusVessel(HighLogic.CurrentGame, idx);
                    else
                        HighLogic.LoadScene(GameScenes.SPACECENTER);
                }
            }

            // LaunchPad / Runway occupancy lock inside VAB / SPH
            if (Net != null && Net.IsConnected && HighLogic.LoadedSceneIsEditor && EditorLogic.fetch != null)
            {
                string siteName = !string.IsNullOrEmpty(EditorLogic.fetch.launchSiteName) ? EditorLogic.fetch.launchSiteName : "LaunchPad";
                if (VesselSync != null && VesselSync.IsLaunchSiteOccupied(siteName, out string busyVessel))
                {
                    _editorLaunchBlockedBy = $"{siteName} ({busyVessel})";
                    if (EditorLogic.fetch.launchBtn != null)
                        EditorLogic.fetch.launchBtn.interactable = false;
                    InputLockManager.SetControlLock(ControlTypes.EDITOR_LAUNCH, "KSPCoop_PadOccupied");
                }
                else
                {
                    _editorLaunchBlockedBy = string.Empty;
                    if (EditorLogic.fetch.launchBtn != null)
                        EditorLogic.fetch.launchBtn.interactable = true;
                    InputLockManager.RemoveControlLock("KSPCoop_PadOccupied");
                }
            }
            else
            {
                _editorLaunchBlockedBy = string.Empty;
                InputLockManager.RemoveControlLock("KSPCoop_PadOccupied");
            }

            // L2: Lock native F5/F9 single-player Quickload/Quicksave while connected in Flight
            if (Net != null && Net.IsConnected && HighLogic.LoadedScene == GameScenes.FLIGHT)
            {
                InputLockManager.SetControlLock(ControlTypes.QUICKLOAD | ControlTypes.QUICKSAVE, "KSPCoop_SaveLoadLock");
            }
            else
            {
                InputLockManager.RemoveControlLock("KSPCoop_SaveLoadLock");
            }

            // Anti-dupe guard, L1 Revert guard & Co-Pilot hotkeys in Flight
            bool isCoPilotActive = false;
            if (HighLogic.LoadedScene == GameScenes.FLIGHT && FlightGlobals.ActiveVessel != null)
            {
                string activeVid = FlightGlobals.ActiveVessel.id.ToString();
                isCoPilotActive = VesselSync != null && VesselSync.IsActingAsCoPilotOn(activeVid);
                if (isCoPilotActive)
                {
                    _lastFlightCoPilotVesselId = activeVid;
                    // L1: Prevent Co-Pilot or Observer from reverting another player's vessel
                    FlightDriver.CanRevertToPostInit = false;
                    FlightDriver.CanRevertToPrelaunch = false;

                    // A scene reload can drop the input manager's join state while the
                    // vessel sync target survives. Re-join so OnFlyByWire keeps sending
                    // the co-pilot's controls instead of silently doing nothing.
                    if (CoPilotInput != null && CoPilotInput.ActiveVesselId != activeVid)
                    {
                        CoPilotRole role = (!string.IsNullOrEmpty(_intendedBoardVesselId) && _intendedBoardVesselId == activeVid)
                            ? _intendedBoardRole
                            : CoPilotRole.CoPilot;
                        CoPilotInput.JoinVesselAsCoPilot(activeVid, role);
                    }
                }
                else if (VesselSync != null && VesselSync.HasAuthority(activeVid))
                {
                    _lastFlightCoPilotVesselId = string.Empty;
                }

                bool canRecover = VesselSync != null && VesselSync.HasAuthority(activeVid) && !isCoPilotActive;
                var altBtns = UnityEngine.Object.FindObjectOfType<KSP.UI.Screens.AltimeterSliderButtons>();
                if (altBtns != null && altBtns.vesselRecoveryButton != null)
                {
                    altBtns.vesselRecoveryButton.interactable = canRecover;
                }

                // Auto-dismiss dead FlightResultsDialog on Co-Pilot if Pilot already left Flight to KSC/Editor
                var frd = UnityEngine.Object.FindObjectOfType<KSP.UI.Dialogs.FlightResultsDialog>();
                if (frd != null && frd.gameObject.activeSelf && !string.IsNullOrEmpty(_lastFlightCoPilotVesselId))
                {
                    bool pilotStillInFlight = _players.Exists(p =>
                        p.PlayerId != Net.LocalPlayerId &&
                        p.ActiveVesselId == _lastFlightCoPilotVesselId &&
                        string.Equals(p.SceneName, "FLIGHT", StringComparison.OrdinalIgnoreCase));
                    if (!pilotStillInFlight && (FlightGlobals.ActiveVessel.state == Vessel.State.DEAD || FlightGlobals.ActiveVessel.parts.Count == 0))
                    {
                        _lastFlightCoPilotVesselId = string.Empty;
                        try { KSP.UI.Dialogs.FlightResultsDialog.Close(); } catch { }
                        HighLogic.LoadScene(GameScenes.SPACECENTER);
                    }
                }
            }
            else
            {
                _lastFlightCoPilotVesselId = string.Empty;
            }
            CoPilotInput?.UpdateCoPilotHotkeys(isCoPilotActive);
            CoPilotInput?.PollFallbackInputs(isCoPilotActive);

            // H1 Yellow-Clock / Low-FPS proximity warning in Flight
            if (Net != null && Net.IsConnected && HighLogic.LoadedScene == GameScenes.FLIGHT && Time.unscaledTime - _lastLowFpsWarnUnscaledTime > 15f)
            {
                float simRatio = Time.deltaTime / Math.Max(0.0001f, Time.unscaledDeltaTime);
                if (simRatio < 0.65f && VesselSync != null && VesselSync.IsAnyRemoteVesselWithin(2500.0))
                {
                    _lastLowFpsWarnUnscaledTime = Time.unscaledTime;
                    ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_LOW_FPS"), 4f, ScreenMessageStyle.UPPER_CENTER);
                }
            }

            // Authoritative UT heartbeat from Host's active game physics to EmbeddedServer
            if (IsHosting && HighLogic.LoadedScene != GameScenes.MAINMENU && HighLogic.CurrentGame != null)
            {
                EmbeddedServer?.UpdateAuthoritativeUtc(Planetarium.GetUniversalTime());
            }

            if (Net != null && Net.IsConnected)
            {
                Vessel activeV = FlightGlobals.ActiveVessel;
                bool activeAlive = activeV != null && activeV.state != Vessel.State.DEAD && (activeV.parts == null || activeV.parts.Count > 0);
                string currentVid = activeAlive ? activeV.id.ToString() : string.Empty;
                if (HighLogic.LoadedScene != _lastSentScene || currentVid != _lastSentVesselId)
                {
                    _lastSentScene = HighLogic.LoadedScene;
                    _lastSentVesselId = currentVid;
                    SendSceneUpdate();
                }

                // Only verify career checksum & cheat diffs once actually loaded inside a Career scene (never in MainMenu!)
            if ((IsInCareerScene() || IsScienceSession()) && !_transitioningToCareer && _pendingCareerSnapshot == null)
            {
                _cheatPollTimer += Time.unscaledDeltaTime;
                if (_cheatPollTimer >= 1.0f)
                {
                    _cheatPollTimer = 0f;
                    CareerSync.PollForDirectOrCheatChanges();
                }
                if (IsInCareerScene())
                {
                    _checksumTimer += Time.unscaledDeltaTime;
                    if (_checksumTimer >= 15f)
                    {
                        _checksumTimer = 0f;
                        CareerSync.SendChecksumVerification();
                    }
                }
            }
            }

            if (HighLogic.LoadedScene == GameScenes.FLIGHT)
            {
                Vessel v = FlightGlobals.ActiveVessel;
                Guid currentVid = v != null ? v.id : Guid.Empty;
                if (currentVid != _hookedVesselId)
                {
                    if (_hookedVesselId != Guid.Empty)
                    {
                        Vessel prev = FlightGlobals.Vessels.Find(x => x.id == _hookedVesselId);
                        if (prev != null) prev.OnFlyByWire -= CoPilotInput.OnFlyByWire;
                    }
                    if (v != null)
                    {
                        v.OnFlyByWire -= CoPilotInput.OnFlyByWire;
                        v.OnFlyByWire += CoPilotInput.OnFlyByWire;
                        _hookedVesselId = currentVid;
                    }
                    else
                    {
                        _hookedVesselId = Guid.Empty;
                    }
                }
            }
            else
            {
                _hookedVesselId = Guid.Empty;
            }
        }

        private void FixedUpdate()
        {
            VesselSync?.FixedUpdate();
        }

        private void LateUpdate()
        {
            VesselSync?.LateUpdate();
        }

        private static bool IsGameLoading =>
            HighLogic.LoadedScene == GameScenes.LOADING || HighLogic.LoadedScene == GameScenes.LOADINGBUFFER;

        private void StartEmbeddedServerAndJoin()
        {
            if (IsGameLoading)
            {
                _statusMessage = CoopL10n.Tr("GAME_LOADING_WAIT");
                return;
            }
            _hostPort = (_hostPort ?? "").Trim();
            _hostBindIp = (_hostBindIp ?? "").Trim();
            if (string.IsNullOrEmpty(_playerName)) _playerName = "Pilot";

            if (!int.TryParse(_hostPort, out int port) || port < 1 || port > 65535)
            {
                        _statusMessage = CoopL10n.Tr("STATUS_INVALID_PORT");
                return;
            }

            SaveSettings();
            StopEmbeddedServer();

            try
            {
                bool alreadyInCareer = IsInCareerScene();
                var srv = new CoopServer(_hostBindIp, port, _hostPassword);
                srv.OnLog += msg => _serverLogQueue.Enqueue($"[KSPCoop.Server] {msg}");

                if (alreadyInCareer)
                {
                    CareerStateSnapshot localCareer = CareerSync.CaptureLocalSnapshot();
                    List<VesselProtoPacket> localVessels = VesselSync.CaptureAllLocalProtoVessels();
                    srv.SeedInitialState(localCareer, Planetarium.GetUniversalTime(), localVessels);
                }

                srv.Start();
                EmbeddedServer = srv;
                _localIps = CoopServer.GetLocalIPv4Addresses();

                string connectTarget = (_hostBindIp == "0.0.0.0" || _hostBindIp == "*" || string.IsNullOrWhiteSpace(_hostBindIp))
                    ? "127.0.0.1"
                    : _hostBindIp.Trim();

                Net.Connect(connectTarget, srv.BoundPort, _playerName, _hostPassword, _localDlcInfo, GetLocalGameMode());
                _statusMessage = CoopL10n.Tr("STATUS_SERVER_BOUND", srv.BoundPort);
                ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_SERVER_STARTED", srv.BoundPort), 4f, ScreenMessageStyle.UPPER_CENTER);

                if (!alreadyInCareer)
                {
                    _hostNeedsInitialSeed = true;
                    _pendingCareerSnapshot = null; // Host uses newly created career as canonical source
                    EnterCoopCareerScene("KSPCoop_Host");
                }
            }
            catch (Exception ex)
            {
                StopEmbeddedServer();
                _statusMessage = CoopL10n.Tr("STATUS_SERVER_START_FAIL", ex.Message);
                Debug.LogError($"[KSPCoop] Failed to start embedded server: {ex}");
            }
        }

        private void StopEmbeddedServer()
        {
            if (EmbeddedServer != null)
            {
                EmbeddedServer.Stop();
                EmbeddedServer = null;
            }
            if (Net != null && Net.IsConnected)
            {
                Net.Disconnect();
            }
            CoPilotInput?.LeaveCurrentVessel();
            VesselSync?.ResetSessionState();
            CareerSync?.ResetSessionState();
            TimeSync?.ResetSceneState();
            ScienceSync?.Reset();
            ResourceSyncManager?.Reset();
            _players.Clear();
            _pendingCareerSnapshot = null;
            _waitingForInitialSync = false;
            _initialSnapshotApplied = false;
            _editorLaunchBlockedBy = string.Empty;
            InputLockManager.RemoveControlLock("KSPCoop_PadOccupied");
            InputLockManager.RemoveControlLock("KSPCoop_SaveLoadLock");
            _statusMessage = CoopL10n.Tr("STATUS_SERVER_STOPPED");
        }

        private void HandlePacket(NetPacket pkt)
        {
            switch (pkt.Type)
            {
                case PacketType.HandshakeResponse:
                    PacketSerializer.DeserializeHandshakeResponse(
                        pkt.Payload,
                        out bool success,
                        out string message,
                        out int assignedId,
                        out double serverUtc,
                        out float warpRate,
                        out int warpIndex,
                        out bool isPhysicsWarp,
                        out CoopGameMode serverGameMode);
                    _serverGameMode = serverGameMode;

                    if (!success)
                    {
                        _statusMessage = CoopL10n.Tr("STATUS_AUTH_REJECT", message);
                        ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_CONNECT_ERROR", message), 5f, ScreenMessageStyle.UPPER_CENTER);
                        Net.Disconnect();
                        return;
                    }

                    Net.SetAssignedPlayerId(assignedId);
                    _reconnectAttempt = 0;
                    _reconnectAt = 0f;
                    _serverShutdownReceived = false;
                    CoopKspApi.RaiseConnected();
                    TimeSync.HandleTimeSync(serverUtc, warpRate);
                    VesselSync.SuppressSpawnPopupsUntil = Time.unscaledTime + 3.0f;
                    _pendingUtc = serverUtc;
                    _pendingWarpIndex = warpIndex;
                    _pendingWarpIsPhysics = isPhysicsWarp;
                    _statusMessage = IsHosting
                        ? CoopL10n.Tr("STATUS_HOSTING", _playerName, assignedId, EmbeddedServer.BoundPort)
                        : CoopL10n.Tr("STATUS_CONNECTED_CLIENT", _playerName, assignedId);

                    ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_CONNECTED_ID", assignedId), 3f, ScreenMessageStyle.UPPER_CENTER);
                    if (!string.IsNullOrEmpty(message) && message.StartsWith("DLC_MISMATCH", StringComparison.Ordinal))
                    {
                        ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_DLC_MISMATCH", message), 6f, ScreenMessageStyle.UPPER_CENTER);
                    }
                    if (!string.IsNullOrEmpty(_compatWarning))
                    {
                        ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_COMPAT_WARN", _compatWarning), 5f, ScreenMessageStyle.UPPER_CENTER);
                    }
                    SendSceneUpdate();

                    // Do not enter the scene until the server has sent the complete initial
                    // state. LMP does the same: the client waits on a sync screen first.
                    if (!IsHosting && !IsInCareerScene())
                    {
                        _waitingForInitialSync = true;
                        _initialSnapshotReceived = false;
                        _initialSyncHasCareer = false;
                        _initialSyncExpectedProtos = -1;
                        _initialSyncReceivedProtos = 0;
                        _initialSnapshotApplied = false;
                        _initialSyncDeadline = Time.unscaledTime + 30f;
                        _statusMessage = "Синхронизация состояния с сервером...";
                        ScreenMessages.PostScreenMessage("Синхронизация состояния с сервером...", 5f, ScreenMessageStyle.UPPER_CENTER);
                    }
                    break;

                case PacketType.PlayerListUpdate:
                    var updatedPlayers = PacketSerializer.DeserializePlayerList(pkt.Payload);
                    NotifyPlayerJoinOrLeave(_players, updatedPlayers);
                    _players = updatedPlayers;
                    CoopKspApi.RaisePlayerList(_players);
                    break;

                case PacketType.Ping:
                    long pingTimestamp = PacketSerializer.DeserializePing(pkt.Payload);
                    Net.Send(PacketSerializer.FramePacket(PacketType.Pong, bw => bw.Write(pingTimestamp)));
                    break;

                case PacketType.ChatMessage:
                    PacketSerializer.DeserializeChatMessage(pkt.Payload, out string chatSender, out string chatText, out bool chatSystem);
                    AddChatLine(chatSystem ? chatText : $"[{chatSender}] {chatText}");
                    CoopKspApi.RaiseChat(chatSender, chatText, chatSystem);
                    break;

                case PacketType.CareerFullSnapshot:
                    var snap = PacketSerializer.DeserializeCareerSnapshot(pkt.Payload);
                    if (_waitingForInitialSync)
                    {
                        _initialSnapshotReceived = true;
                        _statusMessage = "Синхронизация: состояние карьеры получено";
                    }
                    if (IsCareerSession() && !_transitioningToCareer)
                    {
                        CareerSync.ApplyRemoteSnapshot(snap);
                    }
                    else
                    {
                        _pendingCareerSnapshot = snap;
                    }
                    break;

                case PacketType.CareerDelta:
                    var delta = PacketSerializer.DeserializeCareerDelta(pkt.Payload);
                    if (IsCareerSession() && !_transitioningToCareer)
                    {
                        CareerSync.ApplyRemoteDelta(delta);
                    }
                    break;

                case PacketType.KerbalRosterSync:
                    var kerbals = PacketSerializer.DeserializeKerbalRoster(pkt.Payload);
                    if (IsCareerSession() && !_transitioningToCareer)
                    {
                        CareerSync.ApplyRemoteKerbalRoster(kerbals);
                    }
                    break;

                case PacketType.DesyncAlert:
                    using (var ms = new MemoryStream(pkt.Payload))
                    using (var br = new BinaryReader(ms, System.Text.Encoding.UTF8))
                    {
                        string alert = br.ReadString();
                        if (IsInCareerScene())
                            ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_DESYNC_ALERT"), 4f, ScreenMessageStyle.UPPER_CENTER);
                    }
                    break;

                case PacketType.VesselProtoSync:
                    var vp = PacketSerializer.DeserializeVesselProto(pkt.Payload);
                    if (_waitingForInitialSync)
                    {
                        _initialSyncReceivedProtos++;
                        _statusMessage = $"Синхронизация: кораблей {_initialSyncReceivedProtos}";
                    }
                    if (IsInCareerScene() && !_transitioningToCareer)
                    {
                        VesselSync.HandleRemoteProtoVessel(vp);
                    }
                    else
                    {
                        _pendingProtoVessels.Add(vp);
                    }
                    break;

                case PacketType.SyncComplete:
                    using (var ms = new MemoryStream(pkt.Payload))
                    using (var br = new BinaryReader(ms, System.Text.Encoding.UTF8))
                    {
                        _initialSyncExpectedProtos = br.ReadInt32();
                        br.ReadInt32();
                        _initialSyncHasCareer = br.ReadBoolean();
                    }
                    TryFinishInitialSync();
                    break;

                case PacketType.VesselRemove:
                    using (var ms = new MemoryStream(pkt.Payload))
                    using (var br = new BinaryReader(ms, System.Text.Encoding.UTF8))
                    {
                        string vid = br.ReadString();
                        bool isDestroyed = ms.Position < ms.Length && br.ReadBoolean();
                        if (IsInCareerScene() && !_transitioningToCareer)
                            VesselSync.HandleRemoteVesselRemove(vid, isDestroyed);
                        else
                            _pendingVesselRemoves.Add((vid, isDestroyed));
                    }
                    break;

                case PacketType.VesselDockMerge:
                    var dockPkt = PacketSerializer.DeserializeVesselDockMerge(pkt.Payload);
                    if (IsInCareerScene() && !_transitioningToCareer)
                        VesselSync.HandleRemoteDockMerge(dockPkt);
                    break;

                case PacketType.VesselScienceData:
                    var sciPkt = PacketSerializer.DeserializeVesselScienceData(pkt.Payload);
                    if (IsInCareerScene() && !_transitioningToCareer)
                        ScienceSync?.HandleRemotePacket(sciPkt);
                    break;

                case PacketType.VesselResourceData:
                    var resPkt = PacketSerializer.DeserializeVesselResourceData(pkt.Payload);
                    if (IsInCareerScene() && !_transitioningToCareer)
                        ResourceSyncManager?.HandleRemotePacket(resPkt);
                    break;

                case PacketType.VesselStateUpdate:
                    var state = PacketSerializer.DeserializeVesselState(pkt.Payload);
                    if (IsInCareerScene())
                        VesselSync.HandleRemoteVesselState(state);
                    break;

                case PacketType.VesselAuthorityUpdate:
                    using (var ms = new MemoryStream(pkt.Payload))
                    using (var br = new BinaryReader(ms, System.Text.Encoding.UTF8))
                    {
                        string vid = br.ReadString();
                        int owner = br.ReadInt32();
                        VesselSync.SetAuthority(vid, owner);
                        if (FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.id.ToString() == vid)
                        {
                            if (owner == Net.LocalPlayerId)
                                VesselSync.SetCoPilotTarget(string.Empty);
                            else if (owner != 0)
                                VesselSync.SetCoPilotTarget(vid);
                        }
                    }
                    break;

                case PacketType.CoPilotInput:
                    var inp = PacketSerializer.DeserializeCoPilotInput(pkt.Payload);
                    CoPilotInput.HandleRemoteCoPilotInput(inp);
                    break;

                case PacketType.CoPilotAction:
                    var act = PacketSerializer.DeserializeCoPilotAction(pkt.Payload);
                    CoPilotInput.HandleRemoteDiscreteAction(act, VesselSync.HasAuthority(act.VesselId));
                    break;

                case PacketType.CoPilotRoleAssign:
                    using (var ms = new MemoryStream(pkt.Payload))
                    using (var br = new BinaryReader(ms, System.Text.Encoding.UTF8))
                    {
                        string vid = br.ReadString();
                        int pid = br.ReadInt32();
                        var role = (CoPilotRole)br.ReadByte();
                        CoPilotInput.HandleRemoteRoleAssign(vid, pid, role);
                    }
                    break;

                case PacketType.TimeSync:
                    PacketSerializer.DeserializeTimeSync(pkt.Payload, out double sUtc, out float wRate, out _, out _);
                    TimeSync.HandleTimeSync(sUtc, wRate);
                    break;

                case PacketType.WarpStateUpdate:
                    var warpState = PacketSerializer.DeserializeWarpState(pkt.Payload);
                    TimeSync.HandleWarpStateUpdate(warpState);
                    break;

                case PacketType.QuicksaveSnapshot:
                    using (var ms = new MemoryStream(pkt.Payload))
                    using (var br = new BinaryReader(ms, System.Text.Encoding.UTF8))
                    {
                        string sname = br.ReadString();
                        double ut = br.ReadDouble();
                        ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_QUICKSAVE_DONE", sname, ut), 3f, ScreenMessageStyle.UPPER_CENTER);
                    }
                    break;

                case PacketType.QuickloadExecute:
                    using (var ms = new MemoryStream(pkt.Payload))
                    using (var br = new BinaryReader(ms, System.Text.Encoding.UTF8))
                    {
                        string sname = br.ReadString();
                        double ut = br.ReadDouble();
                        if (IsInCareerScene())
                        {
                            Planetarium.SetUniversalTime(ut);
                            if (HighLogic.LoadedScene == GameScenes.FLIGHT)
                            {
                                _pendingQuickloadVesselId = FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.id.ToString() : string.Empty;
                                _pendingQuickloadFocusAt = Time.unscaledTime + 0.35f;
                            }
                        }
                        ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_QUICKLOAD_DONE", sname, ut), 4f, ScreenMessageStyle.UPPER_CENTER);
                    }
                    break;

                case PacketType.ServerShutdown:
                    _serverShutdownReceived = true;
                    _reconnectAt = 0f;
                    using (var ms = new MemoryStream(pkt.Payload))
                    using (var br = new BinaryReader(ms, System.Text.Encoding.UTF8))
                    {
                        br.ReadString();
                        string reason = CoopL10n.Tr("MSG_SERVER_SHUTDOWN");
                        _statusMessage = reason;
                        ScreenMessages.PostScreenMessage(reason, 5f, ScreenMessageStyle.UPPER_CENTER);
                    }
                    if (Net != null && Net.IsConnected)
                    {
                        Net.Disconnect();
                    }
                    if (!IsHosting && HighLogic.LoadedScene != GameScenes.MAINMENU)
                    {
                        HighLogic.LoadScene(GameScenes.MAINMENU);
                    }
                    break;
            }
        }

        private bool TryScheduleAutoReconnect()
        {
            if (!_autoReconnect || IsHosting || _serverShutdownReceived || _reconnectAttempt >= 5 ||
                string.IsNullOrEmpty(_joinIp))
                return false;

            _reconnectAttempt++;
            _reconnectAt = Time.unscaledTime + 5f;
            _statusMessage = CoopL10n.Tr("STATUS_RECONNECTING", _reconnectAttempt);
            return true;
        }

        private void GiveUpAutoReconnect()
        {
            _reconnectAttempt = 0;
            _reconnectAt = 0f;
            _statusMessage = CoopL10n.Tr("STATUS_DISCONNECTED_REASON", CoopL10n.Tr("MSG_CONNECTION_CLOSED"));
            if (!IsHosting && HighLogic.LoadedScene != GameScenes.MAINMENU)
            {
                ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_LOST_CONNECTION"), 4f, ScreenMessageStyle.UPPER_CENTER);
                HighLogic.LoadScene(GameScenes.MAINMENU);
            }
        }

        private void TryAutoReconnect()
        {
            if (!_autoReconnect || IsHosting || Net == null || Net.IsConnected || Net.IsConnecting) return;
            if (!int.TryParse(_joinPort, out int port) || port < 1 || port > 65535) return;
            _statusMessage = CoopL10n.Tr("STATUS_RECONNECTING", Math.Max(1, _reconnectAttempt));
            try
            {
                Net.Connect(_joinIp, port, _playerName, _joinPassword, _localDlcInfo, GetLocalGameMode());
            }
            catch (Exception ex)
            {
                _statusMessage = CoopL10n.Tr("STATUS_ERROR_GENERIC", ex.Message);
            }
        }

        private void NotifyPlayerJoinOrLeave(List<PlayerInfo> oldList, List<PlayerInfo> newList)
        {
            if (Net == null) return;
            for (int i = 0; i < newList.Count; i++)
            {
                var p = newList[i];
                if (p.PlayerId == Net.LocalPlayerId) continue;
                bool existed = oldList.Exists(x => x.PlayerId == p.PlayerId);
                if (!existed)
                {
                    string msg = CoopL10n.Tr("MSG_PLAYER_JOINED", p.PlayerName);
                    ScreenMessages.PostScreenMessage(msg, 4f, ScreenMessageStyle.UPPER_CENTER);
                    AddChatLine(msg);
                    CoopKspApi.RaiseChat(string.Empty, msg, true);
                }
            }
            for (int i = 0; i < oldList.Count; i++)
            {
                var p = oldList[i];
                if (p.PlayerId == Net.LocalPlayerId) continue;
                bool stillHere = newList.Exists(x => x.PlayerId == p.PlayerId);
                if (!stillHere)
                {
                    string msg = CoopL10n.Tr("MSG_PLAYER_LEFT", p.PlayerName);
                    ScreenMessages.PostScreenMessage(msg, 4f, ScreenMessageStyle.UPPER_CENTER);
                    AddChatLine(msg);
                    CoopKspApi.RaiseChat(string.Empty, msg, true);
                }
            }
        }

        private void SendSceneUpdate()
        {
            if (!Net.IsConnected) return;
            string vesselId = FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.id.ToString() : string.Empty;
            string vesselName = FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.vesselName : string.Empty;

            Net.Send(PacketSerializer.FramePacket(PacketType.PlayerSceneUpdate, bw =>
            {
                PacketSerializer.WriteString(bw, HighLogic.LoadedScene.ToString());
                PacketSerializer.WriteString(bw, vesselId);
                PacketSerializer.WriteString(bw, vesselName);
            }));
        }

        private void OnGUI()
        {
            // The pad occupancy warning must be visible even when the coop window is
            // closed. It used to be drawn after the _guiVisible early return, so F10
            // or closing the window made the plaque disappear.
            if (HighLogic.LoadedSceneIsEditor && !string.IsNullOrEmpty(_editorLaunchBlockedBy))
            {
                GUI.skin = HighLogic.Skin;
                if (_wrappedLabelStyle == null)
                    _wrappedLabelStyle = new GUIStyle(GUI.skin.label) { wordWrap = true };
                Rect warnRect = new Rect(Screen.width / 2 - 290, 48, 580, 76);
                GUI.Box(warnRect, GUIContent.none);
                GUILayout.BeginArea(warnRect);
                GUILayout.Label(CoopL10n.Tr("LAUNCH_BLOCKED_TITLE", _editorLaunchBlockedBy), _wrappedLabelStyle);
                GUILayout.Label(CoopL10n.Tr("LAUNCH_BLOCKED_SUB"), _wrappedLabelStyle);
                GUILayout.EndArea();
            }

            if (!_guiVisible) return;

            GUI.skin = HighLogic.Skin;
            _windowRect = GUILayout.Window(987654, _windowRect, DrawWindow, CoopL10n.Tr("WINDOW_TITLE"), GUILayout.Width(420), GUILayout.MinHeight(540));

            if (TimeSync != null && TimeSync.IsVotingActive)
            {
                DrawWarpVoteOverlay();
            }

            if (!string.IsNullOrEmpty(_editorLaunchBlockedBy) && HighLogic.LoadedSceneIsEditor)
            {
                // Drawn at the top of OnGUI so it stays visible with the window closed.
            }

            if (Net != null && Net.IsConnected && HighLogic.LoadedScene == GameScenes.FLIGHT && FlightDriver.Pause)
            {
                if (_wrappedLabelStyle == null)
                    _wrappedLabelStyle = new GUIStyle(GUI.skin.label) { wordWrap = true };
                Rect pauseRect = new Rect(Screen.width / 2 - 270, 110, 540, 48);
                GUI.Box(pauseRect, GUIContent.none);
                GUILayout.BeginArea(pauseRect);
                GUILayout.Label(CoopL10n.Tr("PAUSE_LOCAL_WARNING"), _wrappedLabelStyle);
                GUILayout.EndArea();
            }
        }

        private void DrawWindow(int windowId)
        {
            GUILayout.BeginVertical();

            _selectedTab = GUILayout.Toolbar(_selectedTab, TabTitles);
            GUILayout.Space(8);

            switch (_selectedTab)
            {
                case 0: DrawNetworkTab(); break;
                case 1: DrawCareerTab(); break;
                case 2: DrawCoPilotTab(); break;
                case 3: DrawUniverseTab(); break;
            }

            GUILayout.FlexibleSpace();
            if (Updater != null)
            {
                if (IsGameLoading)
                {
                    GUILayout.Label($"<color=yellow>{CoopL10n.Tr("GAME_LOADING_WAIT")}</color>", GUI.skin.label);
                }
                else if (Updater.UpdateAvailable && !Updater.IsDownloading)
                {
                    GUI.backgroundColor = Color.green;
                    if (_updateButtonStyle == null)
                    {
                        _updateButtonStyle = new GUIStyle(GUI.skin.button)
                        {
                            wordWrap = true,
                            padding = new RectOffset(8, 8, 6, 6)
                        };
                    }
                    if (GUILayout.Button(CoopL10n.Tr("BTN_UPDATE_AVAILABLE", Updater.LatestVersion), _updateButtonStyle, GUILayout.MaxWidth(396), GUILayout.Height(44)))
                    {
                        Updater.StartDownloadAndApply(true);
                    }
                    GUI.backgroundColor = Color.white;
                }
                else if (Updater.IsDownloading)
                {
                    GUILayout.Label($"<color=yellow>{Updater.StatusText}</color>", GUI.skin.label);
                }
                else
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(CoopL10n.Tr("MOD_VERSION_LABEL", CoopUpdater.CurrentVersion), GUI.skin.label);
                    if (!Updater.IsChecking && GUILayout.Button(CoopL10n.Tr("BTN_CHECK_UPDATES"), GUILayout.Width(170), GUILayout.Height(22)))
                    {
                        Updater.CheckForUpdatesAsync(true);
                    }
                    GUILayout.EndHorizontal();
                    if (!string.IsNullOrEmpty(Updater.StatusText))
                    {
                        GUILayout.Label(Updater.StatusText, GUI.skin.label);
                    }
                }
            }
            GUILayout.Label(CoopL10n.Tr("STATUS_PREFIX", _statusMessage), GUILayout.Height(24));
            GUILayout.Label(CoopL10n.Tr("WINDOW_FOOTER_TOGGLE"), GUI.skin.label);

            GUILayout.EndVertical();
            GUI.DragWindow();
        }

        private void DrawNetworkTab()
        {
            GUILayout.Label(CoopL10n.Tr("YOUR_NICKNAME"));
            string newName = GUILayout.TextField(_playerName, 24);
            if (newName != _playerName) { _playerName = newName; SaveSettings(); }
            _autoReconnect = GUILayout.Toggle(_autoReconnect, CoopL10n.Tr("AUTO_RECONNECT"));
            _autoAcceptWarp = GUILayout.Toggle(_autoAcceptWarp, CoopL10n.Tr("AUTO_ACCEPT_WARP"));
            if (TimeSync != null) TimeSync.AutoAcceptWarp = _autoAcceptWarp;
            GUILayout.Space(6);

            if (!IsHosting && !Net.IsConnected)
            {
                _networkMode = GUILayout.Toolbar(_networkMode, NetworkModeTitles);
                GUILayout.Space(8);

                if (_networkMode == 0)
                {
                    DrawHostSetup();
                }
                else
                {
                    DrawJoinSetup();
                }
            }
            else if (IsHosting)
            {
                GUILayout.Label(CoopL10n.Tr("SERVER_RUNNING_INGAME"));
                GUILayout.Label(CoopL10n.Tr("SERVER_INFO", EmbeddedServer.BoundPort, EmbeddedServer.HasPassword ? CoopL10n.Tr("YES") : CoopL10n.Tr("NO")));
                GUILayout.Space(4);
                GUILayout.Label(CoopL10n.Tr("FRIEND_IPS"));
                for (int i = 0; i < _localIps.Count; i++)
                {
                    GUILayout.Label($"  - {_localIps[i]}:{EmbeddedServer.BoundPort}");
                }
                GUILayout.Space(6);
                DrawInlinePlayersSummary();
                GUILayout.Space(8);
                if (GUILayout.Button(CoopL10n.Tr("BTN_STOP_SERVER"), GUILayout.Height(30)))
                {
                    StopEmbeddedServer();
                }
            }
            else if (Net.IsConnected)
            {
                GUILayout.Label(CoopL10n.Tr("CONNECTED_TO", _joinIp, _joinPort));
                GUILayout.Space(4);
                DrawInlinePlayersSummary();
                GUILayout.Space(6);
                if (GUILayout.Button(CoopL10n.Tr("BTN_DISCONNECT"), GUILayout.Height(30)))
                {
                    Net.Disconnect();
                    _statusMessage = CoopL10n.Tr("STATUS_DISCONNECTED");
                }
            }

            if (Net.IsConnected)
            {
                GUILayout.Space(10);
                GUILayout.Label(CoopL10n.Tr("COOP_SAVES"));
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(CoopL10n.Tr("BTN_QUICKSAVE")))
                {
                    Net.Send(PacketSerializer.FramePacket(PacketType.QuicksaveInitiate, bw =>
                    {
                        PacketSerializer.WriteString(bw, "coop_quicksave");
                    }));
                }
                if (GUILayout.Button(CoopL10n.Tr("BTN_QUICKLOAD")))
                {
                    Net.Send(PacketSerializer.FramePacket(PacketType.QuickloadInitiate, bw =>
                    {
                        PacketSerializer.WriteString(bw, "coop_quicksave");
                    }));
                }
                GUILayout.EndHorizontal();

                GUILayout.Space(8);
                GUILayout.Label(CoopL10n.Tr("CHAT_TITLE"));
                _chatScroll = GUILayout.BeginScrollView(_chatScroll, GUILayout.Height(100));
                if (_chatLines.Count == 0)
                    GUILayout.Label(CoopL10n.Tr("CHAT_HINT"));
                for (int i = 0; i < _chatLines.Count; i++)
                    GUILayout.Label(_chatLines[i]);
                GUILayout.EndScrollView();
                GUILayout.BeginHorizontal();
                _chatInput = GUILayout.TextField(_chatInput ?? string.Empty, 240);
                if (GUILayout.Button(CoopL10n.Tr("CHAT_SEND"), GUILayout.Width(80)))
                {
                    SendChat(_chatInput);
                    _chatInput = string.Empty;
                }
                GUILayout.EndHorizontal();
            }
        }

        public void SendChat(string text)
        {
            if (Net == null || !Net.IsConnected || string.IsNullOrWhiteSpace(text)) return;
            text = text.Trim();
            if (text.Length > 240) text = text.Substring(0, 240);
            Net.Send(PacketSerializer.SerializeChatMessage(string.Empty, text, false));
        }

        private void AddChatLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            _chatLines.Add(text);
            if (_chatLines.Count > 80)
                _chatLines.RemoveRange(0, _chatLines.Count - 80);
            _chatScroll.y = 9999f;
        }

        private void DrawInlinePlayersSummary()
        {
            GUILayout.Label(CoopL10n.Tr("PLAYERS_ON_SERVER", _players.Count));
            for (int i = 0; i < _players.Count; i++)
            {
                var p = _players[i];
                string ping = p.PingMs >= 0 ? $" | {p.PingMs} ms" : string.Empty;
                GUILayout.Label($"  - {p.PlayerName} [{CoopL10n.SceneName(p.SceneName)}]{ping}");
            }
        }

        private void DrawHostSetup()
        {
            GUILayout.Label(CoopL10n.Tr("HOST_IP_LABEL"));
            string newHostIp = GUILayout.TextField(_hostBindIp, 45);
            if (newHostIp != _hostBindIp) { _hostBindIp = newHostIp; SaveSettings(); }

            GUILayout.Label(CoopL10n.Tr("PORT_LABEL"));
            string newHostPort = GUILayout.TextField(_hostPort, 6);
            if (newHostPort != _hostPort) { _hostPort = newHostPort; SaveSettings(); }

            GUILayout.Label(CoopL10n.Tr("PASSWORD_OPTIONAL"));
            string newHostPass = GUILayout.PasswordField(_hostPassword, '*', 32);
            if (newHostPass != _hostPassword) { _hostPassword = newHostPass; SaveSettings(); }

            GUILayout.Space(8);
            bool canHost = !IsGameLoading;
            if (!canHost)
            {
                GUILayout.Label($"<color=yellow>{CoopL10n.Tr("GAME_LOADING_WAIT")}</color>");
            }
            GUI.enabled = canHost;
            if (GUILayout.Button(CoopL10n.Tr("BTN_START_SERVER"), GUILayout.Height(32)))
            {
                StartEmbeddedServerAndJoin();
            }
            GUI.enabled = true;
        }

        private void DrawJoinSetup()
        {
            GUILayout.Label(CoopL10n.Tr("JOIN_IP_LABEL"));
            string newJoinIp = GUILayout.TextField(_joinIp, 64);
            if (newJoinIp != _joinIp) { _joinIp = newJoinIp; SaveSettings(); }

            GUILayout.Label(CoopL10n.Tr("PORT_LABEL"));
            string newJoinPort = GUILayout.TextField(_joinPort, 6);
            if (newJoinPort != _joinPort) { _joinPort = newJoinPort; SaveSettings(); }

            GUILayout.Label(CoopL10n.Tr("PASSWORD_JOIN"));
            string newJoinPass = GUILayout.PasswordField(_joinPassword, '*', 32);
            if (newJoinPass != _joinPassword) { _joinPassword = newJoinPass; SaveSettings(); }

            GUILayout.Space(8);
            bool canJoin = !IsGameLoading;
            if (!canJoin)
            {
                GUILayout.Label($"<color=yellow>{CoopL10n.Tr("GAME_LOADING_WAIT")}</color>");
            }
            GUI.enabled = canJoin;
            if (GUILayout.Button(CoopL10n.Tr("BTN_CONNECT"), GUILayout.Height(32)))
            {
                if (IsGameLoading)
                {
                    _statusMessage = CoopL10n.Tr("GAME_LOADING_WAIT");
                    return;
                }
                _joinPort = (_joinPort ?? "").Trim();
                _joinIp = (_joinIp ?? "").Trim();
                if (string.IsNullOrEmpty(_playerName)) _playerName = "Pilot";

                if (int.TryParse(_joinPort, out int port) && port >= 1 && port <= 65535)
                {
                    SaveSettings();
                    _reconnectAttempt = 0;
                    _reconnectAt = 0f;
                    _serverShutdownReceived = false;
                    _statusMessage = CoopL10n.Tr("STATUS_CONNECTING");
                    try
                    {
                        Net.Connect(_joinIp, port, _playerName, _joinPassword, _localDlcInfo, GetLocalGameMode());
                    }
                    catch (Exception ex)
                    {
                        _statusMessage = CoopL10n.Tr("STATUS_ERROR_GENERIC", ex.Message);
                    }
                }
                else
                {
                    _statusMessage = CoopL10n.Tr("STATUS_INVALID_PORT");
                }
            }
            GUI.enabled = true;
        }

        private void DrawCareerTab()
        {
            if (Funding.Instance != null)
                GUILayout.Label(CoopL10n.Tr("CAREER_FUNDS", Funding.Instance.Funds));
            if (ResearchAndDevelopment.Instance != null)
                GUILayout.Label(CoopL10n.Tr("CAREER_SCIENCE", ResearchAndDevelopment.Instance.Science));
            if (Reputation.Instance != null)
                GUILayout.Label(CoopL10n.Tr("CAREER_REPUTATION", Reputation.Instance.reputation));
            GUILayout.Label(CoopL10n.Tr("CAREER_REVISION", CareerSync.CurrentRevision));

            GUILayout.Space(10);
            if (GUILayout.Button(CoopL10n.Tr("BTN_CHECK_SYNC")))
            {
                CareerSync.SendChecksumVerification();
                ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_CHECKSUM_SENT"), 2.5f, ScreenMessageStyle.UPPER_CENTER);
            }

            if (GUILayout.Button(CoopL10n.Tr("BTN_SEND_CAREER")))
            {
                var local = CareerSync.CaptureLocalSnapshot();
                Net.Send(PacketSerializer.SerializeCareerSnapshot(local));
                ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_CAREER_SENT"), 3f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        public void SwitchToVesselAsCoPilot(string vesselId, CoPilotRole role)
        {
            if (string.IsNullOrEmpty(vesselId) || HighLogic.CurrentGame == null) return;
            if (!Guid.TryParse(vesselId, out Guid guid)) return;

            // Remove duplicate/NaN ProtoVessels before we compute the FocusVesselAfterLoad
            // index. Otherwise KSP drops them during scene load and switches to another craft.
            VesselSync?.SanitizeProtoVesselsForSwitch();

            Vessel v = FlightGlobals.Vessels.Find(x => x.id == guid);
            int vesselIdx = -1;

            if (HighLogic.CurrentGame.flightState != null && HighLogic.CurrentGame.flightState.protoVessels != null)
            {
                for (int i = 0; i < HighLogic.CurrentGame.flightState.protoVessels.Count; i++)
                {
                    var pv = HighLogic.CurrentGame.flightState.protoVessels[i];
                    if (pv != null && pv.vesselID == guid)
                    {
                        vesselIdx = i;
                        break;
                    }
                }
            }

            bool hasLivePilot = _players.Exists(p =>
                p.PlayerId != Net.LocalPlayerId
                && string.Equals(p.SceneName, "FLIGHT", StringComparison.OrdinalIgnoreCase)
                && p.ActiveVesselId == vesselId);
            bool remoteOwned = VesselSync != null && VesselSync.IsRemoteOwned(vesselId);
            bool hasFreshPose = VesselSync != null && VesselSync.HasFreshInterpolationTarget(vesselId, 5.0f);

            // If the server says another player owns the ship, always join as Co-Pilot.
            // A stale player list used to send an authority request and produced the
            // "Blocked Pilot hijack attempt" loop during switching.
            if (hasLivePilot || remoteOwned)
            {
                _intendedBoardVesselId = vesselId;
                _intendedBoardRole = role;
                VesselSync.SetCoPilotTarget(vesselId);
                VesselSync.RequestFreshProto(vesselId);
                CoPilotInput.JoinVesselAsCoPilot(vesselId, role);
            }
            else
            {
                VesselSync.SetCoPilotTarget(string.Empty);
                VesselSync.RequestFreshProto(vesselId);
                VesselSync.RequestAuthority(vesselId, true);
                CoPilotInput.SetLocalRole(CoPilotRole.Pilot);
            }

            if (HighLogic.LoadedScene == GameScenes.FLIGHT)
            {
                bool canSwitchInline = v != null
                    && v != FlightGlobals.ActiveVessel
                    && v.loaded
                    && !v.packed
                    && v.rootPart != null
                    && FlightGlobals.ActiveVessel != null
                    && v.mainBody == FlightGlobals.ActiveVessel.mainBody
                    && (v.GetWorldPos3D() - FlightGlobals.ActiveVessel.GetWorldPos3D()).sqrMagnitude < 2000.0 * 2000.0;

                if (canSwitchInline)
                {
                    FlightGlobals.ForceSetActiveVessel(v);
                    try
                    {
                        v.mainBody?.pqsController?.SetTarget(v.vesselTransform);
                        if (FlightCamera.fetch != null)
                            FlightCamera.fetch.SetTargetVessel(v);
                    }
                    catch { }
                    ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_BOARDED_VESSEL", v.vesselName, CoopL10n.RoleName(role)), 4f, ScreenMessageStyle.UPPER_CENTER);
                    return;
                }
            }

            if (HighLogic.LoadedScene == GameScenes.FLIGHT && FlightGlobals.ActiveVessel != null)
            {
                string oldVid = FlightGlobals.ActiveVessel.id.ToString();
                if (oldVid != vesselId && VesselSync.HasAuthority(oldVid))
                {
                    VesselSync.RequestAuthority(oldVid, false);
                }
            }

            // Always recompute the index after SanitizeProtoVesselsForSwitch, not only
            // in FLIGHT. In Tracking Station the old index could point at another craft.
            VesselSync.PrepareProtoVesselsForSceneSwitch();
            vesselIdx = -1;
            if (HighLogic.CurrentGame.flightState?.protoVessels != null)
            {
                vesselIdx = HighLogic.CurrentGame.flightState.protoVessels.FindIndex(pv => pv != null && pv.vesselID == guid);
            }

            bool forceNow = _pendingBoardForceNow;
            _pendingBoardForceNow = false;
            ProtoVessel targetProto = null;
            if (vesselIdx >= 0 && HighLogic.CurrentGame.flightState?.protoVessels != null
                && vesselIdx < HighLogic.CurrentGame.flightState.protoVessels.Count)
            {
                targetProto = HighLogic.CurrentGame.flightState.protoVessels[vesselIdx];
            }
            bool targetGrounded = targetProto != null
                && (targetProto.situation == Vessel.Situations.LANDED
                    || targetProto.situation == Vessel.Situations.PRELAUNCH
                    || targetProto.situation == Vessel.Situations.SPLASHED);
            bool canLoadNow = vesselIdx >= 0
                && (forceNow || !hasLivePilot || HighLogic.LoadedScene == GameScenes.FLIGHT);
            // Never load a flying remote ship from a stale ProtoVessel. A landed/pad ship
            // is safe to load from its proto, which fixes the endless synchronization.
            if (hasLivePilot && !hasFreshPose && !targetGrounded)
                canLoadNow = false;
            if (canLoadNow)
            {
                _pendingBoardVesselId = string.Empty;
                _pendingBoardSince = 0f;
                ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_LOADING_CREW_VESSEL"), 4f, ScreenMessageStyle.UPPER_CENTER);
                FlightDriver.StartAndFocusVessel(HighLogic.CurrentGame, vesselIdx);
            }
            else
            {
                _pendingBoardVesselId = vesselId;
                _pendingBoardRole = role;
                _pendingBoardSince = Time.unscaledTime;
                VesselSync.RequestFreshProto(vesselId);
                ScreenMessages.PostScreenMessage(CoopL10n.Tr("MSG_VESSEL_SYNCING"), 4f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        private void DrawCoPilotTab()
        {
            if (Net == null || !Net.IsConnected)
            {
                GUILayout.Label(CoopL10n.Tr("CREW_NOT_CONNECTED"));
                return;
            }

            GUILayout.Label(CoopL10n.Tr("OTHER_VESSELS_HEADER"));
            bool hasOtherVessel = false;
            for (int i = 0; i < _players.Count; i++)
            {
                var p = _players[i];
                if (p.PlayerId != Net.LocalPlayerId && !string.IsNullOrEmpty(p.ActiveVesselId))
                {
                    hasOtherVessel = true;
                    GUILayout.Label(CoopL10n.Tr("FLYING_VESSEL", p.PlayerName, p.ActiveVesselName));
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button(CoopL10n.Tr("ROLE_COPILOT"))) SwitchToVesselAsCoPilot(p.ActiveVesselId, CoPilotRole.CoPilot);
                    if (GUILayout.Button(CoopL10n.Tr("ROLE_ENGINEER"))) SwitchToVesselAsCoPilot(p.ActiveVesselId, CoPilotRole.Engineer);
                    if (GUILayout.Button(CoopL10n.Tr("ROLE_OBSERVER"))) SwitchToVesselAsCoPilot(p.ActiveVesselId, CoPilotRole.Observer);
                    GUILayout.EndHorizontal();
                    GUILayout.Space(4);
                }
            }

            if (!hasOtherVessel)
            {
                GUILayout.Label(CoopL10n.Tr("NO_OTHER_VESSELS"));
            }

            // Own vessels: lets a Co-Pilot return to their own ship without using the
            // Tracking Station. Previously the only available buttons were for other players.
            GUILayout.Space(8);
            GUILayout.Label(CoopL10n.Tr("MY_VESSELS_HEADER"));
            bool hasMyVessel = false;
            Vessel activeNow = FlightGlobals.ActiveVessel;
            string activeNowId = activeNow != null ? activeNow.id.ToString() : string.Empty;
            string lastOwnedId = VesselSync != null ? VesselSync.LastOwnedVesselId : string.Empty;

            if (!string.IsNullOrEmpty(lastOwnedId) && lastOwnedId != activeNowId)
            {
                if (VesselSync != null && VesselSync.IsLocalVesselUsable(lastOwnedId))
                {
                    hasMyVessel = true;
                    if (GUILayout.Button(CoopL10n.Tr("BTN_RETURN_MY_VESSEL")))
                        SwitchToVesselAsCoPilot(lastOwnedId, CoPilotRole.Pilot);
                }
                else
                {
                    VesselSync?.ForgetLocalVessel(lastOwnedId);
                }
            }

            if (FlightGlobals.Vessels != null)
            {
                int shown = 0;
                for (int i = 0; i < FlightGlobals.Vessels.Count && shown < 12; i++)
                {
                    Vessel v = FlightGlobals.Vessels[i];
                    if (v == null || v == activeNow || v.state == Vessel.State.DEAD) continue;
                    if (v.vesselType == VesselType.Debris || v.vesselType == VesselType.EVA
                        || v.vesselType == VesselType.Flag || v.vesselType == VesselType.SpaceObject
                        || v.vesselType == VesselType.Unknown) continue;
                    string vid = v.id.ToString();
                    if (VesselSync != null && VesselSync.IsRemoteOwned(vid)) continue;
                    if (vid == lastOwnedId) continue;
                    hasMyVessel = true;
                    shown++;
                    if (GUILayout.Button($"{v.vesselName} ({CoopL10n.VesselTypeName(v.vesselType)})"))
                        SwitchToVesselAsCoPilot(vid, CoPilotRole.Pilot);
                }
            }

            if (!hasMyVessel)
                GUILayout.Label(CoopL10n.Tr("NO_MY_VESSELS"));

            if (FlightGlobals.ActiveVessel != null)
            {
                GUILayout.Space(10);
                Vessel v = FlightGlobals.ActiveVessel;
                bool isAuth = VesselSync.HasAuthority(v.id.ToString());

                GUILayout.Label(CoopL10n.Tr("CURRENT_ACTIVE_VESSEL", v.vesselName));
                GUILayout.Label(CoopL10n.Tr("YOUR_ROLE", CoopL10n.RoleName(CoPilotInput.LocalRole)));
                GUILayout.Label(isAuth ? CoopL10n.Tr("MODE_MAIN_PILOT") : CoopL10n.Tr("MODE_CREW_MEMBER"));
                GUILayout.Space(5);

                GUILayout.Label(CoopL10n.Tr("CHANGE_ROLE_HEADER"));
                GUILayout.BeginHorizontal();
                if (isAuth || !VesselSync.IsRemoteOwned(v.id.ToString()))
                {
                    if (GUILayout.Button(CoopL10n.Tr("ROLE_PILOT"))) CoPilotInput.SetLocalRole(CoPilotRole.Pilot);
                }
                if (GUILayout.Button(CoopL10n.Tr("ROLE_COPILOT"))) { _intendedBoardVesselId = v.id.ToString(); _intendedBoardRole = CoPilotRole.CoPilot; CoPilotInput.SetLocalRole(CoPilotRole.CoPilot); }
                if (GUILayout.Button(CoopL10n.Tr("ROLE_ENGINEER"))) { _intendedBoardVesselId = v.id.ToString(); _intendedBoardRole = CoPilotRole.Engineer; CoPilotInput.SetLocalRole(CoPilotRole.Engineer); }
                if (GUILayout.Button(CoopL10n.Tr("ROLE_OBSERVER"))) { _intendedBoardVesselId = v.id.ToString(); _intendedBoardRole = CoPilotRole.Observer; CoPilotInput.SetLocalRole(CoPilotRole.Observer); }
                GUILayout.EndHorizontal();

                GUILayout.Space(8);
                GUILayout.Label(CoopL10n.Tr("CREW_COMMANDS"));
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(CoopL10n.Tr("CMD_GEAR"))) CoPilotInput.SendDiscreteAction(DiscreteVesselAction.ToggleGear, 0, !v.ActionGroups[KSPActionGroup.Gear], isAuth);
                if (GUILayout.Button(CoopL10n.Tr("CMD_LIGHTS"))) CoPilotInput.SendDiscreteAction(DiscreteVesselAction.ToggleLights, 0, !v.ActionGroups[KSPActionGroup.Light], isAuth);
                if (GUILayout.Button(CoopL10n.Tr("CMD_BRAKES"))) CoPilotInput.SendDiscreteAction(DiscreteVesselAction.ToggleBrakes, 0, !v.ActionGroups[KSPActionGroup.Brakes], isAuth);
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("RCS")) CoPilotInput.SendDiscreteAction(DiscreteVesselAction.ToggleRCS, 0, !v.ActionGroups[KSPActionGroup.RCS], isAuth);
                if (GUILayout.Button("SAS")) CoPilotInput.SendDiscreteAction(DiscreteVesselAction.ToggleSAS, 0, !v.ActionGroups[KSPActionGroup.SAS], isAuth);
                if (GUILayout.Button(CoopL10n.Tr("CMD_STAGE"))) CoPilotInput.SendDiscreteAction(DiscreteVesselAction.Stage, 0, false, isAuth);
                GUILayout.EndHorizontal();
            }
        }

        private void DrawUniverseTab()
        {
            GUILayout.Label(CoopL10n.Tr("PLAYERS_IN_SESSION", _players.Count));
            for (int i = 0; i < _players.Count; i++)
            {
                PlayerInfo p = _players[i];
                string vesselDesc = string.IsNullOrEmpty(p.ActiveVesselName) ? "-" : $"{p.ActiveVesselName} ({CoopL10n.RoleName(p.RoleInActiveVessel)})";
                string ping = p.PingMs >= 0 ? $" | {p.PingMs} ms" : string.Empty;
                GUILayout.Label($"- <b>{p.PlayerName}</b> (ID {p.PlayerId}) | {CoopL10n.SceneName(p.SceneName)} | {vesselDesc}{ping}");

                if (p.PlayerId != Net.LocalPlayerId && !string.IsNullOrEmpty(p.ActiveVesselId))
                {
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button(CoopL10n.Tr("BTN_BOARD_COPILOT"), GUILayout.Height(22))) SwitchToVesselAsCoPilot(p.ActiveVesselId, CoPilotRole.CoPilot);
                    if (GUILayout.Button(CoopL10n.Tr("BTN_BOARD_ENGINEER"), GUILayout.Height(22))) SwitchToVesselAsCoPilot(p.ActiveVesselId, CoPilotRole.Engineer);
                    if (GUILayout.Button(CoopL10n.Tr("BTN_BOARD_OBSERVER"), GUILayout.Height(22))) SwitchToVesselAsCoPilot(p.ActiveVesselId, CoPilotRole.Observer);
                    GUILayout.EndHorizontal();
                    GUILayout.Space(2);
                }
            }
        }

        private void DrawWarpVoteOverlay()
        {
            var ws = TimeSync.CurrentWarpState;
            float proposedRate = WarpConsensusManager.GetRate(ws.ProposedWarpIndex, ws.ProposedIsPhysicsWarp);
            if (_wrappedLabelStyle == null)
                _wrappedLabelStyle = new GUIStyle(GUI.skin.label) { wordWrap = true };
            Rect voteRect = new Rect(Screen.width / 2 - 240, 40, 480, 134);
            GUI.Box(voteRect, GUIContent.none);
            GUILayout.BeginArea(voteRect);
            GUILayout.Label(CoopL10n.Tr("WARP_VOTE_TITLE", ws.ProposerPlayerId, proposedRate), _wrappedLabelStyle);
            GUILayout.Label(CoopL10n.Tr("WARP_VOTES", ws.VotesFor, ws.VotesRequired), _wrappedLabelStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(CoopL10n.Tr("WARP_ACCEPT"), GUILayout.Height(35))) TimeSync.CastVote(true);
            if (GUILayout.Button(CoopL10n.Tr("WARP_DECLINE"), GUILayout.Height(35))) TimeSync.CastVote(false);
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }
    }
}

