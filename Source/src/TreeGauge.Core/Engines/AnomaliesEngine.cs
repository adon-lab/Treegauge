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
    public class AnomalyItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        private bool _isSelected;

        public string Category { get; set; }
        public string CategoryLabel { get; set; }
        public string Detail { get; set; }
        public string Name { get; set; }
        public string FullPath { get; set; }
        public long RawSize { get; set; }
        public DateTime LastWriteTime { get; set; }
        public bool IsDir { get; set; }

        public string SizeStr
        {
            get { return RawSize == 0 ? "0 o" : FolderNode.FormatBytes(RawSize); }
        }

        public int PathLength
        {
            get { return FullPath != null ? FullPath.Length : 0; }
        }

        public string ModifStr
        {
            get { return LastWriteTime.ToString("yyyy-MM-dd HH:mm"); }
        }

        public bool IsSelected
        {
            get { return _isSelected; }
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    var h = PropertyChanged;
                    if (h != null) h(this, new PropertyChangedEventArgs("IsSelected"));
                }
            }
        }
    }

    public class AnomaliesReportResult
    {
        public List<AnomalyItem> Items { get; set; }
        public int EmptyFolderCount { get; set; }
        public int EmptyFileCount { get; set; }
        public int TempFileCount { get; set; }
        public int LongPathCount { get; set; }
        public int AccessDeniedCount { get; set; }
        public int AccessDeniedFolderCount { get; set; }
        public int AccessDeniedFileCount { get; set; }

        public AnomaliesReportResult()
        {
            Items = new List<AnomalyItem>();
        }
    }

    public static class AnomaliesEngine
    {
        private static readonly HashSet<string> TempExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".tmp", ".temp", ".bak", ".old", ".dmp", ".chk", ".gid",
            ".wbk", ".asd", ".xlk", ".laccdb", ".ldb", ".part", ".crdownload"
        };

        private static readonly HashSet<string> TempNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "thumbs.db", "ehthumbs.db", "desktop.ini", ".ds_store"
        };

        public static bool IsTempOrOfficeTemp(string fileName, string ext)
        {
            if (string.IsNullOrEmpty(fileName)) return false;
            if (fileName.StartsWith("~$", StringComparison.Ordinal)) return true;
            if (fileName.StartsWith("~WRL", StringComparison.OrdinalIgnoreCase)) return true;
            if (fileName.StartsWith(".~lock.", StringComparison.OrdinalIgnoreCase)) return true;
            if (fileName.EndsWith("~", StringComparison.Ordinal)) return true;
            if (TempNames.Contains(fileName)) return true;
            if (!string.IsNullOrEmpty(ext) && TempExts.Contains(ext)) return true;
            return false;
        }

        public static AnomaliesReportResult BuildAnomalies(FolderNode rootNode)
        {
            var res = new AnomaliesReportResult();
            if (rootNode == null) return res;

            var list = res.Items;
            int emptyFolderCount = 0;
            int emptyFileCount = 0;
            int tempFileCount = 0;
            int longPathCount = 0;
            int accessDeniedDirCount = 0;
            int accessDeniedFileCount = 0;

            var stack = new Stack<FolderNode>();
            stack.Push(rootNode);

            while (stack.Count > 0)
            {
                var n = stack.Pop();

                if (!n.IsVirtualFilesNode)
                {
                    var subs = n.SubFolders;
                    if (n.AccessDenied)
                    {
                        accessDeniedDirCount++;
                        list.Add(new AnomalyItem
                        {
                            Category = "AccessDenied",
                            CategoryLabel = "Accès refusé (Dossier)",
                            Detail = !string.IsNullOrEmpty(n.AccessDeniedReason) ? n.AccessDeniedReason : "Accès refusé — droits insuffisants",
                            Name = n.Name,
                            FullPath = n.FullPath,
                            RawSize = n.RawSize,
                            LastWriteTime = n.LastWriteTime,
                            IsDir = true,
                            IsSelected = false
                        });
                    }
                    else if (n.TotalFilesCount == 0 && subs.Count == 0)
                    {
                        emptyFolderCount++;
                        list.Add(new AnomalyItem
                        {
                            Category = "EmptyFolder",
                            CategoryLabel = "Dossier vide",
                            Detail = "Dossier sans fichier ni sous-dossier",
                            Name = n.Name,
                            FullPath = n.FullPath,
                            RawSize = 0,
                            LastWriteTime = n.LastWriteTime,
                            IsDir = true,
                            IsSelected = false
                        });
                    }

                    if (n.FullPath != null && n.FullPath.Length > 255)
                    {
                        longPathCount++;
                        list.Add(new AnomalyItem
                        {
                            Category = "LongPath",
                            CategoryLabel = "Chemin > 255 car. (Dossier)",
                            Detail = n.FullPath.Length + " car. (+" + (n.FullPath.Length - 255) + " au-delà de 255)",
                            Name = n.Name,
                            FullPath = n.FullPath,
                            RawSize = n.RawSize,
                            LastWriteTime = n.LastWriteTime,
                            IsDir = true,
                            IsSelected = false
                        });
                    }

                    for (int i = 0; i < subs.Count; i++) stack.Push(subs[i]);
                }

                var direct = n.DirectFiles;
                for (int i = 0; i < direct.Count; i++)
                {
                    var f = direct[i];
                    bool isEmpty = (f.RawSize == 0);
                    bool isTemp = IsTempOrOfficeTemp(f.Name, f.Extension);
                    bool isLong = (f.FullPath != null && f.FullPath.Length > 255);
                    bool isDenied = f.AccessDenied;

                    if (!isEmpty && !isTemp && !isLong && !isDenied) continue;

                    if (isDenied)
                    {
                        accessDeniedFileCount++;
                        list.Add(new AnomalyItem
                        {
                            Category = "AccessDenied",
                            CategoryLabel = "Accès refusé (Fichier)",
                            Detail = !string.IsNullOrEmpty(f.AccessDeniedReason) ? f.AccessDeniedReason : "Fichier visible mais non accédé (droits insuffisants)",
                            Name = f.Name,
                            FullPath = f.FullPath,
                            RawSize = f.RawSize,
                            LastWriteTime = f.LastWriteTime,
                            IsDir = false,
                            IsSelected = false
                        });
                    }

                    if (isEmpty && !isDenied)
                    {
                        emptyFileCount++;
                        list.Add(new AnomalyItem
                        {
                            Category = "EmptyFile",
                            CategoryLabel = "Fichier vide (0 o)",
                            Detail = "Fichier de 0 octet",
                            Name = f.Name,
                            FullPath = f.FullPath,
                            RawSize = 0,
                            LastWriteTime = f.LastWriteTime,
                            IsDir = false,
                            IsSelected = false
                        });
                    }

                    if (isTemp)
                    {
                        tempFileCount++;
                        list.Add(new AnomalyItem
                        {
                            Category = "TempFile",
                            CategoryLabel = "Fichier temporaire / Office",
                            Detail = "Fichier temporaire / verrou Office",
                            Name = f.Name,
                            FullPath = f.FullPath,
                            RawSize = f.RawSize,
                            LastWriteTime = f.LastWriteTime,
                            IsDir = false,
                            IsSelected = false
                        });
                    }

                    if (isLong)
                    {
                        longPathCount++;
                        list.Add(new AnomalyItem
                        {
                            Category = "LongPath",
                            CategoryLabel = "Chemin > 255 car. (Fichier)",
                            Detail = f.FullPath.Length + " car. (+" + (f.FullPath.Length - 255) + " au-delà de 255)",
                            Name = f.Name,
                            FullPath = f.FullPath,
                            RawSize = f.RawSize,
                            LastWriteTime = f.LastWriteTime,
                            IsDir = false,
                            IsSelected = false
                        });
                    }
                }
            }

            res.EmptyFolderCount = emptyFolderCount;
            res.EmptyFileCount = emptyFileCount;
            res.TempFileCount = tempFileCount;
            res.LongPathCount = longPathCount;
            res.AccessDeniedFolderCount = accessDeniedDirCount;
            res.AccessDeniedFileCount = accessDeniedFileCount;
            res.AccessDeniedCount = accessDeniedDirCount + accessDeniedFileCount;
            return res;
        }

        public static int ScanFilesReadAccessDenied(FolderNode rootNode, CancellationToken ct, Action<int, int> onProgress)
        {
            if (rootNode == null) return 0;
            var allFiles = new List<FileItem>();
            var stack = new Stack<FolderNode>();
            stack.Push(rootNode);
            while (stack.Count > 0)
            {
                if (ct.IsCancellationRequested) break;
                var n = stack.Pop();
                if (n.DirectFiles != null)
                {
                    for (int i = 0; i < n.DirectFiles.Count; i++) allFiles.Add(n.DirectFiles[i]);
                }
                if (!n.IsVirtualFilesNode && n.SubFolders != null)
                {
                    for (int i = 0; i < n.SubFolders.Count; i++) stack.Push(n.SubFolders[i]);
                }
            }

            int total = allFiles.Count;
            int denied = 0;
            const uint GENERIC_READ = 0x80000000u;
            const uint FILE_SHARE_ALL = 0x00000001u | 0x00000002u | 0x00000004u;
            const uint OPEN_EXISTING = 3u;
            const uint FILE_ATTRIBUTE_NORMAL = 0x00000080u;

            for (int i = 0; i < total; i++)
            {
                if (ct.IsCancellationRequested) break;
                var f = allFiles[i];
                string fp = f.FullPath;
                if (string.IsNullOrEmpty(fp) || fp.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    continue;

                string lp = NativeWin32.ToLongPath(fp);
                using (var h = NativeWin32.CreateFileW(lp, GENERIC_READ, FILE_SHARE_ALL, IntPtr.Zero, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, IntPtr.Zero))
                {
                    if (h == null || h.IsInvalid)
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (err == 5 || err == 65 || err == 1314 || err == 1326)
                        {
                            f.AccessDenied = true;
                            f.AccessDeniedReason = Scanner.FormatWin32AccessError(err);
                            denied++;
                        }
                        else
                        {
                            f.AccessDenied = false;
                            f.AccessDeniedReason = null;
                        }
                    }
                    else
                    {
                        f.AccessDenied = false;
                        f.AccessDeniedReason = null;
                    }
                }

                if (onProgress != null && (i == 0 || (i & 255) == 0 || i == total - 1))
                    onProgress(i + 1, total);
            }
            return denied;
        }

        public static AnomaliesReportResult RemovePaths(AnomaliesReportResult current, HashSet<string> deletedPaths)
        {
            var res = new AnomaliesReportResult();
            if (current == null || current.Items == null || current.Items.Count == 0) return res;

            var items = current.Items;
            var kept = res.Items;
            int ef = 0, efi = 0, tf = 0, lp = 0, adDir = 0, adFile = 0;

            for (int i = 0; i < items.Count; i++)
            {
                var a = items[i];
                if (deletedPaths != null && deletedPaths.Contains(a.FullPath)) continue;
                kept.Add(a);
                switch (a.Category)
                {
                    case "EmptyFolder": ef++; break;
                    case "EmptyFile":   efi++; break;
                    case "TempFile":    tf++; break;
                    case "LongPath":    lp++; break;
                    case "AccessDenied":
                        if (a.IsDir) adDir++; else adFile++;
                        break;
                }
            }

            res.EmptyFolderCount = ef;
            res.EmptyFileCount = efi;
            res.TempFileCount = tf;
            res.LongPathCount = lp;
            res.AccessDeniedFolderCount = adDir;
            res.AccessDeniedFileCount = adFile;
            res.AccessDeniedCount = adDir + adFile;
            return res;
        }

        public static List<AnomalyItem> Filter(List<AnomalyItem> all, bool incEmptyDir, bool incEmptyFile, bool incTemp, bool incLong)
        {
            return Filter(all, incEmptyDir, incEmptyFile, incTemp, incLong, false);
        }

        public static List<AnomalyItem> Filter(List<AnomalyItem> all, bool incEmptyDir, bool incEmptyFile, bool incTemp, bool incLong, bool incAccessDenied)
        {
            var res = new List<AnomalyItem>();
            if (all == null) return res;
            if (incEmptyDir && incEmptyFile && incTemp && incLong && incAccessDenied) return all;

            for (int i = 0; i < all.Count; i++)
            {
                var a = all[i];
                if ((a.Category == "EmptyFolder"  && incEmptyDir) ||
                    (a.Category == "EmptyFile"    && incEmptyFile) ||
                    (a.Category == "TempFile"     && incTemp) ||
                    (a.Category == "LongPath"     && incLong) ||
                    (a.Category == "AccessDenied" && incAccessDenied))
                {
                    res.Add(a);
                }
            }
            return res;
        }

        public static List<AnomalyItem> FilterByCategory(List<AnomalyItem> all, string categoryCode)
        {
            var res = new List<AnomalyItem>();
            if (all == null) return res;
            if (string.IsNullOrEmpty(categoryCode) || string.Equals(categoryCode, "All", StringComparison.OrdinalIgnoreCase))
                return new List<AnomalyItem>(all);

            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Category, categoryCode, StringComparison.OrdinalIgnoreCase))
                    res.Add(all[i]);
            }
            return res;
        }

        public static List<AnomalyItem> GetPage(List<AnomalyItem> rows, int pageIndex, int pageSize)
        {
            if (rows == null || rows.Count == 0) return new List<AnomalyItem>();
            if (pageSize <= 0 || rows.Count <= pageSize) return new List<AnomalyItem>(rows);
            int skip = (pageIndex - 1) * pageSize;
            if (skip < 0) skip = 0;
            if (skip >= rows.Count) return new List<AnomalyItem>();
            int take = Math.Min(pageSize, rows.Count - skip);
            return rows.GetRange(skip, take);
        }

        public static void SetAllSelected(List<AnomalyItem> rows, bool isSelected)
        {
            if (rows == null) return;
            for (int i = 0; i < rows.Count; i++) rows[i].IsSelected = isSelected;
        }

        public static List<AnomalyItem> GetSelectedItems(List<AnomalyItem> rows)
        {
            var res = new List<AnomalyItem>();
            if (rows == null) return res;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].IsSelected) res.Add(rows[i]);
            }
            return res;
        }

        private class AnomFolderAgg
        {
            public string RelFolder;
            public int TotalCount;
            public int EmptyFolders;
            public int EmptyFiles;
            public int TempFiles;
            public int LongPaths;
            public int AccessDenied;
            public long TempBytes;
            public int MaxPathLen;
        }

        private static string EscapeAnomCsv(string val)
        {
            if (string.IsNullOrEmpty(val)) return "\"\"";
            string s = val;
            char first = s[0];
            if (first == '=' || first == '+' || first == '-' || first == '@') s = "'" + s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }

        public static AiAnomaliesExportSummary ExportAiAnomaliesPack(AnomaliesReportResult report, string rootFullPath, string allAnomCsvPath, string folderSummaryCsvPath)
        {
            var summary = new AiAnomaliesExportSummary();
            summary.AllAnomaliesCsvPath = allAnomCsvPath;
            summary.FolderSummaryCsvPath = folderSummaryCsvPath;
            if (report == null || report.Items == null) return summary;

            var items = report.Items;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var utf8Bom = new System.Text.UTF8Encoding(true);
            string rootTrim = (rootFullPath ?? "").TrimEnd('\\');

            var folderMap = new Dictionary<string, AnomFolderAgg>(StringComparer.OrdinalIgnoreCase);
            var tempPatterns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            long tempTotalBytes = 0;
            int longMaxLen = 0;
            int longOver260 = 0;

            bool writeAllCsv = !string.IsNullOrWhiteSpace(allAnomCsvPath);
            bool writeFolderCsv = !string.IsNullOrWhiteSpace(folderSummaryCsvPath);

            StreamWriter aw = null;
            try
            {
                if (writeAllCsv)
                {
                    aw = new StreamWriter(allAnomCsvPath, false, utf8Bom, 65536);
                    aw.WriteLine("CategorieCode;Categorie;TypeObjet;Nom;Extension;TailleOctets;TailleLisible;LongueurChemin;Depassement255;DerniereModification;DossierParentRelatif;CheminComplet");
                }

                for (int i = 0; i < items.Count; i++)
                {
                    var a = items[i];
                    if (a == null) continue;

                    string fullPath = a.FullPath ?? "";
                    string parentDir = "";
                    try
                    {
                        parentDir = Path.GetDirectoryName(fullPath) ?? "";
                    }
                    catch
                    {
                        int lastSlash = fullPath.LastIndexOf('\\');
                        parentDir = (lastSlash > 0) ? fullPath.Substring(0, lastSlash) : "";
                    }

                    string parentTrim = parentDir.TrimEnd('\\');
                    string relParent;
                    if (string.IsNullOrEmpty(parentTrim) || string.Equals(parentTrim, rootTrim, StringComparison.OrdinalIgnoreCase))
                    {
                        relParent = ".";
                    }
                    else if (rootTrim.Length > 0 && parentTrim.StartsWith(rootTrim + "\\", StringComparison.OrdinalIgnoreCase))
                    {
                        relParent = parentTrim.Substring(rootTrim.Length + 1);
                    }
                    else
                    {
                        relParent = parentTrim;
                    }

                    string ext = "";
                    if (!a.IsDir && !string.IsNullOrEmpty(a.Name))
                    {
                        int dotIdx = a.Name.LastIndexOf('.');
                        if (dotIdx >= 0 && dotIdx < a.Name.Length - 1) ext = a.Name.Substring(dotIdx).ToLowerInvariant();
                    }

                    int pathLen = a.PathLength;
                    int over255 = pathLen > 255 ? (pathLen - 255) : 0;
                    string typeObj = a.IsDir ? "Dossier" : "Fichier";
                    string modStr = (a.LastWriteTime > DateTime.MinValue) ? a.LastWriteTime.ToString("yyyy-MM-dd HH:mm", inv) : "";

                    if (aw != null)
                    {
                        aw.Write(EscapeAnomCsv(a.Category ?? ""));
                        aw.Write(';');
                        aw.Write(EscapeAnomCsv(a.CategoryLabel ?? ""));
                        aw.Write(';');
                        aw.Write(typeObj);
                        aw.Write(';');
                        aw.Write(EscapeAnomCsv(a.Name ?? ""));
                        aw.Write(';');
                        aw.Write(EscapeAnomCsv(ext));
                        aw.Write(';');
                        aw.Write(a.RawSize);
                        aw.Write(';');
                        aw.Write(EscapeAnomCsv(a.SizeStr));
                        aw.Write(';');
                        aw.Write(pathLen);
                        aw.Write(';');
                        aw.Write(over255);
                        aw.Write(';');
                        aw.Write(modStr);
                        aw.Write(';');
                        aw.Write(EscapeAnomCsv(relParent));
                        aw.Write(';');
                        aw.WriteLine(EscapeAnomCsv(fullPath));
                    }

                    AnomFolderAgg agg;
                    if (!folderMap.TryGetValue(relParent, out agg))
                    {
                        agg = new AnomFolderAgg { RelFolder = relParent };
                        folderMap[relParent] = agg;
                    }
                    agg.TotalCount++;
                    if (pathLen > agg.MaxPathLen) agg.MaxPathLen = pathLen;

                    if (a.Category == "EmptyFolder")
                    {
                        agg.EmptyFolders++;
                    }
                    else if (a.Category == "EmptyFile")
                    {
                        agg.EmptyFiles++;
                    }
                    else if (a.Category == "TempFile")
                    {
                        agg.TempFiles++;
                        agg.TempBytes += a.RawSize;
                        tempTotalBytes += a.RawSize;
                        string patKey;
                        if (!string.IsNullOrEmpty(a.Name) && a.Name.StartsWith("~$", StringComparison.Ordinal)) patKey = "~$ (verrou Office)";
                        else if (!string.IsNullOrEmpty(ext)) patKey = ext;
                        else patKey = (a.Name ?? "(autre)").ToLowerInvariant();
                        int prevCnt;
                        if (tempPatterns.TryGetValue(patKey, out prevCnt)) tempPatterns[patKey] = prevCnt + 1;
                        else tempPatterns[patKey] = 1;
                    }
                    else if (a.Category == "LongPath")
                    {
                        agg.LongPaths++;
                        if (pathLen > longMaxLen) longMaxLen = pathLen;
                        if (pathLen >= 260) longOver260++;
                    }
                    else if (a.Category == "AccessDenied")
                    {
                        agg.AccessDenied++;
                    }
                }
            }
            finally
            {
                if (aw != null) aw.Dispose();
            }

            var folderList = new List<AnomFolderAgg>(folderMap.Values);
            folderList.Sort(delegate(AnomFolderAgg x, AnomFolderAgg y)
            {
                int cmp = y.TotalCount.CompareTo(x.TotalCount);
                if (cmp != 0) return cmp;
                cmp = y.LongPaths.CompareTo(x.LongPaths);
                if (cmp != 0) return cmp;
                cmp = y.TempBytes.CompareTo(x.TempBytes);
                if (cmp != 0) return cmp;
                return string.Compare(x.RelFolder, y.RelFolder, StringComparison.OrdinalIgnoreCase);
            });

            if (writeFolderCsv)
            {
                using (var dw = new StreamWriter(folderSummaryCsvPath, false, utf8Bom, 65536))
                {
                    dw.WriteLine("DossierRelatif;TotalAnomalies;DossiersVides;FichiersVides;FichiersTemporaires;CheminsTropLongs;AccesRefuses;TailleTemporairesOctets;TailleTemporairesLisible;LongueurMaxChemin");

                    for (int i = 0; i < folderList.Count; i++)
                    {
                        var f = folderList[i];
                        dw.Write(EscapeAnomCsv(f.RelFolder));
                        dw.Write(';');
                        dw.Write(f.TotalCount);
                        dw.Write(';');
                        dw.Write(f.EmptyFolders);
                        dw.Write(';');
                        dw.Write(f.EmptyFiles);
                        dw.Write(';');
                        dw.Write(f.TempFiles);
                        dw.Write(';');
                        dw.Write(f.LongPaths);
                        dw.Write(';');
                        dw.Write(f.AccessDenied);
                        dw.Write(';');
                        dw.Write(f.TempBytes);
                        dw.Write(';');
                        dw.Write(EscapeAnomCsv(f.TempBytes == 0 ? "0 o" : FolderNode.FormatBytes(f.TempBytes)));
                        dw.Write(';');
                        dw.WriteLine(f.MaxPathLen);
                    }
                }
            }

            var patList = new List<KeyValuePair<string, int>>(tempPatterns);
            patList.Sort(delegate(KeyValuePair<string, int> x, KeyValuePair<string, int> y) { return y.Value.CompareTo(x.Value); });
            var patSb = new System.Text.StringBuilder();
            int topP = Math.Min(6, patList.Count);
            for (int i = 0; i < topP; i++)
            {
                if (i > 0) patSb.Append(", ");
                patSb.Append(patList[i].Key);
                patSb.Append(" (");
                patSb.Append(patList[i].Value);
                patSb.Append(")");
            }

            summary.TotalAnomalies = items.Count;
            summary.EmptyFolderCount = report.EmptyFolderCount;
            summary.EmptyFileCount = report.EmptyFileCount;
            summary.TempFileCount = report.TempFileCount;
            summary.LongPathCount = report.LongPathCount;
            summary.AccessDeniedCount = report.AccessDeniedCount;
            summary.TempTotalBytes = tempTotalBytes;
            summary.LongPathMaxLen = longMaxLen;
            summary.LongPathOver260Count = longOver260;
            summary.ImpactedFoldersCount = folderList.Count;
            summary.TopTempPatterns = patSb.ToString();
            return summary;
        }

        public static int ExportAccessDeniedReport(AnomaliesReportResult report, string rootFullPath, string csvPath, string htmlPath)
        {
            var deniedItems = report != null ? FilterByCategory(report.Items, "AccessDenied") : new List<AnomalyItem>();
            var utf8Bom = new System.Text.UTF8Encoding(true);
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string rootTrim = (rootFullPath ?? "").TrimEnd('\\');

            int dirCount = 0;
            int fileCount = 0;
            var parentSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < deniedItems.Count; i++)
            {
                var a = deniedItems[i];
                if (a.IsDir) dirCount++; else fileCount++;
                string pDir = "";
                try { pDir = Path.GetDirectoryName(a.FullPath ?? "") ?? ""; } catch { pDir = ""; }
                if (!string.IsNullOrEmpty(pDir)) parentSet.Add(pDir);
            }

            if (!string.IsNullOrWhiteSpace(csvPath))
            {
                string dirCsv = Path.GetDirectoryName(csvPath);
                if (!string.IsNullOrEmpty(dirCsv) && !Directory.Exists(dirCsv)) Directory.CreateDirectory(dirCsv);
                using (var sw = new StreamWriter(csvPath, false, utf8Bom, 65536))
                {
                    sw.WriteLine("TypeObjet;Nom;MotifAccesRefuse;TailleOctets;TailleLisible;DerniereModification;DossierParent;CheminComplet");
                    for (int i = 0; i < deniedItems.Count; i++)
                    {
                        var a = deniedItems[i];
                        string fp = a.FullPath ?? "";
                        string pDir = "";
                        try { pDir = Path.GetDirectoryName(fp) ?? ""; } catch { pDir = ""; }
                        string modStr = (a.LastWriteTime > DateTime.MinValue) ? a.LastWriteTime.ToString("yyyy-MM-dd HH:mm", inv) : "";
                        sw.Write(a.IsDir ? "Dossier" : "Fichier");
                        sw.Write(';');
                        sw.Write(EscapeAnomCsv(a.Name ?? ""));
                        sw.Write(';');
                        sw.Write(EscapeAnomCsv(a.Detail ?? "Accès refusé — droits insuffisants"));
                        sw.Write(';');
                        sw.Write(a.RawSize);
                        sw.Write(';');
                        sw.Write(EscapeAnomCsv(a.IsDir ? "Non mesurable" : a.SizeStr));
                        sw.Write(';');
                        sw.Write(modStr);
                        sw.Write(';');
                        sw.Write(EscapeAnomCsv(pDir));
                        sw.Write(';');
                        sw.WriteLine(EscapeAnomCsv(fp));
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(htmlPath))
            {
                string dirHtml = Path.GetDirectoryName(htmlPath);
                if (!string.IsNullOrEmpty(dirHtml) && !Directory.Exists(dirHtml)) Directory.CreateDirectory(dirHtml);
                var sb = new System.Text.StringBuilder(16384);
                sb.AppendLine("<!DOCTYPE html>");
                sb.AppendLine("<html lang=\"fr\"><head><meta charset=\"UTF-8\">");
                sb.AppendLine("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline';\">");
                sb.AppendLine("<title>TreeGauge 1.0.0 — Rapport des éléments non accédés (droits insuffisants)</title>");
                sb.AppendLine("<style>");
                sb.AppendLine("body{font-family:'Segoe UI',system-ui,sans-serif;margin:0;padding:24px;background:#F8FAFC;color:#0F172A;line-height:1.45;}");
                sb.AppendLine(".hdr{background:linear-gradient(135deg,#991B1B,#DC2626);color:#FFF;padding:20px 24px;border-radius:12px;margin-bottom:18px;}");
                sb.AppendLine(".hdr h1{margin:0 0 6px 0;font-size:20px;} .hdr p{margin:3px 0;font-size:13px;opacity:.95;}");
                sb.AppendLine(".kpis{display:grid;grid-template-columns:repeat(auto-fit,minmax(190px,1fr));gap:12px;margin-bottom:18px;}");
                sb.AppendLine(".kpi{background:#FFF;border:1px solid #E2E8F0;border-left:4px solid #DC2626;border-radius:10px;padding:14px 16px;}");
                sb.AppendLine(".kpi.amber{border-left-color:#D97706;} .kpi.blue{border-left-color:#2563EB;}");
                sb.AppendLine(".kpi .lbl{font-size:11px;text-transform:uppercase;color:#64748B;font-weight:700;}");
                sb.AppendLine(".kpi .val{font-size:24px;font-weight:800;margin:4px 0;} .kpi .sub{font-size:12px;color:#475569;}");
                sb.AppendLine(".note{background:#FFFBEB;border:1px solid #FDE68A;border-radius:10px;padding:12px 16px;margin-bottom:16px;font-size:13px;color:#78350F;}");
                sb.AppendLine(".bar{display:flex;gap:10px;align-items:center;margin-bottom:12px;}");
                sb.AppendLine("input[type=text]{flex:1;padding:8px 12px;border:1px solid #CBD5E1;border-radius:8px;font-size:13px;}");
                sb.AppendLine("table{width:100%;border-collapse:collapse;background:#FFF;border:1px solid #E2E8F0;border-radius:10px;overflow:hidden;font-size:12.5px;}");
                sb.AppendLine("th{background:#F1F5F9;text-align:left;padding:9px 10px;border-bottom:1px solid #CBD5E1;font-weight:700;color:#334155;}");
                sb.AppendLine("td{padding:8px 10px;border-bottom:1px solid #F1F5F9;vertical-align:top;word-break:break-word;}");
                sb.AppendLine("tr:hover td{background:#FEF2F2;} .tag{display:inline-block;padding:2px 8px;border-radius:10px;font-weight:700;font-size:11px;}");
                sb.AppendLine(".tag.dir{background:#FEE2E2;color:#991B1B;} .tag.file{background:#FEF3C7;color:#92400E;}");
                sb.AppendLine(".mono{font-family:Consolas,monospace;font-size:12px;}");
                sb.AppendLine("</style></head><body>");
                sb.AppendLine("<div class=\"hdr\">");
                sb.AppendLine("<h1>TreeGauge 1.0.0 — Rapport d'anomalies : Éléments non accédés (droits insuffisants)</h1>");
                sb.AppendLine("<p><strong>Périmètre analysé :</strong> " + System.Net.WebUtility.HtmlEncode(rootTrim) + "</p>");
                sb.AppendLine("<p><strong>Généré le :</strong> " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", inv) + "</p>");
                sb.AppendLine("</div>");
                sb.AppendLine("<div class=\"kpis\">");
                sb.AppendLine("<div class=\"kpi\"><div class=\"lbl\">Total non accédés</div><div class=\"val\">" + deniedItems.Count.ToString("N0") + "</div><div class=\"sub\">Éléments vus mais inaccessibles</div></div>");
                sb.AppendLine("<div class=\"kpi\"><div class=\"lbl\">Dossiers refusés</div><div class=\"val\">" + dirCount.ToString("N0") + "</div><div class=\"sub\">Sous-arborescences non mesurées</div></div>");
                sb.AppendLine("<div class=\"kpi amber\"><div class=\"lbl\">Fichiers refusés</div><div class=\"val\">" + fileCount.ToString("N0") + "</div><div class=\"sub\">Droits de lecture insuffisants</div></div>");
                sb.AppendLine("<div class=\"kpi blue\"><div class=\"lbl\">Dossiers parents impactés</div><div class=\"val\">" + parentSet.Count.ToString("N0") + "</div><div class=\"sub\">Points de contrôle ACL / NTFS</div></div>");
                sb.AppendLine("</div>");
                sb.AppendLine("<div class=\"note\"><strong>⚠️ Impact sur la volumétrie :</strong> Les dossiers listés ci-dessous sont visibles dans l'arborescence, mais le compte utilisateur actuel ne dispose pas des autorisations nécessaires pour en lister le contenu. Leur taille réelle et leurs éventuels sous-dossiers ne sont donc pas inclus dans les totaux de l'analyse. Transmettez ce rapport à votre équipe IT / administrateur de droits NTFS ou SharePoint si un audit exhaustif est requis.</div>");
                sb.AppendLine("<div class=\"bar\"><input id=\"q\" type=\"text\" placeholder=\"Filtrer par nom, chemin ou motif...\" oninput=\"filt()\"><span id=\"cnt\" style=\"font-size:12.5px;color:#475569;font-weight:600;\">" + deniedItems.Count + " ligne(s)</span></div>");
                sb.AppendLine("<table id=\"tbl\"><thead><tr><th style=\"width:90px\">Type</th><th style=\"width:200px\">Nom</th><th style=\"width:260px\">Motif / Code erreur</th><th style=\"width:115px\">Modifié</th><th>Chemin complet</th></tr></thead><tbody>");
                for (int i = 0; i < deniedItems.Count; i++)
                {
                    var a = deniedItems[i];
                    string tagCls = a.IsDir ? "dir" : "file";
                    string tagTxt = a.IsDir ? "Dossier" : "Fichier";
                    string modStr = (a.LastWriteTime > DateTime.MinValue) ? a.LastWriteTime.ToString("yyyy-MM-dd HH:mm", inv) : "";
                    sb.Append("<tr><td><span class=\"tag " + tagCls + "\">" + tagTxt + "</span></td><td>");
                    sb.Append(System.Net.WebUtility.HtmlEncode(a.Name ?? ""));
                    sb.Append("</td><td>");
                    sb.Append(System.Net.WebUtility.HtmlEncode(a.Detail ?? "Accès refusé — droits insuffisants"));
                    sb.Append("</td><td>");
                    sb.Append(System.Net.WebUtility.HtmlEncode(modStr));
                    sb.Append("</td><td class=\"mono\">");
                    sb.Append(System.Net.WebUtility.HtmlEncode(a.FullPath ?? ""));
                    sb.AppendLine("</td></tr>");
                }
                if (deniedItems.Count == 0)
                {
                    sb.AppendLine("<tr><td colspan=\"5\" style=\"text-align:center;color:#64748B;padding:20px;\">Aucun dossier ni fichier en accès refusé détecté dans ce périmètre.</td></tr>");
                }
                sb.AppendLine("</tbody></table>");
                sb.AppendLine("<script>function filt(){var q=document.getElementById('q').value.toLowerCase();var rows=document.querySelectorAll('#tbl tbody tr');var n=0;for(var i=0;i<rows.length;i++){var ok=rows[i].innerText.toLowerCase().indexOf(q)>=0;rows[i].style.display=ok?'':'none';if(ok)n++;}document.getElementById('cnt').textContent=n+' ligne(s)';}</script>");
                sb.AppendLine("</body></html>");
                File.WriteAllText(htmlPath, sb.ToString(), new System.Text.UTF8Encoding(false));
            }

            return deniedItems.Count;
        }
    }

    public class AiAnomaliesExportSummary
    {
        public int TotalAnomalies { get; set; }
        public int EmptyFolderCount { get; set; }
        public int EmptyFileCount { get; set; }
        public int TempFileCount { get; set; }
        public int LongPathCount { get; set; }
        public int AccessDeniedCount { get; set; }
        public long TempTotalBytes { get; set; }
        public int LongPathMaxLen { get; set; }
        public int LongPathOver260Count { get; set; }
        public int ImpactedFoldersCount { get; set; }
        public string TopTempPatterns { get; set; }
        public string AllAnomaliesCsvPath { get; set; }
        public string FolderSummaryCsvPath { get; set; }
    }

    // =========================================================================
    // MOTEUR ÂGE DES FICHIERS (AGRÉGATION C# HAUTE PERFORMANCE)
    // =========================================================================
}
