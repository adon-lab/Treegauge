using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using TreeGaugeCore;
using Microsoft.Win32;

namespace TreeGaugeCore
{
    // =========================================================================
    // TreeGauge 1.0.0 — STRATÉGIE CENTRALE GPO (HKLM\SOFTWARE\Policies\TreeGauge)
    // =========================================================================
    public static class TreeGaugePolicy
    {
        private const string PolicyKeyPath = @"SOFTWARE\Policies\TreeGauge";

        public static bool OtHardenedMode { get; private set; }
        public static bool IsAiDisabled { get; private set; }
        public static bool ForceAiPseudonymize { get; private set; }
        public static bool IsAzureDisabled { get; private set; }
        public static bool IsSharePointDisabled { get; private set; }
        public static bool IsUpdateCheckDisabled { get; private set; }
        public static bool IsAutoDownloadDisabled { get; private set; }

        static TreeGaugePolicy()
        {
            Reload();
        }

        public static void Reload()
        {
            bool ot = ReadDword("OtHardenedMode") == 1;
            OtHardenedMode = ot;
            IsAiDisabled = ot || (ReadDword("DisableAI") == 1);
            ForceAiPseudonymize = ot || (ReadDword("PseudonymizeAI") == 1);
            IsAzureDisabled = ot || (ReadDword("DisableAzure") == 1);
            IsSharePointDisabled = ot || (ReadDword("DisableSharePoint") == 1);
            IsUpdateCheckDisabled = ot || (ReadDword("DisableUpdateCheck") == 1);
            // Sécurité : tout téléchargement automatique est supprimé et bloqué par défaut
            IsAutoDownloadDisabled = true;
        }

