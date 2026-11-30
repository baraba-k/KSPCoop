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
    /// РђРІС‚РѕРѕР±РЅРѕРІР»РµРЅРёРµ KSPCoop С‡РµСЂРµР· GitHub Releases API.
    /// РџСЂРѕРІРµСЂСЏРµС‚ РЅРѕРІС‹Р№ СЂРµР»РёР· РІ С„РѕРЅРµ Рё РїСЂРё СЃРѕРіР»Р°СЃРёРё РёРіСЂРѕРєР° СЃРєР°С‡РёРІР°РµС‚ KSPCoop_Release.zip,
    /// Р·Р°РїСѓСЃРєР°РµС‚ РІРЅРµС€РЅРёР№ .bat-СЃРєСЂРёРїС‚, Р·Р°РєСЂС‹РІР°РµС‚ KSP РґР»СЏ СЃРЅСЏС‚РёСЏ Р±Р»РѕРєРёСЂРѕРІРєРё DLL Рё РїРµСЂРµР·Р°РїСѓСЃРєР°РµС‚ РёРіСЂСѓ.
    /// </summary>
    public class CoopUpdater
    {
        public const string CurrentVersion = "1.8.1";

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
                    string apiUrl = $"https://api.github.com/repos/{repo}/releases?per_page=30";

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

                    if (UpdateVersionHelper.ParseGitHubLatestReleaseJson(json, UpdateVersionHelper.ClientAssetName, out string tagName, out string assetUrl))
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
            string zipPath = Path.Combine(updateDir, UpdateVersionHelper.ClientAssetName);
            string extractDir = Path.Combine(updateDir, "extracted");
            string assemblyDir = Path.GetDirectoryName(typeof(CoopUpdater).Assembly.Location);
            string pluginsDir = !string.IsNullOrEmpty(assemblyDir)
                ? assemblyDir
                : Path.Combine(kspRoot, "GameData", "KSPCoop", "Plugins");
            string ps1Path = Path.Combine(updateDir, "apply_update.ps1");
            int currentPid = Process.GetCurrentProcess().Id;
            string kspExe = Path.Combine(kspRoot, "KSP_x64.exe");
            try
            {
                string mainMod = Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrEmpty(mainMod) && File.Exists(mainMod))
                    kspExe = mainMod;
            }
            catch { }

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

                    WriteApplyPowerShellScript(ps1Path, currentPid, zipPath, extractDir, pluginsDir, kspExe, restartKsp);

                    StatusText = CoopL10n.Tr("UPDATER_APPLYING");
                    var psi = new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{ps1Path}\"",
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

        private static string EscapePsSingleQuote(string value)
        {
            return (value ?? string.Empty).Replace("'", "''");
        }

        private static void WriteApplyPowerShellScript(
            string ps1Path,
            int pid,
            string zipPath,
            string extractDir,
            string pluginsDir,
            string kspExe,
            bool restartKsp)
        {
            string logPath = Path.Combine(Path.GetDirectoryName(ps1Path) ?? string.Empty, "update.log");
            var sb = new StringBuilder();
            sb.AppendLine("$ErrorActionPreference = 'Stop'");
            sb.AppendLine($"$logFile = '{EscapePsSingleQuote(logPath)}'");
            sb.AppendLine($"$kspPid = {pid}");
            sb.AppendLine($"$zipPath = '{EscapePsSingleQuote(zipPath)}'");
            sb.AppendLine($"$extractDir = '{EscapePsSingleQuote(extractDir)}'");
            sb.AppendLine($"$pluginsDir = '{EscapePsSingleQuote(pluginsDir)}'");
            sb.AppendLine($"$kspExe = '{EscapePsSingleQuote(kspExe)}'");
            sb.AppendLine("function Log($msg) { Add-Content -Path $logFile -Value (\"[\" + (Get-Date -Format 'HH:mm:ss') + \"] \" + $msg) -Encoding UTF8 }");
            sb.AppendLine("if (Test-Path $logFile) { Remove-Item $logFile -Force -ErrorAction SilentlyContinue }");
            sb.AppendLine("try {");
            sb.AppendLine("    Log 'Waiting for KSP process to exit...'");
            sb.AppendLine("    Wait-Process -Id $kspPid -Timeout 30 -ErrorAction SilentlyContinue");
            sb.AppendLine("    Start-Sleep -Seconds 2");
            sb.AppendLine("    if (Test-Path $extractDir) { Remove-Item $extractDir -Recurse -Force }");
            sb.AppendLine("    Add-Type -AssemblyName System.IO.Compression.FileSystem");
            sb.AppendLine("    [System.IO.Compression.ZipFile]::ExtractToDirectory($zipPath, $extractDir)");
            sb.AppendLine("    $srcPlugins = Join-Path $extractDir 'GameData\\KSPCoop\\Plugins'");
            sb.AppendLine("    if (-not (Test-Path $srcPlugins)) { throw \"Plugins folder not found in archive: $srcPlugins\" }");
            sb.AppendLine("    if (-not (Test-Path $pluginsDir)) { New-Item -ItemType Directory -Force -Path $pluginsDir | Out-Null }");
            sb.AppendLine("    $copied = $false");
            sb.AppendLine("    for ($attempt = 1; $attempt -le 15; $attempt++) {");
            sb.AppendLine("        try {");
            sb.AppendLine("            Copy-Item -Path (Join-Path $srcPlugins '*') -Destination $pluginsDir -Recurse -Force");
            sb.AppendLine("            $copied = $true");
            sb.AppendLine("            break");
            sb.AppendLine("        } catch {");
            sb.AppendLine("            Log \"Copy attempt $attempt failed: $($_.Exception.Message)\"");
            sb.AppendLine("            Start-Sleep -Seconds 1");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine("    if (-not $copied) { throw 'Failed to copy updated DLLs after 15 attempts.' }");
            sb.AppendLine("    Log 'Update applied successfully!'");
            sb.AppendLine("} catch {");
            sb.AppendLine("    Log \"UPDATE ERROR: $($_.Exception.Message)\"");
            sb.AppendLine("} finally {");
            sb.AppendLine("    if (Test-Path $extractDir) { Remove-Item $extractDir -Recurse -Force -ErrorAction SilentlyContinue }");
            sb.AppendLine("    if (Test-Path $zipPath) { Remove-Item $zipPath -Force -ErrorAction SilentlyContinue }");
            if (restartKsp)
            {
                sb.AppendLine("    if (Test-Path $kspExe) { Start-Process -FilePath $kspExe -WorkingDirectory (Split-Path $kspExe) }");
            }
            sb.AppendLine("    Remove-Item -Path $MyInvocation.MyCommand.Path -Force -ErrorAction SilentlyContinue");
            sb.AppendLine("}");

            // UTF-8 with BOM so Windows PowerShell 5.1 handles Cyrillic/Unicode paths accurately
            File.WriteAllText(ps1Path, sb.ToString(), new UTF8Encoding(true));
        }
    }
}













