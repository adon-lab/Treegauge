using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using TreeGaugeCore;

namespace TreeGaugeWpf
{
    internal class CostSolutionMeta
    {
        public string Key;
        public string Name;
        public string ShortName;
        public double Rate;
        public string Color;
        public string CardBg;
        public string FullColor, ActiveColor, ArchiveColor, HybridColor;
    }

    internal class CostComparisonRow
    {
        public string Solution { get; set; }
        public string RateStr { get; set; }
        public string FullCostStr { get; set; }
        public string ActiveCostStr { get; set; }
        public string ArchiveCostStr { get; set; }
        public string MonthlyCostStr { get; set; }
        public string HybridCostStr { get; set; }
        public string SavingsStr { get; set; }
        // Valeurs brutes pour l'export CSV / Assistant IA
        public double RateStorageMonth { get; set; }
        public double RateArchiveMonth { get; set; }
        public double ActiveMonth { get; set; }
        public double ArchiveMonth { get; set; }
        public double TotalMonth { get; set; }
        public double TotalYear { get; set; }
        public double Total3Years { get; set; }
        public double SavingYearVsFiler { get; set; }
        public double Saving3YVsFiler { get; set; }
        public double SavingPctVsFiler { get; set; }
    }

    internal class CostScenarioBar
    {
        public string Key;
        public string SelectableKey;
        public string AxisLabel;
        public string FullName;
        public string ActiveColor;
        public string ArchiveColor;
        public double RateStorageMonth;
        public double RateArchiveMonth;
        public long ActiveBytes;
        public long ArchiveBytes;
        public double ActivePct;
        public double ArchivePct;
        public double ActiveMonth;
        public double ArchiveMonth;
        public double TotalMonth;
        public double ActiveYear;
        public double ArchiveYear;
        public double TotalYear;
        public double Total3Years;
        public double SavingMonthVsFiler;
        public double SavingYearVsFiler;
        public double Saving3YVsFiler;
        public double SavingPctVsFiler;
        public bool IsReference;
    }

    internal partial class AppController
    {
        private string _archTargetFilterKind = "";
        private string _archTargetFilterValue = "";

        internal void WireTabs2Events()
        {
            // Cost Simulation events
            RoutedEventHandler recalcCost = delegate { if (_activeNode != null) RenderCostTab(_activeNode); };
            foreach (string rbName in new string[] { "RbCostAccess","RbCostModif","RbCostScaleCost","RbCostScaleMonth" })
            {
                var rb = Ctrl<RadioButton>(rbName);
                if (rb != null) rb.Checked += recalcCost;
            }
            var cmbStyle = Ctrl<ComboBox>("CmbCostChartStyle");
            if (cmbStyle != null) cmbStyle.SelectionChanged += delegate { if (_activeNode != null) RenderCostTab(_activeNode); };
            var bSimCost = Ctrl<Button>("BtnSimViewCost"); if (bSimCost != null) bSimCost.Click += delegate { SetSimSubView("Cost"); };
            var bSimArch = Ctrl<Button>("BtnSimViewArch"); if (bSimArch != null) bSimArch.Click += delegate { SetSimSubView("Archive"); };
            var bCostAi = Ctrl<Button>("BtnExportCostAi"); if (bCostAi != null) bCostAi.Click += delegate { ExportCostAiPack(); };

            foreach (string rbn in new string[] { "TxtRateFiler","TxtRateSharePoint","TxtRateNetApp","TxtRateArchive" })
            {
                var tb = Ctrl<TextBox>(rbn);
                if (tb != null)
                {
                    tb.LostFocus += delegate { if (_activeNode != null) RenderCostTab(_activeNode); };
                    tb.PreviewKeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Return && _activeNode != null) RenderCostTab(_activeNode); };
                }
            }

            var bFiler = Ctrl<Button>("BtnCostSolFiler"); if (bFiler != null) bFiler.Click += delegate { _selectedCostSolution = "Filer"; if (_activeNode != null) RenderCostTab(_activeNode); else UpdateCostSolutionButtons(); };
            var bSp = Ctrl<Button>("BtnCostSolSharePoint"); if (bSp != null) bSp.Click += delegate { _selectedCostSolution = "SharePoint"; if (_activeNode != null) RenderCostTab(_activeNode); else UpdateCostSolutionButtons(); };
            var bNet = Ctrl<Button>("BtnCostSolNetApp"); if (bNet != null) bNet.Click += delegate { _selectedCostSolution = "NetApp"; if (_activeNode != null) RenderCostTab(_activeNode); else UpdateCostSolutionButtons(); };

            int lastSliderStep = -999;
            var sld = Ctrl<Slider>("SldCostMonths");
            if (sld != null) sld.ValueChanged += delegate
            {
                if (_isUpdatingCostSlider) return;
                int step = (int)Math.Round(sld.Value);
                if (step == lastSliderStep) return;
                lastSliderStep = step;
                int m = GetMonthsFromCostSliderStep(step);
                SetText("LblCostSliderAge", FormatCostMonthsLabel(m));
                if (_activeNode != null) RenderCostTab(_activeNode);
            };

            // Archive Report events
            var cmbTh = Ctrl<ComboBox>("CmbArchThreshold");
            if (cmbTh != null) cmbTh.SelectionChanged += delegate { if (_activeNode != null) RenderArchiveReportTab(_activeNode, false); };
            var rbArchMod = Ctrl<RadioButton>("RbArchByModif");
            if (rbArchMod != null) rbArchMod.Checked += delegate { if (_activeNode != null) RenderArchiveReportTab(_activeNode, true); };
            var rbArchAcc = Ctrl<RadioButton>("RbArchByAccess");
            if (rbArchAcc != null) rbArchAcc.Checked += delegate { if (_activeNode != null) RenderArchiveReportTab(_activeNode, true); };
            var bArchRef = Ctrl<Button>("BtnArchRefresh");
            if (bArchRef != null) bArchRef.Click += delegate { if (_activeNode != null) RenderArchiveReportTab(_activeNode, true); };
            var rbByFold = Ctrl<RadioButton>("RbArchByFolder"); if (rbByFold != null) rbByFold.Checked += delegate { UpdateArchiveRecommendationsView(); };
            var rbByExt = Ctrl<RadioButton>("RbArchByExt"); if (rbByExt != null) rbByExt.Checked += delegate { UpdateArchiveRecommendationsView(); };

            var cmbArchPs = Ctrl<ComboBox>("CmbArchPageSize");
            if (cmbArchPs != null) cmbArchPs.SelectionChanged += delegate
            {
                var sel = cmbArchPs.SelectedItem as ComboBoxItem;
                if (sel != null && sel.Tag != null) { _archPageSize = int.Parse(Convert.ToString(sel.Tag)); _archPageIndex = 1; UpdateArchivePage(); }
            };
            var bAFirst = Ctrl<Button>("BtnArchFirst"); if (bAFirst != null) bAFirst.Click += delegate { if (_archPageIndex != 1) { _archPageIndex = 1; UpdateArchivePage(); } };
            var bAPrev = Ctrl<Button>("BtnArchPrev"); if (bAPrev != null) bAPrev.Click += delegate { if (_archPageIndex > 1) { _archPageIndex--; UpdateArchivePage(); } };
            var bANext = Ctrl<Button>("BtnArchNext"); if (bANext != null) bANext.Click += delegate { _archPageIndex++; UpdateArchivePage(); };
            var bALast = Ctrl<Button>("BtnArchLast"); if (bALast != null) bALast.Click += delegate { _archPageIndex = int.MaxValue; UpdateArchivePage(); };

            var bArchFilt = Ctrl<Button>("BtnArchApplyFilter"); if (bArchFilt != null) bArchFilt.Click += delegate { ApplyArchiveFileFilter(); };
            var cmbMinSz = Ctrl<ComboBox>("CmbArchMinSize"); if (cmbMinSz != null) cmbMinSz.SelectionChanged += delegate { if (_archReportResult != null) ApplyArchiveFileFilter(); };
            var cmbExtF = Ctrl<ComboBox>("CmbArchExtFilter");
            if (cmbExtF != null)
            {
                cmbExtF.SelectionChanged += delegate
                {
                    if (_isUpdatingArchExtCombo || _archReportResult == null) return;
                    ApplyArchiveFileFilter();
                };
                cmbExtF.PreviewKeyDown += delegate(object s, KeyEventArgs e)
                {
                    if (e.Key == Key.Return) { e.Handled = true; ApplyArchiveFileFilter(); }
                };
            }
            var bClrTgt = Ctrl<Button>("BtnArchClearTargetFilter"); if (bClrTgt != null) bClrTgt.Click += delegate { _archTargetFilterKind = ""; _archTargetFilterValue = ""; ApplyArchiveFileFilter(); };

            var chkArchAll = Ctrl<CheckBox>("ChkArchSelectAll");
            if (chkArchAll != null) chkArchAll.Click += delegate
            {
                if (_archFilteredFiles == null) return;
                ArchiveReportEngine.SetAllSelected(_archFilteredFiles, chkArchAll.IsChecked == true);
                var dg = Ctrl<DataGrid>("ArchFilesGrid"); if (dg != null) dg.Items.Refresh();
                UpdateArchSelectedSummary();
            };

