using System;
using System.Collections.Generic;
using System.Windows.Media;

namespace TreeGaugeCore
{
    public class FolderHealthRow
    {
        public string FolderName { get; set; }
        public string FullPath { get; set; }
        public string RelativePath { get; set; }
        public int TotalFiles { get; set; }
        public long TotalBytes { get; set; }
        public long ColdBytes { get; set; }
        public double ColdPct { get; set; }
        public int DupCount { get; set; }
        public long DupWasteBytes { get; set; }
        public int AnomaliesCount { get; set; }
        public long TempBytes { get; set; }
        public long ReclaimableBytes { get; set; }
        public int HealthScore { get; set; }
        public string Grade { get; set; }
        public string GradeLabel { get; set; }
        public Brush GradeBrush { get; set; }
        public double PriorityScore { get; set; }
        public string TopActionHint { get; set; }
        public FolderNode NodeRef { get; set; }

        public string ScoreStr { get { return HealthScore + " / 100 (" + Grade + ")"; } }
        public string TotalSizeStr { get { return FolderNode.FormatBytes(TotalBytes); } }
        public string ReclaimableStr { get { return FolderNode.FormatBytes(ReclaimableBytes); } }
        public string ColdStr { get { return FolderNode.FormatBytes(ColdBytes) + " (" + string.Format("{0:0}%", ColdPct) + ")"; } }
        public string DupWasteStr { get { return DupCount > 0 ? (FolderNode.FormatBytes(DupWasteBytes) + " (" + DupCount + ")") : "0 o"; } }
    }

    public class FolderHealthReportResult
    {
        public int GlobalHealthScore { get; set; }
        public string GlobalGrade { get; set; }
        public long TotalBytes { get; set; }
        public long TotalReclaimableBytes { get; set; }
        public long TotalColdBytes { get; set; }
        public long TotalDupWasteBytes { get; set; }
        public int TotalAnomalies { get; set; }
        public int CriticalFoldersCount { get; set; }
        public List<FolderHealthRow> Folders { get; set; }

        public FolderHealthReportResult()
        {
            GlobalHealthScore = 100;
            GlobalGrade = "A";
            Folders = new List<FolderHealthRow>();
        }
    }

    // =========================================================================
    // MOTEUR SCORE DE SANTÉ / PROPRETÉ PAR DOSSIER (100% C# 5)
    // Combine ancienneté (froid), doublons et anomalies pour classer les
    // répertoires les plus rentables à nettoyer en priorité.
    // =========================================================================
    public static class FolderHealthEngine
    {
        private static readonly Brush BrushGood;
        private static readonly Brush BrushWatch;
        private static readonly Brush BrushWarn;
        private static readonly Brush BrushCrit;

        static FolderHealthEngine()
        {
            BrushGood = MakeFrozenBrush(16, 185, 129);  // #10B981
            BrushWatch = MakeFrozenBrush(234, 179, 8);  // #EAB308
            BrushWarn = MakeFrozenBrush(249, 115, 22);  // #F97316
            BrushCrit = MakeFrozenBrush(220, 38, 38);   // #DC2626
        }

        private static Brush MakeFrozenBrush(byte r, byte g, byte b)
        {
            var br = new SolidColorBrush(Color.FromRgb(r, g, b));
            if (br.CanFreeze) br.Freeze();
            return br;
        }

        private class DirStats
        {
            public FolderNode Node;
            public int Files;
            public long Bytes;
            public long ColdBytes;
            public int DupCount;
            public long DupWasteBytes;
            public int AnomCount;
            public long TempBytes;
        }

