using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using TreeGaugeCore;

namespace TreeGaugeWpf
{
    internal class SnapshotEntryMeta
    {
        public string FilePath { get; set; }
    }

    internal partial class AppController
    {
        private readonly Dictionary<string, SnapshotData> _loadedSnapCache = new Dictionary<string, SnapshotData>(StringComparer.OrdinalIgnoreCase);
        private List<GlobalSearchRow> _lastGlobalSearchRows = new List<GlobalSearchRow>();

        internal void WireTabs3Events()
        {
            // Anomalies events (5 sous-onglets séparés par catégorie + rapport accès refusé)
            var anomSubTabs = Ctrl<TabControl>("AnomSubTabs");
            if (anomSubTabs != null)
            {
                anomSubTabs.SelectionChanged += delegate(object s, SelectionChangedEventArgs e)
                {
                    if (!object.ReferenceEquals(e.Source, anomSubTabs)) return;
                    var ti = anomSubTabs.SelectedItem as TabItem;
                    if (ti != null && ti.Tag != null)
                        _anomActiveCategory = Convert.ToString(ti.Tag);
                    ApplyAnomaliesFilter();
                };
            }
            var bAnomScanAcc = Ctrl<Button>("BtnAnomScanFileAccess");
            if (bAnomScanAcc != null) bAnomScanAcc.Click += delegate { RunAnomaliesFileAccessScan(); };
            var bAnomAccRep = Ctrl<Button>("BtnExportAccessDeniedReport");
            if (bAnomAccRep != null) bAnomAccRep.Click += delegate { ExportAccessDeniedAnomalyReport(); };

            // Santé / Propreté par dossier
            var cmbHealthYrs = Ctrl<ComboBox>("CmbHealthColdYears");
            if (cmbHealthYrs != null) cmbHealthYrs.SelectionChanged += delegate
            {
                var sel = cmbHealthYrs.SelectedItem as ComboBoxItem;
                int yrs;
                if (sel != null && sel.Tag != null && int.TryParse(Convert.ToString(sel.Tag), out yrs) && yrs > 0)
                {
                    _healthColdYears = yrs;
                    _cachedHealthKey = "";
                    RenderHealthSubTab(_activeNode);
                }
            };
            var healthGrid = Ctrl<DataGrid>("HealthGrid");
            if (healthGrid != null)
            {
                healthGrid.SelectionChanged += delegate
                {
                    var hr = healthGrid.SelectedItem as FolderHealthRow;
                    SetEnabled("BtnHealthOpenExplorer", hr != null && !string.IsNullOrWhiteSpace(hr.FullPath));
                };
                healthGrid.MouseDoubleClick += delegate(object s, MouseButtonEventArgs e)
                {
                    if (!IsDataRowDoubleClick(e)) return;
                    var hr = healthGrid.SelectedItem as FolderHealthRow;
                    if (hr != null && hr.NodeRef != null) SelectFolderNode(hr.NodeRef, true, true, true);
                };
            }
            var bHealthExp = Ctrl<Button>("BtnHealthOpenExplorer");
            if (bHealthExp != null) bHealthExp.Click += delegate
            {
                var hr = healthGrid != null ? healthGrid.SelectedItem as FolderHealthRow : null;
                if (hr != null && !string.IsNullOrWhiteSpace(hr.FullPath)) ShellHelper.OpenInExplorer(hr.FullPath, true);
            };
            var bHealthCsv = Ctrl<Button>("BtnExportHealthCsv");
            if (bHealthCsv != null) bHealthCsv.Click += delegate { ExportHealthScoreCsv(); };
            var cmbAnomPs = Ctrl<ComboBox>("CmbAnomPageSize");
            if (cmbAnomPs != null) cmbAnomPs.SelectionChanged += delegate
            {
                var sel = cmbAnomPs.SelectedItem as ComboBoxItem;
                if (sel != null && sel.Tag != null) { _anomPageSize = int.Parse(Convert.ToString(sel.Tag)); _anomPageIndex = 1; UpdateAnomaliesPage(); }
            };
            var bAnF = Ctrl<Button>("BtnAnomFirst"); if (bAnF != null) bAnF.Click += delegate { if (_anomPageIndex != 1) { _anomPageIndex = 1; UpdateAnomaliesPage(); } };
            var bAnP = Ctrl<Button>("BtnAnomPrev"); if (bAnP != null) bAnP.Click += delegate { if (_anomPageIndex > 1) { _anomPageIndex--; UpdateAnomaliesPage(); } };
            var bAnN = Ctrl<Button>("BtnAnomNext"); if (bAnN != null) bAnN.Click += delegate { _anomPageIndex++; UpdateAnomaliesPage(); };
            var bAnL = Ctrl<Button>("BtnAnomLast"); if (bAnL != null) bAnL.Click += delegate { _anomPageIndex = int.MaxValue; UpdateAnomaliesPage(); };

            var anomGrid = Ctrl<DataGrid>("AnomaliesGrid");
            if (anomGrid != null)
            {
                anomGrid.SelectionChanged += delegate { var it = anomGrid.SelectedItem as AnomalyItem; SetEnabled("BtnAnomOpenExplorer", it != null && !string.IsNullOrWhiteSpace(it.FullPath)); };
                anomGrid.MouseDoubleClick += delegate(object s, MouseButtonEventArgs e)
                {
                    if (!IsDataRowDoubleClick(e)) return;
                    var it = anomGrid.SelectedItem as AnomalyItem;
                    if (it == null || string.IsNullOrWhiteSpace(it.FullPath)) return;
                    if (it.IsDir) ShellHelper.OpenInExplorer(it.FullPath, true);
                    else InvokeOpenFileSafe(it.FullPath);
                };
            }
            var bAnExp = Ctrl<Button>("BtnAnomOpenExplorer");
            if (bAnExp != null) bAnExp.Click += delegate { var it = anomGrid != null ? anomGrid.SelectedItem as AnomalyItem : null; if (it != null) ShellHelper.OpenInExplorer(it.FullPath, it.IsDir); };
            var chkAnAll = Ctrl<CheckBox>("ChkAnomSelectAll");
            if (chkAnAll != null) chkAnAll.Click += delegate
            {
                if (_anomaliesFiltered == null) return;
                bool st = (chkAnAll.IsChecked == true);
                foreach (var r in _anomaliesFiltered) r.IsSelected = st;
                if (anomGrid != null) anomGrid.Items.Refresh();
            };
            var bAnDel = Ctrl<Button>("BtnAnomDeleteChecked");
            if (bAnDel != null) bAnDel.Click += delegate { if (_anomaliesFiltered != null) InvokeSendAnomaliesToRecycleBin(_anomaliesFiltered.Where(r => r.IsSelected).ToList()); };
            var bAnAi = Ctrl<Button>("BtnExportAnomAi"); if (bAnAi != null) bAnAi.Click += delegate { ExportGlobalAuditAiPack(); };
            var bAnCsv = Ctrl<Button>("BtnExportAnomCsv");
            if (bAnCsv != null) bAnCsv.Click += delegate
            {
                if (_anomaliesFiltered == null || _anomaliesFiltered.Count == 0) return;
                string catTag = string.IsNullOrEmpty(_anomActiveCategory) ? "Toutes" : _anomActiveCategory;
                var rows = _anomaliesFiltered.Select(a => new Dictionary<string, string>
                {
                    {"Categorie", a.CategoryLabel}, {"Motif", a.Detail ?? ""}, {"Nom", a.Name}, {"Taille", a.SizeStr}, {"TailleOctets", a.RawSize.ToString()},
                    {"Longueur", a.PathLength.ToString()}, {"Modifie", a.ModifStr}, {"Chemin", a.FullPath}
                }).ToList();
                ExportCsvFrench(rows, new string[] { "Categorie","Motif","Nom","Taille","TailleOctets","Longueur","Modifie","Chemin" }, "TreeGauge_Anomalies_" + catTag + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
            };

            // Duplicates events
            var bBr1 = Ctrl<Button>("BtnBrowseDup1"); if (bBr1 != null) bBr1.Click += delegate { BrowseIntoTextBox("TxtDup1", "ChkDupDir1"); };
            var bBr2 = Ctrl<Button>("BtnBrowseDup2"); if (bBr2 != null) bBr2.Click += delegate { BrowseIntoTextBox("TxtDup2", "ChkDupDir2"); };
            var bBr3 = Ctrl<Button>("BtnBrowseDup3"); if (bBr3 != null) bBr3.Click += delegate { BrowseIntoTextBox("TxtDup3", "ChkDupDir3"); };
            var bSp1 = Ctrl<Button>("BtnDupSp1"); if (bSp1 != null) bSp1.Click += delegate { BrowseSharePointIntoDupTextBox("TxtDup1", "ChkDupDir1"); };
            var bSp2 = Ctrl<Button>("BtnDupSp2"); if (bSp2 != null) bSp2.Click += delegate { BrowseSharePointIntoDupTextBox("TxtDup2", "ChkDupDir2"); };
            var bSp3 = Ctrl<Button>("BtnDupSp3"); if (bSp3 != null) bSp3.Click += delegate { BrowseSharePointIntoDupTextBox("TxtDup3", "ChkDupDir3"); };

            _dupTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _dupTimer.Tick += OnDupTimerTick;

            var bDupRun = Ctrl<Button>("BtnRunDup"); if (bDupRun != null) bDupRun.Click += delegate { StartDuplicatesSearch(false); };
            var bDupRef = Ctrl<Button>("BtnDupRefresh"); if (bDupRef != null) bDupRef.Click += delegate { StartDuplicatesSearch(true); };
            var bDupPause = Ctrl<Button>("BtnDupPauseResume");
            if (bDupPause != null) bDupPause.Click += delegate
            {
                if (_dupJob == null || _dupJob.TaskHandle == null || _dupJob.TaskHandle.IsCompleted) return;
                var pb = Ctrl<ProgressBar>("ScanProgressBar");
                if (_dupJob.IsPaused)
                {
                    _dupJob.Resume(); _dupStopwatch.Start(); SetDupPauseButtonState(false, true);
                    if (pb != null) pb.IsIndeterminate = true;
                    SetStatus("Reprise de la recherche des doublons : " + _dupJob.CurrentPath);
                }
                else
                {
                    _dupJob.Pause(); _dupStopwatch.Stop(); SetDupPauseButtonState(true, true);
                    if (pb != null) pb.IsIndeterminate = false;
                    SetStatus("⏸ Recherche des doublons en pause.");
                }
            };
            var bDupStop = Ctrl<Button>("BtnDupStop");
            if (bDupStop != null) bDupStop.Click += delegate
            {
                if (_dupJob != null) _dupJob.Cancel();
                SetDupPauseButtonState(false, false);
                SetEnabled("BtnDupStop", false);
                SetStatus("Arrêt de la recherche de doublons en cours...");
            };

            var cmbDupPs = Ctrl<ComboBox>("CmbDupPageSize");
            if (cmbDupPs != null) cmbDupPs.SelectionChanged += delegate
            {
                var sel = cmbDupPs.SelectedItem as ComboBoxItem;
                if (sel != null && sel.Tag != null) { _dupPageSize = int.Parse(Convert.ToString(sel.Tag)); _dupPageIndex = 1; UpdateDuplicatesPage(); }
            };
            var bDupF = Ctrl<Button>("BtnDupFirst"); if (bDupF != null) bDupF.Click += delegate { if (_dupPageIndex != 1) { _dupPageIndex = 1; UpdateDuplicatesPage(); } };
            var bDupP = Ctrl<Button>("BtnDupPrev"); if (bDupP != null) bDupP.Click += delegate { if (_dupPageIndex > 1) { _dupPageIndex--; UpdateDuplicatesPage(); } };
            var bDupN = Ctrl<Button>("BtnDupNext"); if (bDupN != null) bDupN.Click += delegate { _dupPageIndex++; UpdateDuplicatesPage(); };
            var bDupL = Ctrl<Button>("BtnDupLast"); if (bDupL != null) bDupL.Click += delegate { _dupPageIndex = int.MaxValue; UpdateDuplicatesPage(); };

            var dupGrid = Ctrl<DataGrid>("DuplicatesGrid");
            if (dupGrid != null)
            {
                dupGrid.SelectionChanged += delegate { var row = dupGrid.SelectedItem as DuplicateDisplayRow; SetEnabled("BtnDupOpenSelected", row != null && !row.IsGroupHeader && !string.IsNullOrWhiteSpace(row.FullPath)); };
                dupGrid.MouseDoubleClick += delegate(object s, MouseButtonEventArgs e)
                {
                    if (!IsDataRowDoubleClick(e)) return;
                    var row = dupGrid.SelectedItem as DuplicateDisplayRow;
                    if (row == null) return;
                    if (row.IsGroupHeader && row.GroupRef != null) { row.GroupRef.IsExpanded = !row.GroupRef.IsExpanded; UpdateDuplicatesPage(); }
                    else if (!string.IsNullOrWhiteSpace(row.FullPath)) InvokeOpenFileSafe(row.FullPath);
                };
            }
            var bDupOpen = Ctrl<Button>("BtnDupOpenSelected");
            if (bDupOpen != null) bDupOpen.Click += delegate { var row = dupGrid != null ? dupGrid.SelectedItem as DuplicateDisplayRow : null; if (row != null && !row.IsGroupHeader) ShellHelper.OpenInExplorer(row.FullPath, false); };
            var bDupAuto = Ctrl<Button>("BtnDupAutoCheck");
            if (bDupAuto != null) bDupAuto.Click += delegate
            {
                if (_dupAllGroups == null) return;
                DuplicateEngine.SelectDuplicatesKeepFirst(_dupAllGroups);
                UpdateDuplicatesPage();
                SetStatus(DuplicateEngine.GetCheckedEntries(_dupAllGroups).Count + " doublon(s) coché(s) (1 exemplaire conservé par groupe).");
            };
            var bDupUn = Ctrl<Button>("BtnDupUncheckAll");
            if (bDupUn != null) bDupUn.Click += delegate { if (_dupAllGroups == null) return; DuplicateEngine.UncheckAll(_dupAllGroups); UpdateDuplicatesPage(); SetStatus("Toutes les cases ont été décochées."); };
            var bDupDel = Ctrl<Button>("BtnDupDeleteChecked");
            if (bDupDel != null) bDupDel.Click += delegate { DeleteCheckedDuplicates(); };
            var bDupDelCan = Ctrl<Button>("BtnDupDelCancel");
            if (bDupDelCan != null) bDupDelCan.Click += delegate
            {
                if (_dupDelCts != null && _isDupDeleting)
                {
                    try { _dupDelCts.Cancel(); } catch { }
                    SetText("LblDupProgressStage", _uiLanguage == "en" ? "Stopping deletion..." : "Arrêt de la suppression en cours...");
                }
            };
            var bDupCsv = Ctrl<Button>("BtnExportDupCsv");
            if (bDupCsv != null) bDupCsv.Click += delegate
            {
                if (_dupAllGroups == null || _dupAllGroups.Count == 0) return;
                var rows = new List<Dictionary<string, string>>();
                foreach (var g in _dupAllGroups)
                {
                    foreach (var e in g.Entries)
                    {
                        rows.Add(new Dictionary<string, string>
                        {
                            {"GroupeId", g.GroupId.ToString()}, {"Nom", g.Name}, {"Taille", FormatSize(g.FileSize)},
                            {"TailleOctets", g.FileSize.ToString()}, {"Modifie", e.ModifStr}, {"Chemin", e.FullPath}
                        });
                    }
                }
                ExportCsvFrench(rows, new string[] { "GroupeId","Nom","Taille","TailleOctets","Modifie","Chemin" }, "TreeGauge_Doublons_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
            };

            // Snapshots / Comparison events
            var bSnapSave = Ctrl<Button>("BtnSaveSnapshot");
            if (bSnapSave != null) bSnapSave.Click += delegate { SaveCurrentSnapshot(); };
            var bDiffRun = Ctrl<Button>("BtnRunDiff");
            if (bDiffRun != null) bDiffRun.Click += delegate { RunSnapshotDiff(); };
            var bSnapDel = Ctrl<Button>("BtnDeleteSnap");
            if (bSnapDel != null) bSnapDel.Click += delegate
            {
                var cmbA = Ctrl<ComboBox>("CmbSnapA");
                var itemA = cmbA != null ? cmbA.SelectedItem as SnapshotSelectorItem : null;
                if (itemA != null && !itemA.IsLive && !string.IsNullOrWhiteSpace(itemA.FilePath) && File.Exists(itemA.FilePath))
                {
                    if (MessageBox.Show("Supprimer définitivement le snapshot :\n" + itemA.Display + " ?", "Supprimer snapshot", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
                    {
                        _loadedSnapCache.Remove(itemA.FilePath);
                        File.Delete(itemA.FilePath);
                        RefreshSnapshotSelectors();
                        SetStatus("Snapshot supprimé.");
                    }
                }
            };
            RoutedEventHandler switchScope = delegate
            {
                bool isFiles = IsChecked("RbDiffModeFiles");
                var gf = Ctrl<UIElement>("DiffFoldersGrid"); if (gf != null) gf.Visibility = isFiles ? Visibility.Collapsed : Visibility.Visible;
                var gfi = Ctrl<UIElement>("DiffFilesGrid"); if (gfi != null) gfi.Visibility = isFiles ? Visibility.Visible : Visibility.Collapsed;
                _diffPageIndex = 1; UpdateDiffPage();
            };
            var rbDFo = Ctrl<RadioButton>("RbDiffModeFolders"); if (rbDFo != null) rbDFo.Click += switchScope;
            var rbDFi = Ctrl<RadioButton>("RbDiffModeFiles"); if (rbDFi != null) rbDFi.Click += switchScope;
            foreach (string cn in new string[] { "ChkDiffAdded","ChkDiffRemoved","ChkDiffModified","ChkDiffUnchanged" })
            {
                var c = Ctrl<CheckBox>(cn); if (c != null) c.Click += delegate { ApplyDiffFilters(); };
            }
            var txtDiffS = Ctrl<TextBox>("TxtDiffSearch"); if (txtDiffS != null) txtDiffS.TextChanged += delegate { ApplyDiffFilters(); };
            var cmbDiffPs = Ctrl<ComboBox>("CmbDiffPageSize");
            if (cmbDiffPs != null) cmbDiffPs.SelectionChanged += delegate
            {
                var sel = cmbDiffPs.SelectedItem as ComboBoxItem;
                if (sel != null && sel.Tag != null) { _diffPageSize = int.Parse(Convert.ToString(sel.Tag)); _diffPageIndex = 1; UpdateDiffPage(); }
            };
            var bDiF = Ctrl<Button>("BtnDiffFirst"); if (bDiF != null) bDiF.Click += delegate { if (_diffPageIndex != 1) { _diffPageIndex = 1; UpdateDiffPage(); } };
            var bDiP = Ctrl<Button>("BtnDiffPrev"); if (bDiP != null) bDiP.Click += delegate { if (_diffPageIndex > 1) { _diffPageIndex--; UpdateDiffPage(); } };
            var bDiN = Ctrl<Button>("BtnDiffNext"); if (bDiN != null) bDiN.Click += delegate { _diffPageIndex++; UpdateDiffPage(); };
            var bDiL = Ctrl<Button>("BtnDiffLast"); if (bDiL != null) bDiL.Click += delegate { _diffPageIndex = int.MaxValue; UpdateDiffPage(); };

            var dfGrid = Ctrl<DataGrid>("DiffFoldersGrid"); if (dfGrid != null) dfGrid.SelectionChanged += delegate { var r = dfGrid.SelectedItem as DiffFolderItem; SetEnabled("BtnDiffOpenExplorer", r != null && !string.IsNullOrWhiteSpace(r.TargetPath)); };
            var dfiGrid = Ctrl<DataGrid>("DiffFilesGrid");
            if (dfiGrid != null)
            {
                dfiGrid.SelectionChanged += delegate { var r = dfiGrid.SelectedItem as DiffFileItem; SetEnabled("BtnDiffOpenExplorer", r != null && !string.IsNullOrWhiteSpace(r.TargetPath)); };
                dfiGrid.MouseDoubleClick += delegate(object s, MouseButtonEventArgs e)
                {
                    if (!IsDataRowDoubleClick(e)) return;
                    var r = dfiGrid.SelectedItem as DiffFileItem;
                    if (r != null && !string.IsNullOrWhiteSpace(r.TargetPath)) InvokeOpenFileSafe(r.TargetPath);
                };
            }
            var bDiffExp = Ctrl<Button>("BtnDiffOpenExplorer");
            if (bDiffExp != null) bDiffExp.Click += delegate
            {
                bool isFiles = IsChecked("RbDiffModeFiles");
                string target = isFiles ? (dfiGrid != null && dfiGrid.SelectedItem is DiffFileItem ? ((DiffFileItem)dfiGrid.SelectedItem).TargetPath : "") : (dfGrid != null && dfGrid.SelectedItem is DiffFolderItem ? ((DiffFolderItem)dfGrid.SelectedItem).TargetPath : "");
                if (!string.IsNullOrWhiteSpace(target)) ShellHelper.OpenInExplorer(target, !isFiles);
            };
            var bDiffCsv = Ctrl<Button>("BtnExportDiffCsv");
            if (bDiffCsv != null) bDiffCsv.Click += delegate
            {
                if (_currentDiffResult == null) return;
                bool isFiles = IsChecked("RbDiffModeFiles");
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmm");
                if (isFiles && _diffFilteredFiles != null)
                {
                    var rows = _diffFilteredFiles.Select(r => new Dictionary<string, string>
                    {
                        {"Etat", r.StatusLabel}, {"Nom", r.Name}, {"CheminRelatif", r.RelativePath},
                        {"TailleA", r.SizeAStr}, {"TailleB", r.SizeBStr}, {"DeltaOctets", r.DeltaRawSize.ToString()},
                        {"ModifA", r.ModifAStr}, {"ModifB", r.ModifBStr}
                    }).ToList();
                    ExportCsvFrench(rows, new string[] { "Etat","Nom","CheminRelatif","TailleA","TailleB","DeltaOctets","ModifA","ModifB" }, "TreeGauge_Diff_Fichiers_" + stamp + ".csv");
                }
                else if (_diffFilteredFolders != null)
                {
                    var rows = _diffFilteredFolders.Select(r => new Dictionary<string, string>
                    {
                        {"Etat", r.StatusLabel}, {"DossierRelatif", r.DisplayPath}, {"TailleA", r.SizeAStr},
                        {"TailleB", r.SizeBStr}, {"DeltaOctets", r.DeltaRawSize.ToString()}, {"PctVariation", r.DeltaPctStr}, {"DeltaFichiers", r.DeltaFiles.ToString()}
                    }).ToList();
                    ExportCsvFrench(rows, new string[] { "Etat","DossierRelatif","TailleA","TailleB","DeltaOctets","PctVariation","DeltaFichiers" }, "TreeGauge_Diff_Dossiers_" + stamp + ".csv");
                }
            };

            // Global Search & Integrity Banner
            var bDism = Ctrl<Button>("BtnDismissIntegrityBanner");
            if (bDism != null) bDism.Click += delegate { var bn = Ctrl<UIElement>("IntegrityWarningBanner"); if (bn != null) bn.Visibility = Visibility.Collapsed; };
            var bGs = Ctrl<Button>("BtnGlobalSearch");
            if (bGs != null) bGs.Click += delegate
            {
                var p = Ctrl<UIElement>("GlobalSearchPanel");
                if (p != null && p.Visibility == Visibility.Visible) HideGlobalSearchPanel();
                else ShowGlobalSearchPanel();
            };
            var bGsClose = Ctrl<Button>("BtnGlobalSearchClose"); if (bGsClose != null) bGsClose.Click += delegate { HideGlobalSearchPanel(); };
            var bGsRun = Ctrl<Button>("BtnGlobalSearchRun"); if (bGsRun != null) bGsRun.Click += delegate { InvokeGlobalSearch(); };
            var txtGs = Ctrl<TextBox>("TxtGlobalSearch"); if (txtGs != null) txtGs.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; InvokeGlobalSearch(); } };
            var txtGsOwn = Ctrl<TextBox>("TxtGlobalSearchOwner"); if (txtGsOwn != null) txtGsOwn.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; InvokeGlobalSearch(); } };
            foreach (string cn in new string[] { "CmbGlobalSearchType","CmbGlobalSearchMinSize","CmbGlobalSearchMinAge" })
            {
                var cb = Ctrl<ComboBox>(cn);
                if (cb != null) cb.SelectionChanged += delegate { var p = Ctrl<UIElement>("GlobalSearchPanel"); if (p != null && p.Visibility == Visibility.Visible) InvokeGlobalSearch(); };
            }
            var chkGsAll = Ctrl<CheckBox>("ChkGlobalSearchAllScan"); if (chkGsAll != null) chkGsAll.Click += delegate { InvokeGlobalSearch(); };
            var bGsCsv = Ctrl<Button>("BtnGlobalSearchExportCsv");
            if (bGsCsv != null) bGsCsv.Click += delegate
            {
                if (_lastGlobalSearchRows.Count == 0) return;
                var rows = _lastGlobalSearchRows.Select(r => new Dictionary<string, string>
                {
                    {"Type", r.TypeLabel}, {"Nom", r.Name}, {"Taille", r.SizeStr}, {"TailleOctets", r.RawSize.ToString()},
                    {"Modifie", r.ModifStr}, {"Proprietaire", r.Owner}, {"Emplacement", r.Location}, {"CheminComplet", r.FullPath}
                }).ToList();
                ExportCsvFrench(rows, new string[] { "Type","Nom","Taille","TailleOctets","Modifie","Proprietaire","Emplacement","CheminComplet" }, "TreeGauge_Search_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
            };
            var gsGrid = Ctrl<DataGrid>("GlobalSearchGrid");
            if (gsGrid != null) gsGrid.MouseDoubleClick += delegate(object s, MouseButtonEventArgs e)
            {
                if (!IsDataRowDoubleClick(e)) return;
                var it = gsGrid.SelectedItem as GlobalSearchRow;
                if (it == null) return;
                if (it.IsDir && it.Node != null) { SelectFolderNode(it.Node, true, true, true); HideGlobalSearchPanel(); }
                else if (!it.IsDir && !string.IsNullOrWhiteSpace(it.FullPath)) InvokeOpenFileSafe(it.FullPath);
            };
        }

        // Anomalies & Santé / Propreté helpers
        internal void RenderHealthSubTab(FolderNode node)
        {
            var hg = Ctrl<DataGrid>("HealthGrid");
            if (node == null)
            {
                if (hg != null) hg.ItemsSource = null;
                SetText("LblHealthGlobalScore", "— / 100");
                SetText("LblHealthReclaimable", "0 o");
                SetText("LblHealthCriticalDirs", "0");
                SetText("LblHealthBreakdown", "—");
                SetEnabled("BtnExportHealthCsv", false);
                SetEnabled("BtnHealthOpenExplorer", false);
                return;
            }

            string key = node.FullPath + "|" + node.TotalFilesCount + "|" + node.TotalFoldersCount + "|" + node.RawSize + "|" + _healthColdYears + "|" + (_dupAllGroups != null ? _dupAllGroups.Count : 0);
            if (_cachedHealthKey == key && _cachedHealthResult != null)
            {
                ApplyHealthUi(_cachedHealthResult);
                return;
            }

            var dupSnapshot = _dupAllGroups;
            int yrs = _healthColdYears;
            Task.Run(delegate
            {
                var hRes = FolderHealthEngine.Analyze(node, yrs, dupSnapshot);
                MainWindow.Dispatcher.BeginInvoke(new Action(delegate
                {
                    _cachedHealthKey = key;
                    _cachedHealthResult = hRes;
                    if (!object.ReferenceEquals(_activeNode, node)) return;
                    ApplyHealthUi(hRes);
                }));
            });
        }

        private void ApplyHealthUi(FolderHealthReportResult hRes)
        {
            var hg = Ctrl<DataGrid>("HealthGrid");
            if (hRes == null)
            {
                if (hg != null) hg.ItemsSource = null;
                return;
            }
            SetText("LblHealthGlobalScore", hRes.GlobalHealthScore + " / 100 (" + hRes.GlobalGrade + ")");
            SetText("LblHealthReclaimable", FormatSize(hRes.TotalReclaimableBytes));
            SetText("LblHealthCriticalDirs", hRes.CriticalFoldersCount.ToString("N0"));
            SetText("LblHealthBreakdown",
                FormatSize(hRes.TotalColdBytes) + " froid  •  " +
                FormatSize(hRes.TotalDupWasteBytes) + " doublons  •  " +
                hRes.TotalAnomalies.ToString("N0") + " anom.");
            if (hg != null) hg.ItemsSource = hRes.Folders;
            SetEnabled("BtnExportHealthCsv", hRes.Folders != null && hRes.Folders.Count > 0);
            SetEnabled("BtnHealthOpenExplorer", false);
        }

        internal void ExportHealthScoreCsv()
        {
            if (_cachedHealthResult == null || _cachedHealthResult.Folders == null || _cachedHealthResult.Folders.Count == 0) return;
            var rows = _cachedHealthResult.Folders.Select(h => new Dictionary<string, string>
            {
                {"Score", h.HealthScore.ToString()},
                {"Note", h.Grade},
                {"Etat", h.GradeLabel},
                {"DossierRelatif", h.RelativePath},
                {"GainPotentiel", h.ReclaimableStr},
                {"GainPotentielOctets", h.ReclaimableBytes.ToString()},
                {"TailleTotale", h.TotalSizeStr},
                {"DonneesFroides", h.ColdStr},
                {"Doublons", h.DupWasteStr},
                {"Anomalies", h.AnomaliesCount.ToString()},
                {"ActionRecommandee", h.TopActionHint},
                {"CheminComplet", h.FullPath}
            }).ToList();
            ExportCsvFrench(rows, new string[]
            {
                "Score","Note","Etat","DossierRelatif","GainPotentiel","GainPotentielOctets",
                "TailleTotale","DonneesFroides","Doublons","Anomalies","ActionRecommandee","CheminComplet"
            }, "TreeGauge_Sante_Proprete_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
        }

        internal void UpdateAnomaliesPage()
        {
            SetEnabled("BtnExportAnomAi", _anomaliesAllRows != null && _anomaliesAllRows.Count > 0);
            bool isHealthTab = string.Equals(_anomActiveCategory, "Health", StringComparison.OrdinalIgnoreCase);
            bool isAccessTab = string.Equals(_anomActiveCategory, "AccessDenied", StringComparison.OrdinalIgnoreCase);

            var pnlHealth = Ctrl<UIElement>("PanelAnomHealth");
            if (pnlHealth != null) pnlHealth.Visibility = isHealthTab ? Visibility.Visible : Visibility.Collapsed;
            var brdAct = Ctrl<UIElement>("BrdAnomActionsBar");
            if (brdAct != null) brdAct.Visibility = isHealthTab ? Visibility.Collapsed : Visibility.Visible;
            var brdPager = Ctrl<UIElement>("BrdAnomPagerBar");
            if (brdPager != null) brdPager.Visibility = isHealthTab ? Visibility.Collapsed : Visibility.Visible;
            var dg = Ctrl<DataGrid>("AnomaliesGrid");
            if (dg != null) dg.Visibility = isHealthTab ? Visibility.Collapsed : Visibility.Visible;
            var accBar = Ctrl<UIElement>("BrdAnomAccessDeniedBar");
            if (accBar != null) accBar.Visibility = isAccessTab ? Visibility.Visible : Visibility.Collapsed;

            if (isHealthTab)
            {
                RenderHealthSubTab(_activeNode);
                return;
            }
            if (_anomaliesFiltered == null || _anomaliesFiltered.Count == 0)
            {
                if (dg != null) dg.ItemsSource = null;
                SetText("LblAnomPageInfo", "Page 1 / 1 (0 anomalies)");
                SetEnabled("BtnAnomFirst", false); SetEnabled("BtnAnomPrev", false);
                SetEnabled("BtnAnomNext", false); SetEnabled("BtnAnomLast", false);
                SetEnabled("BtnAnomOpenExplorer", false); SetEnabled("BtnExportAnomCsv", false); SetEnabled("BtnAnomDeleteChecked", false);
                var chk = Ctrl<CheckBox>("ChkAnomSelectAll"); if (chk != null) chk.IsChecked = false;
                UpdateFileListSelectionSummary("AnomaliesGrid");
                return;
            }
            int total = _anomaliesFiltered.Count;
            int totalPages = _anomPageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(total / (double)_anomPageSize));
            if (_anomPageIndex > totalPages) _anomPageIndex = totalPages;
            if (_anomPageIndex < 1) _anomPageIndex = 1;
            if (dg != null) dg.ItemsSource = AnomaliesEngine.GetPage(_anomaliesFiltered, _anomPageIndex, _anomPageSize);
            SetText("LblAnomPageInfo", "Page " + _anomPageIndex + " / " + totalPages + " (" + total + " anomalies)");
            SetEnabled("BtnAnomFirst", _anomPageIndex > 1); SetEnabled("BtnAnomPrev", _anomPageIndex > 1);
            SetEnabled("BtnAnomNext", _anomPageIndex < totalPages); SetEnabled("BtnAnomLast", _anomPageIndex < totalPages);
            SetEnabled("BtnExportAnomCsv", true);
            SetEnabled("BtnAnomDeleteChecked", !isAccessTab);
            SetEnabled("BtnAnomOpenExplorer", false);
            UpdateFileListSelectionSummary("AnomaliesGrid");
        }

        internal void ApplyAnomaliesFilter()
        {
            if (_anomaliesAllRows == null) { _anomaliesFiltered = null; UpdateAnomaliesPage(); return; }
            string cat = string.IsNullOrEmpty(_anomActiveCategory) ? "EmptyFolder" : _anomActiveCategory;
            _anomaliesFiltered = AnomaliesEngine.FilterByCategory(_anomaliesAllRows, cat);
            _anomPageIndex = 1;
            var chk = Ctrl<CheckBox>("ChkAnomSelectAll"); if (chk != null) chk.IsChecked = false;
            UpdateAnomaliesPage();
        }

        internal void UpdateAnomaliesCategoryLabels(AnomaliesReportResult res)
        {
            int lng = res != null ? res.LongPathCount : 0;
            int emp = res != null ? res.EmptyFolderCount : 0;
            int zer = res != null ? res.EmptyFileCount : 0;
            int tmp = res != null ? res.TempFileCount : 0;
            int acc = res != null ? res.AccessDeniedCount : 0;
            bool isEn = (_uiLanguage == "en");

            SetTabHeader("TabAnomHealth",       isEn ? "🩺 Health & Priorities" : "🩺 Santé & Priorités");
            SetTabHeader("TabAnomEmptyFolders", (isEn ? "📁 Empty folders (" : "📁 Dossiers vides (") + emp.ToString("N0") + ")");
            SetTabHeader("TabAnomEmptyFiles",   (isEn ? "📄 Empty files (" : "📄 Fichiers vides (") + zer.ToString("N0") + ")");
            SetTabHeader("TabAnomTempFiles",    (isEn ? "🧹 Temp & Office (" : "🧹 Temporaires & Office (") + tmp.ToString("N0") + ")");
            SetTabHeader("TabAnomLongPaths",    (isEn ? "📏 Paths > 255 chars (" : "📏 Chemins > 255 car. (") + lng.ToString("N0") + ")");
            SetTabHeader("TabAnomAccessDenied", (isEn ? "🔒 Access denied (" : "🔒 Accès refusé (") + acc.ToString("N0") + ")");

            var bScan = Ctrl<Button>("BtnAnomScanFileAccess");
            if (bScan != null && !_isAnomFileAccessScanning)
                bScan.Content = isEn ? "🔍 Check file permissions too" : "🔍 Vérifier aussi les fichiers";
            var bRep = Ctrl<Button>("BtnExportAccessDeniedReport");
            if (bRep != null)
                bRep.Content = isEn ? "📄 Access Denied Report (HTML + CSV)" : "📄 Rapport Accès refusé (HTML + CSV)";
            SetText("LblAnomAccessDeniedInfo", isEn
                ? "🔒 Folders and files visible in the tree but not accessed (insufficient permissions). The actual contents of denied folders are not included in totals."
                : "🔒 Dossiers et fichiers visibles dans l'arborescence mais non accédés (droits insuffisants). Le contenu réel des dossiers refusés n'est pas mesuré dans les totaux.");
        }

        private void SetTabHeader(string name, string txt) { var t = Ctrl<TabItem>(name); if (t != null) t.Header = txt; }

        internal void RunAnomaliesFileAccessScan()
        {
            if (_isAnomFileAccessScanning) return;
            var node = _activeNode;
            if (node == null) return;
            bool isEn = (_uiLanguage == "en");
            if (node.FullPath != null && node.FullPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(
                    isEn ? "SharePoint folder permissions (HTTP 403) are already collected during the scan." : "Les refus d'accès SharePoint (HTTP 403) sont déjà collectés lors de l'analyse.",
                    "TreeGauge", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _isAnomFileAccessScanning = true;
            SetEnabled("BtnAnomScanFileAccess", false);
            var bScan = Ctrl<Button>("BtnAnomScanFileAccess");
            if (bScan != null) bScan.Content = isEn ? "⏳ Checking..." : "⏳ Vérification...";
            SetStatus(isEn ? "Checking file read permissions..." : "Vérification des droits de lecture sur les fichiers...");

            Task.Run(delegate
            {
                int deniedFiles = AnomaliesEngine.ScanFilesReadAccessDenied(node, CancellationToken.None, delegate(int done, int tot)
                {
                    MainWindow.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        SetStatus((isEn ? "Checking file permissions: " : "Contrôle droits fichiers : ") + done.ToString("N0") + " / " + tot.ToString("N0"));
                    }));
                });
                var updated = AnomaliesEngine.BuildAnomalies(node);
                MainWindow.Dispatcher.BeginInvoke(new Action(delegate
                {
                    _isAnomFileAccessScanning = false;
                    SetEnabled("BtnAnomScanFileAccess", true);
                    _cachedAnomResult = updated;
                    _cachedAnomKey = node.FullPath + "|" + node.TotalFilesCount + "|" + node.TotalFoldersCount + "|" + node.RawSize;
                    if (object.ReferenceEquals(_activeNode, node))
                    {
                        _anomaliesAllRows = updated.Items;
                        UpdateAnomaliesCategoryLabels(updated);
                        ApplyAnomaliesFilter();
                    }
                    else
                    {
                        UpdateAnomaliesCategoryLabels(updated);
                    }
                    SetStatus(isEn
                        ? ("Permission check done: " + updated.AccessDeniedFolderCount + " denied folder(s), " + deniedFiles + " denied file(s).")
                        : ("Contrôle des droits terminé : " + updated.AccessDeniedFolderCount + " dossier(s) et " + deniedFiles + " fichier(s) en accès refusé."));
                }));
            });
        }

