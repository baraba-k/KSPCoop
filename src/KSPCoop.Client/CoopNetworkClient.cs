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

        public void Connect(string host, int port, string playerName, string password = "", string dlcInfo = "")
        {
            Disconnect();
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

                    if (!_connecting)
                    {
                        try { client.Close(); } catch { }
                        return;
                    }

                    _tcp = client;
                    _stream = _tcp.GetStream();
                    _connected = true;
                    _connecting = false;

                    _readThread = new Thread(ReadLoop) { IsBackground = true, Name = "KSPCoop-NetRead" };
                    _readThread.Start();

                    Send(PacketSerializer.SerializeHandshakeRequest(LocalPlayerName, targetPass, PacketSerializer.ProtocolVersion, targetDlc));
                }
                catch (SocketException sex)
                {
                    _connecting = false;
                    _connectErrorQueue.Enqueue(FormatSocketError(sex));
                }
                catch (Exception ex)
                {
                    _connecting = false;
                    _connectErrorQueue.Enqueue(ex.Message);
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
                    return "Тайм-аут подключения (4.5 с). Проверьте IP, порт, брандмауэр, Radmin VPN или проброс портов (NAT).";
                case SocketError.ConnectionRefused:
                    return "Сервер отклонил подключение. Убедитесь, что хост запустил сервер и указан верный порт.";
                case SocketError.HostNotFound:
                    return "Адрес сервера не найден. Проверьте правильность IP или домена.";
                default:
                    return $"Ошибка сети ({sex.SocketErrorCode}): {sex.Message}";
            }
        }

        public void Disconnect()
        {
            _connecting = false;
            _connected = false;
            try { _tcp?.Close(); } catch { }
            _tcp = null;
            _stream = null;
            LocalPlayerId = 0;
        }

        public void Send(byte[] framedPacket)
        {
            if (!IsConnected || framedPacket == null) return;
            try
            {
                lock (_sendLock)
                {
                    _stream.Write(framedPacket, 0, framedPacket.Length);
                }
            }
            catch (Exception ex)
            {
                _connected = false;
                _disconnectQueue.Enqueue(ex.Message);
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
            while (processed < 100 && _incoming.TryDequeue(out NetPacket pkt))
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

        private void ReadLoop()
        {
            try
            {
                while (_connected && _tcp != null && _tcp.Connected)
                {
                    NetPacket pkt = PacketSerializer.ReadFramedPacket(_stream);
                    if (pkt == null) break;
                    _incoming.Enqueue(pkt);
                }
            }
            catch (IOException) { }
            catch (Exception ex)
            {
                if (_connected) _disconnectQueue.Enqueue(ex.Message);
            }
            finally
            {
                if (_connected)
                {
                    _connected = false;
                    _disconnectQueue.Enqueue("Connection closed by server.");
                }
            }
        }
    }
}
