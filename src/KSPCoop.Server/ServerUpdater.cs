using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Threading;
using KSPCoop.Shared;

namespace KSPCoop.Server
{
    /// <summary>
    /// Checks GitHub Releases for a newer server build and applies it with a
    /// small platform-specific helper after the current process exits.
    /// </summary>
    internal sealed class ServerUpdater
    {
        public const string CurrentVersion = "1.8.1";

        private const string UserAgent = "KSPCoop-Server-Updater/1.0";
        private readonly string _repo;
        private readonly bool _enabled;
        private readonly double _checkHours;
        private readonly string _configPath;
        private readonly string _statePath;
        private readonly string[] _args;
        private readonly Action _shutdown;
        private readonly Action<string> _log;
        private Timer _timer;
        private int _checking;

        public ServerUpdater(
            string repo,
            bool enabled,
            double checkHours,
            string configPath,
            string statePath,
            string[] args,
            Action shutdown,
            Action<string> log)
        {
            _repo = string.IsNullOrWhiteSpace(repo) ? UpdateVersionHelper.DefaultGitHubRepo : repo.Trim();
            _enabled = enabled;
            _checkHours = Math.Max(0.1, checkHours);
            _configPath = configPath ?? string.Empty;
            _statePath = statePath ?? string.Empty;
            _args = args ?? Array.Empty<string>();
            _shutdown = shutdown;
            _log = log ?? (_ => { });
        }

        public void Start()
        {
            if (!_enabled)
            {
                _log("Auto-update is disabled in KSPCoop.cfg.");
                return;
            }

            _timer = new Timer(_ => CheckForUpdates(), null, TimeSpan.FromSeconds(20), TimeSpan.FromHours(_checkHours));
        }

        private void CheckForUpdates()
        {
            if (Interlocked.CompareExchange(ref _checking, 1, 0) != 0) return;
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                string apiUrl = $"https://api.github.com/repos/{_repo}/releases?per_page=30";
                var request = (HttpWebRequest)WebRequest.Create(apiUrl);
                request.Method = "GET";
                request.UserAgent = UserAgent;
                request.Accept = "application/vnd.github+json";
                request.Timeout = 10000;
                request.ReadWriteTimeout = 10000;

                string json;
                using (var response = (HttpWebResponse)request.GetResponse())
                using (var stream = response.GetResponseStream())
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    json = reader.ReadToEnd();
                }

                string assetName = IsWindows
                    ? UpdateVersionHelper.ServerWindowsAssetName
                    : UpdateVersionHelper.ServerLinuxAssetName;

                if (!UpdateVersionHelper.ParseGitHubLatestReleaseJson(json, assetName, out string tag, out string url))
                {
                    _log($"No server asset '{assetName}' found in the latest GitHub release.");
                    return;
                }

                if (!UpdateVersionHelper.IsNewerVersion(tag, CurrentVersion))
                {
                    return;
                }

                _log($"Server update {tag} found (current v{CurrentVersion}). Downloading...");
                DownloadAndApply(url, tag, assetName);
            }
            catch (Exception ex)
            {
                _log($"Server update check failed: {ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _checking, 0);
            }
        }

        private void DownloadAndApply(string url, string tag, string assetName)
        {
            string serverDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string updateDir = Path.Combine(serverDir, "update");
            string zipPath = Path.Combine(updateDir, assetName);
            string stagedDir = Path.Combine(updateDir, "staged");
            Directory.CreateDirectory(updateDir);

            try
            {
                if (File.Exists(zipPath)) File.Delete(zipPath);
                if (Directory.Exists(stagedDir)) Directory.Delete(stagedDir, true);

                using (var web = new WebClient())
                {
                    web.Headers.Add("User-Agent", UserAgent);
                    web.DownloadFile(url, zipPath);
                }
                if (!File.Exists(zipPath) || new FileInfo(zipPath).Length < 1024)
                    throw new InvalidDataException("Downloaded server archive is empty.");

                Directory.CreateDirectory(stagedDir);
                ZipFile.ExtractToDirectory(zipPath, stagedDir);
                string exePath = GetExecutablePath(serverDir);
                string scriptPath = WriteApplyScript(updateDir, serverDir, stagedDir, exePath);
                _log($"Server update {tag} staged. Restarting through {Path.GetFileName(scriptPath)}...");
                StartApplyScript(scriptPath, updateDir);
                _shutdown?.Invoke();
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                _log($"Server auto-update failed: {ex.Message}");
            }
        }

