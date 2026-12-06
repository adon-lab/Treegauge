using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace TreeGaugeCore
{
    // =========================================================================
    public static class SharePointHelper
    {
        private static string UnescapeSafe(string val)
        {
            if (string.IsNullOrEmpty(val)) return "";
            string s = val;
            try { s = Uri.UnescapeDataString(s); } catch { }
            if (s.IndexOf("%2F", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("%20", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                try { s = Uri.UnescapeDataString(s); } catch { }
            }
            return s;
        }

        private static Dictionary<string, string> ParseQueryParams(string query)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(query)) return dict;
            string q = query.TrimStart('?');
            string[] parts = q.Split('&');
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (string.IsNullOrEmpty(part)) continue;
                int eq = part.IndexOf('=');
                if (eq > 0)
                {
                    string k = UnescapeSafe(part.Substring(0, eq));
                    string v = UnescapeSafe(part.Substring(eq + 1));
                    dict[k] = v;
                }
            }
            return dict;
        }

        [DllImport("wininet.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool InternetGetCookieExW(
            string pchURL,
            string pchCookieName,
            System.Text.StringBuilder pchCookieData,
            ref uint pcchCookieData,
            uint dwFlags,
            IntPtr lpReserved);

        public static string GetWinInetCookies(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return "";
            try
            {
                const uint INTERNET_COOKIE_HTTPONLY = 0x00002000;
                uint size = 32768;
                var sb = new System.Text.StringBuilder((int)size);
                if (!InternetGetCookieExW(url, null, sb, ref size, INTERNET_COOKIE_HTTPONLY, IntPtr.Zero))
                {
                    if (size > 0 && size < 262144)
                    {
                        sb = new System.Text.StringBuilder((int)size);
                        if (!InternetGetCookieExW(url, null, sb, ref size, INTERNET_COOKIE_HTTPONLY, IntPtr.Zero))
                        {
                            return "";
                        }
                    }
                    else
                    {
                        return "";
                    }
                }
                return sb.ToString();
            }
            catch { return ""; }
        }

        public static SharePointUrlInfo ParseSharePointBrowserUrl(string rawUrl)
        {
            var info = new SharePointUrlInfo();
            string trimmed = (rawUrl ?? "").Trim().Trim('"').Trim();
            info.OriginalUrl = trimmed;
            if (string.IsNullOrWhiteSpace(trimmed)) return info;

            // Sécurité HTTPS : HTTPS strict uniquement (interdit http:// qui exposerait le cookie SSO en clair)
            if (!trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return info;
            }

            Uri uri;
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out uri)) return info;
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return info;
            if (string.IsNullOrWhiteSpace(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo)) return info;

            info.HostName = uri.Host;
            info.Port = uri.Port;
            string origin = uri.Scheme + "://" + uri.Authority;

            var qParams = ParseQueryParams(uri.Query);
            string serverRel = "";
            string qId = "";
            string qParent = "";
            string qRootFolder = "";
            qParams.TryGetValue("id", out qId);
            qParams.TryGetValue("parent", out qParent);
            qParams.TryGetValue("RootFolder", out qRootFolder);

            if (!string.IsNullOrWhiteSpace(qId) && qId.StartsWith("/"))
            {
                if (!string.IsNullOrWhiteSpace(qParent) && qParent.StartsWith("/") &&
                    qId.Length > qParent.Length &&
                    qId.StartsWith(qParent.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase))
                {
                    string tail = qId.Substring(qParent.TrimEnd('/').Length + 1);
                    serverRel = (tail.IndexOf('/') < 0 && tail.IndexOf('.') > 0) ? qParent : qId;
                }
                else
                {
                    serverRel = qId;
                }
            }
            else if (!string.IsNullOrWhiteSpace(qRootFolder) && qRootFolder.StartsWith("/"))
            {
                serverRel = qRootFolder;
            }
            else
            {
                serverRel = UnescapeSafe(uri.AbsolutePath);
                serverRel = System.Text.RegularExpressions.Regex.Replace(serverRel, @"^/:[a-zA-Z]:/[a-zA-Z](?=/)", "");
                serverRel = System.Text.RegularExpressions.Regex.Replace(serverRel, @"(?i)/Forms/[^/]*\.aspx$", "");
                serverRel = System.Text.RegularExpressions.Regex.Replace(serverRel, @"(?i)/Forms/?$", "");
                serverRel = System.Text.RegularExpressions.Regex.Replace(serverRel, @"(?i)/(SitePages|_layouts/15)/.*$", "");
            }

            serverRel = serverRel.Replace('\\', '/');
            while (serverRel.Contains("//")) serverRel = serverRel.Replace("//", "/");
            if (string.IsNullOrWhiteSpace(serverRel)) serverRel = "/";
            if (!serverRel.StartsWith("/")) serverRel = "/" + serverRel;
            serverRel = serverRel.TrimEnd('/');
            if (string.IsNullOrEmpty(serverRel)) serverRel = "/";

            string[] segs = serverRel.Trim('/').Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            string siteRel = "";
            int libSegIndex = 0;
            if (segs.Length >= 2 &&
                (string.Equals(segs[0], "sites", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(segs[0], "teams", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(segs[0], "personal", StringComparison.OrdinalIgnoreCase)))
            {
                siteRel = "/" + segs[0] + "/" + segs[1];
                libSegIndex = 2;
            }

            info.SiteServerRelativePath = siteRel;
            info.SiteUrl = string.IsNullOrEmpty(siteRel) ? origin : (origin + siteRel);
            info.TargetFolderServerRelativePath = serverRel;
            info.LibraryUrlSegment = (segs.Length > libSegIndex) ? segs[libSegIndex] : "Shared Documents";

            if (segs.Length > libSegIndex + 1)
            {
                var subParts = new List<string>();
                for (int i = libSegIndex + 1; i < segs.Length; i++) subParts.Add(segs[i]);
                info.SubFolderRelativeToLibrary = string.Join("/", subParts.ToArray());
            }
            else
            {
                info.SubFolderRelativeToLibrary = "";
            }

            info.IsValid = true;
            return info;
        }
    }

    public class SharePointUrlInfo
    {
        public string OriginalUrl { get; set; }
        public string HostName { get; set; }
        public int Port { get; set; }
        public string SiteUrl { get; set; }
        public string SiteServerRelativePath { get; set; }
        public string TargetFolderServerRelativePath { get; set; }
        public string LibraryUrlSegment { get; set; }
        public string SubFolderRelativeToLibrary { get; set; }
        public bool IsValid { get; set; }
    }

    // =========================================================================
    // SCANNER API REST SHAREPOINT NATIVE (SANS APP ENTRA ID, COOKIE SSO)
    // =========================================================================
    public class SharePointRestScanner
    {
        private int _scannedFiles = 0;
        private int _scannedFolders = 0;
        private int _excludedFolders = 0;
        private int _skippedFolders = 0;
        private volatile string _lastSkippedReason = "";
        private volatile string _currentPath = "";
        private volatile bool _hitLimit = false;
        private int _acceptMode = 0; // 0=nometadata, 1=verbose, 2=application/json
        private bool _useLegacyFolderApi = false;
        private FolderNode _liveRoot = null;
        private ExclusionEngine _exclusionEngine = null;
        private const int MaxResponseBytes = 32 * 1024 * 1024;     // 32 Mo max par réponse JSON OData
        private const int MaxErrorResponseBytes = 64 * 1024;       // 64 Ko max pour un message d'erreur HTTP
        private SharePointUrlInfo _urlInfo = null;
        private int _expectedPort = 443;
        private string _cookieHeader = "";
        private readonly ManualResetEventSlim _pauseEvent = new ManualResetEventSlim(true);

        public static bool IsSameOriginHttpsUrl(string candidateUrl, string expectedHost, int expectedPort)
        {
            if (string.IsNullOrWhiteSpace(candidateUrl) || string.IsNullOrWhiteSpace(expectedHost)) return false;
            Uri u;
            if (!Uri.TryCreate(candidateUrl, UriKind.Absolute, out u)) return false;
            if (!string.Equals(u.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrEmpty(u.UserInfo)) return false;
            if (!string.Equals(u.Host, expectedHost, StringComparison.OrdinalIgnoreCase)) return false;
            int targetPort = (expectedPort > 0) ? expectedPort : 443;
            if (u.Port != targetPort) return false;
            return true;
        }

        private void ValidateSameOriginHttpsUrl(string candidateUrl)
        {
            if (_urlInfo == null || !IsSameOriginHttpsUrl(candidateUrl, _urlInfo.HostName, _expectedPort))
            {
                throw new System.Security.SecurityException(
                    "Requête SharePoint bloquée par sécurité : l'URL cible ne correspond pas au schéma HTTPS ou à l'hôte d'origine (" +
                    (_urlInfo != null ? _urlInfo.HostName : "inconnu") + "). Le cookie de session n'a pas été envoyé.");
            }
        }

        public static string ReadResponseBodyLimited(Stream stream, long contentLength, int maxBytes)
        {
            if (stream == null) return "";
            if (contentLength > maxBytes)
            {
                throw new InvalidOperationException("Réponse SharePoint trop volumineuse (" + contentLength + " octets > limite de " + maxBytes + " octets). Requête interrompue par sécurité.");
            }
            using (var ms = new MemoryStream())
            {
                byte[] buffer = new byte[16384];
                int total = 0;
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    total += read;
                    if (total > maxBytes)
                    {
                        throw new InvalidOperationException("Réponse SharePoint dépassant la limite de sécurité (" + (maxBytes / (1024 * 1024)) + " Mo). Requête interrompue.");
                    }
                    ms.Write(buffer, 0, read);
                }
                return System.Text.Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public int ScannedFiles { get { return _scannedFiles; } }
        public int ScannedFolders { get { return _scannedFolders; } }
        public int ExcludedFolders { get { return _excludedFolders; } }
        public int SkippedFolders { get { return _skippedFolders; } }
        public string LastSkippedReason { get { return _lastSkippedReason; } }
        public string CurrentPath { get { return _currentPath; } }
        public FolderNode LiveRoot { get { return _liveRoot; } }
        public bool IsPaused { get { return !_pauseEvent.IsSet; } }

        public void Pause() { _pauseEvent.Reset(); }
        public void Resume() { _pauseEvent.Set(); }

        public void SetExcludedFolders(IEnumerable<string> rules)
        {
            _exclusionEngine = new ExclusionEngine(rules);
        }

        private static long CalcAllocated(long rawSize)
        {
            if (rawSize <= 0) return 0;
            return ((rawSize + 4095L) / 4096L) * 4096L;
        }

        private static DateTime ParseIsoDate(object val)
        {
            if (val == null) return DateTime.MinValue;
            DateTime dt;
            if (DateTime.TryParse(val.ToString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out dt))
            {
                return dt.ToLocalTime();
            }
            return DateTime.MinValue;
        }

        private static long ParseLongObj(object val)
        {
            if (val == null) return 0L;
            long res;
            if (long.TryParse(val.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out res)) return res;
            return 0L;
        }

        private static string EscapeODataLiteral(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return Uri.EscapeDataString(s.Replace("'", "''"));
        }

        private string BuildFolderApiUrl(string serverRelPath, string navSegment, string extraQuery)
        {
            string site = _urlInfo.SiteUrl.TrimEnd('/');
            string endpoint = _useLegacyFolderApi
                ? (site + "/_api/web/GetFolderByServerRelativeUrl(@p)")
                : (site + "/_api/web/GetFolderByServerRelativePath(decodedUrl=@p)");
            if (!string.IsNullOrEmpty(navSegment))
            {
                endpoint += "/" + navSegment.TrimStart('/');
            }
            string q = "@p='" + EscapeODataLiteral(serverRelPath) + "'";
            if (!string.IsNullOrEmpty(extraQuery))
            {
                q += "&" + extraQuery.TrimStart('&', '?');
            }
            return endpoint + "?" + q;
        }

        private static string GetAcceptHeaderForMode(int mode)
        {
            if (mode == 1) return "application/json;odata=verbose";
            if (mode == 2) return "application/json";
            return "application/json;odata=nometadata";
        }

        private static string NormalizeServerRelPath(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "/";
            string s = raw.Trim();
            try
            {
                if (s.IndexOf('%') >= 0) s = Uri.UnescapeDataString(s);
            }
            catch { }
            s = s.Replace('\\', '/');
            while (s.Contains("//")) s = s.Replace("//", "/");
            s = s.Trim('/');
            return string.IsNullOrEmpty(s) ? "/" : ("/" + s);
        }

        private static void EnsureTlsConfigured()
        {
            try { System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12 | (System.Net.SecurityProtocolType)12288; }
            catch { try { System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12; } catch { } }
            if (System.Net.ServicePointManager.DefaultConnectionLimit < 24)
                System.Net.ServicePointManager.DefaultConnectionLimit = 24;
            System.Net.ServicePointManager.Expect100Continue = false;
        }

        private object[] ExtractODataItems(Dictionary<string, object> data, out string nextLink)
        {
            nextLink = null;
            if (data == null) return null;

            object valObj;
            if (data.TryGetValue("value", out valObj))
            {
                object nextObj;
                if (data.TryGetValue("odata.nextLink", out nextObj) && nextObj != null) nextLink = nextObj.ToString().Trim();
                else if (data.TryGetValue("@odata.nextLink", out nextObj) && nextObj != null) nextLink = nextObj.ToString().Trim();
                if (!string.IsNullOrEmpty(nextLink))
                {
                    if (nextLink.StartsWith("/"))
                    {
                        nextLink = BuildAbsoluteUrl(_urlInfo.SiteUrl, nextLink);
                    }
                    else if (!nextLink.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !nextLink.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                    {
                        nextLink = _urlInfo.SiteUrl.TrimEnd('/') + "/_api/" + nextLink.TrimStart('/');
                    }
                    // Sécurité HTTPS : refuse tout nextLink pointant vers un autre hôte ou vers HTTP en clair
                    ValidateSameOriginHttpsUrl(nextLink);
                }
                return valObj as object[];
            }

            object dObj;
            if (data.TryGetValue("d", out dObj))
            {
                var dDict = dObj as Dictionary<string, object>;
                if (dDict != null)
                {
                    object nextObj;
                    if (dDict.TryGetValue("__next", out nextObj) && nextObj != null) nextLink = nextObj.ToString().Trim();
                    if (!string.IsNullOrEmpty(nextLink))
                    {
                        if (nextLink.StartsWith("/"))
                        {
                            nextLink = BuildAbsoluteUrl(_urlInfo.SiteUrl, nextLink);
                        }
                        else if (!nextLink.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !nextLink.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                        {
                            nextLink = _urlInfo.SiteUrl.TrimEnd('/') + "/_api/" + nextLink.TrimStart('/');
                        }
                        // Sécurité HTTPS : refuse tout __next pointant vers un autre hôte ou vers HTTP en clair
                        ValidateSameOriginHttpsUrl(nextLink);
                    }
                    object resObj;
                    if (dDict.TryGetValue("results", out resObj))
                    {
                        return resObj as object[];
                    }
                }
            }
            return null;
        }

        private static string BuildAbsoluteUrl(string siteUrl, string serverRelPath)
        {
            try
            {
                var u = new Uri(siteUrl);
                string origin = u.Scheme + "://" + u.Authority;
                if (string.IsNullOrEmpty(serverRelPath)) return siteUrl;
                return origin + (serverRelPath.StartsWith("/") ? serverRelPath : ("/" + serverRelPath));
            }
            catch { return serverRelPath ?? siteUrl; }
        }

        private Dictionary<string, object> GetJson(string url, CancellationToken token)
        {
            return GetJson(url, token, 30000);
        }

        private Dictionary<string, object> GetJson(string url, CancellationToken token, int timeoutMs)
        {
            // Sécurité HTTPS : validation HTTPS + même hôte/port AVANT toute création de requête ou envoi du cookie SSO
            ValidateSameOriginHttpsUrl(url);
            EnsureTlsConfigured();

            int retries = 0;
            int localAcceptMode = _acceptMode;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (!_pauseEvent.IsSet) _pauseEvent.Wait(token);
                var req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
                req.Method = "GET";
                req.Accept = GetAcceptHeaderForMode(localAcceptMode);
                req.AllowAutoRedirect = false;
                req.KeepAlive = true;
                req.AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate;
                req.Headers["Cookie"] = _cookieHeader;
                req.Headers["X-FORMS_BASED_AUTH_ACCEPTED"] = "f";
                req.Headers["Accept-Language"] = "fr-FR,fr;q=0.9,en;q=0.8";
                req.UserAgent = "NONISV|TreeGauge|TreeGauge/1.0";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;

                using (token.Register(delegate { try { req.Abort(); } catch { } }))
                {
                    try
                    {
                        using (var resp = (System.Net.HttpWebResponse)req.GetResponse())
                        {
                            int statusCode = (int)resp.StatusCode;
                            if (statusCode >= 300 && statusCode < 400)
                            {
                                string loc = resp.Headers["Location"] ?? ""; int qIdx = loc.IndexOf('?'); if (qIdx >= 0) loc = loc.Substring(0, qIdx); loc = HtmlJsSecurity.SanitizeCookieLeak(loc);
                                throw new UnauthorizedAccessException("La session SSO SharePoint a expiré ou redirige vers l'authentification (HTTP " + statusCode + (string.IsNullOrEmpty(loc) ? "" : (" -> " + loc)) + "). Reconnectez-vous dans le Hub SharePoint.");
                            }
                            using (var respStream = resp.GetResponseStream())
                            {
                                string body = ReadResponseBodyLimited(respStream, resp.ContentLength, MaxResponseBytes);
                                if (string.IsNullOrWhiteSpace(body)) return null;
                                if (body.TrimStart().StartsWith("<"))
                                {
                                    throw new UnauthorizedAccessException("SharePoint a renvoyé une page HTML au lieu de JSON (session SSO expirée ou bloquée). Reconnectez votre session SSO.");
                                }
                                var js = new JsonCompatSerializer();
                                js.MaxJsonLength = MaxResponseBytes;
                                js.RecursionLimit = 64;
                                var parsed = js.DeserializeObject(body) as Dictionary<string, object>;
                                if (localAcceptMode != _acceptMode) _acceptMode = localAcceptMode;
                                return parsed;
                            }
                        }
                    }
                    catch (System.Net.WebException wex)
                    {
                        if (token.IsCancellationRequested) throw new OperationCanceledException(token);
                        using (var httpResp = wex.Response as System.Net.HttpWebResponse)
                        {
                            if (httpResp != null)
                            {
                                int code = (int)httpResp.StatusCode;
                                if (code == 406 && localAcceptMode < 2)
                                {
                                    localAcceptMode++;
                                    continue;
                                }
                                if ((code == 429 || code == 503) && retries < 4)
                                {
                                    retries++;
                                    int waitSec = 2 * retries;
                                    string ra = httpResp.Headers["Retry-After"];
                                    int parsedRa;
                                    if (!string.IsNullOrEmpty(ra) && int.TryParse(ra, out parsedRa) && parsedRa > 0 && parsedRa <= 20) waitSec = parsedRa;
                                    _currentPath = "⏳ Limitation SharePoint (HTTP " + code + ") — nouvelle tentative dans " + waitSec + " s...";
                                    if (token.WaitHandle.WaitOne(waitSec * 1000)) throw new OperationCanceledException(token);
                                    continue;
                                }
                                if (code == 401)
                                {
                                    throw new UnauthorizedAccessException("Session SharePoint expirée ou refusée (HTTP 401). Reconnectez votre session SSO dans le Hub SharePoint.");
                                }
                                if (code == 403)
                                {
                                    throw new UnauthorizedAccessException("Accès refusé par SharePoint (HTTP 403) sur : " + _currentPath);
                                }
                                if (code == 404)
                                {
                                    throw new DirectoryNotFoundException("Bibliothèque ou dossier introuvable sur SharePoint (HTTP 404) : " + _currentPath);
                                }
                                string errDetail = "";
                                try { using (var es = httpResp.GetResponseStream()) { errDetail = ReadResponseBodyLimited(es, httpResp.ContentLength, MaxErrorResponseBytes); } } catch { }
                                if (errDetail.Length > 220) errDetail = errDetail.Substring(0, 220);
                                throw new Exception("Erreur HTTP " + code + " sur « " + _currentPath + " »" + (string.IsNullOrWhiteSpace(errDetail) ? "" : (" : " + errDetail)));
                            }
                        }
                        throw;
                    }
                }
            }
        }

        public FolderNode PrepareRoot(SharePointUrlInfo urlInfo, string cookieHeader)
        {
            if (urlInfo == null || !urlInfo.IsValid)
            {
                throw new System.Security.SecurityException("URL SharePoint invalide ou non HTTPS.");
            }
            Uri siteUri;
            if (!Uri.TryCreate(urlInfo.SiteUrl, UriKind.Absolute, out siteUri) ||
                !string.Equals(siteUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(siteUri.Host))
            {
                throw new System.Security.SecurityException("Seules les URL SharePoint HTTPS sont autorisées.");
            }
            _urlInfo = urlInfo;
            _expectedPort = (urlInfo.Port > 0) ? urlInfo.Port : siteUri.Port;
            _cookieHeader = cookieHeader ?? "";
            _excludedFolders = 0;
            string folderRel = urlInfo.TargetFolderServerRelativePath;
            string rootName = folderRel.Trim('/');
            int lastSlash = rootName.LastIndexOf('/');
            if (lastSlash >= 0 && lastSlash < rootName.Length - 1) rootName = rootName.Substring(lastSlash + 1);
            if (string.IsNullOrWhiteSpace(rootName)) rootName = urlInfo.HostName;

            string fullUrl = BuildAbsoluteUrl(urlInfo.SiteUrl, folderRel);
            _liveRoot = new FolderNode
            {
                Name = rootName + " (SharePoint REST)",
                FullPath = fullUrl,
                LastWriteTime = DateTime.Now,
                LastAccessTime = DateTime.Now,
                Owner = "SharePoint REST",
                PercentOfParent = 100.0,
                IsScanning = true,
                IsExpanded = true,
                IsSelected = true
            };
            return _liveRoot;
        }

        public Task<ScanResult> StartScanAsync(CancellationToken token)
        {
            return Task.Run(() => Scan(token));
        }

        private class RestQueueItem
        {
            public FolderNode Node;
            public string ServerRelPath;
        }

        private static Dictionary<string, object> UnwrapODataSingle(Dictionary<string, object> data)
        {
            if (data == null) return null;
            object dObj;
            if (data.TryGetValue("d", out dObj) && dObj is Dictionary<string, object>)
                return (Dictionary<string, object>)dObj;
            return data;
        }

        private static object[] ExtractExpandedCollection(Dictionary<string, object> parent, string propName)
        {
            if (parent == null) return null;
            object val;
            if (!parent.TryGetValue(propName, out val) || val == null) return null;
            var arr = val as object[];
            if (arr != null) return arr;
            var d = val as Dictionary<string, object>;
            if (d != null)
            {
                object res;
                if (d.TryGetValue("results", out res)) return res as object[];
            }
            return null;
        }

        private Dictionary<string, object> PostJson(string url, string jsonBody, string requestDigest, CancellationToken token)
        {
            return PostJson(url, jsonBody, requestDigest, token, 30000);
        }

        private Dictionary<string, object> PostJson(string url, string jsonBody, string requestDigest, CancellationToken token, int timeoutMs)
        {
            ValidateSameOriginHttpsUrl(url);
            EnsureTlsConfigured();

            byte[] payload = System.Text.Encoding.UTF8.GetBytes(jsonBody ?? "");
            int retries = 0;
            bool useVerboseAccept = false;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (!_pauseEvent.IsSet) _pauseEvent.Wait(token);
                var req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
                req.Method = "POST";
                req.Accept = useVerboseAccept ? "application/json;odata=verbose" : "application/json;odata=nometadata";
                req.ContentType = useVerboseAccept ? "application/json;odata=verbose;charset=utf-8" : "application/json;odata=nometadata;charset=utf-8";
                req.AllowAutoRedirect = false;
                req.KeepAlive = true;
                req.AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate;
                req.Headers["Cookie"] = _cookieHeader;
                req.Headers["X-FORMS_BASED_AUTH_ACCEPTED"] = "f";
                req.Headers["Accept-Language"] = "fr-FR,fr;q=0.9,en;q=0.8";
                if (!string.IsNullOrEmpty(requestDigest)) req.Headers["X-RequestDigest"] = requestDigest;
                req.UserAgent = "NONISV|TreeGauge|TreeGauge/1.0";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.ContentLength = payload.Length;

                using (token.Register(delegate { try { req.Abort(); } catch { } }))
                {
                    try
                    {
                        if (payload.Length > 0)
                        {
                            using (var reqStream = req.GetRequestStream()) reqStream.Write(payload, 0, payload.Length);
                        }
                        using (var resp = (System.Net.HttpWebResponse)req.GetResponse())
                        {
                            int statusCode = (int)resp.StatusCode;
                            if (statusCode >= 300 && statusCode < 400)
                            {
                                throw new UnauthorizedAccessException("Session SSO SharePoint expirée (HTTP " + statusCode + "). Reconnectez-vous.");
                            }
                            using (var respStream = resp.GetResponseStream())
                            {
                                string body = ReadResponseBodyLimited(respStream, resp.ContentLength, MaxResponseBytes);
                                if (string.IsNullOrWhiteSpace(body)) return null;
                                if (body.TrimStart().StartsWith("<"))
                                    throw new UnauthorizedAccessException("SharePoint a renvoyé une page HTML au lieu de JSON (session expirée).");
                                var js = new JsonCompatSerializer();
                                js.MaxJsonLength = MaxResponseBytes;
                                js.RecursionLimit = 64;
                                return js.DeserializeObject(body) as Dictionary<string, object>;
                            }
                        }
                    }
                    catch (System.Net.WebException wex)
                    {
                        if (token.IsCancellationRequested) throw new OperationCanceledException(token);
                        using (var httpResp = wex.Response as System.Net.HttpWebResponse)
                        {
                            if (httpResp != null)
                            {
                                int code = (int)httpResp.StatusCode;
                                if (code == 406 && !useVerboseAccept)
                                {
                                    useVerboseAccept = true;
                                    continue;
                                }
                                if ((code == 429 || code == 503) && retries < 4)
                                {
                                    retries++;
                                    int waitSec = 2 * retries;
                                    string ra = httpResp.Headers["Retry-After"];
                                    int parsedRa;
                                    if (!string.IsNullOrEmpty(ra) && int.TryParse(ra, out parsedRa) && parsedRa > 0 && parsedRa <= 20) waitSec = parsedRa;
                                    _currentPath = "⏳ Limitation SharePoint (HTTP " + code + ") — nouvelle tentative dans " + waitSec + " s...";
                                    if (token.WaitHandle.WaitOne(waitSec * 1000)) throw new OperationCanceledException(token);
                                    continue;
                                }
                                if (code == 401) throw new UnauthorizedAccessException("Session SharePoint expirée (HTTP 401).");
                            }
                        }
                        throw;
                    }
                }
            }
        }

        private string GetFormDigest(CancellationToken token)
        {
            _currentPath = "🔑 SharePoint : récupération du jeton de session...";
            string url = _urlInfo.SiteUrl.TrimEnd('/') + "/_api/contextinfo";
            var data = UnwrapODataSingle(PostJson(url, "", null, token, 20000));
            if (data == null) return null;
            object v;
            if (data.TryGetValue("FormDigestValue", out v) && v != null) return v.ToString();
            if (data.TryGetValue("GetContextWebInformation", out v) && v is Dictionary<string, object>)
            {
                var info = (Dictionary<string, object>)v;
                object fdv;
                if (info.TryGetValue("FormDigestValue", out fdv) && fdv != null) return fdv.ToString();
            }
            return null;
        }

        private static string EscapeJsonStr(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new System.Text.StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\') sb.Append("\\\\");
                else if (c == '"') sb.Append("\\\"");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\t') sb.Append("\\t");
                else sb.Append(c);
            }
            return sb.ToString();
        }

        private static string ExtractRenderPerson(Dictionary<string, object> row, string fieldName)
        {
            object edObj;
            if (!row.TryGetValue(fieldName, out edObj) || edObj == null) return "";
            var arr = edObj as object[];
            if (arr != null && arr.Length > 0)
            {
                var first = arr[0] as Dictionary<string, object>;
                if (first != null)
                {
                    object t;
                    if (first.TryGetValue("title", out t) && t != null && !string.IsNullOrWhiteSpace(t.ToString())) return t.ToString();
                    if (first.TryGetValue("Title", out t) && t != null && !string.IsNullOrWhiteSpace(t.ToString())) return t.ToString();
                }
            }
            string s = edObj.ToString();
            return string.IsNullOrWhiteSpace(s) ? "" : s;
        }

        private static string ExtractRenderOwner(Dictionary<string, object> row)
        {
            string ed = ExtractRenderPerson(row, "Editor");
            if (!string.IsNullOrWhiteSpace(ed)) return ed;
            string au = ExtractRenderPerson(row, "Author");
            return string.IsNullOrWhiteSpace(au) ? "SharePoint" : au;
        }

        private static DateTime ParseRenderDate(Dictionary<string, object> row, string fieldName)
        {
            object v;
            if (row.TryGetValue(fieldName + ".", out v) && v != null)
            {
                DateTime dt = ParseIsoDate(v);
                if (dt > DateTime.MinValue) return dt;
            }
            if (row.TryGetValue(fieldName, out v) && v != null)
            {
                DateTime dt = ParseIsoDate(v);
                if (dt > DateTime.MinValue) return dt;
                if (DateTime.TryParse(v.ToString(), out dt)) return dt;
            }
            return DateTime.MinValue;
        }

        private bool ResolveListInfo(string normRoot, CancellationToken token, out string listId, out long itemCount, out string libRootRel)
        {
            listId = null; itemCount = 0; libRootRel = null;
            _currentPath = "🔎 SharePoint : résolution de la bibliothèque...";
            string site = _urlInfo.SiteUrl.TrimEnd('/');
            var probes = new List<string>();
            probes.Add(site + "/_api/web/GetList(@p)?@p='" + EscapeODataLiteral(normRoot) + "'&$select=Id,ItemCount,RootFolder/ServerRelativeUrl&$expand=RootFolder");

            // Si normRoot est un sous-dossier ou la racine du site, tente directement GetList sur la bibliothèque
            string siteRel = NormalizeServerRelPath(_urlInfo.SiteServerRelativePath ?? "");
            string libGuess = null;
            if (!string.IsNullOrWhiteSpace(_urlInfo.LibraryUrlSegment))
            {
                libGuess = (siteRel == "/" ? "" : siteRel) + "/" + _urlInfo.LibraryUrlSegment.Trim('/');
            }
            else if (normRoot.StartsWith((siteRel == "/" ? "/" : siteRel + "/"), StringComparison.OrdinalIgnoreCase))
            {
                string rem = normRoot.Substring(siteRel == "/" ? 1 : siteRel.Length + 1);
                int idx = rem.IndexOf('/');
                string firstSeg = idx > 0 ? rem.Substring(0, idx) : rem;
                if (!string.IsNullOrWhiteSpace(firstSeg))
                    libGuess = (siteRel == "/" ? "" : siteRel) + "/" + firstSeg;
            }
            if (!string.IsNullOrEmpty(libGuess) && !string.Equals(libGuess, normRoot, StringComparison.OrdinalIgnoreCase))
            {
                probes.Add(site + "/_api/web/GetList(@p)?@p='" + EscapeODataLiteral(libGuess) + "'&$select=Id,ItemCount,RootFolder/ServerRelativeUrl&$expand=RootFolder");
            }
            if (string.Equals(normRoot, siteRel, StringComparison.OrdinalIgnoreCase))
            {
                string frDoc = (siteRel == "/" ? "" : siteRel) + "/Documents partages";
                if (!string.Equals(frDoc, libGuess, StringComparison.OrdinalIgnoreCase))
                    probes.Add(site + "/_api/web/GetList(@p)?@p='" + EscapeODataLiteral(frDoc) + "'&$select=Id,ItemCount,RootFolder/ServerRelativeUrl&$expand=RootFolder");
            }

            probes.Add(BuildFolderApiUrl(normRoot, "ListItemAllFields/ParentList", "$select=Id,ItemCount,RootFolder/ServerRelativeUrl&$expand=RootFolder"));

            for (int p = 0; p < probes.Count && string.IsNullOrEmpty(listId); p++)
            {
                try
                {
                    var d = UnwrapODataSingle(GetJson(probes[p], token, 18000));
                    if (d != null && d.ContainsKey("Id") && d["Id"] != null)
                    {
                        string idStr = d["Id"].ToString().Trim('{', '}');
                        Guid gTest;
                        if (Guid.TryParse(idStr, out gTest))
                        {
                            listId = gTest.ToString("D");
                            if (d.ContainsKey("ItemCount")) itemCount = ParseLongObj(d["ItemCount"]);
                            if (d.ContainsKey("RootFolder") && d["RootFolder"] is Dictionary<string, object>)
                            {
                                var rf = (Dictionary<string, object>)d["RootFolder"];
                                if (rf.ContainsKey("ServerRelativeUrl") && rf["ServerRelativeUrl"] != null)
                                    libRootRel = NormalizeServerRelPath(rf["ServerRelativeUrl"].ToString());
                            }
                            return true;
                        }
                    }
                }
                catch (UnauthorizedAccessException) { throw; }
                catch (OperationCanceledException) { throw; }
                catch { }
            }
            return false;
        }

        private bool TryScanRenderListDataAsStream(string listId, string normRoot, long expectedItemCount, List<FileItem> allFiles, CancellationToken token)
        {
            string digest = GetFormDigest(token);
            if (string.IsNullOrEmpty(digest)) return false;

            string site = _urlInfo.SiteUrl.TrimEnd('/');
            string baseEndpoint = site + "/_api/web/lists(guid'" + listId + "')/RenderListDataAsStream";
            // OrderBy ID (index primaire SQL) évite le blocage List View Threshold (> 5 000 éléments) sur SharePoint Online !
            string viewXml = "<View Scope=\"RecursiveAll\"><Query><OrderBy Override=\"TRUE\"><FieldRef Name=\"ID\"/></OrderBy></Query><ViewFields><FieldRef Name=\"FileRef\"/><FieldRef Name=\"FileLeafRef\"/><FieldRef Name=\"FSObjType\"/><FieldRef Name=\"File_x0020_Size\"/><FieldRef Name=\"SMTotalFileStreamSize\"/><FieldRef Name=\"Modified\"/><FieldRef Name=\"Created\"/><FieldRef Name=\"Author\"/><FieldRef Name=\"Editor\"/></ViewFields><RowLimit Paged=\"TRUE\">2000</RowLimit></View>";
            string bodyJson = "{\"parameters\":{\"RenderOptions\":2,\"FolderServerRelativeUrl\":\"" + EscapeJsonStr(normRoot) + "\",\"ViewXml\":\"" + EscapeJsonStr(viewXml) + "\"}}";

            string rootPrefix = normRoot.TrimEnd('/') + "/";
            var folderMap = new Dictionary<string, FolderNode>(StringComparer.OrdinalIgnoreCase);
            folderMap[normRoot] = _liveRoot;
            var excludedPrefixes = new List<string>();
            _scannedFolders = 1;

            Func<string, bool> isUnderExcluded = delegate(string relPath)
            {
                for (int e = 0; e < excludedPrefixes.Count; e++)
                {
                    string ep = excludedPrefixes[e];
                    if (string.Equals(relPath, ep, StringComparison.OrdinalIgnoreCase) ||
                        relPath.StartsWith(ep + "/", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                return false;
            };

            Func<string, DateTime, FolderNode> ensureFolder = delegate(string relPath, DateTime dtMod)
            {
                string cleanRel = NormalizeServerRelPath(relPath);
                FolderNode existing;
                if (folderMap.TryGetValue(cleanRel, out existing)) return existing;
                if (!cleanRel.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) return null;

                string suffix = cleanRel.Substring(rootPrefix.Length);
                string[] segs = suffix.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                FolderNode curParent = _liveRoot;
                string curRel = normRoot;
                for (int s = 0; s < segs.Length; s++)
                {
                    string segName = segs[s];
                    if (s == 0 && string.Equals(segName, "Forms", StringComparison.OrdinalIgnoreCase)) return null;
                    curRel = curRel.TrimEnd('/') + "/" + segName;
                    FolderNode child;
                    if (!folderMap.TryGetValue(curRel, out child))
                    {
                        string fullUrl = BuildAbsoluteUrl(_urlInfo.SiteUrl, curRel);
                        if (_exclusionEngine != null && _exclusionEngine.IsFolderExcluded(segName, fullUrl, _liveRoot.FullPath))
                        {
                            excludedPrefixes.Add(curRel);
                            Interlocked.Increment(ref _excludedFolders);
                            return null;
                        }
                        child = new FolderNode
                        {
                            Name = segName,
                            FullPath = fullUrl,
                            LastWriteTime = dtMod > DateTime.MinValue ? dtMod : DateTime.Now,
                            LastAccessTime = dtMod > DateTime.MinValue ? dtMod : DateTime.Now,
                            Owner = "SharePoint",
                            Parent = curParent,
                            IsScanning = false
                        };
                        curParent.SubFolders.Add(child);
                        curParent.EnqueueChildForUi(child);
                        curParent.AddSizeBubbleUp(0, 0, 0, 1);
                        folderMap[curRel] = child;
                        Interlocked.Increment(ref _scannedFolders);
                    }
                    curParent = child;
                }
                return curParent;
            };

            string currentUrl = baseEndpoint;
            var seenHrefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int pageNum = 0;
            bool firstPageChecked = false;
            int matchedItemsCount = 0;
            int inspectedRowsTotal = 0;

            while (!string.IsNullOrEmpty(currentUrl) && !token.IsCancellationRequested && !_hitLimit)
            {
                if (!seenHrefs.Add(currentUrl)) break;
                if (!_pauseEvent.IsSet)
                {
                    try { _pauseEvent.Wait(token); }
                    catch (OperationCanceledException) { break; }
                }
                pageNum++;
                _currentPath = "⚡ SharePoint Turbo — lot #" + pageNum + " (" + _scannedFiles.ToString("N0") + " fichiers, " + inspectedRowsTotal.ToString("N0") + " lignes lues)...";

                var data = PostJson(currentUrl, bodyJson, digest, token, pageNum == 1 ? 25000 : 35000);
                if (data == null)
                {
                    if (!firstPageChecked) return false;
                    break;
                }

                // Unwrap ListData if wrapped, or direct Row array
                Dictionary<string, object> listData = data;
                object ldObj;
                if (data.TryGetValue("ListData", out ldObj) && ldObj is Dictionary<string, object>)
                    listData = (Dictionary<string, object>)ldObj;

                object rowObj;
                if (!listData.TryGetValue("Row", out rowObj))
                {
                    if (!firstPageChecked) return false;
                    break;
                }
                var rows = rowObj as object[];
                if (rows == null)
                {
                    if (!firstPageChecked) return false;
                    break;
                }
                firstPageChecked = true;
                if (rows.Length == 0)
                {
                    if (pageNum == 1 && expectedItemCount > 0) return false;
                    break;
                }

                inspectedRowsTotal += rows.Length;
                for (int i = 0; i < rows.Length; i++)
                {
                    if (token.IsCancellationRequested) break;
                    var row = rows[i] as Dictionary<string, object>;
                    if (row == null) continue;

                    string fRef = row.ContainsKey("FileRef") && row["FileRef"] != null ? NormalizeServerRelPath(row["FileRef"].ToString()) : "";
                    if (string.IsNullOrEmpty(fRef) || fRef == "/") continue;
                    if (!fRef.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                    if (isUnderExcluded(fRef)) continue;

                    string fName = row.ContainsKey("FileLeafRef") && row["FileLeafRef"] != null ? row["FileLeafRef"].ToString() : "";
                    if (string.IsNullOrEmpty(fName))
                    {
                        int sl = fRef.LastIndexOf('/');
                        fName = sl >= 0 ? fRef.Substring(sl + 1) : fRef;
                    }
                    int fsType = row.ContainsKey("FSObjType") ? (int)ParseLongObj(row["FSObjType"]) : 0;
                    DateTime dtMod = ParseRenderDate(row, "Modified");
                    DateTime dtCre = ParseRenderDate(row, "Created");
                    if (dtCre == DateTime.MinValue) dtCre = dtMod;

                    if (fsType == 1)
                    {
                        if (ensureFolder(fRef, dtMod) != null) matchedItemsCount++;
                        continue;
                    }

                    int lastSlash = fRef.LastIndexOf('/');
                    string parentRel = lastSlash > 0 ? fRef.Substring(0, lastSlash) : normRoot;
                    if (string.Equals(parentRel, normRoot + "/Forms", StringComparison.OrdinalIgnoreCase) ||
                        parentRel.StartsWith(normRoot + "/Forms/", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (isUnderExcluded(parentRel)) continue;

                    FolderNode parentNode = string.Equals(parentRel, normRoot, StringComparison.OrdinalIgnoreCase)
                        ? _liveRoot
                        : ensureFolder(parentRel, dtMod);
                    if (parentNode == null) continue;

                    long fLen = 0L;
                    if (row.ContainsKey("File_x0020_Size.")) fLen = ParseLongObj(row["File_x0020_Size."]);
                    if (fLen <= 0 && row.ContainsKey("File_x0020_Size")) fLen = ParseLongObj(row["File_x0020_Size"]);
                    if (fLen <= 0 && row.ContainsKey("SMTotalFileStreamSize")) fLen = ParseLongObj(row["SMTotalFileStreamSize"]);
                    long fAlloc = CalcAllocated(fLen);
                    string spEditor = ExtractRenderPerson(row, "Editor");
                    string spAuthor = ExtractRenderPerson(row, "Author");
                    string owner = !string.IsNullOrWhiteSpace(spAuthor) ? spAuthor : (!string.IsNullOrWhiteSpace(spEditor) ? spEditor : "SharePoint");
                    string lastEd = !string.IsNullOrWhiteSpace(spEditor) ? spEditor : owner;
                    int dotIdx = fName.LastIndexOf('.');
                    string ext = (dotIdx >= 0 && dotIdx < fName.Length - 1) ? fName.Substring(dotIdx).ToLowerInvariant() : "(sans ext.)";

                    var fi = new FileItem
                    {
                        Name = fName,
                        FullPath = BuildAbsoluteUrl(_urlInfo.SiteUrl, fRef),
                        Extension = ext,
                        RawSize = fLen,
                        AllocatedSize = fAlloc,
                        LastWriteTime = dtMod,
                        LastAccessTime = dtMod > DateTime.MinValue ? dtMod : dtCre,
                        Owner = owner,
                        CreatedBy = !string.IsNullOrWhiteSpace(spAuthor) ? spAuthor : owner,
                        LastModifiedBy = lastEd
                    };
                    parentNode.DirectFiles.Add(fi);
                    parentNode.DirectFilesRawSize += fLen;
                    parentNode.DirectFilesAllocatedSize += fAlloc;
                    parentNode.DirectFilesCount++;
                    parentNode.AddSizeBubbleUp(fLen, fAlloc, 1, 0);
                    allFiles.Add(fi);
                    matchedItemsCount++;

                    if (Interlocked.Increment(ref _scannedFiles) >= Scanner.MaxFilesLimit) { _hitLimit = true; break; }
                }

                // Si la 1ère page renvoie des milliers de lignes mais 0 élément correspondant au dossier cible, bascule immédiatement sur le moteur ciblé Niveau 2 !
                if (pageNum == 1 && matchedItemsCount == 0 && rows.Length >= 50)
                {
                    return false;
                }

                // Pagination native via NextHref (?Paged=TRUE&p_ID=...) avec décodage HTML (&amp; -> &)
                object nextObj;
                string nextHref = (listData.TryGetValue("NextHref", out nextObj) && nextObj != null) ? nextObj.ToString().Trim() : "";
                if (!string.IsNullOrEmpty(nextHref))
                {
                    nextHref = System.Net.WebUtility.HtmlDecode(nextHref);
                    int qIdx = nextHref.IndexOf('?');
                    string qs = qIdx >= 0 ? nextHref.Substring(qIdx) : ("?" + nextHref.TrimStart('?'));
                    currentUrl = baseEndpoint + qs;
                }
                else
                {
                    currentUrl = null;
                }
            }

            if (matchedItemsCount == 0 && expectedItemCount > 0 && !token.IsCancellationRequested)
                return false;

            _liveRoot.IsScanning = false;
            return true;
        }

        private bool TryScanFlatBulkList(string rootRel, List<FileItem> allFiles, CancellationToken token)
        {
            string normRoot = NormalizeServerRelPath(rootRel);
            string listId; long itemCount; string libRootRel;
            if (!ResolveListInfo(normRoot, token, out listId, out itemCount, out libRootRel))
                return false;

            // Si l'utilisateur a collé l'URL de la racine du site sans nom de bibliothèque, bascule automatiquement sur la bibliothèque résolue
            string siteRel = NormalizeServerRelPath(_urlInfo.SiteServerRelativePath ?? "");
            if (!string.IsNullOrEmpty(libRootRel) && string.Equals(normRoot, siteRel, StringComparison.OrdinalIgnoreCase))
            {
                normRoot = libRootRel;
            }

            // NIVEAU 1A (LE PLUS RAPIDE — 20x-50x) : RenderListDataAsStream ciblé sur FolderServerRelativeUrl + Scope="RecursiveAll" + OrderBy ID
            try
            {
                if (TryScanRenderListDataAsStream(listId, normRoot, itemCount, allFiles, token))
                    return true;
                ResetLiveRootCounters(allFiles);
            }
            catch (UnauthorizedAccessException) { throw; }
            catch (OperationCanceledException) { throw; }
            catch
            {
                ResetLiveRootCounters(allFiles);
            }

            // NIVEAU 1B (REPLI BULK GET — uniquement pour la racine de bibliothèque ou petite bibliothèque <= 10 000 éléments)
            bool isLibraryRoot = !string.IsNullOrEmpty(libRootRel) && string.Equals(libRootRel, normRoot, StringComparison.OrdinalIgnoreCase);
            if (!isLibraryRoot && itemCount > 10000) return false;

            string site = _urlInfo.SiteUrl.TrimEnd('/');
            string rootPrefix = normRoot.TrimEnd('/') + "/";
            var folderMap = new Dictionary<string, FolderNode>(StringComparer.OrdinalIgnoreCase);
            folderMap[normRoot] = _liveRoot;
            var excludedPrefixes = new List<string>();
            _scannedFolders = 1;

            Func<string, bool> isUnderExcluded = delegate(string relPath)
            {
                for (int e = 0; e < excludedPrefixes.Count; e++)
                {
                    string ep = excludedPrefixes[e];
                    if (string.Equals(relPath, ep, StringComparison.OrdinalIgnoreCase) ||
                        relPath.StartsWith(ep + "/", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                return false;
            };

            Func<string, DateTime, FolderNode> ensureFolder = delegate(string relPath, DateTime dtMod)
            {
                string cleanRel = NormalizeServerRelPath(relPath);
                FolderNode existing;
                if (folderMap.TryGetValue(cleanRel, out existing)) return existing;
                if (!cleanRel.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) return null;

                string suffix = cleanRel.Substring(rootPrefix.Length);
                string[] segs = suffix.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                FolderNode curParent = _liveRoot;
                string curRel = normRoot;
                for (int s = 0; s < segs.Length; s++)
                {
                    string segName = segs[s];
                    if (s == 0 && string.Equals(segName, "Forms", StringComparison.OrdinalIgnoreCase)) return null;
                    curRel = curRel.TrimEnd('/') + "/" + segName;
                    FolderNode child;
                    if (!folderMap.TryGetValue(curRel, out child))
                    {
                        string fullUrl = BuildAbsoluteUrl(_urlInfo.SiteUrl, curRel);
                        if (_exclusionEngine != null && _exclusionEngine.IsFolderExcluded(segName, fullUrl, _liveRoot.FullPath))
                        {
                            excludedPrefixes.Add(curRel);
                            Interlocked.Increment(ref _excludedFolders);
                            return null;
                        }
                        child = new FolderNode
                        {
                            Name = segName,
                            FullPath = fullUrl,
                            LastWriteTime = dtMod > DateTime.MinValue ? dtMod : DateTime.Now,
                            LastAccessTime = dtMod > DateTime.MinValue ? dtMod : DateTime.Now,
                            Owner = "SharePoint",
                            Parent = curParent,
                            IsScanning = false
                        };
                        curParent.SubFolders.Add(child);
                        curParent.EnqueueChildForUi(child);
                        curParent.AddSizeBubbleUp(0, 0, 0, 1);
                        folderMap[curRel] = child;
                        Interlocked.Increment(ref _scannedFolders);
                    }
                    curParent = child;
                }
                return curParent;
            };

            string itemsUrl = site + "/_api/web/lists(guid'" + listId + "')/items?$select=Id,FileSystemObjectType,Modified,Created,Author/Title,Editor/Title,File/Name,File/ServerRelativeUrl,File/Length,File/TimeLastModified,Folder/Name,Folder/ServerRelativeUrl,Folder/TimeLastModified&$expand=File,Folder,Author,Editor&$orderby=Id&$top=2000";
            bool triedLight = false;
            bool firstPageChecked = false;
            int pageNum = 0;
            int inspectedTotal = 0;

            while (!string.IsNullOrEmpty(itemsUrl) && !token.IsCancellationRequested && !_hitLimit)
            {
                if (!_pauseEvent.IsSet)
                {
                    try { _pauseEvent.Wait(token); }
                    catch (OperationCanceledException) { break; }
                }
                pageNum++;
                _currentPath = "⚡ SharePoint Bulk OData — lot #" + pageNum + " (" + _scannedFiles.ToString("N0") + " fichiers, " + inspectedTotal.ToString("N0") + " lus)...";

                Dictionary<string, object> data;
                try { data = GetJson(itemsUrl, token, pageNum == 1 ? 22000 : 30000); }
                catch (UnauthorizedAccessException) { throw; }
                catch (OperationCanceledException) { throw; }
                catch
                {
                    if (!firstPageChecked && !triedLight)
                    {
                        triedLight = true;
                        itemsUrl = site + "/_api/web/lists(guid'" + listId + "')/items?$select=Id,FileSystemObjectType,Modified,Created,File/Name,File/ServerRelativeUrl,File/Length,File/TimeLastModified,Folder/Name,Folder/ServerRelativeUrl,Folder/TimeLastModified&$expand=File,Folder&$orderby=Id&$top=2000";
                        pageNum--;
                        continue;
                    }
                    if (!firstPageChecked) return false;
                    throw;
                }

                if (data == null) break;
                string nextLink;
                var arr = ExtractODataItems(data, out nextLink);
                if (arr == null) { if (!firstPageChecked) return false; break; }
                firstPageChecked = true;
                inspectedTotal += arr.Length;

                for (int i = 0; i < arr.Length; i++)
                {
                    if (token.IsCancellationRequested) break;
                    var d = arr[i] as Dictionary<string, object>;
                    if (d == null) continue;

                    int fsType = d.ContainsKey("FileSystemObjectType") ? (int)ParseLongObj(d["FileSystemObjectType"]) : 0;
                    DateTime dtMod = d.ContainsKey("Modified") ? ParseIsoDate(d["Modified"]) : DateTime.MinValue;
                    DateTime dtCre = d.ContainsKey("Created") ? ParseIsoDate(d["Created"]) : dtMod;

                    if (fsType == 1)
                    {
                        var fld = d.ContainsKey("Folder") ? (d["Folder"] as Dictionary<string, object>) : null;
                        if (fld == null || !fld.ContainsKey("ServerRelativeUrl") || fld["ServerRelativeUrl"] == null) continue;
                        string fRef = NormalizeServerRelPath(fld["ServerRelativeUrl"].ToString());
                        if (!fRef.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) || isUnderExcluded(fRef)) continue;
                        ensureFolder(fRef, dtMod);
                        continue;
                    }

                    var fil = d.ContainsKey("File") ? (d["File"] as Dictionary<string, object>) : null;
                    if (fil == null || !fil.ContainsKey("ServerRelativeUrl") || fil["ServerRelativeUrl"] == null) continue;
                    string relUrl = NormalizeServerRelPath(fil["ServerRelativeUrl"].ToString());
                    if (!relUrl.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) || isUnderExcluded(relUrl)) continue;

                    string fName = fil.ContainsKey("Name") && fil["Name"] != null ? fil["Name"].ToString() : "";
                    if (string.IsNullOrEmpty(fName)) { int sl = relUrl.LastIndexOf('/'); fName = sl >= 0 ? relUrl.Substring(sl + 1) : relUrl; }
                    int lastSlash = relUrl.LastIndexOf('/');
                    string parentRel = lastSlash > 0 ? relUrl.Substring(0, lastSlash) : normRoot;
                    if (string.Equals(parentRel, normRoot + "/Forms", StringComparison.OrdinalIgnoreCase) ||
                        parentRel.StartsWith(normRoot + "/Forms/", StringComparison.OrdinalIgnoreCase)) continue;
                    if (isUnderExcluded(parentRel)) continue;

                    FolderNode parentNode = string.Equals(parentRel, normRoot, StringComparison.OrdinalIgnoreCase)
                        ? _liveRoot
                        : ensureFolder(parentRel, dtMod);
                    if (parentNode == null) continue;

                    long fLen = fil.ContainsKey("Length") ? ParseLongObj(fil["Length"]) : 0L;
                    long fAlloc = CalcAllocated(fLen);
                    if (dtMod == DateTime.MinValue && fil.ContainsKey("TimeLastModified")) dtMod = ParseIsoDate(fil["TimeLastModified"]);

                    string spEditor = "", spAuthor = "";
                    if (d.ContainsKey("Editor") && d["Editor"] is Dictionary<string, object>)
                    {
                        var ed = (Dictionary<string, object>)d["Editor"];
                        if (ed.ContainsKey("Title") && ed["Title"] != null) spEditor = ed["Title"].ToString();
                    }
                    if (d.ContainsKey("Author") && d["Author"] is Dictionary<string, object>)
                    {
                        var au = (Dictionary<string, object>)d["Author"];
                        if (au.ContainsKey("Title") && au["Title"] != null) spAuthor = au["Title"].ToString();
                    }
                    string owner = !string.IsNullOrWhiteSpace(spAuthor) ? spAuthor : (!string.IsNullOrWhiteSpace(spEditor) ? spEditor : "SharePoint");
                    string lastEd = !string.IsNullOrWhiteSpace(spEditor) ? spEditor : owner;

                    int dotIdx = fName.LastIndexOf('.');
                    string ext = (dotIdx >= 0 && dotIdx < fName.Length - 1) ? fName.Substring(dotIdx).ToLowerInvariant() : "(sans ext.)";

                    var fi = new FileItem
                    {
                        Name = fName,
                        FullPath = BuildAbsoluteUrl(_urlInfo.SiteUrl, relUrl),
                        Extension = ext,
                        RawSize = fLen,
                        AllocatedSize = fAlloc,
                        LastWriteTime = dtMod,
                        LastAccessTime = dtMod > DateTime.MinValue ? dtMod : dtCre,
                        Owner = owner,
                        CreatedBy = !string.IsNullOrWhiteSpace(spAuthor) ? spAuthor : owner,
                        LastModifiedBy = lastEd
                    };
                    parentNode.DirectFiles.Add(fi);
                    parentNode.DirectFilesRawSize += fLen;
                    parentNode.DirectFilesAllocatedSize += fAlloc;
                    parentNode.DirectFilesCount++;
                    parentNode.AddSizeBubbleUp(fLen, fAlloc, 1, 0);
                    allFiles.Add(fi);

                    if (Interlocked.Increment(ref _scannedFiles) >= Scanner.MaxFilesLimit) { _hitLimit = true; break; }
                }

                itemsUrl = nextLink;
            }

            _liveRoot.IsScanning = false;
            return true;
        }

        private void ResetLiveRootCounters(List<FileItem> allFilesList)
        {
            _liveRoot.SubFolders.Clear();
            _liveRoot.DirectFiles.Clear();
            _liveRoot.DirectFilesRawSize = 0;
            _liveRoot.DirectFilesAllocatedSize = 0;
            _liveRoot.DirectFilesCount = 0;
            _liveRoot.RawSize = 0;
            _liveRoot.AllocatedSize = 0;
            _liveRoot.TotalFilesCount = 0;
            _liveRoot.TotalFoldersCount = 0;
            _scannedFiles = 0;
            _scannedFolders = 0;
            if (allFilesList != null) allFilesList.Clear();
        }

        public ScanResult Scan(CancellationToken token)
        {
            _scannedFiles = 0;
            _scannedFolders = 0;
            _skippedFolders = 0;
            _lastSkippedReason = "";
            _acceptMode = 0;
            _useLegacyFolderApi = false;
            _hitLimit = false;
            _pauseEvent.Set();

            var result = new ScanResult();
            result.Root = _liveRoot;
            var allFilesList = new List<FileItem>();

            // Vérification initiale de l'accès à la racine (API moderne ResourcePath, repli automatique sur API legacy si SharePoint On-Premises)
            string rootRel = NormalizeServerRelPath(_urlInfo.TargetFolderServerRelativePath);
            string siteRel = NormalizeServerRelPath(_urlInfo.SiteServerRelativePath ?? "");
            if (string.Equals(rootRel, siteRel, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(_urlInfo.LibraryUrlSegment))
            {
                string candLib = (siteRel == "/" ? "" : siteRel) + "/" + _urlInfo.LibraryUrlSegment.Trim('/');
                _currentPath = "🔗 Connexion à la bibliothèque SharePoint (" + candLib + ")...";
                try
                {
                    GetJson(BuildFolderApiUrl(candLib, "", "$select=Name,ServerRelativeUrl,TimeLastModified"), token, 18000);
                    rootRel = candLib;
                }
                catch (UnauthorizedAccessException) { throw; }
                catch (OperationCanceledException) { throw; }
                catch { }
            }

            _currentPath = "🔗 Vérification d'accès SharePoint : " + rootRel;
            try
            {
                string rootCheckUrl = BuildFolderApiUrl(rootRel, "", "$select=Name,ServerRelativeUrl,TimeLastModified");
                GetJson(rootCheckUrl, token, 18000);
            }
            catch (UnauthorizedAccessException)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                _useLegacyFolderApi = true;
                _currentPath = "🔗 Vérification SharePoint (API compatible) : " + rootRel;
                string legacyCheckUrl = BuildFolderApiUrl(rootRel, "", "$select=Name,ServerRelativeUrl,TimeLastModified");
                GetJson(legacyCheckUrl, token, 18000);
            }

            // =========================================================================
            // NIVEAU 1 (ULTRA-RAPIDE) : Scan plat par lots de 2 000 éléments (20x-50x plus rapide)
            // =========================================================================
            if (!_useLegacyFolderApi)
            {
                try
                {
                    if (TryScanFlatBulkList(rootRel, allFilesList, token))
                    {
                        result.AllFiles = allFilesList;
                        result.TotalFiles = _scannedFiles;
                        result.TotalFolders = _scannedFolders;
                        result.WasCancelled = token.IsCancellationRequested;
                        result.HitFileLimit = _hitLimit;
                        return result;
                    }
                    ResetLiveRootCounters(allFilesList);
                }
                catch (UnauthorizedAccessException) { throw; }
                catch (OperationCanceledException)
                {
                    result.AllFiles = allFilesList;
                    result.TotalFiles = _scannedFiles;
                    result.TotalFolders = _scannedFolders;
                    result.WasCancelled = true;
                    result.HitFileLimit = _hitLimit;
                    return result;
                }
                catch
                {
                    // Réinitialisation propre avant bascule sur le moteur parallèle
                    ResetLiveRootCounters(allFilesList);
                }
            }

            // =========================================================================
            // NIVEAU 2 (REPLI PARALLÈLE 8 WORKERS + $expand=Files,Folders) : 10x-15x plus rapide
            // =========================================================================
            var allFilesBag = new ConcurrentBag<FileItem>();
            var queue = new ConcurrentQueue<RestQueueItem>();
            queue.Enqueue(new RestQueueItem { Node = _liveRoot, ServerRelPath = rootRel });
            int pendingWork = 1;
            Exception fatalRootEx = null;

            int workerCount = 8;
            var workers = new Task[workerCount];
            for (int w = 0; w < workerCount; w++)
            {
                workers[w] = Task.Run(() =>
                {
                    while (Volatile.Read(ref pendingWork) > 0 && !token.IsCancellationRequested && !_hitLimit && Volatile.Read(ref fatalRootEx) == null)
                    {
                        if (!_pauseEvent.IsSet)
                        {
                            try { _pauseEvent.Wait(token); }
                            catch (OperationCanceledException) { break; }
                        }
                        if (token.IsCancellationRequested) break;

                        RestQueueItem cur;
                        if (!queue.TryDequeue(out cur))
                        {
                            Thread.Sleep(15);
                            continue;
                        }

                        var node = cur.Node;
                        bool isRootNode = (node == _liveRoot);
                        node.IsScanning = true;
                        _currentPath = "⚡ Parallèle (8 threads) : " + cur.ServerRelPath;
                        Interlocked.Increment(ref _scannedFolders);

                        try
                        {
                            // Tentative combinée valide en 1 seule requête HTTP ($expand=Files,Folders)
                            bool combinedOk = false;
                            object[] expandedFiles = null;
                            object[] expandedFolders = null;
                            try
                            {
                                string combUrl = BuildFolderApiUrl(cur.ServerRelPath, "",
                                    "$select=Name,Files/Name,Files/ServerRelativeUrl,Files/Length,Files/TimeLastModified,Files/TimeCreated,Folders/Name,Folders/ServerRelativeUrl,Folders/TimeLastModified&$expand=Files,Folders");
                                var combData = UnwrapODataSingle(GetJson(combUrl, token, 25000));
                                if (combData != null)
                                {
                                    expandedFiles = ExtractExpandedCollection(combData, "Files");
                                    expandedFolders = ExtractExpandedCollection(combData, "Folders");
                                    if (expandedFiles != null && expandedFolders != null && expandedFiles.Length < 100 && expandedFolders.Length < 100)
                                        combinedOk = true;
                                }
                            }
                            catch (UnauthorizedAccessException) { throw; }
                            catch (OperationCanceledException) { throw; }
                            catch { combinedOk = false; }

                            Action<object[]> processFilesArr = delegate(object[] arr)
                            {
                                if (arr == null || arr.Length == 0) return;
                                long pRaw = 0, pAlloc = 0;
                                int pFiles = 0;
                                for (int i = 0; i < arr.Length; i++)
                                {
                                    if (token.IsCancellationRequested || _hitLimit) break;
                                    var fDict = arr[i] as Dictionary<string, object>;
                                    if (fDict == null) continue;

                                    string fName = fDict.ContainsKey("Name") && fDict["Name"] != null ? fDict["Name"].ToString() : "";
                                    string fRel = fDict.ContainsKey("ServerRelativeUrl") && fDict["ServerRelativeUrl"] != null ? NormalizeServerRelPath(fDict["ServerRelativeUrl"].ToString()) : (cur.ServerRelPath.TrimEnd('/') + "/" + fName);
                                    long fLen = fDict.ContainsKey("Length") ? ParseLongObj(fDict["Length"]) : 0L;
                                    long fAlloc = CalcAllocated(fLen);
                                    DateTime dtMod = fDict.ContainsKey("TimeLastModified") ? ParseIsoDate(fDict["TimeLastModified"]) : DateTime.MinValue;
                                    DateTime dtCre = fDict.ContainsKey("TimeCreated") ? ParseIsoDate(fDict["TimeCreated"]) : dtMod;

                                    string spEditor = "", spAuthor = "";
                                    if (fDict.ContainsKey("ModifiedBy"))
                                    {
                                        var mb = fDict["ModifiedBy"] as Dictionary<string, object>;
                                        if (mb != null && mb.ContainsKey("Title") && mb["Title"] != null) spEditor = mb["Title"].ToString();
                                    }
                                    if (fDict.ContainsKey("Author"))
                                    {
                                        var au = fDict["Author"] as Dictionary<string, object>;
                                        if (au != null && au.ContainsKey("Title") && au["Title"] != null) spAuthor = au["Title"].ToString();
                                    }
                                    string owner = !string.IsNullOrWhiteSpace(spAuthor) ? spAuthor : (!string.IsNullOrWhiteSpace(spEditor) ? spEditor : "SharePoint");
                                    string lastEd = !string.IsNullOrWhiteSpace(spEditor) ? spEditor : owner;

                                    int dotIdx = fName.LastIndexOf('.');
                                    string ext = (dotIdx >= 0 && dotIdx < fName.Length - 1) ? fName.Substring(dotIdx).ToLowerInvariant() : "(sans ext.)";

                                    var fi = new FileItem
                                    {
                                        Name = fName,
                                        FullPath = BuildAbsoluteUrl(_urlInfo.SiteUrl, fRel),
                                        Extension = ext,
                                        RawSize = fLen,
                                        AllocatedSize = fAlloc,
                                        LastWriteTime = dtMod,
                                        LastAccessTime = dtMod > DateTime.MinValue ? dtMod : dtCre,
                                        Owner = owner,
                                        CreatedBy = !string.IsNullOrWhiteSpace(spAuthor) ? spAuthor : owner,
                                        LastModifiedBy = lastEd
                                    };
                                    node.DirectFiles.Add(fi);
                                    node.DirectFilesRawSize += fLen;
                                    node.DirectFilesAllocatedSize += fAlloc;
                                    node.DirectFilesCount++;
                                    allFilesBag.Add(fi);

                                    pRaw += fLen;
                                    pAlloc += fAlloc;
                                    pFiles++;
                                    if (Interlocked.Increment(ref _scannedFiles) >= Scanner.MaxFilesLimit) { _hitLimit = true; break; }
                                }
                                if (pFiles > 0) node.AddSizeBubbleUp(pRaw, pAlloc, pFiles, 0);
                            };

                            Action<object[]> processFoldersArr = delegate(object[] arr)
                            {
                                if (arr == null || arr.Length == 0) return;
                                int pFolders = 0;
                                for (int i = 0; i < arr.Length; i++)
                                {
                                    if (token.IsCancellationRequested || _hitLimit) break;
                                    var dDict = arr[i] as Dictionary<string, object>;
                                    if (dDict == null) continue;

                                    string dName = dDict.ContainsKey("Name") && dDict["Name"] != null ? dDict["Name"].ToString() : "";
                                    if (string.IsNullOrEmpty(dName)) continue;
                                    if (isRootNode && string.Equals(dName, "Forms", StringComparison.OrdinalIgnoreCase)) continue;

                                    string dRel = dDict.ContainsKey("ServerRelativeUrl") && dDict["ServerRelativeUrl"] != null ? NormalizeServerRelPath(dDict["ServerRelativeUrl"].ToString()) : (cur.ServerRelPath.TrimEnd('/') + "/" + dName);
                                    string dFull = BuildAbsoluteUrl(_urlInfo.SiteUrl, dRel);

                                    if (_exclusionEngine != null && _exclusionEngine.IsFolderExcluded(dName, dFull, _liveRoot.FullPath))
                                    {
                                        Interlocked.Increment(ref _excludedFolders);
                                        continue;
                                    }

                                    DateTime dtMod = dDict.ContainsKey("TimeLastModified") ? ParseIsoDate(dDict["TimeLastModified"]) : DateTime.Now;
                                    var childNode = new FolderNode
                                    {
                                        Name = dName,
                                        FullPath = dFull,
                                        LastWriteTime = dtMod,
                                        LastAccessTime = dtMod,
                                        Owner = "SharePoint",
                                        Parent = node,
                                        IsScanning = true
                                    };
                                    node.SubFolders.Add(childNode);
                                    node.EnqueueChildForUi(childNode);
                                    pFolders++;
                                    Interlocked.Increment(ref pendingWork);
                                    queue.Enqueue(new RestQueueItem { Node = childNode, ServerRelPath = dRel });
                                }
                                if (pFolders > 0) node.AddSizeBubbleUp(0, 0, 0, pFolders);
                            };

                            if (combinedOk)
                            {
                                processFilesArr(expandedFiles);
                                processFoldersArr(expandedFolders);
                            }
                            else
                            {
                                // 1. Fichiers directs (paginés par lots de 2000 avec Author & ModifiedBy)
                                string filesUrl = BuildFolderApiUrl(cur.ServerRelPath, "Files", "$select=Name,ServerRelativeUrl,Length,TimeLastModified,TimeCreated,Author/Title,ModifiedBy/Title&$expand=Author,ModifiedBy&$top=2000");
                                bool triedLightFilesFallback = false;
                                while (!string.IsNullOrEmpty(filesUrl) && !token.IsCancellationRequested && !_hitLimit)
                                {
                                    Dictionary<string, object> data = null;
                                    try { data = GetJson(filesUrl, token); }
                                    catch (UnauthorizedAccessException) { throw; }
                                    catch (OperationCanceledException) { throw; }
                                    catch
                                    {
                                        if (!triedLightFilesFallback)
                                        {
                                            triedLightFilesFallback = true;
                                            filesUrl = BuildFolderApiUrl(cur.ServerRelPath, "Files", "$select=Name,ServerRelativeUrl,Length,TimeLastModified,TimeCreated&$top=2000");
                                            continue;
                                        }
                                        throw;
                                    }
                                    if (data == null) break;
                                    string nextFilesUrl;
                                    processFilesArr(ExtractODataItems(data, out nextFilesUrl));
                                    filesUrl = nextFilesUrl;
                                }

                                // 2. Sous-dossiers (paginés par lots de 2000)
                                string foldersUrl = BuildFolderApiUrl(cur.ServerRelPath, "Folders", "$select=Name,ServerRelativeUrl,TimeLastModified&$top=2000");
                                while (!string.IsNullOrEmpty(foldersUrl) && !token.IsCancellationRequested && !_hitLimit)
                                {
                                    var data = GetJson(foldersUrl, token);
                                    if (data == null) break;
                                    string nextFoldersUrl;
                                    processFoldersArr(ExtractODataItems(data, out nextFoldersUrl));
                                    foldersUrl = nextFoldersUrl;
                                }
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            break;
                        }
                        catch (UnauthorizedAccessException uex)
                        {
                            if (!isRootNode && uex.Message.IndexOf("HTTP 403", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                node.AccessDenied = true;
                                node.AccessDeniedReason = "Accès refusé SharePoint — droits insuffisants (HTTP 403)";
                                Interlocked.Increment(ref _skippedFolders);
                                if (string.IsNullOrEmpty(_lastSkippedReason)) _lastSkippedReason = uex.Message;
                            }
                            else
                            {
                                Interlocked.CompareExchange(ref fatalRootEx, uex, null);
                            }
                        }
                        catch (Exception ex)
                        {
                            if (isRootNode) Interlocked.CompareExchange(ref fatalRootEx, ex, null);
                            else
                            {
                                Interlocked.Increment(ref _skippedFolders);
                                if (string.IsNullOrEmpty(_lastSkippedReason)) _lastSkippedReason = ex.Message;
                            }
                        }
                        finally
                        {
                            node.IsScanning = false;
                            Interlocked.Decrement(ref pendingWork);
                        }
                    }
                });
            }

            Task.WaitAll(workers);
            if (fatalRootEx != null) throw fatalRootEx;

            result.AllFiles = allFilesBag.ToList();
            result.TotalFiles = _scannedFiles;
            result.TotalFolders = _scannedFolders;
            result.WasCancelled = token.IsCancellationRequested;
            result.HitFileLimit = _hitLimit;
            return result;
        }
    }

    // =========================================================================
    // MOTEUR D'EXCLUSION DE DOSSIERS (NOM EXACT, JOKER * / ?, CHEMIN)
    // =========================================================================
}
