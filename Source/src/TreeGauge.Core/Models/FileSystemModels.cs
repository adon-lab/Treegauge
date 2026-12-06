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
    public class DriveDisplayItem
    {
        public string Name { get; set; }
        public string TotalStr { get; set; }
        public string FreeStr { get; set; }
        public double FreePct { get; set; }
        public string FreePctStr { get; set; }
    }

    public class FileItem
    {
        public string Name { get; set; }
        public string FullPath { get; set; }
        public string Extension { get; set; }
        public long RawSize { get; set; }
        public long AllocatedSize { get; set; }
        public DateTime LastWriteTime { get; set; }
        public DateTime LastAccessTime { get; set; }
        public string Owner { get; set; }
        public string CreatedBy { get; set; }
        public string LastModifiedBy { get; set; }
        public bool OfficeMetaChecked { get; set; }
        public bool AccessDenied { get; set; }
        public string AccessDeniedReason { get; set; }
    }

    public class FolderNode : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        private static readonly Brush HighlightBorderOn;
        private static readonly Brush HighlightBgOn;

        static FolderNode()
        {
            var border = new SolidColorBrush(Color.FromRgb(37, 99, 235));
            border.Freeze();
            HighlightBorderOn = border;

            var bg = new SolidColorBrush(Color.FromArgb(42, 37, 99, 235));
            bg.Freeze();
            HighlightBgOn = bg;
        }

        private readonly object _syncLock = new object();
        private readonly List<FolderNode> _pendingUiChildren = new List<FolderNode>();
        private long _rawSize;
        private long _allocatedSize;
        private int _totalFilesCount;
        private int _totalFoldersCount;
        private double _percentOfParent;
        private bool _isScanning;
        private bool _isExpanded;
        private bool _isSelected;
        private bool _isHighlighted;
        private volatile bool _isDirty;

        public string Name { get; set; }
        public string FullPath { get; set; }
        public long DirectFilesRawSize { get; set; }
        public long DirectFilesAllocatedSize { get; set; }
        public int DirectFilesCount { get; set; }
        public DateTime LastWriteTime { get; set; }
        public DateTime LastAccessTime { get; set; }
        public string Owner { get; set; }
        public bool IsVirtualFilesNode { get; set; }
        public bool AccessDenied { get; set; }
        public string AccessDeniedReason { get; set; }
        public int AccessDeniedWin32Error { get; set; }
        public FolderNode Parent { get; set; }
        public List<FolderNode> SubFolders { get; set; }
        public List<FileItem> DirectFiles { get; set; }
        public ObservableCollection<FolderNode> UiChildren { get; set; }

        public FolderNode()
        {
            SubFolders = new List<FolderNode>();
            DirectFiles = new List<FileItem>();
            UiChildren = new ObservableCollection<FolderNode>();
        }

        public long RawSize
        {
            get { return Interlocked.Read(ref _rawSize); }
            set { Interlocked.Exchange(ref _rawSize, value); _isDirty = true; }
        }

        public long AllocatedSize
        {
            get { return Interlocked.Read(ref _allocatedSize); }
            set { Interlocked.Exchange(ref _allocatedSize, value); _isDirty = true; }
        }

        public int TotalFilesCount
        {
            get { return _totalFilesCount; }
            set { _totalFilesCount = value; _isDirty = true; }
        }

        public int TotalFoldersCount
        {
            get { return _totalFoldersCount; }
            set { _totalFoldersCount = value; _isDirty = true; }
        }

        public double PercentOfParent
        {
            get { return _percentOfParent; }
            set
            {
                if (Math.Abs(_percentOfParent - value) > 0.05)
                {
                    _percentOfParent = value;
                    OnPropertyChanged("PercentOfParent");
                    OnPropertyChanged("PercentText");
                }
            }
        }

        public bool IsScanning
        {
            get { return _isScanning; }
            set
            {
                if (_isScanning != value)
                {
                    _isScanning = value;
                    _isDirty = true;
                }
            }
        }

        public bool IsExpanded
        {
            get { return _isExpanded; }
            set
            {
                if (_isExpanded != value)
                {
                    _isExpanded = value;
                    OnPropertyChanged("IsExpanded");
                    if (value) SyncToUi();
                }
            }
        }

        public bool IsSelected
        {
            get { return _isSelected; }
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    OnPropertyChanged("IsSelected");
                }
            }
        }

        public bool IsHighlighted
        {
            get { return _isHighlighted; }
            set
            {
                if (_isHighlighted != value)
                {
                    _isHighlighted = value;
                    OnPropertyChanged("IsHighlighted");
                    OnPropertyChanged("HighlightBorderBrush");
                    OnPropertyChanged("HighlightBgBrush");
                    OnPropertyChanged("HighlightBorderThickness");
                }
            }
        }

        public Brush HighlightBorderBrush { get { return _isHighlighted ? HighlightBorderOn : Brushes.Transparent; } }
        public Brush HighlightBgBrush { get { return _isHighlighted ? HighlightBgOn : Brushes.Transparent; } }
        public Thickness HighlightBorderThickness { get { return _isHighlighted ? new Thickness(2) : new Thickness(0); } }

        public void ExpandAncestors()
        {
            FolderNode curr = Parent;
            while (curr != null)
            {
                curr.IsExpanded = true;
                curr = curr.Parent;
            }
        }

        public string ScanBarVisibility { get { return _isScanning ? "Visible" : "Collapsed"; } }

        public string NodeIcon
        {
            get
            {
                if (_isScanning) return "\u23F3";
                if (IsVirtualFilesNode) return "\uD83D\uDCC4";
                return "\uD83D\uDCC1";
            }
        }

        public string DisplaySize { get { return FormatBytes(RawSize); } }
        public string PercentText { get { return string.Format("{0:0.#}%", _percentOfParent); } }
        public string DisplayFilesText
        {
            get
            {
                if (IsVirtualFilesNode) return "";
                return string.Format(System.Globalization.CultureInfo.CurrentCulture, "({0:N0} fich.)", _totalFilesCount);
            }
        }
        public string TreeToolTip
        {
            get
            {
                int c = IsVirtualFilesNode ? DirectFilesCount : _totalFilesCount;
                return string.Format(System.Globalization.CultureInfo.CurrentCulture, "{0}\nTaille : {1} ({2})\nFichiers : {3:N0}", Name, DisplaySize, PercentText, c);
            }
        }

        public string DisplayLabel
        {
            get
            {
                if (IsVirtualFilesNode) return string.Format("[{0} Fichiers]", DirectFilesCount);
                return Name;
            }
        }

        public void AddSizeBubbleUp(long rawDelta, long allocDelta, int filesDelta, int foldersDelta)
        {
            FolderNode curr = this;
            while (curr != null)
            {
                if (rawDelta != 0) Interlocked.Add(ref curr._rawSize, rawDelta);
                if (allocDelta != 0) Interlocked.Add(ref curr._allocatedSize, allocDelta);
                if (filesDelta != 0) Interlocked.Add(ref curr._totalFilesCount, filesDelta);
                if (foldersDelta != 0) Interlocked.Add(ref curr._totalFoldersCount, foldersDelta);
                curr._isDirty = true;
                curr = curr.Parent;
            }
        }

        public void EnqueueChildForUi(FolderNode child)
        {
            lock (_syncLock)
            {
                _pendingUiChildren.Add(child);
                _isDirty = true;
            }
        }

        public void SyncToUi()
        {
            if (_isExpanded || Parent == null)
            {
                List<FolderNode> toAdd = null;
                lock (_syncLock)
                {
                    if (_pendingUiChildren.Count > 0)
                    {
                        toAdd = new List<FolderNode>(_pendingUiChildren);
                        _pendingUiChildren.Clear();
                    }
                }

                if (toAdd != null)
                {
                    foreach (var c in toAdd)
                    {
                        if (!UiChildren.Contains(c)) UiChildren.Add(c);
                    }
                }
            }

            if (_isDirty)
            {
                _isDirty = false;
                OnPropertyChanged("DisplaySize");
                OnPropertyChanged("DisplayFilesText");
                OnPropertyChanged("TreeToolTip");
                OnPropertyChanged("NodeIcon");
                OnPropertyChanged("ScanBarVisibility");
                OnPropertyChanged("IsScanning");
                OnPropertyChanged("DisplayLabel");
            }

            if (_isExpanded || Parent == null)
            {
                long mySize = RawSize;
                for (int i = 0; i < UiChildren.Count; i++)
                {
                    var child = UiChildren[i];
                    child.PercentOfParent = mySize > 0 ? Math.Round((double)child.RawSize / mySize * 100.0, 1) : 0;
                    child.SyncToUi();
                }
            }
        }

        public void FinalizeTree()
        {
            _isScanning = false;
            lock (_syncLock)
            {
                _pendingUiChildren.Clear();
            }
            SyncToUi();

            foreach (var child in SubFolders) child.FinalizeTree();

            SubFolders = SubFolders.OrderByDescending(x => x.RawSize).ToList();

            var finalChildren = new List<FolderNode>(SubFolders);
            if (!IsVirtualFilesNode && DirectFilesCount > 0)
            {
                finalChildren.Add(new FolderNode
                {
                    Name = string.Format("[{0} Fichiers]", DirectFilesCount),
                    FullPath = FullPath,
                    RawSize = DirectFilesRawSize,
                    AllocatedSize = DirectFilesAllocatedSize,
                    DirectFilesCount = DirectFilesCount,
                    TotalFilesCount = DirectFilesCount,
                    PercentOfParent = RawSize > 0 ? Math.Round((double)DirectFilesRawSize / RawSize * 100.0, 1) : 0,
                    IsVirtualFilesNode = true,
                    Parent = this,
                    DirectFiles = DirectFiles
                });
            }

            finalChildren = finalChildren.OrderByDescending(x => x.RawSize).ToList();

            UiChildren.Clear();
            long mySize = RawSize;
            foreach (var c in finalChildren)
            {
                c.PercentOfParent = mySize > 0 ? Math.Round((double)c.RawSize / mySize * 100.0, 1) : 0;
                UiChildren.Add(c);
            }

            OnPropertyChanged("DisplaySize");
            OnPropertyChanged("DisplayFilesText");
            OnPropertyChanged("TreeToolTip");
            OnPropertyChanged("NodeIcon");
            OnPropertyChanged("ScanBarVisibility");
            OnPropertyChanged("IsScanning");
        }

        protected void OnPropertyChanged(string propName)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(propName));
        }

        public static string FormatBytes(long bytes)
        {
            string[] sizes = { "o", "Ko", "Mo", "Go", "To" };
            double len = bytes;
            int order = 0;
            while (len >= 1024 && order < sizes.Length - 1)
            {
                order++;
                len /= 1024;
            }
            return string.Format("{0:0.##} {1}", len, sizes[order]);
        }
    }

    // =========================================================================
    // MOTEUR SNAPSHOT & COMPARAISON DE DEUX SCANS (SNAPSHOT DIFF)
    // =========================================================================
}
