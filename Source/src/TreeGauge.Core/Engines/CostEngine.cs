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
    public class CostSplitResult
    {
        public long HotBytes { get; set; }
        public int HotCount { get; set; }
        public long ColdBytes { get; set; }
        public int ColdCount { get; set; }
    }

    public static class CostEngine
    {
        public static CostSplitResult ComputeHotColdSplit(FolderNode node, double daysLimit, bool useAccess)
        {
            var res = new CostSplitResult();
            if (node == null) return res;

            if (daysLimit < 0) daysLimit = 0;
            DateTime cutoff = DateTime.Now.AddDays(-daysLimit);

            long hotBytes = 0;
            int hotCount = 0;
            long coldBytes = 0;
            int coldCount = 0;

            var stack = new Stack<FolderNode>();
            stack.Push(node);

            while (stack.Count > 0)
            {
                var n = stack.Pop();
                var direct = n.DirectFiles;
                for (int i = 0; i < direct.Count; i++)
                {
                    var f = direct[i];
                    DateTime dt = useAccess ? f.LastAccessTime : f.LastWriteTime;
                    if (dt <= cutoff)
                    {
                        coldBytes += f.AllocatedSize;
                        coldCount++;
                    }
                    else
                    {
                        hotBytes += f.AllocatedSize;
                        hotCount++;
                    }
                }

                if (!n.IsVirtualFilesNode)
                {
                    var subs = n.SubFolders;
                    for (int i = 0; i < subs.Count; i++) stack.Push(subs[i]);
                }
            }

            res.HotBytes = hotBytes;
            res.HotCount = hotCount;
            res.ColdBytes = coldBytes;
            res.ColdCount = coldCount;
            return res;
        }

        public static CostMonthlyProfile BuildMonthlyProfile(FolderNode node, bool useAccess)
        {
            var prof = new CostMonthlyProfile();
            if (node == null) return prof;

            DateTime now = DateTime.Now;
            const double daysPerMonth = 30.4375;
            long[] bucketBytes = new long[121];
            int[] bucketCounts = new int[121];
            long totalBytes = 0;
            int totalCount = 0;

            var stack = new Stack<FolderNode>();
            stack.Push(node);

            while (stack.Count > 0)
            {
                var n = stack.Pop();
                var direct = n.DirectFiles;
                for (int i = 0; i < direct.Count; i++)
                {
                    var f = direct[i];
                    long sz = f.AllocatedSize;
                    totalBytes += sz;
                    totalCount++;

                    DateTime dt = useAccess ? f.LastAccessTime : f.LastWriteTime;
                    double ageDays = (now - dt).TotalDays;
                    if (ageDays >= daysPerMonth)
                    {
                        int m = (int)Math.Floor(ageDays / daysPerMonth);
                        if (m > 120) m = 120;
                        if (m >= 1)
                        {
                            bucketBytes[m] += sz;
                            bucketCounts[m]++;
                        }
                    }
                }

                if (!n.IsVirtualFilesNode)
                {
                    var subs = n.SubFolders;
                    for (int i = 0; i < subs.Count; i++) stack.Push(subs[i]);
                }
            }

            prof.TotalBytes = totalBytes;
            prof.TotalCount = totalCount;

            long runBytes = 0;
            int runCount = 0;
            for (int m = 120; m >= 1; m--)
            {
                runBytes += bucketBytes[m];
                runCount += bucketCounts[m];
                prof.ColdBytesByMonth[m] = runBytes;
                prof.ColdCountByMonth[m] = runCount;
            }
            prof.ColdBytesByMonth[0] = 0;
            prof.ColdCountByMonth[0] = 0;
            return prof;
        }

        private class AiStackEntry
        {
            public FolderNode Node;
            public int Depth;
            public int ParentIndex;
        }

        private class AiFolderAgg
        {
            public int Depth;
            public int ParentIndex;
            public string RelPath;
            public long TotalBytes;
            public int TotalFiles;
            public long ColdBytes;
            public int ColdFiles;
            public DateTime LatestActivity;
            public Dictionary<string, long> ExtBytes;
        }

        private static string EscapeCsvText(string val)
        {
            if (string.IsNullOrEmpty(val)) return "\"\"";
            string s = val.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
            string trimmed = s.TrimStart(' ');
            bool danger = (s.Length > 0 && (s[0] == '=' || s[0] == '+' || s[0] == '-' || s[0] == '@' || s[0] == '\t'))
                || (trimmed.Length > 0 && (trimmed[0] == '=' || trimmed[0] == '+' || trimmed[0] == '-' || trimmed[0] == '@' || trimmed[0] == '\t'));
            if (danger) s = "'" + s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }

        public static AiArchiveExportSummary ExportAiArchivePack(FolderNode rootNode, int months, bool useAccess, string filesCsvPath, string foldersCsvPath)
        {
            var summary = new AiArchiveExportSummary();
            summary.FilesCsvPath = filesCsvPath;
            summary.FoldersCsvPath = foldersCsvPath;
            if (rootNode == null) return summary;

            DateTime now = DateTime.Now;
            const double daysPerMonth = 30.4375;
            double thresholdDays = months > 0 ? months * daysPerMonth : -1.0;
            DateTime cutoff = months > 0 ? now.AddDays(-thresholdDays) : DateTime.MinValue;
            summary.CutoffDate = cutoff;

            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var utf8Bom = new System.Text.UTF8Encoding(true);
            string rootTrim = (rootNode.FullPath ?? "").TrimEnd('\\');

            var aggs = new List<AiFolderAgg>();
            var stack = new Stack<AiStackEntry>();
            stack.Push(new AiStackEntry { Node = rootNode, Depth = 0, ParentIndex = -1 });

            int totalFilesExported = 0;
            int archivableFilesCount = 0;
            long totalRawBytes = 0;
            long archivableRawBytes = 0;

            bool writeFilesCsv = !string.IsNullOrWhiteSpace(filesCsvPath);
            bool writeFoldersCsv = !string.IsNullOrWhiteSpace(foldersCsvPath);

            StreamWriter fw = null;
            try
            {
                if (writeFilesCsv)
                {
                    fw = new StreamWriter(filesCsvPath, false, utf8Bom, 65536);
                    fw.WriteLine("CheminRelatifDossier;NomFichier;Extension;TailleOctets;TailleLisible;DerniereModification;DernierAcces;AgeJours;AgeMois;StatutSeuil;Proprietaire;CheminComplet");
                }

                while (stack.Count > 0)
                {
                    var cur = stack.Pop();
                    var n = cur.Node;
                    if (n == null) continue;

                    string fullTrim = (n.FullPath ?? "").TrimEnd('\\');
                    string relPath;
                    if (string.Equals(fullTrim, rootTrim, StringComparison.OrdinalIgnoreCase))
                    {
                        relPath = ".";
                    }
                    else if (rootTrim.Length > 0 && fullTrim.StartsWith(rootTrim + "\\", StringComparison.OrdinalIgnoreCase))
                    {
                        relPath = fullTrim.Substring(rootTrim.Length + 1);
                    }
                    else
                    {
                        relPath = string.IsNullOrEmpty(n.FullPath) ? (n.Name ?? ".") : n.FullPath;
                    }

                    int myIndex = aggs.Count;
                    var agg = new AiFolderAgg
                    {
                        Depth = cur.Depth,
                        ParentIndex = cur.ParentIndex,
                        RelPath = relPath,
                        TotalBytes = 0,
                        TotalFiles = 0,
                        ColdBytes = 0,
                        ColdFiles = 0,
                        LatestActivity = DateTime.MinValue,
                        ExtBytes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
                    };
                    aggs.Add(agg);

                    var direct = n.DirectFiles;
                    for (int i = 0; i < direct.Count; i++)
                    {
                        var f = direct[i];
                        DateTime refDt = useAccess ? f.LastAccessTime : f.LastWriteTime;
                        double ageDays = (refDt > DateTime.MinValue) ? (now - refDt).TotalDays : 0.0;
                        if (ageDays < 0.0) ageDays = 0.0;
                        double ageMonths = ageDays / daysPerMonth;
                        bool isCold = (months > 0 && refDt > DateTime.MinValue && ageDays >= thresholdDays);
                        string status = isCold ? "Archivable" : "Actif";
                        string ext = string.IsNullOrEmpty(f.Extension) ? "(sans ext)" : f.Extension.ToLowerInvariant();

                        if (fw != null)
                        {
                            string modStr = (f.LastWriteTime > DateTime.MinValue) ? f.LastWriteTime.ToString("yyyy-MM-dd HH:mm", inv) : "";
                            string accStr = (f.LastAccessTime > DateTime.MinValue) ? f.LastAccessTime.ToString("yyyy-MM-dd HH:mm", inv) : "";

                            fw.Write(EscapeCsvText(relPath));
                            fw.Write(';');
                            fw.Write(EscapeCsvText(f.Name ?? ""));
                            fw.Write(';');
                            fw.Write(EscapeCsvText(ext));
                            fw.Write(';');
                            fw.Write(f.RawSize);
                            fw.Write(';');
                            fw.Write(EscapeCsvText(FolderNode.FormatBytes(f.RawSize)));
                            fw.Write(';');
                            fw.Write(modStr);
                            fw.Write(';');
                            fw.Write(accStr);
                            fw.Write(';');
                            fw.Write((int)Math.Floor(ageDays));
                            fw.Write(';');
                            fw.Write(Math.Round(ageMonths, 1).ToString("0.0", inv));
                            fw.Write(';');
                            fw.Write(status);
                            fw.Write(';');
                            fw.Write(EscapeCsvText(f.Owner ?? ""));
                            fw.Write(';');
                            fw.WriteLine(EscapeCsvText(f.FullPath ?? ""));
                        }

                        totalFilesExported++;
                        totalRawBytes += f.RawSize;
                        agg.TotalBytes += f.RawSize;
                        agg.TotalFiles++;
                        if (isCold)
                        {
                            archivableFilesCount++;
                            archivableRawBytes += f.RawSize;
                            agg.ColdBytes += f.RawSize;
                            agg.ColdFiles++;
                        }
                        if (refDt > agg.LatestActivity) agg.LatestActivity = refDt;

                        if (writeFoldersCsv)
                        {
                            long prevExt;
                            if (agg.ExtBytes.TryGetValue(ext, out prevExt)) agg.ExtBytes[ext] = prevExt + f.RawSize;
                            else agg.ExtBytes[ext] = f.RawSize;
                        }
                    }

                    if (!n.IsVirtualFilesNode)
                    {
                        var subs = n.SubFolders;
                        for (int i = subs.Count - 1; i >= 0; i--)
                        {
                            stack.Push(new AiStackEntry { Node = subs[i], Depth = cur.Depth + 1, ParentIndex = myIndex });
                        }
                    }
                }
            }
            finally
            {
                if (fw != null) fw.Dispose();
            }

            // Agrégation ascendante (récursive) par dossier
            for (int i = aggs.Count - 1; i >= 1; i--)
            {
                var child = aggs[i];
                if (child.ParentIndex < 0) continue;
                var parent = aggs[child.ParentIndex];
                parent.TotalBytes += child.TotalBytes;
                parent.TotalFiles += child.TotalFiles;
                parent.ColdBytes += child.ColdBytes;
                parent.ColdFiles += child.ColdFiles;
                if (child.LatestActivity > parent.LatestActivity) parent.LatestActivity = child.LatestActivity;

                if (writeFoldersCsv)
                {
                    foreach (var kv in child.ExtBytes)
                    {
                        long prevExt;
                        if (parent.ExtBytes.TryGetValue(kv.Key, out prevExt)) parent.ExtBytes[kv.Key] = prevExt + kv.Value;
                        else parent.ExtBytes[kv.Key] = kv.Value;
                    }
                }
            }

            var nonEmpty = new List<AiFolderAgg>();
            for (int i = 0; i < aggs.Count; i++)
            {
                if (i == 0 || aggs[i].TotalFiles > 0) nonEmpty.Add(aggs[i]);
            }

            if (writeFoldersCsv)
            {
                nonEmpty.Sort(delegate(AiFolderAgg a, AiFolderAgg b)
                {
                    int cmp = b.ColdBytes.CompareTo(a.ColdBytes);
                    if (cmp != 0) return cmp;
                    cmp = b.TotalBytes.CompareTo(a.TotalBytes);
                    if (cmp != 0) return cmp;
                    return string.Compare(a.RelPath, b.RelPath, StringComparison.OrdinalIgnoreCase);
                });

                using (var dw = new StreamWriter(foldersCsvPath, false, utf8Bom, 65536))
                {
                    dw.WriteLine("CheminDossier;Niveau;NbFichiersTotal;TailleTotaleOctets;TailleTotaleMo;TailleTotaleLisible;NbFichiersArchivables;TailleArchivableOctets;TailleArchivableMo;TailleArchivableLisible;PctVolumeArchivable;DerniereActivite;AgeInactiviteMois;ExtensionsPrincipales");

                    for (int i = 0; i < nonEmpty.Count; i++)
                    {
                        var a = nonEmpty[i];
                        double totalMb = Math.Round(a.TotalBytes / 1048576.0, 2);
                        double coldMb = Math.Round(a.ColdBytes / 1048576.0, 2);
                        double coldPct = (a.TotalBytes > 0) ? Math.Round((a.ColdBytes * 100.0) / a.TotalBytes, 1) : 0.0;
                        string lastActStr = (a.LatestActivity > DateTime.MinValue) ? a.LatestActivity.ToString("yyyy-MM-dd", inv) : "";
                        double inactMonths = (a.LatestActivity > DateTime.MinValue) ? Math.Round(Math.Max(0.0, (now - a.LatestActivity).TotalDays) / daysPerMonth, 1) : 0.0;

                        var extList = new List<KeyValuePair<string, long>>(a.ExtBytes);
                        extList.Sort(delegate(KeyValuePair<string, long> x, KeyValuePair<string, long> y) { return y.Value.CompareTo(x.Value); });
                        var topExtSb = new System.Text.StringBuilder();
                        int topN = Math.Min(3, extList.Count);
                        for (int e = 0; e < topN; e++)
                        {
                            if (e > 0) topExtSb.Append(", ");
                            int extPct = (a.TotalBytes > 0) ? (int)Math.Round((extList[e].Value * 100.0) / a.TotalBytes) : 0;
                            topExtSb.Append(extList[e].Key);
                            topExtSb.Append(" (");
                            topExtSb.Append(extPct);
                            topExtSb.Append("%)");
                        }

                        dw.Write(EscapeCsvText(a.RelPath));
                        dw.Write(';');
                        dw.Write(a.Depth);
                        dw.Write(';');
                        dw.Write(a.TotalFiles);
                        dw.Write(';');
                        dw.Write(a.TotalBytes);
                        dw.Write(';');
                        dw.Write(totalMb.ToString("0.00", inv));
                        dw.Write(';');
                        dw.Write(EscapeCsvText(FolderNode.FormatBytes(a.TotalBytes)));
                        dw.Write(';');
                        dw.Write(a.ColdFiles);
                        dw.Write(';');
                        dw.Write(a.ColdBytes);
                        dw.Write(';');
                        dw.Write(coldMb.ToString("0.00", inv));
                        dw.Write(';');
                        dw.Write(EscapeCsvText(FolderNode.FormatBytes(a.ColdBytes)));
                        dw.Write(';');
                        dw.Write(coldPct.ToString("0.0", inv));
                        dw.Write(';');
                        dw.Write(lastActStr);
                        dw.Write(';');
                        dw.Write(inactMonths.ToString("0.0", inv));
                        dw.Write(';');
                        dw.WriteLine(EscapeCsvText(topExtSb.ToString()));
                    }
                }
            }

            summary.TotalFilesExported = totalFilesExported;
            summary.TotalFoldersExported = nonEmpty.Count;
            summary.ArchivableFilesCount = archivableFilesCount;
            summary.TotalRawBytes = totalRawBytes;
            summary.ArchivableRawBytes = archivableRawBytes;
            return summary;
        }
    }

    public class AiArchiveExportSummary
    {
        public int TotalFilesExported { get; set; }
        public int TotalFoldersExported { get; set; }
        public int ArchivableFilesCount { get; set; }
        public long TotalRawBytes { get; set; }
        public long ArchivableRawBytes { get; set; }
        public string FilesCsvPath { get; set; }
        public string FoldersCsvPath { get; set; }
        public DateTime CutoffDate { get; set; }
    }

    public class CostMonthlyProfile
    {
        public long TotalBytes { get; set; }
        public int TotalCount { get; set; }
        public long[] ColdBytesByMonth { get; set; }
        public int[] ColdCountByMonth { get; set; }

        public CostMonthlyProfile()
        {
            ColdBytesByMonth = new long[121];
            ColdCountByMonth = new int[121];
        }
    }

    // =========================================================================
    // MOTEUR RAPPORT & ARCHIVAGE (DATES SEUILS + LAZY GETTERS + PAGINATION)
    // =========================================================================
}
