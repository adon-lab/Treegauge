using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using TreeGaugeCore;

namespace TreeGaugeWpf
{
    internal class SimpleFileDisplayRow
    {
        public string Name { get; set; }
        public long RawSize { get; set; }
        public string SizeStr { get; set; }
        public string AllocStr { get; set; }
        public string ModifStr { get; set; }
        public string AccessStr { get; set; }
        public string FullPath { get; set; }
    }

    internal class AgeThresholdConfig
    {
        public double Days { get; set; }
        public string Label { get; set; }
    }

    internal partial class AppController
    {
        internal void WireTabs1Events()
        {
            // Chart radio buttons
            foreach (string rbName in new string[] { "RbChartBar", "RbChartPie", "RbChartTreemap" })
            {
                var rb = Ctrl<RadioButton>(rbName);
                if (rb != null) rb.Checked += delegate
                {
                    if (rbName != "RbChartTreemap") ResetTreemapZoom(false);
                    if (_activeNode != null) RenderChartTab(_activeNode);
                };
            }

            // Treemap 3D zoom (boutons +, −, 100%, molette centrée sur le curseur & glisser-déplacer)
            var btnTmZIn = Ctrl<Button>("BtnTreemapZoomIn");
            if (btnTmZIn != null) btnTmZIn.Click += delegate
            {
                if (!IsChecked("RbChartTreemap") || _activeNode == null) return;
                var hb = Ctrl<FrameworkElement>("ChartHostBorder");
                double vw = hb != null ? Math.Max(320.0, hb.ActualWidth - 4.0) : 640.0;
                double vh = hb != null ? Math.Max(180.0, hb.ActualHeight - 4.0) : 360.0;
                ZoomTreemapAt(1.35, new Point(vw / 2.0, vh / 2.0), vw, vh);
            };
            var btnTmZOut = Ctrl<Button>("BtnTreemapZoomOut");
            if (btnTmZOut != null) btnTmZOut.Click += delegate
            {
                if (!IsChecked("RbChartTreemap") || _activeNode == null) return;
                var hb = Ctrl<FrameworkElement>("ChartHostBorder");
                double vw = hb != null ? Math.Max(320.0, hb.ActualWidth - 4.0) : 640.0;
                double vh = hb != null ? Math.Max(180.0, hb.ActualHeight - 4.0) : 360.0;
                ZoomTreemapAt(1.0 / 1.35, new Point(vw / 2.0, vh / 2.0), vw, vh);
            };
            var btnTmZRst = Ctrl<Button>("BtnTreemapZoomReset");
            if (btnTmZRst != null) btnTmZRst.Click += delegate { ResetTreemapZoom(true); };

            var chartHost = Ctrl<FrameworkElement>("ChartHostBorder");
            var chartCanvas = Ctrl<Canvas>("ChartCanvas");
            if (chartHost != null && chartCanvas != null)
            {
                chartHost.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs e)
                {
                    if (!IsChecked("RbChartTreemap") || _activeNode == null) return;
                    e.Handled = true;
                    double vw = Math.Max(320.0, chartHost.ActualWidth - 4.0);
                    double vh = Math.Max(180.0, chartHost.ActualHeight - 4.0);
                    Point pt = e.GetPosition(chartCanvas);
                    double factor = e.Delta > 0 ? 1.25 : (1.0 / 1.25);
                    ZoomTreemapAt(factor, pt, vw, vh);
                };

                chartCanvas.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    if (!IsChecked("RbChartTreemap") || _treemapZoom <= 1.01) return;
                    _treemapDragStart = e.GetPosition(chartHost);
                    _treemapPanStartX = _treemapPanX;
                    _treemapPanStartY = _treemapPanY;
                    _treemapDragging = true;
                    _treemapDragMoved = false;
                };

                chartCanvas.PreviewMouseMove += delegate(object s, MouseEventArgs e)
                {
                    if (!_treemapDragging || !IsChecked("RbChartTreemap") || _treemapZoom <= 1.01) return;
                    if (e.LeftButton != MouseButtonState.Pressed)
                    {
                        _treemapDragging = false;
                        if (chartCanvas.IsMouseCaptured) chartCanvas.ReleaseMouseCapture();
                        return;
                    }
                    Point cur = e.GetPosition(chartHost);
                    double dx = cur.X - _treemapDragStart.X;
                    double dy = cur.Y - _treemapDragStart.Y;
                    if (!_treemapDragMoved && (Math.Abs(dx) > 4.0 || Math.Abs(dy) > 4.0))
                    {
                        _treemapDragMoved = true;
                        chartCanvas.CaptureMouse();
                    }
                    if (_treemapDragMoved)
                    {
                        double vw = Math.Max(320.0, chartHost.ActualWidth - 4.0);
                        double vh = Math.Max(180.0, chartHost.ActualHeight - 4.0);
                        _treemapPanX = _treemapPanStartX + dx;
                        _treemapPanY = _treemapPanStartY + dy;
                        ClampTreemapPan(vw, vh);
                        if (_activeNode != null) RenderChartTab(_activeNode);
                    }
                };

