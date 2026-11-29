using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace KSPCoop.Shared
{
    /// <summary>
    /// Standalone server settings. INI-like format so the server has no KSP dependency.
    /// Missing keys keep safe defaults, so an old config never breaks startup.
    /// </summary>
    public sealed class CoopServerConfig
    {
        public string BindIp = "0.0.0.0";
        public int Port = 25565;
        public string Password = string.Empty;
        public int MaxPlayers = 8;
        public string StatePath = "coop_server_state.dat";

        public int TickHz = 20;
        public double AutoSaveSeconds = 30.0;
        public double DedupeRewardSeconds = 1.5;

        public int ActiveSendHz = 20;
        public int SecondarySendHz = 1;
        public double ProtoFlushSeconds = 0.25;
        public double ChecksumSeconds = 15.0;

        public bool BlockWarpInAtmosphere = true;
        public bool AllowPhysicsWarp = true;
        public bool RequireUnanimousWarp = true;

        public bool OrbitColorsEnabled = true;
        public bool ColorOwnVessels = false;
        public bool IncludeDebris = false;
        public bool IncludeEva = false;
        public string OrbitPalette = "FF3B30,FF9500,FFCC00,34C759,00C7BE,007AFF,5856D6,AF52DE,FF2D55,A2845C";

        public bool BlockStageWhenNotOwner = true;
        public bool BlockPilotHijack = true;
        public bool RejectNegativeFunds = true;
        public bool LogTraffic = false;

        public bool AutoUpdate = true;
        public double UpdateCheckHours = 6.0;
        public string UpdateRepo = "baraba-k/KSPCoop";

        public static string DefaultPath()
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "KSPCoop.cfg");
        }

        public static CoopServerConfig Load(string path)
        {
            var cfg = new CoopServerConfig();
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return cfg;

            string section = string.Empty;
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    section = line.Substring(1, line.Length - 2).Trim().ToLowerInvariant();
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                string val = line.Substring(eq + 1).Trim();
                if (val.Length >= 2 && val[0] == '"' && val[val.Length - 1] == '"')
                    val = val.Substring(1, val.Length - 2);

                try { Apply(cfg, section, key, val); }
                catch { /* keep defaults */ }
            }
            return cfg;
        }

        private static void Apply(CoopServerConfig c, string s, string k, string v)
        {
            switch (s + "." + k)
            {
                case "server.bindip": c.BindIp = v; break;
                case "server.port": c.Port = int.Parse(v, CultureInfo.InvariantCulture); break;
                case "server.password": c.Password = v; break;
                case "server.maxplayers": c.MaxPlayers = int.Parse(v, CultureInfo.InvariantCulture); break;
                case "server.statepath": c.StatePath = v; break;
                case "network.tickhz": c.TickHz = Math.Max(1, int.Parse(v, CultureInfo.InvariantCulture)); break;
                case "network.logtraffic": c.LogTraffic = bool.Parse(v); break;
                case "sync.activesendhz": c.ActiveSendHz = Math.Max(1, int.Parse(v, CultureInfo.InvariantCulture)); break;
                case "sync.secondarysendhz": c.SecondarySendHz = Math.Max(1, int.Parse(v, CultureInfo.InvariantCulture)); break;
                case "sync.protoflushseconds": c.ProtoFlushSeconds = double.Parse(v, CultureInfo.InvariantCulture); break;
                case "sync.checksumseconds": c.ChecksumSeconds = double.Parse(v, CultureInfo.InvariantCulture); break;
                case "career.autosaveseconds": c.AutoSaveSeconds = double.Parse(v, CultureInfo.InvariantCulture); break;
                case "career.deduperewardseconds": c.DedupeRewardSeconds = double.Parse(v, CultureInfo.InvariantCulture); break;
                case "warp.blockinatmosphere": c.BlockWarpInAtmosphere = bool.Parse(v); break;
                case "warp.allowphysicswarp": c.AllowPhysicsWarp = bool.Parse(v); break;
                case "warp.requireunanimous": c.RequireUnanimousWarp = bool.Parse(v); break;
                case "orbit_colors.enabled": c.OrbitColorsEnabled = bool.Parse(v); break;
                case "orbit_colors.colorownvessels": c.ColorOwnVessels = bool.Parse(v); break;
                case "orbit_colors.includedebris": c.IncludeDebris = bool.Parse(v); break;
                case "orbit_colors.includeeva": c.IncludeEva = bool.Parse(v); break;
                case "orbit_colors.palette": c.OrbitPalette = v; break;
                case "safety.blockstagewhennotowner": c.BlockStageWhenNotOwner = bool.Parse(v); break;
                case "safety.blockpilothijack": c.BlockPilotHijack = bool.Parse(v); break;
                case "safety.rejectnegativefunds": c.RejectNegativeFunds = bool.Parse(v); break;
                case "update.auto": c.AutoUpdate = bool.Parse(v); break;
                case "update.checkhours": c.UpdateCheckHours = Math.Max(0.1, double.Parse(v, CultureInfo.InvariantCulture)); break;
                case "update.repo": c.UpdateRepo = v; break;
            }
        }
    }
}
