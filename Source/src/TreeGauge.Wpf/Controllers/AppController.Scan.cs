using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using TreeGaugeCore;

namespace TreeGaugeWpf
{
    internal class SyncedLibraryItem
    {
        public string Kind { get; set; }
        public string Name { get; set; }
        public string RemoteUrl { get; set; }
        public string LocalPath { get; set; }
    }

    internal class SharePointDialogChoice
    {
        public string Mode { get; set; } // "OneDrive" | "Rest"
        public string LocalPath { get; set; }
        public SharePointUrlInfo RestInfo { get; set; }
        public string RestCookie { get; set; }
        public string DisplayUrl { get; set; }
    }

    internal partial class AppController
    {
        private DispatcherTimer _resizeTimer;
        private DispatcherTimer _scanTimer;
        private string _cachedSpRestCookie = "";
        private string _cachedSpRestHost = "";

        internal void SelectFolderNode(FolderNode node, bool pushHistory, bool syncTree, bool clearForward)
        {
            if (node == null) return;
            if (pushHistory && _activeNode != null && _activeNode != node)
            {
                _navHistory.Push(_activeNode);
                if (clearForward) _navForwardHistory.Clear();
            }

            var prev = _activeNode;
            _activeNode = node;
            HighlightTreeFolder(null);

            if (syncTree)
            {
                _isSyncingTree = true;
                try
                {
                    if (prev != null && prev != node) prev.IsSelected = false;
                    node.ExpandAncestors();
                    node.IsSelected = true;
                }
                finally { _isSyncingTree = false; }
            }

            SetPathBoxText(node.FullPath);
            UpdateSummaryBar(node);
            UpdateChartNavButtons(node);
            UpdateDetailsToolbar(node);
            SetEnabled("BtnExportGlobalHtml", true);
            RenderExportsAiHubTab(_activeNode);
            UpdateActiveTab();
        }

        internal void NavigateHistoryBack()
        {
            if (_navHistory.Count > 0)
            {
                var target = _navHistory.Pop();
                if (_activeNode != null && _activeNode != target) _navForwardHistory.Push(_activeNode);
                SelectFolderNode(target, false, true, false);
            }
        }

        internal void NavigateHistoryForward()
        {
            if (_navForwardHistory.Count > 0)
            {
                var target = _navForwardHistory.Pop();
                if (_activeNode != null && _activeNode != target) _navHistory.Push(_activeNode);
                SelectFolderNode(target, false, true, false);
            }
        }

        internal void SetPauseButtonState(bool isPaused, bool isEnabled)
        {
            var icon = Ctrl<System.Windows.Shapes.Path>("IconPauseResume");
            if (icon != null)
            {
                string geo = isPaused ? "M 4,2.5 L 15,9 L 4,15.5 Z" : "M 4,3 H 7.5 V 15 H 4 Z M 10.5,3 H 14 V 15 H 10.5 Z";
                icon.Data = Geometry.Parse(geo);
                icon.Margin = isPaused ? new Thickness(2, 0, 0, 0) : new Thickness(0);
            }
            var btn = Ctrl<Button>("BtnPauseResume");
            if (btn != null)
            {
                btn.ToolTip = isPaused ? "Reprendre l'analyse" : "Mettre l'analyse en pause";
                btn.IsEnabled = isEnabled;
            }
        }

        internal void ResetPauseButtonUi() { SetPauseButtonState(false, false); }

        private bool GetScannerIsPaused()
        {
            var s1 = _scannerInstance as Scanner;
            if (s1 != null) return s1.IsPaused;
            var s2 = _scannerInstance as SharePointRestScanner;
            if (s2 != null) return s2.IsPaused;
            return false;
        }

        private void ResumeActiveScanner()
        {
            var s1 = _scannerInstance as Scanner;
            if (s1 != null && s1.IsPaused) s1.Resume();
            var s2 = _scannerInstance as SharePointRestScanner;
            if (s2 != null && s2.IsPaused) s2.Resume();
        }

        private void PauseActiveScanner()
        {
            var s1 = _scannerInstance as Scanner;
            if (s1 != null) s1.Pause();
            var s2 = _scannerInstance as SharePointRestScanner;
            if (s2 != null) s2.Pause();
        }

        private string GetScannerCurrentPath()
        {
            var s1 = _scannerInstance as Scanner;
            if (s1 != null) return s1.CurrentPath ?? "";
            var s2 = _scannerInstance as SharePointRestScanner;
            if (s2 != null) return s2.CurrentPath ?? "";
            return "";
        }

        private long GetScannerFiles()
        {
            var s1 = _scannerInstance as Scanner;
            if (s1 != null) return s1.ScannedFiles;
            var s2 = _scannerInstance as SharePointRestScanner;
            if (s2 != null) return s2.ScannedFiles;
            return 0;
        }

        private long GetScannerFolders()
        {
            var s1 = _scannerInstance as Scanner;
            if (s1 != null) return s1.ScannedFolders;
            var s2 = _scannerInstance as SharePointRestScanner;
            if (s2 != null) return s2.ScannedFolders;
            return 0;
        }

        private int GetScannerExcluded()
        {
            var s1 = _scannerInstance as Scanner;
            if (s1 != null) return s1.ExcludedFolders;
            var s2 = _scannerInstance as SharePointRestScanner;
            if (s2 != null) return s2.ExcludedFolders;
            return 0;
        }

        private int GetScannerSkipped()
        {
            var s2 = _scannerInstance as SharePointRestScanner;
            if (s2 != null) return s2.SkippedFolders;
            return 0;
        }

