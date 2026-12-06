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
    public class ArchiveActionItem
    {
        public string SourcePath { get; set; }
        public string DestPath { get; set; }
        public long SizeBytes { get; set; }
        public bool Succeeded { get; set; }
        public string ErrorMessage { get; set; }
    }

    public class ArchiveActionResult
    {
        public string Mode { get; set; }
        public int SucceededCount { get; set; }
        public int ErrorCount { get; set; }
        public long ProcessedBytes { get; set; }
        public bool WasCancelled { get; set; }
        public string DestinationRoot { get; set; }
        public string ZipFilePath { get; set; }
        public string IndexHtmlPath { get; set; }
        public string IndexCsvPath { get; set; }
        public string ManifestCsvPath { get; set; }
        public string RestoreScriptPath { get; set; }
        public List<ArchiveActionItem> Items { get; set; }
        public ArchiveActionResult() { Items = new List<ArchiveActionItem>(); }
    }

    public class ArchiveActionJob
    {
        internal readonly CancellationTokenSource Cts = new CancellationTokenSource();
        internal int _totalFiles;
        internal int _processedFiles;
        internal int _succeededFiles;
        internal int _errorFiles;
        internal long _totalBytes;
        internal long _processedBytes;
        internal volatile string _currentFile = "";
        internal volatile string _phaseLabel = "Préparation...";
        internal object _procLock = new object();
        internal Process _activeProcess = null;

        public Task<ArchiveActionResult> TaskHandle { get; internal set; }
        public string Mode { get; internal set; }
        public int TotalFiles { get { return Volatile.Read(ref _totalFiles); } }
        public int ProcessedFiles { get { return Volatile.Read(ref _processedFiles); } }
        public int SucceededFiles { get { return Volatile.Read(ref _succeededFiles); } }
        public int ErrorFiles { get { return Volatile.Read(ref _errorFiles); } }
        public long TotalBytes { get { return Interlocked.Read(ref _totalBytes); } }
        public long ProcessedBytes { get { return Interlocked.Read(ref _processedBytes); } }
        public string CurrentFile { get { return _currentFile; } }
        public string PhaseLabel { get { return _phaseLabel; } }
        public bool IsCancellationRequested { get { return Cts.IsCancellationRequested; } }

        public double ProgressPercent
        {
            get
            {
                if (TaskHandle != null && TaskHandle.IsCompleted) return 100.0;
                long tb = Interlocked.Read(ref _totalBytes);
                long pb = Interlocked.Read(ref _processedBytes);
                int tf = Volatile.Read(ref _totalFiles);
                int pf = Volatile.Read(ref _processedFiles);
                if (tb > 0)
                {
                    double pct = ((double)pb / (double)tb) * 100.0;
                    if (pct < 0.0) pct = 0.0;
                    if (pct > 99.5) pct = 99.5;
                    return pct;
                }
                if (tf > 0)
                {
                    double pct = ((double)pf / (double)tf) * 100.0;
                    if (pct < 0.0) pct = 0.0;
                    if (pct > 99.5) pct = 99.5;
                    return pct;
                }
                return 0.0;
            }
        }

        public void Cancel()
        {
            try { Cts.Cancel(); } catch { }
            lock (_procLock)
            {
                try
                {
                    if (_activeProcess != null && !_activeProcess.HasExited) _activeProcess.Kill();
                }
                catch { }
            }
        }
    }

    public static class ArchiveActionEngine
    {
        private const int StreamBufferSize = 1048576; // 1 Mo pour débit optimal SSD/SMB

        private static readonly HashSet<string> AlreadyCompressedExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".zip", ".7z", ".rar", ".gz", ".bz2", ".xz", ".cab", ".zst",
            ".jpg", ".jpeg", ".png", ".gif", ".webp", ".heic", ".avif",
            ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".m4v",
            ".mp3", ".aac", ".m4a", ".ogg", ".opus", ".flac", ".wma",
            ".pdf", ".docx", ".xlsx", ".pptx", ".odt", ".ods", ".odp",
            ".iso", ".msi", ".nupkg", ".apk", ".jar", ".epub", ".whl"
        };

        private static string CsvEscape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "\"\"";
            string v = s.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
            string trimmed = v.TrimStart(' ');
            bool danger = (v.Length > 0 && (v[0] == '=' || v[0] == '+' || v[0] == '-' || v[0] == '@' || v[0] == '\t'))
                || (trimmed.Length > 0 && (trimmed[0] == '=' || trimmed[0] == '+' || trimmed[0] == '-' || trimmed[0] == '@' || trimmed[0] == '\t'));
            if (danger) v = "'" + v;
            return "\"" + v.Replace("\"", "\"\"") + "\"";
        }

        private static string BuildSafeRelativePath(string sourcePath, string scanRootPath, bool preserveTree)
        {
            string fullSrc = (sourcePath ?? "").Trim().Replace('/', '\\');
            if (fullSrc.Length < 255 && !fullSrc.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                try { fullSrc = Path.GetFullPath(fullSrc); } catch { }
            }
            if (!preserveTree)
            {
                string fn = NativeWin32.GetFileNameSafeStr(fullSrc);
                return string.IsNullOrEmpty(fn) ? "fichier" : fn;
            }
            string rel = "";
            if (!string.IsNullOrWhiteSpace(scanRootPath))
            {
                string fullRoot = scanRootPath.Trim().Replace('/', '\\').TrimEnd('\\') + "\\";
                if (fullRoot.Length < 255 && !fullRoot.StartsWith(@"\\?\", StringComparison.Ordinal))
                {
                    try { fullRoot = Path.GetFullPath(scanRootPath).TrimEnd('\\') + "\\"; } catch { }
                }
                if (fullSrc.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                {
                    rel = fullSrc.Substring(fullRoot.Length);
                }
            }
            if (string.IsNullOrEmpty(rel))
            {
                string root = NativeWin32.GetPathRootSafe(fullSrc);
                rel = fullSrc.Length > root.Length ? fullSrc.Substring(root.Length).TrimStart('\\', '/') : NativeWin32.GetFileNameSafeStr(fullSrc);
            }
            // Nettoie tout segment dangereux (anti-traversée)
            string[] segs = rel.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            var clean = new List<string>();
            for (int i = 0; i < segs.Length; i++)
            {
                if (segs[i] == "." || segs[i] == "..") continue;
                clean.Add(segs[i]);
            }
            if (clean.Count == 0) clean.Add(NativeWin32.GetFileNameSafeStr(fullSrc));
            return string.Join("\\", clean.ToArray());
        }

        private static string GetUniqueDestPath(string desiredPath, HashSet<string> reservedPaths)
        {
            if (!NativeWin32.FileExistsSafe(desiredPath) && (reservedPaths == null || reservedPaths.Add(desiredPath))) return desiredPath;
            string dir = NativeWin32.GetParentPathSafe(desiredPath);
            string fn = NativeWin32.GetFileNameSafeStr(desiredPath);
            int dot = fn.LastIndexOf('.');
            string baseName = (dot > 0) ? fn.Substring(0, dot) : fn;
            string ext = (dot > 0) ? fn.Substring(dot) : "";
            for (int i = 1; i < 10000; i++)
            {
                string cand = NativeWin32.CombinePathSafe(dir, baseName + "_" + i + ext);
                if (!NativeWin32.FileExistsSafe(cand) && (reservedPaths == null || reservedPaths.Add(cand))) return cand;
            }
            string fb = NativeWin32.CombinePathSafe(dir, baseName + "_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ext);
            if (reservedPaths != null) reservedPaths.Add(fb);
            return fb;
        }

        private static string GetUniqueZipEntryName(string desiredEntry, HashSet<string> usedEntries)
        {
            string norm = desiredEntry.Replace('\\', '/').TrimStart('/');
            if (usedEntries.Add(norm)) return norm;
            int slash = norm.LastIndexOf('/');
            string dirPart = slash >= 0 ? norm.Substring(0, slash + 1) : "";
            string filePart = slash >= 0 ? norm.Substring(slash + 1) : norm;
            string baseName = Path.GetFileNameWithoutExtension(filePart);
            string ext = Path.GetExtension(filePart);
            for (int i = 1; i < 10000; i++)
            {
                string cand = dirPart + baseName + "_" + i + ext;
                if (usedEntries.Add(cand)) return cand;
            }
            string fallback = dirPart + baseName + "_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ext;
            usedEntries.Add(fallback);
            return fallback;
        }

        private static void CopyStreamVerified(string srcPath, string destPath, long expectedSize, ArchiveActionJob job, CancellationToken ct)
        {
            byte[] buf = new byte[StreamBufferSize];
            bool completed = false;
            try
            {
                using (var srcStream = NativeWin32.OpenReadStreamSafe(srcPath, StreamBufferSize))
                {
                    if (srcStream == null) throw new IOException("Impossible d'ouvrir le fichier source : " + srcPath);
                    using (var dstStream = NativeWin32.OpenWriteStreamSafe(destPath, StreamBufferSize))
                    {
                        int read;
                        while ((read = srcStream.Read(buf, 0, buf.Length)) > 0)
                        {
                            ct.ThrowIfCancellationRequested();
                            dstStream.Write(buf, 0, read);
                            if (job != null) Interlocked.Add(ref job._processedBytes, read);
                        }
                        dstStream.Flush();
                    }
                }
                long copiedLen; DateTime cDt, wDt;
                if (!NativeWin32.TryGetFileMetaSafe(destPath, out copiedLen, out cDt, out wDt) || copiedLen != expectedSize)
                {
                    throw new IOException("Vérification de taille échouée après copie vers l'archive.");
                }
                completed = true;
            }
            finally
            {
                if (!completed)
                {
                    try { NativeWin32.DeleteFileSafe(destPath); } catch { }
                }
            }
        }

        public static int RemovePathsFromTree(FolderNode root, HashSet<string> removedPaths)
        {
            if (root == null || removedPaths == null || removedPaths.Count == 0) return 0;
            int removedCount = 0;
            var stack = new Stack<FolderNode>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                var direct = n.DirectFiles;
                if (direct != null && direct.Count > 0)
                {
                    long dRaw = 0;
                    long dAlloc = 0;
                    int dFiles = 0;
                    for (int i = direct.Count - 1; i >= 0; i--)
                    {
                        var f = direct[i];
                        if (removedPaths.Contains(f.FullPath))
                        {
                            dRaw += f.RawSize;
                            dAlloc += f.AllocatedSize;
                            dFiles++;
                            direct.RemoveAt(i);
                        }
                    }
                    if (dFiles > 0)
                    {
                        n.DirectFilesRawSize = Math.Max(0L, n.DirectFilesRawSize - dRaw);
                        n.DirectFilesAllocatedSize = Math.Max(0L, n.DirectFilesAllocatedSize - dAlloc);
                        n.DirectFilesCount = Math.Max(0, n.DirectFilesCount - dFiles);
                        n.AddSizeBubbleUp(-dRaw, -dAlloc, -dFiles, 0);
                        removedCount += dFiles;
                    }
                }
                if (!n.IsVirtualFilesNode && n.SubFolders != null)
                {
                    for (int i = 0; i < n.SubFolders.Count; i++) stack.Push(n.SubFolders[i]);
                }
            }
            return removedCount;
        }

        public static ArchiveActionJob StartArchive(
            List<string> sourceFiles,
            string scanRootPath,
            string destRootDir,
            string mode,
            bool preserveTree,
            bool generateManifest)
        {
            return StartArchive(sourceFiles, scanRootPath, destRootDir, mode, preserveTree, generateManifest, false, "", false);
        }

        public static ArchiveActionJob StartArchive(
            List<string> sourceFiles,
            string scanRootPath,
            string destRootDir,
            string mode,
            bool preserveTree,
            bool generateManifest,
            bool generateIndexHtml,
            string indexSourceLabel,
            bool isEnglish)
        {
            string cleanMode = string.IsNullOrWhiteSpace(mode) ? "Move" : mode.Trim();
            if (!string.Equals(cleanMode, "Move", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(cleanMode, "Copy", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(cleanMode, "Zip", StringComparison.OrdinalIgnoreCase))
            {
                cleanMode = "Move";
            }

            var job = new ArchiveActionJob { Mode = cleanMode };
            var filesCopy = sourceFiles != null ? new List<string>(sourceFiles) : new List<string>();
            job._totalFiles = filesCopy.Count;

            job.TaskHandle = Task.Run(() => RunArchiveCore(filesCopy, scanRootPath, destRootDir, cleanMode, preserveTree, generateManifest, generateIndexHtml, indexSourceLabel, isEnglish, job));
            return job;
        }

        public static ArchiveActionJob StartAzureIndexOnly(
            List<string> selectedFolders,
            List<string> selectedFiles,
            string scanRootPath,
            string outputDir,
            string indexSourceLabel,
            bool isEnglish,
            string customIndexPrefix = "index",
            FolderNode activeTreeRoot = null)
        {
            var job = new ArchiveActionJob { Mode = "AzureIndexOnly" };
            var dirsCopy = selectedFolders != null ? new List<string>(selectedFolders) : new List<string>();
            var filesCopy = selectedFiles != null ? new List<string>(selectedFiles) : new List<string>();
            job._totalFiles = filesCopy.Count;
            job._phaseLabel = isEnglish
                ? "Indexing selected folders & files for Azure Storage (no copy, no ZIP)..."
                : "Indexation des dossiers et fichiers pour Azure Storage (sans copie, sans ZIP)...";

            job.TaskHandle = Task.Run(() => RunAzureIndexOnlyCore(dirsCopy, filesCopy, scanRootPath, outputDir, indexSourceLabel, isEnglish, customIndexPrefix, activeTreeRoot, job));
            return job;
        }

        private static string NormalizeDirPathKey(string p)
        {
            if (string.IsNullOrWhiteSpace(p)) return "";
            string s = p.Trim();
            if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return s.TrimEnd('/');
            // Preserve drive root "C:\"
            if (s.Length == 3 && s[1] == ':' && (s[2] == '\\' || s[2] == '/')) return s.Substring(0, 2) + "\\";
            if (s.Length == 2 && s[1] == ':') return s + "\\";
            return s.TrimEnd('\\', '/');
        }

        private static string GetParentDirSafe(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return "";
            if (fullPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || fullPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                int idx = fullPath.LastIndexOf('/');
                return idx > 8 ? fullPath.Substring(0, idx) : fullPath;
            }
            int bIdx = fullPath.LastIndexOf('\\');
            if (bIdx == 2 && fullPath[1] == ':') return fullPath.Substring(0, 3);
            if (bIdx > 0) return fullPath.Substring(0, bIdx);
            return "";
        }

        private static string GetFileNameSafe(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return "";
            int idx = fullPath.LastIndexOfAny(new char[] { '\\', '/' });
            return (idx >= 0 && idx < fullPath.Length - 1) ? fullPath.Substring(idx + 1) : fullPath;
        }

        private static List<AzureIndexedFile> EnumerateFolderFilesWin32(string rootDir, string selectionTypeLabel, CancellationToken ct)
        {
            var result = new List<AzureIndexedFile>();
            if (string.IsNullOrWhiteSpace(rootDir)) return result;
            var stack = new Stack<string>();
            stack.Push(rootDir);
            while (stack.Count > 0)
            {
                if (ct.IsCancellationRequested) break;
                string cur = stack.Pop();
                string basePath = cur.EndsWith("\\", StringComparison.Ordinal) ? cur : (cur + "\\");
                string pattern = NativeWin32.ToLongPath(basePath) + "*";
                NativeWin32.WIN32_FIND_DATA fd;
                IntPtr h = NativeWin32.FindFirstFileExW(
                    pattern,
                    NativeWin32.FINDEX_INFO_LEVELS.FindExInfoBasic,
                    out fd,
                    NativeWin32.FINDEX_SEARCH_OPS.FindExSearchNameMatch,
                    IntPtr.Zero,
                    NativeWin32.FIND_FIRST_EX_LARGE_FETCH);
                if (h == NativeWin32.INVALID_HANDLE_VALUE) continue;
                try
                {
                    do
                    {
                        if (ct.IsCancellationRequested) break;
                        string name = fd.cFileName;
                        if (name == "." || name == "..") continue;
                        if ((fd.dwFileAttributes & NativeWin32.FILE_ATTRIBUTE_REPARSE_POINT) != 0 &&
                            !NativeWin32.IsCloudReparseTag(fd.dwReserved0)) continue;

                        string fullPath = basePath + name;
                        if ((fd.dwFileAttributes & NativeWin32.FILE_ATTRIBUTE_DIRECTORY) != 0)
                        {
                            stack.Push(fullPath);
                        }
                        else
                        {
                            long sz = (((long)fd.nFileSizeHigh) << 32) | (uint)fd.nFileSizeLow;
                            DateTime lwt = NativeWin32.FileTimeToDateTime(fd.ftLastWriteTime);
                            DateTime lat = NativeWin32.FileTimeToDateTime(fd.ftLastAccessTime);
                            int dot = name.LastIndexOf('.');
                            string ext = (dot >= 0 && dot < name.Length - 1) ? name.Substring(dot).ToLowerInvariant() : "(sans)";
                            string parentCur = cur.Length > 3 ? cur.TrimEnd('\\') : cur;
                            result.Add(new AzureIndexedFile
                            {
                                SelectionType = selectionTypeLabel,
                                SourceFolder = rootDir,
                                ParentDir = parentCur,
                                Name = name,
                                RelPath = BuildAzureRelPath(fullPath, rootDir),
                                Extension = ext,
                                SizeBytes = sz,
                                ModStr = lwt.Year > 1900 ? lwt.ToString("yyyy-MM-dd HH:mm") : "",
                                AccStr = lat.Year > 1900 ? lat.ToString("yyyy-MM-dd") : "",
                                FullPath = fullPath
                            });
                        }
                    }
                    while (NativeWin32.FindNextFileW(h, out fd));
                }
                finally { NativeWin32.FindClose(h); }
            }
            return result;
        }

        private static bool TryGetSingleFileWin32(string fullPath, out long sizeBytes, out string modStr, out string accStr)
        {
            sizeBytes = 0; modStr = ""; accStr = "";
            if (string.IsNullOrWhiteSpace(fullPath)) return false;
            try
            {
                string lp = NativeWin32.ToLongPath(fullPath);
                NativeWin32.WIN32_FIND_DATA fd;
                IntPtr h = NativeWin32.FindFirstFileExW(
                    lp,
                    NativeWin32.FINDEX_INFO_LEVELS.FindExInfoBasic,
                    out fd,
                    NativeWin32.FINDEX_SEARCH_OPS.FindExSearchNameMatch,
                    IntPtr.Zero,
                    0);
                if (h == NativeWin32.INVALID_HANDLE_VALUE) return false;
                try
                {
                    if ((fd.dwFileAttributes & NativeWin32.FILE_ATTRIBUTE_DIRECTORY) != 0) return false;
                    sizeBytes = (((long)fd.nFileSizeHigh) << 32) | (uint)fd.nFileSizeLow;
                    DateTime lwt = NativeWin32.FileTimeToDateTime(fd.ftLastWriteTime);
                    DateTime lat = NativeWin32.FileTimeToDateTime(fd.ftLastAccessTime);
                    modStr = lwt.Year > 1900 ? lwt.ToString("yyyy-MM-dd HH:mm") : "";
                    accStr = lat.Year > 1900 ? lat.ToString("yyyy-MM-dd") : "";
                    return true;
                }
                finally { NativeWin32.FindClose(h); }
            }
            catch { return false; }
        }

        private class AzureTransferTarget
        {
            public string Kind;        // "Folder" or "FilesGroup"
            public string TargetPath;  // Folder path
            public int FileCount;
            public long TotalBytes;
            public List<string> ExplicitFiles;
            public AzureTransferTarget() { ExplicitFiles = new List<string>(); }
        }

        private class AzureIndexedFile
        {
            public string SelectionType; // "Dossier" / "Fichier"
            public string SourceFolder;
            public string ParentDir;
            public string Name;
            public string RelPath;
            public string Extension;
            public long SizeBytes;
            public string ModStr;
            public string AccStr;
            public string FullPath;
        }

        private static string SafeCsvCell(string v)
        {
            string s = (v ?? "").Replace("\r", " ").Replace("\n", " ");
            string trimmed = s.TrimStart();
            if (trimmed.Length > 0)
            {
                char c = trimmed[0];
                if (c == '=' || c == '+' || c == '-' || c == '@' || c == '\t') s = "'" + s;
            }
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }

        private static string BuildAzureRelPath(string fullPath, string baseDir)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return "";
            if (!string.IsNullOrWhiteSpace(baseDir))
            {
                string b = baseDir.TrimEnd('\\', '/');
                if (fullPath.StartsWith(b + "\\", StringComparison.OrdinalIgnoreCase) || fullPath.StartsWith(b + "/", StringComparison.OrdinalIgnoreCase))
                    return fullPath.Substring(b.Length + 1).Replace('\\', '/');
            }
            return GetFileNameSafe(fullPath);
        }

        private static string ToFileUriHref(string windowsPath)
        {
            if (string.IsNullOrWhiteSpace(windowsPath)) return "";
            if (windowsPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || windowsPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                return windowsPath;
            try
            {
                string full = Path.GetFullPath(windowsPath);
                Uri u;
                if (Uri.TryCreate(full, UriKind.Absolute, out u)) return u.AbsoluteUri;
            }
            catch { }
            string norm = windowsPath.Replace('\\', '/');
            if (norm.StartsWith("//")) return "file:" + norm;
            return "file:///" + norm.TrimStart('/');
        }

        private static string WriteAzureIndexCsv(string outputCsvPath, List<AzureIndexedFile> indexedFiles, bool isEnglish)
        {
            string outFull = (outputCsvPath ?? "").Trim();
            if (outFull.Length < 245 && !outFull.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                try { outFull = Path.GetFullPath(outFull); } catch { }
            }
            string outDir = NativeWin32.GetParentPathSafe(outFull);
            if (!string.IsNullOrEmpty(outDir)) NativeWin32.CreateDirectoryRecursiveSafe(outDir);

            // Group cleanly by exact folder then filename so every folder & its files stay together in Excel
            var sorted = new List<AzureIndexedFile>(indexedFiles);
            sorted.Sort((a, b) =>
            {
                int c = StringComparer.OrdinalIgnoreCase.Compare(a.ParentDir ?? a.SourceFolder ?? "", b.ParentDir ?? b.SourceFolder ?? "");
                if (c != 0) return c;
                return StringComparer.OrdinalIgnoreCase.Compare(a.Name ?? "", b.Name ?? "");
            });

            var lines = new List<string>(sorted.Count + 1);
            lines.Add(isEnglish
                ? "SelectionType;BatchRoot;FolderPath;FileName;Extension;SizeBytes;ReadableSize;LastModified;LastAccessed;FullPath"
                : "TypeSelection;LotOrigine;DossierParent;NomFichier;Extension;TailleOctets;TailleLisible;ModifieLe;DernierAcces;CheminComplet");
            for (int i = 0; i < sorted.Count; i++)
            {
                var f = sorted[i];
                lines.Add(string.Join(";", new string[]
                {
                    SafeCsvCell(f.SelectionType),
                    SafeCsvCell(f.SourceFolder),
                    SafeCsvCell(!string.IsNullOrWhiteSpace(f.ParentDir) ? f.ParentDir : f.SourceFolder),
                    SafeCsvCell(f.Name),
                    SafeCsvCell(f.Extension),
                    f.SizeBytes.ToString(),
                    SafeCsvCell(FolderNode.FormatBytes(f.SizeBytes)),
                    SafeCsvCell(f.ModStr),
                    SafeCsvCell(f.AccStr),
                    SafeCsvCell(f.FullPath)
                }));
            }
            using (var fs = NativeWin32.OpenWriteStreamSafe(outFull, 65536))
            using (var sw = new StreamWriter(fs, new System.Text.UTF8Encoding(true)))
            {
                for (int i = 0; i < lines.Count; i++) sw.WriteLine(lines[i]);
            }
            return outFull;
        }

        private static string WriteAzureTransferReportHtml(
            string outputHtmlPath,
            string csvFileName,
            List<AzureTransferTarget> targets,
            List<AzureIndexedFile> indexedFiles,
            string batchName,
            string sourceLabel,
            bool isEnglish,
            string customSubtitle = null)
        {
            string outFull = (outputHtmlPath ?? "").Trim();
            if (outFull.Length < 245 && !outFull.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                try { outFull = Path.GetFullPath(outFull); } catch { }
            }
            string outDir = NativeWin32.GetParentPathSafe(outFull);
            if (!string.IsNullOrEmpty(outDir)) NativeWin32.CreateDirectoryRecursiveSafe(outDir);

            long totalBytes = 0;
            for (int i = 0; i < indexedFiles.Count; i++) totalBytes += indexedFiles[i].SizeBytes;
            int folderTargetsCount = 0;
            int fileGroupsCount = 0;
            int explicitFilesCount = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                if (targets[i].Kind == "Folder") folderTargetsCount++;
                else { fileGroupsCount++; explicitFilesCount += targets[i].FileCount; }
            }

            // Build JSON for targets (Checklist)
            var jsonTargets = new System.Text.StringBuilder();
            jsonTargets.Append("[");
            for (int i = 0; i < targets.Count; i++)
            {
                var t = targets[i];
                if (i > 0) jsonTargets.Append(",");
                jsonTargets.Append("{\"id\":");
                jsonTargets.Append(i);
                jsonTargets.Append(",\"k\":\"");
                jsonTargets.Append(JsonEsc(t.Kind));
                jsonTargets.Append("\",\"p\":\"");
                jsonTargets.Append(JsonEsc(t.TargetPath));
                jsonTargets.Append("\",\"u\":\"");
                jsonTargets.Append(JsonEsc(ToFileUriHref(t.TargetPath)));
                jsonTargets.Append("\",\"c\":");
                jsonTargets.Append(t.FileCount);
                jsonTargets.Append(",\"b\":");
                jsonTargets.Append(t.TotalBytes);
                jsonTargets.Append(",\"f\":[");
                int previewLim = Math.Min(t.ExplicitFiles.Count, 25);
                for (int j = 0; j < previewLim; j++)
                {
                    if (j > 0) jsonTargets.Append(",");
                    string fp = t.ExplicitFiles[j];
                    jsonTargets.Append("{\"n\":\"");
                    jsonTargets.Append(JsonEsc(GetFileNameSafe(fp)));
                    jsonTargets.Append("\",\"p\":\"");
                    jsonTargets.Append(JsonEsc(fp));
                    jsonTargets.Append("\"}");
                }
                jsonTargets.Append("]}");
            }
            jsonTargets.Append("]");

            // Build JSON for all indexed files:
            // [0]=name, [1]=exactParentDir, [2]=ext, [3]=sizeBytes, [4]=modStr, [5]=accStr, [6]=fullPath, [7]=selectionType, [8]=batchRoot
            var jsonFiles = new System.Text.StringBuilder();
            var allUniqueDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            jsonFiles.Append("[");
            for (int i = 0; i < indexedFiles.Count; i++)
            {
                var f = indexedFiles[i];
                string exactP = !string.IsNullOrWhiteSpace(f.ParentDir) ? f.ParentDir : (f.SourceFolder ?? "");
                if (!string.IsNullOrWhiteSpace(exactP)) allUniqueDirs.Add(exactP);
                if (i > 0) jsonFiles.Append(",");
                jsonFiles.Append("[\"");
                jsonFiles.Append(JsonEsc(f.Name));
                jsonFiles.Append("\",\"");
                jsonFiles.Append(JsonEsc(exactP));
                jsonFiles.Append("\",\"");
                jsonFiles.Append(JsonEsc(f.Extension));
                jsonFiles.Append("\",");
                jsonFiles.Append(f.SizeBytes);
                jsonFiles.Append(",\"");
                jsonFiles.Append(JsonEsc(f.ModStr));
                jsonFiles.Append("\",\"");
                jsonFiles.Append(JsonEsc(f.AccStr));
                jsonFiles.Append("\",\"");
                jsonFiles.Append(JsonEsc(f.FullPath));
                jsonFiles.Append("\",\"");
                jsonFiles.Append(JsonEsc(f.SelectionType));
                jsonFiles.Append("\",\"");
                jsonFiles.Append(JsonEsc(f.SourceFolder ?? exactP));
                jsonFiles.Append("\"]");
            }
            jsonFiles.Append("]");

            string nowStr = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            string title = isEnglish
                ? "TreeGauge — Interactive Azure Storage Transfer List & Archive Index"
                : "TreeGauge — Liste de transfert Azure Storage & Index complet d'archive";
            string sub = !string.IsNullOrWhiteSpace(customSubtitle)
                ? customSubtitle
                : (isEnglish
                    ? "No local copy, no ZIP created. Expand top-level folders below to pick the exact subfolders and files to copy into Azure Storage Explorer, inspect the full Index by Folder, and upload these lightweight HTML + CSV index files alongside your archives for offline search."
                    : "Aucune copie locale, aucun ZIP généré. Dépliez progressivement les dossiers ci-dessous pour sélectionner les dossiers et fichiers à copier dans Azure Storage Explorer, consultez l'Index complet par dossier et déposez ces fichiers légers (HTML + CSV) dans votre conteneur Azure pour retrouver vos fichiers hors ligne.");

            string selSummary = isEnglish
                ? (allUniqueDirs.Count.ToString("N0") + " folder(s) • " + indexedFiles.Count.ToString("N0") + " file(s)")
                : (allUniqueDirs.Count.ToString("N0") + " dossier(s) • " + indexedFiles.Count.ToString("N0") + " fichier(s)");

            var html = new System.Text.StringBuilder(jsonTargets.Length + jsonFiles.Length + 24576);
            html.AppendLine("<!DOCTYPE html>");
            html.AppendLine("<html lang=\"" + (isEnglish ? "en" : "fr") + "\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
            html.AppendLine("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'; connect-src 'none';\">");
            html.AppendLine("<title>" + HtmlEsc(title) + " — " + HtmlEsc(batchName) + "</title>");
            html.AppendLine("<style>");
            html.AppendLine(":root{--bg:#f8fafc;--card:#ffffff;--bd:#cbd5e1;--fg:#0f172a;--mut:#64748b;--acc:#2563eb;--accBg:#eff6ff;--ok:#059669;--okBg:#ecfdf5;--warn:#d97706;--warnBg:#fffbeb;--row:#f1f5f9;--inp:#ffffff;--doneRow:#ecfdf5}");
            html.AppendLine("body.dark{--bg:#0f172a;--card:#1e293b;--bd:#334155;--fg:#f1f5f9;--mut:#94a3b8;--acc:#3b82f6;--accBg:#172554;--ok:#10b981;--okBg:#064e3b;--warn:#f59e0b;--warnBg:#451a03;--row:#263348;--inp:#0f172a;--doneRow:#0d3328}");
            html.AppendLine("*{box-sizing:border-box}body{margin:0;padding:18px;font-family:'Segoe UI',system-ui,sans-serif;background:var(--bg);color:var(--fg);font-size:13px}");
            html.AppendLine(".wrap{max-width:1520px;margin:0 auto}");
            html.AppendLine(".card{background:var(--card);border:1px solid var(--bd);border-radius:10px;padding:14px 18px;margin-bottom:12px}");
            html.AppendLine(".top{display:flex;justify-content:space-between;align-items:flex-start;gap:12px;flex-wrap:wrap}");
            html.AppendLine("h1{margin:0 0 4px;font-size:18px;color:var(--acc)}.sub{color:var(--mut);font-size:12px;margin:0 0 11px;line-height:1.45}");
            html.AppendLine(".kpis{display:grid;grid-template-columns:repeat(auto-fit,minmax(190px,1fr));gap:9px}");
            html.AppendLine(".kpi{background:var(--bg);border:1px solid var(--bd);border-radius:8px;padding:8px 11px}.kpi .l{font-size:10.5px;color:var(--mut);text-transform:uppercase;letter-spacing:.4px}.kpi .v{font-size:13px;font-weight:700;margin-top:2px;word-break:break-all}");
            html.AppendLine(".guide{display:grid;grid-template-columns:repeat(auto-fit,minmax(260px,1fr));gap:10px;margin-top:10px}");
            html.AppendLine(".step{background:var(--accBg);border:1px solid var(--bd);border-left:4px solid var(--acc);border-radius:8px;padding:8px 12px;font-size:12px;line-height:1.4}.step b{display:block;margin-bottom:2px;color:var(--acc)}");
            html.AppendLine(".advice{background:var(--warnBg);border:1.5px solid var(--warn);border-left:5px solid var(--warn);border-radius:8px;padding:10px 14px;margin-top:10px;font-size:12.5px;line-height:1.45}.advice b{color:var(--warn);display:block;margin-bottom:2px}");
            html.AppendLine(".tabs{display:flex;gap:8px;flex-wrap:wrap;margin-bottom:12px}");
            html.AppendLine(".tabBtn{background:var(--card);color:var(--fg);border:1px solid var(--bd);border-radius:8px;padding:9px 15px;font-weight:700;font-size:13px;cursor:pointer}.tabBtn.active{background:var(--acc);color:#fff;border-color:var(--acc)}");
            html.AppendLine(".panel{display:none}.panel.active{display:block}");
            html.AppendLine(".progWrap{background:var(--card);border:1px solid var(--bd);border-radius:10px;padding:10px 14px;margin-bottom:10px}");
            html.AppendLine(".progHead{display:flex;justify-content:space-between;align-items:center;gap:10px;flex-wrap:wrap;margin-bottom:5px;font-weight:600;font-size:12.5px}");
            html.AppendLine(".progTrack{width:100%;height:10px;background:var(--row);border-radius:999px;overflow:hidden;border:1px solid var(--bd)}.progFill{height:100%;background:linear-gradient(90deg,#10b981,#059669);width:0%;transition:width .2s ease}");
            html.AppendLine(".selBanner{display:flex;align-items:center;justify-content:space-between;gap:10px;flex-wrap:wrap;background:var(--accBg);border:1px solid var(--acc);border-radius:10px;padding:10px 14px;margin-bottom:10px}");
            html.AppendLine(".selBanner b{color:var(--acc);font-size:13px}");
            html.AppendLine(".bar{display:flex;gap:8px;flex-wrap:wrap;align-items:center;background:var(--card);border:1px solid var(--bd);border-radius:10px;padding:9px 12px;margin-bottom:10px}");
            html.AppendLine("input[type=search],select{background:var(--inp);color:var(--fg);border:1px solid var(--bd);border-radius:6px;padding:6px 10px;font-size:12.5px}input[type=search]{flex:1;min-width:210px}");
            html.AppendLine("button,.btnLink{display:inline-flex;align-items:center;gap:4px;background:var(--card);color:var(--fg);border:1px solid var(--bd);border-radius:6px;padding:5px 10px;cursor:pointer;font-weight:600;font-size:12px;text-decoration:none;white-space:nowrap}button:hover,.btnLink:hover{border-color:var(--acc);color:var(--acc)}");
            html.AppendLine("button.pri{background:var(--acc);color:#fff;border-color:var(--acc)}button.pri:hover{opacity:.92;color:#fff}button.ok{background:var(--okBg);color:var(--ok);border-color:var(--ok)}button:disabled{opacity:.45;cursor:default}");
            html.AppendLine(".badge{display:inline-block;padding:2px 8px;border-radius:999px;font-size:11px;font-weight:700;white-space:nowrap}.bDir{background:var(--accBg);color:var(--acc)}.bFile{background:var(--okBg);color:var(--ok)}");
            html.AppendLine(".tblWrap{background:var(--card);border:1px solid var(--bd);border-radius:10px;overflow:auto;max-height:66vh}");
            html.AppendLine("table{width:100%;border-collapse:collapse}th,td{padding:7px 10px;text-align:left;border-bottom:1px solid var(--bd);vertical-align:middle}th{position:sticky;top:0;background:var(--card);cursor:pointer;user-select:none;font-size:11.5px;color:var(--mut);white-space:nowrap;z-index:2}th:hover{color:var(--acc)}tr:hover td{background:var(--row)}tr.done td{background:var(--doneRow)}");
            html.AppendLine(".treeCell{display:flex;align-items:center;gap:6px}");
            html.AppendLine(".twisty{display:inline-flex;align-items:center;justify-content:center;width:22px;height:22px;border-radius:5px;border:1px solid var(--bd);background:var(--bg);color:var(--fg);font-size:11px;font-weight:700;cursor:pointer;flex-shrink:0}.twisty:hover{border-color:var(--acc);color:var(--acc)}.twisty.empty{opacity:.25;cursor:default}");
            html.AppendLine(".dirLink{color:var(--acc);font-weight:700;cursor:pointer;text-decoration:none;font-family:Consolas,monospace;font-size:12.5px;word-break:break-all}.dirLink:hover{text-decoration:underline}");
            html.AppendLine(".mono{font-family:Consolas,monospace;font-size:12px;word-break:break-all}.num{text-align:right;white-space:nowrap;font-variant-numeric:tabular-nums}");
            html.AppendLine(".actBtns{display:flex;gap:5px;flex-wrap:wrap;align-items:center}");
            html.AppendLine(".dirCard{background:var(--card);border:1px solid var(--bd);border-radius:9px;margin-bottom:9px;overflow:hidden}");
            html.AppendLine(".dirCardHdr{display:flex;align-items:center;justify-content:space-between;gap:10px;flex-wrap:wrap;padding:9px 12px;background:var(--bg);cursor:pointer;user-select:none}.dirCardHdr:hover{background:var(--row)}");
            html.AppendLine(".dirCardBody{display:none;border-top:1px solid var(--bd);max-height:420px;overflow:auto}.dirCard.open .dirCardBody{display:block}");
            html.AppendLine(".pager{display:flex;align-items:center;justify-content:space-between;gap:8px;flex-wrap:wrap;margin-top:10px;background:var(--card);border:1px solid var(--bd);border-radius:8px;padding:8px 12px}.pbtns{display:flex;align-items:center;gap:6px}");
            html.AppendLine(".chkLbl{display:inline-flex;align-items:center;gap:5px;font-weight:600;font-size:12px;cursor:pointer;user-select:none}");
            html.AppendLine(".toast{position:fixed;bottom:18px;right:18px;background:#0f172a;color:#fff;padding:9px 14px;border-radius:8px;font-size:12.5px;font-weight:600;box-shadow:0 6px 20px rgba(0,0,0,.25);opacity:0;pointer-events:none;transition:opacity .18s;z-index:99}.toast.show{opacity:1}");
            html.AppendLine("</style></head><body><div class=\"wrap\">");

            // Header & KPIs & 3-Step Guide (without Blob Tier / Cool/Hot / rehydration)
            html.AppendLine("<div class=\"card\"><div class=\"top\"><div><h1>&#x2601;&#xFE0F; " + HtmlEsc(title) + "</h1><p class=\"sub\">" + HtmlEsc(sub) + "</p></div><button id=\"btnTheme\">&#x1F313; " + HtmlEsc(isEnglish ? "Light / Dark" : "Clair / Sombre") + "</button></div>");
            html.AppendLine("<div class=\"kpis\">");
            html.AppendLine("<div class=\"kpi\"><div class=\"l\">" + HtmlEsc(isEnglish ? "Archive batch" : "Lot d'archivage") + "</div><div class=\"v\">" + HtmlEsc(batchName) + "</div></div>");
            html.AppendLine("<div class=\"kpi\"><div class=\"l\">" + HtmlEsc(isEnglish ? "Generated on" : "Généré le") + "</div><div class=\"v\">" + HtmlEsc(nowStr) + "</div></div>");
            html.AppendLine("<div class=\"kpi\"><div class=\"l\">" + HtmlEsc(isEnglish ? "Scope" : "Périmètre indexé") + "</div><div class=\"v\">" + HtmlEsc(selSummary) + "</div></div>");
            html.AppendLine("<div class=\"kpi\"><div class=\"l\">" + HtmlEsc(isEnglish ? "Indexed files" : "Fichiers indexés") + "</div><div class=\"v\">" + indexedFiles.Count.ToString("N0") + "</div></div>");
            html.AppendLine("<div class=\"kpi\"><div class=\"l\">" + HtmlEsc(isEnglish ? "Total volume" : "Volume total") + "</div><div class=\"v\">" + HtmlEsc(FolderNode.FormatBytes(totalBytes)) + "</div></div>");
            html.AppendLine("<div class=\"kpi\"><div class=\"l\">" + HtmlEsc(isEnglish ? "Generated index files" : "Fichiers d'index créés") + "</div><div class=\"v mono\">" + HtmlEsc(NativeWin32.GetFileNameSafeStr(outFull)) + " &amp; " + HtmlEsc(csvFileName) + "</div></div>");
            html.AppendLine("</div>");

            html.AppendLine("<div class=\"guide\">");
            html.AppendLine("<div class=\"step\"><b>" + HtmlEsc(isEnglish ? "1. Expand folders & select what to archive" : "1. Dépliez les dossiers & sélectionnez à archiver") + "</b>" + HtmlEsc(isEnglish ? "Only top-level folders are shown first. Click any folder to progressively expand its subfolders and check exactly what you want to archive." : "Seuls les dossiers de 1er niveau s'affichent au départ. Cliquez sur un dossier pour déplier progressivement ses sous-dossiers et cochez exactement les éléments à archiver.") + "</div>");
            html.AppendLine("<div class=\"step\"><b>" + HtmlEsc(isEnglish ? "2. Copy directly into Azure Storage Explorer" : "2. Copiez directement vers Azure Storage Explorer") + "</b>" + HtmlEsc(isEnglish ? "Click « Copy path » (or « Copy selected paths »), paste in Azure Storage Explorer (« Upload Folder / Files ») or Windows Explorer (Win+R) and transfer into your Azure container." : "Cliquez sur « Copier chemin » (ou « Copier chemins sélectionnés »), collez dans Azure Storage Explorer (« Charger un dossier / des fichiers ») ou Win+R puis transférez dans votre conteneur Azure.") + "</div>");
            html.AppendLine("<div class=\"step\"><b>" + HtmlEsc(isEnglish ? "3. Upload HTML + CSV index & track progress" : "3. Déposez l'index (HTML + CSV) & suivez la copie") + "</b>" + HtmlEsc(isEnglish ? "Drop these 2 lightweight index files into your Azure container to consult all folders and files offline, and check « Copied » as each transfer completes." : "Déposez ces 2 fichiers légers (HTML + CSV) dans votre conteneur Azure pour consulter tous vos dossiers et fichiers hors ligne, et cochez « Copié » au fur et à mesure.") + "</div>");
            html.AppendLine("</div>");
            html.AppendLine("<div class=\"advice\"><b>&#x1F4A1; " + HtmlEsc(isEnglish ? "Archiving Best Practice — Preserve the original folder hierarchy" : "Conseil d'archivage — Conservez la même arborescence que les données d'origine") + "</b>" + HtmlEsc(isEnglish ? "When copying your folders and files into Azure Storage, keep the exact same folder / subfolder hierarchy as on your original storage. This ensures direct correspondence with this index and makes all future searches and restores much faster and easier." : "Lors de la copie vers Azure Storage, veillez à conserver exactement la même arborescence de dossiers et sous-dossiers que sur vos données d'origine afin de garantir la correspondance avec cet index et de faciliter grandement toutes vos recherches et restaurations futures.") + "</div>");
            html.AppendLine("</div>");

            // 3 TABS
            html.AppendLine("<div class=\"tabs\">");
            html.AppendLine("<button id=\"tabPlan\" class=\"tabBtn active\">&#x1F4CB; " + HtmlEsc(isEnglish ? "Folders & Files to Copy" : "Dossiers & Fichiers à copier") + "</button>");
            html.AppendLine("<button id=\"tabByDir\" class=\"tabBtn\">&#x1F5C2;&#xFE0F; " + HtmlEsc(isEnglish ? "Index by Folder (" + allUniqueDirs.Count.ToString("N0") + " folders & files)" : "Index par dossier (" + allUniqueDirs.Count.ToString("N0") + " dossiers & leurs fichiers)") + "</button>");
            html.AppendLine("<button id=\"tabIndex\" class=\"tabBtn\">&#x1F50D; " + HtmlEsc(isEnglish ? "Global File Index (" + indexedFiles.Count.ToString("N0") + ")" : "Index global des fichiers (" + indexedFiles.Count.ToString("N0") + ")") + "</button>");
            html.AppendLine("</div>");

            // =========================================================================
            // PANEL 1 : PROGRESSIVE TREEGRID (1ST LEVEL UNDER ROOT -> EXPAND ON CLICK)
            // =========================================================================
            html.AppendLine("<div id=\"pnlPlan\" class=\"panel active\">");
            html.AppendLine("<div class=\"progWrap\"><div class=\"progHead\"><span id=\"progTxt\">0 / 0</span><span id=\"progPct\">0 %</span></div><div class=\"progTrack\"><div id=\"progFill\" class=\"progFill\"></div></div></div>");
            html.AppendLine("<div class=\"selBanner\"><div><b id=\"selSummaryTxt\"></b><div id=\"selSubTxt\" style=\"font-size:11.5px;color:var(--mut);margin-top:2px\"></div></div>");
            html.AppendLine("<div class=\"actBtns\"><button id=\"btnCopySelPaths\" class=\"pri\">&#x1F4CB; " + HtmlEsc(isEnglish ? "Copy selected paths" : "Copier chemins sélectionnés") + "</button>");
            html.AppendLine("<button id=\"btnExportSelCsv\" class=\"ok\">&#x1F4E5; " + HtmlEsc(isEnglish ? "Export selection CSV" : "Exporter CSV sélection") + "</button>");
            html.AppendLine("<button id=\"btnSelAllGlobal\">&#x2611; " + HtmlEsc(isEnglish ? "Select all" : "Tout sélectionner") + "</button>");
            html.AppendLine("<button id=\"btnUnselectAllGlobal\">&#x2610; " + HtmlEsc(isEnglish ? "Unselect all" : "Tout désélectionner") + "</button></div></div>");

            // Filter & Collapse actions (no subfolder explorer toggle button)
            html.AppendLine("<div class=\"bar\">");
            html.AppendLine("<input id=\"qPlan\" type=\"search\" placeholder=\"" + HtmlEsc(isEnglish ? "Search a folder or file by name / path..." : "Rechercher un dossier ou un fichier par nom ou chemin...") + "\">");
            html.AppendLine("<select id=\"fPlanState\"><option value=\"all\">" + HtmlEsc(isEnglish ? "All items" : "Tous les éléments") + "</option><option value=\"selected\">" + HtmlEsc(isEnglish ? "Selected to archive" : "Sélectionnés à archiver") + "</option><option value=\"todo\">" + HtmlEsc(isEnglish ? "Pending Azure copy" : "Restant à copier") + "</option><option value=\"done\">" + HtmlEsc(isEnglish ? "Already copied" : "Déjà copiés") + "</option></select>");
            html.AppendLine("<button id=\"btnCollapseTree\">&#x1F4C1; " + HtmlEsc(isEnglish ? "Collapse all" : "Tout replier") + "</button>");
            html.AppendLine("<button id=\"btnResetDone\">&#x21BA; " + HtmlEsc(isEnglish ? "Reset copied status" : "Réinitialiser « Copié »") + "</button>");
            html.AppendLine("</div>");

            html.AppendLine("<div class=\"tblWrap\"><table><thead><tr>");
            html.AppendLine("<th style=\"width:72px\" title=\"" + HtmlEsc(isEnglish ? "Select folder, subfolder or file to archive" : "Sélectionner le dossier, sous-dossier ou fichier à archiver") + "\">" + HtmlEsc(isEnglish ? "Archive" : "Archiver") + "</th>");
            html.AppendLine("<th style=\"width:62px\" title=\"" + HtmlEsc(isEnglish ? "Mark as copied into Azure Storage" : "Marquer comme copié dans Azure Storage") + "\">" + HtmlEsc(isEnglish ? "Copied" : "Copié") + "</th>");
            html.AppendLine("<th style=\"width:110px\">" + HtmlEsc(isEnglish ? "Type" : "Type") + "</th>");
            html.AppendLine("<th>" + HtmlEsc(isEnglish ? "Folders & Files (click a folder to progressively expand subfolders)" : "Dossiers & Fichiers (cliquez sur un dossier pour déplier progressivement ses sous-dossiers)") + "</th>");
            html.AppendLine("<th class=\"num\" style=\"width:115px\">" + HtmlEsc(isEnglish ? "Files" : "Fichiers") + "</th>");
            html.AppendLine("<th class=\"num\" style=\"width:105px\">" + HtmlEsc(isEnglish ? "Volume" : "Volume") + "</th>");
            html.AppendLine("<th style=\"width:225px\">" + HtmlEsc(isEnglish ? "Quick actions" : "Actions rapides") + "</th>");
            html.AppendLine("</tr></thead><tbody id=\"tbPlan\"></tbody></table></div>");
            html.AppendLine("<div class=\"pager\"><div><select id=\"psPlan\"><option value=\"100\">100</option><option value=\"300\" selected>300</option><option value=\"1000\">1000</option><option value=\"0\">Tout / All</option></select></div>");
            html.AppendLine("<div class=\"pbtns\"><button id=\"ppFirst\">|&lt;</button><button id=\"ppPrev\">&lt;</button><span id=\"ppInfo\">Page 1 / 1</span><button id=\"ppNext\">&gt;</button><button id=\"ppLast\">&gt;|</button></div></div>");
            html.AppendLine("</div>");

            // =========================================================================
            // PANEL 2 : INDEX BY FOLDER (ALL FOLDERS WITH THEIR FILES)
            // =========================================================================
            html.AppendLine("<div id=\"pnlByDir\" class=\"panel\">");
            html.AppendLine("<div class=\"bar\">");
            html.AppendLine("<input id=\"qByDir\" type=\"search\" placeholder=\"" + HtmlEsc(isEnglish ? "Search folder path or filename inside any folder..." : "Rechercher un dossier ou un fichier dans tous les dossiers...") + "\">");
            html.AppendLine("<select id=\"sortByDir\"><option value=\"size\">" + HtmlEsc(isEnglish ? "Sort: Largest volume" : "Tri : Volume décroissant") + "</option><option value=\"path\">" + HtmlEsc(isEnglish ? "Sort: Path A → Z" : "Tri : Chemin A → Z") + "</option><option value=\"count\">" + HtmlEsc(isEnglish ? "Sort: Most files" : "Tri : Nb de fichiers") + "</option></select>");
            html.AppendLine("<label class=\"chkLbl\"><input id=\"chkByDirSelOnly\" type=\"checkbox\"> " + HtmlEsc(isEnglish ? "Selected only" : "Sélectionnés uniquement") + "</label>");
            html.AppendLine("<button id=\"btnExpandAllDirs\">&#x1F4C2; " + HtmlEsc(isEnglish ? "Expand page" : "Tout déplier (page)") + "</button>");
            html.AppendLine("<button id=\"btnCollapseAllDirs\">&#x1F4C1; " + HtmlEsc(isEnglish ? "Collapse all" : "Tout replier") + "</button>");
            html.AppendLine("<button id=\"btnExportByDirCsv\" class=\"pri\">&#x1F4E5; " + HtmlEsc(isEnglish ? "Export folders CSV" : "Exporter CSV par dossier") + "</button>");
            html.AppendLine("<span id=\"statByDir\" style=\"font-weight:600;color:var(--mut);margin-left:auto\"></span>");
            html.AppendLine("</div>");
            html.AppendLine("<div id=\"byDirList\"></div>");
            html.AppendLine("<div class=\"pager\"><div><select id=\"psByDir\"><option value=\"25\" selected>25 " + HtmlEsc(isEnglish ? "folders" : "dossiers") + "</option><option value=\"50\">50</option><option value=\"100\">100</option><option value=\"0\">Tout / All</option></select></div>");
            html.AppendLine("<div class=\"pbtns\"><button id=\"bdFirst\">|&lt;</button><button id=\"bdPrev\">&lt;</button><span id=\"bdInfo\">Page 1 / 1</span><button id=\"bdNext\">&gt;</button><button id=\"bdLast\">&gt;|</button></div></div>");
            html.AppendLine("</div>");

            // =========================================================================
            // PANEL 3 : GLOBAL SEARCHABLE FILE INDEX
            // =========================================================================
            html.AppendLine("<div id=\"pnlIndex\" class=\"panel\">");
            html.AppendLine("<div class=\"bar\">");
            html.AppendLine("<input id=\"qIdx\" type=\"search\" placeholder=\"" + HtmlEsc(isEnglish ? "Search filename, folder, extension, keywords..." : "Rechercher un nom, dossier, extension, mots-clés...") + "\">");
            html.AppendLine("<select id=\"extIdx\"><option value=\"\">" + HtmlEsc(isEnglish ? "All extensions" : "Toutes les extensions") + "</option></select>");
            html.AppendLine("<label class=\"chkLbl\"><input id=\"chkIdxSelOnly\" type=\"checkbox\"> " + HtmlEsc(isEnglish ? "Selected only" : "Sélectionnés uniquement") + "</label>");
            html.AppendLine("<button id=\"btnClearIdxFilter\">&#x2715; " + HtmlEsc(isEnglish ? "Clear" : "Effacer") + "</button>");
            html.AppendLine("<button id=\"btnExportFilteredCsv\" class=\"pri\">&#x1F4E5; " + HtmlEsc(isEnglish ? "Export filtered CSV" : "Exporter CSV filtré") + "</button>");
            html.AppendLine("<span id=\"statIdx\" style=\"font-weight:600;color:var(--mut);margin-left:auto\"></span>");
            html.AppendLine("</div>");
            html.AppendLine("<div class=\"tblWrap\"><table><thead><tr>");
            html.AppendLine("<th data-k=\"0\">" + HtmlEsc(isEnglish ? "File name" : "Nom du fichier") + "</th>");
            html.AppendLine("<th data-k=\"1\">" + HtmlEsc(isEnglish ? "Folder" : "Dossier") + "</th>");
            html.AppendLine("<th data-k=\"2\">" + HtmlEsc(isEnglish ? "Ext." : "Ext.") + "</th>");
            html.AppendLine("<th data-k=\"3\" class=\"num\">" + HtmlEsc(isEnglish ? "Size" : "Taille") + "</th>");
            html.AppendLine("<th data-k=\"4\">" + HtmlEsc(isEnglish ? "Modified" : "Modifié le") + "</th>");
            html.AppendLine("<th data-k=\"5\">" + HtmlEsc(isEnglish ? "Last access" : "Dernier accès") + "</th>");
            html.AppendLine("<th data-k=\"6\">" + HtmlEsc(isEnglish ? "Full source path" : "Emplacement source complet") + "</th>");
            html.AppendLine("<th style=\"width:75px\">" + HtmlEsc(isEnglish ? "Copy" : "Copier") + "</th>");
            html.AppendLine("</tr></thead><tbody id=\"tbIdx\"></tbody></table></div>");
            html.AppendLine("<div class=\"pager\"><div><select id=\"psIdx\"><option value=\"100\">100</option><option value=\"500\" selected>500</option><option value=\"2000\">2000</option><option value=\"0\">Tout / All</option></select></div>");
            html.AppendLine("<div class=\"pbtns\"><button id=\"pFirst\">|&lt;</button><button id=\"pPrev\">&lt;</button><span id=\"pInfo\">Page 1 / 1</span><button id=\"pNext\">&gt;</button><button id=\"pLast\">&gt;|</button></div></div>");
            html.AppendLine("</div>");

            // =========================================================================
            // INLINE OFFLINE JAVASCRIPT ENGINE (PROGRESSIVE TREEGRID + BY-FOLDER + GLOBAL)
            // =========================================================================
            html.AppendLine("</div><div id=\"toast\" class=\"toast\"></div><script>");
            html.Append("const TARGETS=");
            html.Append(jsonTargets.ToString());
            html.AppendLine(";");
            html.Append("const FILES=");
            html.Append(jsonFiles.ToString());
            html.AppendLine(";");
            html.AppendLine("const IS_EN=" + (isEnglish ? "true" : "false") + ";");
            html.AppendLine("const CSV_NAME='" + JsonEsc(csvFileName) + "';");
            html.AppendLine("const STORE_DONE='treegauge_az_done_" + JsonEsc(batchName) + "';");
            html.AppendLine("const STORE_SEL='treegauge_az_sel2_" + JsonEsc(batchName) + "';");
            html.AppendLine("function fmt(b){if(b>=1099511627776)return(b/1099511627776).toFixed(2)+(IS_EN?' TB':' To');if(b>=1073741824)return(b/1073741824).toFixed(2)+(IS_EN?' GB':' Go');if(b>=1048576)return(b/1048576).toFixed(2)+(IS_EN?' MB':' Mo');if(b>=1024)return(b/1024).toFixed(1)+(IS_EN?' KB':' Ko');return b+(IS_EN?' B':' o');}");
            html.AppendLine("function toHref(p){if(!p)return '#';if(/^https?:\\/\\//i.test(p))return p;const n=p.replace(/\\\\/g,'/');if(n.startsWith('//'))return 'file:'+encodeURI(n);return 'file:///'+encodeURI(n.replace(/^\\/+/, ''));}");
            html.AppendLine("let toastTm=null;function showToast(msg){const el=document.getElementById('toast');el.textContent=msg;el.classList.add('show');clearTimeout(toastTm);toastTm=setTimeout(()=>el.classList.remove('show'),2100);}");
            html.AppendLine("function copyText(txt,msg){if(navigator.clipboard&&navigator.clipboard.writeText){navigator.clipboard.writeText(txt).then(()=>showToast(msg)).catch(()=>fallbackCopy(txt,msg));}else fallbackCopy(txt,msg);}");
            html.AppendLine("function fallbackCopy(txt,msg){const ta=document.createElement('textarea');ta.value=txt;ta.style.position='fixed';ta.style.opacity='0';document.body.appendChild(ta);ta.select();try{document.execCommand('copy');showToast(msg);}catch(e){}document.body.removeChild(ta);}");
            html.AppendLine("function escCsv(v){let s=String(v==null?'':v).replace(/[\\r\\n]+/g,' ');if(/^[\\s]*[=+\\-@\\t]/.test(s))s=\"'\"+s;return '\"'+s.replace(/\"/g,'\"\"')+'\"';}");
            html.AppendLine("function downloadCsv(rows,fname){const lines=[IS_EN?'SelectionType;BatchRoot;FolderPath;FileName;Extension;SizeBytes;LastModified;LastAccessed;FullPath':'TypeSelection;LotOrigine;DossierParent;NomFichier;Extension;TailleOctets;ModifieLe;DernierAcces;CheminComplet'];for(let i=0;i<rows.length;i++){const r=rows[i];lines.push([escCsv(r[7]),escCsv(r[8]),escCsv(r[1]),escCsv(r[0]),escCsv(r[2]),r[3],escCsv(r[4]),escCsv(r[5]),escCsv(r[6])].join(';'));}const blob=new Blob(['\\uFEFF'+lines.join('\\r\\n')],{type:'text/csv;charset=utf-8;'});const a=document.createElement('a');a.href=URL.createObjectURL(blob);a.download=fname;a.click();}");

            // State: unchecked by default so user picks only the exact folders/subfolders/files to archive (restored from localStorage if saved)
            html.AppendLine("const fileSel=new Uint8Array(FILES.length);");
            html.AppendLine("try{const rawSel=localStorage.getItem(STORE_SEL);if(rawSel){const ck=JSON.parse(rawSel);if(Array.isArray(ck)){for(let i=0;i<ck.length;i++){const idx=ck[i];if(idx>=0&&idx<fileSel.length)fileSel[idx]=1;}}}}catch(e){}");
            html.AppendLine("function saveSel(){try{const ck=[];for(let i=0;i<fileSel.length;i++){if(fileSel[i])ck.push(i);}localStorage.setItem(STORE_SEL,JSON.stringify(ck));}catch(e){}}");
            html.AppendLine("let doneMap={};try{const rawD=localStorage.getItem(STORE_DONE);if(rawD)doneMap=JSON.parse(rawD)||{};}catch(e){}");
            html.AppendLine("function saveDone(){try{localStorage.setItem(STORE_DONE,JSON.stringify(doneMap));}catch(e){}}");

            // Build hierarchical folder tree in O(N) directly from TARGETS + FILES
            html.AppendLine("function normDir(p){if(!p)return '';if(/^https?:\\/\\//i.test(p))return p.replace(/\\/+$/,'');if(/^[A-Za-z]:[\\\\/]?$/.test(p))return p.slice(0,2)+'\\\\';return p.replace(/[\\\\/]+$/,'');}");
            html.AppendLine("const ROOT={id:'__ROOT__',name:'',path:'',parent:null,children:[],childMap:{},directFiles:[],totalFiles:0,totalBytes:0,selFiles:0,selBytes:0};");
            html.AppendLine("function getOrCreateRootChild(rootPath){const k=normDir(rootPath),kl=k.toLowerCase();if(ROOT.childMap[kl])return ROOT.childMap[kl];const nd={id:k,name:k,path:k,parent:ROOT,children:[],childMap:{},directFiles:[],totalFiles:0,totalBytes:0,selFiles:0,selBytes:0};ROOT.childMap[kl]=nd;ROOT.children.push(nd);return nd;}");
            html.AppendLine("for(let i=0;i<TARGETS.length;i++){if(TARGETS[i].p)getOrCreateRootChild(TARGETS[i].p);}");
            html.AppendLine("for(let i=0;i<FILES.length;i++){const r=FILES[i];const rootP=normDir(r[8]||r[1]);const exactP=normDir(r[1]||rootP);const isUrl=/^https?:\\/\\//i.test(rootP);const sep=isUrl?'/':'\\\\';const sepPfx=rootP.endsWith(sep)?rootP:(rootP+sep);");
            html.AppendLine("let cur=getOrCreateRootChild(rootP);");
            html.AppendLine("if(exactP.toLowerCase()!==rootP.toLowerCase()){let rel='';if(exactP.toLowerCase().startsWith(sepPfx.toLowerCase()))rel=exactP.slice(sepPfx.length);else if(exactP.toLowerCase().startsWith(rootP.toLowerCase()))rel=exactP.slice(rootP.length).replace(/^[\\\\/]+/,'');");
            html.AppendLine("if(rel){const parts=rel.split(/[\\\\/]+/).filter(Boolean);let acc=rootP;for(let p=0;p<parts.length;p++){const seg=parts[p];acc=(acc.endsWith(sep)?acc:acc+sep)+seg;const al=acc.toLowerCase();let nx=cur.childMap[al];if(!nx){nx={id:acc,name:seg,path:acc,parent:cur,children:[],childMap:{},directFiles:[],totalFiles:0,totalBytes:0,selFiles:0,selBytes:0};cur.childMap[al]=nx;cur.children.push(nx);}cur=nx;}}}");
            html.AppendLine("cur.directFiles.push(i);}");
            // Display 1st-level folders under the single root directly (e.g. D:\App, D:\Docs instead of showing only D:\)
            html.AppendLine("const TOP_CONTAINER=(ROOT.children.length===1&&ROOT.children[0].children.length>0)?ROOT.children[0]:ROOT;");
            html.AppendLine("const ALL_DIR_NODES=[];(function collectDirs(nd){if(nd!==ROOT&&nd!==TOP_CONTAINER)ALL_DIR_NODES.push(nd);for(let i=0;i<nd.children.length;i++)collectDirs(nd.children[i]);})(TOP_CONTAINER);");

            // Build By-Folder flat list (every unique exact folder with its direct files)
            html.AppendLine("const byDirMap={};const BY_DIRS=[];");
            html.AppendLine("for(let i=0;i<FILES.length;i++){const r=FILES[i];const dp=normDir(r[1]||r[8]);const dl=dp.toLowerCase();let g=byDirMap[dl];if(!g){g={path:dp,files:[],bytes:0};byDirMap[dl]=g;BY_DIRS.push(g);}g.files.push(i);g.bytes+=r[3];}");

            // Recursive stats & selection helpers
            html.AppendLine("function recomputeTree(nd){let tf=0,tb=0,sf=0,sb=0;for(let i=0;i<nd.children.length;i++){recomputeTree(nd.children[i]);const ch=nd.children[i];tf+=ch.totalFiles;tb+=ch.totalBytes;sf+=ch.selFiles;sb+=ch.selBytes;}for(let i=0;i<nd.directFiles.length;i++){const fi=nd.directFiles[i],sz=FILES[fi][3];tf++;tb+=sz;if(fileSel[fi]){sf++;sb+=sz;}}nd.totalFiles=tf;nd.totalBytes=tb;nd.selFiles=sf;nd.selBytes=sb;}");
            html.AppendLine("function setNodeSelected(nd,val){const v=val?1:0;const st=[nd];while(st.length){const cur=st.pop();for(let i=0;i<cur.directFiles.length;i++)fileSel[cur.directFiles[i]]=v;for(let i=0;i<cur.children.length;i++)st.push(cur.children[i]);}}");
            html.AppendLine("function collectMinimalSelectedPaths(){const dirs=[],files=[];function walk(nd){if(nd.selFiles===0)return;if(nd!==ROOT&&nd!==TOP_CONTAINER&&nd.selFiles===nd.totalFiles&&nd.totalFiles>0){dirs.push(nd.path);return;}for(let i=0;i<nd.children.length;i++)walk(nd.children[i]);for(let i=0;i<nd.directFiles.length;i++){const fi=nd.directFiles[i];if(fileSel[fi])files.push(FILES[fi][6]);}}walk(TOP_CONTAINER);return {dirs,files};}");
            html.AppendLine("function updateSelectionBanner(){recomputeTree(ROOT);const min=collectMinimalSelectedPaths();const txt=(IS_EN?'Selection to archive: ':'Sélection à archiver : ')+ROOT.selFiles.toLocaleString()+' / '+ROOT.totalFiles.toLocaleString()+(IS_EN?' files — ':' fichiers — ')+fmt(ROOT.selBytes);document.getElementById('selSummaryTxt').textContent=txt;document.getElementById('selSubTxt').textContent=(IS_EN?'Selected targets to copy: ':'Cibles sélectionnées à copier : ')+min.dirs.length.toLocaleString()+(IS_EN?' folder(s) + ':' dossier(s) + ')+min.files.length.toLocaleString()+(IS_EN?' individual file(s)':' fichier(s) individuel(s)');updateProgress();}");
            html.AppendLine("function updateProgress(){const min=collectMinimalSelectedPaths();const allP=min.dirs.concat(min.files);let dCnt=0;for(let i=0;i<allP.length;i++){if(doneMap[allP[i]])dCnt++;}const tot=allP.length;const pct=tot?Math.round((dCnt/tot)*100):0;document.getElementById('progTxt').textContent=(IS_EN?'Azure transfer progress: ':'Avancement de la copie Azure : ')+dCnt.toLocaleString()+' / '+tot.toLocaleString()+(IS_EN?' selected target(s) copied':' cible(s) sélectionnée(s) copiée(s)');document.getElementById('progPct').textContent=pct+' %';document.getElementById('progFill').style.width=pct+'%';}");

            // Tab switching
            html.AppendLine("function switchTab(which){const ids=[['tabPlan','pnlPlan','plan'],['tabByDir','pnlByDir','bydir'],['tabIndex','pnlIndex','index']];for(let i=0;i<ids.length;i++){const act=(ids[i][2]===which);document.getElementById(ids[i][0]).classList.toggle('active',act);document.getElementById(ids[i][1]).classList.toggle('active',act);}if(which==='bydir')applyByDir();if(which==='index')applyIdx();}");
            html.AppendLine("document.getElementById('tabPlan').onclick=()=>switchTab('plan');document.getElementById('tabByDir').onclick=()=>switchTab('bydir');document.getElementById('tabIndex').onclick=()=>switchTab('index');");

            // TAB 1: Progressive TreeGrid (starts collapsed at 1st-level folders under root; click to expand children progressively)
            html.AppendLine("const expandedMap={};let planRows=[],planPage=1,planPageSize=300;");
            html.AppendLine("function buildTreeRows(){updateSelectionBanner();const q=document.getElementById('qPlan').value.trim().toLowerCase();const st=document.getElementById('fPlanState').value;planRows=[];");
            html.AppendLine("if(q||st!=='all'){");
            html.AppendLine("const dirs=ALL_DIR_NODES.slice().sort((a,b)=>a.path.localeCompare(b.path));");
            html.AppendLine("for(let i=0;i<dirs.length;i++){const d=dirs[i];const isDone=!!doneMap[d.path];const isSel=d.selFiles>0;if(st==='selected'&&!isSel)continue;if(st==='todo'&&isDone)continue;if(st==='done'&&!isDone)continue;if(q&&d.path.toLowerCase().indexOf(q)<0)continue;planRows.push({kind:'dir',node:d,depth:0,flat:true});}");
            html.AppendLine("for(let i=0;i<FILES.length;i++){const r=FILES[i];const isDone=!!doneMap[r[6]];const isSel=!!fileSel[i];if(st==='selected'&&!isSel)continue;if(st==='todo'&&isDone)continue;if(st==='done'&&!isDone)continue;if(q&&r[0].toLowerCase().indexOf(q)<0&&r[6].toLowerCase().indexOf(q)<0)continue;if(q||r[7]==='Fichier'||r[7]==='File')planRows.push({kind:'file',fi:i,r:r,depth:0,flat:true});}");
            html.AppendLine("}else{");
            html.AppendLine("function walkVisible(parentNd,depth){const ch=parentNd.children.slice().sort((a,b)=>b.totalBytes-a.totalBytes);for(let i=0;i<ch.length;i++){const d=ch[i];planRows.push({kind:'dir',node:d,depth:depth,flat:false});if(expandedMap[d.path])walkVisible(d,depth+1);}const fls=parentNd.directFiles.slice().sort((a,b)=>FILES[b][3]-FILES[a][3]);for(let i=0;i<fls.length;i++){const fi=fls[i];planRows.push({kind:'file',fi:fi,r:FILES[fi],depth:depth,flat:false});}}");
            html.AppendLine("walkVisible(TOP_CONTAINER,0);}");
            html.AppendLine("renderPlan();}");

            html.AppendLine("function renderPlan(){const tb=document.getElementById('tbPlan');tb.textContent='';const tp=planPageSize<=0?1:Math.max(1,Math.ceil(planRows.length/planPageSize));if(planPage>tp)planPage=tp;if(planPage<1)planPage=1;const s=planPageSize<=0?0:(planPage-1)*planPageSize,e=planPageSize<=0?planRows.length:Math.min(planRows.length,s+planPageSize);const frag=document.createDocumentFragment();");
            html.AppendLine("for(let i=s;i<e;i++){const it=planRows[i],tr=document.createElement('tr');const pad=it.depth*22;");
            html.AppendLine("if(it.kind==='dir'){const d=it.node;const isDone=!!doneMap[d.path];if(isDone)tr.className='done';const hasChildren=(d.children.length>0||d.directFiles.length>0);const isExp=!!expandedMap[d.path];");
            html.AppendLine("const tdSel=document.createElement('td');const cSel=document.createElement('input');cSel.type='checkbox';cSel.style.width='17px';cSel.style.height='17px';cSel.style.cursor='pointer';cSel.checked=(d.selFiles>0&&d.selFiles===d.totalFiles);cSel.indeterminate=(d.selFiles>0&&d.selFiles<d.totalFiles);cSel.onchange=()=>{setNodeSelected(d,cSel.checked);saveSel();buildTreeRows();};tdSel.appendChild(cSel);tr.appendChild(tdSel);");
            html.AppendLine("const tdDn=document.createElement('td');const cDn=document.createElement('input');cDn.type='checkbox';cDn.style.width='17px';cDn.style.height='17px';cDn.style.cursor='pointer';cDn.checked=isDone;cDn.onchange=()=>{doneMap[d.path]=cDn.checked;saveDone();tr.classList.toggle('done',cDn.checked);updateProgress();};tdDn.appendChild(cDn);tr.appendChild(tdDn);");
            html.AppendLine("const tdT=document.createElement('td');const bdg=document.createElement('span');bdg.className='badge bDir';bdg.textContent=it.depth===0?(IS_EN?'📁 Folder':'📁 Dossier'):(IS_EN?'📁 Subfolder':'📁 Sous-dossier');tdT.appendChild(bdg);tr.appendChild(tdT);");
            html.AppendLine("const tdN=document.createElement('td');const wrap=document.createElement('div');wrap.className='treeCell';wrap.style.paddingLeft=pad+'px';");
            html.AppendLine("if(!it.flat){const tw=document.createElement('button');tw.className='twisty'+(hasChildren?'':' empty');tw.textContent=hasChildren?(isExp?'▾':'▸'):'•';if(hasChildren){tw.onclick=()=>{expandedMap[d.path]=!expandedMap[d.path];buildTreeRows();};}wrap.appendChild(tw);}");
            html.AppendLine("const lblBox=document.createElement('div');const lnk=document.createElement('a');lnk.className='dirLink';lnk.href='#';lnk.textContent='📁 '+(it.flat||it.depth===0?d.path:d.name);lnk.onclick=(ev)=>{ev.preventDefault();if(!it.flat&&hasChildren){expandedMap[d.path]=!expandedMap[d.path];buildTreeRows();}};lblBox.appendChild(lnk);wrap.appendChild(lblBox);tdN.appendChild(wrap);tr.appendChild(tdN);");
            html.AppendLine("const tdC=document.createElement('td');tdC.className='num';tdC.textContent=d.selFiles.toLocaleString()+'/'+d.totalFiles.toLocaleString()+(d.children.length>0?' ('+d.children.length+' 📁)':'');tr.appendChild(tdC);");
            html.AppendLine("const tdB=document.createElement('td');tdB.className='num';tdB.style.fontWeight='700';tdB.textContent=fmt(d.totalBytes);tr.appendChild(tdB);");
            html.AppendLine("const tdA=document.createElement('td');const act=document.createElement('div');act.className='actBtns';");
            html.AppendLine("const bCp=document.createElement('button');bCp.className='pri';bCp.textContent=IS_EN?'📋 Copy path':'📋 Copier chemin';bCp.onclick=()=>copyText(d.path,(IS_EN?'Copied: ':'Copié : ')+d.path);act.appendChild(bCp);");
            html.AppendLine("const aOp=document.createElement('a');aOp.className='btnLink';aOp.href=toHref(d.path);aOp.target='_blank';aOp.rel='noopener';aOp.textContent='🔗';aOp.title=IS_EN?'Open path':'Ouvrir emplacement';act.appendChild(aOp);");
            html.AppendLine("const bWr=document.createElement('button');bWr.textContent='Win+R';bWr.onclick=()=>copyText('explorer.exe \"'+d.path+'\"',IS_EN?'Explorer command copied':'Commande Explorateur copiée');act.appendChild(bWr);");
            html.AppendLine("tdA.appendChild(act);tr.appendChild(tdA);");
            html.AppendLine("}else{const fi=it.fi,r=it.r;const isDone=!!doneMap[r[6]];if(isDone)tr.className='done';");
            html.AppendLine("const tdSel=document.createElement('td');const cSel=document.createElement('input');cSel.type='checkbox';cSel.style.width='17px';cSel.style.height='17px';cSel.style.cursor='pointer';cSel.checked=!!fileSel[fi];cSel.onchange=()=>{fileSel[fi]=cSel.checked?1:0;saveSel();buildTreeRows();};tdSel.appendChild(cSel);tr.appendChild(tdSel);");
            html.AppendLine("const tdDn=document.createElement('td');const cDn=document.createElement('input');cDn.type='checkbox';cDn.style.width='17px';cDn.style.height='17px';cDn.style.cursor='pointer';cDn.checked=isDone;cDn.onchange=()=>{doneMap[r[6]]=cDn.checked;saveDone();tr.classList.toggle('done',cDn.checked);updateProgress();};tdDn.appendChild(cDn);tr.appendChild(tdDn);");
            html.AppendLine("const tdT=document.createElement('td');const bdg=document.createElement('span');bdg.className='badge bFile';bdg.textContent=r[2];tdT.appendChild(bdg);tr.appendChild(tdT);");
            html.AppendLine("const tdN=document.createElement('td');const wrap=document.createElement('div');wrap.className='treeCell';wrap.style.paddingLeft=(pad+26)+'px';const lblBox=document.createElement('div');const spN=document.createElement('div');spN.style.fontWeight='600';spN.textContent='📄 '+r[0];lblBox.appendChild(spN);if(it.flat){const sm=document.createElement('div');sm.className='mono';sm.style.fontSize='11px';sm.style.color='var(--mut)';sm.textContent=r[6];lblBox.appendChild(sm);}wrap.appendChild(lblBox);tdN.appendChild(wrap);tr.appendChild(tdN);");
            html.AppendLine("const tdC=document.createElement('td');tdC.className='num';tdC.textContent=r[4];tr.appendChild(tdC);");
            html.AppendLine("const tdB=document.createElement('td');tdB.className='num';tdB.textContent=fmt(r[3]);tr.appendChild(tdB);");
            html.AppendLine("const tdA=document.createElement('td');const act=document.createElement('div');act.className='actBtns';");
            html.AppendLine("const bCp=document.createElement('button');bCp.className='pri';bCp.textContent=IS_EN?'📋 Copy path':'📋 Copier chemin';bCp.onclick=()=>copyText(r[6],(IS_EN?'Copied: ':'Copié : ')+r[6]);act.appendChild(bCp);");
            html.AppendLine("const bWr=document.createElement('button');bWr.textContent='Win+R';bWr.onclick=()=>copyText('explorer.exe /select,\"'+r[6]+'\"',IS_EN?'Explorer select command copied':'Commande Explorateur copiée');act.appendChild(bWr);");
            html.AppendLine("tdA.appendChild(act);tr.appendChild(tdA);}");
            html.AppendLine("frag.appendChild(tr);}tb.appendChild(frag);");
            html.AppendLine("document.getElementById('ppInfo').textContent='Page '+planPage+' / '+tp+' ('+planRows.length.toLocaleString()+')';document.getElementById('ppFirst').disabled=planPage<=1;document.getElementById('ppPrev').disabled=planPage<=1;document.getElementById('ppNext').disabled=planPage>=tp;document.getElementById('ppLast').disabled=planPage>=tp;}");

            html.AppendLine("document.getElementById('qPlan').addEventListener('input',()=>{planPage=1;buildTreeRows();});document.getElementById('fPlanState').addEventListener('change',()=>{planPage=1;buildTreeRows();});");
            html.AppendLine("document.getElementById('psPlan').addEventListener('change',e=>{planPageSize=parseInt(e.target.value,10)||0;planPage=1;renderPlan();});");
            html.AppendLine("document.getElementById('ppFirst').onclick=()=>{planPage=1;renderPlan();};document.getElementById('ppPrev').onclick=()=>{planPage--;renderPlan();};document.getElementById('ppNext').onclick=()=>{planPage++;renderPlan();};document.getElementById('ppLast').onclick=()=>{planPage=999999;renderPlan();};");
            html.AppendLine("document.getElementById('btnCollapseTree').onclick=()=>{for(const k in expandedMap)delete expandedMap[k];planPage=1;buildTreeRows();};");
            html.AppendLine("document.getElementById('btnSelAllGlobal').onclick=()=>{fileSel.fill(1);saveSel();buildTreeRows();};");
            html.AppendLine("document.getElementById('btnUnselectAllGlobal').onclick=()=>{fileSel.fill(0);saveSel();buildTreeRows();};");
            html.AppendLine("document.getElementById('btnResetDone').onclick=()=>{doneMap={};saveDone();renderPlan();updateProgress();};");
            html.AppendLine("document.getElementById('btnCopySelPaths').onclick=()=>{const min=collectMinimalSelectedPaths();const all=min.dirs.concat(min.files);if(!all.length){showToast(IS_EN?'No item selected!':'Aucun élément sélectionné !');return;}copyText(all.join('\\r\\n'),IS_EN?('Copied '+all.length.toLocaleString()+' selected path(s)!'):(all.length.toLocaleString()+' chemin(s) sélectionné(s) copié(s) !'));};");
            html.AppendLine("document.getElementById('btnExportSelCsv').onclick=()=>{const rows=[];for(let i=0;i<FILES.length;i++){if(fileSel[i])rows.push(FILES[i]);}if(!rows.length){showToast(IS_EN?'No file selected!':'Aucun fichier sélectionné !');return;}downloadCsv(rows,'selection_'+CSV_NAME);};");

            // TAB 2: Index by Folder (ALL folders & their files)
            html.AppendLine("let byDirFilt=[],bdPage=1,bdPageSize=25;");
            html.AppendLine("function applyByDir(){const q=document.getElementById('qByDir').value.trim().toLowerCase();const sortM=document.getElementById('sortByDir').value;const selOnly=document.getElementById('chkByDirSelOnly').checked;byDirFilt=[];let totF=0,totB=0;");
            html.AppendLine("for(let i=0;i<BY_DIRS.length;i++){const g=BY_DIRS[i];let matchedFiles=[];let bytes=0;const dirMatches=!q||g.path.toLowerCase().indexOf(q)>=0;");
            html.AppendLine("for(let j=0;j<g.files.length;j++){const fi=g.files[j];if(selOnly&&!fileSel[fi])continue;const r=FILES[fi];if(!dirMatches&&r[0].toLowerCase().indexOf(q)<0&&r[2].toLowerCase().indexOf(q)<0)continue;matchedFiles.push(fi);bytes+=r[3];}");
            html.AppendLine("if(matchedFiles.length>0){byDirFilt.push({path:g.path,files:matchedFiles,bytes:bytes});totF+=matchedFiles.length;totB+=bytes;}}");
            html.AppendLine("if(sortM==='path')byDirFilt.sort((a,b)=>a.path.localeCompare(b.path));else if(sortM==='count')byDirFilt.sort((a,b)=>b.files.length-a.files.length);else byDirFilt.sort((a,b)=>b.bytes-a.bytes);");
            html.AppendLine("document.getElementById('statByDir').textContent=byDirFilt.length.toLocaleString()+(IS_EN?' folder(s) • ':' dossier(s) • ')+totF.toLocaleString()+(IS_EN?' files — ':' fichiers — ')+fmt(totB);bdPage=1;renderByDir();}");
            html.AppendLine("function renderByDir(){const box=document.getElementById('byDirList');box.textContent='';const tp=bdPageSize<=0?1:Math.max(1,Math.ceil(byDirFilt.length/bdPageSize));if(bdPage>tp)bdPage=tp;if(bdPage<1)bdPage=1;const s=bdPageSize<=0?0:(bdPage-1)*bdPageSize,e=bdPageSize<=0?byDirFilt.length:Math.min(byDirFilt.length,s+bdPageSize);const frag=document.createDocumentFragment();");
            html.AppendLine("for(let i=s;i<e;i++){const g=byDirFilt[i];const card=document.createElement('div');card.className='dirCard';");
            html.AppendLine("const hdr=document.createElement('div');hdr.className='dirCardHdr';");
            html.AppendLine("const left=document.createElement('div');left.style.flex='1';left.style.minWidth='260px';const spT=document.createElement('span');spT.className='mono';spT.style.fontWeight='700';spT.textContent='▸ 📁 '+g.path;left.appendChild(spT);");
            html.AppendLine("const meta=document.createElement('span');meta.style.marginLeft='10px';meta.style.fontSize='12px';meta.style.color='var(--mut)';meta.textContent='('+g.files.length.toLocaleString()+(IS_EN?' files — ':' fichiers — ')+fmt(g.bytes)+')';left.appendChild(meta);hdr.appendChild(left);");
            html.AppendLine("const acts=document.createElement('div');acts.className='actBtns';");
            html.AppendLine("const bCp=document.createElement('button');bCp.className='pri';bCp.textContent=IS_EN?'📋 Copy folder':'📋 Copier dossier';bCp.onclick=(ev)=>{ev.stopPropagation();copyText(g.path,(IS_EN?'Copied: ':'Copié : ')+g.path);};acts.appendChild(bCp);");
            html.AppendLine("hdr.appendChild(acts);card.appendChild(hdr);");
            html.AppendLine("const body=document.createElement('div');body.className='dirCardBody';let built=false;");
            html.AppendLine("function buildRows(){if(built)return;built=true;const tbl=document.createElement('table');const thead=document.createElement('thead');const htr=document.createElement('tr');const hcols=IS_EN?['Archive','File name','Ext.','Size','Modified','Last access','Copy']:['Archiver','Nom du fichier','Ext.','Taille','Modifié le','Dernier accès','Copier'];for(let c=0;c<hcols.length;c++){const th=document.createElement('th');th.textContent=hcols[c];if(c===3)th.className='num';htr.appendChild(th);}thead.appendChild(htr);tbl.appendChild(thead);const tb=document.createElement('tbody');for(let j=0;j<g.files.length;j++){const fi=g.files[j],r=FILES[fi],tr=document.createElement('tr');const tdS=document.createElement('td');const ck=document.createElement('input');ck.type='checkbox';ck.checked=!!fileSel[fi];ck.onchange=()=>{fileSel[fi]=ck.checked?1:0;saveSel();updateSelectionBanner();};tdS.appendChild(ck);tr.appendChild(tdS);const vals=[r[0],r[2],fmt(r[3]),r[4],r[5]];for(let v=0;v<vals.length;v++){const td=document.createElement('td');td.textContent=vals[v];if(v===2)td.className='num';tr.appendChild(td);}const tdC=document.createElement('td');const bc=document.createElement('button');bc.textContent='📋';bc.onclick=()=>copyText(r[6],IS_EN?'Path copied!':'Chemin copié !');tdC.appendChild(bc);tr.appendChild(tdC);tb.appendChild(tr);}tbl.appendChild(tb);body.appendChild(tbl);}");
            html.AppendLine("hdr.onclick=()=>{const open=card.classList.toggle('open');spT.textContent=(open?'▾ 📁 ':'▸ 📁 ')+g.path;if(open)buildRows();};card._openFn=()=>{card.classList.add('open');spT.textContent='▾ 📁 '+g.path;buildRows();};card._closeFn=()=>{card.classList.remove('open');spT.textContent='▸ 📁 '+g.path;};");
            html.AppendLine("card.appendChild(body);frag.appendChild(card);}box.appendChild(frag);");
            html.AppendLine("document.getElementById('bdInfo').textContent='Page '+bdPage+' / '+tp+' ('+byDirFilt.length.toLocaleString()+(IS_EN?' folders)':' dossiers)');document.getElementById('bdFirst').disabled=bdPage<=1;document.getElementById('bdPrev').disabled=bdPage<=1;document.getElementById('bdNext').disabled=bdPage>=tp;document.getElementById('bdLast').disabled=bdPage>=tp;}");
            html.AppendLine("document.getElementById('qByDir').addEventListener('input',applyByDir);document.getElementById('sortByDir').addEventListener('change',applyByDir);document.getElementById('chkByDirSelOnly').addEventListener('change',applyByDir);");
            html.AppendLine("document.getElementById('psByDir').addEventListener('change',e=>{bdPageSize=parseInt(e.target.value,10)||0;bdPage=1;renderByDir();});");
            html.AppendLine("document.getElementById('bdFirst').onclick=()=>{bdPage=1;renderByDir();};document.getElementById('bdPrev').onclick=()=>{bdPage--;renderByDir();};document.getElementById('bdNext').onclick=()=>{bdPage++;renderByDir();};document.getElementById('bdLast').onclick=()=>{bdPage=999999;renderByDir();};");
            html.AppendLine("document.getElementById('btnExpandAllDirs').onclick=()=>{document.querySelectorAll('#byDirList .dirCard').forEach(c=>{if(c._openFn)c._openFn();});};");
            html.AppendLine("document.getElementById('btnCollapseAllDirs').onclick=()=>{document.querySelectorAll('#byDirList .dirCard').forEach(c=>{if(c._closeFn)c._closeFn();});};");
            html.AppendLine("document.getElementById('btnExportByDirCsv').onclick=()=>{const rows=[];for(let i=0;i<byDirFilt.length;i++){const fs=byDirFilt[i].files;for(let j=0;j<fs.length;j++)rows.push(FILES[fs[j]]);}downloadCsv(rows,'dossiers_'+CSV_NAME);};");

            // TAB 3: Global Searchable Index
            html.AppendLine("const extSel=document.getElementById('extIdx');const extMap={};for(let i=0;i<FILES.length;i++){const e=FILES[i][2];extMap[e]=(extMap[e]||0)+1;}");
            html.AppendLine("Object.keys(extMap).sort((a,b)=>extMap[b]-extMap[a]).forEach(e=>{const o=document.createElement('option');o.value=e;o.textContent=e+' ('+extMap[e]+')';extSel.appendChild(o);});");
            html.AppendLine("let filt=[],sortCol=3,sortAsc=false,page=1,pageSize=500;");
            html.AppendLine("function applyIdx(){const qv=document.getElementById('qIdx').value.trim().toLowerCase();const terms=qv?qv.split(/\\s+/):[];const ev=extSel.value;const selOnly=document.getElementById('chkIdxSelOnly').checked;filt=[];let bytes=0;");
            html.AppendLine("for(let i=0;i<FILES.length;i++){if(selOnly&&!fileSel[i])continue;const r=FILES[i];if(ev&&r[2]!==ev)continue;if(terms.length){const hay=(r[0]+' '+r[1]+' '+r[2]+' '+r[6]).toLowerCase();let ok=true;for(let t=0;t<terms.length;t++){if(hay.indexOf(terms[t])<0){ok=false;break;}}if(!ok)continue;}filt.push(r);bytes+=r[3];}");
            html.AppendLine("filt.sort((a,b)=>{const av=a[sortCol],bv=b[sortCol];let c=typeof av==='number'?(av-bv):String(av).localeCompare(String(bv));return sortAsc?c:-c;});page=1;");
            html.AppendLine("document.getElementById('statIdx').textContent=filt.length.toLocaleString()+' / '+FILES.length.toLocaleString()+(IS_EN?' files — ':' fichiers — ')+fmt(bytes);renderIdx();}");
            html.AppendLine("function renderIdx(){const tb=document.getElementById('tbIdx');tb.textContent='';const tp=pageSize<=0?1:Math.max(1,Math.ceil(filt.length/pageSize));if(page>tp)page=tp;if(page<1)page=1;");
            html.AppendLine("const s=pageSize<=0?0:(page-1)*pageSize,e=pageSize<=0?filt.length:Math.min(filt.length,s+pageSize);const frag=document.createDocumentFragment();");
            html.AppendLine("for(let i=s;i<e;i++){const r=filt[i],tr=document.createElement('tr');const vals=[r[0],r[1],r[2],fmt(r[3]),r[4],r[5],r[6]];for(let j=0;j<vals.length;j++){const td=document.createElement('td');td.textContent=vals[j];if(j===1||j===6)td.className='mono';if(j===3)td.className='num';tr.appendChild(td);}const tdCp=document.createElement('td');const b=document.createElement('button');b.textContent='📋';b.title=IS_EN?'Copy full path':'Copier le chemin complet';b.onclick=()=>copyText(r[6],IS_EN?'Path copied!':'Chemin copié !');tdCp.appendChild(b);tr.appendChild(tdCp);frag.appendChild(tr);}tb.appendChild(frag);");
            html.AppendLine("document.getElementById('pInfo').textContent='Page '+page+' / '+tp+' ('+filt.length.toLocaleString()+')';document.getElementById('pFirst').disabled=page<=1;document.getElementById('pPrev').disabled=page<=1;document.getElementById('pNext').disabled=page>=tp;document.getElementById('pLast').disabled=page>=tp;}");
            html.AppendLine("document.getElementById('qIdx').addEventListener('input',applyIdx);extSel.addEventListener('change',applyIdx);document.getElementById('chkIdxSelOnly').addEventListener('change',applyIdx);document.getElementById('btnClearIdxFilter').onclick=()=>{document.getElementById('qIdx').value='';extSel.value='';document.getElementById('chkIdxSelOnly').checked=false;applyIdx();};");
            html.AppendLine("document.getElementById('psIdx').addEventListener('change',e=>{pageSize=parseInt(e.target.value,10)||0;page=1;renderIdx();});");
            html.AppendLine("document.getElementById('pFirst').onclick=()=>{page=1;renderIdx();};document.getElementById('pPrev').onclick=()=>{page--;renderIdx();};document.getElementById('pNext').onclick=()=>{page++;renderIdx();};document.getElementById('pLast').onclick=()=>{page=999999;renderIdx();};");
            html.AppendLine("document.querySelectorAll('#pnlIndex th[data-k]').forEach(th=>th.addEventListener('click',()=>{const k=parseInt(th.getAttribute('data-k'),10);if(sortCol===k)sortAsc=!sortAsc;else{sortCol=k;sortAsc=k!==3;}applyIdx();}));");
            html.AppendLine("document.getElementById('btnTheme').onclick=()=>document.body.classList.toggle('dark');");
            html.AppendLine("document.getElementById('btnExportFilteredCsv').onclick=()=>downloadCsv(filt,CSV_NAME);");
            html.AppendLine("buildTreeRows();applyIdx();</script></body></html>");

            using (var fs = NativeWin32.OpenWriteStreamSafe(outFull, 65536))
            using (var sw = new StreamWriter(fs, new System.Text.UTF8Encoding(true)))
            {
                sw.Write(html.ToString());
            }
            return outFull;
        }

        private static ArchiveActionResult RunAzureIndexOnlyCore(
            List<string> selectedFolders,
            List<string> selectedFiles,
            string scanRootPath,
            string outputDir,
            string indexSourceLabel,
            bool isEnglish,
            string customIndexPrefix,
            FolderNode activeTreeRoot,
            ArchiveActionJob job)
        {
            var res = new ArchiveActionResult { Mode = "AzureIndexOnly" };
            CancellationToken ct = job.Cts.Token;

            // 0. Build fast O(1) in-memory lookups from the scanned FolderNode tree (supports >260 char long paths, SMB & SharePoint!)
            var folderLookup = new Dictionary<string, FolderNode>(StringComparer.OrdinalIgnoreCase);
            var fileLookup = new Dictionary<string, FileItem>(StringComparer.OrdinalIgnoreCase);
            if (activeTreeRoot != null)
            {
                job._phaseLabel = isEnglish ? "Preparing in-memory index lookup..." : "Préparation de l'index en mémoire...";
                var st = new Stack<FolderNode>();
                st.Push(activeTreeRoot);
                while (st.Count > 0)
                {
                    if (ct.IsCancellationRequested) { res.WasCancelled = true; break; }
                    var n = st.Pop();
                    if (!n.IsVirtualFilesNode && !string.IsNullOrWhiteSpace(n.FullPath))
                    {
                        string fk = NormalizeDirPathKey(n.FullPath);
                        if (!folderLookup.ContainsKey(fk)) folderLookup[fk] = n;
                    }
                    var df = n.DirectFiles;
                    for (int i = 0; i < df.Count; i++)
                    {
                        var fi = df[i];
                        if (fi != null && !string.IsNullOrWhiteSpace(fi.FullPath) && !fileLookup.ContainsKey(fi.FullPath))
                            fileLookup[fi.FullPath] = fi;
                    }
                    if (!n.IsVirtualFilesNode)
                    {
                        var subs = n.SubFolders;
                        for (int i = 0; i < subs.Count; i++) st.Push(subs[i]);
                    }
                }
            }

            // Normalize unique folders (preserving drive roots C:\, long paths & SharePoint URLs — zero silent drops!)
            var cleanFolders = new List<string>();
            var folderSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (selectedFolders != null)
            {
                var normalized = new List<string>();
                for (int i = 0; i < selectedFolders.Count; i++)
                {
                    string raw = selectedFolders[i];
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    string key = NormalizeDirPathKey(raw);
                    if (string.IsNullOrWhiteSpace(key)) continue;
                    if (folderSeen.Add(key)) normalized.Add(key);
                }
                // Sort shortest path first so parent folders come before subfolders
                normalized.Sort((a, b) => a.Length.CompareTo(b.Length));
                cleanFolders = normalized;
            }

            var targets = new List<AzureTransferTarget>();
            var indexedFiles = new List<AzureIndexedFile>();
            var fileSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string dirTypeLbl = isEnglish ? "Folder" : "Dossier";
            string fileTypeLbl = isEnglish ? "File" : "Fichier";

            // 1. Index EVERY selected folder (in-memory first -> Win32 \\?\ long-path fallback)
            for (int dIdx = 0; dIdx < cleanFolders.Count; dIdx++)
            {
                if (ct.IsCancellationRequested) { res.WasCancelled = true; break; }
                string dir = cleanFolders[dIdx];
                job._phaseLabel = (isEnglish ? "Indexing folder (" : "Indexation du dossier (") + (dIdx + 1) + "/" + cleanFolders.Count + ") : " + GetFileNameSafe(dir);
                var t = new AzureTransferTarget { Kind = "Folder", TargetPath = dir, FileCount = 0, TotalBytes = 0 };

                FolderNode memNode;
                if (folderLookup.TryGetValue(dir, out memNode) && memNode != null)
                {
                    // Collect ALL files recursively from in-memory FolderNode (zero 260-char issue, 100% SharePoint/SMB/local)
                    var subStack = new Stack<FolderNode>();
                    subStack.Push(memNode);
                    while (subStack.Count > 0)
                    {
                        if (ct.IsCancellationRequested) { res.WasCancelled = true; break; }
                        var curN = subStack.Pop();
                        var df = curN.DirectFiles;
                        for (int i = 0; i < df.Count; i++)
                        {
                            var fi = df[i];
                            if (fi == null || string.IsNullOrWhiteSpace(fi.FullPath)) continue;
                            if (!fileSeen.Add(fi.FullPath)) continue;

                            string name = !string.IsNullOrWhiteSpace(fi.Name) ? fi.Name : GetFileNameSafe(fi.FullPath);
                            string ext = !string.IsNullOrEmpty(fi.Extension) ? fi.Extension.ToLowerInvariant() : "(sans)";
                            string modStr = fi.LastWriteTime.Year > 1900 ? fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm") : "";
                            string accStr = fi.LastAccessTime.Year > 1900 ? fi.LastAccessTime.ToString("yyyy-MM-dd") : "";
                            long sz = fi.RawSize;

                            string exactParent = !string.IsNullOrWhiteSpace(curN.FullPath) ? NormalizeDirPathKey(curN.FullPath) : GetParentDirSafe(fi.FullPath);
                            indexedFiles.Add(new AzureIndexedFile
                            {
                                SelectionType = dirTypeLbl,
                                SourceFolder = dir,
                                ParentDir = exactParent,
                                Name = name,
                                RelPath = BuildAzureRelPath(fi.FullPath, dir),
                                Extension = ext,
                                SizeBytes = sz,
                                ModStr = modStr,
                                AccStr = accStr,
                                FullPath = fi.FullPath
                            });
                            t.FileCount++;
                            t.TotalBytes += sz;
                            res.SucceededCount++;
                            res.ProcessedBytes += sz;
                            res.Items.Add(new ArchiveActionItem { SourcePath = fi.FullPath, DestPath = fi.FullPath, SizeBytes = sz, Succeeded = true });
                            job._currentFile = name;
                            Interlocked.Increment(ref job._processedFiles);
                            Interlocked.Increment(ref job._succeededFiles);
                            Interlocked.Add(ref job._processedBytes, sz);
                        }
                        if (!curN.IsVirtualFilesNode)
                        {
                            var subs = curN.SubFolders;
                            for (int i = 0; i < subs.Count; i++) subStack.Push(subs[i]);
                        }
                    }
                }
                else
                {
                    // Manual folder outside active scan: Win32 \\?\ long-path enumerator (never drops >260 char paths!)
                    var win32Files = EnumerateFolderFilesWin32(dir, dirTypeLbl, ct);
                    for (int i = 0; i < win32Files.Count; i++)
                    {
                        if (ct.IsCancellationRequested) { res.WasCancelled = true; break; }
                        var wf = win32Files[i];
                        if (!fileSeen.Add(wf.FullPath)) continue;

                        indexedFiles.Add(wf);
                        t.FileCount++;
                        t.TotalBytes += wf.SizeBytes;
                        res.SucceededCount++;
                        res.ProcessedBytes += wf.SizeBytes;
                        res.Items.Add(new ArchiveActionItem { SourcePath = wf.FullPath, DestPath = wf.FullPath, SizeBytes = wf.SizeBytes, Succeeded = true });
                        job._currentFile = wf.Name;
                        Interlocked.Increment(ref job._processedFiles);
                        Interlocked.Increment(ref job._succeededFiles);
                        Interlocked.Add(ref job._processedBytes, wf.SizeBytes);
                    }
                }

                // Keep every selected folder target (only omit if nested subfolder had 0 new files because parent already captured all of them)
                if (t.FileCount > 0 || cleanFolders.Count == 1)
                    targets.Add(t);
            }

            // 2. Index EVERY selected individual file (in-memory lookup first -> Win32 \\?\ fallback -> keep even if offline!)
            if (!res.WasCancelled && selectedFiles != null && selectedFiles.Count > 0)
            {
                var groupsByDir = new Dictionary<string, AzureTransferTarget>(StringComparer.OrdinalIgnoreCase);
                var groupOrder = new List<AzureTransferTarget>();
                job._phaseLabel = isEnglish ? "Indexing selected individual files..." : "Indexation des fichiers individuels sélectionnés...";
                for (int i = 0; i < selectedFiles.Count; i++)
                {
                    if (ct.IsCancellationRequested) { res.WasCancelled = true; break; }
                    string f = (selectedFiles[i] ?? "").Trim();
                    if (string.IsNullOrWhiteSpace(f)) continue;
                    if (!fileSeen.Add(f)) continue; // Already included inside a selected full folder

                    string parentDir = GetParentDirSafe(f);
                    string name = GetFileNameSafe(f);
                    int dot = name.LastIndexOf('.');
                    string ext = (dot >= 0 && dot < name.Length - 1) ? name.Substring(dot).ToLowerInvariant() : "(sans)";
                    long sz = 0; string modStr = ""; string accStr = "";

                    FileItem memFi;
                    if (fileLookup.TryGetValue(f, out memFi) && memFi != null)
                    {
                        sz = memFi.RawSize;
                        if (memFi.LastWriteTime.Year > 1900) modStr = memFi.LastWriteTime.ToString("yyyy-MM-dd HH:mm");
                        if (memFi.LastAccessTime.Year > 1900) accStr = memFi.LastAccessTime.ToString("yyyy-MM-dd");
                        if (!string.IsNullOrEmpty(memFi.Extension)) ext = memFi.Extension.ToLowerInvariant();
                    }
                    else if (!TryGetSingleFileWin32(f, out sz, out modStr, out accStr))
                    {
                        try
                        {
                            if (File.Exists(f))
                            {
                                var fi = new FileInfo(f);
                                sz = fi.Length;
                                modStr = fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm");
                                accStr = fi.LastAccessTime.ToString("yyyy-MM-dd");
                            }
                        }
                        catch { }
                    }

                    AzureTransferTarget grp;
                    if (!groupsByDir.TryGetValue(parentDir, out grp))
                    {
                        grp = new AzureTransferTarget { Kind = "FilesGroup", TargetPath = parentDir, FileCount = 0, TotalBytes = 0 };
                        groupsByDir[parentDir] = grp;
                        groupOrder.Add(grp);
                    }

                    indexedFiles.Add(new AzureIndexedFile
                    {
                        SelectionType = fileTypeLbl,
                        SourceFolder = parentDir,
                        ParentDir = parentDir,
                        Name = name,
                        RelPath = BuildAzureRelPath(f, scanRootPath),
                        Extension = ext,
                        SizeBytes = sz,
                        ModStr = modStr,
                        AccStr = accStr,
                        FullPath = f
                    });
                    grp.FileCount++;
                    grp.TotalBytes += sz;
                    if (grp.ExplicitFiles.Count < 30) grp.ExplicitFiles.Add(f);
                    res.SucceededCount++;
                    res.ProcessedBytes += sz;
                    res.Items.Add(new ArchiveActionItem { SourcePath = f, DestPath = f, SizeBytes = sz, Succeeded = true });
                    job._currentFile = name;
                    Interlocked.Increment(ref job._processedFiles);
                    Interlocked.Increment(ref job._succeededFiles);
                    Interlocked.Add(ref job._processedBytes, sz);
                }
                targets.AddRange(groupOrder);
            }

            Volatile.Write(ref job._totalFiles, indexedFiles.Count);
            Interlocked.Exchange(ref job._totalBytes, res.ProcessedBytes);

            string outRoot = string.IsNullOrWhiteSpace(outputDir) ? Path.GetTempPath() : Path.GetFullPath(outputDir).TrimEnd('\\');
            if (outRoot.Length == 2 && outRoot[1] == ':') outRoot += "\\";
            if (!Directory.Exists(outRoot)) Directory.CreateDirectory(outRoot);
            res.DestinationRoot = outRoot;

            if (!res.WasCancelled && indexedFiles.Count > 0)
            {
                job._phaseLabel = isEnglish ? "Writing index CSV and interactive HTML..." : "Écriture des fichiers d'index CSV et HTML interactif...";
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string prefix = string.IsNullOrWhiteSpace(customIndexPrefix) ? "index" : SanitizeFileSlug(customIndexPrefix);
                if (string.IsNullOrWhiteSpace(prefix)) prefix = "index";
                string baseName = prefix + "_" + stamp;
                string csvPath = Path.Combine(outRoot, baseName + ".csv");
                string htmlPath = Path.Combine(outRoot, baseName + ".html");

                res.IndexCsvPath = WriteAzureIndexCsv(csvPath, indexedFiles, isEnglish);
                res.ManifestCsvPath = res.IndexCsvPath;
                res.IndexHtmlPath = WriteAzureTransferReportHtml(htmlPath, Path.GetFileName(csvPath), targets, indexedFiles, baseName, string.IsNullOrWhiteSpace(indexSourceLabel) ? outRoot : indexSourceLabel, isEnglish);
            }

            job._phaseLabel = res.WasCancelled
                ? (isEnglish ? "Azure indexing cancelled" : "Indexation Azure interrompue")
                : (isEnglish ? "Azure index & interactive transfer plan ready" : "Index CSV & rapport HTML interactif Azure prêts");
            return res;
        }

        public static ArchiveActionJob StartIndexOnly(
            List<string> sourceFiles,
            string fullFolderSource,
            string scanRootPath,
            string outputDir,
            string indexSourceLabel,
            bool isEnglish)
        {
            var job = new ArchiveActionJob { Mode = "IndexOnly" };
            var filesCopy = sourceFiles != null ? new List<string>(sourceFiles) : new List<string>();
            job._totalFiles = filesCopy.Count;
            job._phaseLabel = isEnglish ? "Building searchable archive index..." : "Génération du fichier d'index recherchable...";

            job.TaskHandle = Task.Run(() => RunIndexOnlyCore(filesCopy, fullFolderSource, scanRootPath, outputDir, indexSourceLabel, isEnglish, job));
            return job;
        }

        private static string JsonEsc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new System.Text.StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"':  sb.Append("\\\""); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '<':  sb.Append("\\u003c"); break;
                    case '>':  sb.Append("\\u003e"); break;
                    case '&':  sb.Append("\\u0026"); break;
                    case '/':  sb.Append("\\/"); break;
                    case '\u2028': sb.Append("\\u2028"); break;
                    case '\u2029': sb.Append("\\u2029"); break;
                    default:
                        if (c < 32) sb.Append("\\u" + ((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        private static string HtmlEsc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");
        }

        private static string SanitizeFileSlug(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Lot";
            string s = raw.Trim();
            char[] invalid = Path.GetInvalidFileNameChars();
            var sb = new System.Text.StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool bad = c < 32 || c == ' ' || c == '.';
                if (!bad)
                {
                    for (int j = 0; j < invalid.Length; j++) { if (invalid[j] == c) { bad = true; break; } }
                }
                sb.Append(bad ? '_' : c);
            }
            string res = sb.ToString().Trim('_');
            if (res.Length > 40) res = res.Substring(0, 40);
            return string.IsNullOrEmpty(res) ? "Lot" : res;
        }

        public static string WriteSearchableIndexHtml(
            string outputHtmlPath,
            List<string> sourceFiles,
            string scanRootPath,
            bool preserveTree,
            string archiveModeLabel,
            string archivePackageName,
            string sourceLabel,
            bool isEnglish)
        {
            string outFull = Path.GetFullPath(outputHtmlPath);
            string rootName = ExtractTopFolderName(scanRootPath);
            if (string.IsNullOrWhiteSpace(rootName)) rootName = string.IsNullOrWhiteSpace(archivePackageName) ? "Archive" : archivePackageName;

            var entries = new List<AzureHtmlIndexEntry>(sourceFiles != null ? sourceFiles.Count : 0);
            if (sourceFiles != null)
            {
                for (int i = 0; i < sourceFiles.Count; i++)
                {
                    string src = sourceFiles[i];
                    if (string.IsNullOrWhiteSpace(src)) continue;
                    long sz = 0;
                    string modStr = "";
                    try
                    {
                        long flen; DateTime cDt, wDt;
                        if (NativeWin32.TryGetFileMetaSafe(src, out flen, out cDt, out wDt))
                        {
                            sz = flen;
                            if (wDt > DateTime.MinValue) modStr = wDt.ToString("yyyy-MM-dd HH:mm");
                        }
                    }
                    catch { }

                    string name = NativeWin32.GetFileNameSafeStr(src);
                    int dotI = name.LastIndexOf('.');
                    string ext = (dotI > 0 && dotI < name.Length - 1) ? name.Substring(dotI).ToLowerInvariant() : (isEnglish ? "(none)" : "(sans)");
                    string rel = BuildSafeRelativePath(src, scanRootPath, preserveTree).Replace('\\', '/').TrimStart('/');
                    string azRel = rel.StartsWith(rootName + "/", StringComparison.OrdinalIgnoreCase) ? rel : (rootName + "/" + rel);

                    entries.Add(new AzureHtmlIndexEntry
                    {
                        FileName = name,
                        AzureRelPath = azRel,
                        Extension = ext,
                        SizeBytes = sz,
                        ModifiedStr = modStr,
                        OriginalPath = src
                    });
                }
            }

            return MirrorSafetyEngine.WriteAzureSearchableHtmlIndex(
                outFull,
                entries,
                rootName,
                string.IsNullOrWhiteSpace(scanRootPath) ? sourceLabel : scanRootPath,
                Path.GetDirectoryName(outFull),
                DateTime.Now,
                isEnglish);
        }
        public static List<string> EnumerateFolderFiles(string rootDir)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir)) return result;
            var stack = new Stack<string>();
            stack.Push(rootDir);
            while (stack.Count > 0)
            {
                string cur = stack.Pop();
                try
                {
                    if ((File.GetAttributes(cur) & FileAttributes.ReparsePoint) != 0) continue;
                }
                catch { continue; }
                try
                {
                    foreach (string f in Directory.GetFiles(cur))
                    {
                        try
                        {
                            if ((File.GetAttributes(f) & FileAttributes.ReparsePoint) == 0) result.Add(f);
                        }
                        catch { }
                    }
                }
                catch { }
                try
                {
                    foreach (string d in Directory.GetDirectories(cur)) stack.Push(d);
                }
                catch { }
            }
            return result;
        }

        private static ArchiveActionResult RunIndexOnlyCore(
            List<string> sourceFiles,
            string fullFolderSource,
            string scanRootPath,
            string outputDir,
            string indexSourceLabel,
            bool isEnglish,
            ArchiveActionJob job)
        {
            var res = new ArchiveActionResult { Mode = "IndexOnly" };
            CancellationToken ct = job.Cts.Token;

            bool isFullDir = !string.IsNullOrWhiteSpace(fullFolderSource) && Directory.Exists(fullFolderSource);
            if (isFullDir && (sourceFiles == null || sourceFiles.Count == 0))
            {
                job._phaseLabel = isEnglish ? "Enumerating folder files..." : "Inventaire des fichiers du dossier...";
                sourceFiles = EnumerateFolderFiles(fullFolderSource);
            }
            if (sourceFiles == null) sourceFiles = new List<string>();
            Volatile.Write(ref job._totalFiles, sourceFiles.Count);

            string outRoot = string.IsNullOrWhiteSpace(outputDir)
                ? (isFullDir ? Path.GetDirectoryName(fullFolderSource.TrimEnd('\\')) : Path.GetTempPath())
                : Path.GetFullPath(outputDir).TrimEnd('\\');
            if (string.IsNullOrWhiteSpace(outRoot)) outRoot = Path.GetTempPath();
            if (!Directory.Exists(outRoot)) Directory.CreateDirectory(outRoot);
            res.DestinationRoot = isFullDir ? Path.GetFullPath(fullFolderSource) : outRoot;

            long totalBytes = 0;
            for (int i = 0; i < sourceFiles.Count; i++)
            {
                if (ct.IsCancellationRequested) { res.WasCancelled = true; break; }
                string src = sourceFiles[i];
                job._currentFile = Path.GetFileName(src) ?? src;
                long sz = 0;
                try { if (File.Exists(src)) sz = new FileInfo(src).Length; } catch { }
                totalBytes += sz;
                res.SucceededCount++;
                res.ProcessedBytes += sz;
                res.Items.Add(new ArchiveActionItem { SourcePath = src, DestPath = src, SizeBytes = sz, Succeeded = true });
                Interlocked.Increment(ref job._processedFiles);
                Interlocked.Increment(ref job._succeededFiles);
                Interlocked.Add(ref job._processedBytes, sz);
            }
            Interlocked.Exchange(ref job._totalBytes, totalBytes);

            if (!res.WasCancelled)
            {
                job._phaseLabel = isEnglish ? "Writing searchable HTML index..." : "Écriture du fichier d'index HTML recherchable...";
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string slug = isFullDir ? SanitizeFileSlug(Path.GetFileName(fullFolderSource.TrimEnd('\\'))) : "Selection";
                string idxPath = Path.Combine(outRoot, "TreeGauge_Archive_" + slug + "_" + stamp + "_INDEX.html");
                string modeLbl = isEnglish ? "Azure Storage — No ZIP compression (folder upload)" : "Azure Storage — Sans compression ZIP (dossier complet)";
                string pkgName = isFullDir ? Path.GetFileName(fullFolderSource.TrimEnd('\\')) : slug;
                res.IndexHtmlPath = WriteSearchableIndexHtml(idxPath, sourceFiles, scanRootPath, true, modeLbl, pkgName, string.IsNullOrWhiteSpace(indexSourceLabel) ? res.DestinationRoot : indexSourceLabel, isEnglish);
            }

            job._phaseLabel = res.WasCancelled
                ? (isEnglish ? "Indexing cancelled" : "Indexation interrompue")
                : (isEnglish ? "Archive index ready" : "Fichier d'index prêt");
            return res;
        }

        public static ArchiveActionResult ExecuteArchive(
            List<string> sourceFiles,
            string scanRootPath,
            string destRootDir,
            string mode,
            bool preserveTree,
            bool generateManifest)
        {
            var job = StartArchive(sourceFiles, scanRootPath, destRootDir, mode, preserveTree, generateManifest);
            return job.TaskHandle.GetAwaiter().GetResult();
        }

        private static ArchiveActionResult RunArchiveCore(
            List<string> sourceFiles,
            string scanRootPath,
            string destRootDir,
            string cleanMode,
            bool preserveTree,
            bool generateManifest,
            bool generateIndexHtml,
            string indexSourceLabel,
            bool isEnglish,
            ArchiveActionJob job)
        {
            var res = new ArchiveActionResult { Mode = cleanMode };
            if (sourceFiles == null || sourceFiles.Count == 0 || string.IsNullOrWhiteSpace(destRootDir)) return res;

            string dlpBlockReason;
            if (!MirrorSafetyEngine.ValidateEnterpriseStorageDestination(destRootDir, isEnglish, out dlpBlockReason))
                throw new InvalidOperationException(dlpBlockReason);

            CancellationToken ct = job.Cts.Token;
            string rootFull = destRootDir.Trim().Replace('/', '\\').TrimEnd('\\');
            if (rootFull.Length < 245 && !rootFull.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                try { rootFull = Path.GetFullPath(rootFull).TrimEnd('\\'); } catch { }
            }
            NativeWin32.CreateDirectoryRecursiveSafe(rootFull);
            string rootPrefix = rootFull + "\\";
            res.DestinationRoot = rootFull;

            // Pré-calcul rapide du volume total pour une barre 0% -> 100% déterministe (compatible chemins longs \\?\)
            job._phaseLabel = "Calcul du volume à archiver...";
            var fileSizes = new long[sourceFiles.Count];
            long totalBytes = 0;
            for (int i = 0; i < sourceFiles.Count; i++)
            {
                if (ct.IsCancellationRequested) break;
                try
                {
                    string p = sourceFiles[i];
                    long len; DateTime cDt, wDt;
                    if (!string.IsNullOrWhiteSpace(p) && NativeWin32.TryGetFileMetaSafe(p, out len, out cDt, out wDt))
                    {
                        fileSizes[i] = len;
                        totalBytes += len;
                    }
                    else
                    {
                        fileSizes[i] = -1;
                    }
                }
                catch { fileSizes[i] = -1; }
            }
            Interlocked.Exchange(ref job._totalBytes, totalBytes);

            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var csvLines = new List<string>();
            csvLines.Add("DateHeure;Mode;CheminOrigine;CheminArchive;TailleOctets;Statut;Detail");

            var restoreLines = new List<string>();
            restoreLines.Add("# Script de restauration d'archive généré par TreeGauge 1.0.0 le " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            restoreLines.Add("$ErrorActionPreference = 'Continue'");
            restoreLines.Add("$pairs = @(");

            bool isZip = string.Equals(cleanMode, "Zip", StringComparison.OrdinalIgnoreCase);
            bool isMove = string.Equals(cleanMode, "Move", StringComparison.OrdinalIgnoreCase);
            string destPathRoot = NativeWin32.GetPathRootSafe(rootFull);

            if (isZip)
            {
                job._phaseLabel = "Compression rapide vers archive ZIP...";
                string zipPath = GetUniqueDestPath(Path.Combine(rootFull, "TreeGauge_Archive_" + stamp + ".zip"), null);
                res.ZipFilePath = zipPath;
                var usedEntries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                byte[] buf = new byte[StreamBufferSize];

                using (var zipFs = new FileStream(zipPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, StreamBufferSize))
                using (var archive = new System.IO.Compression.ZipArchive(zipFs, System.IO.Compression.ZipArchiveMode.Create, false, System.Text.Encoding.UTF8))
                {
                    for (int i = 0; i < sourceFiles.Count; i++)
                    {
                        if (ct.IsCancellationRequested)
                        {
                            res.WasCancelled = true;
                            break;
                        }
                        string src = sourceFiles[i];
                        var mi = new ArchiveActionItem { SourcePath = src };
                        job._currentFile = Path.GetFileName(src) ?? src;
                        try
                        {
                            if (string.IsNullOrWhiteSpace(src) || !File.Exists(src))
                            {
                                mi.Succeeded = false;
                                mi.ErrorMessage = "Fichier introuvable";
                                res.ErrorCount++;
                                Interlocked.Increment(ref job._errorFiles);
                                res.Items.Add(mi);
                                csvLines.Add(string.Join(";", new string[] {
                                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), "ZIP", CsvEscape(src), "", "0", "ERREUR", CsvEscape(mi.ErrorMessage)
                                }));
                                Interlocked.Increment(ref job._processedFiles);
                                continue;
                            }
                            var fi = new FileInfo(src);
                            mi.SizeBytes = fi.Length;
                            string rel = BuildSafeRelativePath(src, scanRootPath, preserveTree);
                            string entryName = GetUniqueZipEntryName(rel, usedEntries);
                            mi.DestPath = zipPath + " :: " + entryName;

                            // Compression intelligente : Store (NoCompression) pour médias/archives/Office déjà compressés, Fastest sinon
                            string ext = Path.GetExtension(src) ?? "";
                            var compLevel = AlreadyCompressedExt.Contains(ext)
                                ? System.IO.Compression.CompressionLevel.NoCompression
                                : System.IO.Compression.CompressionLevel.Fastest;

                            var entry = archive.CreateEntry(entryName, compLevel);
                            try { entry.LastWriteTime = fi.LastWriteTime; } catch { }
                            using (var srcStream = NativeWin32.OpenReadStreamSafe(src, StreamBufferSize))
                            using (var entryStream = entry.Open())
                            {
                                int read;
                                while ((read = srcStream.Read(buf, 0, buf.Length)) > 0)
                                {
                                    ct.ThrowIfCancellationRequested();
                                    entryStream.Write(buf, 0, read);
                                    Interlocked.Add(ref job._processedBytes, read);
                                }
                            }

                            mi.Succeeded = true;
                            res.SucceededCount++;
                            res.ProcessedBytes += mi.SizeBytes;
                            Interlocked.Increment(ref job._succeededFiles);
                            csvLines.Add(string.Join(";", new string[] {
                                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), "ZIP", CsvEscape(src), CsvEscape(mi.DestPath), mi.SizeBytes.ToString(), "OK", ""
                            }));
                        }
                        catch (OperationCanceledException)
                        {
                            res.WasCancelled = true;
                            break;
                        }
                        catch (Exception ex)
                        {
                            mi.Succeeded = false;
                            mi.ErrorMessage = ex.Message;
                            res.ErrorCount++;
                            Interlocked.Increment(ref job._errorFiles);
                            csvLines.Add(string.Join(";", new string[] {
                                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), "ZIP", CsvEscape(src), CsvEscape(mi.DestPath ?? ""), mi.SizeBytes.ToString(), "ERREUR", CsvEscape(ex.Message)
                            }));
                        }
                        res.Items.Add(mi);
                        Interlocked.Increment(ref job._processedFiles);
                    }
                }
            }
            else
            {
                string modeTag = isMove ? "Deplacement" : "Copie";
                job._phaseLabel = isMove ? "Déplacement des fichiers vers l'archive..." : "Copie des fichiers vers l'archive...";
                object syncLock = new object();
                var reservedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var po = new ParallelOptions { MaxDegreeOfParallelism = Math.Min(4, Math.Max(2, Environment.ProcessorCount / 2)) };

                Parallel.For(0, sourceFiles.Count, po, (i, loopState) =>
                {
                    if (ct.IsCancellationRequested)
                    {
                        res.WasCancelled = true;
                        loopState.Stop();
                        return;
                    }
                    string src = sourceFiles[i];
                    var mi = new ArchiveActionItem { SourcePath = src };
                    job._currentFile = NativeWin32.GetFileNameSafeStr(src);
                    try
                    {
                        long srcLen; DateTime srcCre, srcMod;
                        if (string.IsNullOrWhiteSpace(src) || !NativeWin32.TryGetFileMetaSafe(src, out srcLen, out srcCre, out srcMod))
                        {
                            mi.Succeeded = false;
                            mi.ErrorMessage = "Fichier introuvable";
                            lock (syncLock)
                            {
                                res.ErrorCount++;
                                res.Items.Add(mi);
                                csvLines.Add(string.Join(";", new string[] {
                                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), modeTag, CsvEscape(src), "", "0", "ERREUR", CsvEscape(mi.ErrorMessage)
                                }));
                            }
                            Interlocked.Increment(ref job._errorFiles);
                            Interlocked.Increment(ref job._processedFiles);
                            return;
                        }
                        mi.SizeBytes = srcLen;

                        string rel = BuildSafeRelativePath(src, scanRootPath, preserveTree);
                        string candidateDest = NativeWin32.CombinePathSafe(rootFull, rel);
                        if (!candidateDest.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new System.Security.SecurityException("Chemin de destination hors du dossier d'archive.");
                        }

                        string finalDest;
                        lock (syncLock)
                        {
                            string destDir = NativeWin32.GetParentPathSafe(candidateDest);
                            if (!string.IsNullOrEmpty(destDir)) NativeWin32.CreateDirectoryRecursiveSafe(destDir);
                            finalDest = GetUniqueDestPath(candidateDest, reservedPaths);
                        }
                        mi.DestPath = finalDest;

                        if (isMove)
                        {
                            bool sameRoot = string.Equals(NativeWin32.GetPathRootSafe(src), destPathRoot, StringComparison.OrdinalIgnoreCase);
                            bool movedFast = false;
                            if (sameRoot)
                            {
                                movedFast = NativeWin32.MoveFileSafe(src, finalDest);
                                if (movedFast) Interlocked.Add(ref job._processedBytes, mi.SizeBytes);
                            }
                            if (!movedFast)
                            {
                                CopyStreamVerified(src, finalDest, mi.SizeBytes, job, ct);
                                NativeWin32.SetFileTimesSafe(finalDest, srcCre, srcMod);
                                NativeWin32.DeleteFileSafe(src);
                            }
                        }
                        else
                        {
                            CopyStreamVerified(src, finalDest, mi.SizeBytes, job, ct);
                            NativeWin32.SetFileTimesSafe(finalDest, srcCre, srcMod);
                        }

                        mi.Succeeded = true;
                        Interlocked.Increment(ref job._succeededFiles);
                        lock (syncLock)
                        {
                            res.SucceededCount++;
                            res.ProcessedBytes += mi.SizeBytes;
                            res.Items.Add(mi);
                            csvLines.Add(string.Join(";", new string[] {
                                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                                modeTag,
                                CsvEscape(src),
                                CsvEscape(finalDest),
                                mi.SizeBytes.ToString(),
                                "OK",
                                ""
                            }));
                            if (!isZip)
                            {
                                string escSrc = src.Replace("'", "''");
                                string escDst = finalDest.Replace("'", "''");
                                restoreLines.Add("    @{ Src = '" + escDst + "'; Dst = '" + escSrc + "' }");
                            }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        res.WasCancelled = true;
                        loopState.Stop();
                    }
                    catch (Exception ex)
                    {
                        mi.Succeeded = false;
                        mi.ErrorMessage = ex.Message;
                        Interlocked.Increment(ref job._errorFiles);
                        lock (syncLock)
                        {
                            res.ErrorCount++;
                            res.Items.Add(mi);
                            csvLines.Add(string.Join(";", new string[] {
                                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                                modeTag,
                                CsvEscape(src),
                                CsvEscape(mi.DestPath ?? ""),
                                mi.SizeBytes.ToString(),
                                "ERREUR",
                                CsvEscape(ex.Message)
                            }));
                        }
                    }
                    Interlocked.Increment(ref job._processedFiles);
                });
            }

            if (generateIndexHtml && res.SucceededCount > 0 && !res.WasCancelled)
            {
                try
                {
                    job._phaseLabel = isEnglish ? "Generating searchable HTML index..." : "Génération du fichier d'index recherchable...";
                    var okFiles = new List<string>(res.SucceededCount);
                    for (int i = 0; i < res.Items.Count; i++)
                    {
                        if (res.Items[i].Succeeded && !string.IsNullOrWhiteSpace(res.Items[i].SourcePath))
                            okFiles.Add(res.Items[i].SourcePath);
                    }
                    string idxFileName = isZip && !string.IsNullOrWhiteSpace(res.ZipFilePath)
                        ? (Path.GetFileNameWithoutExtension(res.ZipFilePath) + "_INDEX.html")
                        : ("TreeGauge_Archive_" + stamp + "_INDEX.html");
                    string idxPath = Path.Combine(rootFull, idxFileName);
                    string modeLbl = isZip
                        ? (isEnglish ? "Azure Storage — ZIP compressed archive" : "Azure Storage — Archive compressée ZIP")
                        : (isEnglish ? "Azure Storage — No ZIP compression" : "Azure Storage — Sans compression ZIP");
                    string pkgName = isZip && !string.IsNullOrWhiteSpace(res.ZipFilePath)
                        ? Path.GetFileName(res.ZipFilePath)
                        : Path.GetFileName(rootFull);
                    string srcLbl = string.IsNullOrWhiteSpace(indexSourceLabel) ? scanRootPath : indexSourceLabel;
                    res.IndexHtmlPath = WriteSearchableIndexHtml(idxPath, okFiles, scanRootPath, preserveTree, modeLbl, pkgName, srcLbl, isEnglish);
                }
                catch { }
            }

            if (generateManifest && (res.SucceededCount > 0 || res.ErrorCount > 0))
            {
                job._phaseLabel = "Génération du manifeste CSV...";
                res.ManifestCsvPath = Path.Combine(rootFull, "TreeGauge_Archive_Manifest_" + stamp + ".csv");
                File.WriteAllLines(res.ManifestCsvPath, csvLines.ToArray(), new System.Text.UTF8Encoding(true));

                if (!isZip && res.SucceededCount > 0)
                {
                    restoreLines.Add(")");
                    restoreLines.Add("# Restauration securisee par COPIE UNIQUEMENT (l'archive reste intacte)");
                    restoreLines.Add("foreach ($p in $pairs) {");
                    restoreLines.Add("    if (Test-Path -LiteralPath $p.Src -PathType Leaf) {");
                    restoreLines.Add("        $d = Split-Path -Parent $p.Dst");
                    restoreLines.Add("        if (-not (Test-Path -LiteralPath $d)) { New-Item -Path $d -ItemType Directory -Force | Out-Null }");
                    restoreLines.Add("        if (-not (Test-Path -LiteralPath $p.Dst -PathType Leaf)) {");
                    restoreLines.Add("            Copy-Item -LiteralPath $p.Src -Destination $p.Dst -ErrorAction Continue");
                    restoreLines.Add("        }");
                    restoreLines.Add("    }");
                    restoreLines.Add("}");
                    restoreLines.Add("Write-Host 'Restauration par copie uniquement terminee (archive intacte).' -ForegroundColor Green");

                    res.RestoreScriptPath = Path.Combine(rootFull, "Restaurer_Archive_" + stamp + ".ps1");
                    File.WriteAllLines(res.RestoreScriptPath, restoreLines.ToArray(), new System.Text.UTF8Encoding(true));
                }
            }

            job._phaseLabel = res.WasCancelled ? "Archivage interrompu" : "Archivage terminé";
            return res;
        }

        // =====================================================================
        // ASSISTANT D'ARCHIVAGE SÉLECTIF PAR ANCIENNETÉ (ARBORESCENCE MIROIR)
        // Reproduit l'arborescence à l'identique dans l'archive et ne déplace/copie
        // QUE les fichiers plus anciens que le seuil d'inactivité (données vivantes intactes)
        // =====================================================================
        public sealed class MirrorFolderPreviewRow
        {
            public string RelPath { get; set; }
            public int InactiveFiles { get; set; }
            public long InactiveBytes { get; set; }
            public int LivingFiles { get; set; }
            public long LivingBytes { get; set; }
            public string StatusLabel { get; set; }
            public bool IsMixed { get { return InactiveFiles > 0 && LivingFiles > 0; } }
            public string InactiveSizeStr { get { return FolderNode.FormatBytes(InactiveBytes); } }
            public string LivingSizeStr { get { return FolderNode.FormatBytes(LivingBytes); } }
            public string InactiveSummary { get { return InactiveFiles.ToString("N0") + " (" + InactiveSizeStr + ")"; } }
            public string LivingSummary { get { return LivingFiles.ToString("N0") + " (" + LivingSizeStr + ")"; } }
        }

        public sealed class MirrorArchivePreview
        {
            public string SourceRoot { get; set; }
            public int InactiveYears { get; set; }
            public bool UseAccessDate { get; set; }
            public DateTime CutoffDate { get; set; }
            public string ExtensionFilter { get; set; }
            public int TotalFiles { get; set; }
            public long TotalBytes { get; set; }
            public int ArchiveFilesCount { get; set; }
            public long ArchiveBytes { get; set; }
            public int LivingFilesCount { get; set; }
            public long LivingBytes { get; set; }
            public int MirrorSubfolderCount { get; set; }
            public int MixedFolderCount { get; set; }
            public List<string> EligibleFilePaths { get; set; }
            public List<string> AllSourceSubfolderRelPaths { get; set; }
            public List<MirrorFolderPreviewRow> FolderRows { get; set; }

            public MirrorArchivePreview()
            {
                EligibleFilePaths = new List<string>();
                AllSourceSubfolderRelPaths = new List<string>();
                FolderRows = new List<MirrorFolderPreviewRow>();
            }
        }

        public static MirrorArchivePreview BuildMirrorArchivePreview(
            FolderNode rootNode,
            int inactiveYears,
            bool useAccessDate,
            string extFilter,
            bool isEnglish)
        {
            var prev = new MirrorArchivePreview
            {
                SourceRoot = rootNode != null ? (rootNode.FullPath ?? "") : "",
                InactiveYears = inactiveYears > 0 ? inactiveYears : 2,
                UseAccessDate = useAccessDate,
                CutoffDate = DateTime.Now.AddDays(-(inactiveYears > 0 ? inactiveYears : 2) * 365.25),
                ExtensionFilter = string.IsNullOrWhiteSpace(extFilter) ? "ALL" : extFilter.Trim()
            };
            if (rootNode == null || string.IsNullOrWhiteSpace(rootNode.FullPath)) return prev;

            string rootNorm = rootNode.FullPath.TrimEnd('\\');
            bool hasExtFilter = !string.Equals(prev.ExtensionFilter, "ALL", StringComparison.OrdinalIgnoreCase);

            var stack = new Stack<FolderNode>();
            stack.Push(rootNode);
            var folderRows = new List<MirrorFolderPreviewRow>();

            while (stack.Count > 0)
            {
                var n = stack.Pop();
                if (n == null || n.IsVirtualFilesNode) continue;

                string nFull = (n.FullPath ?? "").TrimEnd('\\');
                string relDir = "";
                if (nFull.Length > rootNorm.Length && nFull.StartsWith(rootNorm + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    relDir = nFull.Substring(rootNorm.Length + 1);
                    prev.AllSourceSubfolderRelPaths.Add(relDir);
                }

                int dirInactFiles = 0, dirLiveFiles = 0;
                long dirInactBytes = 0, dirLiveBytes = 0;

                var files = n.DirectFiles;
                for (int i = 0; i < files.Count; i++)
                {
                    var f = files[i];
                    if (f == null || string.IsNullOrWhiteSpace(f.FullPath)) continue;
                    if (f.FullPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                        f.FullPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        continue;

                    prev.TotalFiles++;
                    prev.TotalBytes += f.RawSize;

                    DateTime refDt = useAccessDate
                        ? (f.LastAccessTime > DateTime.MinValue ? f.LastAccessTime : f.LastWriteTime)
                        : f.LastWriteTime;
                    bool isOld = (refDt > DateTime.MinValue && refDt <= prev.CutoffDate);
                    bool extOk = !hasExtFilter || string.Equals(f.Extension ?? "", prev.ExtensionFilter, StringComparison.OrdinalIgnoreCase);

                    if (isOld && extOk)
                    {
                        prev.ArchiveFilesCount++;
                        prev.ArchiveBytes += f.RawSize;
                        prev.EligibleFilePaths.Add(f.FullPath);
                        dirInactFiles++;
                        dirInactBytes += f.RawSize;
                    }
                    else
                    {
                        prev.LivingFilesCount++;
                        prev.LivingBytes += f.RawSize;
                        dirLiveFiles++;
                        dirLiveBytes += f.RawSize;
                    }
                }

                if (dirInactFiles > 0)
                {
                    prev.MirrorSubfolderCount++;
                    bool mixed = (dirLiveFiles > 0);
                    if (mixed) prev.MixedFolderCount++;
                    folderRows.Add(new MirrorFolderPreviewRow
                    {
                        RelPath = string.IsNullOrEmpty(relDir) ? (isEnglish ? "(Root folder)" : "(Racine)") : relDir,
                        InactiveFiles = dirInactFiles,
                        InactiveBytes = dirInactBytes,
                        LivingFiles = dirLiveFiles,
                        LivingBytes = dirLiveBytes,
                        StatusLabel = mixed
                            ? (isEnglish ? "Mixed (living files kept)" : "Mixte (vivants conservés)")
                            : (isEnglish ? "100% inactive" : "100 % inactif")
                    });
                }

                for (int s = 0; s < n.SubFolders.Count; s++) stack.Push(n.SubFolders[s]);
            }

            folderRows.Sort((a, b) => b.InactiveBytes.CompareTo(a.InactiveBytes));
            prev.FolderRows = folderRows;
            return prev;
        }

        public static bool IsDestinationInsideOrEqualSource(string sourceRoot, string destRoot)
        {
            if (string.IsNullOrWhiteSpace(sourceRoot) || string.IsNullOrWhiteSpace(destRoot)) return false;
            try
            {
                string s = Path.GetFullPath(sourceRoot).TrimEnd('\\');
                string d = Path.GetFullPath(destRoot).TrimEnd('\\');
                if (string.Equals(s, d, StringComparison.OrdinalIgnoreCase)) return true;
                return d.StartsWith(s + "\\", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        public static string ComputeMirrorEffectiveDestRoot(string sourceRoot, string selectedDestDir)
        {
            if (string.IsNullOrWhiteSpace(selectedDestDir)) return "";
            string destNorm = selectedDestDir.Trim().Replace('/', '\\');
            if (destNorm.Length < 245 && !destNorm.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                try { destNorm = Path.GetFullPath(destNorm); } catch { }
            }
            if (!(destNorm.Length == 3 && destNorm[1] == ':' && destNorm[2] == '\\'))
                destNorm = destNorm.TrimEnd('\\');

            string folderName = ExtractTopFolderName(sourceRoot);
            if (string.IsNullOrWhiteSpace(folderName)) return destNorm;

            string destLeaf = NativeWin32.GetFileNameSafeStr(destNorm);
            if (!string.IsNullOrWhiteSpace(destLeaf) &&
                string.Equals(destLeaf, folderName, StringComparison.OrdinalIgnoreCase))
            {
                return destNorm;
            }
            return NativeWin32.CombinePathSafe(destNorm, folderName);
        }

        public static string ExtractTopFolderName(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            string p = path.Trim().Replace('/', '\\');
            if (p.Length >= 2 && p[1] == ':' && (p.Length == 2 || (p.Length == 3 && p[2] == '\\')))
                return "Disque_" + char.ToUpperInvariant(p[0]);
            string leaf = NativeWin32.GetFileNameSafeStr(p.TrimEnd('\\'));
            if (string.IsNullOrWhiteSpace(leaf)) return "";
            char[] invalid = Path.GetInvalidFileNameChars();
            for (int i = 0; i < invalid.Length; i++) leaf = leaf.Replace(invalid[i], '_');
            return leaf.Trim();
        }

        public static ArchiveActionJob StartMirrorSelectiveArchive(
            MirrorArchivePreview preview,
            string destRootDir,
            string mirrorMode,
            bool mirrorAllFolders,
            bool pruneEmptySourceDirs,
            bool generateManifestAndIndex,
            bool isEnglish)
        {
            string cleanMode = string.Equals(mirrorMode, "MirrorDryRun", StringComparison.OrdinalIgnoreCase) ? "MirrorDryRun"
                : string.Equals(mirrorMode, "MirrorCopy", StringComparison.OrdinalIgnoreCase) ? "MirrorCopy"
                : "MirrorMove";
            var job = new ArchiveActionJob { Mode = cleanMode };
            int count = (preview != null && preview.EligibleFilePaths != null) ? preview.EligibleFilePaths.Count : 0;
            Volatile.Write(ref job._totalFiles, count);
            job.TaskHandle = Task.Run(() => RunMirrorSelectiveArchiveCore(preview, destRootDir, cleanMode, mirrorAllFolders, pruneEmptySourceDirs, generateManifestAndIndex, isEnglish, job));
            return job;
        }

        private static ArchiveActionResult RunMirrorSelectiveArchiveCore(
            MirrorArchivePreview preview,
            string destRootDir,
            string cleanMode,
            bool mirrorAllFolders,
            bool pruneEmptySourceDirs,
            bool generateManifestAndIndex,
            bool isEnglish,
            ArchiveActionJob job)
        {
            if (preview == null || preview.EligibleFilePaths == null || preview.EligibleFilePaths.Count == 0)
                return new ArchiveActionResult { Mode = cleanMode };

            if (IsDestinationInsideOrEqualSource(preview.SourceRoot, destRootDir))
                throw new InvalidOperationException(isEnglish
                    ? "The archive destination folder cannot be the same as or inside the source folder."
                    : "Le dossier d'archive de destination ne peut pas être identique au dossier source ni situé à l'intérieur de celui-ci.");

            string destFull = ComputeMirrorEffectiveDestRoot(preview.SourceRoot, destRootDir).TrimEnd('\\');
            NativeWin32.CreateDirectoryRecursiveSafe(destFull);
            string destPrefix = destFull + "\\";

            // Mode Simulation à blanc (Dry-Run) : aucun fichier déplacé, génère uniquement le plan CSV exact
            if (string.Equals(cleanMode, "MirrorDryRun", StringComparison.OrdinalIgnoreCase))
            {
                var dryRes = new ArchiveActionResult { Mode = "MirrorDryRun", DestinationRoot = destFull };
                CancellationToken ct = job.Cts.Token;
                job._phaseLabel = isEnglish ? "Generating Dry-Run mirror archive plan (CSV)..." : "Génération du plan de simulation miroir (CSV)...";
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                var lines = new List<string>(preview.EligibleFilePaths.Count + 1);
                lines.Add("CheminOrigine;CheminArchiveMiroir;SousDossierRelatif;TailleOctets;DerniereModif;ActionPrevue");

                long totalB = 0;
                for (int i = 0; i < preview.EligibleFilePaths.Count; i++)
                {
                    if (ct.IsCancellationRequested) { dryRes.WasCancelled = true; break; }
                    string src = preview.EligibleFilePaths[i];
                    job._currentFile = NativeWin32.GetFileNameSafeStr(src);
                    string rel = BuildSafeRelativePath(src, preview.SourceRoot, true);
                    string target = NativeWin32.CombinePathSafe(destFull, rel);
                    string relDir = NativeWin32.GetParentPathSafe(rel);
                    long sz = 0;
                    string modStr = "";
                    try
                    {
                        long flen; DateTime cDt, wDt;
                        if (NativeWin32.TryGetFileMetaSafe(src, out flen, out cDt, out wDt))
                        {
                            sz = flen;
                            if (wDt > DateTime.MinValue) modStr = wDt.ToString("yyyy-MM-dd HH:mm");
                        }
                    }
                    catch { }
                    totalB += sz;
                    dryRes.SucceededCount++;
                    dryRes.ProcessedBytes += sz;
                    dryRes.Items.Add(new ArchiveActionItem { SourcePath = src, DestPath = target, SizeBytes = sz, Succeeded = true });
                    lines.Add(string.Join(";", new string[] {
                        CsvEscape(src), CsvEscape(target), CsvEscape(relDir), sz.ToString(), CsvEscape(modStr), "SIMULATION_MIROIR"
                    }));
                    Interlocked.Increment(ref job._processedFiles);
                    Interlocked.Increment(ref job._succeededFiles);
                    Interlocked.Add(ref job._processedBytes, sz);
                }
                Interlocked.Exchange(ref job._totalBytes, totalB);
                dryRes.ManifestCsvPath = NativeWin32.CombinePathSafe(destFull, "TreeGauge_Simulation_Miroir_" + stamp + ".csv");
                File.WriteAllLines(dryRes.ManifestCsvPath, lines.ToArray(), new System.Text.UTF8Encoding(true));
                job._phaseLabel = dryRes.WasCancelled ? "Simulation interrompue" : "Simulation miroir terminée";
                return dryRes;
            }

            // Si demandé, pré-crée l'intégralité de l'arborescence miroir (compatible chemins longs \\?\)
            if (mirrorAllFolders && preview.AllSourceSubfolderRelPaths != null && preview.AllSourceSubfolderRelPaths.Count > 0)
            {
                job._phaseLabel = isEnglish ? "Creating complete mirrored folder tree..." : "Création de l'arborescence miroir complète...";
                for (int d = 0; d < preview.AllSourceSubfolderRelPaths.Count; d++)
                {
                    if (job.Cts.IsCancellationRequested) break;
                    string relD = preview.AllSourceSubfolderRelPaths[d];
                    if (string.IsNullOrWhiteSpace(relD)) continue;
                    try
                    {
                        string candDir = NativeWin32.CombinePathSafe(destFull, relD);
                        if (candDir.StartsWith(destPrefix, StringComparison.OrdinalIgnoreCase))
                            NativeWin32.CreateDirectoryRecursiveSafe(candDir);
                    }
                    catch { }
                }
            }

            bool isMove = string.Equals(cleanMode, "MirrorMove", StringComparison.OrdinalIgnoreCase);
            var res = RunArchiveCore(
                preview.EligibleFilePaths,
                preview.SourceRoot,
                destFull,
                isMove ? "Move" : "Copy",
                true, // Arborescence miroir TOUJOURS activée
                generateManifestAndIndex,
                false, // Index HTML interactif généré ci-dessous au même format que l'archivage Azure Storage
                preview.SourceRoot,
                isEnglish,
                job);
            res.Mode = cleanMode;

            // Génération de l'index HTML interactif (EXACT même format 3 onglets que le bouton Azure Storage) + CSV groupé par dossier
            if (generateManifestAndIndex && res.SucceededCount > 0 && !res.WasCancelled)
            {
                try
                {
                    job._phaseLabel = isEnglish
                        ? "Writing interactive Azure-format HTML & CSV index..."
                        : "Écriture de l'index HTML interactif (format Azure Storage) & CSV...";

                    string dirTypeLbl = isEnglish ? "Folder" : "Dossier";
                    var indexedFiles = new List<AzureIndexedFile>(res.SucceededCount);
                    long totalIdxBytes = 0;

                    for (int i = 0; i < res.Items.Count; i++)
                    {
                        var mi = res.Items[i];
                        if (mi == null || !mi.Succeeded || string.IsNullOrWhiteSpace(mi.DestPath)) continue;

                        string destFile = mi.DestPath;
                        string name = NativeWin32.GetFileNameSafeStr(destFile);
                        int dotI = name.LastIndexOf('.');
                        string ext = (dotI > 0 && dotI < name.Length - 1) ? name.Substring(dotI).ToLowerInvariant() : "(sans)";
                        string parentDir = NativeWin32.GetParentPathSafe(destFile);
                        if (string.IsNullOrWhiteSpace(parentDir)) parentDir = destFull;

                        long sz = mi.SizeBytes;
                        string modStr = "";
                        string accStr = "";
                        try
                        {
                            long flen; DateTime cDt, wDt;
                            if (NativeWin32.TryGetFileMetaSafe(destFile, out flen, out cDt, out wDt))
                            {
                                if (sz <= 0 && flen > 0) sz = flen;
                                if (wDt > DateTime.MinValue)
                                {
                                    modStr = wDt.ToString("yyyy-MM-dd HH:mm");
                                    accStr = wDt.ToString("yyyy-MM-dd");
                                }
                            }
                        }
                        catch { }

                        indexedFiles.Add(new AzureIndexedFile
                        {
                            SelectionType = dirTypeLbl,
                            SourceFolder = destFull,
                            ParentDir = parentDir,
                            Name = name,
                            RelPath = BuildAzureRelPath(destFile, destFull),
                            Extension = ext,
                            SizeBytes = sz,
                            ModStr = modStr,
                            AccStr = accStr,
                            FullPath = destFile
                        });
                        totalIdxBytes += sz;
                    }

                    if (indexedFiles.Count > 0)
                    {
                        var targets = new List<AzureTransferTarget>
                        {
                            new AzureTransferTarget
                            {
                                Kind = "Folder",
                                TargetPath = destFull,
                                FileCount = indexedFiles.Count,
                                TotalBytes = totalIdxBytes
                            }
                        };

                        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                        string srcSlug = SanitizeFileSlug(NativeWin32.GetFileNameSafeStr(preview.SourceRoot));
                        string baseName = "index_miroir_" + srcSlug + "_" + stamp;
                        string idxCsvPath = NativeWin32.CombinePathSafe(destFull, baseName + ".csv");
                        string idxHtmlPath = NativeWin32.CombinePathSafe(destFull, baseName + ".html");
                        string mirrorSub = isEnglish
                            ? "Temporary mirrored folder tree built on the local file server (inactive files only — living data kept untouched). Expand folders below to upload them into Azure Storage Explorer, and drop these lightweight HTML + CSV index files into your Azure container for offline search."
                            : "Arborescence miroir temporaire générée sur le serveur de fichiers local (données inactives uniquement — données vivantes conservées en place). Dépliez progressivement les dossiers ci-dessous pour les charger dans Azure Storage Explorer, puis déposez ces fichiers légers (HTML + CSV) dans votre conteneur Azure pour retrouver vos fichiers hors ligne.";

                        res.IndexCsvPath = WriteAzureIndexCsv(idxCsvPath, indexedFiles, isEnglish);
                        res.IndexHtmlPath = WriteAzureTransferReportHtml(
                            idxHtmlPath,
                            NativeWin32.GetFileNameSafeStr(idxCsvPath),
                            targets,
                            indexedFiles,
                            baseName,
                            preview.SourceRoot,
                            isEnglish,
                            mirrorSub);
                    }
                }
                catch { }
            }

            // Nettoyage optionnel des sous-dossiers source devenus 100 % vides (compatible chemins longs \\?\)
            if (isMove && pruneEmptySourceDirs && !res.WasCancelled && res.SucceededCount > 0)
            {
                try
                {
                    job._phaseLabel = isEnglish ? "Cleaning empty source subfolders..." : "Nettoyage des sous-dossiers source devenus vides...";
                    string srcRootNorm = preview.SourceRoot.Trim().TrimEnd('\\');
                    string srcRootPrefix = srcRootNorm + "\\";
                    var candidateDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < res.Items.Count; i++)
                    {
                        if (!res.Items[i].Succeeded) continue;
                        string cur = NativeWin32.GetParentPathSafe(res.Items[i].SourcePath);
                        while (!string.IsNullOrEmpty(cur))
                        {
                            string cNorm = cur.TrimEnd('\\');
                            if (!cNorm.StartsWith(srcRootPrefix, StringComparison.OrdinalIgnoreCase)) break;
                            candidateDirs.Add(cNorm);
                            cur = NativeWin32.GetParentPathSafe(cNorm);
                        }
                    }
                    var sortedDeepest = candidateDirs.OrderByDescending(x => x.Length).ToList();
                    foreach (var dir in sortedDeepest)
                    {
                        NativeWin32.RemoveDirectoryIfEmptySafe(dir);
                    }
                }
                catch { }
            }

            return res;
        }

        // =====================================================================
        // CONNECTEUR AZURE STORAGE EXPLORER (DURCI — ZÉRO AZCOPY)
        // =====================================================================
        public static string FindStorageExplorerExecutable()
        {
            try
            {
                // Sécurité : uniquement les emplacements d'installation officiels Microsoft (zéro chemin modifiable / HKCU)
                var candidates = new List<string>();
                string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string progFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

                if (!string.IsNullOrEmpty(progFiles))
                    candidates.Add(Path.Combine(progFiles, "Microsoft Azure Storage Explorer", "StorageExplorer.exe"));
                if (!string.IsNullOrEmpty(progFilesX86))
                    candidates.Add(Path.Combine(progFilesX86, "Microsoft Azure Storage Explorer", "StorageExplorer.exe"));
                if (!string.IsNullOrEmpty(localApp))
                    candidates.Add(Path.Combine(localApp, "Programs", "Microsoft Azure Storage Explorer", "StorageExplorer.exe"));

                for (int i = 0; i < candidates.Count; i++)
                {
                    try
                    {
                        if (!string.IsNullOrWhiteSpace(candidates[i]) && File.Exists(candidates[i]))
                            return Path.GetFullPath(candidates[i]);
                    }
                    catch { }
                }
            }
            catch { }
            return "";
        }

        public static bool ValidateStorageExplorerDeepLink(string rawUri)
        {
            if (string.IsNullOrWhiteSpace(rawUri)) return false;
            string t = rawUri.Trim();
            if (t.Length > 2048) return false;
            if (!t.StartsWith("storageexplorer://", StringComparison.OrdinalIgnoreCase)) return false;
            for (int i = 0; i < t.Length; i++)
            {
                char c = t[i];
                if (c < 32 || c == '"' || c == '\'' || c == '`' || c == '|' || c == ';') return false;
            }
            Uri u;
            return Uri.TryCreate(t, UriKind.Absolute, out u) && string.Equals(u.Scheme, "storageexplorer", StringComparison.OrdinalIgnoreCase);
        }

    }

}
