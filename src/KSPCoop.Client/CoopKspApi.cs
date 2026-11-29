using System;
using System.Collections.Generic;
using KSPCoop.Shared;

namespace KSPCoop.Client
{
    /// <summary>
    /// Public integration surface for other KSP mods.
    /// Events are raised on the Unity main thread by CoopModMain.
    /// </summary>
    public static class CoopKspApi
    {
        public static event Action<string, string, bool> ChatMessageReceived;
        public static event Action<IList<PlayerInfo>> PlayerListUpdated;
        public static event Action Connected;
        public static event Action<string> Disconnected;

        public static bool IsConnected
        {
            get { return CoopModMain.Instance != null && CoopModMain.Instance.Net != null && CoopModMain.Instance.Net.IsConnected; }
        }

        public static int LocalPlayerId
        {
            get { return CoopModMain.Instance != null && CoopModMain.Instance.Net != null ? CoopModMain.Instance.Net.LocalPlayerId : 0; }
        }

        public static void SendChat(string text)
        {
            CoopModMain.Instance?.SendChat(text);
        }

        internal static void RaiseChat(string sender, string text, bool isSystem)
        {
            try { ChatMessageReceived?.Invoke(sender ?? string.Empty, text ?? string.Empty, isSystem); }
            catch { }
        }

        internal static void RaisePlayerList(IList<PlayerInfo> players)
        {
            var copy = players == null ? new List<PlayerInfo>() : new List<PlayerInfo>(players);
            try { PlayerListUpdated?.Invoke(copy); }
            catch { }
        }

        internal static void RaiseConnected()
        {
            try { Connected?.Invoke(); }
            catch { }
        }

        internal static void RaiseDisconnected(string reason)
        {
            try { Disconnected?.Invoke(reason ?? string.Empty); }
            catch { }
        }
    }
}
