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
    public class AgeBucketResult
    {
        public string Label { get; set; }
        public double MinDays { get; set; }
        public double MaxDays { get; set; }
        public long TotalSize { get; set; }
        public int FileCount { get; set; }
        public List<FileItem> Files { get; set; }

        public AgeBucketResult()
        {
            Files = new List<FileItem>();
        }
    }

    public static class AgeEngine
    {
        public static List<AgeBucketResult> ComputeBuckets(FolderNode node, double[] thresholdDays, string[] labels, bool useAccess)
        {
            var buckets = new List<AgeBucketResult>(7);
            if (node == null || thresholdDays == null || thresholdDays.Length < 6 || labels == null || labels.Length < 6)
                return buckets;

            buckets.Add(new AgeBucketResult { Label = labels[0], MinDays = 0.0, MaxDays = thresholdDays[0] });
            for (int i = 0; i < 5; i++)
            {
                buckets.Add(new AgeBucketResult
                {
                    Label = labels[i] + " - " + labels[i + 1],
                    MinDays = thresholdDays[i],
                    MaxDays = thresholdDays[i + 1]
                });
            }
            buckets.Add(new AgeBucketResult { Label = "> " + labels[5], MinDays = thresholdDays[5], MaxDays = double.MaxValue });

            DateTime now = DateTime.Now;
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
                    double days = (now - dt).TotalDays;
                    if (days < 0) days = 0.0;

                    int bIdx = 6;
                    if (days < thresholdDays[0]) bIdx = 0;
                    else if (days < thresholdDays[1]) bIdx = 1;
                    else if (days < thresholdDays[2]) bIdx = 2;
                    else if (days < thresholdDays[3]) bIdx = 3;
                    else if (days < thresholdDays[4]) bIdx = 4;
                    else if (days < thresholdDays[5]) bIdx = 5;

                    var b = buckets[bIdx];
                    b.Files.Add(f);
                    b.TotalSize += f.RawSize;
                    b.FileCount++;
                }

                if (!n.IsVirtualFilesNode)
                {
                    var subs = n.SubFolders;
                    for (int i = 0; i < subs.Count; i++) stack.Push(subs[i]);
                }
            }

            return buckets;
        }
    }

    // =========================================================================
    // MOTEUR SIMULATION COÛTS (PARCOURS C# 1 PASSE SANS TimeSpan.TotalDays)
    // =========================================================================
}
