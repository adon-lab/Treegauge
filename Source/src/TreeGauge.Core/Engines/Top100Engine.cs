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
    public class Top100RowItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        private bool _isSelected;
        private int _rank;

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

        public int Rank
        {
            get { return _rank; }
            set
            {
                if (_rank != value)
                {
                    _rank = value;
                    var h = PropertyChanged;
                    if (h != null) h(this, new PropertyChangedEventArgs("Rank"));
                }
            }
        }

        public string Name { get; set; }
        public long RawSize { get; set; }
        public long AllocatedSize { get; set; }
        public string SizeStr { get; set; }
        public string AllocStr { get; set; }
        public string ModifStr { get; set; }
        public string AccessStr { get; set; }
        public string FullPath { get; set; }
    }

    public static class Top100Engine
    {
        public static List<Top100RowItem> BuildTopFiles(FolderNode node, int topCount)
        {
            var result = new List<Top100RowItem>();
            if (node == null || topCount <= 0) return result;

            // .NET 8 PriorityQueue<FileItem, long> (min-heap borné O(N log K), zéro tri complet)
            var heap = new PriorityQueue<FileItem, long>(topCount + 1);
            var stack = new Stack<FolderNode>();
            stack.Push(node);

            while (stack.Count > 0)
            {
                var n = stack.Pop();
                var direct = n.DirectFiles;
                for (int i = 0; i < direct.Count; i++)
                {
                    var f = direct[i];
                    if (heap.Count < topCount)
                    {
                        heap.Enqueue(f, f.RawSize);
                    }
                    else if (heap.TryPeek(out _, out long smallest) && f.RawSize > smallest)
                    {
                        heap.DequeueEnqueue(f, f.RawSize);
                    }
                }

                if (!n.IsVirtualFilesNode)
                {
                    var subs = n.SubFolders;
                    for (int i = 0; i < subs.Count; i++) stack.Push(subs[i]);
                }
            }

            if (heap.Count == 0) return result;
            var topBuf = new List<FileItem>(heap.Count);
            while (heap.Count > 0) topBuf.Add(heap.Dequeue());
            topBuf.Reverse();
            result.Capacity = topBuf.Count;

            for (int i = 0; i < topBuf.Count; i++)
            {
                var f = topBuf[i];
                result.Add(new Top100RowItem
                {
                    IsSelected = false,
                    Rank = i + 1,
                    Name = f.Name,
                    RawSize = f.RawSize,
                    AllocatedSize = f.AllocatedSize,
                    SizeStr = FolderNode.FormatBytes(f.RawSize),
                    AllocStr = FolderNode.FormatBytes(f.AllocatedSize),
                    ModifStr = f.LastWriteTime.ToString("yyyy-MM-dd HH:mm"),
                    AccessStr = f.LastAccessTime.ToString("yyyy-MM-dd HH:mm"),
                    FullPath = f.FullPath
                });
            }

            return result;
        }

        public static void SetAllSelected(List<Top100RowItem> rows, bool isSelected)
        {
            if (rows == null) return;
            for (int i = 0; i < rows.Count; i++) rows[i].IsSelected = isSelected;
        }

        public static List<Top100RowItem> GetSelectedItems(List<Top100RowItem> rows)
        {
            var res = new List<Top100RowItem>();
            if (rows == null) return res;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].IsSelected) res.Add(rows[i]);
            }
            return res;
        }
    }

}