        internal void ExportAccessDeniedAnomalyReport()
        {
            bool isEn = (_uiLanguage == "en");
            var res = _cachedAnomResult;
            if (res == null && _activeNode != null) res = AnomaliesEngine.BuildAnomalies(_activeNode);
            if (res == null)
            {
                MessageBox.Show(isEn ? "Run a scan first." : "Lancez d'abord une analyse.", "TreeGauge", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmm");
            bool autoSaved;
            string htmlPath = ResolveExportFilePath("TreeGauge_Acces_Refuses_" + stamp + ".html", "Rapport HTML (*.html)|*.html", out autoSaved);
            if (string.IsNullOrWhiteSpace(htmlPath)) return;

            string dir = Path.GetDirectoryName(htmlPath);
            string stem = Path.GetFileNameWithoutExtension(htmlPath);
            string csvPath = Path.Combine(dir, stem + ".csv");
            string rootPath = _activeNode != null ? _activeNode.FullPath : "";

            try
            {
                int count = AnomaliesEngine.ExportAccessDeniedReport(res, rootPath, csvPath, htmlPath);
                SetStatus((isEn ? "Access Denied report generated: " : "Rapport Accès refusé généré : ") + count + " élément(s) — " + htmlPath);
                if (_openHtmlAfterExport && File.Exists(htmlPath))
                {
                    try { Process.Start(new ProcessStartInfo { FileName = htmlPath, UseShellExecute = true }); } catch { }
                }
                MessageBox.Show(
                    (isEn ? "Access Denied anomaly report generated:\n\n• HTML: " : "Rapport d'anomalies (Accès refusé / droits insuffisants) généré :\n\n• HTML : ") + htmlPath +
                    "\n• CSV : " + csvPath +
                    (isEn ? ("\n\nItems listed: " + count + " (" + res.AccessDeniedFolderCount + " folder(s), " + res.AccessDeniedFileCount + " file(s)).")
                          : ("\n\nÉléments recensés : " + count + " (" + res.AccessDeniedFolderCount + " dossier(s), " + res.AccessDeniedFileCount + " fichier(s)).")),
                    "TreeGauge 1.0.0", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show((isEn ? "Report export error: " : "Erreur lors de la génération du rapport : ") + ex.Message, "TreeGauge", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        internal void RenderAnomaliesTab(FolderNode node)
        {
            if (node == null) { _anomaliesAllRows = null; _anomaliesFiltered = null; UpdateAnomaliesCategoryLabels(null); UpdateAnomaliesPage(); return; }
            string key = node.FullPath + "|" + node.TotalFilesCount + "|" + node.TotalFoldersCount + "|" + node.RawSize;
            Action<AnomaliesReportResult> applyAnomUi = delegate(AnomaliesReportResult res)
            {
                _cachedAnomResult = res;
                _cachedAnomKey = key;
                if (!object.ReferenceEquals(_activeNode, node)) return;
                _anomaliesAllRows = res != null ? res.Items : null;
                UpdateAnomaliesCategoryLabels(res);
                ApplyAnomaliesFilter();
            };
            if (_cachedAnomKey == key && _cachedAnomResult != null)
            {
                applyAnomUi(_cachedAnomResult);
                return;
            }
            RunTabComputeAsync<AnomaliesReportResult>(
                "Anomalies",
                GetTabFriendlyLabel("Anomalies"),
                key,
                node.Name,
                false,
                node.TotalFilesCount,
                delegate { return AnomaliesEngine.BuildAnomalies(node); },
                applyAnomUi,
                null);
        }

        internal void InvokeSendAnomaliesToRecycleBin(List<AnomalyItem> items)
        {
            if (items == null || items.Count == 0) { MessageBox.Show("Cochez au moins une anomalie à supprimer.", "TreeGauge", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            long tot = items.Sum(x => x.RawSize);
            var conf = ConfirmTreeGaugeDeletion(items.Select(x => x.FullPath).ToArray(), items.Count + " anomalie(s) (" + FormatSize(tot) + ")", "Anomalies");
            if (!conf.Confirmed) return;
            var rem = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int del = 0, err = 0;
            foreach (var it in items)
            {
                string delErr;
                if (it.IsDir && Directory.Exists(it.FullPath))
                {
                    if (SafeDeleteToRecycleBin(it.FullPath, true, out delErr))
                    {
                        WriteDeleteAuditEntry(it.FullPath, it.RawSize, true, conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille", "Anomalies", "OK");
                        del++;
                    }
                    else
                    {
                        WriteDeleteAuditEntry(it.FullPath, it.RawSize, true, conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille", "Anomalies", "ERREUR: " + (delErr ?? ""));
                        err++;
                    }
                }
                else if (!it.IsDir && File.Exists(it.FullPath))
                {
                    if (SafeDeleteToRecycleBin(it.FullPath, false, out delErr))
                    {
                        rem.Add(it.FullPath);
                        WriteDeleteAuditEntry(it.FullPath, it.RawSize, false, conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille", "Anomalies", "OK");
                        del++;
                    }
                    else
                    {
                        WriteDeleteAuditEntry(it.FullPath, it.RawSize, false, conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille", "Anomalies", "ERREUR: " + (delErr ?? ""));
                        err++;
                    }
                }
            }
            if (rem.Count > 0 && _activeNode != null) ArchiveActionEngine.RemovePathsFromTree(GetRootOfNode(_activeNode), rem);
            InvalidateAnalysisCaches();
            if (_activeNode != null) { UpdateSummaryBar(_activeNode); RenderAnomaliesTab(_activeNode); }
            SetStatus("Anomalies : " + del + " élément(s) supprimé(s) (" + err + " erreur(s)).");
        }

        // Duplicates helpers
        private void BrowseIntoTextBox(string txtName, string chkName)
        {
            string cur = GetTbText(txtName);
            string picked = PickModernFolder(MainWindow,
                _uiLanguage == "en" ? "Select a folder" : "Sélectionner un dossier",
                cur);
            if (!string.IsNullOrWhiteSpace(picked))
            {
                SetTb(txtName, picked);
                var chk = Ctrl<CheckBox>(chkName); if (chk != null) chk.IsChecked = true;
            }
        }

        internal void UpdateDupSummaryLabel()
        {
            if (_dupAllGroups == null || _dupAllGroups.Count == 0) { SetText("LblDupSummary", "0 groupe trouvé — Critère : Nom + Taille + Date de modification"); return; }
            int totalFiles = 0; long wasted = 0;
            foreach (var g in _dupAllGroups) { totalFiles += g.Entries.Count; wasted += g.FileSize * (g.Entries.Count - 1); }
            SetText("LblDupSummary", _dupAllGroups.Count + " groupes (" + totalFiles + " fichiers) — Espace récupérable : " + FormatSize(wasted));
        }

        internal void RemoveDupPathsFromMemory(HashSet<string> deletedPaths)
        {
            if (_dupAllGroups == null || deletedPaths == null || deletedPaths.Count == 0) return;
            var rem = new List<DuplicateGroup>();
            foreach (var g in _dupAllGroups)
            {
                var kept = g.Entries.Where(e => !deletedPaths.Contains(e.FullPath)).ToList();
                if (kept.Count >= 2) { g.Entries = kept; rem.Add(g); }
            }
            _dupAllGroups = rem;
            UpdateDuplicatesPage();
            UpdateDupSummaryLabel();
        }

        internal void SetDupPauseButtonState(bool isPaused, bool isEnabled)
        {
            var icon = Ctrl<System.Windows.Shapes.Path>("IconDupPauseResume");
            if (icon != null)
            {
                icon.Data = Geometry.Parse(isPaused ? "M 4,2.5 L 15,9 L 4,15.5 Z" : "M 4,3 H 7.5 V 15 H 4 Z M 10.5,3 H 14 V 15 H 10.5 Z");
                icon.Margin = isPaused ? new Thickness(2, 0, 0, 0) : new Thickness(0);
            }
            var btn = Ctrl<Button>("BtnDupPauseResume");
            if (btn != null) { btn.ToolTip = isPaused ? "Reprendre la recherche de doublons" : "Mettre la recherche de doublons en pause"; btn.IsEnabled = isEnabled; }
        }

        internal void ClearDuplicatesResultsUi()
        {
            _dupAllGroups = null; _dupPageIndex = 1;
            var dg = Ctrl<DataGrid>("DuplicatesGrid"); if (dg != null) dg.ItemsSource = null;
            SetText("LblDupPageInfo", "Page 1 / 1 (0 groupes)");
            foreach (string cn in new string[] { "BtnDupFirst","BtnDupPrev","BtnDupNext","BtnDupLast","BtnDupAutoCheck","BtnDupUncheckAll","BtnDupDeleteChecked","BtnDupOpenSelected","BtnExportDupCsv" })
                SetEnabled(cn, false);
        }

        internal void ResetDupRunUi()
        {
            SetEnabled("BtnRunDup", true); SetEnabled("BtnDupRefresh", true);
            SetDupPauseButtonState(false, false); SetEnabled("BtnDupStop", false);
            var dp = Ctrl<UIElement>("DupProgressPanel"); if (dp != null) dp.Visibility = Visibility.Collapsed;
            var pb = Ctrl<ProgressBar>("ScanProgressBar"); if (pb != null) { pb.IsIndeterminate = false; pb.Value = 0; }
        }

        internal void UpdateDuplicatesPage()
        {
            var dg = Ctrl<DataGrid>("DuplicatesGrid");
            if (_dupAllGroups == null || _dupAllGroups.Count == 0) { ClearDuplicatesResultsUi(); return; }
            int totalGroups = _dupAllGroups.Count;
            int totalFiles = _dupAllGroups.Sum(g => g.Entries.Count);
            int totalPages = _dupPageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(totalGroups / (double)_dupPageSize));
            if (_dupPageIndex > totalPages) _dupPageIndex = totalPages;
            if (_dupPageIndex < 1) _dupPageIndex = 1;
            if (dg != null) dg.ItemsSource = DuplicateEngine.BuildDisplayPage(_dupAllGroups, _dupPageIndex, _dupPageSize);
            SetText("LblDupPageInfo", "Page " + _dupPageIndex + " / " + totalPages + " (" + totalGroups + " groupes | " + totalFiles + " fichiers)");
            SetEnabled("BtnDupFirst", _dupPageIndex > 1); SetEnabled("BtnDupPrev", _dupPageIndex > 1);
            SetEnabled("BtnDupNext", _dupPageIndex < totalPages); SetEnabled("BtnDupLast", _dupPageIndex < totalPages);
            SetEnabled("BtnDupAutoCheck", true); SetEnabled("BtnDupUncheckAll", true);
            SetEnabled("BtnDupDeleteChecked", true); SetEnabled("BtnExportDupCsv", true);
            SetEnabled("BtnDupOpenSelected", false);
        }

        private void BrowseSharePointIntoDupTextBox(string txtName, string chkName)
        {
            string cur = GetTbText(txtName);
            var pick = PromptSharePointDialog(cur, true);
            if (pick == null) return;
            string chosenPath = pick.Mode == "OneDrive" ? pick.LocalPath : pick.DisplayUrl;
            if (!string.IsNullOrWhiteSpace(chosenPath))
            {
                SetTb(txtName, chosenPath);
                var chk = Ctrl<CheckBox>(chkName); if (chk != null) chk.IsChecked = true;
                SetStatus("SharePoint sélectionné pour la recherche de doublons : " + chosenPath);
            }
        }

        private static string NormalizeNodeLookupPath(string p)
        {
            if (string.IsNullOrWhiteSpace(p)) return "";
            string s = p.Trim().TrimEnd('/', '\\');
            if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var pi = SharePointHelper.ParseSharePointBrowserUrl(s);
                    if (pi != null && pi.IsValid && !string.IsNullOrWhiteSpace(pi.SiteUrl))
                    {
                        Uri su;
                        if (Uri.TryCreate(pi.SiteUrl, UriKind.Absolute, out su))
                        {
                            string canon = su.GetLeftPart(UriPartial.Authority).TrimEnd('/') + "/" + (pi.TargetFolderServerRelativePath ?? "").TrimStart('/');
                            return Uri.UnescapeDataString(canon).TrimEnd('/');
                        }
                    }
                }
                catch { }
                try { s = Uri.UnescapeDataString(s); } catch { }
            }
            return s;
        }

        internal FolderNode FindScannedNodeByPath(string rawPath)
        {
            string norm = NormalizeNodeLookupPath(rawPath);
            if (string.IsNullOrEmpty(norm)) return null;
            if (_activeNode != null && !string.IsNullOrWhiteSpace(_activeNode.FullPath) &&
                string.Equals(NormalizeNodeLookupPath(_activeNode.FullPath), norm, StringComparison.OrdinalIgnoreCase))
                return _activeNode;

            var stack = new Stack<FolderNode>();
            for (int i = 0; i < _rootNodes.Count; i++)
            {
                if (_rootNodes[i] != null) stack.Push(_rootNodes[i]);
            }
            while (stack.Count > 0)
            {
                var cur = stack.Pop();
                if (cur == null) continue;
                if (!string.IsNullOrWhiteSpace(cur.FullPath) &&
                    string.Equals(NormalizeNodeLookupPath(cur.FullPath), norm, StringComparison.OrdinalIgnoreCase))
                    return cur;
                if (!cur.IsVirtualFilesNode && cur.SubFolders != null)
                {
                    for (int i = 0; i < cur.SubFolders.Count; i++)
                    {
                        var sub = cur.SubFolders[i];
                        if (sub != null && !sub.IsVirtualFilesNode) stack.Push(sub);
                    }
                }
            }
            return null;
        }

        internal void StartDuplicatesSearch(bool clearPreviousFirst)
        {
            if (_isDupDeleting)
            {
                MessageBox.Show(
                    _uiLanguage == "en" ? "A duplicate deletion is currently running. Wait or stop it first." : "Une suppression de doublons est déjà en cours. Patientez ou arrêtez-la d'abord.",
                    "TreeGauge — Doublons", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (_dupJob != null && _dupJob.TaskHandle != null && !_dupJob.TaskHandle.IsCompleted) return;
            if (clearPreviousFirst) ClearDuplicatesResultsUi();
            var rawPaths = new List<string>();
            var pairs = new Tuple<string, string>[] { Tuple.Create("ChkDupDir1","TxtDup1"), Tuple.Create("ChkDupDir2","TxtDup2"), Tuple.Create("ChkDupDir3","TxtDup3") };
            foreach (var pr in pairs)
            {
                if (IsChecked(pr.Item1))
                {
                    string v = GetTbText(pr.Item2).Trim().Trim('"');
                    if (!string.IsNullOrWhiteSpace(v)) rawPaths.Add(v);
                }
            }
            if (rawPaths.Count == 0) { MessageBox.Show("Veuillez cocher et renseigner au moins un dossier à analyser.", "TreeGauge", MessageBoxButton.OK, MessageBoxImage.Information); return; }

            var localPaths = new List<string>();
            var memNodes = new List<FolderNode>();
            var liveSpTargets = new List<SharePointDupTarget>();
            foreach (var p in rawPaths)
            {
                if (p.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    var node = FindScannedNodeByPath(p);
                    if (node != null)
                    {
                        memNodes.Add(node);
                    }
                    else
                    {
                        if (TreeGaugePolicy.IsSharePointDisabled)
                        {
                            MessageBox.Show("L'analyse SharePoint est désactivée par la stratégie centrale GPO (HKLM\\SOFTWARE\\Policies\\TreeGauge).", "TreeGauge 1.0.0 — Sécurité", MessageBoxButton.OK, MessageBoxImage.Warning);
                            return;
                        }
                        var pi = SharePointHelper.ParseSharePointBrowserUrl(p);
                        if (pi == null || !pi.IsValid)
                        {
                            MessageBox.Show("URL SharePoint invalide :\n" + p, "TreeGauge — Doublons SharePoint", MessageBoxButton.OK, MessageBoxImage.Warning);
                            return;
                        }
                        string ck = (!string.IsNullOrWhiteSpace(_cachedSpRestCookie) && string.Equals(_cachedSpRestHost, pi.HostName, StringComparison.OrdinalIgnoreCase))
                            ? _cachedSpRestCookie
                            : "";
                        if (string.IsNullOrWhiteSpace(ck))
                        {
                            ck = ShowSharePointInteractiveLoginDialog(pi.SiteUrl);
                            if (string.IsNullOrWhiteSpace(ck))
                            {
                                MessageBox.Show("Authentification SharePoint annulée ou non capturée pour :\n" + pi.SiteUrl + "\n\nCliquez sur l'icône nuage ☁ à droite du champ pour ouvrir la fenêtre SharePoint.", "TreeGauge — Doublons SharePoint", MessageBoxButton.OK, MessageBoxImage.Information);
                                return;
                            }
                            _cachedSpRestCookie = ck;
                            _cachedSpRestHost = pi.HostName;
                        }
                        liveSpTargets.Add(new SharePointDupTarget
                        {
                            UrlInfo = pi,
                            CookieHeader = ck,
                            ExcludedRules = GetExcludedRulesList()
                        });
                    }
                }
                else if (Directory.Exists(p))
                {
                    localPaths.Add(p);
                }
                else
                {
                    MessageBox.Show("Dossier introuvable : " + p, "TreeGauge", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }

            ClearDuplicatesResultsUi();
            SetEnabled("BtnRunDup", false); SetEnabled("BtnDupRefresh", false);
            SetDupPauseButtonState(false, true); SetEnabled("BtnDupStop", true);
            bool hasSp = (memNodes.Count > 0 || liveSpTargets.Count > 0);
            bool useSha = IsChecked("ChkDupSha256");
            if (hasSp && useSha)
            {
                useSha = false;
                MessageBox.Show(
                    "L'option « Contenu réel (SHA-256) » nécessite un accès direct aux octets sur disque.\n\n" +
                    "Pour une analyse SharePoint REST, TreeGauge exécute la détection sur Nom + Taille exacte (indépendamment des dates d'upload SharePoint).\n\n" +
                    "Astuce : pour comparer le contenu binaire SHA-256 sur SharePoint, sélectionnez votre bibliothèque via le mode « OneDrive / SharePoint synchronisé ».",
                    "TreeGauge — Doublons SharePoint", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            SetText("LblDupSummary", useSha
                ? "Pré-analyse rapide & calcul SHA-256 en cours..."
                : (hasSp ? "Analyse des doublons SharePoint en cours (Nom + Taille exacte)..." : "Analyse multi-thread en cours..."));
            var spb = Ctrl<ProgressBar>("ScanProgressBar"); if (spb != null) { spb.Visibility = Visibility.Visible; spb.IsIndeterminate = true; }
            var dp = Ctrl<UIElement>("DupProgressPanel");
            if (dp != null)
            {
                dp.Visibility = Visibility.Visible;
                var btnCanDel = Ctrl<UIElement>("BtnDupDelCancel"); if (btnCanDel != null) btnCanDel.Visibility = Visibility.Collapsed;
                var dpb = Ctrl<ProgressBar>("DupProgressBar"); if (dpb != null) { dpb.IsIndeterminate = true; dpb.Value = 0; }
                SetText("LblDupProgressPct", useSha ? "Étape 1/3" : "...");
                SetText("LblDupProgressStage", useSha
                    ? "Étape 1/3 — Inventaire rapide des candidats potentiels..."
                    : (hasSp ? "Analyse SharePoint (Nom + Taille exacte)..." : "Analyse rapide (Nom + Taille + Date)..."));
                SetText("LblDupProgressDetail", liveSpTargets.Count > 0
                    ? "Scan en direct de la bibliothèque SharePoint via API REST..."
                    : (memNodes.Count > 0 ? "Analyse instantanée de l'arborescence SharePoint..." : "Démarrage du scan multi-thread..."));
            }
            SetStatus(useSha
                ? "Recherche des doublons en cours (Contenu réel SHA-256)..."
                : (hasSp ? "Recherche des doublons SharePoint en cours (Nom + Taille exacte)..." : "Recherche des doublons en cours (Nom + Taille + Date)..."));
            SetText("LblScanMetrics", "Doublons : démarrage...");

            _dupStopwatch.Restart();
            _dupJob = DuplicateEngine.StartFindDuplicates(localPaths.ToArray(), memNodes.ToArray(), liveSpTargets.ToArray(), useSha);
            _dupTimer.Start();
        }

        private void OnDupTimerTick(object sender, EventArgs e)
        {
            var job = _dupJob;
            if (job == null) { _dupTimer.Stop(); return; }
            string elapsed = _dupStopwatch.Elapsed.ToString(@"mm\:ss");
            var dpb = Ctrl<ProgressBar>("DupProgressBar");
            var spb = Ctrl<ProgressBar>("ScanProgressBar");

            if (!job.TaskHandle.IsCompleted)
            {
                string curP = string.IsNullOrWhiteSpace(job.CurrentPath) ? "initialisation..." : job.CurrentPath;
                string pfx = job.IsPaused ? "⏸ EN PAUSE — " : "";
                if (job.IsSha256Mode)
                {
                    if (job.Stage <= 1)
                    {
                        if (dpb != null) dpb.IsIndeterminate = !job.IsPaused;
                        if (spb != null) spb.IsIndeterminate = !job.IsPaused;
                        SetText("LblDupProgressPct", "Étape 1/3");
                        SetText("LblDupProgressStage", pfx + "Étape 1/3 — Inventaire rapide (détection des doublons potentiels par taille)");
                        SetText("LblDupProgressDetail", job.ScannedFiles + " fichiers inventoriés dans " + job.ScannedFolders + " dossiers (" + elapsed + ") — " + curP);
                        SetStatus(pfx + "Doublons SHA-256 [1/3 Inventaire] : " + curP);
                        SetText("LblScanMetrics", pfx + "1/3 : " + job.ScannedFiles + " fichiers | " + elapsed);
                    }
                    else if (job.Stage == 2)
                    {
                        double pct = job.ProgressPercent;
                        if (dpb != null) { dpb.IsIndeterminate = false; dpb.Value = pct; }
                        if (spb != null) { spb.IsIndeterminate = false; spb.Value = pct; }
                        SetText("LblDupProgressPct", string.Format("{0:0} %", pct));
                        SetText("LblDupProgressStage", pfx + "Étape 2/3 — Pré-empreinte rapide 4 Ko (" + job.PotentialGroups + " groupes)");
                        SetText("LblDupProgressDetail", job.ProcessedCandidates + " / " + job.TotalCandidates + " candidats vérifiés (" + elapsed + ") — " + curP);
                        SetStatus(pfx + "Doublons SHA-256 [2/3 Pré-filtre 4 Ko — " + (int)pct + " %] : " + curP);
                        SetText("LblScanMetrics", pfx + "SHA-256 : " + (int)pct + " % | " + elapsed);
                    }
                    else
                    {
                        double pct = job.ProgressPercent;
                        if (dpb != null) { dpb.IsIndeterminate = false; dpb.Value = pct; }
                        if (spb != null) { spb.IsIndeterminate = false; spb.Value = pct; }
                        string doneSz = FormatSize(job.HashedBytes), totSz = FormatSize(job.TotalBytesToHash);
                        SetText("LblDupProgressPct", string.Format("{0:0} %", pct));
                        SetText("LblDupProgressStage", pfx + "Étape 3/3 — Empreinte SHA-256 complète (" + job.ConfirmedGroups + " groupe(s) confirmé(s))");
                        SetText("LblDupProgressDetail", doneSz + " / " + totSz + " hachés • " + job.ProcessedFullFiles + " / " + job.TotalFullFiles + " fichiers (" + elapsed + ") — " + curP);
                        SetStatus(pfx + "Doublons SHA-256 [3/3 Complet — " + (int)pct + " %] : " + curP);
                        SetText("LblScanMetrics", pfx + "SHA-256 : " + (int)pct + " % (" + doneSz + " / " + totSz + ") | " + elapsed);
                    }
                }
                else
                {
                    if (dpb != null) dpb.IsIndeterminate = !job.IsPaused;
                    if (spb != null) spb.IsIndeterminate = !job.IsPaused;
                    SetText("LblDupProgressPct", elapsed);
                    SetText("LblDupProgressStage", pfx + "Analyse rapide en cours (Nom + Taille + Date)");
                    SetText("LblDupProgressDetail", job.ScannedFiles + " fichiers | " + job.ScannedFolders + " dossiers — " + curP);
                    SetStatus(job.IsPaused ? ("⏸ Recherche des doublons en pause : " + curP) : ("Recherche des doublons en cours : " + curP));
                    SetText("LblScanMetrics", (job.IsPaused ? "⏸ Doublons en pause" : "Doublons") + " : " + job.ScannedFiles + " fichiers | " + elapsed);
                }
                return;
            }

            _dupTimer.Stop(); _dupStopwatch.Stop(); _dupJob = null;
            ResetDupRunUi(); HideBottomProgress();
            try
            {
                if (job.TaskHandle.IsFaulted)
                {
                    Exception ex = job.TaskHandle.Exception;
                    while (ex != null && ex.InnerException != null) ex = ex.InnerException;
                    string msg = HtmlJsSecurity.SanitizeCookieLeak(ex != null ? ex.Message : "Erreur inconnue");
                    SetStatus("Erreur doublons : " + msg);
                    MessageBox.Show("Erreur lors de la recherche de doublons :\n" + msg, "TreeGauge", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                _dupAllGroups = job.TaskHandle.Result;
                _dupPageIndex = 1;
                UpdateDuplicatesPage();
                UpdateDupSummaryLabel();
                SetText("LblScanMetrics", job.IsCancellationRequested ? ("Doublons interrompus (" + elapsed + ")") : ("Doublons : " + job.ScannedFiles + " fichiers analysés en " + elapsed));
                SetStatus((job.IsCancellationRequested ? "Recherche interrompue — " : "Recherche terminée : ") + (_dupAllGroups != null ? _dupAllGroups.Count : 0) + " groupe(s) trouvé(s).");
            }
            catch (Exception ex) { SetStatus("Erreur doublons : " + ex.Message); }
        }

        private void DeleteCheckedDuplicates()
        {
            if (_dupAllGroups == null) return;
            var checkedEntries = DuplicateEngine.GetCheckedEntries(_dupAllGroups);
            if (checkedEntries.Count == 0) { MessageBox.Show("Aucun fichier n'est coché.", "TreeGauge", MessageBoxButton.OK, MessageBoxImage.Information); return; }

            var fullGroups = DuplicateEngine.FindFullyCheckedGroups(_dupAllGroups);
            if (fullGroups != null && fullGroups.Count > 0)
            {
                string samples = string.Join("\n", fullGroups.Take(5).Select(g => "• " + g.Name + " (" + g.Entries.Count + " copies cochées)").ToArray());
                var ans = MessageBox.Show(
                    "🛡️ Garde-fou Doublons : toutes les copies de " + fullGroups.Count + " groupe(s) sont cochées !\n\n" + samples +
                    "\n\nVoulez-vous décocher automatiquement 1 exemplaire à conserver (le plus ancien) dans chaque groupe concerné ?",
                    "TreeGauge — Garde-fou Doublons", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (ans != MessageBoxResult.Yes) return;
                DuplicateEngine.UncheckOneCopyPerGroup(fullGroups);
                UpdateDuplicatesPage();
                checkedEntries = DuplicateEngine.GetCheckedEntries(_dupAllGroups);
                if (checkedEntries.Count == 0) return;
            }

            var remoteEntries = checkedEntries.Where(e => !string.IsNullOrWhiteSpace(e.FullPath) && e.FullPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase)).ToList();
            var localEntries = checkedEntries.Where(e => !string.IsNullOrWhiteSpace(e.FullPath) && !e.FullPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase)).ToList();
            if (remoteEntries.Count > 0 && localEntries.Count == 0)
            {
                MessageBox.Show(
                    "Les fichiers SharePoint analysés via l'API REST sont en lecture seule dans TreeGauge.\n\n" +
                    "Double-cliquez sur un fichier (ou utilisez le clic droit) pour l'ouvrir dans SharePoint et le supprimer depuis votre navigateur, ou synchronisez la bibliothèque via OneDrive.",
                    "TreeGauge — Doublons SharePoint", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            checkedEntries = localEntries;

            long tot = checkedEntries.Sum(e => e.Size);
            if (_isDupDeleting)
            {
                MessageBox.Show(
                    _uiLanguage == "en" ? "A duplicate deletion is already running." : "Une suppression de doublons est déjà en cours.",
                    "TreeGauge — Doublons", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (_dupJob != null && _dupJob.TaskHandle != null && !_dupJob.TaskHandle.IsCompleted)
            {
                MessageBox.Show(
                    _uiLanguage == "en" ? "Wait for the duplicate scan to finish or click Stop first." : "Patientez la fin de l'analyse des doublons ou cliquez sur Arrêter.",
                    "TreeGauge — Doublons", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var conf = ConfirmTreeGaugeDeletion(checkedEntries.Select(e => e.FullPath).ToArray(), checkedEntries.Count + " doublon(s) (" + FormatSize(tot) + ")", "Doublons");
            if (!conf.Confirmed) return;

            bool isEn = (_uiLanguage == "en");
            string delModeAudit = conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille";
            var entriesToDelete = new List<DuplicateEntry>(checkedEntries);
            int totalToDelete = entriesToDelete.Count;

            _isDupDeleting = true;
            try { if (_dupDelCts != null) _dupDelCts.Dispose(); } catch { }
            _dupDelCts = new CancellationTokenSource();
            CancellationToken ct = _dupDelCts.Token;

            SetEnabled("BtnDupDeleteChecked", false);
            SetEnabled("BtnRunDup", false);
            SetEnabled("BtnDupRefresh", false);
            SetEnabled("BtnDupAutoCheck", false);
            SetEnabled("BtnDupUncheckAll", false);

            var dp = Ctrl<UIElement>("DupProgressPanel");
            if (dp != null) dp.Visibility = Visibility.Visible;
            var btnCancelDel = Ctrl<UIElement>("BtnDupDelCancel");
            if (btnCancelDel != null) btnCancelDel.Visibility = Visibility.Visible;
            var dpb = Ctrl<ProgressBar>("DupProgressBar");
            if (dpb != null) { dpb.IsIndeterminate = false; dpb.Value = 0; }
            var spb = Ctrl<ProgressBar>("ScanProgressBar");
            if (spb != null) { spb.Visibility = Visibility.Visible; spb.IsIndeterminate = false; spb.Value = 0; }
            SetText("LblDupProgressStage", isEn
                ? ("Deleting " + totalToDelete.ToString("N0") + " duplicate(s)...")
                : ("Suppression de " + totalToDelete.ToString("N0") + " doublon(s)..."));
            SetText("LblDupProgressPct", "0 %");
            SetText("LblDupProgressDetail", "0 / " + totalToDelete.ToString("N0") + " • 0 o");

            Task.Run(delegate
            {
                ThreadPriority prevPrio = ThreadPriority.Normal;
                bool lowered = false;
                try
                {
                    prevPrio = Thread.CurrentThread.Priority;
                    if (prevPrio > ThreadPriority.BelowNormal) { Thread.CurrentThread.Priority = ThreadPriority.BelowNormal; lowered = true; }
                }
                catch { }

                var delSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var auditItems = new List<ArchiveActionItem>(totalToDelete);
                int del = 0, err = 0, processed = 0;
                long freedBytes = 0;
                bool wasCancelled = false;
                var sw = Stopwatch.StartNew();
                long lastUiTickMs = -100;

                try
                {
                    for (int i = 0; i < totalToDelete; i++)
                    {
                        if (ct.IsCancellationRequested) { wasCancelled = true; break; }
                        var en = entriesToDelete[i];
                        string fp = en.FullPath ?? "";
                        string delErr = null;
                        bool ok = false;

                        if (!string.IsNullOrWhiteSpace(fp) && File.Exists(fp))
                        {
                            ok = SafeDeleteToRecycleBin(fp, false, out delErr);
                            if (ok)
                            {
                                delSet.Add(fp);
                                freedBytes += en.Size;
                                del++;
                            }
                            else
                            {
                                err++;
                            }
                            auditItems.Add(new ArchiveActionItem
                            {
                                SourcePath = fp,
                                DestPath = "",
                                SizeBytes = en.Size,
                                Succeeded = ok,
                                ErrorMessage = delErr ?? ""
                            });
                        }

                        processed++;
                        long nowMs = sw.ElapsedMilliseconds;
                        if (processed == 1 || processed == totalToDelete || (nowMs - lastUiTickMs) >= 60)
                        {
                            lastUiTickMs = nowMs;
                            int cProc = processed, cDel = del, cErr = err;
                            long cFreed = freedBytes;
                            string curName = en.Name ?? "";
                            string elStr = sw.Elapsed.ToString(@"mm\:ss");
                            double pct = totalToDelete > 0 ? Math.Min(100.0, (cProc * 100.0) / totalToDelete) : 100.0;

                            MainWindow.Dispatcher.BeginInvoke(new Action(delegate
                            {
                                var pb1 = Ctrl<ProgressBar>("DupProgressBar");
                                if (pb1 != null) { pb1.IsIndeterminate = false; pb1.Value = pct; }
                                var pb2 = Ctrl<ProgressBar>("ScanProgressBar");
                                if (pb2 != null) { pb2.IsIndeterminate = false; pb2.Value = pct; }
                                SetText("LblDupProgressPct", string.Format("{0:0} %", Math.Floor(pct)));
                                SetText("LblDupProgressDetail",
                                    cProc.ToString("N0") + " / " + totalToDelete.ToString("N0") +
                                    " (" + FormatSize(cFreed) + (cErr > 0 ? (", " + cErr + (isEn ? " err." : " err.")) : "") + ") • " + elStr + " — " + curName);
                                SetStatus((isEn ? "Deleting duplicates: " : "Suppression doublons : ") + cDel.ToString("N0") + " / " + totalToDelete.ToString("N0") + " (" + string.Format("{0:0} %", Math.Floor(pct)) + ")");
                                SetText("LblScanMetrics", (isEn ? "Dup. delete: " : "Suppr. doublons : ") + string.Format("{0:0} %", Math.Floor(pct)) + " | " + elStr);
                            }));
                        }
                    }
                }
                finally
                {
                    if (lowered) { try { Thread.CurrentThread.Priority = prevPrio; } catch { } }
                }

                sw.Stop();
                MainWindow.Dispatcher.BeginInvoke(new Action(delegate
                {
                    _isDupDeleting = false;
                    var dpEnd = Ctrl<UIElement>("DupProgressPanel");
                    if (dpEnd != null) dpEnd.Visibility = Visibility.Collapsed;
                    var btnCanEnd = Ctrl<UIElement>("BtnDupDelCancel");
                    if (btnCanEnd != null) btnCanEnd.Visibility = Visibility.Collapsed;
                    var pbEnd = Ctrl<ProgressBar>("ScanProgressBar");
                    if (pbEnd != null)
                    {
                        pbEnd.IsIndeterminate = false;
                        pbEnd.Value = 0;
                        if (_scanTask == null || _scanTask.IsCompleted)
                            pbEnd.Visibility = Visibility.Collapsed;
                    }

                    SetEnabled("BtnRunDup", true);
                    SetEnabled("BtnDupRefresh", true);
                    if (auditItems.Count > 0)
                        WriteDeleteAuditBatch(auditItems, delModeAudit, "Doublons");

                    RemoveDupPathsFromMemory(delSet);
                    if (delSet.Count > 0 && _activeNode != null)
                    {
                        ArchiveActionEngine.RemovePathsFromTree(GetRootOfNode(_activeNode), delSet);
                        InvalidateAnalysisCaches();
                        UpdateSummaryBar(_activeNode);
                    }
                    bool hasRemaining = (_dupAllGroups != null && _dupAllGroups.Count > 0);
                    SetEnabled("BtnDupDeleteChecked", hasRemaining);
                    SetEnabled("BtnDupAutoCheck", hasRemaining);
                    SetEnabled("BtnDupUncheckAll", hasRemaining);

                    string finalMsg = wasCancelled
                        ? (isEn
                            ? ("Duplicate deletion stopped: " + del.ToString("N0") + " / " + totalToDelete.ToString("N0") + " deleted (" + FormatSize(freedBytes) + ", " + err + " error(s)).")
                            : ("Suppression des doublons interrompue : " + del.ToString("N0") + " / " + totalToDelete.ToString("N0") + " fichier(s) supprimé(s) (" + FormatSize(freedBytes) + ", " + err + " erreur(s))."))
                        : (isEn
                            ? ("Duplicates: " + del.ToString("N0") + " file(s) deleted (" + FormatSize(freedBytes) + " freed, " + err + " error(s)) in " + sw.Elapsed.ToString(@"mm\:ss") + ".")
                            : ("Doublons : " + del.ToString("N0") + " fichier(s) supprimé(s) (" + FormatSize(freedBytes) + " libérés, " + err + " erreur(s)) en " + sw.Elapsed.ToString(@"mm\:ss") + "."));
                    SetStatus(finalMsg);
                    SetText("LblScanMetrics", "");
                }));
            });
        }

        // Snapshots / Comparison
        internal string GetSnapshotsDir()
        {
            string d = Path.Combine(GetAppDataDir(), "Snapshots");
            if (!Directory.Exists(d)) Directory.CreateDirectory(d);
            return d;
        }

        internal FolderNode GetEffectiveScanRoot()
        {
            if (_currentScan != null && _currentScan.Root != null) return _currentScan.Root;
            if (_liveRoot != null) return _liveRoot;
            if (_activeNode != null) return GetRootOfNode(_activeNode);
            return null;
        }

        internal void RefreshSnapshotSelectors()
        {
            string dir = GetSnapshotsDir();
            var files = new DirectoryInfo(dir).GetFiles("*.tgsnap").OrderByDescending(f => f.LastWriteTime).Take(40).ToList();
            var metaList = new ObservableCollection<SnapshotSelectorItem>();
            foreach (var f in files)
            {
                try { var hdr = SnapshotStore.ReadHeaderOnly(f.FullName); if (hdr != null) metaList.Add(hdr); } catch { }
            }
            var rootNow = GetEffectiveScanRoot();
            if (rootNow != null)
            {
                metaList.Insert(0, new SnapshotSelectorItem
                {
                    Display = "[Scan actif] " + rootNow.FullPath + " (" + FormatSize(rootNow.RawSize) + ")",
                    FilePath = "", IsLive = true
                });
            }
            var cmbA = Ctrl<ComboBox>("CmbSnapA");
            var cmbB = Ctrl<ComboBox>("CmbSnapB");
            if (cmbA == null || cmbB == null) return;
            string prevA = cmbA.SelectedItem is SnapshotSelectorItem ? ((SnapshotSelectorItem)cmbA.SelectedItem).Display : "";
            string prevB = cmbB.SelectedItem is SnapshotSelectorItem ? ((SnapshotSelectorItem)cmbB.SelectedItem).Display : "";
            cmbA.ItemsSource = metaList; cmbB.ItemsSource = metaList;
            if (metaList.Count >= 2) { cmbA.SelectedIndex = 1; cmbB.SelectedIndex = 0; }
            else if (metaList.Count >= 1) { cmbA.SelectedIndex = 0; cmbB.SelectedIndex = 0; }
            for (int i = 0; i < metaList.Count; i++)
            {
                if (!string.IsNullOrEmpty(prevA) && metaList[i].Display == prevA) cmbA.SelectedIndex = i;
                if (!string.IsNullOrEmpty(prevB) && metaList[i].Display == prevB) cmbB.SelectedIndex = i;
            }
        }

        private SnapshotData ResolveSelectedSnapshot(SnapshotSelectorItem item)
        {
            if (item == null) return null;
            if (item.IsLive)
            {
                var r = GetEffectiveScanRoot();
                return r != null ? SnapshotDiffEngine.CaptureFromRoot(r, "LIVE", r.Name) : null;
            }
            if (string.IsNullOrWhiteSpace(item.FilePath) || !File.Exists(item.FilePath)) return null;
            SnapshotData cached;
            if (_loadedSnapCache.TryGetValue(item.FilePath, out cached)) return cached;
            var loaded = SnapshotStore.LoadBinary(item.FilePath);
            if (loaded != null) _loadedSnapCache[item.FilePath] = loaded;
            return loaded;
        }

        private void SaveCurrentSnapshot()
        {
            var rootNow = GetEffectiveScanRoot();
            if (rootNow == null) { MessageBox.Show("Aucun scan disponible à enregistrer en snapshot.", "TreeGauge", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            string snapDir = GetSnapshotsDir();
            string file = Path.Combine(snapDir, "snap_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".tgsnap");
            string snapKey = "savesnap|" + file;

            RunTabComputeAsync<SnapshotData>(
                "Comparaison",
                _uiLanguage == "en" ? "Saving snapshot" : "Enregistrement snapshot",
                snapKey,
                rootNow.Name,
                true,
                rootNow.TotalFilesCount,
                delegate
                {
                    var snap = SnapshotDiffEngine.CaptureFromRoot(rootNow, Guid.NewGuid().ToString("N"), rootNow.Name);
                    SnapshotStore.SaveBinary(file, snap);
                    return snap;
                },
                delegate(SnapshotData snap)
                {
                    if (snap == null) return;
                    _loadedSnapCache[file] = snap;
                    RefreshSnapshotSelectors();
                    SetStatus("Snapshot enregistré : " + Path.GetFileName(file));
                    MessageBox.Show("Snapshot enregistré avec succès :\n" + snap.Label + "\n" + snap.TotalFiles + " fichiers — " + FormatSize(snap.TotalRawSize), "TreeGauge — Snapshot", MessageBoxButton.OK, MessageBoxImage.Information);
                },
                "Snapshot enregistré : " + Path.GetFileName(file));
        }

        private void RunSnapshotDiff()
        {
            var cmbA = Ctrl<ComboBox>("CmbSnapA"); var cmbB = Ctrl<ComboBox>("CmbSnapB");
            var itemA = cmbA != null ? cmbA.SelectedItem as SnapshotSelectorItem : null;
            var itemB = cmbB != null ? cmbB.SelectedItem as SnapshotSelectorItem : null;
            if (itemA == null || itemB == null) { MessageBox.Show("Sélectionnez un Scan A et un Scan B à comparer.", "TreeGauge — Comparaison", MessageBoxButton.OK, MessageBoxImage.Information); return; }

            var liveRoot = GetEffectiveScanRoot();
            SnapshotData cachedA = null, cachedB = null;
            if (!itemA.IsLive && !string.IsNullOrWhiteSpace(itemA.FilePath)) _loadedSnapCache.TryGetValue(itemA.FilePath, out cachedA);
            if (!itemB.IsLive && !string.IsNullOrWhiteSpace(itemB.FilePath)) _loadedSnapCache.TryGetValue(itemB.FilePath, out cachedB);
            int estFiles = liveRoot != null ? liveRoot.TotalFilesCount : 10000;
            string diffKey = "diff|" + (itemA.FilePath ?? "LIVE") + "|" + (itemB.FilePath ?? "LIVE") + "|" + DateTime.UtcNow.Ticks;

            RunTabComputeAsync<Tuple<SnapshotData, SnapshotData, SnapshotDiffResult>>(
                "Comparaison",
                GetTabFriendlyLabel("Comparaison"),
                diffKey,
                itemB.ToString(),
                true,
                estFiles,
                delegate
                {
                    SnapshotData sA = itemA.IsLive
                        ? (liveRoot != null ? SnapshotDiffEngine.CaptureFromRoot(liveRoot, "LIVE", liveRoot.Name) : null)
                        : (cachedA ?? (!string.IsNullOrWhiteSpace(itemA.FilePath) && File.Exists(itemA.FilePath) ? SnapshotStore.LoadBinary(itemA.FilePath) : null));
                    SnapshotData sB = itemB.IsLive
                        ? (liveRoot != null ? SnapshotDiffEngine.CaptureFromRoot(liveRoot, "LIVE", liveRoot.Name) : null)
                        : (cachedB ?? (!string.IsNullOrWhiteSpace(itemB.FilePath) && File.Exists(itemB.FilePath) ? SnapshotStore.LoadBinary(itemB.FilePath) : null));
                    if (sA == null || sB == null) return Tuple.Create<SnapshotData, SnapshotData, SnapshotDiffResult>(sA, sB, null);
                    var diff = SnapshotDiffEngine.Compare(sA, sB);
                    return Tuple.Create(sA, sB, diff);
                },
                delegate(Tuple<SnapshotData, SnapshotData, SnapshotDiffResult> res)
                {
                    if (res == null || res.Item3 == null)
                    {
                        MessageBox.Show("Impossible de charger l'un des snapshots.", "TreeGauge", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    if (!itemA.IsLive && !string.IsNullOrWhiteSpace(itemA.FilePath) && res.Item1 != null) _loadedSnapCache[itemA.FilePath] = res.Item1;
                    if (!itemB.IsLive && !string.IsNullOrWhiteSpace(itemB.FilePath) && res.Item2 != null) _loadedSnapCache[itemB.FilePath] = res.Item2;
                    var diff = res.Item3;
                    _currentDiffResult = diff;
                    long net = diff.NetDeltaBytes;
                    string sign = net > 0 ? "+" : net < 0 ? "-" : "";
                    var lNet = Ctrl<TextBlock>("LblDiffNet");
                    if (lNet != null) { lNet.Text = sign + FormatSize(Math.Abs(net)); lNet.Foreground = HexBrush(net > 0 ? "#059669" : net < 0 ? "#DC2626" : "#0F172A"); }
                    SetText("LblDiffAdded", "+" + FormatSize(diff.AddedBytes));
                    SetText("LblDiffRemoved", "-" + FormatSize(diff.RemovedBytes));
                    SetText("LblDiffCounts", "+" + diff.AddedCount + " / -" + diff.RemovedCount + " / ~" + diff.ModifiedCount);
                    SetEnabled("BtnExportDiffCsv", diff.FolderRows.Count > 0 || diff.FileRows.Count > 0);
                    SetEnabled("BtnHubCsvDiff", true);
                    ApplyDiffFilters();
                    SetStatus("Comparaison terminée : " + diff.FolderRows.Count + " dossiers, " + diff.FileRows.Count + " fichiers.");
                },
                null);
        }

        internal void UpdateDiffPage()
        {
            bool isFiles = IsChecked("RbDiffModeFiles");
            int total = isFiles ? (_diffFilteredFiles != null ? _diffFilteredFiles.Count : 0) : (_diffFilteredFolders != null ? _diffFilteredFolders.Count : 0);
            int totalPages = _diffPageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(total / (double)_diffPageSize));
            if (_diffPageIndex > totalPages) _diffPageIndex = totalPages;
            if (_diffPageIndex < 1) _diffPageIndex = 1;

            if (isFiles) { var g = Ctrl<DataGrid>("DiffFilesGrid"); if (g != null) g.ItemsSource = total > 0 ? SnapshotDiffEngine.GetFilePage(_diffFilteredFiles, _diffPageIndex, _diffPageSize) : null; }
            else { var g = Ctrl<DataGrid>("DiffFoldersGrid"); if (g != null) g.ItemsSource = total > 0 ? SnapshotDiffEngine.GetFolderPage(_diffFilteredFolders, _diffPageIndex, _diffPageSize) : null; }

            SetText("LblDiffPageInfo", "Page " + _diffPageIndex + " / " + totalPages + " (" + total + " éléments)");
            SetEnabled("BtnDiffFirst", _diffPageIndex > 1); SetEnabled("BtnDiffPrev", _diffPageIndex > 1);
            SetEnabled("BtnDiffNext", _diffPageIndex < totalPages); SetEnabled("BtnDiffLast", _diffPageIndex < totalPages);
            SetEnabled("BtnDiffOpenExplorer", false);
        }

        internal void ApplyDiffFilters()
        {
            if (_currentDiffResult == null) { _diffFilteredFolders = null; _diffFilteredFiles = null; UpdateDiffPage(); return; }
            bool incAdd = IsChecked("ChkDiffAdded"), incRem = IsChecked("ChkDiffRemoved"), incMod = IsChecked("ChkDiffModified"), incUnc = IsChecked("ChkDiffUnchanged");
            string q = GetTbText("TxtDiffSearch");
            _diffFilteredFolders = SnapshotDiffEngine.FilterFolders(_currentDiffResult.FolderRows, incAdd, incRem, incMod, incUnc, q);
            _diffFilteredFiles = SnapshotDiffEngine.FilterFiles(_currentDiffResult.FileRows, incAdd, incRem, incMod, incUnc, q);
            _diffPageIndex = 1;
            UpdateDiffPage();
        }

        // Global Search (Ctrl+F)
        internal void ShowGlobalSearchPanel()
        {
            var p = Ctrl<UIElement>("GlobalSearchPanel");
            if (p == null) return;
            p.Visibility = Visibility.Visible;
            var tb = Ctrl<TextBox>("TxtGlobalSearch");
            if (tb != null) { tb.Focus(); tb.SelectAll(); }
            InvokeGlobalSearch();
        }

        internal void HideGlobalSearchPanel()
        {
            var p = Ctrl<UIElement>("GlobalSearchPanel");
            if (p != null) p.Visibility = Visibility.Collapsed;
        }

        internal void InvokeGlobalSearch()
        {
            var dg = Ctrl<DataGrid>("GlobalSearchGrid");
            if (dg == null) return;
            bool allScan = Ctrl<CheckBox>("ChkGlobalSearchAllScan") == null || IsChecked("ChkGlobalSearchAllScan");
            var roots = new List<FolderNode>();
            if (allScan)
            {
                if (_rootNodes.Count > 0) roots.AddRange(_rootNodes);
                else if (_activeNode != null) roots.Add(GetRootOfNode(_activeNode));
            }
            else if (_activeNode != null) roots.Add(_activeNode);

            if (roots.Count == 0)
            {
                dg.ItemsSource = null; _lastGlobalSearchRows.Clear();
                SetText("LblGlobalSearchStats", GetT("GsNoScan"));
                SetEnabled("BtnGlobalSearchExportCsv", false);
                return;
            }

            string q = GetTbText("TxtGlobalSearch"), own = GetTbText("TxtGlobalSearchOwner");
            int typeMode = GetComboTagInt("CmbGlobalSearchType", 0);
            long minBytes = GetComboTagLong("CmbGlobalSearchMinSize", 0);
            int minDays = GetComboTagInt("CmbGlobalSearchMinAge", 0);
            int totalEst = roots.Sum(r => r != null ? r.TotalFilesCount : 0);
            string gsKey = "gs|" + q + "|" + own + "|" + typeMode + "|" + minBytes + "|" + minDays + "|" + totalEst;

            RunTabComputeAsync<GlobalSearchResult>(
                "GlobalSearch",
                _uiLanguage == "en" ? "Global Search" : "Recherche globale",
                gsKey,
                string.IsNullOrWhiteSpace(q) ? "" : q,
                false,
                totalEst,
                delegate { return GlobalSearchEngine.Search(roots, q, typeMode, minBytes, minDays, own, 5000); },
                delegate(GlobalSearchResult res)
                {
                    if (res == null) return;
                    _lastGlobalSearchRows = res.Rows;
                    dg.ItemsSource = res.Rows;
                    SetEnabled("BtnGlobalSearchExportCsv", res.Rows.Count > 0);
                    string szStr = FormatSize(res.TotalBytes);
                    SetText("LblGlobalSearchStats", res.TotalMatches > res.Rows.Count ? GetT("GsStatsCapped", res.TotalMatches, szStr) : GetT("GsStats", res.TotalMatches, szStr));
                },
                null);
        }

        private int GetComboTagInt(string name, int def)
        {
            var cb = Ctrl<ComboBox>(name);
            var ci = cb != null ? cb.SelectedItem as ComboBoxItem : null;
            int v;
            return (ci != null && ci.Tag != null && int.TryParse(Convert.ToString(ci.Tag), out v)) ? v : def;
        }

        private long GetComboTagLong(string name, long def)
        {
            var cb = Ctrl<ComboBox>(name);
            var ci = cb != null ? cb.SelectedItem as ComboBoxItem : null;
            long v;
            return (ci != null && ci.Tag != null && long.TryParse(Convert.ToString(ci.Tag), out v)) ? v : def;
        }
    }
}
