using System;
using System.Buffers;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace TreeGaugeCore
{
    /// <summary>
    /// Vérificateur d'auto-intégrité SHA-256 au démarrage compatible .NET 8 Single-File
    /// (streaming ArrayPool 256 Ko + recherche SIMD ReadOnlySpan.IndexOf : zéro allocation LOH de 73 Mo).
    /// </summary>
    public static class ExecutableIntegrityVerifier
    {
        // Emplacement scellé automatiquement après `dotnet publish` par publish_singlefile.ps1
        public static readonly string SelfIntegritySlot =
            "TG_SELF_SHA256_SLOT_V1|0000000000000000000000000000000000000000000000000000000000000000|END";

        public static bool IsVerified { get; private set; }
        public static string ExecutableSha256 { get; private set; } = string.Empty;

        private static string GetSlotPrefixRuntime() =>
            new string(new[] { 'T','G','_','S','E','L','F','_','S','H','A','2','5','6','_','S','L','O','T','_','V','1','|' });

        private static string GetSlotSuffixRuntime() =>
            new string(new[] { '|','E','N','D' });

        private static bool ConstantTimeEqualsHex(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++)
                diff |= (char.ToLowerInvariant(a[i]) ^ char.ToLowerInvariant(b[i]));
            return diff == 0;
        }

        private static bool IsHex64(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length != 64) return false;
            for (int i = 0; i < 64; i++)
            {
                char c = s[i];
                bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!ok) return false;
            }
            return true;
        }

        public static bool VerifyExecutable(
            string exePath,
            bool allowUnsealedDevBuild,
            out string expectedSelfHash,
            out string computedSelfHash,
            out string externalFileSha256,
            out string errorReason)
        {
            expectedSelfHash = string.Empty;
            computedSelfHash = string.Empty;
            externalFileSha256 = string.Empty;
            errorReason = string.Empty;

            try
            {
                if (string.IsNullOrEmpty(SelfIntegritySlot) || string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                {
                    errorReason = "Exécutable introuvable sur le disque.";
                    return false;
                }

                byte[] prefixBytes = Encoding.Unicode.GetBytes(GetSlotPrefixRuntime());
                byte[] suffixBytes = Encoding.Unicode.GetBytes(GetSlotSuffixRuntime());
                const int hashByteLen = 128; // 64 chars UTF-16LE
                int slotTotalLen = prefixBytes.Length + hashByteLen + suffixBytes.Length;

                // Passe 1 en streaming (256 Ko ArrayPool, FileOptions.SequentialScan) :
                // calcule le SHA-256 externe + détecte le slot interne via SIMD ReadOnlySpan.IndexOf
                // sans jamais charger 73 Mo d'un coup en RAM.
                const int chunkSize = 262144;
                int overlap = slotTotalLen - 1;
                byte[] windowBuf = ArrayPool<byte>.Shared.Rent(chunkSize + overlap);
                byte[] capturedHashBytes = null;
                long matchFileOffset = -1;
                int matchCount = 0;

                try
                {
                    using (var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                    using (var fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.Read, chunkSize, FileOptions.SequentialScan))
                    {
                        int carry = 0;
                        long streamPos = 0;
                        int read;
                        while ((read = fs.Read(windowBuf, carry, chunkSize)) > 0)
                        {
                            hasher.AppendData(windowBuf, carry, read);

                            int total = carry + read;
                            ReadOnlySpan<byte> span = windowBuf.AsSpan(0, total);
                            int searchIdx = 0;
                            while (searchIdx <= total - slotTotalLen)
                            {
                                int rel = span.Slice(searchIdx).IndexOf(prefixBytes);
                                if (rel < 0) break;
                                int hit = searchIdx + rel;
                                if (hit + slotTotalLen > total) break;

                                if (span.Slice(hit + prefixBytes.Length + hashByteLen, suffixBytes.Length).SequenceEqual(suffixBytes))
                                {
                                    long absHashOffset = (streamPos - carry) + hit + prefixBytes.Length;
                                    if (absHashOffset != matchFileOffset)
                                    {
                                        matchFileOffset = absHashOffset;
                                        matchCount++;
                                        if (matchCount == 1)
                                        {
                                            capturedHashBytes = new byte[hashByteLen];
                                            span.Slice(hit + prefixBytes.Length, hashByteLen).CopyTo(capturedHashBytes);
                                        }
                                    }
                                }
                                searchIdx = hit + 2;
                            }

                            streamPos += read;
                            if (total >= overlap)
                            {
                                Buffer.BlockCopy(windowBuf, total - overlap, windowBuf, 0, overlap);
                                carry = overlap;
                            }
                            else
                            {
                                carry = total;
                            }
                        }

                        externalFileSha256 = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
                    }

                    // Vérification 1 (toujours active même en single-file compressé) : contrôle croisé avec .sha256 compagnon
                    string companionSha = exePath + ".sha256";
                    if (File.Exists(companionSha))
                    {
                        try
                        {
                            string raw = (File.ReadAllText(companionSha, Encoding.UTF8) ?? string.Empty).Trim();
                            string firstToken = raw.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
                            if (IsHex64(firstToken) && !ConstantTimeEqualsHex(firstToken, externalFileSha256))
                            {
                                errorReason = $"L'empreinte SHA-256 de l'EXE ne correspond pas au fichier compagnon ({Path.GetFileName(companionSha)}).";
                                return false;
                            }
                        }
                        catch { }
                    }

                    if (matchCount != 1 || matchFileOffset < 0 || capturedHashBytes == null)
                    {
                        if (allowUnsealedDevBuild)
                        {
                            ExecutableSha256 = externalFileSha256;
                            IsVerified = true;
                            return true;
                        }
                        errorReason = $"Marqueur d'intégrité interne absent ou dupliqué (occurrences : {matchCount}).";
                        return false;
                    }

                    expectedSelfHash = Encoding.Unicode.GetString(capturedHashBytes, 0, hashByteLen).ToLowerInvariant();
                    if (!IsHex64(expectedSelfHash) || expectedSelfHash == new string('0', 64))
                    {
                        if (allowUnsealedDevBuild)
                        {
                            ExecutableSha256 = externalFileSha256;
                            IsVerified = true;
                            return true;
                        }
                        errorReason = "Binaire non scellé (empreinte SHA-256 interne absente).";
                        return false;
                    }

                    // Passe 2 en streaming uniquement si un slot scellé brut est présent :
                    // masque le slot à '0' UTF-16LE à la volée puis recalcule le SHA-256 complet sans LOH.
                    using (var hasher2 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                    using (var fs2 = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.Read, chunkSize, FileOptions.SequentialScan))
                    {
                        long pos = 0;
                        long slotEnd = matchFileOffset + hashByteLen;
                        int read;
                        while ((read = fs2.Read(windowBuf, 0, chunkSize)) > 0)
                        {
                            long chunkEnd = pos + read;
                            if (chunkEnd > matchFileOffset && pos < slotEnd)
                            {
                                long ovStart = Math.Max(pos, matchFileOffset);
                                long ovEnd = Math.Min(chunkEnd, slotEnd);
                                for (long p = ovStart; p < ovEnd; p++)
                                {
                                    long relInSlot = p - matchFileOffset;
                                    windowBuf[p - pos] = (relInSlot & 1) == 0 ? (byte)0x30 : (byte)0x00;
                                }
                            }
                            hasher2.AppendData(windowBuf, 0, read);
                            pos = chunkEnd;
                        }
                        computedSelfHash = Convert.ToHexString(hasher2.GetHashAndReset()).ToLowerInvariant();
                    }

                    if (!ConstantTimeEqualsHex(expectedSelfHash, computedSelfHash))
                    {
                        errorReason = "L'empreinte SHA-256 recalculée ne correspond pas à l'empreinte scellée dans l'exécutable (fichier modifié ou corrompu).";
                        return false;
                    }

                    IsVerified = true;
                    ExecutableSha256 = externalFileSha256;
                    return true;
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(windowBuf);
                }
            }
            catch (Exception ex)
            {
                errorReason = "Erreur lors du contrôle d'intégrité : " + ex.Message;
                return false;
            }
        }
    }
}