        private static int ReadDword(string valueName)
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(PolicyKeyPath, false))
                {
                    if (key == null) return 0;
                    object v = key.GetValue(valueName);
                    if (v is int) return (int)v;
                    int parsed;
                    if (v != null && int.TryParse(Convert.ToString(v), out parsed)) return parsed;
                }
            }
            catch { }
            return 0;
        }

        public static string GetSummary(bool isEn)
        {
            var active = new List<string>();
            if (OtHardenedMode) active.Add("OtHardenedMode");
            if (IsAiDisabled) active.Add("DisableAI");
            if (ForceAiPseudonymize) active.Add("PseudonymizeAI");
            if (IsAzureDisabled) active.Add("DisableAzure");
            if (IsSharePointDisabled) active.Add("DisableSharePoint");
            if (IsUpdateCheckDisabled) active.Add("DisableUpdateCheck");
            if (active.Count == 0)
                return isEn ? "No HKLM GPO restriction active (default enterprise mode)." : "Aucune restriction GPO HKLM active (mode entreprise standard).";
            return (isEn ? "Active GPO policies: " : "Stratégies GPO actives : ") + string.Join(", ", active.ToArray());
        }
    }

    // =========================================================================
    // TreeGauge 1.0.0 — VÉRIFICATION AUTHENTICODE (WinVerifyTrust + X509Certificate2)
    // =========================================================================
    public static class AuthenticodeVerifier
    {
        private static readonly Guid WINTRUST_ACTION_GENERIC_VERIFY_V2 = new Guid("{00AAC56B-CD44-11d0-8CC2-00C04FC295EE}");
        private const uint WTD_UI_NONE = 2;
        private const uint WTD_REVOKE_WHOLECHAIN = 1;
        private const uint WTD_CHOICE_FILE = 1;
        private const uint WTD_STATEACTION_VERIFY = 1;
        private const uint WTD_STATEACTION_CLOSE = 2;
        private const uint WTD_SAFER_FLAG = 0x00000100;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
        private static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, ref WINTRUST_DATA pWVTData);

        public static bool IsInTrustedInstallDirectory(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath)) return false;
            try
            {
                string full = Path.GetFullPath(exePath);
                string[] trustedRoots = new string[]
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Microsoft Azure Storage Explorer")
                };
                for (int i = 0; i < trustedRoots.Length; i++)
                {
                    string r = trustedRoots[i];
                    if (!string.IsNullOrWhiteSpace(r))
                    {
                        string norm = Path.GetFullPath(r).TrimEnd('\\') + "\\";
                        if (full.StartsWith(norm, StringComparison.OrdinalIgnoreCase)) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private const uint WTD_CACHE_ONLY_URL_RETRIEVAL = 0x00001000;

        public static bool VerifyMicrosoftSignedExecutable(string exePath, out string failureReason)
        {
            return VerifyMicrosoftSignedBinary(exePath, false, out failureReason);
        }

        public static bool VerifyMicrosoftSignedBinary(string filePath, bool allowDll, out string failureReason)
        {
            failureReason = "";
            if (string.IsNullOrWhiteSpace(filePath)) { failureReason = "Chemin binaire vide."; return false; }
            string full;
            try { full = Path.GetFullPath(filePath.Trim()); }
            catch (Exception ex) { failureReason = "Chemin invalide : " + ex.Message; return false; }

            if (!File.Exists(full)) { failureReason = "Fichier introuvable : " + full; return false; }
            bool validExt = full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || (allowDll && full.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
            if (!validExt) { failureReason = "Extension de binaire non autorisée : " + Path.GetExtension(full); return false; }
            if (SafeFileSecurity.HasReparsePointInPath(full)) { failureReason = "Lien symbolique ou point de reparse détecté dans le chemin."; return false; }
            if (!IsInTrustedInstallDirectory(full)) { failureReason = "Emplacement non autorisé (Program Files ou installation officielle Microsoft requis)."; return false; }

            // 1. Validation de chaîne Authenticode via WinVerifyTrust (wintrust.dll)
            int trustRes = -1;
            IntPtr pFileInfo = IntPtr.Zero;
            try
            {
                var fi = new WINTRUST_FILE_INFO
                {
                    cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)),
                    pcwszFilePath = full,
                    hFile = IntPtr.Zero,
                    pgKnownSubject = IntPtr.Zero
                };
                pFileInfo = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)));
                Marshal.StructureToPtr(fi, pFileInfo, false);

                var wtd = new WINTRUST_DATA
                {
                    cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_DATA)),
                    dwUIChoice = WTD_UI_NONE,
                    fdwRevocationChecks = WTD_REVOKE_WHOLECHAIN,
                    dwUnionChoice = WTD_CHOICE_FILE,
                    pFile = pFileInfo,
                    dwStateAction = WTD_STATEACTION_VERIFY,
                    dwProvFlags = WTD_SAFER_FLAG | WTD_CACHE_ONLY_URL_RETRIEVAL
                };

                trustRes = WinVerifyTrust(IntPtr.Zero, WINTRUST_ACTION_GENERIC_VERIFY_V2, ref wtd);
                wtd.dwStateAction = WTD_STATEACTION_CLOSE;
                try { WinVerifyTrust(IntPtr.Zero, WINTRUST_ACTION_GENERIC_VERIFY_V2, ref wtd); } catch { }
            }
            catch (Exception ex)
            {
                failureReason = "Échec WinVerifyTrust : " + ex.Message;
                return false;
            }
            finally
            {
                if (pFileInfo != IntPtr.Zero) Marshal.FreeHGlobal(pFileInfo);
            }

            if (trustRes != 0)
            {
                failureReason = string.Format("Signature Authenticode invalide ou non approuvée (WinVerifyTrust=0x{0:X8}).", trustRes);
                return false;
            }

            // 2. Vérification du sujet X.509 (Microsoft Corporation)
            try
            {
                using (var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(full)))
                {
                    string subj = cert.Subject ?? "";
                    if (subj.IndexOf("CN=Microsoft Corporation", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        failureReason = "Sujet du certificat non Microsoft : " + subj;
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                failureReason = "Impossible de lire le certificat Authenticode : " + ex.Message;
                return false;
            }

            return true;
        }
    }

    // =========================================================================
    // TreeGauge 1.0.0 — SÉCURITÉ CSV (ANTI FORMULA INJECTION), HTML / JS CSP & JSON
    // =========================================================================
    public static class CsvSecurity
    {
        public static string SanitizeField(string val)
        {
            if (val == null) return "\"\"";
            // Neutraliser les retours chariot / sauts de ligne pour éviter l'injection de lignes CSV
            string s = val.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
            // Vérifier le premier caractère brut ET le premier caractère non-espace
            string trimmedStart = s.TrimStart(' ');
            bool dangerous = false;
            if (s.Length > 0 && (s[0] == '=' || s[0] == '+' || s[0] == '-' || s[0] == '@' || s[0] == '\t')) dangerous = true;
            else if (trimmedStart.Length > 0 && (trimmedStart[0] == '=' || trimmedStart[0] == '+' || trimmedStart[0] == '-' || trimmedStart[0] == '@' || trimmedStart[0] == '\t')) dangerous = true;
            if (dangerous) s = "'" + s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
    }

    public static class HtmlJsSecurity
    {
        public const string StrictReportCspMeta =
            "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'; img-src data:; base-uri 'none'; form-action 'none';\"/>";

        private static readonly string[] SensitiveAuthMarkers = new string[]
        {
            "FedAuth", "rtFa", "SPOIDCRL", "Set-Cookie", "Cookie:", "Cookie=",
            "Authorization:", "Bearer ", "SIMI=", "id_token=", "access_token="
        };

        public static bool ContainsSensitiveAuthToken(string message)
        {
            if (string.IsNullOrEmpty(message)) return false;
            for (int i = 0; i < SensitiveAuthMarkers.Length; i++)
            {
                if (message.IndexOf(SensitiveAuthMarkers[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        public static string SanitizeCookieLeak(string message)
        {
            if (string.IsNullOrEmpty(message)) return "";
            if (ContainsSensitiveAuthToken(message))
            {
                return "Erreur d'authentification SharePoint (détails de session masqués par sécurité).";
            }
            return message;
        }
    }

    public static class SafeJsonFactory
    {
        public static JsonCompatSerializer CreateSerializer()
        {
            // Jamais de SimpleTypeResolver ; limites explicites contre les JSON malveillants
            return new JsonCompatSerializer
            {
                MaxJsonLength = 16 * 1024 * 1024,
                RecursionLimit = 64
            };
        }
    }

    // =========================================================================
    // TreeGauge 1.0.0 — SÉCURITÉ FICHIERS (REPARSE POINT, CREATENEW, ACL APPDATA, EVENTLOG)
    // =========================================================================
    public static class SafeFileSecurity
    {
        private static bool _aclHardenedOnce;

        public static bool HasReparsePointInPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return true;
            try
            {
                string full = Path.GetFullPath(path);
                string root = Path.GetPathRoot(full) ?? "";
                string cur = full.TrimEnd('\\');
                int guard = 0;
                while (!string.IsNullOrEmpty(cur) && cur.Length > root.TrimEnd('\\').Length && guard++ < 128)
                {
                    if (File.Exists(cur) || Directory.Exists(cur))
                    {
                        FileAttributes attrs = File.GetAttributes(cur);
                        if ((attrs & FileAttributes.ReparsePoint) != 0) return true;
                    }
                    string parent = Path.GetDirectoryName(cur);
                    if (string.IsNullOrEmpty(parent) || string.Equals(parent, cur, StringComparison.OrdinalIgnoreCase)) break;
                    cur = parent;
                }
                return false;
            }
            catch { return true; }
        }

        public static bool ValidatePathForDelete(string rawPath, bool isDir, out string canonicalPath, out string error)
        {
            canonicalPath = "";
            error = "";
            if (string.IsNullOrWhiteSpace(rawPath)) { error = "Chemin vide."; return false; }
            try { canonicalPath = Path.GetFullPath(rawPath.Trim()); }
            catch (Exception ex) { error = "Chemin invalide : " + ex.Message; return false; }

            string root = (Path.GetPathRoot(canonicalPath) ?? "").TrimEnd('\\');
            if (string.Equals(canonicalPath.TrimEnd('\\'), root, StringComparison.OrdinalIgnoreCase))
            {
                error = "Suppression d'une racine de volume ou de partage refusée par sécurité.";
                return false;
            }
            if (isDir ? !Directory.Exists(canonicalPath) : !File.Exists(canonicalPath))
            {
                error = "Cible introuvable : " + canonicalPath;
                return false;
            }
            if (HasReparsePointInPath(canonicalPath))
            {
                error = "Suppression bloquée par sécurité : lien symbolique / jonction (ReparsePoint) détecté sur " + canonicalPath;
                return false;
            }
            return true;
        }

        public static string WriteTextFileCreateNew(string path, string content, Encoding encoding)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Chemin de sortie vide.");
            string full = Path.GetFullPath(path.Trim());
            string dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir))
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                if (HasReparsePointInPath(dir))
                    throw new IOException("Écriture bloquée par sécurité : point de reparse détecté dans le dossier de sortie : " + dir);
            }
            if (File.Exists(full))
            {
                if (HasReparsePointInPath(full))
                    throw new IOException("Écriture bloquée par sécurité : la cible existante est un lien symbolique : " + full);
                string ext = Path.GetExtension(full);
                string stem = Path.GetFileNameWithoutExtension(full);
                full = Path.Combine(dir ?? "", stem + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ext);
            }
            using (var fs = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var sw = new StreamWriter(fs, encoding ?? new UTF8Encoding(true)))
            {
                sw.Write(content ?? "");
            }
            return full;
        }

        public static void HardenAppDataDirectoryAcl(string appDataDir)
        {
            if (_aclHardenedOnce || string.IsNullOrWhiteSpace(appDataDir)) return;
            _aclHardenedOnce = true;
            try
            {
                if (!Directory.Exists(appDataDir)) Directory.CreateDirectory(appDataDir);
                if (HasReparsePointInPath(appDataDir)) return;

                var di = new DirectoryInfo(appDataDir);
                DirectorySecurity sec = di.GetAccessControl();
                sec.SetAccessRuleProtection(true, false);

                var currentUser = WindowsIdentity.GetCurrent().User;
                var sysSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
                var adminSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

                sec.AddAccessRule(new FileSystemAccessRule(currentUser, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                sec.AddAccessRule(new FileSystemAccessRule(sysSid, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                sec.AddAccessRule(new FileSystemAccessRule(adminSid, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));

                di.SetAccessControl(sec);
            }
            catch { }
        }

        public static void WriteWindowsEventLogAudit(string message, bool isWarning)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            try
            {
                string safeMsg = HtmlJsSecurity.SanitizeCookieLeak(message);
                string payload = safeMsg.Length > 30000 ? safeMsg.Substring(0, 30000) : safeMsg;
                NativeWindowsSecurity.WriteApplicationEventLog("Application", "[TreeGauge 1.0.0 Audit] " + payload, isWarning, isWarning ? 4202u : 4201u);
            }
            catch { }
        }
    }

    // =========================================================================
    // TreeGauge 1.0.0 — PSEUDONYMISATION DÉTERMINISTE POUR EXPORTS ASSISTANT IA
    // =========================================================================
    public sealed class AiPseudonymizer
    {
        private readonly Dictionary<string, string> _owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _servers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _segments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private int _ownerSeq;
        private int _srvSeq;
        private int _segSeq;

        public string PseudonymizeOwner(string owner)
        {
            if (string.IsNullOrWhiteSpace(owner)) return "USER_000";
            string mapped;
            if (!_owners.TryGetValue(owner.Trim(), out mapped))
            {
                _ownerSeq++;
                mapped = string.Format("USER_{0:D3}", _ownerSeq);
                _owners[owner.Trim()] = mapped;
            }
            return mapped;
        }

        public string PseudonymizePath(string path, bool isFile)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            string p = path.Trim();
            bool isUnc = p.StartsWith(@"\\", StringComparison.Ordinal);
            string[] parts = p.TrimStart('\\').Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return p;

            var outParts = new List<string>(parts.Length);
            for (int i = 0; i < parts.Length; i++)
            {
                string seg = parts[i];
                if (i == 0 && !isUnc && seg.Length == 2 && seg[1] == ':')
                {
                    outParts.Add(seg.ToUpperInvariant());
                }
                else if (i == 0 && isUnc)
                {
                    string sm;
                    if (!_servers.TryGetValue(seg, out sm))
                    {
                        _srvSeq++;
                        sm = string.Format("SRV_{0:D2}", _srvSeq);
                        _servers[seg] = sm;
                    }
                    outParts.Add(sm);
                }
                else if (isFile && i == parts.Length - 1)
                {
                    string ext = Path.GetExtension(seg) ?? "";
                    string fm;
                    if (!_segments.TryGetValue("F:" + seg, out fm))
                    {
                        _segSeq++;
                        fm = string.Format("FILE_{0:D4}", _segSeq) + ext;
                        _segments["F:" + seg] = fm;
                    }
                    outParts.Add(fm);
                }
                else
                {
                    string dm;
                    if (!_segments.TryGetValue("D:" + seg, out dm))
                    {
                        _segSeq++;
                        dm = string.Format("DIR_{0:D3}", _segSeq);
                        _segments["D:" + seg] = dm;
                    }
                    outParts.Add(dm);
                }
            }
            return (isUnc ? @"\\" : "") + string.Join(@"\", outParts.ToArray());
        }

        public List<KeyValuePair<string, string>> ExportMappings()
        {
            var list = new List<KeyValuePair<string, string>>();
            foreach (var kv in _servers) list.Add(new KeyValuePair<string, string>(kv.Value, kv.Key));
            foreach (var kv in _segments)
            {
                string real = kv.Key;
                if (real.StartsWith("D:") || real.StartsWith("F:")) real = real.Substring(2);
                list.Add(new KeyValuePair<string, string>(kv.Value, real));
            }
            foreach (var kv in _owners) list.Add(new KeyValuePair<string, string>(kv.Value, kv.Key));
            list.Sort(delegate(KeyValuePair<string, string> a, KeyValuePair<string, string> b)
            {
                return string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }
    }
}
