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
    public class ExclusionEngine
    {
        private readonly HashSet<string> _exactNames;
        private readonly List<string> _pathPatterns;
        private readonly List<System.Text.RegularExpressions.Regex> _wildcardRegexes;

        public ExclusionEngine(IEnumerable<string> rawRules)
        {
            _exactNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _pathPatterns = new List<string>();
            _wildcardRegexes = new List<System.Text.RegularExpressions.Regex>();

            if (rawRules == null) return;

            foreach (var raw in rawRules)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string rule = raw.Trim().Trim('"');
                if (string.IsNullOrEmpty(rule)) continue;

                string norm = rule.Replace('/', '\\');

                if (norm.Contains("*") || norm.Contains("?"))
                {
                    if (norm.Contains("\\"))
                    {
                        string escPath = WildcardToRegexPattern(norm);
                        _wildcardRegexes.Add(new System.Text.RegularExpressions.Regex(
                            escPath,
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled));
                    }
                    else
                    {
                        string escName = "^" + WildcardToRegexPattern(norm) + "$";
                        _wildcardRegexes.Add(new System.Text.RegularExpressions.Regex(
                            escName,
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled));
                    }
                }
                else if (norm.Contains("\\") || norm.Contains(":"))
                {
                    _pathPatterns.Add(norm.TrimEnd('\\'));
                }
                else
                {
                    _exactNames.Add(norm);
                }
            }
        }

        private static string WildcardToRegexPattern(string pattern)
        {
            var sb = new System.Text.StringBuilder(pattern.Length + 8);
            foreach (char ch in pattern)
            {
                if (ch == '*') sb.Append(".*");
                else if (ch == '?') sb.Append('.');
                else sb.Append(System.Text.RegularExpressions.Regex.Escape(ch.ToString()));
            }
            return sb.ToString();
        }

        public bool IsFolderExcluded(string folderName, string fullPath, string rootPath)
        {
            if (_exactNames.Count == 0 && _pathPatterns.Count == 0 && _wildcardRegexes.Count == 0)
                return false;

            if (!string.IsNullOrEmpty(folderName) && _exactNames.Contains(folderName))
                return true;

            string normFull = (fullPath != null ? fullPath : "").Replace('/', '\\').TrimEnd('\\');
            string normRoot = (rootPath != null ? rootPath : "").Replace('/', '\\').TrimEnd('\\');
            string relPath = "";
            if (!string.IsNullOrEmpty(normRoot) && normFull.Length > normRoot.Length &&
                normFull.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase))
            {
                relPath = normFull.Substring(normRoot.Length).TrimStart('\\');
            }

            for (int i = 0; i < _pathPatterns.Count; i++)
            {
                string pat = _pathPatterns[i];
                if (string.Equals(normFull, pat, StringComparison.OrdinalIgnoreCase)) return true;
                if (!string.IsNullOrEmpty(relPath) && string.Equals(relPath, pat, StringComparison.OrdinalIgnoreCase)) return true;
                if (pat.StartsWith("\\"))
                {
                    if (normFull.IndexOf(pat, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                }
            }

            for (int i = 0; i < _wildcardRegexes.Count; i++)
            {
                var rx = _wildcardRegexes[i];
                if (!string.IsNullOrEmpty(folderName) && rx.IsMatch(folderName)) return true;
                if (!string.IsNullOrEmpty(normFull) && rx.IsMatch(normFull)) return true;
                if (!string.IsNullOrEmpty(relPath) && rx.IsMatch(relPath)) return true;
            }

            return false;
        }
    }

    // =========================================================================
    // SCANNER PARALLÈLE WIN32 (1 SEULE PASSE PAR DOSSIER, SANS ACL SUR SMB)
    // =========================================================================
    public class Scanner
    {
        public const int MaxFilesLimit = 2500000;
        private int _scannedFiles = 0;
        private int _scannedFolders = 0;
        private volatile string _currentPath = "";
        private volatile bool _hitLimit = false;
        private int _excludedFolders = 0;
        private FolderNode _liveRoot = null;
        private ExclusionEngine _exclusionEngine = null;
        private string _rootPathCanonical = "";
        private readonly ManualResetEventSlim _pauseEvent = new ManualResetEventSlim(true);

        public int ScannedFiles { get { return _scannedFiles; } }
        public int ScannedFolders { get { return _scannedFolders; } }
        public int ExcludedFolders { get { return _excludedFolders; } }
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

        private static string GetOwnerSafe(string path, bool isDir)
        {
            try
            {
                var sid = isDir
                    ? new DirectoryInfo(path).GetAccessControl().GetOwner(typeof(NTAccount))
                    : new FileInfo(path).GetAccessControl().GetOwner(typeof(NTAccount));
                return sid != null ? StringPool.InternOwner(sid.Value) : "Inconnu";
            }
            catch { return "Inconnu"; }
        }

        public FolderNode PrepareRoot(string rootPath)
        {
            _excludedFolders = 0;
            var dirInfo = new DirectoryInfo(rootPath);
            _rootPathCanonical = dirInfo.FullName;
            _liveRoot = new FolderNode
            {
                Name = string.IsNullOrEmpty(dirInfo.Name) ? dirInfo.FullName : dirInfo.Name,
                FullPath = dirInfo.FullName,
                LastWriteTime = dirInfo.LastWriteTime,
                LastAccessTime = dirInfo.LastAccessTime,
                Owner = GetOwnerSafe(dirInfo.FullName, true),
                PercentOfParent = 100.0,
                IsScanning = true,
                IsExpanded = true,
                IsSelected = true
            };
            return _liveRoot;
        }

        /// <summary>
        /// Options d'énumération .NET 8 modernes (sans erreur sur dossiers inaccessibles,
        /// exclusion des reparse points et tampon 64 Ko) pour énumérations managées rapides.
        /// </summary>
        public static EnumerationOptions CreateModernEnumerationOptions() => new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            ReturnSpecialDirectories = false,
            AttributesToSkip = FileAttributes.ReparsePoint,
            BufferSize = 65536
        };

        public Task<ScanResult> StartScanAsync(string rootPath, CancellationToken token)
        {
            if (_liveRoot == null) PrepareRoot(rootPath);
            return Task.Run(() => Scan(rootPath, token));
        }

        public ScanResult Scan(string rootPath, CancellationToken token)
        {
            _scannedFiles = 0;
            _scannedFolders = 0;
            _hitLimit = false;
            _pauseEvent.Set();

            var result = new ScanResult();
            if (_liveRoot == null) PrepareRoot(rootPath);
            result.Root = _liveRoot;

            var allFilesBag = new ConcurrentBag<FileItem>();
            var queue = new ConcurrentQueue<FolderNode>();
            queue.Enqueue(_liveRoot);

            int pendingWork = 1;
            int workerCount = Math.Min(8, Math.Max(4, Environment.ProcessorCount));
            var workers = new Task[workerCount];

            for (int i = 0; i < workerCount; i++)
            {
                workers[i] = Task.Run(() =>
                {
                    var spin = new SpinWait();
                    while (Volatile.Read(ref pendingWork) > 0 && !token.IsCancellationRequested && !_hitLimit)
                    {
                        if (!_pauseEvent.IsSet)
                        {
                            try { _pauseEvent.Wait(token); }
                            catch (OperationCanceledException) { break; }
                        }
                        if (token.IsCancellationRequested || _hitLimit) break;

                        FolderNode node;
                        if (queue.TryDequeue(out node))
                        {
                            try
                            {
                                ScanSingleDirectoryWin32(node, queue, ref pendingWork, allFilesBag, token);
                            }
                            finally
                            {
                                node.IsScanning = false;
                                Interlocked.Decrement(ref pendingWork);
                            }
                            spin.Reset();
                        }
                        else
                        {
                            spin.SpinOnce();
                        }
                    }
                });
            }

            Task.WaitAll(workers);

            result.AllFiles = allFilesBag.ToList();
            result.TotalFiles = _scannedFiles;
            result.TotalFolders = _scannedFolders;
            result.WasCancelled = token.IsCancellationRequested;
            result.HitFileLimit = _hitLimit;
            return result;
        }

        public static string FormatWin32AccessError(int win32Err)
        {
            if (win32Err == 5) return "Accès refusé — droits insuffisants (Win32 5)";
            if (win32Err == 65) return "Accès réseau refusé — droits insuffisants (Win32 65)";
            if (win32Err == 1314) return "Privilège requis non détenu (Win32 1314)";
            if (win32Err == 1326) return "Droits / authentification insuffisants (Win32 1326)";
            if (win32Err == 32 || win32Err == 33) return "Verrouillé par un autre processus (Win32 " + win32Err + ")";
            return "Impossible d'accéder (erreur Win32 " + win32Err + ")";
        }

        private void ScanSingleDirectoryWin32(
            FolderNode node,
            ConcurrentQueue<FolderNode> queue,
            ref int pendingWork,
            ConcurrentBag<FileItem> allFilesBag,
            CancellationToken token)
        {
            if (token.IsCancellationRequested || _hitLimit) return;

            node.IsScanning = true;
            _currentPath = node.FullPath;
            Interlocked.Increment(ref _scannedFolders);

            string basePath = node.FullPath;
            if (!basePath.EndsWith("\\", StringComparison.Ordinal)) basePath += "\\";
            string searchPattern = NativeWin32.ToLongPath(basePath) + "*";

            NativeWin32.WIN32_FIND_DATA findData;
            IntPtr handle = NativeWin32.FindFirstFileExW(
                searchPattern,
                NativeWin32.FINDEX_INFO_LEVELS.FindExInfoBasic,
                out findData,
                NativeWin32.FINDEX_SEARCH_OPS.FindExSearchNameMatch,
                IntPtr.Zero,
                NativeWin32.FIND_FIRST_EX_LARGE_FETCH);

            if (handle == NativeWin32.INVALID_HANDLE_VALUE)
            {
                int win32Err = Marshal.GetLastWin32Error();
                // 2 = ERROR_FILE_NOT_FOUND, 18 = ERROR_NO_MORE_FILES (dossier réellement vide)
                if (win32Err != 0 && win32Err != 2 && win32Err != 18)
                {
                    node.AccessDenied = true;
                    node.AccessDeniedWin32Error = win32Err;
                    node.AccessDeniedReason = FormatWin32AccessError(win32Err);
                }
                return;
            }

            long batchRaw = 0;
            long batchAlloc = 0;
            int batchFiles = 0;
            int batchFolders = 0;

            try
            {
                do
                {
                    if (!_pauseEvent.IsSet)
                    {
                        try { _pauseEvent.Wait(token); }
                        catch (OperationCanceledException) { break; }
                    }
                    if (token.IsCancellationRequested || _hitLimit) break;

                    string name = findData.cFileName;
                    if (name == "." || name == "..") continue;
                    if ((findData.dwFileAttributes & NativeWin32.FILE_ATTRIBUTE_REPARSE_POINT) != 0 &&
                        !NativeWin32.IsCloudReparseTag(findData.dwReserved0)) continue;

                    string fullPath = basePath + name;
                    DateTime lastWrite = NativeWin32.FileTimeToDateTime(findData.ftLastWriteTime);
                    DateTime lastAccess = NativeWin32.FileTimeToDateTime(findData.ftLastAccessTime);

                    if ((findData.dwFileAttributes & NativeWin32.FILE_ATTRIBUTE_DIRECTORY) != 0)
                    {
                        if (_exclusionEngine != null && _exclusionEngine.IsFolderExcluded(name, fullPath, _rootPathCanonical))
                        {
                            Interlocked.Increment(ref _excludedFolders);
                            continue;
                        }

                        var childNode = new FolderNode
                        {
                            Name = name,
                            FullPath = fullPath,
                            LastWriteTime = lastWrite,
                            LastAccessTime = lastAccess,
                            Owner = node.Owner,
                            Parent = node,
                            IsScanning = true
                        };

                        node.SubFolders.Add(childNode);
                        node.EnqueueChildForUi(childNode);
                        batchFolders++;

                        Interlocked.Increment(ref pendingWork);
                        queue.Enqueue(childNode);
                    }
                    else
                    {
                        int currentCount = Interlocked.Increment(ref _scannedFiles);
                        if (currentCount > MaxFilesLimit)
                        {
                            _hitLimit = true;
                            break;
                        }

                        long raw = (((long)findData.nFileSizeHigh) << 32) | (uint)findData.nFileSizeLow;
                        long alloc = CalcAllocated(raw);

                        int dotIdx = name.LastIndexOf('.');
                        string ext = (dotIdx >= 0 && dotIdx < name.Length - 1)
                            ? StringPool.InternExtension(name.Substring(dotIdx))
                            : "(sans ext.)";

                        var item = new FileItem
                        {
                            Name = name,
                            FullPath = fullPath,
                            Extension = ext,
                            RawSize = raw,
                            AllocatedSize = alloc,
                            LastWriteTime = lastWrite,
                            LastAccessTime = lastAccess,
                            Owner = node.Owner
                        };

                        node.DirectFiles.Add(item);
                        allFilesBag.Add(item);
                        node.DirectFilesRawSize += raw;
                        node.DirectFilesAllocatedSize += alloc;
                        node.DirectFilesCount++;

                        batchRaw += raw;
                        batchAlloc += alloc;
                        batchFiles++;

                        if (batchFiles >= 128)
                        {
                            node.AddSizeBubbleUp(batchRaw, batchAlloc, batchFiles, batchFolders);
                            batchRaw = 0; batchAlloc = 0; batchFiles = 0; batchFolders = 0;
                        }
                    }
                }
                while (NativeWin32.FindNextFileW(handle, out findData));

                if (!token.IsCancellationRequested && !_hitLimit)
                {
                    int nextErr = Marshal.GetLastWin32Error();
                    if (nextErr == 5 || nextErr == 65 || nextErr == 1314 || nextErr == 1326)
                    {
                        node.AccessDenied = true;
                        node.AccessDeniedWin32Error = nextErr;
                        node.AccessDeniedReason = FormatWin32AccessError(nextErr);
                    }
                }
            }
            finally
            {
                NativeWin32.FindClose(handle);
            }

            if (batchFiles > 0 || batchFolders > 0)
            {
                node.AddSizeBubbleUp(batchRaw, batchAlloc, batchFiles, batchFolders);
            }
        }
    }

}
