using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using KSPCoop.Shared;
using UnityEngine;

namespace KSPCoop.Client
{
    /// <summary>
    /// Автообновление KSPCoop через GitHub Releases API.
    /// Проверяет новый релиз в фоне и при согласии игрока скачивает KSPCoop_Release.zip,
    /// запускает внешний .bat-скрипт, закрывает KSP для снятия блокировки DLL и перезапускает игру.
    /// </summary>
    public class CoopUpdater
    {
        public const string CurrentVersion = "1.0.5";

        public string RepoSlug { get; set; } = UpdateVersionHelper.DefaultGitHubRepo;

        public bool IsChecking { get; private set; }
        public bool IsDownloading { get; private set; }
        public bool UpdateAvailable { get; private set; }
        public string LatestVersion { get; private set; } = string.Empty;
        public string DownloadUrl { get; private set; } = string.Empty;
        public int DownloadProgress { get; private set; }
        public string StatusText { get; private set; } = string.Empty;
        public bool PendingQuit { get; private set; }

        private int _checkInFlight;
        private int _downloadInFlight;

        public void CheckForUpdatesAsync(bool manual = false)
        {
            if (Interlocked.CompareExchange(ref _checkInFlight, 1, 0) != 0)
            {
                return;
            }

            IsChecking = true;
            if (manual)
            {
                StatusText = CoopL10n.Tr("UPDATER_CHECKING");
            }

            string repo = string.IsNullOrWhiteSpace(RepoSlug)
                ? UpdateVersionHelper.DefaultGitHubRepo
                : RepoSlug.Trim();

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    string apiUrl = $"https://api.github.com/repos/{repo}/releases/latest";

                    var req = (HttpWebRequest)WebRequest.Create(apiUrl);
                    req.Method = "GET";
                    req.UserAgent = "KSPCoop-Updater/1.0";
                    req.Accept = "application/vnd.github+json";
                    req.Timeout = 7000;
                    req.ReadWriteTimeout = 7000;

                    string json;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var stream = resp.GetResponseStream())
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        json = reader.ReadToEnd();
                    }

