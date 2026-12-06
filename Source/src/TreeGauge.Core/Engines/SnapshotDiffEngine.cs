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
    public class SnapshotFolderEntry
    {
        public string RelativePath { get; set; }
        public long RawSize { get; set; }
        public long AllocatedSize { get; set; }
        public int FilesCount { get; set; }
        public int FoldersCount { get; set; }
    }

    public class SnapshotFileEntry
    {
        public string RelativePath { get; set; }
        public string Name { get; set; }
        public long RawSize { get; set; }
        public long LastWriteUtcTicks { get; set; }
    }

    public class SnapshotData
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public string CreatedAt { get; set; }
        public string RootPath { get; set; }
        public long TotalRawSize { get; set; }
        public long TotalAllocatedSize { get; set; }
        public int TotalFiles { get; set; }
        public int TotalFolders { get; set; }
        public List<SnapshotFolderEntry> Folders { get; set; }
        public List<SnapshotFileEntry> Files { get; set; }

        public SnapshotData()
        {
            Folders = new List<SnapshotFolderEntry>();
            Files = new List<SnapshotFileEntry>();
        }
    }

    public class DiffFolderItem
    {
        public string StatusCode { get; set; }
        public string StatusLabel { get; set; }
        public string RelativePath { get; set; }
        public string DisplayPath { get; set; }
        public long SizeA { get; set; }
        public long SizeB { get; set; }
        public long DeltaRawSize { get; set; }
        public double DeltaPct { get; set; }
        public int FilesA { get; set; }
        public int FilesB { get; set; }
        public int DeltaFiles { get; set; }
        public string FullPathB { get; set; }
        public string FullPathA { get; set; }
        public Brush StatusBrush { get; set; }
        public Brush DeltaBrush { get; set; }

        public string SizeAStr { get { return FolderNode.FormatBytes(SizeA); } }
        public string SizeBStr { get { return FolderNode.FormatBytes(SizeB); } }
        public string DeltaStr
        {
            get
            {
                if (DeltaRawSize == 0) return "0 o";
                string sign = DeltaRawSize > 0 ? "+" : "-";
                return sign + FolderNode.FormatBytes(Math.Abs(DeltaRawSize));
            }
        }
        public string DeltaPctStr
        {
            get
            {
                if (SizeA <= 0) return SizeB > 0 ? "+100 %" : "0 %";
                return string.Format("{0:+0.#;-0.#;0} %", DeltaPct);
            }
        }
        public string DeltaFilesStr
        {
            get { return string.Format("{0:+0;-0;0}", DeltaFiles); }
        }
        public string TargetPath
        {
            get { return !string.IsNullOrEmpty(FullPathB) ? FullPathB : FullPathA; }
        }
    }

    public class DiffFileItem
    {
        public string StatusCode { get; set; }
        public string StatusLabel { get; set; }
        public string Name { get; set; }
        public string RelativePath { get; set; }
        public long SizeA { get; set; }
        public long SizeB { get; set; }
        public long DeltaRawSize { get; set; }
        public DateTime ModifA { get; set; }
        public DateTime ModifB { get; set; }
        public string FullPathB { get; set; }
        public string FullPathA { get; set; }
        public Brush StatusBrush { get; set; }
        public Brush DeltaBrush { get; set; }

        public string SizeAStr { get { return FolderNode.FormatBytes(SizeA); } }
        public string SizeBStr { get { return FolderNode.FormatBytes(SizeB); } }
        public string DeltaStr
        {
            get
            {
                if (DeltaRawSize == 0) return "0 o";
                string sign = DeltaRawSize > 0 ? "+" : "-";
                return sign + FolderNode.FormatBytes(Math.Abs(DeltaRawSize));
            }
        }
        public string ModifAStr { get { return ModifA == DateTime.MinValue ? "—" : ModifA.ToString("yyyy-MM-dd HH:mm"); } }
        public string ModifBStr { get { return ModifB == DateTime.MinValue ? "—" : ModifB.ToString("yyyy-MM-dd HH:mm"); } }
        public string TargetPath
        {
            get { return !string.IsNullOrEmpty(FullPathB) ? FullPathB : FullPathA; }
        }
    }

    public class SnapshotDiffResult
    {
        public long NetDeltaBytes { get; set; }
        public long AddedBytes { get; set; }
        public long RemovedBytes { get; set; }
        public int AddedCount { get; set; }
        public int RemovedCount { get; set; }
        public int ModifiedCount { get; set; }
        public int UnchangedCount { get; set; }
        public List<DiffFolderItem> FolderRows { get; set; }
        public List<DiffFileItem> FileRows { get; set; }

        public SnapshotDiffResult()
        {
            FolderRows = new List<DiffFolderItem>();
            FileRows = new List<DiffFileItem>();
        }
    }

    public static class SnapshotDiffEngine
    {
        private static readonly Brush AddedBrush;
        private static readonly Brush RemovedBrush;
        private static readonly Brush ModifiedBrush;
        private static readonly Brush NeutralBrush;

        static SnapshotDiffEngine()
        {
            var a = new SolidColorBrush(Color.FromRgb(5, 150, 105)); a.Freeze(); AddedBrush = a;
            var r = new SolidColorBrush(Color.FromRgb(220, 38, 38)); r.Freeze(); RemovedBrush = r;
            var m = new SolidColorBrush(Color.FromRgb(217, 119, 6)); m.Freeze(); ModifiedBrush = m;
            var n = new SolidColorBrush(Color.FromRgb(71, 85, 105)); n.Freeze(); NeutralBrush = n;
        }

        public static SnapshotData CaptureFromRoot(FolderNode root, string id, string label)
        {
            var snap = new SnapshotData
            {
                Id = id,
                Label = label,
                CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                RootPath = root != null ? root.FullPath : "",
                TotalRawSize = root != null ? root.RawSize : 0,
                TotalAllocatedSize = root != null ? root.AllocatedSize : 0,
                TotalFiles = root != null ? root.TotalFilesCount : 0,
                TotalFolders = root != null ? root.TotalFoldersCount : 0
            };
            if (root == null) return snap;

            string normRoot = (root.FullPath != null ? root.FullPath : "").Replace('/', '\\').TrimEnd('\\');
            var stack = new Stack<FolderNode>();
            stack.Push(root);

            while (stack.Count > 0)
            {
                var n = stack.Pop();
                if (n.IsVirtualFilesNode) continue;

                string normFull = (n.FullPath != null ? n.FullPath : "").Replace('/', '\\').TrimEnd('\\');
                string relFolder = "";
                if (!string.IsNullOrEmpty(normRoot) && normFull.Length > normRoot.Length &&
                    normFull.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase))
                {
                    relFolder = normFull.Substring(normRoot.Length).TrimStart('\\');
                }
                string folderKey = string.IsNullOrEmpty(relFolder) ? "." : relFolder;

                snap.Folders.Add(new SnapshotFolderEntry
                {
                    RelativePath = folderKey,
                    RawSize = n.RawSize,
                    AllocatedSize = n.AllocatedSize,
                    FilesCount = n.TotalFilesCount,
                    FoldersCount = n.TotalFoldersCount
                });

                var direct = n.DirectFiles;
                for (int i = 0; i < direct.Count; i++)
                {
                    var f = direct[i];
                    string relFile = string.IsNullOrEmpty(relFolder) ? f.Name : (relFolder + "\\" + f.Name);
                    long ticks = 0;
                    try { ticks = f.LastWriteTime.ToUniversalTime().Ticks; } catch { ticks = f.LastWriteTime.Ticks; }

                    snap.Files.Add(new SnapshotFileEntry
                    {
                        RelativePath = relFile,
                        Name = f.Name,
                        RawSize = f.RawSize,
                        LastWriteUtcTicks = ticks
                    });
                }

                var subs = n.SubFolders;
                for (int i = 0; i < subs.Count; i++) stack.Push(subs[i]);
            }

            return snap;
        }

        private static DateTime TicksToLocal(long utcTicks)
        {
            if (utcTicks <= 0) return DateTime.MinValue;
            try
            {
                if (utcTicks > DateTime.MaxValue.Ticks) return DateTime.MaxValue;
                return new DateTime(utcTicks, DateTimeKind.Utc).ToLocalTime();
            }
            catch { return DateTime.MinValue; }
        }

        private static string CombineFullPath(string rootPath, string relPath)
        {
            string r = (rootPath != null ? rootPath : "").Replace('/', '\\').TrimEnd('\\');
            if (string.IsNullOrEmpty(relPath) || relPath == ".") return r;
            return r + "\\" + relPath.TrimStart('\\');
        }

        public static SnapshotDiffResult Compare(SnapshotData snapA, SnapshotData snapB)
        {
            var res = new SnapshotDiffResult();
            if (snapA == null || snapB == null) return res;

            string rootA = snapA.RootPath != null ? snapA.RootPath : "";
            string rootB = snapB.RootPath != null ? snapB.RootPath : "";

            // 1. Comparaison des dossiers
            var mapA = new Dictionary<string, SnapshotFolderEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var fa in snapA.Folders)
            {
                string k = string.IsNullOrEmpty(fa.RelativePath) ? "." : fa.RelativePath;
                if (!mapA.ContainsKey(k)) mapA[k] = fa;
            }

            var mapB = new Dictionary<string, SnapshotFolderEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var fb in snapB.Folders)
            {
                string k = string.IsNullOrEmpty(fb.RelativePath) ? "." : fb.RelativePath;
                if (!mapB.ContainsKey(k)) mapB[k] = fb;
            }

            var allFolderKeys = new HashSet<string>(mapA.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (var k in mapB.Keys) allFolderKeys.Add(k);

            foreach (var k in allFolderKeys)
            {
                SnapshotFolderEntry fa;
                SnapshotFolderEntry fb;
                bool hasA = mapA.TryGetValue(k, out fa);
                bool hasB = mapB.TryGetValue(k, out fb);

                long szA = hasA ? fa.RawSize : 0L;
                long szB = hasB ? fb.RawSize : 0L;
                long delta = szB - szA;
                int fcA = hasA ? fa.FilesCount : 0;
                int fcB = hasB ? fb.FilesCount : 0;
                int df = fcB - fcA;

                string code, label;
                Brush stBrush;
                if (!hasA && hasB)
                {
                    code = "Added"; label = "+ Ajouté"; stBrush = AddedBrush;
                }
                else if (hasA && !hasB)
                {
                    code = "Removed"; label = "- Supprimé"; stBrush = RemovedBrush;
                }
                else if (delta != 0 || df != 0)
                {
                    code = "Modified"; label = "~ Modifié"; stBrush = ModifiedBrush;
                }
                else
                {
                    code = "Unchanged"; label = "= Inchangé"; stBrush = NeutralBrush;
                }

                double pct = 0.0;
                if (szA > 0) pct = Math.Round((double)delta / (double)szA * 100.0, 1);
                else if (szB > 0) pct = 100.0;

                Brush dBrush = NeutralBrush;
                if (delta > 0) dBrush = AddedBrush;
                else if (delta < 0) dBrush = RemovedBrush;

                res.FolderRows.Add(new DiffFolderItem
                {
                    StatusCode = code,
                    StatusLabel = label,
                    RelativePath = k,
                    DisplayPath = (k == "." ? (string.IsNullOrEmpty(rootB) ? rootA : rootB) : k),
                    SizeA = szA,
                    SizeB = szB,
                    DeltaRawSize = delta,
                    DeltaPct = pct,
                    FilesA = fcA,
                    FilesB = fcB,
                    DeltaFiles = df,
                    FullPathB = hasB ? CombineFullPath(rootB, k) : "",
                    FullPathA = hasA ? CombineFullPath(rootA, k) : "",
                    StatusBrush = stBrush,
                    DeltaBrush = dBrush
                });
            }

            res.FolderRows.Sort((x, y) => Math.Abs(y.DeltaRawSize).CompareTo(Math.Abs(x.DeltaRawSize)));

            // 2. Comparaison des fichiers
            var fileMapA = new Dictionary<string, SnapshotFileEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var fia in snapA.Files)
            {
                if (!string.IsNullOrEmpty(fia.RelativePath) && !fileMapA.ContainsKey(fia.RelativePath))
                    fileMapA[fia.RelativePath] = fia;
            }

            var fileMapB = new Dictionary<string, SnapshotFileEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var fib in snapB.Files)
            {
                if (!string.IsNullOrEmpty(fib.RelativePath) && !fileMapB.ContainsKey(fib.RelativePath))
                    fileMapB[fib.RelativePath] = fib;
            }

            var allFileKeys = new HashSet<string>(fileMapA.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (var k in fileMapB.Keys) allFileKeys.Add(k);

            long addedBytes = 0, removedBytes = 0;
            int addedCnt = 0, removedCnt = 0, modCnt = 0, unchCnt = 0;

            foreach (var k in allFileKeys)
            {
                SnapshotFileEntry fia;
                SnapshotFileEntry fib;
                bool hasA = fileMapA.TryGetValue(k, out fia);
                bool hasB = fileMapB.TryGetValue(k, out fib);

                long szA = hasA ? fia.RawSize : 0L;
                long szB = hasB ? fib.RawSize : 0L;
                long delta = szB - szA;
                long tA = hasA ? fia.LastWriteUtcTicks : 0L;
                long tB = hasB ? fib.LastWriteUtcTicks : 0L;

                string code, label;
                Brush stBrush;
                if (!hasA && hasB)
                {
                    code = "Added"; label = "+ Ajouté"; stBrush = AddedBrush;
                    addedBytes += szB; addedCnt++;
                }
                else if (hasA && !hasB)
                {
                    code = "Removed"; label = "- Supprimé"; stBrush = RemovedBrush;
                    removedBytes += szA; removedCnt++;
                }
                else if (delta != 0 || Math.Abs(tB - tA) > 20000000L)
                {
                    code = "Modified"; label = "~ Modifié"; stBrush = ModifiedBrush;
                    modCnt++;
                }
                else
                {
                    code = "Unchanged"; label = "= Inchangé"; stBrush = NeutralBrush;
                    unchCnt++;
                }

                Brush dBrush = NeutralBrush;
                if (delta > 0) dBrush = AddedBrush;
                else if (delta < 0) dBrush = RemovedBrush;

                string nm = hasB ? fib.Name : (hasA ? fia.Name : k);
                res.FileRows.Add(new DiffFileItem
                {
                    StatusCode = code,
                    StatusLabel = label,
                    Name = nm,
                    RelativePath = k,
                    SizeA = szA,
                    SizeB = szB,
                    DeltaRawSize = delta,
                    ModifA = hasA ? TicksToLocal(tA) : DateTime.MinValue,
                    ModifB = hasB ? TicksToLocal(tB) : DateTime.MinValue,
                    FullPathB = hasB ? CombineFullPath(rootB, k) : "",
                    FullPathA = hasA ? CombineFullPath(rootA, k) : "",
                    StatusBrush = stBrush,
                    DeltaBrush = dBrush
                });
            }

            res.FileRows.Sort((x, y) => Math.Abs(y.DeltaRawSize).CompareTo(Math.Abs(x.DeltaRawSize)));

            res.NetDeltaBytes = snapB.TotalRawSize - snapA.TotalRawSize;
            res.AddedBytes = addedBytes;
            res.RemovedBytes = removedBytes;
            res.AddedCount = addedCnt;
            res.RemovedCount = removedCnt;
            res.ModifiedCount = modCnt;
            res.UnchangedCount = unchCnt;
            return res;
        }

        public static List<DiffFolderItem> FilterFolders(List<DiffFolderItem> rows, bool showAdded, bool showRemoved, bool showModified, bool showUnchanged, string searchQuery)
        {
            var res = new List<DiffFolderItem>();
            if (rows == null) return res;
            string q = string.IsNullOrWhiteSpace(searchQuery) ? "" : searchQuery.Trim();

            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                bool okStatus = (r.StatusCode == "Added" && showAdded) ||
                                (r.StatusCode == "Removed" && showRemoved) ||
                                (r.StatusCode == "Modified" && showModified) ||
                                (r.StatusCode == "Unchanged" && showUnchanged);
                if (!okStatus) continue;
                if (!string.IsNullOrEmpty(q) &&
                    (r.DisplayPath == null || r.DisplayPath.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0))
                    continue;
                res.Add(r);
            }
            return res;
        }

        public static List<DiffFileItem> FilterFiles(List<DiffFileItem> rows, bool showAdded, bool showRemoved, bool showModified, bool showUnchanged, string searchQuery)
        {
            var res = new List<DiffFileItem>();
            if (rows == null) return res;
            string q = string.IsNullOrWhiteSpace(searchQuery) ? "" : searchQuery.Trim();

            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                bool okStatus = (r.StatusCode == "Added" && showAdded) ||
                                (r.StatusCode == "Removed" && showRemoved) ||
                                (r.StatusCode == "Modified" && showModified) ||
                                (r.StatusCode == "Unchanged" && showUnchanged);
                if (!okStatus) continue;
                if (!string.IsNullOrEmpty(q))
                {
                    bool mName = (r.Name != null && r.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
                    bool mPath = (r.RelativePath != null && r.RelativePath.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!mName && !mPath) continue;
                }
                res.Add(r);
            }
            return res;
        }

        public static List<DiffFolderItem> GetFolderPage(List<DiffFolderItem> rows, int pageIndex, int pageSize)
        {
            if (rows == null || rows.Count == 0) return new List<DiffFolderItem>();
            if (pageSize <= 0 || rows.Count <= pageSize) return new List<DiffFolderItem>(rows);
            int skip = (pageIndex - 1) * pageSize;
            if (skip < 0) skip = 0;
            if (skip >= rows.Count) return new List<DiffFolderItem>();
            return rows.GetRange(skip, Math.Min(pageSize, rows.Count - skip));
        }

        public static List<DiffFileItem> GetFilePage(List<DiffFileItem> rows, int pageIndex, int pageSize)
        {
            if (rows == null || rows.Count == 0) return new List<DiffFileItem>();
            if (pageSize <= 0 || rows.Count <= pageSize) return new List<DiffFileItem>(rows);
            int skip = (pageIndex - 1) * pageSize;
            if (skip < 0) skip = 0;
            if (skip >= rows.Count) return new List<DiffFileItem>();
            return rows.GetRange(skip, Math.Min(pageSize, rows.Count - skip));
        }
    }

    public class SnapshotSelectorItem
    {
        public string Display { get; set; }
        public string FilePath { get; set; }
        public bool IsLive { get; set; }
        public override string ToString() { return Display != null ? Display : ""; }
    }

    public static class SnapshotStore
    {
        private static readonly byte[] MagicV2 = new byte[] { (byte)'D', (byte)'Z', (byte)'S', (byte)'N', (byte)'2', (byte)'S', (byte)'I', (byte)'G' };
        private const int MaxSnapshotFileBytes = 256 * 1024 * 1024; // 256 Mo max compressé
        private const int MaxSnapshotFolders   = 2000000;           // 2 M dossiers max
        private const int MaxSnapshotFiles     = 10000000;          // 10 M fichiers max
        private const int MaxInitialCapacity   = 65536;             // Évite toute allocation OOM sur en-tête forgé

        private static byte[] ReadAndVerifyCompressedPayload(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return null;
            var fi = new FileInfo(filePath);
            if (fi.Length < 40 || fi.Length > MaxSnapshotFileBytes) return null;

            byte[] all = File.ReadAllBytes(filePath);
            if (all.Length < 40) return null;

            // Vérification stricte de l'en-tête signé DZSN2SIG (rejette tout snapshot non signé ou altéré)
            for (int i = 0; i < 8; i++)
            {
                if (all[i] != MagicV2[i]) return null;
            }

            byte[] storedHmac = new byte[32];
            Buffer.BlockCopy(all, 8, storedHmac, 0, 32);

            int gzLen = all.Length - 40;
            byte[] gzPayload = new byte[gzLen];
            Buffer.BlockCopy(all, 40, gzPayload, 0, gzLen);

            if (!JsonIntegrityHelper.VerifyBytesHmac(gzPayload, storedHmac))
            {
                return null;
            }
            return gzPayload;
        }

        public static void SaveBinary(string filePath, SnapshotData snap)
        {
            byte[] gzPayload;
            using (var ms = new MemoryStream())
            {
                using (var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionMode.Compress, true))
                using (var bw = new BinaryWriter(gz, System.Text.Encoding.UTF8, true))
                {
                    bw.Write("DZSN1701");
                    bw.Write(snap.Id != null ? snap.Id : "");
                    bw.Write(snap.Label != null ? snap.Label : "");
                    bw.Write(snap.CreatedAt != null ? snap.CreatedAt : "");
                    bw.Write(snap.RootPath != null ? snap.RootPath : "");
                    bw.Write(snap.TotalRawSize);
                    bw.Write(snap.TotalAllocatedSize);
                    bw.Write(snap.TotalFiles);
                    bw.Write(snap.TotalFolders);

                    int fCount = snap.Folders != null ? Math.Min(snap.Folders.Count, MaxSnapshotFolders) : 0;
                    bw.Write(fCount);
                    for (int i = 0; i < fCount; i++)
                    {
                        var fd = snap.Folders[i];
                        bw.Write(fd.RelativePath != null ? fd.RelativePath : "");
                        bw.Write(fd.RawSize);
                        bw.Write(fd.AllocatedSize);
                        bw.Write(fd.FilesCount);
                        bw.Write(fd.FoldersCount);
                    }

                    int iCount = snap.Files != null ? Math.Min(snap.Files.Count, MaxSnapshotFiles) : 0;
                    bw.Write(iCount);
                    for (int i = 0; i < iCount; i++)
                    {
                        var fi = snap.Files[i];
                        bw.Write(fi.RelativePath != null ? fi.RelativePath : "");
                        bw.Write(fi.Name != null ? fi.Name : "");
                        bw.Write(fi.RawSize);
                        bw.Write(fi.LastWriteUtcTicks);
                    }
                }
                gzPayload = ms.ToArray();
            }

            byte[] hmac = JsonIntegrityHelper.ComputeBytesHmac(gzPayload);
            string tmp = filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(MagicV2, 0, MagicV2.Length);
                    fs.Write(hmac, 0, hmac.Length);
                    fs.Write(gzPayload, 0, gzPayload.Length);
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

        public static SnapshotSelectorItem ReadHeaderOnly(string filePath)
        {
            byte[] gzPayload = ReadAndVerifyCompressedPayload(filePath);
            if (gzPayload == null) return null;

            using (var ms = new MemoryStream(gzPayload, false))
            using (var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionMode.Decompress))
            using (var br = new BinaryReader(gz, System.Text.Encoding.UTF8))
            {
                string magic = br.ReadString();
                if (magic != "DZSN1701") return null;
                string id = br.ReadString();
                string label = br.ReadString();
                string createdAt = br.ReadString();
                string rootPath = br.ReadString();
                long totalRaw = br.ReadInt64();
                long totalAlloc = br.ReadInt64();
                int totalFiles = br.ReadInt32();
                int totalFolders = br.ReadInt32();

                string disp = string.Format("[Snap] {0} — {1} ({2})", createdAt, label, FolderNode.FormatBytes(totalRaw));
                return new SnapshotSelectorItem
                {
                    Display = disp,
                    FilePath = filePath,
                    IsLive = false
                };
            }
        }

        public static SnapshotData LoadBinary(string filePath)
        {
            byte[] gzPayload = ReadAndVerifyCompressedPayload(filePath);
            if (gzPayload == null) return null;

            using (var ms = new MemoryStream(gzPayload, false))
            using (var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionMode.Decompress))
            using (var br = new BinaryReader(gz, System.Text.Encoding.UTF8))
            {
                string magic = br.ReadString();
                if (magic != "DZSN1701") return null;

                var snap = new SnapshotData();
                snap.Id = br.ReadString();
                snap.Label = br.ReadString();
                snap.CreatedAt = br.ReadString();
                snap.RootPath = br.ReadString();
                snap.TotalRawSize = br.ReadInt64();
                snap.TotalAllocatedSize = br.ReadInt64();
                snap.TotalFiles = br.ReadInt32();
                snap.TotalFolders = br.ReadInt32();

                int fCount = br.ReadInt32();
                if (fCount < 0 || fCount > MaxSnapshotFolders)
                {
                    throw new InvalidDataException("Snapshot invalide : nombre de dossiers hors limites (" + fCount + ").");
                }
                snap.Folders = new List<SnapshotFolderEntry>(Math.Min(fCount, MaxInitialCapacity));
                for (int i = 0; i < fCount; i++)
                {
                    snap.Folders.Add(new SnapshotFolderEntry
                    {
                        RelativePath = br.ReadString(),
                        RawSize = br.ReadInt64(),
                        AllocatedSize = br.ReadInt64(),
                        FilesCount = br.ReadInt32(),
                        FoldersCount = br.ReadInt32()
                    });
                }

                int iCount = br.ReadInt32();
                if (iCount < 0 || iCount > MaxSnapshotFiles)
                {
                    throw new InvalidDataException("Snapshot invalide : nombre de fichiers hors limites (" + iCount + ").");
                }
                snap.Files = new List<SnapshotFileEntry>(Math.Min(iCount, MaxInitialCapacity));
                for (int i = 0; i < iCount; i++)
                {
                    snap.Files.Add(new SnapshotFileEntry
                    {
                        RelativePath = br.ReadString(),
                        Name = br.ReadString(),
                        RawSize = br.ReadInt64(),
                        LastWriteUtcTicks = br.ReadInt64()
                    });
                }

                return snap;
            }
        }
    }

    // =========================================================================
    // MOTEUR DOUBLONS GROUPÉS (STYLE TREESIZE, JUSQU'À 3 DOSSIERS)
    // =========================================================================
}
