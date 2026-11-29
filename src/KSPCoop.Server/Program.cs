using System;
using System.IO;
using KSPCoop.Shared;

namespace KSPCoop.Server
{
    internal static class Program
    {
        private static void Main(string[] args)
        {
            string configPath = null;
            int argIndex = 0;
            if (args.Length >= 2 && string.Equals(args[0], "--config", StringComparison.OrdinalIgnoreCase))
            {
                configPath = args[1];
                argIndex = 2;
            }

            if (string.IsNullOrEmpty(configPath))
                configPath = CoopServerConfig.DefaultPath();

            CoopServerConfig cfg = CoopServerConfig.Load(configPath);

            int port = cfg.Port;
            string bindIp = cfg.BindIp;
            string password = cfg.Password;

            if (args.Length > argIndex && int.TryParse(args[argIndex], out int parsedPort))
                port = parsedPort;
            if (args.Length > argIndex + 1)
                bindIp = args[argIndex + 1];
            if (args.Length > argIndex + 2)
                password = args[argIndex + 2];

            var server = new CoopServer(bindIp, port, password)
            {
                TickIntervalMs = 1000 / Math.Max(1, cfg.TickHz),
                AutoSaveSeconds = cfg.AutoSaveSeconds,
                DedupeRewardSeconds = cfg.DedupeRewardSeconds,
                MaxPlayers = cfg.MaxPlayers
            };

            string configDir = Path.GetDirectoryName(Path.GetFullPath(configPath)) ?? AppDomain.CurrentDomain.BaseDirectory;
            string statePath = string.IsNullOrEmpty(cfg.StatePath) ? "coop_server_state.dat" : cfg.StatePath;
            server.PersistenceFilePath = Path.IsPathRooted(statePath)
                ? statePath
                : Path.Combine(configDir, statePath);

            server.OnLog += Console.WriteLine;
            server.LoadStateFromDisk();
            server.Start();

            Console.WriteLine($"KSPCoop server started on {bindIp}:{server.BoundPort}. Config: {configPath}");
            Console.WriteLine("Admin commands: players, kick, ban, unban, say, save, stop, help");

            var updater = new ServerUpdater(
                cfg.UpdateRepo,
                cfg.AutoUpdate,
                cfg.UpdateCheckHours,
                Path.GetFullPath(configPath),
                server.PersistenceFilePath,
                args,
                () => { try { server.Stop(); } catch { } },
                Console.WriteLine);
            updater.Start();

            var stopEvent = new System.Threading.ManualResetEventSlim(false);
            Console.CancelKeyPress += (s, e) =>
            {
                e.Cancel = true;
                stopEvent.Set();
            };
            if (Console.IsInputRedirected)
            {
                stopEvent.Wait();
            }
            else
            {
                while (!stopEvent.IsSet)
                {
                    string command = Console.ReadLine();
                    if (command == null) break;
                    if (server.ExecuteAdminCommand(command)) break;
                }
            }
            server.Stop();
        }
    }
}
