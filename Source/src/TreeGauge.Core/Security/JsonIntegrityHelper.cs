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
    // INTÉGRITÉ DES FICHIERS JSON & SNAPSHOTS (HMAC-SHA256 + CLÉ DPAPI)
    // Note de modèle de menace : la clé DPAPI (CurrentUser) détecte les
    // modifications accidentelles ou hors-session (ex. profil itinérant / copie
    // externe), mais ne protège pas contre un code malveillant déjà exécuté sous
    // la même session utilisateur Windows (qui partage le contexte DPAPI).
    // Tout fichier non signé ou altéré est strictement rejeté (aucune tolérance).
    // =========================================================================
    public static class JsonIntegrityHelper
    {
        private const int MaxJsonFileBytes = 16 * 1024 * 1024; // 16 Mo max
        private static readonly byte[] Entropy = System.Text.Encoding.UTF8.GetBytes("TreeGauge.1.0.JsonIntegrity.Entropy");
        private static readonly object KeyLock = new object();
        private static byte[] _cachedKey = null;

        private static string GetKeyFilePath()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TreeGauge");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            SafeFileSecurity.HardenAppDataDirectoryAcl(dir);
            return Path.Combine(dir, ".treegauge.hmac.key");
        }

        private static byte[] GetOrCreateHmacKey()
        {
            lock (KeyLock)
            {
                if (_cachedKey != null && _cachedKey.Length == 32) return _cachedKey;
                string keyPath = GetKeyFilePath();
                if (File.Exists(keyPath))
                {
                    try
                    {
                        byte[] enc = File.ReadAllBytes(keyPath);
                        byte[] dec = NativeWindowsSecurity.UnprotectCurrentUser(enc, Entropy);
                        if (dec != null && dec.Length == 32)
                        {
                            _cachedKey = dec;
                            return _cachedKey;
                        }
                    }
                    catch { }
                }
                byte[] fresh = new byte[32];
                RandomNumberGenerator.Fill(fresh);
                try
                {
                    byte[] encNew = NativeWindowsSecurity.ProtectCurrentUser(fresh, Entropy);
                    string tmpKey = keyPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    using (var fs = new FileStream(tmpKey, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        fs.Write(encNew, 0, encNew.Length);
                    }
                    if (File.Exists(keyPath))
                    {
                        try { File.Replace(tmpKey, keyPath, null); } catch { try { File.Delete(keyPath); File.Move(tmpKey, keyPath); } catch { } }
                    }
                    else
                    {
                        File.Move(tmpKey, keyPath);
                    }
                }
                catch { }
                _cachedKey = fresh;
                return _cachedKey;
            }
        }

        public static byte[] ComputeBytesHmac(byte[] data)
        {
            byte[] key = GetOrCreateHmacKey();
            using (var hmac = new System.Security.Cryptography.HMACSHA256(key))
            {
                return hmac.ComputeHash(data ?? new byte[0]);
            }
        }

        public static bool VerifyBytesHmac(byte[] data, byte[] expectedHmac)
        {
            if (expectedHmac == null || expectedHmac.Length != 32) return false;
            byte[] actual = ComputeBytesHmac(data);
            if (actual == null || actual.Length != expectedHmac.Length) return false;
            int diff = 0;
            for (int i = 0; i < actual.Length; i++) diff |= (actual[i] ^ expectedHmac[i]);
            return diff == 0;
        }

        private static string ComputeHmacHex(string payload)
        {
            byte[] hash = ComputeBytesHmac(System.Text.Encoding.UTF8.GetBytes(payload ?? ""));
            return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
        }

        private static bool FixedTimeEquals(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= (a[i] ^ b[i]);
            return diff == 0;
        }

        public static void WriteProtectedJson(string filePath, string rawJson)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return;
            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string payload = rawJson ?? "";
            string sig = ComputeHmacHex(payload);
            var env = new Dictionary<string, object>();
            env["_treegaugeIntegrity"] = "HMAC-SHA256-v1";
            env["_hmac"] = sig;
            env["payload"] = payload;
            var js = new JsonCompatSerializer();
            js.MaxJsonLength = MaxJsonFileBytes;
            string wrapped = js.Serialize(env);
            byte[] utf8BomBytes = new System.Text.UTF8Encoding(true).GetBytes(wrapped);
            byte[] preamble = new System.Text.UTF8Encoding(true).GetPreamble();
            string tmp = filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    if (preamble != null && preamble.Length > 0) fs.Write(preamble, 0, preamble.Length);
                    fs.Write(utf8BomBytes, 0, utf8BomBytes.Length);
                }
                if (File.Exists(filePath))
                {
                    try { File.Replace(tmp, filePath, null); return; } catch { }
                    try { File.Delete(filePath); } catch { }
                }
                File.Move(tmp, filePath);
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                throw;
            }
        }

        public static string ReadProtectedJson(string filePath, out bool wasTampered)
        {
            wasTampered = false;
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return null;

            var fi = new FileInfo(filePath);
            if (fi.Length > MaxJsonFileBytes)
            {
                wasTampered = true;
                return null;
            }

            string raw = File.ReadAllText(filePath, System.Text.Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(raw))
            {
                wasTampered = true;
                return null;
            }

            try
            {
                var js = new JsonCompatSerializer();
                js.MaxJsonLength = MaxJsonFileBytes;
                var obj = js.DeserializeObject(raw) as Dictionary<string, object>;
                object verObj, hmacObj, payObj;
                if (obj == null ||
                    !obj.TryGetValue("_treegaugeIntegrity", out verObj) ||
                    !string.Equals(Convert.ToString(verObj), "HMAC-SHA256-v1", StringComparison.Ordinal) ||
                    !obj.TryGetValue("_hmac", out hmacObj) ||
                    !obj.TryGetValue("payload", out payObj) ||
                    hmacObj == null || payObj == null)
                {
                    // Rejet strict de tout fichier brut non signé (aucun contournement legacy)
                    wasTampered = true;
                    return null;
                }
                string storedHmac = Convert.ToString(hmacObj).Trim().ToLowerInvariant();
                string payload = Convert.ToString(payObj);
                string expected = ComputeHmacHex(payload);
                if (!FixedTimeEquals(storedHmac, expected))
                {
                    wasTampered = true;
                    return null;
                }
                return payload;
            }
            catch
            {
                wasTampered = true;
                return null;
            }
        }
}
}
