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
    public class ExtensionStat
    {
        public string Extension { get; set; }
        public int Count { get; set; }
        public long RawSize { get; set; }
        public long AllocatedSize { get; set; }
        public double Percent { get; set; }
        public List<FileItem> Files { get; set; }

        public ExtensionStat() { Files = new List<FileItem>(); }
        public string SizeFormatted { get { return FolderNode.FormatBytes(RawSize); } }
        public string AllocFormatted { get { return FolderNode.FormatBytes(AllocatedSize); } }
        public string PercentFormatted { get { return string.Format("{0:0.##} %", Percent); } }
    }

    public class TreemapBlock
    {
        public ExtensionStat Stat { get; set; }
        public int ColorIndex { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
    }

    public static class TreemapEngine
    {
        public static List<ExtensionStat> BuildExtensionStats(FolderNode node)
        {
            var map = new Dictionary<string, ExtensionStat>(StringComparer.OrdinalIgnoreCase);
            if (node == null) return new List<ExtensionStat>();

            long totalRaw = 0;
            var stack = new Stack<FolderNode>();
            stack.Push(node);

            while (stack.Count > 0)
            {
                var n = stack.Pop();
                foreach (var f in n.DirectFiles)
                {
                    ExtensionStat stat;
                    if (!map.TryGetValue(f.Extension, out stat))
                    {
                        stat = new ExtensionStat { Extension = f.Extension };
                        map[f.Extension] = stat;
                    }
                    stat.Count++;
                    stat.RawSize += f.RawSize;
                    stat.AllocatedSize += f.AllocatedSize;
                    stat.Files.Add(f);
                    totalRaw += f.RawSize;
                }
                if (!n.IsVirtualFilesNode)
                {
                    foreach (var s in n.SubFolders) stack.Push(s);
                }
            }

            var list = map.Values.OrderByDescending(x => x.RawSize).ToList();
            foreach (var st in list)
            {
                st.Percent = totalRaw > 0 ? Math.Round((double)st.RawSize / (double)totalRaw * 100.0, 2) : 0.0;
            }
            return list;
        }

        public static List<TreemapBlock> ComputeLayout(List<ExtensionStat> stats, double width, double height, int maxBlocks)
        {
            var blocks = new List<TreemapBlock>();
            if (stats == null || stats.Count == 0 || width <= 10 || height <= 10) return blocks;

            var working = new List<ExtensionStat>();
            long totalPos = 0;
            for (int i = 0; i < stats.Count; i++)
            {
                if (stats[i].RawSize <= 0) continue;
                if (working.Count < maxBlocks)
                {
                    working.Add(stats[i]);
                    totalPos += stats[i].RawSize;
                }
                else
                {
                    ExtensionStat others = working[working.Count - 1];
                    if (others.Extension != "(Autres)")
                    {
                        others = new ExtensionStat { Extension = "(Autres)" };
                        working.Add(others);
                    }
                    others.Count += stats[i].Count;
                    others.RawSize += stats[i].RawSize;
                    others.AllocatedSize += stats[i].AllocatedSize;
                    others.Files.AddRange(stats[i].Files);
                    totalPos += stats[i].RawSize;
                }
            }

            if (working.Count == 0 || totalPos <= 0) return blocks;
            if (working[working.Count - 1].Extension == "(Autres)")
            {
                working[working.Count - 1].Percent = Math.Round((double)working[working.Count - 1].RawSize / (double)totalPos * 100.0, 2);
            }

            Partition(working, 0, working.Count, 4.0, 4.0, width - 8.0, height - 8.0, blocks);
            for (int i = 0; i < blocks.Count; i++) blocks[i].ColorIndex = i;
            return blocks;
        }

        private static void Partition(List<ExtensionStat> items, int start, int count, double x, double y, double w, double h, List<TreemapBlock> output)
        {
            if (count <= 0 || w <= 0.5 || h <= 0.5) return;

            if (count == 1)
            {
                output.Add(new TreemapBlock { Stat = items[start], X = x, Y = y, Width = w, Height = h });
                return;
            }

            long total = 0;
            for (int i = start; i < start + count; i++) total += items[i].RawSize;
            if (total <= 0) return;

            long half = total / 2;
            long acc = 0;
            int splitCount = 0;
            for (int i = start; i < start + count - 1; i++)
            {
                acc += items[i].RawSize;
                splitCount++;
                if (acc >= half) break;
            }

            double ratio = (double)acc / (double)total;
            if (w >= h)
            {
                double w1 = w * ratio;
                Partition(items, start, splitCount, x, y, w1, h, output);
                Partition(items, start + splitCount, count - splitCount, x + w1, y, w - w1, h, output);
            }
            else
            {
                double h1 = h * ratio;
                Partition(items, start, splitCount, x, y, w, h1, output);
                Partition(items, start + splitCount, count - splitCount, x, y + h1, w, h - h1, output);
            }
        }
    }

}
