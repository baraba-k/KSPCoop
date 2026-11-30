using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace KSPCoop.Shared
{
    public class ClientSession
    {
        public int PlayerId { get; set; }
        public string PlayerName { get; set; }
        public bool Authenticated { get; set; }
        public TcpClient Tcp { get; set; }
        public NetworkStream Stream { get; set; }
        public string SceneName { get; set; } = "SpaceCenter";
        public string ActiveVesselId { get; set; } = string.Empty;
        public string ActiveVesselName { get; set; } = string.Empty;
        public CoPilotRole RoleInActiveVessel { get; set; } = CoPilotRole.Pilot;
        public object SendLock { get; } = new object();
        public long LastCareerRevisionAck { get; set; }
        public long LastPingSentTicks { get; set; }
        public int PingMs { get; set; } = -1;

        public PlayerInfo ToPlayerInfo()
        {
            return new PlayerInfo
            {
                PlayerId = PlayerId,
                PlayerName = PlayerName,
                SceneName = SceneName ?? "SpaceCenter",
                ActiveVesselId = ActiveVesselId ?? string.Empty,
                ActiveVesselName = ActiveVesselName ?? string.Empty,
                RoleInActiveVessel = RoleInActiveVessel,
                PingMs = PingMs
            };
        }
    }

    public class QuicksaveBundle
    {
        public string SaveName { get; set; }
        public double SavedUtc { get; set; }
        public CareerStateSnapshot Career { get; set; }
        public Dictionary<string, VesselProtoPacket> ProtoVessels { get; set; } = new Dictionary<string, VesselProtoPacket>();
    }

    /// <summary>
    /// Authoritative Co-op Career Server for KSP 1.
    /// Can run either embedded inside the Host player's KSP game ("Open to LAN / Host Server")
    /// or as a standalone dedicated console server.
    /// </summary>
    public class CoopServer
    {
        private readonly string _bindIp;
        private readonly int _requestedPort;
        private readonly string _password;
        private string _hostDlcInfo = null;

        private TcpListener _listener;
        private volatile bool _running;
        private Thread _acceptThread;
        private Thread _tickThread;
        private Timer _pingTimer;

        private int _nextPlayerId = 0;
        private readonly object _stateLock = new object();
        private readonly ConcurrentDictionary<int, ClientSession> _clients = new ConcurrentDictionary<int, ClientSession>();
        private readonly HashSet<string> _bannedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public bool IsRunning => _running;
        public string BindIp => _bindIp;
        public int BoundPort { get; private set; }
        public bool HasPassword => !string.IsNullOrEmpty(_password);
        public int ConnectedPlayerCount
        {
            get
            {
                int count = 0;
                foreach (var c in _clients.Values)
                {
                    if (c.Authenticated) count++;
                }
                return count;
            }
        }

        // Canonical Career State
        public CareerStateSnapshot Career { get; private set; } = new CareerStateSnapshot
        {
            Revision = 1,
            Funds = 25000.0,
            Science = 0f,
            Reputation = 0f
        };

        // Shared Universe State
        private readonly Dictionary<string, VesselProtoPacket> _protoVessels = new Dictionary<string, VesselProtoPacket>();
        private readonly Dictionary<string, int> _vesselAuthority = new Dictionary<string, int>();
        private readonly Dictionary<string, VesselStatePacket> _vesselStates = new Dictionary<string, VesselStatePacket>();
        private DateTime _lastCareerDesyncLogUtc = DateTime.MinValue;

        // Latest per-vessel science-module data, keyed by vesselId -> list of ScienceModuleRecords.
        // Used to bring a late-joining client up to date without re-syncing the whole carrier.
        private readonly Dictionary<string, List<ScienceModuleRecord>> _vesselScienceData =
            new Dictionary<string, List<ScienceModuleRecord>>();

        // Latest per-vessel generic resource amounts, keyed by vesselId -> list of ResourceAmountRecord.
        // Merged by (partFlightId, resourceName) so late joiners get the full current picture.
        private readonly Dictionary<string, List<ResourceAmountRecord>> _vesselResourceData =
            new Dictionary<string, List<ResourceAmountRecord>>();

        // Co-Piloting State: vesselId -> (playerId -> Role)
        private readonly Dictionary<string, Dictionary<int, CoPilotRole>> _coPilotRoles = new Dictionary<string, Dictionary<int, CoPilotRole>>();
        private readonly HashSet<string> _mergedAbsorbedVessels = new HashSet<string>();

        // Unified UTC & Warp Consensus
        public double ServerUtc { get; private set; } = 100.0;
        private readonly WarpConsensusManager _warpManager = new WarpConsensusManager();

        // Quicksaves & Disk Persistence
        private readonly Dictionary<string, QuicksaveBundle> _quicksaves = new Dictionary<string, QuicksaveBundle>();
        public string PersistenceFilePath { get; set; } = string.Empty;
        public int TickIntervalMs { get; set; } = 50;
        public double AutoSaveSeconds { get; set; } = 30.0;
        public double DedupeRewardSeconds { get; set; } = 1.5;
        public int MaxPlayers { get; set; } = 8;
        public CoopGameMode SessionGameMode { get; private set; } = CoopGameMode.Unknown;
        private volatile bool _stateDirty = false;
        private readonly List<(CareerDeltaType type, double amount, int playerId, DateTime utc)> _recentRewardDeltas =
            new List<(CareerDeltaType, double, int, DateTime)>();

        public event Action<string> OnLog;

        public CoopServer(int port = 25565)
            : this("0.0.0.0", port, string.Empty)
        {
        }

        public CoopServer(string bindIp, int port, string password = "")
        {
            _bindIp = string.IsNullOrWhiteSpace(bindIp) ? "0.0.0.0" : bindIp.Trim();
            _requestedPort = port;
            _password = password ?? string.Empty;
            BoundPort = port;
        }

        /// <summary>
        /// Seeds the server with the Host player's current KSP career, universe time, and existing vessels.
        /// Call before or immediately after Start() when hosting directly from KSP.
        /// </summary>
        public void SeedInitialState(CareerStateSnapshot initialCareer, double initialUtc, IEnumerable<VesselProtoPacket> initialVessels = null)
        {
            lock (_stateLock)
            {
                if (initialCareer != null)
                {
                    Career = initialCareer;
                    if (Career.Revision < 2)
                        Career.Revision = 2;
                }
                if (initialUtc > 0)
                    ServerUtc = initialUtc;

                _protoVessels.Clear();
                if (initialVessels != null)
                {
                    foreach (var vp in initialVessels)
                    {
                        if (vp != null && !string.IsNullOrEmpty(vp.VesselId))
                            _protoVessels[vp.VesselId] = vp;
                    }
                }
            }
            Log($"Seeded server state: UT={ServerUtc:F1}, Funds={Career.Funds:F0}, Sci={Career.Science:F1}, Vessels={_protoVessels.Count}");
            Broadcast(PacketSerializer.SerializeCareerSnapshot(Career));
        }

        public void UpdateAuthoritativeUtc(double utc)
        {
            if (utc > 0)
            {
                lock (_stateLock)
                {
                    ServerUtc = utc;
                }
            }
        }

        public static List<string> GetLocalIPv4Addresses()
        {
            var result = new List<string>();
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up)
                        continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                        continue;

                    IPInterfaceProperties props = ni.GetIPProperties();
                    foreach (UnicastIPAddressInformation ip in props.UnicastAddresses)
                    {
                        if (ip.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip.Address))
                        {
                            string addr = ip.Address.ToString();
                            if (!result.Contains(addr))
                                result.Add(addr);
                        }
                    }
                }
            }
            catch { }

            if (result.Count == 0)
                result.Add("127.0.0.1");

            return result;
        }

        public void Start()
        {
            if (_running) return;

            IPAddress ipAddr;
            if (_bindIp == "0.0.0.0" || _bindIp == "*")
            {
                ipAddr = IPAddress.Any;
            }
            else if (!IPAddress.TryParse(_bindIp, out ipAddr))
            {
                throw new ArgumentException($"Invalid bind IP address: '{_bindIp}'");
            }

            _listener = new TcpListener(ipAddr, _requestedPort);
            _listener.Start();
            BoundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _running = true;

            _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "KSPCoop-Accept" };
            _acceptThread.Start();

            _tickThread = new Thread(TickLoop) { IsBackground = true, Name = "KSPCoop-Tick" };
            _tickThread.Start();

            _pingTimer = new Timer(_ => SendPings(), null, 3000, 3000);

            Log($"KSPCoop Server started on {_bindIp}:{BoundPort} (Password protected: {HasPassword})");
        }

        public void Stop()
        {
            if (!_running) return;
            _running = false;
            try { _pingTimer?.Dispose(); } catch { }
            _pingTimer = null;

            if (!string.IsNullOrEmpty(PersistenceFilePath))
            {
                SaveStateToDisk(PersistenceFilePath);
            }

            try
            {
                byte[] shutdownPkt = PacketSerializer.FramePacket(PacketType.ServerShutdown, bw =>
                {
                    PacketSerializer.WriteString(bw, "РҐРѕСЃС‚ Р·Р°РєСЂС‹Р» СЃРµСЂРІРµСЂ Рё РІС‹С€РµР» РёР· РјРёСЂР°.");
                });
                Broadcast(shutdownPkt);
                Thread.Sleep(100);
            }
            catch { }

            try { _listener?.Stop(); } catch { }
            foreach (var c in _clients.Values)
            {
                try { c.Tcp?.Close(); } catch { }
            }
            _clients.Clear();
            Log("KSPCoop Server stopped.");
        }

        private void Log(string msg)
        {
            OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] {msg}");
        }

        private void AcceptLoop()
        {
            while (_running)
            {
                try
                {
                    TcpClient tcp = _listener.AcceptTcpClient();
                    tcp.NoDelay = true;
                    int pid = Interlocked.Increment(ref _nextPlayerId);
                    var session = new ClientSession
                    {
                        PlayerId = pid,
                        PlayerName = $"Kerbonaut-{pid}",
                        Authenticated = false,
                        Tcp = tcp,
                        Stream = tcp.GetStream()
                    };
                    _clients[pid] = session;

                    var t = new Thread(() => ClientReadLoop(session))
                    {
                        IsBackground = true,
                        Name = $"KSPCoop-Client-{pid}"
                    };
                    t.Start();
                }
                catch (SocketException)
                {
                    if (!_running) break;
                }
                catch (Exception ex)
                {
                    Log($"Accept error: {ex.Message}");
                }
            }
        }

        private void TickLoop()
        {
            var last = DateTime.UtcNow;
            double syncAccumulator = 0;
            double autoSaveAccumulator = 0;

            while (_running)
            {
                Thread.Sleep(Math.Max(1, TickIntervalMs)); // configurable server tick
                var now = DateTime.UtcNow;
                double dt = (now - last).TotalSeconds;
                last = now;

                double currentUtc;
                float warpRate;
                int warpIndex;
                bool isPhysics;
                lock (_stateLock)
                {
                    ServerUtc += dt * _warpManager.CurrentWarpRate;
                    currentUtc = ServerUtc;
                    warpRate = _warpManager.CurrentWarpRate;
                    warpIndex = _warpManager.CurrentWarpIndex;
                    isPhysics = _warpManager.IsPhysicsWarp;
                }

                syncAccumulator += dt;
                if (syncAccumulator >= 1.0) // 1 Hz authoritative UTC heartbeat
                {
                    syncAccumulator = 0;
                    byte[] timePkt = PacketSerializer.SerializeTimeSync(currentUtc, warpRate, warpIndex, isPhysics);
                    Broadcast(timePkt);
                }

                autoSaveAccumulator += dt;
                if (autoSaveAccumulator >= AutoSaveSeconds)
                {
                    autoSaveAccumulator = 0;
                    if (_stateDirty && !string.IsNullOrEmpty(PersistenceFilePath))
                    {
                        _stateDirty = false;
                        SaveStateToDisk(PersistenceFilePath);
                    }
                }
            }
        }

        private void ClientReadLoop(ClientSession session)
        {
            try
            {
                while (_running && session.Tcp.Connected)
                {
                    NetPacket pkt = PacketSerializer.ReadFramedPacket(session.Stream);
                    if (pkt == null) break;
                    HandlePacket(session, pkt);
                }
            }
            catch (IOException) { }
            catch (Exception ex)
            {
                Log($"Client {session.PlayerId} ({session.PlayerName}) error: {ex.Message}");
            }
            finally
            {
                DisconnectClient(session);
            }
        }

        private void DisconnectClient(ClientSession session)
        {
            _clients.TryRemove(session.PlayerId, out _);
            try { session.Tcp?.Close(); } catch { }

            if (!session.Authenticated)
                return;

            WarpStatePacket warpAfterDisconnect = null;
            var abandonedPrelaunchVids = new List<string>();
            lock (_stateLock)
            {
                // Remove from co-pilot rosters first so we can check if anyone else remains on abandoned vessels
                foreach (var roster in _coPilotRoles.Values)
                {
                    roster.Remove(session.PlayerId);
                }

                // Release any vessel physics authority held by this player
                var released = new List<string>();
                foreach (var kv in _vesselAuthority)
                {
                    if (kv.Value == session.PlayerId) released.Add(kv.Key);
                }
                foreach (var vid in released)
                {
                    _vesselAuthority.Remove(vid);
                    bool isPrelaunch = _vesselStates.TryGetValue(vid, out var vs) && string.Equals(vs.Situation, "PRELAUNCH", StringComparison.OrdinalIgnoreCase);
                    bool hasOtherPlayer = false;
                    foreach (var c in _clients.Values)
                    {
                        if (c.Authenticated && c.ActiveVesselId == vid) { hasOtherPlayer = true; break; }
                    }
                    if (isPrelaunch && !hasOtherPlayer)
                    {
                        _protoVessels.Remove(vid);
                        _vesselStates.Remove(vid);
                        _vesselScienceData.Remove(vid);
                        _vesselResourceData.Remove(vid);
                        _coPilotRoles.Remove(vid);
                        abandonedPrelaunchVids.Add(vid);
                    }
                    else
                    {
                        BroadcastAuthorityUpdate(vid, 0);
                    }
                }

                // Re-evaluate active warp votes if a player disconnected mid-vote
                if (_warpManager.Status == WarpVoteStatus.Voting)
                {
                    warpAfterDisconnect = _warpManager.OnPlayerDisconnected(session.PlayerId, GetAuthenticatedPlayerIds());
                    warpAfterDisconnect.ServerUtc = ServerUtc;
                }
            }

            foreach (var vid in abandonedPrelaunchVids)
            {
                Log($"Removed abandoned PRELAUNCH vessel {vid} after {session.PlayerName} disconnected.");
                Broadcast(PacketSerializer.FramePacket(PacketType.VesselRemove, bw =>
                {
                    PacketSerializer.WriteString(bw, vid);
                    bw.Write(false);
                }));
            }

            if (warpAfterDisconnect != null)
            {
                Broadcast(PacketSerializer.SerializeWarpState(warpAfterDisconnect));
            }

            Log($"Player {session.PlayerName} (ID {session.PlayerId}) disconnected.");
            BroadcastPlayerList();
        }

        public bool ExecuteAdminCommand(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return false;
            string[] parts = line.Trim().Split(new[] { ' ' }, 3, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return false;
            string command = parts[0].ToLowerInvariant();

            switch (command)
            {
                case "help":
                    Log("Commands: help, players, kick <id|name> [reason], ban <name>, unban <name>, say <text>, save, stop");
                    return false;
                case "players":
                    foreach (var session in _clients.Values)
                    {
                        if (session.Authenticated)
                            Log($"  {session.PlayerId}: {session.PlayerName} [{session.SceneName}] ping={session.PingMs}ms");
                    }
                    return false;
                case "kick":
                    if (parts.Length < 2) { Log("Usage: kick <id|name> [reason]"); return false; }
                    KickByToken(parts[1], parts.Length > 2 ? parts[2] : "Kicked by admin");
                    return false;
                case "ban":
                    if (parts.Length < 2) { Log("Usage: ban <name>"); return false; }
                    lock (_stateLock) _bannedNames.Add(parts[1]);
                    KickByToken(parts[1], "Banned by admin");
                    Log($"Player {parts[1]} banned for this server session.");
                    return false;
                case "unban":
                    if (parts.Length < 2) { Log("Usage: unban <name>"); return false; }
                    lock (_stateLock) _bannedNames.Remove(parts[1]);
                    Log($"Player {parts[1]} unbanned.");
                    return false;
                case "say":
                    if (parts.Length < 2) { Log("Usage: say <text>"); return false; }
                    SendSystemChat(parts[1]);
                    return false;
                case "save":
                    if (!string.IsNullOrEmpty(PersistenceFilePath))
                        SaveStateToDisk(PersistenceFilePath);
                    Log("State saved.");
                    return false;
                case "stop":
                    return true;
                default:
                    Log($"Unknown command '{command}'. Type 'help'.");
                    return false;
            }
        }

        private void KickByToken(string token, string reason)
        {
            int id;
            bool byId = int.TryParse(token, out id);
            foreach (var session in _clients.Values)
            {
                if (!session.Authenticated) continue;
                if ((byId && session.PlayerId == id) ||
                    (!byId && string.Equals(session.PlayerName, token, StringComparison.OrdinalIgnoreCase)))
                {
                    Log($"Kicking {session.PlayerName}: {reason}");
                    try { session.Tcp?.Close(); } catch { }
                    return;
                }
            }
            Log($"Player '{token}' not found.");
        }

        private void SendSystemChat(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            Broadcast(PacketSerializer.SerializeChatMessage("Server", text, true));
        }

        private List<int> GetAuthenticatedPlayerIds()
        {
            var ids = new List<int>();
            foreach (var c in _clients.Values)
            {
                if (c.Authenticated)
                    ids.Add(c.PlayerId);
            }
            return ids;
        }

        private void SendPings()
        {
            if (!_running) return;
            long now = DateTime.UtcNow.Ticks;
            foreach (var session in _clients.Values)
            {
                if (!session.Authenticated) continue;
                session.LastPingSentTicks = now;
                SendTo(session, PacketSerializer.SerializePing(now));
            }
        }

        private void HandlePong(ClientSession session, byte[] payload)
        {
            long sent = PacketSerializer.DeserializePing(payload);
            if (sent <= 0) return;
            long elapsed = DateTime.UtcNow.Ticks - sent;
            if (elapsed < 0 || elapsed > TimeSpan.TicksPerMinute) return;
            session.PingMs = (int)Math.Max(0, elapsed / TimeSpan.TicksPerMillisecond);
            BroadcastPlayerList();
        }

        private void HandleChat(ClientSession session, byte[] payload)
        {
            string sender;
            string text;
            bool isSystem;
            PacketSerializer.DeserializeChatMessage(payload, out sender, out text, out isSystem);
            if (string.IsNullOrWhiteSpace(text)) return;
            text = text.Trim();
            if (text.Length > 240) text = text.Substring(0, 240);
            Broadcast(PacketSerializer.SerializeChatMessage(session.PlayerName, text, false));
        }

        private void HandlePacket(ClientSession session, NetPacket pkt)
        {
            if (pkt.Type == PacketType.HandshakeRequest)
            {
                HandleHandshake(session, pkt.Payload);
                return;
            }

            if (!session.Authenticated)
                return;

            switch (pkt.Type)
            {
                case PacketType.Ping:
                    SendTo(session, PacketSerializer.FramePacket(PacketType.Pong, bw => bw.Write(pkt.Payload)));
                    break;
                case PacketType.Pong:
                    HandlePong(session, pkt.Payload);
                    break;
                case PacketType.ChatMessage:
                    HandleChat(session, pkt.Payload);
                    break;
                case PacketType.PlayerSceneUpdate:
                    HandlePlayerSceneUpdate(session, pkt.Payload);
                    break;
                case PacketType.CareerFullSnapshot:
                    HandleInitialCareerUpload(session, pkt.Payload);
                    break;
                case PacketType.CareerDelta:
                    HandleCareerDelta(session, pkt.Payload);
                    break;
                case PacketType.CareerChecksum:
                    HandleCareerChecksum(session, pkt.Payload);
                    break;
                case PacketType.KerbalRosterSync:
                    HandleKerbalRosterSync(session, pkt.Payload);
                    break;
                case PacketType.VesselProtoSync:
                    HandleVesselProtoSync(session, pkt.Payload);
                    break;
                case PacketType.VesselRemove:
                    HandleVesselRemove(session, pkt.Payload);
                    break;
                case PacketType.VesselStateUpdate:
                    HandleVesselStateUpdate(session, pkt.Payload);
                    break;
                case PacketType.VesselAuthorityRequest:
                    HandleAuthorityRequest(session, pkt.Payload);
                    break;
                case PacketType.UniverseChecksum:
                    HandleUniverseChecksum(session, pkt.Payload);
                    break;
                case PacketType.VesselProtoRequest:
                    HandleVesselProtoRequest(session, pkt.Payload);
                    break;
                case PacketType.VesselDockMerge:
                    HandleVesselDockMerge(session, pkt.Payload);
                    break;
                case PacketType.VesselScienceData:
                    HandleVesselScienceData(session, pkt.Payload);
                    break;
                case PacketType.VesselResourceData:
                    HandleVesselResourceData(session, pkt.Payload);
                    break;
                case PacketType.CoPilotJoinVessel:
                    HandleCoPilotJoin(session, pkt.Payload);
                    break;
                case PacketType.CoPilotInput:
                    HandleCoPilotInput(session, pkt.Payload);
                    break;
                case PacketType.CoPilotAction:
                    HandleCoPilotAction(session, pkt.Payload);
                    break;
                case PacketType.CoPilotRoleAssign:
                    HandleCoPilotRoleAssign(session, pkt.Payload);
                    break;
                case PacketType.WarpVotePropose:
                    HandleWarpPropose(session, pkt.Payload);
                    break;
                case PacketType.WarpVoteCast:
                    HandleWarpVoteCast(session, pkt.Payload);
                    break;
                case PacketType.QuicksaveInitiate:
                    HandleQuicksaveInitiate(session, pkt.Payload);
                    break;
                case PacketType.QuickloadInitiate:
                    HandleQuickloadInitiate(session, pkt.Payload);
                    break;
            }
        }

        private void HandleHandshake(ClientSession session, byte[] payload)
        {
            PacketSerializer.DeserializeHandshakeRequest(payload, out string name, out string password, out int clientProtocolVersion, out string dlcInfo, out CoopGameMode clientGameMode);

            if (!string.IsNullOrWhiteSpace(name))
                session.PlayerName = name.Trim();

            bool banned;
            lock (_stateLock) banned = _bannedNames.Contains(session.PlayerName ?? string.Empty);
            if (banned)
            {
                Log($"Rejected connection from banned player {session.PlayerName}.");
                SendTo(session, PacketSerializer.SerializeHandshakeResponse(
                    false, "You are banned from this server.", 0, 0, 1f, 0, false));
                try { session.Tcp?.Close(); } catch { }
                return;
            }

            if (clientProtocolVersion != PacketSerializer.ProtocolVersion)
            {
                Log($"Rejected connection from {session.PlayerName}: protocol v{clientProtocolVersion} != server v{PacketSerializer.ProtocolVersion}.");
                byte[] verFail = PacketSerializer.SerializeHandshakeResponse(
                    false,
                    $"Incompatible mod version (client v{clientProtocolVersion}, server v{PacketSerializer.ProtocolVersion}). Please update!",
                    0, 0, 1f, 0, false);
                SendTo(session, verFail);
                try { session.Tcp?.Close(); } catch { }
                return;
            }

            if (clientGameMode != CoopGameMode.Unknown)
            {
                lock (_stateLock)
                {
                    if (SessionGameMode == CoopGameMode.Unknown)
                        SessionGameMode = clientGameMode;
                    else if (clientGameMode != SessionGameMode)
                    {
                        Log($"Rejected connection from {session.PlayerName}: game mode {clientGameMode} != server {SessionGameMode}.");
                        SendTo(session, PacketSerializer.SerializeHandshakeResponse(
                            false, "Game mode mismatch. Use the same Career/Sandbox mode as the host.",
                            0, 0, 1f, 0, false, SessionGameMode));
                        try { session.Tcp?.Close(); } catch { }
                        return;
                    }
                }
            }

            // Verify optional password
            if (HasPassword && !string.Equals(_password, password ?? string.Empty, StringComparison.Ordinal))
            {
                Log($"Rejected connection from {session.PlayerName}: invalid password.");
                byte[] failResp = PacketSerializer.SerializeHandshakeResponse(
                    false,
                    "Invalid server password.",
                    0,
                    0,
                    1f,
                    0,
                    false);
                SendTo(session, failResp);
                try { session.Tcp?.Close(); } catch { }
                return;
            }

            session.Authenticated = true;
            string okMessage = "OK";
            lock (_stateLock)
            {
                if (_hostDlcInfo == null)
                {
                    _hostDlcInfo = dlcInfo ?? string.Empty;
                }
                else if (!string.Equals(_hostDlcInfo, dlcInfo ?? string.Empty, StringComparison.Ordinal))
                {
                    okMessage = $"DLC_MISMATCH|Server=[{_hostDlcInfo}]|Client=[{dlcInfo}]";
                    Log($"DLC mismatch for {session.PlayerName}: Server='{_hostDlcInfo}', Client='{dlcInfo}'");
                }
            }
            Log($"Player joined: {session.PlayerName} (ID {session.PlayerId})");

            lock (_stateLock)
            {
                byte[] resp = PacketSerializer.SerializeHandshakeResponse(
                    true,
                    okMessage,
                    session.PlayerId,
                    ServerUtc,
                    _warpManager.CurrentWarpRate,
                    _warpManager.CurrentWarpIndex,
                    _warpManager.IsPhysicsWarp,
                    SessionGameMode);
                SendTo(session, resp);

                if (SessionGameMode != CoopGameMode.Sandbox)
                    SendTo(session, PacketSerializer.SerializeCareerSnapshot(Career));

                foreach (var vp in _protoVessels.Values)
                {
                    SendTo(session, PacketSerializer.SerializeVesselProto(vp));
                }

                foreach (var auth in _vesselAuthority)
                {
                    SendTo(session, PacketSerializer.FramePacket(PacketType.VesselAuthorityUpdate, bw =>
                    {
                        PacketSerializer.WriteString(bw, auth.Key);
                        bw.Write(auth.Value);
                    }));
                }

                foreach (var vs in _vesselStates.Values)
                {
                    SendTo(session, PacketSerializer.SerializeVesselState(vs));
                }

                SendStoredVesselScienceTo(session);
                SendStoredVesselResourcesTo(session);

                SendTo(session, PacketSerializer.FramePacket(PacketType.SyncComplete, bw =>
                {
                    bw.Write(_protoVessels.Count);
                    bw.Write(_vesselStates.Count);
                    bw.Write(SessionGameMode != CoopGameMode.Sandbox);
                }));
            }

            BroadcastPlayerList();
        }

        private void HandlePlayerSceneUpdate(ClientSession session, byte[] payload)
        {
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                session.SceneName = br.ReadString();
                string newVesselId = br.ReadString();
                session.ActiveVesselName = br.ReadString();

                var releasedAuths = new List<string>();
                var removedPrelaunch = new List<string>();

                lock (_stateLock)
                {
                    string oldVid = session.ActiveVesselId;
                    bool leftOldVessel = !string.IsNullOrEmpty(oldVid) &&
                        (oldVid != newVesselId || !string.Equals(session.SceneName, "FLIGHT", StringComparison.OrdinalIgnoreCase));

                    if (leftOldVessel)
                    {
                        if (_coPilotRoles.TryGetValue(oldVid, out var oldRoster))
                        {
                            oldRoster.Remove(session.PlayerId);
                        }

                        if (_vesselAuthority.TryGetValue(oldVid, out int curAuth) && curAuth == session.PlayerId)
                        {
                            bool isPrelaunch = _vesselStates.TryGetValue(oldVid, out var vs) &&
                                string.Equals(vs.Situation, "PRELAUNCH", StringComparison.OrdinalIgnoreCase);
                            bool hasOtherPlayer = false;
                            foreach (var c in _clients.Values)
                            {
                                if (c.PlayerId != session.PlayerId && c.Authenticated && c.ActiveVesselId == oldVid)
                                {
                                    hasOtherPlayer = true;
                                    break;
                                }
                            }

                            if (isPrelaunch && !hasOtherPlayer && !string.Equals(session.SceneName, "FLIGHT", StringComparison.OrdinalIgnoreCase))
                            {
                                _vesselAuthority.Remove(oldVid);
                                _protoVessels.Remove(oldVid);
                                _vesselStates.Remove(oldVid);
                                _vesselScienceData.Remove(oldVid);
                                _vesselResourceData.Remove(oldVid);
                                _coPilotRoles.Remove(oldVid);
                                removedPrelaunch.Add(oldVid);
                            }
                            else
                            {
                                _vesselAuthority[oldVid] = 0;
                                releasedAuths.Add(oldVid);
                            }
                        }
                    }
                    session.ActiveVesselId = newVesselId;

                    foreach (var vp in _protoVessels.Values)
                    {
                        if (_vesselAuthority.TryGetValue(vp.VesselId, out int owner) && owner == session.PlayerId)
                            continue;
                        SendTo(session, PacketSerializer.SerializeVesselProto(vp));
                    }

                    foreach (var auth in _vesselAuthority)
                    {
                        SendTo(session, PacketSerializer.FramePacket(PacketType.VesselAuthorityUpdate, bw =>
                        {
                            PacketSerializer.WriteString(bw, auth.Key);
                            bw.Write(auth.Value);
                        }));
                    }

                    foreach (var vs in _vesselStates.Values)
                    {
                        if (vs.OwnerPlayerId != session.PlayerId)
                            SendTo(session, PacketSerializer.SerializeVesselState(vs));
                    }

                    if (!string.IsNullOrEmpty(newVesselId)
                        && _vesselScienceData.TryGetValue(newVesselId, out var sciRecords)
                        && sciRecords != null && sciRecords.Count > 0)
                    {
                        var sciPkt = new VesselScienceDataPacket
                        {
                            VesselId = newVesselId,
                            SourcePlayerId = 0,
                            Records = sciRecords
                        };
                        SendTo(session, PacketSerializer.SerializeVesselScienceData(sciPkt));
                    }

                    if (!string.IsNullOrEmpty(newVesselId))
                    {
                        SendStoredVesselResourcesTo(session, newVesselId);
                    }
                }

                foreach (var vid in releasedAuths)
                {
                    BroadcastAuthorityUpdate(vid, 0);
                }
                foreach (var vid in removedPrelaunch)
                {
                    Broadcast(PacketSerializer.FramePacket(PacketType.VesselRemove, bw =>
                    {
                        PacketSerializer.WriteString(bw, vid);
                        bw.Write(false);
                    }));
                }
            }

            BroadcastPlayerList();
        }

        private void HandleInitialCareerUpload(ClientSession session, byte[] payload)
        {
            if (SessionGameMode == CoopGameMode.Sandbox) return;
            var uploaded = PacketSerializer.DeserializeCareerSnapshot(payload);
            lock (_stateLock)
            {
                if (Career.Revision <= 2)
                {
                    Career = uploaded;
                    if (Career.Revision < 2) Career.Revision = 2;
                    Career.Revision++;
                    Log($"Career snapshot uploaded by {session.PlayerName}: Funds={Career.Funds:F0}, Sci={Career.Science:F1}, Techs={Career.UnlockedTechIds.Count}");
                    Broadcast(PacketSerializer.SerializeCareerSnapshot(Career));
                }
            }
        }

        private void HandleCareerDelta(ClientSession session, byte[] payload)
        {
            if (SessionGameMode == CoopGameMode.Sandbox) return;
            var delta = PacketSerializer.DeserializeCareerDelta(payload);
            lock (_stateLock)
            {
                if (delta.DeltaType == CareerDeltaType.FundsChanged && Career.Funds + delta.NumericDelta < 0)
                {
                    Log($"Rejected funds delta from {session.PlayerName}: insufficient funds.");
                    SendTo(session, PacketSerializer.SerializeCareerSnapshot(Career));
                    return;
                }
                if (delta.DeltaType == CareerDeltaType.ScienceChanged && Career.Science + delta.NumericDelta < 0)
                {
                    Log($"Rejected science delta from {session.PlayerName}: insufficient science.");
                    SendTo(session, PacketSerializer.SerializeCareerSnapshot(Career));
                    return;
                }
                if (delta.DeltaType == CareerDeltaType.TechResearched && !string.IsNullOrEmpty(delta.StringKey) && Career.UnlockedTechIds.Contains(delta.StringKey))
                {
                    // Idempotent: ignore duplicate simultaneous tech unlock
                    return;
                }

                // Deduplicate identical positive reward deltas from different players within 1.5s (WorldFirsts / contracts / science)
                if ((delta.DeltaType == CareerDeltaType.FundsChanged || delta.DeltaType == CareerDeltaType.ScienceChanged || delta.DeltaType == CareerDeltaType.ReputationChanged)
                    && delta.NumericDelta > 0.5
                    && (delta.Reason == CareerTransactionReason.ContractReward
                        || delta.Reason == CareerTransactionReason.ScienceTransmission
                        || delta.Reason == CareerTransactionReason.Milestone
                        || delta.Reason == CareerTransactionReason.Unknown))
                {
                    DateTime nowUtc = DateTime.UtcNow;
                    _recentRewardDeltas.RemoveAll(r => (nowUtc - r.utc).TotalSeconds > DedupeRewardSeconds);
                    bool isDup = _recentRewardDeltas.Exists(r =>
                        r.playerId != session.PlayerId &&
                        r.type == delta.DeltaType &&
                        Math.Abs(r.amount - delta.NumericDelta) < 0.01);
                    if (isDup)
                    {
                        Log($"Deduplicated simultaneous reward delta {delta.DeltaType} ({delta.NumericDelta:F1}) from {session.PlayerName}");
                        return;
                    }
                    _recentRewardDeltas.Add((delta.DeltaType, delta.NumericDelta, session.PlayerId, nowUtc));
                }

                switch (delta.DeltaType)
                {
                    case CareerDeltaType.FundsChanged:
                        Career.Funds += delta.NumericDelta;
                        break;
                    case CareerDeltaType.ScienceChanged:
                        Career.Science += (float)delta.NumericDelta;
                        break;
                    case CareerDeltaType.ReputationChanged:
                        Career.Reputation += (float)delta.NumericDelta;
                        break;
                    case CareerDeltaType.TechResearched:
                        if (!string.IsNullOrEmpty(delta.StringKey))
                            Career.UnlockedTechIds.Add(delta.StringKey);
                        break;
                    case CareerDeltaType.FacilityUpgraded:
                        if (!string.IsNullOrEmpty(delta.StringKey))
                            Career.FacilityLevels[delta.StringKey] = Math.Max(0f, Math.Min(1f, (float)delta.NumericDelta));
                        break;
                    case CareerDeltaType.ContractAccepted:
                    case CareerDeltaType.ContractCompleted:
                    case CareerDeltaType.ContractFailedOrCancelled:
                    case CareerDeltaType.ContractProgress:
                        if (!UpdateContractRecord(delta))
                            return;
                        break;
                    case CareerDeltaType.ScienceSubject:
                        if (string.IsNullOrEmpty(delta.StringKey) || string.IsNullOrEmpty(delta.StringPayload))
                            return;
                        var scienceSubject = Career.ScienceSubjects.Find(s => s.SubjectId == delta.StringKey);
                        if (scienceSubject == null)
                        {
                            Career.ScienceSubjects.Add(new ScienceSubjectRecord
                            {
                                SubjectId = delta.StringKey,
                                SerializedNode = delta.StringPayload
                            });
                        }
                        else
                        {
                            scienceSubject.SerializedNode = delta.StringPayload;
                        }
                        break;
                    case CareerDeltaType.Milestone:
                        if (string.IsNullOrEmpty(delta.StringKey) || !Career.CompletedMilestones.Add(delta.StringKey))
                            return;
                        break;
                }

                Career.Revision++;
                _stateDirty = true;
                delta.BaseRevision = Career.Revision - 1;
                delta.NewRevision = Career.Revision;
                delta.SourcePlayerId = session.PlayerId;

                Broadcast(PacketSerializer.SerializeCareerDelta(delta));
            }
        }

        private void HandleKerbalRosterSync(ClientSession session, byte[] payload)
        {
            var kerbals = PacketSerializer.DeserializeKerbalRoster(payload);
            lock (_stateLock)
            {
                Career.Kerbals = kerbals;
                Career.Revision++;
            }
            BroadcastExcept(session.PlayerId, PacketSerializer.SerializeKerbalRoster(kerbals));
        }

        private bool UpdateContractRecord(CareerDeltaPacket delta)
        {
            if (string.IsNullOrEmpty(delta.StringKey)) return false;
            var existing = Career.Contracts.Find(c => c.ContractId == delta.StringKey);
            string newState = delta.DeltaType == CareerDeltaType.ContractAccepted ? "Active"
                : delta.DeltaType == CareerDeltaType.ContractCompleted ? "Completed"
                : delta.DeltaType == CareerDeltaType.ContractProgress ? "Active"
                : "Failed";

            if (existing == null)
            {
                Career.Contracts.Add(new ContractRecord
                {
                    ContractId = delta.StringKey,
                    Title = delta.StringKey,
                    State = newState,
                    SerializedNode = delta.StringPayload
                });
                return true;
            }

            if (delta.DeltaType == CareerDeltaType.ContractProgress)
            {
                if (existing.State != "Active") return false;
                if (!string.IsNullOrEmpty(delta.StringPayload))
                    existing.SerializedNode = delta.StringPayload;
                return true;
            }

            if (existing.State == "Completed" && newState == "Completed")
            {
                // Idempotent: block duplicate contract completion
                return false;
            }
            if (existing.State == "Completed" || existing.State == "Failed" || existing.State == "Cancelled")
            {
                // A late acceptance/progress packet must not reopen a finished contract.
                return false;
            }

            existing.State = newState;
            if (!string.IsNullOrEmpty(delta.StringPayload))
                existing.SerializedNode = delta.StringPayload;
            return true;
        }

        private void HandleCareerChecksum(ClientSession session, byte[] payload)
        {
            if (SessionGameMode == CoopGameMode.Sandbox) return;
            string clientHash;
            long clientRev;
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                clientRev = br.ReadInt64();
                clientHash = br.ReadString();
            }

            lock (_stateLock)
            {
                string serverHash = Career.ComputeChecksum();
                if (!string.Equals(serverHash, clientHash, StringComparison.Ordinal))
                {
                    // A full snapshot on every checksum drift reset vessel protos and produced
                    // 200 km position jumps. Report the drift and let a reconnect run the clean
                    // initial sync instead of resyncing in the middle of flight.
                    if ((DateTime.UtcNow - _lastCareerDesyncLogUtc).TotalSeconds >= 10)
                    {
                        _lastCareerDesyncLogUtc = DateTime.UtcNow;
                        Log($"DESYNC detected for {session.PlayerName}! Client(rev={clientRev}, {clientHash}), Server(rev={Career.Revision}, {serverHash}).");
                        Log($"Career state server: {Career.BuildChecksumString()}");
                        SendTo(session, PacketSerializer.SerializeCareerSnapshot(Career));
                    }
                }
            }
        }

        private void HandleUniverseChecksum(ClientSession session, byte[] payload)
        {
            string clientHash;
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                clientHash = br.ReadString();
            }

            lock (_stateLock)
            {
                string serverHash = CareerStateSnapshot.ComputeUniverseChecksum(_protoVessels.Keys);
                if (!string.Equals(serverHash, clientHash, StringComparison.Ordinal))
                {
                    foreach (var vp in _protoVessels.Values)
                    {
                        SendTo(session, PacketSerializer.SerializeVesselProto(vp));
                    }
                }
            }
        }

        private void HandleVesselProtoSync(ClientSession session, byte[] payload)
        {
            VesselProtoPacket vp = PacketSerializer.DeserializeVesselProto(payload);
            if (vp == null || string.IsNullOrEmpty(vp.VesselId)) return;

            int ownerId;
            lock (_stateLock)
            {
                _mergedAbsorbedVessels.Remove(vp.VesselId);
                _protoVessels[vp.VesselId] = vp;
                _stateDirty = true;
                if (!_vesselAuthority.TryGetValue(vp.VesselId, out ownerId) || ownerId == 0)
                {
                    ownerId = session.PlayerId;
                    _vesselAuthority[vp.VesselId] = ownerId;
                }
            }

            BroadcastExcept(session.PlayerId, PacketSerializer.SerializeVesselProto(vp));
            BroadcastAuthorityUpdate(vp.VesselId, ownerId);
        }

        private void HandleVesselRemove(ClientSession session, byte[] payload)
        {
            string vesselId;
            bool isDestroyed = false;
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                vesselId = br.ReadString();
                if (ms.Position < ms.Length)
                    isDestroyed = br.ReadBoolean();
            }

            lock (_stateLock)
            {
                // Y2 Anti-Griefing: reject VesselRemove if another player currently holds authority over this vessel
                if (_vesselAuthority.TryGetValue(vesselId, out int owner) && owner != 0 && owner != session.PlayerId)
                {
                    Log($"Blocked unauthorized VesselRemove for {vesselId} from {session.PlayerName} (owned by Player {owner}).");
                    return;
                }

                _protoVessels.Remove(vesselId);
                _vesselAuthority.Remove(vesselId);
                _vesselStates.Remove(vesselId);
                _vesselScienceData.Remove(vesselId);
                _vesselResourceData.Remove(vesselId);
                _coPilotRoles.Remove(vesselId);

                foreach (var c in _clients.Values)
                {
                    if (c.ActiveVesselId == vesselId)
                    {
                        c.ActiveVesselId = string.Empty;
                        c.ActiveVesselName = string.Empty;
                    }
                }
            }

            BroadcastExcept(session.PlayerId, PacketSerializer.FramePacket(PacketType.VesselRemove, bw =>
            {
                PacketSerializer.WriteString(bw, vesselId);
                bw.Write(isDestroyed);
            }));
            BroadcastPlayerList();
        }

        private void HandleVesselProtoRequest(ClientSession session, byte[] payload)
        {
            string vesselId;
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                vesselId = br.ReadString();
            }

            VesselProtoPacket vp = null;
            int ownerId = 0;
            lock (_stateLock)
            {
                _protoVessels.TryGetValue(vesselId, out vp);
                _vesselAuthority.TryGetValue(vesselId, out ownerId);
            }

            if (vp != null)
            {
                SendTo(session, PacketSerializer.SerializeVesselProto(vp));
                SendTo(session, PacketSerializer.FramePacket(PacketType.VesselAuthorityUpdate, bw =>
                {
                    PacketSerializer.WriteString(bw, vesselId);
                    bw.Write(ownerId);
                }));
            }
        }

        private void HandleVesselDockMerge(ClientSession session, byte[] payload)
        {
            VesselDockMergePacket pkt = PacketSerializer.DeserializeVesselDockMerge(payload);
            if (pkt == null || string.IsNullOrEmpty(pkt.SurvivingVesselId) || string.IsNullOrEmpty(pkt.AbsorbedVesselId))
                return;

            pkt.InitiatorPlayerId = session.PlayerId;
            int survivingOwner = session.PlayerId;

            lock (_stateLock)
            {
                // Idempotency: if the other client already reported this exact docking merge, ignore duplicate
                if (_mergedAbsorbedVessels.Contains(pkt.AbsorbedVesselId))
                {
                    return;
                }
                _mergedAbsorbedVessels.Add(pkt.AbsorbedVesselId);

                _protoVessels.Remove(pkt.AbsorbedVesselId);
                _vesselAuthority.Remove(pkt.AbsorbedVesselId);
                _vesselStates.Remove(pkt.AbsorbedVesselId);
                _vesselScienceData.Remove(pkt.AbsorbedVesselId);
                _vesselResourceData.Remove(pkt.AbsorbedVesselId);
                _coPilotRoles.Remove(pkt.AbsorbedVesselId);

                if (pkt.MergedProto != null)
                {
                    _protoVessels[pkt.SurvivingVesselId] = pkt.MergedProto;
                }

                if (_vesselAuthority.TryGetValue(pkt.SurvivingVesselId, out int existingOwner) && existingOwner != 0)
                {
                    survivingOwner = existingOwner;
                }
                else
                {
                    _vesselAuthority[pkt.SurvivingVesselId] = survivingOwner;
                }

                if (!_coPilotRoles.TryGetValue(pkt.SurvivingVesselId, out var roster))
                {
                    roster = new Dictionary<int, CoPilotRole>();
                    _coPilotRoles[pkt.SurvivingVesselId] = roster;
                }
                roster[survivingOwner] = CoPilotRole.Pilot;

                string mergedName = pkt.MergedProto != null ? pkt.MergedProto.VesselName : string.Empty;
                foreach (var c in _clients.Values)
                {
                    if (!c.Authenticated) continue;
                    if (c.ActiveVesselId == pkt.AbsorbedVesselId || c.ActiveVesselId == pkt.SurvivingVesselId)
                    {
                        c.ActiveVesselId = pkt.SurvivingVesselId;
                        if (!string.IsNullOrEmpty(mergedName))
                            c.ActiveVesselName = mergedName;
                        CoPilotRole role = (c.PlayerId == survivingOwner) ? CoPilotRole.Pilot : CoPilotRole.CoPilot;
                        c.RoleInActiveVessel = role;
                        roster[c.PlayerId] = role;
                    }
                }
            }

            Log($"Docking merge: {pkt.AbsorbedVesselId} -> {pkt.SurvivingVesselId} (Authority: Player {survivingOwner})");
            Broadcast(PacketSerializer.SerializeVesselDockMerge(pkt));
            BroadcastAuthorityUpdate(pkt.SurvivingVesselId, survivingOwner);
            BroadcastPlayerList();
        }

        private void HandleVesselStateUpdate(ClientSession session, byte[] payload)
        {
            var state = PacketSerializer.DeserializeVesselState(payload);
            if (state == null || string.IsNullOrEmpty(state.VesselId)) return;
            state.PingSec = Math.Max(0f, session.PingMs / 1000f);
            lock (_stateLock)
            {
                if (_vesselAuthority.TryGetValue(state.VesselId, out int owner) && owner != 0 && owner != session.PlayerId)
                {
                    return;
                }
                if (_vesselStates.TryGetValue(state.VesselId, out var prevState) && prevState.OwnerPlayerId == session.PlayerId)
                {
                    bool staleBySeq = state.SequenceNumber > 0 && prevState.SequenceNumber > 0
                        && state.SequenceNumber <= prevState.SequenceNumber;
                    bool staleByUt = !(state.SequenceNumber > 0 && prevState.SequenceNumber > 0)
                        && state.UniversalTime < prevState.UniversalTime - 0.05;
                    if (staleBySeq || staleByUt)
                    {
                        return;
                    }
                }
                _vesselStates[state.VesselId] = state;
            }

            BroadcastExcept(session.PlayerId, PacketSerializer.SerializeVesselState(state));
        }

        private void HandleVesselScienceData(ClientSession session, byte[] payload)
        {
            VesselScienceDataPacket pkt = PacketSerializer.DeserializeVesselScienceData(payload);
            if (pkt == null || string.IsNullOrEmpty(pkt.VesselId))
                return;

            pkt.SourcePlayerId = session.PlayerId;

            lock (_stateLock)
            {
                if (_vesselAuthority.TryGetValue(pkt.VesselId, out int scienceOwner) &&
                    scienceOwner != 0 && scienceOwner != session.PlayerId)
                {
                    Log($"Blocked science data for {pkt.VesselId} from {session.PlayerName}: not the control owner.");
                    return;
                }

                // Clients send only the changed records for a vessel, so merge by
                // (partFlightId, moduleIndex) instead of replacing the whole set. That keeps
                // previously stored, still-valid records available for late joiners.
                if (!_vesselScienceData.TryGetValue(pkt.VesselId, out var stored) || stored == null)
                {
                    stored = new List<ScienceModuleRecord>();
                    _vesselScienceData[pkt.VesselId] = stored;
                }
                var incoming = pkt.Records ?? new List<ScienceModuleRecord>();
                for (int i = 0; i < incoming.Count; i++)
                {
                    ScienceModuleRecord rec = incoming[i];
                    if (rec == null) continue;
                    int existing = stored.FindIndex(s => s != null
                        && s.PartFlightId == rec.PartFlightId
                        && s.ModuleIndex == rec.ModuleIndex);
                    if (existing >= 0)
                        stored[existing] = rec;
                    else
                        stored.Add(rec);
                }
            }

            BroadcastExcept(session.PlayerId, PacketSerializer.SerializeVesselScienceData(pkt));
        }

        private void SendStoredVesselScienceTo(ClientSession session)
        {
            lock (_stateLock)
            {
                foreach (var kv in _vesselScienceData)
                {
                    if (string.IsNullOrEmpty(kv.Key) || kv.Value == null || kv.Value.Count == 0)
                        continue;
                    var pkt = new VesselScienceDataPacket
                    {
                        VesselId = kv.Key,
                        SourcePlayerId = 0,
                        Records = kv.Value
                    };
                    SendTo(session, PacketSerializer.SerializeVesselScienceData(pkt));
                }
            }
        }

        private void HandleVesselResourceData(ClientSession session, byte[] payload)
        {
            VesselResourceDataPacket pkt = PacketSerializer.DeserializeVesselResourceData(payload);
            if (pkt == null || string.IsNullOrEmpty(pkt.VesselId))
                return;

            pkt.SourcePlayerId = session.PlayerId;

            lock (_stateLock)
            {
                // Only the vessel's control owner may publish resource amounts when authority exists.
                if (_vesselAuthority.TryGetValue(pkt.VesselId, out int resOwner) && resOwner != 0 && resOwner != session.PlayerId)
                {
                    Log($"Blocked resource data for {pkt.VesselId} from {session.PlayerName}: not the control owner.");
                    return;
                }

                // Clients stream only changed records, so merge by (partFlightId, resourceName)
                // instead of replacing, keeping other resources valid for late joiners.
                if (!_vesselResourceData.TryGetValue(pkt.VesselId, out var stored) || stored == null)
                {
                    stored = new List<ResourceAmountRecord>();
                    _vesselResourceData[pkt.VesselId] = stored;
                }
                var incoming = pkt.Records ?? new List<ResourceAmountRecord>();
                for (int i = 0; i < incoming.Count; i++)
                {
                    ResourceAmountRecord rec = incoming[i];
                    if (rec == null) continue;
                    int existing = stored.FindIndex(s => s != null
                        && s.PartFlightId == rec.PartFlightId
                        && string.Equals(s.ResourceName, rec.ResourceName, StringComparison.Ordinal));
                    if (existing >= 0)
                        stored[existing] = rec;
                    else
                        stored.Add(rec);
                }
            }

            BroadcastExcept(session.PlayerId, PacketSerializer.SerializeVesselResourceData(pkt));
        }

        private void SendStoredVesselResourcesTo(ClientSession session, string onlyVesselId = null)
        {
            lock (_stateLock)
            {
                foreach (var kv in _vesselResourceData)
                {
                    if (string.IsNullOrEmpty(kv.Key) || kv.Value == null || kv.Value.Count == 0)
                        continue;
                    if (onlyVesselId != null && !string.Equals(kv.Key, onlyVesselId, StringComparison.Ordinal))
                        continue;
                    var pkt = new VesselResourceDataPacket
                    {
                        VesselId = kv.Key,
                        SourcePlayerId = 0,
                        Records = kv.Value
                    };
                    SendTo(session, PacketSerializer.SerializeVesselResourceData(pkt));
                }
            }
        }

        private void HandleAuthorityRequest(ClientSession session, byte[] payload)
        {
            string vesselId;
            bool claim;
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                vesselId = br.ReadString();
                claim = br.ReadBoolean();
            }

            int newOwner = 0;
            lock (_stateLock)
            {
                if (claim)
                {
                    bool otherPilotActive = false;
                    foreach (var c in _clients.Values)
                    {
                        if (c.PlayerId != session.PlayerId && c.Authenticated && c.ActiveVesselId == vesselId && c.RoleInActiveVessel == CoPilotRole.Pilot)
                        {
                            otherPilotActive = true;
                            break;
                        }
                    }

                    if (otherPilotActive && _vesselAuthority.TryGetValue(vesselId, out int existing) && existing != 0)
                    {
                        newOwner = existing;
                    }
                    else if (!_vesselAuthority.TryGetValue(vesselId, out int current) || current == 0 || current == session.PlayerId)
                    {
                        _vesselAuthority[vesselId] = session.PlayerId;
                        newOwner = session.PlayerId;
                    }
                    else
                    {
                        newOwner = current;
                    }
                }
                else
                {
                    if (_vesselAuthority.TryGetValue(vesselId, out int current) && current == session.PlayerId)
                    {
                        _vesselAuthority[vesselId] = 0;
                    }
                }
            }

            BroadcastAuthorityUpdate(vesselId, newOwner);
        }

        private void BroadcastAuthorityUpdate(string vesselId, int ownerPlayerId)
        {
            byte[] pkt = PacketSerializer.FramePacket(PacketType.VesselAuthorityUpdate, bw =>
            {
                PacketSerializer.WriteString(bw, vesselId);
                bw.Write(ownerPlayerId);
            });
            Broadcast(pkt);
        }

        private void HandleCoPilotJoin(ClientSession session, byte[] payload)
        {
            string vesselId;
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                vesselId = br.ReadString();
            }

            CoPilotRole assignedRole;
            lock (_stateLock)
            {
                if (!string.IsNullOrEmpty(session.ActiveVesselId) && session.ActiveVesselId != vesselId)
                {
                    if (_coPilotRoles.TryGetValue(session.ActiveVesselId, out var oldRoster))
                        oldRoster.Remove(session.PlayerId);
                }

                session.ActiveVesselId = vesselId;
                if (!_coPilotRoles.TryGetValue(vesselId, out var roster))
                {
                    roster = new Dictionary<int, CoPilotRole>();
                    _coPilotRoles[vesselId] = roster;
                }

                if (!roster.ContainsKey(session.PlayerId))
                {
                    bool hasPilot = false;
                    foreach (var r in roster.Values)
                        if (r == CoPilotRole.Pilot) hasPilot = true;

                    // If another client already owns this vessel, a joining player is a
                    // Co-Pilot, never the Pilot. This was assigning Pilot whenever the
                    // roster was empty and caused control/hijack confusion.
                    bool remoteOwner = _vesselAuthority.TryGetValue(vesselId, out int owner)
                        && owner != 0 && owner != session.PlayerId;
                    assignedRole = (hasPilot || remoteOwner) ? CoPilotRole.CoPilot : CoPilotRole.Pilot;
                    roster[session.PlayerId] = assignedRole;
                }
                else
                {
                    assignedRole = roster[session.PlayerId];
                }
                session.RoleInActiveVessel = assignedRole;
            }

            Broadcast(PacketSerializer.FramePacket(PacketType.CoPilotRoleAssign, bw =>
            {
                PacketSerializer.WriteString(bw, vesselId);
                bw.Write(session.PlayerId);
                bw.Write((byte)assignedRole);
            }));
            BroadcastPlayerList();
        }

        private void HandleCoPilotInput(ClientSession session, byte[] payload)
        {
            var inp = PacketSerializer.DeserializeCoPilotInput(payload);
            inp.PlayerId = session.PlayerId;
            lock (_stateLock)
            {
                if (_coPilotRoles.TryGetValue(inp.VesselId, out var roster)
                    && roster.TryGetValue(session.PlayerId, out CoPilotRole role)
                    && role == CoPilotRole.Observer)
                {
                    return;
                }
            }
            BroadcastExcept(session.PlayerId, PacketSerializer.SerializeCoPilotInput(inp));
        }

        private void HandleCoPilotAction(ClientSession session, byte[] payload)
        {
            DiscreteActionPacket act = PacketSerializer.DeserializeCoPilotAction(payload);
            act.PlayerId = session.PlayerId;

            lock (_stateLock)
            {
                if (_coPilotRoles.TryGetValue(act.VesselId, out var roster) && roster.TryGetValue(session.PlayerId, out CoPilotRole role))
                {
                    if (!CoPilotInputMixer.CanPerformAction(role, act.Action))
                    {
                        Log($"Blocked discrete action {act.Action} from {session.PlayerName} (Role: {role})");
                        return;
                    }

                    // Staging is allowed only for the actual control owner, even if the
                    // client claims the Pilot role. This prevents an accidental launch
                    // when a Co-Pilot moves a stage or presses Space.
                    if (act.Action == DiscreteVesselAction.Stage
                        && (!_vesselAuthority.TryGetValue(act.VesselId, out int stageOwner) || stageOwner != session.PlayerId))
                    {
                        Log($"Blocked staging from {session.PlayerName}: not the control owner of {act.VesselId}");
                        return;
                    }
                }
            }

            Broadcast(PacketSerializer.SerializeCoPilotAction(act));
        }

        private void HandleCoPilotRoleAssign(ClientSession session, byte[] payload)
        {
            string vesselId;
            int targetPlayerId;
            CoPilotRole newRole;
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                vesselId = br.ReadString();
                targetPlayerId = br.ReadInt32();
                newRole = (CoPilotRole)br.ReadByte();
            }

            List<(int playerId, CoPilotRole role)> extraRoleUpdates = null;
            int newAuthorityOwner = -1;

            lock (_stateLock)
            {
                if (_vesselAuthority.TryGetValue(vesselId, out int ownerBefore) && ownerBefore != 0 &&
                    ownerBefore != session.PlayerId && targetPlayerId != session.PlayerId)
                {
                    Log($"Blocked role assignment on {vesselId} by {session.PlayerName}: not the control owner.");
                    return;
                }

                if (!_coPilotRoles.TryGetValue(vesselId, out var roster))
                {
                    roster = new Dictionary<int, CoPilotRole>();
                    _coPilotRoles[vesselId] = roster;
                }

                // T1 Anti-Hijack & Handoff: only allow claiming Pilot if unclaimed, current Pilot left FLIGHT, or current Pilot is handing off
                if (newRole == CoPilotRole.Pilot)
                {
                    if (_vesselAuthority.TryGetValue(vesselId, out int currentOwner) && currentOwner != 0 && currentOwner != targetPlayerId && session.PlayerId != currentOwner)
                    {
                        if (_clients.TryGetValue(currentOwner, out var ownerSess)
                            && ownerSess.Authenticated
                            && ownerSess.ActiveVesselId == vesselId
                            && string.Equals(ownerSess.SceneName, "FLIGHT", StringComparison.OrdinalIgnoreCase))
                        {
                            Log($"Blocked Pilot hijack attempt on {vesselId} by {session.PlayerName} (owned by {ownerSess.PlayerName})");
                            return;
                        }
                    }

                    extraRoleUpdates = new List<(int, CoPilotRole)>();
                    var existingIds = new List<int>(roster.Keys);
                    foreach (int pid in existingIds)
                    {
                        if (pid != targetPlayerId && roster[pid] == CoPilotRole.Pilot)
                        {
                            roster[pid] = CoPilotRole.CoPilot;
                            if (_clients.TryGetValue(pid, out var prevPilotSession))
                                prevPilotSession.RoleInActiveVessel = CoPilotRole.CoPilot;
                            extraRoleUpdates.Add((pid, CoPilotRole.CoPilot));
                        }
                    }
                    _vesselAuthority[vesselId] = targetPlayerId;
                    newAuthorityOwner = targetPlayerId;
                }
                else if (_vesselAuthority.TryGetValue(vesselId, out int ownerAfter) && ownerAfter == targetPlayerId)
                {
                    _vesselAuthority[vesselId] = 0;
                    newAuthorityOwner = 0;
                }

                roster[targetPlayerId] = newRole;
                if (_clients.TryGetValue(targetPlayerId, out var targetSession))
                    targetSession.RoleInActiveVessel = newRole;
            }

            if (extraRoleUpdates != null)
            {
                foreach (var upd in extraRoleUpdates)
                {
                    Broadcast(PacketSerializer.FramePacket(PacketType.CoPilotRoleAssign, bw =>
                    {
                        PacketSerializer.WriteString(bw, vesselId);
                        bw.Write(upd.playerId);
                        bw.Write((byte)upd.role);
                    }));
                }
            }
            if (newAuthorityOwner >= 0)
            {
                BroadcastAuthorityUpdate(vesselId, newAuthorityOwner);
            }

            Broadcast(PacketSerializer.FramePacket(PacketType.CoPilotRoleAssign, bw =>
            {
                PacketSerializer.WriteString(bw, vesselId);
                bw.Write(targetPlayerId);
                bw.Write((byte)newRole);
            }));
            BroadcastPlayerList();
        }

        private void HandleWarpPropose(ClientSession session, byte[] payload)
        {
            int targetIdx;
            bool isPhys;
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                targetIdx = br.ReadInt32();
                isPhys = br.ReadBoolean();
            }

            WarpStatePacket result;
            lock (_stateLock)
            {
                // Safety: On-rails warp (>1x standard) is strictly blocked if ANY player's vessel is flying in atmosphere!
                if (!isPhys && targetIdx > 0)
                {
                    bool someoneInAtmo = false;
                    string inAtmoPlayerName = string.Empty;
                    foreach (var client in _clients.Values)
                    {
                        if (client.Authenticated && !string.IsNullOrEmpty(client.ActiveVesselId))
                        {
                            if (_vesselStates.TryGetValue(client.ActiveVesselId, out var vs))
                            {
                                if (vs.Situation == "FLYING")
                                {
                                    someoneInAtmo = true;
                                    inAtmoPlayerName = client.PlayerName;
                                    break;
                                }
                            }
                        }
                    }

                    if (someoneInAtmo)
                    {
                        Log($"Blocked standard warp proposal from {session.PlayerName}: {inAtmoPlayerName} is flying in atmosphere!");
                        var rejectPkt = new WarpStatePacket
                        {
                            CurrentWarpIndex = _warpManager.CurrentWarpIndex,
                            CurrentWarpRate = _warpManager.CurrentWarpRate,
                            IsPhysicsWarp = _warpManager.IsPhysicsWarp,
                            ProposedWarpIndex = targetIdx,
                            ProposedIsPhysicsWarp = false,
                            ProposerPlayerId = session.PlayerId,
                            VoteStatus = WarpVoteStatus.Rejected,
                            ServerUtc = ServerUtc,
                            VotesFor = 0,
                            VotesRequired = GetAuthenticatedPlayerIds().Count
                        };
                        SendTo(session, PacketSerializer.SerializeWarpState(rejectPkt));
                        return;
                    }
                }

                result = _warpManager.ProposeWarp(session.PlayerId, targetIdx, isPhys, GetAuthenticatedPlayerIds());
                if (result.VoteStatus == WarpVoteStatus.Voting)
                {
                    // The other player is often idle or does not see the vote prompt.
                    // Auto-approve the remaining votes so warp-to-point works for both.
                    var ids = GetAuthenticatedPlayerIds();
                    foreach (int pid in ids)
                    {
                        if (pid == session.PlayerId) continue;
                        result = _warpManager.CastVote(pid, true, ids);
                    }
                }
                result.ServerUtc = ServerUtc;
            }
            Broadcast(PacketSerializer.SerializeWarpState(result));
        }

        private void HandleWarpVoteCast(ClientSession session, byte[] payload)
        {
            bool approve;
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                approve = br.ReadBoolean();
            }

            WarpStatePacket result;
            lock (_stateLock)
            {
                result = _warpManager.CastVote(session.PlayerId, approve, GetAuthenticatedPlayerIds());
                result.ServerUtc = ServerUtc;
            }
            Broadcast(PacketSerializer.SerializeWarpState(result));
        }

        private void HandleQuicksaveInitiate(ClientSession session, byte[] payload)
        {
            string saveName;
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                saveName = br.ReadString();
            }
            if (string.IsNullOrWhiteSpace(saveName)) saveName = "quicksave";

            lock (_stateLock)
            {
                var bundle = new QuicksaveBundle
                {
                    SaveName = saveName,
                    SavedUtc = ServerUtc,
                    Career = PacketSerializer.DeserializeCareerSnapshot(
                        ExtractPayload(PacketSerializer.SerializeCareerSnapshot(Career))),
                    ProtoVessels = new Dictionary<string, VesselProtoPacket>(_protoVessels)
                };
                _quicksaves[saveName] = bundle;
            }

            Log($"Quicksave '{saveName}' created by {session.PlayerName} at UT={ServerUtc:F1}");
            if (!string.IsNullOrEmpty(PersistenceFilePath))
                SaveStateToDisk(PersistenceFilePath);
            Broadcast(PacketSerializer.FramePacket(PacketType.QuicksaveSnapshot, bw =>
            {
                PacketSerializer.WriteString(bw, saveName);
                bw.Write(ServerUtc);
            }));
        }

        private void HandleQuickloadInitiate(ClientSession session, byte[] payload)
        {
            string saveName;
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                saveName = br.ReadString();
            }
            if (string.IsNullOrWhiteSpace(saveName)) saveName = "quicksave";

            WarpStatePacket warpReset;
            lock (_stateLock)
            {
                if (!_quicksaves.TryGetValue(saveName, out var bundle))
                {
                    Log($"Quickload '{saveName}' requested by {session.PlayerName} not found.");
                    return;
                }

                Career = bundle.Career;
                Career.Revision++;
                ServerUtc = bundle.SavedUtc;
                _protoVessels.Clear();
                foreach (var kv in bundle.ProtoVessels)
                    _protoVessels[kv.Key] = kv.Value;

                warpReset = _warpManager.ProposeWarp(session.PlayerId, 0, false, GetAuthenticatedPlayerIds());
                warpReset.ServerUtc = ServerUtc;
            }

            Log($"Quickload '{saveName}' executed by {session.PlayerName} -> UT={ServerUtc:F1}");

            Broadcast(PacketSerializer.FramePacket(PacketType.QuickloadExecute, bw =>
            {
                PacketSerializer.WriteString(bw, saveName);
                bw.Write(ServerUtc);
            }));
            Broadcast(PacketSerializer.SerializeCareerSnapshot(Career));
            Broadcast(PacketSerializer.SerializeWarpState(warpReset));

            lock (_stateLock)
            {
                foreach (var vp in _protoVessels.Values)
                {
                    Broadcast(PacketSerializer.SerializeVesselProto(vp));
                }
            }
        }

        public void SaveStateToDisk(string filePath = null)
        {
            string target = string.IsNullOrEmpty(filePath) ? PersistenceFilePath : filePath;
            if (string.IsNullOrEmpty(target)) return;

            try
            {
                byte[] careerPkt;
                List<byte[]> protoPkts = new List<byte[]>();
                double ut;
                lock (_stateLock)
                {
                    ut = ServerUtc;
                    careerPkt = PacketSerializer.SerializeCareerSnapshot(Career);
                    foreach (var vp in _protoVessels.Values)
                        protoPkts.Add(PacketSerializer.SerializeVesselProto(vp));
                }

                string dir = Path.GetDirectoryName(Path.GetFullPath(target));
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                string tmp = target + ".tmp";
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var bw = new BinaryWriter(fs, Encoding.UTF8))
                {
                    bw.Write("KSPC1");
                    bw.Write(ut);
                    bw.Write(careerPkt.Length);
                    bw.Write(careerPkt);
                    bw.Write(protoPkts.Count);
                    for (int i = 0; i < protoPkts.Count; i++)
                    {
                        bw.Write(protoPkts[i].Length);
                        bw.Write(protoPkts[i]);
                    }
                }
                if (File.Exists(target)) File.Delete(target);
                File.Move(tmp, target);
            }
            catch (Exception ex)
            {
                Log($"SaveStateToDisk error: {ex.Message}");
            }
        }

        public bool LoadStateFromDisk(string filePath = null)
        {
            string target = string.IsNullOrEmpty(filePath) ? PersistenceFilePath : filePath;
            if (string.IsNullOrEmpty(target) || !File.Exists(target)) return false;

            try
            {
                using (var fs = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var br = new BinaryReader(fs, Encoding.UTF8))
                {
                    string magic = br.ReadString();
                    if (magic != "KSPC1") return false;
                    double ut = br.ReadDouble();
                    int careerLen = br.ReadInt32();
                    byte[] careerFramed = br.ReadBytes(careerLen);
                    var careerSnap = PacketSerializer.DeserializeCareerSnapshot(ExtractPayload(careerFramed));

                    int protoCount = br.ReadInt32();
                    var protos = new List<VesselProtoPacket>(protoCount);
                    for (int i = 0; i < protoCount; i++)
                    {
                        int pLen = br.ReadInt32();
                        byte[] pFramed = br.ReadBytes(pLen);
                        protos.Add(PacketSerializer.DeserializeVesselProto(ExtractPayload(pFramed)));
                    }

                    lock (_stateLock)
                    {
                        ServerUtc = ut;
                        Career = careerSnap;
                        _protoVessels.Clear();
                        for (int i = 0; i < protos.Count; i++)
                        {
                            if (protos[i] != null && !string.IsNullOrEmpty(protos[i].VesselId))
                                _protoVessels[protos[i].VesselId] = protos[i];
                        }
                    }
                    Log($"Loaded server state from {target}: UT={ut:F1}, Funds={careerSnap.Funds:F0}, Vessels={protos.Count}");
                    return true;
                }
            }
            catch (Exception ex)
            {
                Log($"LoadStateFromDisk error: {ex.Message}");
                return false;
            }
        }

        private static byte[] ExtractPayload(byte[] framed)
        {
            byte[] payload = new byte[framed.Length - 5];
            Buffer.BlockCopy(framed, 5, payload, 0, payload.Length);
            return payload;
        }

        private void BroadcastPlayerList()
        {
            var list = new List<PlayerInfo>();
            foreach (var c in _clients.Values)
            {
                if (c.Authenticated)
                    list.Add(c.ToPlayerInfo());
            }
            Broadcast(PacketSerializer.SerializePlayerList(list));
        }

        private void SendTo(ClientSession session, byte[] framedPacket)
        {
            try
            {
                lock (session.SendLock)
                {
                    if (session.Tcp != null && session.Tcp.Connected)
                    {
                        session.Stream.Write(framedPacket, 0, framedPacket.Length);
                    }
                }
            }
            catch { }
        }

        private void Broadcast(byte[] framedPacket)
        {
            foreach (var c in _clients.Values)
            {
                if (c.Authenticated)
                    SendTo(c, framedPacket);
            }
        }

        private void BroadcastExcept(int excludedPlayerId, byte[] framedPacket)
        {
            foreach (var c in _clients.Values)
            {
                if (c.Authenticated && c.PlayerId != excludedPlayerId)
                    SendTo(c, framedPacket);
            }
        }
    }
}