        private static bool IsWindows
        {
            get { return Path.DirectorySeparatorChar == '\\'; }
        }

        private static string GetExecutablePath(string serverDir)
        {
            try
            {
                string main = Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrEmpty(main) && File.Exists(main))
                    return main;
            }
            catch { }
            return Path.Combine(serverDir, IsWindows ? "KSPCoop.Server.exe" : "KSPCoop.Server");
        }

        private string WriteApplyScript(string updateDir, string serverDir, string stagedDir, string exePath)
        {
            string path = Path.Combine(updateDir, IsWindows ? "apply_update.ps1" : "apply_update.sh");
            if (IsWindows)
                File.WriteAllText(path, BuildPowerShellScript(serverDir, stagedDir, exePath), new UTF8Encoding(false));
            else
                File.WriteAllText(path, BuildBashScript(serverDir, stagedDir, exePath), new UTF8Encoding(false));
            return path;
        }

        private string BuildPowerShellScript(string serverDir, string stagedDir, string exePath)
        {
            string args = BuildWindowsArguments();
            var sb = new StringBuilder();
            sb.AppendLine("$ErrorActionPreference = 'Stop'");
            sb.AppendLine("$serverDir = '" + EscapePowerShell(serverDir) + "'");
            sb.AppendLine("$stagedDir = '" + EscapePowerShell(stagedDir) + "'");
            sb.AppendLine("$exePath = '" + EscapePowerShell(exePath) + "'");
            sb.AppendLine("$configPath = '" + EscapePowerShell(_configPath) + "'");
            sb.AppendLine("$statePath = '" + EscapePowerShell(_statePath) + "'");
            sb.AppendLine("$logPath = Join-Path (Split-Path $stagedDir -Parent) 'update.log'");
            sb.AppendLine("function Log($m) { Add-Content -Path $logPath -Value ('[' + (Get-Date -Format 'HH:mm:ss') + '] ' + $m) -Encoding UTF8 }");
            sb.AppendLine("try {");
            sb.AppendLine("  Wait-Process -Id " + Process.GetCurrentProcess().Id + " -Timeout 90 -ErrorAction SilentlyContinue");
            sb.AppendLine("  Start-Sleep -Seconds 2");
            sb.AppendLine("  $backup = Join-Path $serverDir 'update\\backup'");
            sb.AppendLine("  if (Test-Path $backup) { Remove-Item $backup -Recurse -Force }");
            sb.AppendLine("  New-Item -ItemType Directory -Force -Path $backup | Out-Null");
            sb.AppendLine("  if (Test-Path $configPath) { Copy-Item $configPath (Join-Path $backup 'KSPCoop.cfg') -Force }");
            sb.AppendLine("  if (Test-Path $statePath) { Copy-Item $statePath (Join-Path $backup 'state.dat') -Force }");
            sb.AppendLine("  Get-ChildItem -LiteralPath $stagedDir -Force | ForEach-Object { Copy-Item $_.FullName -Destination $serverDir -Recurse -Force }");
            sb.AppendLine("  if (Test-Path (Join-Path $backup 'KSPCoop.cfg')) { Copy-Item (Join-Path $backup 'KSPCoop.cfg') $configPath -Force }");
            sb.AppendLine("  if (Test-Path (Join-Path $backup 'state.dat')) { Copy-Item (Join-Path $backup 'state.dat') $statePath -Force }");
            sb.AppendLine("  Log 'Update applied successfully.'");
            sb.AppendLine("  Start-Process -FilePath $exePath -ArgumentList '" + EscapePowerShell(args) + "' -WorkingDirectory $serverDir");
            sb.AppendLine("} catch { Log ('UPDATE ERROR: ' + $_.Exception.Message); Start-Process -FilePath $exePath -ArgumentList '" + EscapePowerShell(args) + "' -WorkingDirectory $serverDir }");
            return sb.ToString();
        }

        private string BuildBashScript(string serverDir, string stagedDir, string exePath)
        {
            string args = BuildBashArguments();
            var sb = new StringBuilder();
            sb.AppendLine("#!/usr/bin/env bash");
            sb.AppendLine("set -u");
            sb.AppendLine("SERVER_DIR=" + BashQuote(serverDir));
            sb.AppendLine("STAGED_DIR=" + BashQuote(stagedDir));
            sb.AppendLine("EXE_PATH=" + BashQuote(exePath));
            sb.AppendLine("CONFIG_PATH=" + BashQuote(_configPath));
            sb.AppendLine("STATE_PATH=" + BashQuote(_statePath));
            sb.AppendLine("LOG_PATH=\"$(dirname \"$STAGED_DIR\")/update.log\"");
            sb.AppendLine("ARGS=(" + args + ")");
            sb.AppendLine("log() { printf '[%s] %s\\n' \"$(date +%H:%M:%S)\" \"$*\" >> \"$LOG_PATH\"; }");
            sb.AppendLine("while kill -0 " + Process.GetCurrentProcess().Id + " 2>/dev/null; do sleep 1; done");
            sb.AppendLine("sleep 2");
            sb.AppendLine("BACKUP=\"$(mktemp -d)\"");
            sb.AppendLine("if [ -f \"$CONFIG_PATH\" ]; then cp -a \"$CONFIG_PATH\" \"$BACKUP/KSPCoop.cfg\"; fi");
            sb.AppendLine("if [ -f \"$STATE_PATH\" ]; then cp -a \"$STATE_PATH\" \"$BACKUP/state.dat\"; fi");
            sb.AppendLine("if cp -a \"$STAGED_DIR/.\" \"$SERVER_DIR/\"; then");
            sb.AppendLine("  if [ -f \"$BACKUP/KSPCoop.cfg\" ]; then cp -a \"$BACKUP/KSPCoop.cfg\" \"$CONFIG_PATH\"; fi");
            sb.AppendLine("  if [ -f \"$BACKUP/state.dat\" ]; then cp -a \"$BACKUP/state.dat\" \"$STATE_PATH\"; fi");
            sb.AppendLine("  chmod +x \"$EXE_PATH\"");
            sb.AppendLine("  log 'Update applied successfully.'");
            sb.AppendLine("else");
            sb.AppendLine("  log 'UPDATE ERROR: copy failed.'");
            sb.AppendLine("fi");
            sb.AppendLine("rm -rf \"$BACKUP\"");
            sb.AppendLine("cd \"$SERVER_DIR\"");
            sb.AppendLine("nohup \"$EXE_PATH\" \"${ARGS[@]}\" >> \"$SERVER_DIR/server.log\" 2>&1 &");
            return sb.ToString();
        }

        private string BuildWindowsArguments()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < _args.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append('"').Append((_args[i] ?? string.Empty).Replace("\"", "\\\"")).Append('"');
            }
            return sb.ToString();
        }

        private string BuildBashArguments()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < _args.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(BashQuote(_args[i]));
            }
            return sb.ToString();
        }

        private static string EscapePowerShell(string value)
        {
            return (value ?? string.Empty).Replace("'", "''");
        }

        private static string BashQuote(string value)
        {
            return "'" + (value ?? string.Empty).Replace("'", "'\\''") + "'";
        }

        private static void StartApplyScript(string scriptPath, string updateDir)
        {
            ProcessStartInfo psi;
            if (IsWindows)
            {
                psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + scriptPath + "\"",
                    WorkingDirectory = updateDir,
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Minimized
                };
            }
            else
            {
                psi = new ProcessStartInfo
                {
                    FileName = "/bin/bash",
                    Arguments = "\"" + scriptPath + "\"",
                    WorkingDirectory = updateDir,
                    UseShellExecute = false
                };
            }
            Process.Start(psi);
        }
    }
}