        public static FolderHealthReportResult Analyze(FolderNode rootNode, int coldYearsThreshold, List<DuplicateGroup> existingDupGroups)
        {
            var res = new FolderHealthReportResult();
            if (rootNode == null) return res;

            if (coldYearsThreshold <= 0) coldYearsThreshold = 2;
            DateTime coldCutoff = DateTime.Now.AddYears(-coldYearsThreshold);
            string rootTrim = (rootNode.FullPath ?? "").TrimEnd('\\');

            // 1. Collecte des doublons par chemin complet (soit depuis existingDupGroups, soit détection rapide Nom+Taille)
            var dupWasteByPath = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            if (existingDupGroups != null && existingDupGroups.Count > 0)
            {
                for (int g = 0; g < existingDupGroups.Count; g++)
                {
                    var grp = existingDupGroups[g];
                    if (grp == null || grp.Entries == null || grp.Entries.Count < 2) continue;
                    // On conserve 1 exemplaire (index 0) et les autres représentent le volume récupérable
                    for (int j = 1; j < grp.Entries.Count; j++)
                    {
                        var en = grp.Entries[j];
                        if (en != null && !string.IsNullOrEmpty(en.FullPath))
                            dupWasteByPath[en.FullPath] = en.Size;
                    }
                }
            }
            else
            {
                var seenKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var stackDup = new Stack<FolderNode>();
                stackDup.Push(rootNode);
                while (stackDup.Count > 0)
                {
                    var n = stackDup.Pop();
                    if (n.DirectFiles != null)
                    {
                        for (int i = 0; i < n.DirectFiles.Count; i++)
                        {
                            var f = n.DirectFiles[i];
                            if (f.RawSize <= 0 || string.IsNullOrEmpty(f.Name) || string.IsNullOrEmpty(f.FullPath)) continue;
                            string key = f.Name.ToLowerInvariant() + "|" + f.RawSize;
                            string firstPath;
                            if (seenKeys.TryGetValue(key, out firstPath))
                            {
                                dupWasteByPath[f.FullPath] = f.RawSize;
                            }
                            else
                            {
                                seenKeys[key] = f.FullPath;
                            }
                        }
                    }
                    if (!n.IsVirtualFilesNode && n.SubFolders != null)
                    {
                        for (int i = 0; i < n.SubFolders.Count; i++) stackDup.Push(n.SubFolders[i]);
                    }
                }
            }

            // 2. Agrégation par dossier (direct + récursif dans ses sous-dossiers pour refléter la rentabilité réelle d'un répertoire)
            var allNodes = new List<FolderNode>();
            var statsMap = new Dictionary<FolderNode, DirStats>();
            var stack = new Stack<FolderNode>();
            stack.Push(rootNode);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                if (n.IsVirtualFilesNode) continue;
                allNodes.Add(n);
                var st = new DirStats { Node = n };
                statsMap[n] = st;

                if (n.AccessDenied) st.AnomCount++;
                else if ((n.DirectFiles == null || n.DirectFiles.Count == 0) && (n.SubFolders == null || n.SubFolders.Count == 0)) st.AnomCount++;
                if (n.FullPath != null && n.FullPath.Length > 255) st.AnomCount++;

                if (n.DirectFiles != null)
                {
                    for (int i = 0; i < n.DirectFiles.Count; i++)
                    {
                        var f = n.DirectFiles[i];
                        st.Files++;
                        st.Bytes += f.RawSize;
                        if (f.LastWriteTime > DateTime.MinValue && f.LastWriteTime < coldCutoff)
                            st.ColdBytes += f.RawSize;

                        long dw;
                        if (!string.IsNullOrEmpty(f.FullPath) && dupWasteByPath.TryGetValue(f.FullPath, out dw))
                        {
                            st.DupCount++;
                            st.DupWasteBytes += dw;
                        }

                        bool isTemp = AnomaliesEngine.IsTempOrOfficeTemp(f.Name, f.Extension);
                        if (isTemp) { st.AnomCount++; st.TempBytes += f.RawSize; }
                        if (f.RawSize == 0 && !f.AccessDenied) st.AnomCount++;
                        if (f.FullPath != null && f.FullPath.Length > 255) st.AnomCount++;
                        if (f.AccessDenied) st.AnomCount++;
                    }
                }

                if (n.SubFolders != null)
                {
                    for (int i = 0; i < n.SubFolders.Count; i++)
                    {
                        if (!n.SubFolders[i].IsVirtualFilesNode) stack.Push(n.SubFolders[i]);
                    }
                }
            }

            // Remontée bottom-up des stats vers les parents (ordre inverse de découverte)
            for (int i = allNodes.Count - 1; i >= 0; i--)
            {
                var n = allNodes[i];
                if (n.Parent != null)
                {
                    DirStats childSt, parentSt;
                    if (statsMap.TryGetValue(n, out childSt) && statsMap.TryGetValue(n.Parent, out parentSt))
                    {
                        parentSt.Files += childSt.Files;
                        parentSt.Bytes += childSt.Bytes;
                        parentSt.ColdBytes += childSt.ColdBytes;
                        parentSt.DupCount += childSt.DupCount;
                        parentSt.DupWasteBytes += childSt.DupWasteBytes;
                        parentSt.AnomCount += childSt.AnomCount;
                        parentSt.TempBytes += childSt.TempBytes;
                    }
                }
            }

            // 3. Calcul du score de santé (0-100) et de la rentabilité de nettoyage pour chaque dossier
            var rows = new List<FolderHealthRow>(allNodes.Count);
            int criticalCount = 0;

