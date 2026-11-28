using System;
using System.Collections.Generic;
using UnityEngine;

namespace KSPCoop.Client
{
    /// <summary>
    /// Structured diagnostic logger for KSPCoop with per-key rate limiting for high-frequency events.
    /// </summary>
    public static class CoopDiagnostics
    {
        public static bool VerboseEnabled { get; set; } = false;

        private static readonly Dictionary<string, float> LastLogTimes = new Dictionary<string, float>();

        public static void Info(string category, int playerId, string vesselId, string message)
        {
            string vidShort = ShortId(vesselId);
            Debug.Log($"[KSPCoop][{category}][P:{playerId}][V:{vidShort}] {message}");
        }

        public static void Warn(string category, int playerId, string vesselId, string message)
        {
            string vidShort = ShortId(vesselId);
            Debug.LogWarning($"[KSPCoop][{category}][P:{playerId}][V:{vidShort}] {message}");
        }

        public static void Error(string category, int playerId, string vesselId, string message)
        {
            string vidShort = ShortId(vesselId);
            Debug.LogError($"[KSPCoop][{category}][P:{playerId}][V:{vidShort}] {message}");
        }

        public static void Throttled(string key, float minIntervalSeconds, string category, int playerId, string vesselId, string message)
        {
            if (!VerboseEnabled && minIntervalSeconds < 5f) return;
            float now = Time.unscaledTime;
            if (LastLogTimes.TryGetValue(key, out float last) && (now - last) < minIntervalSeconds)
                return;
            if (LastLogTimes.Count > 500) LastLogTimes.Clear();
            LastLogTimes[key] = now;
            Info(category, playerId, vesselId, message);
        }

        private static string ShortId(string id)
        {
            if (string.IsNullOrEmpty(id)) return "-";
            return id.Length > 8 ? id.Substring(0, 8) : id;
        }
    }
}
