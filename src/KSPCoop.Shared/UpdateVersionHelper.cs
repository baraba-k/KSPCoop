using System;
using System.Text.RegularExpressions;

namespace KSPCoop.Shared
{
    /// <summary>
    /// Утилиты для проверки версии и разбора ответа GitHub Releases API без внешних JSON-библиотек.
    /// </summary>
    public static class UpdateVersionHelper
    {
        public const string DefaultGitHubRepo = "baraba-k/KSPCoop";
        public const string ReleaseAssetName = "KSPCoop_Release.zip";
        public const string ClientAssetName = "KSPCoop_Client.zip";
        public const string ServerWindowsAssetName = "KSPCoop_Server_Windows.zip";
        public const string ServerLinuxAssetName = "KSPCoop_Server_Linux.zip";

        private static readonly Regex TagNameRegex = new Regex(
            "\"tag_name\"\\s*:\\s*\"([^\"]+)\"",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex AssetUrlRegex = new Regex(
            "\"browser_download_url\"\\s*:\\s*\"([^\"]*KSPCoop_Release\\.zip)\"",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// Безопасно парсит тег версии вида "v1.0.1", "1.2.3" или "v1.0.1-beta".
        /// </summary>
        public static bool TryParseVersion(string tag, out Version version)
        {
            version = null;
            if (string.IsNullOrWhiteSpace(tag))
            {
                return false;
            }

            string clean = tag.Trim();
            if (clean.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                clean = clean.Substring(1);
            }

            int dashIdx = clean.IndexOf('-');
            if (dashIdx >= 0)
            {
                clean = clean.Substring(0, dashIdx);
            }

            int plusIdx = clean.IndexOf('+');
            if (plusIdx >= 0)
            {
                clean = clean.Substring(0, plusIdx);
            }

            clean = clean.Trim();
            if (string.IsNullOrEmpty(clean))
            {
                return false;
            }

            // System.Version требует минимум Major.Minor
            if (!clean.Contains("."))
            {
                clean += ".0";
            }

            return Version.TryParse(clean, out version);
        }

        /// <summary>
        /// Возвращает true, если remoteTag строго новее currentVersion.
        /// </summary>
        public static bool IsNewerVersion(string remoteTag, string currentVersion)
        {
            if (!TryParseVersion(remoteTag, out Version remote))
            {
                return false;
            }

            if (!TryParseVersion(currentVersion, out Version current))
            {
                return false;
            }

            // Нормализуем Build/Revision (-1 -> 0), чтобы 1.0 и 1.0.0 считались равными
            Version normRemote = new Version(
                remote.Major,
                remote.Minor,
                remote.Build < 0 ? 0 : remote.Build,
                remote.Revision < 0 ? 0 : remote.Revision);
            Version normCurrent = new Version(
                current.Major,
                current.Minor,
                current.Build < 0 ? 0 : current.Build,
                current.Revision < 0 ? 0 : current.Revision);

            return normRemote > normCurrent;
        }

        /// <summary>
        /// Извлекает tag_name и browser_download_url для KSPCoop_Release.zip из JSON-ответа GitHub Releases API.
        /// </summary>
        public static bool ParseGitHubLatestReleaseJson(string json, out string tagName, out string zipDownloadUrl)
        {
            return ParseGitHubLatestReleaseJson(json, ReleaseAssetName, out tagName, out zipDownloadUrl);
        }

        public static bool ParseGitHubLatestReleaseJson(string json, string assetName, out string tagName, out string zipDownloadUrl)
        {
            tagName = string.Empty;
            zipDownloadUrl = string.Empty;

            if (string.IsNullOrEmpty(json) || string.IsNullOrEmpty(assetName))
            {
                return false;
            }

            if (json.TrimStart().StartsWith("[", StringComparison.Ordinal))
            {
                int pos = 0;
                while (pos < json.Length)
                {
                    int start = json.IndexOf('{', pos);
                    if (start < 0) break;
                    int end = FindMatchingBrace(json, start);
                    if (end < 0) break;

                    string releaseJson = json.Substring(start, end - start + 1);
                    if (ParseSingleReleaseJson(releaseJson, assetName, out tagName, out zipDownloadUrl))
                    {
                        return true;
                    }

                    pos = end + 1;
                }

                tagName = string.Empty;
                zipDownloadUrl = string.Empty;
                return false;
            }

            return ParseSingleReleaseJson(json, assetName, out tagName, out zipDownloadUrl);
        }

        private static bool ParseSingleReleaseJson(string json, string assetName, out string tagName, out string zipDownloadUrl)
        {
            tagName = string.Empty;
            zipDownloadUrl = string.Empty;

            if (string.IsNullOrEmpty(json) || string.IsNullOrEmpty(assetName))
            {
                return false;
            }

            Match tagMatch = TagNameRegex.Match(json);
            if (!tagMatch.Success)
            {
                return false;
            }

            tagName = tagMatch.Groups[1].Value.Trim();

            string pattern = "\"browser_download_url\"\\s*:\\s*\"([^\"]*" + Regex.Escape(assetName) + ")\"";
            Match urlMatch = Regex.Match(json, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (urlMatch.Success)
            {
                zipDownloadUrl = urlMatch.Groups[1].Value.Trim();
            }

            return !string.IsNullOrEmpty(tagName) && !string.IsNullOrEmpty(zipDownloadUrl);
        }

        private static int FindMatchingBrace(string json, int start)
        {
            int depth = 0;
            bool inString = false;
            bool escape = false;

            for (int i = start; i < json.Length; i++)
            {
                char c = json[i];
                if (inString)
                {
                    if (escape)
                    {
                        escape = false;
                        continue;
                    }
                    if (c == '\\')
                    {
                        escape = true;
                        continue;
                    }
                    if (c == '"')
                    {
                        inString = false;
                    }
                    continue;
                }

                if (c == '"')
                {
                    inString = true;
                }
                else if (c == '{')
                {
                    depth++;
                }
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0) return i;
                }
            }

            return -1;
        }
    }
}
