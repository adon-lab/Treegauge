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
    public class DetailRowItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        private bool _isSelected;

        public string Name { get; set; }
        public string DisplayName { get; set; }
        public string Type { get; set; }
        public long RawSize { get; set; }
        public long AllocatedSize { get; set; }
        public string SizeStr { get; set; }
        public string AllocStr { get; set; }
        public double PctVal { get; set; }
        public string PctStr { get; set; }
        public DateTime LastWriteTime { get; set; }
        public string ModifStr { get; set; }
        public DateTime LastAccessTime { get; set; }
        public string AccessStr { get; set; }
        public string Location { get; set; }
        public string FullPath { get; set; }
        public string Owner { get; set; }
        public FolderNode Node { get; set; }
        public FolderNode ContainingFolder { get; set; }
        public bool IsDir { get; set; }
        public FontWeight DisplayFontWeight { get; set; }
        public Brush RowBrush { get; set; }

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

    public static class DetailsEngine
    {
        private const double FiveGb = 5368709120.0;
        private static readonly double LogFiveGb = Math.Log10(FiveGb);
        private static readonly Brush[] HeatmapPalette = new Brush[101];
        private static readonly HashSet<string> ArchiveExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".zip", ".7z", ".rar", ".tar", ".gz", ".bz2", ".xz", ".cab", ".iso", ".tgz", ".lzma"
        };

        static DetailsEngine()
        {
            for (int i = 0; i <= 100; i++)
            {
                double t = i / 100.0;
                byte r, g, b;
                if (t <= 0.5)
                {
                    double k = t * 2.0;
                    r = (byte)(34 + (245 - 34) * k);
                    g = (byte)(197 + (158 - 197) * k);
                    b = (byte)(94 + (11 - 94) * k);
                }
                else
                {
                    double k = (t - 0.5) * 2.0;
                    r = (byte)(245 + (239 - 245) * k);
                    g = (byte)(158 + (68 - 158) * k);
                    b = (byte)(11 + (68 - 11) * k);
                }
                var brush = new SolidColorBrush(Color.FromArgb(72, r, g, b));
                brush.Freeze();
                HeatmapPalette[i] = brush;
            }
        }

        public static Brush GetHeatmapBrush(double ratio)
        {
            int idx = (int)Math.Round(ratio * 100.0);
            if (idx < 0) idx = 0;
            if (idx > 100) idx = 100;
            return HeatmapPalette[idx];
        }

        public static Brush ComputeBrush(DetailRowItem row, string mode, DateTime now)
        {
            if (mode == "Modified")
            {
                double days = (now - row.LastWriteTime).TotalDays;
                return GetHeatmapBrush((days - 7.0) / 723.0);
            }
            if (mode == "Accessed")
            {
                double days = (now - row.LastAccessTime).TotalDays;
                return GetHeatmapBrush((days - 7.0) / 723.0);
            }
            if (row.RawSize <= 0) return GetHeatmapBrush(0.0);
            if (row.RawSize >= FiveGb) return GetHeatmapBrush(1.0);
            return GetHeatmapBrush(Math.Log10((double)row.RawSize + 1.0) / LogFiveGb);
        }

        public static List<DetailRowItem> BuildRows(FolderNode node, string colorMode)
        {
            var list = new List<DetailRowItem>();
            if (node == null) return list;

            DateTime now = DateTime.Now;
            long parentSize = node.RawSize;
            FolderNode filesOwnerFolder = node.IsVirtualFilesNode && node.Parent != null ? node.Parent : node;

            if (!node.IsVirtualFilesNode && node.SubFolders != null)
            {
                // Snapshot tolérant aux ajouts concurrents pendant un scan / rafraîchissement actif
                var subs = node.SubFolders;
                int subCount = subs.Count;
                for (int i = 0; i < subCount; i++)
                {
                    FolderNode s;
                    try
                    {
                        if (i >= subs.Count) break;
                        s = subs[i];
                    }
                    catch { break; }
                    if (s == null) continue;
                    var row = new DetailRowItem
                    {
                        Name = s.Name,
                        DisplayName = "\uD83D\uDCC1 " + s.Name,
                        Type = "Dossier",
                        RawSize = s.RawSize,
                        AllocatedSize = s.AllocatedSize,
                        SizeStr = FolderNode.FormatBytes(s.RawSize),
                        AllocStr = FolderNode.FormatBytes(s.AllocatedSize),
                        PctVal = s.PercentOfParent,
                        PctStr = string.Format("{0:0.#} %", s.PercentOfParent),
                        LastWriteTime = s.LastWriteTime,
                        ModifStr = s.LastWriteTime.ToString("yyyy-MM-dd HH:mm"),
                        LastAccessTime = s.LastAccessTime,
                        AccessStr = s.LastAccessTime.ToString("yyyy-MM-dd HH:mm"),
                        Location = s.FullPath,
                        FullPath = s.FullPath,
                        Owner = s.Owner,
                        Node = s,
                        ContainingFolder = s,
                        IsDir = true,
                        DisplayFontWeight = FontWeights.Bold
                    };
                    row.RowBrush = ComputeBrush(row, colorMode, now);
                    list.Add(row);
                }
            }

            var files = node.DirectFiles;
            int fileCount = files != null ? files.Count : 0;
            for (int i = 0; i < fileCount; i++)
            {
                FileItem f;
                try
                {
                    if (i >= files.Count) break;
                    f = files[i];
                }
                catch { break; }
                if (f == null) continue;
                double pct = parentSize > 0 ? Math.Round((double)f.RawSize / (double)parentSize * 100.0, 1) : 0.0;
                string dirPath = "";
                try { dirPath = Path.GetDirectoryName(f.FullPath); } catch { dirPath = filesOwnerFolder.FullPath; }
                bool isArchive = ArchiveExts.Contains(f.Extension);
                string icon = isArchive ? "\uD83D\uDDDC " : "\uD83D\uDCC4 ";

                var row = new DetailRowItem
                {
                    Name = f.Name,
                    DisplayName = icon + f.Name,
                    Type = f.Extension,
                    RawSize = f.RawSize,
                    AllocatedSize = f.AllocatedSize,
                    SizeStr = FolderNode.FormatBytes(f.RawSize),
                    AllocStr = FolderNode.FormatBytes(f.AllocatedSize),
                    PctVal = pct,
                    PctStr = string.Format("{0:0.#} %", pct),
                    LastWriteTime = f.LastWriteTime,
                    ModifStr = f.LastWriteTime.ToString("yyyy-MM-dd HH:mm"),
                    LastAccessTime = f.LastAccessTime,
                    AccessStr = f.LastAccessTime.ToString("yyyy-MM-dd HH:mm"),
                    Location = dirPath,
                    FullPath = f.FullPath,
                    Owner = f.Owner,
                    Node = null,
                    ContainingFolder = filesOwnerFolder,
                    IsDir = false,
                    DisplayFontWeight = FontWeights.Normal
                };
                row.RowBrush = ComputeBrush(row, colorMode, now);
                list.Add(row);
            }

            return SortAndColor(list, "RawSize", false, colorMode);
        }

        public static List<DetailRowItem> BuildRowsFromFiles(List<FileItem> files, long totalSize, string colorMode)
        {
            var list = new List<DetailRowItem>();
            if (files == null || files.Count == 0) return list;

            DateTime now = DateTime.Now;
            long denom = totalSize > 0 ? totalSize : 1L;
            list.Capacity = files.Count;

            for (int i = 0; i < files.Count; i++)
            {
                var f = files[i];
                double pct = totalSize > 0 ? Math.Round((double)f.RawSize / (double)denom * 100.0, 1) : 0.0;
                string dirPath = "";
                try { dirPath = Path.GetDirectoryName(f.FullPath) ?? ""; } catch { dirPath = ""; }
                bool isArchive = ArchiveExts.Contains(f.Extension);
                string icon = isArchive ? "\uD83D\uDDDC " : "\uD83D\uDCC4 ";

                var row = new DetailRowItem
                {
                    Name = f.Name,
                    DisplayName = icon + f.Name,
                    Type = string.IsNullOrEmpty(f.Extension) ? "(sans ext.)" : f.Extension,
                    RawSize = f.RawSize,
                    AllocatedSize = f.AllocatedSize,
                    SizeStr = FolderNode.FormatBytes(f.RawSize),
                    AllocStr = FolderNode.FormatBytes(f.AllocatedSize),
                    PctVal = pct,
                    PctStr = string.Format("{0:0.#} %", pct),
                    LastWriteTime = f.LastWriteTime,
                    ModifStr = f.LastWriteTime.ToString("yyyy-MM-dd HH:mm"),
                    LastAccessTime = f.LastAccessTime,
                    AccessStr = f.LastAccessTime.ToString("yyyy-MM-dd HH:mm"),
                    Location = dirPath,
                    FullPath = f.FullPath,
                    Owner = f.Owner,
                    Node = null,
                    ContainingFolder = null,
                    IsDir = false,
                    DisplayFontWeight = FontWeights.Normal
                };
                row.RowBrush = ComputeBrush(row, colorMode, now);
                list.Add(row);
            }

            return SortAndColor(list, "RawSize", false, colorMode);
        }

        public static List<DetailRowItem> SortAndColor(List<DetailRowItem> rows, string sortProp, bool ascending, string colorMode)
        {
            if (rows == null || rows.Count == 0) return new List<DetailRowItem>();

            IEnumerable<DetailRowItem> q = rows;
            switch (sortProp)
            {
                case "Name":
                    q = ascending ? rows.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase) : rows.OrderByDescending(x => x.Name, StringComparer.OrdinalIgnoreCase);
                    break;
                case "Type":
                    q = ascending ? rows.OrderBy(x => x.Type, StringComparer.OrdinalIgnoreCase) : rows.OrderByDescending(x => x.Type, StringComparer.OrdinalIgnoreCase);
                    break;
                case "AllocatedSize":
                    q = ascending ? rows.OrderBy(x => x.AllocatedSize) : rows.OrderByDescending(x => x.AllocatedSize);
                    break;
                case "PctVal":
                    q = ascending ? rows.OrderBy(x => x.PctVal) : rows.OrderByDescending(x => x.PctVal);
                    break;
                case "LastWriteTime":
                    q = ascending ? rows.OrderBy(x => x.LastWriteTime) : rows.OrderByDescending(x => x.LastWriteTime);
                    break;
                case "LastAccessTime":
                    q = ascending ? rows.OrderBy(x => x.LastAccessTime) : rows.OrderByDescending(x => x.LastAccessTime);
                    break;
                case "Location":
                    q = ascending ? rows.OrderBy(x => x.Location, StringComparer.OrdinalIgnoreCase) : rows.OrderByDescending(x => x.Location, StringComparer.OrdinalIgnoreCase);
                    break;
                case "Owner":
                    q = ascending ? rows.OrderBy(x => x.Owner, StringComparer.OrdinalIgnoreCase) : rows.OrderByDescending(x => x.Owner, StringComparer.OrdinalIgnoreCase);
                    break;
                default:
                    q = ascending ? rows.OrderBy(x => x.RawSize) : rows.OrderByDescending(x => x.RawSize);
                    break;
            }

            var sorted = q.ToList();
            DateTime now = DateTime.Now;
            for (int i = 0; i < sorted.Count; i++)
            {
                sorted[i].RowBrush = ComputeBrush(sorted[i], colorMode, now);
            }
            return sorted;
        }

        public static List<DetailRowItem> GetPage(List<DetailRowItem> rows, int pageIndex, int pageSize)
        {
            if (rows == null || rows.Count == 0) return new List<DetailRowItem>();
            if (pageSize <= 0 || rows.Count <= pageSize) return new List<DetailRowItem>(rows);
            int skip = (pageIndex - 1) * pageSize;
            if (skip < 0) skip = 0;
            if (skip >= rows.Count) return new List<DetailRowItem>();
            int take = Math.Min(pageSize, rows.Count - skip);
            return rows.GetRange(skip, take);
        }

        public static void SetAllSelected(List<DetailRowItem> rows, bool isSelected)
        {
            if (rows == null) return;
            for (int i = 0; i < rows.Count; i++) rows[i].IsSelected = isSelected;
        }

        public static List<DetailRowItem> GetSelectedItems(List<DetailRowItem> rows)
        {
            var res = new List<DetailRowItem>();
            if (rows == null) return res;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].IsSelected) res.Add(rows[i]);
            }
            return res;
        }
    }
}
