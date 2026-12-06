using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using TreeGaugeCore;

namespace TreeGaugeWpf
{
    internal class HistoryEntryDto
    {
        public string Date { get; set; }
        public string Path { get; set; }
        public long RawSize { get; set; }
        public long AllocSize { get; set; }
    }

    internal class DeletionConfirmResult
    {
        public bool Confirmed { get; set; }
        public bool HasNetwork { get; set; }
    }

    internal partial class AppController
    {
        internal readonly Window MainWindow;
        private readonly string _startupPath;
        private readonly Dictionary<string, object> _controls = new Dictionary<string, object>(StringComparer.Ordinal);
        private readonly BrushConverter _brushConv = new BrushConverter();
        private readonly JsonCompatSerializer _jsonSer = SafeJsonFactory.CreateSerializer();

        private static readonly string[] PaletteHex = new string[]
        {
            "#2563EB","#10B981","#F59E0B","#EF4444","#8B5CF6","#EC4899",
            "#06B6D4","#84CC16","#F97316","#6366F1","#14B8A6","#A855F7",
            "#0284C7","#059669","#D97706","#DC2626","#7C3AED","#DB2777",
            "#0891B2","#65A30D","#EA580C","#4F46E5","#0D9488","#64748B"
        };
        private readonly Brush[] _paletteBrushes;

        private static readonly string[] DefaultTabOrder = new string[]
        {
            "Graphique","Details","Extensions","Age","Proprietaires","Top100",
            "Historique","Anomalies","Doublons","Comparaison","Cout","Archivage","ExportsIA","Changelog","Aide"
        };

        // État global
        private ScanResult _currentScan;
        private FolderNode _activeNode;
        private FolderNode _liveRoot;
        private readonly ObservableCollection<FolderNode> _rootNodes = new ObservableCollection<FolderNode>();
        private FolderNode _highlightedTreeNode;
        private readonly Stack<FolderNode> _navHistory = new Stack<FolderNode>();
        private readonly Stack<FolderNode> _navForwardHistory = new Stack<FolderNode>();
        private CancellationTokenSource _cts;
        private object _scannerInstance;
        private Task<ScanResult> _scanTask;
        private readonly Stopwatch _stopwatch = new Stopwatch();
        private bool _isSyncingTree;
        private bool _isUpdatingPathBox;
        private List<string> _recentPaths = new List<string>();
        private readonly List<string> _integrityWarnings = new List<string>();
        private Task<List<DriveDisplayItem>> _drivesLoadTask;
        private DispatcherTimer _drivesLoadTimer;

        // Détails
        private List<DetailRowItem> _detailsAllRows;
        private string _detailsColorMode = "Size";
        private string _detailsSortProp = "RawSize";
        private bool _detailsSortAsc;
        private int _detailsPageIndex = 1;
        private int _detailsPageSize = 100;

        // Âge, Top100, Historique, Coûts
        private List<FileItem> _lastAgeBucketFiles = new List<FileItem>();
        private List<DetailRowItem> _ageFilesAllRows;
        private string _ageFilesColorMode = "Size";
        private string _ageFilesSortProp = "RawSize";
        private bool _ageFilesSortAsc;
        private int _ageFilesPageIndex = 1;
        private int _ageFilesPageSize = 100;
        private string _cachedAgeKey = "";
        private List<AgeBucketResult> _cachedAgeBuckets;
        private string _lastAgeBucketLabel = "";
        private List<Top100RowItem> _lastTop100Rows = new List<Top100RowItem>();
        private string _cachedTop100Key = "";
        private List<Top100RowItem> _cachedTop100Rows;
        private double _histZoom = 1.0;
        private readonly HashSet<string> _savedHistoryPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, object> _lastCostSim;
        private string _cachedCostKey = "";
        private CostSplitResult _cachedCostSplit;
        private string _cachedCostProfileKey = "";
        private CostMonthlyProfile _cachedCostProfile;
        private string _selectedCostSolution = "NetApp";
        private bool _isUpdatingCostSlider;
        private string _simSubView = "Cost";

        // Thème & langue
        private bool _isDarkTheme;
        private string _themeMode = "System";
        private bool _isUpdatingThemeCombo;
        private bool _themeAppliedOnce;
        private bool _changelogRendered;
        private string _uiLanguage = "fr";
        private bool _isUpdatingLangCombo;
        private UserPreferenceChangedEventHandler _winThemeEventHandler;

        // Extensions, Treemap, Camembert 3D
        private FolderNode _pieExplodedFolder;
        private FolderNode _pieLastRenderedNode;
        private string _cachedExtKey = "";
        private List<ExtensionRowItem> _cachedExtRows;
        private string _extSelectedLabel = "";
        private List<DetailRowItem> _extFilesAllRows;
        private string _extFilesColorMode = "Size";
        private string _extFilesSortProp = "RawSize";
        private bool _extFilesSortAsc;
        private int _extFilesPageIndex = 1;
        private int _extFilesPageSize = 100;
        private FolderNode _cachedTreemapNode;
        private List<ExtensionStat> _cachedTreemapStats;
        private List<TreemapBlock> _cachedTreemapBlocks;
        private double _treemapLastW;
        private double _treemapLastH;
        private double _treemapZoom = 1.0;
        private double _treemapPanX;
        private double _treemapPanY;
        private bool _treemapDragging;
        private bool _treemapDragMoved;
        private Point _treemapDragStart;
        private double _treemapPanStartX;
        private double _treemapPanStartY;
        private List<FileItem> _lastTreemapFiles = new List<FileItem>();
        private string _lastTreemapExt = "";
        private bool _treemapPanelOpen;

        // Anomalies & Santé / Propreté
        private List<AnomalyItem> _anomaliesAllRows;
        private List<AnomalyItem> _anomaliesFiltered;
        private string _cachedAnomKey = "";
        private AnomaliesReportResult _cachedAnomResult;
        private int _anomPageIndex = 1;
        private int _anomPageSize = 100;
        private string _anomActiveCategory = "Health";
        private bool _isAnomFileAccessScanning;
        private string _cachedHealthKey = "";
        private FolderHealthReportResult _cachedHealthResult;
        private int _healthColdYears = 2;

        // Doublons
        private List<DuplicateGroup> _dupAllGroups;
        private int _dupPageIndex = 1;
        private int _dupPageSize = 100;
        private DuplicateSearchJob _dupJob;
        private readonly Stopwatch _dupStopwatch = new Stopwatch();
        private DispatcherTimer _dupTimer;

        // Archivage & Azure
        private ArchiveReportResult _archReportResult;
        private List<ArchiveRecommendationItem> _archRecDisplayed;
        private int _archRecTopN = 0;
        private int _archRecPageIndex = 1;
        private int _archRecPageSize = 25;
        private bool _isUpdatingArchExtCombo;
        private bool _isUpdatingArchRecN;
        private List<ArchiveFileItem> _archFilteredFiles;
        private string _cachedArchKey = "";
        private int _archPageIndex = 1;
        private int _archPageSize = 100;
        private ArchiveActionJob _archJob;
        private ArchiveJobMeta _archJobMeta;
        private readonly Stopwatch _archStopwatch = new Stopwatch();
        private DispatcherTimer _archTimer;
        private string _lastArchiveDestDir = "";
        private string _lastStorageExplorerExe = "";
        private string _lastStorageExplorerLink = "";
        private string _lastAzureStageDir = "";
        private Window _openGuidedArchiveWin;
        private Window _openGuidedRestoreWin;
        private Window _openArchiveHistoryWin;
        private readonly Dictionary<string, int> _shiftCheckAnchorMap = new Dictionary<string, int>(StringComparer.Ordinal);
        private bool _isDupDeleting;
        private CancellationTokenSource _dupDelCts;

        // Propriétaires (tâche de fond non-bloquante + index mémoire)
        private string _cachedOwnersKey = "";
        private OwnersAnalysisResult _cachedOwnersResult;
        private List<OwnerQuotaRow> _cachedOwnersRows = new List<OwnerQuotaRow>();
        private List<OwnerQuotaRow> _filteredOwnersRows = new List<OwnerQuotaRow>();
        private List<OwnerFileItem> _ownerFilesAllRows = new List<OwnerFileItem>();
        private int _ownerFilesPageIndex = 1;
        private int _ownerFilesPageSize = 100;
        private string _selectedOwnerName = "";
        private OwnersAnalysisJob _ownersJob;
        private DispatcherTimer _ownersTimer;
        private readonly Stopwatch _ownersStopwatch = new Stopwatch();
        private string _ownersJobKey = "";
        private FolderNode _ownersJobNode;

        // Comparaison Snapshots
        private readonly List<SnapshotEntryMeta> _savedSnapshots = new List<SnapshotEntryMeta>();
        private SnapshotDiffResult _currentDiffResult;
        private List<DiffFolderItem> _diffFilteredFolders;
        private List<DiffFileItem> _diffFilteredFiles;
        private int _diffPageIndex = 1;
        private int _diffPageSize = 100;

        // IA & SharePoint & Changelog
        private string _preferredAiTool = "Copilot";
        private string _preferredAiCustomUrl = "";
        private string _preferredAiLocalPath = "";
        private string _preferredAiLocalName = "";
        private string _lastAiExportDir = "";
        private string _globalExportDir = "";
        private bool _autoSaveToGlobalExportDir = true;
        private bool _openHtmlAfterExport = true;
        private bool _checkUpdatesOnStartup = false;
        private bool _isCheckingUpdates = false;
        private string _preferredSharePointMode = "OneDrive";
        private string _changelogCategory = "All";

        public AppController(string startupPath)
        {
            _startupPath = startupPath ?? "";
            _paletteBrushes = new Brush[PaletteHex.Length];
            for (int i = 0; i < PaletteHex.Length; i++)
            {
                var br = (Brush)_brushConv.ConvertFromString(PaletteHex[i]);
                if (br.CanFreeze) br.Freeze();
                _paletteBrushes[i] = br;
            }

            FileIconResourceHelper.EnsureRegistered();
            string xaml = Program.LoadEmbeddedText("TreeGauge.MainWindow.xaml");
            MainWindow = Program.LoadXamlWindow(xaml);

            // Indexe tous les éléments x:Name de MainWindow.xaml
            var matches = Regex.Matches(xaml, @"x:Name=""([^""]+)""");
            foreach (Match m in matches)
            {
                string name = m.Groups[1].Value;
                if (!_controls.ContainsKey(name))
                {
                    object el = MainWindow.FindName(name);
                    if (el != null) _controls[name] = el;
                }
            }

            var tree = Ctrl<TreeView>("FolderTree");
            if (tree != null) tree.ItemsSource = _rootNodes;

            LoadI18nBundle();
            ApplyDefaultTabHeaderIcons();
            ApplyContextMenuShellIcons();
        }

        private void ApplyDefaultTabHeaderIcons()
        {
            var tc = Ctrl<TabControl>("MainTabs");
            if (tc == null) return;
            foreach (object obj in tc.Items)
            {
                var ti = obj as TabItem;
                if (ti != null && ti.Tag != null && ti.Header is string)
                {
                    ti.Header = TabHeaderIconFactory.BuildTabHeader(Convert.ToString(ti.Tag), (string)ti.Header);
                }
            }
        }

        private static T FindVisualParentOfType<T>(DependencyObject current) where T : DependencyObject
        {
            while (current != null)
            {
                var typed = current as T;
                if (typed != null) return typed;
                current = VisualTreeHelper.GetParent(current);
            }
            return null;
        }

        private static bool TrySetGridRowChecked(object item, bool isChecked)
        {
            if (item == null) return false;
            var d = item as DetailRowItem; if (d != null) { d.IsSelected = isChecked; return true; }
            var t = item as Top100RowItem; if (t != null) { t.IsSelected = isChecked; return true; }
            var o = item as OwnerFileItem; if (o != null) { o.IsSelected = isChecked; return true; }
            var a = item as AnomalyItem; if (a != null) { a.IsSelected = isChecked; return true; }
            var af = item as ArchiveFileItem; if (af != null) { af.IsSelected = isChecked; return true; }
            var ar = item as ArchiveRecommendationItem; if (ar != null) { ar.IsSelected = isChecked; return true; }
            var dup = item as DuplicateDisplayRow;
            if (dup != null)
            {
                if (dup.IsGroupHeader) return false;
                dup.IsChecked = isChecked;
                return true;
            }
            return false;
        }

        private static bool? TryGetGridRowChecked(object item)
        {
            if (item == null) return null;
            var d = item as DetailRowItem; if (d != null) return d.IsSelected;
            var t = item as Top100RowItem; if (t != null) return t.IsSelected;
            var o = item as OwnerFileItem; if (o != null) return o.IsSelected;
            var a = item as AnomalyItem; if (a != null) return a.IsSelected;
            var af = item as ArchiveFileItem; if (af != null) return af.IsSelected;
            var ar = item as ArchiveRecommendationItem; if (ar != null) return ar.IsSelected;
            var dup = item as DuplicateDisplayRow;
            if (dup != null) return dup.IsGroupHeader ? (bool?)null : dup.IsChecked;
            return null;
        }

