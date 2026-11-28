using System;
using KSPCoop.Shared;

namespace KSPCoop.Server
{
    internal static class Program
    {
        private static void Main(string[] args)
        {
            int port = 25565;
            string bindIp = "0.0.0.0";
            string password = string.Empty;

            if (args.Length > 0 && int.TryParse(args[0], out int parsed))
                port = parsed;
            if (args.Length > 1)
                bindIp = args[1];
            if (args.Length > 2)
                password = args[2];

            var server = new CoopServer(bindIp, port, password);
            server.PersistenceFilePath = "coop_server_state.dat";
            server.OnLog += Console.WriteLine;
            server.LoadStateFromDisk();
            server.Start();

            Console.WriteLine("Press ENTER to stop the KSPCoop Career Server...");
            Console.ReadLine();
            server.Stop();
        }
    }
}
