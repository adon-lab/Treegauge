using System;
using System.Runtime.InteropServices;

namespace TreeGaugeCore
{
    /// <summary>
    /// Appels Win32 natifs (DPAPI crypt32, EventLog advapi32, Corbeille shell32) permettant
    /// un fonctionnement 100 % autonome sous .NET 8 sans aucune dépendance NuGet externe.
    /// </summary>
    public static class NativeWindowsSecurity
    {
        // --- DPAPI (crypt32.dll) ---
        [StructLayout(LayoutKind.Sequential)]
        private struct DATA_BLOB
        {
            public int cbData;
            public IntPtr pbData;
        }

        // Scope DPAPI strictement CurrentUser : CRYPTPROTECT_LOCAL_MACHINE (0x04) n'est JAMAIS positionné.
        private const int CRYPTPROTECT_UI_FORBIDDEN = 0x01;
        public const int CRYPTPROTECT_LOCAL_MACHINE = 0x04;
        public const int DpapiFlagsUsed = CRYPTPROTECT_UI_FORBIDDEN;

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptProtectData(
            ref DATA_BLOB pDataIn,
            string szDataDescr,
            ref DATA_BLOB pOptionalEntropy,
            IntPtr pvReserved,
            IntPtr pPromptStruct,
            int dwFlags,
            out DATA_BLOB pDataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptUnprotectData(
            ref DATA_BLOB pDataIn,
            IntPtr ppszDataDescr,
            ref DATA_BLOB pOptionalEntropy,
            IntPtr pvReserved,
            IntPtr pPromptStruct,
            int dwFlags,
            out DATA_BLOB pDataOut);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr LocalFree(IntPtr hMem);

        public static byte[] ProtectCurrentUser(byte[] plainBytes, byte[] optionalEntropy)
        {
            if (plainBytes == null) throw new ArgumentNullException(nameof(plainBytes));
            DATA_BLOB inBlob = default;
            DATA_BLOB entBlob = default;
            DATA_BLOB outBlob = default;
            try
            {
                inBlob.cbData = plainBytes.Length;
                inBlob.pbData = Marshal.AllocHGlobal(plainBytes.Length);
                Marshal.Copy(plainBytes, 0, inBlob.pbData, plainBytes.Length);

                if (optionalEntropy != null && optionalEntropy.Length > 0)
                {
                    entBlob.cbData = optionalEntropy.Length;
                    entBlob.pbData = Marshal.AllocHGlobal(optionalEntropy.Length);
                    Marshal.Copy(optionalEntropy, 0, entBlob.pbData, optionalEntropy.Length);
                }

                if (!CryptProtectData(ref inBlob, "TreeGauge", ref entBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob))
                    throw new InvalidOperationException("CryptProtectData failed: 0x" + Marshal.GetLastWin32Error().ToString("X8"));

                byte[] result = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
                return result;
            }
            finally
            {
                if (inBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(inBlob.pbData);
                if (entBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(entBlob.pbData);
                if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
            }
        }

        public static byte[] UnprotectCurrentUser(byte[] encryptedBytes, byte[] optionalEntropy)
        {
            if (encryptedBytes == null) throw new ArgumentNullException(nameof(encryptedBytes));
            DATA_BLOB inBlob = default;
            DATA_BLOB entBlob = default;
            DATA_BLOB outBlob = default;
            try
            {
                inBlob.cbData = encryptedBytes.Length;
                inBlob.pbData = Marshal.AllocHGlobal(encryptedBytes.Length);
                Marshal.Copy(encryptedBytes, 0, inBlob.pbData, encryptedBytes.Length);

                if (optionalEntropy != null && optionalEntropy.Length > 0)
                {
                    entBlob.cbData = optionalEntropy.Length;
                    entBlob.pbData = Marshal.AllocHGlobal(optionalEntropy.Length);
                    Marshal.Copy(optionalEntropy, 0, entBlob.pbData, optionalEntropy.Length);
                }

                if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob))
                    throw new InvalidOperationException("CryptUnprotectData failed: 0x" + Marshal.GetLastWin32Error().ToString("X8"));

                byte[] result = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
                return result;
            }
            finally
            {
                if (inBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(inBlob.pbData);
                if (entBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(entBlob.pbData);
                if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
            }
        }

        // --- Windows Event Log (advapi32.dll) ---
        private const ushort EVENTLOG_WARNING_TYPE = 0x0002;
        private const ushort EVENTLOG_INFORMATION_TYPE = 0x0004;

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr RegisterEventSourceW(string lpUNCServerName, string lpSourceName);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ReportEventW(
            IntPtr hEventLog,
            ushort wType,
            ushort wCategory,
            uint dwEventID,
            IntPtr lpUserSid,
            ushort wNumStrings,
            uint dwDataSize,
            string[] lpStrings,
            IntPtr lpRawData);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool DeregisterEventSource(IntPtr hEventLog);

        public static void WriteApplicationEventLog(string sourceName, string message, bool isWarning, uint eventId)
        {
            IntPtr hLog = IntPtr.Zero;
            try
            {
                hLog = RegisterEventSourceW(null, string.IsNullOrWhiteSpace(sourceName) ? "Application" : sourceName);
                if (hLog == IntPtr.Zero) return;
                ReportEventW(
                    hLog,
                    isWarning ? EVENTLOG_WARNING_TYPE : EVENTLOG_INFORMATION_TYPE,
                    0,
                    eventId,
                    IntPtr.Zero,
                    1,
                    0,
                    new[] { message ?? string.Empty },
                    IntPtr.Zero);
            }
            catch { }
            finally
            {
                if (hLog != IntPtr.Zero)
                {
                    try { DeregisterEventSource(hLog); } catch { }
                }
            }
        }

        // --- Corbeille Windows native (shell32.dll SHFileOperationW — sans Microsoft.VisualBasic) ---
        private const uint FO_DELETE = 0x0003;
        private const ushort FOF_SILENT = 0x0004;
        private const ushort FOF_NOCONFIRMATION = 0x0010;
        private const ushort FOF_ALLOWUNDO = 0x0040;
        private const ushort FOF_NOERRORUI = 0x0400;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEOPSTRUCTW
        {
            public IntPtr hwnd;
            public uint wFunc;
            [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
            [MarshalAs(UnmanagedType.LPWStr)] public string pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            [MarshalAs(UnmanagedType.LPWStr)] public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHFileOperationW(ref SHFILEOPSTRUCTW FileOp);

        public static bool SendToRecycleBin(string fullPath, out string errorMessage)
        {
            errorMessage = string.Empty;
            try
            {
                var op = new SHFILEOPSTRUCTW
                {
                    hwnd = IntPtr.Zero,
                    wFunc = FO_DELETE,
                    pFrom = fullPath + "\0\0",
                    pTo = null,
                    fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI)
                };
                int code = SHFileOperationW(ref op);
                if (code != 0)
                {
                    errorMessage = "SHFileOperationW error code 0x" + code.ToString("X");
                    return false;
                }
                if (op.fAnyOperationsAborted)
                {
                    errorMessage = "Suppression annulée par l'utilisateur.";
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }
    }
}
