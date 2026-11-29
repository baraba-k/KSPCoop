using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using KSPCoop.Shared;

namespace KSPCoop.Client
{
    /// <summary>
    /// Thread-safe TCP network client for KSP 1.
    /// Reads packets on a background thread and dispatches them on Unity's main thread.
    /// </summary>
    public class CoopNetworkClient
    {
        private TcpClient _tcp;
        private NetworkStream _stream;
        private Thread _readThread;
        private Thread _connectThread;
        private volatile bool _connected;
        private volatile bool _connecting;
        private int _connectionGen;
        private readonly object _sendLock = new object();
        private readonly ConcurrentQueue<NetPacket> _incoming = new ConcurrentQueue<NetPacket>();
        private readonly ConcurrentQueue<string> _disconnectQueue = new ConcurrentQueue<string>();
        private readonly ConcurrentQueue<string> _connectErrorQueue = new ConcurrentQueue<string>();

        public bool IsConnected => _connected && _tcp != null && _tcp.Connected;
        public bool IsConnecting => _connecting;
        public int LocalPlayerId { get; private set; }
        public string LocalPlayerName { get; private set; } = "Jebediah";

        public event Action<NetPacket> OnPacketReceived;
        public event Action<string> OnDisconnected;
        public event Action<string> OnConnectError;

        public void Connect(string host, int port, string playerName, string password = "", string dlcInfo = "", CoopGameMode gameMode = CoopGameMode.Unknown)
        {
            Disconnect();
            int myGen = Interlocked.Increment(ref _connectionGen);
            LocalPlayerName = string.IsNullOrWhiteSpace(playerName) ? "Kerbonaut" : playerName.Trim();
            _connecting = true;

            string targetHost = (host ?? "").Trim();
            string targetPass = password ?? string.Empty;
            string targetDlc = dlcInfo ?? string.Empty;

            _connectThread = new Thread(() =>
            {
                try
                {
                    IPAddress parsedIp;
                    TcpClient client;
                    if (IPAddress.TryParse(targetHost, out parsedIp))
                    {
                        client = new TcpClient(parsedIp.AddressFamily) { NoDelay = true };
                        IAsyncResult ar = client.BeginConnect(parsedIp, port, null, null);
                        if (!ar.AsyncWaitHandle.WaitOne(4500))
                        {
                            try { client.Close(); } catch { }
                            throw new SocketException((int)SocketError.TimedOut);
                        }
                        client.EndConnect(ar);
                    }
                    else
                    {
                        IPAddress[] addrs = Dns.GetHostAddresses(targetHost);
                        if (addrs == null || addrs.Length == 0)
                            throw new SocketException((int)SocketError.HostNotFound);

                        IPAddress chosen = addrs[0];
                        for (int i = 0; i < addrs.Length; i++)
                        {
                            if (addrs[i].AddressFamily == AddressFamily.InterNetwork) { chosen = addrs[i]; break; }
                        }
                        client = new TcpClient(chosen.AddressFamily) { NoDelay = true };
                        IAsyncResult ar = client.BeginConnect(chosen, port, null, null);
                        if (!ar.AsyncWaitHandle.WaitOne(4500))
                        {
                            try { client.Close(); } catch { }
                            throw new SocketException((int)SocketError.TimedOut);
                        }
                        client.EndConnect(ar);
                    }

                    if (!_connecting || myGen != Volatile.Read(ref _connectionGen))
                    {
                        try { client.Close(); } catch { }
                        return;
                    }

                    lock (_sendLock)
                    {
                        _tcp = client;
                        _stream = _tcp.GetStream();
                        _connected = true;
                        _connecting = false;
                    }

                    _readThread = new Thread(() => ReadLoop(myGen)) { IsBackground = true, Name = "KSPCoop-NetRead" };
                    _readThread.Start();

                    Send(PacketSerializer.SerializeHandshakeRequest(LocalPlayerName, targetPass, PacketSerializer.ProtocolVersion, targetDlc, gameMode));
                }
                catch (SocketException sex)
                {
                    if (myGen == Volatile.Read(ref _connectionGen))
                    {
                        _connecting = false;
                        _connectErrorQueue.Enqueue(FormatSocketError(sex));
                    }
                }
                catch (Exception ex)
                {
                    if (myGen == Volatile.Read(ref _connectionGen))
                    {
                        _connecting = false;
                        _connectErrorQueue.Enqueue(ex.Message);
                    }
                }
            })
            {
                IsBackground = true,
                Name = "KSPCoop-Connect"
            };
            _connectThread.Start();
        }

        private static string FormatSocketError(SocketException sex)
        {
            switch (sex.SocketErrorCode)
            {
                case SocketError.TimedOut:
                    return CoopL10n.Tr("NET_ERR_TIMEOUT");
                case SocketError.ConnectionRefused:
                    return CoopL10n.Tr("NET_ERR_REFUSED");
                case SocketError.HostNotFound:
                    return CoopL10n.Tr("NET_ERR_NOT_FOUND");
                default:
                    return CoopL10n.Tr("NET_ERR_GENERIC", sex.SocketErrorCode, sex.Message);
            }
        }

        public void Disconnect()
        {
            Interlocked.Increment(ref _connectionGen);
            _connecting = false;
            _connected = false;
            lock (_sendLock)
            {
                try { _tcp?.Close(); } catch { }
                _tcp = null;
                _stream = null;
            }
            while (_incoming.TryDequeue(out _)) { }
            while (_disconnectQueue.TryDequeue(out _)) { }
            while (_connectErrorQueue.TryDequeue(out _)) { }
            LocalPlayerId = 0;
        }

        public void Send(byte[] framedPacket)
        {
            if (!_connected || framedPacket == null) return;
            try
            {
                lock (_sendLock)
                {
                    if (!_connected || _stream == null) return;
                    _stream.Write(framedPacket, 0, framedPacket.Length);
                }
            }
            catch (Exception ex)
            {
                if (_connected)
                {
                    _connected = false;
                    _disconnectQueue.Enqueue(ex.Message);
                }
            }
        }

        public void SetAssignedPlayerId(int playerId)
        {
            LocalPlayerId = playerId;
        }

        /// <summary>
        /// Must be called from Unity's Update() on the main thread.
        /// </summary>
        public void DrainMainThreadQueue()
        {
            int processed = 0;
            while (processed < 250 && _incoming.TryDequeue(out NetPacket pkt))
            {
                OnPacketReceived?.Invoke(pkt);
                processed++;
            }

            while (_connectErrorQueue.TryDequeue(out string err))
            {
                OnConnectError?.Invoke(err);
            }

            while (_disconnectQueue.TryDequeue(out string reason))
            {
                OnDisconnected?.Invoke(reason);
            }
        }

        private void ReadLoop(int myGen)
        {
            try
            {
                while (_connected && myGen == Volatile.Read(ref _connectionGen))
                {
                    NetworkStream stream = _stream;
                    TcpClient tcp = _tcp;
                    if (stream == null || tcp == null || !tcp.Connected) break;
                    NetPacket pkt = PacketSerializer.ReadFramedPacket(stream);
                    if (pkt == null) break;
                    _incoming.Enqueue(pkt);
                }
            }
            catch (IOException) { }
            catch (Exception ex)
            {
                if (_connected && myGen == Volatile.Read(ref _connectionGen))
                    _disconnectQueue.Enqueue(ex.Message);
            }
            finally
            {
                if (_connected && myGen == Volatile.Read(ref _connectionGen))
                {
                    _connected = false;
                    _disconnectQueue.Enqueue(CoopL10n.Tr("MSG_CONNECTION_CLOSED"));
                }
            }
        }
    }
}
