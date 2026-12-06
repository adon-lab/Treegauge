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
    public class DuplicateEntry : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        private bool _isChecked;

        public int GroupId { get; set; }
        public string Name { get; set; }
        public string ContainingPath { get; set; }
        public string FullPath { get; set; }
        public long Size { get; set; }
        public string SizeStr { get; set; }
        public DateTime LastWriteTime { get; set; }
        public string ModifStr { get; set; }
        public DateTime LastAccessTime { get; set; }
        public string AccessStr { get; set; }
        public string TypeStr { get; set; }

        public bool IsChecked
        {
            get { return _isChecked; }
            set
            {
                if (_isChecked != value)
                {
                    _isChecked = value;
                    var h = PropertyChanged;
                    if (h != null) h(this, new PropertyChangedEventArgs("IsChecked"));
                }
            }
        }
    }

    public class DuplicateGroup
    {
        public int GroupId { get; set; }
        public string Name { get; set; }
        public string TypeStr { get; set; }
        public long FileSize { get; set; }
        public long TotalSize { get { return FileSize * Entries.Count; } }
        public DateTime LastWriteTime { get; set; }
        public bool IsExpanded { get; set; }
        public List<DuplicateEntry> Entries { get; set; }

        public DuplicateGroup()
        {
            IsExpanded = true;
            Entries = new List<DuplicateEntry>();
        }
    }

    public class DuplicateDisplayRow : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        private static readonly Brush GroupBgBrush;
        private static readonly Brush ChildBgBrush;

        static DuplicateDisplayRow()
        {
            var g = new SolidColorBrush(Color.FromRgb(184, 205, 224));
            g.Freeze();
            GroupBgBrush = g;

            var c = new SolidColorBrush(Colors.White);
            c.Freeze();
            ChildBgBrush = c;
        }

        private bool _isChecked;

        public bool IsGroupHeader { get; set; }
        public int GroupId { get; set; }
        public DuplicateGroup GroupRef { get; set; }
        public DuplicateEntry EntryRef { get; set; }

        public string Name { get; set; }
        public string ContainingPath { get; set; }
        public string FullPath { get; set; }
        public long Size { get; set; }
        public string SizeStr { get; set; }
        public string ModifStr { get; set; }
        public string AccessStr { get; set; }
        public string TypeStr { get; set; }

        public string ExpandGlyph
        {
            get
            {
                if (!IsGroupHeader || GroupRef == null) return "";
                return GroupRef.IsExpanded ? "\u25BE" : "\u25B8";
            }
        }

        public Visibility ExpandVisibility
        {
            get { return IsGroupHeader ? Visibility.Visible : Visibility.Collapsed; }
        }

        public Thickness RowIndent
        {
            get { return IsGroupHeader ? new Thickness(2, 0, 0, 0) : new Thickness(24, 0, 0, 0); }
        }

        public string IconGlyph
        {
            get { return "\uD83D\uDCC4"; }
        }

        public Brush RowBrush
        {
            get { return IsGroupHeader ? GroupBgBrush : ChildBgBrush; }
        }

        public FontWeight RowFontWeight
        {
            get { return IsGroupHeader ? FontWeights.Bold : FontWeights.Normal; }
        }

        public bool IsChecked
        {
            get
            {
                if (!IsGroupHeader && EntryRef != null) return EntryRef.IsChecked;
                return _isChecked;
            }
            set
            {
                if (IsGroupHeader && GroupRef != null)
                {
                    _isChecked = value;
                    // Cocher un groupe coche tous les doublons sauf le 1er (sécurité), décocher décoche tout
                    for (int i = 0; i < GroupRef.Entries.Count; i++)
                    {
                        GroupRef.Entries[i].IsChecked = value ? (i > 0) : false;
                    }
                    OnPropertyChanged("IsChecked");
                }
                else if (EntryRef != null)
                {
                    if (EntryRef.IsChecked != value)
                    {
                        EntryRef.IsChecked = value;
                        OnPropertyChanged("IsChecked");
                    }
                }
            }
        }

        public void NotifyCheckedChanged()
        {
            OnPropertyChanged("IsChecked");
        }

        private void OnPropertyChanged(string propName)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(propName));
        }
    }

    public class DuplicateSearchJob
    {
        private int _scannedFiles;
        private int _scannedFolders;
        private int _stage;               // 1=Inventaire rapide, 2=Pré-empreinte 4 Ko, 3=SHA-256 complet
        private int _potentialGroups;
        private int _totalCandidates;
        private int _processedCandidates;
        private int _totalFullFiles;
        private int _processedFullFiles;
        private int _confirmedGroups;
        private long _totalBytesToHash;
        private long _hashedBytes;
        private volatile string _currentPath = "";
        private volatile string _stageLabel = "Étape 1/3 — Inventaire rapide...";
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly ManualResetEventSlim _pauseEvent = new ManualResetEventSlim(true);

        public Task<List<DuplicateGroup>> TaskHandle { get; internal set; }
        public bool IsSha256Mode { get; internal set; }
        public int ScannedFiles { get { return Volatile.Read(ref _scannedFiles); } }
        public int ScannedFolders { get { return Volatile.Read(ref _scannedFolders); } }
        public int Stage { get { return Volatile.Read(ref _stage); } }
        public string StageLabel { get { return _stageLabel; } }
        public int PotentialGroups { get { return Volatile.Read(ref _potentialGroups); } }
        public int TotalCandidates { get { return Volatile.Read(ref _totalCandidates); } }
        public int ProcessedCandidates { get { return Volatile.Read(ref _processedCandidates); } }
        public int TotalFullFiles { get { return Volatile.Read(ref _totalFullFiles); } }
        public int ProcessedFullFiles { get { return Volatile.Read(ref _processedFullFiles); } }
        public int ConfirmedGroups { get { return Volatile.Read(ref _confirmedGroups); } }
        public long TotalBytesToHash { get { return Interlocked.Read(ref _totalBytesToHash); } }
        public long HashedBytes { get { return Interlocked.Read(ref _hashedBytes); } }
        public string CurrentPath { get { return _currentPath; } }
        public bool IsPaused { get { return !_pauseEvent.IsSet; } }
        public bool IsCancellationRequested { get { return _cts.IsCancellationRequested; } }

        public bool IsProgressDeterminate
        {
            get { return IsSha256Mode && Stage >= 2; }
        }

        public double ProgressPercent
        {
            get
            {
                if (!IsSha256Mode) return 0.0;
                int st = Stage;
                if (st <= 1) return 0.0;
                if (st == 2)
                {
                    int tot = TotalCandidates;
                    if (tot <= 0) return 30.0;
                    double frac = Math.Min(1.0, (double)ProcessedCandidates / (double)tot);
                    return Math.Round(frac * 30.0, 1);
                }
                if (st >= 3)
                {
                    long totB = TotalBytesToHash;
                    if (totB > 0)
                    {
                        double frac = Math.Min(1.0, (double)HashedBytes / (double)totB);
                        return Math.Round(30.0 + frac * 70.0, 1);
                    }
                    int totF = TotalFullFiles;
                    if (totF > 0)
                    {
                        double frac = Math.Min(1.0, (double)ProcessedFullFiles / (double)totF);
                        return Math.Round(30.0 + frac * 70.0, 1);
                    }
                    return 100.0;
                }
                return 0.0;
            }
        }

        public void Pause() { _pauseEvent.Reset(); }
        public void Resume() { _pauseEvent.Set(); }
        public void Cancel() { _pauseEvent.Set(); _cts.Cancel(); }
        internal CancellationToken Token { get { return _cts.Token; } }
        internal void SetCurrentPath(string p) { _currentPath = p ?? ""; }
        internal void SetStage(int st, string label) { Interlocked.Exchange(ref _stage, st); _stageLabel = label ?? ""; }
        internal void SetStage2Totals(int potGroups, int totCand)
        {
            Interlocked.Exchange(ref _potentialGroups, potGroups);
            Interlocked.Exchange(ref _totalCandidates, totCand);
            Interlocked.Exchange(ref _processedCandidates, 0);
        }
        internal void SetStage3Totals(int totFiles, long totBytes)
        {
            Interlocked.Exchange(ref _totalFullFiles, totFiles);
            Interlocked.Exchange(ref _processedFullFiles, 0);
            Interlocked.Exchange(ref _totalBytesToHash, totBytes);
            Interlocked.Exchange(ref _hashedBytes, 0);
        }
        internal void IncProcessedCandidate() { Interlocked.Increment(ref _processedCandidates); }
        internal void IncProcessedFullFile() { Interlocked.Increment(ref _processedFullFiles); }
        internal void AddHashedBytes(long n) { if (n > 0) Interlocked.Add(ref _hashedBytes, n); }
        internal void IncConfirmedGroup() { Interlocked.Increment(ref _confirmedGroups); }

        internal bool WaitIfPausedOrCancelled()
        {
            if (_cts.IsCancellationRequested) return true;
            if (!_pauseEvent.IsSet)
            {
                try { _pauseEvent.Wait(_cts.Token); }
                catch (OperationCanceledException) { return true; }
            }
            return _cts.IsCancellationRequested;
        }

        internal void AddFile() { Interlocked.Increment(ref _scannedFiles); }
        internal void AddFolder(string p) { Interlocked.Increment(ref _scannedFolders); _currentPath = p; }
    }

    public class SharePointDupTarget
    {
        public SharePointUrlInfo UrlInfo { get; set; }
        public string CookieHeader { get; set; }
        public string[] ExcludedRules { get; set; }
    }

    public static class DuplicateEngine
    {
        public static string BuildTypeLabel(string ext)
        {
            if (string.IsNullOrEmpty(ext)) return "(sans extension)";
            string low = ext.ToLowerInvariant();
            string up = low.TrimStart('.').ToUpperInvariant();
            return string.Format("{0} (Fichier {1})", low, up);
        }

        private struct FastDupFile
        {
            public string Name;
            public string ContainingPath;
            public string FullPath;
            public string Extension;
            public long Size;
            public DateTime LastWriteTime;
            public DateTime LastAccessTime;
        }

        public static DuplicateSearchJob StartFindDuplicates(string[] folderPaths)
        {
            return StartFindDuplicates(folderPaths, false);
        }

        public static DuplicateSearchJob StartFindDuplicates(string[] folderPaths, bool useSha256Content)
        {
            return StartFindDuplicates(folderPaths, null, null, useSha256Content);
        }

        public static DuplicateSearchJob StartFindDuplicates(string[] folderPaths, FolderNode[] inMemoryNodes, bool useSha256Content)
        {
            return StartFindDuplicates(folderPaths, inMemoryNodes, null, useSha256Content);
        }

        public static DuplicateSearchJob StartFindDuplicates(string[] folderPaths, FolderNode[] inMemoryNodes, SharePointDupTarget[] liveSpTargets, bool useSha256Content)
        {
            bool hasSp = (inMemoryNodes != null && inMemoryNodes.Length > 0) || (liveSpTargets != null && liveSpTargets.Length > 0);
            bool effectiveSha = useSha256Content && !hasSp;
            var job = new DuplicateSearchJob { IsSha256Mode = effectiveSha };
            job.SetStage(1, effectiveSha
                ? "Étape 1/3 — Inventaire rapide des candidats potentiels..."
                : (hasSp ? "Analyse SharePoint (Nom + Taille exacte)..." : "Analyse rapide (Nom + Taille + Date)..."));
            string[] copy = folderPaths != null ? (string[])folderPaths.Clone() : new string[0];
            FolderNode[] memCopy = inMemoryNodes != null ? (FolderNode[])inMemoryNodes.Clone() : new FolderNode[0];
            SharePointDupTarget[] spCopy = liveSpTargets != null ? (SharePointDupTarget[])liveSpTargets.Clone() : new SharePointDupTarget[0];
            job.TaskHandle = Task.Run(() => FindDuplicatesCore(copy, memCopy, spCopy, job, effectiveSha));
            return job;
        }

        public static List<DuplicateGroup> FindDuplicates(string[] folderPaths)
        {
            return FindDuplicatesCore(folderPaths, null, null, null, false);
        }

        public static List<DuplicateGroup> FindDuplicates(string[] folderPaths, bool useSha256Content)
        {
            return FindDuplicatesCore(folderPaths, null, null, null, useSha256Content);
        }

        public static string ComputeFileSha256(string fullPath, int maxBytes)
        {
            return ComputeFileSha256Streaming(fullPath, maxBytes, null);
        }

        private static string ComputeFileSha256Streaming(string fullPath, int maxBytes, DuplicateSearchJob job)
        {
            const int FullChunkSize = 262144;
            try
            {
                using var fs = NativeWin32.OpenReadStreamSafe(fullPath, FullChunkSize);
                if (fs == null) return null;

                if (maxBytes > 0)
                {
                    int len = Math.Min(maxBytes, 65536);
                    byte[] buf = ArrayPool<byte>.Shared.Rent(len);
                    try
                    {
                        int read = fs.Read(buf, 0, len);
                        Span<byte> hash = stackalloc byte[32];
                        SHA256.HashData(buf.AsSpan(0, read), hash);
                        return Convert.ToHexString(hash).ToLowerInvariant();
                    }
                    finally { ArrayPool<byte>.Shared.Return(buf); }
                }

                // .NET 8 zero-LOH streaming SHA-256 via ArrayPool<byte>.Shared + IncrementalHash
                byte[] chunk = ArrayPool<byte>.Shared.Rent(FullChunkSize);
                using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                try
                {
                    int n;
                    while ((n = fs.Read(chunk, 0, FullChunkSize)) > 0)
                    {
                        if (job != null && job.WaitIfPausedOrCancelled()) return null;
                        hasher.AppendData(chunk, 0, n);
                        if (job != null) job.AddHashedBytes(n);
                    }
                    Span<byte> finalHash = stackalloc byte[32];
                    hasher.GetHashAndReset(finalHash);
                    return Convert.ToHexString(finalHash).ToLowerInvariant();
                }
                finally { ArrayPool<byte>.Shared.Return(chunk); }
            }
            catch { return null; }
        }

        private static void ScanInMemoryFolderNode(
            FolderNode rootNode,
            ConcurrentDictionary<string, byte> seenFullPaths,
            ConcurrentDictionary<string, ConcurrentBag<FastDupFile>> map,
            bool ignoreDate,
            DuplicateSearchJob job)
        {
            if (rootNode == null) return;
            var stack = new Stack<FolderNode>();
            stack.Push(rootNode);
            while (stack.Count > 0)
            {
                if (job != null && job.WaitIfPausedOrCancelled()) break;
                var cur = stack.Pop();
                if (cur == null) continue;
                if (job != null) job.AddFolder(cur.FullPath ?? cur.Name ?? "");

                if (cur.DirectFiles != null)
                {
                    for (int i = 0; i < cur.DirectFiles.Count; i++)
                    {
                        if (job != null && job.WaitIfPausedOrCancelled()) break;
                        var fi = cur.DirectFiles[i];
                        if (fi == null || string.IsNullOrWhiteSpace(fi.FullPath)) continue;
                        if (!seenFullPaths.TryAdd(fi.FullPath, 0)) continue;
                        if (job != null) job.AddFile();

                        string name = fi.Name ?? "";
                        int dotIdx = name.LastIndexOf('.');
                        string ext = !string.IsNullOrEmpty(fi.Extension) ? fi.Extension : ((dotIdx >= 0 && dotIdx < name.Length - 1) ? name.Substring(dotIdx) : "");

                        string containing = cur.FullPath ?? "";
                        if (string.IsNullOrEmpty(containing))
                        {
                            int slash = fi.FullPath.LastIndexOfAny(new char[] { '/', '\\' });
                            containing = slash > 0 ? fi.FullPath.Substring(0, slash + 1) : "";
                        }

                        // Sur SharePoint (ou comparaison croisée SharePoint <-> Local), TimeLastModified reflète
                        // souvent la date d'upload et non la date d'origine du fichier : on compare sur Nom + Taille exacte.
                        string key = ignoreDate
                            ? (name.ToLowerInvariant() + "|" + fi.RawSize)
                            : (name.ToLowerInvariant() + "|" + fi.RawSize + "|" + fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"));
                        var fdf = new FastDupFile
                        {
                            Name = name,
                            ContainingPath = containing,
                            FullPath = fi.FullPath,
                            Extension = ext,
                            Size = fi.RawSize,
                            LastWriteTime = fi.LastWriteTime,
                            LastAccessTime = fi.LastAccessTime
                        };
                        var bucket = map.GetOrAdd(key, _ => new ConcurrentBag<FastDupFile>());
                        bucket.Add(fdf);
                    }
                }

                if (!cur.IsVirtualFilesNode && cur.SubFolders != null)
                {
                    for (int i = 0; i < cur.SubFolders.Count; i++)
                    {
                        var sub = cur.SubFolders[i];
                        if (sub != null && !sub.IsVirtualFilesNode) stack.Push(sub);
                    }
                }
            }
        }

        private static List<DuplicateGroup> FindDuplicatesCore(string[] folderPaths, FolderNode[] inMemoryNodes, SharePointDupTarget[] liveSpTargets, DuplicateSearchJob job, bool useSha256Content)
        {
            var groups = new List<DuplicateGroup>();
            bool hasLocal = (folderPaths != null && folderPaths.Length > 0);
            bool hasMem = (inMemoryNodes != null && inMemoryNodes.Length > 0);
            bool hasLiveSp = (liveSpTargets != null && liveSpTargets.Length > 0);
            if (!hasLocal && !hasMem && !hasLiveSp) return groups;

            bool ignoreDate = (hasMem || hasLiveSp);
            var seenFullPaths = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
            var map = new ConcurrentDictionary<string, ConcurrentBag<FastDupFile>>(StringComparer.Ordinal);
            var sizeMap = useSha256Content ? new ConcurrentDictionary<long, ConcurrentBag<FastDupFile>>() : null;
            var queue = new ConcurrentQueue<string>();

            // 1. Parcours en mémoire des nœuds déjà analysés (ex. SharePoint REST API)
            if (hasMem)
            {
                for (int i = 0; i < inMemoryNodes.Length; i++)
                {
                    if (job != null && job.WaitIfPausedOrCancelled()) break;
                    ScanInMemoryFolderNode(inMemoryNodes[i], seenFullPaths, map, ignoreDate, job);
                }
            }

            // 2. Scan en direct des cibles SharePoint REST non encore chargées en mémoire
            if (hasLiveSp)
            {
                CancellationToken ct = (job != null) ? job.Token : CancellationToken.None;
                for (int i = 0; i < liveSpTargets.Length; i++)
                {
                    if (job != null && job.WaitIfPausedOrCancelled()) break;
                    var spTgt = liveSpTargets[i];
                    if (spTgt == null || spTgt.UrlInfo == null || !spTgt.UrlInfo.IsValid) continue;
                    var spScanner = new SharePointRestScanner();
                    if (spTgt.ExcludedRules != null && spTgt.ExcludedRules.Length > 0)
                        spScanner.SetExcludedFolders(spTgt.ExcludedRules);
                    spScanner.PrepareRoot(spTgt.UrlInfo, spTgt.CookieHeader ?? "");
                    if (job != null) job.SetCurrentPath("SharePoint : " + spTgt.UrlInfo.TargetFolderServerRelativePath);

                    var scanTask = spScanner.StartScanAsync(ct);
                    while (!scanTask.IsCompleted)
                    {
                        if (job != null)
                        {
                            if (job.IsPaused && !spScanner.IsPaused) spScanner.Pause();
                            else if (!job.IsPaused && spScanner.IsPaused) spScanner.Resume();
                            string cp = spScanner.CurrentPath;
                            if (!string.IsNullOrWhiteSpace(cp)) job.SetCurrentPath("SharePoint : " + cp);
                        }
                        try { scanTask.Wait(150, ct); } catch (OperationCanceledException) { break; } catch { break; }
                    }
                    if (ct.IsCancellationRequested) break;
                    var spRes = scanTask.GetAwaiter().GetResult();
                    if (spRes != null && spRes.Root != null)
                    {
                        spRes.Root.FinalizeTree();
                        ScanInMemoryFolderNode(spRes.Root, seenFullPaths, map, ignoreDate, job);
                    }
                }
            }

            // 3. Parcours Win32 multi-thread des dossiers locaux / SMB
            int pendingWork = 0;
            if (hasLocal)
            {
                foreach (var root in folderPaths)
                {
                    if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
                    string canonical = root;
                    try { canonical = Path.GetFullPath(root); } catch { }
                    queue.Enqueue(canonical);
                    pendingWork++;
                }
            }

            if (pendingWork > 0)
            {
                int workerCount = Math.Min(8, Math.Max(4, Environment.ProcessorCount));
                var workers = new Task[workerCount];

                for (int i = 0; i < workerCount; i++)
                {
                    workers[i] = Task.Run(() =>
                    {
                        var spin = new SpinWait();
                        while (Volatile.Read(ref pendingWork) > 0)
                        {
                            if (job != null && job.WaitIfPausedOrCancelled()) break;
                            string dirPath;
                            if (queue.TryDequeue(out dirPath))
                            {
                                try
                                {
                                    if (job != null) job.AddFolder(dirPath);
                                    ScanDupDirectoryWin32(dirPath, queue, ref pendingWork, seenFullPaths, map, sizeMap, ignoreDate, job);
                                }
                                finally
                                {
                                    Interlocked.Decrement(ref pendingWork);
                                }
                                spin.Reset();
                            }
                            else
                            {
                                spin.SpinOnce();
                            }
                        }
                    });
                }

                Task.WaitAll(workers);
            }

            int gid = 1;
            if (useSha256Content && sizeMap != null)
            {
                // Pré-analyse des candidats potentiels (même taille > 0) pour extrapoler une vraie barre 0% -> 100%
                var stage2Items = new List<FastDupFile>();
                int potGroups = 0;
                foreach (var sizeKv in sizeMap)
                {
                    if (sizeKv.Key <= 0 || sizeKv.Value.Count < 2) continue;
                    potGroups++;
                    foreach (var f in sizeKv.Value) stage2Items.Add(f);
                }

                if (stage2Items.Count == 0 || (job != null && job.IsCancellationRequested))
                {
                    return groups;
                }

                // ÉTAPE 2/3 : Pré-empreinte rapide 4 Ko (multi-thread, 0% -> 30%)
                if (job != null)
                {
                    job.SetStage2Totals(potGroups, stage2Items.Count);
                    job.SetStage(2, "Étape 2/3 — Pré-empreinte rapide (4 Ko)");
                }

                var headMap = new ConcurrentDictionary<string, ConcurrentBag<FastDupFile>>(StringComparer.Ordinal);
                var pOpts = new ParallelOptions { MaxDegreeOfParallelism = Math.Min(4, Math.Max(2, Environment.ProcessorCount)) };

                Parallel.ForEach(stage2Items, pOpts, (cand, loopState) =>
                {
                    if (job != null && job.WaitIfPausedOrCancelled()) { loopState.Stop(); return; }
                    if (job != null) job.SetCurrentPath(cand.Name);
                    string h4k = ComputeFileSha256Streaming(cand.FullPath, 4096, null);
                    if (job != null) job.IncProcessedCandidate();
                    if (string.IsNullOrEmpty(h4k)) return;
                    string key4k = cand.Size.ToString() + "|" + h4k;
                    var bag = headMap.GetOrAdd(key4k, _ => new ConcurrentBag<FastDupFile>());
                    bag.Add(cand);
                });

                if (job != null && job.IsCancellationRequested) return groups;

                // Préparation de l'ÉTAPE 3/3 : calcul exact du volume total restant à hacher en SHA-256 complet
                var stage3Files = new List<Tuple<string, FastDupFile>>();
                var readySmallBuckets = new List<Tuple<string, List<FastDupFile>>>();
                long totalBytesToHash = 0;

                foreach (var hkv in headMap)
                {
                    if (hkv.Value.Count < 2) continue;
                    var list = hkv.Value.ToList();
                    if (list[0].Size <= 4096)
                    {
                        // Pour les fichiers <= 4 Ko, le hash 4 Ko EST déjà le SHA-256 complet !
                        int pipeIdx = hkv.Key.IndexOf('|');
                        string hashOnly = pipeIdx >= 0 ? hkv.Key.Substring(pipeIdx + 1) : hkv.Key;
                        readySmallBuckets.Add(Tuple.Create(hashOnly, list));
                    }
                    else
                    {
                        foreach (var f in list)
                        {
                            stage3Files.Add(Tuple.Create(hkv.Key, f));
                            totalBytesToHash += f.Size;
                        }
                    }
                }

                // ÉTAPE 3/3 : Empreinte SHA-256 complète en streaming par blocs de 256 Ko (multi-thread, 30% -> 100%)
                if (job != null)
                {
                    job.SetStage3Totals(stage3Files.Count, totalBytesToHash);
                    job.SetStage(3, "Étape 3/3 — Empreinte SHA-256 complète");
                }

                // Ajoute d'abord les petits doublons <= 4 Ko déjà confirmés
                foreach (var sb in readySmallBuckets)
                {
                    if (job != null) job.IncConfirmedGroup();
                    var ordered = sb.Item2.OrderBy(x => x.FullPath, StringComparer.OrdinalIgnoreCase).ToList();
                    var first = ordered[0];
                    string shortHash = sb.Item1.Length >= 8 ? sb.Item1.Substring(0, 8) : sb.Item1;
                    var grp = new DuplicateGroup { GroupId = gid, Name = first.Name + " [SHA256:" + shortHash + "]", TypeStr = BuildTypeLabel(first.Extension), FileSize = first.Size, LastWriteTime = first.LastWriteTime, IsExpanded = true };
                    foreach (var fi in ordered)
                    {
                        grp.Entries.Add(new DuplicateEntry { GroupId = gid, Name = fi.Name, ContainingPath = fi.ContainingPath, FullPath = fi.FullPath, Size = fi.Size, SizeStr = FolderNode.FormatBytes(fi.Size).Replace('.', ','), LastWriteTime = fi.LastWriteTime, ModifStr = fi.LastWriteTime.ToString("dd/MM/yyyy"), LastAccessTime = fi.LastAccessTime, AccessStr = fi.LastAccessTime.ToString("dd/MM/yyyy"), TypeStr = BuildTypeLabel(fi.Extension), IsChecked = false });
                    }
                    groups.Add(grp);
                    gid++;
                }

                // Hachage complet en streaming multi-thread sur les fichiers > 4 Ko
                var fullMap = new ConcurrentDictionary<string, ConcurrentBag<FastDupFile>>(StringComparer.Ordinal);
                var seenConfirmed = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);

                // Trier par taille croissante pour confirmer rapidement les groupes moyens avant les très gros fichiers
                stage3Files.Sort((a, b) => a.Item2.Size.CompareTo(b.Item2.Size));

                Parallel.ForEach(stage3Files, pOpts, (pair, loopState) =>
                {
                    if (job != null && job.WaitIfPausedOrCancelled()) { loopState.Stop(); return; }
                    var cand = pair.Item2;
                    if (job != null) job.SetCurrentPath(cand.Name + " (" + FolderNode.FormatBytes(cand.Size) + ")");
                    string fullHash = ComputeFileSha256Streaming(cand.FullPath, -1, job);
                    if (job != null) job.IncProcessedFullFile();
                    if (string.IsNullOrEmpty(fullHash)) return;
                    string fullKey = cand.Size.ToString() + "|" + fullHash;
                    var bag = fullMap.GetOrAdd(fullKey, _ => new ConcurrentBag<FastDupFile>());
                    bag.Add(cand);
                    if (bag.Count == 2 && seenConfirmed.TryAdd(fullKey, 0))
                    {
                        if (job != null) job.IncConfirmedGroup();
                    }
                });

                foreach (var fullKv in fullMap)
                {
                    if (fullKv.Value.Count < 2) continue;
                    var ordered = fullKv.Value.OrderBy(x => x.FullPath, StringComparer.OrdinalIgnoreCase).ToList();
                    var first = ordered[0];
                    int pipeIdx = fullKv.Key.IndexOf('|');
                    string rawHash = pipeIdx >= 0 ? fullKv.Key.Substring(pipeIdx + 1) : fullKv.Key;
                    string shortHash = rawHash.Length >= 8 ? rawHash.Substring(0, 8) : rawHash;
                    var grp = new DuplicateGroup
                    {
                        GroupId = gid,
                        Name = first.Name + " [SHA256:" + shortHash + "]",
                        TypeStr = BuildTypeLabel(first.Extension),
                        FileSize = first.Size,
                        LastWriteTime = first.LastWriteTime,
                        IsExpanded = true
                    };
                    foreach (var fi in ordered)
                    {
                        grp.Entries.Add(new DuplicateEntry
                        {
                            GroupId = gid,
                            Name = fi.Name,
                            ContainingPath = fi.ContainingPath,
                            FullPath = fi.FullPath,
                            Size = fi.Size,
                            SizeStr = FolderNode.FormatBytes(fi.Size).Replace('.', ','),
                            LastWriteTime = fi.LastWriteTime,
                            ModifStr = fi.LastWriteTime.ToString("dd/MM/yyyy"),
                            LastAccessTime = fi.LastAccessTime,
                            AccessStr = fi.LastAccessTime.ToString("dd/MM/yyyy"),
                            TypeStr = BuildTypeLabel(fi.Extension),
                            IsChecked = false
                        });
                    }
                    groups.Add(grp);
                    gid++;
                }
                return groups.OrderByDescending(g => g.TotalSize).ToList();
            }

            foreach (var kv in map)
            {
                if (kv.Value.Count < 2) continue;

                var ordered = kv.Value.OrderBy(x => x.FullPath, StringComparer.OrdinalIgnoreCase).ToList();
                var first = ordered[0];
                string typeLbl = BuildTypeLabel(first.Extension);

                var grp = new DuplicateGroup
                {
                    GroupId = gid,
                    Name = first.Name,
                    TypeStr = typeLbl,
                    FileSize = first.Size,
                    LastWriteTime = first.LastWriteTime,
                    IsExpanded = true
                };

                foreach (var fi in ordered)
                {
                    grp.Entries.Add(new DuplicateEntry
                    {
                        GroupId = gid,
                        Name = fi.Name,
                        ContainingPath = fi.ContainingPath,
                        FullPath = fi.FullPath,
                        Size = fi.Size,
                        SizeStr = FolderNode.FormatBytes(fi.Size).Replace('.', ','),
                        LastWriteTime = fi.LastWriteTime,
                        ModifStr = fi.LastWriteTime.ToString("dd/MM/yyyy"),
                        LastAccessTime = fi.LastAccessTime,
                        AccessStr = fi.LastAccessTime.ToString("dd/MM/yyyy"),
                        TypeStr = typeLbl,
                        IsChecked = false
                    });
                }

                groups.Add(grp);
                gid++;
            }

            return groups.OrderByDescending(g => g.TotalSize).ToList();
        }

        private static void ScanDupDirectoryWin32(
            string dirPath,
            ConcurrentQueue<string> queue,
            ref int pendingWork,
            ConcurrentDictionary<string, byte> seenFullPaths,
            ConcurrentDictionary<string, ConcurrentBag<FastDupFile>> map,
            ConcurrentDictionary<long, ConcurrentBag<FastDupFile>> sizeMap,
            bool ignoreDate,
            DuplicateSearchJob job)
        {
            string basePath = dirPath;
            if (!basePath.EndsWith("\\", StringComparison.Ordinal)) basePath += "\\";
            string searchPattern = NativeWin32.ToLongPath(basePath) + "*";

            NativeWin32.WIN32_FIND_DATA findData;
            IntPtr handle = NativeWin32.FindFirstFileExW(
                searchPattern,
                NativeWin32.FINDEX_INFO_LEVELS.FindExInfoBasic,
                out findData,
                NativeWin32.FINDEX_SEARCH_OPS.FindExSearchNameMatch,
                IntPtr.Zero,
                NativeWin32.FIND_FIRST_EX_LARGE_FETCH);

            if (handle == NativeWin32.INVALID_HANDLE_VALUE) return;

            try
            {
                do
                {
                    if (job != null && job.WaitIfPausedOrCancelled()) break;
                    string name = findData.cFileName;
                    if (name == "." || name == "..") continue;
                    if ((findData.dwFileAttributes & NativeWin32.FILE_ATTRIBUTE_REPARSE_POINT) != 0 &&
                        !NativeWin32.IsCloudReparseTag(findData.dwReserved0)) continue;

                    string fullPath = basePath + name;

                    if ((findData.dwFileAttributes & NativeWin32.FILE_ATTRIBUTE_DIRECTORY) != 0)
                    {
                        Interlocked.Increment(ref pendingWork);
                        queue.Enqueue(fullPath);
                    }
                    else
                    {
                        if (!seenFullPaths.TryAdd(fullPath, 0)) continue;
                        if (job != null) job.AddFile();

                        long len = (((long)findData.nFileSizeHigh) << 32) | (uint)findData.nFileSizeLow;
                        DateTime lastWrite = NativeWin32.FileTimeToDateTime(findData.ftLastWriteTime);
                        DateTime lastAccess = NativeWin32.FileTimeToDateTime(findData.ftLastAccessTime);

                        int dotIdx = name.LastIndexOf('.');
                        string ext = (dotIdx >= 0 && dotIdx < name.Length - 1) ? name.Substring(dotIdx) : "";

                        string key = ignoreDate
                            ? (name.ToLowerInvariant() + "|" + len)
                            : (name.ToLowerInvariant() + "|" + len + "|" + lastWrite.ToString("yyyy-MM-dd HH:mm:ss"));
                        var fdf = new FastDupFile
                        {
                            Name = name,
                            ContainingPath = basePath,
                            FullPath = fullPath,
                            Extension = ext,
                            Size = len,
                            LastWriteTime = lastWrite,
                            LastAccessTime = lastAccess
                        };
                        if (sizeMap != null)
                        {
                            if (len > 0)
                            {
                                var sb = sizeMap.GetOrAdd(len, _ => new ConcurrentBag<FastDupFile>());
                                sb.Add(fdf);
                            }
                        }
                        else
                        {
                            var bucket = map.GetOrAdd(key, _ => new ConcurrentBag<FastDupFile>());
                            bucket.Add(fdf);
                        }
                    }
                }
                while (NativeWin32.FindNextFileW(handle, out findData));
            }
            finally
            {
                NativeWin32.FindClose(handle);
            }
        }

        public static List<DuplicateDisplayRow> BuildDisplayPage(List<DuplicateGroup> allGroups, int pageIndex, int pageSize)
        {
            var rows = new List<DuplicateDisplayRow>();
            if (allGroups == null || allGroups.Count == 0) return rows;

            int startIdx = 0;
            int count = allGroups.Count;
            if (pageSize > 0 && allGroups.Count > pageSize)
            {
                startIdx = (pageIndex - 1) * pageSize;
                if (startIdx < 0) startIdx = 0;
                if (startIdx >= allGroups.Count) return rows;
                count = Math.Min(pageSize, allGroups.Count - startIdx);
            }

            for (int i = startIdx; i < startIdx + count; i++)
            {
                var g = allGroups[i];
                if (g.Entries.Count < 2) continue;

                string accessGrp = g.Entries[0].AccessStr;
                for (int k = 1; k < g.Entries.Count; k++)
                {
                    if (g.Entries[k].AccessStr != accessGrp) { accessGrp = "[plusieurs]"; break; }
                }

                var headerRow = new DuplicateDisplayRow
                {
                    IsGroupHeader = true,
                    GroupId = g.GroupId,
                    GroupRef = g,
                    Name = g.Name,
                    ContainingPath = string.Format("{0} Fichiers", g.Entries.Count),
                    FullPath = "",
                    Size = g.TotalSize,
                    SizeStr = FolderNode.FormatBytes(g.TotalSize).Replace('.', ','),
                    ModifStr = g.LastWriteTime.ToString("dd/MM/yyyy"),
                    AccessStr = accessGrp,
                    TypeStr = g.TypeStr
                };
                rows.Add(headerRow);

                if (g.IsExpanded)
                {
                    foreach (var e in g.Entries)
                    {
                        rows.Add(new DuplicateDisplayRow
                        {
                            IsGroupHeader = false,
                            GroupId = g.GroupId,
                            GroupRef = g,
                            EntryRef = e,
                            Name = e.Name,
                            ContainingPath = e.ContainingPath,
                            FullPath = e.FullPath,
                            Size = e.Size,
                            SizeStr = e.SizeStr,
                            ModifStr = e.ModifStr,
                            AccessStr = e.AccessStr,
                            TypeStr = e.TypeStr
                        });
                    }
                }
            }

            return rows;
        }

        public static List<DuplicateEntry> GetCheckedEntries(List<DuplicateGroup> allGroups)
        {
            var list = new List<DuplicateEntry>();
            if (allGroups == null) return list;
            foreach (var g in allGroups)
            {
                foreach (var e in g.Entries)
                {
                    if (e.IsChecked) list.Add(e);
                }
            }
            return list;
        }

        public static void SelectDuplicatesKeepFirst(List<DuplicateGroup> allGroups)
        {
            if (allGroups == null) return;
            foreach (var g in allGroups)
            {
                for (int i = 0; i < g.Entries.Count; i++)
                {
                    g.Entries[i].IsChecked = (i > 0);
                }
            }
        }

        public static void UncheckAll(List<DuplicateGroup> allGroups)
        {
            if (allGroups == null) return;
            foreach (var g in allGroups)
            {
                foreach (var e in g.Entries) e.IsChecked = false;
            }
        }

        public static List<DuplicateGroup> FindFullyCheckedGroups(List<DuplicateGroup> groups)
        {
            var res = new List<DuplicateGroup>();
            if (groups == null) return res;
            foreach (var g in groups)
            {
                if (g == null || g.Entries == null || g.Entries.Count == 0) continue;
                bool allChecked = true;
                for (int i = 0; i < g.Entries.Count; i++)
                {
                    if (!g.Entries[i].IsChecked) { allChecked = false; break; }
                }
                if (allChecked) res.Add(g);
            }
            return res;
        }

        public static int UncheckOneCopyPerGroup(List<DuplicateGroup> groups)
        {
            int saved = 0;
            if (groups == null) return 0;
            foreach (var g in groups)
            {
                if (g == null || g.Entries == null || g.Entries.Count == 0) continue;
                // Conserve l'exemplaire le plus ancien (ou le premier en cas d'égalité)
                int keepIdx = 0;
                DateTime oldest = g.Entries[0].LastWriteTime;
                for (int i = 1; i < g.Entries.Count; i++)
                {
                    if (g.Entries[i].LastWriteTime < oldest)
                    {
                        oldest = g.Entries[i].LastWriteTime;
                        keepIdx = i;
                    }
                }
                if (g.Entries[keepIdx].IsChecked)
                {
                    g.Entries[keepIdx].IsChecked = false;
                    saved++;
                }
            }
            return saved;
        }
    }

    // =========================================================================
    // MOTEUR ANOMALIES (LAZY GETTERS + COMPTEURS C# + SÉLECTION INotifyPropertyChanged)
    // =========================================================================
}
