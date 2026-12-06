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
    public class OwnerQuotaRow
    {
        public string Owner { get; set; }
        public string LastEditorName { get; set; }
        public string LastEditorDisplay { get; set; }
        public DateTime LatestFileDate { get; set; }
        public int FilesCount { get; set; }
        public long RawSize { get; set; }
        public long AllocatedSize { get; set; }
        public double Percent { get; set; }
        public int ColdFilesCount { get; set; }
        public long ColdSize { get; set; }
        public double ColdPercent { get; set; }
        public DateTime OldestFileDate { get; set; }

        public string SizeStr { get { return FolderNode.FormatBytes(RawSize); } }
        public string AllocStr { get { return FolderNode.FormatBytes(AllocatedSize); } }
        public string PctStr { get { return string.Format("{0:0.0}%", Percent); } }
        public string ColdSizeStr { get { return FolderNode.FormatBytes(ColdSize); } }
        public string ColdPctStr { get { return string.Format("{0:0.0}%", ColdPercent); } }
        public string OldestStr { get { return OldestFileDate == DateTime.MaxValue ? "—" : OldestFileDate.ToString("yyyy-MM-dd"); } }
        public string LatestStr { get { return LatestFileDate == DateTime.MinValue ? "—" : LatestFileDate.ToString("yyyy-MM-dd"); } }
    }

    public sealed class OwnersIndexedFile
    {
        public FileItem File;
        public FolderNode Folder;
        public string Creator;
        public string LastEditor;
    }

    public sealed class OwnersAnalysisResult
    {
        public List<OwnerQuotaRow> Rows { get; set; }
        public Dictionary<string, List<OwnersIndexedFile>> FilesByOwner { get; set; }
        public int TotalFilesScanned { get; set; }
        public long TotalFolderBytes { get; set; }
        public int UnattributedFilesCount { get; set; }
        public int OfficeFilesInspected { get; set; }
        public bool WasCancelled { get; set; }
        public string CacheKey { get; set; }
        public string TargetPath { get; set; }
        public long ElapsedMs { get; set; }
    }

    public sealed class OwnersAnalysisJob
    {
        private volatile int _processedFiles;
        private volatile int _totalFiles;
        private int _officeProcessed;
        private volatile int _officeTotal;
        private volatile int _percent;
        private volatile string _phaseText = "";

        public CancellationTokenSource Cts { get; private set; }
        public Task<OwnersAnalysisResult> TaskHandle { get; internal set; }
        public string CacheKey { get; internal set; }
        public string TargetPath { get; internal set; }

        public OwnersAnalysisJob(string cacheKey, string targetPath)
        {
            Cts = new CancellationTokenSource();
            CacheKey = cacheKey ?? "";
            TargetPath = targetPath ?? "";
        }

        public int ProcessedFiles { get { return _processedFiles; } internal set { _processedFiles = value; } }
        public int TotalFiles { get { return _totalFiles; } internal set { _totalFiles = value; } }
        public int OfficeProcessed { get { return Volatile.Read(ref _officeProcessed); } internal set { Volatile.Write(ref _officeProcessed, value); } }
        public int OfficeTotal { get { return _officeTotal; } internal set { _officeTotal = value; } }
        public int Percent { get { return _percent; } internal set { _percent = value; } }
        public string PhaseText { get { return _phaseText; } internal set { _phaseText = value ?? ""; } }
        public bool IsCancelled { get { return Cts != null && Cts.IsCancellationRequested; } }

        internal void IncrementOfficeProcessed() { Interlocked.Increment(ref _officeProcessed); }

        public void Cancel()
        {
            try { if (Cts != null && !Cts.IsCancellationRequested) Cts.Cancel(); } catch { }
        }
    }

    public static class OwnersEngine
    {
        public const string UnattributedOwnerLabel = "(Non identifié / Système)";

        private class OwnerAcc
        {
            public string Owner;
            public int Files;
            public long Raw;
            public long Alloc;
            public int ColdFiles;
            public long ColdRaw;
            public DateTime Oldest = DateTime.MaxValue;
            public DateTime Latest = DateTime.MinValue;
            public DateTime LatestEditorDate = DateTime.MinValue;
            public string LatestEditor = "";
            public Dictionary<string, int> EditorCounts;

            public void RecordLastEditor(string lastEditor, DateTime writeDate)
            {
                if (string.IsNullOrEmpty(lastEditor) || string.Equals(lastEditor, UnattributedOwnerLabel, StringComparison.OrdinalIgnoreCase))
                    return;
                if (EditorCounts == null)
                    EditorCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                int c;
                EditorCounts.TryGetValue(lastEditor, out c);
                EditorCounts[lastEditor] = c + 1;
                if (string.IsNullOrEmpty(LatestEditor) || writeDate >= LatestEditorDate)
                {
                    LatestEditorDate = writeDate;
                    LatestEditor = lastEditor;
                }
            }

            public string FormatLastEditorDisplay()
            {
                if (string.IsNullOrEmpty(LatestEditor)) return "—";
                int distinct = EditorCounts != null ? EditorCounts.Count : 1;
                if (distinct > 1) return LatestEditor + " (+" + (distinct - 1) + ")";
                return LatestEditor;
            }
        }

        private struct FileFolderPair
        {
            public FileItem File;
            public FolderNode Folder;
        }

        private static readonly HashSet<string> OfficeOpenXmlExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".docx", ".xlsx", ".pptx", ".docm", ".xlsm", ".pptm" };

        private static readonly HashSet<string> BlockedPersonNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "system","système","systeme","administrators","administrateurs","administrator","administrateur",
            "trustedinstaller","local service","service local","network service","service réseau","service reseau",
            "creator owner","créateur propriétaire","everyone","tout le monde","authenticated users","utilisateurs authentifiés",
            "users","utilisateurs","guests","invités","sharepoint","sharepoint app","system account","compte système",
            "compte systeme","(inconnu)","inconnu","unknown","n/a","none","aucun","anonymous logon","anonyme","nobody","root"
        };

        private static bool IsCloudPlaceholderFile(string filePath)
        {
            try
            {
                int attrs = (int)File.GetAttributes(filePath);
                // FILE_ATTRIBUTE_OFFLINE (0x1000) | FILE_ATTRIBUTE_RECALL_ON_OPEN (0x40000) | FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS (0x400000)
                return (attrs & (0x1000 | 0x40000 | 0x400000)) != 0;
            }
            catch { return false; }
        }

        public static bool IsRealPersonName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim();
            if (s.Length < 2) return false;
            if (string.Equals(s, UnattributedOwnerLabel, StringComparison.OrdinalIgnoreCase)) return false;
            if (s.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase)) return false;
            if (s[s.Length - 1] == '$') return false; // Compte machine AD (ex: PC01$)
            if (s.StartsWith("nt authority\\", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("autorite nt\\", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("autorité nt\\", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("nt service\\", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("builtin\\", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("window manager\\", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("iis apppool\\", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("font driver host\\", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("apppackage\\", StringComparison.OrdinalIgnoreCase))
                return false;

            int bs = s.LastIndexOf('\\');
            string leaf = (bs >= 0 && bs < s.Length - 1) ? s.Substring(bs + 1).Trim() : s;
            if (leaf.Length < 2) return false;
            return !BlockedPersonNames.Contains(leaf);
        }

        public static string NormalizePersonDisplayName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string s = raw.Trim();
            int bs = s.LastIndexOf('\\');
            if (bs >= 0 && bs < s.Length - 1) return s.Substring(bs + 1).Trim();
            return s;
        }

        private static string ResolveNormalizedCached(string raw, Dictionary<string, string> cache)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string cached;
            if (cache.TryGetValue(raw, out cached)) return cached;
            string val = IsRealPersonName(raw) ? NormalizePersonDisplayName(raw) : "";
            cache[raw] = val;
            return val;
        }

        private static string TryReadFolderNtfsOwnerSafe(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath) || folderPath.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                return null;
            try
            {
                if (!Directory.Exists(folderPath)) return null;
                var sid = new DirectoryInfo(folderPath).GetAccessControl().GetOwner(typeof(NTAccount));
                return sid != null ? StringPool.InternOwner(sid.Value) : null;
            }
            catch { return null; }
        }

        private static void TryReadOfficePersons(string filePath, out string creator, out string lastModBy)
        {
            creator = null; lastModBy = null;
            if (string.IsNullOrWhiteSpace(filePath) || filePath.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                if (IsCloudPlaceholderFile(filePath)) return;
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (fs.Length <= 0 || fs.Length > 80L * 1024L * 1024L) return;
                    using (var zip = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Read, true))
                    {
                        var entry = zip.GetEntry("docProps/core.xml");
                        if (entry == null || entry.Length > 256 * 1024) return;
                        var xset = new System.Xml.XmlReaderSettings
                        {
                            DtdProcessing = System.Xml.DtdProcessing.Prohibit,
                            XmlResolver = null,
                            IgnoreComments = true,
                            IgnoreWhitespace = true
                        };
                        using (var es = entry.Open())
                        using (var xr = System.Xml.XmlReader.Create(es, xset))
                        {
                            while (xr.Read())
                            {
                                if (xr.NodeType == System.Xml.XmlNodeType.Element)
                                {
                                    if (string.Equals(xr.LocalName, "creator", StringComparison.OrdinalIgnoreCase))
                                    {
                                        string val = xr.ReadElementContentAsString();
                                        if (!string.IsNullOrWhiteSpace(val)) creator = val.Trim();
                                    }
                                    else if (string.Equals(xr.LocalName, "lastModifiedBy", StringComparison.OrdinalIgnoreCase))
                                    {
                                        string val = xr.ReadElementContentAsString();
                                        if (!string.IsNullOrWhiteSpace(val)) lastModBy = val.Trim();
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }
        }

        private static bool NeedsOfficeMetadataRead(FileItem f)
        {
            if (f == null || f.OfficeMetaChecked) return false;
            if (string.IsNullOrEmpty(f.Extension) || !OfficeOpenXmlExts.Contains(f.Extension)) return false;
            if (string.IsNullOrEmpty(f.FullPath) || f.FullPath.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return false;
            // On lit systématiquement Créateur ET Dernier enregistrement pour alimenter les 2 colonnes
            return string.IsNullOrWhiteSpace(f.CreatedBy) || string.IsNullOrWhiteSpace(f.LastModifiedBy);
        }

        private static void ResolveFilePersonsFast(FileItem f, FolderNode parent, Dictionary<string, string> normCache, out string creator, out string lastEditor)
        {
            // Priorité au Créateur explicite, puis au propriétaire réel du fichier, puis au propriétaire réel du dossier parent
            string candCreator = ResolveNormalizedCached(f.CreatedBy, normCache);
            if (string.IsNullOrEmpty(candCreator))
                candCreator = ResolveNormalizedCached(f.Owner, normCache);
            if (string.IsNullOrEmpty(candCreator) && parent != null)
                candCreator = ResolveNormalizedCached(parent.Owner, normCache);

            string candEditor = ResolveNormalizedCached(f.LastModifiedBy, normCache);
            if (string.IsNullOrEmpty(candEditor))
                candEditor = candCreator;

            creator = candCreator;
            lastEditor = candEditor;
        }

        private static void EnsureFilePersons(FileItem f, FolderNode parent, ref int officeReadsRemaining, Dictionary<string, string> normCache, out string creator, out string lastEditor)
        {
            if (officeReadsRemaining > 0 && NeedsOfficeMetadataRead(f))
            {
                officeReadsRemaining--;
                f.OfficeMetaChecked = true;
                string oc, oe;
                TryReadOfficePersons(f.FullPath, out oc, out oe);
                if (!string.IsNullOrWhiteSpace(oc) && string.IsNullOrWhiteSpace(f.CreatedBy)) f.CreatedBy = oc;
                if (!string.IsNullOrWhiteSpace(oe) && string.IsNullOrWhiteSpace(f.LastModifiedBy)) f.LastModifiedBy = oe;
            }
            ResolveFilePersonsFast(f, parent, normCache, out creator, out lastEditor);
        }

        private static DateTime ComputeColdCutoff(int coldYears, out bool allFilesMode)
        {
            if (coldYears < 0) coldYears = 2;
            allFilesMode = (coldYears == 0);
            return allFilesMode ? DateTime.MaxValue : DateTime.Now.AddDays(-coldYears * 365.25);
        }

        public static OwnersAnalysisJob StartAnalysisAsync(FolderNode rootNode, int coldYears, string personMode, bool useAccessDate, string cacheKey)
        {
            string targetPath = rootNode != null ? (rootNode.FullPath ?? "") : "";
            var job = new OwnersAnalysisJob(cacheKey, targetPath);
            job.TaskHandle = Task.Run(() => RunAnalysisBackground(rootNode, coldYears, personMode, useAccessDate, job));
            return job;
        }

        private static OwnersAnalysisResult RunAnalysisBackground(FolderNode rootNode, int coldYears, string personMode, bool useAccessDate, OwnersAnalysisJob job)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var ct = job.Cts.Token;
            var res = new OwnersAnalysisResult
            {
                Rows = new List<OwnerQuotaRow>(),
                FilesByOwner = new Dictionary<string, List<OwnersIndexedFile>>(StringComparer.OrdinalIgnoreCase),
                CacheKey = job.CacheKey,
                TargetPath = job.TargetPath
            };
            if (rootNode == null) { job.Percent = 100; return res; }
            if (coldYears < 0) coldYears = 2;
            bool allFilesMode;
            DateTime cutoff = ComputeColdCutoff(coldYears, out allFilesMode);

            string mode = string.IsNullOrWhiteSpace(personMode) ? "Creator" : personMode;
            bool isLastEdMode = string.Equals(mode, "LastEditor", StringComparison.OrdinalIgnoreCase);
            bool isBothMode = string.Equals(mode, "Both", StringComparison.OrdinalIgnoreCase);

            int estTotal = Math.Max(1, rootNode.IsVirtualFilesNode && rootNode.Parent != null ? rootNode.Parent.DirectFiles.Count : rootNode.TotalFilesCount);
            job.TotalFiles = estTotal;
            job.PhaseText = "Inventaire rapide des fichiers en mémoire...";
            job.Percent = 2;

            // PHASE 1 (0 -> 20%) : Aplatissement rapide de l'arbre + détection des fichiers Office et dossiers sans propriétaire réel
            var allPairs = new List<FileFolderPair>(Math.Min(estTotal, 500000));
            var officeCandidates = new List<FileItem>();
            var folderOwnerCandidates = new List<FolderNode>();
            const int MaxOfficeReads = 10000;
            bool isUncTarget = !string.IsNullOrEmpty(rootNode.FullPath) && rootNode.FullPath.StartsWith(@"\\", StringComparison.Ordinal);
            bool isHttpTarget = !string.IsNullOrEmpty(rootNode.FullPath) && rootNode.FullPath.StartsWith("http", StringComparison.OrdinalIgnoreCase);
            int maxFolderAclProbes = isHttpTarget ? 0 : (isUncTarget ? 250 : 2000);
            int collected = 0;

            if (rootNode.IsVirtualFilesNode && rootNode.Parent != null)
            {
                var parent = rootNode.Parent;
                if (maxFolderAclProbes > 0 && !IsRealPersonName(parent.Owner))
                    folderOwnerCandidates.Add(parent);
                var files = parent.DirectFiles;
                for (int i = 0; i < files.Count; i++)
                {
                    var f = files[i];
                    allPairs.Add(new FileFolderPair { File = f, Folder = parent });
                    if (officeCandidates.Count < MaxOfficeReads && NeedsOfficeMetadataRead(f))
                        officeCandidates.Add(f);
                    collected++;
                }
            }
            else
            {
                var stack = new Stack<FolderNode>();
                stack.Push(rootNode);

                while (stack.Count > 0)
                {
                    if (ct.IsCancellationRequested) { res.WasCancelled = true; return res; }
                    var n = stack.Pop();
                    if (n == null || n.IsVirtualFilesNode) continue;

                    var files = n.DirectFiles;
                    if (files.Count > 0 && folderOwnerCandidates.Count < maxFolderAclProbes && !IsRealPersonName(n.Owner))
                    {
                        folderOwnerCandidates.Add(n);
                    }
                    for (int i = 0; i < files.Count; i++)
                    {
                        var f = files[i];
                        allPairs.Add(new FileFolderPair { File = f, Folder = n });
                        if (officeCandidates.Count < MaxOfficeReads && NeedsOfficeMetadataRead(f))
                        {
                            officeCandidates.Add(f);
                        }
                        collected++;
                        if ((collected & 4095) == 0)
                        {
                            if (ct.IsCancellationRequested) { res.WasCancelled = true; return res; }
                            job.ProcessedFiles = collected;
                            job.Percent = Math.Min(20, 2 + (int)((collected * 18L) / Math.Max(estTotal, collected)));
                        }
                    }
                    var subs = n.SubFolders;
                    for (int s = 0; s < subs.Count; s++)
                    {
                        if (subs[s] != null && !subs[s].IsVirtualFilesNode) stack.Push(subs[s]);
                    }
                }
            }

            int totalCount = allPairs.Count;
            job.TotalFiles = totalCount;
            job.ProcessedFiles = 0;
            job.Percent = 20;

            // PHASE 1b : Résolution parallèle rapide des propriétaires NTFS de dossiers si hérités d'un compte système racine (ex: D:\ -> BUILTIN\Administrators)
            if (folderOwnerCandidates.Count > 0)
            {
                var aclOpts = new ParallelOptions
                {
                    MaxDegreeOfParallelism = Math.Min(8, Math.Max(2, Environment.ProcessorCount)),
                    CancellationToken = ct
                };
                try
                {
                    Parallel.ForEach(folderOwnerCandidates, aclOpts, delegate(FolderNode fn)
                    {
                        if (ct.IsCancellationRequested) return;
                        string realOwner = TryReadFolderNtfsOwnerSafe(fn.FullPath);
                        if (!string.IsNullOrWhiteSpace(realOwner) && IsRealPersonName(realOwner))
                        {
                            fn.Owner = realOwner;
                        }
                    });
                }
                catch (OperationCanceledException)
                {
                    res.WasCancelled = true;
                    return res;
                }
            }

            // PHASE 2 (20 -> 70%) : Lecture PARALLÈLE (jusqu'à 8 threads) des métadonnées Office non encore mises en cache
            if (officeCandidates.Count > 0)
            {
                job.OfficeTotal = officeCandidates.Count;
                job.PhaseText = "Lecture parallèle des auteurs Office (" + officeCandidates.Count.ToString("N0") + " documents)...";
                int doneOffice = 0;
                var popts = new ParallelOptions
                {
                    MaxDegreeOfParallelism = Math.Min(8, Math.Max(2, Environment.ProcessorCount)),
                    CancellationToken = ct
                };
                try
                {
                    Parallel.ForEach(officeCandidates, popts, delegate(FileItem f)
                    {
                        if (ct.IsCancellationRequested) return;
                        f.OfficeMetaChecked = true;
                        string oc, oe;
                        TryReadOfficePersons(f.FullPath, out oc, out oe);
                        if (!string.IsNullOrWhiteSpace(oc) && string.IsNullOrWhiteSpace(f.CreatedBy)) f.CreatedBy = oc;
                        if (!string.IsNullOrWhiteSpace(oe) && string.IsNullOrWhiteSpace(f.LastModifiedBy)) f.LastModifiedBy = oe;
                        int curDone = Interlocked.Increment(ref doneOffice);
                        job.OfficeProcessed = curDone;
                        if ((curDone & 15) == 0 || curDone == officeCandidates.Count)
                        {
                            job.Percent = 20 + (int)((curDone * 50L) / officeCandidates.Count);
                        }
                    });
                }
                catch (OperationCanceledException)
                {
                    res.WasCancelled = true;
                    return res;
                }
                res.OfficeFilesInspected = doneOffice;
            }
            if (ct.IsCancellationRequested) { res.WasCancelled = true; return res; }

            // PHASE 3 (70 -> 100%) : Agrégation cohérente (100 % des fichiers comptabilisés, zéro fichier perdu silencieusement)
            job.PhaseText = "Agrégation des quotas & indexation instantanée (" + totalCount.ToString("N0") + " fichiers)...";
            int basePct = officeCandidates.Count > 0 ? 70 : 25;
            int spanPct = 98 - basePct;
            job.Percent = basePct;

            var map = new Dictionary<string, OwnerAcc>(StringComparer.OrdinalIgnoreCase);
            var idxMap = res.FilesByOwner;
            var normCache = new Dictionary<string, string>(StringComparer.Ordinal);
            long totalFolderBytes = 0;
            int unattributedCount = 0;

            Action<string, FileItem, FolderNode, DateTime, string, string> addPerson = delegate(string personName, FileItem file, FolderNode folder, DateTime refDate, string cr, string le)
            {
                if (string.IsNullOrEmpty(personName)) personName = UnattributedOwnerLabel;
                OwnerAcc acc;
                if (!map.TryGetValue(personName, out acc))
                {
                    acc = new OwnerAcc { Owner = personName };
                    map[personName] = acc;
                }
                acc.Files++;
                acc.Raw += file.RawSize;
                acc.Alloc += file.AllocatedSize;
                if (refDate < acc.Oldest && refDate > DateTime.MinValue) acc.Oldest = refDate;
                if (refDate > acc.Latest) acc.Latest = refDate;
                acc.RecordLastEditor(le, file.LastWriteTime);
                if (allFilesMode || refDate <= cutoff)
                {
                    acc.ColdFiles++;
                    acc.ColdRaw += file.RawSize;
                }
                List<OwnersIndexedFile> flist;
                if (!idxMap.TryGetValue(personName, out flist))
                {
                    flist = new List<OwnersIndexedFile>(64);
                    idxMap[personName] = flist;
                }
                flist.Add(new OwnersIndexedFile { File = file, Folder = folder, Creator = cr, LastEditor = le });
            };

            for (int i = 0; i < totalCount; i++)
            {
                var pair = allPairs[i];
                var f = pair.File;
                totalFolderBytes += f.RawSize;

                string creator, lastEd;
                ResolveFilePersonsFast(f, pair.Folder, normCache, out creator, out lastEd);
                DateTime refDate = useAccessDate ? (f.LastAccessTime > DateTime.MinValue ? f.LastAccessTime : f.LastWriteTime) : f.LastWriteTime;

                if (isLastEdMode)
                {
                    if (string.IsNullOrEmpty(lastEd))
                    {
                        unattributedCount++;
                        addPerson(UnattributedOwnerLabel, f, pair.Folder, refDate, creator, lastEd);
                    }
                    else
                    {
                        addPerson(lastEd, f, pair.Folder, refDate, creator, lastEd);
                    }
                }
                else if (isBothMode)
                {
                    if (string.IsNullOrEmpty(creator) && string.IsNullOrEmpty(lastEd))
                    {
                        unattributedCount++;
                        addPerson(UnattributedOwnerLabel, f, pair.Folder, refDate, creator, lastEd);
                    }
                    else
                    {
                        if (!string.IsNullOrEmpty(creator)) addPerson(creator, f, pair.Folder, refDate, creator, lastEd);
                        if (!string.IsNullOrEmpty(lastEd) && !string.Equals(lastEd, creator, StringComparison.OrdinalIgnoreCase))
                            addPerson(lastEd, f, pair.Folder, refDate, creator, lastEd);
                    }
                }
                else
                {
                    if (string.IsNullOrEmpty(creator))
                    {
                        unattributedCount++;
                        addPerson(UnattributedOwnerLabel, f, pair.Folder, refDate, creator, lastEd);
                    }
                    else
                    {
                        addPerson(creator, f, pair.Folder, refDate, creator, lastEd);
                    }
                }

                if ((i & 4095) == 0)
                {
                    if (ct.IsCancellationRequested) { res.WasCancelled = true; return res; }
                    job.ProcessedFiles = i + 1;
                    job.Percent = Math.Min(98, basePct + (int)(((long)(i + 1) * spanPct) / Math.Max(1, totalCount)));
                }
            }

            foreach (var acc in map.Values)
            {
                res.Rows.Add(new OwnerQuotaRow
                {
                    Owner = acc.Owner,
                    LastEditorName = acc.LatestEditor ?? "",
                    LastEditorDisplay = acc.FormatLastEditorDisplay(),
                    LatestFileDate = acc.Latest,
                    FilesCount = acc.Files,
                    RawSize = acc.Raw,
                    AllocatedSize = acc.Alloc,
                    Percent = totalFolderBytes > 0 ? Math.Round((double)acc.Raw / (double)totalFolderBytes * 100.0, 2) : 0.0,
                    ColdFilesCount = acc.ColdFiles,
                    ColdSize = acc.ColdRaw,
                    ColdPercent = acc.Raw > 0 ? Math.Round((double)acc.ColdRaw / (double)acc.Raw * 100.0, 2) : (acc.Files > 0 ? Math.Round((double)acc.ColdFiles / (double)acc.Files * 100.0, 2) : 0.0),
                    OldestFileDate = acc.Oldest
                });
            }

            res.Rows.Sort((a, b) =>
            {
                int cmp = b.RawSize.CompareTo(a.RawSize);
                return cmp != 0 ? cmp : b.FilesCount.CompareTo(a.FilesCount);
            });
            res.TotalFilesScanned = totalCount;
            res.TotalFolderBytes = totalFolderBytes;
            res.UnattributedFilesCount = unattributedCount;
            sw.Stop();
            res.ElapsedMs = sw.ElapsedMilliseconds;
            job.ProcessedFiles = totalCount;
            job.Percent = 100;
            job.PhaseText = "Analyse terminée.";
            return res;
        }

        public static List<OwnerFileItem> GetFilesFromIndex(OwnersAnalysisResult analysis, string ownerName, bool onlyCold, int coldYears, bool useAccessDate)
        {
            var filesOut = new List<OwnerFileItem>();
            if (analysis == null || analysis.FilesByOwner == null || string.IsNullOrWhiteSpace(ownerName)) return filesOut;
            List<OwnersIndexedFile> list;
            if (!analysis.FilesByOwner.TryGetValue(ownerName, out list) || list == null || list.Count == 0) return filesOut;
            bool allFilesMode;
            DateTime cutoff = ComputeColdCutoff(coldYears, out allFilesMode);
            filesOut.Capacity = list.Count;

            for (int i = 0; i < list.Count; i++)
            {
                var entry = list[i];
                var f = entry.File;
                if (onlyCold && !allFilesMode)
                {
                    DateTime refDate = useAccessDate ? (f.LastAccessTime > DateTime.MinValue ? f.LastAccessTime : f.LastWriteTime) : f.LastWriteTime;
                    if (refDate > cutoff) continue;
                }
                filesOut.Add(new OwnerFileItem
                {
                    Name = f.Name,
                    FullPath = f.FullPath,
                    RawSize = f.RawSize,
                    AllocatedSize = f.AllocatedSize,
                    LastWriteTime = f.LastWriteTime,
                    LastAccessTime = f.LastAccessTime,
                    Owner = ownerName,
                    CreatedBy = string.IsNullOrEmpty(entry.Creator) ? "—" : entry.Creator,
                    LastModifiedBy = string.IsNullOrEmpty(entry.LastEditor) ? "—" : entry.LastEditor,
                    ContainingFolder = entry.Folder
                });
            }
            filesOut.Sort((a, b) => b.RawSize.CompareTo(a.RawSize));
            return filesOut;
        }

        public static List<OwnerQuotaRow> BuildOwnerQuotas(FolderNode rootNode, int coldYears)
        {
            return BuildOwnerQuotas(rootNode, coldYears, "Creator", false);
        }

        public static List<OwnerQuotaRow> BuildOwnerQuotas(FolderNode rootNode, int coldYears, bool byLastEditor, bool useAccessDate)
        {
            return BuildOwnerQuotas(rootNode, coldYears, byLastEditor ? "LastEditor" : "Creator", useAccessDate);
        }

        public static List<OwnerQuotaRow> BuildOwnerQuotas(FolderNode rootNode, int coldYears, string personMode, bool useAccessDate)
        {
            var job = new OwnersAnalysisJob("", rootNode != null ? rootNode.FullPath : "");
            var res = RunAnalysisBackground(rootNode, coldYears, personMode, useAccessDate, job);
            return res != null && res.Rows != null ? res.Rows : new List<OwnerQuotaRow>();
        }

        public static List<OwnerFileItem> GetFilesForOwner(FolderNode rootNode, string ownerName, bool onlyCold, int coldYears)
        {
            return GetFilesForOwner(rootNode, ownerName, onlyCold, coldYears, "Creator", false);
        }

        public static List<OwnerFileItem> GetFilesForOwner(FolderNode rootNode, string ownerName, bool onlyCold, int coldYears, bool byLastEditor, bool useAccessDate)
        {
            return GetFilesForOwner(rootNode, ownerName, onlyCold, coldYears, byLastEditor ? "LastEditor" : "Creator", useAccessDate);
        }

        public static List<OwnerFileItem> GetFilesForOwner(FolderNode rootNode, string ownerName, bool onlyCold, int coldYears, string personMode, bool useAccessDate)
        {
            var filesOut = new List<OwnerFileItem>();
            if (rootNode == null || string.IsNullOrWhiteSpace(ownerName)) return filesOut;
            bool allFilesMode;
            DateTime cutoff = ComputeColdCutoff(coldYears, out allFilesMode);
            string mode = string.IsNullOrWhiteSpace(personMode) ? "Creator" : personMode;
            bool wantUnattributed = string.Equals(ownerName, UnattributedOwnerLabel, StringComparison.OrdinalIgnoreCase);

            var stack = new Stack<FolderNode>();
            if (rootNode.IsVirtualFilesNode && rootNode.Parent != null)
                stack.Push(rootNode.Parent);
            else
                stack.Push(rootNode);

            bool onlyDirect = rootNode.IsVirtualFilesNode;
            var normCache = new Dictionary<string, string>(StringComparer.Ordinal);
            int officeCap = 10000;
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                if (n == null || n.IsVirtualFilesNode) continue;
                var files = n.DirectFiles;
                for (int i = 0; i < files.Count; i++)
                {
                    var f = files[i];
                    string creator, lastEd;
                    EnsureFilePersons(f, n, ref officeCap, normCache, out creator, out lastEd);

                    bool match;
                    if (string.Equals(mode, "LastEditor", StringComparison.OrdinalIgnoreCase))
                        match = wantUnattributed ? string.IsNullOrEmpty(lastEd) : string.Equals(lastEd, ownerName, StringComparison.OrdinalIgnoreCase);
                    else if (string.Equals(mode, "Both", StringComparison.OrdinalIgnoreCase))
                        match = wantUnattributed
                            ? (string.IsNullOrEmpty(creator) && string.IsNullOrEmpty(lastEd))
                            : (string.Equals(creator, ownerName, StringComparison.OrdinalIgnoreCase) || string.Equals(lastEd, ownerName, StringComparison.OrdinalIgnoreCase));
                    else
                        match = wantUnattributed ? string.IsNullOrEmpty(creator) : string.Equals(creator, ownerName, StringComparison.OrdinalIgnoreCase);

                    if (!match) continue;
                    DateTime refDate = useAccessDate ? (f.LastAccessTime > DateTime.MinValue ? f.LastAccessTime : f.LastWriteTime) : f.LastWriteTime;
                    if (onlyCold && !allFilesMode && refDate > cutoff) continue;

                    filesOut.Add(new OwnerFileItem
                    {
                        Name = f.Name,
                        FullPath = f.FullPath,
                        RawSize = f.RawSize,
                        AllocatedSize = f.AllocatedSize,
                        LastWriteTime = f.LastWriteTime,
                        LastAccessTime = f.LastAccessTime,
                        Owner = ownerName,
                        CreatedBy = string.IsNullOrWhiteSpace(creator) ? "—" : creator,
                        LastModifiedBy = string.IsNullOrWhiteSpace(lastEd) ? "—" : lastEd,
                        ContainingFolder = n
                    });
                }
                if (!onlyDirect)
                {
                    for (int s = 0; s < n.SubFolders.Count; s++)
                    {
                        if (n.SubFolders[s] != null && !n.SubFolders[s].IsVirtualFilesNode) stack.Push(n.SubFolders[s]);
                    }
                }
            }
            filesOut.Sort((a, b) => b.RawSize.CompareTo(a.RawSize));
            return filesOut;
        }

        public static List<OwnerFileItem> GetFilePage(List<OwnerFileItem> allFiles, int pageIndex, int pageSize)
        {
            if (allFiles == null || allFiles.Count == 0) return new List<OwnerFileItem>();
            if (pageSize <= 0) return new List<OwnerFileItem>(allFiles);
            int skip = Math.Max(0, (pageIndex - 1) * pageSize);
            if (skip >= allFiles.Count) return new List<OwnerFileItem>();
            int take = Math.Min(pageSize, allFiles.Count - skip);
            return allFiles.GetRange(skip, take);
        }

        public static void SetAllFilesSelected(List<OwnerFileItem> items, bool isSelected)
        {
            if (items == null) return;
            for (int i = 0; i < items.Count; i++) items[i].IsSelected = isSelected;
        }

        public static List<OwnerFileItem> GetSelectedFiles(List<OwnerFileItem> items)
        {
            var res = new List<OwnerFileItem>();
            if (items == null) return res;
            for (int i = 0; i < items.Count; i++) { if (items[i].IsSelected) res.Add(items[i]); }
            return res;
        }
    }

    public class OwnerFileItem : INotifyPropertyChanged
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
        public long RawSize { get; set; }
        public long AllocatedSize { get; set; }
        public DateTime LastWriteTime { get; set; }
        public DateTime LastAccessTime { get; set; }
        public string Owner { get; set; }
        public string CreatedBy { get; set; }
        public string LastModifiedBy { get; set; }
        public FolderNode ContainingFolder { get; set; }

        public string SizeStr { get { return FolderNode.FormatBytes(RawSize); } }
        public string ModifStr { get { return LastWriteTime.ToString("yyyy-MM-dd HH:mm"); } }
        public string AccessStr { get { return LastAccessTime.ToString("yyyy-MM-dd HH:mm"); } }
    }
}