        internal void WireScanAndNavigationEvents()
        {
            _resizeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            _resizeTimer.Tick += delegate
            {
                _resizeTimer.Stop();
                if (_activeNode != null)
                {
                    string tk = GetActiveTabKey();
                    if (tk == "Graphique") RenderChartTab(_activeNode);
                    else if (tk == "Age") RenderAgeTab(_activeNode);
                    else if (tk == "Historique") RenderHistoryTab(_activeNode);
                    else if (tk == "Cout" && _simSubView == "Cost") RenderCostTab(_activeNode);
                }
            };

            _scanTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _scanTimer.Tick += OnScanTimerTick;

            var btnBrowse = Ctrl<Button>("BtnBrowse");
            if (btnBrowse != null) btnBrowse.Click += delegate
            {
                var cb = Ctrl<ComboBox>("TxtPath");
                string cur = cb != null ? (cb.Text ?? "") : "";
                string picked = PickModernFolder(MainWindow,
                    _uiLanguage == "en" ? "Select a folder" : "Sélectionner un dossier",
                    cur);
                if (!string.IsNullOrWhiteSpace(picked))
                {
                    SetPathBoxText(picked);
                    StartScan(picked);
                }
            };

            var btnSp = Ctrl<Button>("BtnSharePointWebDav");
            if (btnSp != null) btnSp.Click += delegate { ShowSharePointWebDavDialog(""); };

            var txtPath = Ctrl<ComboBox>("TxtPath");
            if (txtPath != null)
            {
                txtPath.DropDownOpened += delegate
                {
                    RefreshPathDropdownItems(txtPath.Text);
                };
                txtPath.PreviewKeyDown += delegate(object s, KeyEventArgs e)
                {
                    if (e.Key == Key.Return) { e.Handled = true; StartScan(txtPath.Text); }
                };
                txtPath.SelectionChanged += delegate
                {
                    if (_isUpdatingPathBox) return;
                    var item = txtPath.SelectedItem as PathDropdownItem;
                    string sel = item != null ? item.Path : (txtPath.SelectedItem as string);
                    if (!string.IsNullOrWhiteSpace(sel))
                    {
                        SetPathBoxText(sel);
                        StartScan(sel);
                    }
                };
            }

            var btnGo = Ctrl<Button>("BtnGo");
            if (btnGo != null) btnGo.Click += delegate { StartScan(txtPath != null ? txtPath.Text : ""); };

            var btnRef = Ctrl<Button>("BtnRefresh");
            if (btnRef != null) btnRef.Click += delegate
            {
                string t = txtPath != null ? txtPath.Text : "";
                if (!string.IsNullOrWhiteSpace(t)) StartScan(t, true);
            };

            var btnPause = Ctrl<Button>("BtnPauseResume");
            if (btnPause != null) btnPause.Click += delegate
            {
                if (_scannerInstance == null || _scanTask == null || _scanTask.IsCompleted) return;
                var pb = Ctrl<ProgressBar>("ScanProgressBar");
                if (GetScannerIsPaused())
                {
                    ResumeActiveScanner();
                    _stopwatch.Start();
                    SetPauseButtonState(false, true);
                    if (pb != null) pb.IsIndeterminate = true;
                    SetStatus("Reprise de l'analyse : " + GetScannerCurrentPath());
                }
                else
                {
                    PauseActiveScanner();
                    _stopwatch.Stop();
                    SetPauseButtonState(true, true);
                    if (pb != null) pb.IsIndeterminate = false;
                    SetStatus("⏸ Analyse en pause — cliquez sur Reprendre pour continuer.");
                }
            };

            var btnStop = Ctrl<Button>("BtnStop");
            if (btnStop != null) btnStop.Click += delegate
            {
                ResumeActiveScanner();
                if (_cts != null) _cts.Cancel();
                ResetPauseButtonUi();
            };

            var btnHtml = Ctrl<Button>("BtnExportGlobalHtml");
            if (btnHtml != null) btnHtml.Click += delegate { ExportGlobalReportHtml(); };

            var btnClear = Ctrl<Button>("BtnClear");
            if (btnClear != null) btnClear.Click += delegate { ClearAllAnalysis(); };

            // Exclusions presets
            var bExSys = Ctrl<Button>("BtnPresetSystem");
            if (bExSys != null) bExSys.Click += delegate { AddExclusionTokens(new string[] { "$RECYCLE.BIN", "System Volume Information", "Windows", "WinSxS", "Temp" }); };
            var bExDev = Ctrl<Button>("BtnPresetDev");
            if (bExDev != null) bExDev.Click += delegate { AddExclusionTokens(new string[] { "node_modules", ".git", "bin", "obj", ".vs", "__pycache__", "packages" }); };
            var bExClr = Ctrl<Button>("BtnClearExclusions");
            if (bExClr != null) bExClr.Click += delegate { var tb = Ctrl<TextBox>("TxtExcludeFolders"); if (tb != null) tb.Text = ""; SaveExcludedFoldersConfig(); };
            var txtEx = Ctrl<TextBox>("TxtExcludeFolders");
            if (txtEx != null) txtEx.LostFocus += delegate { SaveExcludedFoldersConfig(); };

            // Sélection multiple par plage via Majuscule (Shift + clic) sur tous les onglets à cases à cocher
            WireShiftCheckboxSelectionForAllGrids();

            // TreeView selection
            var tree = Ctrl<TreeView>("FolderTree");
            if (tree != null) tree.SelectedItemChanged += delegate(object s, RoutedPropertyChangedEventArgs<object> e)
            {
                if (_isSyncingTree) return;
                var fn = e.NewValue as FolderNode;
                if (fn == null) return;
                // Pendant un scan / rafraîchissement actif sur la racine, évite un calcul d'onglet concurrent avant la fin du scan
                if (_scanTask != null && !_scanTask.IsCompleted && object.ReferenceEquals(fn, _liveRoot))
                {
                    _activeNode = fn;
                    UpdateSummaryBar(fn);
                    return;
                }
                SelectFolderNode(fn, true, false, true);
            };

            // DrivesGrid double-click
            var dgDrives = Ctrl<DataGrid>("DrivesGrid");
            if (dgDrives != null) dgDrives.MouseDoubleClick += delegate
            {
                var d = dgDrives.SelectedItem as DriveDisplayItem;
                if (d != null && !string.IsNullOrWhiteSpace(d.Name))
                {
                    SetPathBoxText(d.Name);
                    StartScan(d.Name);
                }
            };

            // Back / Forward / Root
            var bCBack = Ctrl<Button>("BtnChartBack"); if (bCBack != null) bCBack.Click += delegate { NavigateHistoryBack(); };
            var bCFwd = Ctrl<Button>("BtnChartForward"); if (bCFwd != null) bCFwd.Click += delegate { NavigateHistoryForward(); };
            var bCRoot = Ctrl<Button>("BtnChartRoot"); if (bCRoot != null) bCRoot.Click += delegate { var r = GetRootOfNode(_activeNode); if (r != null) SelectFolderNode(r, true, true, true); };
            var bDBack = Ctrl<Button>("BtnDetailsBack"); if (bDBack != null) bDBack.Click += delegate { NavigateHistoryBack(); };
            var bDFwd = Ctrl<Button>("BtnDetailsForward"); if (bDFwd != null) bDFwd.Click += delegate { NavigateHistoryForward(); };
            var bDRoot = Ctrl<Button>("BtnDetailsRoot"); if (bDRoot != null) bDRoot.Click += delegate { var r = GetRootOfNode(_activeNode); if (r != null) SelectFolderNode(r, true, true, true); };

            // Resize hooks
            foreach (string hostName in new string[] { "ChartHostBorder", "AgeHostBorder", "HistoryHostBorder", "CostChartHostBorder" })
            {
                var fe = Ctrl<FrameworkElement>(hostName);
                if (fe != null) fe.SizeChanged += delegate { _resizeTimer.Stop(); _resizeTimer.Start(); };
            }

            // MainTabs selection (ordre d'onglets fixe, sans réorganisation ni menu contextuel)
            var tc = Ctrl<TabControl>("MainTabs");
            if (tc != null)
            {
                tc.AllowDrop = false;
                tc.ContextMenu = null;
                tc.SelectionChanged += delegate(object s, SelectionChangedEventArgs e)
                {
                    if (e.OriginalSource == tc) UpdateActiveTab();
                };
            }
        }

        internal static T FindVisualAncestor<T>(DependencyObject d) where T : DependencyObject
        {
            while (d != null)
            {
                if (d is T) return (T)d;
                try { d = VisualTreeHelper.GetParent(d); } catch { break; }
            }
            return null;
        }

