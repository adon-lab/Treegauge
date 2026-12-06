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
    public class ArchiveFileItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        private bool _isSelected;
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
        public string Name { get; set; }
        public string FullPath { get; set; }
        public string Extension { get; set; }
        public string ParentFolder { get; set; }
        public FolderNode ContainingFolder { get; set; }
        public long RawSize { get; set; }
        public long AllocatedSize { get; set; }
        public DateTime LastWriteTime { get; set; }
        public DateTime ReferenceNow { get; set; }

        public string SizeStr
        {
            get { return FolderNode.FormatBytes(RawSize); }
        }

        public string ModifStr
        {
            get { return LastWriteTime.ToString("yyyy-MM-dd HH:mm"); }
        }

        public int AgeDays
        {
            get
            {
                double d = (ReferenceNow - LastWriteTime).TotalDays;
                return d > 0 ? (int)Math.Floor(d) : 0;
            }
        }

        public double AgeYears
        {
            get
            {
                double d = (ReferenceNow - LastWriteTime).TotalDays;
                return d > 0 ? Math.Round(d / 365.25, 1) : 0.0;
            }
        }

        public string AgeStr
        {
            get
            {
                double d = (ReferenceNow - LastWriteTime).TotalDays;
                if (d < 0) d = 0.0;
                int daysInt = (int)Math.Floor(d);
                double yrs = Math.Round(d / 365.25, 1);
                return string.Format("{0:0.0} ans ({1} j)", yrs, daysInt);
            }
        }
    }

    public class ArchiveRecommendationItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        private bool _isSelected;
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
        public string Target { get; set; }
        public string Kind { get; set; }
        public int FileCount { get; set; }
        public long TotalSize { get; set; }
        public string SizeStr { get; set; }
        public double PercentOfInactive { get; set; }
        public string PercentStr { get; set; }
    }

    public class ArchiveReportResult
    {
        public long TotalRawSize { get; set; }
        public long TotalAllocatedSize { get; set; }
        public int TotalFiles { get; set; }
        public int TotalFolders { get; set; }

        public long SizeUnder1Y { get; set; }
        public long Size1To2Y { get; set; }
        public long Size2To5Y { get; set; }
        public long SizeOver5Y { get; set; }

        public long InactiveRawSize { get; set; }
        public long InactiveAllocatedSize { get; set; }
        public int InactiveFileCount { get; set; }

        public List<ArchiveRecommendationItem> TopFolders { get; set; }
        public List<ArchiveRecommendationItem> TopExtensions { get; set; }
        public List<ArchiveFileItem> EligibleFiles { get; set; }

        public ArchiveReportResult()
        {
            TopFolders = new List<ArchiveRecommendationItem>();
            TopExtensions = new List<ArchiveRecommendationItem>();
            EligibleFiles = new List<ArchiveFileItem>();
        }
    }

    public static class ArchiveReportEngine
    {
        public static void SetAllSelected(List<ArchiveFileItem> items, bool isSelected)
        {
            if (items == null) return;
            for (int i = 0; i < items.Count; i++) items[i].IsSelected = isSelected;
        }

        public static List<ArchiveFileItem> GetSelectedItems(List<ArchiveFileItem> items)
        {
            var res = new List<ArchiveFileItem>();
            if (items == null) return res;
            for (int i = 0; i < items.Count; i++) { if (items[i].IsSelected) res.Add(items[i]); }
            return res;
        }

        public static long SumSelectedBytes(List<ArchiveFileItem> items)
        {
            long sum = 0;
            if (items == null) return 0;
            for (int i = 0; i < items.Count; i++) { if (items[i].IsSelected) sum += items[i].RawSize; }
            return sum;
        }

        public static int CountSelected(List<ArchiveFileItem> items)
        {
            int c = 0;
            if (items == null) return 0;
            for (int i = 0; i < items.Count; i++) { if (items[i].IsSelected) c++; }
            return c;
        }

        public static void SetAllRecSelected(List<ArchiveRecommendationItem> items, bool isSelected)
        {
            if (items == null) return;
            for (int i = 0; i < items.Count; i++) items[i].IsSelected = isSelected;
        }

        public static List<ArchiveRecommendationItem> GetSelectedRecs(List<ArchiveRecommendationItem> items)
        {
            var res = new List<ArchiveRecommendationItem>();
            if (items == null) return res;
            for (int i = 0; i < items.Count; i++) { if (items[i].IsSelected) res.Add(items[i]); }
            return res;
        }

        public static int CountSelectedRecs(List<ArchiveRecommendationItem> items)
        {
            int c = 0;
            if (items == null) return 0;
            for (int i = 0; i < items.Count; i++) { if (items[i].IsSelected) c++; }
            return c;
        }

        public static long SumSelectedRecBytes(List<ArchiveRecommendationItem> items)
        {
            long sum = 0;
            if (items == null) return 0;
            for (int i = 0; i < items.Count; i++) { if (items[i].IsSelected) sum += items[i].TotalSize; }
            return sum;
        }

        public static List<ArchiveFileItem> FilterByTarget(List<ArchiveFileItem> all, string kind, string target)
        {
            var res = new List<ArchiveFileItem>();
            if (all == null || all.Count == 0 || string.IsNullOrWhiteSpace(target)) return res;
            bool isExt = string.Equals(kind, "Extension", StringComparison.OrdinalIgnoreCase);
            for (int i = 0; i < all.Count; i++)
            {
                var item = all[i];
                if (isExt)
                {
                    string extKey = string.IsNullOrEmpty(item.Extension) ? "(sans ext.)" : item.Extension;
                    if (string.Equals(extKey, target, StringComparison.OrdinalIgnoreCase)) res.Add(item);
                }
                else
                {
                    if (string.Equals(item.ParentFolder ?? "", target, StringComparison.OrdinalIgnoreCase)) res.Add(item);
                }
            }
            return res;
        }

        private class AccBucket
        {
            public int Count;
            public long Size;
        }

        public static ArchiveReportResult BuildReport(FolderNode rootNode, int thresholdYears, bool useAccessDate = false)
        {
            var res = new ArchiveReportResult();
            if (rootNode == null) return res;

            if (thresholdYears < 0) thresholdYears = 0;
            DateTime now = DateTime.Now;
            DateTime cut1Y = now.AddDays(-365.25);
            DateTime cut2Y = now.AddDays(-730.5);
            DateTime cut5Y = now.AddDays(-1826.25);
            DateTime cutThreshold = thresholdYears == 0 ? now.AddDays(1.0) : now.AddDays(-(thresholdYears * 365.25));

            res.TotalRawSize = rootNode.RawSize;
            res.TotalAllocatedSize = rootNode.AllocatedSize;
            res.TotalFiles = rootNode.TotalFilesCount;
            res.TotalFolders = rootNode.TotalFoldersCount;

            var folderMap = new Dictionary<string, AccBucket>(StringComparer.OrdinalIgnoreCase);
            var extMap = new Dictionary<string, AccBucket>(StringComparer.OrdinalIgnoreCase);
            var eligible = new List<ArchiveFileItem>();

            long sizeUnder1Y = 0;
            long size1To2Y = 0;
            long size2To5Y = 0;
            long sizeOver5Y = 0;
            long inactiveRaw = 0;
            long inactiveAlloc = 0;
            int inactiveCount = 0;

            var stack = new Stack<FolderNode>();
            stack.Push(rootNode);

            while (stack.Count > 0)
            {
                var n = stack.Pop();
                string folderPath = (n.FullPath != null ? n.FullPath : "");
                var direct = n.DirectFiles;

                for (int i = 0; i < direct.Count; i++)
                {
                    var f = direct[i];
                    DateTime lwt = useAccessDate
                        ? (f.LastAccessTime > DateTime.MinValue ? f.LastAccessTime : f.LastWriteTime)
                        : f.LastWriteTime;

                    if (lwt > cut1Y) sizeUnder1Y += f.RawSize;
                    else if (lwt > cut2Y) size1To2Y += f.RawSize;
                    else if (lwt > cut5Y) size2To5Y += f.RawSize;
                    else sizeOver5Y += f.RawSize;

                    if (lwt <= cutThreshold)
                    {
                        inactiveRaw += f.RawSize;
                        inactiveAlloc += f.AllocatedSize;
                        inactiveCount++;

                        eligible.Add(new ArchiveFileItem
                        {
                            Name = f.Name,
                            FullPath = f.FullPath,
                            Extension = f.Extension,
                            ParentFolder = folderPath,
                            ContainingFolder = n,
                            RawSize = f.RawSize,
                            AllocatedSize = f.AllocatedSize,
                            LastWriteTime = lwt,
                            ReferenceNow = now
                        });

                        AccBucket fb;
                        if (!folderMap.TryGetValue(folderPath, out fb))
                        {
                            fb = new AccBucket();
                            folderMap[folderPath] = fb;
                        }
                        fb.Count++;
                        fb.Size += f.RawSize;

                        string extKey = string.IsNullOrEmpty(f.Extension) ? "(sans ext.)" : f.Extension;
                        AccBucket eb;
                        if (!extMap.TryGetValue(extKey, out eb))
                        {
                            eb = new AccBucket();
                            extMap[extKey] = eb;
                        }
                        eb.Count++;
                        eb.Size += f.RawSize;
                    }
                }

                if (!n.IsVirtualFilesNode)
                {
                    var subs = n.SubFolders;
                    for (int i = 0; i < subs.Count; i++) stack.Push(subs[i]);
                }
            }

            res.SizeUnder1Y = sizeUnder1Y;
            res.Size1To2Y = size1To2Y;
            res.Size2To5Y = size2To5Y;
            res.SizeOver5Y = sizeOver5Y;
            res.InactiveRawSize = inactiveRaw;
            res.InactiveAllocatedSize = inactiveAlloc;
            res.InactiveFileCount = inactiveCount;

            long denom = inactiveRaw > 0 ? inactiveRaw : 1L;

            res.TopFolders = folderMap
                .OrderByDescending(kv => kv.Value.Size)
                .Select(kv =>
                {
                    double pct = Math.Round((double)kv.Value.Size / (double)denom * 100.0, 1);
                    return new ArchiveRecommendationItem
                    {
                        Target = kv.Key,
                        Kind = "Dossier",
                        FileCount = kv.Value.Count,
                        TotalSize = kv.Value.Size,
                        SizeStr = FolderNode.FormatBytes(kv.Value.Size),
                        PercentOfInactive = pct,
                        PercentStr = string.Format("{0:0.#} %", pct)
                    };
                }).ToList();

            res.TopExtensions = extMap
                .OrderByDescending(kv => kv.Value.Size)
                .Select(kv =>
                {
                    double pct = Math.Round((double)kv.Value.Size / (double)denom * 100.0, 1);
                    return new ArchiveRecommendationItem
                    {
                        Target = kv.Key,
                        Kind = "Extension",
                        FileCount = kv.Value.Count,
                        TotalSize = kv.Value.Size,
                        SizeStr = FolderNode.FormatBytes(kv.Value.Size),
                        PercentOfInactive = pct,
                        PercentStr = string.Format("{0:0.#} %", pct)
                    };
                }).ToList();

            eligible.Sort((a, b) => b.RawSize.CompareTo(a.RawSize));
            res.EligibleFiles = eligible;
            return res;
        }

        public static List<ArchiveFileItem> FilterEligibleFiles(List<ArchiveFileItem> all, string extFilter, long minSizeBytes)
        {
            if (all == null || all.Count == 0) return new List<ArchiveFileItem>();
            string cleanExt = string.IsNullOrWhiteSpace(extFilter) ? "" : extFilter.Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(cleanExt) && !cleanExt.StartsWith(".")) cleanExt = "." + cleanExt;

            if (string.IsNullOrEmpty(cleanExt) && minSizeBytes <= 0)
            {
                return all;
            }

            var res = new List<ArchiveFileItem>();
            for (int i = 0; i < all.Count; i++)
            {
                var item = all[i];
                if (minSizeBytes > 0 && item.RawSize < minSizeBytes) continue;
                if (!string.IsNullOrEmpty(cleanExt) && !string.Equals(item.Extension, cleanExt, StringComparison.OrdinalIgnoreCase)) continue;
                res.Add(item);
            }
            return res;
        }

        public static List<ArchiveFileItem> GetPage(List<ArchiveFileItem> rows, int pageIndex, int pageSize)
        {
            if (rows == null || rows.Count == 0) return new List<ArchiveFileItem>();
            if (pageSize <= 0 || rows.Count <= pageSize) return new List<ArchiveFileItem>(rows);
            int skip = (pageIndex - 1) * pageSize;
            if (skip < 0) skip = 0;
            if (skip >= rows.Count) return new List<ArchiveFileItem>();
            int take = Math.Min(pageSize, rows.Count - skip);
            return rows.GetRange(skip, take);
        }
    }

    // =========================================================================
    // MOTEUR DÉTAILS & TREEMAP & SCANNER
    // =========================================================================
}
