using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace TreeGaugeCore
{
    public class UpdateReleaseAsset
    {
        public string Name { get; set; }
        public string DownloadUrl { get; set; }
        public long SizeBytes { get; set; }
    }

    public class UpdateCheckResult
    {
        public bool Success { get; set; }
        public bool UpdateAvailable { get; set; }
        public bool NoReleasePublished { get; set; }
        public bool BlockedByPolicy { get; set; }
        public string CurrentVersion { get; set; }
        public string LatestVersion { get; set; }
        public string ReleaseName { get; set; }
        public string ReleaseNotes { get; set; }
        public string ReleaseUrl { get; set; }
        public string PublishedAt { get; set; }
        public string ErrorMessage { get; set; }
        public List<UpdateReleaseAsset> Assets { get; set; }

        public UpdateCheckResult()
        {
            CurrentVersion = UpdateCheckerEngine.CurrentVersion;
            ReleaseUrl = UpdateCheckerEngine.ReleasesPageUrl;
            Assets = new List<UpdateReleaseAsset>();
        }
    }

    public class UpdateDownloadResult
    {
        public bool Succeeded { get; set; }
        public string DownloadedFilePath { get; set; }
        public string Sha256FilePath { get; set; }
        public string VerifiedSha256 { get; set; }
        public string ErrorMessage { get; set; }
    }

    // =========================================================================
    // TreeGauge 1.0.0 — MOTEUR DE VÉRIFICATION DE MISE À JOUR GITHUB RELEASES
    // (100% C# 5, zéro dépendance NuGet, TLS 1.2/1.3, whitelist HTTPS stricte,
    //  respect GPO DisableUpdateCheck / OtHardenedMode, SHA-256 obligatoire)
    // =========================================================================
    public static class UpdateCheckerEngine
    {
        public const string CurrentVersion = "1.0.0";
        public const string LatestReleaseApiUrl = "https://api.github.com/repos/adon-lab/Treegauge/releases/latest";
        public const string ReleasesPageUrl = "https://github.com/adon-lab/Treegauge/releases";
        private const string UpdateUserAgent = "NONISV|TreeGauge|TreeGauge/1.0";

        public static Version NormalizeVersion(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var m = Regex.Match(raw.Trim(), @"(\d+)\.(\d+)(?:\.(\d+))?(?:\.(\d+))?");
            if (!m.Success) return null;
            int maj, min, build = 0, rev = 0;
            if (!int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out maj)) return null;
            if (!int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out min)) return null;
            if (m.Groups[3].Success) int.TryParse(m.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out build);
            if (m.Groups[4].Success) int.TryParse(m.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out rev);
            return new Version(maj, min, build, rev);
        }

        public static bool IsNewerVersion(string currentVersion, string remoteTag)
        {
            var cur = NormalizeVersion(currentVersion);
            var rem = NormalizeVersion(remoteTag);
            if (cur == null || rem == null) return false;
            return rem.CompareTo(cur) > 0;
        }

        public static bool IsAllowedReleaseUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)) return false;
            if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;
            string host = (uri.Host ?? "").ToLowerInvariant();
            string path = uri.AbsolutePath ?? "";
            if (host == "github.com")
                return path.StartsWith("/adon-lab/Treegauge", StringComparison.OrdinalIgnoreCase);
            if (host == "api.github.com")
                return path.StartsWith("/repos/adon-lab/Treegauge", StringComparison.OrdinalIgnoreCase);
            if (host == "objects.githubusercontent.com" || host == "release-assets.githubusercontent.com")
                return true;
            return false;
        }

        private static string UnescapeJsonString(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char ch = raw[i];
                if (ch == '\\' && i + 1 < raw.Length)
                {
                    char nx = raw[++i];
                    if (nx == '"') sb.Append('"');
                    else if (nx == '\\') sb.Append('\\');
                    else if (nx == '/') sb.Append('/');
                    else if (nx == 'n') sb.Append('\n');
                    else if (nx == 'r') sb.Append('\r');
                    else if (nx == 't') sb.Append('\t');
                    else if (nx == 'u' && i + 4 < raw.Length)
                    {
                        string hex = raw.Substring(i + 1, 4);
                        int code;
                        if (int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                        {
                            sb.Append((char)code);
                            i += 4;
                        }
                    }
                    else sb.Append(nx);
                }
                else sb.Append(ch);
            }
            return sb.ToString();
        }

        private static string ExtractJsonStringField(string json, string key)
        {
            if (string.IsNullOrEmpty(json) || string.IsNullOrEmpty(key)) return "";
            var m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            return m.Success ? UnescapeJsonString(m.Groups[1].Value) : "";
        }

        private static bool ExtractJsonBoolField(string json, string key)
        {
            if (string.IsNullOrEmpty(json) || string.IsNullOrEmpty(key)) return false;
            var m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
            return m.Success && string.Equals(m.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
        }

        public static UpdateCheckResult ParseGitHubReleaseJson(string json, string currentVersion)
        {
            var res = new UpdateCheckResult
            {
                CurrentVersion = string.IsNullOrWhiteSpace(currentVersion) ? CurrentVersion : currentVersion.Trim()
            };
            if (string.IsNullOrWhiteSpace(json))
            {
                res.Success = false;
                res.ErrorMessage = "Réponse GitHub vide.";
                return res;
            }

            bool isDraft = ExtractJsonBoolField(json, "draft");
            bool isPre = ExtractJsonBoolField(json, "prerelease");
            string tag = ExtractJsonStringField(json, "tag_name");
            string name = ExtractJsonStringField(json, "name");
            string htmlUrl = ExtractJsonStringField(json, "html_url");
            string body = ExtractJsonStringField(json, "body");
            string pubAt = ExtractJsonStringField(json, "published_at");

            if (string.IsNullOrWhiteSpace(tag))
            {
                res.Success = false;
                res.ErrorMessage = "Format de réponse GitHub Releases non reconnu.";
                return res;
            }

            res.Success = true;
            res.LatestVersion = tag.Trim().TrimStart('v', 'V');
            res.ReleaseName = string.IsNullOrWhiteSpace(name) ? ("TreeGauge " + res.LatestVersion) : name.Trim();
            res.ReleaseNotes = body ?? "";
            res.PublishedAt = pubAt ?? "";
            res.ReleaseUrl = IsAllowedReleaseUrl(htmlUrl) ? htmlUrl : ReleasesPageUrl;

            // Parse assets[] (nom, taille, browser_download_url)
            int assetsIdx = json.IndexOf("\"assets\"", StringComparison.Ordinal);
            if (assetsIdx >= 0)
            {
                string tail = json.Substring(assetsIdx);
                var assetMatches = Regex.Matches(tail, "\\{[^{}]*\"browser_download_url\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"[^{}]*\\}");
                for (int i = 0; i < assetMatches.Count; i++)
                {
                    string obj = assetMatches[i].Value;
                    string aName = ExtractJsonStringField(obj, "name");
                    string aUrl = ExtractJsonStringField(obj, "browser_download_url");
                    long aSize = 0L;
                    var sm = Regex.Match(obj, "\"size\"\\s*:\\s*(\\d+)");
                    if (sm.Success) long.TryParse(sm.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out aSize);
                    if (!string.IsNullOrWhiteSpace(aName) && IsAllowedReleaseUrl(aUrl))
                    {
                        res.Assets.Add(new UpdateReleaseAsset
                        {
                            Name = aName,
                            DownloadUrl = aUrl,
                            SizeBytes = aSize
                        });
                    }
                }
            }

            res.UpdateAvailable = (!isDraft && !isPre && IsNewerVersion(res.CurrentVersion, tag));
            return res;
        }

        private static void EnsureStrongTls()
        {
            try
            {
                // TLS 1.2 (3072) + TLS 1.3 (12288)
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12 | (SecurityProtocolType)12288;
            }
            catch
            {
                try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
            }
        }

        private static bool IsUpdateDisabledByGpo()
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\TreeGauge", false))
                {
                    if (key == null) return false;
                    object ot = key.GetValue("OtHardenedMode");
                    if (ot != null && Convert.ToString(ot) == "1") return true;
                    object du = key.GetValue("DisableUpdateCheck");
                    if (du != null && Convert.ToString(du) == "1") return true;
                }
            }
            catch { }
            return false;
        }

        private static bool ConstantTimeEqualsHex(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b) || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++)
                diff |= (char.ToLowerInvariant(a[i]) ^ char.ToLowerInvariant(b[i]));
            return diff == 0;
        }

        public static Task<UpdateCheckResult> CheckForUpdateAsync(string currentVersion, CancellationToken ct)
        {
            string curVer = string.IsNullOrWhiteSpace(currentVersion) ? CurrentVersion : currentVersion.Trim();
            return Task.Run(delegate
            {
                if (IsUpdateDisabledByGpo())
                {
                    return new UpdateCheckResult
                    {
                        Success = false,
                        BlockedByPolicy = true,
                        CurrentVersion = curVer,
                        ErrorMessage = "Vérification des mises à jour désactivée par stratégie d'entreprise (GPO)."
                    };
                }

                if (ct.IsCancellationRequested)
                    return new UpdateCheckResult { Success = false, CurrentVersion = curVer, ErrorMessage = "Annulé." };

                EnsureStrongTls();
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(LatestReleaseApiUrl);
                    req.Method = "GET";
                    req.UserAgent = UpdateUserAgent;
                    req.Accept = "application/vnd.github+json";
                    req.Timeout = 8000;
                    req.ReadWriteTimeout = 8000;
                    req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;

                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var stream = resp.GetResponseStream())
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        string json = reader.ReadToEnd();
                        return ParseGitHubReleaseJson(json, curVer);
                    }
                }
                catch (WebException wex)
                {
                    var httpResp = wex.Response as HttpWebResponse;
                    if (httpResp != null && httpResp.StatusCode == HttpStatusCode.NotFound)
                    {
                        return new UpdateCheckResult
                        {
                            Success = true,
                            UpdateAvailable = false,
                            NoReleasePublished = true,
                            CurrentVersion = curVer,
                            LatestVersion = curVer,
                            ReleaseUrl = ReleasesPageUrl
                        };
                    }
                    string msg = (httpResp != null)
                        ? ("HTTP " + (int)httpResp.StatusCode + " " + httpResp.StatusDescription)
                        : wex.Message;
                    return new UpdateCheckResult
                    {
                        Success = false,
                        CurrentVersion = curVer,
                        ErrorMessage = msg
                    };
                }
                catch (Exception ex)
                {
                    return new UpdateCheckResult
                    {
                        Success = false,
                        CurrentVersion = curVer,
                        ErrorMessage = ex.Message
                    };
                }
            });
        }

        public static UpdateReleaseAsset FindMatchingBinaryAsset(UpdateCheckResult check, bool isNet8Runtime, out UpdateReleaseAsset sha256Asset)
        {
            sha256Asset = null;
            if (check == null || check.Assets == null || check.Assets.Count == 0) return null;

            UpdateReleaseAsset best = null;
            for (int i = 0; i < check.Assets.Count; i++)
            {
                var a = check.Assets[i];
                if (a == null || string.IsNullOrWhiteSpace(a.Name)) continue;
                string n = a.Name.ToLowerInvariant();
                if (!n.EndsWith(".exe")) continue;
                bool looksNet8 = (n.IndexOf("net8", StringComparison.Ordinal) >= 0 || a.SizeBytes > 25L * 1024L * 1024L);
                if (looksNet8 == isNet8Runtime)
                {
                    best = a;
                    break;
                }
                if (best == null) best = a;
            }

            if (best != null)
            {
                string wantSha = (best.Name + ".sha256").ToLowerInvariant();
                for (int i = 0; i < check.Assets.Count; i++)
                {
                    var a = check.Assets[i];
                    if (a != null && a.Name != null && string.Equals(a.Name.ToLowerInvariant(), wantSha, StringComparison.Ordinal))
                    {
                        sha256Asset = a;
                        break;
                    }
                }
            }
            return best;
        }

        public static Task<UpdateDownloadResult> DownloadAndVerifyUpdateAsync(
            UpdateReleaseAsset binAsset,
            UpdateReleaseAsset shaAsset,
            string targetFolder,
            Action<int> onPercent,
            CancellationToken ct)
        {
            return Task.Run(delegate
            {
                var res = new UpdateDownloadResult();
                if (IsUpdateDisabledByGpo())
                {
                    res.ErrorMessage = "Téléchargement désactivé par stratégie d'entreprise (GPO).";
                    return res;
                }
                if (binAsset == null || !IsAllowedReleaseUrl(binAsset.DownloadUrl))
                {
                    res.ErrorMessage = "URL de téléchargement non autorisée (hors dépôt officiel GitHub).";
                    return res;
                }
                if (shaAsset == null || !IsAllowedReleaseUrl(shaAsset.DownloadUrl))
                {
                    res.ErrorMessage = "Empreinte officielle .sha256 absente de la release : téléchargement automatique refusé par sécurité. Utilisez la page GitHub Releases.";
                    return res;
                }

                EnsureStrongTls();
                string binPath = "";
                string shaPath = "";
                try
                {
                    if (!Directory.Exists(targetFolder)) Directory.CreateDirectory(targetFolder);
                    string safeBinName = Path.GetFileName(binAsset.Name);
                    string safeShaName = Path.GetFileName(shaAsset.Name);
                    binPath = Path.Combine(targetFolder, safeBinName);
                    shaPath = Path.Combine(targetFolder, safeShaName);

                    // 1. Télécharge d'abord le fichier .sha256 officiel
                    string expectedHex = "";
                    var shaReq = (HttpWebRequest)WebRequest.Create(shaAsset.DownloadUrl);
                    shaReq.Method = "GET";
                    shaReq.UserAgent = UpdateUserAgent;
                    shaReq.Timeout = 15000;
                    using (var shaResp = (HttpWebResponse)shaReq.GetResponse())
                    using (var sr = new StreamReader(shaResp.GetResponseStream(), Encoding.UTF8))
                    {
                        string shaText = sr.ReadToEnd();
                        File.WriteAllText(shaPath, shaText, new UTF8Encoding(false));
                        var hm = Regex.Match(shaText ?? "", @"\b([0-9a-fA-F]{64})\b");
                        if (hm.Success) expectedHex = hm.Groups[1].Value.ToLowerInvariant();
                    }

                    if (string.IsNullOrEmpty(expectedHex))
                    {
                        res.ErrorMessage = "Fichier .sha256 invalide dans la release.";
                        return res;
                    }

                    // 2. Télécharge le binaire en calculant son SHA-256 à la volée
                    var req = (HttpWebRequest)WebRequest.Create(binAsset.DownloadUrl);
                    req.Method = "GET";
                    req.UserAgent = UpdateUserAgent;
                    req.Timeout = 30000;
                    req.ReadWriteTimeout = 30000;

                    string actualHex;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var src = resp.GetResponseStream())
                    using (var dst = new FileStream(binPath, FileMode.Create, FileAccess.Write, FileShare.None, 131072))
                    using (var sha = SHA256.Create())
                    {
                        long totalLen = resp.ContentLength > 0 ? resp.ContentLength : binAsset.SizeBytes;
                        long readTotal = 0;
                        byte[] buf = new byte[131072];
                        int n;
                        int lastPct = -1;
                        while ((n = src.Read(buf, 0, buf.Length)) > 0)
                        {
                            if (ct.IsCancellationRequested)
                                throw new OperationCanceledException();
                            dst.Write(buf, 0, n);
                            sha.TransformBlock(buf, 0, n, null, 0);
                            readTotal += n;
                            if (totalLen > 0 && onPercent != null)
                            {
                                int pct = (int)Math.Min(100, (readTotal * 100L) / totalLen);
                                if (pct != lastPct) { lastPct = pct; onPercent(pct); }
                            }
                        }
                        sha.TransformFinalBlock(new byte[0], 0, 0);
                        actualHex = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                    }

                    // 3. Vérification cryptographique en temps constant
                    if (!ConstantTimeEqualsHex(actualHex, expectedHex))
                    {
                        try { if (File.Exists(binPath)) File.Delete(binPath); } catch { }
                        res.ErrorMessage = "Échec de vérification SHA-256 : le fichier téléchargé a été supprimé par sécurité.";
                        return res;
                    }

                    res.Succeeded = true;
                    res.DownloadedFilePath = binPath;
                    res.Sha256FilePath = shaPath;
                    res.VerifiedSha256 = actualHex.ToUpperInvariant();
                    return res;
                }
                catch (OperationCanceledException)
                {
                    try { if (!string.IsNullOrEmpty(binPath) && File.Exists(binPath)) File.Delete(binPath); } catch { }
                    res.ErrorMessage = "Téléchargement annulé.";
                    return res;
                }
                catch (Exception ex)
                {
                    try { if (!string.IsNullOrEmpty(binPath) && File.Exists(binPath)) File.Delete(binPath); } catch { }
                    res.ErrorMessage = ex.Message;
                    return res;
                }
            });
        }
    }
}