                chartCanvas.PreviewMouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    if (!_treemapDragging) return;
                    _treemapDragging = false;
                    if (chartCanvas.IsMouseCaptured) chartCanvas.ReleaseMouseCapture();
                };
            }

            var btnExpTm = Ctrl<Button>("BtnExportTreemapFiles");
            if (btnExpTm != null) btnExpTm.Click += delegate
            {
                if (_lastTreemapFiles.Count == 0) return;
                var rows = _lastTreemapFiles.Select(f => new Dictionary<string, string>
                {
                    {"Nom", f.Name}, {"Taille", FormatSize(f.RawSize)}, {"TailleOctets", f.RawSize.ToString()},
                    {"Modifie", f.LastWriteTime.ToString("yyyy-MM-dd HH:mm")}, {"Chemin", f.FullPath}
                }).ToList();
                string safeExt = Regex.Replace(_lastTreemapExt ?? "ext", @"[^a-zA-Z0-9]", "_");
                ExportCsvFrench(rows, new string[] { "Nom","Taille","TailleOctets","Modifie","Chemin" }, "TreeGauge_Treemap_" + safeExt + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
            };

            var tmGrid = Ctrl<DataGrid>("TreemapFilesGrid");
            if (tmGrid != null) tmGrid.MouseDoubleClick += delegate(object s, MouseButtonEventArgs e)
            {
                if (!IsDataRowDoubleClick(e)) return;
                var it = tmGrid.SelectedItem as SimpleFileDisplayRow;
                if (it != null && !string.IsNullOrWhiteSpace(it.FullPath)) InvokeOpenFileSafe(it.FullPath);
            };

            // Extensions
            var chkFam = Ctrl<CheckBox>("ChkGroupFamilies");
            if (chkFam != null) chkFam.Click += delegate { if (_activeNode != null) RenderExtensionsTab(_activeNode); };

            var extGrid = Ctrl<DataGrid>("ExtensionsGrid");
            if (extGrid != null)
            {
                extGrid.SelectionChanged += delegate
                {
                    var row = extGrid.SelectedItem as ExtensionRowItem;
                    if (row != null) SelectExtensionRow(row);
                };
            }

            var cmbExtPs = Ctrl<ComboBox>("CmbExtFilesPageSize");
            if (cmbExtPs != null) cmbExtPs.SelectionChanged += delegate
            {
                var sel = cmbExtPs.SelectedItem as ComboBoxItem;
                if (sel != null && sel.Tag != null) { _extFilesPageSize = int.Parse(Convert.ToString(sel.Tag)); _extFilesPageIndex = 1; UpdateExtFilesPage(); }
            };
            var bExtFirst = Ctrl<Button>("BtnExtFilesFirst"); if (bExtFirst != null) bExtFirst.Click += delegate { if (_extFilesPageIndex != 1) { _extFilesPageIndex = 1; UpdateExtFilesPage(); } };
            var bExtPrev = Ctrl<Button>("BtnExtFilesPrev"); if (bExtPrev != null) bExtPrev.Click += delegate { if (_extFilesPageIndex > 1) { _extFilesPageIndex--; UpdateExtFilesPage(); } };
            var bExtNext = Ctrl<Button>("BtnExtFilesNext"); if (bExtNext != null) bExtNext.Click += delegate { _extFilesPageIndex++; UpdateExtFilesPage(); };
            var bExtLast = Ctrl<Button>("BtnExtFilesLast"); if (bExtLast != null) bExtLast.Click += delegate { _extFilesPageIndex = int.MaxValue; UpdateExtFilesPage(); };

            var extFilesGrid = Ctrl<DataGrid>("ExtFilesGrid");
            if (extFilesGrid != null)
            {
                extFilesGrid.SelectionChanged += delegate { SetEnabled("BtnExtFilesOpenExplorer", extFilesGrid.SelectedItem is DetailRowItem); };
                extFilesGrid.MouseDoubleClick += delegate(object s, MouseButtonEventArgs e)
                {
                    if (!IsDataRowDoubleClick(e)) return;
                    var item = extFilesGrid.SelectedItem as DetailRowItem;
                    if (item != null && !string.IsNullOrWhiteSpace(item.FullPath)) InvokeOpenFileSafe(item.FullPath);
                };
                extFilesGrid.Sorting += delegate(object s, DataGridSortingEventArgs e)
                {
                    e.Handled = true;
                    if (_extFilesAllRows == null || _extFilesAllRows.Count == 0) return;
                    string prop = e.Column.SortMemberPath;
                    if (string.IsNullOrWhiteSpace(prop)) return;
                    if (string.Equals(_extFilesSortProp, prop, StringComparison.OrdinalIgnoreCase)) _extFilesSortAsc = !_extFilesSortAsc;
                    else { _extFilesSortProp = prop; _extFilesSortAsc = (prop == "Name" || prop == "Type" || prop == "Owner" || prop == "Location"); }
                    if (prop == "LastWriteTime" || prop == "ModifStr") _extFilesColorMode = "Modified";
                    else if (prop == "LastAccessTime" || prop == "AccessStr") _extFilesColorMode = "Accessed";
                    else if (prop == "RawSize" || prop == "SizeStr" || prop == "PctVal") _extFilesColorMode = "Size";
                    _extFilesAllRows = DetailsEngine.SortAndColor(_extFilesAllRows, _extFilesSortProp, _extFilesSortAsc, _extFilesColorMode);
                    _extFilesPageIndex = 1;
                    UpdateExtFilesColorLabel();
                    UpdateExtFilesPage();
                };
            }

            var chkExtAll = Ctrl<CheckBox>("ChkExtFilesSelectAll");
            if (chkExtAll != null) chkExtAll.Click += delegate
            {
                if (_extFilesAllRows == null) return;
                bool st = (chkExtAll.IsChecked == true);
                foreach (var r in _extFilesAllRows) r.IsSelected = st;
                if (extFilesGrid != null) extFilesGrid.Items.Refresh();
            };

            var bExtOpen = Ctrl<Button>("BtnExtFilesOpenExplorer");
            if (bExtOpen != null) bExtOpen.Click += delegate
            {
                var item = extFilesGrid != null ? extFilesGrid.SelectedItem as DetailRowItem : null;
                if (item != null && !string.IsNullOrWhiteSpace(item.FullPath)) ShellHelper.OpenInExplorer(item.FullPath, false);
                else if (_activeNode != null) ShellHelper.OpenInExplorer(_activeNode.FullPath, true);
            };

            var bExtDel = Ctrl<Button>("BtnExtFilesDeleteChecked");
            if (bExtDel != null) bExtDel.Click += delegate
            {
                if (_extFilesAllRows == null) return;
                InvokeDeleteDetailRowsList(_extFilesAllRows.Where(r => r.IsSelected).ToList(), "Extensions", delegate
                {
                    if (_activeNode != null) { RenderExtensionsTab(_activeNode); }
                });
            };

            var bExtCsv = Ctrl<Button>("BtnExportExtFilesCsv");
            if (bExtCsv != null) bExtCsv.Click += delegate
            {
                if (_extFilesAllRows == null || _extFilesAllRows.Count == 0) return;
                var rows = _extFilesAllRows.Select(r => new Dictionary<string, string>
                {
                    {"Nom", r.Name}, {"Type", r.Type}, {"Taille", r.SizeStr}, {"TailleOctets", r.RawSize.ToString()},
                    {"Pct", r.PctStr}, {"Modifie", r.ModifStr}, {"DernierAcces", r.AccessStr}, {"Emplacement", r.Location}, {"Proprietaire", r.Owner}, {"Chemin", r.FullPath}
                }).ToList();
                string safe = Regex.Replace(_extSelectedLabel ?? "ext", @"[^a-zA-Z0-9]", "_");
                ExportCsvFrench(rows, new string[] { "Nom","Type","Taille","TailleOctets","Pct","Modifie","DernierAcces","Emplacement","Proprietaire","Chemin" }, "TreeGauge_Extension_" + safe + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
            };

            // Details
            var cmbDetPs = Ctrl<ComboBox>("CmbDetailsPageSize");
            if (cmbDetPs != null) cmbDetPs.SelectionChanged += delegate
            {
                var sel = cmbDetPs.SelectedItem as ComboBoxItem;
                if (sel != null && sel.Tag != null) { _detailsPageSize = int.Parse(Convert.ToString(sel.Tag)); _detailsPageIndex = 1; UpdateDetailsPage(); }
            };
            var bDFirst = Ctrl<Button>("BtnDetailsFirst"); if (bDFirst != null) bDFirst.Click += delegate { if (_detailsPageIndex != 1) { _detailsPageIndex = 1; UpdateDetailsPage(); } };
            var bDPrev = Ctrl<Button>("BtnDetailsPrev"); if (bDPrev != null) bDPrev.Click += delegate { if (_detailsPageIndex > 1) { _detailsPageIndex--; UpdateDetailsPage(); } };
            var bDNext = Ctrl<Button>("BtnDetailsNext"); if (bDNext != null) bDNext.Click += delegate { _detailsPageIndex++; UpdateDetailsPage(); };
            var bDLast = Ctrl<Button>("BtnDetailsLast"); if (bDLast != null) bDLast.Click += delegate { _detailsPageIndex = int.MaxValue; UpdateDetailsPage(); };

            var detGrid = Ctrl<DataGrid>("DetailsGrid");
            if (detGrid != null)
            {
                detGrid.SelectionChanged += delegate
                {
                    var item = detGrid.SelectedItem as DetailRowItem;
                    if (item == null) { SetEnabled("BtnDetailsOpenExplorer", _activeNode != null); return; }
                    SetEnabled("BtnDetailsOpenExplorer", true);
                    if (item.IsDir && item.Node != null) HighlightTreeFolder(item.Node);
                    else if (item.ContainingFolder != null) HighlightTreeFolder(item.ContainingFolder);
                };
                detGrid.MouseDoubleClick += delegate(object s, MouseButtonEventArgs e)
                {
                    if (!IsDataRowDoubleClick(e)) return;
                    var item = detGrid.SelectedItem as DetailRowItem;
                    if (item == null) return;
                    if (item.IsDir && item.Node != null) SelectFolderNode(item.Node, true, true, true);
                    else if (!string.IsNullOrWhiteSpace(item.FullPath)) InvokeOpenFileSafe(item.FullPath);
                };
                detGrid.Sorting += delegate(object s, DataGridSortingEventArgs e)
                {
                    e.Handled = true;
                    if (_detailsAllRows == null || _detailsAllRows.Count == 0) return;
                    string prop = e.Column.SortMemberPath;
                    if (string.IsNullOrWhiteSpace(prop)) return;
                    if (string.Equals(_detailsSortProp, prop, StringComparison.OrdinalIgnoreCase)) _detailsSortAsc = !_detailsSortAsc;
                    else { _detailsSortProp = prop; _detailsSortAsc = (prop == "Name" || prop == "TypeLabel" || prop == "Owner"); }
                    if (prop == "LastWriteTime" || prop == "ModifStr") _detailsColorMode = "Modified";
                    else if (prop == "LastAccessTime" || prop == "AccessStr") _detailsColorMode = "Accessed";
                    else if (prop == "RawSize" || prop == "SizeStr" || prop == "AllocatedSize" || prop == "AllocStr") _detailsColorMode = "Size";
                    _detailsAllRows = DetailsEngine.SortAndColor(_detailsAllRows, _detailsSortProp, _detailsSortAsc, _detailsColorMode);
                    _detailsPageIndex = 1;
                    UpdateDetailsColorLabel();
                    UpdateDetailsPage();
                };
            }

            var chkDetAll = Ctrl<CheckBox>("ChkDetailsSelectAll");
            if (chkDetAll != null) chkDetAll.Click += delegate
            {
                if (_detailsAllRows == null) return;
                bool st = (chkDetAll.IsChecked == true);
                foreach (var r in _detailsAllRows) r.IsSelected = st;
                if (detGrid != null) detGrid.Items.Refresh();
            };

            var bDetExp = Ctrl<Button>("BtnDetailsOpenExplorer");
            if (bDetExp != null) bDetExp.Click += delegate
            {
                var item = detGrid != null ? detGrid.SelectedItem as DetailRowItem : null;
                if (item != null && !string.IsNullOrWhiteSpace(item.FullPath)) ShellHelper.OpenInExplorer(item.FullPath, item.IsDir);
                else if (_activeNode != null) ShellHelper.OpenInExplorer(_activeNode.FullPath, true);
            };

            var bDetCsv = Ctrl<Button>("BtnExportDetailsCsv");
            if (bDetCsv != null) bDetCsv.Click += delegate
            {
                if (_detailsAllRows == null || _detailsAllRows.Count == 0) return;
                var rows = _detailsAllRows.Select(r => new Dictionary<string, string>
                {
                    {"Nom", r.Name}, {"Type", r.Type}, {"Taille", r.SizeStr}, {"TailleOctets", r.RawSize.ToString()},
                    {"Alloue", r.AllocStr}, {"PctParent", r.PctStr}, {"Modifie", r.ModifStr}, {"DernierAcces", r.AccessStr}, {"Proprietaire", r.Owner}, {"Chemin", r.FullPath}
                }).ToList();
                ExportCsvFrench(rows, new string[] { "Nom","Type","Taille","TailleOctets","Alloue","PctParent","Modifie","DernierAcces","Proprietaire","Chemin" }, "TreeGauge_Details_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
            };

            var bDetDel = Ctrl<Button>("BtnDetailsDeleteChecked");
            if (bDetDel != null) bDetDel.Click += delegate
            {
                if (_detailsAllRows == null) return;
                var checkedItems = _detailsAllRows.Where(r => r.IsSelected).ToList();
                if (checkedItems.Count == 0) { MessageBox.Show("Cochez au moins un élément à supprimer.", "TreeGauge", MessageBoxButton.OK, MessageBoxImage.Information); return; }
                long tot = checkedItems.Sum(x => x.RawSize);
                var conf = ConfirmTreeGaugeDeletion(checkedItems.Select(x => x.FullPath).ToArray(), checkedItems.Count + " élément(s) (" + FormatSize(tot) + ")", "Détails");
                if (!conf.Confirmed) return;
                var removedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int del = 0, err = 0;
                foreach (var it in checkedItems)
                {
                    string delErr;
                    if (it.IsDir && Directory.Exists(it.FullPath))
                    {
                        if (SafeDeleteToRecycleBin(it.FullPath, true, out delErr))
                        {
                            if (it.Node != null && it.Node.Parent != null)
                            {
                                it.Node.Parent.SubFolders.Remove(it.Node);
                                it.Node.Parent.AddSizeBubbleUp(-it.Node.RawSize, -it.Node.AllocatedSize, -it.Node.TotalFilesCount, -(it.Node.TotalFoldersCount + 1));
                                it.Node.Parent.SyncToUi();
                            }
                            WriteDeleteAuditEntry(it.FullPath, it.RawSize, true, conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille", "Détails", "OK");
                            del++;
                        }
                        else
                        {
                            WriteDeleteAuditEntry(it.FullPath, it.RawSize, true, conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille", "Détails", "ERREUR: " + (delErr ?? ""));
                            err++;
                        }
                    }
                    else if (!it.IsDir && File.Exists(it.FullPath))
                    {
                        if (SafeDeleteToRecycleBin(it.FullPath, false, out delErr))
                        {
                            removedPaths.Add(it.FullPath);
                            WriteDeleteAuditEntry(it.FullPath, it.RawSize, false, conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille", "Détails", "OK");
                            del++;
                        }
                        else
                        {
                            WriteDeleteAuditEntry(it.FullPath, it.RawSize, false, conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille", "Détails", "ERREUR: " + (delErr ?? ""));
                            err++;
                        }
                    }
                }
                if (removedPaths.Count > 0 && _activeNode != null) ArchiveActionEngine.RemovePathsFromTree(GetRootOfNode(_activeNode), removedPaths);
                InvalidateAnalysisCaches();
                if (_activeNode != null) { UpdateSummaryBar(_activeNode); RenderDetailsTab(_activeNode); }
                SetStatus("Détails : " + del + " élément(s) supprimé(s) (" + err + " erreur(s)).");
            };

            // Age events
            foreach (string rbName in new string[] { "RbAgeModif","RbAgeAccess","RbAgeSize","RbAgeCount" })
            {
                var rb = Ctrl<RadioButton>(rbName);
                if (rb != null) rb.Checked += delegate { if (_activeNode != null) RenderAgeTab(_activeNode); };
            }
            var bAgeApply = Ctrl<Button>("BtnAgeApply");
            if (bAgeApply != null) bAgeApply.Click += delegate { if (_activeNode != null) RenderAgeTab(_activeNode); };
            var bAgeReset = Ctrl<Button>("BtnAgeReset");
            if (bAgeReset != null) bAgeReset.Click += delegate
            {
                SetTb("TxtAgeVal1", "1"); SetCb("CmbAgeUnit1", 0);
                SetTb("TxtAgeVal2", "1"); SetCb("CmbAgeUnit2", 1);
                SetTb("TxtAgeVal3", "1"); SetCb("CmbAgeUnit3", 2);
                SetTb("TxtAgeVal4", "6"); SetCb("CmbAgeUnit4", 2);
                SetTb("TxtAgeVal5", "1"); SetCb("CmbAgeUnit5", 3);
                SetTb("TxtAgeVal6", "2"); SetCb("CmbAgeUnit6", 3);
                if (_activeNode != null) RenderAgeTab(_activeNode);
            };
            var bAgeCsv = Ctrl<Button>("BtnExportAgeCsv");
            if (bAgeCsv != null) bAgeCsv.Click += delegate
            {
                if (_ageFilesAllRows == null || _ageFilesAllRows.Count == 0) return;
                var rows = _ageFilesAllRows.Select(r => new Dictionary<string, string>
                {
                    {"Nom", r.Name}, {"Type", r.Type}, {"Taille", r.SizeStr}, {"TailleOctets", r.RawSize.ToString()},
                    {"Pct", r.PctStr}, {"DerniereModif", r.ModifStr}, {"DernierAcces", r.AccessStr}, {"Emplacement", r.Location}, {"Proprietaire", r.Owner}, {"Chemin", r.FullPath}
                }).ToList();
                string safe = Regex.Replace(_lastAgeBucketLabel ?? "age", @"[^a-zA-Z0-9]", "_");
                ExportCsvFrench(rows, new string[] { "Nom","Type","Taille","TailleOctets","Pct","DerniereModif","DernierAcces","Emplacement","Proprietaire","Chemin" }, "TreeGauge_Age_" + safe + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
            };

            var cmbAgePs = Ctrl<ComboBox>("CmbAgeFilesPageSize");
            if (cmbAgePs != null) cmbAgePs.SelectionChanged += delegate
            {
                var sel = cmbAgePs.SelectedItem as ComboBoxItem;
                if (sel != null && sel.Tag != null) { _ageFilesPageSize = int.Parse(Convert.ToString(sel.Tag)); _ageFilesPageIndex = 1; UpdateAgeFilesPage(); }
            };
            var bAgeFirst = Ctrl<Button>("BtnAgeFilesFirst"); if (bAgeFirst != null) bAgeFirst.Click += delegate { if (_ageFilesPageIndex != 1) { _ageFilesPageIndex = 1; UpdateAgeFilesPage(); } };
            var bAgePrev = Ctrl<Button>("BtnAgeFilesPrev"); if (bAgePrev != null) bAgePrev.Click += delegate { if (_ageFilesPageIndex > 1) { _ageFilesPageIndex--; UpdateAgeFilesPage(); } };
            var bAgeNext = Ctrl<Button>("BtnAgeFilesNext"); if (bAgeNext != null) bAgeNext.Click += delegate { _ageFilesPageIndex++; UpdateAgeFilesPage(); };
            var bAgeLast = Ctrl<Button>("BtnAgeFilesLast"); if (bAgeLast != null) bAgeLast.Click += delegate { _ageFilesPageIndex = int.MaxValue; UpdateAgeFilesPage(); };

            var ageGrid = Ctrl<DataGrid>("AgeFilesGrid");
            if (ageGrid != null)
            {
                ageGrid.SelectionChanged += delegate { SetEnabled("BtnAgeFilesOpenExplorer", ageGrid.SelectedItem is DetailRowItem); };
                ageGrid.MouseDoubleClick += delegate(object s, MouseButtonEventArgs e)
                {
                    if (!IsDataRowDoubleClick(e)) return;
                    var it = ageGrid.SelectedItem as DetailRowItem;
                    if (it != null && !string.IsNullOrWhiteSpace(it.FullPath)) InvokeOpenFileSafe(it.FullPath);
                };
                ageGrid.Sorting += delegate(object s, DataGridSortingEventArgs e)
                {
                    e.Handled = true;
                    if (_ageFilesAllRows == null || _ageFilesAllRows.Count == 0) return;
                    string prop = e.Column.SortMemberPath;
                    if (string.IsNullOrWhiteSpace(prop)) return;
                    if (string.Equals(_ageFilesSortProp, prop, StringComparison.OrdinalIgnoreCase)) _ageFilesSortAsc = !_ageFilesSortAsc;
                    else { _ageFilesSortProp = prop; _ageFilesSortAsc = (prop == "Name" || prop == "Type" || prop == "Owner" || prop == "Location"); }
                    if (prop == "LastWriteTime" || prop == "ModifStr") _ageFilesColorMode = "Modified";
                    else if (prop == "LastAccessTime" || prop == "AccessStr") _ageFilesColorMode = "Accessed";
                    else if (prop == "RawSize" || prop == "SizeStr" || prop == "PctVal") _ageFilesColorMode = "Size";
                    _ageFilesAllRows = DetailsEngine.SortAndColor(_ageFilesAllRows, _ageFilesSortProp, _ageFilesSortAsc, _ageFilesColorMode);
                    _ageFilesPageIndex = 1;
                    UpdateAgeFilesColorLabel();
                    UpdateAgeFilesPage();
                };
            }

            var chkAgeAll = Ctrl<CheckBox>("ChkAgeFilesSelectAll");
            if (chkAgeAll != null) chkAgeAll.Click += delegate
            {
                if (_ageFilesAllRows == null) return;
                bool st = (chkAgeAll.IsChecked == true);
                foreach (var r in _ageFilesAllRows) r.IsSelected = st;
                if (ageGrid != null) ageGrid.Items.Refresh();
            };

            var bAgeOpen = Ctrl<Button>("BtnAgeFilesOpenExplorer");
            if (bAgeOpen != null) bAgeOpen.Click += delegate
            {
                var item = ageGrid != null ? ageGrid.SelectedItem as DetailRowItem : null;
                if (item != null && !string.IsNullOrWhiteSpace(item.FullPath)) ShellHelper.OpenInExplorer(item.FullPath, false);
                else if (_activeNode != null) ShellHelper.OpenInExplorer(_activeNode.FullPath, true);
            };

            var bAgeDel = Ctrl<Button>("BtnAgeFilesDeleteChecked");
            if (bAgeDel != null) bAgeDel.Click += delegate
            {
                if (_ageFilesAllRows == null) return;
                InvokeDeleteDetailRowsList(_ageFilesAllRows.Where(r => r.IsSelected).ToList(), "Âge des fichiers", delegate
                {
                    if (_activeNode != null) { RenderAgeTab(_activeNode); }
                });
            };

            // Top100 events
            var t100Grid = Ctrl<DataGrid>("Top100Grid");
            if (t100Grid != null)
            {
                t100Grid.SelectionChanged += delegate
                {
                    bool has = t100Grid.SelectedItem is Top100RowItem;
                    SetEnabled("BtnTop100OpenExplorer", has);
                    SetEnabled("BtnTop100OpenFolder", has);
                };
                t100Grid.MouseDoubleClick += delegate(object s, MouseButtonEventArgs e)
                {
                    if (!IsDataRowDoubleClick(e)) return;
                    var f = t100Grid.SelectedItem as Top100RowItem;
                    if (f != null && !string.IsNullOrWhiteSpace(f.FullPath)) InvokeOpenFileSafe(f.FullPath);
                };
            }
            var bT100Exp = Ctrl<Button>("BtnTop100OpenExplorer");
            if (bT100Exp != null) bT100Exp.Click += delegate { var f = t100Grid != null ? t100Grid.SelectedItem as Top100RowItem : null; if (f != null) ShellHelper.OpenInExplorer(f.FullPath, false); };
            var bT100Folder = Ctrl<Button>("BtnTop100OpenFolder");
            if (bT100Folder != null) bT100Folder.Click += delegate
            {
                var f = t100Grid != null ? t100Grid.SelectedItem as Top100RowItem : null;
                if (f != null && !string.IsNullOrWhiteSpace(f.FullPath)) ShellHelper.OpenInExplorer(f.FullPath, false);
                else if (_activeNode != null) ShellHelper.OpenInExplorer(_activeNode.FullPath, true);
            };
            var chkT100 = Ctrl<CheckBox>("ChkTop100SelectAll");
            if (chkT100 != null) chkT100.Click += delegate
            {
                if (_cachedTop100Rows == null) return;
                bool st = (chkT100.IsChecked == true);
                foreach (var r in _cachedTop100Rows) r.IsSelected = st;
                if (t100Grid != null) t100Grid.Items.Refresh();
            };
            var bT100Del = Ctrl<Button>("BtnTop100DeleteChecked");
            if (bT100Del != null) bT100Del.Click += delegate
            {
                if (_cachedTop100Rows == null) return;
                InvokeSendTop100ToRecycleBin(_cachedTop100Rows.Where(r => r.IsSelected).ToList());
            };
            var bT100Csv = Ctrl<Button>("BtnExportTop100Csv");
            if (bT100Csv != null) bT100Csv.Click += delegate
            {
                if (_lastTop100Rows.Count == 0) return;
                var rows = _lastTop100Rows.Select(f => new Dictionary<string, string>
                {
                    {"Rang", f.Rank.ToString()}, {"Nom", f.Name}, {"Taille", f.SizeStr}, {"TailleOctets", f.RawSize.ToString()},
                    {"Modifie", f.ModifStr}, {"DernierAcces", f.AccessStr}, {"Chemin", f.FullPath}
                }).ToList();
                ExportCsvFrench(rows, new string[] { "Rang","Nom","Taille","TailleOctets","Modifie","DernierAcces","Chemin" }, "TreeGauge_Top100_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
            };

            // History events
            foreach (string chk in new string[] { "ChkHistZero","ChkHistGrid","ChkHistLabels","ChkHistSmooth","ChkHistPoints" })
            {
                var c = Ctrl<CheckBox>(chk);
                if (c != null) c.Click += delegate { if (_activeNode != null) RenderHistoryTab(_activeNode); };
            }
            var bHIn = Ctrl<Button>("BtnHistZoomIn");
            if (bHIn != null) bHIn.Click += delegate { _histZoom = Math.Min(4.0, Math.Round(_histZoom + 0.25, 2)); SetEnabled("BtnHistZoomReset", _histZoom != 1.0); if (_activeNode != null) RenderHistoryTab(_activeNode); };
            var bHOut = Ctrl<Button>("BtnHistZoomOut");
            if (bHOut != null) bHOut.Click += delegate { _histZoom = Math.Max(1.0, Math.Round(_histZoom - 0.25, 2)); SetEnabled("BtnHistZoomReset", _histZoom != 1.0); if (_activeNode != null) RenderHistoryTab(_activeNode); };
            var bHRst = Ctrl<Button>("BtnHistZoomReset");
            if (bHRst != null) bHRst.Click += delegate { _histZoom = 1.0; SetEnabled("BtnHistZoomReset", false); if (_activeNode != null) RenderHistoryTab(_activeNode); };
        }

        private void SetTb(string name, string val) { var tb = Ctrl<TextBox>(name); if (tb != null) tb.Text = val; }
        private void SetCb(string name, int idx) { var cb = Ctrl<ComboBox>(name); if (cb != null && idx >= 0 && idx < cb.Items.Count) cb.SelectedIndex = idx; }

        internal void InvalidateAnalysisCaches()
        {
            _cachedTreemapNode = null; _cachedTreemapStats = null; _cachedTreemapBlocks = null;
            ResetTreemapZoom(false);
            _cachedExtKey = ""; _cachedExtRows = null;
            _cachedAgeKey = ""; _cachedAgeBuckets = null;
            _cachedTop100Key = ""; _cachedTop100Rows = null;
            _cachedCostKey = ""; _cachedCostSplit = null; _cachedCostProfileKey = ""; _cachedCostProfile = null;
            _cachedAnomKey = ""; _cachedAnomResult = null;
            _cachedArchKey = ""; _cachedOwnersKey = ""; _cachedOwnersResult = null;
        }

        internal void InvokeSendTop100ToRecycleBin(List<Top100RowItem> items)
        {
            if (items == null || items.Count == 0) { MessageBox.Show("Cochez au moins un fichier dans le Top 100.", "TreeGauge", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            long tot = items.Sum(x => x.RawSize);
            var conf = ConfirmTreeGaugeDeletion(items.Select(x => x.FullPath).ToArray(), items.Count + " fichier(s) (" + FormatSize(tot) + ")", "Top 100");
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
                        WriteDeleteAuditEntry(it.FullPath, it.RawSize, false, conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille", "Top 100", "OK");
                        del++;
                    }
                    else
                    {
                        WriteDeleteAuditEntry(it.FullPath, it.RawSize, false, conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille", "Top 100", "ERREUR: " + (delErr ?? ""));
                        err++;
                    }
                }
            }
            if (rem.Count > 0 && _activeNode != null) ArchiveActionEngine.RemovePathsFromTree(GetRootOfNode(_activeNode), rem);
            InvalidateAnalysisCaches();
            if (_activeNode != null) { UpdateSummaryBar(_activeNode); RenderTop100Tab(_activeNode); }
            SetStatus("Top 100 : " + del + " fichier(s) supprimé(s) (" + err + " erreur(s)).");
        }

        internal void UpdateDetailsColorLabel()
        {
            string txt = _detailsColorMode == "Modified" ? "Coloration : Date de modification (≥ 2 ans Rouge → Vert pâle)"
                : _detailsColorMode == "Accessed" ? "Coloration : Dernier accès (≥ 2 ans Rouge → Vert pâle)"
                : "Coloration : Taille (≥ 5 Go Rouge → Vert pâle)";
            SetText("LblDetailsColorMode", txt);
        }

        internal void UpdateDetailsPage()
        {
            var dg = Ctrl<DataGrid>("DetailsGrid");
            if (_detailsAllRows == null || _detailsAllRows.Count == 0)
            {
                if (dg != null) dg.ItemsSource = null;
                SetText("LblDetailsPageInfo", "Page 1 / 1 (0 éléments)");
                SetEnabled("BtnDetailsFirst", false); SetEnabled("BtnDetailsPrev", false);
                SetEnabled("BtnDetailsNext", false); SetEnabled("BtnDetailsLast", false);
                SetEnabled("BtnDetailsDeleteChecked", false);
                var chk = Ctrl<CheckBox>("ChkDetailsSelectAll"); if (chk != null) chk.IsChecked = false;
                return;
            }
            int total = _detailsAllRows.Count;
            int totalPages = _detailsPageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(total / (double)_detailsPageSize));
            if (_detailsPageIndex > totalPages) _detailsPageIndex = totalPages;
            if (_detailsPageIndex < 1) _detailsPageIndex = 1;
            if (dg != null) dg.ItemsSource = DetailsEngine.GetPage(_detailsAllRows, _detailsPageIndex, _detailsPageSize);
            SetText("LblDetailsPageInfo", "Page " + _detailsPageIndex + " / " + totalPages + " (" + total + " éléments)");
            SetEnabled("BtnDetailsFirst", _detailsPageIndex > 1);
            SetEnabled("BtnDetailsPrev", _detailsPageIndex > 1);
            SetEnabled("BtnDetailsNext", _detailsPageIndex < totalPages);
            SetEnabled("BtnDetailsLast", _detailsPageIndex < totalPages);
            SetEnabled("BtnDetailsDeleteChecked", true);
        }

        internal void RenderDetailsTab(FolderNode node)
        {
            if (node == null) return;
            string colorMode = _detailsColorMode;
            string sortProp = _detailsSortProp;
            bool sortAsc = _detailsSortAsc;
            int estItems = node.SubFolders.Count + node.DirectFilesCount;
            string key = node.FullPath + "|" + estItems + "|" + node.RawSize + "|" + colorMode + "|" + sortProp + "|" + sortAsc;

            RunTabComputeAsync<List<DetailRowItem>>(
                "Details",
                GetTabFriendlyLabel("Details"),
                key,
                node.Name,
                false,
                estItems,
                delegate
                {
                    var rows = DetailsEngine.BuildRows(node, colorMode);
                    if (sortProp != "RawSize" || sortAsc)
                        rows = DetailsEngine.SortAndColor(rows, sortProp, sortAsc, colorMode);
                    return rows;
                },
                delegate(List<DetailRowItem> rows)
                {
                    if (!object.ReferenceEquals(_activeNode, node)) return;
                    _detailsAllRows = rows;
                    _detailsPageIndex = 1;
                    var chk = Ctrl<CheckBox>("ChkDetailsSelectAll"); if (chk != null) chk.IsChecked = false;
                    UpdateDetailsColorLabel();
                    UpdateDetailsToolbar(node);
                    UpdateDetailsPage();
                },
                null);
        }

        private static Color AdjustColor(Color c, double factor)
        {
            if (factor >= 1.0)
            {
                double t = Math.Min(1.0, factor - 1.0);
                return Color.FromRgb(
                    (byte)Math.Min(255, c.R + (255 - c.R) * t),
                    (byte)Math.Min(255, c.G + (255 - c.G) * t),
                    (byte)Math.Min(255, c.B + (255 - c.B) * t));
            }
            double k = Math.Max(0.0, factor);
            return Color.FromRgb((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k));
        }

        private static Color ExtractBrushColor(Brush b)
        {
            var sc = b as SolidColorBrush;
            return sc != null ? sc.Color : Color.FromRgb(37, 99, 235);
        }

        private static LinearGradientBrush MakeVerticalGrad(Color cTop, Color cBot)
        {
            var g = new LinearGradientBrush(cTop, cBot, new Point(0, 0), new Point(0, 1));
            g.Freeze();
            return g;
        }

        private static LinearGradientBrush MakeDiagGrad(Color c1, Color c2)
        {
            var g = new LinearGradientBrush(c1, c2, new Point(0, 0), new Point(1, 1));
            g.Freeze();
            return g;
        }

        private static LinearGradientBrush MakeCylinderSideGrad(Color baseCol)
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
            g.GradientStops.Add(new GradientStop(AdjustColor(baseCol, 0.52), 0.0));
            g.GradientStops.Add(new GradientStop(AdjustColor(baseCol, 0.78), 0.45));
            g.GradientStops.Add(new GradientStop(AdjustColor(baseCol, 0.48), 1.0));
            g.Freeze();
            return g;
        }

        private static string BuildPieSideArcGeometry(double cx, double cy, double rx, double ry, double depth, double a1Deg, double a2Deg)
        {
            double r1 = a1Deg * Math.PI / 180.0;
            double r2 = a2Deg * Math.PI / 180.0;
            double tx1 = cx + rx * Math.Cos(r1);
            double ty1 = cy + ry * Math.Sin(r1);
            double tx2 = cx + rx * Math.Cos(r2);
            double ty2 = cy + ry * Math.Sin(r2);
            int largeArc = (a2Deg - a1Deg) > 180.0 ? 1 : 0;
            return string.Format(CultureInfo.InvariantCulture,
                "M {0:0.##},{1:0.##} A {2:0.##},{3:0.##} 0 {4} 1 {5:0.##},{6:0.##} L {5:0.##},{7:0.##} A {2:0.##},{3:0.##} 0 {4} 0 {0:0.##},{8:0.##} Z",
                tx1, ty1, rx, ry, largeArc, tx2, ty2, ty2 + depth, ty1 + depth);
        }

        internal void RenderChartTab(FolderNode node)
        {
            var canvas = Ctrl<Canvas>("ChartCanvas");
            var hostB = Ctrl<FrameworkElement>("ChartHostBorder");
            var scroll = Ctrl<ScrollViewer>("ChartScrollViewer");
            if (canvas == null || hostB == null || node == null) return;
            canvas.Children.Clear();
            UpdateChartNavButtons(node);

            double w = Math.Max(320.0, hostB.ActualWidth - 4.0);
            double h = Math.Max(180.0, hostB.ActualHeight - 4.0);

            if (IsChecked("RbChartBar"))
            {
                SetTreemapPanelVisibility(false);
                if (scroll != null) scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                canvas.Width = Math.Max(300.0, w - 18.0);

                var barItems = new List<Tuple<string, long, double, int, FolderNode, bool>>();
                if (node.SubFolders != null)
                {
                    var subs = node.SubFolders;
                    int subCount = subs.Count;
                    for (int si = 0; si < subCount; si++)
                    {
                        FolderNode s;
                        try { if (si >= subs.Count) break; s = subs[si]; } catch { break; }
                        if (s != null)
                            barItems.Add(Tuple.Create(s.Name, s.RawSize, s.PercentOfParent, s.TotalFilesCount, s, true));
                    }
                }
                if (!node.IsVirtualFilesNode && node.DirectFilesCount > 0)
                {
                    double fPct = node.RawSize > 0 ? Math.Round((node.DirectFilesRawSize / (double)node.RawSize) * 100.0, 1) : 0.0;
                    barItems.Add(Tuple.Create("[" + node.DirectFilesCount + " Fichiers directs]", node.DirectFilesRawSize, fPct, node.DirectFilesCount, (FolderNode)null, false));
                }

                var items = barItems.OrderByDescending(x => x.Item2).Take(25).ToList();
                if (items.Count == 0)
                {
                    var empty = new TextBlock { Text = "Aucun sous-dossier ni fichier à afficher dans ce répertoire.", Foreground = Brushes.Gray };
                    Canvas.SetLeft(empty, 16); Canvas.SetTop(empty, 16);
                    canvas.Children.Add(empty); canvas.Height = h; return;
                }

                long maxVal = Math.Max(1L, items[0].Item2);
                double dx = 10.0, dy = 6.0, barH = 22.0;
                double barX = 186.0;
                double availBarW = Math.Max(90.0, canvas.Width - 445.0);
                double y = 18.0;
                Brush fgName = HexBrush(_isDarkTheme ? "#F3F3F3" : "#0F172A");
                Brush fgVal = HexBrush(_isDarkTheme ? "#CCCCCC" : "#64748B");
                Brush shadowBr = new SolidColorBrush(_isDarkTheme ? Color.FromArgb(90, 0, 0, 0) : Color.FromArgb(42, 15, 23, 42));
                shadowBr.Freeze();
                Brush hiStroke = new SolidColorBrush(Color.FromArgb(85, 255, 255, 255));
                hiStroke.Freeze();

                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    double barW = Math.Max(8.0, (it.Item2 / (double)maxVal) * availBarW);
                    string fTxt = it.Item4 == 1 ? "1 fichier" : (it.Item4.ToString("N0") + " fichiers");
                    string tip = it.Item1 + " — " + FormatSize(it.Item2) + " (" + it.Item3 + "%) — " + fTxt;

                    Color baseCol = ExtractBrushColor(_paletteBrushes[i % _paletteBrushes.Length]);
                    Brush frontBrush = MakeVerticalGrad(AdjustColor(baseCol, 1.15), AdjustColor(baseCol, 0.85));
                    var topBrush = new SolidColorBrush(AdjustColor(baseCol, 1.32)); topBrush.Freeze();
                    var sideBrush = new SolidColorBrush(AdjustColor(baseCol, 0.64)); sideBrush.Freeze();

                    // Drop shadow under bar
                    var shd = new Rectangle { Width = barW + 4.0, Height = barH, RadiusX = 2, RadiusY = 2, Fill = shadowBr, IsHitTestVisible = false };
                    Canvas.SetLeft(shd, barX + 4.0); Canvas.SetTop(shd, y + 4.0); canvas.Children.Add(shd);

                    // 3D top face
                    var topFace = new Polygon { Fill = topBrush, ToolTip = tip };
                    topFace.Points.Add(new Point(barX, y));
                    topFace.Points.Add(new Point(barX + dx, y - dy));
                    topFace.Points.Add(new Point(barX + barW + dx, y - dy));
                    topFace.Points.Add(new Point(barX + barW, y));

                    // 3D right side cap
                    var sideFace = new Polygon { Fill = sideBrush, ToolTip = tip };
                    sideFace.Points.Add(new Point(barX + barW, y));
                    sideFace.Points.Add(new Point(barX + barW + dx, y - dy));
                    sideFace.Points.Add(new Point(barX + barW + dx, y + barH - dy));
                    sideFace.Points.Add(new Point(barX + barW, y + barH));

                    // 3D front face with vertical specular gradient
                    var rect = new Rectangle { Width = barW, Height = barH, Fill = frontBrush, ToolTip = tip };
                    var hiLine = new Line { X1 = barX, X2 = barX + barW, Y1 = y + 0.5, Y2 = y + 0.5, Stroke = hiStroke, StrokeThickness = 1, IsHitTestVisible = false };

                    var rowLblPanel = new StackPanel { Orientation = Orientation.Horizontal, Width = 172, ToolTip = tip };
                    var rowIcon = it.Item6 ? FileIconResourceHelper.CreateWin11FolderIcon() : FileIconResourceHelper.CreateWin11FileIcon(null);
                    rowIcon.Margin = new Thickness(0, 0, 6, 0);
                    rowIcon.VerticalAlignment = VerticalAlignment.Center;
                    var lbl = new TextBlock { Text = it.Item1, Width = 148, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold, Foreground = fgName, VerticalAlignment = VerticalAlignment.Center };
                    rowLblPanel.Children.Add(rowIcon);
                    rowLblPanel.Children.Add(lbl);
                    bool canDrillBar = (it.Item6 && it.Item5 != null && it.Item5.SubFolders != null && it.Item5.SubFolders.Count > 0);
                    if (canDrillBar)
                    {
                        FolderNode target = it.Item5;
                        MouseButtonEventHandler nav = delegate { SelectFolderNode(target, true, true, true); };
                        rect.Cursor = Cursors.Hand; rect.MouseLeftButtonUp += nav;
                        topFace.Cursor = Cursors.Hand; topFace.MouseLeftButtonUp += nav;
                        sideFace.Cursor = Cursors.Hand; sideFace.MouseLeftButtonUp += nav;
                        rowLblPanel.Cursor = Cursors.Hand; rowLblPanel.MouseLeftButtonUp += nav;
                    }
                    canvas.Children.Add(topFace);
                    canvas.Children.Add(sideFace);
                    Canvas.SetLeft(rect, barX); Canvas.SetTop(rect, y); canvas.Children.Add(rect);
                    canvas.Children.Add(hiLine);
                    Canvas.SetLeft(rowLblPanel, 8); Canvas.SetTop(rowLblPanel, y + 3); canvas.Children.Add(rowLblPanel);

                    var valLbl = new TextBlock { Text = FormatSize(it.Item2) + " (" + it.Item3 + "%) — " + fTxt, Foreground = fgVal };
                    Canvas.SetLeft(valLbl, barX + barW + dx + 8.0); Canvas.SetTop(valLbl, y + 3); canvas.Children.Add(valLbl);
                    y += 35.0;
                }
                canvas.Height = Math.Max(h, y + 18.0);
            }
            else if (IsChecked("RbChartPie"))
            {
                SetTreemapPanelVisibility(false);
                if (scroll != null) scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
                canvas.Width = w; canvas.Height = h;

                if (_pieLastRenderedNode != node)
                {
                    _pieLastRenderedNode = node;
                    _pieExplodedFolder = null;
                }

                var pieSnap = new List<FolderNode>();
                if (node.SubFolders != null)
                {
                    var subs = node.SubFolders;
                    int subCount = subs.Count;
                    for (int si = 0; si < subCount; si++)
                    {
                        FolderNode s;
                        try { if (si >= subs.Count) break; s = subs[si]; } catch { break; }
                        if (s != null) pieSnap.Add(s);
                    }
                }
                var items = pieSnap.OrderByDescending(s => s.RawSize).Take(12).ToList();
                long total = items.Sum(s => s.RawSize);
                if (total <= 0) return;

                // Reserve generous width on the right for the interactive legend so it is never clipped
                double legendW = Math.Max(260.0, Math.Min(430.0, w * 0.40));
                double pieAreaW = Math.Max(180.0, w - legendW - 24.0);
                double rx = Math.Max(56.0, Math.Min((h / 2.0) - 46.0, (pieAreaW / 2.0) - 40.0));
                double ry = rx * 0.58;
                double depth = Math.Max(22.0, Math.Min(34.0, rx * 0.24));
                double explodeDist = Math.Max(24.0, Math.Min(34.0, rx * 0.22));
                double cx = (pieAreaW / 2.0) + 14.0;
                double cy = Math.Max(ry + explodeDist + 10.0, (h - depth) / 2.0);

                // Soft elliptical shadow beneath the 3D pie
                var shdBrush = new RadialGradientBrush(
                    Color.FromArgb(_isDarkTheme ? (byte)110 : (byte)55, 0, 0, 0),
                    Color.FromArgb(0, 0, 0, 0));
                shdBrush.Freeze();
                var shadowEll = new Ellipse { Width = rx * 2.12, Height = ry * 2.12, Fill = shdBrush, IsHitTestVisible = false };
                Canvas.SetLeft(shadowEll, cx - rx * 1.06 + 3.0);
                Canvas.SetTop(shadowEll, cy - ry * 1.06 + depth + 8.0);
                canvas.Children.Add(shadowEll);

                // Precompute slice angles & metadata
                var slices = new List<Tuple<FolderNode, double, double, Color, string, int>>();
                double curAngle = 0.0;
                for (int i = 0; i < items.Count; i++)
                {
                    var sub = items[i];
                    double sweep = (sub.RawSize / (double)total) * 360.0;
                    if (sweep < 0.5) continue;
                    if (sweep >= 359.95) sweep = 359.95;
                    string fTxt = sub.TotalFilesCount == 1 ? "1 fichier" : (sub.TotalFilesCount.ToString("N0") + " fichiers");
                    string tip = sub.Name + " — " + FormatSize(sub.RawSize) + " (" + sub.PercentOfParent + "%) — " + fTxt;
                    Color baseCol = ExtractBrushColor(_paletteBrushes[i % _paletteBrushes.Length]);
                    slices.Add(Tuple.Create(sub, curAngle, curAngle + sweep, baseCol, tip, i));
                    curAngle += sweep;
                }
                if (slices.Count == 0) return;

                Brush sliceStroke = new SolidColorBrush(_isDarkTheme ? Color.FromArgb(165, 255, 255, 255) : Color.FromArgb(235, 255, 255, 255));
                sliceStroke.Freeze();

                // Click behavior: 1st click explodes slice; 2nd click drills down ONLY if folder has subfolders
                Func<FolderNode, MouseButtonEventHandler> makeSliceClick = delegate(FolderNode tgt)
                {
                    return delegate
                    {
                        if (_pieExplodedFolder != tgt)
                        {
                            _pieExplodedFolder = tgt;
                            RenderChartTab(node);
                            return;
                        }
                        if (tgt.SubFolders != null && tgt.SubFolders.Count > 0)
                        {
                            _pieExplodedFolder = null;
                            SelectFolderNode(tgt, true, true, true);
                        }
                    };
                };

                int expIdx = -1;
                for (int i = 0; i < slices.Count; i++) { if (slices[i].Item1 == _pieExplodedFolder) { expIdx = i; break; } }

                // Precompute per-slice shifted center & endpoints
                var centersX = new double[slices.Count];
                var centersY = new double[slices.Count];
                for (int i = 0; i < slices.Count; i++)
                {
                    bool isExp = (i == expIdx);
                    double midRad = ((slices[i].Item2 + slices[i].Item3) / 2.0) * Math.PI / 180.0;
                    centersX[i] = cx + (isExp ? Math.Cos(midRad) * explodeDist : 0.0);
                    centersY[i] = cy + (isExp ? Math.Sin(midRad) * explodeDist * 0.58 : 0.0);
                }

                // =========================================================================
                // EXACT 3D PIE GEOMETRY (works for ALL slices including > 180 deg / 95% slices):
                // All extruded side/cut walls live strictly below the top plane (Z in [0..depth]),
                // while all top caps lie on Z = depth and never overlap when shifted radially outward.
                // PASS 1: Draw ALL radial cut walls + ALL curved outer cylindrical rims sorted back-to-front by Y.
                // PASS 2: Draw ALL elliptical top caps cleanly on top!
                // =========================================================================
                var wallQueue = new List<Tuple<double, UIElement>>();
                for (int sIdx = 0; sIdx < slices.Count; sIdx++)
                {
                    var sl = slices[sIdx];
                    FolderNode target = sl.Item1;
                    double aStart = sl.Item2, aEnd = sl.Item3;
                    Color baseCol = sl.Item4;
                    string tip = sl.Item5;
                    bool isExp = (sIdx == expIdx);
                    MouseButtonEventHandler onClick = makeSliceClick(target);

                    double scx = centersX[sIdx], scy = centersY[sIdx];
                    double r1 = aStart * Math.PI / 180.0;
                    double r2 = aEnd * Math.PI / 180.0;
                    double x1 = scx + rx * Math.Cos(r1);
                    double y1 = scy + ry * Math.Sin(r1);
                    double x2 = scx + rx * Math.Cos(r2);
                    double y2 = scy + ry * Math.Sin(r2);

                    int prevIdx = (sIdx - 1 + slices.Count) % slices.Count;
                    int nextIdx = (sIdx + 1) % slices.Count;
                    bool startExposed = (expIdx >= 0) && (isExp || prevIdx == expIdx);
                    bool endExposed = (expIdx >= 0) && (isExp || nextIdx == expIdx);

                    // Radial cut wall at aStart (visible from front iff cos(r1) < 0)
                    if (startExposed && Math.Cos(r1) < 0.0)
                    {
                        var cutBrush = MakeVerticalGrad(AdjustColor(baseCol, 0.70), AdjustColor(baseCol, 0.44));
                        var cut = new Polygon { Fill = cutBrush, Stroke = new SolidColorBrush(AdjustColor(baseCol, 0.34)), StrokeThickness = 0.6, Cursor = Cursors.Hand, ToolTip = tip };
                        cut.Points.Add(new Point(scx, scy));
                        cut.Points.Add(new Point(x1, y1));
                        cut.Points.Add(new Point(x1, y1 + depth));
                        cut.Points.Add(new Point(scx, scy + depth));
                        cut.MouseLeftButtonUp += onClick;
                        double sortY = (scy + y1) * 0.5;
                        wallQueue.Add(Tuple.Create(sortY, (UIElement)cut));
                    }
                    // Radial cut wall at aEnd (visible from front iff cos(r2) > 0)
                    if (endExposed && Math.Cos(r2) > 0.0)
                    {
                        var cutBrush = MakeVerticalGrad(AdjustColor(baseCol, 0.74), AdjustColor(baseCol, 0.48));
                        var cut = new Polygon { Fill = cutBrush, Stroke = new SolidColorBrush(AdjustColor(baseCol, 0.34)), StrokeThickness = 0.6, Cursor = Cursors.Hand, ToolTip = tip };
                        cut.Points.Add(new Point(scx, scy));
                        cut.Points.Add(new Point(x2, y2));
                        cut.Points.Add(new Point(x2, y2 + depth));
                        cut.Points.Add(new Point(scx, scy + depth));
                        cut.MouseLeftButtonUp += onClick;
                        double sortY = (scy + y2) * 0.5;
                        wallQueue.Add(Tuple.Create(sortY, (UIElement)cut));
                    }

                    // Curved outer cylindrical 3D wall for front hemisphere [0..180 deg]
                    Brush sideBrush = MakeCylinderSideGrad(baseCol);
                    double[] ranges = new double[] { Math.Max(0.0, aStart), Math.Min(180.0, aEnd), Math.Max(360.0, aStart) - 360.0, Math.Min(540.0, aEnd) - 360.0 };
                    for (int rIdx = 0; rIdx < 4; rIdx += 2)
                    {
                        double s1 = ranges[rIdx], s2 = ranges[rIdx + 1];
                        if (s2 - s1 < 0.3) continue;
                        string wallGeo = BuildPieSideArcGeometry(scx, scy, rx, ry, depth, s1, s2);
                        var wallPath = new System.Windows.Shapes.Path
                        {
                            Fill = sideBrush,
                            Stroke = new SolidColorBrush(AdjustColor(baseCol, 0.38)),
                            StrokeThickness = 0.7,
                            Data = Geometry.Parse(wallGeo),
                            Cursor = Cursors.Hand,
                            ToolTip = tip
                        };
                        wallPath.MouseLeftButtonUp += onClick;
                        double midRimRad = ((s1 + s2) * 0.5) * Math.PI / 180.0;
                        double sortY = scy + ry * Math.Sin(midRimRad) + 1.0; // physically exact front/back depth ordering
                        wallQueue.Add(Tuple.Create(sortY, (UIElement)wallPath));
                    }
                }

                // Emit Pass 1 walls strictly back-to-front
                foreach (var wItem in wallQueue.OrderBy(t => t.Item1))
                    canvas.Children.Add(wItem.Item2);

                // Emit Pass 2: ALL elliptical top caps cleanly on top (exploded slice last so its white outline is crisp)
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int sIdx = 0; sIdx < slices.Count; sIdx++)
                    {
                        bool isExp = (sIdx == expIdx);
                        if ((pass == 0 && isExp) || (pass == 1 && !isExp)) continue;

                        var sl = slices[sIdx];
                        FolderNode target = sl.Item1;
                        double aStart = sl.Item2, aEnd = sl.Item3;
                        Color baseCol = sl.Item4;
                        string tip = sl.Item5;
                        MouseButtonEventHandler onClick = makeSliceClick(target);

                        double scx = centersX[sIdx], scy = centersY[sIdx];
                        double r1 = aStart * Math.PI / 180.0;
                        double r2 = aEnd * Math.PI / 180.0;
                        double x1 = scx + rx * Math.Cos(r1);
                        double y1 = scy + ry * Math.Sin(r1);
                        double x2 = scx + rx * Math.Cos(r2);
                        double y2 = scy + ry * Math.Sin(r2);
                        int largeArc = (aEnd - aStart) > 180.0 ? 1 : 0;

                        string topGeo = string.Format(CultureInfo.InvariantCulture,
                            "M {0:0.##},{1:0.##} L {2:0.##},{3:0.##} A {4:0.##},{5:0.##} 0 {6} 1 {7:0.##},{8:0.##} Z",
                            scx, scy, x1, y1, rx, ry, largeArc, x2, y2);
                        var topBrush = MakeDiagGrad(AdjustColor(baseCol, isExp ? 1.28 : 1.18), AdjustColor(baseCol, isExp ? 0.94 : 0.86));
                        var path = new System.Windows.Shapes.Path
                        {
                            Fill = topBrush,
                            Stroke = isExp ? Brushes.White : sliceStroke,
                            StrokeThickness = isExp ? 1.8 : 1.0,
                            Data = Geometry.Parse(topGeo),
                            Cursor = Cursors.Hand,
                            ToolTip = tip
                        };
                        path.MouseLeftButtonUp += onClick;
                        canvas.Children.Add(path);
                    }
                }

                // Interactive legend on the right (always inside viewport, never clipped)
                double legLeft = pieAreaW + 20.0;
                double legMaxW = Math.Max(160.0, w - legLeft - 14.0);
                double legY = Math.Max(14.0, cy - ry);
                for (int i = 0; i < slices.Count; i++)
                {
                    var sl = slices[i];
                    FolderNode target = sl.Item1;
                    string tip = sl.Item5;
                    int idx = sl.Item6;
                    bool isExp = (i == expIdx);
                    MouseButtonEventHandler onClick = makeSliceClick(target);

                    var legTb = new TextBlock
                    {
                        Text = (isExp ? "▶ " : "■ ") + tip,
                        Foreground = _paletteBrushes[idx % _paletteBrushes.Length],
                        FontWeight = isExp ? FontWeights.Bold : FontWeights.SemiBold,
                        MaxWidth = legMaxW - 14.0,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        ToolTip = tip,
                        Cursor = Cursors.Hand
                    };
                    if (isExp)
                    {
                        var legWrap = new Border
                        {
                            CornerRadius = new CornerRadius(4),
                            BorderThickness = new Thickness(1),
                            Padding = new Thickness(5, 1, 6, 1),
                            Cursor = Cursors.Hand,
                            Child = legTb
                        };
                        legWrap.SetResourceReference(Border.BackgroundProperty, "BgKpiBlue");
                        legWrap.SetResourceReference(Border.BorderBrushProperty, "BdKpiBlue");
                        legWrap.MouseLeftButtonUp += onClick;
                        Canvas.SetLeft(legWrap, legLeft - 5.0); Canvas.SetTop(legWrap, legY + (i * 25) - 2);
                        canvas.Children.Add(legWrap);
                    }
                    else
                    {
                        legTb.MouseLeftButtonUp += onClick;
                        Canvas.SetLeft(legTb, legLeft); Canvas.SetTop(legTb, legY + (i * 25));
                        canvas.Children.Add(legTb);
                    }
                }
            }
            else
            {
                SetTreemapPanelVisibility(true);
                if (scroll != null) scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
                canvas.Width = w; canvas.Height = h;

                if (_cachedTreemapNode != node || _cachedTreemapStats == null)
                {
                    string tmKey = node.FullPath + "|" + node.TotalFilesCount + "|" + node.RawSize + "|tm";
                    if (node.TotalFilesCount >= AsyncTabFileThreshold)
                    {
                        var loadingTb = new TextBlock
                        {
                            Text = _uiLanguage == "en" ? "⏳ Computing 3D map..." : "⏳ Calcul de la carte 3D...",
                            FontSize = 13,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = HexBrush(_isDarkTheme ? "#94A3B8" : "#475569")
                        };
                        Canvas.SetLeft(loadingTb, 18); Canvas.SetTop(loadingTb, 18);
                        canvas.Children.Add(loadingTb);

                        RunTabComputeAsync<List<ExtensionStat>>(
                            "Graphique",
                            GetTabFriendlyLabel("Graphique"),
                            tmKey,
                            node.Name,
                            true,
                            node.TotalFilesCount,
                            delegate { return TreemapEngine.BuildExtensionStats(node); },
                            delegate(List<ExtensionStat> stats)
                            {
                                _cachedTreemapNode = node;
                                _cachedTreemapStats = stats;
                                _cachedTreemapBlocks = null;
                                ResetTreemapZoom(false);
                                _lastTreemapExt = "";
                                _lastTreemapFiles.Clear();
                                var tg = Ctrl<DataGrid>("TreemapFilesGrid"); if (tg != null) tg.ItemsSource = null;
                                SetEnabled("BtnExportTreemapFiles", false);
                                SetText("LblTreemapSelection", _uiLanguage == "en"
                                    ? "Click a 3D extension tile above to inspect its files. Scroll mouse wheel to zoom into small tiles."
                                    : "Cliquez sur un bloc d'extension 3D ci-dessus pour afficher ses fichiers. Molette pour zoomer sur les petites cartes.");
                                if (object.ReferenceEquals(_activeNode, node) && IsChecked("RbChartTreemap"))
                                    RenderChartTab(node);
                            },
                            null);
                        return;
                    }
                    _cachedTreemapNode = node;
                    _cachedTreemapStats = TreemapEngine.BuildExtensionStats(node);
                    _cachedTreemapBlocks = null;
                    ResetTreemapZoom(false);
                    _lastTreemapExt = "";
                    _lastTreemapFiles.Clear();
                    var tg2 = Ctrl<DataGrid>("TreemapFilesGrid"); if (tg2 != null) tg2.ItemsSource = null;
                    SetEnabled("BtnExportTreemapFiles", false);
                    SetText("LblTreemapSelection", _uiLanguage == "en"
                        ? "Click a 3D extension tile above to inspect its files. Scroll mouse wheel to zoom into small tiles."
                        : "Cliquez sur un bloc d'extension 3D ci-dessus pour afficher ses fichiers. Molette pour zoomer sur les petites cartes.");
                }

                if (_cachedTreemapBlocks == null || Math.Abs(_treemapLastW - w) > 1.0 || Math.Abs(_treemapLastH - h) > 1.0)
                {
                    _treemapLastW = w;
                    _treemapLastH = h;
                    _cachedTreemapBlocks = TreemapEngine.ComputeLayout(_cachedTreemapStats, w, h, 48);
                }
                ClampTreemapPan(w, h);
                UpdateTreemapZoomUi();

                Color selRingCol = _isDarkTheme ? Color.FromRgb(250, 204, 21) : Color.FromRgb(15, 23, 42);
                Brush selRingBrush = new SolidColorBrush(selRingCol);
                Color whiteCol = Colors.White;
                Color darkInk = Color.FromRgb(15, 23, 42);

                foreach (var blk in _cachedTreemapBlocks)
                {
                    double sx = blk.X * _treemapZoom + _treemapPanX;
                    double sy = blk.Y * _treemapZoom + _treemapPanY;
                    double sw = blk.Width * _treemapZoom;
                    double sh = blk.Height * _treemapZoom;

                    // Viewport culling ultra-rapide en mode zoom
                    if (sx + sw < -2.0 || sy + sh < -2.0 || sx > w + 2.0 || sy > h + 2.0) continue;

                    var st = blk.Stat;
                    double gap = (sw > 14.0 && sh > 14.0) ? 2.4 : 1.0;
                    double bw = Math.Max(2.0, sw - gap);
                    double bh = Math.Max(2.0, sh - gap);
                    string fTxt = st.Count == 1
                        ? (_uiLanguage == "en" ? "1 file" : "1 fichier")
                        : (st.Count.ToString("N0") + (_uiLanguage == "en" ? " files" : " fichiers"));

                    var scb = _paletteBrushes[blk.ColorIndex % _paletteBrushes.Length] as SolidColorBrush;
                    Color baseCol = scb != null ? scb.Color : Color.FromRgb(37, 99, 235);
                    Color cHi = BlendColorSimple(baseCol, whiteCol, 0.30);
                    Color cLo = BlendColorSimple(baseCol, Colors.Black, 0.27);
                    Color cRimDark = BlendColorSimple(baseCol, Colors.Black, 0.48);
                    Color cRimLight = Color.FromArgb(128, 255, 255, 255);

                    bool isSelected = (_lastTreemapExt == st.Extension);
                    double cornerR = (bw >= 16.0 && bh >= 16.0) ? 4.5 : 2.0;

                    // Base extrudée 3D (ombre portée vectorielle bas/droite ultra-nette à tous les niveaux de zoom)
                    var outer = new Border
                    {
                        Width = bw,
                        Height = bh,
                        Background = new SolidColorBrush(cRimDark),
                        CornerRadius = new CornerRadius(cornerR),
                        Cursor = (_treemapZoom > 1.01) ? Cursors.SizeAll : Cursors.Hand,
                        ToolTip = st.Extension + " — " + st.SizeFormatted + " (" + st.PercentFormatted + ") — " + fTxt +
                                  (_uiLanguage == "en" ? "\n(Mouse wheel: zoom • Click: list files)" : "\n(Molette : zoomer • Clic : afficher les fichiers)"),
                        BorderBrush = isSelected ? selRingBrush : new SolidColorBrush(Color.FromArgb(55, 0, 0, 0)),
                        BorderThickness = isSelected ? new Thickness(2.4) : new Thickness(0.6)
                    };

                    var innerGrid = new Grid { ClipToBounds = true };
                    double bevelR = (bw >= 14.0 && bh >= 14.0) ? 2.2 : 0.8;
                    double bevelB = (bw >= 14.0 && bh >= 14.0) ? 2.8 : 1.0;

                    // Face coussinée 3D avec dégradé diagonal + biseau lumineux haut/gauche
                    var cushionGrad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
                    cushionGrad.GradientStops.Add(new GradientStop(cHi, 0.0));
                    cushionGrad.GradientStops.Add(new GradientStop(baseCol, 0.42));
                    cushionGrad.GradientStops.Add(new GradientStop(cLo, 1.0));

                    var face = new Border
                    {
                        Margin = new Thickness(0, 0, bevelR, bevelB),
                        CornerRadius = new CornerRadius(Math.Max(1.0, cornerR - 0.8)),
                        Background = cushionGrad,
                        BorderBrush = new SolidColorBrush(cRimLight),
                        BorderThickness = (bw >= 10.0 && bh >= 10.0) ? new Thickness(1.1, 1.1, 0, 0) : new Thickness(0.5, 0.5, 0, 0)
                    };
                    innerGrid.Children.Add(face);

                    // Dôme spéculaire doux (léger relief bombé 3D)
                    Border dome = null;
                    if (bw >= 18.0 && bh >= 14.0)
                    {
                        var radGrad = new RadialGradientBrush
                        {
                            GradientOrigin = new Point(0.22, 0.18),
                            Center = new Point(0.25, 0.22),
                            RadiusX = 0.78,
                            RadiusY = 0.75
                        };
                        radGrad.GradientStops.Add(new GradientStop(Color.FromArgb(74, 255, 255, 255), 0.0));
                        radGrad.GradientStops.Add(new GradientStop(Color.FromArgb(16, 255, 255, 255), 0.55));
                        radGrad.GradientStops.Add(new GradientStop(Colors.Transparent, 1.0));

                        dome = new Border
                        {
                            Margin = new Thickness(0, 0, bevelR, bevelB),
                            CornerRadius = new CornerRadius(Math.Max(1.0, cornerR - 0.8)),
                            Background = radGrad,
                            Opacity = 0.75,
                            IsHitTestVisible = false
                        };
                        innerGrid.Children.Add(dome);
                    }

                    // Étiquettes adaptatives haute lisibilité : apparaissent automatiquement quand on zoome sur une petite carte !
                    if (bw >= 42.0 && bh >= 22.0)
                    {
                        bool useWhiteTxt = (ContrastRatio(whiteCol, baseCol) >= ContrastRatio(darkInk, baseCol) * 0.82);
                        var tb = new TextBlock
                        {
                            Foreground = useWhiteTxt ? Brushes.White : new SolidColorBrush(darkInk),
                            FontWeight = FontWeights.Bold,
                            Margin = new Thickness(6, 4, 6 + bevelR, 4 + bevelB),
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            IsHitTestVisible = false
                        };
                        if (useWhiteTxt)
                        {
                            tb.Effect = new System.Windows.Media.Effects.DropShadowEffect
                            {
                                Color = Colors.Black,
                                BlurRadius = 3.0,
                                ShadowDepth = 1.0,
                                Direction = 315,
                                Opacity = 0.45
                            };
                        }
                        if (bw >= 115.0 && bh >= 62.0)
                        {
                            tb.FontSize = 12.0;
                            tb.Text = st.Extension + "\n" + st.SizeFormatted + " (" + st.PercentFormatted + ")\n" + fTxt;
                        }
                        else if (bw >= 72.0 && bh >= 40.0)
                        {
                            tb.FontSize = 10.5;
                            tb.Text = st.Extension + " (" + st.PercentFormatted + ")\n" + st.SizeFormatted + " • " + st.Count.ToString("N0") + " fich.";
                        }
                        else
                        {
                            tb.FontSize = 10.0;
                            tb.Text = st.Extension + (bw >= 58.0 ? (" (" + st.Count + ")") : "");
                        }
                        innerGrid.Children.Add(tb);
                    }

                    outer.Child = innerGrid;

                    Border capturedDome = dome;
                    Border capturedOuter = outer;
                    bool capturedSel = isSelected;
                    outer.MouseEnter += delegate
                    {
                        if (capturedDome != null) capturedDome.Opacity = 1.0;
                        if (!capturedSel)
                        {
                            capturedOuter.BorderBrush = Brushes.White;
                            capturedOuter.BorderThickness = new Thickness(1.6);
                        }
                    };
                    outer.MouseLeave += delegate
                    {
                        if (capturedDome != null) capturedDome.Opacity = 0.75;
                        if (!capturedSel)
                        {
                            capturedOuter.BorderBrush = new SolidColorBrush(Color.FromArgb(55, 0, 0, 0));
                            capturedOuter.BorderThickness = new Thickness(0.6);
                        }
                    };

                    ExtensionStat captured = st;
                    outer.MouseLeftButtonUp += delegate
                    {
                        if (_treemapDragMoved) { _treemapDragMoved = false; return; }
                        _lastTreemapExt = captured.Extension;
                        _lastTreemapFiles = captured.Files.OrderByDescending(f => f.RawSize).ToList();
                        SetText("LblTreemapSelection", (_uiLanguage == "en" ? "Selected extension: " : "Extension sélectionnée : ") +
                            captured.Extension + " — " + captured.Count.ToString("N0") + (_uiLanguage == "en" ? " files (" : " fichiers (") +
                            captured.SizeFormatted + " | " + captured.PercentFormatted + ")");
                        SetEnabled("BtnExportTreemapFiles", _lastTreemapFiles.Count > 0);
                        var tg = Ctrl<DataGrid>("TreemapFilesGrid");
                        if (tg != null) tg.ItemsSource = _lastTreemapFiles.Take(500).Select(f => new SimpleFileDisplayRow
                        {
                            Name = f.Name, RawSize = f.RawSize, SizeStr = FormatSize(f.RawSize), AllocStr = FormatSize(f.AllocatedSize),
                            ModifStr = f.LastWriteTime.ToString("yyyy-MM-dd HH:mm"), FullPath = f.FullPath
                        }).ToList();
                        RenderChartTab(_activeNode);
                    };

                    Canvas.SetLeft(outer, sx + gap * 0.5);
                    Canvas.SetTop(outer, sy + gap * 0.5);
                    canvas.Children.Add(outer);
                }
            }
        }

        private static Color BlendColorSimple(Color a, Color b, double t)
        {
            double inv = 1.0 - t;
            return Color.FromRgb(
                (byte)Math.Max(0, Math.Min(255, (int)Math.Round(a.R * inv + b.R * t))),
                (byte)Math.Max(0, Math.Min(255, (int)Math.Round(a.G * inv + b.G * t))),
                (byte)Math.Max(0, Math.Min(255, (int)Math.Round(a.B * inv + b.B * t))));
        }

        internal void ClampTreemapPan(double w, double h)
        {
            if (_treemapZoom <= 1.001)
            {
                _treemapZoom = 1.0;
                _treemapPanX = 0.0;
                _treemapPanY = 0.0;
                return;
            }
            double minX = w - w * _treemapZoom;
            double minY = h - h * _treemapZoom;
            if (_treemapPanX > 0.0) _treemapPanX = 0.0;
            if (_treemapPanX < minX) _treemapPanX = minX;
            if (_treemapPanY > 0.0) _treemapPanY = 0.0;
            if (_treemapPanY < minY) _treemapPanY = minY;
        }

        internal void UpdateTreemapZoomUi()
        {
            int pct = (int)Math.Round(_treemapZoom * 100.0);
            SetText("LblTreemapZoomPct", pct + " %");
            SetEnabled("BtnTreemapZoomReset", _treemapZoom > 1.01);
            SetEnabled("BtnTreemapZoomOut", _treemapZoom > 1.01);
            SetEnabled("BtnTreemapZoomIn", _treemapZoom < 9.95);
            bool en = (_uiLanguage == "en");
            SetText("LblTreemapZoomHint", _treemapZoom > 1.01
                ? (en ? "✋ Drag to pan • Wheel: zoom" : "✋ Glisser : déplacer • Molette : zoom")
                : (en ? "🔍 Mouse wheel: zoom" : "🔍 Molette : zoom"));
        }

        internal void ResetTreemapZoom(bool rerender)
        {
            _treemapZoom = 1.0;
            _treemapPanX = 0.0;
            _treemapPanY = 0.0;
            _treemapDragging = false;
            _treemapDragMoved = false;
            UpdateTreemapZoomUi();
            if (rerender && _activeNode != null && IsChecked("RbChartTreemap"))
                RenderChartTab(_activeNode);
        }

        internal void ZoomTreemapAt(double factor, Point anchorInViewport, double w, double h)
        {
            double oldZ = _treemapZoom;
            double newZ = Math.Max(1.0, Math.Min(10.0, Math.Round(oldZ * factor, 3)));
            if (Math.Abs(newZ - oldZ) < 1e-4) return;
            double ratio = newZ / oldZ;
            _treemapPanX = anchorInViewport.X - (anchorInViewport.X - _treemapPanX) * ratio;
            _treemapPanY = anchorInViewport.Y - (anchorInViewport.Y - _treemapPanY) * ratio;
            _treemapZoom = newZ;
            ClampTreemapPan(w, h);
            UpdateTreemapZoomUi();
            if (_activeNode != null) RenderChartTab(_activeNode);
        }

        internal void InvokeDeleteDetailRowsList(List<DetailRowItem> items, string sourceLabel, Action afterDelete)
        {
            if (items == null || items.Count == 0)
            {
                MessageBox.Show("Cochez au moins un fichier à supprimer.", "TreeGauge", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            long tot = items.Sum(x => x.RawSize);
            var conf = ConfirmTreeGaugeDeletion(items.Select(x => x.FullPath).ToArray(), items.Count + " fichier(s) (" + FormatSize(tot) + ")", sourceLabel);
            if (!conf.Confirmed) return;
            var rem = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int del = 0, err = 0;
            foreach (var it in items)
            {
                if (!it.IsDir && File.Exists(it.FullPath))
                {
                    string delErr;
                    if (SafeDeleteToRecycleBin(it.FullPath, false, out delErr))
                    {
                        rem.Add(it.FullPath);
                        WriteDeleteAuditEntry(it.FullPath, it.RawSize, false, conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille", sourceLabel, "OK");
                        del++;
                    }
                    else
                    {
                        WriteDeleteAuditEntry(it.FullPath, it.RawSize, false, conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille", sourceLabel, "ERREUR: " + (delErr ?? ""));
                        err++;
                    }
                }
            }
            if (rem.Count > 0 && _activeNode != null) ArchiveActionEngine.RemovePathsFromTree(GetRootOfNode(_activeNode), rem);
            InvalidateAnalysisCaches();
            if (_activeNode != null) UpdateSummaryBar(_activeNode);
            if (afterDelete != null) afterDelete();
            SetStatus(sourceLabel + " : " + del + " fichier(s) supprimé(s) (" + err + " erreur(s)).");
        }

        internal void UpdateExtFilesColorLabel()
        {
            string txt = _extFilesColorMode == "Modified" ? "Coloration : Date de modification (≥ 2 ans Rouge → Vert pâle)"
                : _extFilesColorMode == "Accessed" ? "Coloration : Dernier accès (≥ 2 ans Rouge → Vert pâle)"
                : "Coloration : Taille (≥ 5 Go Rouge → Vert pâle)";
            SetText("LblExtColorMode", txt);
        }

        internal void UpdateExtFilesPage()
        {
            var dg = Ctrl<DataGrid>("ExtFilesGrid");
            if (_extFilesAllRows == null || _extFilesAllRows.Count == 0)
            {
                if (dg != null) dg.ItemsSource = null;
                SetText("LblExtFilesPageInfo", "Page 1 / 1 (0 fichiers)");
                SetEnabled("BtnExtFilesFirst", false); SetEnabled("BtnExtFilesPrev", false);
                SetEnabled("BtnExtFilesNext", false); SetEnabled("BtnExtFilesLast", false);
                SetEnabled("BtnExtFilesDeleteChecked", false);
                SetEnabled("BtnExtFilesArchiveChecked", false);
                SetEnabled("BtnExtFilesOpenExplorer", false);
                SetEnabled("BtnExportExtFilesCsv", false);
                var chk = Ctrl<CheckBox>("ChkExtFilesSelectAll"); if (chk != null) chk.IsChecked = false;
                return;
            }
            int total = _extFilesAllRows.Count;
            int totalPages = _extFilesPageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(total / (double)_extFilesPageSize));
            if (_extFilesPageIndex > totalPages) _extFilesPageIndex = totalPages;
            if (_extFilesPageIndex < 1) _extFilesPageIndex = 1;
            if (dg != null) dg.ItemsSource = DetailsEngine.GetPage(_extFilesAllRows, _extFilesPageIndex, _extFilesPageSize);
            SetText("LblExtFilesPageInfo", "Page " + _extFilesPageIndex + " / " + totalPages + " (" + total + " fichiers)");
            SetEnabled("BtnExtFilesFirst", _extFilesPageIndex > 1);
            SetEnabled("BtnExtFilesPrev", _extFilesPageIndex > 1);
            SetEnabled("BtnExtFilesNext", _extFilesPageIndex < totalPages);
            SetEnabled("BtnExtFilesLast", _extFilesPageIndex < totalPages);
            SetEnabled("BtnExtFilesDeleteChecked", true);
            SetEnabled("BtnExtFilesArchiveChecked", true);
            SetEnabled("BtnExportExtFilesCsv", true);
        }

        internal void SelectExtensionRow(ExtensionRowItem row)
        {
            if (row == null || _activeNode == null) return;
            var node = _activeNode;
            _extSelectedLabel = row.Label;
            bool useFam = IsChecked("ChkGroupFamilies");
            string colorMode = _extFilesColorMode;
            string sortProp = _extFilesSortProp;
            bool sortAsc = _extFilesSortAsc;
            string selKey = "extsel|" + node.FullPath + "|" + row.Label + "|" + useFam + "|" + colorMode + "|" + sortProp + "|" + sortAsc;

            RunTabComputeAsync<Tuple<int, List<DetailRowItem>>>(
                "Extensions",
                "Extensions (" + row.Label + ")",
                selKey,
                node.Name,
                false,
                node.TotalFilesCount,
                delegate
                {
                    var files = ExtensionsEngine.GetFilesForLabel(node, row.Label, useFam);
                    var rows = DetailsEngine.BuildRowsFromFiles(files, row.RawSize, colorMode);
                    if (sortProp != "RawSize" || sortAsc)
                        rows = DetailsEngine.SortAndColor(rows, sortProp, sortAsc, colorMode);
                    return Tuple.Create(files.Count, rows);
                },
                delegate(Tuple<int, List<DetailRowItem>> res)
                {
                    if (!object.ReferenceEquals(_activeNode, node) || !string.Equals(_extSelectedLabel, row.Label, StringComparison.OrdinalIgnoreCase)) return;
                    _extFilesAllRows = res.Item2;
                    _extFilesPageIndex = 1;
                    var chk = Ctrl<CheckBox>("ChkExtFilesSelectAll"); if (chk != null) chk.IsChecked = false;
                    SetText("LblExtSelection", "Type « " + row.Label + " » — " + res.Item1.ToString("N0") + (_uiLanguage == "en" ? " file(s) (" : " fichier(s) (") + row.SizeStr + " | " + row.PctStr + ")");
                    UpdateExtFilesColorLabel();
                    UpdateExtFilesPage();
                },
                null);
        }

        internal void RenderExtensionsTab(FolderNode node)
        {
            var dg = Ctrl<DataGrid>("ExtensionsGrid");
            if (dg == null) return;
            if (node == null)
            {
                dg.ItemsSource = null;
                _extSelectedLabel = "";
                _extFilesAllRows = null;
                UpdateExtFilesPage();
                return;
            }
            bool useFam = IsChecked("ChkGroupFamilies");
            string key = node.FullPath + "|" + node.TotalFilesCount + "|" + node.RawSize + "|" + useFam;
            Action<List<ExtensionRowItem>> applyExtUi = delegate(List<ExtensionRowItem> extRows)
            {
                _cachedExtRows = extRows;
                _cachedExtKey = key;
                if (!object.ReferenceEquals(_activeNode, node)) return;
                dg.ItemsSource = _cachedExtRows;
                if (!string.IsNullOrEmpty(_extSelectedLabel) && _cachedExtRows != null)
                {
                    var match = _cachedExtRows.FirstOrDefault(r => string.Equals(r.Label, _extSelectedLabel, StringComparison.OrdinalIgnoreCase));
                    if (match != null) { dg.SelectedItem = match; SelectExtensionRow(match); return; }
                }
                _extSelectedLabel = "";
                _extFilesAllRows = null;
                SetText("LblExtSelection", _uiLanguage == "en"
                    ? "Click a file type above to display, filter and manage its files below."
                    : "Cliquez sur un type de fichier ci-dessus pour afficher et gérer ses fichiers ci-dessous.");
                UpdateExtFilesColorLabel();
                UpdateExtFilesPage();
            };

            if (_cachedExtKey == key && _cachedExtRows != null)
            {
                applyExtUi(_cachedExtRows);
                return;
            }

            RunTabComputeAsync<List<ExtensionRowItem>>(
                "Extensions",
                GetTabFriendlyLabel("Extensions"),
                key,
                node.Name,
                false,
                node.TotalFilesCount,
                delegate { return ExtensionsEngine.BuildExtensionRows(node, useFam); },
                applyExtUi,
                null);
        }

        internal void UpdateAgeFilesColorLabel()
        {
            string txt = _ageFilesColorMode == "Modified" ? "Coloration : Date de modification (≥ 2 ans Rouge → Vert pâle)"
                : _ageFilesColorMode == "Accessed" ? "Coloration : Dernier accès (≥ 2 ans Rouge → Vert pâle)"
                : "Coloration : Taille (≥ 5 Go Rouge → Vert pâle)";
            SetText("LblAgeColorMode", txt);
        }

        internal void UpdateAgeFilesPage()
        {
            var dg = Ctrl<DataGrid>("AgeFilesGrid");
            if (_ageFilesAllRows == null || _ageFilesAllRows.Count == 0)
            {
                if (dg != null) dg.ItemsSource = null;
                SetText("LblAgeFilesPageInfo", "Page 1 / 1 (0 fichiers)");
                SetEnabled("BtnAgeFilesFirst", false); SetEnabled("BtnAgeFilesPrev", false);
                SetEnabled("BtnAgeFilesNext", false); SetEnabled("BtnAgeFilesLast", false);
                SetEnabled("BtnAgeFilesDeleteChecked", false);
                SetEnabled("BtnAgeFilesArchiveChecked", false);
                SetEnabled("BtnAgeFilesOpenExplorer", false);
                SetEnabled("BtnExportAgeCsv", false);
                var chk = Ctrl<CheckBox>("ChkAgeFilesSelectAll"); if (chk != null) chk.IsChecked = false;
                return;
            }
            int total = _ageFilesAllRows.Count;
            int totalPages = _ageFilesPageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(total / (double)_ageFilesPageSize));
            if (_ageFilesPageIndex > totalPages) _ageFilesPageIndex = totalPages;
            if (_ageFilesPageIndex < 1) _ageFilesPageIndex = 1;
            if (dg != null) dg.ItemsSource = DetailsEngine.GetPage(_ageFilesAllRows, _ageFilesPageIndex, _ageFilesPageSize);
            SetText("LblAgeFilesPageInfo", "Page " + _ageFilesPageIndex + " / " + totalPages + " (" + total + " fichiers)");
            SetEnabled("BtnAgeFilesFirst", _ageFilesPageIndex > 1);
            SetEnabled("BtnAgeFilesPrev", _ageFilesPageIndex > 1);
            SetEnabled("BtnAgeFilesNext", _ageFilesPageIndex < totalPages);
            SetEnabled("BtnAgeFilesLast", _ageFilesPageIndex < totalPages);
            SetEnabled("BtnAgeFilesDeleteChecked", true);
            SetEnabled("BtnAgeFilesArchiveChecked", true);
            SetEnabled("BtnExportAgeCsv", true);
        }

        internal void SelectAgeBucket(AgeBucketResult bucket)
        {
            if (bucket == null) return;
            _lastAgeBucketLabel = bucket.Label;
            string colorMode = _ageFilesColorMode;
            string sortProp = _ageFilesSortProp;
            bool sortAsc = _ageFilesSortAsc;
            string selKey = "agesel|" + bucket.Label + "|" + bucket.FileCount + "|" + colorMode + "|" + sortProp + "|" + sortAsc;

            RunTabComputeAsync<Tuple<List<FileItem>, List<DetailRowItem>>>(
                "Age",
                GetTabFriendlyLabel("Age") + " (" + bucket.Label + ")",
                selKey,
                bucket.Label,
                false,
                bucket.FileCount,
                delegate
                {
                    var sortedFiles = bucket.Files.OrderByDescending(f => f.RawSize).ToList();
                    var rows = DetailsEngine.BuildRowsFromFiles(sortedFiles, bucket.TotalSize, colorMode);
                    if (sortProp != "RawSize" || sortAsc)
                        rows = DetailsEngine.SortAndColor(rows, sortProp, sortAsc, colorMode);
                    return Tuple.Create(sortedFiles, rows);
                },
                delegate(Tuple<List<FileItem>, List<DetailRowItem>> res)
                {
                    if (!string.Equals(_lastAgeBucketLabel, bucket.Label, StringComparison.OrdinalIgnoreCase)) return;
                    _lastAgeBucketFiles = res.Item1;
                    _ageFilesAllRows = res.Item2;
                    _ageFilesPageIndex = 1;
                    var chk = Ctrl<CheckBox>("ChkAgeFilesSelectAll"); if (chk != null) chk.IsChecked = false;
                    SetText("LblAgeSelection", (_uiLanguage == "en" ? "Period « " : "Période « ") + bucket.Label + " » — " + _lastAgeBucketFiles.Count.ToString("N0") + (_uiLanguage == "en" ? " file(s) (" : " fichier(s) (") + FormatSize(bucket.TotalSize) + ")");
                    UpdateAgeFilesColorLabel();
                    UpdateAgeFilesPage();
                },
                null);
        }

        private static string FormatUnitLabel(int val, string unit)
        {
            if (unit == "jours") return val == 1 ? "1 jour" : (val + " jours");
            if (unit == "semaines") return val == 1 ? "1 semaine" : (val + " semaines");
            if (unit == "mois") return val + " mois";
            if (unit == "années") return val == 1 ? "1 année" : (val + " années");
            return val + " " + unit;
        }

        internal List<AgeThresholdConfig> GetConfiguredAgeThresholds()
        {
            var list = new List<AgeThresholdConfig>();
            for (int i = 1; i <= 6; i++)
            {
                int v;
                if (!int.TryParse(GetTbText("TxtAgeVal" + i), out v) || v < 1) v = 1;
                var cb = Ctrl<ComboBox>("CmbAgeUnit" + i);
                var ci = cb != null ? cb.SelectedItem as ComboBoxItem : null;
                string unit = (ci != null && ci.Content != null) ? Convert.ToString(ci.Content) : "jours";
                double mult = unit == "semaines" ? 7.0 : unit == "mois" ? 30.4375 : unit == "années" ? 365.25 : 1.0;
                list.Add(new AgeThresholdConfig { Days = v * mult, Label = FormatUnitLabel(v, unit) });
            }
            var sorted = list.OrderBy(x => x.Days).ToList();
            var exp = Ctrl<Expander>("ExpAgeIntervals");
            if (exp != null) exp.Header = "⚙ Définition des 6 intervalles (" + string.Join(", ", sorted.Select(x => x.Label).ToArray()) + ")";
            return sorted;
        }

        private static Tuple<Brush, Brush, Brush> GetAge3DColors(int index, int count)
        {
            double t = count > 1 ? index / (double)(count - 1) : 0.0;
            byte r, g, b;
            if (t <= 0.5) { double k = t * 2.0; r = (byte)(34 + (245 - 34) * k); g = (byte)(197 + (158 - 197) * k); b = (byte)(94 + (11 - 94) * k); }
            else { double k = (t - 0.5) * 2.0; r = (byte)(245 + (239 - 245) * k); g = (byte)(158 + (68 - 158) * k); b = (byte)(11 + (68 - 11) * k); }
            var front = new SolidColorBrush(Color.FromRgb(r, g, b));
            var top = new SolidColorBrush(Color.FromRgb((byte)(r * 0.84), (byte)(g * 0.84), (byte)(b * 0.84)));
            var side = new SolidColorBrush(Color.FromRgb((byte)(r * 0.68), (byte)(g * 0.68), (byte)(b * 0.68)));
            front.Freeze(); top.Freeze(); side.Freeze();
            return Tuple.Create<Brush, Brush, Brush>(front, top, side);
        }

        internal void RenderAgeTab(FolderNode node)
        {
            var canvas = Ctrl<Canvas>("AgeCanvas");
            var hostB = Ctrl<FrameworkElement>("AgeHostBorder");
            if (canvas == null || hostB == null) return;
            canvas.Children.Clear();
            if (node == null) return;

            double w = Math.Max(520.0, hostB.ActualWidth - 2.0);
            double h = Math.Max(170.0, hostB.ActualHeight - 2.0);
            canvas.Width = w; canvas.Height = h;

            var thresholds = GetConfiguredAgeThresholds();
            bool useAccess = IsChecked("RbAgeAccess");
            bool useCount = IsChecked("RbAgeCount");
            double[] daysArr = thresholds.Select(x => x.Days).ToArray();
            string[] labelsArr = thresholds.Select(x => x.Label).ToArray();
            string key = node.FullPath + "|" + node.TotalFilesCount + "|" + useAccess + "|" + string.Join(",", daysArr.Select(d => d.ToString(CultureInfo.InvariantCulture)).ToArray());

            if (_cachedAgeKey != key || _cachedAgeBuckets == null)
            {
                if (node.TotalFilesCount >= AsyncTabFileThreshold)
                {
                    var loadingTb = new TextBlock
                    {
                        Text = _uiLanguage == "en" ? "⏳ Computing file age distribution..." : "⏳ Calcul des tranches d'âge...",
                        FontSize = 13,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = HexBrush(_isDarkTheme ? "#94A3B8" : "#475569")
                    };
                    Canvas.SetLeft(loadingTb, 18); Canvas.SetTop(loadingTb, 18);
                    canvas.Children.Add(loadingTb);

                    RunTabComputeAsync<List<AgeBucketResult>>(
                        "Age",
                        GetTabFriendlyLabel("Age"),
                        key,
                        node.Name,
                        true,
                        node.TotalFilesCount,
                        delegate { return AgeEngine.ComputeBuckets(node, daysArr, labelsArr, useAccess); },
                        delegate(List<AgeBucketResult> resBuckets)
                        {
                            _cachedAgeBuckets = resBuckets;
                            _cachedAgeKey = key;
                            if (object.ReferenceEquals(_activeNode, node) && string.Equals(GetActiveTabKey(), "Age", StringComparison.OrdinalIgnoreCase))
                                RenderAgeTab(node);
                        },
                        null);
                    return;
                }
                _cachedAgeBuckets = AgeEngine.ComputeBuckets(node, daysArr, labelsArr, useAccess);
                _cachedAgeKey = key;
            }
            var buckets = _cachedAgeBuckets;
            if (buckets == null || buckets.Count == 0) return;

            long[] values = buckets.Select(b => useCount ? (long)b.FileCount : b.TotalSize).ToArray();
            long totalAll = values.Sum();
            long maxVal = Math.Max(1L, values.Max());
            double baseY = h - 36.0, dx = 14.0, dy = 9.0;

            var floorRect = new Rectangle { Width = w, Height = 36.0 + dy, Fill = HexBrush(_isDarkTheme ? "#2E2E2E" : "#DCE9F9") };
            Canvas.SetLeft(floorRect, 0); Canvas.SetTop(floorRect, baseY - dy); canvas.Children.Add(floorRect);
            canvas.Children.Add(new Line { X1 = 0, X2 = w, Y1 = baseY - dy, Y2 = baseY - dy, Stroke = HexBrush("#94A3B8"), StrokeThickness = 1 });
            canvas.Children.Add(new Line { X1 = 0, X2 = w, Y1 = baseY, Y2 = baseY, Stroke = HexBrush("#475569"), StrokeThickness = 1.2 });

            double maxBarH = Math.Max(42.0, baseY - 68.0), marginX = 24.0;
            double slotW = (w - 2.0 * marginX) / buckets.Count;
            double barW = Math.Min(115.0, Math.Max(34.0, slotW * 0.62));

            for (int i = 0; i < buckets.Count; i++)
            {
                var b = buckets[i];
                long val = values[i];
                double pct = totalAll > 0 ? Math.Round((val / (double)totalAll) * 100.0, 1) : 0.0;
                double bh = val > 0 ? Math.Max(8.0, (val / (double)maxVal) * maxBarH) : 0.0;
                double cx = marginX + i * slotW + slotW / 2.0, x = cx - barW / 2.0 - dx / 2.0, y = baseY - bh;
                var cols = GetAge3DColors(i, buckets.Count);

                AgeBucketResult captured = b;
                MouseButtonEventHandler onClick = delegate { SelectAgeBucket(captured); };

                if (bh > 0)
                {
                    var topP = new Polygon { Fill = cols.Item2, Cursor = Cursors.Hand };
                    topP.Points.Add(new Point(x, y)); topP.Points.Add(new Point(x + dx, y - dy));
                    topP.Points.Add(new Point(x + barW + dx, y - dy)); topP.Points.Add(new Point(x + barW, y));
                    topP.MouseLeftButtonUp += onClick; canvas.Children.Add(topP);

                    var sideP = new Polygon { Fill = cols.Item3, Cursor = Cursors.Hand };
                    sideP.Points.Add(new Point(x + barW, y)); sideP.Points.Add(new Point(x + barW + dx, y - dy));
                    sideP.Points.Add(new Point(x + barW + dx, baseY - dy)); sideP.Points.Add(new Point(x + barW, baseY));
                    sideP.MouseLeftButtonUp += onClick; canvas.Children.Add(sideP);

                    var frontR = new Rectangle { Width = barW, Height = bh, Fill = cols.Item1, Cursor = Cursors.Hand };
                    frontR.MouseLeftButtonUp += onClick;
                    Canvas.SetLeft(frontR, x); Canvas.SetTop(frontR, y); canvas.Children.Add(frontR);
                }

                string valText = useCount ? (val + " Fichiers") : FormatSize(val);
                string pctText = string.Format("{0:0.0} %", pct).Replace('.', ',');
                var lblBox = new Border
                {
                    Background = HexBrush(_isDarkTheme ? "#323232" : "#FFFFFF"),
                    BorderBrush = HexBrush(_isDarkTheme ? "#475569" : "#CBD5E1"),
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2),
                    Padding = new Thickness(5, 2, 5, 2), Cursor = Cursors.Hand,
                    Child = new TextBlock { Text = valText + "\n" + pctText, TextAlignment = TextAlignment.Center, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = HexBrush(_isDarkTheme ? "#F1F5F9" : "#0F172A") }
                };
                lblBox.MouseLeftButtonUp += onClick;
                lblBox.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(lblBox, cx - lblBox.DesiredSize.Width / 2.0);
                Canvas.SetTop(lblBox, Math.Max(4.0, y - dy - lblBox.DesiredSize.Height - 6.0));
                canvas.Children.Add(lblBox);

                canvas.Children.Add(new Line { X1 = cx, X2 = cx, Y1 = baseY, Y2 = baseY + 5, Stroke = HexBrush("#475569"), StrokeThickness = 1 });
                var botLbl = new TextBlock { Text = b.Label, FontSize = 11, TextAlignment = TextAlignment.Center, Foreground = HexBrush(_isDarkTheme ? "#CBD5E1" : "#0F172A"), Width = Math.Max(10, slotW - 4), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = b.Label };
                Canvas.SetLeft(botLbl, cx - (slotW - 4) / 2.0); Canvas.SetTop(botLbl, baseY + 8);
                canvas.Children.Add(botLbl);
            }

            if (!string.IsNullOrEmpty(_lastAgeBucketLabel))
            {
                var matched = buckets.FirstOrDefault(x => string.Equals(x.Label, _lastAgeBucketLabel, StringComparison.OrdinalIgnoreCase));
                if (matched != null) SelectAgeBucket(matched);
            }
            else
            {
                UpdateAgeFilesColorLabel();
            }
        }

        internal void RenderTop100Tab(FolderNode node)
        {
            var dg = Ctrl<DataGrid>("Top100Grid");
            var chk = Ctrl<CheckBox>("ChkTop100SelectAll");
            if (node == null)
            {
                _cachedTop100Rows = null; _lastTop100Rows.Clear(); _cachedTop100Key = "";
                if (dg != null) dg.ItemsSource = null;
                if (chk != null) chk.IsChecked = false;
                SetEnabled("BtnTop100DeleteChecked", false); SetEnabled("BtnTop100OpenExplorer", false); SetEnabled("BtnTop100OpenFolder", false); SetEnabled("BtnExportTop100Csv", false);
                return;
            }
            string key = node.FullPath + "|" + node.TotalFilesCount + "|" + node.RawSize;
            Action<List<Top100RowItem>> applyTop100 = delegate(List<Top100RowItem> rows)
            {
                _cachedTop100Rows = rows;
                _cachedTop100Key = key;
                if (!object.ReferenceEquals(_activeNode, node)) return;
                _lastTop100Rows = _cachedTop100Rows;
                if (dg != null) dg.ItemsSource = _cachedTop100Rows;
                if (chk != null) chk.IsChecked = false;
                SetEnabled("BtnTop100OpenExplorer", false);
                SetEnabled("BtnTop100OpenFolder", false);
                SetEnabled("BtnTop100DeleteChecked", _cachedTop100Rows.Count > 0);
                SetEnabled("BtnExportTop100Csv", _cachedTop100Rows.Count > 0);
                SetText("LblTop100Info", "Top " + _cachedTop100Rows.Count + " des fichiers les plus volumineux dans " + node.Name);
            };
            if (_cachedTop100Key == key && _cachedTop100Rows != null)
            {
                applyTop100(_cachedTop100Rows);
                return;
            }
            RunTabComputeAsync<List<Top100RowItem>>(
                "Top100",
                GetTabFriendlyLabel("Top100"),
                key,
                node.Name,
                false,
                node.TotalFilesCount,
                delegate { return Top100Engine.BuildTopFiles(node, 100); },
                applyTop100,
                null);
        }

        internal void RenderHistoryTab(FolderNode node)
        {
            var canvas = Ctrl<Canvas>("HistoryCanvas");
            var hostB = Ctrl<FrameworkElement>("HistoryHostBorder");
            if (canvas == null || hostB == null) return;
            canvas.Children.Clear();
            if (node == null) return;

            bool showZero = IsChecked("ChkHistZero"), showGrid = IsChecked("ChkHistGrid"), showLabels = IsChecked("ChkHistLabels"), smooth = IsChecked("ChkHistSmooth"), showPoints = IsChecked("ChkHistPoints");
            double baseW = Math.Max(520.0, hostB.ActualWidth - 22.0), baseH = Math.Max(300.0, hostB.ActualHeight - 22.0);
            double w = baseW * _histZoom, h = baseH * _histZoom;
            canvas.Width = w; canvas.Height = h;

            var entries = SaveAndLoadHistory(node.FullPath, node.RawSize, node.AllocatedSize, !node.IsScanning);
            if (entries.Count < 1) return;

            var uniqueDays = new HashSet<string>(entries.Select(e => { DateTime dt; return DateTime.TryParse(e.Date, out dt) ? dt.ToString("yyyy-MM-dd") : e.Date; }));
            bool hasMultiSameDay = entries.Count > uniqueDays.Count;

            Brush histFg = HexBrush(_isDarkTheme ? "#E5E7EB" : "#0F172A");
            var titleTb = new TextBlock { Text = node.FullPath.TrimEnd('\\') + "\\  sur  [" + GetVolumeDisplayName(node.FullPath) + "]", FontSize = 13, FontWeight = FontWeights.Bold, Foreground = histFg };
            titleTb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(titleTb, Math.Max(10.0, (w - titleTb.DesiredSize.Width) / 2.0)); Canvas.SetTop(titleTb, 12);
            canvas.Children.Add(titleTb);

            double left = 78.0, right = 46.0, top = 58.0, bottom = hasMultiSameDay ? 92.0 : 78.0;
            double plotW = Math.Max(140.0, w - left - right), plotH = Math.Max(110.0, h - top - bottom);

            double maxRaw = Math.Max(1024.0, entries.Max(e => (double)e.RawSize));
            double minRaw = entries.Min(e => (double)e.RawSize);
            double unitDiv = 1.0; string unitLbl = "o";
            if (maxRaw >= 1099511627776.0) { unitDiv = 1099511627776.0; unitLbl = "To"; }
            else if (maxRaw >= 1073741824.0) { unitDiv = 1073741824.0; unitLbl = "Go"; }
            else if (maxRaw >= 1048576.0) { unitDiv = 1048576.0; unitLbl = "Mo"; }
            else if (maxRaw >= 1024.0) { unitDiv = 1024.0; unitLbl = "Ko"; }

            double maxUnit = maxRaw / unitDiv, minUnit = showZero ? 0.0 : Math.Max(0.0, (minRaw / unitDiv) * 0.9);
            double span = Math.Max(0.1, maxUnit - minUnit), rawStep = span / 2.0;
            double mag = Math.Pow(10.0, Math.Floor(Math.Log10(rawStep))), norm = rawStep / mag;
            double niceStep = norm <= 1.0 ? 1.0 * mag : norm <= 2.0 ? 2.0 * mag : norm <= 5.0 ? 5.0 * mag : 10.0 * mag;
            double yMinU = showZero ? 0.0 : Math.Floor(minUnit / niceStep) * niceStep;
            double yMaxU = Math.Ceiling(maxUnit / niceStep) * niceStep;
            if (yMaxU <= yMinU) yMaxU = yMinU + niceStep;
            double yRange = yMaxU - yMinU;

            Brush gridBrush = HexBrush("#94A3B8"), axisBrush = HexBrush(_isDarkTheme ? "#94A3B8" : "#1E293B");
            double valY = yMinU; int guard = 0;
            while (valY <= yMaxU + niceStep * 0.001 && guard++ < 20)
            {
                double py = (top + plotH) - (((valY - yMinU) / yRange) * plotH);
                if (showGrid && valY > yMinU)
                    canvas.Children.Add(new Line { X1 = left, X2 = left + plotW, Y1 = py, Y2 = py, Stroke = gridBrush, StrokeThickness = 0.8 });
                var yLbl = new TextBlock { Text = string.Format("{0:0.##} {1}", valY, unitLbl).Replace('.', ','), FontSize = 11, Foreground = histFg, RenderTransform = new RotateTransform(32) };
                Canvas.SetLeft(yLbl, 18); Canvas.SetTop(yLbl, py - 12); canvas.Children.Add(yLbl);
                valY += niceStep;
            }

            var pts = new List<Point>();
            double padX = 32.0, usableW = Math.Max(20.0, plotW - 2.0 * padX);
            for (int i = 0; i < entries.Count; i++)
            {
                double px = entries.Count == 1 ? (left + plotW / 2.0) : (left + padX + (i / (double)(entries.Count - 1)) * usableW);
                double py = (top + plotH) - ((((entries[i].RawSize / unitDiv) - yMinU) / yRange) * plotH);
                pts.Add(new Point(px, py));
            }

            int maxXTicks = Math.Max(1, (int)Math.Floor(plotW / 95.0));
            int stepIdx = Math.Max(1, (int)Math.Ceiling(entries.Count / (double)maxXTicks));
            for (int i = 0; i < entries.Count; i += stepIdx)
            {
                double gx = pts[i].X;
                if (showGrid) canvas.Children.Add(new Line { X1 = gx, X2 = gx, Y1 = top - 6, Y2 = top + plotH, Stroke = gridBrush, StrokeThickness = 0.8 });
                var dLbl = new TextBlock { Text = FormatHistoryDate(entries[i].Date, hasMultiSameDay), TextAlignment = TextAlignment.Center, FontSize = 10.5, Foreground = histFg };
                dLbl.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(dLbl, gx - dLbl.DesiredSize.Width / 2.0); Canvas.SetTop(dLbl, top + plotH + 6);
                canvas.Children.Add(dLbl);
            }

            canvas.Children.Add(new Line { X1 = left, X2 = left, Y1 = top - 8, Y2 = top + plotH, Stroke = axisBrush, StrokeThickness = 1.2 });
            canvas.Children.Add(new Line { X1 = left, X2 = left + plotW, Y1 = top + plotH, Y2 = top + plotH, Stroke = axisBrush, StrokeThickness = 1.2 });

            Brush lineBrush = HexBrush("#2563EB");
            if (pts.Count >= 2)
            {
                if (smooth && pts.Count >= 3)
                {
                    var fig = new PathFigure { StartPoint = pts[0] };
                    for (int i = 0; i < pts.Count - 1; i++)
                    {
                        Point p0 = i > 0 ? pts[i - 1] : pts[0], p1 = pts[i], p2 = pts[i + 1], p3 = i + 2 < pts.Count ? pts[i + 2] : pts[pts.Count - 1];
                        fig.Segments.Add(new BezierSegment(new Point(p1.X + (p2.X - p0.X) / 6.0, p1.Y + (p2.Y - p0.Y) / 6.0), new Point(p2.X - (p3.X - p1.X) / 6.0, p2.Y - (p3.Y - p1.Y) / 6.0), p2, true));
                    }
                    var geo = new PathGeometry(); geo.Figures.Add(fig);
                    canvas.Children.Add(new System.Windows.Shapes.Path { Stroke = lineBrush, StrokeThickness = 2.2, Data = geo });
                }
                else
                {
                    var poly = new Polyline { Stroke = lineBrush, StrokeThickness = 2.2 };
                    foreach (var pt in pts) poly.Points.Add(pt);
                    canvas.Children.Add(poly);
                }
            }

            double lastLblX = -999.0; bool placeAbove = true;
            for (int i = 0; i < pts.Count; i++)
            {
                Point p = pts[i]; var e = entries[i];
                string szTxt = FormatSize(e.RawSize).Replace('.', ',');
                if (showPoints)
                {
                    var dot = new Ellipse { Width = 9, Height = 9, Fill = HexBrush("#60A5FA"), Stroke = lineBrush, StrokeThickness = 1.5, ToolTip = e.Date + " — " + szTxt };
                    Canvas.SetLeft(dot, p.X - 4.5); Canvas.SetTop(dot, p.Y - 4.5); canvas.Children.Add(dot);
                }
                if (showLabels)
                {
                    if ((p.X - lastLblX) < 72.0) placeAbove = !placeAbove; else placeAbove = true;
                    lastLblX = p.X;
                    var box = new Border
                    {
                        Background = HexBrush(_isDarkTheme ? "#323232" : "#FFFFFF"),
                        BorderBrush = HexBrush(_isDarkTheme ? "#475569" : "#CBD5E1"),
                        BorderThickness = new Thickness(1), Padding = new Thickness(4, 1, 4, 1),
                        Child = new TextBlock { Text = szTxt, FontSize = 10.5, Foreground = histFg }
                    };
                    box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    double lx = Math.Max(left, Math.Min(left + plotW - box.DesiredSize.Width, p.X - box.DesiredSize.Width / 2.0));
                    double ly = placeAbove ? (p.Y - box.DesiredSize.Height - 7.0) : (p.Y + 8.0);
                    Canvas.SetLeft(box, lx); Canvas.SetTop(box, ly); canvas.Children.Add(box);
                }
            }
        }
    }
}