        private void OnScanTimerTick(object sender, EventArgs e)
        {
            if (_liveRoot != null)
            {
                _liveRoot.SyncToUi();
                if (_activeNode != null) UpdateSummaryBar(_activeNode);
            }

            if (_scannerInstance != null)
            {
                string elapsed = _stopwatch.Elapsed.ToString(@"mm\:ss");
                string sizeLive = _liveRoot != null ? FormatSize(_liveRoot.RawSize) : "0 o";
                if (GetScannerIsPaused())
                {
                    SetStatus(GetT("StatusPaused", GetScannerCurrentPath()));
                    SetText("LblScanMetrics", GetT("MetricsPaused", GetScannerFiles(), GetScannerFolders(), sizeLive, elapsed));
                }
                else
                {
                    SetStatus(GetT("StatusScanning", GetScannerCurrentPath()));
                    SetText("LblScanMetrics", GetT("MetricsScanning", GetScannerFiles(), GetScannerFolders(), sizeLive, elapsed));
                }
            }

            if (_scanTask != null && _scanTask.IsCompleted)
            {
                _scanTimer.Stop();
                _stopwatch.Stop();
                var pb = Ctrl<ProgressBar>("ScanProgressBar");
                if (pb != null) { pb.Visibility = Visibility.Collapsed; pb.IsIndeterminate = false; }
                ResetPauseButtonUi();
                SetEnabled("BtnStop", false);
                SetEnabled("BtnSaveSnapshot", false);
                SetEnabled("BtnExportGlobalHtml", false);
                SetEnabled("BtnGo", true);

                if (_scanTask.IsFaulted)
                {
                    Exception ex = _scanTask.Exception;
                    while (ex != null && ex.InnerException != null) ex = ex.InnerException;
                    string errMsg = HtmlJsSecurity.SanitizeCookieLeak(ex != null ? ex.Message : "Erreur inconnue pendant l'analyse.");
                    if (_liveRoot != null) _liveRoot.IsScanning = false;
                    SetStatus("Échec de l'analyse : " + errMsg);
                    SetText("LblScanMetrics", "Erreur");
                    MessageBox.Show("L'analyse a rencontré une erreur :\n\n" + errMsg, "TreeGauge 1.0.0 — Erreur d'analyse", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var res = _scanTask.Result;
                bool hasRoot = (res != null && res.Root != null);
                SetEnabled("BtnSaveSnapshot", hasRoot);
                SetEnabled("BtnExportGlobalHtml", hasRoot);
                RenderExportsAiHubTab(hasRoot ? _activeNode : null);
                _currentScan = res;
                _cachedTreemapNode = null;
                _cachedTreemapStats = null;
                _cachedTreemapBlocks = null;
                ResetTreemapZoom(false);

                if (hasRoot)
                {
                    res.Root.FinalizeTree();
                    if (!res.WasCancelled) SaveAndLoadHistory(res.Root.FullPath, res.Root.RawSize, res.Root.AllocatedSize, true);
                    SelectFolderNode(res.Root, false, true, true);

                    string elapsed = _stopwatch.Elapsed.ToString(@"mm\:ss");
                    int exclCount = GetScannerExcluded();
                    string exclSuffix = exclCount > 0 ? (" (" + exclCount + " dossier(s) exclu(s))") : "";
                    int skipCount = GetScannerSkipped();
                    string skipSuffix = skipCount > 0 ? (" — " + skipCount + " sous-dossier(s) ignoré(s) (accès/erreur serveur)") : "";
                    string msg = GetT("StatusDone", elapsed, res.TotalFiles, res.TotalFolders, FormatSize(res.Root.RawSize), exclSuffix, skipSuffix);
                    if (res.WasCancelled) msg = GetT("StatusCancelled", res.TotalFiles, elapsed);
                    if (res.HitFileLimit) msg = "Plafond anti-DoS atteint (2,5M fichiers).";
                    SetStatus(msg);
                    SetText("LblScanMetrics", GetT("MetricsDone", elapsed));
                }
            }
        }

        internal void ClearAllAnalysis()
        {
            ResumeActiveScanner();
            if (_cts != null) _cts.Cancel();
            if (_dupJob != null) { _dupJob.Cancel(); if (_dupTimer != null) _dupTimer.Stop(); _dupStopwatch.Stop(); _dupJob = null; ResetDupRunUi(); }
            CancelOwnersAnalysis(true);
            CancelAllTabBgJobs(true);
            if (_archJob != null) _archJob.Cancel();
            if (_scanTimer != null) _scanTimer.Stop();
            _stopwatch.Stop();

            _currentScan = null; _activeNode = null; _liveRoot = null;
            _cachedSpRestCookie = ""; _cachedSpRestHost = "";
            _navHistory.Clear(); _navForwardHistory.Clear(); _savedHistoryPaths.Clear();
            _cachedTreemapNode = null; _cachedTreemapStats = null;
            _detailsAllRows = null; _anomaliesAllRows = null; _anomaliesFiltered = null;
            _cachedAnomKey = ""; _cachedAnomResult = null;
            _cachedOwnersKey = ""; _cachedOwnersRows = new List<OwnerQuotaRow>(); _filteredOwnersRows = new List<OwnerQuotaRow>(); _ownerFilesAllRows = new List<OwnerFileItem>();
            _dupAllGroups = null;
            _lastAgeBucketFiles.Clear(); _ageFilesAllRows = null; _lastAgeBucketLabel = ""; _cachedAgeKey = ""; _cachedAgeBuckets = null;
            _lastTop100Rows.Clear(); _cachedTop100Key = ""; _cachedTop100Rows = null;
            _lastCostSim = null; _cachedCostKey = ""; _cachedCostSplit = null; _cachedCostProfileKey = ""; _cachedCostProfile = null;
            _lastTreemapFiles.Clear(); _lastTreemapExt = "";
            _cachedExtKey = ""; _cachedExtRows = null; _extSelectedLabel = ""; _extFilesAllRows = null;
            _archReportResult = null; _archRecDisplayed = null; _archFilteredFiles = null; _cachedArchKey = "";
            _archTargetFilterKind = ""; _archTargetFilterValue = "";

            HighlightTreeFolder(null);
            _rootNodes.Clear();
            SetPathBoxText("");

            foreach (string g in new string[] { "DetailsGrid","TreemapFilesGrid","AgeFilesGrid","Top100Grid","CostComparisonGrid","ExtensionsGrid","ExtFilesGrid","DuplicatesGrid","AnomaliesGrid","ArchRecGrid","ArchFilesGrid","OwnersGrid","OwnerFilesGrid","GlobalSearchGrid" })
            {
                var dg = Ctrl<DataGrid>(g);
                if (dg != null) dg.ItemsSource = null;
            }
            foreach (string p in new string[] { "CostCardsPanel","Cost3DCanvas","ChartCanvas","AgeCanvas","HistoryCanvas" })
            {
                var pnl = Ctrl<Panel>(p);
                if (pnl != null) pnl.Children.Clear();
            }
            ResetAllTabInputFields("");
            SetEnabled("BtnArchExportCsv", false);
            SetEnabled("BtnArchAction", false);
            var bClrFilt = Ctrl<UIElement>("BtnArchClearTargetFilter");
            if (bClrFilt != null) bClrFilt.Visibility = Visibility.Collapsed;
            UpdateArchSelectedSummary();
            SetEnabled("BtnExportTreemapFiles", false);
            SetEnabled("BtnExportAgeCsv", false);
            SetEnabled("BtnTop100OpenExplorer", false);
            SetEnabled("BtnExportTop100Csv", false);
            SetText("LblScanMetrics", "");
            var pb = Ctrl<ProgressBar>("ScanProgressBar");
            if (pb != null) pb.Visibility = Visibility.Collapsed;
            SetEnabled("BtnGo", true);
            ResetPauseButtonUi();
            SetEnabled("BtnStop", false);
            UpdateChartNavButtons(null);
            UpdateDetailsToolbar(null);
            UpdateDetailsPage();
            UpdateAnomaliesCategoryLabels(null);
            UpdateAnomaliesPage();
            UpdateDuplicatesPage();
            _archPageIndex = 1;
            UpdateArchivePage();
            UpdateOwnerFilesPage();
            SetStatus("Résultats effacés.");
        }

        internal List<SyncedLibraryItem> GetSyncedOneDriveSharePointLibraries()
        {
            var results = new List<SyncedLibraryItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                using (var syncRoot = Registry.CurrentUser.OpenSubKey(@"Software\SyncEngines\Providers\OneDrive"))
                {
                    if (syncRoot != null)
                    {
                        foreach (string subName in syncRoot.GetSubKeyNames())
                        {
                            using (var sub = syncRoot.OpenSubKey(subName))
                            {
                                if (sub == null) continue;
                                string mp = Convert.ToString(sub.GetValue("MountPoint") ?? "");
                                if (string.IsNullOrWhiteSpace(mp) || !Directory.Exists(mp)) continue;
                                if (!seen.Add(mp.TrimEnd('\\'))) continue;
                                string urlNs = Convert.ToString(sub.GetValue("UrlNamespace") ?? "");
                                string libType = Convert.ToString(sub.GetValue("LibraryType") ?? "");
                                bool isSp = Regex.IsMatch(libType, "SharePoint", RegexOptions.IgnoreCase) || Regex.IsMatch(urlNs, "/sites/|/teams/", RegexOptions.IgnoreCase);
                                results.Add(new SyncedLibraryItem
                                {
                                    Kind = isSp ? "SharePoint" : "OneDrive",
                                    Name = Path.GetFileName(mp.TrimEnd('\\')),
                                    RemoteUrl = string.IsNullOrWhiteSpace(urlNs) ? "Synchronisé localement" : urlNs,
                                    LocalPath = mp
                                });
                            }
                        }
                    }
                }
            }
            catch { }

            try
            {
                using (var accRoot = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive\Accounts"))
                {
                    if (accRoot != null)
                    {
                        foreach (string subName in accRoot.GetSubKeyNames())
                        {
                            using (var sub = accRoot.OpenSubKey(subName))
                            {
                                if (sub == null) continue;
                                string uf = Convert.ToString(sub.GetValue("UserFolder") ?? "");
                                if (!string.IsNullOrWhiteSpace(uf) && Directory.Exists(uf) && seen.Add(uf.TrimEnd('\\')))
                                {
                                    string disp = Convert.ToString(sub.GetValue("DisplayName") ?? "");
                                    if (string.IsNullOrWhiteSpace(disp)) disp = Path.GetFileName(uf.TrimEnd('\\'));
                                    bool isBiz = subName.StartsWith("Business", StringComparison.OrdinalIgnoreCase);
                                    string ep = Convert.ToString(sub.GetValue("ServiceEndpointUri") ?? "");
                                    results.Add(new SyncedLibraryItem
                                    {
                                        Kind = isBiz ? "OneDrive Pro" : "OneDrive Perso",
                                        Name = disp,
                                        RemoteUrl = string.IsNullOrWhiteSpace(ep) ? "Compte OneDrive" : ep,
                                        LocalPath = uf
                                    });
                                }
                                string orgName = Convert.ToString(sub.GetValue("DisplayName") ?? "");
                                if (!string.IsNullOrWhiteSpace(orgName))
                                {
                                    string orgDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), orgName);
                                    if (Directory.Exists(orgDir))
                                    {
                                        foreach (string childDir in Directory.GetDirectories(orgDir))
                                        {
                                            if (seen.Add(childDir.TrimEnd('\\')))
                                            {
                                                results.Add(new SyncedLibraryItem
                                                {
                                                    Kind = "☁ SharePoint",
                                                    Name = Path.GetFileName(childDir),
                                                    RemoteUrl = "Bibliothèque " + orgName,
                                                    LocalPath = childDir
                                                });
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            return results.OrderBy(r => r.Kind).ThenBy(r => r.Name).ToList();
        }

        internal string ShowSharePointInteractiveLoginDialog(string siteUrl)
        {
            // Sécurité : authentification SSO via Microsoft Edge WebView2 natif (COM direct, zéro WebBrowser IE,
            // signature Authenticode Microsoft vérifiée sur EmbeddedBrowserWebView.dll).
            bool isEn = (_uiLanguage == "en");
            if (TreeGaugePolicy.IsSharePointDisabled) return "";
            Uri u;
            if (string.IsNullOrWhiteSpace(siteUrl) || !Uri.TryCreate(siteUrl.Trim(), UriKind.Absolute, out u) || !string.Equals(u.Scheme, "https", StringComparison.OrdinalIgnoreCase))
                return "";

            string wvErr;
            string cookie = WebView2SsoHost.ShowSharePointSsoDialog(MainWindow, u.AbsoluteUri, _isDarkTheme, isEn, out wvErr);
            if (!string.IsNullOrWhiteSpace(cookie)) return cookie;

            if (!string.IsNullOrWhiteSpace(wvErr))
            {
                MessageBox.Show(
                    (isEn ? "Microsoft Edge WebView2 SSO could not start:\n" : "La fenêtre SSO Microsoft Edge WebView2 n'a pas pu démarrer :\n") + wvErr +
                    (isEn ? "\n\nYou can still paste your browser Cookie in the masked field below or use the Synced OneDrive / SharePoint tab."
                          : "\n\nVous pouvez coller votre cookie dans le champ masqué ci-dessous ou utiliser l'onglet OneDrive / SharePoint synchronisé."),
                    "TreeGauge 1.0.0 — Authentification SharePoint SSO", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            return "";
        }

        internal void StartRemoteScannerCommon(SharePointRestScanner scannerObj, FolderNode liveRoot, string displayPath)
        {
            bool keepPrevious = false;
            if (_rootNodes.Count > 0)
            {
                var choice = MessageBox.Show(
                    "Une analyse précédente est déjà affichée. Voulez-vous la conserver dans l'arborescence (Oui), l'effacer avant de lancer la nouvelle analyse (Non) ou annuler (Annuler) ?",
                    "TreeGauge — Analyse existante", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (choice == MessageBoxResult.Cancel) return;
                keepPrevious = (choice == MessageBoxResult.Yes);
            }

            SetPathBoxText(displayPath);
            ResumeActiveScanner();
            if (_cts != null) _cts.Cancel();
            HighlightTreeFolder(null);
            ResetScanCaches(keepPrevious, displayPath);

            SaveExcludedFoldersConfig();
            scannerObj.SetExcludedFolders(GetExcludedRulesList());

            _cts = new CancellationTokenSource();
            _scannerInstance = scannerObj;
            _liveRoot = liveRoot;
            AttachLiveRootToTree(liveRoot);

            SetEnabled("BtnGo", false);
            SetPauseButtonState(false, true);
            SetEnabled("BtnStop", true);
            var pb = Ctrl<ProgressBar>("ScanProgressBar");
            if (pb != null) { pb.Visibility = Visibility.Visible; pb.IsIndeterminate = true; }
            SetText("LblScanMetrics", "Connexion SharePoint...");

            _stopwatch.Restart();
            _scanTask = scannerObj.StartScanAsync(_cts.Token);
            _scanTimer.Start();
        }

        internal void StartSharePointRestScan(SharePointUrlInfo urlInfo, string cookieHeader)
        {
            var scanner = new SharePointRestScanner();
            var rootNode = scanner.PrepareRoot(urlInfo, cookieHeader);
            StartRemoteScannerCommon(scanner, rootNode, urlInfo.OriginalUrl);
        }

        internal void ShowSharePointWebDavDialog(string presetUrl)
        {
            var pick = PromptSharePointDialog(presetUrl, false);
            if (pick == null) return;
            if (pick.Mode == "OneDrive" && !string.IsNullOrWhiteSpace(pick.LocalPath))
            {
                SetPathBoxText(pick.LocalPath);
                StartScan(pick.LocalPath);
            }
            else if (pick.Mode == "Rest" && pick.RestInfo != null)
            {
                StartSharePointRestScan(pick.RestInfo, pick.RestCookie);
                pick.RestCookie = "";
            }
        }

        internal SharePointDialogChoice PromptSharePointDialog(string presetUrl, bool forDuplicates)
        {
            bool isEn = (_uiLanguage == "en");
            if (TreeGaugePolicy.IsSharePointDisabled)
            {
                MessageBox.Show(
                    isEn ? "SharePoint analysis is disabled by central GPO policy (HKLM\\SOFTWARE\\Policies\\TreeGauge)."
                         : "L'analyse SharePoint est désactivée par la stratégie centrale GPO (HKLM\\SOFTWARE\\Policies\\TreeGauge).",
                    "TreeGauge 1.0.0 — Politique de sécurité", MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            string initUrl = "";
            if (!string.IsNullOrWhiteSpace(presetUrl) && presetUrl.Trim().StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                initUrl = presetUrl.Trim();
            else if (!forDuplicates)
            {
                var cb = Ctrl<ComboBox>("TxtPath");
                string cur = cb != null ? (cb.Text ?? "").Trim() : "";
                if (cur.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) initUrl = cur;
                else
                {
                    try { string clip = Clipboard.GetText(); if (!string.IsNullOrWhiteSpace(clip) && clip.Trim().StartsWith("https://", StringComparison.OrdinalIgnoreCase)) initUrl = clip.Trim(); } catch { }
                }
            }
            else
            {
                try { string clip = Clipboard.GetText(); if (!string.IsNullOrWhiteSpace(clip) && clip.Trim().StartsWith("https://", StringComparison.OrdinalIgnoreCase)) initUrl = clip.Trim(); } catch { }
            }

            string spXaml =
"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
"Title=\"" + XmlEsc(isEn ? "TreeGauge 1.0.0 — SharePoint / OneDrive Access (2 modes)" : "TreeGauge 1.0.0 — Accès SharePoint / OneDrive (2 modes)") + "\" " +
"Width=\"740\" Height=\"560\" MinWidth=\"660\" MinHeight=\"480\" WindowStartupLocation=\"CenterOwner\" ShowInTaskbar=\"False\" " +
"Background=\"{DynamicResource BgApp}\" Foreground=\"{DynamicResource FgPrimary}\" FontFamily=\"Segoe UI Variable, Segoe UI\" FontSize=\"12.5\">" +
"<DockPanel Margin=\"12\">" +
"<Border DockPanel.Dock=\"Top\" Background=\"{DynamicResource BgKpiBlue}\" BorderBrush=\"{DynamicResource BdKpiBlue}\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,9\" Margin=\"0,0,0,10\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "☁ Enterprise SharePoint Access — 2 available modes (v1.0.0)" : "☁ Accès SharePoint d'entreprise — 2 modes disponibles (v1.0.0)") + "\" FontSize=\"15\" FontWeight=\"Bold\" Foreground=\"{DynamicResource FgKpiBlue}\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Synced OneDrive / SharePoint (Files On-Demand, zero download) or native SharePoint REST API (SSO without Entra ID App)." : "OneDrive / SharePoint synchronisé (Files On-Demand, sans téléchargement) ou API REST SharePoint native (SSO sans App Entra ID).") + "\" Foreground=\"{DynamicResource FgKpiBlue}\" TextWrapping=\"Wrap\" Margin=\"0,3,0,0\" FontSize=\"11.5\"/>" +
"</StackPanel></Border>" +
"<StackPanel DockPanel.Dock=\"Bottom\" Orientation=\"Horizontal\" HorizontalAlignment=\"Right\" Margin=\"0,10,0,0\"><Button x:Name=\"BtnSpCancel\" Content=\"" + XmlEsc(isEn ? "Close" : "Fermer") + "\" Style=\"{DynamicResource RibbonBtn}\" IsCancel=\"True\" MinWidth=\"95\"/></StackPanel>" +
"<TabControl x:Name=\"SpModeTabs\">" +
"<TabItem Header=\"" + XmlEsc(isEn ? "☁ Synced OneDrive / SharePoint" : "☁ OneDrive / SharePoint synchronisé") + "\" Tag=\"OneDrive\"><DockPanel Margin=\"10\">" +
"<StackPanel DockPanel.Dock=\"Top\" Margin=\"0,0,0,8\"><DockPanel Margin=\"0,0,0,4\">" +
"<Button x:Name=\"BtnSpOdRefresh\" DockPanel.Dock=\"Right\" Content=\"" + XmlEsc(isEn ? "🔄 Refresh detection" : "🔄 Actualiser la détection") + "\" Style=\"{DynamicResource RibbonBtn}\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "SharePoint & OneDrive libraries synced on this PC (0 bytes downloaded):" : "Bibliothèques SharePoint & OneDrive déjà synchronisées sur ce PC (0 octet téléchargé) :") + "\" FontWeight=\"SemiBold\" Foreground=\"{DynamicResource FgPrimary}\" VerticalAlignment=\"Center\" TextWrapping=\"Wrap\"/>" +
"</DockPanel></StackPanel>" +
"<DockPanel DockPanel.Dock=\"Bottom\" Margin=\"0,10,0,0\"><TextBlock x:Name=\"LblSpOdCount\" DockPanel.Dock=\"Left\" Text=\"0\" VerticalAlignment=\"Center\" Foreground=\"{DynamicResource FgMuted}\" FontSize=\"11.5\"/>" +
"<Button x:Name=\"BtnSpOdAnalyze\" DockPanel.Dock=\"Right\" Content=\"" + XmlEsc(isEn ? "▶ Scan selected library" : "▶ Analyser la bibliothèque sélectionnée") + "\" Style=\"{DynamicResource PrimaryBtn}\" MinWidth=\"240\"/></DockPanel>" +
"<DataGrid x:Name=\"SpOdGrid\" AutoGenerateColumns=\"False\" IsReadOnly=\"True\" RowHeight=\"27\" SelectionMode=\"Single\" SelectionUnit=\"FullRow\"><DataGrid.Columns>" +
"<DataGridTextColumn Header=\"Type\" Binding=\"{Binding Kind}\" Width=\"118\"/><DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Library / Folder" : "Bibliothèque / Dossier") + "\" Binding=\"{Binding Name}\" Width=\"180\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Local synced path" : "Chemin local synchronisé") + "\" Binding=\"{Binding LocalPath}\" Width=\"*\"/></DataGrid.Columns></DataGrid>" +
"</DockPanel></TabItem>" +
"<TabItem Header=\"" + XmlEsc(isEn ? "🌐 SharePoint REST API (SSO)" : "🌐 API REST SharePoint (SSO)") + "\" Tag=\"Rest\"><ScrollViewer VerticalScrollBarVisibility=\"Auto\"><StackPanel Margin=\"10\">" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "1. Paste the SharePoint library or subfolder URL:" : "1. Collez l'URL de la bibliothèque ou du sous-dossier SharePoint :") + "\" FontWeight=\"SemiBold\" Foreground=\"{DynamicResource FgPrimary}\" Margin=\"0,0,0,4\"/>" +
"<TextBox x:Name=\"TxtSpRestUrl\" MinHeight=\"46\" TextWrapping=\"Wrap\" VerticalContentAlignment=\"Top\" Padding=\"6,4\" Margin=\"0,0,0,6\"/>" +
"<TextBlock x:Name=\"LblSpRestParsed\" Text=\"\" Foreground=\"{DynamicResource FgMuted}\" FontSize=\"11.5\" TextWrapping=\"Wrap\" Margin=\"0,0,0,10\"/>" +
"<Border Background=\"{DynamicResource BgSurface}\" BorderBrush=\"{DynamicResource BorderSubtle}\" BorderThickness=\"1\" CornerRadius=\"6\" Padding=\"10,8\" Margin=\"0,0,0,10\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "2. SharePoint Authentication (Zero Entra ID App required):" : "2. Authentification SharePoint (Zéro App Entra ID requise) :") + "\" FontWeight=\"SemiBold\" Foreground=\"{DynamicResource FgPrimary}\" Margin=\"0,0,0,6\"/>" +
"<StackPanel Orientation=\"Horizontal\" Margin=\"0,0,0,6\"><Button x:Name=\"BtnSpRestLogin\" Content=\"" + XmlEsc(isEn ? "🔑 Sign in to SharePoint (SSO window)" : "🔑 Se connecter à SharePoint (fenêtre SSO)") + "\" Style=\"{DynamicResource RibbonBtn}\" Margin=\"0,0,10,0\"/>" +
"<TextBlock x:Name=\"LblSpRestAuthState\" Text=\"" + XmlEsc(isEn ? "⚪ Not signed in" : "⚪ Non connecté") + "\" VerticalAlignment=\"Center\" FontWeight=\"SemiBold\" Foreground=\"{DynamicResource FgMuted}\"/></StackPanel>" +
"<Expander Header=\"" + XmlEsc(isEn ? "Alternative: paste Edge/Chrome Cookie (masked, cleared after use)" : "Alternative : coller le Cookie Edge/Chrome (champ masqué, effacé après usage)") + "\" Foreground=\"{DynamicResource FgSecondary}\" Margin=\"0,4,0,0\">" +
"<PasswordBox x:Name=\"PwdSpRestManualCookie\" Height=\"30\" PasswordChar=\"•\" Padding=\"6,4\" FontFamily=\"Consolas\" FontSize=\"11\" Margin=\"0,6,0,0\" Background=\"{DynamicResource BgInput}\" Foreground=\"{DynamicResource FgPrimary}\" BorderBrush=\"{DynamicResource BorderStrong}\" CaretBrush=\"{DynamicResource FgPrimary}\"/></Expander>" +
"</StackPanel></Border>" +
"<DockPanel Margin=\"0,4,0,0\"><Button x:Name=\"BtnSpRestAnalyze\" DockPanel.Dock=\"Right\" Content=\"" + XmlEsc(forDuplicates ? (isEn ? "✔ Select for Duplicates" : "✔ Sélectionner pour Doublons") : (isEn ? "▶ Scan via REST API" : "▶ Analyser via API REST")) + "\" Style=\"{DynamicResource PrimaryBtn}\" MinWidth=\"190\"/></DockPanel>" +
"</StackPanel></ScrollViewer></TabItem></TabControl></DockPanel></Window>";

            var spWin = Program.LoadXamlWindow(spXaml);
            spWin.Owner = MainWindow;
            spWin.Resources.MergedDictionaries.Add(MainWindow.Resources);
            spWin.SourceInitialized += delegate { try { IntPtr h = new WindowInteropHelper(spWin).Handle; if (h != IntPtr.Zero) ThemeHelper.SetTitleBarDarkMode(h, _isDarkTheme); } catch { } };

            var cTabs = spWin.FindName("SpModeTabs") as TabControl;
            string targetMode = !string.IsNullOrWhiteSpace(presetUrl) ? "Rest" : _preferredSharePointMode;
            if (cTabs != null)
            {
                for (int i = 0; i < cTabs.Items.Count; i++)
                {
                    var ti = cTabs.Items[i] as TabItem;
                    if (ti != null && Convert.ToString(ti.Tag) == targetMode) { cTabs.SelectedIndex = i; break; }
                }
            }

            var cOdGrid = spWin.FindName("SpOdGrid") as DataGrid;
            var cOdRef = spWin.FindName("BtnSpOdRefresh") as Button;
            var cOdCnt = spWin.FindName("LblSpOdCount") as TextBlock;
            var cOdGo = spWin.FindName("BtnSpOdAnalyze") as Button;

            Action loadOd = delegate
            {
                var libs = GetSyncedOneDriveSharePointLibraries();
                if (cOdGrid != null) { cOdGrid.ItemsSource = libs; if (libs.Count > 0) cOdGrid.SelectedIndex = 0; }
                if (cOdCnt != null) cOdCnt.Text = libs.Count > 0 ? (libs.Count + (isEn ? " synced library/libraries detected" : " bibliothèque(s) synchronisée(s) détectée(s)")) : (isEn ? "No synced library detected." : "Aucune bibliothèque synchronisée détectée.");
                if (cOdGo != null) cOdGo.IsEnabled = (libs.Count > 0);
            };
            if (cOdRef != null) cOdRef.Click += delegate { loadOd(); };
            loadOd();

            string chosenMode = "";
            string chosenOdPath = "";
            SharePointUrlInfo chosenRestInfo = null;
            string chosenRestCookie = "";

            Action launchOd = delegate
            {
                var sel = cOdGrid != null ? cOdGrid.SelectedItem as SyncedLibraryItem : null;
                if (sel == null || string.IsNullOrWhiteSpace(sel.LocalPath)) return;
                _preferredSharePointMode = "OneDrive";
                SaveUserPreferences();
                chosenMode = "OneDrive";
                chosenOdPath = sel.LocalPath;
                spWin.DialogResult = true;
                spWin.Close();
            };
            if (cOdGo != null) cOdGo.Click += delegate { launchOd(); };
            if (cOdGrid != null) cOdGrid.MouseDoubleClick += delegate { launchOd(); };

            var cRestUrl = spWin.FindName("TxtSpRestUrl") as TextBox;
            var cRestParsed = spWin.FindName("LblSpRestParsed") as TextBlock;
            var cRestLogin = spWin.FindName("BtnSpRestLogin") as Button;
            var cRestState = spWin.FindName("LblSpRestAuthState") as TextBlock;
            var cRestManual = spWin.FindName("PwdSpRestManualCookie") as PasswordBox;
            var cRestGo = spWin.FindName("BtnSpRestAnalyze") as Button;

            Action updatePreview = delegate
            {
                var pi = SharePointHelper.ParseSharePointBrowserUrl(cRestUrl != null ? cRestUrl.Text : "");
                if (pi.IsValid)
                {
                    if (cRestParsed != null) cRestParsed.Text = (isEn ? "✔ Site: " : "✔ Site : ") + pi.SiteUrl + "  |  " + pi.TargetFolderServerRelativePath;
                    if (!string.IsNullOrWhiteSpace(_cachedSpRestCookie) && string.Equals(_cachedSpRestHost, pi.HostName, StringComparison.OrdinalIgnoreCase) && cRestState != null)
                        cRestState.Text = (isEn ? "🟢 Active session in memory (" : "🟢 Session active en mémoire (") + pi.HostName + ")";
                }
                else if (cRestParsed != null)
                    cRestParsed.Text = isEn ? "Paste a valid HTTPS SharePoint URL (https://tenant.sharepoint.com/sites/...)" : "Collez une URL SharePoint HTTPS obligatoire (https://tenant.sharepoint.com/sites/...)";
            };
            if (cRestUrl != null) { cRestUrl.Text = initUrl; cRestUrl.TextChanged += delegate { updatePreview(); }; }
            updatePreview();

            if (cRestLogin != null) cRestLogin.Click += delegate
            {
                var pi = SharePointHelper.ParseSharePointBrowserUrl(cRestUrl != null ? cRestUrl.Text : "");
                if (!pi.IsValid) { MessageBox.Show("Veuillez d'abord coller l'URL de votre bibliothèque SharePoint ci-dessus.", "TreeGauge — API REST SharePoint", MessageBoxButton.OK, MessageBoxImage.Information); return; }
                string cookie = ShowSharePointInteractiveLoginDialog(pi.SiteUrl);
                if (!string.IsNullOrWhiteSpace(cookie))
                {
                    _cachedSpRestCookie = cookie;
                    _cachedSpRestHost = pi.HostName;
                    if (cRestState != null) cRestState.Text = "🟢 Session SSO capturée pour " + pi.HostName;
                }
            };

            if (cRestGo != null) cRestGo.Click += delegate
            {
                var pi = SharePointHelper.ParseSharePointBrowserUrl(cRestUrl != null ? cRestUrl.Text : "");
                if (!pi.IsValid) { MessageBox.Show("Veuillez coller une URL SharePoint valide.", "TreeGauge 1.0.0 — API REST SharePoint", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
                string man = cRestManual != null ? (cRestManual.Password ?? "").Trim() : "";
                if (cRestManual != null) cRestManual.Clear();
                string ck = !string.IsNullOrWhiteSpace(man) ? man
                    : (!string.IsNullOrWhiteSpace(_cachedSpRestCookie) && string.Equals(_cachedSpRestHost, pi.HostName, StringComparison.OrdinalIgnoreCase) ? _cachedSpRestCookie
                    : SharePointHelper.GetWinInetCookies(pi.SiteUrl));
                if (string.IsNullOrWhiteSpace(ck))
                {
                    MessageBox.Show("Veuillez d'abord vous connecter en SSO ou coller votre Cookie dans le champ masqué.", "TreeGauge 1.0.0 — Authentification requise", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                _preferredSharePointMode = "Rest";
                SaveUserPreferences();
                _cachedSpRestCookie = ck;
                _cachedSpRestHost = pi.HostName;
                chosenMode = "Rest"; chosenRestInfo = pi; chosenRestCookie = ck;
                spWin.DialogResult = true;
                spWin.Close();
            };
            spWin.Closed += delegate { if (cRestManual != null) cRestManual.Clear(); };

            if (spWin.ShowDialog() == true)
            {
                if (chosenMode == "OneDrive" && !string.IsNullOrWhiteSpace(chosenOdPath))
                {
                    return new SharePointDialogChoice { Mode = "OneDrive", LocalPath = chosenOdPath, DisplayUrl = chosenOdPath };
                }
                else if (chosenMode == "Rest" && chosenRestInfo != null)
                {
                    string canonicalSpUrl = chosenRestInfo.OriginalUrl;
                    try
                    {
                        Uri su;
                        if (Uri.TryCreate(chosenRestInfo.SiteUrl, UriKind.Absolute, out su))
                            canonicalSpUrl = su.GetLeftPart(UriPartial.Authority).TrimEnd('/') + "/" + (chosenRestInfo.TargetFolderServerRelativePath ?? "").TrimStart('/');
                    }
                    catch { }
                    return new SharePointDialogChoice
                    {
                        Mode = "Rest",
                        RestInfo = chosenRestInfo,
                        RestCookie = chosenRestCookie,
                        DisplayUrl = canonicalSpUrl
                    };
                }
            }
            return null;
        }

        private void ResetAllTabInputFields(string newTargetPath)
        {
            string target = newTargetPath ?? "";
            var td1 = Ctrl<TextBox>("TxtDup1"); if (td1 != null) td1.Text = target;
            var td2 = Ctrl<TextBox>("TxtDup2"); if (td2 != null) td2.Text = "";
            var td3 = Ctrl<TextBox>("TxtDup3"); if (td3 != null) td3.Text = "";
            var cd1 = Ctrl<CheckBox>("ChkDupDir1"); if (cd1 != null) cd1.IsChecked = true;
            var cd2 = Ctrl<CheckBox>("ChkDupDir2"); if (cd2 != null) cd2.IsChecked = false;
            var cd3 = Ctrl<CheckBox>("ChkDupDir3"); if (cd3 != null) cd3.IsChecked = false;
            SetText("LblDupSummary", "Critère : Nom + Taille + Date de modification");
            SetText("LblDupPageInfo", "Page 1 / 1 (0 groupes)");

            var tOwn = Ctrl<TextBox>("TxtOwnerSearch"); if (tOwn != null) tOwn.Text = "";
            var cOwnCold = Ctrl<CheckBox>("ChkOwnerOnlyCold"); if (cOwnCold != null) cOwnCold.IsChecked = false;
            var cOwnAll = Ctrl<CheckBox>("ChkOwnerFilesSelectAll"); if (cOwnAll != null) cOwnAll.IsChecked = false;
            _selectedOwnerName = "";
            SetText("LblOwnersSummary", "");
            SetText("LblOwnerFilesInfo", "Sélectionnez un propriétaire ci-dessus.");

            var tGs = Ctrl<TextBox>("TxtGlobalSearch"); if (tGs != null) tGs.Text = "";
            var tGsO = Ctrl<TextBox>("TxtGlobalSearchOwner"); if (tGsO != null) tGsO.Text = "";
            _lastGlobalSearchRows.Clear();

            _archTargetFilterKind = ""; _archTargetFilterValue = "";
            var bClrFilt = Ctrl<UIElement>("BtnArchClearTargetFilter");
            if (bClrFilt != null) bClrFilt.Visibility = Visibility.Collapsed;
            SetText("LblCostFolder", "Dossier analysé : —");
            SetText("LblCostScope", "Taille : — | Fichiers : —");
            SetText("LblCostSplit", "Répartition : —");
            SetText("LblArchHeader", "Synthèse d'archivage — analyse en cours...");
        }

        private void ResetScanCaches(bool keepPrevious, string newTargetPath)
        {
            if (_dupJob != null) { _dupJob.Cancel(); if (_dupTimer != null) _dupTimer.Stop(); _dupStopwatch.Stop(); _dupJob = null; ResetDupRunUi(); }
            CancelOwnersAnalysis(true);
            CancelAllTabBgJobs(true);
            if (!keepPrevious)
            {
                _rootNodes.Clear(); _navHistory.Clear(); _navForwardHistory.Clear(); _savedHistoryPaths.Clear();
                _cachedTreemapNode = null; _cachedTreemapStats = null;
                _detailsAllRows = null; _anomaliesAllRows = null; _anomaliesFiltered = null; _cachedAnomKey = ""; _cachedAnomResult = null;
                _cachedOwnersKey = ""; _cachedOwnersRows = new List<OwnerQuotaRow>(); _filteredOwnersRows = new List<OwnerQuotaRow>(); _ownerFilesAllRows = new List<OwnerFileItem>();
                _dupAllGroups = null;
                _lastAgeBucketFiles.Clear(); _ageFilesAllRows = null; _lastAgeBucketLabel = ""; _cachedAgeKey = ""; _cachedAgeBuckets = null;
                _lastTop100Rows.Clear(); _cachedTop100Key = ""; _cachedTop100Rows = null;
                _lastCostSim = null; _cachedCostKey = ""; _cachedCostSplit = null; _cachedCostProfileKey = ""; _cachedCostProfile = null;
                _lastTreemapFiles.Clear(); _lastTreemapExt = "";
                _archReportResult = null; _archRecDisplayed = null; _archFilteredFiles = null; _cachedArchKey = ""; _cachedExtKey = ""; _cachedExtRows = null; _extSelectedLabel = ""; _extFilesAllRows = null;

                foreach (string g in new string[] { "DetailsGrid","TreemapFilesGrid","AgeFilesGrid","Top100Grid","CostComparisonGrid","ExtensionsGrid","ExtFilesGrid","DuplicatesGrid","AnomaliesGrid","ArchRecGrid","ArchFilesGrid","OwnersGrid","OwnerFilesGrid","GlobalSearchGrid" })
                {
                    var dg = Ctrl<DataGrid>(g);
                    if (dg != null) dg.ItemsSource = null;
                }
                foreach (string p in new string[] { "CostCardsPanel","Cost3DCanvas","ChartCanvas","AgeCanvas","HistoryCanvas" })
                {
                    var pnl = Ctrl<Panel>(p);
                    if (pnl != null) pnl.Children.Clear();
                }
                ResetAllTabInputFields(newTargetPath);
                UpdateDetailsPage();
                UpdateAnomaliesCategoryLabels(null);
                UpdateAnomaliesPage();
                UpdateDuplicatesPage();
                _archPageIndex = 1;
                UpdateArchivePage();
                UpdateOwnerFilesPage();
            }
            else if (_activeNode != null)
            {
                _isSyncingTree = true;
                try { _activeNode.IsSelected = false; } finally { _isSyncingTree = false; }
            }
        }

        private void AttachLiveRootToTree(FolderNode liveRoot)
        {
            var tree = Ctrl<TreeView>("FolderTree");
            _isSyncingTree = true;
            try
            {
                if (tree != null && tree.ItemsSource != _rootNodes) tree.ItemsSource = _rootNodes;
                _rootNodes.Add(liveRoot);
                _activeNode = liveRoot;
                liveRoot.IsSelected = true;
            }
            finally { _isSyncingTree = false; }
            UpdateSummaryBar(liveRoot);
            UpdateChartNavButtons(liveRoot);
            UpdateDetailsToolbar(liveRoot);
        }

        internal void StartScan(string path) { StartScan(path, false); }

        internal void StartScan(string path, bool forceReplace)
        {
            string cleanPath = path != null ? path.Trim().Trim('"') : "";
            if (string.IsNullOrWhiteSpace(cleanPath))
            {
                MessageBox.Show("Veuillez saisir ou sélectionner un répertoire avant de lancer l'analyse.", "TreeGauge", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (cleanPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show("Pour des raisons de sécurité, les URL SharePoint en HTTP non chiffré sont refusées. Utilisez une URL commençant par https://.", "TreeGauge — Sécurité SharePoint", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (cleanPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                ShowSharePointWebDavDialog(cleanPath);
                return;
            }
            if (!Directory.Exists(cleanPath))
            {
                MessageBox.Show("Dossier introuvable ou inaccessible : " + cleanPath, "TreeGauge", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            bool keepPrevious = false;
            if (!forceReplace && _rootNodes.Count > 0)
            {
                var choice = MessageBox.Show(
                    "Une analyse précédente est déjà affichée. Voulez-vous la conserver dans l'arborescence (Oui), l'effacer avant de lancer la nouvelle analyse (Non) ou annuler (Annuler) ?",
                    "TreeGauge — Analyse existante", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (choice == MessageBoxResult.Cancel) return;
                keepPrevious = (choice == MessageBoxResult.Yes);
            }

            AddRecentPath(cleanPath);
            ResumeActiveScanner();
            if (_cts != null) _cts.Cancel();
            HighlightTreeFolder(null);
            ResetScanCaches(keepPrevious, cleanPath);

            SaveExcludedFoldersConfig();
            var sc = new Scanner();
            sc.SetExcludedFolders(GetExcludedRulesList());
            _cts = new CancellationTokenSource();
            _scannerInstance = sc;
            _liveRoot = sc.PrepareRoot(cleanPath);
            AttachLiveRootToTree(_liveRoot);

            SetEnabled("BtnGo", false);
            SetPauseButtonState(false, true);
            SetEnabled("BtnStop", true);
            var pb = Ctrl<ProgressBar>("ScanProgressBar");
            if (pb != null) { pb.Visibility = Visibility.Visible; pb.IsIndeterminate = true; }
            SetText("LblScanMetrics", "Démarrage...");

            _stopwatch.Restart();
            _scanTask = sc.StartScanAsync(cleanPath, _cts.Token);
            _scanTimer.Start();
        }

        internal static string XmlEsc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&apos;");
        }
    }
}
