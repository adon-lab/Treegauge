using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace TreeGaugeCore
{
    public sealed class MirrorVerifiedFilePair
    {
        public string RelPath { get; set; }
        public string SourcePath { get; set; }
        public string DestPath { get; set; }
        public long SizeBytes { get; set; }
        public string Sha256Hex { get; set; }
    }

    public sealed class MirrorVerifyAnomaly
    {
        public string RelPath { get; set; }
        public string Reason { get; set; }
        public string SourcePath { get; set; }
        public string DestPath { get; set; }
    }

    public sealed class MirrorVerifyResult
    {
        public string SourceRoot { get; set; }
        public string DestRoot { get; set; }
        public bool Level1NamesDiffer { get; set; }
        public int TotalDestFiles { get; set; }
        public int VerifiedIdenticalCount { get; set; }
        public long VerifiedBytes { get; set; }
        public int MissingInSourceCount { get; set; }
        public int SizeMismatchCount { get; set; }
        public int HashMismatchCount { get; set; }
        public int ReadErrorCount { get; set; }
        public bool WasCancelled { get; set; }
        public List<MirrorVerifiedFilePair> VerifiedPairs { get; set; }
        public List<MirrorVerifyAnomaly> Anomalies { get; set; }

        public bool IsStrictlyIdentical
        {
            get
            {
                return !WasCancelled
                    && TotalDestFiles > 0
                    && VerifiedIdenticalCount == TotalDestFiles
                    && MissingInSourceCount == 0
                    && SizeMismatchCount == 0
                    && HashMismatchCount == 0
                    && ReadErrorCount == 0;
            }
        }

        public MirrorVerifyResult()
        {
            VerifiedPairs = new List<MirrorVerifiedFilePair>();
            Anomalies = new List<MirrorVerifyAnomaly>();
        }
    }

    public sealed class MirrorVerifyJob
    {
        internal int _totalFiles;
        internal int _processedFiles;
        internal long _totalBytes;
        internal long _processedBytes;
        internal volatile string _phaseLabel = "";
        internal volatile string _currentFile = "";

        public CancellationTokenSource Cts { get; private set; }
        public Task<MirrorVerifyResult> TaskHandle { get; internal set; }

        public int TotalFiles { get { return Volatile.Read(ref _totalFiles); } }
        public int ProcessedFiles { get { return Volatile.Read(ref _processedFiles); } }
        public long TotalBytes { get { return Volatile.Read(ref _totalBytes); } }
        public long ProcessedBytes { get { return Volatile.Read(ref _processedBytes); } }
        public string PhaseLabel { get { return _phaseLabel; } }
        public string CurrentFile { get { return _currentFile; } }

        public double ProgressPercent
        {
            get
            {
                long tb = TotalBytes;
                if (tb > 0) return Math.Min(100.0, (ProcessedBytes * 100.0) / tb);
                int tf = TotalFiles;
                return tf > 0 ? Math.Min(100.0, (ProcessedFiles * 100.0) / tf) : 0.0;
            }
        }

        public MirrorVerifyJob() { Cts = new CancellationTokenSource(); }
        public void Cancel() { try { Cts.Cancel(); } catch { } }
    }

    public sealed class GuidedSimulationFileRow
    {
        public string FileName { get; set; }
        public string RelDir { get; set; }
        public string RelPath { get; set; }
        public string Extension { get; set; }
        public long SizeBytes { get; set; }
        public string ModifiedStr { get; set; }
        public string AccessStr { get; set; }
        public string OriginalPath { get; set; }
        public bool IsLongPathRisk { get; set; }
    }

    public sealed class GuidedSimulationFolderRow
    {
        public string RelDirPath { get; set; }
        public int BeforeFiles { get; set; }
        public long BeforeBytes { get; set; }
        public int ArchiveFiles { get; set; }
        public long ArchiveBytes { get; set; }
        public int AfterFiles { get; set; }
        public long AfterBytes { get; set; }
        public bool WillBecomeEmpty { get; set; }
    }

    public sealed class GuidedSimulationResult
    {
        public string OutputDir { get; set; }
        public string CsvPath { get; set; }
        public string HtmlPath { get; set; }
        public int BeforeTotalFiles { get; set; }
        public long BeforeTotalBytes { get; set; }
        public int ArchiveFilesCount { get; set; }
        public long ArchiveBytes { get; set; }
        public int AfterRemainingFiles { get; set; }
        public long AfterRemainingBytes { get; set; }
        public int FoldersTotalCount { get; set; }
        public int FoldersEmptiedCount { get; set; }
    }

    public sealed class GuidedArchivePreview
    {
        public string SourceRoot { get; set; }
        public string SourceFolderName { get; set; }
        public int InactiveMonths { get; set; } // 0 = tout archiver
        public bool UseAccessDate { get; set; }
        public bool SkipTempSystemFiles { get; set; }
        public DateTime CutoffDate { get; set; }
        public int ArchiveFilesCount { get; set; }
        public long ArchiveBytes { get; set; }
        public int ArchiveSubfoldersCount { get; set; }
        public int LivingFilesCount { get; set; }
        public long LivingBytes { get; set; }
        public int SkippedTempFilesCount { get; set; }
        public long SkippedTempBytes { get; set; }
        public int LongPathRiskCount { get; set; }
        public int TotalBeforeSubfoldersCount { get; set; }
        public List<string> EligibleFilePaths { get; set; }
        public List<GuidedSimulationFileRow> SimulatedFiles { get; set; }
        public List<GuidedSimulationFolderRow> SimulatedFolders { get; set; }

        public GuidedArchivePreview()
        {
            EligibleFilePaths = new List<string>();
            SimulatedFiles = new List<GuidedSimulationFileRow>();
            SimulatedFolders = new List<GuidedSimulationFolderRow>();
        }
    }

    public sealed class GuidedCopyAnomalyItem
    {
        public string SourcePath { get; set; }
        public string TargetPath { get; set; }
        public int SourcePathLength { get; set; }
        public int TargetPathLength { get; set; }
        public long SizeBytes { get; set; }
        public string AnomalyType { get; set; }
        public string ErrorDetail { get; set; }
        public string RecommendedAction { get; set; }
    }

    public enum FileConflictChoice
    {
        Skip = 0,
        Overwrite = 1,
        SkipAll = 2,
        OverwriteAll = 3,
        Cancel = 4
    }

    public sealed class FileConflictInfo
    {
        public string SourcePath { get; set; }
        public string DestPath { get; set; }
        public long SourceSize { get; set; }
        public DateTime SourceModified { get; set; }
        public long DestSize { get; set; }
        public DateTime DestModified { get; set; }
        public bool IsRestoreOperation { get; set; }
    }

    public delegate FileConflictChoice FileConflictResolver(FileConflictInfo info);

    public enum LongPathPreFlightChoice
    {
        CancelToShorten = 0,
        ExcludeLongPathsAndCopy = 1,
        CopyAnywayWithWin32LongPath = 2
    }

    public sealed class LongPathFileRiskItem
    {
        public string SourcePath { get; set; }
        public int SourceLength { get; set; }
        public string ProjectedTargetPath { get; set; }
        public int ProjectedTargetLength { get; set; }
        public string SourceFolder { get; set; }
        public string RelDir { get; set; }
        public string FileName { get; set; }
        public long SizeBytes { get; set; }
        public int ExcessCharsOver255 { get; set; }
        public bool IsCritical { get; set; }
        public string Severity { get; set; }
        public string RecommendedAction { get; set; }
    }

    public sealed class LongPathFolderRiskItem
    {
        public string SourceFolder { get; set; }
        public int SourceFolderLength { get; set; }
        public string RelDir { get; set; }
        public int ImpactedFilesCount { get; set; }
        public int CriticalFilesCount { get; set; }
        public string LongestFileName { get; set; }
        public int LongestFileNameLength { get; set; }
        public int MaxSourceFileLength { get; set; }
        public int MaxProjectedTargetLength { get; set; }
        public int MaxProjectedLength { get; set; }
        public int ArchivePrefixDelta { get; set; }
        public int MaxExcessChars { get; set; }
        public string RecommendedAction { get; set; }
        public string MaxSourceDisplay { get { return MaxSourceFileLength.ToString() + " car."; } }
        public string MaxLenDisplay { get { return MaxProjectedTargetLength.ToString() + " car."; } }
        public string ExcessDisplay { get { return MaxExcessChars > 0 ? ("+" + MaxExcessChars.ToString()) : "≤ 255"; } }
        public string BreakdownDisplay
        {
            get
            {
                string deltaStr = ArchivePrefixDelta >= 0 ? ("+" + ArchivePrefixDelta.ToString()) : ArchivePrefixDelta.ToString();
                return "Dossier " + SourceFolderLength + " + Fichier " + LongestFileNameLength + " = " + MaxSourceFileLength + " (orig.) | Préfixe " + deltaStr + " → " + MaxProjectedTargetLength + " car.";
            }
        }
    }

    public sealed class LongPathPreFlightResult
    {
        public string SourceRoot { get; set; }
        public string SelectedDestParent { get; set; }
        public string ProjectedArchiveFolderA { get; set; }
        public int ArchivePrefixDelta { get; set; }
        public int TotalEligibleFiles { get; set; }
        public int SourceCriticalCount { get; set; }
        public int CriticalCount { get; set; }
        public int WarningCount { get; set; }
        public int MaxProjectedLength { get; set; }
        public int ImpactedFoldersCount { get; set; }
        public int DestPrefixLength { get; set; }
        public int DestShorteningPotentialChars { get; set; }
        public string OutputDir { get; set; }
        public string CsvPath { get; set; }
        public string HtmlPath { get; set; }
        public List<LongPathFileRiskItem> ImpactedFiles { get; set; }
        public List<LongPathFolderRiskItem> ImpactedFolders { get; set; }
        public HashSet<string> CriticalSourcePathSet { get; set; }

        public bool HasAnyRisk { get { return CriticalCount > 0 || WarningCount > 0; } }

        public LongPathPreFlightResult()
        {
            ImpactedFiles = new List<LongPathFileRiskItem>();
            ImpactedFolders = new List<LongPathFolderRiskItem>();
            CriticalSourcePathSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public sealed class GuidedCopyArchiveResult
    {
        public string SourceRoot { get; set; }
        public string BatchFolderRoot { get; set; }
        public string ArchivedFolderARoot { get; set; }
        public int SucceededCount { get; set; }
        public int SkippedExistingCount { get; set; }
        public int ErrorCount { get; set; }
        public int LongPathErrorCount { get; set; }
        public long CopiedBytes { get; set; }
        public bool WasCancelled { get; set; }
        public string ArchivedDataCsvPath { get; set; }
        public string ManifestCsvPath { get; set; }
        public string HtmlIndexPath { get; set; }
        public string RestoreScriptPath { get; set; }
        public string AnomaliesCsvPath { get; set; }
        public List<ArchiveActionItem> Items { get; set; }
        public List<GuidedCopyAnomalyItem> CopyAnomalies { get; set; }
        public Dictionary<string, CopiedFileSeal> CopiedSeals { get; set; }

        public GuidedCopyArchiveResult()
        {
            Items = new List<ArchiveActionItem>();
            CopyAnomalies = new List<GuidedCopyAnomalyItem>();
            CopiedSeals = new Dictionary<string, CopiedFileSeal>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public sealed class CopiedFileSeal
    {
        public long SizeBytes { get; set; }
        public long LastWriteUtcTicks { get; set; }
        public string Sha256Hex { get; set; }
    }

    public sealed class AzureHtmlIndexEntry
    {
        public string FileName { get; set; }
        public string AzureRelPath { get; set; }
        public string Extension { get; set; }
        public long SizeBytes { get; set; }
        public string ModifiedStr { get; set; }
        public string OriginalPath { get; set; }
    }

    public sealed class GuidedCopyArchiveJob
    {
        internal int _totalFiles;
        internal int _processedFiles;
        internal long _totalBytes;
        internal long _processedBytes;
        internal volatile string _phaseLabel = "";
        internal volatile string _currentFile = "";

        public CancellationTokenSource Cts { get; private set; }
        public Task<GuidedCopyArchiveResult> TaskHandle { get; internal set; }

        public int TotalFiles { get { return Volatile.Read(ref _totalFiles); } }
        public int ProcessedFiles { get { return Volatile.Read(ref _processedFiles); } }
        public long TotalBytes { get { return Volatile.Read(ref _totalBytes); } }
        public long ProcessedBytes { get { return Volatile.Read(ref _processedBytes); } }
        public string PhaseLabel { get { return _phaseLabel; } }
        public string CurrentFile { get { return _currentFile; } }

        public double ProgressPercent
        {
            get
            {
                long tb = TotalBytes;
                if (tb > 0) return Math.Min(100.0, (ProcessedBytes * 100.0) / tb);
                int tf = TotalFiles;
                return tf > 0 ? Math.Min(100.0, (ProcessedFiles * 100.0) / tf) : 0.0;
            }
        }

        public GuidedCopyArchiveJob() { Cts = new CancellationTokenSource(); }
        public void Cancel() { try { Cts.Cancel(); } catch { } }
    }

    public sealed class ManifestRestoreEntry
    {
        public string OriginalPath { get; set; }
        public string ArchivePath { get; set; }
        public string RelPathBelowRoot { get; set; }
        public long SizeBytes { get; set; }
        public string ExpectedSha256 { get; set; }
    }

    public sealed class ManifestRestorePlan
    {
        public string ManifestPath { get; set; }
        public string ManifestDir { get; set; }
        public string CommonOriginalRoot { get; set; }
        public string CommonArchiveRoot { get; set; }
        public string RootFolderName { get; set; }
        public int TotalFiles { get; set; }
        public long TotalBytes { get; set; }
        public int SealedSha256Count { get; set; }
        public List<ManifestRestoreEntry> Entries { get; set; }

        public ManifestRestorePlan()
        {
            Entries = new List<ManifestRestoreEntry>();
        }
    }

    public sealed class MirrorRestoreResult
    {
        public string ArchiveRoot { get; set; }
        public string TargetRoot { get; set; }
        public int TotalArchiveFiles { get; set; }
        public int RestoredCount { get; set; }
        public int SkippedExistingCount { get; set; }
        public int ErrorCount { get; set; }
        public long RestoredBytes { get; set; }
        public bool WasCancelled { get; set; }
        public List<string> Errors { get; set; }

        public MirrorRestoreResult()
        {
            Errors = new List<string>();
        }
    }

    public sealed class MirrorRestoreJob
    {
        internal int _totalFiles;
        internal int _processedFiles;
        internal long _totalBytes;
        internal long _processedBytes;
        internal volatile string _phaseLabel = "";
        internal volatile string _currentFile = "";

        public CancellationTokenSource Cts { get; private set; }
        public Task<MirrorRestoreResult> TaskHandle { get; internal set; }

        public int TotalFiles { get { return Volatile.Read(ref _totalFiles); } }
        public int ProcessedFiles { get { return Volatile.Read(ref _processedFiles); } }
        public long TotalBytes { get { return Volatile.Read(ref _totalBytes); } }
        public long ProcessedBytes { get { return Volatile.Read(ref _processedBytes); } }
        public string PhaseLabel { get { return _phaseLabel; } }
        public string CurrentFile { get { return _currentFile; } }

        public double ProgressPercent
        {
            get
            {
                long tb = TotalBytes;
                if (tb > 0) return Math.Min(100.0, (ProcessedBytes * 100.0) / tb);
                int tf = TotalFiles;
                return tf > 0 ? Math.Min(100.0, (ProcessedFiles * 100.0) / tf) : 0.0;
            }
        }

        public MirrorRestoreJob() { Cts = new CancellationTokenSource(); }
        public void Cancel() { try { Cts.Cancel(); } catch { } }
    }

    /// <summary>
    /// Moteur de sécurité post-archivage miroir (100 % C# 5 compatible, chemins longs \\?\):
    /// 1) Vérification stricte SHA-256 à partir du dossier de niveau 1 (même si le dossier racine niveau 1 a été renommé)
    ///    avant toute suppression manuelle à la source.
    /// 2) Restauration sécurisée par COPIE UNIQUEMENT (ne supprime ni ne déplace jamais les fichiers de l'archive).
    /// </summary>
    public static class MirrorSafetyEngine
    {
        private const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x002D1400u;

        [StructLayout(LayoutKind.Sequential)]
        private struct STORAGE_PROPERTY_QUERY
        {
            public int PropertyId;
            public int QueryType;
            public byte AdditionalParameters;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(
            Microsoft.Win32.SafeHandles.SafeFileHandle hDevice,
            uint dwIoControlCode,
            ref STORAGE_PROPERTY_QUERY lpInBuffer,
            int nInBufferSize,
            byte[] lpOutBuffer,
            int nOutBufferSize,
            out uint lpBytesReturned,
            IntPtr lpOverlapped);

        /// <summary>
        /// Interroge le bus matériel du lecteur logique via Win32 IOCTL_STORAGE_QUERY_PROPERTY (sans droits admin : dwDesiredAccess = 0).
        /// BusType : 7 = USB, 4 = IEEE1394, 12 = SD, 13 = MMC.
        /// </summary>
        public static bool IsExternalUsbOrRemovableBus(string driveRoot, out string busLabel)
        {
            busLabel = "";
            if (string.IsNullOrWhiteSpace(driveRoot) || driveRoot.Length < 2 || driveRoot[1] != ':') return false;
            string devPath = @"\\.\" + char.ToUpperInvariant(driveRoot[0]) + ":";
            try
            {
                using (var h = NativeWin32.CreateFileW(devPath, 0u, 0x00000003u, IntPtr.Zero, 3u, 0u, IntPtr.Zero))
                {
                    if (h == null || h.IsInvalid) return false;
                    var q = new STORAGE_PROPERTY_QUERY { PropertyId = 0, QueryType = 0 }; // StorageDeviceProperty / PropertyStandardQuery
                    byte[] outBuf = new byte[1024];
                    uint returned;
                    if (!DeviceIoControl(h, IOCTL_STORAGE_QUERY_PROPERTY, ref q, Marshal.SizeOf(typeof(STORAGE_PROPERTY_QUERY)), outBuf, outBuf.Length, out returned, IntPtr.Zero))
                        return false;
                    // Dans STORAGE_DEVICE_DESCRIPTOR, le champ BusType (STORAGE_BUS_TYPE, 4 octets) est à l'offset 28
                    if (returned >= 32)
                    {
                        int busType = BitConverter.ToInt32(outBuf, 28);
                        if (busType == 7) { busLabel = "USB"; return true; }
                        if (busType == 4) { busLabel = "IEEE-1394 / FireWire"; return true; }
                        if (busType == 12) { busLabel = "Carte SD"; return true; }
                        if (busType == 13) { busLabel = "Carte MMC"; return true; }
                    }
                }
            }
            catch { }
            return false;
        }

        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        private static extern int WNetGetConnectionW(string lpLocalName, StringBuilder lpRemoteName, ref int lpnLength);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetVolumeNameForVolumeMountPointW(string lpszVolumeMountPoint, StringBuilder lpszVolumeName, uint cchBufferLength);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint QueryDosDeviceW(string lpDeviceName, StringBuilder lpTargetPath, int ucchMax);

        /// <summary>
        /// Détecte les lecteurs virtuels / cloud montés par un pilote utilisateur (Google Drive F:\, Dokan, WinFsp,
        /// CBFS, Box Drive, RaiDrive, Mountain Duck, pCloud, rclone, subst) qui se font passer pour DriveType.Fixed.
        /// Tout disque local interne réel (NTFS, ReFS, FAT32, exFAT, BitLocker, RAID, VM) possède un Volume GUID
        /// enregistré dans le Volume Manager Windows (\\?\Volume{...}\) et un périphérique \Device\Harddisk*.
        /// </summary>
        public static bool IsVirtualOrCloudMountedDrive(DriveInfo di, string driveRoot, out string detail)
        {
            detail = "";
            if (string.IsNullOrWhiteSpace(driveRoot) || driveRoot.Length < 2 || driveRoot[1] != ':') return false;
            string normRoot = char.ToUpperInvariant(driveRoot[0]) + @":\";
            string dosName = char.ToUpperInvariant(driveRoot[0]) + ":";

            // 1. Vérification du label & du système de fichiers (détection explicite Google Drive, pCloud, Dokan, WinFsp, CBFS...)
            string volLbl = "";
            string fsFmt = "";
            try { volLbl = (di != null ? (di.VolumeLabel ?? "") : "").Trim(); } catch { volLbl = ""; }
            try { fsFmt = (di != null ? (di.DriveFormat ?? "") : "").Trim(); } catch { fsFmt = ""; }

            string lowLbl = volLbl.ToLowerInvariant();
            string[] badLabels = new string[]
            {
                "google drive", "gdrive", "pcloud", "onedrive", "sharepoint", "dropbox",
                "box drive", "icloud", "mega", "nextcloud", "owncloud", "proton drive",
                "kdrive", "tresorit", "raidrive", "rclone", "mountain duck", "cryptomator"
            };
            for (int i = 0; i < badLabels.Length; i++)
            {
                if (lowLbl.IndexOf(badLabels[i], StringComparison.Ordinal) >= 0)
                {
                    detail = string.IsNullOrEmpty(volLbl) ? badLabels[i] : volLbl;
                    return true;
                }
            }

            string lowFmt = fsFmt.ToLowerInvariant();
            if (!string.IsNullOrEmpty(lowFmt))
            {
                string[] badFmts = new string[] { "dokan", "winfsp", "cbfs", "google", "fuse", "webdav", "pcloud", "cloud", "box", "rclone" };
                for (int i = 0; i < badFmts.Length; i++)
                {
                    if (lowFmt.IndexOf(badFmts[i], StringComparison.Ordinal) >= 0)
                    {
                        detail = "Virtual FS (" + fsFmt + ")";
                        return true;
                    }
                }
            }

            // 2. Vérification Windows Volume Manager : un disque physique interne réel a TOUJOURS un Volume GUID \\?\Volume{...}\
            // Les lecteurs virtuels cloud (Google Drive F:\, Dokan, WinFsp, CBFS, subst) retournent FALSE.
            try
            {
                var volSb = new StringBuilder(256);
                bool hasVolGuid = GetVolumeNameForVolumeMountPointW(normRoot, volSb, 256u);
                string volGuid = hasVolGuid ? volSb.ToString() : "";
                if (!hasVolGuid || !volGuid.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase))
                {
                    detail = !string.IsNullOrEmpty(volLbl)
                        ? (volLbl + " (lecteur virtuel / cloud sans volume physique)")
                        : "Lecteur virtuel / cloud (ex. Google Drive, Dokan, WinFsp, subst)";
                    return true;
                }
            }
            catch
            {
                detail = "Lecteur virtuel / cloud non vérifiable";
                return true;
            }

            // 3. Vérification noyau QueryDosDeviceW (quand accessible hors sandbox) :
            // Un disque interne réel pointe vers \Device\HarddiskVolume* (ou \Device\HarddiskDmVolumes*).
            // Google Drive / Dokan / WinFsp / CBFS / subst pointent vers \Device\Dokan*, \Device\WinFsp*, \Device\GoogleDriveFS*, \??\*...
            try
            {
                var devSb = new StringBuilder(1024);
                uint qLen = QueryDosDeviceW(dosName, devSb, devSb.Capacity);
                if (qLen > 0)
                {
                    string target = devSb.ToString();
                    string lowT = target.ToLowerInvariant();
                    if (lowT.StartsWith(@"\??\", StringComparison.Ordinal))
                    {
                        detail = "Lecteur virtuel subst (" + target + ")";
                        return true;
                    }
                    if (!lowT.StartsWith(@"\device\harddisk", StringComparison.Ordinal))
                    {
                        detail = !string.IsNullOrEmpty(volLbl)
                            ? (volLbl + " (" + target + ")")
                            : ("Périphérique virtuel / cloud (" + target + ")");
                        return true;
                    }
                }
            }
            catch { }

            return false;
        }

        private static string TryResolveMappedDriveUnc(string driveLetterColon)
        {
            if (string.IsNullOrWhiteSpace(driveLetterColon) || driveLetterColon.Length < 2) return "";
            try
            {
                string localName = driveLetterColon.Substring(0, 2);
                int cap = 1024;
                var sb = new StringBuilder(cap);
                int rc = WNetGetConnectionW(localName, sb, ref cap);
                if (rc == 0) return sb.ToString();
            }
            catch { }
            return "";
        }

        private static bool IsBlockedCloudOrWebDavUnc(string uncPath, out string matchedLabel)
        {
            matchedLabel = "";
            if (string.IsNullOrWhiteSpace(uncPath)) return false;
            string low = uncPath.Trim().Replace('/', '\\').ToLowerInvariant();
            string[] badTokens = new string[]
            {
                "@ssl", "@80", "@443", "davwwwroot",
                ".sharepoint.com", "sharepoint.com\\", ".sharepoint-df.com",
                ".onedrive.", "onedrive.live.com", "d.docs.live.net",
                "blob.core.windows.net", "file.core.windows.net", "dfs.core.windows.net",
                "drive.google.com", "dropbox.com", "box.com", "icloud.com", "amazonaws.com"
            };
            for (int i = 0; i < badTokens.Length; i++)
            {
                if (low.IndexOf(badTokens[i], StringComparison.Ordinal) >= 0)
                {
                    matchedLabel = badTokens[i];
                    return true;
                }
            }
            return false;
        }

        private static List<string> CollectRegisteredCloudSyncRoots()
        {
            var roots = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> addRoot = delegate(string raw)
            {
                if (string.IsNullOrWhiteSpace(raw)) return;
                string norm = NormalizeRoot(raw);
                if (norm.Length >= 3 && seen.Add(norm)) roots.Add(norm);
            };

            // 1. Variables d'environnement officielles OneDrive (Personnel & Entreprise)
            string[] envNames = new string[] { "OneDrive", "OneDriveCommercial", "OneDriveConsumer" };
            for (int i = 0; i < envNames.Length; i++)
            {
                try { addRoot(Environment.GetEnvironmentVariable(envNames[i])); } catch { }
            }

            // 2. Registre HKCU : Comptes OneDrive + Bibliothèques SharePoint synchronisées (ScopeIdToMountPointPathCache)
            try
            {
                using (var accRoot = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive\Accounts"))
                {
                    if (accRoot != null)
                    {
                        foreach (string sub in accRoot.GetSubKeyNames())
                        {
                            try
                            {
                                using (var ak = accRoot.OpenSubKey(sub))
                                {
                                    if (ak == null) continue;
                                    addRoot(Convert.ToString(ak.GetValue("UserFolder") ?? ""));
                                    using (var mp = ak.OpenSubKey("ScopeIdToMountPointPathCache"))
                                    {
                                        if (mp != null)
                                        {
                                            foreach (string vn in mp.GetValueNames())
                                                addRoot(Convert.ToString(mp.GetValue(vn) ?? ""));
                                        }
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }

            // 3. Registre HKCU : SyncEngines\Providers\OneDrive (tous les points de montage SharePoint/OneDrive)
            try
            {
                using (var seRoot = Registry.CurrentUser.OpenSubKey(@"Software\SyncEngines\Providers\OneDrive"))
                {
                    if (seRoot != null)
                    {
                        foreach (string sub in seRoot.GetSubKeyNames())
                        {
                            try
                            {
                                using (var sk = seRoot.OpenSubKey(sub))
                                {
                                    if (sk != null) addRoot(Convert.ToString(sk.GetValue("MountPoint") ?? ""));
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }

            // 4. Registre Windows Cloud Filter SyncRootManager (OneDrive, SharePoint, Google Drive, Dropbox, Box, iCloud...)
            try
            {
                using (var srm = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\SyncRootManager"))
                {
                    if (srm != null)
                    {
                        foreach (string sub in srm.GetSubKeyNames())
                        {
                            try
                            {
                                using (var rk = srm.OpenSubKey(sub + @"\UserSyncRoots"))
                                {
                                    if (rk != null)
                                    {
                                        foreach (string vn in rk.GetValueNames())
                                            addRoot(Convert.ToString(rk.GetValue(vn) ?? ""));
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }

            return roots;
        }

        private static bool IsPathInsideRoot(string candidatePath, string rootPath)
        {
            if (string.IsNullOrWhiteSpace(candidatePath) || string.IsNullOrWhiteSpace(rootPath)) return false;
            string c = NormalizeRoot(candidatePath);
            string r = NormalizeRoot(rootPath);
            if (string.Equals(c, r, StringComparison.OrdinalIgnoreCase)) return true;
            string pfx = r.EndsWith("\\", StringComparison.Ordinal) ? r : (r + "\\");
            return c.StartsWith(pfx, StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasBlockedCloudSyncSegment(string path, out string matchedProvider)
        {
            matchedProvider = "";
            if (string.IsNullOrWhiteSpace(path)) return false;
            string[] segs = path.Replace('/', '\\').Split(new char[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < segs.Length; i++)
            {
                string seg = segs[i].Trim();
                if (string.IsNullOrEmpty(seg)) continue;
                string low = seg.ToLowerInvariant();
                if (low == "onedrive" || low.StartsWith("onedrive ", StringComparison.Ordinal) || low.StartsWith("onedrive-", StringComparison.Ordinal) || low.StartsWith("onedrive_", StringComparison.Ordinal) || low == "onedrivecommercial" || low == "onedriveconsumer")
                {
                    matchedProvider = "OneDrive";
                    return true;
                }
                if (low == "sharepoint" || low.StartsWith("sharepoint ", StringComparison.Ordinal) || low.StartsWith("sharepoint-", StringComparison.Ordinal) || low.IndexOf("sharepoint", StringComparison.Ordinal) >= 0)
                {
                    matchedProvider = "SharePoint";
                    return true;
                }
                if (low == "google drive" || low == "googledrive" || low == "my drive" || low == "mon drive" ||
                    low == "dropbox" || low.StartsWith("dropbox ", StringComparison.Ordinal) ||
                    low == "iclouddrive" || low == "icloud drive" ||
                    low == "box" || low == "box sync" || low == "pcloud" || low == "pcloud drive" ||
                    low == "mega" || low == "nextcloud" || low == "owncloud" || low == "proton drive" ||
                    low == "sync.com" || low == "kdrive" || low == "tresorit")
                {
                    matchedProvider = seg;
                    return true;
                }
            }
            return false;
        }

        private static bool HasCloudFilterOrReparseAncestor(string path, out string detail)
        {
            detail = "";
            if (string.IsNullOrWhiteSpace(path)) return false;
            const uint FILE_ATTRIBUTE_PINNED = 0x00080000u;
            const uint FILE_ATTRIBUTE_UNPINNED = 0x00100000u;
            const uint FILE_ATTRIBUTE_RECALL_ON_OPEN = 0x00040000u;
            const uint FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS = 0x00400000u;
            const uint CLOUD_ATTR_MASK = FILE_ATTRIBUTE_PINNED | FILE_ATTRIBUTE_UNPINNED | FILE_ATTRIBUTE_RECALL_ON_OPEN | FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS;

            try
            {
                string cur = NormalizeRoot(path);
                string pathRoot = NativeWin32.GetPathRootSafe(cur).TrimEnd('\\');
                int guard = 0;
                while (!string.IsNullOrEmpty(cur) && guard++ < 64)
                {
                    if (string.Equals(cur.TrimEnd('\\'), pathRoot, StringComparison.OrdinalIgnoreCase)) break;
                    uint attr = NativeWin32.GetFileAttributesW(NativeWin32.ToLongPath(cur));
                    if (attr != 0xFFFFFFFFu)
                    {
                        if ((attr & CLOUD_ATTR_MASK) != 0)
                        {
                            detail = "Cloud Sync (OneDrive / SharePoint)";
                            return true;
                        }
                        if ((attr & NativeWin32.FILE_ATTRIBUTE_REPARSE_POINT) != 0)
                        {
                            NativeWin32.WIN32_FIND_DATA fd;
                            IntPtr h = NativeWin32.FindFirstFileExW(NativeWin32.ToLongPath(cur), NativeWin32.FINDEX_INFO_LEVELS.FindExInfoBasic, out fd, NativeWin32.FINDEX_SEARCH_OPS.FindExSearchNameMatch, IntPtr.Zero, 0);
                            if (h != NativeWin32.INVALID_HANDLE_VALUE)
                            {
                                try
                                {
                                    uint tag = fd.dwReserved0;
                                    // IO_REPARSE_TAG_CLOUD* = 0x9000001A .. 0x9000F01A
                                    if ((tag & 0xFFFF0000u) == 0x90000000u)
                                    {
                                        detail = "Cloud Filter (OneDrive / SharePoint)";
                                        return true;
                                    }
                                    // Symlink (0xA000000C) ou Junction/MountPoint (0xA0000003) interdit en destination (anti-contournement)
                                    if (tag == 0xA000000Cu || tag == 0xA0000003u)
                                    {
                                        detail = "Lien symbolique / jonction";
                                        return true;
                                    }
                                }
                                finally { NativeWin32.FindClose(h); }
                            }
                        }
                    }
                    string parent = NativeWin32.GetParentPathSafe(cur);
                    if (string.IsNullOrEmpty(parent) || string.Equals(parent, cur, StringComparison.OrdinalIgnoreCase)) break;
                    cur = parent;
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Contrôle sécurité entreprise (zéro exfiltration hors entreprise — valable dans tout TreeGauge) :
        /// Autorise UNIQUEMENT un disque local interne fixe (lettre de lecteur) ou un partage réseau SMB/UNC d'entreprise.
        /// Bloque strictement : clés USB, cartes SD/MMC, disques externes USB, lecteurs optiques,
        /// synchronisations OneDrive / SharePoint / Google Drive / Dropbox / iCloud / Box, WebDAV et URLs/protocoles externes.
        /// </summary>
        public static bool ValidateEnterpriseStorageDestination(string destPath, bool isEnglish, out string blockReason)
        {
            blockReason = "";
            if (string.IsNullOrWhiteSpace(destPath))
            {
                blockReason = isEnglish ? "Please select a destination folder." : "Veuillez sélectionner un dossier de destination.";
                return false;
            }

            string raw = destPath.Trim();
            // 1. Rejet absolu des URLs / protocoles externes / chemins shell / Volume GUID
            if (raw.IndexOf("://", StringComparison.Ordinal) >= 0 ||
                raw.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ||
                raw.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ||
                raw.StartsWith("::", StringComparison.Ordinal) ||
                raw.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase))
            {
                blockReason = isEnglish
                    ? "Blocked by enterprise security policy (DLP): external URLs, cloud endpoints, and non-filesystem targets are strictly prohibited. Only an internal local drive or corporate SMB network share (UNC) is allowed."
                    : "Bloqué par sécurité entreprise (DLP) : les URLs, protocoles externes et emplacements hors stockage interne sont strictement interdits. Seuls un disque local interne (lettre de lecteur) ou un partage réseau UNC d'entreprise sont autorisés.";
                return false;
            }

            string p = raw.Replace('/', '\\');
            bool isUnc = false;
            string uncNormalized = "";

            if (p.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            {
                isUnc = true;
                uncNormalized = @"\\" + p.Substring(8);
            }
            else if (p.StartsWith(@"\\", StringComparison.Ordinal) && !p.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                isUnc = true;
                uncNormalized = p;
            }

            if (isUnc)
            {
                // Vérifie structure UNC valide \\serveur\partage
                string[] uncParts = uncNormalized.TrimStart('\\').Split(new char[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
                if (uncParts.Length < 2)
                {
                    blockReason = isEnglish
                        ? "Invalid UNC network share path (expected \\\\server\\share)."
                        : "Chemin réseau UNC incomplet (format attendu : \\\\serveur\\partage).";
                    return false;
                }
                string cloudTok;
                if (IsBlockedCloudOrWebDavUnc(uncNormalized, out cloudTok))
                {
                    blockReason = isEnglish
                        ? ("Blocked by enterprise security policy (DLP): cloud / WebDAV / SharePoint target (" + cloudTok + ") is strictly prohibited. Only internal corporate SMB network shares or internal local drives are allowed.")
                        : ("Bloqué par sécurité entreprise (DLP) : la destination cloud / WebDAV / SharePoint (" + cloudTok + ") est strictement interdite. Seuls un disque local interne ou un partage réseau SMB d'entreprise sont autorisés.");
                    return false;
                }
                string segProv;
                if (HasBlockedCloudSyncSegment(uncNormalized, out segProv))
                {
                    blockReason = isEnglish
                        ? ("Blocked by enterprise security policy (DLP): cloud synchronization folder (" + segProv + ") is prohibited.")
                        : ("Bloqué par sécurité entreprise (DLP) : la copie vers un dossier synchronisé " + segProv + " est strictement interdite.");
                    return false;
                }
                return true;
            }

            if (p.StartsWith(@"\\?\", StringComparison.Ordinal) && p.Length >= 6 && p[5] == ':')
                p = p.Substring(4);

            // Exige obligatoirement une lettre de lecteur absolue (ex. C:\ ou D:\)
            if (p.Length < 3 || !char.IsLetter(p[0]) || p[1] != ':' || p[2] != '\\')
            {
                blockReason = isEnglish
                    ? "Blocked by enterprise security policy (DLP): destination must be an internal local drive (e.g. D:\\...) or a corporate network share (\\\\server\\share)."
                    : "Bloqué par sécurité entreprise (DLP) : la destination doit être obligatoirement une lettre de lecteur local interne (ex. D:\\...) ou un partage réseau UNC (\\\\serveur\\partage).";
                return false;
            }

            string driveRoot = char.ToUpperInvariant(p[0]) + @":\";
            try
            {
                var di = new DriveInfo(driveRoot);
                if (di.DriveType == DriveType.Removable)
                {
                    blockReason = isEnglish
                        ? ("Blocked by enterprise security policy (DLP): removable USB / flash drive (" + driveRoot + ") is prohibited. Choose an internal local disk or a corporate network share.")
                        : ("Bloqué par sécurité entreprise (DLP) : le support amovible USB (" + driveRoot + ") est strictement interdit. Choisissez uniquement un disque interne local ou un partage réseau d'entreprise.");
                    return false;
                }
                if (di.DriveType == DriveType.CDRom || di.DriveType == DriveType.Ram || di.DriveType == DriveType.Unknown || di.DriveType == DriveType.NoRootDirectory)
                {
                    blockReason = isEnglish
                        ? ("Blocked by enterprise security policy (DLP): drive (" + driveRoot + ") is not an authorized internal disk or corporate network share.")
                        : ("Bloqué par sécurité entreprise (DLP) : le lecteur (" + driveRoot + ") n'est ni un disque local interne ni un partage réseau d'entreprise autorisé.");
                    return false;
                }
                if (di.DriveType == DriveType.Network)
                {
                    string mappedUnc = TryResolveMappedDriveUnc(driveRoot);
                    string cloudTok;
                    if (!string.IsNullOrEmpty(mappedUnc) && IsBlockedCloudOrWebDavUnc(mappedUnc, out cloudTok))
                    {
                        blockReason = isEnglish
                            ? ("Blocked by enterprise security policy (DLP): mapped drive " + driveRoot + " points to a cloud / WebDAV / SharePoint target (" + cloudTok + ").")
                            : ("Bloqué par sécurité entreprise (DLP) : le lecteur mappé " + driveRoot + " pointe vers une destination cloud / WebDAV / SharePoint (" + cloudTok + ").");
                        return false;
                    }
                }
                else if (di.DriveType == DriveType.Fixed)
                {
                    string virtDetail;
                    if (IsVirtualOrCloudMountedDrive(di, driveRoot, out virtDetail))
                    {
                        blockReason = isEnglish
                            ? ("Blocked by enterprise security policy (DLP): virtual or cloud-mounted drive " + driveRoot + " [" + virtDetail + "] is strictly prohibited. Only real internal physical disks and corporate SMB network shares are permitted.")
                            : ("Bloqué par sécurité entreprise (DLP) : le lecteur virtuel ou cloud " + driveRoot + " [" + virtDetail + "] est strictement interdit (zéro exfiltration vers Google Drive, pCloud, Dokan, WinFsp, subst...). Seuls un disque local interne physique ou un partage réseau SMB d'entreprise sont autorisés.");
                        return false;
                    }
                    string busLbl;
                    if (IsExternalUsbOrRemovableBus(driveRoot, out busLbl))
                    {
                        blockReason = isEnglish
                            ? ("Blocked by enterprise security policy (DLP): external " + busLbl + " drive (" + driveRoot + ") is strictly prohibited. Only internal local disks and corporate network shares are permitted.")
                            : ("Bloqué par sécurité entreprise (DLP) : le disque externe " + busLbl + " (" + driveRoot + ") est strictement interdit. Seuls un disque interne local ou un partage réseau d'entreprise sont autorisés.");
                        return false;
                    }
                }
            }
            catch
            {
                blockReason = isEnglish
                    ? ("Blocked by enterprise security policy (DLP): unable to verify drive (" + driveRoot + ").")
                    : ("Bloqué par sécurité entreprise (DLP) : impossible de vérifier la conformité du lecteur (" + driveRoot + ").");
                return false;
            }

            // 2. Blocage des dossiers OneDrive / SharePoint / Cloud synchronisés déclarés dans Windows (Registre + Env)
            string fullCandidate = NormalizeRoot(p);
            var syncRoots = CollectRegisteredCloudSyncRoots();
            for (int i = 0; i < syncRoots.Count; i++)
            {
                if (IsPathInsideRoot(fullCandidate, syncRoots[i]))
                {
                    blockReason = isEnglish
                        ? "Blocked by enterprise security policy (DLP): copying or saving inside a OneDrive, SharePoint, or cloud-synchronized folder is strictly prohibited to prevent data exfiltration. Choose a local non-synced internal disk folder or a corporate SMB network share."
                        : "Bloqué par sécurité entreprise (DLP) : la copie ou l'enregistrement vers une synchronisation OneDrive, SharePoint ou cloud est strictement interdit (zéro sortie de données). Choisissez un dossier sur disque local interne non synchronisé ou un partage réseau SMB d'entreprise.";
                    return false;
                }
            }

            // 3. Blocage par nom de segment cloud connu (OneDrive, SharePoint, Google Drive, Dropbox, iCloud, Box...)
            string cloudProvider;
            if (HasBlockedCloudSyncSegment(fullCandidate, out cloudProvider))
            {
                blockReason = isEnglish
                    ? ("Blocked by enterprise security policy (DLP): cloud synchronization folder (" + cloudProvider + ") is strictly prohibited. Only non-synced internal local disks or corporate SMB network shares are allowed.")
                    : ("Bloqué par sécurité entreprise (DLP) : la destination synchronisée cloud (" + cloudProvider + ") est strictement interdite. Seuls un disque local interne non synchronisé ou un partage réseau SMB d'entreprise sont autorisés.");
                return false;
            }

            // 4. Blocage noyau Windows Cloud Filter (attributs Cloud Files / ReparseTag Cloud / liens symboliques & jonctions)
            string ancestorBlock;
            if (HasCloudFilterOrReparseAncestor(fullCandidate, out ancestorBlock))
            {
                blockReason = isEnglish
                    ? ("Blocked by enterprise security policy (DLP): destination is inside a protected or cloud-synced folder (" + ancestorBlock + "). Only standard internal local folders or corporate SMB network shares are allowed.")
                    : ("Bloqué par sécurité entreprise (DLP) : la destination se trouve dans un dossier synchronisé cloud ou une redirection (" + ancestorBlock + "). Seuls un dossier local interne standard ou un partage réseau SMB d'entreprise sont autorisés.");
                return false;
            }

            return true;
        }

        /// <summary>
        /// Supprime proprement (du plus profond vers la racine, compatible chemins longs \\?\)
        /// tous les sous-dossiers devenus totalement vides sous rootDir, ainsi que rootDir lui-même
        /// s'il devient totalement vide (jamais une racine de disque C:\ ou de partage \\srv\share).
        /// </summary>
        public static int RemoveEmptyDirectoriesBottomUp(string rootDir, bool removeRootIfEmpty)
        {
            if (string.IsNullOrWhiteSpace(rootDir)) return 0;
            string rootNorm = NormalizeRoot(rootDir);
            if (!NativeWin32.DirectoryExistsSafe(rootNorm)) return 0;

            var allDirs = new List<string>();
            var stack = new Stack<string>();
            stack.Push(rootNorm);
            while (stack.Count > 0)
            {
                string cur = stack.Pop();
                string baseP = cur.EndsWith("\\", StringComparison.Ordinal) ? cur : (cur + "\\");
                NativeWin32.WIN32_FIND_DATA fd;
                IntPtr h = NativeWin32.FindFirstFileExW(NativeWin32.ToLongPath(baseP) + "*", NativeWin32.FINDEX_INFO_LEVELS.FindExInfoBasic, out fd, NativeWin32.FINDEX_SEARCH_OPS.FindExSearchNameMatch, IntPtr.Zero, NativeWin32.FIND_FIRST_EX_LARGE_FETCH);
                if (h == NativeWin32.INVALID_HANDLE_VALUE) continue;
                try
                {
                    do
                    {
                        string name = fd.cFileName;
                        if (name == "." || name == "..") continue;
                        if ((fd.dwFileAttributes & NativeWin32.FILE_ATTRIBUTE_REPARSE_POINT) != 0) continue;
                        if ((fd.dwFileAttributes & NativeWin32.FILE_ATTRIBUTE_DIRECTORY) != 0)
                        {
                            string sub = baseP + name;
                            allDirs.Add(sub);
                            stack.Push(sub);
                        }
                    } while (NativeWin32.FindNextFileW(h, out fd));
                }
                finally { NativeWin32.FindClose(h); }
            }

            allDirs.Sort((a, b) => b.Length.CompareTo(a.Length));
            int removed = 0;
            for (int i = 0; i < allDirs.Count; i++)
            {
                if (NativeWin32.IsDirectoryEmptySafe(allDirs[i]))
                {
                    NativeWin32.RemoveDirectoryIfEmptySafe(allDirs[i]);
                    if (!NativeWin32.DirectoryExistsSafe(allDirs[i])) removed++;
                }
            }

            if (removeRootIfEmpty)
            {
                string pathRoot = NativeWin32.GetPathRootSafe(rootNorm).TrimEnd('\\');
                bool isDriveOrShareRoot = string.Equals(rootNorm.TrimEnd('\\'), pathRoot, StringComparison.OrdinalIgnoreCase);
                if (!isDriveOrShareRoot && NativeWin32.IsDirectoryEmptySafe(rootNorm))
                {
                    NativeWin32.RemoveDirectoryIfEmptySafe(rootNorm);
                    if (!NativeWin32.DirectoryExistsSafe(rootNorm)) removed++;
                }
            }
            return removed;
        }

        private sealed class RelFileEntry
        {
            public string RelPath;
            public string FullPath;
            public long SizeBytes;
            public DateTime CreationTime;
            public DateTime LastWriteTime;
        }

        public static bool IsArchiveRootMetadataFile(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return false;
            string n = fileName.Trim();
            if (n.StartsWith("index_miroir_", StringComparison.OrdinalIgnoreCase) &&
                (n.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)))
                return true;
            if (n.StartsWith("TreeGauge_Archive_Manifest_", StringComparison.OrdinalIgnoreCase) &&
                n.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                return true;
            if (n.StartsWith("TreeGauge_Archive_", StringComparison.OrdinalIgnoreCase) &&
                n.EndsWith("_INDEX.html", StringComparison.OrdinalIgnoreCase))
                return true;
            if (n.StartsWith("TreeGauge_Simulation_Miroir_", StringComparison.OrdinalIgnoreCase) &&
                n.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                return true;
            if (n.StartsWith("Restaurer_Archive_", StringComparison.OrdinalIgnoreCase) &&
                n.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
                return true;
            if (n.StartsWith("TreeGauge_Donnees_Archivees_", StringComparison.OrdinalIgnoreCase) &&
                n.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                return true;
            if (n.StartsWith("TreeGauge_Anomalies_Copie_", StringComparison.OrdinalIgnoreCase) &&
                n.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                return true;
            if (n.StartsWith("TreeGauge_Index_Azure_Archive_", StringComparison.OrdinalIgnoreCase) &&
                n.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }

        public static bool IsTempOrSystemNoiseFile(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return false;
            string n = fileName.Trim().ToLowerInvariant();
            if (n == "thumbs.db" || n == "ehthumbs.db" || n == "ehthumbs_vista.db" ||
                n == "desktop.ini" || n == ".ds_store" || n == "thumbs.db:encryptable")
                return true;
            if (n.StartsWith("~$", StringComparison.Ordinal)) return true;
            if (n.EndsWith(".tmp", StringComparison.Ordinal) ||
                n.EndsWith(".temp", StringComparison.Ordinal) ||
                n.EndsWith(".bak", StringComparison.Ordinal) ||
                n.EndsWith(".chk", StringComparison.Ordinal) ||
                n.EndsWith(".crdownload", StringComparison.Ordinal) ||
                n.EndsWith(".part", StringComparison.Ordinal))
                return true;
            return false;
        }

        public static string ComputeTimestampedBatchDir(string selectedTempParentDir, DateTime timestamp)
        {
            if (string.IsNullOrWhiteSpace(selectedTempParentDir)) return "";
            string parentNorm = NormalizeRoot(selectedTempParentDir);
            // Nom volontairement ultra-court (12 car. au lieu de 24) pour minimiser le risque de chemins > 255 car.
            string batchName = "A" + timestamp.ToString("yyMMdd_HHmm");
            return NativeWin32.CombinePathSafe(parentNorm, batchName);
        }

        public static string ComputeTimestampedArchiveFolderA(string sourceRoot, string selectedTempParentDir, DateTime timestamp)
        {
            string batchDir = ComputeTimestampedBatchDir(selectedTempParentDir, timestamp);
            if (string.IsNullOrWhiteSpace(batchDir)) return "";
            string p = (sourceRoot ?? "").Trim().Replace('/', '\\');
            // Pour une racine de lecteur (ex. D:\), utilise la lettre seule ("D" au lieu de "Disque_D") pour économiser 7 car.
            if (p.Length >= 2 && p[1] == ':' && (p.Length == 2 || (p.Length == 3 && p[2] == '\\')))
                return NativeWin32.CombinePathSafe(batchDir, char.ToUpperInvariant(p[0]).ToString());
            string folderA = ArchiveActionEngine.ExtractTopFolderName(sourceRoot);
            if (string.IsNullOrWhiteSpace(folderA)) return batchDir;
            return NativeWin32.CombinePathSafe(batchDir, folderA);
        }

        private static string NormalizeRoot(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            string p = path.Trim().Replace('/', '\\');
            if (p.Length < 245 && !p.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                try { p = Path.GetFullPath(p); } catch { }
            }
            if (p.Length == 3 && p[1] == ':' && p[2] == '\\') return p;
            return p.TrimEnd('\\');
        }

        public static bool ArePathsNestedOrEqual(string a, string b)
        {
            string na = NormalizeRoot(a);
            string nb = NormalizeRoot(b);
            if (string.IsNullOrEmpty(na) || string.IsNullOrEmpty(nb)) return false;
            if (string.Equals(na, nb, StringComparison.OrdinalIgnoreCase)) return true;
            string pa = na.EndsWith("\\", StringComparison.Ordinal) ? na : (na + "\\");
            string pb = nb.EndsWith("\\", StringComparison.Ordinal) ? nb : (nb + "\\");
            return nb.StartsWith(pa, StringComparison.OrdinalIgnoreCase) || na.StartsWith(pb, StringComparison.OrdinalIgnoreCase);
        }

        private static List<RelFileEntry> EnumerateArchiveFilesRelative(string level1Root, CancellationToken ct)
        {
            var list = new List<RelFileEntry>();
            string rootNorm = NormalizeRoot(level1Root);
            if (string.IsNullOrWhiteSpace(rootNorm) || !NativeWin32.DirectoryExistsSafe(rootNorm)) return list;

            var stack = new Stack<Tuple<string, string>>();
            stack.Push(Tuple.Create(rootNorm, ""));

            while (stack.Count > 0)
            {
                if (ct.IsCancellationRequested) break;
                var cur = stack.Pop();
                string dirFull = cur.Item1;
                string relPrefix = cur.Item2;
                bool isRootLevel = string.IsNullOrEmpty(relPrefix);

                string basePath = dirFull.EndsWith("\\", StringComparison.Ordinal) ? dirFull : (dirFull + "\\");
                string pattern = NativeWin32.ToLongPath(basePath) + "*";
                NativeWin32.WIN32_FIND_DATA fd;
                IntPtr h = NativeWin32.FindFirstFileExW(
                    pattern,
                    NativeWin32.FINDEX_INFO_LEVELS.FindExInfoBasic,
                    out fd,
                    NativeWin32.FINDEX_SEARCH_OPS.FindExSearchNameMatch,
                    IntPtr.Zero,
                    NativeWin32.FIND_FIRST_EX_LARGE_FETCH);
                if (h == NativeWin32.INVALID_HANDLE_VALUE) continue;
                try
                {
                    do
                    {
                        if (ct.IsCancellationRequested) break;
                        string name = fd.cFileName;
                        if (name == "." || name == "..") continue;
                        if ((fd.dwFileAttributes & NativeWin32.FILE_ATTRIBUTE_REPARSE_POINT) != 0 &&
                            !NativeWin32.IsCloudReparseTag(fd.dwReserved0))
                            continue;

                        string full = basePath + name;
                        string rel = isRootLevel ? name : (relPrefix + "\\" + name);
                        if ((fd.dwFileAttributes & NativeWin32.FILE_ATTRIBUTE_DIRECTORY) != 0)
                        {
                            stack.Push(Tuple.Create(full, rel));
                        }
                        else
                        {
                            if (isRootLevel && IsArchiveRootMetadataFile(name)) continue;
                            long len = (((long)fd.nFileSizeHigh) << 32) | (uint)fd.nFileSizeLow;
                            list.Add(new RelFileEntry
                            {
                                RelPath = rel,
                                FullPath = full,
                                SizeBytes = len,
                                CreationTime = NativeWin32.FileTimeToDateTime(fd.ftCreationTime),
                                LastWriteTime = NativeWin32.FileTimeToDateTime(fd.ftLastWriteTime)
                            });
                        }
                    } while (NativeWin32.FindNextFileW(h, out fd));
                }
                finally { NativeWin32.FindClose(h); }
            }

            return list;
        }

        private static bool IsReparsePointFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            uint attrs = NativeWin32.GetFileAttributesW(NativeWin32.ToLongPath(path));
            if (attrs == 0xFFFFFFFFu) return false;
            if ((attrs & NativeWin32.FILE_ATTRIBUTE_REPARSE_POINT) == 0) return false;
            // Autorise les fichiers Cloud OneDrive/SharePoint (tag cloud), bloque les symlinks/jonctions NTFS
            NativeWin32.WIN32_FIND_DATA fd;
            IntPtr h = NativeWin32.FindFirstFileExW(NativeWin32.ToLongPath(path), NativeWin32.FINDEX_INFO_LEVELS.FindExInfoBasic, out fd, NativeWin32.FINDEX_SEARCH_OPS.FindExSearchNameMatch, IntPtr.Zero, 0);
            if (h == NativeWin32.INVALID_HANDLE_VALUE) return true;
            try { return !NativeWin32.IsCloudReparseTag(fd.dwReserved0); }
            finally { NativeWin32.FindClose(h); }
        }

        private static string ComputeSha256HexSafe(string fullPath, byte[] buffer, CancellationToken ct)
        {
            using (var fs = NativeWin32.OpenReadStreamSafe(fullPath, buffer.Length))
            {
                if (fs == null) return null;
                using (var sha = SHA256.Create())
                {
                    int read;
                    while ((read = fs.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        sha.TransformBlock(buffer, 0, read, null, 0);
                    }
                    sha.TransformFinalBlock(new byte[0], 0, 0);
                    return BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                }
            }
        }

        private static int ComputeParallelWorkerCount()
        {
            int cores = Environment.ProcessorCount;
            if (cores <= 2) return 2;
            int half = cores / 2;
            if (half < 2) return 2;
            if (half > 6) return 6;
            return half;
        }

        public static MirrorVerifyJob StartStrictLevel1Verification(string sourceLevel1Root, string destLevel1Root, bool isEnglish)
        {
            return StartStrictLevel1Verification(sourceLevel1Root, destLevel1Root, isEnglish, null);
        }

        public static MirrorVerifyJob StartStrictLevel1Verification(
            string sourceLevel1Root,
            string destLevel1Root,
            bool isEnglish,
            Dictionary<string, CopiedFileSeal> precomputedSourceSeals)
        {
            var job = new MirrorVerifyJob();
            job._phaseLabel = isEnglish
                ? "Enumerating archived files from level-1 root..."
                : "Inventaire des fichiers archivés à partir du dossier de niveau 1...";
            job.TaskHandle = Task.Run(() => RunStrictLevel1VerificationCore(sourceLevel1Root, destLevel1Root, isEnglish, job, precomputedSourceSeals));
            return job;
        }

        private static MirrorVerifyResult RunStrictLevel1VerificationCore(
            string sourceLevel1Root,
            string destLevel1Root,
            bool isEnglish,
            MirrorVerifyJob job,
            Dictionary<string, CopiedFileSeal> precomputedSourceSeals)
        {
            string srcNorm = NormalizeRoot(sourceLevel1Root);
            string dstNorm = NormalizeRoot(destLevel1Root);

            if (string.IsNullOrWhiteSpace(srcNorm) || !NativeWin32.DirectoryExistsSafe(srcNorm))
                throw new DirectoryNotFoundException(isEnglish
                    ? ("Source folder not found: " + sourceLevel1Root)
                    : ("Dossier source introuvable : " + sourceLevel1Root));
            if (string.IsNullOrWhiteSpace(dstNorm) || !NativeWin32.DirectoryExistsSafe(dstNorm))
                throw new DirectoryNotFoundException(isEnglish
                    ? ("Archive destination folder not found: " + destLevel1Root)
                    : ("Dossier d'archive destination introuvable : " + destLevel1Root));
            if (ArePathsNestedOrEqual(srcNorm, dstNorm))
                throw new InvalidOperationException(isEnglish
                    ? "Source and archive destination folders cannot be identical or nested inside each other."
                    : "Le dossier source et le dossier d'archive destination ne peuvent pas être identiques ni imbriqués.");

            string srcLeaf = NativeWin32.GetFileNameSafeStr(srcNorm);
            string dstLeaf = NativeWin32.GetFileNameSafeStr(dstNorm);

            var res = new MirrorVerifyResult
            {
                SourceRoot = srcNorm,
                DestRoot = dstNorm,
                Level1NamesDiffer = !string.Equals(srcLeaf, dstLeaf, StringComparison.OrdinalIgnoreCase)
            };

            CancellationToken ct = job.Cts.Token;
            var destFiles = EnumerateArchiveFilesRelative(dstNorm, ct);
            if (ct.IsCancellationRequested) { res.WasCancelled = true; return res; }

            res.TotalDestFiles = destFiles.Count;
            Volatile.Write(ref job._totalFiles, destFiles.Count);
            long totalB = 0;
            for (int i = 0; i < destFiles.Count; i++) totalB += destFiles[i].SizeBytes;
            Interlocked.Exchange(ref job._totalBytes, totalB);

            int workers = ComputeParallelWorkerCount();
            job._phaseLabel = isEnglish
                ? "Strict SHA-256 verification..."
                : "Vérification stricte SHA-256...";

            var resLock = new object();
            var po = new ParallelOptions
            {
                MaxDegreeOfParallelism = workers,
                CancellationToken = ct
            };

            try
            {
                Parallel.ForEach(
                    destFiles,
                    po,
                    delegate { return new byte[524288]; },
                    delegate(RelFileEntry entry, ParallelLoopState state, byte[] workerBuf)
                    {
                        if (ct.IsCancellationRequested) { state.Stop(); return workerBuf; }
                        ThreadPriority prevPrio = ThreadPriority.Normal;
                        bool lowered = false;
                        try
                        {
                            prevPrio = Thread.CurrentThread.Priority;
                            if (prevPrio > ThreadPriority.BelowNormal)
                            {
                                Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                                lowered = true;
                            }
                        }
                        catch { }

                        try
                        {
                            job._currentFile = entry.RelPath;
                            string srcPath = NativeWin32.CombinePathSafe(srcNorm, entry.RelPath);
                            try
                            {
                                if (!NativeWin32.FileExistsSafe(srcPath))
                                {
                                    lock (resLock)
                                    {
                                        res.MissingInSourceCount++;
                                        res.Anomalies.Add(new MirrorVerifyAnomaly
                                        {
                                            RelPath = entry.RelPath,
                                            SourcePath = srcPath,
                                            DestPath = entry.FullPath,
                                            Reason = isEnglish ? "Missing in source folder" : "Absent du dossier source"
                                        });
                                    }
                                }
                                else if (IsReparsePointFile(srcPath))
                                {
                                    lock (resLock)
                                    {
                                        res.ReadErrorCount++;
                                        res.Anomalies.Add(new MirrorVerifyAnomaly
                                        {
                                            RelPath = entry.RelPath,
                                            SourcePath = srcPath,
                                            DestPath = entry.FullPath,
                                            Reason = isEnglish ? "Blocked: symbolic link / reparse point at source" : "Bloqué : lien symbolique / ReparsePoint à la source"
                                        });
                                    }
                                }
                                else
                                {
                                    long srcLen; DateTime sc, sw;
                                    if (!NativeWin32.TryGetFileMetaSafe(srcPath, out srcLen, out sc, out sw))
                                    {
                                        lock (resLock)
                                        {
                                            res.ReadErrorCount++;
                                            res.Anomalies.Add(new MirrorVerifyAnomaly
                                            {
                                                RelPath = entry.RelPath,
                                                SourcePath = srcPath,
                                                DestPath = entry.FullPath,
                                                Reason = isEnglish ? "Unable to read source metadata" : "Impossible de lire les métadonnées à la source"
                                            });
                                        }
                                    }
                                    else if (srcLen != entry.SizeBytes)
                                    {
                                        lock (resLock)
                                        {
                                            res.SizeMismatchCount++;
                                            res.Anomalies.Add(new MirrorVerifyAnomaly
                                            {
                                                RelPath = entry.RelPath,
                                                SourcePath = srcPath,
                                                DestPath = entry.FullPath,
                                                Reason = isEnglish
                                                    ? ("Size mismatch (source=" + srcLen + " B vs archive=" + entry.SizeBytes + " B)")
                                                    : ("Taille différente (source=" + srcLen + " o vs archive=" + entry.SizeBytes + " o)")
                                            });
                                        }
                                    }
                                    else
                                    {
                                        string hSrc = null;
                                        CopiedFileSeal seal;
                                        if (precomputedSourceSeals != null &&
                                            precomputedSourceSeals.TryGetValue(entry.RelPath, out seal) &&
                                            seal != null &&
                                            !string.IsNullOrEmpty(seal.Sha256Hex) &&
                                            seal.Sha256Hex.Length == 64 &&
                                            seal.SizeBytes == srcLen &&
                                            seal.LastWriteUtcTicks != 0L &&
                                            sw > DateTime.MinValue &&
                                            sw.ToUniversalTime().Ticks == seal.LastWriteUtcTicks)
                                        {
                                            // Source inchangée depuis la copie scellée à l'étape 3 : évite la double lecture inutile de la source
                                            hSrc = seal.Sha256Hex;
                                        }
                                        else
                                        {
                                            hSrc = ComputeSha256HexSafe(srcPath, workerBuf, ct);
                                        }

                                        string hDst = ComputeSha256HexSafe(entry.FullPath, workerBuf, ct);
                                        if (string.IsNullOrEmpty(hSrc) || string.IsNullOrEmpty(hDst))
                                        {
                                            lock (resLock)
                                            {
                                                res.ReadErrorCount++;
                                                res.Anomalies.Add(new MirrorVerifyAnomaly
                                                {
                                                    RelPath = entry.RelPath,
                                                    SourcePath = srcPath,
                                                    DestPath = entry.FullPath,
                                                    Reason = isEnglish ? "Read error during SHA-256 hash" : "Erreur de lecture lors du calcul SHA-256"
                                                });
                                            }
                                        }
                                        else if (!string.Equals(hSrc, hDst, StringComparison.OrdinalIgnoreCase))
                                        {
                                            lock (resLock)
                                            {
                                                res.HashMismatchCount++;
                                                res.Anomalies.Add(new MirrorVerifyAnomaly
                                                {
                                                    RelPath = entry.RelPath,
                                                    SourcePath = srcPath,
                                                    DestPath = entry.FullPath,
                                                    Reason = isEnglish ? "SHA-256 content mismatch" : "Contenu différent (empreinte SHA-256 divergente)"
                                                });
                                            }
                                        }
                                        else
                                        {
                                            lock (resLock)
                                            {
                                                res.VerifiedIdenticalCount++;
                                                res.VerifiedBytes += entry.SizeBytes;
                                                res.VerifiedPairs.Add(new MirrorVerifiedFilePair
                                                {
                                                    RelPath = entry.RelPath,
                                                    SourcePath = srcPath,
                                                    DestPath = entry.FullPath,
                                                    SizeBytes = entry.SizeBytes,
                                                    Sha256Hex = hDst
                                                });
                                            }
                                        }
                                    }
                                }
                            }
                            catch (OperationCanceledException)
                            {
                                lock (resLock) { res.WasCancelled = true; }
                                state.Stop();
                            }
                            catch (Exception ex)
                            {
                                lock (resLock)
                                {
                                    res.ReadErrorCount++;
                                    res.Anomalies.Add(new MirrorVerifyAnomaly
                                    {
                                        RelPath = entry.RelPath,
                                        SourcePath = srcPath,
                                        DestPath = entry.FullPath,
                                        Reason = ex.Message
                                    });
                                }
                            }

                            Interlocked.Increment(ref job._processedFiles);
                            Interlocked.Add(ref job._processedBytes, entry.SizeBytes);
                        }
                        finally
                        {
                            if (lowered) { try { Thread.CurrentThread.Priority = prevPrio; } catch { } }
                        }
                        return workerBuf;
                    },
                    delegate(byte[] unused) { });
            }
            catch (OperationCanceledException)
            {
                res.WasCancelled = true;
            }
            if (ct.IsCancellationRequested) res.WasCancelled = true;

            job._phaseLabel = res.WasCancelled
                ? (isEnglish ? "Verification cancelled" : "Vérification interrompue")
                : (isEnglish ? "Strict verification complete" : "Vérification stricte terminée");
            return res;
        }

        public static MirrorRestoreJob StartCopyOnlyRestore(
            string archiveLevel1Root,
            string restoreTargetLevel1Root,
            bool overwriteIfDifferent,
            bool isEnglish)
        {
            var job = new MirrorRestoreJob();
            job._phaseLabel = isEnglish
                ? "Scanning archive folder (copy-only restore)..."
                : "Analyse du dossier d'archive (restauration par copie uniquement)...";
            job.TaskHandle = Task.Run(() => RunCopyOnlyRestoreCore(archiveLevel1Root, restoreTargetLevel1Root, overwriteIfDifferent, isEnglish, job));
            return job;
        }

        private static MirrorRestoreResult RunCopyOnlyRestoreCore(
            string archiveLevel1Root,
            string restoreTargetLevel1Root,
            bool overwriteIfDifferent,
            bool isEnglish,
            MirrorRestoreJob job)
        {
            string archNorm = NormalizeRoot(archiveLevel1Root);
            string dstNorm = NormalizeRoot(restoreTargetLevel1Root);

            if (string.IsNullOrWhiteSpace(archNorm) || !NativeWin32.DirectoryExistsSafe(archNorm))
                throw new DirectoryNotFoundException(isEnglish
                    ? ("Archive folder not found: " + archiveLevel1Root)
                    : ("Dossier d'archive introuvable : " + archiveLevel1Root));
            if (string.IsNullOrWhiteSpace(dstNorm))
                throw new InvalidOperationException(isEnglish
                    ? "Select a restore target folder."
                    : "Sélectionnez un dossier de destination pour la restauration.");
            if (ArePathsNestedOrEqual(archNorm, dstNorm))
                throw new InvalidOperationException(isEnglish
                    ? "Restore target cannot be the same as or nested inside the archive folder."
                    : "Le dossier de restauration ne peut pas être identique ni imbriqué dans le dossier d'archive.");

            NativeWin32.CreateDirectoryRecursiveSafe(dstNorm);

            var res = new MirrorRestoreResult
            {
                ArchiveRoot = archNorm,
                TargetRoot = dstNorm
            };

            CancellationToken ct = job.Cts.Token;
            var archFiles = EnumerateArchiveFilesRelative(archNorm, ct);
            if (ct.IsCancellationRequested) { res.WasCancelled = true; return res; }

            res.TotalArchiveFiles = archFiles.Count;
            Volatile.Write(ref job._totalFiles, archFiles.Count);
            long totalB = 0;
            for (int i = 0; i < archFiles.Count; i++) totalB += archFiles[i].SizeBytes;
            Interlocked.Exchange(ref job._totalBytes, totalB);

            job._phaseLabel = isEnglish
                ? "Restoring archived files (copy only — archive stays intact)..."
                : "Restauration par copie uniquement (l'archive reste 100 % intacte)...";

            byte[] copyBuf = new byte[131072];
            byte[] hashBufA = new byte[65536];
            byte[] hashBufB = new byte[65536];

            for (int i = 0; i < archFiles.Count; i++)
            {
                if (ct.IsCancellationRequested) { res.WasCancelled = true; break; }
                var entry = archFiles[i];
                job._currentFile = entry.RelPath;

                string targetPath = NativeWin32.CombinePathSafe(dstNorm, entry.RelPath);
                try
                {
                    bool existsAtTarget = NativeWin32.FileExistsSafe(targetPath);
                    if (existsAtTarget)
                    {
                        if (!overwriteIfDifferent)
                        {
                            res.SkippedExistingCount++;
                            Interlocked.Increment(ref job._processedFiles);
                            Interlocked.Add(ref job._processedBytes, entry.SizeBytes);
                            continue;
                        }
                        long tLen; DateTime tc, tw;
                        if (NativeWin32.TryGetFileMetaSafe(targetPath, out tLen, out tc, out tw) && tLen == entry.SizeBytes)
                        {
                            string ha = ComputeSha256HexSafe(entry.FullPath, hashBufA, ct);
                            string hb = ComputeSha256HexSafe(targetPath, hashBufB, ct);
                            if (!string.IsNullOrEmpty(ha) && string.Equals(ha, hb, StringComparison.OrdinalIgnoreCase))
                            {
                                res.SkippedExistingCount++;
                                Interlocked.Increment(ref job._processedFiles);
                                Interlocked.Add(ref job._processedBytes, entry.SizeBytes);
                                continue;
                            }
                        }
                        if (IsReparsePointFile(targetPath))
                            throw new IOException(isEnglish ? "Blocked: symbolic link at restore target" : "Bloqué : lien symbolique sur la cible de restauration");
                    }

                    string parentDir = NativeWin32.GetParentPathSafe(targetPath);
                    if (!string.IsNullOrWhiteSpace(parentDir))
                        NativeWin32.CreateDirectoryRecursiveSafe(parentDir);

                    // Copie sécurisée en streaming (compatible chemins longs \\?\), sans JAMAIS supprimer ni déplacer dans l'archive
                    string tempOut = existsAtTarget ? (targetPath + ".tg_restore_tmp") : targetPath;
                    if (existsAtTarget && NativeWin32.FileExistsSafe(tempOut))
                        NativeWin32.DeleteFileSafe(tempOut);

                    using (var inFs = NativeWin32.OpenReadStreamSafe(entry.FullPath, copyBuf.Length))
                    {
                        if (inFs == null) throw new IOException("Impossible d'ouvrir le fichier d'archive : " + entry.FullPath);
                        using (var outFs = NativeWin32.OpenWriteStreamSafe(tempOut, copyBuf.Length))
                        {
                            int r;
                            while ((r = inFs.Read(copyBuf, 0, copyBuf.Length)) > 0)
                            {
                                ct.ThrowIfCancellationRequested();
                                outFs.Write(copyBuf, 0, r);
                            }
                            outFs.Flush();
                        }
                    }

                    long copiedLen; DateTime cc, cw;
                    if (!NativeWin32.TryGetFileMetaSafe(tempOut, out copiedLen, out cc, out cw) || copiedLen != entry.SizeBytes)
                    {
                        try { NativeWin32.DeleteFileSafe(tempOut); } catch { }
                        throw new IOException(isEnglish ? "Size verification failed after restore copy" : "Échec de vérification de taille après copie de restauration");
                    }

                    if (existsAtTarget)
                    {
                        NativeWin32.DeleteFileSafe(targetPath);
                        if (!NativeWin32.MoveFileSafe(tempOut, targetPath))
                            throw new IOException("Impossible de finaliser le remplacement du fichier restauré : " + targetPath);
                    }

                    NativeWin32.SetFileTimesSafe(targetPath, entry.CreationTime, entry.LastWriteTime);
                    res.RestoredCount++;
                    res.RestoredBytes += entry.SizeBytes;
                }
                catch (OperationCanceledException)
                {
                    res.WasCancelled = true;
                    break;
                }
                catch (Exception ex)
                {
                    res.ErrorCount++;
                    if (res.Errors.Count < 200)
                        res.Errors.Add(entry.RelPath + " : " + ex.Message);
                }

                Interlocked.Increment(ref job._processedFiles);
                Interlocked.Add(ref job._processedBytes, entry.SizeBytes);
            }

            job._phaseLabel = res.WasCancelled
                ? (isEnglish ? "Restore cancelled" : "Restauration interrompue")
                : (isEnglish ? "Copy-only restore complete" : "Restauration par copie terminée");
            return res;
        }

        private static List<string> SplitCsvSemicolonLine(string line)
        {
            var fields = new List<string>();
            if (line == null) return fields;
            var cur = new System.Text.StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (inQuotes)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { cur.Append('"'); i++; }
                        else inQuotes = false;
                    }
                    else cur.Append(ch);
                }
                else
                {
                    if (ch == '"') inQuotes = true;
                    else if (ch == ';') { fields.Add(cur.ToString()); cur.Length = 0; }
                    else cur.Append(ch);
                }
            }
            fields.Add(cur.ToString());
            return fields;
        }

        private static string UnsanitizeCsvPath(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string s = raw.Trim();
            if (s.Length > 1 && s[0] == '\'' && (s[1] == '=' || s[1] == '+' || s[1] == '-' || s[1] == '@'))
                s = s.Substring(1);
            return s;
        }

        private static string ComputeCommonParentDir(List<string> filePaths)
        {
            if (filePaths == null || filePaths.Count == 0) return "";
            string common = NativeWin32.GetParentPathSafe(filePaths[0]).TrimEnd('\\');
            for (int i = 1; i < filePaths.Count && !string.IsNullOrEmpty(common); i++)
            {
                string dir = NativeWin32.GetParentPathSafe(filePaths[i]).TrimEnd('\\');
                while (!string.IsNullOrEmpty(common))
                {
                    if (string.Equals(dir, common, StringComparison.OrdinalIgnoreCase) ||
                        dir.StartsWith(common + "\\", StringComparison.OrdinalIgnoreCase))
                        break;
                    string parent = NativeWin32.GetParentPathSafe(common).TrimEnd('\\');
                    if (string.Equals(parent, common, StringComparison.OrdinalIgnoreCase)) { common = ""; break; }
                    common = parent;
                }
            }
            return common;
        }

        public static ManifestRestorePlan ParseMirrorManifestCsv(string manifestCsvPath, bool isEnglish)
        {
            if (string.IsNullOrWhiteSpace(manifestCsvPath) || !NativeWin32.FileExistsSafe(manifestCsvPath))
                throw new FileNotFoundException(isEnglish
                    ? ("Manifest CSV file not found: " + manifestCsvPath)
                    : ("Fichier manifeste CSV introuvable : " + manifestCsvPath));

            string fullManifest = manifestCsvPath.Trim();
            if (fullManifest.Length < 250) { try { fullManifest = Path.GetFullPath(fullManifest); } catch { } }
            string manifestDir = NativeWin32.GetParentPathSafe(fullManifest).TrimEnd('\\');

            string[] lines = File.ReadAllLines(fullManifest, System.Text.Encoding.UTF8);
            if (lines.Length < 2)
                throw new InvalidDataException(isEnglish ? "The selected CSV manifest contains no entries." : "Le fichier manifeste CSV sélectionné ne contient aucune entrée.");

            var header = SplitCsvSemicolonLine(lines[0].TrimStart('\uFEFF'));
            int idxOrig = -1, idxArch = -1, idxSize = -1, idxStat = -1, idxSha = -1;
            for (int c = 0; c < header.Count; c++)
            {
                string h = (header[c] ?? "").Trim();
                if (string.Equals(h, "CheminOrigine", StringComparison.OrdinalIgnoreCase) || string.Equals(h, "OriginalPath", StringComparison.OrdinalIgnoreCase)) idxOrig = c;
                else if (string.Equals(h, "CheminArchive", StringComparison.OrdinalIgnoreCase) || string.Equals(h, "CheminArchiveMiroir", StringComparison.OrdinalIgnoreCase) || string.Equals(h, "ArchivePath", StringComparison.OrdinalIgnoreCase)) idxArch = c;
                else if (string.Equals(h, "TailleOctets", StringComparison.OrdinalIgnoreCase) || string.Equals(h, "SizeBytes", StringComparison.OrdinalIgnoreCase)) idxSize = c;
                else if (string.Equals(h, "Sha256Origine", StringComparison.OrdinalIgnoreCase) || string.Equals(h, "OriginalSha256", StringComparison.OrdinalIgnoreCase) || string.Equals(h, "SHA256", StringComparison.OrdinalIgnoreCase)) idxSha = c;
                else if (string.Equals(h, "Statut", StringComparison.OrdinalIgnoreCase) || string.Equals(h, "Status", StringComparison.OrdinalIgnoreCase)) idxStat = c;
            }
            if (idxOrig < 0 || idxArch < 0)
                throw new InvalidDataException(isEnglish
                    ? "Invalid TreeGauge CSV manifest: required columns 'CheminOrigine' and 'CheminArchive' not found."
                    : "Manifeste CSV TreeGauge invalide : colonnes 'CheminOrigine' et 'CheminArchive' introuvables.");

            var rawEntries = new List<ManifestRestoreEntry>();
            var origPaths = new List<string>();
            var archPaths = new List<string>();
            int sealedShaCount = 0;

            for (int i = 1; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                var cols = SplitCsvSemicolonLine(lines[i]);
                if (cols.Count <= Math.Max(idxOrig, idxArch)) continue;
                if (idxStat >= 0 && idxStat < cols.Count)
                {
                    string st = (cols[idxStat] ?? "").Trim();
                    if (!string.IsNullOrEmpty(st) && !string.Equals(st, "OK", StringComparison.OrdinalIgnoreCase))
                        continue;
                }
                string orig = UnsanitizeCsvPath(cols[idxOrig]);
                string arch = UnsanitizeCsvPath(cols[idxArch]);
                if (string.IsNullOrWhiteSpace(orig) || string.IsNullOrWhiteSpace(arch)) continue;
                long sz = 0;
                if (idxSize >= 0 && idxSize < cols.Count) long.TryParse((cols[idxSize] ?? "").Trim(), out sz);
                string expSha = "";
                if (idxSha >= 0 && idxSha < cols.Count)
                {
                    string candidateSha = UnsanitizeCsvPath(cols[idxSha]).Trim().ToLowerInvariant();
                    if (candidateSha.Length == 64) { expSha = candidateSha; sealedShaCount++; }
                }

                rawEntries.Add(new ManifestRestoreEntry { OriginalPath = orig, ArchivePath = arch, SizeBytes = sz, ExpectedSha256 = expSha });
                origPaths.Add(orig);
                archPaths.Add(arch);
            }

            if (rawEntries.Count == 0)
                throw new InvalidDataException(isEnglish
                    ? "No successfully archived entry (Statut=OK) found in this CSV manifest."
                    : "Aucune entrée archivée avec succès (Statut=OK) trouvée dans ce manifeste CSV.");

            string commonOrig = ComputeCommonParentDir(origPaths);
            string commonArch = ComputeCommonParentDir(archPaths);
            string manifestLeaf = NativeWin32.GetFileNameSafeStr(manifestDir);

            // Aligne commonOrig sur le dossier de niveau 1 (ex. ...\Nintendo) si le manifeste se trouve dans ...\Archives\Nintendo
            if (!string.IsNullOrWhiteSpace(manifestLeaf) && !string.IsNullOrWhiteSpace(commonOrig))
            {
                string cur = commonOrig;
                while (!string.IsNullOrEmpty(cur))
                {
                    string lf = NativeWin32.GetFileNameSafeStr(cur);
                    if (string.Equals(lf, manifestLeaf, StringComparison.OrdinalIgnoreCase)) { commonOrig = cur; break; }
                    string p = NativeWin32.GetParentPathSafe(cur).TrimEnd('\\');
                    if (string.Equals(p, cur, StringComparison.OrdinalIgnoreCase)) break;
                    cur = p;
                }
            }

            string rootFolderName = ArchiveActionEngine.ExtractTopFolderName(!string.IsNullOrWhiteSpace(commonOrig) ? commonOrig : manifestDir);
            string origPrefix = string.IsNullOrEmpty(commonOrig) ? "" : (commonOrig.TrimEnd('\\') + "\\");
            string archPrefix = string.IsNullOrEmpty(commonArch) ? "" : (commonArch.TrimEnd('\\') + "\\");

            long totalB = 0;
            for (int i = 0; i < rawEntries.Count; i++)
            {
                var e = rawEntries[i];
                string rel = "";
                if (!string.IsNullOrEmpty(origPrefix) && e.OriginalPath.StartsWith(origPrefix, StringComparison.OrdinalIgnoreCase))
                    rel = e.OriginalPath.Substring(origPrefix.Length);
                else if (!string.IsNullOrEmpty(archPrefix) && e.ArchivePath.StartsWith(archPrefix, StringComparison.OrdinalIgnoreCase))
                    rel = e.ArchivePath.Substring(archPrefix.Length);
                else
                    rel = NativeWin32.GetFileNameSafeStr(e.OriginalPath);
                e.RelPathBelowRoot = rel.TrimStart('\\');

                // Résout l'archive déplacée/renommée : vérifie le chemin relatif à côté du manifeste CSV si CheminArchive d'origine n'existe plus
                if (!NativeWin32.FileExistsSafe(e.ArchivePath))
                {
                    string alt1 = NativeWin32.CombinePathSafe(manifestDir, e.RelPathBelowRoot);
                    if (NativeWin32.FileExistsSafe(alt1)) e.ArchivePath = alt1;
                    else if (!string.IsNullOrEmpty(archPrefix) && e.ArchivePath.StartsWith(archPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        string alt2 = NativeWin32.CombinePathSafe(manifestDir, e.ArchivePath.Substring(archPrefix.Length));
                        if (NativeWin32.FileExistsSafe(alt2)) e.ArchivePath = alt2;
                    }
                }
                totalB += e.SizeBytes;
            }

            return new ManifestRestorePlan
            {
                ManifestPath = fullManifest,
                ManifestDir = manifestDir,
                CommonOriginalRoot = commonOrig,
                CommonArchiveRoot = commonArch,
                RootFolderName = rootFolderName,
                TotalFiles = rawEntries.Count,
                TotalBytes = totalB,
                SealedSha256Count = sealedShaCount,
                Entries = rawEntries
            };
        }

        public static MirrorRestoreJob StartCopyOnlyRestoreFromManifest(
            ManifestRestorePlan plan,
            string selectedRestoreDestDir,
            bool restoreToOriginalPaths,
            bool overwriteIfDifferent,
            bool isEnglish)
        {
            return StartCopyOnlyRestoreFromManifest(plan, selectedRestoreDestDir, restoreToOriginalPaths, overwriteIfDifferent, isEnglish, null);
        }

        public static MirrorRestoreJob StartCopyOnlyRestoreFromManifest(
            ManifestRestorePlan plan,
            string selectedRestoreDestDir,
            bool restoreToOriginalPaths,
            bool overwriteIfDifferent,
            bool isEnglish,
            FileConflictResolver conflictResolver)
        {
            var job = new MirrorRestoreJob();
            job._phaseLabel = isEnglish
                ? "Preparing copy-only restore from CSV manifest..."
                : "Préparation de la restauration par copie depuis le manifeste CSV...";
            job.TaskHandle = Task.Run(() => RunCopyOnlyRestoreFromManifestCore(plan, selectedRestoreDestDir, restoreToOriginalPaths, overwriteIfDifferent, isEnglish, conflictResolver, job));
            return job;
        }

        private static MirrorRestoreResult RunCopyOnlyRestoreFromManifestCore(
            ManifestRestorePlan plan,
            string selectedRestoreDestDir,
            bool restoreToOriginalPaths,
            bool overwriteIfDifferent,
            bool isEnglish,
            FileConflictResolver conflictResolver,
            MirrorRestoreJob job)
        {
            if (plan == null || plan.Entries == null || plan.Entries.Count == 0)
                throw new InvalidOperationException(isEnglish ? "Empty manifest plan." : "Plan de manifeste vide.");

            string destPolicyErr;
            if (!ValidateEnterpriseStorageDestination(selectedRestoreDestDir, isEnglish, out destPolicyErr) && !restoreToOriginalPaths)
                throw new InvalidOperationException(destPolicyErr);
            if (restoreToOriginalPaths && !ValidateEnterpriseStorageDestination(plan.CommonOriginalRoot, isEnglish, out destPolicyErr))
                throw new InvalidOperationException(destPolicyErr);

            string effectiveTargetRoot = restoreToOriginalPaths
                ? plan.CommonOriginalRoot
                : ArchiveActionEngine.ComputeMirrorEffectiveDestRoot(
                    !string.IsNullOrWhiteSpace(plan.CommonOriginalRoot) ? plan.CommonOriginalRoot : plan.ManifestDir,
                    selectedRestoreDestDir);

            if (string.IsNullOrWhiteSpace(effectiveTargetRoot))
                throw new InvalidOperationException(isEnglish ? "Select a restore target folder." : "Sélectionnez un dossier de destination pour la restauration.");

            if (ArePathsNestedOrEqual(plan.ManifestDir, effectiveTargetRoot))
                throw new InvalidOperationException(isEnglish
                    ? "Restore destination cannot be identical to or nested inside the archive folder."
                    : "Le dossier de restauration ne peut pas être identique ni imbriqué dans le dossier d'archive.");

            NativeWin32.CreateDirectoryRecursiveSafe(effectiveTargetRoot);

            var res = new MirrorRestoreResult
            {
                ArchiveRoot = plan.ManifestDir,
                TargetRoot = effectiveTargetRoot,
                TotalArchiveFiles = plan.Entries.Count
            };

            Volatile.Write(ref job._totalFiles, plan.Entries.Count);
            Interlocked.Exchange(ref job._totalBytes, plan.TotalBytes);

            job._phaseLabel = isEnglish
                ? "Restoring from manifest (copy only — archive stays intact)..."
                : "Restauration depuis le manifeste (copie uniquement — archive intacte)...";

            CancellationToken ct = job.Cts.Token;
            byte[] copyBuf = new byte[131072];
            byte[] hashBufA = new byte[65536];
            byte[] hashBufB = new byte[65536];
            int stickyConflict = 0; // 0 = Ask, 1 = SkipAll, 2 = OverwriteAll

            for (int i = 0; i < plan.Entries.Count; i++)
            {
                if (ct.IsCancellationRequested) { res.WasCancelled = true; break; }
                var entry = plan.Entries[i];
                job._currentFile = entry.RelPathBelowRoot;

                string targetPath = restoreToOriginalPaths
                    ? entry.OriginalPath
                    : NativeWin32.CombinePathSafe(effectiveTargetRoot, entry.RelPathBelowRoot);

                try
                {
                    if (!NativeWin32.FileExistsSafe(entry.ArchivePath))
                        throw new FileNotFoundException(isEnglish ? ("Archived file not found: " + entry.ArchivePath) : ("Fichier archivé introuvable : " + entry.ArchivePath));

                    long srcLen; DateTime srcCre, srcMod;
                    if (!NativeWin32.TryGetFileMetaSafe(entry.ArchivePath, out srcLen, out srcCre, out srcMod))
                        srcLen = entry.SizeBytes;

                    bool existsAtTarget = NativeWin32.FileExistsSafe(targetPath);
                    if (existsAtTarget)
                    {
                        if (conflictResolver != null)
                        {
                            bool doSkip = false;
                            if (stickyConflict == 1) doSkip = true;
                            else if (stickyConflict == 0)
                            {
                                long tLen = 0; DateTime tc = DateTime.MinValue, tw = DateTime.MinValue;
                                NativeWin32.TryGetFileMetaSafe(targetPath, out tLen, out tc, out tw);
                                string prevPhase = job._phaseLabel;
                                job._phaseLabel = isEnglish
                                    ? "Waiting for your choice (file already exists at destination)..."
                                    : "En attente de décision (fichier déjà présent à destination)...";
                                FileConflictChoice choice = conflictResolver(new FileConflictInfo
                                {
                                    SourcePath = entry.ArchivePath,
                                    DestPath = targetPath,
                                    SourceSize = srcLen,
                                    SourceModified = srcMod,
                                    DestSize = tLen,
                                    DestModified = tw,
                                    IsRestoreOperation = true
                                });
                                job._phaseLabel = prevPhase;
                                if (choice == FileConflictChoice.Cancel) { res.WasCancelled = true; break; }
                                if (choice == FileConflictChoice.SkipAll) { stickyConflict = 1; doSkip = true; }
                                else if (choice == FileConflictChoice.Skip) { doSkip = true; }
                                else if (choice == FileConflictChoice.OverwriteAll) { stickyConflict = 2; }
                            }
                            if (doSkip)
                            {
                                res.SkippedExistingCount++;
                                Interlocked.Increment(ref job._processedFiles);
                                Interlocked.Add(ref job._processedBytes, srcLen);
                                continue;
                            }
                        }
                        else if (!overwriteIfDifferent)
                        {
                            res.SkippedExistingCount++;
                            Interlocked.Increment(ref job._processedFiles);
                            Interlocked.Add(ref job._processedBytes, srcLen);
                            continue;
                        }
                        else
                        {
                            long tLen; DateTime tc, tw;
                            if (NativeWin32.TryGetFileMetaSafe(targetPath, out tLen, out tc, out tw) && tLen == srcLen)
                            {
                                string ha = ComputeSha256HexSafe(entry.ArchivePath, hashBufA, ct);
                                string hb = ComputeSha256HexSafe(targetPath, hashBufB, ct);
                                if (!string.IsNullOrEmpty(ha) && string.Equals(ha, hb, StringComparison.OrdinalIgnoreCase))
                                {
                                    res.SkippedExistingCount++;
                                    Interlocked.Increment(ref job._processedFiles);
                                    Interlocked.Add(ref job._processedBytes, srcLen);
                                    continue;
                                }
                            }
                        }
                        if (IsReparsePointFile(targetPath))
                            throw new IOException(isEnglish ? "Blocked: symbolic link at restore target" : "Bloqué : lien symbolique sur la cible de restauration");
                    }

                    string parentDir = NativeWin32.GetParentPathSafe(targetPath);
                    if (!string.IsNullOrWhiteSpace(parentDir))
                        NativeWin32.CreateDirectoryRecursiveSafe(parentDir);

                    string tempOut = existsAtTarget ? (targetPath + ".tg_restore_tmp") : targetPath;
                    if (existsAtTarget && NativeWin32.FileExistsSafe(tempOut))
                        NativeWin32.DeleteFileSafe(tempOut);

                    using (var inFs = NativeWin32.OpenReadStreamSafe(entry.ArchivePath, copyBuf.Length))
                    {
                        if (inFs == null) throw new IOException("Impossible d'ouvrir le fichier d'archive : " + entry.ArchivePath);
                        using (var outFs = NativeWin32.OpenWriteStreamSafe(tempOut, copyBuf.Length))
                        {
                            int r;
                            while ((r = inFs.Read(copyBuf, 0, copyBuf.Length)) > 0)
                            {
                                ct.ThrowIfCancellationRequested();
                                outFs.Write(copyBuf, 0, r);
                            }
                            outFs.Flush();
                        }
                    }

                    long copiedLen; DateTime cc, cw;
                    if (!NativeWin32.TryGetFileMetaSafe(tempOut, out copiedLen, out cc, out cw) || copiedLen != srcLen)
                    {
                        try { NativeWin32.DeleteFileSafe(tempOut); } catch { }
                        throw new IOException(isEnglish ? "Size verification failed after restore copy" : "Échec de vérification de taille après copie de restauration");
                    }

                    if (existsAtTarget)
                    {
                        NativeWin32.DeleteFileSafe(targetPath);
                        if (!NativeWin32.MoveFileSafe(tempOut, targetPath))
                            throw new IOException("Impossible de finaliser le remplacement du fichier restauré : " + targetPath);
                    }

                    NativeWin32.SetFileTimesSafe(targetPath, srcCre, srcMod);
                    res.RestoredCount++;
                    res.RestoredBytes += srcLen;
                }
                catch (OperationCanceledException)
                {
                    res.WasCancelled = true;
                    break;
                }
                catch (Exception ex)
                {
                    res.ErrorCount++;
                    if (res.Errors.Count < 200)
                        res.Errors.Add(entry.RelPathBelowRoot + " : " + ex.Message);
                }

                Interlocked.Increment(ref job._processedFiles);
                Interlocked.Add(ref job._processedBytes, entry.SizeBytes);
            }

            job._phaseLabel = res.WasCancelled
                ? (isEnglish ? "Restore cancelled" : "Restauration interrompue")
                : (isEnglish ? "Copy-only restore complete" : "Restauration par copie terminée");
            return res;
        }

        private static string CsvQuoteSafe(string val)
        {
            string s = (val ?? "").Replace('\r', ' ').Replace('\n', ' ');
            if (s.Length > 0 && (s[0] == '=' || s[0] == '+' || s[0] == '-' || s[0] == '@' || s[0] == '\t'))
                s = "'" + s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }

        public static GuidedArchivePreview BuildGuidedArchivePreview(
            FolderNode rootNode,
            int inactiveMonths,
            bool useAccessDate,
            bool skipTempSystemFiles,
            bool isEnglish)
        {
            DateTime cutoff = inactiveMonths > 0 ? DateTime.Now.AddMonths(-inactiveMonths) : DateTime.MaxValue;
            var prev = new GuidedArchivePreview
            {
                SourceRoot = rootNode != null ? (rootNode.FullPath ?? "") : "",
                SourceFolderName = rootNode != null ? ArchiveActionEngine.ExtractTopFolderName(rootNode.FullPath) : "",
                InactiveMonths = inactiveMonths >= 0 ? inactiveMonths : 24,
                UseAccessDate = useAccessDate,
                SkipTempSystemFiles = skipTempSystemFiles,
                CutoffDate = cutoff
            };
            if (rootNode == null || string.IsNullOrWhiteSpace(rootNode.FullPath)) return prev;

            string rootNorm = NormalizeRoot(rootNode.FullPath);
            string rootPrefix = rootNorm.EndsWith("\\", StringComparison.Ordinal) ? rootNorm : (rootNorm + "\\");
            string rootDisplay = string.IsNullOrWhiteSpace(prev.SourceFolderName) ? rootNorm : prev.SourceFolderName;
            var matchedSubfolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var folderStats = new Dictionary<string, GuidedSimulationFolderRow>(StringComparer.OrdinalIgnoreCase);
            Func<string, GuidedSimulationFolderRow> getFolderRow = delegate(string relDirKey)
            {
                GuidedSimulationFolderRow row;
                if (!folderStats.TryGetValue(relDirKey, out row))
                {
                    row = new GuidedSimulationFolderRow { RelDirPath = relDirKey };
                    folderStats[relDirKey] = row;
                }
                return row;
            };
            getFolderRow(rootDisplay);

            var stack = new Stack<FolderNode>();
            stack.Push(rootNode);

            while (stack.Count > 0)
            {
                var n = stack.Pop();
                if (n == null || n.IsVirtualFilesNode) continue;

                string nPath = NormalizeRoot(n.FullPath);
                string nRel = string.Equals(nPath, rootNorm, StringComparison.OrdinalIgnoreCase)
                    ? rootDisplay
                    : (nPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)
                        ? (rootDisplay + "\\" + nPath.Substring(rootPrefix.Length).TrimStart('\\'))
                        : rootDisplay);
                var nRow = getFolderRow(nRel);

                var files = n.DirectFiles;
                for (int i = 0; i < files.Count; i++)
                {
                    var f = files[i];
                    if (f == null || string.IsNullOrWhiteSpace(f.FullPath)) continue;
                    if (f.FullPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                        f.FullPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        continue;

                    DateTime refDt = useAccessDate
                        ? (f.LastAccessTime > DateTime.MinValue ? f.LastAccessTime : f.LastWriteTime)
                        : f.LastWriteTime;
                    bool isOld = (inactiveMonths <= 0) || (refDt > DateTime.MinValue && refDt <= cutoff);

                    nRow.BeforeFiles++;
                    nRow.BeforeBytes += f.RawSize;

                    if (isOld)
                    {
                        if (skipTempSystemFiles && IsTempOrSystemNoiseFile(f.Name))
                        {
                            prev.SkippedTempFilesCount++;
                            prev.SkippedTempBytes += f.RawSize;
                            nRow.AfterFiles++;
                            nRow.AfterBytes += f.RawSize;
                            continue;
                        }
                        prev.ArchiveFilesCount++;
                        prev.ArchiveBytes += f.RawSize;
                        prev.EligibleFilePaths.Add(f.FullPath);
                        nRow.ArchiveFiles++;
                        nRow.ArchiveBytes += f.RawSize;

                        bool isLong = f.FullPath.Length > 255;
                        if (isLong) prev.LongPathRiskCount++;

                        string relPath = f.FullPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)
                            ? f.FullPath.Substring(rootPrefix.Length).TrimStart('\\')
                            : f.Name;
                        string relDir = NativeWin32.GetParentPathSafe(relPath);
                        string fName = !string.IsNullOrWhiteSpace(f.Name) ? f.Name : NativeWin32.GetFileNameSafeStr(f.FullPath);
                        int dotI = fName.LastIndexOf('.');
                        string ext = (dotI > 0 && dotI < fName.Length - 1) ? fName.Substring(dotI).ToLowerInvariant() : (isEnglish ? "(none)" : "(sans)");
                        prev.SimulatedFiles.Add(new GuidedSimulationFileRow
                        {
                            FileName = fName,
                            RelDir = string.IsNullOrEmpty(relDir) ? rootDisplay : (rootDisplay + "\\" + relDir),
                            RelPath = rootDisplay + "\\" + relPath,
                            Extension = ext,
                            SizeBytes = f.RawSize,
                            ModifiedStr = f.LastWriteTime > DateTime.MinValue ? f.LastWriteTime.ToString("yyyy-MM-dd HH:mm") : "",
                            AccessStr = f.LastAccessTime > DateTime.MinValue ? f.LastAccessTime.ToString("yyyy-MM-dd") : "",
                            OriginalPath = f.FullPath,
                            IsLongPathRisk = isLong
                        });

                        string dirKey = NormalizeRoot(NativeWin32.GetParentPathSafe(f.FullPath));
                        if (!string.IsNullOrEmpty(dirKey) && !string.Equals(dirKey, rootNorm, StringComparison.OrdinalIgnoreCase))
                            matchedSubfolders.Add(dirKey);
                    }
                    else
                    {
                        prev.LivingFilesCount++;
                        prev.LivingBytes += f.RawSize;
                        nRow.AfterFiles++;
                        nRow.AfterBytes += f.RawSize;
                    }
                }

                if (n.SubFolders != null)
                {
                    for (int s = 0; s < n.SubFolders.Count; s++) stack.Push(n.SubFolders[s]);
                }
            }

            // Agrégation récursive par dossier pour un état Avant/Après exact à chaque niveau
            var orderedDirs = new List<GuidedSimulationFolderRow>(folderStats.Values);
            orderedDirs.Sort((a, b) => b.RelDirPath.Length.CompareTo(a.RelDirPath.Length));
            var recMap = new Dictionary<string, GuidedSimulationFolderRow>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < orderedDirs.Count; i++)
            {
                var cur = orderedDirs[i];
                recMap[cur.RelDirPath] = new GuidedSimulationFolderRow
                {
                    RelDirPath = cur.RelDirPath,
                    BeforeFiles = cur.BeforeFiles,
                    BeforeBytes = cur.BeforeBytes,
                    ArchiveFiles = cur.ArchiveFiles,
                    ArchiveBytes = cur.ArchiveBytes,
                    AfterFiles = cur.AfterFiles,
                    AfterBytes = cur.AfterBytes
                };
            }
            for (int i = 0; i < orderedDirs.Count; i++)
            {
                string key = orderedDirs[i].RelDirPath;
                int lastSl = key.LastIndexOf('\\');
                if (lastSl <= 0) continue;
                string parentKey = key.Substring(0, lastSl);
                GuidedSimulationFolderRow pRow;
                if (recMap.TryGetValue(parentKey, out pRow))
                {
                    var cRec = recMap[key];
                    pRow.BeforeFiles += cRec.BeforeFiles;
                    pRow.BeforeBytes += cRec.BeforeBytes;
                    pRow.ArchiveFiles += cRec.ArchiveFiles;
                    pRow.ArchiveBytes += cRec.ArchiveBytes;
                    pRow.AfterFiles += cRec.AfterFiles;
                    pRow.AfterBytes += cRec.AfterBytes;
                }
            }

            var finalFolders = new List<GuidedSimulationFolderRow>(recMap.Values);
            for (int i = 0; i < finalFolders.Count; i++)
                finalFolders[i].WillBecomeEmpty = (finalFolders[i].ArchiveFiles > 0 && finalFolders[i].AfterFiles == 0);
            finalFolders.Sort((a, b) => string.Compare(a.RelDirPath, b.RelDirPath, StringComparison.OrdinalIgnoreCase));

            prev.SimulatedFolders = finalFolders;
            prev.TotalBeforeSubfoldersCount = Math.Max(0, finalFolders.Count - 1);
            prev.ArchiveSubfoldersCount = matchedSubfolders.Count;
            return prev;
        }

        public static GuidedCopyArchiveJob StartGuidedCopyArchive(
            GuidedArchivePreview preview,
            string selectedTempParentDir,
            DateTime batchTimestamp,
            bool isEnglish)
        {
            return StartGuidedCopyArchive(preview, selectedTempParentDir, batchTimestamp, isEnglish, null);
        }

        public static GuidedCopyArchiveJob StartGuidedCopyArchive(
            GuidedArchivePreview preview,
            string selectedTempParentDir,
            DateTime batchTimestamp,
            bool isEnglish,
            FileConflictResolver conflictResolver)
        {
            var job = new GuidedCopyArchiveJob();
            int count = (preview != null && preview.EligibleFilePaths != null) ? preview.EligibleFilePaths.Count : 0;
            Volatile.Write(ref job._totalFiles, count);
            Interlocked.Exchange(ref job._totalBytes, preview != null ? preview.ArchiveBytes : 0L);
            job._phaseLabel = isEnglish
                ? "Preparing timestamped archive folder (safe copy)..."
                : "Préparation du dossier d'archive horodaté (copie sécurisée)...";
            job.TaskHandle = Task.Run(() => RunGuidedCopyArchiveCore(preview, selectedTempParentDir, batchTimestamp, isEnglish, conflictResolver, job));
            return job;
        }

        private static GuidedCopyArchiveResult RunGuidedCopyArchiveCore(
            GuidedArchivePreview preview,
            string selectedTempParentDir,
            DateTime batchTimestamp,
            bool isEnglish,
            FileConflictResolver conflictResolver,
            GuidedCopyArchiveJob job)
        {
            if (preview == null || preview.EligibleFilePaths == null || preview.EligibleFilePaths.Count == 0)
                throw new InvalidOperationException(isEnglish ? "No file to archive." : "Aucun fichier à archiver.");

            string srcNorm = NormalizeRoot(preview.SourceRoot);
            string destPolicyErr;
            if (!ValidateEnterpriseStorageDestination(selectedTempParentDir, isEnglish, out destPolicyErr))
                throw new InvalidOperationException(destPolicyErr);
            if (ArePathsNestedOrEqual(srcNorm, selectedTempParentDir))
                throw new InvalidOperationException(isEnglish
                    ? "The temporary copy location cannot be identical to or inside the source folder."
                    : "L'emplacement de copie temporaire ne peut pas être identique au dossier source ni situé à l'intérieur.");

            string batchDir = ComputeTimestampedBatchDir(selectedTempParentDir, batchTimestamp);
            string folderARoot = ComputeTimestampedArchiveFolderA(srcNorm, selectedTempParentDir, batchTimestamp);
            NativeWin32.CreateDirectoryRecursiveSafe(folderARoot);

            var res = new GuidedCopyArchiveResult
            {
                SourceRoot = srcNorm,
                BatchFolderRoot = batchDir,
                ArchivedFolderARoot = folderARoot
            };

            string stamp = batchTimestamp.ToString("yyyyMMdd_HHmmss");
            string srcPrefix = srcNorm.EndsWith("\\", StringComparison.Ordinal) ? srcNorm : (srcNorm + "\\");
            string folderAName = ArchiveActionEngine.ExtractTopFolderName(srcNorm);
            if (string.IsNullOrWhiteSpace(folderAName)) folderAName = "Archive";

            var manifestLines = new List<string>(preview.EligibleFilePaths.Count + 1);
            manifestLines.Add("DateHeure;Mode;CheminOrigine;CheminArchive;TailleOctets;Sha256Origine;Statut;Detail");

            var dataCsvLines = new List<string>(preview.EligibleFilePaths.Count + 1);
            dataCsvLines.Add("NomFichier;SousDossierRelatif;Extension;TailleOctets;ModifieLe;Sha256Origine;CheminOrigine;CheminArchive");

            var htmlIndexEntries = new List<AzureHtmlIndexEntry>(preview.EligibleFilePaths.Count);

            var restoreLines = new List<string>(preview.EligibleFilePaths.Count + 16);
            restoreLines.Add("# Script de restauration par COPIE UNIQUEMENT genere par TreeGauge 1.0.0 le " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            restoreLines.Add("# L'archive n'est jamais modifiee ni supprimee.");
            restoreLines.Add("$ErrorActionPreference = 'Continue'");
            restoreLines.Add("$pairs = @(");

            CancellationToken ct = job.Cts.Token;
            byte[] copyBuf = new byte[524288];
            int stickyConflict = 0; // 0 = Ask, 1 = SkipAll, 2 = OverwriteAll
            job._phaseLabel = isEnglish
                ? "Copying inactive files into timestamped archive (with SHA-256 seal)..."
                : "Copie sécurisée des fichiers avec empreinte SHA-256 vers l'archive horodatée...";

            for (int i = 0; i < preview.EligibleFilePaths.Count; i++)
            {
                if (ct.IsCancellationRequested) { res.WasCancelled = true; break; }
                string src = preview.EligibleFilePaths[i];
                string fileName = NativeWin32.GetFileNameSafeStr(src);
                job._currentFile = fileName;

                string rel = src.StartsWith(srcPrefix, StringComparison.OrdinalIgnoreCase)
                    ? src.Substring(srcPrefix.Length).TrimStart('\\')
                    : fileName;
                string relDir = NativeWin32.GetParentPathSafe(rel);
                string target = NativeWin32.CombinePathSafe(folderARoot, rel);

                var mi = new ArchiveActionItem { SourcePath = src, DestPath = target };
                long srcLen = 0;
                DateTime srcCre = DateTime.MinValue, srcMod = DateTime.MinValue;

                try
                {
                    if (!NativeWin32.TryGetFileMetaSafe(src, out srcLen, out srcCre, out srcMod))
                        throw new FileNotFoundException(isEnglish ? "Source file not found" : "Fichier source introuvable");
                    mi.SizeBytes = srcLen;

                    if (IsReparsePointFile(src))
                        throw new IOException(isEnglish ? "Skipped symbolic link / reparse point" : "Lien symbolique / jonction ignoré par sécurité");

                    bool existsAtTarget = NativeWin32.FileExistsSafe(target);
                    bool skipCopy = false;
                    if (existsAtTarget)
                    {
                        if (conflictResolver != null)
                        {
                            if (stickyConflict == 1) skipCopy = true;
                            else if (stickyConflict == 0)
                            {
                                long tLen = 0; DateTime tc = DateTime.MinValue, tw = DateTime.MinValue;
                                NativeWin32.TryGetFileMetaSafe(target, out tLen, out tc, out tw);
                                string prevPhase = job._phaseLabel;
                                job._phaseLabel = isEnglish
                                    ? "Waiting for your choice (file already exists in archive)..."
                                    : "En attente de décision (fichier déjà existant à destination)...";
                                FileConflictChoice choice = conflictResolver(new FileConflictInfo
                                {
                                    SourcePath = src,
                                    DestPath = target,
                                    SourceSize = srcLen,
                                    SourceModified = srcMod,
                                    DestSize = tLen,
                                    DestModified = tw,
                                    IsRestoreOperation = false
                                });
                                job._phaseLabel = prevPhase;
                                if (choice == FileConflictChoice.Cancel) { res.WasCancelled = true; break; }
                                if (choice == FileConflictChoice.SkipAll) { stickyConflict = 1; skipCopy = true; }
                                else if (choice == FileConflictChoice.Skip) { skipCopy = true; }
                                else if (choice == FileConflictChoice.OverwriteAll) { stickyConflict = 2; }
                            }
                        }
                    }

                    string shaHex = "";
                    if (skipCopy)
                    {
                        shaHex = ComputeSha256HexSafe(src, copyBuf, ct) ?? "";
                        res.SkippedExistingCount++;
                        Interlocked.Add(ref job._processedBytes, srcLen);
                        mi.Succeeded = true;
                        res.Items.Add(mi);
                    }
                    else
                    {
                        if (existsAtTarget && IsReparsePointFile(target))
                            throw new IOException(isEnglish ? "Blocked: symbolic link at archive target" : "Bloqué : lien symbolique sur la cible d'archive");

                        string targetDir = NativeWin32.GetParentPathSafe(target);
                        if (!string.IsNullOrWhiteSpace(targetDir))
                            NativeWin32.CreateDirectoryRecursiveSafe(targetDir);

                        string tempOut = existsAtTarget ? (target + ".tg_arch_tmp") : target;
                        if (existsAtTarget && NativeWin32.FileExistsSafe(tempOut))
                            NativeWin32.DeleteFileSafe(tempOut);

                        using (var inFs = NativeWin32.OpenReadStreamSafe(src, copyBuf.Length))
                        {
                            if (inFs == null) throw new IOException(isEnglish ? "Cannot open source file for reading" : "Impossible d'ouvrir le fichier source en lecture");
                            using (var outFs = NativeWin32.OpenWriteStreamSafe(tempOut, copyBuf.Length))
                            using (var sha = SHA256.Create())
                            {
                                int r;
                                while ((r = inFs.Read(copyBuf, 0, copyBuf.Length)) > 0)
                                {
                                    ct.ThrowIfCancellationRequested();
                                    sha.TransformBlock(copyBuf, 0, r, null, 0);
                                    outFs.Write(copyBuf, 0, r);
                                    Interlocked.Add(ref job._processedBytes, r);
                                }
                                sha.TransformFinalBlock(new byte[0], 0, 0);
                                shaHex = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                                outFs.Flush();
                            }
                        }

                        long dstLen; DateTime dc, dw;
                        if (!NativeWin32.TryGetFileMetaSafe(tempOut, out dstLen, out dc, out dw) || dstLen != srcLen)
                        {
                            try { NativeWin32.DeleteFileSafe(tempOut); } catch { }
                            throw new IOException(isEnglish ? "Copied file size mismatch" : "Taille différente après copie");
                        }

                        if (existsAtTarget)
                        {
                            NativeWin32.DeleteFileSafe(target);
                            if (!NativeWin32.MoveFileSafe(tempOut, target))
                                throw new IOException(isEnglish ? "Unable to replace existing target file" : "Impossible de finaliser le remplacement du fichier existant");
                        }

                        NativeWin32.SetFileTimesSafe(target, srcCre, srcMod);
                        mi.Succeeded = true;
                        res.SucceededCount++;
                        res.CopiedBytes += srcLen;
                        res.Items.Add(mi);
                    }

                    if (!string.IsNullOrEmpty(shaHex) && shaHex.Length == 64)
                    {
                        res.CopiedSeals[rel] = new CopiedFileSeal
                        {
                            SizeBytes = srcLen,
                            LastWriteUtcTicks = srcMod > DateTime.MinValue ? srcMod.ToUniversalTime().Ticks : 0L,
                            Sha256Hex = shaHex
                        };
                    }

                    string ext = "";
                    int dotIdx = fileName.LastIndexOf('.');
                    if (dotIdx > 0 && dotIdx < fileName.Length - 1) ext = fileName.Substring(dotIdx).ToLowerInvariant();
                    string modStr = srcMod > DateTime.MinValue ? srcMod.ToString("yyyy-MM-dd HH:mm") : "";

                    manifestLines.Add(string.Join(";", new string[] {
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                        "Copie",
                        CsvQuoteSafe(src),
                        CsvQuoteSafe(target),
                        srcLen.ToString(),
                        CsvQuoteSafe(shaHex),
                        "OK",
                        skipCopy ? (isEnglish ? "Existing kept" : "Existant conservé") : ""
                    }));
                    dataCsvLines.Add(string.Join(";", new string[] {
                        CsvQuoteSafe(fileName),
                        CsvQuoteSafe(relDir),
                        CsvQuoteSafe(ext),
                        srcLen.ToString(),
                        CsvQuoteSafe(modStr),
                        CsvQuoteSafe(shaHex),
                        CsvQuoteSafe(src),
                        CsvQuoteSafe(target)
                    }));
                    string azRel = folderAName + "/" + rel.Replace('\\', '/').TrimStart('/');
                    htmlIndexEntries.Add(new AzureHtmlIndexEntry
                    {
                        FileName = fileName,
                        AzureRelPath = azRel,
                        Extension = string.IsNullOrEmpty(ext) ? (isEnglish ? "(none)" : "(sans)") : ext,
                        SizeBytes = srcLen,
                        ModifiedStr = modStr,
                        OriginalPath = src
                    });
                    restoreLines.Add("    @{ Src = '" + target.Replace("'", "''") + "'; Dst = '" + src.Replace("'", "''") + "' }");
                }
                catch (OperationCanceledException)
                {
                    res.WasCancelled = true;
                    break;
                }
                catch (Exception ex)
                {
                    mi.Succeeded = false;
                    mi.ErrorMessage = ex.Message;
                    res.ErrorCount++;
                    res.Items.Add(mi);

                    bool isTooLong = (ex is PathTooLongException)
                        || target.Length > 255 || src.Length > 255
                        || (ex.Message != null && (ex.Message.IndexOf("Win32 206", StringComparison.OrdinalIgnoreCase) >= 0 || ex.Message.IndexOf("long", StringComparison.OrdinalIgnoreCase) >= 0));
                    if (isTooLong) res.LongPathErrorCount++;

                    string anomType = isTooLong ? "CHEMIN_TROP_LONG"
                        : (ex is UnauthorizedAccessException ? "ACCES_REFUSE" : "ERREUR_COPIE");
                    string recAction = isTooLong
                        ? (isEnglish ? "Shorten parent folder or filename (< 220 chars) then copy manually" : "Raccourcir le nom du dossier ou du fichier (< 220 car.) puis copier manuellement")
                        : (isEnglish ? "Check file permissions or close open application then copy manually" : "Vérifier les droits d'accès ou fermer le fichier ouvert puis copier manuellement");

                    res.CopyAnomalies.Add(new GuidedCopyAnomalyItem
                    {
                        SourcePath = src,
                        TargetPath = target,
                        SourcePathLength = src.Length,
                        TargetPathLength = target.Length,
                        SizeBytes = srcLen,
                        AnomalyType = anomType,
                        ErrorDetail = ex.Message ?? "",
                        RecommendedAction = recAction
                    });

                    manifestLines.Add(string.Join(";", new string[] {
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                        "Copie",
                        CsvQuoteSafe(src),
                        CsvQuoteSafe(target),
                        srcLen.ToString(),
                        "",
                        "ERREUR",
                        CsvQuoteSafe(anomType + " : " + ex.Message)
                    }));
                }

                Interlocked.Increment(ref job._processedFiles);
            }

            // 1. Manifeste CSV de restauration + CSV des données archivées + script PS1 copie uniquement
            var utf8Bom = new System.Text.UTF8Encoding(true);
            job._phaseLabel = isEnglish ? "Writing archived data CSV & restore manifest..." : "Écriture du CSV des données archivées et du manifeste de restauration...";
            res.ManifestCsvPath = NativeWin32.CombinePathSafe(folderARoot, "TreeGauge_Archive_Manifest_" + stamp + ".csv");
            File.WriteAllLines(res.ManifestCsvPath, manifestLines.ToArray(), utf8Bom);

            res.ArchivedDataCsvPath = NativeWin32.CombinePathSafe(folderARoot, "TreeGauge_Donnees_Archivees_" + stamp + ".csv");
            File.WriteAllLines(res.ArchivedDataCsvPath, dataCsvLines.ToArray(), utf8Bom);

            // 1b. Index HTML autonome recherchable (Dossiers + Fichiers) pour Azure Storage
            job._phaseLabel = isEnglish
                ? "Building searchable HTML index for Azure Storage (folders & files)..."
                : "Création de l'index HTML recherchable pour Azure Storage (dossiers & fichiers)...";
            string htmlIdxPath = NativeWin32.CombinePathSafe(folderARoot, "TreeGauge_Index_Azure_Archive_" + stamp + ".html");
            res.HtmlIndexPath = WriteAzureSearchableHtmlIndex(
                htmlIdxPath,
                htmlIndexEntries,
                folderAName,
                srcNorm,
                batchDir,
                batchTimestamp,
                isEnglish);

            if (res.SucceededCount > 0)
            {
                restoreLines.Add(")");
                restoreLines.Add("# Restauration via robocopy.exe (gere nativement les chemins longs > 260 car. et les partages reseau SMB, contrairement a l'Explorateur Windows)");
                restoreLines.Add("function To-LongPath([string]$p) { if ($p.StartsWith('\\\\?\\')) { return $p }; if ($p.StartsWith('\\\\')) { return '\\\\?\\UNC\\' + $p.Substring(2) }; return '\\\\?\\' + $p }");
                restoreLines.Add("$ok = 0; $skip = 0; $err = 0");
                restoreLines.Add("foreach ($p in $pairs) {");
                restoreLines.Add("    $lpSrc = To-LongPath $p.Src; $lpDst = To-LongPath $p.Dst");
                restoreLines.Add("    if ([System.IO.File]::Exists($lpSrc)) {");
                restoreLines.Add("        if ([System.IO.File]::Exists($lpDst)) { $skip++; continue }");
                restoreLines.Add("        $srcDir = Split-Path -Parent $p.Src; $dstDir = Split-Path -Parent $p.Dst; $fn = Split-Path -Leaf $p.Src");
                restoreLines.Add("        $null = & robocopy.exe $srcDir $dstDir $fn /COPY:DAT /R:2 /W:2 /NP /NFL /NDL /NJH /NJS");
                restoreLines.Add("        if ($LASTEXITCODE -lt 8) { $ok++ } else { $err++ }");
                restoreLines.Add("    }");
                restoreLines.Add("}");
                restoreLines.Add("Write-Host (\"Restauration Robocopy (copie uniquement) terminee : $ok restaure(s), $skip existant(s) conserve(s), $err erreur(s). Archive intacte.\") -ForegroundColor Green");
                res.RestoreScriptPath = NativeWin32.CombinePathSafe(folderARoot, "Restaurer_Archive_" + stamp + ".ps1");
                File.WriteAllLines(res.RestoreScriptPath, restoreLines.ToArray(), utf8Bom);
            }

            // 2. Fichier CSV d'anomalies si au moins une erreur (chemin trop long ou accès impossible)
            if (res.CopyAnomalies.Count > 0)
            {
                var anomLines = new List<string>(res.CopyAnomalies.Count + 1);
                anomLines.Add("TypeAnomalie;LongueurOrigine;LongueurCible;TailleOctets;CheminOrigine;CheminCible;DetailErreur;ActionRecommandee");
                for (int i = 0; i < res.CopyAnomalies.Count; i++)
                {
                    var a = res.CopyAnomalies[i];
                    anomLines.Add(string.Join(";", new string[] {
                        CsvQuoteSafe(a.AnomalyType),
                        a.SourcePathLength.ToString(),
                        a.TargetPathLength.ToString(),
                        a.SizeBytes.ToString(),
                        CsvQuoteSafe(a.SourcePath),
                        CsvQuoteSafe(a.TargetPath),
                        CsvQuoteSafe(a.ErrorDetail),
                        CsvQuoteSafe(a.RecommendedAction)
                    }));
                }
                res.AnomaliesCsvPath = NativeWin32.CombinePathSafe(batchDir, "TreeGauge_Anomalies_Copie_" + stamp + ".csv");
                File.WriteAllLines(res.AnomaliesCsvPath, anomLines.ToArray(), utf8Bom);
            }

            job._phaseLabel = res.WasCancelled
                ? (isEnglish ? "Copy cancelled" : "Copie interrompue")
                : (isEnglish ? "Safe copy complete" : "Copie sécurisée terminée");
            return res;
        }

        /// <summary>
        /// Validation stricte post-restauration : vérifie pour CHAQUE fichier inscrit dans le manifeste CSV
        /// qu'il est bien présent à l'emplacement restauré et strictement identique (taille + empreinte SHA-256)
        /// à sa copie d'archive (état d'avant archivage).
        /// </summary>
        public static MirrorVerifyJob StartPostRestoreValidation(
            ManifestRestorePlan plan,
            string restoredTargetRoot,
            bool restoredToOriginalPaths,
            bool isEnglish)
        {
            var job = new MirrorVerifyJob();
            job._phaseLabel = isEnglish
                ? "Validating restored files against pre-archive manifest (SHA-256)..."
                : "Validation SHA-256 des données restaurées par rapport à l'état d'avant archivage...";
            job.TaskHandle = Task.Run(() => RunPostRestoreValidationCore(plan, restoredTargetRoot, restoredToOriginalPaths, isEnglish, job));
            return job;
        }

        private static MirrorVerifyResult RunPostRestoreValidationCore(
            ManifestRestorePlan plan,
            string restoredTargetRoot,
            bool restoredToOriginalPaths,
            bool isEnglish,
            MirrorVerifyJob job)
        {
            var res = new MirrorVerifyResult
            {
                SourceRoot = plan != null ? (plan.ManifestDir ?? "") : "",
                DestRoot = restoredTargetRoot ?? "",
                Level1NamesDiffer = false
            };
            if (plan == null || plan.Entries == null || plan.Entries.Count == 0) return res;

            res.TotalDestFiles = plan.Entries.Count;
            Volatile.Write(ref job._totalFiles, plan.Entries.Count);
            Interlocked.Exchange(ref job._totalBytes, plan.TotalBytes);

            CancellationToken ct = job.Cts.Token;
            int workers = ComputeParallelWorkerCount();
            job._phaseLabel = isEnglish
                ? "Post-restore SHA-256 validation..."
                : "Validation SHA-256 post-restauration...";

            var resLock = new object();
            var po = new ParallelOptions
            {
                MaxDegreeOfParallelism = workers,
                CancellationToken = ct
            };

            try
            {
                Parallel.ForEach(
                    plan.Entries,
                    po,
                    delegate { return new byte[524288]; },
                    delegate(ManifestRestoreEntry entry, ParallelLoopState state, byte[] workerBuf)
                    {
                        if (ct.IsCancellationRequested) { state.Stop(); return workerBuf; }
                        ThreadPriority prevPrio = ThreadPriority.Normal;
                        bool lowered = false;
                        try
                        {
                            prevPrio = Thread.CurrentThread.Priority;
                            if (prevPrio > ThreadPriority.BelowNormal)
                            {
                                Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                                lowered = true;
                            }
                        }
                        catch { }

                        try
                        {
                            job._currentFile = entry.RelPathBelowRoot;
                            string restoredPath = restoredToOriginalPaths
                                ? entry.OriginalPath
                                : NativeWin32.CombinePathSafe(restoredTargetRoot, entry.RelPathBelowRoot);

                            try
                            {
                                if (!NativeWin32.FileExistsSafe(restoredPath))
                                {
                                    lock (resLock)
                                    {
                                        res.MissingInSourceCount++;
                                        res.Anomalies.Add(new MirrorVerifyAnomaly
                                        {
                                            RelPath = entry.RelPathBelowRoot,
                                            SourcePath = entry.ArchivePath,
                                            DestPath = restoredPath,
                                            Reason = isEnglish ? "Missing in restored folder" : "Absent dans le dossier restauré"
                                        });
                                    }
                                }
                                else if (!NativeWin32.FileExistsSafe(entry.ArchivePath))
                                {
                                    lock (resLock)
                                    {
                                        res.ReadErrorCount++;
                                        res.Anomalies.Add(new MirrorVerifyAnomaly
                                        {
                                            RelPath = entry.RelPathBelowRoot,
                                            SourcePath = entry.ArchivePath,
                                            DestPath = restoredPath,
                                            Reason = isEnglish ? "Reference archive file missing" : "Fichier d'archive de référence introuvable"
                                        });
                                    }
                                }
                                else
                                {
                                    long restLen, archLen; DateTime c1, w1, c2, w2;
                                    if (!NativeWin32.TryGetFileMetaSafe(restoredPath, out restLen, out c1, out w1) ||
                                        !NativeWin32.TryGetFileMetaSafe(entry.ArchivePath, out archLen, out c2, out w2))
                                    {
                                        lock (resLock)
                                        {
                                            res.ReadErrorCount++;
                                            res.Anomalies.Add(new MirrorVerifyAnomaly { RelPath = entry.RelPathBelowRoot, SourcePath = entry.ArchivePath, DestPath = restoredPath, Reason = isEnglish ? "Metadata read error" : "Erreur de lecture métadonnées" });
                                        }
                                    }
                                    else if (restLen != archLen || (entry.SizeBytes > 0 && restLen != entry.SizeBytes))
                                    {
                                        lock (resLock)
                                        {
                                            res.SizeMismatchCount++;
                                            res.Anomalies.Add(new MirrorVerifyAnomaly
                                            {
                                                RelPath = entry.RelPathBelowRoot,
                                                SourcePath = entry.ArchivePath,
                                                DestPath = restoredPath,
                                                Reason = isEnglish
                                                    ? ("Size differs from pre-archive state (restored=" + restLen + " B vs archive=" + archLen + " B)")
                                                    : ("Taille différente de l'état d'avant archivage (restauré=" + restLen + " o vs archive=" + archLen + " o)")
                                            });
                                        }
                                    }
                                    else
                                    {
                                        string hArch = ComputeSha256HexSafe(entry.ArchivePath, workerBuf, ct);
                                        string hRest = ComputeSha256HexSafe(restoredPath, workerBuf, ct);
                                        string expectedOrigSha = (entry.ExpectedSha256 ?? "").Trim();
                                        if (string.IsNullOrEmpty(hArch) || string.IsNullOrEmpty(hRest))
                                        {
                                            lock (resLock)
                                            {
                                                res.ReadErrorCount++;
                                                res.Anomalies.Add(new MirrorVerifyAnomaly { RelPath = entry.RelPathBelowRoot, SourcePath = entry.ArchivePath, DestPath = restoredPath, Reason = isEnglish ? "SHA-256 read error" : "Erreur de lecture SHA-256" });
                                            }
                                        }
                                        else if (expectedOrigSha.Length == 64 && !string.Equals(hArch, expectedOrigSha, StringComparison.OrdinalIgnoreCase))
                                        {
                                            lock (resLock)
                                            {
                                                res.HashMismatchCount++;
                                                res.Anomalies.Add(new MirrorVerifyAnomaly
                                                {
                                                    RelPath = entry.RelPathBelowRoot,
                                                    SourcePath = entry.ArchivePath,
                                                    DestPath = restoredPath,
                                                    Reason = isEnglish
                                                        ? "Archive file altered or corrupted vs original SHA-256 sealed in CSV manifest"
                                                        : "Fichier d'archive altéré ou corrompu par rapport au SHA-256 d'origine inscrit dans le manifeste"
                                                });
                                            }
                                        }
                                        else if (!string.Equals(hArch, hRest, StringComparison.OrdinalIgnoreCase) ||
                                                 (expectedOrigSha.Length == 64 && !string.Equals(hRest, expectedOrigSha, StringComparison.OrdinalIgnoreCase)))
                                        {
                                            lock (resLock)
                                            {
                                                res.HashMismatchCount++;
                                                res.Anomalies.Add(new MirrorVerifyAnomaly { RelPath = entry.RelPathBelowRoot, SourcePath = entry.ArchivePath, DestPath = restoredPath, Reason = isEnglish ? "Restored file differs from pre-archive state (SHA-256 mismatch)" : "Fichier restauré différent de l'état d'avant archivage (SHA-256 divergent)" });
                                            }
                                        }
                                        else
                                        {
                                            lock (resLock)
                                            {
                                                res.VerifiedIdenticalCount++;
                                                res.VerifiedBytes += restLen;
                                                res.VerifiedPairs.Add(new MirrorVerifiedFilePair
                                                {
                                                    RelPath = entry.RelPathBelowRoot,
                                                    SourcePath = entry.ArchivePath,
                                                    DestPath = restoredPath,
                                                    SizeBytes = restLen,
                                                    Sha256Hex = hRest
                                                });
                                            }
                                        }
                                    }
                                }
                            }
                            catch (OperationCanceledException)
                            {
                                lock (resLock) { res.WasCancelled = true; }
                                state.Stop();
                            }
                            catch (Exception ex)
                            {
                                lock (resLock)
                                {
                                    res.ReadErrorCount++;
                                    res.Anomalies.Add(new MirrorVerifyAnomaly { RelPath = entry.RelPathBelowRoot, SourcePath = entry.ArchivePath, DestPath = restoredPath, Reason = ex.Message });
                                }
                            }

                            Interlocked.Increment(ref job._processedFiles);
                            Interlocked.Add(ref job._processedBytes, entry.SizeBytes);
                        }
                        finally
                        {
                            if (lowered) { try { Thread.CurrentThread.Priority = prevPrio; } catch { } }
                        }
                        return workerBuf;
                    },
                    delegate(byte[] unused) { });
            }
            catch (OperationCanceledException)
            {
                res.WasCancelled = true;
            }
            if (ct.IsCancellationRequested) res.WasCancelled = true;

            job._phaseLabel = res.WasCancelled
                ? (isEnglish ? "Validation cancelled" : "Validation interrompue")
                : (isEnglish ? "Post-restore validation complete" : "Validation post-restauration terminée");
            return res;
        }

        private sealed class SealedArchiveCheckItem
        {
            public string RelPath;
            public string ArchivePath;
            public long ExpectedSize;
            public string ExpectedSha256;
        }

        /// <summary>
        /// Vérifie l'intégrité SHA-256 d'une archive directement à partir des empreintes d'origine scellées
        /// à l'étape 3 (sans avoir besoin que les fichiers source d'origine existent encore).
        /// </summary>
        public static MirrorVerifyJob StartArchiveIntegrityFromSeals(
            string archivedFolderARoot,
            Dictionary<string, CopiedFileSeal> seals,
            bool isEnglish)
        {
            var job = new MirrorVerifyJob();
            job._phaseLabel = isEnglish
                ? "Verifying archive integrity against pre-deletion SHA-256 seals..."
                : "Vérification de l'intégrité de l'archive par rapport aux empreintes SHA-256 scellées...";
            job.TaskHandle = Task.Run(() =>
            {
                string archNorm = NormalizeRoot(archivedFolderARoot);
                if (string.IsNullOrWhiteSpace(archNorm) || !NativeWin32.DirectoryExistsSafe(archNorm))
                    throw new DirectoryNotFoundException(isEnglish
                        ? ("Archive folder not found: " + archivedFolderARoot)
                        : ("Dossier d'archive introuvable : " + archivedFolderARoot));

                var items = new List<SealedArchiveCheckItem>();
                if (seals != null)
                {
                    foreach (var kv in seals)
                    {
                        if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value == null) continue;
                        items.Add(new SealedArchiveCheckItem
                        {
                            RelPath = kv.Key,
                            ArchivePath = NativeWin32.CombinePathSafe(archNorm, kv.Key),
                            ExpectedSize = kv.Value.SizeBytes,
                            ExpectedSha256 = kv.Value.Sha256Hex ?? ""
                        });
                    }
                }
                return RunArchiveSealedIntegrityCore(archNorm, items, isEnglish, job);
            });
            return job;
        }

        /// <summary>
        /// Vérifie l'intégrité SHA-256 d'une archive directement à partir de son manifeste CSV
        /// (fonctionne à tout moment, même après suppression définitive des fichiers d'origine).
        /// </summary>
        public static MirrorVerifyJob StartArchiveIntegrityFromManifest(
            ManifestRestorePlan plan,
            bool isEnglish)
        {
            var job = new MirrorVerifyJob();
            job._phaseLabel = isEnglish
                ? "Verifying archive integrity against CSV manifest SHA-256 seals..."
                : "Vérification de l'intégrité de l'archive via le manifeste CSV (SHA-256 scellés)...";
            job.TaskHandle = Task.Run(() =>
            {
                var items = new List<SealedArchiveCheckItem>();
                string archRoot = (plan != null ? (plan.CommonArchiveRoot ?? plan.ManifestDir ?? "") : "");
                if (plan != null && plan.Entries != null)
                {
                    for (int i = 0; i < plan.Entries.Count; i++)
                    {
                        var e = plan.Entries[i];
                        items.Add(new SealedArchiveCheckItem
                        {
                            RelPath = e.RelPathBelowRoot ?? "",
                            ArchivePath = e.ArchivePath ?? "",
                            ExpectedSize = e.SizeBytes,
                            ExpectedSha256 = e.ExpectedSha256 ?? ""
                        });
                    }
                }
                return RunArchiveSealedIntegrityCore(archRoot, items, isEnglish, job);
            });
            return job;
        }

        private static MirrorVerifyResult RunArchiveSealedIntegrityCore(
            string archiveRoot,
            List<SealedArchiveCheckItem> items,
            bool isEnglish,
            MirrorVerifyJob job)
        {
            var res = new MirrorVerifyResult
            {
                SourceRoot = archiveRoot ?? "",
                DestRoot = archiveRoot ?? "",
                Level1NamesDiffer = false
            };
            if (items == null || items.Count == 0) return res;

            res.TotalDestFiles = items.Count;
            Volatile.Write(ref job._totalFiles, items.Count);
            long totalB = 0;
            for (int i = 0; i < items.Count; i++) totalB += Math.Max(0L, items[i].ExpectedSize);
            Interlocked.Exchange(ref job._totalBytes, totalB);

            CancellationToken ct = job.Cts.Token;
            int workers = ComputeParallelWorkerCount();
            job._phaseLabel = isEnglish
                ? "Archive SHA-256 integrity check..."
                : "Contrôle d'intégrité SHA-256 de l'archive...";

            var resLock = new object();
            var po = new ParallelOptions
            {
                MaxDegreeOfParallelism = workers,
                CancellationToken = ct
            };

            try
            {
                Parallel.ForEach(
                    items,
                    po,
                    delegate { return new byte[524288]; },
                    delegate(SealedArchiveCheckItem item, ParallelLoopState state, byte[] workerBuf)
                    {
                        if (ct.IsCancellationRequested) { state.Stop(); return workerBuf; }
                        ThreadPriority prevPrio = ThreadPriority.Normal;
                        bool lowered = false;
                        try
                        {
                            prevPrio = Thread.CurrentThread.Priority;
                            if (prevPrio > ThreadPriority.BelowNormal)
                            {
                                Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                                lowered = true;
                            }
                        }
                        catch { }

                        try
                        {
                            job._currentFile = item.RelPath;
                            string expectedSha = (item.ExpectedSha256 ?? "").Trim();
                            try
                            {
                                if (expectedSha.Length != 64)
                                {
                                    lock (resLock)
                                    {
                                        res.ReadErrorCount++;
                                        res.Anomalies.Add(new MirrorVerifyAnomaly
                                        {
                                            RelPath = item.RelPath,
                                            SourcePath = item.ArchivePath,
                                            DestPath = item.ArchivePath,
                                            Reason = isEnglish
                                                ? "No sealed SHA-256 hash in this legacy CSV manifest"
                                                : "Empreinte SHA-256 absente dans cet ancien manifeste CSV"
                                        });
                                    }
                                }
                                else if (!NativeWin32.FileExistsSafe(item.ArchivePath))
                                {
                                    lock (resLock)
                                    {
                                        res.MissingInSourceCount++;
                                        res.Anomalies.Add(new MirrorVerifyAnomaly
                                        {
                                            RelPath = item.RelPath,
                                            SourcePath = item.ArchivePath,
                                            DestPath = item.ArchivePath,
                                            Reason = isEnglish ? "Missing file in archive" : "Fichier manquant dans l'archive"
                                        });
                                    }
                                }
                                else
                                {
                                    long archLen; DateTime ac, aw;
                                    if (!NativeWin32.TryGetFileMetaSafe(item.ArchivePath, out archLen, out ac, out aw))
                                    {
                                        lock (resLock)
                                        {
                                            res.ReadErrorCount++;
                                            res.Anomalies.Add(new MirrorVerifyAnomaly
                                            {
                                                RelPath = item.RelPath,
                                                SourcePath = item.ArchivePath,
                                                DestPath = item.ArchivePath,
                                                Reason = isEnglish ? "Unable to read archive file metadata" : "Impossible de lire les métadonnées dans l'archive"
                                            });
                                        }
                                    }
                                    else if (item.ExpectedSize >= 0 && archLen != item.ExpectedSize)
                                    {
                                        lock (resLock)
                                        {
                                            res.SizeMismatchCount++;
                                            res.Anomalies.Add(new MirrorVerifyAnomaly
                                            {
                                                RelPath = item.RelPath,
                                                SourcePath = item.ArchivePath,
                                                DestPath = item.ArchivePath,
                                                Reason = isEnglish
                                                    ? ("Archive size changed (actual=" + archLen + " B vs sealed=" + item.ExpectedSize + " B)")
                                                    : ("Taille modifiée dans l'archive (actuelle=" + archLen + " o vs scellée=" + item.ExpectedSize + " o)")
                                            });
                                        }
                                    }
                                    else
                                    {
                                        string hArch = ComputeSha256HexSafe(item.ArchivePath, workerBuf, ct);
                                        if (string.IsNullOrEmpty(hArch))
                                        {
                                            lock (resLock)
                                            {
                                                res.ReadErrorCount++;
                                                res.Anomalies.Add(new MirrorVerifyAnomaly
                                                {
                                                    RelPath = item.RelPath,
                                                    SourcePath = item.ArchivePath,
                                                    DestPath = item.ArchivePath,
                                                    Reason = isEnglish ? "Read error during SHA-256 hash" : "Erreur de lecture lors du calcul SHA-256"
                                                });
                                            }
                                        }
                                        else if (!string.Equals(hArch, expectedSha, StringComparison.OrdinalIgnoreCase))
                                        {
                                            lock (resLock)
                                            {
                                                res.HashMismatchCount++;
                                                res.Anomalies.Add(new MirrorVerifyAnomaly
                                                {
                                                    RelPath = item.RelPath,
                                                    SourcePath = item.ArchivePath,
                                                    DestPath = item.ArchivePath,
                                                    Reason = isEnglish
                                                        ? "Archive file altered or corrupted (SHA-256 differs from sealed original)"
                                                        : "Fichier d'archive altéré ou corrompu (SHA-256 différent du scellé d'origine)"
                                                });
                                            }
                                        }
                                        else
                                        {
                                            lock (resLock)
                                            {
                                                res.VerifiedIdenticalCount++;
                                                res.VerifiedBytes += archLen;
                                                res.VerifiedPairs.Add(new MirrorVerifiedFilePair
                                                {
                                                    RelPath = item.RelPath,
                                                    SourcePath = item.ArchivePath,
                                                    DestPath = item.ArchivePath,
                                                    SizeBytes = archLen,
                                                    Sha256Hex = hArch
                                                });
                                            }
                                        }
                                    }
                                }
                            }
                            catch (OperationCanceledException)
                            {
                                lock (resLock) { res.WasCancelled = true; }
                                state.Stop();
                            }
                            catch (Exception ex)
                            {
                                lock (resLock)
                                {
                                    res.ReadErrorCount++;
                                    res.Anomalies.Add(new MirrorVerifyAnomaly
                                    {
                                        RelPath = item.RelPath,
                                        SourcePath = item.ArchivePath,
                                        DestPath = item.ArchivePath,
                                        Reason = ex.Message
                                    });
                                }
                            }

                            Interlocked.Increment(ref job._processedFiles);
                            Interlocked.Add(ref job._processedBytes, Math.Max(0L, item.ExpectedSize));
                        }
                        finally
                        {
                            if (lowered) { try { Thread.CurrentThread.Priority = prevPrio; } catch { } }
                        }
                        return workerBuf;
                    },
                    delegate(byte[] unused) { });
            }
            catch (OperationCanceledException)
            {
                res.WasCancelled = true;
            }
            if (ct.IsCancellationRequested) res.WasCancelled = true;

            job._phaseLabel = res.WasCancelled
                ? (isEnglish ? "Integrity check cancelled" : "Contrôle d'intégrité interrompu")
                : (isEnglish ? "Archive integrity check complete" : "Contrôle d'intégrité de l'archive terminé");
            return res;
        }

        private static string HtmlEsc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");
        }

        private static string JsonEsc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new System.Text.StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\') sb.Append("\\\\");
                else if (c == '"') sb.Append("\\\"");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\t') sb.Append("\\t");
                else if (c == '<') sb.Append("\\u003c");
                else if (c == '>') sb.Append("\\u003e");
                else if (c == '&') sb.Append("\\u0026");
                else if (c == '\u2028') sb.Append("\\u2028");
                else if (c == '\u2029') sb.Append("\\u2029");
                else if (c < 32) sb.Append(' ');
                else sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Génère un index HTML autonome hors-ligne (CSP stricte, zéro script externe) permettant de rechercher
        /// instantanément N'IMPORTE QUEL DOSSIER ou FICHIER archivé une fois déposé dans Azure Storage.
        /// </summary>
        public static string WriteAzureSearchableHtmlIndex(
            string outputHtmlPath,
            List<AzureHtmlIndexEntry> entries,
            string archiveRootFolderName,
            string originalSourceRoot,
            string batchFolderRoot,
            DateTime batchTimestamp,
            bool isEnglish)
        {
            if (string.IsNullOrWhiteSpace(outputHtmlPath)) return "";
            string outDir = NativeWin32.GetParentPathSafe(outputHtmlPath);
            if (!string.IsNullOrWhiteSpace(outDir)) NativeWin32.CreateDirectoryRecursiveSafe(outDir);

            string rootName = string.IsNullOrWhiteSpace(archiveRootFolderName) ? "Archive" : archiveRootFolderName.Trim('/', '\\');
            string srcRootNorm = NormalizeRoot(originalSourceRoot);
            long totalBytes = 0;
            int totalFiles = 0;

            var dirFilesRec = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var dirBytesRec = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var dirDirectSubs = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var dirOrigPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            Action<string> ensureDir = delegate(string azDir)
            {
                if (string.IsNullOrEmpty(azDir)) return;
                if (!dirFilesRec.ContainsKey(azDir)) dirFilesRec[azDir] = 0;
                if (!dirBytesRec.ContainsKey(azDir)) dirBytesRec[azDir] = 0L;
                if (!dirDirectSubs.ContainsKey(azDir)) dirDirectSubs[azDir] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!dirOrigPath.ContainsKey(azDir))
                {
                    if (string.Equals(azDir, rootName, StringComparison.OrdinalIgnoreCase))
                        dirOrigPath[azDir] = srcRootNorm;
                    else if (azDir.StartsWith(rootName + "/", StringComparison.OrdinalIgnoreCase))
                    {
                        string subRel = azDir.Substring(rootName.Length + 1).Replace('/', '\\');
                        dirOrigPath[azDir] = string.IsNullOrEmpty(srcRootNorm) ? subRel : NativeWin32.CombinePathSafe(srcRootNorm, subRel);
                    }
                    else
                        dirOrigPath[azDir] = azDir.Replace('/', '\\');
                }
            };
            ensureDir(rootName);

            var jsonFiles = new System.Text.StringBuilder((entries != null ? entries.Count : 0) * 140 + 64);
            jsonFiles.Append("[");

            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    var e = entries[i];
                    if (e == null || string.IsNullOrWhiteSpace(e.FileName)) continue;

                    string azPath = (e.AzureRelPath ?? e.FileName).Replace('\\', '/').TrimStart('/');
                    int lastSl = azPath.LastIndexOf('/');
                    string azDir = lastSl > 0 ? azPath.Substring(0, lastSl) : rootName;

                    // Register every ancestor folder in Azure tree
                    string[] segs = azDir.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                    string acc = "";
                    for (int s = 0; s < segs.Length; s++)
                    {
                        string prev = acc;
                        acc = (s == 0) ? segs[0] : (acc + "/" + segs[s]);
                        ensureDir(acc);
                        if (!string.IsNullOrEmpty(prev)) dirDirectSubs[prev].Add(acc);
                        dirFilesRec[acc] = dirFilesRec[acc] + 1;
                        dirBytesRec[acc] = dirBytesRec[acc] + e.SizeBytes;
                    }

                    if (totalFiles > 0) jsonFiles.Append(",");
                    jsonFiles.Append("[\"");
                    jsonFiles.Append(JsonEsc(e.FileName));
                    jsonFiles.Append("\",\"");
                    jsonFiles.Append(JsonEsc(azDir));
                    jsonFiles.Append("\",\"");
                    jsonFiles.Append(JsonEsc(azPath));
                    jsonFiles.Append("\",\"");
                    jsonFiles.Append(JsonEsc(string.IsNullOrEmpty(e.Extension) ? (isEnglish ? "(none)" : "(sans)") : e.Extension));
                    jsonFiles.Append("\",");
                    jsonFiles.Append(e.SizeBytes.ToString());
                    jsonFiles.Append(",\"");
                    jsonFiles.Append(JsonEsc(e.ModifiedStr ?? ""));
                    jsonFiles.Append("\",\"");
                    jsonFiles.Append(JsonEsc(e.OriginalPath ?? ""));
                    jsonFiles.Append("\"]");

                    totalBytes += e.SizeBytes;
                    totalFiles++;
                }
            }
            jsonFiles.Append("]");

            // Build sorted DIRS JSON: [dirName, azDirPath, recFiles, directSubDirs, recBytes, origDirPath]
            var dirKeys = new List<string>(dirFilesRec.Keys);
            dirKeys.Sort(StringComparer.OrdinalIgnoreCase);
            var jsonDirs = new System.Text.StringBuilder(dirKeys.Count * 110 + 64);
            jsonDirs.Append("[");
            for (int i = 0; i < dirKeys.Count; i++)
            {
                string dk = dirKeys[i];
                int sl = dk.LastIndexOf('/');
                string dName = sl >= 0 ? dk.Substring(sl + 1) : dk;
                if (i > 0) jsonDirs.Append(",");
                jsonDirs.Append("[\"");
                jsonDirs.Append(JsonEsc(dName));
                jsonDirs.Append("\",\"");
                jsonDirs.Append(JsonEsc(dk));
                jsonDirs.Append("\",");
                jsonDirs.Append(dirFilesRec[dk].ToString());
                jsonDirs.Append(",");
                jsonDirs.Append(dirDirectSubs[dk].Count.ToString());
                jsonDirs.Append(",");
                jsonDirs.Append(dirBytesRec[dk].ToString());
                jsonDirs.Append(",\"");
                jsonDirs.Append(JsonEsc(dirOrigPath.ContainsKey(dk) ? dirOrigPath[dk] : ""));
                jsonDirs.Append("\"]");
            }
            jsonDirs.Append("]");

            string dateStr = batchTimestamp.ToString("yyyy-MM-dd HH:mm");
            string title = isEnglish
                ? ("TreeGauge 1.0.0 — Azure Storage Searchable Archive Index (" + rootName + ")")
                : ("TreeGauge 1.0.0 — Index HTML Recherchable Azure Storage (" + rootName + ")");
            string sub = isEnglish
                ? "Self-contained offline search index (100% local, zero external scripts). Keep or download only this lightweight HTML file from Azure Storage to instantly locate any archived folder or file without rehydrating the archive."
                : "Index de recherche autonome hors-ligne (100 % local, zéro script externe). Conservez ou téléchargez uniquement ce fichier HTML léger depuis Azure Storage pour retrouver instantanément n'importe quel dossier ou fichier archivé sans réhydrater l'archive.";

            var html = new System.Text.StringBuilder(jsonFiles.Length + jsonDirs.Length + 16384);
            html.AppendLine("<!DOCTYPE html>");
            html.AppendLine("<html lang=\"" + (isEnglish ? "en" : "fr") + "\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
            html.AppendLine("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'; connect-src 'none';\">");
            html.AppendLine("<title>" + HtmlEsc(title) + "</title>");
            html.AppendLine("<style>");
            html.AppendLine(":root{--bg:#f1f5f9;--card:#ffffff;--hdr:#ffffff;--bd:#cbd5e1;--fg:#0f172a;--mut:#64748b;--acc:#0284c7;--acc2:#059669;--row:#f8fafc;--inp:#ffffff;--bdir-bg:#e0f2fe;--bdir-fg:#0369a1;--bfile-bg:#ecfdf5;--bfile-fg:#047857;--warn-bg:#fffbeb;--warn-bd:#f59e0b}");
            html.AppendLine("body.dark{--bg:#0f172a;--card:#1e293b;--hdr:#162032;--bd:#334155;--fg:#f1f5f9;--mut:#94a3b8;--acc:#38bdf8;--acc2:#34d399;--row:#263348;--inp:#0f172a;--bdir-bg:#172554;--bdir-fg:#93c5fd;--bfile-bg:#064e3b;--bfile-fg:#6ee7b7;--warn-bg:#2d210f;--warn-bd:#b45309}");
            html.AppendLine("*{box-sizing:border-box}body{margin:0;padding:18px;font-family:'Segoe UI',system-ui,sans-serif;background:var(--bg);color:var(--fg);font-size:13px}");
            html.AppendLine(".wrap{max-width:1500px;margin:0 auto}");
            html.AppendLine(".hdr{background:var(--hdr);border:1px solid var(--bd);border-radius:12px;padding:16px 20px;margin-bottom:14px}");
            html.AppendLine(".top{display:flex;justify-content:space-between;align-items:flex-start;gap:12px;flex-wrap:wrap}");
            html.AppendLine("h1{margin:0 0 4px;font-size:19px;color:var(--acc)}.sub{margin:0 0 12px;color:var(--mut);font-size:12.3px;max-width:1050px;line-height:1.45}");
            html.AppendLine(".kpis{display:grid;grid-template-columns:repeat(auto-fit,minmax(175px,1fr));gap:10px;margin-bottom:12px}");
            html.AppendLine(".kpi{background:var(--bg);border:1px solid var(--bd);border-radius:8px;padding:9px 12px}.kpi .l{font-size:10.5px;font-weight:700;color:var(--mut);text-transform:uppercase;letter-spacing:.4px}.kpi .v{font-size:14px;font-weight:700;margin-top:2px;word-break:break-word}");
            html.AppendLine(".azPrefixBar{display:flex;align-items:center;gap:8px;flex-wrap:wrap;background:var(--bg);border:1px solid var(--bd);border-radius:8px;padding:8px 12px}");
            html.AppendLine(".azPrefixBar label{font-weight:700;font-size:12px;color:var(--fg);white-space:nowrap}");
            html.AppendLine(".azPrefixBar input{flex:1;min-width:260px;background:var(--inp);color:var(--fg);border:1px solid var(--bd);border-radius:6px;padding:6px 10px;font-family:Consolas,monospace;font-size:12px}");
            html.AppendLine(".tabs{display:flex;gap:8px;flex-wrap:wrap;margin-bottom:12px}");
            html.AppendLine(".tab{background:var(--card);color:var(--fg);border:1px solid var(--bd);border-radius:8px;padding:9px 16px;font-weight:700;cursor:pointer;font-size:13px}");
            html.AppendLine(".tab.active{background:var(--acc);color:#fff;border-color:var(--acc)}");
            html.AppendLine(".panel{display:none}.panel.active{display:block}");
            html.AppendLine(".bar{display:flex;gap:8px;flex-wrap:wrap;align-items:center;background:var(--card);border:1px solid var(--bd);border-radius:10px;padding:10px 14px;margin-bottom:12px}");
            html.AppendLine("input[type=search],select{background:var(--inp);color:var(--fg);border:1px solid var(--bd);border-radius:6px;padding:7px 10px;font-size:13px}input[type=search]{flex:1;min-width:260px}");
            html.AppendLine("button{background:var(--card);color:var(--fg);border:1px solid var(--bd);border-radius:6px;padding:7px 12px;cursor:pointer;font-weight:600;font-size:12.3px}button.pri{background:var(--acc);color:#fff;border-color:var(--acc)}button.ok{background:var(--acc2);color:#fff;border-color:var(--acc2)}button:disabled{opacity:.42;cursor:default}");
            html.AppendLine(".pills{display:flex;gap:5px;flex-wrap:wrap}.pill{padding:6px 11px;border-radius:999px;font-size:12px}.pill.active{background:var(--acc);color:#fff;border-color:var(--acc)}");
            html.AppendLine(".tblWrap{background:var(--card);border:1px solid var(--bd);border-radius:10px;overflow:auto;max-height:66vh}");
            html.AppendLine("table{width:100%;border-collapse:collapse}th,td{padding:7px 10px;text-align:left;border-bottom:1px solid var(--bd);vertical-align:top}");
            html.AppendLine("th{position:sticky;top:0;background:var(--card);cursor:pointer;user-select:none;font-size:11.8px;color:var(--mut);white-space:nowrap;z-index:2}th:hover{color:var(--acc)}tr:hover td{background:var(--row)}");
            html.AppendLine(".mono{font-family:Consolas,monospace;font-size:11.8px;word-break:break-all}.num{text-align:right;white-space:nowrap;font-variant-numeric:tabular-nums}");
            html.AppendLine(".badge{display:inline-block;padding:2px 8px;border-radius:999px;font-size:11px;font-weight:700;white-space:nowrap}.bDir{background:var(--bdir-bg);color:var(--bdir-fg)}.bFile{background:var(--bfile-bg);color:var(--bfile-fg)}");
            html.AppendLine(".pager{display:flex;align-items:center;justify-content:space-between;gap:8px;flex-wrap:wrap;margin-top:10px;background:var(--card);border:1px solid var(--bd);border-radius:8px;padding:8px 12px}");
            html.AppendLine(".pbtns{display:flex;align-items:center;gap:6px}");
            html.AppendLine(".dirCard{background:var(--card);border:1px solid var(--bd);border-radius:8px;margin-bottom:8px;overflow:hidden}");
            html.AppendLine(".dirHdr{display:flex;align-items:center;justify-content:space-between;gap:10px;padding:9px 13px;cursor:pointer;flex-wrap:wrap}.dirHdr:hover{background:var(--row)}");
            html.AppendLine(".dirBody{display:none;border-top:1px solid var(--bd);overflow:auto}.dirCard.open .dirBody{display:block}");
            html.AppendLine(".toast{position:fixed;bottom:20px;right:20px;background:#0f172a;color:#fff;padding:10px 16px;border-radius:8px;font-weight:600;box-shadow:0 8px 24px rgba(0,0,0,.3);opacity:0;pointer-events:none;transition:opacity .2s;z-index:99}.toast.show{opacity:1}");
            html.AppendLine(".tipBox{background:var(--warn-bg);border:1px solid var(--warn-bd);border-radius:8px;padding:10px 14px;margin-bottom:12px;font-size:12.2px;line-height:1.45}");
            html.AppendLine("</style></head><body><div class=\"wrap\">");

            // HEADER
            html.AppendLine("<div class=\"hdr\"><div class=\"top\"><div>");
            html.AppendLine("<h1>&#x2601; " + HtmlEsc(title) + "</h1>");
            html.AppendLine("<p class=\"sub\">" + HtmlEsc(sub) + "</p>");
            html.AppendLine("</div><button id=\"btnTheme\">&#x1F313; " + HtmlEsc(isEnglish ? "Dark / Light" : "Clair / Sombre") + "</button></div>");

            html.AppendLine("<div class=\"kpis\">");
            html.AppendLine("<div class=\"kpi\"><div class=\"l\">" + HtmlEsc(isEnglish ? "Archived Root Folder" : "Dossier racine archivé") + "</div><div class=\"v\">" + HtmlEsc(rootName) + "</div></div>");
            html.AppendLine("<div class=\"kpi\"><div class=\"l\">" + HtmlEsc(isEnglish ? "Archive Date" : "Date d'archivage") + "</div><div class=\"v\">" + HtmlEsc(dateStr) + "</div></div>");
            html.AppendLine("<div class=\"kpi\"><div class=\"l\">" + HtmlEsc(isEnglish ? "Indexed Folders" : "Dossiers indexés") + "</div><div class=\"v\">" + dirKeys.Count.ToString("N0") + "</div></div>");
            html.AppendLine("<div class=\"kpi\"><div class=\"l\">" + HtmlEsc(isEnglish ? "Indexed Files" : "Fichiers indexés") + "</div><div class=\"v\">" + totalFiles.ToString("N0") + "</div></div>");
            html.AppendLine("<div class=\"kpi\"><div class=\"l\">" + HtmlEsc(isEnglish ? "Archived Volume" : "Volume archivé") + "</div><div class=\"v\">" + HtmlEsc(FolderNode.FormatBytes(totalBytes)) + "</div></div>");
            html.AppendLine("<div class=\"kpi\"><div class=\"l\">" + HtmlEsc(isEnglish ? "Original Source Folder" : "Dossier source d'origine") + "</div><div class=\"v mono\">" + HtmlEsc(srcRootNorm) + "</div></div>");
            html.AppendLine("</div>");

            html.AppendLine("<div class=\"azPrefixBar\">");
            html.AppendLine("<label for=\"azPrefix\">&#x2601; " + HtmlEsc(isEnglish ? "Optional Azure Storage container / prefix:" : "Conteneur / préfixe Azure Storage (facultatif) :") + "</label>");
            html.AppendLine("<input id=\"azPrefix\" type=\"text\" placeholder=\"" + HtmlEsc(isEnglish ? "e.g. https://myaccount.blob.core.windows.net/archives/2026/ or archives/finance/" : "ex. https://moncompte.blob.core.windows.net/archives/2026/ ou archives/compta/") + "\">");
            html.AppendLine("<button id=\"btnClearPrefix\">&#x2715;</button>");
            html.AppendLine("</div></div>");

            // TABS
            html.AppendLine("<div class=\"tabs\">");
            html.AppendLine("<button id=\"tabSearch\" class=\"tab active\">&#x1F50D; " + HtmlEsc(isEnglish ? "Search All (Folders & Files)" : "Recherche globale (Dossiers & Fichiers)") + "</button>");
            html.AppendLine("<button id=\"tabFolders\" class=\"tab\">&#x1F4C2; " + HtmlEsc(isEnglish ? "Browse Azure Folders (" + dirKeys.Count.ToString("N0") + ")" : "Explorer par dossier Azure (" + dirKeys.Count.ToString("N0") + ")") + "</button>");
            html.AppendLine("<button id=\"tabStats\" class=\"tab\">&#x1F4CA; " + HtmlEsc(isEnglish ? "Summary by Extension" : "Synthèse par extension") + "</button>");
            html.AppendLine("</div>");

            // PANEL 1 : GLOBAL SEARCH (FOLDERS + FILES)
            html.AppendLine("<div id=\"pnlSearch\" class=\"panel active\">");
            html.AppendLine("<div class=\"bar\">");
            html.AppendLine("<input id=\"qAll\" type=\"search\" autofocus placeholder=\"" + HtmlEsc(isEnglish ? "Search any folder name, file name, path, extension, keywords (e.g. finance 2021 pdf)..." : "Rechercher n'importe quel dossier, fichier, chemin, extension ou mots-clés (ex. compta 2021 pdf)...") + "\">");
            html.AppendLine("<div class=\"pills\">");
            html.AppendLine("<button id=\"fKindAll\" class=\"pill active\">" + HtmlEsc(isEnglish ? "All" : "Tous") + "</button>");
            html.AppendLine("<button id=\"fKindDir\" class=\"pill\">&#x1F4C1; " + HtmlEsc(isEnglish ? "Folders only" : "Dossiers seuls") + "</button>");
            html.AppendLine("<button id=\"fKindFile\" class=\"pill\">&#x1F4C4; " + HtmlEsc(isEnglish ? "Files only" : "Fichiers seuls") + "</button>");
            html.AppendLine("</div>");
            html.AppendLine("<select id=\"extAll\"><option value=\"\">" + HtmlEsc(isEnglish ? "All extensions" : "Toutes extensions") + "</option></select>");
            html.AppendLine("<button id=\"btnClearAll\">&#x2715; " + HtmlEsc(isEnglish ? "Clear" : "Effacer") + "</button>");
            html.AppendLine("<button id=\"btnCsvAll\" class=\"pri\">&#x1F4E5; " + HtmlEsc(isEnglish ? "Export CSV" : "Exporter CSV") + "</button>");
            html.AppendLine("<span id=\"statAll\" style=\"font-weight:700;color:var(--mut);margin-left:auto\"></span>");
            html.AppendLine("</div>");

            html.AppendLine("<div class=\"tblWrap\"><table><thead><tr>");
            html.AppendLine("<th data-k=\"kind\" style=\"width:92px\">" + HtmlEsc(isEnglish ? "Type" : "Type") + "</th>");
            html.AppendLine("<th data-k=\"name\">" + HtmlEsc(isEnglish ? "Folder / File name" : "Nom du dossier / fichier") + "</th>");
            html.AppendLine("<th data-k=\"azPath\">" + HtmlEsc(isEnglish ? "Path in Azure Storage" : "Chemin dans Azure Storage") + "</th>");
            html.AppendLine("<th data-k=\"ext\" style=\"width:88px\">" + HtmlEsc(isEnglish ? "Ext. / Items" : "Ext. / Contenu") + "</th>");
            html.AppendLine("<th data-k=\"size\" class=\"num\" style=\"width:105px\">" + HtmlEsc(isEnglish ? "Size" : "Taille") + "</th>");
            html.AppendLine("<th data-k=\"mod\" style=\"width:125px\">" + HtmlEsc(isEnglish ? "Modified" : "Modifié le") + "</th>");
            html.AppendLine("<th data-k=\"orig\">" + HtmlEsc(isEnglish ? "Original path (before archive)" : "Chemin d'origine (avant archivage)") + "</th>");
            html.AppendLine("<th style=\"width:128px\">" + HtmlEsc(isEnglish ? "Azure path" : "Chemin Azure") + "</th>");
            html.AppendLine("</tr></thead><tbody id=\"tbAll\"></tbody></table></div>");

            html.AppendLine("<div class=\"pager\"><div><select id=\"psAll\"><option value=\"100\">100</option><option value=\"500\" selected>500</option><option value=\"2000\">2000</option><option value=\"0\">Tout / All</option></select></div>");
            html.AppendLine("<div class=\"pbtns\"><button id=\"pFirst\">|&lt;</button><button id=\"pPrev\">&lt;</button><span id=\"pInfo\">Page 1 / 1</span><button id=\"pNext\">&gt;</button><button id=\"pLast\">&gt;|</button></div></div>");
            html.AppendLine("</div>");

            // PANEL 2 : BROWSE BY FOLDER (AZURE HIERARCHY)
            html.AppendLine("<div id=\"pnlFolders\" class=\"panel\">");
            html.AppendLine("<div class=\"bar\">");
            html.AppendLine("<input id=\"qDir\" type=\"search\" placeholder=\"" + HtmlEsc(isEnglish ? "Filter folders or files inside any folder..." : "Filtrer un dossier ou un fichier dans l'arborescence...") + "\">");
            html.AppendLine("<select id=\"sortDir\"><option value=\"path\">" + HtmlEsc(isEnglish ? "Sort: Path A -> Z" : "Tri : Arborescence A -> Z") + "</option><option value=\"size\">" + HtmlEsc(isEnglish ? "Sort: Largest volume" : "Tri : Volume décroissant") + "</option><option value=\"count\">" + HtmlEsc(isEnglish ? "Sort: Most files" : "Tri : Nb de fichiers") + "</option></select>");
            html.AppendLine("<button id=\"btnExpDirs\">&#x1F4C2; " + HtmlEsc(isEnglish ? "Expand page" : "Tout déplier (page)") + "</button>");
            html.AppendLine("<button id=\"btnColDirs\">&#x1F4C1; " + HtmlEsc(isEnglish ? "Collapse all" : "Tout replier") + "</button>");
            html.AppendLine("<span id=\"statDir\" style=\"font-weight:700;color:var(--mut);margin-left:auto\"></span>");
            html.AppendLine("</div>");
            html.AppendLine("<div id=\"dirList\"></div>");
            html.AppendLine("<div class=\"pager\"><div><select id=\"psDir\"><option value=\"25\" selected>25 " + HtmlEsc(isEnglish ? "folders" : "dossiers") + "</option><option value=\"50\">50</option><option value=\"100\">100</option><option value=\"0\">Tout / All</option></select></div>");
            html.AppendLine("<div class=\"pbtns\"><button id=\"dFirst\">|&lt;</button><button id=\"dPrev\">&lt;</button><span id=\"dInfo\">Page 1 / 1</span><button id=\"dNext\">&gt;</button><button id=\"dLast\">&gt;|</button></div></div>");
            html.AppendLine("</div>");

            // PANEL 3 : SUMMARY BY EXTENSION
            html.AppendLine("<div id=\"pnlStats\" class=\"panel\">");
            html.AppendLine("<div class=\"tipBox\">&#x1F4A1; " + HtmlEsc(isEnglish
                ? "How to retrieve an archived item from Azure Storage: search its folder or filename in Tab 1, click « Copy Azure path », paste it in Azure Storage Explorer to download it, or use TreeGauge -> Guided Safe Restore (4 Steps) with the archive's CSV manifest."
                : "Comment retrouver un élément archivé dans Azure Storage : recherchez le dossier ou le fichier dans l'onglet 1, cliquez sur « Copier chemin », collez le chemin dans Azure Storage Explorer pour le télécharger, ou utilisez TreeGauge -> Assistant de restauration guidé (4 étapes) avec le manifeste CSV.") + "</div>");
            html.AppendLine("<div class=\"tblWrap\"><table><thead><tr>");
            html.AppendLine("<th>" + HtmlEsc(isEnglish ? "Extension" : "Extension") + "</th>");
            html.AppendLine("<th class=\"num\">" + HtmlEsc(isEnglish ? "Files" : "Fichiers") + "</th>");
            html.AppendLine("<th class=\"num\">" + HtmlEsc(isEnglish ? "Total Volume" : "Volume total") + "</th>");
            html.AppendLine("<th class=\"num\">" + HtmlEsc(isEnglish ? "% of Archive" : "% de l'archive") + "</th>");
            html.AppendLine("<th>" + HtmlEsc(isEnglish ? "Quick Filter" : "Filtre rapide") + "</th>");
            html.AppendLine("</tr></thead><tbody id=\"tbStats\"></tbody></table></div>");
            html.AppendLine("</div>");

            html.AppendLine("</div><div id=\"toast\" class=\"toast\"></div><script>");
            html.Append("const DIRS="); html.Append(jsonDirs.ToString()); html.AppendLine(";");
            html.Append("const FILES="); html.Append(jsonFiles.ToString()); html.AppendLine(";");
            html.AppendLine("const IS_EN=" + (isEnglish ? "true" : "false") + ";");
            html.AppendLine("const ROOT_NAME=\"" + JsonEsc(rootName) + "\";");
            html.AppendLine("const TOTAL_BYTES=" + totalBytes.ToString() + ";");
            html.AppendLine("const STORE_PFX='treegauge_az_prefix_' + ROOT_NAME;");

            html.AppendLine("function fmt(b){if(b>=1099511627776)return(b/1099511627776).toFixed(2)+(IS_EN?' TB':' To');if(b>=1073741824)return(b/1073741824).toFixed(2)+(IS_EN?' GB':' Go');if(b>=1048576)return(b/1048576).toFixed(2)+(IS_EN?' MB':' Mo');if(b>=1024)return(b/1024).toFixed(1)+(IS_EN?' KB':' Ko');return b+(IS_EN?' B':' o');}");
            html.AppendLine("let toastTm=null;function showToast(m){const el=document.getElementById('toast');el.textContent=m;el.classList.add('show');clearTimeout(toastTm);toastTm=setTimeout(()=>el.classList.remove('show'),2000);}");
            html.AppendLine("function copyTxt(t,m){if(navigator.clipboard&&navigator.clipboard.writeText){navigator.clipboard.writeText(t).then(()=>showToast(m)).catch(()=>fbCopy(t,m));}else fbCopy(t,m);}");
            html.AppendLine("function fbCopy(t,m){const ta=document.createElement('textarea');ta.value=t;ta.style.position='fixed';ta.style.opacity='0';document.body.appendChild(ta);ta.select();try{document.execCommand('copy');showToast(m);}catch(e){}document.body.removeChild(ta);}");
            html.AppendLine("const azPrefixEl=document.getElementById('azPrefix');try{const sp=localStorage.getItem(STORE_PFX);if(sp)azPrefixEl.value=sp;}catch(e){}");
            html.AppendLine("function fullAz(rel){const p=(azPrefixEl.value||'').trim().replace(/\\\\/g,'/').replace(/\\/+$/,'');return p?(p+'/'+rel):rel;}");

            // Unified searchable items: folders + files
            html.AppendLine("const ITEMS=[];");
            html.AppendLine("for(let i=0;i<DIRS.length;i++){const d=DIRS[i];ITEMS.push({kind:'dir',name:d[0],azPath:d[1],ext:(d[2].toLocaleString()+(IS_EN?' file(s)':' fich.')+(d[3]>0?(' · '+d[3]+(IS_EN?' sub':' sous-d.')):'')),rawExt:'',size:d[4],mod:'',orig:d[5],hay:(d[0]+' '+d[1]+' '+d[5]).toLowerCase()});}");
            html.AppendLine("for(let i=0;i<FILES.length;i++){const f=FILES[i];ITEMS.push({kind:'file',name:f[0],azPath:f[2],ext:f[3],rawExt:f[3],size:f[4],mod:f[5],orig:f[6],hay:(f[0]+' '+f[1]+' '+f[2]+' '+f[3]+' '+f[6]).toLowerCase()});}");

            // Direct files by Azure folder for Tab 2
            html.AppendLine("const dirDirectFiles={};for(let i=0;i<FILES.length;i++){const dl=FILES[i][1].toLowerCase();if(!dirDirectFiles[dl])dirDirectFiles[dl]=[];dirDirectFiles[dl].push(i);}");

            // Extension dropdown & Tab 3 stats
            html.AppendLine("const extSel=document.getElementById('extAll');const extStats={};for(let i=0;i<FILES.length;i++){const e=FILES[i][3];if(!extStats[e])extStats[e]={c:0,b:0};extStats[e].c++;extStats[e].b+=FILES[i][4];}");
            html.AppendLine("const extSorted=Object.keys(extStats).sort((a,b)=>extStats[b].b-extStats[a].b);");
            html.AppendLine("extSorted.forEach(e=>{const o=document.createElement('option');o.value=e;o.textContent=e+' ('+extStats[e].c.toLocaleString()+')';extSel.appendChild(o);});");

            // Tab switching
            html.AppendLine("function switchTab(id){const map=[['tabSearch','pnlSearch','search'],['tabFolders','pnlFolders','folders'],['tabStats','pnlStats','stats']];for(let i=0;i<map.length;i++){const act=map[i][2]===id;document.getElementById(map[i][0]).classList.toggle('active',act);document.getElementById(map[i][1]).classList.toggle('active',act);}if(id==='folders')applyDirs();if(id==='stats')renderStats();}");
            html.AppendLine("document.getElementById('tabSearch').onclick=()=>switchTab('search');document.getElementById('tabFolders').onclick=()=>switchTab('folders');document.getElementById('tabStats').onclick=()=>switchTab('stats');");

            // TAB 1 logic
            html.AppendLine("let kindFilter='all',filt=[],sortCol='size',sortAsc=false,page=1,pageSize=500;");
            html.AppendLine("function setKind(k){kindFilter=k;['fKindAll','fKindDir','fKindFile'].forEach(id=>document.getElementById(id).classList.remove('active'));document.getElementById(k==='dir'?'fKindDir':(k==='file'?'fKindFile':'fKindAll')).classList.add('active');applyAll();}");
            html.AppendLine("document.getElementById('fKindAll').onclick=()=>setKind('all');document.getElementById('fKindDir').onclick=()=>setKind('dir');document.getElementById('fKindFile').onclick=()=>setKind('file');");
            html.AppendLine("function applyAll(){const qv=document.getElementById('qAll').value.trim().toLowerCase();const terms=qv?qv.split(/\\s+/):[];const ev=extSel.value;filt=[];let dCnt=0,fCnt=0,fBytes=0;");
            html.AppendLine("for(let i=0;i<ITEMS.length;i++){const it=ITEMS[i];if(kindFilter!=='all'&&it.kind!==kindFilter)continue;if(ev){if(it.kind!=='file'||it.rawExt!==ev)continue;}if(terms.length){let ok=true;for(let t=0;t<terms.length;t++){if(it.hay.indexOf(terms[t])<0){ok=false;break;}}if(!ok)continue;}filt.push(it);if(it.kind==='dir')dCnt++;else{fCnt++;fBytes+=it.size;}}");
            html.AppendLine("filt.sort((a,b)=>{const av=a[sortCol],bv=b[sortCol];let c=typeof av==='number'?(av-bv):String(av).localeCompare(String(bv));return sortAsc?c:-c;});page=1;");
            html.AppendLine("document.getElementById('statAll').textContent=dCnt.toLocaleString()+(IS_EN?' folder(s) • ':' dossier(s) • ')+fCnt.toLocaleString()+(IS_EN?' file(s) — ':' fichier(s) — ')+fmt(fBytes);renderAll();}");

            html.AppendLine("function renderAll(){const tb=document.getElementById('tbAll');tb.textContent='';const tp=pageSize<=0?1:Math.max(1,Math.ceil(filt.length/pageSize));if(page>tp)page=tp;if(page<1)page=1;const s=pageSize<=0?0:(page-1)*pageSize,e=pageSize<=0?filt.length:Math.min(filt.length,s+pageSize);const frag=document.createDocumentFragment();");
            html.AppendLine("for(let i=s;i<e;i++){const it=filt[i],tr=document.createElement('tr');const azFull=fullAz(it.azPath);");
            html.AppendLine("const tdK=document.createElement('td');const bdg=document.createElement('span');bdg.className='badge '+(it.kind==='dir'?'bDir':'bFile');bdg.textContent=it.kind==='dir'?(IS_EN?'📁 Folder':'📁 Dossier'):(IS_EN?'📄 File':'📄 Fichier');tdK.appendChild(bdg);tr.appendChild(tdK);");
            html.AppendLine("const tdN=document.createElement('td');tdN.style.fontWeight='600';tdN.textContent=it.name;tr.appendChild(tdN);");
            html.AppendLine("const tdAz=document.createElement('td');tdAz.className='mono';tdAz.textContent=azFull;tr.appendChild(tdAz);");
            html.AppendLine("const tdE=document.createElement('td');tdE.textContent=it.ext;tr.appendChild(tdE);");
            html.AppendLine("const tdS=document.createElement('td');tdS.className='num';tdS.textContent=fmt(it.size);tr.appendChild(tdS);");
            html.AppendLine("const tdM=document.createElement('td');tdM.textContent=it.mod;tr.appendChild(tdM);");
            html.AppendLine("const tdO=document.createElement('td');tdO.className='mono';tdO.textContent=it.orig;tr.appendChild(tdO);");
            html.AppendLine("const tdA=document.createElement('td');const btn=document.createElement('button');btn.className='pri';btn.textContent=IS_EN?'📋 Copy path':'📋 Copier chemin';btn.onclick=()=>copyTxt(fullAz(it.azPath),(IS_EN?'Azure path copied: ':'Chemin Azure copié : ')+fullAz(it.azPath));tdA.appendChild(btn);tr.appendChild(tdA);");
            html.AppendLine("frag.appendChild(tr);}tb.appendChild(frag);");
            html.AppendLine("document.getElementById('pInfo').textContent='Page '+page+' / '+tp+' ('+filt.length.toLocaleString()+')';document.getElementById('pFirst').disabled=page<=1;document.getElementById('pPrev').disabled=page<=1;document.getElementById('pNext').disabled=page>=tp;document.getElementById('pLast').disabled=page>=tp;}");

            html.AppendLine("document.getElementById('qAll').addEventListener('input',applyAll);extSel.addEventListener('change',applyAll);");
            html.AppendLine("document.getElementById('btnClearAll').onclick=()=>{document.getElementById('qAll').value='';extSel.value='';setKind('all');};");
            html.AppendLine("document.getElementById('psAll').addEventListener('change',e=>{pageSize=parseInt(e.target.value,10)||0;page=1;renderAll();});");
            html.AppendLine("document.getElementById('pFirst').onclick=()=>{page=1;renderAll();};document.getElementById('pPrev').onclick=()=>{page--;renderAll();};document.getElementById('pNext').onclick=()=>{page++;renderAll();};document.getElementById('pLast').onclick=()=>{page=999999;renderAll();};");
            html.AppendLine("document.querySelectorAll('#pnlSearch th[data-k]').forEach(th=>th.addEventListener('click',()=>{const k=th.getAttribute('data-k');if(sortCol===k)sortAsc=!sortAsc;else{sortCol=k;sortAsc=(k!=='size');}applyAll();}));");

            html.AppendLine("document.getElementById('btnCsvAll').onclick=()=>{const esc=v=>{let s=String(v==null?'':v).replace(/[\\r\\n]+/g,' ');if(/^[\\s]*[=+\\-@\\t]/.test(s))s=\"'\"+s;return '\"'+s.replace(/\"/g,'\"\"')+'\"';};const lines=[IS_EN?'Type;Name;AzurePath;ExtensionOrItems;SizeBytes;Modified;OriginalPath':'Type;Nom;CheminAzure;ExtensionOuContenu;TailleOctets;ModifieLe;CheminOrigine'];for(let i=0;i<filt.length;i++){const it=filt[i];lines.push([esc(it.kind==='dir'?(IS_EN?'Folder':'Dossier'):(IS_EN?'File':'Fichier')),esc(it.name),esc(fullAz(it.azPath)),esc(it.ext),it.size,esc(it.mod),esc(it.orig)].join(';'));}const blob=new Blob(['\\uFEFF'+lines.join('\\r\\n')],{type:'text/csv;charset=utf-8;'});const a=document.createElement('a');a.href=URL.createObjectURL(blob);a.download='TreeGauge_Azure_Index_'+ROOT_NAME+'.csv';a.click();};");

            // TAB 2 logic (Folder Explorer)
            html.AppendLine("let dirFilt=[],dPage=1,dPageSize=25;");
            html.AppendLine("function applyDirs(){const q=document.getElementById('qDir').value.trim().toLowerCase();const sm=document.getElementById('sortDir').value;dirFilt=[];");
            html.AppendLine("for(let i=0;i<DIRS.length;i++){const d=DIRS[i];const dl=d[1].toLowerCase();const fls=dirDirectFiles[dl]||[];const dMatch=!q||dl.indexOf(q)>=0||d[5].toLowerCase().indexOf(q)>=0;let mFls=[];if(dMatch)mFls=fls;else{for(let j=0;j<fls.length;j++){const f=FILES[fls[j]];if((f[0]+' '+f[3]).toLowerCase().indexOf(q)>=0)mFls.push(fls[j]);}}if(dMatch||mFls.length>0)dirFilt.push({d:d,fls:mFls});}");
            html.AppendLine("if(sm==='size')dirFilt.sort((a,b)=>b.d[4]-a.d[4]);else if(sm==='count')dirFilt.sort((a,b)=>b.d[2]-a.d[2]);else dirFilt.sort((a,b)=>a.d[1].localeCompare(b.d[1]));");
            html.AppendLine("document.getElementById('statDir').textContent=dirFilt.length.toLocaleString()+' / '+DIRS.length.toLocaleString()+(IS_EN?' folder(s)':' dossier(s)');dPage=1;renderDirs();}");

            html.AppendLine("function renderDirs(){const box=document.getElementById('dirList');box.textContent='';const tp=dPageSize<=0?1:Math.max(1,Math.ceil(dirFilt.length/dPageSize));if(dPage>tp)dPage=tp;if(dPage<1)dPage=1;const s=dPageSize<=0?0:(dPage-1)*dPageSize,e=dPageSize<=0?dirFilt.length:Math.min(dirFilt.length,s+dPageSize);const frag=document.createDocumentFragment();");
            html.AppendLine("for(let i=s;i<e;i++){const item=dirFilt[i],d=item.d,fls=item.fls;const card=document.createElement('div');card.className='dirCard';const hdr=document.createElement('div');hdr.className='dirHdr';");
            html.AppendLine("const left=document.createElement('div');left.style.flex='1';left.style.minWidth='260px';const sp=document.createElement('span');sp.className='mono';sp.style.fontWeight='700';sp.textContent='▸ 📁 '+fullAz(d[1]);left.appendChild(sp);");
            html.AppendLine("const meta=document.createElement('span');meta.style.marginLeft='10px';meta.style.fontSize='12px';meta.style.color='var(--mut)';meta.textContent='('+d[2].toLocaleString()+(IS_EN?' file(s) total — ':' fichier(s) total — ')+fmt(d[4])+' · '+fls.length.toLocaleString()+(IS_EN?' direct)':' direct(s))');left.appendChild(meta);hdr.appendChild(left);");
            html.AppendLine("const bCp=document.createElement('button');bCp.className='pri';bCp.textContent=IS_EN?'📋 Copy Azure folder':'📋 Copier dossier Azure';bCp.onclick=(ev)=>{ev.stopPropagation();copyTxt(fullAz(d[1]),(IS_EN?'Copied: ':'Copié : ')+fullAz(d[1]));};hdr.appendChild(bCp);card.appendChild(hdr);");
            html.AppendLine("const body=document.createElement('div');body.className='dirBody';let built=false;");
            html.AppendLine("function buildBody(){if(built)return;built=true;if(!fls.length){const p=document.createElement('div');p.style.padding='10px 14px';p.style.color='var(--mut)';p.textContent=IS_EN?'No direct files in this folder (files are inside subfolders).':'Aucun fichier direct dans ce dossier (les fichiers sont dans ses sous-dossiers).';body.appendChild(p);return;}const tbl=document.createElement('table');const th=document.createElement('thead');const htr=document.createElement('tr');const cols=IS_EN?['File name','Ext.','Size','Modified','Azure path']:['Nom du fichier','Ext.','Taille','Modifié le','Chemin Azure'];for(let c=0;c<cols.length;c++){const cel=document.createElement('th');cel.textContent=cols[c];if(c===2)cel.className='num';htr.appendChild(cel);}th.appendChild(htr);tbl.appendChild(th);const tb=document.createElement('tbody');for(let j=0;j<fls.length;j++){const f=FILES[fls[j]],tr=document.createElement('tr');const vals=[f[0],f[3],fmt(f[4]),f[5]];for(let v=0;v<vals.length;v++){const td=document.createElement('td');td.textContent=vals[v];if(v===2)td.className='num';tr.appendChild(td);}const tdB=document.createElement('td');const b=document.createElement('button');b.textContent=IS_EN?'📋 Copy':'📋 Copier';b.onclick=()=>copyTxt(fullAz(f[2]),(IS_EN?'Copied: ':'Copié : ')+fullAz(f[2]));tdB.appendChild(b);tr.appendChild(tdB);tb.appendChild(tr);}tbl.appendChild(tb);body.appendChild(tbl);}");
            html.AppendLine("hdr.onclick=()=>{const op=card.classList.toggle('open');sp.textContent=(op?'▾ 📁 ':'▸ 📁 ')+fullAz(d[1]);if(op)buildBody();};card._open=()=>{card.classList.add('open');sp.textContent='▾ 📁 '+fullAz(d[1]);buildBody();};card._close=()=>{card.classList.remove('open');sp.textContent='▸ 📁 '+fullAz(d[1]);};");
            html.AppendLine("card.appendChild(body);frag.appendChild(card);}box.appendChild(frag);");
            html.AppendLine("document.getElementById('dInfo').textContent='Page '+dPage+' / '+tp+' ('+dirFilt.length.toLocaleString()+')';document.getElementById('dFirst').disabled=dPage<=1;document.getElementById('dPrev').disabled=dPage<=1;document.getElementById('dNext').disabled=dPage>=tp;document.getElementById('dLast').disabled=dPage>=tp;}");

            html.AppendLine("document.getElementById('qDir').addEventListener('input',applyDirs);document.getElementById('sortDir').addEventListener('change',applyDirs);");
            html.AppendLine("document.getElementById('psDir').addEventListener('change',e=>{dPageSize=parseInt(e.target.value,10)||0;dPage=1;renderDirs();});");
            html.AppendLine("document.getElementById('dFirst').onclick=()=>{dPage=1;renderDirs();};document.getElementById('dPrev').onclick=()=>{dPage--;renderDirs();};document.getElementById('dNext').onclick=()=>{dPage++;renderDirs();};document.getElementById('dLast').onclick=()=>{dPage=999999;renderDirs();};");
            html.AppendLine("document.getElementById('btnExpDirs').onclick=()=>{document.querySelectorAll('#dirList .dirCard').forEach(c=>{if(c._open)c._open();});};");
            html.AppendLine("document.getElementById('btnColDirs').onclick=()=>{document.querySelectorAll('#dirList .dirCard').forEach(c=>{if(c._close)c._close();});};");

            // TAB 3 logic (Extension summary)
            html.AppendLine("let statsBuilt=false;function renderStats(){if(statsBuilt)return;statsBuilt=true;const tb=document.getElementById('tbStats');tb.textContent='';const frag=document.createDocumentFragment();for(let i=0;i<extSorted.length;i++){const e=extSorted[i],st=extStats[e],tr=document.createElement('tr');const pct=TOTAL_BYTES>0?((st.b*100)/TOTAL_BYTES).toFixed(1)+' %':'0 %';const vals=[e,st.c.toLocaleString(),fmt(st.b),pct];for(let v=0;v<vals.length;v++){const td=document.createElement('td');td.textContent=vals[v];if(v>=1)td.className='num';if(v===0)td.style.fontWeight='700';tr.appendChild(td);}const tdA=document.createElement('td');const b=document.createElement('button');b.className='pri';b.textContent=IS_EN?'🔍 Show files':'🔍 Voir les fichiers';b.onclick=()=>{extSel.value=e;setKind('file');switchTab('search');};tdA.appendChild(b);tr.appendChild(tdA);frag.appendChild(tr);}tb.appendChild(frag);}");

            // Prefix & Theme events
            html.AppendLine("azPrefixEl.addEventListener('input',()=>{try{localStorage.setItem(STORE_PFX,azPrefixEl.value);}catch(e){}renderAll();if(document.getElementById('pnlFolders').classList.contains('active'))renderDirs();});");
            html.AppendLine("document.getElementById('btnClearPrefix').onclick=()=>{azPrefixEl.value='';try{localStorage.removeItem(STORE_PFX);}catch(e){}renderAll();if(document.getElementById('pnlFolders').classList.contains('active'))renderDirs();};");
            html.AppendLine("document.getElementById('btnTheme').onclick=()=>document.body.classList.toggle('dark');");
            html.AppendLine("applyAll();</script></body></html>");

            if (NativeWin32.FileExistsSafe(outputHtmlPath) && !IsReparsePointFile(outputHtmlPath))
                NativeWin32.DeleteFileSafe(outputHtmlPath);
            using (var fs = NativeWin32.OpenWriteStreamSafe(outputHtmlPath, 65536))
            using (var sw = new StreamWriter(fs, new System.Text.UTF8Encoding(true)))
            {
                sw.Write(html.ToString());
            }
            return outputHtmlPath;
        }

        private static string SanitizeFileSegment(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Archive";
            char[] inv = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                bool bad = c == ' ' || c == ';' || c == ',';
                if (!bad)
                {
                    for (int j = 0; j < inv.Length; j++) { if (inv[j] == c) { bad = true; break; } }
                }
                sb.Append(bad ? '_' : c);
            }
            string s = sb.ToString().Trim('_');
            if (s.Length > 48) s = s.Substring(0, 48);
            return string.IsNullOrEmpty(s) ? "Archive" : s;
        }

        /// <summary>
        /// Génère une simulation à blanc (0 fichier copié/modifié) dans un dossier dédié (soumis à la politique DLP entreprise) :
        ///   1) CSV complet de tous les fichiers qui seront archivés (UTF-8 BOM, séparateur ';', anti-injection CSV)
        ///   2) Rapport HTML autonome clair avec état AVANT / ARCHIVÉ / APRÈS par dossier + liste complète des fichiers pour validation.
        /// </summary>
        public static GuidedSimulationResult GenerateGuidedSimulationReport(
            GuidedArchivePreview preview,
            string selectedTempParentDir,
            DateTime timestamp,
            bool isEnglish)
        {
            if (preview == null)
                throw new InvalidOperationException(isEnglish ? "No archiving simulation data available." : "Aucune donnée de simulation disponible.");

            string dlpErr;
            if (!ValidateEnterpriseStorageDestination(selectedTempParentDir, isEnglish, out dlpErr))
                throw new InvalidOperationException(dlpErr);

            string folderA = string.IsNullOrWhiteSpace(preview.SourceFolderName) ? "Archive" : preview.SourceFolderName;
            string safeFolderA = SanitizeFileSegment(folderA);
            string stamp = timestamp.ToString("yyyyMMdd_HHmmss");

            string simDir = NativeWin32.CombinePathSafe(NormalizeRoot(selectedTempParentDir), "Simulation_Archivage_" + safeFolderA + "_" + stamp);
            NativeWin32.CreateDirectoryRecursiveSafe(simDir);

            string plannedArchiveRoot = ComputeTimestampedArchiveFolderA(preview.SourceRoot, selectedTempParentDir, timestamp);
            string srcPrefix = NormalizeRoot(preview.SourceRoot);
            if (!srcPrefix.EndsWith("\\", StringComparison.Ordinal)) srcPrefix += "\\";

            int beforeFiles = preview.ArchiveFilesCount + preview.LivingFilesCount + preview.SkippedTempFilesCount;
            long beforeBytes = preview.ArchiveBytes + preview.LivingBytes + preview.SkippedTempBytes;
            int afterFiles = preview.LivingFilesCount + preview.SkippedTempFilesCount;
            long afterBytes = preview.LivingBytes + preview.SkippedTempBytes;
            int foldersTotal = preview.SimulatedFolders != null ? preview.SimulatedFolders.Count : 0;
            int foldersEmptied = 0;
            if (preview.SimulatedFolders != null)
            {
                for (int i = 0; i < preview.SimulatedFolders.Count; i++)
                    if (preview.SimulatedFolders[i].WillBecomeEmpty) foldersEmptied++;
            }

            // 1. Écriture du CSV complet des données qui seront archivées
            string csvPath = NativeWin32.CombinePathSafe(simDir, "TreeGauge_Simulation_Archivage_" + safeFolderA + "_" + stamp + ".csv");
            var csvLines = new List<string>((preview.SimulatedFiles != null ? preview.SimulatedFiles.Count : 0) + 1);
            csvLines.Add(isEnglish
                ? "Status;FileName;RelativeFolder;Extension;SizeBytes;Size;LastModified;LastAccessed;LongPathRisk;OriginalPath;PlannedArchivePath"
                : "Statut;NomFichier;SousDossierRelatif;Extension;TailleOctets;Taille;ModifieLe;DernierAcces;RisqueCheminLong;CheminOrigine;CheminArchivePrevu");

            var jsonFiles = new StringBuilder((preview.SimulatedFiles != null ? preview.SimulatedFiles.Count : 0) * 150 + 64);
            jsonFiles.Append("[");
            if (preview.SimulatedFiles != null)
            {
                for (int i = 0; i < preview.SimulatedFiles.Count; i++)
                {
                    var f = preview.SimulatedFiles[i];
                    string relBelow = f.OriginalPath.StartsWith(srcPrefix, StringComparison.OrdinalIgnoreCase)
                        ? f.OriginalPath.Substring(srcPrefix.Length).TrimStart('\\')
                        : f.FileName;
                    string plannedTarget = NativeWin32.CombinePathSafe(plannedArchiveRoot, relBelow);
                    bool longRisk = f.IsLongPathRisk || plannedTarget.Length > 255;

                    csvLines.Add(string.Join(";", new string[] {
                        CsvQuoteSafe(isEnglish ? "TO_ARCHIVE" : "A_ARCHIVER"),
                        CsvQuoteSafe(f.FileName),
                        CsvQuoteSafe(f.RelDir),
                        CsvQuoteSafe(f.Extension),
                        f.SizeBytes.ToString(),
                        CsvQuoteSafe(FolderNode.FormatBytes(f.SizeBytes)),
                        CsvQuoteSafe(f.ModifiedStr),
                        CsvQuoteSafe(f.AccessStr),
                        longRisk ? (isEnglish ? "YES" : "OUI") : (isEnglish ? "NO" : "NON"),
                        CsvQuoteSafe(f.OriginalPath),
                        CsvQuoteSafe(plannedTarget)
                    }));

                    if (i > 0) jsonFiles.Append(",");
                    jsonFiles.Append("[\"");
                    jsonFiles.Append(JsonEsc(f.FileName));
                    jsonFiles.Append("\",\"");
                    jsonFiles.Append(JsonEsc(f.RelDir));
                    jsonFiles.Append("\",\"");
                    jsonFiles.Append(JsonEsc(f.Extension));
                    jsonFiles.Append("\",");
                    jsonFiles.Append(f.SizeBytes.ToString());
                    jsonFiles.Append(",\"");
                    jsonFiles.Append(JsonEsc(f.ModifiedStr ?? ""));
                    jsonFiles.Append("\",\"");
                    jsonFiles.Append(JsonEsc(f.AccessStr ?? ""));
                    jsonFiles.Append("\",");
                    jsonFiles.Append(longRisk ? "1" : "0");
                    jsonFiles.Append(",\"");
                    jsonFiles.Append(JsonEsc(f.OriginalPath));
                    jsonFiles.Append("\",\"");
                    jsonFiles.Append(JsonEsc(plannedTarget));
                    jsonFiles.Append("\"]");
                }
            }
            jsonFiles.Append("]");
            File.WriteAllLines(csvPath, csvLines.ToArray(), new UTF8Encoding(true));

            // 2. Construction JSON Avant/Après par dossier
            var jsonDirs = new StringBuilder(foldersTotal * 120 + 64);
            jsonDirs.Append("[");
            if (preview.SimulatedFolders != null)
            {
                for (int i = 0; i < preview.SimulatedFolders.Count; i++)
                {
                    var d = preview.SimulatedFolders[i];
                    if (i > 0) jsonDirs.Append(",");
                    string impact = d.WillBecomeEmpty ? "full" : (d.ArchiveFiles > 0 ? "partial" : "intact");
                    jsonDirs.Append("[\"");
                    jsonDirs.Append(JsonEsc(d.RelDirPath));
                    jsonDirs.Append("\",");
                    jsonDirs.Append(d.BeforeFiles.ToString());
                    jsonDirs.Append(",");
                    jsonDirs.Append(d.BeforeBytes.ToString());
                    jsonDirs.Append(",");
                    jsonDirs.Append(d.ArchiveFiles.ToString());
                    jsonDirs.Append(",");
                    jsonDirs.Append(d.ArchiveBytes.ToString());
                    jsonDirs.Append(",");
                    jsonDirs.Append(d.AfterFiles.ToString());
                    jsonDirs.Append(",");
                    jsonDirs.Append(d.AfterBytes.ToString());
                    jsonDirs.Append(",\"");
                    jsonDirs.Append(impact);
                    jsonDirs.Append("\"]");
                }
            }
            jsonDirs.Append("]");

            double pctArchBytes = beforeBytes > 0 ? Math.Round((preview.ArchiveBytes * 100.0) / beforeBytes, 1) : 0.0;
            double pctAfterBytes = beforeBytes > 0 ? Math.Round((afterBytes * 100.0) / beforeBytes, 1) : 0.0;
            double pctArchFiles = beforeFiles > 0 ? Math.Round((preview.ArchiveFilesCount * 100.0) / beforeFiles, 1) : 0.0;
            string critLbl = preview.UseAccessDate
                ? (isEnglish ? "Files not accessed" : "Données non accédées")
                : (isEnglish ? "Files not modified" : "Données non modifiées");
            string ageLbl = preview.InactiveMonths <= 0
                ? (isEnglish ? "100% of folder (all files)" : "100 % du dossier (tous les fichiers)")
                : (isEnglish
                    ? ("> " + preview.InactiveMonths + " months (before " + preview.CutoffDate.ToString("yyyy-MM-dd") + ")")
                    : ("> " + preview.InactiveMonths + " mois (avant le " + preview.CutoffDate.ToString("dd/MM/yyyy") + ")"));

            string htmlPath = NativeWin32.CombinePathSafe(simDir, "TreeGauge_Simulation_Avant_Apres_" + safeFolderA + "_" + stamp + ".html");
            string title = isEnglish
                ? ("TreeGauge 1.0.0 — Archiving Simulation Report (Before / After Validation) — " + folderA)
                : ("TreeGauge 1.0.0 — Simulation d'Archivage (Validation Avant / Après) — " + folderA);

            var html = new StringBuilder(jsonFiles.Length + jsonDirs.Length + 18000);
            html.AppendLine("<!DOCTYPE html>");
            html.AppendLine("<html lang=\"" + (isEnglish ? "en" : "fr") + "\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
            html.AppendLine("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'; connect-src 'none';\">");
            html.AppendLine("<title>" + HtmlEsc(title) + "</title>");
            html.AppendLine("<style>");
            html.AppendLine(":root{--bg:#f1f5f9;--card:#ffffff;--bd:#cbd5e1;--fg:#0f172a;--mut:#64748b;--acc:#2563eb;--arch:#0284c7;--keep:#059669;--warn:#d97706;--row:#f8fafc;--inp:#ffffff;--b1:#dbeafe;--f1:#1d4ed8;--b2:#fef3c7;--f2:#b45309;--b3:#d1fae5;--f3:#047857}");
            html.AppendLine("body.dark{--bg:#0f172a;--card:#1e293b;--bd:#334155;--fg:#f1f5f9;--mut:#94a3b8;--acc:#3b82f6;--arch:#38bdf8;--keep:#34d399;--warn:#fbbf24;--row:#263348;--inp:#0f172a;--b1:#1e3a8a;--f1:#93c5fd;--b2:#78350f;--f2:#fde68a;--b3:#064e3b;--f3:#6ee7b7}");
            html.AppendLine("*{box-sizing:border-box}body{margin:0;padding:18px;font-family:'Segoe UI',system-ui,sans-serif;background:var(--bg);color:var(--fg);font-size:13px}");
            html.AppendLine(".wrap{max-width:1500px;margin:0 auto}.banner{background:linear-gradient(135deg,#1d4ed8,#0284c7);color:#fff;border-radius:12px;padding:16px 20px;margin-bottom:14px;display:flex;justify-content:space-between;align-items:flex-start;gap:12px;flex-wrap:wrap}");
            html.AppendLine(".banner h1{margin:0 0 4px;font-size:19px}.banner p{margin:0;opacity:.93;font-size:12.4px}");
            html.AppendLine(".card{background:var(--card);border:1px solid var(--bd);border-radius:11px;padding:15px 18px;margin-bottom:14px}");
            html.AppendLine(".grid3{display:grid;grid-template-columns:repeat(auto-fit,minmax(260px,1fr));gap:12px;margin-bottom:14px}");
            html.AppendLine(".kpiBox{border-radius:10px;padding:14px 16px;border:1.5px solid var(--bd);background:var(--card)}");
            html.AppendLine(".kpiBefore{border-left:5px solid #475569}.kpiArch{border-left:5px solid var(--arch)}.kpiAfter{border-left:5px solid var(--keep)}");
            html.AppendLine(".kpiLbl{font-size:11px;font-weight:800;text-transform:uppercase;letter-spacing:.45px;color:var(--mut);margin-bottom:4px}");
            html.AppendLine(".kpiVal{font-size:21px;font-weight:800;margin-bottom:3px}.kpiSub{font-size:12px;color:var(--mut);line-height:1.45}");
            html.AppendLine(".barVis{height:22px;border-radius:999px;overflow:hidden;display:flex;background:#e2e8f0;margin:8px 0 6px;border:1px solid var(--bd)}");
            html.AppendLine(".segArch{background:linear-gradient(90deg,#0284c7,#2563eb);color:#fff;font-size:11px;font-weight:700;display:flex;align-items:center;justify-content:center;white-space:nowrap;overflow:hidden}");
            html.AppendLine(".segKeep{background:linear-gradient(90deg,#10b981,#059669);color:#fff;font-size:11px;font-weight:700;display:flex;align-items:center;justify-content:center;white-space:nowrap;overflow:hidden}");
            html.AppendLine(".metaGrid{display:grid;grid-template-columns:repeat(auto-fit,minmax(240px,1fr));gap:8px;font-size:12px}.metaIt{background:var(--bg);border:1px solid var(--bd);border-radius:7px;padding:8px 11px}.metaIt b{display:block;font-size:10.5px;color:var(--mut);text-transform:uppercase;margin-bottom:2px}");
            html.AppendLine(".tabs{display:flex;gap:8px;flex-wrap:wrap;margin-bottom:12px}.tab{background:var(--card);color:var(--fg);border:1px solid var(--bd);border-radius:8px;padding:9px 16px;font-weight:700;cursor:pointer}.tab.active{background:var(--acc);color:#fff;border-color:var(--acc)}");
            html.AppendLine(".panel{display:none}.panel.active{display:block}");
            html.AppendLine(".bar{display:flex;gap:8px;flex-wrap:wrap;align-items:center;background:var(--card);border:1px solid var(--bd);border-radius:10px;padding:10px 14px;margin-bottom:10px}");
            html.AppendLine("input[type=search],select{background:var(--inp);color:var(--fg);border:1px solid var(--bd);border-radius:6px;padding:7px 10px;font-size:13px}input[type=search]{flex:1;min-width:250px}");
            html.AppendLine("button{background:var(--card);color:var(--fg);border:1px solid var(--bd);border-radius:6px;padding:7px 12px;cursor:pointer;font-weight:600;font-size:12.3px}button.pri{background:var(--acc);color:#fff;border-color:var(--acc)}button:disabled{opacity:.42;cursor:default}");
            html.AppendLine(".pills{display:flex;gap:5px;flex-wrap:wrap}.pill{padding:6px 11px;border-radius:999px;font-size:12px}.pill.active{background:var(--acc);color:#fff;border-color:var(--acc)}");
            html.AppendLine(".tblWrap{background:var(--card);border:1px solid var(--bd);border-radius:10px;overflow:auto;max-height:64vh}");
            html.AppendLine("table{width:100%;border-collapse:collapse}th,td{padding:7px 10px;text-align:left;border-bottom:1px solid var(--bd);vertical-align:top}");
            html.AppendLine("th{position:sticky;top:0;background:var(--card);cursor:pointer;user-select:none;font-size:11.6px;color:var(--mut);white-space:nowrap;z-index:2}th:hover{color:var(--acc)}tr:hover td{background:var(--row)}");
            html.AppendLine(".mono{font-family:Consolas,monospace;font-size:11.6px;word-break:break-all}.num{text-align:right;white-space:nowrap;font-variant-numeric:tabular-nums}");
            html.AppendLine(".badge{display:inline-block;padding:2px 8px;border-radius:999px;font-size:11px;font-weight:700;white-space:nowrap}.bFull{background:var(--b1);color:var(--f1)}.bPart{background:var(--b2);color:var(--f2)}.bKeep{background:var(--b3);color:var(--f3)}.bWarn{background:#fee2e2;color:#b91c1c}");
            html.AppendLine(".pager{display:flex;align-items:center;justify-content:space-between;gap:8px;flex-wrap:wrap;margin-top:10px;background:var(--card);border:1px solid var(--bd);border-radius:8px;padding:8px 12px}.pbtns{display:flex;align-items:center;gap:6px}");
            html.AppendLine(".chkRow{display:flex;align-items:center;gap:10px;padding:8px 0;border-bottom:1px solid var(--bd);font-size:13px}");
            html.AppendLine("@media print{.tabs,.bar,.pager,.noPrint{display:none!important}.panel{display:block!important}.tblWrap{max-height:none!important;overflow:visible!important}}");
            html.AppendLine("</style></head><body><div class=\"wrap\">");

            // TOP BANNER
            html.AppendLine("<div class=\"banner\"><div>");
            html.AppendLine("<h1>&#x1F50D; " + HtmlEsc(isEnglish ? "ARCHIVING SIMULATION REPORT — BEFORE / AFTER VALIDATION" : "SIMULATION D'ARCHIVAGE — RAPPORT DE VALIDATION AVANT / APRÈS") + "</h1>");
            html.AppendLine("<p>" + HtmlEsc(isEnglish
                ? "Dry-run preview ONLY: 0 file copied, 0 file modified, 0 file deleted. Review this Before/After breakdown with your business team before launching the safe archive copy."
                : "Simulation à blanc UNIQUEMENT : 0 fichier copié, 0 fichier modifié, 0 fichier supprimé. Faites valider cet état Avant / Après avant de lancer la copie d'archivage sécurisée.") + "</p>");
            html.AppendLine("</div><div class=\"noPrint\" style=\"display:flex;gap:8px\"><button id=\"btnPrint\">&#x1F5A8; " + HtmlEsc(isEnglish ? "Print / PDF" : "Imprimer / PDF") + "</button><button id=\"btnTheme\">&#x1F313; " + HtmlEsc(isEnglish ? "Dark / Light" : "Clair / Sombre") + "</button></div></div>");

            // BEFORE / ARCHIVED / AFTER KPI CARDS
            html.AppendLine("<div class=\"grid3\">");
            html.AppendLine("<div class=\"kpiBox kpiBefore\"><div class=\"kpiLbl\">1. " + HtmlEsc(isEnglish ? "BEFORE ARCHIVING (CURRENT STATE)" : "AVANT ARCHIVAGE (ÉTAT ACTUEL)") + "</div>");
            html.AppendLine("<div class=\"kpiVal\">" + HtmlEsc(FolderNode.FormatBytes(beforeBytes)) + "</div>");
            html.AppendLine("<div class=\"kpiSub\">" + beforeFiles.ToString("N0") + (isEnglish ? " total file(s)" : " fichier(s) au total") + " &bull; " + foldersTotal.ToString("N0") + (isEnglish ? " folder(s)" : " dossier(s)") + "</div></div>");

            html.AppendLine("<div class=\"kpiBox kpiArch\"><div class=\"kpiLbl\">2. " + HtmlEsc(isEnglish ? "DATA TO BE ARCHIVED" : "DONNÉES QUI SERONT ARCHIVÉES") + "</div>");
            html.AppendLine("<div class=\"kpiVal\" style=\"color:var(--arch)\">" + HtmlEsc(FolderNode.FormatBytes(preview.ArchiveBytes)) + " (" + pctArchBytes.ToString("0.0") + " %)</div>");
            html.AppendLine("<div class=\"kpiSub\">" + preview.ArchiveFilesCount.ToString("N0") + (isEnglish ? " file(s) (" : " fichier(s) (") + pctArchFiles.ToString("0.0") + " %) &bull; " + foldersEmptied.ToString("N0") + (isEnglish ? " folder(s) 100% emptied after cleanup" : " dossier(s) totalement vidé(s) après nettoyage") + "</div></div>");

            html.AppendLine("<div class=\"kpiBox kpiAfter\"><div class=\"kpiLbl\">3. " + HtmlEsc(isEnglish ? "AFTER ARCHIVING (KEPT AT SOURCE)" : "APRÈS ARCHIVAGE (CONSERVÉ À LA SOURCE)") + "</div>");
            html.AppendLine("<div class=\"kpiVal\" style=\"color:var(--keep)\">" + HtmlEsc(FolderNode.FormatBytes(afterBytes)) + " (" + pctAfterBytes.ToString("0.0") + " %)</div>");
            html.AppendLine("<div class=\"kpiSub\">" + preview.LivingFilesCount.ToString("N0") + (isEnglish ? " living file(s) untouched" : " fichier(s) vivant(s) intact(s)") + (preview.SkippedTempFilesCount > 0 ? (" + " + preview.SkippedTempFilesCount.ToString("N0") + (isEnglish ? " skipped temp" : " temp. ignoré(s)")) : "") + "</div></div>");
            html.AppendLine("</div>");

            // PROPORTIONAL VISUAL BAR + SIMULATION PARAMETERS
            html.AppendLine("<div class=\"card\">");
            html.AppendLine("<div style=\"display:flex;justify-content:space-between;font-weight:700;font-size:12px\"><span>&#x1F4E6; " + HtmlEsc(isEnglish ? "Archived volume: " : "Volume archivé : ") + FolderNode.FormatBytes(preview.ArchiveBytes) + " (" + pctArchBytes.ToString("0.0") + " %)</span><span>&#x2705; " + HtmlEsc(isEnglish ? "Remaining at source: " : "Conservé à la source : ") + FolderNode.FormatBytes(afterBytes) + " (" + pctAfterBytes.ToString("0.0") + " %)</span></div>");
            string wArch = pctArchBytes.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%";
            string wKeep = Math.Max(0.0, 100.0 - pctArchBytes).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%";
            html.AppendLine("<div class=\"barVis\"><div class=\"segArch\" style=\"width:" + wArch + "\">" + (pctArchBytes >= 10 ? (pctArchBytes.ToString("0.0") + " %") : "") + "</div><div class=\"segKeep\" style=\"width:" + wKeep + "\">" + (pctAfterBytes >= 10 ? (pctAfterBytes.ToString("0.0") + " %") : "") + "</div></div>");
            html.AppendLine("<div class=\"metaGrid\" style=\"margin-top:10px\">");
            html.AppendLine("<div class=\"metaIt\"><b>" + HtmlEsc(isEnglish ? "Source folder" : "Dossier source analysé") + "</b><span class=\"mono\">" + HtmlEsc(preview.SourceRoot) + "</span></div>");
            html.AppendLine("<div class=\"metaIt\"><b>" + HtmlEsc(isEnglish ? "Planned timestamped archive folder" : "Dossier d'archive horodaté prévu") + "</b><span class=\"mono\">" + HtmlEsc(plannedArchiveRoot) + "</span></div>");
            html.AppendLine("<div class=\"metaIt\"><b>" + HtmlEsc(isEnglish ? "Archiving rule" : "Règle de sélection") + "</b>" + HtmlEsc(critLbl + " — " + ageLbl) + "</div>");
            html.AppendLine("<div class=\"metaIt\"><b>" + HtmlEsc(isEnglish ? "Temp filter & Long paths" : "Filtre temp. & Chemins longs") + "</b>" + HtmlEsc((preview.SkipTempSystemFiles ? (isEnglish ? "Skip temp/system ON" : "Exclusion temp./système ACTIVE") : (isEnglish ? "Temp files included" : "Fichiers temp. inclus")) + " • " + preview.LongPathRiskCount.ToString("N0") + (isEnglish ? " path(s) > 255 chars" : " chemin(s) > 255 car.")) + "</div>");
            html.AppendLine("</div></div>");

            // TABS
            html.AppendLine("<div class=\"tabs\">");
            html.AppendLine("<button id=\"tabDirs\" class=\"tab active\">&#x1F4CA; " + HtmlEsc(isEnglish ? "Before / After by Folder (" + foldersTotal.ToString("N0") + ")" : "État Avant / Après par dossier (" + foldersTotal.ToString("N0") + ")") + "</button>");
            html.AppendLine("<button id=\"tabFiles\" class=\"tab\">&#x1F4C4; " + HtmlEsc(isEnglish ? "All Files to Archive (" + preview.ArchiveFilesCount.ToString("N0") + ")" : "Tous les fichiers à archiver (" + preview.ArchiveFilesCount.ToString("N0") + ")") + "</button>");
            html.AppendLine("<button id=\"tabSign\" class=\"tab\">&#x2705; " + HtmlEsc(isEnglish ? "Validation Sign-Off Sheet" : "Fiche de validation métier") + "</button>");
            html.AppendLine("</div>");

            // PANEL 1 : BEFORE / AFTER BY FOLDER
            html.AppendLine("<div id=\"pnlDirs\" class=\"panel active\">");
            html.AppendLine("<div class=\"bar\">");
            html.AppendLine("<input id=\"qDirs\" type=\"search\" placeholder=\"" + HtmlEsc(isEnglish ? "Filter folder path..." : "Filtrer un dossier dans l'arborescence...") + "\">");
            html.AppendLine("<div class=\"pills\">");
            html.AppendLine("<button id=\"dAll\" class=\"pill active\">" + HtmlEsc(isEnglish ? "All" : "Tous") + "</button>");
            html.AppendLine("<button id=\"dFull\" class=\"pill\">" + HtmlEsc(isEnglish ? "100% Archived (Emptied)" : "100 % archivés (vidés)") + "</button>");
            html.AppendLine("<button id=\"dPart\" class=\"pill\">" + HtmlEsc(isEnglish ? "Partial (Mixed)" : "Partiels (mixtes)") + "</button>");
            html.AppendLine("<button id=\"dKeep\" class=\"pill\">" + HtmlEsc(isEnglish ? "Untouched" : "Intacts") + "</button>");
            html.AppendLine("</div>");
            html.AppendLine("<span id=\"statDirs\" style=\"font-weight:700;color:var(--mut);margin-left:auto\"></span>");
            html.AppendLine("</div>");
            html.AppendLine("<div class=\"tblWrap\"><table><thead><tr>");
            html.AppendLine("<th data-dk=\"0\">" + HtmlEsc(isEnglish ? "Folder (relative tree)" : "Dossier (arborescence)") + "</th>");
            html.AppendLine("<th data-dk=\"1\" class=\"num\">" + HtmlEsc(isEnglish ? "Before (files)" : "Avant (fich.)") + "</th>");
            html.AppendLine("<th data-dk=\"2\" class=\"num\">" + HtmlEsc(isEnglish ? "Before (size)" : "Avant (taille)") + "</th>");
            html.AppendLine("<th data-dk=\"3\" class=\"num\">" + HtmlEsc(isEnglish ? "To archive (files)" : "À archiver (fich.)") + "</th>");
            html.AppendLine("<th data-dk=\"4\" class=\"num\">" + HtmlEsc(isEnglish ? "To archive (size)" : "À archiver (taille)") + "</th>");
            html.AppendLine("<th data-dk=\"5\" class=\"num\">" + HtmlEsc(isEnglish ? "After kept (files)" : "Après conservés") + "</th>");
            html.AppendLine("<th data-dk=\"6\" class=\"num\">" + HtmlEsc(isEnglish ? "After kept (size)" : "Après (taille)") + "</th>");
            html.AppendLine("<th data-dk=\"7\">" + HtmlEsc(isEnglish ? "Planned Impact" : "Impact prévu") + "</th>");
            html.AppendLine("</tr></thead><tbody id=\"tbDirs\"></tbody></table></div>");
            html.AppendLine("<div class=\"pager\"><div><select id=\"psDirs\"><option value=\"100\">100</option><option value=\"500\" selected>500</option><option value=\"0\">Tout / All</option></select></div>");
            html.AppendLine("<div class=\"pbtns\"><button id=\"dpFirst\">|&lt;</button><button id=\"dpPrev\">&lt;</button><span id=\"dpInfo\">Page 1 / 1</span><button id=\"dpNext\">&gt;</button><button id=\"dpLast\">&gt;|</button></div></div>");
            html.AppendLine("</div>");

            // PANEL 2 : ALL FILES TO ARCHIVE
            html.AppendLine("<div id=\"pnlFiles\" class=\"panel\">");
            html.AppendLine("<div class=\"bar\">");
            html.AppendLine("<input id=\"qFiles\" type=\"search\" placeholder=\"" + HtmlEsc(isEnglish ? "Search file name, subfolder, extension, keywords..." : "Rechercher un fichier, sous-dossier, extension, mots-clés...") + "\">");
            html.AppendLine("<select id=\"extFiles\"><option value=\"\">" + HtmlEsc(isEnglish ? "All extensions" : "Toutes extensions") + "</option></select>");
            html.AppendLine("<label style=\"display:flex;align-items:center;gap:5px;font-weight:600;cursor:pointer\"><input id=\"chkLongOnly\" type=\"checkbox\"> " + HtmlEsc(isEnglish ? "Long paths (>255) only" : "Chemins longs (>255) seuls") + "</label>");
            html.AppendLine("<button id=\"btnCsvFiles\" class=\"pri\">&#x1F4E5; " + HtmlEsc(isEnglish ? "Export filtered CSV" : "Exporter CSV filtré") + "</button>");
            html.AppendLine("<span id=\"statFiles\" style=\"font-weight:700;color:var(--mut);margin-left:auto\"></span>");
            html.AppendLine("</div>");
            html.AppendLine("<div class=\"tblWrap\"><table><thead><tr>");
            html.AppendLine("<th data-fk=\"0\">" + HtmlEsc(isEnglish ? "File name" : "Nom du fichier") + "</th>");
            html.AppendLine("<th data-fk=\"1\">" + HtmlEsc(isEnglish ? "Subfolder" : "Sous-dossier") + "</th>");
            html.AppendLine("<th data-fk=\"2\">" + HtmlEsc(isEnglish ? "Ext." : "Ext.") + "</th>");
            html.AppendLine("<th data-fk=\"3\" class=\"num\">" + HtmlEsc(isEnglish ? "Size" : "Taille") + "</th>");
            html.AppendLine("<th data-fk=\"4\">" + HtmlEsc(isEnglish ? "Modified" : "Modifié le") + "</th>");
            html.AppendLine("<th data-fk=\"5\">" + HtmlEsc(isEnglish ? "Last access" : "Dernier accès") + "</th>");
            html.AppendLine("<th data-fk=\"6\">" + HtmlEsc(isEnglish ? "Path" : "Chemin") + "</th>");
            html.AppendLine("<th data-fk=\"7\">" + HtmlEsc(isEnglish ? "Original path" : "Chemin d'origine") + "</th>");
            html.AppendLine("</tr></thead><tbody id=\"tbFiles\"></tbody></table></div>");
            html.AppendLine("<div class=\"pager\"><div><select id=\"psFiles\"><option value=\"100\">100</option><option value=\"500\" selected>500</option><option value=\"2000\">2000</option><option value=\"0\">Tout / All</option></select></div>");
            html.AppendLine("<div class=\"pbtns\"><button id=\"fpFirst\">|&lt;</button><button id=\"fpPrev\">&lt;</button><span id=\"fpInfo\">Page 1 / 1</span><button id=\"fpNext\">&gt;</button><button id=\"fpLast\">&gt;|</button></div></div>");
            html.AppendLine("</div>");

            // PANEL 3 : VALIDATION SIGN-OFF
            html.AppendLine("<div id=\"pnlSign\" class=\"panel\"><div class=\"card\">");
            html.AppendLine("<h2 style=\"margin:0 0 8px;font-size:16px\">&#x2705; " + HtmlEsc(isEnglish ? "Business Validation Checklist Before Running Copy" : "Fiche de validation métier avant lancement de la copie") + "</h2>");
            html.AppendLine("<div class=\"chkRow\"><input type=\"checkbox\"><span>" + HtmlEsc(isEnglish ? "1. The source folder and inactivity threshold (" + critLbl + " / " + ageLbl + ") are approved." : "1. Le dossier source et le critère d'inactivité (" + critLbl + " / " + ageLbl + ") sont validés.") + "</span></div>");
            html.AppendLine("<div class=\"chkRow\"><input type=\"checkbox\"><span>" + HtmlEsc(isEnglish ? "2. The Before/After volume (" + FolderNode.FormatBytes(preview.ArchiveBytes) + " archived vs " + FolderNode.FormatBytes(afterBytes) + " kept at source) matches expectations." : "2. La volumétrie Avant / Après (" + FolderNode.FormatBytes(preview.ArchiveBytes) + " archivés vs " + FolderNode.FormatBytes(afterBytes) + " conservés à la source) est conforme.") + "</span></div>");
            html.AppendLine("<div class=\"chkRow\"><input type=\"checkbox\"><span>" + HtmlEsc(isEnglish ? "3. The destination is an authorized internal local disk or corporate SMB share (zero USB, zero OneDrive/SharePoint)." : "3. La destination est un disque local interne ou un partage réseau SMB d'entreprise autorisé (0 USB, 0 OneDrive/SharePoint).") + "</span></div>");
            html.AppendLine("<div class=\"chkRow\"><input type=\"checkbox\"><span>" + HtmlEsc(isEnglish ? "4. Any long-path risks (" + preview.LongPathRiskCount.ToString("N0") + " file(s) > 255 chars) have been reviewed." : "4. Les éventuels chemins longs (" + preview.LongPathRiskCount.ToString("N0") + " fichier(s) > 255 car.) ont été vérifiés.") + "</span></div>");
            html.AppendLine("<p style=\"margin:14px 0 0;color:var(--mut);font-size:12px\">" + HtmlEsc(isEnglish ? "Generated by TreeGauge 1.0.0 on " : "Généré par TreeGauge 1.0.0 le ") + timestamp.ToString("yyyy-MM-dd HH:mm:ss") + " &bull; CSV : <span class=\"mono\">" + HtmlEsc(Path.GetFileName(csvPath)) + "</span></p>");
            html.AppendLine("</div></div>");

            // SCRIPT
            html.AppendLine("</div><script>");
            html.Append("const DIRS="); html.Append(jsonDirs.ToString()); html.AppendLine(";");
            html.Append("const FILES="); html.Append(jsonFiles.ToString()); html.AppendLine(";");
            html.AppendLine("const IS_EN=" + (isEnglish ? "true" : "false") + ";");
            html.AppendLine("function fmt(b){if(b>=1099511627776)return(b/1099511627776).toFixed(2)+(IS_EN?' TB':' To');if(b>=1073741824)return(b/1073741824).toFixed(2)+(IS_EN?' GB':' Go');if(b>=1048576)return(b/1048576).toFixed(2)+(IS_EN?' MB':' Mo');if(b>=1024)return(b/1024).toFixed(1)+(IS_EN?' KB':' Ko');return b+(IS_EN?' B':' o');}");
            html.AppendLine("function switchTab(id){const m=[['tabDirs','pnlDirs','dirs'],['tabFiles','pnlFiles','files'],['tabSign','pnlSign','sign']];for(let i=0;i<m.length;i++){const a=m[i][2]===id;document.getElementById(m[i][0]).classList.toggle('active',a);document.getElementById(m[i][1]).classList.toggle('active',a);}if(id==='files'&&!filesInit){filesInit=true;applyFiles();}}");
            html.AppendLine("document.getElementById('tabDirs').onclick=()=>switchTab('dirs');document.getElementById('tabFiles').onclick=()=>switchTab('files');document.getElementById('tabSign').onclick=()=>switchTab('sign');");
            html.AppendLine("document.getElementById('btnTheme').onclick=()=>document.body.classList.toggle('dark');document.getElementById('btnPrint').onclick=()=>window.print();");

            // DIRS table
            html.AppendLine("let dImp='all',dFilt=[],dSort=4,dAsc=false,dPage=1,dPs=500;");
            html.AppendLine("function setDImp(k){dImp=k;['dAll','dFull','dPart','dKeep'].forEach(i=>document.getElementById(i).classList.remove('active'));document.getElementById(k==='full'?'dFull':(k==='partial'?'dPart':(k==='intact'?'dKeep':'dAll'))).classList.add('active');applyDirs();}");
            html.AppendLine("document.getElementById('dAll').onclick=()=>setDImp('all');document.getElementById('dFull').onclick=()=>setDImp('full');document.getElementById('dPart').onclick=()=>setDImp('partial');document.getElementById('dKeep').onclick=()=>setDImp('intact');");
            html.AppendLine("function applyDirs(){const q=document.getElementById('qDirs').value.trim().toLowerCase();dFilt=[];for(let i=0;i<DIRS.length;i++){const r=DIRS[i];if(dImp!=='all'&&r[7]!==dImp)continue;if(q&&r[0].toLowerCase().indexOf(q)<0)continue;dFilt.push(r);}dFilt.sort((a,b)=>{const av=a[dSort],bv=b[dSort];let c=typeof av==='number'?(av-bv):String(av).localeCompare(String(bv));return dAsc?c:-c;});dPage=1;document.getElementById('statDirs').textContent=dFilt.length.toLocaleString()+' / '+DIRS.length.toLocaleString()+(IS_EN?' folder(s)':' dossier(s)');renderDirs();}");
            html.AppendLine("function renderDirs(){const tb=document.getElementById('tbDirs');tb.textContent='';const tp=dPs<=0?1:Math.max(1,Math.ceil(dFilt.length/dPs));if(dPage>tp)dPage=tp;if(dPage<1)dPage=1;const s=dPs<=0?0:(dPage-1)*dPs,e=dPs<=0?dFilt.length:Math.min(dFilt.length,s+dPs);const frag=document.createDocumentFragment();for(let i=s;i<e;i++){const r=dFilt[i],tr=document.createElement('tr');const vals=[r[0],r[1].toLocaleString(),fmt(r[2]),r[3].toLocaleString(),fmt(r[4]),r[5].toLocaleString(),fmt(r[6])];for(let c=0;c<vals.length;c++){const td=document.createElement('td');td.textContent=vals[c];if(c===0)td.className='mono';else td.className='num';if(c===4&&r[4]>0)td.style.fontWeight='700';tr.appendChild(td);}const tdB=document.createElement('td');const sp=document.createElement('span');sp.className='badge '+(r[7]==='full'?'bFull':(r[7]==='partial'?'bPart':'bKeep'));sp.textContent=r[7]==='full'?(IS_EN?'100% Archived (Emptied)':'100 % archivé (sera vidé)'):(r[7]==='partial'?(IS_EN?'Partial (Mixed)':'Partiel (mixte)'):(IS_EN?'Untouched':'Intact'));tdB.appendChild(sp);tr.appendChild(tdB);frag.appendChild(tr);}tb.appendChild(frag);document.getElementById('dpInfo').textContent='Page '+dPage+' / '+tp+' ('+dFilt.length.toLocaleString()+')';document.getElementById('dpFirst').disabled=dPage<=1;document.getElementById('dpPrev').disabled=dPage<=1;document.getElementById('dpNext').disabled=dPage>=tp;document.getElementById('dpLast').disabled=dPage>=tp;}");
            html.AppendLine("document.getElementById('qDirs').addEventListener('input',applyDirs);document.getElementById('psDirs').addEventListener('change',e=>{dPs=parseInt(e.target.value,10)||0;dPage=1;renderDirs();});document.getElementById('dpFirst').onclick=()=>{dPage=1;renderDirs();};document.getElementById('dpPrev').onclick=()=>{dPage--;renderDirs();};document.getElementById('dpNext').onclick=()=>{dPage++;renderDirs();};document.getElementById('dpLast').onclick=()=>{dPage=999999;renderDirs();};");
            html.AppendLine("document.querySelectorAll('#pnlDirs th[data-dk]').forEach(th=>th.addEventListener('click',()=>{const k=parseInt(th.getAttribute('data-dk'),10);if(dSort===k)dAsc=!dAsc;else{dSort=k;dAsc=(k===0||k===7);}applyDirs();}));");

            // FILES table
            html.AppendLine("const extSel=document.getElementById('extFiles');const extMap={};for(let i=0;i<FILES.length;i++){const e=FILES[i][2];extMap[e]=(extMap[e]||0)+1;}Object.keys(extMap).sort((a,b)=>extMap[b]-extMap[a]).forEach(e=>{const o=document.createElement('option');o.value=e;o.textContent=e+' ('+extMap[e].toLocaleString()+')';extSel.appendChild(o);});");
            html.AppendLine("let filesInit=false,fFilt=[],fSort=3,fAsc=false,fPage=1,fPs=500;");
            html.AppendLine("function applyFiles(){const q=document.getElementById('qFiles').value.trim().toLowerCase();const terms=q?q.split(/\\s+/):[];const ev=extSel.value;const lo=document.getElementById('chkLongOnly').checked;fFilt=[];let totB=0;for(let i=0;i<FILES.length;i++){const r=FILES[i];if(ev&&r[2]!==ev)continue;if(lo&&!r[6])continue;if(terms.length){const h=(r[0]+' '+r[1]+' '+r[2]+' '+r[7]).toLowerCase();let ok=true;for(let t=0;t<terms.length;t++){if(h.indexOf(terms[t])<0){ok=false;break;}}if(!ok)continue;}fFilt.push(r);totB+=r[3];}fFilt.sort((a,b)=>{const av=a[fSort],bv=b[fSort];let c=typeof av==='number'?(av-bv):String(av).localeCompare(String(bv));return fAsc?c:-c;});fPage=1;document.getElementById('statFiles').textContent=fFilt.length.toLocaleString()+' / '+FILES.length.toLocaleString()+(IS_EN?' file(s) — ':' fichier(s) — ')+fmt(totB);renderFiles();}");
            html.AppendLine("function renderFiles(){const tb=document.getElementById('tbFiles');tb.textContent='';const tp=fPs<=0?1:Math.max(1,Math.ceil(fFilt.length/fPs));if(fPage>tp)fPage=tp;if(fPage<1)fPage=1;const s=fPs<=0?0:(fPage-1)*fPs,e=fPs<=0?fFilt.length:Math.min(fFilt.length,s+fPs);const frag=document.createDocumentFragment();for(let i=s;i<e;i++){const r=fFilt[i],tr=document.createElement('tr');const vals=[r[0],r[1],r[2],fmt(r[3]),r[4],r[5]];for(let c=0;c<vals.length;c++){const td=document.createElement('td');td.textContent=vals[c];if(c===1)td.className='mono';if(c===3)td.className='num';if(c===0)td.style.fontWeight='600';tr.appendChild(td);}const tdL=document.createElement('td');const sp=document.createElement('span');sp.className='badge '+(r[6]?'bWarn':'bKeep');sp.textContent=r[6]?(IS_EN?'> 255 chars':'> 255 car.'):'OK';tdL.appendChild(sp);tr.appendChild(tdL);const tdO=document.createElement('td');tdO.className='mono';tdO.textContent=r[7];tr.appendChild(tdO);frag.appendChild(tr);}tb.appendChild(frag);document.getElementById('fpInfo').textContent='Page '+fPage+' / '+tp+' ('+fFilt.length.toLocaleString()+')';document.getElementById('fpFirst').disabled=fPage<=1;document.getElementById('fpPrev').disabled=fPage<=1;document.getElementById('fpNext').disabled=fPage>=tp;document.getElementById('fpLast').disabled=fPage>=tp;}");
            html.AppendLine("document.getElementById('qFiles').addEventListener('input',applyFiles);extSel.addEventListener('change',applyFiles);document.getElementById('chkLongOnly').addEventListener('change',applyFiles);document.getElementById('psFiles').addEventListener('change',e=>{fPs=parseInt(e.target.value,10)||0;fPage=1;renderFiles();});document.getElementById('fpFirst').onclick=()=>{fPage=1;renderFiles();};document.getElementById('fpPrev').onclick=()=>{fPage--;renderFiles();};document.getElementById('fpNext').onclick=()=>{fPage++;renderFiles();};document.getElementById('fpLast').onclick=()=>{fPage=999999;renderFiles();};");
            html.AppendLine("document.querySelectorAll('#pnlFiles th[data-fk]').forEach(th=>th.addEventListener('click',()=>{const k=parseInt(th.getAttribute('data-fk'),10);if(fSort===k)fAsc=!fAsc;else{fSort=k;fAsc=(k!==3);}applyFiles();}));");
            html.AppendLine("document.getElementById('btnCsvFiles').onclick=()=>{const esc=v=>{let s=String(v==null?'':v).replace(/[\\r\\n]+/g,' ');if(/^[\\s]*[=+\\-@\\t]/.test(s))s=\"'\"+s;return '\"'+s.replace(/\"/g,'\"\"')+'\"';};const lines=[IS_EN?'FileName;Subfolder;Extension;SizeBytes;Modified;LastAccessed;LongPathRisk;OriginalPath;PlannedArchivePath':'NomFichier;SousDossier;Extension;TailleOctets;ModifieLe;DernierAcces;RisqueCheminLong;CheminOrigine;CheminArchivePrevu'];for(let i=0;i<fFilt.length;i++){const r=fFilt[i];lines.push([esc(r[0]),esc(r[1]),esc(r[2]),r[3],esc(r[4]),esc(r[5]),r[6]?'OUI':'NON',esc(r[7]),esc(r[8])].join(';'));}const blob=new Blob(['\\uFEFF'+lines.join('\\r\\n')],{type:'text/csv;charset=utf-8;'});const a=document.createElement('a');a.href=URL.createObjectURL(blob);a.download='TreeGauge_Simulation_Filtree.csv';a.click();};");
            html.AppendLine("applyDirs();</script></body></html>");

            using (var fs = NativeWin32.OpenWriteStreamSafe(htmlPath, 65536))
            using (var sw = new StreamWriter(fs, new UTF8Encoding(true)))
            {
                sw.Write(html.ToString());
            }

            return new GuidedSimulationResult
            {
                OutputDir = simDir,
                CsvPath = csvPath,
                HtmlPath = htmlPath,
                BeforeTotalFiles = beforeFiles,
                BeforeTotalBytes = beforeBytes,
                ArchiveFilesCount = preview.ArchiveFilesCount,
                ArchiveBytes = preview.ArchiveBytes,
                AfterRemainingFiles = afterFiles,
                AfterRemainingBytes = afterBytes,
                FoldersTotalCount = foldersTotal,
                FoldersEmptiedCount = foldersEmptied
            };
        }

        /// <summary>
        /// Analyse pré-archivage des chemins longs en tenant compte de la longueur RÉELLE du dossier
        /// de destination sélectionné (Archive AAAA-MM-JJ_HHhMM\DossierOrigine\...) afin d'identifier
        /// avant toute copie les fichiers et dossiers risquant de dépasser 255 caractères (MAX_PATH).
        /// </summary>
        public static LongPathPreFlightResult AnalyzeLongPathsBeforeArchive(
            GuidedArchivePreview preview,
            string selectedTempParentDir,
            DateTime batchTimestamp,
            bool isEnglish)
        {
            var res = new LongPathPreFlightResult();
            if (preview == null || string.IsNullOrWhiteSpace(preview.SourceRoot)) return res;

            string srcNorm = NormalizeRoot(preview.SourceRoot);
            string destParent = (selectedTempParentDir ?? "").Trim();
            string projFolderA = !string.IsNullOrWhiteSpace(destParent)
                ? ComputeTimestampedArchiveFolderA(srcNorm, destParent, batchTimestamp)
                : srcNorm;

            res.SourceRoot = srcNorm;
            res.SelectedDestParent = destParent;
            res.ProjectedArchiveFolderA = projFolderA;
            res.TotalEligibleFiles = preview.EligibleFilePaths != null ? preview.EligibleFilePaths.Count : 0;
            res.DestPrefixLength = destParent.Length;
            int srcRootPrefixLen = srcNorm.EndsWith("\\", StringComparison.Ordinal) ? srcNorm.Length : (srcNorm.Length + 1);
            int dstRootPrefixLen = projFolderA.EndsWith("\\", StringComparison.Ordinal) ? projFolderA.Length : (projFolderA.Length + 1);
            res.ArchivePrefixDelta = dstRootPrefixLen - srcRootPrefixLen;

            // Gain potentiel si l'utilisateur choisit un dossier destination ultra-court (ex. D:\A = 4 car.)
            string destRoot = !string.IsNullOrWhiteSpace(destParent) ? NativeWin32.GetPathRootSafe(destParent) : "";
            int idealShortDestLen = !string.IsNullOrEmpty(destRoot) ? (destRoot.Length + 1) : 4; // ex. "D:\A"
            res.DestShorteningPotentialChars = Math.Max(0, destParent.TrimEnd('\\').Length - idealShortDestLen);

            var sizeLookup = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            if (preview.SimulatedFiles != null)
            {
                for (int i = 0; i < preview.SimulatedFiles.Count; i++)
                {
                    var sf = preview.SimulatedFiles[i];
                    if (sf != null && !string.IsNullOrEmpty(sf.OriginalPath))
                        sizeLookup[sf.OriginalPath] = sf.SizeBytes;
                }
            }

            string srcPrefix = srcNorm.EndsWith("\\", StringComparison.Ordinal) ? srcNorm : (srcNorm + "\\");
            string rootDisplay = !string.IsNullOrWhiteSpace(preview.SourceFolderName)
                ? preview.SourceFolderName
                : ArchiveActionEngine.ExtractTopFolderName(srcNorm);
            if (string.IsNullOrWhiteSpace(rootDisplay)) rootDisplay = "Archive";

            var folderMap = new Dictionary<string, LongPathFolderRiskItem>(StringComparer.OrdinalIgnoreCase);
            var files = preview.EligibleFilePaths ?? new List<string>();

            for (int i = 0; i < files.Count; i++)
            {
                string srcPath = files[i];
                if (string.IsNullOrWhiteSpace(srcPath)) continue;
                string fName = NativeWin32.GetFileNameSafeStr(srcPath);
                string rel = srcPath.StartsWith(srcPrefix, StringComparison.OrdinalIgnoreCase)
                    ? srcPath.Substring(srcPrefix.Length).TrimStart('\\')
                    : fName;
                string projTarget = NativeWin32.CombinePathSafe(projFolderA, rel);

                int srcLen = srcPath.Length;
                int tgtLen = projTarget.Length;
                int maxLen = Math.Max(srcLen, tgtLen);
                if (maxLen > res.MaxProjectedLength) res.MaxProjectedLength = maxLen;

                if (maxLen <= 240) continue;

                bool isCrit = (maxLen > 255);
                int excess = Math.Max(0, maxLen - 255);
                string srcFolder = NativeWin32.GetParentPathSafe(srcPath);
                string relDirOnly = NativeWin32.GetParentPathSafe(rel);
                string relDirDisp = string.IsNullOrEmpty(relDirOnly) ? rootDisplay : (rootDisplay + "\\" + relDirOnly);

                long sz = 0;
                sizeLookup.TryGetValue(srcPath, out sz);

                string action;
                if (!isCrit)
                {
                    action = isEnglish
                        ? "Close to Windows 255-char limit: keep destination path short or shorten parent folder."
                        : "Proche de la limite Windows (255 car.) : garder une destination courte ou raccourcir un dossier parent.";
                }
                else if (res.DestShorteningPotentialChars >= excess + 5)
                {
                    action = isEnglish
                        ? ("Choose an ultra-short destination root (e.g. " + (string.IsNullOrEmpty(destRoot) ? "D:\\" : destRoot) + "A, saves ~" + res.DestShorteningPotentialChars + " chars) OR copy via Win32 \\\\?\\ / robocopy.")
                        : ("Choisir une destination ultra-courte (ex. " + (string.IsNullOrEmpty(destRoot) ? "D:\\" : destRoot) + "A, gain ~" + res.DestShorteningPotentialChars + " car.) OU copier via Win32 \\\\?\\ / robocopy.");
                }
                else if (fName.Length > 65 && fName.Length - 20 >= excess)
                {
                    action = isEnglish
                        ? ("Shorten filename (" + fName.Length + " chars) by at least " + (excess + 5) + " chars, or use Win32 \\\\?\\ / robocopy (avoid Windows Explorer).")
                        : ("Raccourcir le nom du fichier (" + fName.Length + " car.) d'au moins " + (excess + 5) + " car., ou copier via Win32 \\\\?\\ / robocopy (éviter l'Explorateur Windows).");
                }
                else
                {
                    action = isEnglish
                        ? ("Shorten parent subfolder name(s) by at least " + (excess + 5) + " chars, or use Win32 \\\\?\\ / robocopy for network copies (avoid Windows Explorer).")
                        : ("Raccourcir un dossier parent d'au moins " + (excess + 5) + " car., ou utiliser Win32 \\\\?\\ / robocopy pour les copies réseau (éviter l'Explorateur Windows).");
                }

                var item = new LongPathFileRiskItem
                {
                    SourcePath = srcPath,
                    SourceLength = srcLen,
                    ProjectedTargetPath = projTarget,
                    ProjectedTargetLength = tgtLen,
                    SourceFolder = srcFolder,
                    RelDir = relDirDisp,
                    FileName = fName,
                    SizeBytes = sz,
                    ExcessCharsOver255 = excess,
                    IsCritical = isCrit,
                    Severity = isCrit
                        ? (isEnglish ? "CRITICAL (> 255)" : "CRITIQUE (> 255)")
                        : (isEnglish ? "WARNING (241-255)" : "ATTENTION (241-255)"),
                    RecommendedAction = action
                };
                res.ImpactedFiles.Add(item);

                if (srcLen > 255) res.SourceCriticalCount++;
                if (isCrit)
                {
                    res.CriticalCount++;
                    res.CriticalSourcePathSet.Add(srcPath);
                }
                else res.WarningCount++;

                LongPathFolderRiskItem fRow;
                if (!folderMap.TryGetValue(srcFolder, out fRow))
                {
                    fRow = new LongPathFolderRiskItem
                    {
                        SourceFolder = srcFolder,
                        SourceFolderLength = srcFolder != null ? srcFolder.Length : 0,
                        RelDir = relDirDisp,
                        ImpactedFilesCount = 0,
                        CriticalFilesCount = 0,
                        LongestFileName = fName,
                        LongestFileNameLength = fName != null ? fName.Length : 0,
                        MaxSourceFileLength = srcLen,
                        MaxProjectedTargetLength = tgtLen,
                        MaxProjectedLength = 0,
                        ArchivePrefixDelta = tgtLen - srcLen,
                        MaxExcessChars = 0,
                        RecommendedAction = action
                    };
                    folderMap[srcFolder] = fRow;
                }
                fRow.ImpactedFilesCount++;
                if (isCrit) fRow.CriticalFilesCount++;
                if (maxLen > fRow.MaxProjectedLength)
                {
                    fRow.LongestFileName = fName;
                    fRow.LongestFileNameLength = fName != null ? fName.Length : 0;
                    fRow.MaxSourceFileLength = srcLen;
                    fRow.MaxProjectedTargetLength = tgtLen;
                    fRow.MaxProjectedLength = maxLen;
                    fRow.ArchivePrefixDelta = tgtLen - srcLen;
                    fRow.MaxExcessChars = excess;
                    fRow.RecommendedAction = action;
                }
            }

            res.ImpactedFiles.Sort(delegate(LongPathFileRiskItem a, LongPathFileRiskItem b)
            {
                int cmp = Math.Max(b.ProjectedTargetLength, b.SourceLength).CompareTo(Math.Max(a.ProjectedTargetLength, a.SourceLength));
                return cmp != 0 ? cmp : string.Compare(a.SourcePath, b.SourcePath, StringComparison.OrdinalIgnoreCase);
            });

            var fList = new List<LongPathFolderRiskItem>(folderMap.Values);
            fList.Sort(delegate(LongPathFolderRiskItem a, LongPathFolderRiskItem b)
            {
                int c1 = b.CriticalFilesCount.CompareTo(a.CriticalFilesCount);
                if (c1 != 0) return c1;
                int c2 = b.MaxProjectedLength.CompareTo(a.MaxProjectedLength);
                return c2 != 0 ? c2 : b.ImpactedFilesCount.CompareTo(a.ImpactedFilesCount);
            });
            res.ImpactedFolders = fList;
            res.ImpactedFoldersCount = fList.Count;
            return res;
        }

        /// <summary>
        /// Génère les fichiers CSV et HTML d'analyse pré-archivage des chemins longs dans la destination
        /// (contrôlée DLP : uniquement disque interne local ou partage réseau SMB/UNC).
        /// </summary>
        public static LongPathPreFlightResult ExportLongPathPreFlightReport(
            LongPathPreFlightResult analysis,
            bool isEnglish)
        {
            if (analysis == null) throw new ArgumentNullException("analysis");
            string dlpErr;
            if (!ValidateEnterpriseStorageDestination(analysis.SelectedDestParent, isEnglish, out dlpErr))
                throw new InvalidOperationException(dlpErr);

            string outDir = NormalizeRoot(analysis.SelectedDestParent);
            NativeWin32.CreateDirectoryRecursiveSafe(outDir);

            string stamp = DateTime.Now.ToString("yyyy-MM-dd_HH'h'mm");
            string csvPath = NativeWin32.CombinePathSafe(outDir, "TreeGauge_Analyse_Chemins_Longs_" + stamp + ".csv");
            string htmlPath = NativeWin32.CombinePathSafe(outDir, "TreeGauge_Analyse_Chemins_Longs_" + stamp + ".html");

            var utf8Bom = new UTF8Encoding(true);
            var csvLines = new List<string>(analysis.ImpactedFiles.Count + 1);
            csvLines.Add(isEnglish
                ? "Severity;SourceLength;ProjectedArchiveLength;ExcessOver255;SizeBytes;FileName;SourceFolder;SourcePath;ProjectedArchivePath;RecommendedAction"
                : "Severite;LongueurOrigine;LongueurCibleArchive;Depassement255;TailleOctets;NomFichier;DossierOrigine;CheminOrigine;CheminCibleProjete;ActionRecommandee");

            for (int i = 0; i < analysis.ImpactedFiles.Count; i++)
            {
                var r = analysis.ImpactedFiles[i];
                csvLines.Add(string.Join(";", new string[] {
                    CsvQuoteSafe(r.Severity),
                    r.SourceLength.ToString(),
                    r.ProjectedTargetLength.ToString(),
                    r.ExcessCharsOver255.ToString(),
                    r.SizeBytes.ToString(),
                    CsvQuoteSafe(r.FileName),
                    CsvQuoteSafe(r.SourceFolder),
                    CsvQuoteSafe(r.SourcePath),
                    CsvQuoteSafe(r.ProjectedTargetPath),
                    CsvQuoteSafe(r.RecommendedAction)
                }));
            }

            if (NativeWin32.FileExistsSafe(csvPath) && !IsReparsePointFile(csvPath))
                NativeWin32.DeleteFileSafe(csvPath);
            using (var cfs = NativeWin32.OpenWriteStreamSafe(csvPath, 65536))
            using (var csw = new StreamWriter(cfs, utf8Bom))
            {
                for (int i = 0; i < csvLines.Count; i++) csw.WriteLine(csvLines[i]);
            }

            // Génération du rapport HTML autonome (CSP stricte, recherche instantanée, 2 onglets : Dossiers & Fichiers)
            var dirJson = new StringBuilder();
            dirJson.Append("[");
            for (int i = 0; i < analysis.ImpactedFolders.Count; i++)
            {
                if (i > 0) dirJson.Append(",");
                var d = analysis.ImpactedFolders[i];
                dirJson.Append("[\""); dirJson.Append(JsonEsc(d.SourceFolder));
                dirJson.Append("\","); dirJson.Append(d.SourceFolderLength);
                dirJson.Append(",\""); dirJson.Append(JsonEsc(d.LongestFileName));
                dirJson.Append("\","); dirJson.Append(d.LongestFileNameLength);
                dirJson.Append(","); dirJson.Append(d.MaxSourceFileLength);
                dirJson.Append(","); dirJson.Append(d.MaxProjectedTargetLength);
                dirJson.Append(","); dirJson.Append(d.ArchivePrefixDelta);
                dirJson.Append(","); dirJson.Append(d.CriticalFilesCount);
                dirJson.Append(","); dirJson.Append(d.ImpactedFilesCount);
                dirJson.Append(","); dirJson.Append(d.MaxExcessChars);
                dirJson.Append(",\""); dirJson.Append(JsonEsc(d.RecommendedAction));
                dirJson.Append("\"]");
            }
            dirJson.Append("]");

            var fileJson = new StringBuilder();
            fileJson.Append("[");
            for (int i = 0; i < analysis.ImpactedFiles.Count; i++)
            {
                if (i > 0) fileJson.Append(",");
                var f = analysis.ImpactedFiles[i];
                fileJson.Append("[\""); fileJson.Append(JsonEsc(f.Severity));
                fileJson.Append("\","); fileJson.Append(f.IsCritical ? "1" : "0");
                fileJson.Append(","); fileJson.Append(f.SourceLength);
                fileJson.Append(","); fileJson.Append(f.ProjectedTargetLength);
                fileJson.Append(","); fileJson.Append(f.ExcessCharsOver255);
                fileJson.Append(",\""); fileJson.Append(JsonEsc(f.FileName));
                fileJson.Append("\",\""); fileJson.Append(JsonEsc(f.SourcePath));
                fileJson.Append("\",\""); fileJson.Append(JsonEsc(f.ProjectedTargetPath));
                fileJson.Append("\",\""); fileJson.Append(JsonEsc(f.RecommendedAction));
                fileJson.Append("\"]");
            }
            fileJson.Append("]");

            string title = isEnglish
                ? "TreeGauge 1.0.0 — Pre-Archiving Long-Path Risk Analysis"
                : "TreeGauge 1.0.0 — Analyse Pré-Archivage des Chemins Longs (> 255 car.)";

            var html = new StringBuilder(16384);
            html.AppendLine("<!DOCTYPE html><html lang=\"" + (isEnglish ? "en" : "fr") + "\"><head><meta charset=\"utf-8\"/>");
            html.AppendLine("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline';\"/>");
            html.AppendLine("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"/>");
            html.AppendLine("<title>" + HtmlEsc(title) + "</title>");
            html.AppendLine("<style>");
            html.AppendLine("*{box-sizing:border-box}body{margin:0;font-family:'Segoe UI',system-ui,sans-serif;background:#F3F6FA;color:#0F172A;line-height:1.45}");
            html.AppendLine(".wrap{max-width:1360px;margin:0 auto;padding:22px}.hdr{background:linear-gradient(135deg,#7C2D12,#B45309);color:#fff;border-radius:12px;padding:20px 24px;margin-bottom:16px}");
            html.AppendLine(".hdr h1{margin:0 0 6px;font-size:20px}.hdr p{margin:3px 0;font-size:13px;opacity:.95}.mono{font-family:Consolas,monospace;font-size:12px}");
            html.AppendLine(".kpis{display:grid;grid-template-columns:repeat(auto-fit,minmax(220px,1fr));gap:12px;margin-bottom:16px}");
            html.AppendLine(".kpi{background:#fff;border:1px solid #CBD5E1;border-radius:10px;padding:13px 15px;border-left:4px solid #2563EB}");
            html.AppendLine(".kpi.red{border-left-color:#DC2626}.kpi.amb{border-left-color:#D97706}.kpi.grn{border-left-color:#059669}");
            html.AppendLine(".kpi .l{font-size:11px;font-weight:700;color:#64748B;text-transform:uppercase}.kpi .v{font-size:21px;font-weight:800;margin-top:3px}.kpi .s{font-size:11.5px;color:#475569;margin-top:2px}");
            html.AppendLine(".tip{background:#EFF6FF;border:1px solid #93C5FD;border-left:4px solid #2563EB;border-radius:8px;padding:12px 15px;margin-bottom:16px;font-size:13px}");
            html.AppendLine(".card{background:#fff;border:1px solid #CBD5E1;border-radius:10px;padding:15px}");
            html.AppendLine(".tabs{display:flex;gap:8px;margin-bottom:12px;flex-wrap:wrap}.tab{padding:8px 14px;border-radius:7px;border:1px solid #CBD5E1;background:#F8FAFC;font-weight:700;cursor:pointer;font-size:13px}");
            html.AppendLine(".tab.act{background:#1E40AF;color:#fff;border-color:#1E3A8A}");
            html.AppendLine(".bar{display:flex;gap:10px;align-items:center;margin-bottom:10px;flex-wrap:wrap}input{flex:1;min-width:240px;padding:8px 11px;border:1px solid #CBD5E1;border-radius:7px;font-size:13px}");
            html.AppendLine(".scroll{overflow-x:auto}table{width:100%;border-collapse:collapse;font-size:12.3px}th,td{padding:8px 9px;border-bottom:1px solid #E2E8F0;text-align:left;vertical-align:top}");
            html.AppendLine("th{background:#F8FAFC;font-weight:700;color:#334155;position:sticky;top:0}.crit{display:inline-block;background:#FEE2E2;color:#991B1B;font-weight:700;padding:2px 7px;border-radius:99px;font-size:11px}");
            html.AppendLine(".warn{display:inline-block;background:#FEF3C7;color:#92400E;font-weight:700;padding:2px 7px;border-radius:99px;font-size:11px}");
            html.AppendLine("</style></head><body><div class=\"wrap\">");

            string deltaBadge = analysis.ArchivePrefixDelta >= 0
                ? ("+" + analysis.ArchivePrefixDelta.ToString())
                : analysis.ArchivePrefixDelta.ToString();
            html.AppendLine("<div class=\"hdr\"><h1>" + HtmlEsc(title) + "</h1>");
            html.AppendLine("<p><strong>" + (isEnglish ? "Source folder:" : "Dossier source :") + "</strong> <span class=\"mono\">" + HtmlEsc(analysis.SourceRoot) + "</span> (" + (analysis.SourceRoot != null ? analysis.SourceRoot.Length : 0) + (isEnglish ? " chars)" : " car.)") + "</p>");
            html.AppendLine("<p><strong>" + (isEnglish ? "Projected archive folder:" : "Dossier d'archive projeté :") + "</strong> <span class=\"mono\">" + HtmlEsc(analysis.ProjectedArchiveFolderA) + "</span> (" + (analysis.ProjectedArchiveFolderA != null ? analysis.ProjectedArchiveFolderA.Length : 0) + (isEnglish ? (" chars — adds " + deltaBadge + " chars to every full file path)") : (" car. — impact net : " + deltaBadge + " car. sur chaque chemin complet de fichier)")) + "</p>");
            html.AppendLine("<p><strong>" + (isEnglish ? "Important:" : "Rappel :") + "</strong> " + HtmlEsc(isEnglish ? "Windows checks the FULL path = Folder + Filename + Archive prefix (not just the folder name)." : "Windows mesure le chemin COMPLET = Dossier + Nom du fichier le plus long + Préfixe d'archive (et non le seul nom du dossier).") + "</p>");
            html.AppendLine("<p><strong>" + (isEnglish ? "Generated:" : "Généré le :") + "</strong> " + HtmlEsc(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")) + "</p></div>");

            html.AppendLine("<div class=\"kpis\">");
            html.AppendLine("<div class=\"kpi red\"><div class=\"l\">" + (isEnglish ? "CRITICAL (> 255 CHARS)" : "CRITIQUES (> 255 CAR.)") + "</div><div class=\"v\">" + analysis.CriticalCount.ToString("N0") + "</div><div class=\"s\">" + (isEnglish ? (analysis.SourceCriticalCount.ToString("N0") + " already > 255 at source before copy") : ("dont " + analysis.SourceCriticalCount.ToString("N0") + " déjà > 255 car. à l'origine")) + "</div></div>");
            html.AppendLine("<div class=\"kpi amb\"><div class=\"l\">" + (isEnglish ? "NEAR LIMIT (241-255)" : "PROCHES LIMITE (241-255)") + "</div><div class=\"v\">" + analysis.WarningCount.ToString("N0") + "</div><div class=\"s\">" + (isEnglish ? "Monitor closely before copy" : "À surveiller avant copie") + "</div></div>");
            html.AppendLine("<div class=\"kpi\"><div class=\"l\">" + (isEnglish ? "IMPACTED FOLDERS" : "DOSSIERS IMPACTÉS") + "</div><div class=\"v\">" + analysis.ImpactedFoldersCount.ToString("N0") + "</div><div class=\"s\">" + (isEnglish ? "Priority folders to shorten" : "Dossiers prioritaires à raccourcir") + "</div></div>");
            html.AppendLine("<div class=\"kpi grn\"><div class=\"l\">" + (isEnglish ? "MAX PROJECTED LENGTH" : "LONGUEUR MAX PROJETÉE") + "</div><div class=\"v\">" + analysis.MaxProjectedLength.ToString() + (isEnglish ? " chars" : " car.") + "</div><div class=\"s\">" + (isEnglish ? ("Out of " + analysis.TotalEligibleFiles.ToString("N0") + " eligible files") : ("Sur " + analysis.TotalEligibleFiles.ToString("N0") + " fichier(s) éligible(s)")) + "</div></div>");
            html.AppendLine("</div>");

            if (analysis.DestShorteningPotentialChars >= 10)
            {
                html.AppendLine("<div class=\"tip\"><strong>" + (isEnglish ? "Quick Win Tip:" : "Astuce rapide :") + "</strong> " +
                    HtmlEsc(isEnglish
                        ? ("Your selected temporary destination folder uses " + analysis.DestPrefixLength + " characters. Choosing an ultra-short root folder (e.g. D:\\A) immediately saves ~" + analysis.DestShorteningPotentialChars + " characters on every single file without renaming any business data!")
                        : ("Votre dossier temporaire de destination occupe " + analysis.DestPrefixLength + " caractères. Choisir un dossier ultra-court à la racine (ex. D:\\A) permet de gagner immédiatement ~" + analysis.DestShorteningPotentialChars + " caractères sur chaque fichier sans renommer aucune donnée métier !")) +
                    "</div>");
            }

            string roboCmd = "robocopy \"" + analysis.SourceRoot.TrimEnd('\\') + "\" \"" + analysis.ProjectedArchiveFolderA.TrimEnd('\\') + "\" /E /COPY:DAT /R:2 /W:2 /MT:4 /NP";
            html.AppendLine("<div class=\"tip\" style=\"background:#ECFDF5;border-color:#6EE7B7;border-left-color:#059669\"><strong>" +
                HtmlEsc(isEnglish ? "Network & Long-Path Copy Best Practice (Robocopy / \\\\?\\):" : "Recommandation copie réseau & chemins longs (Robocopy / préfixe \\\\?\\) :") + "</strong> " +
                HtmlEsc(isEnglish
                    ? "TreeGauge natively uses Windows extended long paths (\\\\?\\) up to 32,767 chars. For any manual or network share copy (SMB/NAS), always prefer tools with native long-path support such as robocopy (or Azure Storage Explorer) instead of Windows Explorer:"
                    : "TreeGauge utilise nativement le préfixe étendu Win32 (\\\\?\\) jusqu'à 32 767 car. Pour toute copie manuelle ou copie réseau ultérieure (SMB/NAS), privilégiez un outil gérant nativement les chemins longs comme robocopy (ou Azure Storage Explorer) plutôt que l'Explorateur Windows :") +
                "<div class=\"mono\" style=\"margin-top:6px;padding:7px 10px;background:#FFFFFF;border:1px solid #A7F3D0;border-radius:6px;overflow-x:auto\">" + HtmlEsc(roboCmd) + "</div></div>");

            html.AppendLine("<div class=\"tip\" style=\"background:#FFFBEB;border-color:#FCD34D;border-left-color:#D97706\"><strong>" +
                HtmlEsc(isEnglish ? "Warning — Check Original Long Paths Before Archiving:" : "Avertissement — Vérifiez les chemins d'origine trop longs avant copie :") + "</strong> " +
                HtmlEsc(isEnglish
                    ? ("Even though Win32 (\\\\?\\) and robocopy copy long paths without error, it remains strongly advisable to review and shorten overly long original source paths (" + analysis.SourceCriticalCount.ToString("N0") + " file(s) already > 255 chars at source) BEFORE copying into the temporary archive folder, to prevent future issues with Windows Explorer, Office apps, Azure Storage, or later restores.")
                    : ("Même si le moteur Win32 (\\\\?\\) et robocopy copient les chemins longs sans erreur, il reste vivement souhaitable de vérifier et raccourcir les chemins d'origine trop longs (" + analysis.SourceCriticalCount.ToString("N0") + " fichier(s) déjà > 255 car. à la source) AVANT la copie dans le dossier temporaire d'archive, afin d'éviter tout blocage ultérieur (Explorateur Windows, Office, Azure Storage ou restauration).")) +
                "</div>");

            html.AppendLine("<div class=\"card\"><div class=\"tabs\">");
            html.AppendLine("<button id=\"tDirs\" class=\"tab act\">" + (isEnglish ? "Priority Folders to Shorten" : "Dossiers à raccourcir en priorité") + " (" + analysis.ImpactedFoldersCount + ")</button>");
            html.AppendLine("<button id=\"tFiles\" class=\"tab\">" + (isEnglish ? "Impacted Files List" : "Liste détaillée des fichiers") + " (" + analysis.ImpactedFiles.Count + ")</button>");
            html.AppendLine("</div>");
            html.AppendLine("<div class=\"bar\"><input id=\"q\" type=\"text\" placeholder=\"" + HtmlEsc(isEnglish ? "Filter by folder, filename or path..." : "Filtrer par dossier, nom de fichier ou chemin...") + "\"/><span id=\"cnt\" class=\"mono\"></span></div>");
            html.AppendLine("<div class=\"scroll\"><table id=\"tbl\"></table></div></div></div>");

            html.AppendLine("<script>");
            html.AppendLine("const IS_EN=" + (isEnglish ? "true" : "false") + ";");
            html.AppendLine("const DIRS=" + dirJson.ToString() + ";");
            html.AppendLine("const FILES=" + fileJson.ToString() + ";");
            html.AppendLine("let mode='dirs';");
            html.AppendLine("function esc(s){return String(s==null?'':s).replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;').replace(/\"/g,'&quot;');}");
            html.AppendLine("function render(){const q=(document.getElementById('q').value||'').trim().toLowerCase();const tbl=document.getElementById('tbl');let h='';let n=0;");
            html.AppendLine("if(mode==='dirs'){h='<thead><tr><th>'+(IS_EN?'Source Folder & Longest File Breakdown':'Dossier source & décomposition du chemin complet')+'</th><th>'+(IS_EN?'> 255':'Crit. > 255')+'</th><th>'+(IS_EN?'Source Max':'Orig. max')+'</th><th>'+(IS_EN?'Archive Max':'Cible max')+'</th><th>'+(IS_EN?'Excess':'Excédent')+'</th><th>'+(IS_EN?'Recommended Action':'Action recommandée')+'</th></tr></thead><tbody>';");
            html.AppendLine("for(let i=0;i<DIRS.length;i++){const r=DIRS[i];if(q&&!(r[0]+' '+r[2]+' '+r[10]).toLowerCase().includes(q))continue;n++;const b=r[7]>0?'<span class=\"crit\">'+r[7]+'</span>':'<span class=\"warn\">0</span>';const ds=(r[6]>=0?('+'+r[6]):String(r[6]));const brk=IS_EN?('Folder '+r[1]+' + File '+r[3]+' = '+r[4]+' (source) | Archive prefix '+ds+' → '+r[5]+' chars'):('Dossier '+r[1]+' + Fichier '+r[3]+' = '+r[4]+' car. (source) | Préfixe archive '+ds+' → '+r[5]+' car.');h+='<tr><td><div class=\"mono\">'+esc(r[0])+' <span style=\"color:#64748B\">('+r[1]+' car.)</span></div><div class=\"mono\" style=\"color:#1D4ED8;margin-top:2px\">&#8627; '+(IS_EN?'Longest file: ':'Fichier le plus long : ')+esc(r[2])+' ('+r[3]+' car.)</div><div style=\"font-size:11.2px;color:#475569;margin-top:2px\">'+esc(brk)+'</div></td><td>'+b+'</td><td>'+r[4]+'</td><td><strong>'+r[5]+'</strong></td><td>'+(r[9]>0?('+'+r[9]):'0')+'</td><td>'+esc(r[10])+'</td></tr>';}h+='</tbody>';}");
            html.AppendLine("else{h='<thead><tr><th>'+(IS_EN?'Severity':'Sévérité')+'</th><th>'+(IS_EN?'Src Len':'Orig.')+'</th><th>'+(IS_EN?'Target Len':'Cible')+'</th><th>'+(IS_EN?'Excess':'Excédent')+'</th><th>'+(IS_EN?'File & Paths':'Fichier & Chemins')+'</th><th>'+(IS_EN?'Recommended Action':'Action recommandée')+'</th></tr></thead><tbody>';");
            html.AppendLine("for(let i=0;i<FILES.length;i++){const r=FILES[i];if(q&&!(r[5]+' '+r[6]+' '+r[7]+' '+r[8]).toLowerCase().includes(q))continue;n++;const b=r[1]?'<span class=\"crit\">'+esc(r[0])+'</span>':'<span class=\"warn\">'+esc(r[0])+'</span>';h+='<tr><td>'+b+'</td><td>'+r[2]+'</td><td><strong>'+r[3]+'</strong></td><td>'+(r[4]>0?('+'+r[4]):'0')+'</td><td><strong>'+esc(r[5])+'</strong><div class=\"mono\" style=\"color:#475569\">Src: '+esc(r[6])+'</div><div class=\"mono\" style=\"color:#1D4ED8\">Dst: '+esc(r[7])+'</div></td><td>'+esc(r[8])+'</td></tr>';}h+='</tbody>';}");
            html.AppendLine("tbl.innerHTML=h;document.getElementById('cnt').textContent=n+(IS_EN?' row(s)':' ligne(s)');}");
            html.AppendLine("document.getElementById('tDirs').onclick=()=>{mode='dirs';document.getElementById('tDirs').classList.add('act');document.getElementById('tFiles').classList.remove('act');render();};");
            html.AppendLine("document.getElementById('tFiles').onclick=()=>{mode='files';document.getElementById('tFiles').classList.add('act');document.getElementById('tDirs').classList.remove('act');render();};");
            html.AppendLine("document.getElementById('q').oninput=render;render();</script></body></html>");

            if (NativeWin32.FileExistsSafe(htmlPath) && !IsReparsePointFile(htmlPath))
                NativeWin32.DeleteFileSafe(htmlPath);
            using (var hfs = NativeWin32.OpenWriteStreamSafe(htmlPath, 65536))
            using (var hsw = new StreamWriter(hfs, utf8Bom))
            {
                hsw.Write(html.ToString());
            }

            analysis.OutputDir = outDir;
            analysis.CsvPath = csvPath;
            analysis.HtmlPath = htmlPath;
            return analysis;
        }

        /// <summary>
        /// Crée une copie filtrée de l'aperçu d'archivage en excluant un ensemble précis de fichiers
        /// (ex. fichiers > 255 car. écartés pour traitement séparé, laissés 100 % intacts à la source).
        /// </summary>
        public static GuidedArchivePreview FilterOutPathsFromPreview(
            GuidedArchivePreview original,
            HashSet<string> excludedSourcePaths)
        {
            if (original == null) return null;
            if (excludedSourcePaths == null || excludedSourcePaths.Count == 0) return original;

            var filtered = new GuidedArchivePreview
            {
                SourceRoot = original.SourceRoot,
                SourceFolderName = original.SourceFolderName,
                InactiveMonths = original.InactiveMonths,
                UseAccessDate = original.UseAccessDate,
                SkipTempSystemFiles = original.SkipTempSystemFiles,
                CutoffDate = original.CutoffDate,
                LivingFilesCount = original.LivingFilesCount,
                LivingBytes = original.LivingBytes,
                SkippedTempFilesCount = original.SkippedTempFilesCount,
                SkippedTempBytes = original.SkippedTempBytes
            };

            string rootNorm = NormalizeRoot(original.SourceRoot);
            var matchedSubfolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (original.SimulatedFiles != null && original.SimulatedFiles.Count > 0)
            {
                for (int i = 0; i < original.SimulatedFiles.Count; i++)
                {
                    var sf = original.SimulatedFiles[i];
                    if (sf == null || string.IsNullOrWhiteSpace(sf.OriginalPath)) continue;
                    if (excludedSourcePaths.Contains(sf.OriginalPath))
                    {
                        filtered.LivingFilesCount++;
                        filtered.LivingBytes += sf.SizeBytes;
                        continue;
                    }
                    filtered.SimulatedFiles.Add(sf);
                    filtered.EligibleFilePaths.Add(sf.OriginalPath);
                    filtered.ArchiveFilesCount++;
                    filtered.ArchiveBytes += sf.SizeBytes;
                    if (sf.IsLongPathRisk) filtered.LongPathRiskCount++;
                    string dirKey = NormalizeRoot(NativeWin32.GetParentPathSafe(sf.OriginalPath));
                    if (!string.IsNullOrEmpty(dirKey) && !string.Equals(dirKey, rootNorm, StringComparison.OrdinalIgnoreCase))
                        matchedSubfolders.Add(dirKey);
                }
            }
            else if (original.EligibleFilePaths != null)
            {
                for (int i = 0; i < original.EligibleFilePaths.Count; i++)
                {
                    string p = original.EligibleFilePaths[i];
                    if (string.IsNullOrWhiteSpace(p) || excludedSourcePaths.Contains(p)) continue;
                    filtered.EligibleFilePaths.Add(p);
                    filtered.ArchiveFilesCount++;
                    if (p.Length > 255) filtered.LongPathRiskCount++;
                    string dirKey = NormalizeRoot(NativeWin32.GetParentPathSafe(p));
                    if (!string.IsNullOrEmpty(dirKey) && !string.Equals(dirKey, rootNorm, StringComparison.OrdinalIgnoreCase))
                        matchedSubfolders.Add(dirKey);
                }
            }
            filtered.ArchiveSubfoldersCount = matchedSubfolders.Count;
            return filtered;
        }
    }

    /// <summary>
    /// Entrée d'historique d'archivage / simulation / restauration pour le suivi régulier dans TreeGauge.
    /// </summary>
    public sealed class ArchiveHistoryEntry
    {
        public string Id { get; set; }
        public string Timestamp { get; set; }
        public string OperationType { get; set; } // Archivage | Simulation | Restauration
        public string UserName { get; set; }
        public string MachineName { get; set; }
        public string FolderName { get; set; }
        public string SourcePath { get; set; }
        public string ArchivePath { get; set; }
        public string CriterionLabel { get; set; }
        public int FilesCount { get; set; }
        public long BytesArchived { get; set; }
        public int SkippedCount { get; set; }
        public int ErrorCount { get; set; }
        public string Sha256Status { get; set; }
        public bool SourceCleaned { get; set; }
        public int SourceCleanedFiles { get; set; }
        public int SourceCleanedEmptyDirs { get; set; }
        public long ReclaimedBytes { get; set; }
        public string ManifestCsvPath { get; set; }
        public string HtmlIndexPath { get; set; }
        public string SimulationHtmlPath { get; set; }
        public string AnomaliesCsvPath { get; set; }
        public string StatusLabel { get; set; }

        public string SizeDisplay { get { return FolderNode.FormatBytes(BytesArchived); } }
        public string ReclaimedDisplay { get { return ReclaimedBytes > 0 ? FolderNode.FormatBytes(ReclaimedBytes) : "—"; } }
        public string FilesDisplay { get { return FilesCount.ToString("N0"); } }
        public string SourceCleanedDisplay
        {
            get
            {
                if (!SourceCleaned) return "Non (source intacte)";
                return "Oui (" + SourceCleanedFiles.ToString("N0") + " fich. / " + SourceCleanedEmptyDirs.ToString("N0") + " doss. vides)";
            }
        }
        public string PrimaryHtmlPath
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(HtmlIndexPath)) return HtmlIndexPath;
                return SimulationHtmlPath ?? "";
            }
        }
    }

    /// <summary>
    /// Registre persistant et protégé en intégrité (HMAC-SHA256 + DPAPI) de tous les archivages,
    /// simulations Avant/Après et restaurations effectués dans TreeGauge 1.0.0.
    /// </summary>
    public static class ArchiveHistoryStore
    {
        private static readonly object StoreLock = new object();
        private const int MaxEntries = 2000;

        public static string GetDefaultStorePath()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TreeGauge");
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            }
            catch { }
            return Path.Combine(dir, "TreeGauge_ArchiveHistory.json");
        }

        private static string QuoteCsvSafe(string val)
        {
            string s = (val ?? "").Replace('\r', ' ').Replace('\n', ' ');
            if (s.Length > 0 && (s[0] == '=' || s[0] == '+' || s[0] == '-' || s[0] == '@' || s[0] == '\t'))
                s = "'" + s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }

        private static string QuoteCell(string val)
        {
            string s = (val ?? "").Replace('\r', ' ').Replace('\n', ' ');
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }

        private static List<string> SplitLine(string line)
        {
            var res = new List<string>();
            if (line == null) return res;
            var cur = new StringBuilder();
            bool inQ = false;
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (inQ)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { cur.Append('"'); i++; }
                        else inQ = false;
                    }
                    else cur.Append(ch);
                }
                else
                {
                    if (ch == '"') inQ = true;
                    else if (ch == ';') { res.Add(cur.ToString()); cur.Length = 0; }
                    else cur.Append(ch);
                }
            }
            res.Add(cur.ToString());
            return res;
        }

        public static List<ArchiveHistoryEntry> Load(string customStorePath)
        {
            var list = new List<ArchiveHistoryEntry>();
            string path = string.IsNullOrWhiteSpace(customStorePath) ? GetDefaultStorePath() : customStorePath;
            lock (StoreLock)
            {
                try
                {
                    if (!File.Exists(path)) return list;
                    bool wasTampered;
                    string payload = JsonIntegrityHelper.ReadProtectedJson(path, out wasTampered);
                    if (wasTampered || string.IsNullOrWhiteSpace(payload)) return list;
                    string[] lines = payload.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (i == 0 && lines[i].StartsWith("V1;", StringComparison.Ordinal)) continue;
                        var c = SplitLine(lines[i]);
                        if (c.Count < 23) continue;
                        int fc = 0, sk = 0, er = 0, scf = 0, scd = 0;
                        long ba = 0, rb = 0;
                        int.TryParse(c[9], out fc);
                        long.TryParse(c[10], out ba);
                        int.TryParse(c[11], out sk);
                        int.TryParse(c[12], out er);
                        bool sc = string.Equals(c[14], "1", StringComparison.Ordinal);
                        int.TryParse(c[15], out scf);
                        int.TryParse(c[16], out scd);
                        long.TryParse(c[17], out rb);

                        list.Add(new ArchiveHistoryEntry
                        {
                            Id = c[0],
                            Timestamp = c[1],
                            OperationType = c[2],
                            UserName = c[3],
                            MachineName = c[4],
                            FolderName = c[5],
                            SourcePath = c[6],
                            ArchivePath = c[7],
                            CriterionLabel = c[8],
                            FilesCount = fc,
                            BytesArchived = ba,
                            SkippedCount = sk,
                            ErrorCount = er,
                            Sha256Status = c[13],
                            SourceCleaned = sc,
                            SourceCleanedFiles = scf,
                            SourceCleanedEmptyDirs = scd,
                            ReclaimedBytes = rb,
                            ManifestCsvPath = c[18],
                            HtmlIndexPath = c[19],
                            SimulationHtmlPath = c[20],
                            AnomaliesCsvPath = c[21],
                            StatusLabel = c[22]
                        });
                    }
                }
                catch { }
            }
            list.Sort((a, b) => string.Compare(b.Timestamp ?? "", a.Timestamp ?? "", StringComparison.OrdinalIgnoreCase));
            return list;
        }

        public static void Upsert(ArchiveHistoryEntry entry, string customStorePath)
        {
            if (entry == null) return;
            if (string.IsNullOrWhiteSpace(entry.Id)) entry.Id = Guid.NewGuid().ToString("N");
            if (string.IsNullOrWhiteSpace(entry.Timestamp)) entry.Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            if (string.IsNullOrWhiteSpace(entry.UserName)) entry.UserName = (Environment.UserDomainName ?? "") + "\\" + (Environment.UserName ?? "");
            if (string.IsNullOrWhiteSpace(entry.MachineName)) entry.MachineName = Environment.MachineName ?? "";

            string path = string.IsNullOrWhiteSpace(customStorePath) ? GetDefaultStorePath() : customStorePath;
            lock (StoreLock)
            {
                var list = Load(path);
                int existingIdx = -1;
                for (int i = 0; i < list.Count; i++)
                {
                    if (string.Equals(list[i].Id, entry.Id, StringComparison.OrdinalIgnoreCase)) { existingIdx = i; break; }
                }
                if (existingIdx >= 0) list[existingIdx] = entry;
                else list.Insert(0, entry);

                list.Sort((a, b) => string.Compare(b.Timestamp ?? "", a.Timestamp ?? "", StringComparison.OrdinalIgnoreCase));
                if (list.Count > MaxEntries) list.RemoveRange(MaxEntries, list.Count - MaxEntries);

                var sb = new StringBuilder(list.Count * 220 + 64);
                sb.AppendLine("V1;Id;Timestamp;OperationType;User;Machine;Folder;Source;Archive;Criterion;Files;Bytes;Skipped;Errors;Sha256;Cleaned;CleanFiles;CleanDirs;Reclaimed;Manifest;HtmlIdx;SimHtml;Anom;Status");
                for (int i = 0; i < list.Count; i++)
                {
                    var e = list[i];
                    sb.Append(QuoteCell(e.Id)).Append(';')
                      .Append(QuoteCell(e.Timestamp)).Append(';')
                      .Append(QuoteCell(e.OperationType)).Append(';')
                      .Append(QuoteCell(e.UserName)).Append(';')
                      .Append(QuoteCell(e.MachineName)).Append(';')
                      .Append(QuoteCell(e.FolderName)).Append(';')
                      .Append(QuoteCell(e.SourcePath)).Append(';')
                      .Append(QuoteCell(e.ArchivePath)).Append(';')
                      .Append(QuoteCell(e.CriterionLabel)).Append(';')
                      .Append(e.FilesCount).Append(';')
                      .Append(e.BytesArchived).Append(';')
                      .Append(e.SkippedCount).Append(';')
                      .Append(e.ErrorCount).Append(';')
                      .Append(QuoteCell(e.Sha256Status)).Append(';')
                      .Append(e.SourceCleaned ? "1" : "0").Append(';')
                      .Append(e.SourceCleanedFiles).Append(';')
                      .Append(e.SourceCleanedEmptyDirs).Append(';')
                      .Append(e.ReclaimedBytes).Append(';')
                      .Append(QuoteCell(e.ManifestCsvPath)).Append(';')
                      .Append(QuoteCell(e.HtmlIndexPath)).Append(';')
                      .Append(QuoteCell(e.SimulationHtmlPath)).Append(';')
                      .Append(QuoteCell(e.AnomaliesCsvPath)).Append(';')
                      .AppendLine(QuoteCell(e.StatusLabel));
                }

                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                JsonIntegrityHelper.WriteProtectedJson(path, sb.ToString());
            }
        }

        public static void ExportToCsv(List<ArchiveHistoryEntry> entries, string csvOutputPath, bool isEnglish)
        {
            string outDir = Path.GetDirectoryName(Path.GetFullPath(csvOutputPath)) ?? "";
            string dlpErr;
            if (!MirrorSafetyEngine.ValidateEnterpriseStorageDestination(outDir, isEnglish, out dlpErr))
                throw new InvalidOperationException(dlpErr);

            var lines = new List<string>((entries != null ? entries.Count : 0) + 1);
            lines.Add(isEnglish
                ? "DateTime;Operation;Folder;Criterion;Files;SizeBytes;Size;Skipped;Errors;SHA256Validation;SourceCleaned;CleanedFiles;CleanedEmptyDirs;ReclaimedBytes;ReclaimedSize;Status;User;Machine;SourcePath;ArchivePath;ManifestCsv;HtmlIndex"
                : "DateHeure;Operation;Dossier;Critere;Fichiers;VolumeOctets;Volume;Ignores;Erreurs;ValidationSHA256;SourceNettoyee;FichiersSupprimes;DossiersVidesSupprimes;EspaceLibereOctets;EspaceLibere;Statut;Utilisateur;Machine;CheminSource;EmplacementArchive;ManifesteCSV;IndexHTML");

            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    var e = entries[i];
                    lines.Add(string.Join(";", new string[] {
                        QuoteCsvSafe(e.Timestamp),
                        QuoteCsvSafe(e.OperationType),
                        QuoteCsvSafe(e.FolderName),
                        QuoteCsvSafe(e.CriterionLabel),
                        e.FilesCount.ToString(),
                        e.BytesArchived.ToString(),
                        QuoteCsvSafe(e.SizeDisplay),
                        e.SkippedCount.ToString(),
                        e.ErrorCount.ToString(),
                        QuoteCsvSafe(e.Sha256Status),
                        e.SourceCleaned ? (isEnglish ? "YES" : "OUI") : (isEnglish ? "NO" : "NON"),
                        e.SourceCleanedFiles.ToString(),
                        e.SourceCleanedEmptyDirs.ToString(),
                        e.ReclaimedBytes.ToString(),
                        QuoteCsvSafe(e.ReclaimedDisplay),
                        QuoteCsvSafe(e.StatusLabel),
                        QuoteCsvSafe(e.UserName),
                        QuoteCsvSafe(e.MachineName),
                        QuoteCsvSafe(e.SourcePath),
                        QuoteCsvSafe(e.ArchivePath),
                        QuoteCsvSafe(e.ManifestCsvPath),
                        QuoteCsvSafe(e.PrimaryHtmlPath)
                    }));
                }
            }
            File.WriteAllLines(csvOutputPath, lines.ToArray(), new UTF8Encoding(true));
        }
    }
}