            for (int i = 0; i < allNodes.Count; i++)
            {
                var n = allNodes[i];
                var st = statsMap[n];
                if (st.Files == 0 && st.AnomCount == 0) continue;

                double coldPct = st.Bytes > 0 ? Math.Min(100.0, (st.ColdBytes * 100.0) / st.Bytes) : 0.0;
                double dupPct = st.Bytes > 0 ? Math.Min(100.0, (st.DupWasteBytes * 100.0) / st.Bytes) : 0.0;
                double anomRate = st.Files > 0 ? Math.Min(1.0, st.AnomCount / (double)st.Files) : (st.AnomCount > 0 ? 1.0 : 0.0);

                // Pénalités pondérées (Total max = 45 + 35 + 20 = 100)
                double penCold = coldPct * 0.45;
                double penDup = Math.Min(35.0, dupPct * 0.70);
                double penAnom = Math.Min(20.0, anomRate * 25.0 + (st.AnomCount >= 50 ? 5.0 : 0.0));

                int score = (int)Math.Round(100.0 - penCold - penDup - penAnom);
                if (score < 0) score = 0;
                if (score > 100) score = 100;

                long reclaimable = st.DupWasteBytes + st.TempBytes + st.ColdBytes;
                if (st.Bytes > 0 && reclaimable > st.Bytes) reclaimable = st.Bytes;

                string grade;
                string gradeLabel;
                Brush br;
                if (score >= 85) { grade = "A"; gradeLabel = "🟢 Sain"; br = BrushGood; }
                else if (score >= 70) { grade = "B"; gradeLabel = "🟡 Correct"; br = BrushWatch; }
                else if (score >= 50) { grade = "C"; gradeLabel = "🟠 À nettoyer"; br = BrushWarn; }
                else if (score >= 30) { grade = "D"; gradeLabel = "🔴 Prioritaire"; br = BrushCrit; }
                else { grade = "E"; gradeLabel = "🔴 Critique"; br = BrushCrit; }

                if (score < 50) criticalCount++;

                // Score de rentabilité : privilégie les dossiers ayant un fort volume récupérable ET un score dégradé
                double mbReclaim = reclaimable / (1024.0 * 1024.0);
                double priority = mbReclaim * (1.0 + (100.0 - score) / 50.0) + (st.AnomCount * 0.25);

                string relPath;
                string fp = n.FullPath ?? "";
                if (string.Equals(fp.TrimEnd('\\'), rootTrim, StringComparison.OrdinalIgnoreCase))
                    relPath = "(Racine) " + n.Name;
                else if (rootTrim.Length > 0 && fp.StartsWith(rootTrim + "\\", StringComparison.OrdinalIgnoreCase))
                    relPath = fp.Substring(rootTrim.Length + 1);
                else
                    relPath = fp;

                var hints = new List<string>();
                if (st.ColdBytes > 0 && coldPct >= 25.0)
                    hints.Add("Archiver " + FolderNode.FormatBytes(st.ColdBytes) + " (> " + coldYearsThreshold + " ans)");
                if (st.DupWasteBytes > 0)
                    hints.Add("Purger " + FolderNode.FormatBytes(st.DupWasteBytes) + " doublons");
                if (st.AnomCount > 0)
                    hints.Add("Traiter " + st.AnomCount.ToString("N0") + " anomalie(s)");
                if (hints.Count == 0)
                    hints.Add("Dossier propre");

                rows.Add(new FolderHealthRow
                {
                    FolderName = n.Name,
                    FullPath = fp,
                    RelativePath = relPath,
                    TotalFiles = st.Files,
                    TotalBytes = st.Bytes,
                    ColdBytes = st.ColdBytes,
                    ColdPct = coldPct,
                    DupCount = st.DupCount,
                    DupWasteBytes = st.DupWasteBytes,
                    AnomaliesCount = st.AnomCount,
                    TempBytes = st.TempBytes,
                    ReclaimableBytes = reclaimable,
                    HealthScore = score,
                    Grade = grade,
                    GradeLabel = gradeLabel,
                    GradeBrush = br,
                    PriorityScore = priority,
                    TopActionHint = string.Join(" + ", hints.ToArray()),
                    NodeRef = n
                });
            }

            // Tri par rentabilité décroissante (les plus rentables à nettoyer en premier !)
            rows.Sort(delegate(FolderHealthRow a, FolderHealthRow b)
            {
                int cmp = b.PriorityScore.CompareTo(a.PriorityScore);
                if (cmp != 0) return cmp;
                cmp = a.HealthScore.CompareTo(b.HealthScore);
                if (cmp != 0) return cmp;
                return b.TotalBytes.CompareTo(a.TotalBytes);
            });

            DirStats rootSt;
            if (statsMap.TryGetValue(rootNode, out rootSt))
            {
                res.TotalBytes = rootSt.Bytes;
                res.TotalColdBytes = rootSt.ColdBytes;
                res.TotalDupWasteBytes = rootSt.DupWasteBytes;
                res.TotalAnomalies = rootSt.AnomCount;
                long rootRec = rootSt.DupWasteBytes + rootSt.TempBytes + rootSt.ColdBytes;
                if (rootSt.Bytes > 0 && rootRec > rootSt.Bytes) rootRec = rootSt.Bytes;
                res.TotalReclaimableBytes = rootRec;

                for (int i = 0; i < rows.Count; i++)
                {
                    if (object.ReferenceEquals(rows[i].NodeRef, rootNode))
                    {
                        res.GlobalHealthScore = rows[i].HealthScore;
                        res.GlobalGrade = rows[i].Grade;
                        break;
                    }
                }
            }

            res.CriticalFoldersCount = criticalCount;
            res.Folders = rows;
            return res;
        }
    }
}
