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
    public class ScanResult
    {
        public FolderNode Root { get; set; }
        public int TotalFiles { get; set; }
        public int TotalFolders { get; set; }
        public bool WasCancelled { get; set; }
        public bool HitFileLimit { get; set; }
        public List<FileItem> AllFiles { get; set; }

        public ScanResult()
        {
            AllFiles = new List<FileItem>();
        }
    }

    // =========================================================================
    // API WIN32 HAUTE PERFORMANCE (FindFirstFileExW + LARGE_FETCH + LONG PATHS)
    // =========================================================================
    internal static class NativeWin32
    {
        public static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);
        public const int FIND_FIRST_EX_LARGE_FETCH = 0x00000002;
        public const int FILE_ATTRIBUTE_DIRECTORY = 0x10;
        public const int FILE_ATTRIBUTE_REPARSE_POINT = 0x400;

        public enum FINDEX_INFO_LEVELS
        {
            FindExInfoStandard = 0,
            FindExInfoBasic = 1
        }

        public enum FINDEX_SEARCH_OPS
        {
            FindExSearchNameMatch = 0
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WIN32_FIND_DATA
        {
            public uint dwFileAttributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftCreationTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftLastAccessTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftLastWriteTime;
            public uint nFileSizeHigh;
            public uint nFileSizeLow;
            public uint dwReserved0;
            public uint dwReserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string cFileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
            public string cAlternateFileName;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr FindFirstFileExW(
            string lpFileName,
            FINDEX_INFO_LEVELS fInfoLevelId,
            out WIN32_FIND_DATA lpFindFileData,
            FINDEX_SEARCH_OPS fSearchOp,
            IntPtr lpSearchFilter,
            int dwAdditionalFlags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool FindNextFileW(IntPtr hFindFile, out WIN32_FIND_DATA lpFindFileData);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool FindClose(IntPtr hFindFile);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern uint GetFileAttributesW(string lpFileName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool CreateDirectoryW(string lpPathName, IntPtr lpSecurityAttributes);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool MoveFileExW(string lpExistingFileName, string lpNewFileName, uint dwFlags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool DeleteFileW(string lpFileName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool RemoveDirectoryW(string lpPathName);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool SetFileTime(
            Microsoft.Win32.SafeHandles.SafeFileHandle hFile,
            ref System.Runtime.InteropServices.ComTypes.FILETIME lpCreationTime,
            IntPtr lpLastAccessTime,
            ref System.Runtime.InteropServices.ComTypes.FILETIME lpLastWriteTime);

        public static bool FileExistsSafe(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            if (path.Length < 255 && !path.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                try { return File.Exists(path); } catch { }
            }
            uint attrs = GetFileAttributesW(ToLongPath(path));
            return attrs != 0xFFFFFFFFu && (attrs & FILE_ATTRIBUTE_DIRECTORY) == 0;
        }

        public static bool DirectoryExistsSafe(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            if (path.Length < 245 && !path.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                try { return Directory.Exists(path); } catch { }
            }
            uint attrs = GetFileAttributesW(ToLongPath(path));
            return attrs != 0xFFFFFFFFu && (attrs & FILE_ATTRIBUTE_DIRECTORY) != 0;
        }

        public static bool TryGetFileMetaSafe(string path, out long length, out DateTime creationTime, out DateTime lastWriteTime)
        {
            length = 0; creationTime = DateTime.MinValue; lastWriteTime = DateTime.MinValue;
            if (string.IsNullOrWhiteSpace(path)) return false;
            if (path.Length < 255 && !path.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                try
                {
                    var fi = new FileInfo(path);
                    if (!fi.Exists) return false;
                    length = fi.Length;
                    creationTime = fi.CreationTime;
                    lastWriteTime = fi.LastWriteTime;
                    return true;
                }
                catch { }
            }
            WIN32_FIND_DATA fd;
            IntPtr h = FindFirstFileExW(ToLongPath(path), FINDEX_INFO_LEVELS.FindExInfoBasic, out fd, FINDEX_SEARCH_OPS.FindExSearchNameMatch, IntPtr.Zero, 0);
            if (h == INVALID_HANDLE_VALUE) return false;
            try
            {
                if ((fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0) return false;
                length = (((long)fd.nFileSizeHigh) << 32) | (uint)fd.nFileSizeLow;
                creationTime = FileTimeToDateTime(fd.ftCreationTime);
                lastWriteTime = FileTimeToDateTime(fd.ftLastWriteTime);
                return true;
            }
            finally { FindClose(h); }
        }

        public static void CreateDirectoryRecursiveSafe(string dirPath)
        {
            if (string.IsNullOrWhiteSpace(dirPath)) return;
            string clean = dirPath.TrimEnd('\\');
            if (DirectoryExistsSafe(clean)) return;
            if (clean.Length < 245 && !clean.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                try { Directory.CreateDirectory(clean); return; } catch (PathTooLongException) { }
            }
            string root = GetPathRootSafe(clean);
            string rem = clean.Length > root.Length ? clean.Substring(root.Length) : "";
            string[] parts = rem.Split(new char[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
            string cur = root.TrimEnd('\\');
            for (int i = 0; i < parts.Length; i++)
            {
                cur = cur + "\\" + parts[i];
                if (!DirectoryExistsSafe(cur))
                {
                    if (!CreateDirectoryW(ToLongPath(cur), IntPtr.Zero))
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (err != 183) // ERROR_ALREADY_EXISTS
                            throw new IOException("Impossible de créer le dossier (Win32 " + err + ") : " + cur);
                    }
                }
            }
        }

        public static FileStream OpenWriteStreamSafe(string fullPath, int bufferSize)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) throw new ArgumentNullException("fullPath");
            if (fullPath.Length < 255 && !fullPath.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                try { return new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize); }
                catch (PathTooLongException) { }
            }
            // CREATE_NEW = 1, GENERIC_WRITE = 0x40000000
            var handle = CreateFileW(ToLongPath(fullPath), 0x40000000u, 0u, IntPtr.Zero, 1u, 0x00000080u, IntPtr.Zero);
            if (handle == null || handle.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                if (handle != null) handle.Dispose();
                throw new IOException("Impossible de créer le fichier cible (Win32 " + err + ") : " + fullPath);
            }
            return new FileStream(handle, FileAccess.Write, bufferSize);
        }

        public static bool MoveFileSafe(string srcPath, string dstPath)
        {
            if (srcPath.Length < 255 && dstPath.Length < 255 && !srcPath.StartsWith(@"\\?\", StringComparison.Ordinal) && !dstPath.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                try { File.Move(srcPath, dstPath); return true; }
                catch (PathTooLongException) { }
            }
            return MoveFileExW(ToLongPath(srcPath), ToLongPath(dstPath), 0u);
        }

        public static void DeleteFileSafe(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            if (path.Length < 255 && !path.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                try { if (File.Exists(path)) File.Delete(path); return; }
                catch (PathTooLongException) { }
            }
            if (!DeleteFileW(ToLongPath(path)))
            {
                int err = Marshal.GetLastWin32Error();
                if (err != 2 && err != 3) throw new IOException("Impossible de supprimer le fichier source (Win32 " + err + ") : " + path);
            }
        }

        public static void SetFileTimesSafe(string path, DateTime creationTime, DateTime lastWriteTime)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            if (path.Length < 255 && !path.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                try
                {
                    if (creationTime > DateTime.MinValue) File.SetCreationTime(path, creationTime);
                    if (lastWriteTime > DateTime.MinValue) File.SetLastWriteTime(path, lastWriteTime);
                    return;
                }
                catch { }
            }
            try
            {
                // FILE_WRITE_ATTRIBUTES = 0x0100, OPEN_EXISTING = 3
                using (var h = CreateFileW(ToLongPath(path), 0x0100u, 0x00000007u, IntPtr.Zero, 3u, 0x00000080u, IntPtr.Zero))
                {
                    if (h != null && !h.IsInvalid)
                    {
                        DateTime c = creationTime > DateTime.MinValue ? creationTime : lastWriteTime;
                        DateTime w = lastWriteTime > DateTime.MinValue ? lastWriteTime : creationTime;
                        if (c > DateTime.MinValue && w > DateTime.MinValue)
                        {
                            long cft = c.ToFileTime();
                            long wft = w.ToFileTime();
                            var ftC = new System.Runtime.InteropServices.ComTypes.FILETIME { dwLowDateTime = (int)(cft & 0xFFFFFFFFL), dwHighDateTime = (int)(cft >> 32) };
                            var ftW = new System.Runtime.InteropServices.ComTypes.FILETIME { dwLowDateTime = (int)(wft & 0xFFFFFFFFL), dwHighDateTime = (int)(wft >> 32) };
                            SetFileTime(h, ref ftC, IntPtr.Zero, ref ftW);
                        }
                    }
                }
            }
            catch { }
        }

        public static bool IsDirectoryEmptySafe(string dirPath)
        {
            if (string.IsNullOrWhiteSpace(dirPath) || !DirectoryExistsSafe(dirPath)) return false;
            string pat = ToLongPath(dirPath.TrimEnd('\\') + "\\") + "*";
            WIN32_FIND_DATA fd;
            IntPtr h = FindFirstFileExW(pat, FINDEX_INFO_LEVELS.FindExInfoBasic, out fd, FINDEX_SEARCH_OPS.FindExSearchNameMatch, IntPtr.Zero, 0);
            if (h == INVALID_HANDLE_VALUE) return false;
            try
            {
                do
                {
                    if (fd.cFileName != "." && fd.cFileName != "..") return false;
                } while (FindNextFileW(h, out fd));
                return true;
            }
            finally { FindClose(h); }
        }

        public static void RemoveDirectoryIfEmptySafe(string dirPath)
        {
            if (string.IsNullOrWhiteSpace(dirPath)) return;
            try
            {
                if (!IsDirectoryEmptySafe(dirPath)) return;
                if (dirPath.Length < 245 && !dirPath.StartsWith(@"\\?\", StringComparison.Ordinal))
                {
                    try { Directory.Delete(dirPath, false); return; }
                    catch (PathTooLongException) { }
                }
                RemoveDirectoryW(ToLongPath(dirPath));
            }
            catch { }
        }

        public static string GetPathRootSafe(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            string p = path.Replace('/', '\\');
            if (p.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) p = @"\\" + p.Substring(8);
            else if (p.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase)) p = p.Substring(4);
            if (p.Length >= 2 && p[1] == ':') return p.Substring(0, 2) + "\\";
            if (p.StartsWith(@"\\", StringComparison.Ordinal))
            {
                int i1 = p.IndexOf('\\', 2);
                if (i1 > 2)
                {
                    int i2 = p.IndexOf('\\', i1 + 1);
                    return i2 > i1 ? p.Substring(0, i2 + 1) : (p + "\\");
                }
            }
            return "";
        }

        public static string GetParentPathSafe(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            string p = path.TrimEnd('\\', '/');
            int idx = p.LastIndexOfAny(new char[] { '\\', '/' });
            if (idx <= 0) return "";
            if (idx == 2 && p.Length >= 2 && p[1] == ':') return p.Substring(0, 3);
            return p.Substring(0, idx);
        }

        public static string GetFileNameSafeStr(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            string p = path.TrimEnd('\\', '/');
            int idx = p.LastIndexOfAny(new char[] { '\\', '/' });
            return (idx >= 0 && idx + 1 < p.Length) ? p.Substring(idx + 1) : p;
        }

        public static string CombinePathSafe(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a)) return b ?? "";
            if (string.IsNullOrWhiteSpace(b)) return a;
            return a.TrimEnd('\\', '/') + "\\" + b.TrimStart('\\', '/');
        }

        public static FileStream OpenReadStreamSafe(string fullPath, int bufferSize)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return null;
            if (fullPath.Length < 255 && !fullPath.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                try
                {
                    return new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize, FileOptions.SequentialScan);
                }
                catch (PathTooLongException) { }
            }
            var handle = CreateFileW(ToLongPath(fullPath), 0x80000000u, 0x00000007u, IntPtr.Zero, 3u, 0x08000000u, IntPtr.Zero);
            if (handle == null || handle.IsInvalid)
            {
                if (handle != null) handle.Dispose();
                return null;
            }
            return new FileStream(handle, FileAccess.Read, bufferSize);
        }

        public static bool IsCloudReparseTag(uint tag)
        {
            // Cloud Files API (OneDrive / SharePoint Files On-Demand) : IO_REPARSE_TAG_CLOUD* (0x9000001A..0x9000F01A) et IO_REPARSE_TAG_ONEDRIVE (0x80000021)
            if (tag == 0x80000021u) return true;
            if ((tag & 0xFFFF0FFFu) == 0x9000001Au) return true;
            return false;
        }

        public static string ToLongPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
            if (path.StartsWith(@"\\", StringComparison.Ordinal))
                return @"\\?\UNC\" + path.Substring(2);
            return @"\\?\" + path;
        }

        public static DateTime FileTimeToDateTime(System.Runtime.InteropServices.ComTypes.FILETIME ft)
        {
            long hft = (((long)ft.dwHighDateTime) << 32) | (uint)ft.dwLowDateTime;
            if (hft <= 0) return DateTime.MinValue;
            try { return DateTime.FromFileTime(hft); }
            catch { return DateTime.MinValue; }
        }
    }

    // =========================================================================
    // UTILITAIRES URL & SESSION SHAREPOINT (API REST SSO)
}
