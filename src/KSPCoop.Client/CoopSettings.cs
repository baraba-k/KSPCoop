using System;
using System.IO;
using UnityEngine;

namespace KSPCoop.Client
{
    public class CoopSettings
    {
        public string PlayerName = "Jebediah";
        public string HostBindIp = "0.0.0.0";
        public string HostPort = "25565";
        public string HostPassword = "";
        public string JoinIp = "127.0.0.1";
        public string JoinPort = "25565";
        public string JoinPassword = "";

        private static string GetConfigPath()
        {
            string dir = Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "KSPCoop", "PluginData");
            if (!Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            return Path.Combine(dir, "settings.cfg");
        }

        public void Load()
        {
            try
            {
                string path = GetConfigPath();
                if (!File.Exists(path)) return;

                ConfigNode node = ConfigNode.Load(path);
                if (node == null) return;

                ConfigNode sNode = node.GetNode("KSPCOOP_SETTINGS") ?? node;
                PlayerName = sNode.GetValue("PlayerName") ?? PlayerName;
                HostBindIp = sNode.GetValue("HostBindIp") ?? HostBindIp;
                HostPort = sNode.GetValue("HostPort") ?? HostPort;
                HostPassword = sNode.GetValue("HostPassword") ?? HostPassword;
                JoinIp = sNode.GetValue("JoinIp") ?? JoinIp;
                JoinPort = sNode.GetValue("JoinPort") ?? JoinPort;
                JoinPassword = sNode.GetValue("JoinPassword") ?? JoinPassword;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[KSPCoop] Failed to load settings: {ex.Message}");
            }
        }

        public void Save()
        {
            try
            {
                string path = GetConfigPath();
                var node = new ConfigNode("KSPCOOP_SETTINGS");
                node.AddValue("PlayerName", PlayerName ?? "Jebediah");
                node.AddValue("HostBindIp", HostBindIp ?? "0.0.0.0");
                node.AddValue("HostPort", HostPort ?? "25565");
                node.AddValue("HostPassword", HostPassword ?? "");
                node.AddValue("JoinIp", JoinIp ?? "127.0.0.1");
                node.AddValue("JoinPort", JoinPort ?? "25565");
                node.AddValue("JoinPassword", JoinPassword ?? "");

                var root = new ConfigNode();
                root.AddNode(node);
                root.Save(path);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[KSPCoop] Failed to save settings: {ex.Message}");
            }
        }
    }
}
