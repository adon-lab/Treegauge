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

    // =========================================================================
    // MOTEUR EXTENSIONS (AGRÉGATION C# 1 PASSE, DICTIONNAIRE O(1), BRUSHES GELÉS)
    // =========================================================================
    public class ExtensionRowItem
    {
        public string Label { get; set; }
        public int Count { get; set; }
        public long RawSize { get; set; }
        public string SizeStr { get; set; }
        public double Percent { get; set; }
        public string PctStr { get; set; }
        public Brush ColorBrush { get; set; }
    }

    public static class ExtensionsEngine
    {
        private class ExtAcc
        {
            public string Label;
            public int Count;
            public long RawSize;
        }

        private static readonly Dictionary<string, string> FamilyMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Images
            { ".jpg", "Images" }, { ".jpeg", "Images" }, { ".png", "Images" }, { ".gif", "Images" },
            { ".bmp", "Images" }, { ".raw", "Images" }, { ".dng", "Images" }, { ".nef", "Images" },
            { ".tiff", "Images" }, { ".webp", "Images" },
            // Vidéos
            { ".mp4", "Vidéos" }, { ".mkv", "Vidéos" }, { ".avi", "Vidéos" }, { ".mov", "Vidéos" },
            { ".wmv", "Vidéos" }, { ".flv", "Vidéos" },
            // Audio
            { ".mp3", "Audio" }, { ".wav", "Audio" }, { ".flac", "Audio" }, { ".aac", "Audio" },
            { ".ogg", "Audio" },
            // Documents
            { ".pdf", "Documents" }, { ".doc", "Documents" }, { ".docx", "Documents" }, { ".xls", "Documents" },
            { ".xlsx", "Documents" }, { ".ppt", "Documents" }, { ".pptx", "Documents" }, { ".txt", "Documents" },
            { ".csv", "Documents" }, { ".pub", "Documents" },
            // Archives
            { ".zip", "Archives" }, { ".rar", "Archives" }, { ".7z", "Archives" }, { ".tar", "Archives" },
            { ".gz", "Archives" }, { ".iso", "Archives" },
            // Code / Config
            { ".ps1", "Code / Config" }, { ".cs", "Code / Config" }, { ".js", "Code / Config" }, { ".ts", "Code / Config" },
            { ".py", "Code / Config" }, { ".html", "Code / Config" }, { ".css", "Code / Config" }, { ".json", "Code / Config" },
            { ".xml", "Code / Config" }, { ".sql", "Code / Config" },
            // Exécutables
            { ".exe", "Exécutables" }, { ".dll", "Exécutables" }, { ".msi", "Exécutables" }, { ".sys", "Exécutables" }
        };

        private static readonly Brush[] PaletteBrushes;

        static ExtensionsEngine()
        {
            Color[] colors = new Color[]
            {
                Color.FromRgb(37, 99, 235),   // #2563EB
                Color.FromRgb(16, 185, 129),  // #10B981
                Color.FromRgb(245, 158, 11),  // #F59E0B
                Color.FromRgb(239, 68, 68),   // #EF4444
                Color.FromRgb(139, 92, 246),  // #8B5CF6
                Color.FromRgb(236, 72, 153),  // #EC4899
                Color.FromRgb(6, 182, 212),   // #06B6D4
                Color.FromRgb(132, 204, 22),  // #84CC16
                Color.FromRgb(249, 115, 22),  // #F97316
                Color.FromRgb(99, 102, 241),  // #6366F1
                Color.FromRgb(20, 184, 166),  // #14B8A6
                Color.FromRgb(168, 85, 247),  // #A855F7
                Color.FromRgb(2, 132, 199),   // #0284C7
                Color.FromRgb(5, 150, 105),   // #059669
                Color.FromRgb(217, 119, 6),   // #D97706
                Color.FromRgb(220, 38, 38),   // #DC2626
                Color.FromRgb(124, 58, 237),  // #7C3AED
                Color.FromRgb(219, 39, 119),  // #DB2777
                Color.FromRgb(8, 145, 178),   // #0891B2
                Color.FromRgb(101, 163, 13),  // #65A30D
                Color.FromRgb(234, 88, 12),   // #EA580C
                Color.FromRgb(79, 70, 229),   // #4F46E5
                Color.FromRgb(13, 148, 136),  // #0D9488
                Color.FromRgb(100, 116, 139)  // #64748B
            };

            PaletteBrushes = new Brush[colors.Length];
            for (int i = 0; i < colors.Length; i++)
            {
                var br = new SolidColorBrush(colors[i]);
                br.Freeze();
                PaletteBrushes[i] = br;
            }
        }

        public static string GetFamily(string ext)
        {
            if (string.IsNullOrEmpty(ext)) return "Autres";
            string family;
            return FamilyMap.TryGetValue(ext, out family) ? family : "Autres";
        }

        public static List<ExtensionRowItem> BuildExtensionRows(FolderNode node, bool groupByFamily)
        {
            var result = new List<ExtensionRowItem>();
            if (node == null) return result;

            var map = new Dictionary<string, ExtAcc>(StringComparer.OrdinalIgnoreCase);
            long totalRaw = 0;

            var stack = new Stack<FolderNode>();
            stack.Push(node);

            while (stack.Count > 0)
            {
                var n = stack.Pop();
                var direct = n.DirectFiles;
                for (int i = 0; i < direct.Count; i++)
                {
                    var f = direct[i];
                    string key = groupByFamily
                        ? GetFamily(f.Extension)
                        : (string.IsNullOrEmpty(f.Extension) ? "(sans ext.)" : f.Extension);

                    ExtAcc acc;
                    if (!map.TryGetValue(key, out acc))
                    {
                        acc = new ExtAcc { Label = key };
                        map[key] = acc;
                    }
                    acc.Count++;
                    acc.RawSize += f.RawSize;
                    totalRaw += f.RawSize;
                }

                if (!n.IsVirtualFilesNode)
                {
                    var subs = n.SubFolders;
                    for (int i = 0; i < subs.Count; i++) stack.Push(subs[i]);
                }
            }

            if (map.Count == 0) return result;

            var sorted = new List<ExtAcc>(map.Values);
            sorted.Sort((a, b) => b.RawSize.CompareTo(a.RawSize));

            long denom = totalRaw > 0 ? totalRaw : 1L;
            result.Capacity = sorted.Count;
            for (int i = 0; i < sorted.Count; i++)
            {
                var acc = sorted[i];
                double pct = totalRaw > 0 ? Math.Round((double)acc.RawSize / (double)denom * 100.0, 1) : 0.0;
                result.Add(new ExtensionRowItem
                {
                    Label = acc.Label,
                    Count = acc.Count,
                    RawSize = acc.RawSize,
                    SizeStr = FolderNode.FormatBytes(acc.RawSize),
                    Percent = pct,
                    PctStr = string.Format("{0:0.#} %", pct),
                    ColorBrush = PaletteBrushes[i % PaletteBrushes.Length]
                });
            }

            return result;
        }

        public static List<FileItem> GetFilesForLabel(FolderNode node, string label, bool groupByFamily)
        {
            var result = new List<FileItem>();
            if (node == null || string.IsNullOrEmpty(label)) return result;

            var stack = new Stack<FolderNode>();
            stack.Push(node);

            while (stack.Count > 0)
            {
                var n = stack.Pop();
                var direct = n.DirectFiles;
                for (int i = 0; i < direct.Count; i++)
                {
                    var f = direct[i];
                    string key = groupByFamily
                        ? GetFamily(f.Extension)
                        : (string.IsNullOrEmpty(f.Extension) ? "(sans ext.)" : f.Extension);
                    if (string.Equals(key, label, StringComparison.OrdinalIgnoreCase))
                        result.Add(f);
                }

                if (!n.IsVirtualFilesNode)
                {
                    var subs = n.SubFolders;
                    for (int i = 0; i < subs.Count; i++) stack.Push(subs[i]);
                }
            }

            return result;
        }
    }

    // =========================================================================
    // MOTEUR TOP 100 (PARCOURS 1 PASSE À SEUIL GLISSANT + SÉLECTION CORBEILLE)
    // =========================================================================
}
