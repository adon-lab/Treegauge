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
    // MOTEUR DE RECHERCHE GLOBALE INSTANTANÉE EN MÉMOIRE (CTRL+F)
    // =========================================================================
    public class GlobalSearchRow
    {
        public bool IsDir { get; set; }
        public string TypeLabel { get; set; }
        public string Name { get; set; }
        public long RawSize { get; set; }
        public string SizeStr { get; set; }
        public DateTime LastWriteTime { get; set; }
        public string ModifStr { get; set; }
        public string Owner { get; set; }
        public string Location { get; set; }
        public string FullPath { get; set; }
        public FolderNode Node { get; set; }
        public FolderNode ContainingFolder { get; set; }
    }

    public class GlobalSearchResult
    {
        public int TotalMatches { get; set; }
        public long TotalBytes { get; set; }
        public List<GlobalSearchRow> Rows { get; set; }
        public GlobalSearchResult() { Rows = new List<GlobalSearchRow>(); }
    }

    public static class GlobalSearchEngine
    {
        private static System.Text.RegularExpressions.Regex BuildWildcardRegex(string pattern)
        {
            string escaped = System.Text.RegularExpressions.Regex.Escape(pattern)
                .Replace(@"\*", ".*")
                .Replace(@"\?", ".");
            return new System.Text.RegularExpressions.Regex(escaped, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        public static GlobalSearchResult Search(
            List<FolderNode> roots,
            string query,
            int typeMode,      // 0=All, 1=Files only, 2=Folders only
            long minSizeBytes,
            int minAgeDays,
            string ownerFilter,
            int maxRows)
        {
            var result = new GlobalSearchResult();
            if (roots == null || roots.Count == 0) return result;
            if (maxRows <= 0) maxRows = 5000;

            string q = (query ?? "").Trim();
            bool hasQuery = q.Length > 0;
            bool isWild = hasQuery && (q.IndexOf('*') >= 0 || q.IndexOf('?') >= 0);
            System.Text.RegularExpressions.Regex rx = isWild ? BuildWildcardRegex(q) : null;

            string own = (ownerFilter ?? "").Trim();
            bool hasOwner = own.Length > 0;
            DateTime cutoff = (minAgeDays > 0) ? DateTime.Now.AddDays(-minAgeDays) : DateTime.MaxValue;

            var allMatches = new List<GlobalSearchRow>(256);
            var stack = new Stack<FolderNode>();
            for (int r = 0; r < roots.Count; r++)
            {
                if (roots[r] != null) stack.Push(roots[r]);
            }

            while (stack.Count > 0)
            {
                var node = stack.Pop();
                if (node == null || node.IsVirtualFilesNode) continue;

                // Tester le dossier lui-même (si typeMode == 0 ou 2)
                if (typeMode == 0 || typeMode == 2)
                {
                    if (node.RawSize >= minSizeBytes &&
                        (minAgeDays <= 0 || node.LastWriteTime <= cutoff) &&
                        (!hasOwner || (node.Owner != null && node.Owner.IndexOf(own, StringComparison.OrdinalIgnoreCase) >= 0)))
                    {
                        bool match = !hasQuery;
                        if (hasQuery)
                        {
                            string n = node.Name ?? "";
                            string p = node.FullPath ?? "";
                            match = isWild ? (rx.IsMatch(n) || rx.IsMatch(p)) : (n.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || p.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
                        }
                        if (match)
                        {
                            result.TotalMatches++;
                            result.TotalBytes += node.RawSize;
                            allMatches.Add(new GlobalSearchRow
                            {
                                IsDir = true,
                                TypeLabel = "📁",
                                Name = node.Name,
                                RawSize = node.RawSize,
                                SizeStr = FolderNode.FormatBytes(node.RawSize),
                                LastWriteTime = node.LastWriteTime,
                                ModifStr = node.LastWriteTime.ToString("yyyy-MM-dd HH:mm"),
                                Owner = node.Owner ?? "",
                                Location = node.Parent != null ? (node.Parent.FullPath ?? "") : "",
                                FullPath = node.FullPath ?? "",
                                Node = node,
                                ContainingFolder = node.Parent
                            });
                        }
                    }
                }

                // Tester les fichiers directs (si typeMode == 0 ou 1)
                if (typeMode == 0 || typeMode == 1)
                {
                    var files = node.DirectFiles;
                    for (int i = 0; i < files.Count; i++)
                    {
                        var f = files[i];
                        if (f.RawSize < minSizeBytes) continue;
                        if (minAgeDays > 0 && f.LastWriteTime > cutoff) continue;
                        if (hasOwner && (f.Owner == null || f.Owner.IndexOf(own, StringComparison.OrdinalIgnoreCase) < 0)) continue;

                        bool match = !hasQuery;
                        if (hasQuery)
                        {
                            string n = f.Name ?? "";
                            string p = f.FullPath ?? "";
                            match = isWild ? (rx.IsMatch(n) || rx.IsMatch(p)) : (n.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || p.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
                        }
                        if (match)
                        {
                            result.TotalMatches++;
                            result.TotalBytes += f.RawSize;
                            allMatches.Add(new GlobalSearchRow
                            {
                                IsDir = false,
                                TypeLabel = "📄 " + (f.Extension ?? ""),
                                Name = f.Name,
                                RawSize = f.RawSize,
                                SizeStr = FolderNode.FormatBytes(f.RawSize),
                                LastWriteTime = f.LastWriteTime,
                                ModifStr = f.LastWriteTime.ToString("yyyy-MM-dd HH:mm"),
                                Owner = f.Owner ?? "",
                                Location = node.FullPath ?? "",
                                FullPath = f.FullPath ?? "",
                                Node = null,
                                ContainingFolder = node
                            });
                        }
                    }
                }

                for (int s = 0; s < node.SubFolders.Count; s++)
                {
                    stack.Push(node.SubFolders[s]);
                }
            }

            allMatches.Sort((a, b) => b.RawSize.CompareTo(a.RawSize));
            if (allMatches.Count > maxRows)
            {
                result.Rows = allMatches.GetRange(0, maxRows);
            }
            else
            {
                result.Rows = allMatches;
            }
            return result;
        }
    }
    // =========================================================================
    // MOTEUR PROPRIÉTAIRES / QUOTAS (AGRÉGATION PAR UTILISATEUR + INACTIFS)
    // =========================================================================
}