                    if (UpdateVersionHelper.ParseGitHubLatestReleaseJson(json, out string tagName, out string assetUrl))
                    {
                        LatestVersion = tagName;
                        DownloadUrl = assetUrl;
                        if (UpdateVersionHelper.IsNewerVersion(tagName, CurrentVersion))
                        {
                            UpdateAvailable = true;
                            StatusText = CoopL10n.Tr("UPDATER_AVAILABLE", tagName, CurrentVersion);
                            UnityEngine.Debug.Log($"[KSPCoop] Update available: {tagName} -> {assetUrl}");
                        }
                        else
                        {
                            UpdateAvailable = false;
                            StatusText = manual ? CoopL10n.Tr("UPDATER_LATEST", CurrentVersion) : string.Empty;
                        }
                    }
                    else
                    {
                        UpdateAvailable = false;
                        StatusText = manual ? CoopL10n.Tr("UPDATER_NOT_FOUND") : string.Empty;
                    }
                }
                catch (WebException wex)
                {
                    UpdateAvailable = false;
                    if (manual)
                    {
                        var httpResp = wex.Response as HttpWebResponse;
                        StatusText = httpResp != null && httpResp.StatusCode == HttpStatusCode.NotFound
                            ? CoopL10n.Tr("UPDATER_NO_RELEASES")
                            : CoopL10n.Tr("UPDATER_CHECK_ERROR", wex.Message);
                    }
                    UnityEngine.Debug.Log($"[KSPCoop] Update check skipped/failed: {wex.Message}");
                }
                catch (Exception ex)
                {
                    UpdateAvailable = false;
                    if (manual)
                    {
                        StatusText = CoopL10n.Tr("UPDATER_CHECK_ERROR", ex.Message);
                    }
                    UnityEngine.Debug.LogWarning($"[KSPCoop] Update check error: {ex.Message}");
                }
                finally
                {
                    IsChecking = false;
                    Interlocked.Exchange(ref _checkInFlight, 0);
                }
            });
        }

        public void StartDownloadAndApply(bool restartKsp = true)
        {
            if (string.IsNullOrEmpty(DownloadUrl))
            {
                StatusText = CoopL10n.Tr("UPDATER_NO_URL");
                return;
            }

            if (Interlocked.CompareExchange(ref _downloadInFlight, 1, 0) != 0)
            {
                return;
            }

            IsDownloading = true;
            DownloadProgress = 0;
            StatusText = CoopL10n.Tr("UPDATER_DOWNLOADING");

            string url = DownloadUrl;
            string kspRoot = KSPUtil.ApplicationRootPath.TrimEnd('\\', '/');
            string updateDir = Path.Combine(kspRoot, "GameData", "KSPCoop", "Update");
            string zipPath = Path.Combine(updateDir, UpdateVersionHelper.ReleaseAssetName);
            string extractDir = Path.Combine(updateDir, "extracted");
            string pluginsDir = Path.Combine(kspRoot, "GameData", "KSPCoop", "Plugins");
            string batPath = Path.Combine(updateDir, "apply_update.bat");
            int currentPid = Process.GetCurrentProcess().Id;
            string kspExe = Path.Combine(kspRoot, "KSP_x64.exe");

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    Directory.CreateDirectory(updateDir);
                    if (File.Exists(zipPath))
                    {
                        File.Delete(zipPath);
                    }

                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    using (var wc = new WebClient())
                    {
                        wc.Headers.Add("User-Agent", "KSPCoop-Updater/1.0");
                        wc.DownloadProgressChanged += (s, e) =>
                        {
                            DownloadProgress = e.ProgressPercentage;
                            StatusText = CoopL10n.Tr("UPDATER_PROGRESS", DownloadProgress);
                        };

                        var doneEvent = new ManualResetEventSlim(false);
                        Exception downloadError = null;
                        wc.DownloadFileCompleted += (s, e) =>
                        {
                            downloadError = e.Error;
                            doneEvent.Set();
                        };

                        wc.DownloadFileAsync(new Uri(url), zipPath);
                        doneEvent.Wait();

                        if (downloadError != null)
                        {
                            throw downloadError;
                        }
                    }

                    if (!File.Exists(zipPath) || new FileInfo(zipPath).Length < 1024)
                    {
                        throw new InvalidDataException(CoopL10n.Tr("UPDATER_CORRUPT"));
                    }

                    WriteApplyBatchScript(batPath, currentPid, zipPath, extractDir, pluginsDir, kspExe, restartKsp);

                    StatusText = CoopL10n.Tr("UPDATER_APPLYING");
                    var psi = new ProcessStartInfo
                    {
                        FileName = batPath,
                        WorkingDirectory = updateDir,
                        UseShellExecute = true,
                        WindowStyle = ProcessWindowStyle.Minimized
                    };
                    Process.Start(psi);

                    PendingQuit = true;
                }
                catch (Exception ex)
                {
                    StatusText = CoopL10n.Tr("UPDATER_DOWNLOAD_ERROR", ex.Message);
                    UnityEngine.Debug.LogError($"[KSPCoop] Update download failed: {ex}");
                    IsDownloading = false;
                    Interlocked.Exchange(ref _downloadInFlight, 0);
                }
            });
        }

        private static void WriteApplyBatchScript(
            string batPath,
            int pid,
            string zipPath,
            string extractDir,
            string pluginsDir,
            string kspExe,
            bool restartKsp)
        {
            var sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("chcp 65001 >nul");
            sb.AppendLine("echo Waiting for KSP to exit...");
            sb.AppendLine(":waitloop");
            sb.AppendLine($"tasklist /FI \"PID eq {pid}\" 2>nul | find \"{pid}\" >nul");
            sb.AppendLine("if %errorlevel%==0 (");
            sb.AppendLine("    timeout /t 1 /nobreak >nul");
            sb.AppendLine("    goto waitloop");
            sb.AppendLine(")");
            sb.AppendLine("timeout /t 1 /nobreak >nul");
            sb.AppendLine($"if exist \"{extractDir}\" rmdir /s /q \"{extractDir}\"");
            sb.AppendLine($"powershell -NoProfile -ExecutionPolicy Bypass -Command \"Expand-Archive -Path '{zipPath}' -DestinationPath '{extractDir}' -Force\"");
            sb.AppendLine($"if exist \"{extractDir}\\GameData\\KSPCoop\\Plugins\" (");
            sb.AppendLine($"    xcopy /Y /E /I \"{extractDir}\\GameData\\KSPCoop\\Plugins\\*\" \"{pluginsDir}\\\" >nul");
            sb.AppendLine(")");
            sb.AppendLine($"if exist \"{extractDir}\" rmdir /s /q \"{extractDir}\"");
            sb.AppendLine($"if exist \"{zipPath}\" del /f /q \"{zipPath}\"");
            if (restartKsp)
            {
                sb.AppendLine($"if exist \"{kspExe}\" start \"\" \"{kspExe}\"");
            }
            sb.AppendLine("del \"%~f0\"");

            File.WriteAllText(batPath, sb.ToString(), new UTF8Encoding(false));
        }
    }
}