            var archFilesGrid = Ctrl<DataGrid>("ArchFilesGrid");
            if (archFilesGrid != null)
            {
                archFilesGrid.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(delegate { UpdateArchSelectedSummary(); }));
                archFilesGrid.AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler(delegate { UpdateArchSelectedSummary(); }));
                archFilesGrid.MouseDoubleClick += delegate(object s, MouseButtonEventArgs e)
                {
                    if (!IsDataRowDoubleClick(e)) return;
                    var it = archFilesGrid.SelectedItem as ArchiveFileItem;
                    if (it != null && !string.IsNullOrWhiteSpace(it.FullPath)) InvokeOpenFileSafe(it.FullPath);
                };
            }

            var archRecGrid = Ctrl<DataGrid>("ArchRecGrid");
            if (archRecGrid != null)
            {
                archRecGrid.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(delegate { UpdateArchRecSelectedSummary(); }));
                archRecGrid.AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler(delegate { UpdateArchRecSelectedSummary(); }));
                archRecGrid.MouseDoubleClick += delegate
                {
                    var it = archRecGrid.SelectedItem as ArchiveRecommendationItem;
                    if (it == null || string.IsNullOrWhiteSpace(it.Target)) return;
                    _archTargetFilterKind = IsChecked("RbArchByExt") ? "Extension" : "Folder";
                    _archTargetFilterValue = it.Target;
                    ApplyArchiveFileFilter();
                };
            }

            var chkRecAll = Ctrl<CheckBox>("ChkArchRecSelectAll");
            if (chkRecAll != null) chkRecAll.Click += delegate
            {
                var list = GetActiveArchRecList();
                if (list == null) return;
                ArchiveReportEngine.SetAllRecSelected(list, chkRecAll.IsChecked == true);
                if (archRecGrid != null) archRecGrid.Items.Refresh();
                UpdateArchRecSelectedSummary();
            };

            var cmbRecTopN = Ctrl<ComboBox>("CmbArchRecTopN");
            if (cmbRecTopN != null) cmbRecTopN.SelectionChanged += delegate
            {
                if (_isUpdatingArchRecN) return;
                var sel = cmbRecTopN.SelectedItem as ComboBoxItem;
                if (sel != null && sel.Tag != null)
                {
                    int n = 0;
                    int.TryParse(Convert.ToString(sel.Tag), out n);
                    _archRecTopN = n;
                    _isUpdatingArchRecN = true;
                    try { var tb = Ctrl<TextBox>("TxtArchRecCustomN"); if (tb != null) tb.Text = ""; }
                    finally { _isUpdatingArchRecN = false; }
                    UpdateArchiveRecommendationsView();
                }
            };

            var txtRecCustom = Ctrl<TextBox>("TxtArchRecCustomN");
            if (txtRecCustom != null)
            {
                Action applyCustomN = delegate
                {
                    if (_isUpdatingArchRecN) return;
                    string raw = (txtRecCustom.Text ?? "").Trim();
                    int n;
                    if (string.IsNullOrEmpty(raw))
                    {
                        var sel = cmbRecTopN != null ? cmbRecTopN.SelectedItem as ComboBoxItem : null;
                        int preset = 0;
                        if (sel != null && sel.Tag != null) int.TryParse(Convert.ToString(sel.Tag), out preset);
                        _archRecTopN = preset;
                        UpdateArchiveRecommendationsView();
                    }
                    else if (int.TryParse(raw, out n) && n > 0)
                    {
                        _archRecTopN = n;
                        UpdateArchiveRecommendationsView();
                    }
                };
                txtRecCustom.TextChanged += delegate { applyCustomN(); };
                txtRecCustom.PreviewKeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Return) { e.Handled = true; applyCustomN(); } };
            }

            var cmbRecPs = Ctrl<ComboBox>("CmbArchRecPageSize");
            if (cmbRecPs != null) cmbRecPs.SelectionChanged += delegate
            {
                var sel = cmbRecPs.SelectedItem as ComboBoxItem;
                if (sel != null && sel.Tag != null)
                {
                    int ps = 25;
                    int.TryParse(Convert.ToString(sel.Tag), out ps);
                    _archRecPageSize = ps;
                    _archRecPageIndex = 1;
                    UpdateArchiveRecPage();
                }
            };
            var bRecF = Ctrl<Button>("BtnArchRecFirst"); if (bRecF != null) bRecF.Click += delegate { if (_archRecPageIndex != 1) { _archRecPageIndex = 1; UpdateArchiveRecPage(); } };
            var bRecP = Ctrl<Button>("BtnArchRecPrev"); if (bRecP != null) bRecP.Click += delegate { if (_archRecPageIndex > 1) { _archRecPageIndex--; UpdateArchiveRecPage(); } };
            var bRecN = Ctrl<Button>("BtnArchRecNext"); if (bRecN != null) bRecN.Click += delegate { _archRecPageIndex++; UpdateArchiveRecPage(); };
            var bRecL = Ctrl<Button>("BtnArchRecLast"); if (bRecL != null) bRecL.Click += delegate { _archRecPageIndex = int.MaxValue; UpdateArchiveRecPage(); };

            var bArchCsv = Ctrl<Button>("BtnArchExportCsv");
            if (bArchCsv != null) bArchCsv.Click += delegate
            {
                if (_archFilteredFiles == null || _archFilteredFiles.Count == 0) return;
                var rows = _archFilteredFiles.Select(f => new Dictionary<string, string>
                {
                    {"Nom", f.Name}, {"Extension", f.Extension}, {"Taille", f.SizeStr}, {"TailleOctets", f.RawSize.ToString()},
                    {"Inactivite", f.AgeStr}, {"Modifie", f.ModifStr}, {"Chemin", f.FullPath}
                }).ToList();
                ExportCsvFrench(rows, new string[] { "Nom","Extension","Taille","TailleOctets","Inactivite","Modifie","Chemin" }, "TreeGauge_Archivage_Eligibles_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
            };

            // Owners / Quotas events (tâche de fond non-bloquante + notifications)
            _ownersTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _ownersTimer.Tick += OnOwnersTimerTick;

            var bOwnCancel = Ctrl<Button>("BtnOwnersCancel"); if (bOwnCancel != null) bOwnCancel.Click += delegate { CancelOwnersAnalysis(false); };
            var bOwnGlobCancel = Ctrl<Button>("BtnOwnersGlobalCancel"); if (bOwnGlobCancel != null) bOwnGlobCancel.Click += delegate { CancelOwnersAnalysis(false); };
            var bOwnGlobGo = Ctrl<Button>("BtnOwnersGlobalGoTab"); if (bOwnGlobGo != null) bOwnGlobGo.Click += delegate { SwitchToOwnersTab(); };
            var bOwnToastGo = Ctrl<Button>("BtnOwnersToastGoTab");
            if (bOwnToastGo != null) bOwnToastGo.Click += delegate
            {
                HideOwnersDoneToast();
                if (_ownersJobNode != null && _ownersJobNode != _activeNode)
                    SelectFolderNode(_ownersJobNode, false, false, false);
                SwitchToOwnersTab();
            };
            var bOwnToastClose = Ctrl<Button>("BtnOwnersToastClose"); if (bOwnToastClose != null) bOwnToastClose.Click += delegate { HideOwnersDoneToast(); };
            var bOwnRef = Ctrl<Button>("BtnOwnersRefresh");
            if (bOwnRef != null) bOwnRef.Click += delegate
            {
                _cachedOwnersKey = "";
                _cachedOwnersResult = null;
                if (_activeNode != null) RenderOwnersTab(_activeNode);
            };

            var txtOwnS = Ctrl<TextBox>("TxtOwnerSearch"); if (txtOwnS != null) txtOwnS.TextChanged += delegate { ApplyOwnersFilter(); };
            var cmbOwnC = Ctrl<ComboBox>("CmbOwnerColdYears"); if (cmbOwnC != null) cmbOwnC.SelectionChanged += delegate { _cachedOwnersKey = ""; _cachedOwnersResult = null; if (_activeNode != null && IsOwnersTabActive()) RenderOwnersTab(_activeNode); };
            var cmbOwnId = Ctrl<ComboBox>("CmbOwnerIdentityMode"); if (cmbOwnId != null) cmbOwnId.SelectionChanged += delegate { _cachedOwnersKey = ""; _cachedOwnersResult = null; if (_activeNode != null && IsOwnersTabActive()) RenderOwnersTab(_activeNode); };
            var cmbOwnAct = Ctrl<ComboBox>("CmbOwnerActivityMode"); if (cmbOwnAct != null) cmbOwnAct.SelectionChanged += delegate { _cachedOwnersKey = ""; _cachedOwnersResult = null; if (_activeNode != null && IsOwnersTabActive()) RenderOwnersTab(_activeNode); };
            var ownGrid = Ctrl<DataGrid>("OwnersGrid");
            if (ownGrid != null) ownGrid.SelectionChanged += delegate
            {
                var row = ownGrid.SelectedItem as OwnerQuotaRow;
                if (row != null && !string.IsNullOrWhiteSpace(row.Owner)) LoadFilesForSelectedOwner(row.Owner);
            };
            var chkOwnCold = Ctrl<CheckBox>("ChkOwnerOnlyCold"); if (chkOwnCold != null) chkOwnCold.Click += delegate { LoadFilesForSelectedOwner(_selectedOwnerName); };
            var chkOwnAll = Ctrl<CheckBox>("ChkOwnerFilesSelectAll");
            if (chkOwnAll != null) chkOwnAll.Click += delegate
            {
                OwnersEngine.SetAllFilesSelected(_ownerFilesAllRows, chkOwnAll.IsChecked == true);
                var g = Ctrl<DataGrid>("OwnerFilesGrid"); if (g != null) g.Items.Refresh();
            };
            var cmbOwnPs = Ctrl<ComboBox>("CmbOwnerFilesPageSize");
            if (cmbOwnPs != null) cmbOwnPs.SelectionChanged += delegate
            {
                var sel = cmbOwnPs.SelectedItem as ComboBoxItem;
                if (sel != null && sel.Tag != null) { _ownerFilesPageSize = int.Parse(Convert.ToString(sel.Tag)); _ownerFilesPageIndex = 1; UpdateOwnerFilesPage(); }
            };
            var bOFirst = Ctrl<Button>("BtnOwnerFilesFirst"); if (bOFirst != null) bOFirst.Click += delegate { if (_ownerFilesPageIndex != 1) { _ownerFilesPageIndex = 1; UpdateOwnerFilesPage(); } };
            var bOPrev = Ctrl<Button>("BtnOwnerFilesPrev"); if (bOPrev != null) bOPrev.Click += delegate { if (_ownerFilesPageIndex > 1) { _ownerFilesPageIndex--; UpdateOwnerFilesPage(); } };
            var bONext = Ctrl<Button>("BtnOwnerFilesNext"); if (bONext != null) bONext.Click += delegate { _ownerFilesPageIndex++; UpdateOwnerFilesPage(); };
            var bOLast = Ctrl<Button>("BtnOwnerFilesLast"); if (bOLast != null) bOLast.Click += delegate { _ownerFilesPageIndex = int.MaxValue; UpdateOwnerFilesPage(); };

            var bOwnDel = Ctrl<Button>("BtnOwnerFilesDeleteChecked");
            if (bOwnDel != null) bOwnDel.Click += delegate { InvokeDeleteOwnerFiles(OwnersEngine.GetSelectedFiles(_ownerFilesAllRows)); };
            var ownFGrid = Ctrl<DataGrid>("OwnerFilesGrid");
            if (ownFGrid != null)
            {
                ownFGrid.SelectionChanged += delegate { SetEnabled("BtnOwnerFilesOpenExplorer", ownFGrid.SelectedItem is OwnerFileItem); };
                ownFGrid.MouseDoubleClick += delegate(object s, MouseButtonEventArgs e)
                {
                    if (!IsDataRowDoubleClick(e)) return;
                    var it = ownFGrid.SelectedItem as OwnerFileItem;
                    if (it != null && !string.IsNullOrWhiteSpace(it.FullPath)) InvokeOpenFileSafe(it.FullPath);
                };
            }
            var bOwnExp = Ctrl<Button>("BtnOwnerFilesOpenExplorer");
            if (bOwnExp != null) bOwnExp.Click += delegate { var it = ownFGrid != null ? ownFGrid.SelectedItem as OwnerFileItem : null; if (it != null) ShellHelper.OpenInExplorer(it.FullPath, false); };
            var bOwnFCsv = Ctrl<Button>("BtnOwnerFilesExportCsv");
            if (bOwnFCsv != null) bOwnFCsv.Click += delegate
            {
                if (_ownerFilesAllRows.Count == 0) return;
                var rows = _ownerFilesAllRows.Select(f => new Dictionary<string, string>
                {
                    {"Proprietaire", _selectedOwnerName}, {"DernierEditeur", f.LastModifiedBy ?? f.Owner ?? ""}, {"Nom", f.Name}, {"Taille", f.SizeStr}, {"TailleOctets", f.RawSize.ToString()},
                    {"Modifie", f.ModifStr}, {"DernierAcces", f.AccessStr}, {"Chemin", f.FullPath}
                }).ToList();
                ExportCsvFrench(rows, new string[] { "Proprietaire","DernierEditeur","Nom","Taille","TailleOctets","Modifie","DernierAcces","Chemin" }, "TreeGauge_Proprietaire_Fichiers_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
            };
            var bOwnCsv = Ctrl<Button>("BtnExportOwnersCsv");
            if (bOwnCsv != null) bOwnCsv.Click += delegate
            {
                if (_filteredOwnersRows.Count == 0) return;
                var rows = _filteredOwnersRows.Select(r => new Dictionary<string, string>
                {
                    {"Proprietaire", r.Owner}, {"DernierEnregistrement", r.LastEditorDisplay ?? "—"}, {"Fichiers", r.FilesCount.ToString()}, {"Volume", r.SizeStr}, {"VolumeOctets", r.RawSize.ToString()},
                    {"PctTotal", r.PctStr}, {"FichiersInactifs", r.ColdFilesCount.ToString()}, {"VolumeInactif", r.ColdSizeStr},
                    {"VolumeInactifOct", r.ColdSize.ToString()}, {"PctInactif", r.ColdPctStr}, {"PlusAncienFichier", r.OldestStr}
                }).ToList();
                ExportCsvFrench(rows, new string[] { "Proprietaire","DernierEnregistrement","Fichiers","Volume","VolumeOctets","PctTotal","FichiersInactifs","VolumeInactif","VolumeInactifOct","PctInactif","PlusAncienFichier" }, "TreeGauge_Proprietaires_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
            };
        }

        // Slider fluide 0..61 :
        //   step 0      -> -1 (Pas d'archivage — 0 %)
        //   step 1..60  -> 1..60 mois (Données plus anciennes que 1 mois .. 6 mois .. 1 an .. 5 ans)
        //   step 61     -> 0  (Archivage complet — 100 % des données archivées)
        internal static int GetMonthsFromCostSliderStep(int step)
        {
            if (step <= 0) return -1;
            if (step >= 61) return 0;
            return step;
        }

        internal static int GetCostSliderStepFromMonths(int months)
        {
            if (months < 0) return 0;
            if (months == 0) return 61;
            if (months > 60) return 60;
            return months;
        }

        internal int GetCostSliderMonths()
        {
            var sld = Ctrl<Slider>("SldCostMonths");
            int step = sld != null ? (int)Math.Round(sld.Value) : 24;
            return GetMonthsFromCostSliderStep(step);
        }

        internal static string FormatCostMonthsLabel(int months)
        {
            if (months < 0) return "Pas d'archivage (0 %)";
            if (months == 0) return "Archivage complet (100 %)";
            int yrs = months / 12, rem = months % 12;
            string main = yrs == 0 ? (rem + " mois")
                : rem == 0 ? (yrs == 1 ? "1 an" : (yrs + " ans"))
                : ((yrs == 1 ? "1 an" : (yrs + " ans")) + " " + rem + " mois");
            return "> " + main + (yrs > 0 ? (" (" + months + " mois)") : "");
        }

        internal void UpdateCostSolutionButtons()
        {
            var items = new Tuple<string, string, string, string, string, string>[]
            {
                Tuple.Create("Filer", "BtnCostSolFiler", "#334155", "#1E293B", "#94A3B8", "#334155"),
                Tuple.Create("SharePoint", "BtnCostSolSharePoint", "#0D9488", "#0F766E", "#5EEAD4", "#0F766E"),
                Tuple.Create("NetApp", "BtnCostSolNetApp", "#2563EB", "#1D4ED8", "#93C5FD", "#1D4ED8")
            };
            foreach (var it in items)
            {
                var btn = Ctrl<Button>(it.Item2);
                if (btn == null) continue;
                bool active = string.Equals(it.Item1, _selectedCostSolution, StringComparison.OrdinalIgnoreCase);
                btn.Background = active ? HexBrush(it.Item3) : HexBrush(_isDarkTheme ? "#323232" : "#FFFFFF");
                btn.Foreground = active ? Brushes.White : HexBrush(_isDarkTheme ? "#E5E7EB" : it.Item6);
                btn.BorderBrush = HexBrush(active ? it.Item4 : it.Item5);
                btn.BorderThickness = new Thickness(1.5);
                btn.FontWeight = FontWeights.SemiBold;
            }
        }

        private static string FormatRateEur(double rate)
        {
            return rate.ToString("0.00#", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));
        }

        private static double CalcNiceAxisMax(double rawMax)
        {
            if (rawMax <= 0.0001) return 1.0;
            double exp = Math.Floor(Math.Log10(rawMax));
            double pow = Math.Pow(10.0, exp);
            double frac = rawMax / pow;
            double nice;
            if (frac <= 1.0) nice = 1.0;
            else if (frac <= 1.25) nice = 1.25;
            else if (frac <= 1.5) nice = 1.5;
            else if (frac <= 2.0) nice = 2.0;
            else if (frac <= 2.5) nice = 2.5;
            else if (frac <= 3.0) nice = 3.0;
            else if (frac <= 4.0) nice = 4.0;
            else if (frac <= 5.0) nice = 5.0;
            else if (frac <= 6.0) nice = 6.0;
            else if (frac <= 8.0) nice = 8.0;
            else nice = 10.0;
            return nice * pow;
        }

        private static string FormatCompactEur(double val)
        {
            if (val >= 1000000.0) return string.Format("{0:N1} M€", val / 1000000.0);
            if (val >= 100.0) return string.Format("{0:N0} €", val);
            return string.Format("{0:N2} €", val);
        }

        private static string FormatAxisEur(double val, double axisMax)
        {
            if (axisMax >= 1000000.0) return string.Format("{0:N1} M€", val / 1000000.0);
            if (axisMax >= 20.0) return string.Format("{0:N0} €", val);
            return string.Format("{0:N2} €", val);
        }

        private static Brush MakeBarGradient(string hexColor, bool dark)
        {
            Color c = (Color)ColorConverter.ConvertFromString(hexColor);
            Color cLight = Color.FromRgb(
                (byte)Math.Min(255, c.R + (dark ? 22 : 18)),
                (byte)Math.Min(255, c.G + (dark ? 22 : 18)),
                (byte)Math.Min(255, c.B + (dark ? 22 : 18)));
            Color cDark = Color.FromRgb(
                (byte)Math.Max(0, c.R - 14),
                (byte)Math.Max(0, c.G - 14),
                (byte)Math.Max(0, c.B - 14));
            var lgb = new LinearGradientBrush(cLight, cDark, 90.0);
            lgb.Freeze();
            return lgb;
        }

        internal string GetSelectedCostChartStyle()
        {
            var cmb = Ctrl<ComboBox>("CmbCostChartStyle");
            var ci = cmb != null ? cmb.SelectedItem as ComboBoxItem : null;
            string tag = ci != null && ci.Tag != null ? Convert.ToString(ci.Tag) : "Double";
            return string.IsNullOrWhiteSpace(tag) ? "Double" : tag;
        }

        internal void SetSelectedCostChartStyle(string styleTag)
        {
            var cmb = Ctrl<ComboBox>("CmbCostChartStyle");
            if (cmb == null) return;
            string target = string.IsNullOrWhiteSpace(styleTag) ? "Double" : styleTag;
            for (int i = 0; i < cmb.Items.Count; i++)
            {
                var ci = cmb.Items[i] as ComboBoxItem;
                if (ci != null && string.Equals(Convert.ToString(ci.Tag), target, StringComparison.OrdinalIgnoreCase))
                { cmb.SelectedIndex = i; return; }
            }
            if (cmb.Items.Count > 0) cmb.SelectedIndex = 0;
        }

        private string BuildScenarioTooltip(CostScenarioBar sc)
        {
            return sc.FullName + "\n" +
                "━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━\n" +
                string.Format("• Total : {0:N2} €/mois  ({1:N2} €/an  |  {2:N2} € sur 3 ans)\n", sc.TotalMonth, sc.TotalYear, sc.Total3Years) +
                string.Format("• Part Stockage Live : {0} ({1:0.#} %) → {2:N2} €/mois ({3:N2} €/an)\n", FormatSize(sc.ActiveBytes), sc.ActivePct, sc.ActiveMonth, sc.ActiveYear) +
                string.Format("• Part Archive : {0} ({1:0.#} %) → {2:N2} €/mois ({3:N2} €/an)\n", FormatSize(sc.ArchiveBytes), sc.ArchivePct, sc.ArchiveMonth, sc.ArchiveYear) +
                (sc.IsReference
                    ? "• Scénario de référence actuel (100 % Filer sans archivage)"
                    : (sc.SavingYearVsFiler >= 0
                        ? string.Format("• Économie vs 100 % Filer : +{0:N2} €/an (+{1:N2} €/mois | {2:0.#} %)\n• Gain cumulé sur 3 ans : +{3:N2} €", sc.SavingYearVsFiler, sc.SavingMonthVsFiler, sc.SavingPctVsFiler, sc.Saving3YVsFiler)
                        : string.Format("• Surcoût vs 100 % Filer : {0:N2} €/an ({1:N2} €/mois | {2:0.#} %)", sc.SavingYearVsFiler, sc.SavingMonthVsFiler, sc.SavingPctVsFiler)));
        }

        private Border BuildSavingsPill(CostScenarioBar sc, bool isEn, string fgMuted)
        {
            string badgeTxt, badgeBg, badgeFg;
            if (sc.IsReference)
            {
                badgeTxt = isEn ? "Baseline" : "Référence";
                badgeBg = _isDarkTheme ? "#334155" : "#E2E8F0";
                badgeFg = _isDarkTheme ? "#E2E8F0" : "#334155";
            }
            else if (sc.SavingYearVsFiler > 0.005)
            {
                badgeTxt = string.Format("-{0:0.#} %", sc.SavingPctVsFiler);
                badgeBg = _isDarkTheme ? "#14532D" : "#DCFCE7";
                badgeFg = _isDarkTheme ? "#86EFAC" : "#15803D";
            }
            else if (sc.SavingYearVsFiler < -0.005)
            {
                badgeTxt = string.Format("+{0:0.#} %", Math.Abs(sc.SavingPctVsFiler));
                badgeBg = _isDarkTheme ? "#451A03" : "#FEF3C7";
                badgeFg = _isDarkTheme ? "#FCD34D" : "#B45309";
            }
            else
            {
                badgeTxt = "0 %";
                badgeBg = _isDarkTheme ? "#334155" : "#F1F5F9";
                badgeFg = fgMuted;
            }
            return new Border
            {
                Background = HexBrush(badgeBg), CornerRadius = new CornerRadius(9),
                Padding = new Thickness(7, 1, 7, 1), HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 2),
                Child = new TextBlock { Text = badgeTxt, FontSize = 10, FontWeight = FontWeights.Bold, Foreground = HexBrush(badgeFg) }
            };
        }

        private void AddBarHitOverlay(Canvas canvas, CostScenarioBar sc, double x, double y, double width, double height)
        {
            var hitRect = new Rectangle
            {
                Width = Math.Max(20.0, width), Height = Math.Max(20.0, height),
                Fill = Brushes.Transparent, ToolTip = BuildScenarioTooltip(sc),
                Cursor = !string.IsNullOrEmpty(sc.SelectableKey) ? Cursors.Hand : Cursors.Arrow
            };
            if (!string.IsNullOrEmpty(sc.SelectableKey))
            {
                string selCap = sc.SelectableKey;
                hitRect.MouseLeftButtonUp += delegate { _selectedCostSolution = selCap; if (_activeNode != null) RenderCostTab(_activeNode); };
            }
            Canvas.SetLeft(hitRect, x); Canvas.SetTop(hitRect, y);
            canvas.Children.Add(hitRect);
        }

        private static System.Windows.Shapes.Path BuildDonutSlice(double cx, double cy, double rOuter, double rInner, double startDeg, double sweepDeg, Brush fill)
        {
            if (sweepDeg <= 0.1) return null;
            if (sweepDeg >= 359.9) sweepDeg = 359.9;
            double a1 = (startDeg - 90.0) * Math.PI / 180.0;
            double a2 = (startDeg + sweepDeg - 90.0) * Math.PI / 180.0;
            bool largeArc = sweepDeg > 180.0;

            Point p1 = new Point(cx + rOuter * Math.Cos(a1), cy + rOuter * Math.Sin(a1));
            Point p2 = new Point(cx + rOuter * Math.Cos(a2), cy + rOuter * Math.Sin(a2));
            Point p3 = new Point(cx + rInner * Math.Cos(a2), cy + rInner * Math.Sin(a2));
            Point p4 = new Point(cx + rInner * Math.Cos(a1), cy + rInner * Math.Sin(a1));

            var fig = new PathFigure { StartPoint = p1, IsClosed = true, IsFilled = true };
            fig.Segments.Add(new ArcSegment(p2, new Size(rOuter, rOuter), 0, largeArc, SweepDirection.Clockwise, true));
            fig.Segments.Add(new LineSegment(p3, true));
            fig.Segments.Add(new ArcSegment(p4, new Size(rInner, rInner), 0, largeArc, SweepDirection.Counterclockwise, true));
            var geo = new PathGeometry();
            geo.Figures.Add(fig);
            return new System.Windows.Shapes.Path { Data = geo, Fill = fill };
        }

        private double _costChartHeaderBottomY = 104.0;

        private void RenderCostStackedChart(List<CostScenarioBar> scenarios, CostScenarioBar focusedBar, long totalBytes, long hotBytes, long coldBytes, double hotPct, double coldPct, double rFiler, double rSp, double rNetApp, double rArchive, int months, bool isMonth, string chartStyle)
        {
            var canvas = Ctrl<Canvas>("Cost3DCanvas");
            var hostB = Ctrl<FrameworkElement>("CostChartHostBorder");
            if (canvas == null || hostB == null) return;
            canvas.Children.Clear();

            bool isEn = (_uiLanguage == "en");
            double w = Math.Max(700.0, hostB.ActualWidth - 2.0);
            double h = Math.Max(500.0, hostB.ActualHeight - 2.0);
            canvas.Width = w;
            canvas.Height = h;

            string fgMain = _isDarkTheme ? "#F8FAFC" : "#0F172A";
            string fgMuted = _isDarkTheme ? "#9CA3AF" : "#475569";
            string gridStroke = _isDarkTheme ? "#3A3F4B" : "#E2E8F0";
            string axisStroke = _isDarkTheme ? "#64748B" : "#94A3B8";
            string unitLbl = isMonth ? (isEn ? "€/mo" : "€/mois") : (isEn ? "€/yr" : "€/an");

            // --- EN-TÊTE STRUCTURÉ ET AÉRÉ (SANS CHEVAUCHEMENT POSSIBLE) ---
            string modeTitle;
            if (chartStyle == "Double")
                modeTitle = isEn ? ("5-Scenario Dual View — Volume vs Cost (" + unitLbl + ")") : ("Comparatif 5 scénarios — Volume + Coût (" + unitLbl + ")");
            else if (chartStyle == "Balanced")
                modeTitle = isEn ? ("5-Scenario Balanced Scale (√) — Archive Zoom (" + unitLbl + ")") : ("Comparatif 5 scénarios — Échelle √ Zoom Archive (" + unitLbl + ")");
            else if (chartStyle == "Waterfall")
                modeTitle = isEn ? ("5-Scenario Cost + Archive + Savings (" + unitLbl + ")") : ("Comparatif 5 scénarios — Coût Live + Archive + Économie (" + unitLbl + ")");
            else if (chartStyle == "DonutSplit")
                modeTitle = isEn ? ("Live vs Archive Split + 5-Scenario Costs (" + unitLbl + ")") : ("Répartition Live / Archive + Comparatif 5 scénarios (" + unitLbl + ")");
            else
                modeTitle = isEn ? "5-Scenario Volume Split — Live vs Archivable (GB)" : "Comparatif 5 scénarios — Volume Live vs Archivable (Go)";

            string cleanAge = (FormatCostMonthsLabel(months) ?? "").TrimStart('>', ' ');
            string subText = months < 0
                ? (isEn ? "No archiving (0% archived — 100% Live)" : "Aucun archivage (0 % archivé — 100 % Live)")
                : months == 0
                    ? (isEn ? "100% archived — all data moved to Archive" : "Toutes les données archivées (100 % Archive — 0 % Live)")
                    : (isEn
                        ? string.Format("Data older than {0} : Live {1:0.#}% ({2})  |  Archivable {3:0.#}% ({4})", cleanAge, hotPct, FormatSize(hotBytes), coldPct, FormatSize(coldBytes))
                        : string.Format("Données plus anciennes que {0} : Live {1:0.#} % ({2})  |  Archivable {3:0.#} % ({4})", cleanAge, hotPct, FormatSize(hotBytes), coldPct, FormatSize(coldBytes)));

            var headerRoot = new StackPanel { Width = Math.Max(320.0, w - 32.0) };
            var topDock = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 10) };

            if (focusedBar != null)
            {
                bool hasSaving = focusedBar.SavingYearVsFiler > 0.005;
                var badgeSp = new StackPanel();
                string l1 = hasSaving
                    ? string.Format(isEn ? "💰 Gain {0} vs Filer: +{1:N2} €/yr ({2:0.#}%)" : "💰 Gain {0} vs Filer : +{1:N2} €/an ({2:0.#} %)", focusedBar.FullName, focusedBar.SavingYearVsFiler, focusedBar.SavingPctVsFiler)
                    : (isEn ? (focusedBar.FullName + ": 0.00 €/yr saved vs Filer") : (focusedBar.FullName + " : 0,00 €/an vs Filer actuel"));
                string l2 = hasSaving
                    ? string.Format(isEn ? "{0:N2} €/mo saved  •  3-year saving: {1:N2} €" : "Soit {0:N2} €/mois  •  Sur 3 ans : {1:N2} € économisés", focusedBar.SavingMonthVsFiler, focusedBar.Saving3YVsFiler)
                    : (isEn ? "Move the slider to simulate archiving savings" : "Déplacez le curseur d'archivage pour simuler les gains");

                badgeSp.Children.Add(new TextBlock { Text = l1, FontSize = 12.5, FontWeight = FontWeights.Bold, Foreground = HexBrush(hasSaving ? (_isDarkTheme ? "#86EFAC" : "#14532D") : (_isDarkTheme ? "#CBD5E1" : "#475569")) });
                badgeSp.Children.Add(new TextBlock { Text = l2, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = HexBrush(hasSaving ? (_isDarkTheme ? "#4ADE80" : "#15803D") : fgMuted), Margin = new Thickness(0, 2, 0, 0) });
                var badge = new Border
                {
                    Background = HexBrush(hasSaving ? (_isDarkTheme ? "#163526" : "#DCFCE7") : (_isDarkTheme ? "#2B2F3A" : "#F1F5F9")),
                    BorderBrush = HexBrush(hasSaving ? (_isDarkTheme ? "#22C55E" : "#16A34A") : (_isDarkTheme ? "#4B5563" : "#94A3B8")),
                    BorderThickness = new Thickness(1.3), CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(13, 6, 13, 6), Margin = new Thickness(18, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center, Child = badgeSp
                };
                DockPanel.SetDock(badge, Dock.Right);
                topDock.Children.Add(badge);
            }

            var leftTextSp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            leftTextSp.Children.Add(new TextBlock { Text = modeTitle, FontSize = 14.5, FontWeight = FontWeights.Bold, Foreground = HexBrush(fgMain), TextTrimming = TextTrimming.CharacterEllipsis });
            leftTextSp.Children.Add(new TextBlock { Text = subText, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = HexBrush(fgMuted), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 0) });
            topDock.Children.Add(leftTextSp);
            headerRoot.Children.Add(topDock);

            // --- LÉGENDE COULEURS SUR UNE LIGNE DÉDIÉE AÉRÉE ---
            var legendPanel = new WrapPanel { Orientation = Orientation.Horizontal };
            var legItems = new List<Tuple<string, string>>
            {
                Tuple.Create("#475569", "Filer (" + FormatRateEur(rFiler) + " €/Go/m)"),
                Tuple.Create("#0D9488", "SharePoint (" + FormatRateEur(rSp) + " €/Go/m)"),
                Tuple.Create("#2563EB", "NetApp (" + FormatRateEur(rNetApp) + " €/Go/m)"),
                Tuple.Create("#8B5CF6", "Archive (" + FormatRateEur(rArchive) + " €/Go/m)")
            };
            if (chartStyle == "Double" || chartStyle == "Waterfall")
                legItems.Add(Tuple.Create("#10B981", isEn ? "Savings vs Filer" : "Économie vs Filer"));
            foreach (var li in legItems)
            {
                var itemSp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 18, 2) };
                itemSp.Children.Add(new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(3), Background = HexBrush(li.Item1), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
                itemSp.Children.Add(new TextBlock { Text = li.Item2, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = HexBrush(fgMuted), VerticalAlignment = VerticalAlignment.Center });
                legendPanel.Children.Add(itemSp);
            }
            var legendBorder = new Border
            {
                BorderBrush = HexBrush(gridStroke),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 0, 0, 8),
                Child = legendPanel
            };
            headerRoot.Children.Add(legendBorder);

            headerRoot.Measure(new Size(headerRoot.Width, double.PositiveInfinity));
            Canvas.SetLeft(headerRoot, 16);
            Canvas.SetTop(headerRoot, 10);
            canvas.Children.Add(headerRoot);
            _costChartHeaderBottomY = 10.0 + headerRoot.DesiredSize.Height;

            // --- DISPATCH VERS LA VISUALISATION CHOISIE ---
            if (chartStyle == "DonutSplit")
            {
                RenderChartDonutAndBars(canvas, scenarios, totalBytes, hotBytes, coldBytes, hotPct, coldPct, isMonth, isEn, w, h, fgMain, fgMuted, gridStroke);
                return;
            }
            if (chartStyle == "Double")
            {
                RenderChartDualBar(canvas, scenarios, isMonth, isEn, w, h, fgMain, fgMuted, gridStroke, axisStroke);
                return;
            }
            if (chartStyle == "Waterfall")
            {
                RenderChartWaterfallSavings(canvas, scenarios, isMonth, isEn, w, h, fgMain, fgMuted, gridStroke, axisStroke);
                return;
            }
            if (chartStyle == "Volume")
            {
                RenderChartPureVolume(canvas, scenarios, totalBytes, isMonth, isEn, w, h, fgMain, fgMuted, gridStroke, axisStroke);
                return;
            }
            // Balanced (Échelle √ Zoom Archive)
            RenderChartBalancedStacked(canvas, scenarios, isMonth, isEn, w, h, fgMain, fgMuted, gridStroke, axisStroke);
        }

        // VUE 1 (PAR DÉFAUT) : DOUBLE BARRE — VOLUME (LIVE / ARCHIVE) CÔTE À CÔTE AVEC COÛT + ÉCONOMIE
        private void RenderChartDualBar(Canvas canvas, List<CostScenarioBar> scenarios, bool isMonth, bool isEn, double w, double h, string fgMain, string fgMuted, string gridStroke, string axisStroke)
        {
            double leftX = 64.0, rightX = w - 82.0;
            double plotTopY = _costChartHeaderBottomY + 56.0, baseY = h - 54.0;
            double plotH = Math.Max(180.0, baseY - plotTopY);
            double plotW = Math.Max(280.0, rightX - leftX);

            double rawMaxCost = Math.Max(0.01, scenarios.Max(s => isMonth ? s.TotalMonth : s.TotalYear));
            double axisMax = CalcNiceAxisMax(rawMaxCost);
            double refVal = scenarios.Count > 0 ? (isMonth ? scenarios[0].TotalMonth : scenarios[0].TotalYear) : 0.0;
            double refH = (refVal / axisMax) * plotH;

            // En-têtes d'axes gauche (Volume %) et droite (Coût €)
            var leftHdr = new TextBlock { Text = "Volume %", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = HexBrush("#8B5CF6"), Width = leftX - 6, TextAlignment = TextAlignment.Right };
            Canvas.SetLeft(leftHdr, 2); Canvas.SetTop(leftHdr, plotTopY - 24); canvas.Children.Add(leftHdr);
            var rightHdr = new TextBlock { Text = isMonth ? "Coût €/m" : "Coût €/an", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = HexBrush("#10B981") };
            Canvas.SetLeft(rightHdr, rightX + 8); Canvas.SetTop(rightHdr, plotTopY - 24); canvas.Children.Add(rightHdr);

            for (int t = 0; t <= 4; t++)
            {
                double frac = t / 4.0;
                double y = baseY - frac * plotH;
                canvas.Children.Add(new Line
                {
                    X1 = leftX, X2 = rightX, Y1 = y, Y2 = y,
                    Stroke = HexBrush(t == 0 ? axisStroke : gridStroke),
                    StrokeThickness = t == 0 ? 1.4 : 1.0,
                    StrokeDashArray = t == 0 ? null : new DoubleCollection(new double[] { 3.0, 3.0 })
                });
                var yL = new TextBlock { Text = (int)(frac * 100) + " %", FontSize = 11, Foreground = HexBrush(fgMuted), Width = leftX - 10, TextAlignment = TextAlignment.Right };
                Canvas.SetLeft(yL, 2); Canvas.SetTop(yL, y - 8); canvas.Children.Add(yL);
                var yR = new TextBlock { Text = FormatAxisEur(frac * axisMax, axisMax), FontSize = 11, Foreground = HexBrush(fgMuted) };
                Canvas.SetLeft(yR, rightX + 8); Canvas.SetTop(yR, y - 8); canvas.Children.Add(yR);
            }

            if (refVal > 0.001)
            {
                double yRef = baseY - refH;
                canvas.Children.Add(new Line
                {
                    X1 = leftX, X2 = rightX, Y1 = yRef, Y2 = yRef,
                    Stroke = HexBrush(_isDarkTheme ? "#F87171" : "#DC2626"), StrokeThickness = 1.2, Opacity = 0.70,
                    StrokeDashArray = new DoubleCollection(new double[] { 5.0, 4.0 })
                });
            }

            double slotW = plotW / scenarios.Count;
            double pairGap = 8.0;
            double barW = Math.Min(72.0, Math.Max(38.0, (slotW * 0.72 - pairGap) / 2.0));
            double pairW = barW * 2.0 + pairGap;

            for (int i = 0; i < scenarios.Count; i++)
            {
                var sc = scenarios[i];
                double cx = leftX + i * slotW + slotW / 2.0;
                double xVol = cx - pairW / 2.0;
                double xCost = xVol + barW + pairGap;

                bool isFocused = !string.IsNullOrEmpty(sc.SelectableKey) && string.Equals(sc.SelectableKey, _selectedCostSolution, StringComparison.OrdinalIgnoreCase);
                if (isFocused)
                {
                    var hl = new Border
                    {
                        Width = Math.Min(slotW - 6.0, pairW + 22.0), Height = plotH + 48.0,
                        CornerRadius = new CornerRadius(8, 8, 0, 0),
                        Background = HexBrush(_isDarkTheme ? "#1E293B" : "#EFF6FF"),
                        BorderBrush = HexBrush(sc.ActiveColor), BorderThickness = new Thickness(1, 1, 1, 0),
                        Opacity = _isDarkTheme ? 0.40 : 0.50
                    };
                    Canvas.SetLeft(hl, cx - hl.Width / 2.0); Canvas.SetTop(hl, baseY - hl.Height); canvas.Children.Add(hl);
                }

                // --- BARRE GAUCHE : VOLUME 100 % (PART LIVE + PART ARCHIVE BIEN VISIBLE !) ---
                double hVolLive = plotH * (sc.ActivePct / 100.0);
                double hVolArch = plotH * (sc.ArchivePct / 100.0);
                if (hVolLive > 0.5)
                {
                    var rLive = new Border
                    {
                        Width = barW, Height = hVolLive,
                        Background = MakeBarGradient(sc.ActiveColor, _isDarkTheme),
                        CornerRadius = hVolArch <= 0.5 ? new CornerRadius(5, 5, 0, 0) : new CornerRadius(0)
                    };
                    Canvas.SetLeft(rLive, xVol); Canvas.SetTop(rLive, baseY - hVolLive); canvas.Children.Add(rLive);
                    if (hVolLive >= 22.0)
                    {
                        string lbl = hVolLive >= 36.0 ? (sc.ActivePct.ToString("0.#") + "%\n" + FormatSize(sc.ActiveBytes)) : (sc.ActivePct.ToString("0.#") + "%");
                        var tb = new TextBlock { Text = lbl, FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextAlignment = TextAlignment.Center, Width = barW - 2 };
                        tb.Measure(new Size(barW - 2, double.PositiveInfinity));
                        Canvas.SetLeft(tb, xVol + 1); Canvas.SetTop(tb, baseY - hVolLive + (hVolLive - tb.DesiredSize.Height) / 2.0); canvas.Children.Add(tb);
                    }
                }
                if (hVolArch > 0.5)
                {
                    var rArch = new Border
                    {
                        Width = barW, Height = hVolArch,
                        Background = MakeBarGradient(sc.ArchiveColor, _isDarkTheme),
                        CornerRadius = new CornerRadius(5, 5, 0, 0),
                        BorderBrush = hVolLive > 0.5 ? HexBrush(_isDarkTheme ? "#1E293B" : "#FFFFFF") : Brushes.Transparent,
                        BorderThickness = hVolLive > 0.5 ? new Thickness(0, 0, 0, 1.4) : new Thickness(0)
                    };
                    Canvas.SetLeft(rArch, xVol); Canvas.SetTop(rArch, baseY - hVolLive - hVolArch); canvas.Children.Add(rArch);
                    if (hVolArch >= 20.0)
                    {
                        string lbl = hVolArch >= 50.0
                            ? ("Arch.\n" + sc.ArchivePct.ToString("0.#") + "%\n" + FormatSize(sc.ArchiveBytes))
                            : (hVolArch >= 34.0
                                ? (sc.ArchivePct.ToString("0.#") + "%\n" + FormatSize(sc.ArchiveBytes))
                                : (sc.ArchivePct.ToString("0.#") + "%"));
                        var tb = new TextBlock { Text = lbl, FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextAlignment = TextAlignment.Center, Width = barW - 2 };
                        tb.Measure(new Size(barW - 2, double.PositiveInfinity));
                        Canvas.SetLeft(tb, xVol + 1); Canvas.SetTop(tb, baseY - hVolLive - hVolArch + (hVolArch - tb.DesiredSize.Height) / 2.0); canvas.Children.Add(tb);
                    }
                }

                // --- BARRE DROITE : COÛT EMPILÉ + ZONE ÉCONOMIE EN VERT ---
                double actCost = isMonth ? sc.ActiveMonth : sc.ActiveYear;
                double archCost = isMonth ? sc.ArchiveMonth : sc.ArchiveYear;
                double totCost = actCost + archCost;
                double hCostTot = totCost > 0.0001 ? Math.Max(8.0, (totCost / axisMax) * plotH) : 0.0;
                double hCostAct = 0.0, hCostArch = 0.0;
                if (hCostTot > 0)
                {
                    if (actCost > 0.0001 && archCost > 0.0001)
                    {
                        hCostArch = Math.Max(5.0, (archCost / totCost) * hCostTot);
                        hCostAct = Math.Max(3.0, hCostTot - hCostArch);
                    }
                    else if (actCost > 0.0001) hCostAct = hCostTot;
                    else hCostArch = hCostTot;
                }

                // Zone Économie (vert translucide) entre le haut du coût et la ligne de référence Filer
                double savingH = (!sc.IsReference && refH > hCostTot + 10.0) ? (refH - hCostTot) : 0.0;
                if (savingH > 10.0)
                {
                    var savBox = new Border
                    {
                        Width = barW, Height = savingH,
                        Background = HexBrush(_isDarkTheme ? "#163526" : "#DCFCE7"),
                        BorderBrush = HexBrush(_isDarkTheme ? "#22C55E" : "#16A34A"),
                        BorderThickness = new Thickness(1.2, 1.2, 1.2, 0),
                        CornerRadius = new CornerRadius(5, 5, 0, 0),
                        Opacity = 0.90
                    };
                    Canvas.SetLeft(savBox, xCost); Canvas.SetTop(savBox, baseY - refH); canvas.Children.Add(savBox);
                    if (savingH >= 22.0)
                    {
                        double savDisp = isMonth ? sc.SavingMonthVsFiler : sc.SavingYearVsFiler;
                        string sTxt = savingH >= 52.0
                            ? ("Gain\n+" + sc.SavingPctVsFiler.ToString("0.#") + "%\n+" + FormatCompactEur(savDisp))
                            : (savingH >= 34.0
                                ? ("Gain\n+" + sc.SavingPctVsFiler.ToString("0.#") + "%")
                                : ("+" + sc.SavingPctVsFiler.ToString("0.#") + "%"));
                        var stb = new TextBlock { Text = sTxt, FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = HexBrush(_isDarkTheme ? "#86EFAC" : "#15803D"), TextAlignment = TextAlignment.Center, Width = barW - 2 };
                        stb.Measure(new Size(barW - 2, double.PositiveInfinity));
                        Canvas.SetLeft(stb, xCost + 1); Canvas.SetTop(stb, baseY - refH + (savingH - stb.DesiredSize.Height) / 2.0); canvas.Children.Add(stb);
                    }
                }

                if (hCostAct > 0.5)
                {
                    var cAct = new Border
                    {
                        Width = barW, Height = hCostAct,
                        Background = MakeBarGradient(sc.ActiveColor, _isDarkTheme),
                        CornerRadius = (hCostArch <= 0.5 && savingH <= 10.0) ? new CornerRadius(5, 5, 0, 0) : new CornerRadius(0)
                    };
                    Canvas.SetLeft(cAct, xCost); Canvas.SetTop(cAct, baseY - hCostAct); canvas.Children.Add(cAct);
                    if (hCostAct >= 18.0)
                    {
                        var tb = new TextBlock { Text = FormatCompactEur(actCost), FontSize = 9, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextAlignment = TextAlignment.Center, Width = barW - 2 };
                        tb.Measure(new Size(barW - 2, double.PositiveInfinity));
                        Canvas.SetLeft(tb, xCost + 1); Canvas.SetTop(tb, baseY - hCostAct + (hCostAct - tb.DesiredSize.Height) / 2.0); canvas.Children.Add(tb);
                    }
                }
                if (hCostArch > 0.5)
                {
                    var cArch = new Border
                    {
                        Width = barW, Height = hCostArch,
                        Background = MakeBarGradient(sc.ArchiveColor, _isDarkTheme),
                        CornerRadius = savingH <= 10.0 ? new CornerRadius(5, 5, 0, 0) : new CornerRadius(0),
                        BorderBrush = hCostAct > 0.5 ? HexBrush(_isDarkTheme ? "#1E293B" : "#FFFFFF") : Brushes.Transparent,
                        BorderThickness = hCostAct > 0.5 ? new Thickness(0, 0, 0, 1.0) : new Thickness(0)
                    };
                    Canvas.SetLeft(cArch, xCost); Canvas.SetTop(cArch, baseY - hCostAct - hCostArch); canvas.Children.Add(cArch);
                }

                // Mini légendes sous les 2 barres ("Vol." | "Coût")
                var subVol = new TextBlock { Text = "Vol.", FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = HexBrush("#8B5CF6"), Width = barW, TextAlignment = TextAlignment.Center };
                Canvas.SetLeft(subVol, xVol); Canvas.SetTop(subVol, baseY + 3); canvas.Children.Add(subVol);
                var subCost = new TextBlock { Text = isEn ? "Cost" : "Coût", FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = HexBrush("#10B981"), Width = barW, TextAlignment = TextAlignment.Center };
                Canvas.SetLeft(subCost, xCost); Canvas.SetTop(subCost, baseY + 3); canvas.Children.Add(subCost);

                // Callout synthèse au-dessus du duo
                var calloutSp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                calloutSp.Children.Add(BuildSavingsPill(sc, isEn, fgMuted));
                string lineMain = isMonth ? string.Format("{0:N2} €/m", sc.TotalMonth) : string.Format("{0:N2} €/an", sc.TotalYear);
                calloutSp.Children.Add(new TextBlock { Text = lineMain, FontSize = 12.5, FontWeight = FontWeights.Bold, Foreground = HexBrush(fgMain), TextAlignment = TextAlignment.Center });
                calloutSp.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(calloutSp, cx - calloutSp.DesiredSize.Width / 2.0);
                Canvas.SetTop(calloutSp, Math.Max(_costChartHeaderBottomY + 8.0, plotTopY - calloutSp.DesiredSize.Height - 6.0));
                canvas.Children.Add(calloutSp);

                // Label scénario en bas
                var botLbl = new TextBlock
                {
                    Text = sc.AxisLabel.Replace("\n", " "), FontSize = 12,
                    FontWeight = isFocused ? FontWeights.Bold : FontWeights.SemiBold,
                    TextAlignment = TextAlignment.Center, Width = Math.Max(40, slotW - 4),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = HexBrush(isFocused ? sc.ActiveColor : fgMain)
                };
                Canvas.SetLeft(botLbl, cx - (slotW - 4) / 2.0); Canvas.SetTop(botLbl, baseY + 20); canvas.Children.Add(botLbl);

                AddBarHitOverlay(canvas, sc, cx - pairW / 2.0 - 6.0, plotTopY - 40.0, pairW + 12.0, plotH + 72.0);
            }
        }

        // VUE 2 : EMPILÉ ÉCHELLE ÉQUILIBRÉE √ (ZOOM ARCHIVE — SEGMENT ARCHIVE TOUJOURS LISIBLE)
        private void RenderChartBalancedStacked(Canvas canvas, List<CostScenarioBar> scenarios, bool isMonth, bool isEn, double w, double h, string fgMain, string fgMuted, string gridStroke, string axisStroke)
        {
            double leftX = 84.0, rightX = w - 20.0;
            double plotTopY = _costChartHeaderBottomY + 56.0, baseY = h - 54.0;
            double plotH = Math.Max(180.0, baseY - plotTopY);
            double plotW = Math.Max(260.0, rightX - leftX);

            double rawMax = Math.Max(0.01, scenarios.Max(s => isMonth ? s.TotalMonth : s.TotalYear));
            double axisMax = CalcNiceAxisMax(rawMax);
            Func<double, double> mapSqrt = delegate(double v) { return v <= 0 ? 0.0 : Math.Sqrt(Math.Min(axisMax, v) / axisMax) * plotH; };

            var scaleNote = new TextBlock { Text = isEn ? "√ Scale" : "Échelle √", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = HexBrush("#8B5CF6"), Width = leftX - 10, TextAlignment = TextAlignment.Right };
            Canvas.SetLeft(scaleNote, 2); Canvas.SetTop(scaleNote, plotTopY - 24); canvas.Children.Add(scaleNote);

            for (int t = 0; t <= 4; t++)
            {
                double frac = t / 4.0;
                double y = baseY - frac * plotH;
                double valAtTick = frac * frac * axisMax; // inverse of sqrt
                canvas.Children.Add(new Line
                {
                    X1 = leftX, X2 = rightX, Y1 = y, Y2 = y,
                    Stroke = HexBrush(t == 0 ? axisStroke : gridStroke),
                    StrokeThickness = t == 0 ? 1.4 : 1.0,
                    StrokeDashArray = t == 0 ? null : new DoubleCollection(new double[] { 3.0, 3.0 })
                });
                var yLbl = new TextBlock { Text = FormatAxisEur(valAtTick, axisMax), FontSize = 11, Foreground = HexBrush(fgMuted), Width = leftX - 10, TextAlignment = TextAlignment.Right };
                Canvas.SetLeft(yLbl, 4); Canvas.SetTop(yLbl, y - 8); canvas.Children.Add(yLbl);
            }

            if (scenarios.Count > 0)
            {
                double refVal = isMonth ? scenarios[0].TotalMonth : scenarios[0].TotalYear;
                if (refVal > 0.001)
                {
                    double yRef = baseY - mapSqrt(refVal);
                    canvas.Children.Add(new Line { X1 = leftX, X2 = rightX, Y1 = yRef, Y2 = yRef, Stroke = HexBrush(_isDarkTheme ? "#F87171" : "#DC2626"), StrokeThickness = 1.2, Opacity = 0.70, StrokeDashArray = new DoubleCollection(new double[] { 5.0, 4.0 }) });
                }
            }

            double slotW = plotW / scenarios.Count;
            double barW = Math.Min(138.0, Math.Max(78.0, slotW * 0.62));

            for (int i = 0; i < scenarios.Count; i++)
            {
                var sc = scenarios[i];
                double cx = leftX + i * slotW + slotW / 2.0;
                double x = cx - barW / 2.0;

                double actVal = isMonth ? sc.ActiveMonth : sc.ActiveYear;
                double archVal = isMonth ? sc.ArchiveMonth : sc.ArchiveYear;
                double totVal = actVal + archVal;
                double hTotal = totVal > 0.0001 ? Math.Max(24.0, mapSqrt(totVal)) : 0.0;

                double hActive = 0.0, hArchive = 0.0;
                if (hTotal > 0)
                {
                    if (actVal > 0.0001 && archVal > 0.0001)
                    {
                        // Part Archive amplifiée en racine carrée + plancher 26 px pour une lecture toujours nette
                        double sAct = Math.Sqrt(actVal), sArch = Math.Sqrt(archVal);
                        hArchive = Math.Max(26.0, hTotal * (sArch / (sAct + sArch)));
                        if (hArchive > hTotal - 18.0) { hTotal = Math.Min(plotH, hArchive + 22.0); }
                        hActive = Math.Max(18.0, hTotal - hArchive);
                    }
                    else if (actVal > 0.0001) hActive = hTotal;
                    else hArchive = Math.Max(26.0, hTotal);
                }

                bool isFocused = !string.IsNullOrEmpty(sc.SelectableKey) && string.Equals(sc.SelectableKey, _selectedCostSolution, StringComparison.OrdinalIgnoreCase);
                if (isFocused)
                {
                    var hl = new Border
                    {
                        Width = Math.Min(slotW - 8.0, barW + 24.0), Height = plotH + 22.0,
                        CornerRadius = new CornerRadius(8, 8, 0, 0),
                        Background = HexBrush(_isDarkTheme ? "#1E293B" : "#EFF6FF"),
                        BorderBrush = HexBrush(sc.ActiveColor), BorderThickness = new Thickness(1, 1, 1, 0),
                        Opacity = _isDarkTheme ? 0.40 : 0.50
                    };
                    Canvas.SetLeft(hl, cx - hl.Width / 2.0); Canvas.SetTop(hl, baseY - hl.Height); canvas.Children.Add(hl);
                }

                double topBarY = baseY - (hActive + hArchive);
                if (hActive > 0.5)
                {
                    var rAct = new Border { Width = barW, Height = hActive, Background = MakeBarGradient(sc.ActiveColor, _isDarkTheme), CornerRadius = hArchive <= 0.5 ? new CornerRadius(5, 5, 0, 0) : new CornerRadius(0) };
                    Canvas.SetLeft(rAct, x); Canvas.SetTop(rAct, baseY - hActive); canvas.Children.Add(rAct);
                    if (hActive >= 18.0)
                    {
                        string lbl = hActive >= 32.0 ? (FormatCompactEur(actVal) + "\nLive " + sc.ActivePct.ToString("0.#") + "%") : FormatCompactEur(actVal);
                        var tb = new TextBlock { Text = lbl, FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextAlignment = TextAlignment.Center, Width = barW - 4 };
                        tb.Measure(new Size(barW - 4, double.PositiveInfinity));
                        Canvas.SetLeft(tb, x + 2); Canvas.SetTop(tb, baseY - hActive + (hActive - tb.DesiredSize.Height) / 2.0); canvas.Children.Add(tb);
                    }
                }
                if (hArchive > 0.5)
                {
                    var rArch = new Border
                    {
                        Width = barW, Height = hArchive,
                        Background = MakeBarGradient(sc.ArchiveColor, _isDarkTheme),
                        CornerRadius = new CornerRadius(5, 5, 0, 0),
                        BorderBrush = hActive > 0.5 ? HexBrush(_isDarkTheme ? "#1E293B" : "#FFFFFF") : Brushes.Transparent,
                        BorderThickness = hActive > 0.5 ? new Thickness(0, 0, 0, 1.5) : new Thickness(0)
                    };
                    Canvas.SetLeft(rArch, x); Canvas.SetTop(rArch, baseY - hActive - hArchive); canvas.Children.Add(rArch);
                    string lbl = hArchive >= 30.0 ? ("Arch. " + FormatCompactEur(archVal) + "\n(" + sc.ArchivePct.ToString("0.#") + "% vol.)") : ("Arch. " + FormatCompactEur(archVal));
                    var tb = new TextBlock { Text = lbl, FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextAlignment = TextAlignment.Center, Width = barW - 4 };
                    tb.Measure(new Size(barW - 4, double.PositiveInfinity));
                    Canvas.SetLeft(tb, x + 2); Canvas.SetTop(tb, baseY - hActive - hArchive + (hArchive - tb.DesiredSize.Height) / 2.0); canvas.Children.Add(tb);
                }

                var calloutSp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                calloutSp.Children.Add(BuildSavingsPill(sc, isEn, fgMuted));
                string lineMain = isMonth ? string.Format("{0:N2} €/m", sc.TotalMonth) : string.Format("{0:N2} €/an", sc.TotalYear);
                string lineSub = isMonth ? string.Format("({0:N2} €/an)", sc.TotalYear) : string.Format("({0:N2} €/mois)", sc.TotalMonth);
                calloutSp.Children.Add(new TextBlock { Text = lineMain, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = HexBrush(fgMain), TextAlignment = TextAlignment.Center });
                calloutSp.Children.Add(new TextBlock { Text = lineSub, FontSize = 9.5, Foreground = HexBrush(fgMuted), TextAlignment = TextAlignment.Center });
                calloutSp.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double calloutY = Math.Max(_costChartHeaderBottomY + 8.0, topBarY - calloutSp.DesiredSize.Height - 4.0);
                Canvas.SetLeft(calloutSp, cx - calloutSp.DesiredSize.Width / 2.0); Canvas.SetTop(calloutSp, calloutY); canvas.Children.Add(calloutSp);

                var botLbl = new TextBlock { Text = sc.AxisLabel, FontSize = 11, FontWeight = isFocused ? FontWeights.Bold : FontWeights.SemiBold, TextAlignment = TextAlignment.Center, Width = Math.Max(40, slotW - 6), Foreground = HexBrush(isFocused ? sc.ActiveColor : fgMain) };
                Canvas.SetLeft(botLbl, cx - (slotW - 6) / 2.0); Canvas.SetTop(botLbl, baseY + 6); canvas.Children.Add(botLbl);

                AddBarHitOverlay(canvas, sc, cx - barW / 2.0 - 8.0, calloutY, barW + 16.0, baseY - calloutY + 38.0);
            }
        }

        // VUE 3 : DÉCOMPOSITION COÛT LIVE + ARCHIVE + ÉCONOMIE (PLAFOND 100 % FILER)
        private void RenderChartWaterfallSavings(Canvas canvas, List<CostScenarioBar> scenarios, bool isMonth, bool isEn, double w, double h, string fgMain, string fgMuted, string gridStroke, string axisStroke)
        {
            double leftX = 84.0, rightX = w - 20.0;
            double plotTopY = _costChartHeaderBottomY + 56.0, baseY = h - 54.0;
            double plotH = Math.Max(180.0, baseY - plotTopY);
            double plotW = Math.Max(260.0, rightX - leftX);

            double refVal = Math.Max(0.01, scenarios.Count > 0 ? (isMonth ? scenarios[0].TotalMonth : scenarios[0].TotalYear) : 0.01);
            double rawMax = Math.Max(refVal, scenarios.Max(s => isMonth ? s.TotalMonth : s.TotalYear));
            double axisMax = CalcNiceAxisMax(rawMax);
            double refH = (refVal / axisMax) * plotH;

            for (int t = 0; t <= 4; t++)
            {
                double frac = t / 4.0;
                double y = baseY - frac * plotH;
                canvas.Children.Add(new Line { X1 = leftX, X2 = rightX, Y1 = y, Y2 = y, Stroke = HexBrush(t == 0 ? axisStroke : gridStroke), StrokeThickness = t == 0 ? 1.4 : 1.0, StrokeDashArray = t == 0 ? null : new DoubleCollection(new double[] { 3.0, 3.0 }) });
                var yLbl = new TextBlock { Text = FormatAxisEur(frac * axisMax, axisMax), FontSize = 11, Foreground = HexBrush(fgMuted), Width = leftX - 10, TextAlignment = TextAlignment.Right };
                Canvas.SetLeft(yLbl, 4); Canvas.SetTop(yLbl, y - 8); canvas.Children.Add(yLbl);
            }

            double slotW = plotW / scenarios.Count;
            double barW = Math.Min(138.0, Math.Max(80.0, slotW * 0.62));

            for (int i = 0; i < scenarios.Count; i++)
            {
                var sc = scenarios[i];
                double cx = leftX + i * slotW + slotW / 2.0;
                double x = cx - barW / 2.0;

                double actVal = isMonth ? sc.ActiveMonth : sc.ActiveYear;
                double archVal = isMonth ? sc.ArchiveMonth : sc.ArchiveYear;
                double totVal = actVal + archVal;
                double savVal = isMonth ? sc.SavingMonthVsFiler : sc.SavingYearVsFiler;

                double hTot = (totVal / axisMax) * plotH;
                double hAct = 0.0, hArch = 0.0, hSav = 0.0;
                if (archVal > 0.0001 && actVal > 0.0001)
                {
                    hArch = Math.Max(22.0, (archVal / axisMax) * plotH);
                    hAct = Math.Max(16.0, hTot - hArch);
                    if (hAct + hArch > refH - 20.0 && savVal > 0.005) hAct = Math.Max(14.0, (actVal / axisMax) * plotH);
                }
                else if (actVal > 0.0001) hAct = Math.Max(14.0, hTot);
                else if (archVal > 0.0001) hArch = Math.Max(22.0, hTot);

                if (!sc.IsReference && savVal > 0.005)
                    hSav = Math.Max(0.0, refH - (hAct + hArch));

                double topBarY = baseY - (hAct + hArch + hSav);

                // 1) Coût Live (bas)
                if (hAct > 0.5)
                {
                    var rAct = new Border { Width = barW, Height = hAct, Background = MakeBarGradient(sc.ActiveColor, _isDarkTheme), CornerRadius = (hArch <= 0.5 && hSav <= 0.5) ? new CornerRadius(5, 5, 0, 0) : new CornerRadius(0) };
                    Canvas.SetLeft(rAct, x); Canvas.SetTop(rAct, baseY - hAct); canvas.Children.Add(rAct);
                    if (hAct >= 14.0)
                    {
                        var tb = new TextBlock { Text = FormatCompactEur(actVal), FontSize = 9, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextAlignment = TextAlignment.Center, Width = barW - 4 };
                        tb.Measure(new Size(barW - 4, double.PositiveInfinity));
                        Canvas.SetLeft(tb, x + 2); Canvas.SetTop(tb, baseY - hAct + (hAct - tb.DesiredSize.Height) / 2.0); canvas.Children.Add(tb);
                    }
                }
                // 2) Coût Archive (milieu — toujours lisible !)
                if (hArch > 0.5)
                {
                    var rArch = new Border
                    {
                        Width = barW, Height = hArch, Background = MakeBarGradient(sc.ArchiveColor, _isDarkTheme),
                        CornerRadius = hSav <= 0.5 ? new CornerRadius(5, 5, 0, 0) : new CornerRadius(0),
                        BorderBrush = hAct > 0.5 ? HexBrush(_isDarkTheme ? "#1E293B" : "#FFFFFF") : Brushes.Transparent,
                        BorderThickness = hAct > 0.5 ? new Thickness(0, 0, 0, 1.3) : new Thickness(0)
                    };
                    Canvas.SetLeft(rArch, x); Canvas.SetTop(rArch, baseY - hAct - hArch); canvas.Children.Add(rArch);
                    var tb = new TextBlock { Text = "Arch. " + FormatCompactEur(archVal) + " (" + sc.ArchivePct.ToString("0.#") + "%)", FontSize = 9, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextAlignment = TextAlignment.Center, Width = barW - 4, TextTrimming = TextTrimming.CharacterEllipsis };
                    tb.Measure(new Size(barW - 4, double.PositiveInfinity));
                    Canvas.SetLeft(tb, x + 2); Canvas.SetTop(tb, baseY - hAct - hArch + (hArch - tb.DesiredSize.Height) / 2.0); canvas.Children.Add(tb);
                }
                // 3) Économie réalisée (haut, vert émeraude)
                if (hSav > 8.0)
                {
                    var rSav = new Border
                    {
                        Width = barW, Height = hSav,
                        Background = HexBrush(_isDarkTheme ? "#163526" : "#DCFCE7"),
                        BorderBrush = HexBrush(_isDarkTheme ? "#22C55E" : "#16A34A"),
                        BorderThickness = new Thickness(1.4, 1.4, 1.4, 0),
                        CornerRadius = new CornerRadius(5, 5, 0, 0)
                    };
                    Canvas.SetLeft(rSav, x); Canvas.SetTop(rSav, baseY - hAct - hArch - hSav); canvas.Children.Add(rSav);
                    if (hSav >= 24.0)
                    {
                        string sLbl = hSav >= 42.0 ? ("💰 Économie\n+" + FormatCompactEur(savVal) + "\n(+" + sc.SavingPctVsFiler.ToString("0.#") + " %)") : ("+" + FormatCompactEur(savVal) + " (+" + sc.SavingPctVsFiler.ToString("0.#") + "%)");
                        var tb = new TextBlock { Text = sLbl, FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = HexBrush(_isDarkTheme ? "#86EFAC" : "#15803D"), TextAlignment = TextAlignment.Center, Width = barW - 4 };
                        tb.Measure(new Size(barW - 4, double.PositiveInfinity));
                        Canvas.SetLeft(tb, x + 2); Canvas.SetTop(tb, baseY - hAct - hArch - hSav + (hSav - tb.DesiredSize.Height) / 2.0); canvas.Children.Add(tb);
                    }
                }

                // Callout coût net au sommet
                var calloutSp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                calloutSp.Children.Add(BuildSavingsPill(sc, isEn, fgMuted));
                string lineMain = isMonth ? string.Format("Net : {0:N2} €/m", sc.TotalMonth) : string.Format("Net : {0:N2} €/an", sc.TotalYear);
                calloutSp.Children.Add(new TextBlock { Text = lineMain, FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = HexBrush(fgMain), TextAlignment = TextAlignment.Center });
                calloutSp.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double calloutY = Math.Max(_costChartHeaderBottomY + 8.0, topBarY - calloutSp.DesiredSize.Height - 4.0);
                Canvas.SetLeft(calloutSp, cx - calloutSp.DesiredSize.Width / 2.0); Canvas.SetTop(calloutSp, calloutY); canvas.Children.Add(calloutSp);

                bool isFocused = !string.IsNullOrEmpty(sc.SelectableKey) && string.Equals(sc.SelectableKey, _selectedCostSolution, StringComparison.OrdinalIgnoreCase);
                var botLbl = new TextBlock { Text = sc.AxisLabel, FontSize = 11, FontWeight = isFocused ? FontWeights.Bold : FontWeights.SemiBold, TextAlignment = TextAlignment.Center, Width = Math.Max(40, slotW - 6), Foreground = HexBrush(isFocused ? sc.ActiveColor : fgMain) };
                Canvas.SetLeft(botLbl, cx - (slotW - 6) / 2.0); Canvas.SetTop(botLbl, baseY + 6); canvas.Children.Add(botLbl);

                AddBarHitOverlay(canvas, sc, cx - barW / 2.0 - 8.0, calloutY, barW + 16.0, baseY - calloutY + 38.0);
            }
        }

        // VUE 4 : ANNEAU LIVE VS ARCHIVE (GAUCHE) + 5 BARRES HORIZONTALES COÛTS (DROITE)
        private void RenderChartDonutAndBars(Canvas canvas, List<CostScenarioBar> scenarios, long totalBytes, long hotBytes, long coldBytes, double hotPct, double coldPct, bool isMonth, bool isEn, double w, double h, string fgMain, string fgMuted, string gridStroke)
        {
            double topY = _costChartHeaderBottomY + 14.0;
            double availH = Math.Max(280.0, h - topY - 14.0);
            double leftPaneW = Math.Min(320.0, Math.Max(240.0, w * 0.31));

            // Séparateur vertical
            canvas.Children.Add(new Line { X1 = leftPaneW, X2 = leftPaneW, Y1 = topY, Y2 = h - 14.0, Stroke = HexBrush(gridStroke), StrokeThickness = 1.2 });

            // --- GAUCHE : DONUT LIVE VS ARCHIVE ---
            double dCx = leftPaneW / 2.0;
            double rOuter = Math.Min(112.0, Math.Min((leftPaneW - 40.0) / 2.0, (availH - 86.0) / 2.0));
            double rInner = rOuter * 0.60;
            double dCy = topY + 26.0 + rOuter;

            var dTitle = new TextBlock { Text = isEn ? "Live vs Archivable Volume" : "Répartition Live / Archive", FontSize = 13, FontWeight = FontWeights.Bold, Foreground = HexBrush(fgMain), Width = leftPaneW - 12, TextAlignment = TextAlignment.Center };
            Canvas.SetLeft(dTitle, 6); Canvas.SetTop(dTitle, topY); canvas.Children.Add(dTitle);

            double archAngle = (coldPct / 100.0) * 360.0;
            double liveAngle = 360.0 - archAngle;
            var sArch = BuildDonutSlice(dCx, dCy, rOuter, rInner, 0.0, archAngle, MakeBarGradient("#8B5CF6", _isDarkTheme));
            if (sArch != null) canvas.Children.Add(sArch);
            var sLive = BuildDonutSlice(dCx, dCy, rOuter, rInner, archAngle, liveAngle, MakeBarGradient("#0EA5E9", _isDarkTheme));
            if (sLive != null) canvas.Children.Add(sLive);

            // Centre du Donut
            var cSp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            cSp.Children.Add(new TextBlock { Text = coldPct.ToString("0.#") + " %", FontSize = 22, FontWeight = FontWeights.Bold, Foreground = HexBrush("#8B5CF6"), TextAlignment = TextAlignment.Center });
            cSp.Children.Add(new TextBlock { Text = isEn ? "Archivable" : "Archivable", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = HexBrush(fgMuted), TextAlignment = TextAlignment.Center });
            cSp.Children.Add(new TextBlock { Text = FormatSize(coldBytes), FontSize = 12, FontWeight = FontWeights.Bold, Foreground = HexBrush(fgMain), TextAlignment = TextAlignment.Center });
            cSp.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(cSp, dCx - cSp.DesiredSize.Width / 2.0); Canvas.SetTop(cSp, dCy - cSp.DesiredSize.Height / 2.0);
            canvas.Children.Add(cSp);

            // Légende sous le Donut
            var dLeg = new StackPanel { Width = leftPaneW - 20 };
            var row1 = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 5) };
            row1.Children.Add(new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = HexBrush("#0EA5E9"), Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center });
            row1.Children.Add(new TextBlock { Text = string.Format("Live : {0} ({1:0.#} %)", FormatSize(hotBytes), hotPct), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = HexBrush(fgMain) });
            var row2 = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            row2.Children.Add(new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = HexBrush("#8B5CF6"), Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center });
            row2.Children.Add(new TextBlock { Text = string.Format("Archive : {0} ({1:0.#} %)", FormatSize(coldBytes), coldPct), FontSize = 12, FontWeight = FontWeights.Bold, Foreground = HexBrush("#8B5CF6") });
            dLeg.Children.Add(row1); dLeg.Children.Add(row2);
            Canvas.SetLeft(dLeg, 10); Canvas.SetTop(dLeg, dCy + rOuter + 16.0);
            canvas.Children.Add(dLeg);

            // --- DROITE : 5 BARRES HORIZONTALES EMPILÉES (ÉCHELLE √ POUR ZOOM ARCHIVE) ---
            double rx = leftPaneW + 18.0;
            double lblColW = 148.0;
            double valColW = 178.0;
            double barStartX = rx + lblColW;
            double maxBarW = Math.Max(140.0, w - barStartX - valColW - 14.0);
            double rawMax = Math.Max(0.01, scenarios.Max(s => isMonth ? s.TotalMonth : s.TotalYear));

            var rHdr = new TextBlock { Text = isEn ? "5 Scenarios — Monthly / Annual Cost (√ zoom on Archive)" : "5 scénarios — Coût mensuel / annuel (zoom √ sur l'Archive)", FontSize = 13, FontWeight = FontWeights.Bold, Foreground = HexBrush(fgMain) };
            Canvas.SetLeft(rHdr, rx); Canvas.SetTop(rHdr, topY); canvas.Children.Add(rHdr);

            double rowAreaTop = topY + 32.0;
            double rowStep = Math.Max(56.0, (h - rowAreaTop - 12.0) / scenarios.Count);
            double barH = Math.Min(40.0, rowStep - 16.0);

            for (int i = 0; i < scenarios.Count; i++)
            {
                var sc = scenarios[i];
                double ry = rowAreaTop + i * rowStep;
                bool isFocused = !string.IsNullOrEmpty(sc.SelectableKey) && string.Equals(sc.SelectableKey, _selectedCostSolution, StringComparison.OrdinalIgnoreCase);

                if (isFocused)
                {
                    var hl = new Border
                    {
                        Width = w - rx - 8.0, Height = barH + 12.0, CornerRadius = new CornerRadius(6),
                        Background = HexBrush(_isDarkTheme ? "#1E293B" : "#EFF6FF"),
                        BorderBrush = HexBrush(sc.ActiveColor), BorderThickness = new Thickness(1),
                        Opacity = _isDarkTheme ? 0.45 : 0.60
                    };
                    Canvas.SetLeft(hl, rx - 4.0); Canvas.SetTop(hl, ry - 6.0); canvas.Children.Add(hl);
                }

                var nameTb = new TextBlock { Text = sc.AxisLabel.Replace("\n", " "), FontSize = 11, FontWeight = isFocused ? FontWeights.Bold : FontWeights.SemiBold, Foreground = HexBrush(isFocused ? sc.ActiveColor : fgMain), Width = lblColW - 8.0, TextTrimming = TextTrimming.CharacterEllipsis };
                Canvas.SetLeft(nameTb, rx + 2.0); Canvas.SetTop(nameTb, ry + (barH - 15.0) / 2.0); canvas.Children.Add(nameTb);

                // Track background
                var track = new Border { Width = maxBarW, Height = barH, CornerRadius = new CornerRadius(5), Background = HexBrush(_isDarkTheme ? "#252932" : "#F1F5F9") };
                Canvas.SetLeft(track, barStartX); Canvas.SetTop(track, ry); canvas.Children.Add(track);

                double actVal = isMonth ? sc.ActiveMonth : sc.ActiveYear;
                double archVal = isMonth ? sc.ArchiveMonth : sc.ArchiveYear;
                double totVal = actVal + archVal;
                double wTotal = totVal > 0.0001 ? Math.Max(34.0, Math.Sqrt(totVal / rawMax) * maxBarW) : 0.0;
                double wAct = 0.0, wArch = 0.0;
                if (wTotal > 0)
                {
                    if (actVal > 0.0001 && archVal > 0.0001)
                    {
                        double sqAct = Math.Sqrt(actVal), sqArch = Math.Sqrt(archVal);
                        wArch = Math.Max(46.0, wTotal * (sqArch / (sqAct + sqArch)));
                        if (wArch > wTotal - 28.0) wTotal = Math.Min(maxBarW, wArch + 34.0);
                        wAct = Math.Max(28.0, wTotal - wArch);
                    }
                    else if (actVal > 0.0001) wAct = wTotal;
                    else wArch = Math.Max(46.0, wTotal);
                }

                if (wAct > 0.5)
                {
                    var bAct = new Border { Width = wAct, Height = barH, Background = MakeBarGradient(sc.ActiveColor, _isDarkTheme), CornerRadius = wArch <= 0.5 ? new CornerRadius(5) : new CornerRadius(5, 0, 0, 5) };
                    Canvas.SetLeft(bAct, barStartX); Canvas.SetTop(bAct, ry); canvas.Children.Add(bAct);
                    if (wAct >= 36.0)
                    {
                        var t1 = new TextBlock { Text = FormatCompactEur(actVal), FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Brushes.White, Width = wAct - 4, TextAlignment = TextAlignment.Center };
                        Canvas.SetLeft(t1, barStartX + 2); Canvas.SetTop(t1, ry + (barH - 13.0) / 2.0); canvas.Children.Add(t1);
                    }
                }
                if (wArch > 0.5)
                {
                    var bArch = new Border
                    {
                        Width = wArch, Height = barH, Background = MakeBarGradient(sc.ArchiveColor, _isDarkTheme),
                        CornerRadius = wAct <= 0.5 ? new CornerRadius(5) : new CornerRadius(0, 5, 5, 0),
                        BorderBrush = wAct > 0.5 ? HexBrush(_isDarkTheme ? "#1E293B" : "#FFFFFF") : Brushes.Transparent,
                        BorderThickness = wAct > 0.5 ? new Thickness(1.3, 0, 0, 0) : new Thickness(0)
                    };
                    Canvas.SetLeft(bArch, barStartX + wAct); Canvas.SetTop(bArch, ry); canvas.Children.Add(bArch);
                    var t2 = new TextBlock { Text = (wArch >= 66.0 ? "Arch. " : "") + FormatCompactEur(archVal), FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Brushes.White, Width = wArch - 4, TextAlignment = TextAlignment.Center };
                    Canvas.SetLeft(t2, barStartX + wAct + 2); Canvas.SetTop(t2, ry + (barH - 13.0) / 2.0); canvas.Children.Add(t2);
                }

                // Montant + Badge économie à droite
                var rightSp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var valSp = new StackPanel { Width = 92 };
                valSp.Children.Add(new TextBlock { Text = isMonth ? string.Format("{0:N2} €/m", sc.TotalMonth) : string.Format("{0:N2} €/an", sc.TotalYear), FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = HexBrush(fgMain), TextAlignment = TextAlignment.Right });
                valSp.Children.Add(new TextBlock { Text = isMonth ? string.Format("{0:N2} €/an", sc.TotalYear) : string.Format("{0:N2} €/mois", sc.TotalMonth), FontSize = 9, Foreground = HexBrush(fgMuted), TextAlignment = TextAlignment.Right });
                rightSp.Children.Add(valSp);
                var pill = BuildSavingsPill(sc, isEn, fgMuted);
                pill.Margin = new Thickness(7, 0, 0, 0);
                pill.VerticalAlignment = VerticalAlignment.Center;
                rightSp.Children.Add(pill);
                Canvas.SetLeft(rightSp, barStartX + maxBarW + 8.0); Canvas.SetTop(rightSp, ry + (barH - 26.0) / 2.0);
                canvas.Children.Add(rightSp);

                AddBarHitOverlay(canvas, sc, rx, ry - 2.0, w - rx - 10.0, rowStep - 2.0);
            }
        }

        // VUE 5 : 5 BARRES 100 % VOLUME (LIVE VS ARCHIVE EN GO) + COÛT AU-DESSUS
        private void RenderChartPureVolume(Canvas canvas, List<CostScenarioBar> scenarios, long totalBytes, bool isMonth, bool isEn, double w, double h, string fgMain, string fgMuted, string gridStroke, string axisStroke)
        {
            double leftX = 84.0, rightX = w - 20.0;
            double plotTopY = _costChartHeaderBottomY + 56.0, baseY = h - 54.0;
            double plotH = Math.Max(180.0, baseY - plotTopY);
            double plotW = Math.Max(260.0, rightX - leftX);
            double maxGb = Math.Max(0.1, totalBytes / 1073741824.0);

            for (int t = 0; t <= 4; t++)
            {
                double frac = t / 4.0;
                double y = baseY - frac * plotH;
                canvas.Children.Add(new Line { X1 = leftX, X2 = rightX, Y1 = y, Y2 = y, Stroke = HexBrush(t == 0 ? axisStroke : gridStroke), StrokeThickness = t == 0 ? 1.4 : 1.0, StrokeDashArray = t == 0 ? null : new DoubleCollection(new double[] { 3.0, 3.0 }) });
                var yLbl = new TextBlock { Text = FormatSize((long)Math.Round(frac * maxGb * 1073741824.0)), FontSize = 11, Foreground = HexBrush(fgMuted), Width = leftX - 10, TextAlignment = TextAlignment.Right };
                Canvas.SetLeft(yLbl, 4); Canvas.SetTop(yLbl, y - 8); canvas.Children.Add(yLbl);
            }

            double slotW = plotW / scenarios.Count;
            double barW = Math.Min(138.0, Math.Max(78.0, slotW * 0.60));

            for (int i = 0; i < scenarios.Count; i++)
            {
                var sc = scenarios[i];
                double cx = leftX + i * slotW + slotW / 2.0;
                double x = cx - barW / 2.0;
                double hAct = plotH * (sc.ActivePct / 100.0);
                double hArch = plotH * (sc.ArchivePct / 100.0);

                bool isFocused = !string.IsNullOrEmpty(sc.SelectableKey) && string.Equals(sc.SelectableKey, _selectedCostSolution, StringComparison.OrdinalIgnoreCase);
                if (hAct > 0.5)
                {
                    var rAct = new Border { Width = barW, Height = hAct, Background = MakeBarGradient(sc.ActiveColor, _isDarkTheme), CornerRadius = hArch <= 0.5 ? new CornerRadius(5, 5, 0, 0) : new CornerRadius(0) };
                    Canvas.SetLeft(rAct, x); Canvas.SetTop(rAct, baseY - hAct); canvas.Children.Add(rAct);
                    if (hAct >= 22.0)
                    {
                        string lbl = hAct >= 36.0 ? ("Live : " + sc.ActivePct.ToString("0.#") + " %\n" + FormatSize(sc.ActiveBytes)) : (sc.ActivePct.ToString("0.#") + " %");
                        var tb = new TextBlock { Text = lbl, FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextAlignment = TextAlignment.Center, Width = barW - 4 };
                        tb.Measure(new Size(barW - 4, double.PositiveInfinity));
                        Canvas.SetLeft(tb, x + 2); Canvas.SetTop(tb, baseY - hAct + (hAct - tb.DesiredSize.Height) / 2.0); canvas.Children.Add(tb);
                    }
                }
                if (hArch > 0.5)
                {
                    var rArch = new Border
                    {
                        Width = barW, Height = hArch, Background = MakeBarGradient(sc.ArchiveColor, _isDarkTheme),
                        CornerRadius = new CornerRadius(5, 5, 0, 0),
                        BorderBrush = hAct > 0.5 ? HexBrush(_isDarkTheme ? "#1E293B" : "#FFFFFF") : Brushes.Transparent,
                        BorderThickness = hAct > 0.5 ? new Thickness(0, 0, 0, 1.5) : new Thickness(0)
                    };
                    Canvas.SetLeft(rArch, x); Canvas.SetTop(rArch, baseY - hAct - hArch); canvas.Children.Add(rArch);
                    if (hArch >= 22.0)
                    {
                        string lbl = hArch >= 36.0 ? ("Archive : " + sc.ArchivePct.ToString("0.#") + " %\n" + FormatSize(sc.ArchiveBytes)) : (sc.ArchivePct.ToString("0.#") + " %");
                        var tb = new TextBlock { Text = lbl, FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextAlignment = TextAlignment.Center, Width = barW - 4 };
                        tb.Measure(new Size(barW - 4, double.PositiveInfinity));
                        Canvas.SetLeft(tb, x + 2); Canvas.SetTop(tb, baseY - hAct - hArch + (hArch - tb.DesiredSize.Height) / 2.0); canvas.Children.Add(tb);
                    }
                }

                var calloutSp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                calloutSp.Children.Add(BuildSavingsPill(sc, isEn, fgMuted));
                string lineMain = isMonth ? string.Format("{0:N2} €/m", sc.TotalMonth) : string.Format("{0:N2} €/an", sc.TotalYear);
                calloutSp.Children.Add(new TextBlock { Text = lineMain, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = HexBrush(fgMain), TextAlignment = TextAlignment.Center });
                calloutSp.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double calloutY = Math.Max(_costChartHeaderBottomY + 8.0, plotTopY - calloutSp.DesiredSize.Height - 4.0);
                Canvas.SetLeft(calloutSp, cx - calloutSp.DesiredSize.Width / 2.0); Canvas.SetTop(calloutSp, calloutY); canvas.Children.Add(calloutSp);

                var botLbl = new TextBlock { Text = sc.AxisLabel, FontSize = 11, FontWeight = isFocused ? FontWeights.Bold : FontWeights.SemiBold, TextAlignment = TextAlignment.Center, Width = Math.Max(40, slotW - 6), Foreground = HexBrush(isFocused ? sc.ActiveColor : fgMain) };
                Canvas.SetLeft(botLbl, cx - (slotW - 6) / 2.0); Canvas.SetTop(botLbl, baseY + 6); canvas.Children.Add(botLbl);

                AddBarHitOverlay(canvas, sc, cx - barW / 2.0 - 8.0, calloutY, barW + 16.0, baseY - calloutY + 38.0);
            }
        }

        internal void RenderCostTab(FolderNode node)
        {
            UpdateCostSolutionButtons();

            int months = GetCostSliderMonths();
            string ageHuman = FormatCostMonthsLabel(months);
            SetText("LblCostSliderAge", ageHuman);
            SetText("LblCostSliderPrompt", months > 0
                ? (_uiLanguage == "en" ? "📦 Archiving all data older than:" : "📦 Archivage de toutes les données plus anciennes que :")
                : (_uiLanguage == "en" ? "📦 Archiving scenario:" : "📦 Scénario d'archivage :"));

            if (node == null) { var c = Ctrl<Canvas>("Cost3DCanvas"); if (c != null) c.Children.Clear(); return; }

            // Tarifs en € / Go / mois (valeurs par défaut : Filer 0,13 | SharePoint 0,04 | NetApp 0,036 | Archive 0,006)
            double rFiler = ParseDoubleSafe(GetTbText("TxtRateFiler"), 0.13);
            double rSp = ParseDoubleSafe(GetTbText("TxtRateSharePoint"), 0.04);
            double rNetApp = ParseDoubleSafe(GetTbText("TxtRateNetApp"), 0.036);
            double rArchive = ParseDoubleSafe(GetTbText("TxtRateArchive"), 0.006);
            bool useAccess = IsChecked("RbCostAccess");
            bool isEn = (_uiLanguage == "en");

            string profKey = node.FullPath + "|" + node.TotalFilesCount + "|" + node.RawSize + "|" + useAccess;
            if (_cachedCostProfileKey != profKey || _cachedCostProfile == null)
            {
                if (node.TotalFilesCount >= AsyncTabFileThreshold)
                {
                    SetText("LblCostFolder", (isEn ? "Folder: " : "Dossier : ") + node.FullPath);
                    SetText("LblCostScope", FormatSize(node.RawSize) + "  •  " + node.TotalFilesCount.ToString("N0") + (isEn ? " files" : " fichiers"));
                    SetText("LblCostSplit", isEn ? "⏳ Computing cost simulation..." : "⏳ Calcul de la simulation...");
                    RunTabComputeAsync<CostMonthlyProfile>(
                        "Cout",
                        GetTabFriendlyLabel("Cout"),
                        profKey,
                        node.Name,
                        true,
                        node.TotalFilesCount,
                        delegate { return CostEngine.BuildMonthlyProfile(node, useAccess); },
                        delegate(CostMonthlyProfile builtProf)
                        {
                            _cachedCostProfile = builtProf;
                            _cachedCostProfileKey = profKey;
                            if (object.ReferenceEquals(_activeNode, node) && string.Equals(GetActiveTabKey(), "Cout", StringComparison.OrdinalIgnoreCase))
                                RenderCostTab(node);
                        },
                        null);
                    return;
                }
                _cachedCostProfile = CostEngine.BuildMonthlyProfile(node, useAccess);
                _cachedCostProfileKey = profKey;
            }
            var prof = _cachedCostProfile;
            long totalAlloc = prof.TotalBytes;
            long coldBytes = months < 0 ? 0L : (months == 0 ? totalAlloc : prof.ColdBytesByMonth[Math.Min(120, months)]);
            int coldCount = months < 0 ? 0 : (months == 0 ? prof.TotalCount : prof.ColdCountByMonth[Math.Min(120, months)]);
            long hotBytes = Math.Max(0L, totalAlloc - coldBytes);
            int hotCount = Math.Max(0, prof.TotalCount - coldCount);
            string critLabel = months < 0
                ? "aucun archivage (0 % archivé)"
                : months == 0
                    ? "toutes les données archivées (100 %)"
                    : (useAccess ? ("sans accès " + ageHuman) : ("sans modification " + ageHuman));

            double totalGb = totalAlloc / 1073741824.0, hotGb = hotBytes / 1073741824.0, coldGb = coldBytes / 1073741824.0;
            double coldPct = totalAlloc > 0 ? Math.Round((coldBytes / (double)totalAlloc) * 100.0, 1) : 0.0;
            double hotPct = Math.Round(100.0 - coldPct, 1);

            SetText("LblCostFolder", "Dossier : " + node.FullPath);
            SetText("LblCostScope", FormatSize(node.RawSize) + "  •  " + node.TotalFilesCount.ToString("N0") + " fichiers");
            SetText("LblCostSplit", "Live : " + FormatSize(hotBytes) + " (" + hotPct + " % — " + hotCount.ToString("N0") + " fich.)   •   Archivable : " + FormatSize(coldBytes) + " (" + coldPct + " % — " + coldCount.ToString("N0") + " fich.)");

            // Coût de référence : 100 % Filer actuel (tarifs en €/Go/mois -> * 12 pour annuel)
            double refFilerMonth = Math.Round(totalGb * rFiler, 2);
            double refFilerYear = Math.Round(totalGb * rFiler * 12.0, 2);

            Func<string, string, string, string, string, double, double, long, long, double, double, bool, CostScenarioBar> buildScen =
                delegate(string key, string selKey, string axisLbl, string fullName, string actCol, double rSto, double rArch, long bAct, long bArch, double pAct, double pArch, bool isRef)
                {
                    double gbA = bAct / 1073741824.0;
                    double gbC = bArch / 1073741824.0;
                    double actM = Math.Round(gbA * rSto, 2);
                    double archM = Math.Round(gbC * rArch, 2);
                    double totM = Math.Round(actM + archM, 2);
                    double actY = Math.Round(gbA * rSto * 12.0, 2);
                    double archY = Math.Round(gbC * rArch * 12.0, 2);
                    double totY = Math.Round(actY + archY, 2);
                    double tot3 = Math.Round(totY * 3.0, 2);
                    double savY = isRef ? 0.0 : Math.Round(refFilerYear - totY, 2);
                    double savM = isRef ? 0.0 : Math.Round(refFilerMonth - totM, 2);
                    double sav3 = isRef ? 0.0 : Math.Round(savY * 3.0, 2);
                    double savPct = (isRef || refFilerYear <= 0.0001) ? 0.0 : Math.Round((savY / refFilerYear) * 100.0, 1);
                    return new CostScenarioBar
                    {
                        Key = key, SelectableKey = selKey, AxisLabel = axisLbl, FullName = fullName,
                        ActiveColor = actCol, ArchiveColor = "#8B5CF6",
                        RateStorageMonth = rSto, RateArchiveMonth = rArch,
                        ActiveBytes = bAct, ArchiveBytes = bArch, ActivePct = pAct, ArchivePct = pArch,
                        ActiveMonth = actM, ArchiveMonth = archM, TotalMonth = totM,
                        ActiveYear = actY, ArchiveYear = archY, TotalYear = totY, Total3Years = tot3,
                        SavingMonthVsFiler = savM, SavingYearVsFiler = savY, Saving3YVsFiler = sav3, SavingPctVsFiler = savPct,
                        IsReference = isRef
                    };
                };

            var scenarios = new List<CostScenarioBar>
            {
                buildScen("FilerFull", null, isEn ? "100% Filer\n(Current)" : "100 % Filer\n(Actuel)", isEn ? "100% Current Filer (Baseline)" : "100 % Filer actuel (Référence)", "#475569", rFiler, 0.0, totalAlloc, 0L, 100.0, 0.0, true),
                buildScen("Filer", "Filer", isEn ? "Filer\n+ Archive" : "Filer\n+ Archive", isEn ? "Filer + Archive" : "Filer + Archive", "#475569", rFiler, rArchive, hotBytes, coldBytes, hotPct, coldPct, false),
                buildScen("SharePoint", "SharePoint", isEn ? "SharePoint\n+ Archive" : "SharePoint\n+ Archive", isEn ? "SharePoint + Archive" : "SharePoint + Archive", "#0D9488", rSp, rArchive, hotBytes, coldBytes, hotPct, coldPct, false),
                buildScen("NetApp", "NetApp", isEn ? "NetApp\n+ Archive" : "NetApp\n+ Archive", isEn ? "NetApp + Archive" : "NetApp + Archive", "#2563EB", rNetApp, rArchive, hotBytes, coldBytes, hotPct, coldPct, false),
                buildScen("ArchiveFull", null, isEn ? "100%\nArchive" : "100 %\nArchive", isEn ? "100% Archive" : "100 % Archive", "#8B5CF6", 0.0, rArchive, 0L, totalAlloc, 0.0, 100.0, false)
            };

            CostScenarioBar focusedBar = scenarios.FirstOrDefault(s => string.Equals(s.SelectableKey, _selectedCostSolution, StringComparison.OrdinalIgnoreCase)) ?? scenarios[3];

            var tableRows = new List<CostComparisonRow>();
            foreach (var sc in scenarios)
            {
                string rateDisplay = sc.IsReference
                    ? (FormatRateEur(sc.RateStorageMonth) + " €")
                    : (sc.Key == "ArchiveFull"
                        ? (FormatRateEur(sc.RateArchiveMonth) + " €")
                        : (FormatRateEur(sc.RateStorageMonth) + " / " + FormatRateEur(sc.RateArchiveMonth) + " €"));
                string savDisplay = sc.IsReference
                    ? (isEn ? "Baseline (0%)" : "Référence (0 %)")
                    : (sc.SavingYearVsFiler >= 0
                        ? string.Format("+{0:N2} € ({1:0.#} %)", sc.SavingYearVsFiler, sc.SavingPctVsFiler)
                        : string.Format("-{0:N2} € (-{1:0.#} %)", Math.Abs(sc.SavingYearVsFiler), Math.Abs(sc.SavingPctVsFiler)));

                tableRows.Add(new CostComparisonRow
                {
                    Solution = sc.FullName,
                    RateStr = rateDisplay,
                    FullCostStr = string.Format("{0:N2} €", refFilerYear),
                    ActiveCostStr = string.Format("{0:N2} €", sc.ActiveYear),
                    ArchiveCostStr = string.Format("{0:N2} €", sc.ArchiveYear),
                    MonthlyCostStr = string.Format("{0:N2} €", sc.TotalMonth),
                    HybridCostStr = string.Format("{0:N2} €", sc.TotalYear),
                    SavingsStr = savDisplay,
                    RateStorageMonth = sc.RateStorageMonth,
                    RateArchiveMonth = sc.RateArchiveMonth,
                    ActiveMonth = sc.ActiveMonth,
                    ArchiveMonth = sc.ArchiveMonth,
                    TotalMonth = sc.TotalMonth,
                    TotalYear = sc.TotalYear,
                    Total3Years = sc.Total3Years,
                    SavingYearVsFiler = sc.SavingYearVsFiler,
                    Saving3YVsFiler = sc.Saving3YVsFiler,
                    SavingPctVsFiler = sc.SavingPctVsFiler
                });
            }

            bool isMonthMode = IsChecked("RbCostScaleMonth");
            string chartStyle = GetSelectedCostChartStyle();
            RenderCostStackedChart(scenarios, focusedBar, totalAlloc, hotBytes, coldBytes, hotPct, coldPct, rFiler, rSp, rNetApp, rArchive, months, isMonthMode, chartStyle);

            var cmpGrid = Ctrl<DataGrid>("CostComparisonGrid");
            if (cmpGrid != null) cmpGrid.ItemsSource = tableRows;

            _lastCostSim = new Dictionary<string, object>
            {
                {"FolderPath", node.FullPath}, {"RawSizeStr", FormatSize(node.RawSize)}, {"AllocStr", FormatSize(totalAlloc)},
                {"TotalFiles", node.TotalFilesCount}, {"CritLabel", critLabel},
                {"HotStr", FormatSize(hotBytes) + " (" + hotCount + " fichiers, " + hotPct + " %)"},
                {"ColdStr", FormatSize(coldBytes) + " (" + coldCount + " fichiers, " + coldPct + " %)"},
                {"ArchiveRate", FormatRateEur(rArchive) + " €/Go/mois"}, {"Rows", tableRows}, {"Months", months}, {"AgeHuman", ageHuman},
                {"UseAccess", useAccess}, {"SelectedSol", _selectedCostSolution}, {"RateFiler", rFiler}, {"RateSp", rSp},
                {"RateNetApp", rNetApp}, {"RateArchive", rArchive}, {"HotPct", hotPct}, {"ColdPct", coldPct},
                {"RefFilerMonth", refFilerMonth}, {"RefFilerYear", refFilerYear}
            };
        }

        internal void UpdateArchSelectedSummary()
        {
            bool isEn = (_uiLanguage == "en");
            int cnt = _archFilteredFiles != null ? ArchiveReportEngine.CountSelected(_archFilteredFiles) : 0;
            long bytes = _archFilteredFiles != null ? ArchiveReportEngine.SumSelectedBytes(_archFilteredFiles) : 0L;
            var lbl = Ctrl<TextBlock>("LblArchSelectedSummary");
            if (lbl != null)
            {
                if (cnt > 0) { lbl.Text = cnt + (isEn ? " selected (" : " sélectionné(s) (") + FormatSize(bytes) + ")"; lbl.Foreground = HexBrush("#2563EB"); }
                else { lbl.Text = isEn ? "0 selected" : "0 sélectionné(s)"; lbl.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted"); }
            }
            var btnAct = Ctrl<Button>("BtnArchAction");
            if (btnAct != null)
            {
                btnAct.ToolTip = cnt > 0
                    ? (isEn ? ("Archive " + cnt + " checked file(s) (" + FormatSize(bytes) + ") — Move, Copy, ZIP or Azure Storage Index")
                            : ("Archiver " + cnt + " fichier(s) coché(s) (" + FormatSize(bytes) + ") — Déplacer, Copier, ZIP ou Index Azure Storage"))
                    : (isEn ? "Archive checked files (Move, Copy, ZIP or Azure Storage Index)"
                            : "Archiver les fichiers cochés (Déplacer, Copier, ZIP ou Index Azure Storage)");
            }
            UpdateArchCombinedSummary();
        }

        internal void UpdateArchCombinedSummary()
        {
            bool isEn = (_uiLanguage == "en");
            var recList = GetActiveArchRecList();
            int dirCnt = recList != null ? ArchiveReportEngine.CountSelectedRecs(recList) : 0;
            int fileCnt = _archFilteredFiles != null ? ArchiveReportEngine.CountSelected(_archFilteredFiles) : 0;
            bool archBusy = (_archJob != null && _archJob.TaskHandle != null && !_archJob.TaskHandle.IsCompleted);

            var lbl = Ctrl<TextBlock>("LblArchCombinedSummary");
            if (lbl != null)
            {
                string dirUnit = isEn ? (dirCnt > 1 ? "folders" : "folder") : (dirCnt > 1 ? "dossiers" : "dossier");
                string fileUnit = isEn ? (fileCnt > 1 ? "files" : "file") : (fileCnt > 1 ? "fichiers" : "fichier");
                lbl.Text = dirCnt + " " + dirUnit + " • " + fileCnt + " " + fileUnit;
                if (dirCnt > 0 || fileCnt > 0) lbl.Foreground = HexBrush("#2563EB");
                else lbl.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
            }
            SetEnabled("BtnArchCombined", (dirCnt > 0 || fileCnt > 0) && !archBusy);
            bool canMirror = (_activeNode != null && !string.IsNullOrWhiteSpace(_activeNode.FullPath) && !_activeNode.FullPath.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !archBusy);
            SetEnabled("BtnArchMirrorWizard", canMirror);
        }

        internal void UpdateArchivePage()
        {
            var dg = Ctrl<DataGrid>("ArchFilesGrid");
            if (_archFilteredFiles == null || _archFilteredFiles.Count == 0)
            {
                if (dg != null) dg.ItemsSource = null;
                SetText("LblArchEligibleCount", "0 fichier éligible");
                SetText("LblArchPageInfo", "Page 1 / 1 (0 fichiers)");
                SetEnabled("BtnArchFirst", false); SetEnabled("BtnArchPrev", false);
                SetEnabled("BtnArchNext", false); SetEnabled("BtnArchLast", false);
                SetEnabled("BtnArchExportCsv", false); SetEnabled("BtnArchAction", false);
                UpdateArchSelectedSummary();
                return;
            }
            int total = _archFilteredFiles.Count;
            long totBytes = _archFilteredFiles.Sum(f => f.RawSize);
            int totalPages = _archPageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(total / (double)_archPageSize));
            if (_archPageIndex > totalPages) _archPageIndex = totalPages;
            if (_archPageIndex < 1) _archPageIndex = 1;
            if (dg != null) dg.ItemsSource = ArchiveReportEngine.GetPage(_archFilteredFiles, _archPageIndex, _archPageSize);
            SetText("LblArchEligibleCount", total + " fichier(s) éligible(s) — " + FormatSize(totBytes));
            SetText("LblArchPageInfo", "Page " + _archPageIndex + " / " + totalPages + " (" + total + " fichiers)");
            SetEnabled("BtnArchFirst", _archPageIndex > 1);
            SetEnabled("BtnArchPrev", _archPageIndex > 1);
            SetEnabled("BtnArchNext", _archPageIndex < totalPages);
            SetEnabled("BtnArchLast", _archPageIndex < totalPages);
            SetEnabled("BtnArchExportCsv", true);
            SetEnabled("BtnArchAction", true);
            UpdateArchSelectedSummary();
        }

        internal void PopulateArchExtFilterDropdown()
        {
            var cmb = Ctrl<ComboBox>("CmbArchExtFilter");
            if (cmb == null) return;
            bool isEn = (_uiLanguage == "en");
            string prevExt = GetSelectedArchExtFilter();

            _isUpdatingArchExtCombo = true;
            try
            {
                cmb.Items.Clear();
                cmb.Items.Add(new ComboBoxItem { Content = isEn ? "All types" : "Tous les types", Tag = "" });
                if (_archReportResult != null && _archReportResult.TopExtensions != null)
                {
                    foreach (var ext in _archReportResult.TopExtensions)
                    {
                        if (string.IsNullOrWhiteSpace(ext.Target)) continue;
                        string disp = ext.Target + "  (" + ext.FileCount.ToString("N0") + " — " + ext.SizeStr + ")";
                        cmb.Items.Add(new ComboBoxItem { Content = disp, Tag = ext.Target });
                    }
                }
                int matchIdx = 0;
                if (!string.IsNullOrWhiteSpace(prevExt))
                {
                    for (int i = 1; i < cmb.Items.Count; i++)
                    {
                        var ci = cmb.Items[i] as ComboBoxItem;
                        if (ci != null && string.Equals(Convert.ToString(ci.Tag), prevExt, StringComparison.OrdinalIgnoreCase))
                        { matchIdx = i; break; }
                    }
                }
                cmb.SelectedIndex = matchIdx;
            }
            finally { _isUpdatingArchExtCombo = false; }
        }

        internal string GetSelectedArchExtFilter()
        {
            var cmb = Ctrl<ComboBox>("CmbArchExtFilter");
            if (cmb == null) return "";
            var ci = cmb.SelectedItem as ComboBoxItem;
            string txt = (cmb.Text ?? "").Trim();
            if (ci != null)
            {
                string content = Convert.ToString(ci.Content ?? "").Trim();
                if (string.Equals(txt, content, StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(txt))
                    return Convert.ToString(ci.Tag ?? "");
            }
            if (string.Equals(txt, "Tous les types", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(txt, "All types", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(txt, "Toutes", StringComparison.OrdinalIgnoreCase))
                return "";
            // If user picked/kept a formatted item like ".mp4  (120 — 5 Go)", extract the extension token before space
            int spIdx = txt.IndexOf(' ');
            if (spIdx > 0 && txt.StartsWith(".")) return txt.Substring(0, spIdx).Trim();
            return txt;
        }

        internal void ApplyArchiveFileFilter()
        {
            if (_archReportResult == null) { _archFilteredFiles = null; _archPageIndex = 1; UpdateArchivePage(); return; }
            var baseList = _archReportResult.EligibleFiles;
            var btnClr = Ctrl<Button>("BtnArchClearTargetFilter");
            if (!string.IsNullOrWhiteSpace(_archTargetFilterValue))
            {
                baseList = ArchiveReportEngine.FilterByTarget(baseList, _archTargetFilterKind, _archTargetFilterValue);
                if (btnClr != null)
                {
                    string shortT = _archTargetFilterValue.Length > 38 ? ("..." + _archTargetFilterValue.Substring(_archTargetFilterValue.Length - 35)) : _archTargetFilterValue;
                    btnClr.Content = "✕ Cible : " + shortT;
                    btnClr.Visibility = Visibility.Visible;
                }
            }
            else if (btnClr != null) btnClr.Visibility = Visibility.Collapsed;

            string extFilter = GetSelectedArchExtFilter();
            var cmbMin = Ctrl<ComboBox>("CmbArchMinSize");
            var minSel = cmbMin != null ? cmbMin.SelectedItem as ComboBoxItem : null;
            long minBytes = 0;
            if (minSel != null && minSel.Tag != null) long.TryParse(Convert.ToString(minSel.Tag), out minBytes);

            _archFilteredFiles = ArchiveReportEngine.FilterEligibleFiles(baseList, extFilter, minBytes);
            _archPageIndex = 1;
            var chk = Ctrl<CheckBox>("ChkArchSelectAll"); if (chk != null) chk.IsChecked = false;
            UpdateArchivePage();
        }

        internal List<ArchiveRecommendationItem> GetActiveArchRecList()
        {
            if (_archRecDisplayed != null) return _archRecDisplayed;
            if (_archReportResult == null) return null;
            return IsChecked("RbArchByExt") ? _archReportResult.TopExtensions : _archReportResult.TopFolders;
        }

        internal void UpdateArchRecSelectedSummary()
        {
            bool isEn = (_uiLanguage == "en");
            var list = GetActiveArchRecList();
            int cnt = list != null ? ArchiveReportEngine.CountSelectedRecs(list) : 0;
            long bytes = list != null ? ArchiveReportEngine.SumSelectedRecBytes(list) : 0L;
            bool isExt = IsChecked("RbArchByExt");

            var lbl = Ctrl<TextBlock>("LblArchRecSelectedSummary");
            if (lbl != null)
            {
                if (cnt > 0) { lbl.Text = cnt + (isEn ? " selected (" : " sélectionné(s) (") + FormatSize(bytes) + ")"; lbl.Foreground = HexBrush("#2563EB"); }
                else { lbl.Text = isEn ? "0 selected" : "0 sélectionné(s)"; lbl.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted"); }
            }
            bool archBusy = (_archJob != null && _archJob.TaskHandle != null && !_archJob.TaskHandle.IsCompleted);
            SetEnabled("BtnArchRecArchiveSelected", cnt > 0 && !archBusy);
            var btnRec = Ctrl<Button>("BtnArchRecArchiveSelected");
            if (btnRec != null)
            {
                string kindLbl = isEn ? (isExt ? "extension(s)" : "folder(s)") : (isExt ? "extension(s)" : "dossier(s)");
                btnRec.ToolTip = cnt > 0
                    ? (isEn ? ("Archive " + cnt + " checked " + kindLbl + " (" + FormatSize(bytes) + ") — Move, Copy, ZIP or Azure Storage Index")
                            : ("Archiver " + cnt + " " + kindLbl + " coché(s) (" + FormatSize(bytes) + ") — Déplacer, Copier, ZIP ou Index Azure Storage"))
                    : (isEn ? ("Archive checked " + kindLbl + " (Move, Copy, ZIP or Azure Storage Index)")
                            : ("Archiver les " + kindLbl + " cochés (Déplacer, Copier, ZIP ou Index Azure Storage)"));
            }
            UpdateArchCombinedSummary();
        }

        internal void UpdateArchiveRecPage()
        {
            bool isEn = (_uiLanguage == "en");
            bool isExt = IsChecked("RbArchByExt");
            string unit = isExt ? (isEn ? "extensions" : "extensions") : (isEn ? "folders" : "dossiers");
            var dg = Ctrl<DataGrid>("ArchRecGrid");

            if (_archRecDisplayed == null || _archRecDisplayed.Count == 0)
            {
                if (dg != null) dg.ItemsSource = null;
                SetText("LblArchRecPageInfo", "Page 1 / 1 (0 " + unit + ")");
                SetEnabled("BtnArchRecFirst", false); SetEnabled("BtnArchRecPrev", false);
                SetEnabled("BtnArchRecNext", false); SetEnabled("BtnArchRecLast", false);
                UpdateArchRecSelectedSummary();
                return;
            }

            int total = _archRecDisplayed.Count;
            int totalPages = _archRecPageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(total / (double)_archRecPageSize));
            if (_archRecPageIndex > totalPages) _archRecPageIndex = totalPages;
            if (_archRecPageIndex < 1) _archRecPageIndex = 1;

            List<ArchiveRecommendationItem> page;
            if (_archRecPageSize <= 0) page = _archRecDisplayed;
            else
            {
                int skip = (_archRecPageIndex - 1) * _archRecPageSize;
                page = _archRecDisplayed.Skip(skip).Take(_archRecPageSize).ToList();
            }

            if (dg != null) dg.ItemsSource = page;
            SetText("LblArchRecPageInfo", "Page " + _archRecPageIndex + " / " + totalPages + " (" + total + " " + unit + ")");
            SetEnabled("BtnArchRecFirst", _archRecPageIndex > 1);
            SetEnabled("BtnArchRecPrev", _archRecPageIndex > 1);
            SetEnabled("BtnArchRecNext", _archRecPageIndex < totalPages);
            SetEnabled("BtnArchRecLast", _archRecPageIndex < totalPages);
            UpdateArchRecSelectedSummary();
        }

        internal void UpdateArchiveRecommendationsView()
        {
            bool isEn = (_uiLanguage == "en");
            bool isExt = IsChecked("RbArchByExt");
            string baseTitle = isExt
                ? (isEn ? "Top extensions to archive" : "Top extensions à archiver")
                : (isEn ? "Top folders to archive" : "Top dossiers à archiver");

            if (_archReportResult == null)
            {
                _archRecDisplayed = null;
                _archRecPageIndex = 1;
                SetText("LblArchRecTitle", baseTitle);
                var chk = Ctrl<CheckBox>("ChkArchRecSelectAll"); if (chk != null) chk.IsChecked = false;
                UpdateArchiveRecPage();
                return;
            }

            var full = isExt ? _archReportResult.TopExtensions : _archReportResult.TopFolders;
            int total = full != null ? full.Count : 0;
            _archRecDisplayed = (full != null && _archRecTopN > 0 && total > _archRecTopN)
                ? full.Take(_archRecTopN).ToList()
                : (full != null ? new List<ArchiveRecommendationItem>(full) : new List<ArchiveRecommendationItem>());

            string countSuffix = (_archRecTopN <= 0 || _archRecDisplayed.Count >= total)
                ? (" (" + total + ")")
                : (" (" + _archRecDisplayed.Count + " / " + total + ")");
            SetText("LblArchRecTitle", baseTitle + countSuffix);

            _archRecPageIndex = 1;
            var chk2 = Ctrl<CheckBox>("ChkArchRecSelectAll"); if (chk2 != null) chk2.IsChecked = false;
            UpdateArchiveRecPage();
        }

        internal void RenderArchiveReportTab(FolderNode node, bool force)
        {
            if (node == null) return;
            bool isEn = (_uiLanguage == "en");
            SetText("LblArchFolder", (isEn ? "Analyzed folder: " : "Dossier analysé : ") + node.FullPath);
            SetText("LblArchScope", (isEn ? "Real size: " : "Taille réelle : ") + FormatSize(node.RawSize) + (isEn ? " | Files: " : " | Fichiers : ") + node.TotalFilesCount.ToString("N0"));

            var cmb = Ctrl<ComboBox>("CmbArchThreshold");
            var sel = cmb != null ? cmb.SelectedItem as ComboBoxItem : null;
            int years = 2;
            if (sel != null && sel.Tag != null) int.TryParse(Convert.ToString(sel.Tag), out years);
            bool useAccess = IsChecked("RbArchByAccess");
            string key = node.FullPath + "|" + node.TotalFilesCount + "|" + node.RawSize + "|" + years + "|" + useAccess;
            Action<ArchiveReportResult> applyArchUi = delegate(ArchiveReportResult rep)
            {
                _archReportResult = rep;
                _cachedArchKey = key;
                _archTargetFilterKind = ""; _archTargetFilterValue = "";
                if (!object.ReferenceEquals(_activeNode, node)) return;
                PopulateArchExtFilterDropdown();
                UpdateArchiveRecommendationsView();
                ApplyArchiveFileFilter();
            };
            if (!force && _cachedArchKey == key && _archReportResult != null)
            {
                UpdateArchiveRecommendationsView();
                ApplyArchiveFileFilter();
                return;
            }
            string runKey = force ? (key + "|" + DateTime.UtcNow.Ticks) : key;
            RunTabComputeAsync<ArchiveReportResult>(
                "Archivage",
                GetTabFriendlyLabel("Archivage"),
                runKey,
                node.Name,
                false,
                node.TotalFilesCount,
                delegate { return ArchiveReportEngine.BuildReport(node, years, useAccess); },
                applyArchUi,
                null);
        }

        // Owners / Quotas
        internal void UpdateOwnerFilesPage()
        {
            var dg = Ctrl<DataGrid>("OwnerFilesGrid");
            if (dg == null) return;
            if (_ownerFilesAllRows == null || _ownerFilesAllRows.Count == 0)
            {
                dg.ItemsSource = null;
                SetText("LblOwnerFilesPageInfo", "Page 1 / 1 (0 fichiers)");
                SetEnabled("BtnOwnerFilesFirst", false); SetEnabled("BtnOwnerFilesPrev", false);
                SetEnabled("BtnOwnerFilesNext", false); SetEnabled("BtnOwnerFilesLast", false);
                SetEnabled("BtnOwnerFilesDeleteChecked", false); SetEnabled("BtnOwnerFilesOpenExplorer", false); SetEnabled("BtnOwnerFilesExportCsv", false);
                return;
            }
            int total = _ownerFilesAllRows.Count;
            int totalPages = _ownerFilesPageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(total / (double)_ownerFilesPageSize));
            if (_ownerFilesPageIndex > totalPages) _ownerFilesPageIndex = totalPages;
            if (_ownerFilesPageIndex < 1) _ownerFilesPageIndex = 1;
            dg.ItemsSource = OwnersEngine.GetFilePage(_ownerFilesAllRows, _ownerFilesPageIndex, _ownerFilesPageSize);
            SetText("LblOwnerFilesPageInfo", "Page " + _ownerFilesPageIndex + " / " + totalPages + " (" + total + " fichiers)");
            SetEnabled("BtnOwnerFilesFirst", _ownerFilesPageIndex > 1);
            SetEnabled("BtnOwnerFilesPrev", _ownerFilesPageIndex > 1);
            SetEnabled("BtnOwnerFilesNext", _ownerFilesPageIndex < totalPages);
            SetEnabled("BtnOwnerFilesLast", _ownerFilesPageIndex < totalPages);
            SetEnabled("BtnOwnerFilesDeleteChecked", true);
            SetEnabled("BtnOwnerFilesExportCsv", true);
            SetEnabled("BtnOwnerFilesOpenExplorer", false);
        }

        private int GetOwnerColdYears()
        {
            var cmb = Ctrl<ComboBox>("CmbOwnerColdYears");
            var sel = cmb != null ? cmb.SelectedItem as ComboBoxItem : null;
            int coldY = 2;
            if (sel != null && sel.Tag != null && int.TryParse(Convert.ToString(sel.Tag), out int parsed) && parsed >= 0)
                coldY = parsed;
            return coldY;
        }

        private string GetOwnerPersonMode()
        {
            var cmb = Ctrl<ComboBox>("CmbOwnerIdentityMode");
            var sel = cmb != null ? cmb.SelectedItem as ComboBoxItem : null;
            string tag = sel != null && sel.Tag != null ? Convert.ToString(sel.Tag) : "Creator";
            return string.IsNullOrWhiteSpace(tag) ? "Creator" : tag;
        }

        private bool GetOwnerByLastEditorMode()
        {
            return string.Equals(GetOwnerPersonMode(), "LastEditor", StringComparison.OrdinalIgnoreCase);
        }

        private bool GetOwnerUseAccessDateMode()
        {
            var cmb = Ctrl<ComboBox>("CmbOwnerActivityMode");
            var sel = cmb != null ? cmb.SelectedItem as ComboBoxItem : null;
            return sel != null && string.Equals(Convert.ToString(sel.Tag), "Access", StringComparison.OrdinalIgnoreCase);
        }

        internal bool IsOwnersTabActive()
        {
            return string.Equals(GetActiveTabKey(), "Proprietaires", StringComparison.OrdinalIgnoreCase);
        }

        internal void SwitchToOwnersTab()
        {
            var tc = Ctrl<TabControl>("MainTabs");
            if (tc == null) return;
            for (int i = 0; i < tc.Items.Count; i++)
            {
                var ti = tc.Items[i] as TabItem;
                if (ti != null && string.Equals(Convert.ToString(ti.Tag), "Proprietaires", StringComparison.OrdinalIgnoreCase))
                {
                    tc.SelectedIndex = i;
                    break;
                }
            }
            SyncOwnersBannersVisibility();
        }

        internal void HideOwnersDoneToast()
        {
            var toast = Ctrl<UIElement>("OwnersDoneToastBanner");
            if (toast != null) toast.Visibility = Visibility.Collapsed;
        }

        internal void SyncOwnersBannersVisibility()
        {
            bool running = (_ownersJob != null && _ownersJob.TaskHandle != null && !_ownersJob.TaskHandle.IsCompleted);
            bool onOwners = IsOwnersTabActive();
            var inTab = Ctrl<UIElement>("OwnersProgressPanel");
            if (inTab != null) inTab.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            var glob = Ctrl<UIElement>("OwnersGlobalRunningBanner");
            if (glob != null) glob.Visibility = (running && !onOwners) ? Visibility.Visible : Visibility.Collapsed;
        }

        internal void CancelOwnersAnalysis(bool silent)
        {
            if (_ownersJob != null)
            {
                try { _ownersJob.Cancel(); } catch { }
            }
            if (_ownersTimer != null) _ownersTimer.Stop();
            _ownersStopwatch.Stop();
            _ownersJob = null;
            _ownersJobKey = "";
            _ownersJobNode = null;
            SyncOwnersBannersVisibility();
            if (silent) HideOwnersDoneToast();
            else
            {
                bool isEn = (_uiLanguage == "en");
                SetStatus(isEn ? "Owners analysis cancelled." : "Analyse des propriétaires annulée.");
            }
        }

        internal void LoadFilesForSelectedOwner(string ownerName)
        {
            _selectedOwnerName = ownerName ?? "";
            if (string.IsNullOrWhiteSpace(_selectedOwnerName) || _activeNode == null)
            {
                _ownerFilesAllRows = new List<OwnerFileItem>();
                SetText("LblOwnerFilesInfo", _uiLanguage == "en" ? "Select a person above." : "Sélectionnez une personne ci-dessus.");
                UpdateOwnerFilesPage();
                return;
            }
            int coldY = GetOwnerColdYears();
            bool onlyCold = IsChecked("ChkOwnerOnlyCold");
            string personMode = GetOwnerPersonMode();
            bool useAcc = GetOwnerUseAccessDateMode();

            // Lecture INSTANTANÉE (< 10 ms) depuis l'index mémoire pré-calculé (zéro parcours d'arbre / zéro accès disque !)
            if (_cachedOwnersResult != null && _cachedOwnersResult.FilesByOwner != null)
                _ownerFilesAllRows = OwnersEngine.GetFilesFromIndex(_cachedOwnersResult, _selectedOwnerName, onlyCold, coldY, useAcc);
            else
                _ownerFilesAllRows = OwnersEngine.GetFilesForOwner(_activeNode, _selectedOwnerName, onlyCold, coldY, personMode, useAcc);

            _ownerFilesPageIndex = 1;
            long tot = _ownerFilesAllRows.Sum(f => f.RawSize);
            string roleLbl = personMode == "LastEditor" ? "Dernier enreg. : " : (personMode == "Both" ? "Personne : " : "Créateur : ");
            SetText("LblOwnerFilesInfo", roleLbl + _selectedOwnerName + " — " + _ownerFilesAllRows.Count.ToString("N0") + " fichier(s) (" + FormatSize(tot) + ")");
            var chk = Ctrl<CheckBox>("ChkOwnerFilesSelectAll"); if (chk != null) chk.IsChecked = false;
            UpdateOwnerFilesPage();
        }

        internal void InvokeDeleteOwnerFiles(List<OwnerFileItem> items)
        {
            if (items == null || items.Count == 0) return;
            long tot = items.Sum(x => x.RawSize);
            string summary = items.Count == 1 ? (items[0].FullPath + "\nTaille : " + items[0].SizeStr) : (items.Count + " fichier(s) (" + FormatSize(tot) + ")");
            var conf = ConfirmTreeGaugeDeletion(items.Select(x => x.FullPath).ToArray(), summary, "Propriétaires");
            if (!conf.Confirmed) return;
            var rem = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int del = 0, err = 0;
            foreach (var it in items)
            {
                if (File.Exists(it.FullPath))
                {
                    string delErr;
                    if (SafeDeleteToRecycleBin(it.FullPath, false, out delErr))
                    {
                        rem.Add(it.FullPath);
                        WriteDeleteAuditEntry(it.FullPath, it.RawSize, false, conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille", "Propriétaires", "OK");
                        del++;
                    }
                    else
                    {
                        WriteDeleteAuditEntry(it.FullPath, it.RawSize, false, conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille", "Propriétaires", "ERREUR: " + (delErr ?? ""));
                        err++;
                    }
                }
            }
            if (rem.Count > 0 && _activeNode != null) ArchiveActionEngine.RemovePathsFromTree(GetRootOfNode(_activeNode), rem);
            InvalidateAnalysisCaches();
            if (_activeNode != null) { UpdateSummaryBar(_activeNode); RenderOwnersTab(_activeNode); }
            SetStatus("Propriétaires : " + del + " fichier(s) supprimé(s) (" + err + " erreur(s)).");
        }

        internal void ApplyOwnersFilter()
        {
            string q = GetTbText("TxtOwnerSearch").Trim();
            _filteredOwnersRows = string.IsNullOrWhiteSpace(q)
                ? _cachedOwnersRows.ToList()
                : _cachedOwnersRows.Where(r =>
                    (r.Owner != null && r.Owner.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (r.LastEditorDisplay != null && r.LastEditorDisplay.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            var dg = Ctrl<DataGrid>("OwnersGrid");
            if (dg != null) dg.ItemsSource = _filteredOwnersRows;

            bool isEn = (_uiLanguage == "en");
            int coldY = GetOwnerColdYears();
            string personMode = GetOwnerPersonMode();
            int sumFiles = _filteredOwnersRows.Sum(r => r.FilesCount);
            int totalFolderFiles = _cachedOwnersResult != null
                ? _cachedOwnersResult.TotalFilesScanned
                : (_activeNode != null ? _activeNode.TotalFilesCount : sumFiles);
            long totBytes = _filteredOwnersRows.Sum(r => r.RawSize);
            long coldBytes = _filteredOwnersRows.Sum(r => r.ColdSize);

            string filesSummary = string.Equals(personMode, "Both", StringComparison.OrdinalIgnoreCase)
                ? (isEn
                    ? (totalFolderFiles.ToString("N0") + " files (roles sum: " + sumFiles.ToString("N0") + ")")
                    : (totalFolderFiles.ToString("N0") + " fichiers (cumul rôles : " + sumFiles.ToString("N0") + ")"))
                : (sumFiles.ToString("N0") + " / " + totalFolderFiles.ToString("N0") + (isEn ? " files" : " fichiers"));
            string periodSummary = coldY == 0
                ? (isEn ? ("All files: " + FormatSize(coldBytes)) : ("Tous : " + FormatSize(coldBytes)))
                : ((isEn ? "Inactive: " : "Inactif : ") + FormatSize(coldBytes));

            SetText("LblOwnersSummary",
                _filteredOwnersRows.Count + (isEn ? " owner(s) — " : " propriétaire(s) — ") +
                filesSummary + " — " + (isEn ? "Size: " : "Volume : ") + FormatSize(totBytes) + " | " + periodSummary);
            SetEnabled("BtnExportOwnersCsv", _filteredOwnersRows.Count > 0);
            if (_filteredOwnersRows.Count > 0 && dg != null)
            {
                var match = _filteredOwnersRows.FirstOrDefault(r => string.Equals(r.Owner, _selectedOwnerName, StringComparison.OrdinalIgnoreCase));
                dg.SelectedItem = match ?? _filteredOwnersRows[0];
            }
            else LoadFilesForSelectedOwner("");
        }

        internal void StartOwnersAnalysisAsync(FolderNode node, int coldY, string personMode, bool useAcc, string key)
        {
            CancelOwnersAnalysis(true);
            if (node == null) return;

            _ownersJobNode = node;
            _ownersJobKey = key;
            _ownersStopwatch.Restart();
            _ownersJob = OwnersEngine.StartAnalysisAsync(node, coldY, personMode, useAcc, key);

            bool isEn = (_uiLanguage == "en");
            var pb = Ctrl<ProgressBar>("PrgOwnersAnalysis"); if (pb != null) pb.Value = 2;
            var pbG = Ctrl<ProgressBar>("PrgOwnersGlobal"); if (pbG != null) pbG.Value = 2;
            SetText("LblOwnersProgressPct", "2 %");
            SetText("LblOwnersGlobalPct", "2 %");
            SetText("LblOwnersProgressPhase", isEn
                ? ("⏳ Analyzing owners on " + node.Name + "...")
                : ("⏳ Analyse des propriétaires sur " + node.Name + "..."));
            SetText("LblOwnersProgressDetail", isEn
                ? (node.TotalFilesCount.ToString("N0") + " files to process...")
                : (node.TotalFilesCount.ToString("N0") + " fichiers à traiter..."));
            SetText("LblOwnersSummary", isEn ? "⏳ Analyzing..." : "⏳ Analyse en cours...");

            SyncOwnersBannersVisibility();
            if (_ownersTimer != null) _ownersTimer.Start();
        }

        private void OnOwnersTimerTick(object sender, EventArgs e)
        {
            var job = _ownersJob;
            if (job == null || job.TaskHandle == null)
            {
                if (_ownersTimer != null) _ownersTimer.Stop();
                SyncOwnersBannersVisibility();
                return;
            }

            bool isEn = (_uiLanguage == "en");
            int pct = Math.Max(0, Math.Min(100, job.Percent));
            string elapsed = _ownersStopwatch.Elapsed.ToString(@"mm\:ss");
            var pb = Ctrl<ProgressBar>("PrgOwnersAnalysis"); if (pb != null) pb.Value = pct;
            var pbG = Ctrl<ProgressBar>("PrgOwnersGlobal"); if (pbG != null) pbG.Value = pct;
            SetText("LblOwnersProgressPct", pct + " %");
            SetText("LblOwnersGlobalPct", pct + " %");

            string phase = !string.IsNullOrWhiteSpace(job.PhaseText) ? job.PhaseText : (isEn ? "Analyzing owners..." : "Analyse des propriétaires...");
            SetText("LblOwnersProgressPhase", "⏳ " + phase + " (" + elapsed + ")");

            string detail;
            if (job.OfficeTotal > 0 && job.OfficeProcessed < job.OfficeTotal)
            {
                detail = (isEn ? "Office metadata: " : "Métadonnées Office : ") +
                    job.OfficeProcessed.ToString("N0") + " / " + job.OfficeTotal.ToString("N0") +
                    "  |  " + (isEn ? "Total files: " : "Fichiers : ") + job.TotalFiles.ToString("N0");
            }
            else
            {
                detail = (isEn ? "Processed: " : "Traités : ") + job.ProcessedFiles.ToString("N0") + " / " + job.TotalFiles.ToString("N0") +
                    (isEn ? " files" : " fichiers") + " (" + elapsed + ")";
            }
            SetText("LblOwnersProgressDetail", detail);
            SetText("LblOwnersGlobalStatus", (isEn ? "⏳ Owners analysis (" : "⏳ Analyse Propriétaires (") +
                job.ProcessedFiles.ToString("N0") + " / " + job.TotalFiles.ToString("N0") +
                (isEn ? " files, " : " fichiers, ") + elapsed + ")");

            bool otherScanBusy = (_scanTask != null && !_scanTask.IsCompleted) || (_dupJob != null && _dupJob.TaskHandle != null && !_dupJob.TaskHandle.IsCompleted);
            if (!otherScanBusy)
            {
                SetStatus((isEn ? "⏳ Owners analysis: " : "⏳ Analyse Propriétaires : ") + pct + " % (" + job.ProcessedFiles.ToString("N0") + " / " + job.TotalFiles.ToString("N0") + " — " + elapsed + ")");
            }
            SyncOwnersBannersVisibility();

            if (!job.TaskHandle.IsCompleted) return;

            // Tâche terminée !
            if (_ownersTimer != null) _ownersTimer.Stop();
            _ownersStopwatch.Stop();
            var completedJob = _ownersJob;
            _ownersJob = null;
            SyncOwnersBannersVisibility();

            if (completedJob.TaskHandle.IsFaulted)
            {
                Exception ex = completedJob.TaskHandle.Exception;
                while (ex != null && ex.InnerException != null) ex = ex.InnerException;
                string errMsg = ex != null ? ex.Message : "Erreur lors de l'analyse des propriétaires.";
                SetStatus("❌ Échec analyse Propriétaires : " + errMsg);
                return;
            }

            var res = completedJob.TaskHandle.Result;
            if (res == null || res.WasCancelled)
            {
                SetStatus(isEn ? "Owners analysis cancelled." : "Analyse des propriétaires annulée.");
                return;
            }

            _cachedOwnersResult = res;
            _cachedOwnersRows = res.Rows ?? new List<OwnerQuotaRow>();
            _cachedOwnersKey = res.CacheKey ?? _ownersJobKey;
            ApplyOwnersFilter();

            string durStr = res.ElapsedMs < 1000
                ? (res.ElapsedMs + " ms")
                : (Math.Round(res.ElapsedMs / 1000.0, 1).ToString("0.0") + " s");
            string doneMsg = isEn
                ? ("✅ Owners analysis completed in " + durStr + " — " + _cachedOwnersRows.Count.ToString("N0") + " person(s) across " + res.TotalFilesScanned.ToString("N0") + " file(s) (" + res.TargetPath + ")")
                : ("✅ Analyse des Propriétaires terminée en " + durStr + " — " + _cachedOwnersRows.Count.ToString("N0") + " personne(s) sur " + res.TotalFilesScanned.ToString("N0") + " fichier(s) (" + res.TargetPath + ")");

            if (!otherScanBusy) SetStatus(doneMsg);
            SetText("LblOwnersDoneToast", doneMsg);
            var btnToastGo = Ctrl<UIElement>("BtnOwnersToastGoTab");
            if (btnToastGo != null) btnToastGo.Visibility = IsOwnersTabActive() ? Visibility.Collapsed : Visibility.Visible;
            var toast = Ctrl<UIElement>("OwnersDoneToastBanner");
            if (toast != null) toast.Visibility = Visibility.Visible;
            try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
        }

        internal void RenderOwnersTab(FolderNode node)
        {
            if (node == null)
            {
                CancelOwnersAnalysis(true);
                _cachedOwnersResult = null;
                _cachedOwnersRows = new List<OwnerQuotaRow>();
                ApplyOwnersFilter();
                return;
            }
            int coldY = GetOwnerColdYears();
            string personMode = GetOwnerPersonMode();
            bool useAcc = GetOwnerUseAccessDateMode();
            bool isEn = (_uiLanguage == "en");

            var dgOwn = Ctrl<DataGrid>("OwnersGrid");
            if (dgOwn != null && dgOwn.Columns.Count >= 9)
            {
                if (personMode == "LastEditor") dgOwn.Columns[0].Header = isEn ? "Last Saved By" : "Dernier enregistrement";
                else if (personMode == "Both") dgOwn.Columns[0].Header = isEn ? "Person (Creator / Editor)" : "Personne (Créateur / Éditeur)";
                else dgOwn.Columns[0].Header = isEn ? "File Creator" : "Créateur du fichier";

                dgOwn.Columns[1].Header = isEn ? "Last Saved By" : "Dernier enregistrement";
                if (coldY == 0)
                {
                    dgOwn.Columns[5].Header = isEn ? "Files (all)" : "Fichiers (tous)";
                    dgOwn.Columns[6].Header = isEn ? "Size (all)" : "Volume (tous)";
                    dgOwn.Columns[7].Header = isEn ? "% Period" : "% Période";
                }
                else
                {
                    dgOwn.Columns[5].Header = isEn ? "Cold files" : "Fichiers inactifs";
                    dgOwn.Columns[6].Header = isEn ? "Cold size" : "Volume inactif";
                    dgOwn.Columns[7].Header = isEn ? "% Cold" : "% Inactif";
                }
            }

            var chkOnlyCold = Ctrl<CheckBox>("ChkOwnerOnlyCold");
            if (chkOnlyCold != null)
            {
                chkOnlyCold.Content = coldY == 0
                    ? (isEn ? "All files (no age filter)" : "Tous les fichiers (sans filtre d'âge)")
                    : (isEn ? "Inactive only" : "Uniquement inactifs");
            }

            string key = node.FullPath + "|" + node.TotalFilesCount + "|" + node.RawSize + "|" + coldY + "|" + personMode + "|" + useAcc;
            if (_cachedOwnersKey == key && _cachedOwnersResult != null)
            {
                SyncOwnersBannersVisibility();
                ApplyOwnersFilter();
                return;
            }

            // Si la même analyse est déjà en cours en arrière-plan, on affiche simplement sa progression
            if (_ownersJob != null && _ownersJobKey == key && _ownersJob.TaskHandle != null && !_ownersJob.TaskHandle.IsCompleted)
            {
                SyncOwnersBannersVisibility();
                return;
            }

            // Démarre l'analyse en tâche de fond (0 ms de blocage UI !)
            StartOwnersAnalysisAsync(node, coldY, personMode, useAcc, key);
        }
    }
}