        private static T FindVisualChildOfType<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null) return null;
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                var typed = child as T;
                if (typed != null) return typed;
                var nested = FindVisualChildOfType<T>(child);
                if (nested != null) return nested;
            }
            return null;
        }

        private static long TryGetGridRowSize(object item)
        {
            if (item == null) return 0L;
            var d = item as DetailRowItem; if (d != null) return d.RawSize;
            var t = item as Top100RowItem; if (t != null) return t.RawSize;
            var o = item as OwnerFileItem; if (o != null) return o.RawSize;
            var a = item as AnomalyItem; if (a != null) return a.RawSize;
            var af = item as ArchiveFileItem; if (af != null) return af.RawSize;
            var ar = item as ArchiveRecommendationItem; if (ar != null) return ar.TotalSize;
            var dup = item as DuplicateDisplayRow;
            if (dup != null) return (dup.IsGroupHeader || dup.EntryRef == null) ? 0L : dup.EntryRef.Size;
            var sf = item as SimpleFileDisplayRow; if (sf != null) return sf.RawSize;
            var df = item as DiffFileItem; if (df != null) return df.SizeB > 0 ? df.SizeB : df.SizeA;
            var gs = item as GlobalSearchRow; if (gs != null) return gs.RawSize;
            var fi = item as FileItem; if (fi != null) return fi.RawSize;
            return 0L;
        }

        private static bool IsCheckboxGridName(string gridName)
        {
            return gridName == "DetailsGrid"
                || gridName == "ExtFilesGrid"
                || gridName == "AgeFilesGrid"
                || gridName == "OwnerFilesGrid"
                || gridName == "Top100Grid"
                || gridName == "ArchRecGrid"
                || gridName == "ArchFilesGrid"
                || gridName == "AnomaliesGrid"
                || gridName == "DuplicatesGrid";
        }

        internal void UpdateFileListSelectionSummary(string gridName)
        {
            if (string.IsNullOrEmpty(gridName)) return;
            if (gridName == "ArchFilesGrid") { UpdateArchSelectedSummary(); return; }
            if (gridName == "ArchRecGrid") { UpdateArchRecSelectedSummary(); return; }

            string brdName = null, lblName = null;
            bool isItemNoun = false;
            bool isDupNoun = false;
            if (gridName == "DetailsGrid") { brdName = "BrdDetailsSelSummary"; lblName = "LblDetailsSelSummary"; isItemNoun = true; }
            else if (gridName == "ExtFilesGrid") { brdName = "BrdExtFilesSelSummary"; lblName = "LblExtFilesSelSummary"; }
            else if (gridName == "AgeFilesGrid") { brdName = "BrdAgeFilesSelSummary"; lblName = "LblAgeFilesSelSummary"; }
            else if (gridName == "OwnerFilesGrid") { brdName = "BrdOwnerFilesSelSummary"; lblName = "LblOwnerFilesSelSummary"; }
            else if (gridName == "Top100Grid") { brdName = "BrdTop100SelSummary"; lblName = "LblTop100SelSummary"; }
            else if (gridName == "AnomaliesGrid") { brdName = "BrdAnomSelSummary"; lblName = "LblAnomSelSummary"; isItemNoun = true; }
            else if (gridName == "DuplicatesGrid") { brdName = "BrdDupSelSummary"; lblName = "LblDupSelSummary"; isDupNoun = true; }
            else if (gridName == "TreemapFilesGrid") { brdName = "BrdTreemapSelSummary"; lblName = "LblTreemapSelSummary"; }
            else if (gridName == "DiffFilesGrid") { brdName = "BrdDiffFilesSelSummary"; lblName = "LblDiffFilesSelSummary"; }
            else return;

            var grid = Ctrl<DataGrid>(gridName);
            int selCount = 0;
            long selBytes = 0L;

            if (gridName == "DetailsGrid")
            {
                if (_detailsAllRows != null && _detailsAllRows.Count > 0)
                {
                    for (int i = 0; i < _detailsAllRows.Count; i++)
                        if (_detailsAllRows[i].IsSelected) { selCount++; selBytes += _detailsAllRows[i].RawSize; }
                }
                else if (grid != null && grid.Items != null)
                {
                    for (int i = 0; i < grid.Items.Count; i++)
                    {
                        var r = grid.Items[i] as DetailRowItem;
                        if (r != null && r.IsSelected) { selCount++; selBytes += r.RawSize; }
                    }
                }
            }
            else if (gridName == "ExtFilesGrid")
            {
                if (_extFilesAllRows != null && _extFilesAllRows.Count > 0)
                {
                    for (int i = 0; i < _extFilesAllRows.Count; i++)
                        if (_extFilesAllRows[i].IsSelected) { selCount++; selBytes += _extFilesAllRows[i].RawSize; }
                }
                else if (grid != null && grid.Items != null)
                {
                    for (int i = 0; i < grid.Items.Count; i++)
                    {
                        var r = grid.Items[i] as DetailRowItem;
                        if (r != null && r.IsSelected) { selCount++; selBytes += r.RawSize; }
                    }
                }
            }
            else if (gridName == "AgeFilesGrid")
            {
                if (_ageFilesAllRows != null && _ageFilesAllRows.Count > 0)
                {
                    for (int i = 0; i < _ageFilesAllRows.Count; i++)
                        if (_ageFilesAllRows[i].IsSelected) { selCount++; selBytes += _ageFilesAllRows[i].RawSize; }
                }
                else if (grid != null && grid.Items != null)
                {
                    for (int i = 0; i < grid.Items.Count; i++)
                    {
                        var r = grid.Items[i] as DetailRowItem;
                        if (r != null && r.IsSelected) { selCount++; selBytes += r.RawSize; }
                    }
                }
            }
            else if (gridName == "OwnerFilesGrid")
            {
                if (_ownerFilesAllRows != null && _ownerFilesAllRows.Count > 0)
                {
                    for (int i = 0; i < _ownerFilesAllRows.Count; i++)
                        if (_ownerFilesAllRows[i].IsSelected) { selCount++; selBytes += _ownerFilesAllRows[i].RawSize; }
                }
                else if (grid != null && grid.Items != null)
                {
                    for (int i = 0; i < grid.Items.Count; i++)
                    {
                        var r = grid.Items[i] as OwnerFileItem;
                        if (r != null && r.IsSelected) { selCount++; selBytes += r.RawSize; }
                    }
                }
            }
            else if (gridName == "Top100Grid")
            {
                if (_lastTop100Rows != null && _lastTop100Rows.Count > 0)
                {
                    for (int i = 0; i < _lastTop100Rows.Count; i++)
                        if (_lastTop100Rows[i].IsSelected) { selCount++; selBytes += _lastTop100Rows[i].RawSize; }
                }
                else if (grid != null && grid.Items != null)
                {
                    for (int i = 0; i < grid.Items.Count; i++)
                    {
                        var r = grid.Items[i] as Top100RowItem;
                        if (r != null && r.IsSelected) { selCount++; selBytes += r.RawSize; }
                    }
                }
            }
            else if (gridName == "AnomaliesGrid")
            {
                var src = (_anomaliesFiltered != null && _anomaliesFiltered.Count > 0) ? _anomaliesFiltered : _anomaliesAllRows;
                if (src != null && src.Count > 0)
                {
                    for (int i = 0; i < src.Count; i++)
                        if (src[i].IsSelected) { selCount++; selBytes += src[i].RawSize; }
                }
                else if (grid != null && grid.Items != null)
                {
                    for (int i = 0; i < grid.Items.Count; i++)
                    {
                        var r = grid.Items[i] as AnomalyItem;
                        if (r != null && r.IsSelected) { selCount++; selBytes += r.RawSize; }
                    }
                }
            }
            else if (gridName == "DuplicatesGrid")
            {
                if (_dupAllGroups != null && _dupAllGroups.Count > 0)
                {
                    for (int g = 0; g < _dupAllGroups.Count; g++)
                    {
                        var grp = _dupAllGroups[g];
                        if (grp == null || grp.Entries == null) continue;
                        for (int j = 0; j < grp.Entries.Count; j++)
                            if (grp.Entries[j].IsChecked) { selCount++; selBytes += grp.Entries[j].Size; }
                    }
                }
                else if (grid != null && grid.Items != null)
                {
                    for (int i = 0; i < grid.Items.Count; i++)
                    {
                        var dr = grid.Items[i] as DuplicateDisplayRow;
                        if (dr != null && !dr.IsGroupHeader && dr.IsChecked)
                        {
                            selCount++;
                            selBytes += (dr.EntryRef != null ? dr.EntryRef.Size : dr.Size);
                        }
                    }
                }
            }

            // Pour les grilles sans cases à cocher (Treemap, Comparaison) ou en fallback multi-lignes
            bool isExtendedOnly = (gridName == "TreemapFilesGrid" || gridName == "DiffFilesGrid");
            if (selCount == 0 && grid != null && grid.SelectedItems != null && grid.SelectedItems.Count > (isExtendedOnly ? 0 : 1))
            {
                for (int i = 0; i < grid.SelectedItems.Count; i++)
                {
                    var it = grid.SelectedItems[i];
                    var dr = it as DuplicateDisplayRow;
                    if (dr != null && dr.IsGroupHeader) continue;
                    selCount++;
                    selBytes += TryGetGridRowSize(it);
                }
            }

            var brd = Ctrl<UIElement>(brdName);
            var lbl = Ctrl<TextBlock>(lblName);
            if (brd == null || lbl == null) return;

            if (selCount <= 0)
            {
                brd.Visibility = Visibility.Collapsed;
                lbl.Text = "";
                return;
            }

            bool isEn = (_uiLanguage == "en");
            string text;
            if (isEn)
            {
                string noun = isDupNoun ? (selCount > 1 ? "duplicates checked" : "duplicate checked")
                    : (isItemNoun ? (selCount > 1 ? "items selected" : "item selected")
                    : (selCount > 1 ? "files selected" : "file selected"));
                text = selCount.ToString("N0") + " " + noun + " — " + FormatSize(selBytes);
            }
            else
            {
                string noun = isDupNoun ? (selCount > 1 ? "doublons cochés" : "doublon coché")
                    : (isItemNoun ? (selCount > 1 ? "éléments sélectionnés" : "élément sélectionné")
                    : (selCount > 1 ? "fichiers sélectionnés" : "fichier sélectionné"));
                text = selCount.ToString("N0") + " " + noun + " — " + FormatSize(selBytes);
            }

            lbl.Text = text;
            brd.Visibility = Visibility.Visible;
        }

        internal void ApplyShiftCheckboxRange(DataGrid grid, string gridKey, int anchorIdx, int curIdx, bool targetChecked)
        {
            if (grid == null || grid.Items == null) return;
            int count = grid.Items.Count;
            if (count <= 0) return;
            int lo = Math.Max(0, Math.Min(anchorIdx, curIdx));
            int hi = Math.Min(count - 1, Math.Max(anchorIdx, curIdx));
            for (int i = lo; i <= hi; i++)
            {
                TrySetGridRowChecked(grid.Items[i], targetChecked);
            }
            _shiftCheckAnchorMap[gridKey] = curIdx;
            UpdateFileListSelectionSummary(gridKey);
        }

        internal bool NavigateDataGridByKey(DataGrid grid, string gName, Key key, bool isCheckboxGrid, bool shiftHeld)
        {
            if (grid == null || grid.Items == null || grid.Items.Count == 0) return false;
            int count = grid.Items.Count;
            int curIdx = grid.SelectedIndex;

            if (key == Key.Space && isCheckboxGrid)
            {
                if (curIdx < 0 || curIdx >= count) return false;
                bool? curChecked = TryGetGridRowChecked(grid.Items[curIdx]);
                if (!curChecked.HasValue) return false;
                TrySetGridRowChecked(grid.Items[curIdx], !curChecked.Value);
                _shiftCheckAnchorMap[gName] = curIdx;
                UpdateFileListSelectionSummary(gName);
                return true;
            }

            int pageStep = 18;
            var sv = FindVisualChildOfType<ScrollViewer>(grid);
            double rowH = (grid.RowHeight > 0 && !double.IsNaN(grid.RowHeight)) ? grid.RowHeight : 27.0;
            if (sv != null && sv.ActualHeight > rowH + 32.0)
                pageStep = Math.Max(1, (int)Math.Floor((sv.ActualHeight - 32.0) / rowH));

            int nextIdx;
            if (key == Key.Up) nextIdx = (curIdx < 0) ? 0 : Math.Max(0, curIdx - 1);
            else if (key == Key.Down) nextIdx = (curIdx < 0) ? 0 : Math.Min(count - 1, curIdx + 1);
            else if (key == Key.Home) nextIdx = 0;
            else if (key == Key.End) nextIdx = count - 1;
            else if (key == Key.PageUp) nextIdx = (curIdx < 0) ? 0 : Math.Max(0, curIdx - pageStep);
            else if (key == Key.PageDown) nextIdx = (curIdx < 0) ? 0 : Math.Min(count - 1, curIdx + pageStep);
            else return false;

            object targetItem = grid.Items[nextIdx];
            if (shiftHeld && isCheckboxGrid)
            {
                int anchorIdx;
                if (!_shiftCheckAnchorMap.TryGetValue(gName, out anchorIdx) || anchorIdx < 0 || anchorIdx >= count)
                    anchorIdx = (curIdx >= 0 && curIdx < count) ? curIdx : nextIdx;
                bool? anchorState = TryGetGridRowChecked(grid.Items[anchorIdx]);
                bool targetState = anchorState.HasValue ? anchorState.Value : true;
                ApplyShiftCheckboxRange(grid, gName, anchorIdx, nextIdx, targetState);
                grid.SelectedIndex = nextIdx;
                grid.CurrentItem = targetItem;
            }
            else if (shiftHeld && grid.SelectionMode == DataGridSelectionMode.Extended)
            {
                int anchorIdx;
                if (!_shiftCheckAnchorMap.TryGetValue(gName, out anchorIdx) || anchorIdx < 0 || anchorIdx >= count)
                    anchorIdx = (curIdx >= 0 && curIdx < count) ? curIdx : nextIdx;
                int lo = Math.Min(anchorIdx, nextIdx);
                int hi = Math.Max(anchorIdx, nextIdx);
                grid.SelectedItems.Clear();
                for (int i = lo; i <= hi; i++) grid.SelectedItems.Add(grid.Items[i]);
                grid.CurrentItem = targetItem;
                UpdateFileListSelectionSummary(gName);
            }
            else
            {
                if (grid.SelectionMode == DataGridSelectionMode.Extended)
                    grid.SelectedItems.Clear();
                grid.SelectedIndex = nextIdx;
                grid.CurrentItem = targetItem;
                _shiftCheckAnchorMap[gName] = nextIdx;
                UpdateFileListSelectionSummary(gName);
            }

            grid.ScrollIntoView(targetItem);
            int focusIdx = nextIdx;
            grid.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
            {
                try
                {
                    var rowContainer = grid.ItemContainerGenerator.ContainerFromIndex(focusIdx) as DataGridRow;
                    if (rowContainer != null) rowContainer.Focus();
                }
                catch { }
            }));
            return true;
        }

        /// <summary>
        /// Active :
        /// 1) La sélection multiple par plage (Shift + clic et Shift + clavier) sur tous les tableaux à cases à cocher ;
        /// 2) La navigation clavier fluide (Haut, Bas, Début/Home, Fin/End, Page Haut, Page Bas, Espace) sur toutes les listes ;
        /// 3) Les compteurs temps réel « nombre de fichiers sélectionnés + taille sélectionnée » dans tous les onglets.
        /// </summary>
        internal void WireShiftCheckboxSelectionForAllGrids()
        {
            string[] checkboxGrids = new string[]
            {
                "DetailsGrid",
                "ExtFilesGrid",
                "AgeFilesGrid",
                "OwnerFilesGrid",
                "Top100Grid",
                "ArchRecGrid",
                "ArchFilesGrid",
                "AnomaliesGrid",
                "DuplicatesGrid"
            };

            string[] allNavGrids = new string[]
            {
                "DetailsGrid",
                "ExtFilesGrid",
                "AgeFilesGrid",
                "OwnerFilesGrid",
                "Top100Grid",
                "ArchRecGrid",
                "ArchFilesGrid",
                "AnomaliesGrid",
                "HealthGrid",
                "DuplicatesGrid",
                "TreemapFilesGrid",
                "DiffFilesGrid",
                "DiffFoldersGrid",
                "ExtensionsGrid",
                "OwnersGrid",
                "DrivesGrid",
                "CostComparisonGrid"
            };

            for (int gIdx = 0; gIdx < checkboxGrids.Length; gIdx++)
            {
                string gName = checkboxGrids[gIdx];
                var grid = Ctrl<DataGrid>(gName);
                if (grid == null) continue;

                // 1. Shift + clic direct sur une case à cocher + rafraîchissement compteur
                grid.AddHandler(
                    System.Windows.Controls.Primitives.ButtonBase.ClickEvent,
                    new RoutedEventHandler(delegate(object sender, RoutedEventArgs e)
                    {
                        var cb = e.OriginalSource as CheckBox;
                        if (cb == null) return;
                        var row = FindVisualParentOfType<DataGridRow>(cb);
                        if (row == null || row.Item == null) return;
                        int curIdx = grid.Items.IndexOf(row.Item);
                        if (curIdx < 0) return;

                        bool targetChecked = (cb.IsChecked == true);
                        int anchorIdx;
                        bool shiftHeld = ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift);
                        if (shiftHeld && _shiftCheckAnchorMap.TryGetValue(gName, out anchorIdx) && anchorIdx >= 0 && anchorIdx < grid.Items.Count)
                        {
                            ApplyShiftCheckboxRange(grid, gName, anchorIdx, curIdx, targetChecked);
                        }
                        else
                        {
                            _shiftCheckAnchorMap[gName] = curIdx;
                            UpdateFileListSelectionSummary(gName);
                        }
                    }));

                // 2. Shift + clic n'importe où sur une ligne (hors CheckBox / Button) pour cocher/décocher la plage
                grid.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
                {
                    var dep = e.OriginalSource as DependencyObject;
                    if (dep == null) return;
                    if (FindVisualParentOfType<CheckBox>(dep) != null) return;
                    if (FindVisualParentOfType<Button>(dep) != null) return;
                    var row = FindVisualParentOfType<DataGridRow>(dep);
                    if (row == null || row.Item == null) return;
                    int curIdx = grid.Items.IndexOf(row.Item);
                    if (curIdx < 0) return;

                    bool shiftHeld = ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift);
                    if (shiftHeld)
                    {
                        int anchorIdx;
                        if (_shiftCheckAnchorMap.TryGetValue(gName, out anchorIdx) && anchorIdx >= 0 && anchorIdx < grid.Items.Count)
                        {
                            bool? anchorState = TryGetGridRowChecked(grid.Items[anchorIdx]);
                            bool targetState = anchorState.HasValue ? anchorState.Value : true;
                            ApplyShiftCheckboxRange(grid, gName, anchorIdx, curIdx, targetState);
                        }
                        else
                        {
                            TrySetGridRowChecked(row.Item, true);
                            _shiftCheckAnchorMap[gName] = curIdx;
                            UpdateFileListSelectionSummary(gName);
                        }
                    }
                    else
                    {
                        _shiftCheckAnchorMap[gName] = curIdx;
                    }
                };
            }

            // 3. Navigation clavier (Haut / Bas / Home / Fin / PageUp / PageDown / Espace) + compteurs sur toutes les listes
            for (int i = 0; i < allNavGrids.Length; i++)
            {
                string gName = allNavGrids[i];
                var grid = Ctrl<DataGrid>(gName);
                if (grid == null) continue;
                bool isCb = IsCheckboxGridName(gName);

                grid.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.OriginalSource is TextBox) return;
                    Key k = e.Key;
                    if (k == Key.Up || k == Key.Down || k == Key.Home || k == Key.End || k == Key.PageUp || k == Key.PageDown || (k == Key.Space && isCb))
                    {
                        bool shiftHeld = ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift);
                        if (NavigateDataGridByKey(grid, gName, k, isCb, shiftHeld))
                            e.Handled = true;
                    }
                };

                grid.SelectionChanged += delegate
                {
                    UpdateFileListSelectionSummary(gName);
                };

                var dpd = DependencyPropertyDescriptor.FromProperty(ItemsControl.ItemsSourceProperty, typeof(DataGrid));
                if (dpd != null)
                {
                    dpd.AddValueChanged(grid, delegate
                    {
                        _shiftCheckAnchorMap.Remove(gName);
                        UpdateFileListSelectionSummary(gName);
                    });
                }
            }

            // 4. Rafraîchit automatiquement les badges sur les boutons/cases « Tout cocher / Tout décocher / Auto-cocher »
            var bulkTriggers = new Tuple<string, string>[]
            {
                Tuple.Create("ChkDetailsSelectAll", "DetailsGrid"),
                Tuple.Create("ChkExtFilesSelectAll", "ExtFilesGrid"),
                Tuple.Create("ChkAgeFilesSelectAll", "AgeFilesGrid"),
                Tuple.Create("ChkOwnerFilesSelectAll", "OwnerFilesGrid"),
                Tuple.Create("ChkTop100SelectAll", "Top100Grid"),
                Tuple.Create("ChkAnomSelectAll", "AnomaliesGrid"),
                Tuple.Create("BtnDupAutoCheck", "DuplicatesGrid"),
                Tuple.Create("BtnDupUncheckAll", "DuplicatesGrid"),
                Tuple.Create("ChkArchSelectAll", "ArchFilesGrid"),
                Tuple.Create("ChkArchRecSelectAll", "ArchRecGrid")
            };
            for (int i = 0; i < bulkTriggers.Length; i++)
            {
                string ctrlName = bulkTriggers[i].Item1;
                string targetGrid = bulkTriggers[i].Item2;
                var btnBase = Ctrl<System.Windows.Controls.Primitives.ButtonBase>(ctrlName);
                if (btnBase != null)
                {
                    btnBase.Click += delegate
                    {
                        MainWindow.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                        {
                            UpdateFileListSelectionSummary(targetGrid);
                        }));
                    };
                }
            }
        }

        internal void ApplyContextMenuShellIcons()
        {
            foreach (var kv in _controls)
            {
                var mi = kv.Value as MenuItem;
                if (mi != null) TabHeaderIconFactory.UpgradeMenuItemShellIcon(mi);
            }
        }

        internal T Ctrl<T>(string name) where T : class
        {
            object o;
            if (_controls.TryGetValue(name, out o)) return o as T;
            return null;
        }

        internal Brush HexBrush(string hex)
        {
            var br = (Brush)_brushConv.ConvertFromString(hex);
            if (br != null && br.CanFreeze) br.Freeze();
            return br;
        }

        internal static string FormatSize(long bytes) { return FolderNode.FormatBytes(bytes); }

        internal static double ParseDoubleSafe(string txt, double fallback)
        {
            if (string.IsNullOrWhiteSpace(txt)) return fallback;
            double v;
            if (double.TryParse(txt.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 0)
                return v;
            return fallback;
        }

        internal static string EscapeCsvField(string val)
        {
            return CsvSecurity.SanitizeField(val);
        }

        internal string GetSafeDefaultExportDir()
        {
            string reason;
            try
            {
                string docs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "TreeGauge_Exports");
                if (MirrorSafetyEngine.ValidateEnterpriseStorageDestination(docs, false, out reason))
                    return docs;
            }
            catch { }
            try
            {
                string localFallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TreeGauge", "Exports");
                if (MirrorSafetyEngine.ValidateEnterpriseStorageDestination(localFallback, false, out reason))
                    return localFallback;
            }
            catch { }
            return @"C:\TreeGauge_Exports";
        }

        internal bool EnsureEnterpriseDestinationAllowed(string pathOrFile, Window ownerWin)
        {
            bool isEn = (_uiLanguage == "en");
            string checkDir = (pathOrFile ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(checkDir))
            {
                try
                {
                    if (!Directory.Exists(checkDir) && Path.HasExtension(checkDir))
                    {
                        string pDir = Path.GetDirectoryName(checkDir);
                        if (!string.IsNullOrWhiteSpace(pDir)) checkDir = pDir;
                    }
                }
                catch { }
            }
            string blockReason;
            if (MirrorSafetyEngine.ValidateEnterpriseStorageDestination(checkDir, isEn, out blockReason))
                return true;

            string title = isEn
                ? "TreeGauge 1.0.0 — Enterprise Security Policy (DLP)"
                : "TreeGauge 1.0.0 — Sécurité Entreprise (Zéro Exfiltration)";
            MessageBox.Show(blockReason, title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        internal string ResolveExportFilePath(string defaultName, string filter, out bool autoSaved)
        {
            autoSaved = false;
            string safeName = string.IsNullOrWhiteSpace(defaultName) ? ("TreeGauge_Export_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv") : defaultName;
            string gDir = (_globalExportDir ?? "").Trim();

            if (!string.IsNullOrWhiteSpace(gDir))
            {
                string blockReason;
                if (!MirrorSafetyEngine.ValidateEnterpriseStorageDestination(gDir, _uiLanguage == "en", out blockReason))
                {
                    EnsureEnterpriseDestinationAllowed(gDir, MainWindow);
                    return null;
                }
                try
                {
                    if (!Directory.Exists(gDir)) Directory.CreateDirectory(gDir);
                    if (_autoSaveToGlobalExportDir)
                    {
                        string candidate = Path.Combine(gDir, safeName);
                        string stem = Path.GetFileNameWithoutExtension(safeName);
                        string ext = Path.GetExtension(safeName);
                        int n = 2;
                        while (File.Exists(candidate) && n < 500)
                        {
                            candidate = Path.Combine(gDir, stem + "_" + n + ext);
                            n++;
                        }
                        autoSaved = true;
                        return candidate;
                    }
                }
                catch { }
            }

            var dlg = new SaveFileDialog { Filter = filter, FileName = safeName };
            if (!string.IsNullOrWhiteSpace(gDir) && Directory.Exists(gDir))
                dlg.InitialDirectory = gDir;
            if (dlg.ShowDialog() != true) return null;
            if (!EnsureEnterpriseDestinationAllowed(dlg.FileName, MainWindow)) return null;
            return dlg.FileName;
        }

        internal Window BuildCsvExportDoneDialog(string filePath, int rowCount)
        {
            bool isEn = (_uiLanguage == "en");
            string bgApp = GetActiveThemeHex("BgApp", _isDarkTheme ? "#202020" : "#F3F5F9");
            string bgCard = GetActiveThemeHex("BgSurface", _isDarkTheme ? "#2B2B2B" : "#FFFFFF");
            string bdCard = GetActiveThemeHex("BorderStrong", _isDarkTheme ? "#4A4A4A" : "#CBD5E1");
            string fgPri = GetActiveThemeHex("FgPrimary", _isDarkTheme ? "#FFFFFF" : "#0F172A");
            string fgMut = GetActiveThemeHex("FgMuted", _isDarkTheme ? "#BDBDBD" : "#475569");
            string bgPath = GetActiveThemeHex("BgKpiBlue", _isDarkTheme ? "#1C2E40" : "#EFF6FF");
            string bdPath = GetActiveThemeHex("BdKpiBlue", _isDarkTheme ? "#3B6E9C" : "#BFDBFE");
            string fgPath = GetActiveThemeHex("FgKpiBlue", _isDarkTheme ? "#60CDFF" : "#1D4ED8");
            string bgSec = GetActiveThemeHex("BgInput", _isDarkTheme ? "#323232" : "#FFFFFF");

            string title = isEn ? "TreeGauge — CSV Export Complete" : "TreeGauge — Export CSV réussi";
            string heading = isEn ? "✅ CSV file saved successfully" : "✅ Fichier CSV enregistré avec succès";
            string sub = isEn
                ? (rowCount.ToString("N0") + " data row(s) exported (UTF-8 BOM, Excel « ; » separator).")
                : (rowCount.ToString("N0") + " ligne(s) exportée(s) (UTF-8 BOM, séparateur Excel « ; »).");
            string lblOpenFile = isEn ? "Open CSV file" : "Ouvrir / Exécuter le CSV";
            string lblOpenDir = isEn ? "Open folder" : "Ouvrir le dossier";
            string lblClose = isEn ? "Close" : "Fermer";
            string hint = isEn
                ? "Choose an action below to open the CSV file directly or reveal it in Windows Explorer:"
                : "Choisissez une action pour exécuter directement le fichier CSV ou ouvrir son dossier dans l'Explorateur :";

            string xaml =
"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
"Title=\"" + XmlEsc(title) + "\" Width=\"600\" SizeToContent=\"Height\" WindowStartupLocation=\"CenterOwner\" ResizeMode=\"NoResize\" ShowInTaskbar=\"False\" Background=\"" + bgApp + "\" FontFamily=\"Segoe UI Variable, Segoe UI\">" +
"<StackPanel Margin=\"16\">" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"14,12\" Margin=\"0,0,0,12\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(heading) + "\" FontSize=\"15\" FontWeight=\"Bold\" Foreground=\"#10B981\"/>" +
"<TextBlock Text=\"" + XmlEsc(sub) + "\" FontSize=\"12\" Foreground=\"" + fgMut + "\" Margin=\"0,4,0,8\"/>" +
"<Border Background=\"" + bgPath + "\" BorderBrush=\"" + bdPath + "\" BorderThickness=\"1\" CornerRadius=\"6\" Padding=\"10,7\">" +
"<TextBlock x:Name=\"LblCsvExportPath\" Text=\"" + XmlEsc(filePath ?? "") + "\" FontFamily=\"Consolas\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgPath + "\" TextWrapping=\"Wrap\"/></Border>" +
"<TextBlock Text=\"" + XmlEsc(hint) + "\" FontSize=\"11.5\" Foreground=\"" + fgMut + "\" Margin=\"0,9,0,0\" TextWrapping=\"Wrap\"/>" +
"</StackPanel></Border>" +
"<DockPanel><StackPanel Orientation=\"Horizontal\" DockPanel.Dock=\"Right\">" +
"<Button x:Name=\"BtnCsvOpenFolder\" Padding=\"13,7\" Margin=\"0,0,8,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"><StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\"><Image Source=\"{StaticResource Win11ShellFolderImg}\" Width=\"15\" Height=\"15\" Margin=\"0,0,6,0\" RenderOptions.BitmapScalingMode=\"HighQuality\"/><TextBlock Text=\"" + XmlEsc(lblOpenDir) + "\" VerticalAlignment=\"Center\"/></StackPanel></Button>" +
"<Button x:Name=\"BtnCsvOpenFile\" Padding=\"14,7\" Margin=\"0,0,8,0\" Background=\"#2563EB\" Foreground=\"#FFFFFF\" BorderBrush=\"#1D4ED8\" FontWeight=\"Bold\" IsDefault=\"True\"><StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\"><Image Source=\"{StaticResource Win11ShellCsvImg}\" Width=\"15\" Height=\"15\" Margin=\"0,0,6,0\" RenderOptions.BitmapScalingMode=\"HighQuality\"/><TextBlock Text=\"" + XmlEsc(lblOpenFile) + "\" VerticalAlignment=\"Center\"/></StackPanel></Button>" +
"<Button x:Name=\"BtnCsvClose\" Content=\"" + XmlEsc(lblClose) + "\" Padding=\"13,7\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" IsCancel=\"True\"/>" +
"</StackPanel></DockPanel>" +
"</StackPanel></Window>";

            var dlg = Program.LoadXamlWindow(xaml);
            if (MainWindow != null && MainWindow.IsVisible) dlg.Owner = MainWindow;
            dlg.SourceInitialized += delegate { try { IntPtr h = new WindowInteropHelper(dlg).Handle; if (h != IntPtr.Zero) ThemeHelper.SetTitleBarDarkMode(h, _isDarkTheme); } catch { } };

            var bOpenFile = dlg.FindName("BtnCsvOpenFile") as Button;
            if (bOpenFile != null) bOpenFile.Click += delegate
            {
                try { Process.Start(new ProcessStartInfo { FileName = filePath, UseShellExecute = true }); }
                catch (Exception ex) { MessageBox.Show((isEn ? "Unable to open CSV file: " : "Impossible d'ouvrir le fichier CSV : ") + ex.Message, "TreeGauge", MessageBoxButton.OK, MessageBoxImage.Warning); }
                dlg.DialogResult = true;
                dlg.Close();
            };
            var bOpenDir = dlg.FindName("BtnCsvOpenFolder") as Button;
            if (bOpenDir != null) bOpenDir.Click += delegate
            {
                try { ShellHelper.OpenInExplorer(filePath, false); } catch { }
                dlg.DialogResult = true;
                dlg.Close();
            };
            return dlg;
        }

        internal void ShowCsvExportDoneDialog(string filePath, int rowCount)
        {
            try
            {
                var dlg = BuildCsvExportDoneDialog(filePath, rowCount);
                dlg.ShowDialog();
            }
            catch
            {
                MessageBox.Show("Export CSV enregistré :\n" + filePath + "\n(" + rowCount + " lignes)", "TreeGauge — Export CSV", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        internal void ExportCsvFrench(List<Dictionary<string, string>> rows, string[] headers, string defaultName)
        {
            bool autoSaved;
            string targetPath = ResolveExportFilePath(defaultName, "Fichier CSV (*.csv)|*.csv", out autoSaved);
            if (string.IsNullOrWhiteSpace(targetPath)) return;
            var lines = new List<string>(rows.Count + 1);
            lines.Add(string.Join(";", headers));
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                var vals = new string[headers.Length];
                for (int h = 0; h < headers.Length; h++)
                {
                    string v;
                    r.TryGetValue(headers[h], out v);
                    vals[h] = EscapeCsvField(v ?? "");
                }
                lines.Add(string.Join(";", vals));
            }
            File.WriteAllLines(targetPath, lines.ToArray(), new UTF8Encoding(true));
            SetStatus("Export CSV réussi : " + targetPath + " (" + rows.Count + " lignes).");
            ShowCsvExportDoneDialog(targetPath, rows.Count);
        }

        internal void OpenDeleteAuditLog()
        {
            ShowAuditReportDialog();
        }

        internal void ShowGlobalSettingsDialog() { ShowGlobalSettingsDialog(false); }

        internal bool ShowGlobalSettingsDialog(bool firstRunMandatory)
        {
            bool isEn = (_uiLanguage == "en");
            string bgApp = GetActiveThemeHex("BgApp", _isDarkTheme ? "#202020" : "#F3F5F9");
            string bgCard = GetActiveThemeHex("BgSurface", _isDarkTheme ? "#2B2B2B" : "#FFFFFF");
            string bdCard = GetActiveThemeHex("BorderStrong", _isDarkTheme ? "#4A4A4A" : "#D6DCE6");
            string fgPri = GetActiveThemeHex("FgPrimary", _isDarkTheme ? "#FFFFFF" : "#0F172A");
            string fgMut = GetActiveThemeHex("FgMuted", _isDarkTheme ? "#BDBDBD" : "#475569");
            string bgInp = GetActiveThemeHex("BgInput", _isDarkTheme ? "#323232" : "#FFFFFF");
            string bgSec = GetActiveThemeHex("BgInput", _isDarkTheme ? "#323232" : "#F1F5F9");
            string bgBan = firstRunMandatory ? GetActiveThemeHex("BgKpiAmber", _isDarkTheme ? "#3B2608" : "#FEF3C7") : GetActiveThemeHex("BgKpiBlue", _isDarkTheme ? "#1C2E40" : "#EFF6FF");
            string bdBan = firstRunMandatory ? GetActiveThemeHex("BdKpiAmber", _isDarkTheme ? "#D97706" : "#F59E0B") : GetActiveThemeHex("BdKpiBlue", _isDarkTheme ? "#2B4C6F" : "#BFDBFE");
            string fgBan = firstRunMandatory ? GetActiveThemeHex("FgKpiAmber", _isDarkTheme ? "#FDE68A" : "#92400E") : GetActiveThemeHex("FgKpiBlue", _isDarkTheme ? "#60CDFF" : "#1E3A8A");
            string bgPopup = GetActiveThemeHex("BgPopup", _isDarkTheme ? "#2C2C2C" : "#FFFFFF");
            string bgSel = GetActiveThemeHex("BgSelected", _isDarkTheme ? "#1A3A52" : "#DBEAFE");
            string fgSel = GetActiveThemeHex("FgSelected", _isDarkTheme ? "#FFFFFF" : "#1E3A8A");

            string headerTitle = firstRunMandatory
                ? (isEn ? "👋 Welcome — Initial Setup" : "👋 Bienvenue — Configuration initiale")
                : (isEn ? "⚙ Global Settings" : "⚙ Réglages globaux");
            string headerSub = firstRunMandatory
                ? (isEn ? "Choose your default folder for exports and audit log (required)."
                        : "Définissez votre dossier par défaut pour les exports et le journal d'audit (obligatoire).")
                : (isEn ? "Default export folder, optional tools, theme and language."
                        : "Dossier d'export par défaut, outils complémentaires, thème et langue.");

            string xaml =
"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
"Title=\"" + XmlEsc(isEn ? (firstRunMandatory ? "TreeGauge — Initial Setup" : "TreeGauge — Global Settings") : (firstRunMandatory ? "TreeGauge — Configuration initiale" : "TreeGauge — Réglages globaux")) + "\" " +
"Width=\"680\" SizeToContent=\"Height\" MaxHeight=\"760\" MinWidth=\"580\" ResizeMode=\"NoResize\" WindowStartupLocation=\"CenterOwner\" ShowInTaskbar=\"False\" " +
"Background=\"" + bgApp + "\" Foreground=\"" + fgPri + "\" FontFamily=\"Segoe UI Variable, Segoe UI\" FontSize=\"12.5\">" +
"<Window.Resources><Style TargetType=\"ComboBoxItem\"><Setter Property=\"Background\" Value=\"" + bgPopup + "\"/><Setter Property=\"Foreground\" Value=\"" + fgPri + "\"/><Setter Property=\"Padding\" Value=\"7,4\"/>" +
"<Setter Property=\"Template\"><Setter.Value><ControlTemplate TargetType=\"ComboBoxItem\"><Border x:Name=\"CbBd\" Background=\"{TemplateBinding Background}\" Padding=\"{TemplateBinding Padding}\"><ContentPresenter/></Border>" +
"<ControlTemplate.Triggers><Trigger Property=\"IsHighlighted\" Value=\"True\"><Setter TargetName=\"CbBd\" Property=\"Background\" Value=\"" + bgSel + "\"/><Setter Property=\"Foreground\" Value=\"" + fgSel + "\"/></Trigger></ControlTemplate.Triggers>" +
"</ControlTemplate></Setter.Value></Setter></Style></Window.Resources>" +
"<ScrollViewer VerticalScrollBarVisibility=\"Auto\" HorizontalScrollBarVisibility=\"Disabled\"><StackPanel Margin=\"16\">" +
"<Border Background=\"" + bgBan + "\" BorderBrush=\"" + bdBan + "\" BorderThickness=\"1.2\" CornerRadius=\"8\" Padding=\"12,9\" Margin=\"0,0,0,10\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(headerTitle) + "\" FontSize=\"14.5\" FontWeight=\"Bold\" Foreground=\"" + fgBan + "\"/>" +
"<TextBlock Text=\"" + XmlEsc(headerSub) + "\" Foreground=\"" + fgBan + "\" TextWrapping=\"Wrap\" Margin=\"0,3,0,0\" FontSize=\"11.5\"/>" +
"</StackPanel></Border>" +

"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,10\" Margin=\"0,0,0,9\"><StackPanel>" +
"<StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\" Margin=\"0,0,0,6\"><Image Source=\"{StaticResource Win11ShellFolderImg}\" Width=\"15\" Height=\"15\" Margin=\"0,0,6,0\" RenderOptions.BitmapScalingMode=\"HighQuality\"/><TextBlock Text=\"" + XmlEsc(isEn ? "Default storage folder for all exports & audit log (REQUIRED *):" : "Dossier de stockage par défaut — Exports & Journal d'audit (OBLIGATOIRE *) :") + "\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" VerticalAlignment=\"Center\"/></StackPanel>" +
"<Grid><Grid.ColumnDefinitions><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"Auto\"/><ColumnDefinition Width=\"Auto\"/></Grid.ColumnDefinitions>" +
"<TextBox x:Name=\"TxtGlobalExportDir\" Grid.Column=\"0\" Height=\"28\" VerticalContentAlignment=\"Center\" Padding=\"8,2\" Margin=\"0,0,6,0\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\"/>" +
"<Button x:Name=\"BtnSetBrowse\" Grid.Column=\"1\" Content=\"" + XmlEsc(isEn ? "Browse..." : "Parcourir...") + "\" Height=\"28\" Padding=\"11,0\" Margin=\"0,0,5,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"/>" +
"<Button x:Name=\"BtnSetOpen\" Grid.Column=\"2\" Width=\"34\" Height=\"28\" Padding=\"0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" ToolTip=\"" + XmlEsc(isEn ? "Open folder in Explorer" : "Ouvrir ce dossier dans l'Explorateur") + "\"><Image Source=\"{StaticResource Win11ShellFolderImg}\" Width=\"16\" Height=\"16\" RenderOptions.BitmapScalingMode=\"HighQuality\"/></Button>" +
"</Grid>" +
"<CheckBox x:Name=\"ChkAutoSaveGlobalDir\" Content=\"" + XmlEsc(isEn ? "Save directly into this folder without prompting 'Save As' on each export" : "Enregistrer directement dans ce dossier sans ouvrir la fenêtre « Enregistrer sous »") + "\" Foreground=\"" + fgPri + "\" Margin=\"0,9,0,4\" FontWeight=\"SemiBold\"/>" +
"<CheckBox x:Name=\"ChkOpenHtmlAfterExport\" Content=\"" + XmlEsc(isEn ? "Automatically open generated Global HTML Report in browser" : "Ouvrir automatiquement le rapport HTML global dans le navigateur après génération") + "\" Foreground=\"" + fgPri + "\" Margin=\"0,2,0,0\"/>" +
"<TextBlock x:Name=\"LblSetAuditPreview\" Text=\"\" Foreground=\"" + fgMut + "\" FontSize=\"11\" TextWrapping=\"Wrap\" Margin=\"0,6,0,0\"/>" +
"</StackPanel></Border>" +

"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,10\" Margin=\"0,0,0,9\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "🔧 External Tools Paths (Optional)" : "🔧 Emplacements des outils complémentaires (Facultatifs)") + "\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,7\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Azure Storage Explorer (StorageExplorer.exe — leave empty for auto-detection):" : "Azure Storage Explorer (StorageExplorer.exe — laisser vide pour la détection automatique) :") + "\" FontSize=\"11.5\" Foreground=\"" + fgMut + "\" Margin=\"0,0,0,4\"/>" +
"<Grid Margin=\"0,0,0,8\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"Auto\"/><ColumnDefinition Width=\"Auto\"/></Grid.ColumnDefinitions>" +
"<TextBox x:Name=\"TxtSetStorageExplorer\" Grid.Column=\"0\" Height=\"27\" VerticalContentAlignment=\"Center\" Padding=\"8,2\" Margin=\"0,0,6,0\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\"/>" +
"<Button x:Name=\"BtnSetBrowseSe\" Grid.Column=\"1\" Content=\"" + XmlEsc(isEn ? "Browse..." : "Parcourir...") + "\" Height=\"27\" Padding=\"10,0\" Margin=\"0,0,4,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\"/>" +
"<Button x:Name=\"BtnSetClearSe\" Grid.Column=\"2\" Content=\"✕\" Width=\"30\" Height=\"27\" Padding=\"0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\"/>" +
"</Grid>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Local Microsoft Copilot Client (optional — leave empty for automatic detection on this PC):" : "Client Microsoft Copilot local (optionnel — laisser vide pour la détection automatique sur ce PC) :") + "\" FontSize=\"11.5\" Foreground=\"" + fgMut + "\" Margin=\"0,0,0,4\"/>" +
"<Grid><Grid.ColumnDefinitions><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"Auto\"/><ColumnDefinition Width=\"Auto\"/><ColumnDefinition Width=\"Auto\"/></Grid.ColumnDefinitions>" +
"<TextBox x:Name=\"TxtSetLocalAi\" Grid.Column=\"0\" Height=\"27\" VerticalContentAlignment=\"Center\" Padding=\"8,2\" Margin=\"0,0,6,0\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\"/>" +
"<Button x:Name=\"BtnSetDetectCopilot\" Grid.Column=\"1\" Content=\"" + XmlEsc(isEn ? "⚡ Detect" : "⚡ Détecter") + "\" Height=\"27\" Padding=\"9,0\" Margin=\"0,0,4,0\" Background=\"" + bgSec + "\" Foreground=\"#059669\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"/>" +
"<Button x:Name=\"BtnSetBrowseAi\" Grid.Column=\"2\" Content=\"" + XmlEsc(isEn ? "Browse..." : "Parcourir...") + "\" Height=\"27\" Padding=\"10,0\" Margin=\"0,0,4,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\"/>" +
"<Button x:Name=\"BtnSetClearAi\" Grid.Column=\"3\" Content=\"✕\" Width=\"30\" Height=\"27\" Padding=\"0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\"/>" +
"</Grid>" +
"<TextBlock x:Name=\"LblSetCopilotDetected\" Text=\"\" FontSize=\"11\" Foreground=\"#059669\" TextWrapping=\"Wrap\" Margin=\"0,5,0,0\"/></StackPanel></Border>" +

"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,9\" Margin=\"0,0,0,9\"><Grid>" +
"<Grid.ColumnDefinitions><ColumnDefinition Width=\"1.25*\"/><ColumnDefinition Width=\"10\"/><ColumnDefinition Width=\"0.9*\"/><ColumnDefinition Width=\"10\"/><ColumnDefinition Width=\"0.85*\"/></Grid.ColumnDefinitions>" +
"<StackPanel Grid.Column=\"0\"><TextBlock Text=\"" + XmlEsc(isEn ? "🎨 Interface Theme:" : "🎨 Thème de l'interface :") + "\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,5\"/>" +
"<Grid><Grid.ColumnDefinitions><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"Auto\"/></Grid.ColumnDefinitions>" +
"<ComboBox x:Name=\"CmbSetTheme\" Grid.Column=\"0\" Height=\"28\" VerticalContentAlignment=\"Center\" Margin=\"0,0,6,0\">" +
"<ComboBoxItem Content=\"" + XmlEsc(isEn ? "💻 System (Windows)" : "💻 Système (Windows)") + "\" Tag=\"System\"/>" +
"<ComboBoxItem Content=\"" + XmlEsc(isEn ? "☀️ Light" : "☀️ Clair") + "\" Tag=\"Light\"/>" +
"<ComboBoxItem Content=\"" + XmlEsc(isEn ? "🌙 Dark" : "🌙 Sombre") + "\" Tag=\"Dark\"/>" +
"<ComboBoxItem Content=\"" + XmlEsc(isEn ? "🎨 Custom Color" : "🎨 Personnalisé") + "\" Tag=\"Custom\"/>" +
"</ComboBox>" +
"<Button x:Name=\"BtnSetPickColor\" Grid.Column=\"1\" Content=\"" + XmlEsc(isEn ? "🎨 Color..." : "🎨 Couleur...") + "\" Height=\"28\" Padding=\"9,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"/>" +
"</Grid></StackPanel>" +
"<StackPanel Grid.Column=\"2\"><TextBlock Text=\"" + XmlEsc(isEn ? "Aa Font Size:" : "Aa Taille de police :") + "\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,5\"/>" +
"<ComboBox x:Name=\"CmbSetFontSize\" Height=\"28\" VerticalContentAlignment=\"Center\">" +
"<ComboBoxItem Content=\"" + XmlEsc(isEn ? "Small (90%)" : "Petite (90 %)") + "\" Tag=\"Small\"/>" +
"<ComboBoxItem Content=\"" + XmlEsc(isEn ? "Normal (100%)" : "Normale (100 %)") + "\" Tag=\"Normal\"/>" +
"<ComboBoxItem Content=\"" + XmlEsc(isEn ? "Large (112%)" : "Grande (112 %)") + "\" Tag=\"Large\"/>" +
"<ComboBoxItem Content=\"" + XmlEsc(isEn ? "Extra Large (124%)" : "Très grande (124 %)") + "\" Tag=\"XLarge\"/>" +
"</ComboBox></StackPanel>" +
"<StackPanel Grid.Column=\"4\"><TextBlock Text=\"" + XmlEsc(isEn ? "🌐 Language:" : "🌐 Langue :") + "\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,5\"/>" +
"<ComboBox x:Name=\"CmbSetLang\" Height=\"28\" VerticalContentAlignment=\"Center\">" +
"<ComboBoxItem Content=\"🇫🇷 Français\" Tag=\"fr\"/>" +
"<ComboBoxItem Content=\"🇬🇧 English\" Tag=\"en\"/>" +
"</ComboBox></StackPanel>" +
"</Grid></Border>" +

"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,9\" Margin=\"0,0,0,9\"><StackPanel>" +
"<DockPanel Margin=\"0,0,0,7\">" +
"<StackPanel DockPanel.Dock=\"Right\" Orientation=\"Horizontal\" VerticalAlignment=\"Center\">" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Auto-rotation:" : "Rotation auto :") + "\" FontWeight=\"SemiBold\" Foreground=\"" + fgMut + "\" VerticalAlignment=\"Center\" Margin=\"0,0,6,0\" FontSize=\"11.5\"/>" +
"<ComboBox x:Name=\"CmbSetAuditRotate\" Width=\"146\" Height=\"26\" VerticalContentAlignment=\"Center\">" +
"<ComboBoxItem Content=\"" + XmlEsc(isEn ? "2 MB (ZIP)" : "2 Mo (ZIP)") + "\" Tag=\"2\"/>" +
"<ComboBoxItem Content=\"" + XmlEsc(isEn ? "5 MB (Recommended)" : "5 Mo (Recommandé)") + "\" Tag=\"5\"/>" +
"<ComboBoxItem Content=\"" + XmlEsc(isEn ? "10 MB (ZIP)" : "10 Mo (ZIP)") + "\" Tag=\"10\"/>" +
"<ComboBoxItem Content=\"" + XmlEsc(isEn ? "20 MB (ZIP)" : "20 Mo (ZIP)") + "\" Tag=\"20\"/>" +
"<ComboBoxItem Content=\"" + XmlEsc(isEn ? "Disabled" : "Désactivée") + "\" Tag=\"0\"/>" +
"</ComboBox></StackPanel>" +
"<StackPanel VerticalAlignment=\"Center\">" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "📋 Audit Log (Summary Mode: 1 line / archiving batch)" : "📋 Journal d'audit (Mode synthèse : 1 ligne / lot d'archivage)") + "\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\"/>" +
"<TextBlock x:Name=\"LblSetAuditStatus\" Text=\"\" FontSize=\"11\" Foreground=\"" + fgMut + "\" Margin=\"0,2,0,0\"/>" +
"</StackPanel></DockPanel>" +
"<WrapPanel Orientation=\"Horizontal\">" +
"<Button x:Name=\"BtnSetOpenAudit\" Content=\"" + XmlEsc(isEn ? "📋 View Audit Report" : "📋 Consulter le rapport d'audit") + "\" Height=\"28\" Padding=\"11,0\" Margin=\"0,0,8,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"/>" +
"<Button x:Name=\"BtnSetPurgeAudit\" Content=\"" + XmlEsc(isEn ? "🧹 Purge Audit Log" : "🧹 Purger l'audit") + "\" Height=\"28\" Padding=\"11,0\" Margin=\"0,0,8,0\" Background=\"" + GetActiveThemeHex("BgBtnDangerSoft", _isDarkTheme ? "#421B1D" : "#FEF2F2") + "\" Foreground=\"" + GetActiveThemeHex("FgBtnDangerSoft", _isDarkTheme ? "#FCA5A5" : "#B91C1C") + "\" BorderBrush=\"" + GetActiveThemeHex("BdBtnDangerSoft", _isDarkTheme ? "#7F2326" : "#FCA5A5") + "\" FontWeight=\"SemiBold\"/>" +
"<Button x:Name=\"BtnSetOpenAppData\" Height=\"28\" Padding=\"11,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"><StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\"><Image Source=\"{StaticResource Win11ShellFolderImg}\" Width=\"14\" Height=\"14\" Margin=\"0,0,6,0\" RenderOptions.BitmapScalingMode=\"HighQuality\"/><TextBlock Text=\"Config (%APPDATA%\\TreeGauge)\" VerticalAlignment=\"Center\"/></StackPanel></Button>" +
"</WrapPanel></StackPanel></Border>" +

"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,9\" Margin=\"0,0,0,12\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? ("🔄 Application Updates (Installed: v" + UpdateCheckerEngine.CurrentVersion + ")") : ("🔄 Mises à jour de l'application (Installée : v" + UpdateCheckerEngine.CurrentVersion + ")")) + "\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\"/>" +
"<TextBlock x:Name=\"LblSetUpdateStatus\" Text=\"" + XmlEsc(TreeGaugePolicy.IsUpdateCheckDisabled ? (isEn ? "🔒 Disabled by corporate GPO (DisableUpdateCheck / OtHardenedMode)." : "🔒 Désactivé par stratégie d'entreprise GPO (DisableUpdateCheck / OtHardenedMode).") : (isEn ? "Source: official GitHub Releases (TLS 1.2/1.3, mandatory SHA-256 verification)." : "Source : GitHub Releases officiel (TLS 1.2/1.3, contrôle SHA-256 obligatoire).")) + "\" FontSize=\"11\" Foreground=\"" + fgMut + "\" TextWrapping=\"Wrap\" Margin=\"0,3,0,8\"/>" +
"<WrapPanel Orientation=\"Horizontal\" Margin=\"0,0,0,8\">" +
"<Button x:Name=\"BtnSetCheckUpdatesNow\" Content=\"" + XmlEsc(isEn ? "🔍 Check for updates" : "🔍 Rechercher une mise à jour") + "\" Height=\"28\" Padding=\"12,0\" Margin=\"0,0,8,0\" Background=\"#2563EB\" Foreground=\"#FFFFFF\" BorderBrush=\"#1D4ED8\" FontWeight=\"SemiBold\"/>" +
"<Button x:Name=\"BtnSetOpenReleases\" Content=\"" + XmlEsc(isEn ? "🌐 GitHub Releases" : "🌐 GitHub Releases") + "\" Height=\"28\" Padding=\"11,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" ToolTip=\"" + XmlEsc(UpdateCheckerEngine.ReleasesPageUrl) + "\"/>" +
"</WrapPanel>" +
"<CheckBox x:Name=\"ChkSetCheckUpdatesOnStartup\" Content=\"" + XmlEsc(isEn ? "Automatically check for updates at startup (GitHub Releases)" : "Vérifier automatiquement les mises à jour au lancement (GitHub Releases)") + "\" Foreground=\"" + fgPri + "\" FontWeight=\"SemiBold\"/>" +
"</StackPanel></Border>" +

"<DockPanel><StackPanel DockPanel.Dock=\"Right\" Orientation=\"Horizontal\">" +
"<Button x:Name=\"BtnSetCancel\" Content=\"" + XmlEsc(firstRunMandatory ? (isEn ? "Exit" : "Quitter") : (isEn ? "Cancel" : "Annuler")) + "\" IsCancel=\"True\" MinWidth=\"95\" Height=\"30\" Margin=\"0,0,8,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"/>" +
"<Button x:Name=\"BtnSetSave\" Content=\"" + XmlEsc(isEn ? "Save & Continue" : "Enregistrer") + "\" IsDefault=\"True\" MinWidth=\"120\" Height=\"30\" Background=\"#2563EB\" Foreground=\"#FFFFFF\" BorderBrush=\"#1D4ED8\" FontWeight=\"SemiBold\"/>" +
"</StackPanel><TextBlock x:Name=\"LblSetErr\" Text=\"\" Foreground=\"#EF4444\" FontWeight=\"SemiBold\" VerticalAlignment=\"Center\" TextWrapping=\"Wrap\" Margin=\"0,0,10,0\"/></DockPanel></StackPanel></ScrollViewer></Window>";

            var win = Program.LoadXamlWindow(xaml);
            ApplyUiFontScaleToWindow(win);
            if (MainWindow.IsVisible) win.Owner = MainWindow;
            win.SourceInitialized += delegate { try { IntPtr h = new WindowInteropHelper(win).Handle; if (h != IntPtr.Zero) ThemeHelper.SetTitleBarDarkMode(h, _isDarkTheme); } catch { } };

            var txtDir = win.FindName("TxtGlobalExportDir") as TextBox;
            var txtSe = win.FindName("TxtSetStorageExplorer") as TextBox;
            var txtAi = win.FindName("TxtSetLocalAi") as TextBox;
            var chkAuto = win.FindName("ChkAutoSaveGlobalDir") as CheckBox;
            var chkOpen = win.FindName("ChkOpenHtmlAfterExport") as CheckBox;
            var chkUpd = win.FindName("ChkSetCheckUpdatesOnStartup") as CheckBox;
            var btnUpdNow = win.FindName("BtnSetCheckUpdatesNow") as Button;
            var btnUpdRel = win.FindName("BtnSetOpenReleases") as Button;
            var lblUpdSt = win.FindName("LblSetUpdateStatus") as TextBlock;
            var lblAudit = win.FindName("LblSetAuditPreview") as TextBlock;
            var lblErr = win.FindName("LblSetErr") as TextBlock;
            var cmbTh = win.FindName("CmbSetTheme") as ComboBox;
            var cmbFs = win.FindName("CmbSetFontSize") as ComboBox;
            var cmbLn = win.FindName("CmbSetLang") as ComboBox;
            var cmbAudRot = win.FindName("CmbSetAuditRotate") as ComboBox;
            var lblAudSt = win.FindName("LblSetAuditStatus") as TextBlock;

            Action updateAuditPreview = delegate
            {
                string d = txtDir != null ? (txtDir.Text ?? "").Trim() : "";
                string ap = !string.IsNullOrWhiteSpace(d) ? Path.Combine(d, "TreeGauge_DeleteAudit.csv") : Path.Combine(GetAppDataDir(), "TreeGauge_DeleteAudit.csv");
                if (lblAudit != null) lblAudit.Text = (isEn ? "Audit log path: " : "Emplacement du journal d'audit : ") + ap;
                if (lblAudSt != null) lblAudSt.Text = GetAuditLogStatusSummary(ap);
            };

            if (txtDir != null)
            {
                string initExport = !string.IsNullOrWhiteSpace(_globalExportDir)
                    ? _globalExportDir
                    : (firstRunMandatory ? GetSafeDefaultExportDir() : "");
                string initErr;
                if (!string.IsNullOrWhiteSpace(initExport) && !MirrorSafetyEngine.ValidateEnterpriseStorageDestination(initExport, isEn, out initErr))
                    initExport = firstRunMandatory ? GetSafeDefaultExportDir() : "";
                txtDir.Text = initExport;
                txtDir.TextChanged += delegate { updateAuditPreview(); if (lblErr != null) lblErr.Text = ""; };
            }
            if (txtSe != null) txtSe.Text = _lastStorageExplorerExe ?? "";
            if (txtAi != null) txtAi.Text = _preferredAiLocalPath ?? "";
            if (chkAuto != null) chkAuto.IsChecked = _autoSaveToGlobalExportDir;
            if (chkOpen != null) chkOpen.IsChecked = _openHtmlAfterExport;
            if (chkUpd != null)
            {
                chkUpd.IsChecked = !TreeGaugePolicy.IsUpdateCheckDisabled && _checkUpdatesOnStartup;
                chkUpd.IsEnabled = !TreeGaugePolicy.IsUpdateCheckDisabled;
            }
            if (btnUpdNow != null) btnUpdNow.IsEnabled = !TreeGaugePolicy.IsUpdateCheckDisabled;
            if (btnUpdRel != null) btnUpdRel.IsEnabled = !TreeGaugePolicy.IsUpdateCheckDisabled;
            updateAuditPreview();

            if (cmbTh != null)
            {
                for (int i = 0; i < cmbTh.Items.Count; i++)
                {
                    var ci = cmbTh.Items[i] as ComboBoxItem;
                    if (ci != null && string.Equals(Convert.ToString(ci.Tag), _themeMode, StringComparison.OrdinalIgnoreCase)) { cmbTh.SelectedIndex = i; break; }
                }
            }
            if (cmbFs != null)
            {
                for (int i = 0; i < cmbFs.Items.Count; i++)
                {
                    var ci = cmbFs.Items[i] as ComboBoxItem;
                    if (ci != null && string.Equals(Convert.ToString(ci.Tag), _uiFontSizeMode, StringComparison.OrdinalIgnoreCase)) { cmbFs.SelectedIndex = i; break; }
                }
            }
            if (cmbLn != null) cmbLn.SelectedIndex = string.Equals(_uiLanguage, "en", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            if (cmbAudRot != null)
            {
                int matchedRot = 1;
                for (int i = 0; i < cmbAudRot.Items.Count; i++)
                {
                    var ci = cmbAudRot.Items[i] as ComboBoxItem;
                    int rv;
                    if (ci != null && ci.Tag != null && int.TryParse(Convert.ToString(ci.Tag), out rv) && rv == _auditAutoRotateMb) { matchedRot = i; break; }
                }
                cmbAudRot.SelectedIndex = matchedRot;
            }

            var bBrowse = win.FindName("BtnSetBrowse") as Button;
            if (bBrowse != null) bBrowse.Click += delegate
            {
                string picked = PickModernFolder(win,
                    isEn ? "Select default folder for all exports & audit log" : "Sélectionner le dossier par défaut pour les exports et le journal d'audit",
                    txtDir != null ? txtDir.Text : "");
                if (!string.IsNullOrWhiteSpace(picked) && txtDir != null) txtDir.Text = picked;
            };
            var bOpen = win.FindName("BtnSetOpen") as Button;
            if (bOpen != null) bOpen.Click += delegate
            {
                string d = txtDir != null ? (txtDir.Text ?? "").Trim() : "";
                if (!string.IsNullOrWhiteSpace(d)) { try { if (!Directory.Exists(d)) Directory.CreateDirectory(d); ShellHelper.OpenInExplorer(d, true); } catch { } }
            };

            var bBrSe = win.FindName("BtnSetBrowseSe") as Button;
            if (bBrSe != null) bBrSe.Click += delegate
            {
                var ofd = new OpenFileDialog { Title = "Azure Storage Explorer", Filter = "StorageExplorer.exe|StorageExplorer.exe|Exécutables (*.exe)|*.exe" };
                if (ofd.ShowDialog() == true && txtSe != null) txtSe.Text = ofd.FileName;
            };
            var bClrSe = win.FindName("BtnSetClearSe") as Button;
            if (bClrSe != null) bClrSe.Click += delegate { if (txtSe != null) txtSe.Text = ""; };

            var lblCopDet = win.FindName("LblSetCopilotDetected") as TextBlock;
            Action refreshCopilotDet = delegate
            {
                var det = DetectInstalledCopilotClient(true);
                if (lblCopDet != null)
                {
                    if (det != null)
                        lblCopDet.Text = (isEn ? "🟢 Auto-detected on this PC: " : "🟢 Détecté automatiquement sur ce PC : ") + det.DisplayName + " (" + det.LaunchTarget + ")";
                    else
                        lblCopDet.Text = isEn ? "⚪ No local Microsoft Copilot client detected automatically (Microsoft 365 Copilot Web remains available)." : "⚪ Aucun client Microsoft Copilot local détecté automatiquement (Microsoft 365 Copilot Web reste disponible).";
                }
            };
            refreshCopilotDet();

            var bDetCop = win.FindName("BtnSetDetectCopilot") as Button;
            if (bDetCop != null) bDetCop.Click += delegate
            {
                var det = DetectInstalledCopilotClient(true);
                if (det != null && txtAi != null) txtAi.Text = det.LaunchTarget;
                refreshCopilotDet();
            };

            var bBrAi = win.FindName("BtnSetBrowseAi") as Button;
            if (bBrAi != null) bBrAi.Click += delegate
            {
                var ofd = new OpenFileDialog { Title = isEn ? "Choose Local Microsoft Copilot Client" : "Sélectionner le client Microsoft Copilot local", Filter = "Applications (*.exe;*.lnk)|*.exe;*.lnk|Tous les fichiers (*.*)|*.*" };
                if (ofd.ShowDialog() == true && txtAi != null) txtAi.Text = ofd.FileName;
            };
            var bClrAi = win.FindName("BtnSetClearAi") as Button;
            if (bClrAi != null) bClrAi.Click += delegate { if (txtAi != null) txtAi.Text = ""; };

            var bOpenAudit = win.FindName("BtnSetOpenAudit") as Button;
            if (bOpenAudit != null) bOpenAudit.Click += delegate
            {
                var adlg = BuildAuditReportDialogWindow(win);
                adlg.ShowDialog();
                updateAuditPreview();
            };
            var bPurgeAudit = win.FindName("BtnSetPurgeAudit") as Button;
            if (bPurgeAudit != null) bPurgeAudit.Click += delegate
            {
                if (PurgeDeleteAuditLog(true, false, win)) updateAuditPreview();
            };
            var bPickColor = win.FindName("BtnSetPickColor") as Button;
            if (bPickColor != null) bPickColor.Click += delegate
            {
                Func<string> getHex;
                var cDlg = BuildCustomThemeColorDialogWindow(_customThemeColorHex, out getHex);
                cDlg.Owner = win;
                if (cDlg.ShowDialog() == true)
                {
                    string chosen = getHex();
                    if (!string.IsNullOrWhiteSpace(chosen))
                    {
                        _customThemeColorHex = chosen;
                        SetThemeMode("Custom", false);
                        if (cmbTh != null)
                        {
                            for (int i = 0; i < cmbTh.Items.Count; i++)
                            {
                                var ci = cmbTh.Items[i] as ComboBoxItem;
                                if (ci != null && string.Equals(Convert.ToString(ci.Tag), "Custom", StringComparison.OrdinalIgnoreCase)) { cmbTh.SelectedIndex = i; break; }
                            }
                        }
                    }
                }
            };
            var bOpenApp = win.FindName("BtnSetOpenAppData") as Button;
            if (bOpenApp != null) bOpenApp.Click += delegate
            {
                string dir = GetAppDataDir();
                ShellHelper.OpenInExplorer(dir, true);
                SetStatus("Dossier de configuration ouvert : " + dir);
            };
            if (btnUpdRel != null) btnUpdRel.Click += delegate
            {
                OpenVerifiedReleaseUrl(UpdateCheckerEngine.ReleasesPageUrl);
            };
            if (btnUpdNow != null) btnUpdNow.Click += delegate
            {
                CheckForUpdatesInteractive(false, win, delegate(string statusMsg)
                {
                    if (lblUpdSt != null) lblUpdSt.Text = statusMsg;
                }, btnUpdNow);
            };

            var bSave = win.FindName("BtnSetSave") as Button;
            if (bSave != null) bSave.Click += delegate
            {
                string newDir = txtDir != null ? (txtDir.Text ?? "").Trim() : "";
                if (string.IsNullOrWhiteSpace(newDir))
                {
                    if (lblErr != null) lblErr.Text = isEn ? "The default export folder is required." : "Le dossier par défaut des exports est obligatoire.";
                    return;
                }
                string dlpErr;
                if (!MirrorSafetyEngine.ValidateEnterpriseStorageDestination(newDir, isEn, out dlpErr))
                {
                    if (lblErr != null) lblErr.Text = dlpErr;
                    return;
                }
                try { if (!Directory.Exists(newDir)) Directory.CreateDirectory(newDir); }
                catch (Exception ex)
                {
                    if (lblErr != null) lblErr.Text = (isEn ? "Invalid folder: " : "Dossier inaccessible : ") + ex.Message;
                    return;
                }

                string newSe = txtSe != null ? (txtSe.Text ?? "").Trim() : "";
                if (!string.IsNullOrWhiteSpace(newSe) && !File.Exists(newSe))
                {
                    if (lblErr != null) lblErr.Text = isEn ? "Storage Explorer executable not found (optional: clear to auto-detect)." : "Exécutable Storage Explorer introuvable (optionnel : videz pour détection auto).";
                    return;
                }

                string newAi = txtAi != null ? (txtAi.Text ?? "").Trim() : "";
                if (!string.IsNullOrWhiteSpace(newAi) && !TestSafeAiLocalTarget(newAi))
                {
                    if (lblErr != null) lblErr.Text = isEn ? "Local Copilot client not found or outside allowed paths (optional: leave empty for auto-detect)." : "Client Microsoft Copilot local introuvable ou hors emplacements autorisés (optionnel : videz pour détection auto).";
                    return;
                }

                _globalExportDir = newDir;
                _autoSaveToGlobalExportDir = chkAuto != null && chkAuto.IsChecked == true;
                _openHtmlAfterExport = chkOpen != null && chkOpen.IsChecked == true;
                _checkUpdatesOnStartup = !TreeGaugePolicy.IsUpdateCheckDisabled && chkUpd != null && chkUpd.IsChecked == true;
                _lastStorageExplorerExe = newSe;
                _preferredAiLocalPath = newAi;
                _preferredAiLocalName = !string.IsNullOrWhiteSpace(newAi)
                    ? (newAi.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase) ? "Microsoft Copilot" : Path.GetFileNameWithoutExtension(newAi))
                    : "";

                var selTh = cmbTh != null ? cmbTh.SelectedItem as ComboBoxItem : null;
                if (selTh != null && selTh.Tag != null)
                {
                    string thTag = Convert.ToString(selTh.Tag);
                    if (!string.Equals(thTag, _themeMode, StringComparison.OrdinalIgnoreCase)) SetThemeMode(thTag, false);
                }
                var selFs = cmbFs != null ? cmbFs.SelectedItem as ComboBoxItem : null;
                if (selFs != null && selFs.Tag != null)
                {
                    string fsTag = Convert.ToString(selFs.Tag);
                    if (!string.Equals(fsTag, _uiFontSizeMode, StringComparison.OrdinalIgnoreCase)) SetUiFontSizeMode(fsTag, false);
                }
                var selLn = cmbLn != null ? cmbLn.SelectedItem as ComboBoxItem : null;
                if (selLn != null && selLn.Tag != null)
                {
                    string lnTag = Convert.ToString(selLn.Tag);
                    if (!string.Equals(lnTag, _uiLanguage, StringComparison.OrdinalIgnoreCase)) ApplyLanguage(lnTag, false);
                }
                var selRot = cmbAudRot != null ? cmbAudRot.SelectedItem as ComboBoxItem : null;
                int newRotMb;
                if (selRot != null && selRot.Tag != null && int.TryParse(Convert.ToString(selRot.Tag), out newRotMb))
                    _auditAutoRotateMb = Math.Max(0, newRotMb);

                SaveUserPreferences();
                RenderExportsAiHubTab(_activeNode);
                SetStatus((isEn ? "Settings saved — default folder: " : "Réglages enregistrés — dossier par défaut : ") + _globalExportDir);
                win.DialogResult = true;
                win.Close();
            };
            bool? res = win.ShowDialog();
            return (res == true);
        }

        internal void OpenVerifiedReleaseUrl(string url)
        {
            string target = UpdateCheckerEngine.IsAllowedReleaseUrl(url) ? url : UpdateCheckerEngine.ReleasesPageUrl;
            try { Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true }); }
            catch (Exception ex)
            {
                MessageBox.Show((_uiLanguage == "en" ? "Unable to open URL: " : "Impossible d'ouvrir le lien : ") + ex.Message, "TreeGauge", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        internal void CheckForUpdatesInteractive(bool silentIfUpToDateOrOffline, Window ownerWin, Action<string> onStatusLabel, Button triggerButton)
        {
            bool isEn = (_uiLanguage == "en");
            if (TreeGaugePolicy.IsUpdateCheckDisabled)
            {
                string blocked = isEn
                    ? "🔒 Update check is disabled by corporate GPO (DisableUpdateCheck / OtHardenedMode)."
                    : "🔒 Recherche de mise à jour désactivée par stratégie d'entreprise GPO (DisableUpdateCheck / OtHardenedMode).";
                if (onStatusLabel != null) onStatusLabel(blocked);
                if (!silentIfUpToDateOrOffline)
                    MessageBox.Show(blocked, "TreeGauge 1.0.0", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (_isCheckingUpdates) return;
            _isCheckingUpdates = true;
            if (triggerButton != null) triggerButton.IsEnabled = false;
            if (onStatusLabel != null) onStatusLabel(isEn ? "⏳ Checking GitHub Releases..." : "⏳ Recherche sur GitHub Releases...");

            UpdateCheckerEngine.CheckForUpdateAsync(UpdateCheckerEngine.CurrentVersion, CancellationToken.None).ContinueWith(delegate(Task<UpdateCheckResult> t)
            {
                UpdateCheckResult check = null;
                try { check = t.Result; } catch { }
                MainWindow.Dispatcher.BeginInvoke(new Action(delegate
                {
                    _isCheckingUpdates = false;
                    if (triggerButton != null) triggerButton.IsEnabled = !TreeGaugePolicy.IsUpdateCheckDisabled;

                    if (check == null || !check.Success)
                    {
                        string errDetail = (check != null && !string.IsNullOrWhiteSpace(check.ErrorMessage)) ? check.ErrorMessage : (isEn ? "Network unreachable." : "Réseau inaccessible.");
                        string errTxt = (isEn ? "⚠ Unable to check updates: " : "⚠ Impossible de vérifier les mises à jour : ") + errDetail;
                        if (onStatusLabel != null) onStatusLabel(errTxt);
                        if (!silentIfUpToDateOrOffline)
                            MessageBox.Show(errTxt + "\n\n" + UpdateCheckerEngine.ReleasesPageUrl, "TreeGauge 1.0.0", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }

                    if (check.UpdateAvailable)
                    {
                        string availTxt = isEn
                            ? ("🆕 New version available: v" + check.LatestVersion + " (installed: v" + check.CurrentVersion + ")")
                            : ("🆕 Nouvelle version disponible : v" + check.LatestVersion + " (installée : v" + check.CurrentVersion + ")");
                        if (onStatusLabel != null) onStatusLabel(availTxt);
                        SetStatus(availTxt);
                        ShowUpdateAvailableDialog(check, ownerWin ?? MainWindow);
                    }
                    else if (check.NoReleasePublished)
                    {
                        string noRel = isEn
                            ? ("ℹ No official release published yet on GitHub (installed: v" + check.CurrentVersion + ").")
                            : ("ℹ Aucune release officielle encore publiée sur GitHub (version installée : v" + check.CurrentVersion + ").");
                        if (onStatusLabel != null) onStatusLabel(noRel);
                        if (!silentIfUpToDateOrOffline)
                            MessageBox.Show(noRel + "\n\n" + UpdateCheckerEngine.ReleasesPageUrl, "TreeGauge 1.0.0", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    else
                    {
                        string upToDate = isEn
                            ? ("✅ TreeGauge v" + check.CurrentVersion + " is up to date (latest: v" + check.LatestVersion + ").")
                            : ("✅ TreeGauge v" + check.CurrentVersion + " est à jour (dernière release : v" + check.LatestVersion + ").");
                        if (onStatusLabel != null) onStatusLabel(upToDate);
                        if (!silentIfUpToDateOrOffline)
                            MessageBox.Show(upToDate, "TreeGauge 1.0.0", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }));
            });
        }

        internal void ShowUpdateAvailableDialog(UpdateCheckResult check, Window ownerWin)
        {
            if (check == null) return;
            bool isEn = (_uiLanguage == "en");
            string bgApp = GetActiveThemeHex("BgApp", _isDarkTheme ? "#202020" : "#F3F5F9");
            string bgCard = GetActiveThemeHex("BgSurface", _isDarkTheme ? "#2B2B2B" : "#FFFFFF");
            string bdCard = GetActiveThemeHex("BorderStrong", _isDarkTheme ? "#4A4A4A" : "#D6DCE6");
            string fgPri = GetActiveThemeHex("FgPrimary", _isDarkTheme ? "#FFFFFF" : "#0F172A");
            string fgMut = GetActiveThemeHex("FgMuted", _isDarkTheme ? "#BDBDBD" : "#475569");
            string bgSec = GetActiveThemeHex("BgInput", _isDarkTheme ? "#323232" : "#F1F5F9");
            string bgBan = GetActiveThemeHex("BgKpiBlue", _isDarkTheme ? "#1C2E40" : "#EFF6FF");
            string bdBan = GetActiveThemeHex("BdKpiBlue", _isDarkTheme ? "#2B4C6F" : "#BFDBFE");
            string fgBan = GetActiveThemeHex("FgKpiBlue", _isDarkTheme ? "#60CDFF" : "#1E3A8A");

            bool isNet8 = (Environment.Version != null && Environment.Version.Major >= 5);
            UpdateReleaseAsset shaAsset;
            UpdateReleaseAsset binAsset = UpdateCheckerEngine.FindMatchingBinaryAsset(check, isNet8, out shaAsset);
            bool canAutoDownload = (binAsset != null && shaAsset != null);

            string notes = string.IsNullOrWhiteSpace(check.ReleaseNotes)
                ? (isEn ? "See full release notes on GitHub Releases." : "Consultez le détail complet sur la page GitHub Releases.")
                : check.ReleaseNotes.Trim();
            if (notes.Length > 3000) notes = notes.Substring(0, 3000) + "...";

            string xaml =
"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
"Title=\"" + XmlEsc(isEn ? "TreeGauge — Update Available" : "TreeGauge — Mise à jour disponible") + "\" " +
"Width=\"560\" SizeToContent=\"Height\" MaxHeight=\"620\" ResizeMode=\"NoResize\" WindowStartupLocation=\"CenterOwner\" ShowInTaskbar=\"False\" " +
"Background=\"" + bgApp + "\" Foreground=\"" + fgPri + "\" FontFamily=\"Segoe UI Variable, Segoe UI\" FontSize=\"12.5\">" +
"<StackPanel Margin=\"16\">" +
"<Border Background=\"" + bgBan + "\" BorderBrush=\"" + bdBan + "\" BorderThickness=\"1.2\" CornerRadius=\"8\" Padding=\"12,10\" Margin=\"0,0,0,10\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? ("🆕 New version available: TreeGauge v" + check.LatestVersion) : ("🆕 Nouvelle version disponible : TreeGauge v" + check.LatestVersion)) + "\" FontSize=\"15\" FontWeight=\"Bold\" Foreground=\"" + fgBan + "\"/>" +
"<TextBlock Text=\"" + XmlEsc((isEn ? "Installed version: v" : "Version installée : v") + check.CurrentVersion + (string.IsNullOrWhiteSpace(check.ReleaseName) ? "" : ("  •  " + check.ReleaseName))) + "\" Foreground=\"" + fgBan + "\" FontSize=\"11.5\" Margin=\"0,3,0,0\"/>" +
"</StackPanel></Border>" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"11,9\" Margin=\"0,0,0,10\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Release Notes:" : "Notes de version :") + "\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,5\"/>" +
"<TextBox Text=\"" + XmlEsc(notes) + "\" IsReadOnly=\"True\" TextWrapping=\"Wrap\" VerticalScrollBarVisibility=\"Auto\" MaxHeight=\"210\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" Padding=\"8,6\" FontSize=\"12\"/>" +
"<StackPanel x:Name=\"PnlUpdDlProgress\" Visibility=\"Collapsed\" Margin=\"0,9,0,0\">" +
"<TextBlock x:Name=\"LblUpdDlStatus\" Text=\"\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgBan + "\" Margin=\"0,0,0,4\"/>" +
"<ProgressBar x:Name=\"PrgUpdDl\" Minimum=\"0\" Maximum=\"100\" Value=\"0\" Height=\"9\" Foreground=\"#2563EB\"/>" +
"</StackPanel>" +
"</StackPanel></Border>" +
"<DockPanel><StackPanel DockPanel.Dock=\"Right\" Orientation=\"Horizontal\">" +
"<Button x:Name=\"BtnUpdOpenPage\" Content=\"" + XmlEsc(isEn ? "🌐 Open GitHub Releases" : "🌐 Ouvrir GitHub Releases") + "\" Height=\"30\" Padding=\"12,0\" Margin=\"0,0,8,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"/>" +
(canAutoDownload ? ("<Button x:Name=\"BtnUpdDownload\" Content=\"" + XmlEsc(isEn ? "⬇ Download & Update Now" : "⬇ Télécharger et mettre à jour") + "\" Height=\"30\" Padding=\"12,0\" Margin=\"0,0,8,0\" Background=\"#2563EB\" Foreground=\"#FFFFFF\" BorderBrush=\"#1D4ED8\" FontWeight=\"SemiBold\"/>") : "") +
"<Button x:Name=\"BtnUpdClose\" Content=\"" + XmlEsc(isEn ? "Later" : "Plus tard") + "\" IsCancel=\"True\" Height=\"30\" MinWidth=\"86\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"/>" +
"</StackPanel></DockPanel></StackPanel></Window>";

            var dlg = Program.LoadXamlWindow(xaml);
            ApplyUiFontScaleToWindow(dlg);
            if (ownerWin != null && ownerWin.IsVisible) dlg.Owner = ownerWin;
            dlg.SourceInitialized += delegate { try { IntPtr h = new WindowInteropHelper(dlg).Handle; if (h != IntPtr.Zero) ThemeHelper.SetTitleBarDarkMode(h, _isDarkTheme); } catch { } };

            var bOpen = dlg.FindName("BtnUpdOpenPage") as Button;
            if (bOpen != null) bOpen.Click += delegate { OpenVerifiedReleaseUrl(check.ReleaseUrl); };

            var bDl = dlg.FindName("BtnUpdDownload") as Button;
            var pnlPrg = dlg.FindName("PnlUpdDlProgress") as UIElement;
            var lblDl = dlg.FindName("LblUpdDlStatus") as TextBlock;
            var prgDl = dlg.FindName("PrgUpdDl") as ProgressBar;
            if (bDl != null && canAutoDownload)
            {
                bDl.Click += delegate
                {
                    bDl.IsEnabled = false;
                    if (pnlPrg != null) pnlPrg.Visibility = Visibility.Visible;
                    if (lblDl != null) lblDl.Text = isEn ? ("Downloading " + binAsset.Name + "...") : ("Téléchargement de " + binAsset.Name + "...");
                    if (prgDl != null) prgDl.Value = 0;

                    string dlDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "TreeGauge", "Updates", "v" + check.LatestVersion);

                    UpdateCheckerEngine.DownloadAndVerifyUpdateAsync(binAsset, shaAsset, dlDir, delegate(int pct)
                    {
                        dlg.Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (prgDl != null) prgDl.Value = pct;
                            if (lblDl != null) lblDl.Text = (isEn ? "Downloading & verifying SHA-256: " : "Téléchargement & contrôle SHA-256 : ") + pct + " %";
                        }));
                    }, CancellationToken.None).ContinueWith(delegate(Task<UpdateDownloadResult> dt)
                    {
                        UpdateDownloadResult dRes = null;
                        try { dRes = dt.Result; } catch { }
                        dlg.Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (dRes == null || !dRes.Succeeded)
                            {
                                bDl.IsEnabled = true;
                                string eMsg = (dRes != null && !string.IsNullOrWhiteSpace(dRes.ErrorMessage)) ? dRes.ErrorMessage : "Erreur de téléchargement.";
                                if (lblDl != null) lblDl.Text = "❌ " + eMsg;
                                MessageBox.Show(eMsg, "TreeGauge — Mise à jour", MessageBoxButton.OK, MessageBoxImage.Warning);
                                return;
                            }
                            if (prgDl != null) prgDl.Value = 100;
                            if (lblDl != null) lblDl.Text = (isEn ? "✅ SHA-256 verified — applying update & restarting..." : "✅ SHA-256 vérifié — application de la mise à jour et redémarrage...");
                            string curExe = "";
                            try { curExe = Process.GetCurrentProcess().MainModule.FileName; } catch { }
                            string applyErr;
                            if (UpdateCheckerEngine.ApplyUpdateAndRestart(dRes.DownloadedFilePath, dRes.Sha256FilePath, dRes.VerifiedSha256, curExe, out applyErr))
                            {
                                dlg.Close();
                                try { Application.Current.Shutdown(0); } catch { Environment.Exit(0); }
                            }
                            else
                            {
                                var ans = MessageBox.Show(
                                    (isEn
                                        ? ("Download complete and SHA-256 verified, but automatic restart failed (" + applyErr + ").\n\nOpen the downloaded folder now?")
                                        : ("Téléchargement terminé et SHA-256 vérifié, mais le remplacement automatique a échoué (" + applyErr + ").\n\nOuvrir le dossier téléchargé maintenant ?")),
                                    "TreeGauge", MessageBoxButton.YesNo, MessageBoxImage.Information);
                                if (ans == MessageBoxResult.Yes)
                                    ShellHelper.OpenInExplorer(dRes.DownloadedFilePath, false);
                                dlg.Close();
                            }
                        }));
                    });
                };
            }

            dlg.ShowDialog();
        }

        internal void SetStatus(string text)
        {
            var lbl = Ctrl<TextBlock>("LblStatus");
            if (lbl != null) lbl.Text = text ?? "";
        }

        internal void SetPathBoxText(string text)
        {
            var cb = Ctrl<ComboBox>("TxtPath");
            if (cb == null) return;
            _isUpdatingPathBox = true;
            try
            {
                if (string.IsNullOrEmpty(text))
                {
                    cb.SelectedIndex = -1;
                    cb.Text = "";
                }
                else cb.Text = text;
            }
            finally { _isUpdatingPathBox = false; }
        }

        internal static string GetAppDataDir()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TreeGauge");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            SafeFileSecurity.HardenAppDataDirectoryAcl(dir);
            return dir;
        }

        internal bool SafeDeleteToRecycleBin(string rawPath, bool isDir, out string error)
        {
            string canonical;
            if (!SafeFileSecurity.ValidatePathForDelete(rawPath, isDir, out canonical, out error))
            {
                return false;
            }
            try
            {
                string rbErr;
                if (!NativeWindowsSecurity.SendToRecycleBin(canonical, out rbErr))
                {
                    error = string.IsNullOrWhiteSpace(rbErr) ? "Échec d'envoi vers la Corbeille." : rbErr;
                    return false;
                }
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        internal string ReadProtectedJsonRaw(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return null;
            try
            {
                bool tampered;
                string payload = JsonIntegrityHelper.ReadProtectedJson(filePath, out tampered);
                if (tampered)
                {
                    _integrityWarnings.Add(Path.GetFileName(filePath));
                    return null;
                }
                return string.IsNullOrWhiteSpace(payload) ? null : payload;
            }
            catch { return null; }
        }

        internal void WriteProtectedJsonRaw(string filePath, string rawJson)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return;
            try { JsonIntegrityHelper.WriteProtectedJson(filePath, rawJson); } catch { }
        }

        internal bool InvokeOpenFileSafe(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return false;
            string trimmed = fullPath.Trim();
            if (trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                Uri webUri;
                if (Uri.TryCreate(trimmed, UriKind.Absolute, out webUri) &&
                    string.Equals(webUri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo { FileName = webUri.AbsoluteUri, UseShellExecute = true });
                        SetStatus(GetT("StatusOpened", webUri.AbsoluteUri));
                        return true;
                    }
                    catch { }
                }
                SetStatus(GetT("StatusOpenErr", trimmed));
                return false;
            }
            string canonical;
            try
            {
                canonical = Path.GetFullPath(trimmed);
            }
            catch
            {
                SetStatus(GetT("StatusOpenErr", fullPath));
                return false;
            }
            if (SafeFileSecurity.HasReparsePointInPath(canonical))
            {
                bool en = (_uiLanguage == "en");
                MessageBox.Show(
                    en
                        ? ("Opening blocked for security reasons: the target path contains a symbolic link or junction (ReparsePoint).\n\nPath: " + canonical)
                        : ("Ouverture bloquée par sécurité : le chemin cible contient un lien symbolique ou une jonction (ReparsePoint).\n\nChemin : " + canonical),
                    en ? "Security protection" : "Protection sécurité",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                SetStatus(GetT("StatusExecBlocked", canonical));
                return false;
            }
            bool ok;
            if (ShellHelper.IsDangerousExecutableExtension(canonical))
            {
                string ext = Path.GetExtension(canonical.Trim().TrimEnd('.', ' '));
                string netNote = ShellHelper.IsNetworkPath(canonical) ? GetT("DangerExecNet") : "";
                var ans = MessageBox.Show(
                    GetT("DangerExecBody", ext, netNote, canonical),
                    GetT("DangerExecTitle"),
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (ans != MessageBoxResult.Yes)
                {
                    SetStatus(GetT("StatusExecBlocked", canonical));
                    return false;
                }
                ok = ShellHelper.OpenFileWithDefaultApp(canonical, true);
            }
            else
            {
                ok = ShellHelper.OpenFileWithDefaultApp(canonical, false);
            }
            SetStatus(ok ? GetT("StatusOpened", canonical) : GetT("StatusOpenErr", canonical));
            return ok;
        }

        internal DeletionConfirmResult ConfirmTreeGaugeDeletion(string[] paths, string itemSummary, string contextTitle)
        {
            int netCount = 0;
            if (paths != null)
            {
                for (int i = 0; i < paths.Length; i++)
                    if (!string.IsNullOrWhiteSpace(paths[i]) && ShellHelper.IsNetworkPath(paths[i])) netCount++;
            }
            bool hasNet = netCount > 0;
            string title = hasNet ? GetT("DelNetTitle", contextTitle) : GetT("DelLocalTitle", contextTitle);
            string msg = hasNet ? GetT("DelNetBody", netCount, itemSummary) : GetT("DelLocalBody", itemSummary);
            var res = MessageBox.Show(msg, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            return new DeletionConfirmResult { Confirmed = (res == MessageBoxResult.Yes), HasNetwork = hasNet };
        }

        internal string GetDeleteAuditLogPath()
        {
            string gDir = (_globalExportDir ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(gDir))
            {
                try
                {
                    if (!Directory.Exists(gDir)) Directory.CreateDirectory(gDir);
                    return Path.Combine(gDir, "TreeGauge_DeleteAudit.csv");
                }
                catch { }
            }
            return Path.Combine(GetAppDataDir(), "TreeGauge_DeleteAudit.csv");
        }

        internal void WriteDeleteAuditEntry(string targetPath, long sizeBytes, bool isDir, string actionKind, string sourceTab, string statusText)
        {
            try
            {
                string f = GetDeleteAuditLogPath();
                RotateAuditLogIfNeeded(f);
                bool needHeader = !File.Exists(f);
                var enc = new UTF8Encoding(true);
                if (needHeader) File.WriteAllText(f, "DateHeure;Utilisateur;Machine;Source;Action;Type;TailleOctets;Taille;Statut;Chemin\r\n", enc);
                string safeStatus = HtmlJsSecurity.SanitizeCookieLeak(statusText ?? "");
                string safeTarget = HtmlJsSecurity.SanitizeCookieLeak(targetPath ?? "");
                string line = string.Join(";", new string[]
                {
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    EscapeCsvField(Environment.UserDomainName + "\\" + Environment.UserName),
                    EscapeCsvField(Environment.MachineName),
                    EscapeCsvField(sourceTab),
                    EscapeCsvField(actionKind),
                    isDir ? "Dossier" : "Fichier",
                    sizeBytes.ToString(),
                    EscapeCsvField(FormatSize(sizeBytes)),
                    EscapeCsvField(safeStatus),
                    EscapeCsvField(safeTarget)
                });
                File.AppendAllText(f, line + "\r\n", enc);

                // Journal d'événements Windows (SIEM / audit non modifiable par l'utilisateur standard)
                bool isErr = !string.IsNullOrWhiteSpace(safeStatus) && safeStatus.IndexOf("ERREUR", StringComparison.OrdinalIgnoreCase) >= 0;
                SafeFileSecurity.WriteWindowsEventLogAudit(
                    string.Format("TreeGauge Audit [{0}] Action={1} Type={2} User={3}\\{4} Size={5} Status={6} Target={7}",
                        sourceTab, actionKind, isDir ? "Dossier" : "Fichier",
                        Environment.UserDomainName, Environment.UserName,
                        FormatSize(sizeBytes), safeStatus, safeTarget),
                    isErr);
            }
            catch { }
        }

        internal void WriteDeleteAuditBatch(List<ArchiveActionItem> items, string actionKind, string sourceTab)
        {
            if (items == null || items.Count == 0) return;
            try
            {
                string f = GetDeleteAuditLogPath();
                RotateAuditLogIfNeeded(f);
                bool needHeader = !File.Exists(f);
                var enc = new UTF8Encoding(true);
                string userStr = EscapeCsvField(Environment.UserDomainName + "\\" + Environment.UserName);
                string machStr = EscapeCsvField(Environment.MachineName);
                string srcStr = EscapeCsvField(sourceTab);
                string actStr = EscapeCsvField(actionKind);
                string nowStr = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

                int okCnt = 0;
                int errCnt = 0;
                long totalOkBytes = 0;
                var srcPaths = new List<string>(Math.Min(items.Count, 200));
                var dstPaths = new List<string>(Math.Min(items.Count, 200));
                for (int i = 0; i < items.Count; i++)
                {
                    var mi = items[i];
                    if (mi.Succeeded) { okCnt++; totalOkBytes += mi.SizeBytes; } else { errCnt++; }
                    if (srcPaths.Count < 200 && !string.IsNullOrWhiteSpace(mi.SourcePath)) srcPaths.Add(mi.SourcePath);
                    if (dstPaths.Count < 200 && !string.IsNullOrWhiteSpace(mi.DestPath)) dstPaths.Add(mi.DestPath);
                }

                // Mode synthèse : 1 seule ligne claire par lot d'archivage (le détail fichier par fichier est dans l'index HTML/CSV de l'archive)
                string srcRoot = InferCommonFolderPrefix(srcPaths);
                if (string.IsNullOrWhiteSpace(srcRoot) && srcPaths.Count > 0) srcRoot = srcPaths[0];
                string dstRoot = InferCommonFolderPrefix(dstPaths);
                if (string.IsNullOrWhiteSpace(dstRoot) && dstPaths.Count > 0) dstRoot = dstPaths[0];
                string summaryPath = string.IsNullOrWhiteSpace(dstRoot)
                    ? (srcRoot + " (détail complet dans l'index d'archivage)")
                    : (srcRoot + " -> " + dstRoot + " (détail complet dans l'index HTML/CSV d'archivage)");
                string typeLabel = "Lot (" + items.Count.ToString("N0") + " fich.)";
                string statusLabel = errCnt == 0
                    ? ("OK (" + okCnt.ToString("N0") + "/" + items.Count.ToString("N0") + ")")
                    : ("PARTIEL (" + okCnt.ToString("N0") + " OK, " + errCnt.ToString("N0") + " ERR)");

                var sb = new StringBuilder(280);
                if (needHeader) sb.AppendLine("DateHeure;Utilisateur;Machine;Source;Action;Type;TailleOctets;Taille;Statut;Chemin");
                sb.Append(nowStr).Append(';').Append(userStr).Append(';').Append(machStr).Append(';').Append(srcStr).Append(';').Append(actStr)
                  .Append(';').Append(EscapeCsvField(typeLabel)).Append(';').Append(totalOkBytes).Append(';').Append(EscapeCsvField(FormatSize(totalOkBytes)))
                  .Append(';').Append(EscapeCsvField(statusLabel)).Append(';').AppendLine(EscapeCsvField(summaryPath));
                File.AppendAllText(f, sb.ToString(), enc);

                SafeFileSecurity.WriteWindowsEventLogAudit(
                    string.Format("TreeGauge Batch Audit [{0}] Action={1} User={2}\\{3} Total={4} OK={5} Errors={6} Volume={7} Target={8}",
                        sourceTab, actionKind, Environment.UserDomainName, Environment.UserName,
                        items.Count, okCnt, errCnt, FormatSize(totalOkBytes), summaryPath),
                    errCnt > 0);
            }
            catch { }
        }

        internal string PickModernFolder(Window owner, string title, string initialPath)
        {
            string defaultTitle = _uiLanguage == "en" ? "Select a folder" : "Sélectionner un dossier";
            return ModernFolderPicker.ShowDialog(owner ?? MainWindow, string.IsNullOrWhiteSpace(title) ? defaultTitle : title, initialPath);
        }

        internal List<PathDropdownItem> BuildPcPathDropdownItems()
        {
            var items = new List<PathDropdownItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool isEn = (_uiLanguage == "en");

            // 1. Lecteurs du PC (avec nom de volume et icône Shell Windows réelle : C:, D:, Google Drive, pCloud, réseau...)
            try
            {
                var drives = DriveInfo.GetDrives();
                for (int i = 0; i < drives.Length; i++)
                {
                    var d = drives[i];
                    try
                    {
                        string root = d.Name;
                        if (string.IsNullOrWhiteSpace(root)) continue;
                        string letter = root.TrimEnd('\\');
                        string vol = "";
                        if (d.DriveType != DriveType.Network)
                        {
                            try { if (d.IsReady) vol = (d.VolumeLabel ?? "").Trim(); } catch { }
                        }
                        if (string.IsNullOrEmpty(vol))
                        {
                            if (d.DriveType == DriveType.CDRom) vol = isEn ? "Optical Drive" : "Lecteur CD/BD";
                            else if (d.DriveType == DriveType.Network) vol = isEn ? "Network Drive" : "Lecteur réseau";
                            else if (d.DriveType == DriveType.Removable) vol = isEn ? "Removable Disk" : "Disque amovible";
                            else vol = isEn ? "Local Disk" : "Disque local";
                        }
                        string label = vol + " (" + letter + ")";
                        if (seen.Add(root))
                        {
                            items.Add(new PathDropdownItem
                            {
                                DisplayLabel = label,
                                Path = root,
                                Icon = WindowsShellIconProvider.GetDriveIcon(root)
                            });
                        }
                    }
                    catch { }
                }
            }
            catch { }

            // 2. Dossiers utilisateur du PC (Bureau, Documents, Téléchargements, Images, Vidéos, OneDrive) avec leurs icônes Windows réelles
            var specialCandidates = new List<string>();
            try
            {
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                specialCandidates.Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
                specialCandidates.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
                if (!string.IsNullOrWhiteSpace(userProfile))
                    specialCandidates.Add(Path.Combine(userProfile, "Downloads"));
                specialCandidates.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
                specialCandidates.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
                string od = Environment.GetEnvironmentVariable("OneDriveCommercial");
                if (!string.IsNullOrWhiteSpace(od)) specialCandidates.Add(od);
                string od2 = Environment.GetEnvironmentVariable("OneDrive");
                if (!string.IsNullOrWhiteSpace(od2)) specialCandidates.Add(od2);
            }
            catch { }

            for (int i = 0; i < specialCandidates.Count; i++)
            {
                string sp = specialCandidates[i];
                if (string.IsNullOrWhiteSpace(sp)) continue;
                string norm = sp.Length > 3 ? sp.TrimEnd('\\') : sp;
                try
                {
                    if (Directory.Exists(norm) && seen.Add(norm))
                    {
                        items.Add(new PathDropdownItem
                        {
                            DisplayLabel = norm,
                            Path = norm,
                            Icon = WindowsShellIconProvider.GetSpecialFolderIcon(norm)
                        });
                    }
                }
                catch { }
            }

            // 3. Dossiers récents analysés (dédupliqués)
            for (int i = 0; i < _recentPaths.Count; i++)
            {
                string rp = (_recentPaths[i] ?? "").Trim();
                if (string.IsNullOrWhiteSpace(rp)) continue;
                string norm = rp.Length > 3 ? rp.TrimEnd('\\') : rp;
                if (seen.Add(norm))
                {
                    items.Add(new PathDropdownItem
                    {
                        DisplayLabel = norm,
                        Path = norm,
                        Icon = WindowsShellIconProvider.GetFolderIcon()
                    });
                }
            }

            return items;
        }

        internal void RefreshPathDropdownItems(string preserveText)
        {
            var cb = Ctrl<ComboBox>("TxtPath");
            if (cb == null) return;
            string keepText = preserveText != null ? preserveText : (cb.Text ?? "");
            var items = BuildPcPathDropdownItems();
            _isUpdatingPathBox = true;
            try
            {
                cb.ItemsSource = items;
                cb.SelectedIndex = -1;
                cb.Text = keepText;
            }
            finally { _isUpdatingPathBox = false; }
        }

        internal void LoadRecentPaths()
        {
            string file = Path.Combine(GetAppDataDir(), "TreeGauge_RecentPaths.json");
            var paths = new List<string>();
            string raw = ReadProtectedJsonRaw(file);
            if (!string.IsNullOrWhiteSpace(raw))
            {
                try
                {
                    var arr = _jsonSer.Deserialize<List<string>>(raw);
                    if (arr != null)
                        foreach (var s in arr)
                            if (!string.IsNullOrWhiteSpace(s) && s.Length <= 1024 && paths.Count < 10) paths.Add(s);
                }
                catch { }
            }
            _recentPaths = paths;
            RefreshPathDropdownItems(null);
        }

        internal void AddRecentPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            var updated = new List<string> { path };
            for (int i = 0; i < _recentPaths.Count && updated.Count < 10; i++)
            {
                if (!string.Equals(_recentPaths[i], path, StringComparison.OrdinalIgnoreCase))
                    updated.Add(_recentPaths[i]);
            }
            _recentPaths = updated;
            WriteProtectedJsonRaw(Path.Combine(GetAppDataDir(), "TreeGauge_RecentPaths.json"), _jsonSer.Serialize(_recentPaths));
            RefreshPathDropdownItems(path);
        }

        internal string[] GetExcludedRulesList()
        {
            var tb = Ctrl<TextBox>("TxtExcludeFolders");
            string raw = tb != null ? (tb.Text ?? "") : "";
            if (string.IsNullOrWhiteSpace(raw)) return new string[0];
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<string>();
            string[] parts = raw.Split(new char[] { ';', ',', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Trim();
                if (!string.IsNullOrEmpty(t) && set.Add(t)) list.Add(t);
            }
            return list.ToArray();
        }

        internal void LoadExcludedFoldersConfig()
        {
            var tb = Ctrl<TextBox>("TxtExcludeFolders");
            if (tb == null) return;
            string raw = ReadProtectedJsonRaw(Path.Combine(GetAppDataDir(), "TreeGauge_Exclusions.json"));
            if (!string.IsNullOrWhiteSpace(raw))
            {
                try
                {
                    var arr = _jsonSer.Deserialize<List<string>>(raw);
                    if (arr != null)
                    {
                        tb.Text = string.Join("; ", arr.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray());
                        return;
                    }
                }
                catch { }
            }
            tb.Text = "$RECYCLE.BIN; System Volume Information";
        }

        internal void SaveExcludedFoldersConfig()
        {
            WriteProtectedJsonRaw(Path.Combine(GetAppDataDir(), "TreeGauge_Exclusions.json"), _jsonSer.Serialize(GetExcludedRulesList()));
        }

        internal void AddExclusionTokens(string[] tokens)
        {
            var set = new HashSet<string>(GetExcludedRulesList(), StringComparer.OrdinalIgnoreCase);
            if (tokens != null) foreach (var t in tokens) if (!string.IsNullOrWhiteSpace(t)) set.Add(t.Trim());
            var tb = Ctrl<TextBox>("TxtExcludeFolders");
            if (tb != null) tb.Text = string.Join("; ", set.ToArray());
            SaveExcludedFoldersConfig();
        }

        internal static string GetExtFamily(string ext)
        {
            string e = (ext ?? "").ToLowerInvariant();
            if (Regex.IsMatch(e, @"^\.(jpg|jpeg|png|gif|bmp|raw|dng|nef|tiff|webp)$")) return "Images";
            if (Regex.IsMatch(e, @"^\.(mp4|mkv|avi|mov|wmv|flv)$")) return "Vidéos";
            if (Regex.IsMatch(e, @"^\.(mp3|wav|flac|aac|ogg)$")) return "Audio";
            if (Regex.IsMatch(e, @"^\.(pdf|doc|docx|xls|xlsx|ppt|pptx|txt|csv|pub)$")) return "Documents";
            if (Regex.IsMatch(e, @"^\.(zip|rar|7z|tar|gz|iso)$")) return "Archives";
            if (Regex.IsMatch(e, @"^\.(ps1|cs|js|ts|py|html|css|json|xml|sql)$")) return "Code / Config";
            if (Regex.IsMatch(e, @"^\.(exe|dll|msi|sys)$")) return "Exécutables";
            return "Autres";
        }

        internal static List<FileItem> GetNodeAllFiles(FolderNode node)
        {
            var acc = new List<FileItem>();
            if (node == null) return acc;
            var stack = new Stack<FolderNode>();
            stack.Push(node);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                if (n.DirectFiles != null) acc.AddRange(n.DirectFiles);
                if (!n.IsVirtualFilesNode && n.SubFolders != null)
                    for (int i = 0; i < n.SubFolders.Count; i++) stack.Push(n.SubFolders[i]);
            }
            return acc;
        }

        internal void HighlightTreeFolder(FolderNode folderNode)
        {
            if (_highlightedTreeNode != null && _highlightedTreeNode != folderNode)
                _highlightedTreeNode.IsHighlighted = false;
            _highlightedTreeNode = folderNode;
            if (folderNode != null)
            {
                folderNode.ExpandAncestors();
                folderNode.IsHighlighted = true;
            }
        }

        internal List<HistoryEntryDto> SaveAndLoadHistory(string path, long rawSize, long allocSize, bool allowSave)
        {
            string file = Path.Combine(GetAppDataDir(), "TreeGauge_HistoryLog.json");
            var entries = new List<HistoryEntryDto>();
            string rawJson = ReadProtectedJsonRaw(file);
            if (!string.IsNullOrWhiteSpace(rawJson))
            {
                try
                {
                    var rawList = _jsonSer.Deserialize<List<Dictionary<string, object>>>(rawJson);
                    if (rawList != null)
                    {
                        foreach (var e in rawList)
                        {
                            if (e == null) continue;
                            entries.Add(new HistoryEntryDto
                            {
                                Date = GetDictStr(e, "Date", GetDictStr(e, "Timestamp", DateTime.Now.ToString("yyyy-MM-dd HH:mm"))),
                                Path = GetDictStr(e, "Path", ""),
                                RawSize = GetDictLong(e, "RawSize", GetDictLong(e, "Size", 0)),
                                AllocSize = GetDictLong(e, "AllocSize", GetDictLong(e, "Allocated", 0))
                            });
                        }
                    }
                }
                catch { }
            }

            bool scanFinished = (_scanTask == null || _scanTask.IsCompleted);
            bool notCancelled = (_currentScan == null || !_currentScan.WasCancelled);
            if (allowSave && scanFinished && notCancelled && _savedHistoryPaths.Add(path))
            {
                entries.Add(new HistoryEntryDto
                {
                    Date = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                    Path = path,
                    RawSize = rawSize,
                    AllocSize = allocSize
                });
                WriteProtectedJsonRaw(file, _jsonSer.Serialize(entries));
            }
            return entries.Where(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        internal static string GetDictStr(Dictionary<string, object> d, string key, string defVal)
        {
            object v;
            return (d != null && d.TryGetValue(key, out v) && v != null) ? Convert.ToString(v) : defVal;
        }

        internal static long GetDictLong(Dictionary<string, object> d, string key, long defVal)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                try { return Convert.ToInt64(v); } catch { }
            }
            return defVal;
        }

        internal static string GetVolumeDisplayName(string path)
        {
            try
            {
                string root = Path.GetPathRoot(path);
                if (!string.IsNullOrEmpty(root) && Regex.IsMatch(root, @"^[A-Za-z]:\\"))
                {
                    var di = new DriveInfo(root);
                    if (di.IsReady && !string.IsNullOrWhiteSpace(di.VolumeLabel)) return di.VolumeLabel;
                    return root.TrimEnd('\\');
                }
            }
            catch { }
            return "Réseau";
        }

        internal static string FormatHistoryDate(string rawDate, bool includeTime)
        {
            DateTime dt;
            if (DateTime.TryParse(rawDate, out dt))
                return includeTime ? dt.ToString("dd/MM/yyyy\nHH:mm") : dt.ToString("dd/MM/yyyy");
            return rawDate ?? "";
        }

        internal void LoadDrives()
        {
            if (_drivesLoadTimer != null) { try { _drivesLoadTimer.Stop(); } catch { } }
            _drivesLoadTask = ShellHelper.LoadDrivesAsync();
            _drivesLoadTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            _drivesLoadTimer.Tick += delegate
            {
                if (_drivesLoadTask != null && _drivesLoadTask.IsCompleted)
                {
                    _drivesLoadTimer.Stop();
                    if (!_drivesLoadTask.IsFaulted && _drivesLoadTask.Result != null)
                    {
                        var dg = Ctrl<DataGrid>("DrivesGrid");
                        if (dg != null) dg.ItemsSource = _drivesLoadTask.Result;
                    }
                }
            };
            _drivesLoadTimer.Start();
        }

        internal void UpdateSummaryBar(FolderNode node)
        {
            if (node == null) return;
            SetText("LblSumSize", GetT("KpiSize", FormatSize(node.RawSize)));
            SetText("LblSumFiles", GetT("KpiFiles", node.TotalFilesCount));
            SetText("LblSumFolders", GetT("KpiFolders", node.TotalFoldersCount));
            SetText("LblSumModif", GetT("KpiModif", node.LastWriteTime.ToString("yyyy-MM-dd HH:mm")));
            SetText("LblSumAccess", GetT("KpiAccess", node.LastAccessTime.ToString("yyyy-MM-dd HH:mm")));
            SetText("LblSumOwner", GetT("KpiOwner", node.Owner));
        }

        internal void SetText(string ctrlName, string text)
        {
            var tb = Ctrl<TextBlock>(ctrlName);
            if (tb != null) tb.Text = text ?? "";
        }

        internal static FolderNode GetRootOfNode(FolderNode node)
        {
            if (node == null) return null;
            var curr = node;
            while (curr.Parent != null) curr = curr.Parent;
            return curr;
        }

        internal void BuildBreadcrumbIntoPanel(Panel panel, FolderNode node)
        {
            if (panel == null) return;
            panel.Children.Clear();
            if (node == null) return;

            var chain = new List<FolderNode>();
            var curr = node;
            while (curr != null) { chain.Insert(0, curr); curr = curr.Parent; }

            string bcActiveBg = _isDarkTheme ? "#1E3A5F" : "#DBEAFE";
            string bcActiveFg = _isDarkTheme ? "#DBEAFE" : "#1E3A8A";
            string bcLinkFg = _isDarkTheme ? "#60A5FA" : "#2563EB";

            for (int i = 0; i < chain.Count; i++)
            {
                var segNode = chain[i];
                bool isLast = (i == chain.Count - 1);
                var btn = new Button
                {
                    Content = (i == 0 && !string.IsNullOrWhiteSpace(segNode.FullPath)) ? segNode.FullPath.TrimEnd('\\') : segNode.DisplayLabel,
                    Tag = segNode,
                    Padding = new Thickness(6, 2, 6, 2),
                    Margin = new Thickness(0),
                    BorderThickness = new Thickness(0),
                    Cursor = isLast ? Cursors.Arrow : Cursors.Hand,
                    Background = isLast ? HexBrush(bcActiveBg) : Brushes.Transparent,
                    Foreground = isLast ? HexBrush(bcActiveFg) : HexBrush(bcLinkFg),
                    FontWeight = isLast ? FontWeights.Bold : FontWeights.SemiBold,
                    ToolTip = segNode.FullPath
                };
                if (!isLast)
                {
                    FolderNode captured = segNode;
                    btn.Click += delegate { SelectFolderNode(captured, true, true, true); };
                }
                panel.Children.Add(btn);
                if (!isLast)
                {
                    panel.Children.Add(new TextBlock
                    {
                        Text = " › ",
                        Foreground = HexBrush("#94A3B8"),
                        FontWeight = FontWeights.Bold,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(1, 0, 1, 0)
                    });
                }
            }
        }

        internal void UpdateChartNavButtons(FolderNode node)
        {
            SetEnabled("BtnChartBack", _navHistory.Count > 0);
            SetEnabled("BtnChartForward", _navForwardHistory.Count > 0);
            SetEnabled("BtnChartRoot", node != null && node.Parent != null);
            BuildBreadcrumbIntoPanel(Ctrl<Panel>("ChartBreadcrumbPanel"), node);
            BuildBreadcrumbIntoPanel(Ctrl<Panel>("DetailsBreadcrumbPanel"), node);
        }

        internal void UpdateDetailsToolbar(FolderNode node)
        {
            SetEnabled("BtnDetailsBack", _navHistory.Count > 0);
            SetEnabled("BtnDetailsForward", _navForwardHistory.Count > 0);
            SetEnabled("BtnDetailsRoot", node != null && node.Parent != null);
            SetEnabled("BtnDetailsOpenExplorer", node != null);
        }

        internal void SetEnabled(string ctrlName, bool enabled)
        {
            var el = Ctrl<UIElement>(ctrlName);
            if (el != null) el.IsEnabled = enabled;
        }

        internal void SetTreemapPanelVisibility(bool visible)
        {
            var exp = Ctrl<UIElement>("TreemapExportPanel");
            var spl = Ctrl<UIElement>("TreemapSplitter");
            var det = Ctrl<UIElement>("TreemapDetailPanel");
            var splRow = Ctrl<RowDefinition>("TreemapSplitterRow");
            var detRow = Ctrl<RowDefinition>("TreemapDetailRow");
            if (visible)
            {
                if (exp != null) exp.Visibility = Visibility.Visible;
                if (spl != null) spl.Visibility = Visibility.Visible;
                if (det != null) det.Visibility = Visibility.Visible;
                if (splRow != null) splRow.Height = new GridLength(6);
                if (detRow != null)
                {
                    detRow.MinHeight = 90;
                    if (!_treemapPanelOpen) { detRow.Height = new GridLength(190); _treemapPanelOpen = true; }
                }
            }
            else
            {
                if (exp != null) exp.Visibility = Visibility.Collapsed;
                if (spl != null) spl.Visibility = Visibility.Collapsed;
                if (det != null) det.Visibility = Visibility.Collapsed;
                if (splRow != null) splRow.Height = new GridLength(0);
                if (detRow != null) { detRow.MinHeight = 0; detRow.Height = new GridLength(0); }
                _treemapPanelOpen = false;
            }
        }

        internal void ShowBottomProgress(string statusMsg)
        {
            if (!string.IsNullOrWhiteSpace(statusMsg)) SetStatus(statusMsg);
            var pb = Ctrl<ProgressBar>("ScanProgressBar");
            if (pb != null) { pb.Visibility = Visibility.Visible; pb.IsIndeterminate = true; }
            MainWindow.Cursor = Cursors.Wait;
            try
            {
                MainWindow.Dispatcher.Invoke(new Action(delegate { }), DispatcherPriority.Render);
                System.Windows.Forms.Application.DoEvents();
            }
            catch { }
        }

        internal void HideBottomProgress()
        {
            MainWindow.Cursor = Cursors.Arrow;
            bool mainBusy = (_scanTask != null && !_scanTask.IsCompleted);
            bool dupBusy = (_dupJob != null && _dupJob.TaskHandle != null && !_dupJob.TaskHandle.IsCompleted);
            bool archBusy = (_archJob != null && _archJob.TaskHandle != null && !_archJob.TaskHandle.IsCompleted);
            var pb = Ctrl<ProgressBar>("ScanProgressBar");
            if (!mainBusy && !dupBusy && !archBusy && pb != null)
            {
                pb.IsIndeterminate = false;
                pb.Visibility = Visibility.Collapsed;
            }
        }

        internal void InvokeWithBottomProgress(string statusMsg, Action action, string doneMsg)
        {
            ShowBottomProgress(statusMsg);
            try
            {
                action();
                if (!string.IsNullOrWhiteSpace(doneMsg)) SetStatus(doneMsg);
            }
            finally { HideBottomProgress(); }
        }

        internal void SetSimSubView(string mode)
        {
            _simSubView = (mode == "Archive") ? "Archive" : "Cost";
            bool isCost = (_simSubView == "Cost");
            var pCost = Ctrl<UIElement>("PanelSimCostView");
            var pArch = Ctrl<UIElement>("PanelSimArchView");
            if (pCost != null) pCost.Visibility = isCost ? Visibility.Visible : Visibility.Collapsed;
            if (pArch != null) pArch.Visibility = isCost ? Visibility.Collapsed : Visibility.Visible;

            var primStyle = MainWindow.FindResource("PrimaryBtn") as Style;
            var ribStyle = MainWindow.FindResource("RibbonBtn") as Style;
            var bCost = Ctrl<Button>("BtnSimViewCost");
            var bArch = Ctrl<Button>("BtnSimViewArch");
            if (bCost != null) bCost.Style = isCost ? primStyle : ribStyle;
            if (bArch != null) bArch.Style = isCost ? ribStyle : primStyle;

            if (_activeNode != null)
            {
                if (isCost) RenderCostTab(_activeNode);
                else RenderArchiveReportTab(_activeNode, false);
            }
        }

        internal string GetActiveTabKey()
        {
            var tc = Ctrl<TabControl>("MainTabs");
            var sel = tc != null ? tc.SelectedItem as TabItem : null;
            return (sel != null && sel.Tag != null) ? Convert.ToString(sel.Tag) : "";
        }

        internal void ApplyTabOrder(string[] orderKeys)
        {
            var tc = Ctrl<TabControl>("MainTabs");
            if (tc == null || orderKeys == null || orderKeys.Length == 0) return;

            var byKey = new Dictionary<string, TabItem>(StringComparer.OrdinalIgnoreCase);
            var origList = new List<TabItem>();
            foreach (object obj in tc.Items)
            {
                var ti = obj as TabItem;
                if (ti == null) continue;
                origList.Add(ti);
                if (ti.Tag != null) byKey[Convert.ToString(ti.Tag)] = ti;
            }

            var ordered = new List<TabItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool hasPropInSaved = orderKeys.Any(k => string.Equals(k, "Proprietaires", StringComparison.OrdinalIgnoreCase));
            foreach (string k in orderKeys)
            {
                if (!hasPropInSaved && string.Equals(k, "Top100", StringComparison.OrdinalIgnoreCase) && byKey.ContainsKey("Proprietaires") && seen.Add("Proprietaires"))
                    ordered.Add(byKey["Proprietaires"]);
                if (!string.IsNullOrWhiteSpace(k) && byKey.ContainsKey(k) && seen.Add(k))
                    ordered.Add(byKey[k]);
            }
            foreach (var ti in origList)
            {
                string k = ti.Tag != null ? Convert.ToString(ti.Tag) : "";
                if (string.IsNullOrWhiteSpace(k) || seen.Add(k)) ordered.Add(ti);
            }

            object prevSel = tc.SelectedItem;
            tc.Items.Clear();
            foreach (var ti in ordered) tc.Items.Add(ti);
            if (prevSel != null && tc.Items.Contains(prevSel)) tc.SelectedItem = prevSel;
            else if (tc.Items.Count > 0) tc.SelectedIndex = 0;
        }

        internal void UpdateActiveTab()
        {
            SyncOwnersBannersVisibility();
            SyncTabBgBannerVisibility();
            var node = _activeNode;
            if (node == null) return;
            switch (GetActiveTabKey())
            {
                case "Graphique": RenderChartTab(node); break;
                case "Details": RenderDetailsTab(node); break;
                case "Extensions": RenderExtensionsTab(node); break;
                case "Age": RenderAgeTab(node); break;
                case "Top100": RenderTop100Tab(node); break;
                case "Proprietaires": RenderOwnersTab(node); break;
                case "Historique": RenderHistoryTab(node); break;
                case "Cout":
                    RenderCostTab(node);
                    break;
                case "Archivage":
                    RenderArchiveReportTab(node, false);
                    break;
                case "Anomalies": RenderAnomaliesTab(node); break;
                case "Doublons":
                    var d1 = Ctrl<TextBox>("TxtDup1");
                    if (d1 != null && string.IsNullOrWhiteSpace(d1.Text)) d1.Text = node.FullPath;
                    break;
                case "Comparaison": RefreshSnapshotSelectors(); break;
                case "ExportsIA": RenderExportsAiHubTab(node); break;
                case "Changelog": if (!_changelogRendered) RenderChangelogTab(); break;
            }
        }

        internal void SetComboBoxByTag(ComboBox cmb, int tagVal)
        {
            if (cmb == null) return;
            for (int i = 0; i < cmb.Items.Count; i++)
            {
                var ci = cmb.Items[i] as ComboBoxItem;
                int v;
                if (ci != null && ci.Tag != null && int.TryParse(Convert.ToString(ci.Tag), out v) && v == tagVal)
                {
                    cmb.SelectedIndex = i;
                    return;
                }
            }
        }

        internal void SaveUserPreferences()
        {
            try
            {
                string file = Path.Combine(GetAppDataDir(), "TreeGauge_Preferences.json");
                bool isMax = (MainWindow.WindowState == WindowState.Maximized);
                Rect bounds = isMax ? MainWindow.RestoreBounds : new Rect(MainWindow.Left, MainWindow.Top, MainWindow.Width, MainWindow.Height);

                var p = new UserPreferences
                {
                    DetailsPageSize = _detailsPageSize,
                    AnomPageSize = _anomPageSize,
                    DupPageSize = _dupPageSize,
                    ArchPageSize = _archPageSize,
                    DiffPageSize = _diffPageSize,
                    AgeVal1 = GetTbText("TxtAgeVal1"), AgeUnit1 = GetCbIdx("CmbAgeUnit1"),
                    AgeVal2 = GetTbText("TxtAgeVal2"), AgeUnit2 = GetCbIdx("CmbAgeUnit2"),
                    AgeVal3 = GetTbText("TxtAgeVal3"), AgeUnit3 = GetCbIdx("CmbAgeUnit3"),
                    AgeVal4 = GetTbText("TxtAgeVal4"), AgeUnit4 = GetCbIdx("CmbAgeUnit4"),
                    AgeVal5 = GetTbText("TxtAgeVal5"), AgeUnit5 = GetCbIdx("CmbAgeUnit5"),
                    AgeVal6 = GetTbText("TxtAgeVal6"), AgeUnit6 = GetCbIdx("CmbAgeUnit6"),
                    RateFiler = GetTbText("TxtRateFiler"),
                    RateSharePoint = GetTbText("TxtRateSharePoint"),
                    RateNetApp = GetTbText("TxtRateNetApp"),
                    RateArchive = GetTbText("TxtRateArchive"),
                    SelectedCostSolution = _selectedCostSolution,
                    CostChartMetric = IsChecked("RbCostScaleMonth") ? "Month" : "Cost",
                    CostChartStyle = GetSelectedCostChartStyle(),
                    CostUseAccess = IsChecked("RbCostAccess"),
                    IsDarkTheme = _isDarkTheme,
                    ThemeMode = _themeMode,
                    CustomThemeColor = _customThemeColorHex,
                    UiFontSize = _uiFontSizeMode,
                    AuditAutoRotateMb = _auditAutoRotateMb,
                    WindowLeft = bounds.Left, WindowTop = bounds.Top,
                    WindowWidth = bounds.Width, WindowHeight = bounds.Height,
                    WindowMaximized = isMax,
                    PreferredAiTool = _preferredAiTool,
                    PreferredAiCustomUrl = _preferredAiCustomUrl,
                    PreferredAiLocalPath = _preferredAiLocalPath,
                    PreferredAiLocalName = _preferredAiLocalName,
                    LastAiExportDir = _lastAiExportDir,
                    GlobalExportDir = _globalExportDir,
                    AutoSaveToGlobalExportDir = _autoSaveToGlobalExportDir,
                    OpenHtmlAfterExport = _openHtmlAfterExport,
                    CheckUpdatesOnStartup = _checkUpdatesOnStartup,
                    StorageExplorerPath = _lastStorageExplorerExe,
                    PreferredSharePointMode = _preferredSharePointMode,
                    Language = _uiLanguage,
                    OwnersTabPosV40Migrated = true,
                    RatesMonthlyV43Migrated = true
                };
                int curMonths = GetCostSliderMonths();
                p.CostArchiveMonths = curMonths;
                p.CostYears = (curMonths < 0 ? 0.0 : Math.Round(curMonths / 12.0, 1)).ToString(CultureInfo.InvariantCulture);

                var tabOrder = new List<string>();
                var tc = Ctrl<TabControl>("MainTabs");
                if (tc != null)
                {
                    foreach (object obj in tc.Items)
                    {
                        var ti = obj as TabItem;
                        if (ti != null && ti.Tag != null) tabOrder.Add(Convert.ToString(ti.Tag));
                    }
                }
                p.TabOrder = tabOrder;
                WriteProtectedJsonRaw(file, _jsonSer.Serialize(p));
            }
            catch { }
        }

        private string GetTbText(string name) { var tb = Ctrl<TextBox>(name); return tb != null ? (tb.Text ?? "") : ""; }
        private int GetCbIdx(string name) { var cb = Ctrl<ComboBox>(name); return cb != null ? cb.SelectedIndex : 0; }
        private bool IsChecked(string name) { var rb = Ctrl<System.Windows.Controls.Primitives.ToggleButton>(name); return rb != null && rb.IsChecked == true; }

        internal void LoadUserPreferences()
        {
            string file = Path.Combine(GetAppDataDir(), "TreeGauge_Preferences.json");
            string rawJson = ReadProtectedJsonRaw(file);
            if (string.IsNullOrWhiteSpace(rawJson)) return;
            try
            {
                var p = _jsonSer.Deserialize<UserPreferences>(rawJson);
                if (p == null) return;

                if (p.DetailsPageSize > 0 || p.DetailsPageSize == 0) { _detailsPageSize = p.DetailsPageSize; SetComboBoxByTag(Ctrl<ComboBox>("CmbDetailsPageSize"), _detailsPageSize); }
                if (p.AnomPageSize >= 0) { _anomPageSize = p.AnomPageSize; SetComboBoxByTag(Ctrl<ComboBox>("CmbAnomPageSize"), _anomPageSize); }
                if (p.DupPageSize >= 0) { _dupPageSize = p.DupPageSize; SetComboBoxByTag(Ctrl<ComboBox>("CmbDupPageSize"), _dupPageSize); }
                if (p.ArchPageSize >= 0) { _archPageSize = p.ArchPageSize; SetComboBoxByTag(Ctrl<ComboBox>("CmbArchPageSize"), _archPageSize); }
                if (p.DiffPageSize >= 0) { _diffPageSize = p.DiffPageSize; SetComboBoxByTag(Ctrl<ComboBox>("CmbDiffPageSize"), _diffPageSize); }

                string[] ageVals = new string[] { p.AgeVal1, p.AgeVal2, p.AgeVal3, p.AgeVal4, p.AgeVal5, p.AgeVal6 };
                int[] ageUnits = new int[] { p.AgeUnit1, p.AgeUnit2, p.AgeUnit3, p.AgeUnit4, p.AgeUnit5, p.AgeUnit6 };
                for (int i = 0; i < 6; i++)
                {
                    var tb = Ctrl<TextBox>("TxtAgeVal" + (i + 1));
                    if (tb != null && !string.IsNullOrWhiteSpace(ageVals[i])) tb.Text = ageVals[i];
                    var cb = Ctrl<ComboBox>("CmbAgeUnit" + (i + 1));
                    if (cb != null && ageUnits[i] >= 0 && ageUnits[i] < cb.Items.Count) cb.SelectedIndex = ageUnits[i];
                }
                GetConfiguredAgeThresholds();

                if (p.RatesMonthlyV43Migrated)
                {
                    if (!string.IsNullOrWhiteSpace(p.RateFiler)) { var tb = Ctrl<TextBox>("TxtRateFiler"); if (tb != null) tb.Text = p.RateFiler; }
                    if (!string.IsNullOrWhiteSpace(p.RateSharePoint)) { var tb = Ctrl<TextBox>("TxtRateSharePoint"); if (tb != null) tb.Text = p.RateSharePoint; }
                    if (!string.IsNullOrWhiteSpace(p.RateNetApp)) { var tb = Ctrl<TextBox>("TxtRateNetApp"); if (tb != null) tb.Text = p.RateNetApp; }
                    if (!string.IsNullOrWhiteSpace(p.RateArchive)) { var tb = Ctrl<TextBox>("TxtRateArchive"); if (tb != null) tb.Text = p.RateArchive; }
                }
                else
                {
                    // Migration automatique 1.0.0 : passage des tarifs en €/Go/mois (Filer 0,13 | SharePoint 0,04 | NetApp 0,036 | Archive 0,006)
                    var tbF = Ctrl<TextBox>("TxtRateFiler"); if (tbF != null) tbF.Text = "0,13";
                    var tbS = Ctrl<TextBox>("TxtRateSharePoint"); if (tbS != null) tbS.Text = "0,04";
                    var tbN = Ctrl<TextBox>("TxtRateNetApp"); if (tbN != null) tbN.Text = "0,036";
                    var tbA = Ctrl<TextBox>("TxtRateArchive"); if (tbA != null) tbA.Text = "0,006";
                }

                int savedStep = GetCostSliderStepFromMonths(p.CostArchiveMonths);
                int resolvedMonths = GetMonthsFromCostSliderStep(savedStep);
                var sld = Ctrl<Slider>("SldCostMonths");
                if (sld != null)
                {
                    _isUpdatingCostSlider = true;
                    try { sld.Value = savedStep; SetText("LblCostSliderAge", FormatCostMonthsLabel(resolvedMonths)); }
                    finally { _isUpdatingCostSlider = false; }
                }

                if (!string.IsNullOrWhiteSpace(p.SelectedCostSolution)) _selectedCostSolution = p.SelectedCostSolution;
                UpdateCostSolutionButtons();

                if (string.Equals(p.CostChartMetric, "Month", StringComparison.OrdinalIgnoreCase))
                { var rb = Ctrl<RadioButton>("RbCostScaleMonth"); if (rb != null) rb.IsChecked = true; }
                else { var rb = Ctrl<RadioButton>("RbCostScaleCost"); if (rb != null) rb.IsChecked = true; }

                string styleToLoad = !string.IsNullOrWhiteSpace(p.CostChartStyle)
                    ? p.CostChartStyle
                    : (string.Equals(p.CostChartMetric, "Volume", StringComparison.OrdinalIgnoreCase) ? "Volume" : "Double");
                SetSelectedCostChartStyle(styleToLoad);

                var rbAcc = Ctrl<RadioButton>("RbCostAccess");
                var rbMod = Ctrl<RadioButton>("RbCostModif");
                if (p.CostUseAccess) { if (rbAcc != null) rbAcc.IsChecked = true; }
                else { if (rbMod != null) rbMod.IsChecked = true; }

                if (p.WindowWidth > 200 && p.WindowHeight > 200 && WpfVisualHelper.IsRectVisibleOnAnyScreen(p.WindowLeft, p.WindowTop, p.WindowWidth, p.WindowHeight))
                {
                    MainWindow.WindowStartupLocation = WindowStartupLocation.Manual;
                    MainWindow.Left = p.WindowLeft; MainWindow.Top = p.WindowTop;
                    MainWindow.Width = p.WindowWidth; MainWindow.Height = p.WindowHeight;
                }
                if (p.WindowMaximized) MainWindow.WindowState = WindowState.Maximized;

                // Ordre fixe des onglets (réorganisation désactivée)
                ApplyTabOrder(DefaultTabOrder);

                if (!string.IsNullOrWhiteSpace(p.PreferredAiTool)) _preferredAiTool = p.PreferredAiTool;
                if (!string.IsNullOrWhiteSpace(p.PreferredAiCustomUrl) && TestSafeAiHttpsUrl(p.PreferredAiCustomUrl)) _preferredAiCustomUrl = p.PreferredAiCustomUrl.Trim();
                if (!string.IsNullOrWhiteSpace(p.PreferredAiLocalPath) && TestSafeAiLocalTarget(p.PreferredAiLocalPath)) _preferredAiLocalPath = p.PreferredAiLocalPath.Trim();
                if (!string.IsNullOrWhiteSpace(p.PreferredAiLocalName)) _preferredAiLocalName = p.PreferredAiLocalName;
                if (!string.IsNullOrWhiteSpace(p.LastAiExportDir)) _lastAiExportDir = p.LastAiExportDir;
                if (p.GlobalExportDir != null) _globalExportDir = p.GlobalExportDir;
                if (!string.IsNullOrWhiteSpace(p.StorageExplorerPath)) _lastStorageExplorerExe = p.StorageExplorerPath.Trim();
                _autoSaveToGlobalExportDir = p.AutoSaveToGlobalExportDir;
                _openHtmlAfterExport = p.OpenHtmlAfterExport;
                _checkUpdatesOnStartup = p.CheckUpdatesOnStartup;
                if (string.IsNullOrWhiteSpace(p.GlobalExportDir) && !rawJson.Contains("AutoSaveToGlobalExportDir"))
                {
                    _autoSaveToGlobalExportDir = true;
                    _openHtmlAfterExport = true;
                }
                if (p.PreferredSharePointMode == "OneDrive" || p.PreferredSharePointMode == "Rest") _preferredSharePointMode = p.PreferredSharePointMode;
                if (p.Language == "fr" || p.Language == "en") _uiLanguage = p.Language;

                Color parsedCust;
                if (!string.IsNullOrWhiteSpace(p.CustomThemeColor) && TryParseHexColor(p.CustomThemeColor, out parsedCust))
                    _customThemeColorHex = ToHexColor(parsedCust);

                if (!string.IsNullOrWhiteSpace(p.ThemeMode)) SetThemeMode(p.ThemeMode, false);
                else SetThemeMode(p.IsDarkTheme ? "Dark" : "Light", false);

                if (!string.IsNullOrWhiteSpace(p.UiFontSize)) SetUiFontSizeMode(p.UiFontSize, false);
                else SetUiFontSizeMode("Normal", false);
                _auditAutoRotateMb = Math.Max(0, p.AuditAutoRotateMb);
            }
            catch { }
        }

        internal static bool GetWindowsAppsDarkTheme()
        {
            try
            {
                using (var rk = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (rk != null)
                    {
                        object val = rk.GetValue("AppsUseLightTheme");
                        if (val != null) return Convert.ToInt32(val) == 0;
                    }
                }
            }
            catch { }
            return false;
        }

        internal void UpdateWindowTitleBarTheme()
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(MainWindow).Handle;
                if (hwnd != IntPtr.Zero) ThemeHelper.SetTitleBarDarkMode(hwnd, _isDarkTheme);
            }
            catch { }
        }

        internal void ApplyTheme(bool isDark)
        {
            // Palette officielle Windows 11 File Explorer (WinUI 3 / Fluent Design — Clair & Sombre)
            var map = isDark ? new Dictionary<string, string>
            {
                {"BgApp","#202020"},{"BgSurface","#191919"},{"BgSurfaceAlt","#242424"},{"BgHeader","#2C2C2C"},{"BgInput","#2D2D2D"},
                {"BgHover","#353535"},{"BgSelected","#2E3E4E"},{"FgSelected","#FFFFFF"},{"BgChart","#1F1F1F"},{"BgChart3D","#1F1F1F"},
                {"BgKpiBlue","#1A2C3D"},{"BdKpiBlue","#2E5F8A"},{"FgKpiBlue","#60CDFF"},{"BgKpiAmber","#332A19"},{"BdKpiAmber","#8A6D2F"},
                {"FgKpiAmber","#FCE100"},{"BgKpiGreen","#193024"},{"BdKpiGreen","#2D6E4E"},{"FgKpiGreen","#6CCB5F"},{"BorderSubtle","#323232"},
                {"BorderStrong","#454545"},{"GridLineBrush","#262626"},{"FgPrimary","#FFFFFF"},{"FgSecondary","#E0E0E0"},{"FgMuted","#B3B3B3"},
                {"FgSubtle","#8A8A8A"},{"BgBtnInfo","#263340"},{"BdBtnInfo","#3B6C96"},{"FgBtnInfo","#60CDFF"},{"BgBtnWarn","#382D17"},
                {"BdBtnWarn","#9E751B"},{"FgBtnWarn","#FCE100"},{"BgBtnSuccess","#1A3325"},{"BdBtnSuccess","#2B734D"},{"FgBtnSuccess","#6CCB5F"},
                {"BgBtnAccentWarm","#3A2618"},{"BdBtnAccentWarm","#B5652B"},{"FgBtnAccentWarm","#FDBA74"},{"BgBtnDangerSoft","#3E2023"},
                {"BdBtnDangerSoft","#A84048"},{"FgBtnDangerSoft","#FF99A4"},{"BgPopup","#2C2C2C"},{"BgStateHover","#FFFFFF"},
                {"TreeBarFill","#354A60"},{"BgInactiveSelected","#303030"},{"FgInactiveSelected","#FFFFFF"},{"BgDupGroup","#233344"},{"FgDupGroup","#FFFFFF"},
                {"BgStatusBar","#202020"},{"FgStatusBar","#E5E5E5"},{"FgStatusBarMuted","#60CDFF"},
                {"AccentBrush","#0078D4"},{"AccentBorderBrush","#0067B8"},{"AccentTextBrush","#60CDFF"},{"AccentHoverTextBrush","#99EBFF"},{"FgOnAccent","#FFFFFF"}
            } : new Dictionary<string, string>
            {
                {"BgApp","#F3F3F3"},{"BgSurface","#FFFFFF"},{"BgSurfaceAlt","#F9F9F9"},{"BgHeader","#F5F5F5"},{"BgInput","#FFFFFF"},
                {"BgHover","#EBEBEB"},{"BgSelected","#CCE8FF"},{"FgSelected","#1A1A1A"},{"BgChart","#FFFFFF"},{"BgChart3D","#F7FAFD"},
                {"BgKpiBlue","#EEF6FC"},{"BdKpiBlue","#B3D6F2"},{"FgKpiBlue","#005FB8"},{"BgKpiAmber","#FFF9E6"},{"BdKpiAmber","#F2D57E"},
                {"FgKpiAmber","#9D5D00"},{"BgKpiGreen","#EEF9F1"},{"BdKpiGreen","#9AD8AE"},{"FgKpiGreen","#0F7B0F"},{"BorderSubtle","#E5E5E5"},
                {"BorderStrong","#D1D1D1"},{"GridLineBrush","#F0F0F0"},{"FgPrimary","#1A1A1A"},{"FgSecondary","#424242"},{"FgMuted","#5C5C5C"},
                {"FgSubtle","#737373"},{"BgBtnInfo","#EEF6FC"},{"BdBtnInfo","#9BC9ED"},{"FgBtnInfo","#0067C0"},{"BgBtnWarn","#FFF8E1"},
                {"BdBtnWarn","#E6B84C"},{"FgBtnWarn","#9D5D00"},{"BgBtnSuccess","#EDF8F0"},{"BdBtnSuccess","#8AD0A0"},{"FgBtnSuccess","#0F7B0F"},
                {"BgBtnAccentWarm","#FFF4EB"},{"BdBtnAccentWarm","#F0B584"},{"FgBtnAccentWarm","#B84A00"},{"BgBtnDangerSoft","#FDEBEB"},
                {"BdBtnDangerSoft","#E89B9B"},{"FgBtnDangerSoft","#C42B1C"},{"BgPopup","#FFFFFF"},{"BgStateHover","#1A1A1A"},
                {"TreeBarFill","#FFE793"},{"BgInactiveSelected","#E8E8E8"},{"FgInactiveSelected","#1A1A1A"},{"BgDupGroup","#E5F1FB"},{"FgDupGroup","#1A1A1A"},
                {"BgStatusBar","#F3F3F3"},{"FgStatusBar","#1A1A1A"},{"FgStatusBarMuted","#0067C0"},
                {"AccentBrush","#0067C0"},{"AccentBorderBrush","#005A9E"},{"AccentTextBrush","#005FB8"},{"AccentHoverTextBrush","#004C87"},{"FgOnAccent","#FFFFFF"}
            };

            ApplyThemeResourceMap(map, isDark);
        }

        internal void SetThemeMode(string mode, bool save)
        {
            if (mode != "System" && mode != "Light" && mode != "Dark" && mode != "Custom") mode = "System";
            _themeMode = mode;
            SyncThemeComboSelection(mode);
            if (mode == "Custom")
            {
                ApplyCustomTheme(_customThemeColorHex);
                if (save)
                {
                    SaveUserPreferences();
                    SetStatus((_uiLanguage == "en" ? "Custom full-interface theme applied: " : "Thème couleur personnalisé complet appliqué : ") + _customThemeColorHex + (_isDarkTheme ? " (Sombre)" : " (Clair)"));
                }
                return;
            }
            bool wantDark = (mode == "Dark") || (mode == "System" && GetWindowsAppsDarkTheme());
            ApplyTheme(wantDark);
            if (save)
            {
                SaveUserPreferences();
                SetStatus(mode == "Dark" ? "Thème Sombre (Windows 11) activé."
                    : mode == "Light" ? "Thème Clair activé."
                    : ("Thème synchronisé avec Windows (" + (wantDark ? "Sombre" : "Clair") + ")."));
            }
        }

        internal void ApplyEnterprisePolicyUiRestrictions()
        {
            bool en = (_uiLanguage == "en");
            if (TreeGaugePolicy.IsAiDisabled)
            {
                string tip = en
                    ? "Disabled by enterprise policy (HKLM\\SOFTWARE\\Policies\\TreeGauge)"
                    : "Désactivé par stratégie d'entreprise (HKLM\\SOFTWARE\\Policies\\TreeGauge)";
                var bCostAi = Ctrl<Button>("BtnExportCostAi");
                if (bCostAi != null) { bCostAi.IsEnabled = false; bCostAi.Visibility = Visibility.Collapsed; bCostAi.ToolTip = tip; }
                var bAnomAi = Ctrl<Button>("BtnExportAnomAi");
                if (bAnomAi != null) { bAnomAi.IsEnabled = false; bAnomAi.Visibility = Visibility.Collapsed; bAnomAi.ToolTip = tip; }
            }
            if (TreeGaugePolicy.IsSharePointDisabled)
            {
                string tip = en
                    ? "SharePoint scanning disabled by enterprise policy (HKLM\\SOFTWARE\\Policies\\TreeGauge)"
                    : "Analyse SharePoint désactivée par stratégie d'entreprise (HKLM\\SOFTWARE\\Policies\\TreeGauge)";
                foreach (string bName in new string[] { "BtnSharePointWebDav", "BtnDupSp1", "BtnDupSp2", "BtnDupSp3" })
                {
                    var bSp = Ctrl<Button>(bName);
                    if (bSp != null) { bSp.IsEnabled = false; bSp.ToolTip = tip; }
                }
            }
            if (TreeGaugePolicy.OtHardenedMode)
            {
                if (!string.IsNullOrEmpty(MainWindow.Title) && MainWindow.Title.IndexOf("OT", StringComparison.OrdinalIgnoreCase) < 0)
                    MainWindow.Title = MainWindow.Title + " [OT Hardened]";
            }
        }

        internal void Initialize()
        {
            WireScanAndNavigationEvents();
            WireTabs1Events();
            WireTabs2Events();
            WireTabs3Events();
            WireArchiveEvents();
            WireContextMenusAndShortcuts();
            WireI18nAndHelpEvents();

            // About preview image
            var aboutPrev = Ctrl<Border>("AboutSplashPreview");
            if (aboutPrev != null && Program.SplashBitmap != null)
            {
                try
                {
                    int cropH = Math.Min(Program.SplashBitmap.PixelHeight, (int)Math.Round(Program.SplashBitmap.PixelHeight * 0.875));
                    var cropped = new CroppedBitmap(Program.SplashBitmap, new Int32Rect(0, 0, Program.SplashBitmap.PixelWidth, cropH));
                    cropped.Freeze();
                    var aboutBrush = new ImageBrush(cropped) { Stretch = Stretch.UniformToFill };
                    RenderOptions.SetBitmapScalingMode(aboutPrev, BitmapScalingMode.HighQuality);
                    aboutPrev.Background = aboutBrush;
                }
                catch { }
            }

            var btnSettings = Ctrl<Button>("BtnGlobalSettings");
            if (btnSettings != null) btnSettings.Click += delegate { ShowGlobalSettingsDialog(); };
            var btnTopAudit = Ctrl<Button>("BtnTopAuditReport");
            if (btnTopAudit != null) btnTopAudit.Click += delegate { ShowAuditReportDialog(); };
            var btnQuickHelp = Ctrl<Button>("BtnQuickToolHelp");
            if (btnQuickHelp != null) btnQuickHelp.Click += delegate { ShowActiveTabHelpDialog(); };
            var btnHelpCost = Ctrl<Button>("BtnHelpCost");
            if (btnHelpCost != null) btnHelpCost.Click += delegate { ShowToolHelpDialog("Cout", MainWindow); };
            var btnHelpArch = Ctrl<Button>("BtnHelpArchive");
            if (btnHelpArch != null) btnHelpArch.Click += delegate { ShowToolHelpDialog("Archivage", MainWindow); };
            var btnHelpAiRisk = Ctrl<Button>("BtnHelpAiDisclaimer");
            if (btnHelpAiRisk != null) btnHelpAiRisk.Click += delegate { ShowToolHelpDialog("AiRisk", MainWindow); };
            var btnHelpBest = Ctrl<Button>("BtnHelpExportsBestPractices");
            if (btnHelpBest != null) btnHelpBest.Click += delegate { ShowToolHelpDialog("ExportsIA", MainWindow); };
            MainWindow.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.F1) { e.Handled = true; ShowActiveTabHelpDialog(); }
            };
            WireExportsAiHubEvents();
            WireTabBgEvents();

            var btnAppData = Ctrl<Button>("BtnOpenAppDataDir");
            if (btnAppData != null) btnAppData.Click += delegate
            {
                string dir = GetAppDataDir();
                ShellHelper.OpenInExplorer(dir, true);
                SetStatus("Dossier de configuration ouvert : " + dir);
            };

            var cmbTheme = Ctrl<ComboBox>("CmbThemeMode");
            if (cmbTheme != null) cmbTheme.SelectionChanged += delegate
            {
                if (_isUpdatingThemeCombo) return;
                var sel = cmbTheme.SelectedItem as ComboBoxItem;
                if (sel != null && sel.Tag != null)
                {
                    string tMode = Convert.ToString(sel.Tag);
                    if (string.Equals(tMode, "Custom", StringComparison.OrdinalIgnoreCase))
                        ShowCustomThemeColorDialog();
                    else
                        SetThemeMode(tMode, true);
                }
            };
            var btnCustomColor = Ctrl<Button>("BtnCustomThemeColor");
            if (btnCustomColor != null) btnCustomColor.Click += delegate { ShowCustomThemeColorDialog(); };
            var cmbFontSize = Ctrl<ComboBox>("CmbFontSize");
            if (cmbFontSize != null) cmbFontSize.SelectionChanged += delegate
            {
                if (_isUpdatingFontSizeCombo) return;
                var sel = cmbFontSize.SelectedItem as ComboBoxItem;
                if (sel != null && sel.Tag != null) SetUiFontSizeMode(Convert.ToString(sel.Tag), true);
            };

            MainWindow.SourceInitialized += delegate { UpdateWindowTitleBarTheme(); };
            MainWindow.Closing += delegate
            {
                _cachedSpRestCookie = ""; _cachedSpRestHost = "";
                CancelOwnersAnalysis(true); CancelAllTabBgJobs(true); SaveUserPreferences();
                try { if (_dupDelCts != null) _dupDelCts.Cancel(); } catch { }
                try { if (_openGuidedArchiveWin != null) _openGuidedArchiveWin.Close(); } catch { }
                try { if (_openGuidedRestoreWin != null) _openGuidedRestoreWin.Close(); } catch { }
                try { if (_openArchiveHistoryWin != null) _openArchiveHistoryWin.Close(); } catch { }
            };
            _winThemeEventHandler = delegate
            {
                if (_themeMode == "System")
                    MainWindow.Dispatcher.BeginInvoke(new Action(delegate { ApplyTheme(GetWindowsAppsDarkTheme()); }));
            };
            SystemEvents.UserPreferenceChanged += _winThemeEventHandler;
            MainWindow.Closed += delegate
            {
                try { SystemEvents.UserPreferenceChanged -= _winThemeEventHandler; } catch { }
                try { if (Application.Current != null) Application.Current.Shutdown(0); } catch { }
            };

            LoadRecentPaths();
            LoadExcludedFoldersConfig();
            LoadUserPreferences();
            ApplyTabOrder(DefaultTabOrder);
            if (!_themeAppliedOnce) SetThemeMode(_themeMode, false);
            ApplyLanguage(_uiLanguage, false);
            ApplyEnterprisePolicyUiRestrictions();
            UpdateIntegrityWarningBanner();

            MainWindow.ContentRendered += delegate
            {
                Program.CloseSplashScreen(false);
                LoadDrives();
                RefreshSnapshotSelectors();
                MainWindow.Dispatcher.BeginInvoke(new Action(delegate
                {
                    RenderAideTab(_uiLanguage);
                    if (!_changelogRendered) RenderChangelogTab();
                }), System.Windows.Threading.DispatcherPriority.Background);

                // Contrôle conformité DLP du dossier d'export mémorisé (bloque USB / OneDrive / SharePoint / Cloud)
                if (!string.IsNullOrWhiteSpace(_globalExportDir))
                {
                    string dlpStartupErr;
                    if (!MirrorSafetyEngine.ValidateEnterpriseStorageDestination(_globalExportDir, _uiLanguage == "en", out dlpStartupErr))
                        _globalExportDir = "";
                }

                // Configuration obligatoire du dossier par défaut au 1er lancement (ou si non conforme DLP)
                if (string.IsNullOrWhiteSpace(_globalExportDir))
                {
                    bool configured = ShowGlobalSettingsDialog(true);
                    if (!configured || string.IsNullOrWhiteSpace(_globalExportDir))
                    {
                        MessageBox.Show(
                            _uiLanguage == "en"
                                ? "A default export folder must be configured on first launch. TreeGauge will now close."
                                : "La configuration du dossier de stockage par défaut est obligatoire au 1er lancement. TreeGauge va se fermer.",
                            "TreeGauge 1.0.0", MessageBoxButton.OK, MessageBoxImage.Warning);
                        MainWindow.Close();
                        return;
                    }
                }

                if (_checkUpdatesOnStartup && !TreeGaugePolicy.IsUpdateCheckDisabled)
                {
                    CheckForUpdatesInteractive(true, MainWindow, null, null);
                }

                if (!string.IsNullOrWhiteSpace(_startupPath) && Directory.Exists(_startupPath))
                {
                    SetPathBoxText(_startupPath);
                    StartScan(_startupPath);
                }
            };
        }
    }
}
