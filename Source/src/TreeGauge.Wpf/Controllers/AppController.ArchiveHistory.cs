using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using TreeGaugeCore;

namespace TreeGaugeWpf
{
    internal partial class AppController
    {
        /// <summary>
        /// Fenêtre dédiée « Historique & Suivi des Archivages » :
        /// permet de suivre régulièrement tous les archivages, simulations Avant/Après,
        /// vérifications SHA-256, nettoyages source et restaurations réalisés avec TreeGauge.
        /// </summary>
        internal Window BuildArchiveHistoryWindow()
        {
            bool isEn = (_uiLanguage == "en");
            string bgApp = GetActiveThemeHex("BgApp", _isDarkTheme ? "#1B1E24" : "#F3F6FA");
            string bgCard = GetActiveThemeHex("BgSurface", _isDarkTheme ? "#252932" : "#FFFFFF");
            string bgHdr = GetActiveThemeHex("BgHeader", _isDarkTheme ? "#20242C" : "#F8FAFC");
            string bgInp = GetActiveThemeHex("BgInput", _isDarkTheme ? "#1E222A" : "#FFFFFF");
            string bgSec = GetActiveThemeHex("BgInput", _isDarkTheme ? "#2E3440" : "#F1F5F9");
            string bdCard = GetActiveThemeHex("BorderStrong", _isDarkTheme ? "#3F4756" : "#CBD5E1");
            string fgPri = GetActiveThemeHex("FgPrimary", _isDarkTheme ? "#F8FAFC" : "#0F172A");
            string fgMut = GetActiveThemeHex("FgMuted", _isDarkTheme ? "#94A3B8" : "#64748B");
            string bgBlue = GetActiveThemeHex("BgKpiBlue", _isDarkTheme ? "#17273A" : "#EFF6FF");
            string bdBlue = GetActiveThemeHex("BdKpiBlue", _isDarkTheme ? "#2D5B8E" : "#93C5FD");
            string fgBlue = GetActiveThemeHex("FgKpiBlue", _isDarkTheme ? "#60CDFF" : "#1D4ED8");
            string bgGreen = GetActiveThemeHex("BgKpiGreen", _isDarkTheme ? "#152D22" : "#ECFDF5");
            string bdGreen = GetActiveThemeHex("BdKpiGreen", _isDarkTheme ? "#257050" : "#6EE7B7");
            string fgGreen = GetActiveThemeHex("FgKpiGreen", _isDarkTheme ? "#6EE7B7" : "#047857");
            string bgAmber = GetActiveThemeHex("BgKpiAmber", _isDarkTheme ? "#332714" : "#FFFBEB");
            string bdAmber = GetActiveThemeHex("BdKpiAmber", _isDarkTheme ? "#92671D" : "#FCD34D");
            string fgAmber = GetActiveThemeHex("FgKpiAmber", _isDarkTheme ? "#FDE68A" : "#B45309");
            string bgGridRow = _isDarkTheme ? "#20242C" : "#FFFFFF";
            string bgGridAlt = _isDarkTheme ? "#262B35" : "#F8FAFC";
            string bgSel = _isDarkTheme ? "#1E3A5F" : "#DBEAFE";

            string winTitle = isEn
                ? "TreeGauge 1.0.0 — Archiving History & Regular Follow-Up"
                : "TreeGauge 1.0.0 — Historique & Suivi des Archivages";

            string xaml =
"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
"Title=\"" + XmlEsc(winTitle) + "\" Width=\"1140\" Height=\"690\" MinWidth=\"860\" MinHeight=\"540\" WindowStartupLocation=\"CenterScreen\" ShowInTaskbar=\"True\" Background=\"" + bgApp + "\" Foreground=\"" + fgPri + "\" FontFamily=\"Segoe UI\">" +
"<Window.Resources>" + BuildWizardButtonStyleXaml(_isDarkTheme) + "</Window.Resources>" +
"<DockPanel Margin=\"16\">" +

"<!-- EN-TÊTE & 4 KPI DE SUIVI -->" +
"<StackPanel DockPanel.Dock=\"Top\" Margin=\"0,0,0,10\">" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"10\" Padding=\"15,11\" Margin=\"0,0,0,10\">" +
"<DockPanel>" +
"<StackPanel Orientation=\"Horizontal\" DockPanel.Dock=\"Right\" VerticalAlignment=\"Center\">" +
"<Button x:Name=\"BtnHistRefresh\" Height=\"30\" Padding=\"12,0\" Margin=\"0,0,8,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" Content=\"" + XmlEsc(isEn ? "Refresh" : "Actualiser") + "\"/>" +
"<Button x:Name=\"BtnHistExportCsv\" Height=\"30\" Padding=\"13,0\" Background=\"#2563EB\" Foreground=\"#FFFFFF\" BorderBrush=\"#1D4ED8\" FontWeight=\"Bold\" Content=\"" + XmlEsc(isEn ? "Export Tracking CSV" : "Exporter le suivi (CSV)") + "\"/>" +
"</StackPanel>" +
"<StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Archiving History & Regular Follow-Up Registry" : "Historique & Registre de suivi des archivages") + "\" FontSize=\"16\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Tracks every guided archiving batch, Before/After simulation, SHA-256 verification, source cleanup, and restore (integrity-protected local registry)." : "Recense automatiquement chaque archivage guidé, simulation Avant/Après, vérification SHA-256, nettoyage à la source et restauration (registre local protégé en intégrité).") + "\" FontSize=\"11.8\" Foreground=\"" + fgMut + "\" Margin=\"0,2,0,0\" TextWrapping=\"Wrap\"/>" +
"</StackPanel>" +
"</DockPanel></Border>" +

"<UniformGrid Columns=\"4\" Margin=\"0,0,0,10\">" +
"<Border Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"3,1,1,1\" CornerRadius=\"8\" Padding=\"11,8\" Margin=\"0,0,6,0\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "TRACKED OPERATIONS" : "OPÉRATIONS SUIVIES") + "\" FontSize=\"10.3\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\"/>" +
"<TextBlock x:Name=\"LblHistKpiOps\" Text=\"0\" FontSize=\"15.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,2,0,0\"/>" +
"<TextBlock x:Name=\"LblHistKpiOpsSub\" Text=\"\" FontSize=\"10.8\" Foreground=\"" + fgBlue + "\" TextTrimming=\"CharacterEllipsis\"/>" +
"</StackPanel></Border>" +

"<Border Background=\"" + bgGreen + "\" BorderBrush=\"" + bdGreen + "\" BorderThickness=\"3,1,1,1\" CornerRadius=\"8\" Padding=\"11,8\" Margin=\"3,0,3,0\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "TOTAL ARCHIVED VOLUME" : "VOLUME CUMULÉ ARCHIVÉ") + "\" FontSize=\"10.3\" FontWeight=\"Bold\" Foreground=\"" + fgGreen + "\"/>" +
"<TextBlock x:Name=\"LblHistKpiVol\" Text=\"0 o\" FontSize=\"15.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,2,0,0\"/>" +
"<TextBlock x:Name=\"LblHistKpiFiles\" Text=\"0\" FontSize=\"10.8\" Foreground=\"" + fgGreen + "\"/>" +
"</StackPanel></Border>" +

"<Border Background=\"" + bgAmber + "\" BorderBrush=\"" + bdAmber + "\" BorderThickness=\"3,1,1,1\" CornerRadius=\"8\" Padding=\"11,8\" Margin=\"3,0,3,0\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "RECLAIMED SOURCE SPACE" : "ESPACE LIBÉRÉ À LA SOURCE") + "\" FontSize=\"10.3\" FontWeight=\"Bold\" Foreground=\"" + fgAmber + "\"/>" +
"<TextBlock x:Name=\"LblHistKpiReclaimed\" Text=\"0 o\" FontSize=\"15.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,2,0,0\"/>" +
"<TextBlock x:Name=\"LblHistKpiCleanSub\" Text=\"\" FontSize=\"10.8\" Foreground=\"" + fgAmber + "\"/>" +
"</StackPanel></Border>" +

"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"3,1,1,1\" CornerRadius=\"8\" Padding=\"11,8\" Margin=\"6,0,0,0\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "LAST ARCHIVING RUN" : "DERNIER ARCHIVAGE") + "\" FontSize=\"10.3\" FontWeight=\"Bold\" Foreground=\"" + fgMut + "\"/>" +
"<TextBlock x:Name=\"LblHistKpiLast\" Text=\"—\" FontSize=\"13.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,3,0,0\" TextTrimming=\"CharacterEllipsis\"/>" +
"<TextBlock x:Name=\"LblHistKpiLastSub\" Text=\"\" FontSize=\"10.8\" Foreground=\"" + fgMut + "\" TextTrimming=\"CharacterEllipsis\"/>" +
"</StackPanel></Border>" +
"</UniformGrid>" +

"<!-- BARRE DE FILTRES -->" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"10,8\">" +
"<WrapPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\">" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Filter:" : "Filtrer :") + "\" FontWeight=\"SemiBold\" Foreground=\"" + fgMut + "\" VerticalAlignment=\"Center\" Margin=\"0,0,6,0\"/>" +
"<TextBox x:Name=\"TxtHistSearch\" Width=\"270\" Height=\"28\" VerticalContentAlignment=\"Center\" Padding=\"8,2\" Margin=\"0,2,10,2\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Type:" : "Type :") + "\" FontWeight=\"SemiBold\" Foreground=\"" + fgMut + "\" VerticalAlignment=\"Center\" Margin=\"0,0,6,0\"/>" +
"<ComboBox x:Name=\"CmbHistType\" Width=\"155\" Height=\"28\" Margin=\"0,2,10,2\" SelectedIndex=\"0\">" +
"<ComboBoxItem Tag=\"ALL\" Content=\"" + XmlEsc(isEn ? "All operations" : "Toutes les opérations") + "\"/>" +
"<ComboBoxItem Tag=\"Archivage\" Content=\"" + XmlEsc(isEn ? "Archiving only" : "Archivages seuls") + "\"/>" +
"<ComboBoxItem Tag=\"Simulation\" Content=\"" + XmlEsc(isEn ? "Simulations only" : "Simulations seules") + "\"/>" +
"<ComboBoxItem Tag=\"Restauration\" Content=\"" + XmlEsc(isEn ? "Restores only" : "Restaurations seules") + "\"/>" +
"</ComboBox>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Period:" : "Période :") + "\" FontWeight=\"SemiBold\" Foreground=\"" + fgMut + "\" VerticalAlignment=\"Center\" Margin=\"0,0,6,0\"/>" +
"<ComboBox x:Name=\"CmbHistPeriod\" Width=\"145\" Height=\"28\" Margin=\"0,2,10,2\" SelectedIndex=\"0\">" +
"<ComboBoxItem Tag=\"0\" Content=\"" + XmlEsc(isEn ? "All time" : "Toute la période") + "\"/>" +
"<ComboBoxItem Tag=\"30\" Content=\"" + XmlEsc(isEn ? "Last 30 days" : "30 derniers jours") + "\"/>" +
"<ComboBoxItem Tag=\"90\" Content=\"" + XmlEsc(isEn ? "Last 90 days" : "90 derniers jours") + "\"/>" +
"<ComboBoxItem Tag=\"365\" Content=\"" + XmlEsc(isEn ? "Last 12 months" : "12 derniers mois") + "\"/>" +
"</ComboBox>" +
"<TextBlock x:Name=\"LblHistCount\" Text=\"0\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\" VerticalAlignment=\"Center\" Margin=\"6,2,0,2\"/>" +
"</WrapPanel></Border>" +
"</StackPanel>" +

"<!-- BARRE D'ACTIONS SUR LA LIGNE SÉLECTIONNÉE -->" +
"<Border DockPanel.Dock=\"Bottom\" Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,9\" Margin=\"0,10,0,0\">" +
"<DockPanel>" +
"<Button x:Name=\"BtnHistClose\" DockPanel.Dock=\"Right\" MinWidth=\"96\" Height=\"32\" Padding=\"14,0\" Margin=\"8,0,0,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" Content=\"" + XmlEsc(isEn ? "Close" : "Fermer") + "\"/>" +
"<WrapPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\">" +
"<Button x:Name=\"BtnHistOpenHtml\" Height=\"32\" Padding=\"12,0\" Margin=\"0,2,8,2\" Background=\"#0284C7\" Foreground=\"#FFFFFF\" BorderBrush=\"#0369A1\" FontWeight=\"Bold\" IsEnabled=\"False\" Content=\"" + XmlEsc(isEn ? "Open HTML Index / Report" : "Ouvrir l'index / rapport HTML") + "\"/>" +
"<Button x:Name=\"BtnHistOpenDir\" Height=\"32\" Padding=\"12,0\" Margin=\"0,2,8,2\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" IsEnabled=\"False\" Content=\"" + XmlEsc(isEn ? "Open Archive Folder" : "Ouvrir le dossier") + "\"/>" +
"<Button x:Name=\"BtnHistOpenManifest\" Height=\"32\" Padding=\"12,0\" Margin=\"0,2,8,2\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" IsEnabled=\"False\" Content=\"" + XmlEsc(isEn ? "Open CSV Manifest" : "Ouvrir le manifeste CSV") + "\"/>" +
"<Button x:Name=\"BtnHistVerifySha\" Height=\"32\" Padding=\"13,0\" Margin=\"0,2,8,2\" Background=\"#2563EB\" Foreground=\"#FFFFFF\" BorderBrush=\"#1D4ED8\" FontWeight=\"Bold\" IsEnabled=\"False\" Content=\"" + XmlEsc(isEn ? "Verify Archive (SHA-256)" : "Vérifier l'archive (SHA-256)") + "\"/>" +
"<Button x:Name=\"BtnHistRestore\" Height=\"32\" Padding=\"13,0\" Margin=\"0,2,8,2\" Background=\"#059669\" Foreground=\"#FFFFFF\" BorderBrush=\"#047857\" FontWeight=\"Bold\" IsEnabled=\"False\" Content=\"" + XmlEsc(isEn ? "Restore This Archive..." : "Restaurer cette archive...") + "\"/>" +
"<TextBlock x:Name=\"LblHistVerifyProg\" Text=\"\" VerticalAlignment=\"Center\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgBlue + "\" Margin=\"6,2,0,2\"/>" +
"</WrapPanel>" +
"</DockPanel></Border>" +

"<!-- TABLEAU D'HISTORIQUE -->" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"4\">" +
"<Grid>" +
"<DataGrid x:Name=\"ArchiveHistoryGrid\" AutoGenerateColumns=\"False\" IsReadOnly=\"True\" SelectionMode=\"Single\" HeadersVisibility=\"Column\" GridLinesVisibility=\"Horizontal\" RowHeight=\"28\" HorizontalScrollBarVisibility=\"Auto\" VerticalScrollBarVisibility=\"Auto\" Background=\"" + bgGridRow + "\" RowBackground=\"" + bgGridRow + "\" AlternatingRowBackground=\"" + bgGridAlt + "\" Foreground=\"" + fgPri + "\" BorderThickness=\"0\">" +
"<DataGrid.Resources>" +
"<SolidColorBrush x:Key=\"{x:Static SystemColors.HighlightBrushKey}\" Color=\"" + bgSel + "\"/>" +
"<SolidColorBrush x:Key=\"{x:Static SystemColors.HighlightTextBrushKey}\" Color=\"" + fgPri + "\"/>" +
"</DataGrid.Resources>" +
"<DataGrid.Columns>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Date / Time" : "Date / Heure") + "\" Binding=\"{Binding Timestamp}\" Width=\"136\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Operation" : "Opération") + "\" Binding=\"{Binding OperationType}\" Width=\"98\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Folder" : "Dossier") + "\" Binding=\"{Binding FolderName}\" Width=\"145\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Criterion" : "Critère") + "\" Binding=\"{Binding CriterionLabel}\" Width=\"155\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Files" : "Fichiers") + "\" Binding=\"{Binding FilesDisplay}\" Width=\"78\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Volume" : "Volume") + "\" Binding=\"{Binding SizeDisplay}\" Width=\"92\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "SHA-256" : "SHA-256") + "\" Binding=\"{Binding Sha256Status}\" Width=\"112\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Source Cleaned" : "Source nettoyée") + "\" Binding=\"{Binding SourceCleanedDisplay}\" Width=\"155\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Reclaimed" : "Espace libéré") + "\" Binding=\"{Binding ReclaimedDisplay}\" Width=\"94\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Status" : "Statut") + "\" Binding=\"{Binding StatusLabel}\" Width=\"175\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "User" : "Utilisateur") + "\" Binding=\"{Binding UserName}\" Width=\"125\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Source Path" : "Chemin source") + "\" Binding=\"{Binding SourcePath}\" Width=\"280\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Archive / Target Path" : "Emplacement archive / cible") + "\" Binding=\"{Binding ArchivePath}\" Width=\"320\"/>" +
"</DataGrid.Columns></DataGrid>" +
"<TextBlock x:Name=\"LblHistEmpty\" Visibility=\"Collapsed\" HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\" FontSize=\"13.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgMut + "\" Text=\"" + XmlEsc(isEn ? "No archiving operation recorded yet. Run the Guided Archiving Wizard to start tracking!" : "Aucun archivage enregistré pour le moment. Lancez l'Assistant d'archivage guidé pour démarrer le suivi !") + "\"/>" +
"</Grid></Border>" +
"</DockPanel></Window>";

            var dlg = Program.LoadXamlWindow(xaml);
            ApplyUiFontScaleToWindow(dlg);
            // Fenêtre non-modale indépendante (ShowInTaskbar=True, sans Owner verrouillant MainWindow)
            dlg.SourceInitialized += delegate { try { IntPtr h = new WindowInteropHelper(dlg).Handle; if (h != IntPtr.Zero) ThemeHelper.SetTitleBarDarkMode(h, _isDarkTheme); } catch { } };

            var grid = dlg.FindName("ArchiveHistoryGrid") as DataGrid;
            var lblEmpty = dlg.FindName("LblHistEmpty") as UIElement;
            var lblOps = dlg.FindName("LblHistKpiOps") as TextBlock;
            var lblOpsSub = dlg.FindName("LblHistKpiOpsSub") as TextBlock;
            var lblVol = dlg.FindName("LblHistKpiVol") as TextBlock;
            var lblFiles = dlg.FindName("LblHistKpiFiles") as TextBlock;
            var lblRecl = dlg.FindName("LblHistKpiReclaimed") as TextBlock;
            var lblCleanSub = dlg.FindName("LblHistKpiCleanSub") as TextBlock;
            var lblLast = dlg.FindName("LblHistKpiLast") as TextBlock;
            var lblLastSub = dlg.FindName("LblHistKpiLastSub") as TextBlock;
            var txtSearch = dlg.FindName("TxtHistSearch") as TextBox;
            var cmbType = dlg.FindName("CmbHistType") as ComboBox;
            var cmbPeriod = dlg.FindName("CmbHistPeriod") as ComboBox;
            var lblCount = dlg.FindName("LblHistCount") as TextBlock;
            var btnRefresh = dlg.FindName("BtnHistRefresh") as Button;
            var btnExport = dlg.FindName("BtnHistExportCsv") as Button;
            var btnOpenHtml = dlg.FindName("BtnHistOpenHtml") as Button;
            var btnOpenDir = dlg.FindName("BtnHistOpenDir") as Button;
            var btnOpenMan = dlg.FindName("BtnHistOpenManifest") as Button;
            var btnVerifySha = dlg.FindName("BtnHistVerifySha") as Button;
            var btnRestore = dlg.FindName("BtnHistRestore") as Button;
            var lblVerifyProg = dlg.FindName("LblHistVerifyProg") as TextBlock;
            var btnClose = dlg.FindName("BtnHistClose") as Button;

            var allEntries = new List<ArchiveHistoryEntry>();
            var filteredEntries = new List<ArchiveHistoryEntry>();
            MirrorVerifyJob histVerifyJob = null;
            ArchiveHistoryEntry histVerifyEntry = null;
            var histVerifySw = new Stopwatch();
            var histVerifyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };

            Action updateRowButtons = delegate
            {
                var sel = grid != null ? grid.SelectedItem as ArchiveHistoryEntry : null;
                bool hasHtml = sel != null && !string.IsNullOrWhiteSpace(sel.PrimaryHtmlPath) && File.Exists(sel.PrimaryHtmlPath);
                bool hasDir = sel != null && !string.IsNullOrWhiteSpace(sel.ArchivePath) && Directory.Exists(sel.ArchivePath);
                bool hasMan = sel != null && !string.IsNullOrWhiteSpace(sel.ManifestCsvPath) && File.Exists(sel.ManifestCsvPath);
                if (btnOpenHtml != null) btnOpenHtml.IsEnabled = hasHtml;
                if (btnOpenDir != null) btnOpenDir.IsEnabled = hasDir;
                if (btnOpenMan != null) btnOpenMan.IsEnabled = hasMan;
                if (btnVerifySha != null) btnVerifySha.IsEnabled = hasMan && histVerifyJob == null;
                if (btnRestore != null) btnRestore.IsEnabled = hasMan;
            };

            Action applyFilters = delegate
            {
                string q = txtSearch != null ? (txtSearch.Text ?? "").Trim().ToLowerInvariant() : "";
                var selType = cmbType != null ? cmbType.SelectedItem as ComboBoxItem : null;
                string typeTag = selType != null && selType.Tag != null ? Convert.ToString(selType.Tag) : "ALL";
                var selPer = cmbPeriod != null ? cmbPeriod.SelectedItem as ComboBoxItem : null;
                int days = 0;
                if (selPer != null && selPer.Tag != null) int.TryParse(Convert.ToString(selPer.Tag), out days);
                DateTime minDt = days > 0 ? DateTime.Now.AddDays(-days) : DateTime.MinValue;

                filteredEntries = new List<ArchiveHistoryEntry>();
                for (int i = 0; i < allEntries.Count; i++)
                {
                    var e = allEntries[i];
                    if (typeTag != "ALL" && !string.Equals(e.OperationType, typeTag, StringComparison.OrdinalIgnoreCase)) continue;
                    if (days > 0)
                    {
                        DateTime parsed;
                        if (DateTime.TryParse(e.Timestamp, out parsed) && parsed < minDt) continue;
                    }
                    if (!string.IsNullOrEmpty(q))
                    {
                        string hay = ((e.FolderName ?? "") + " " + (e.SourcePath ?? "") + " " + (e.ArchivePath ?? "") + " " + (e.UserName ?? "") + " " + (e.CriterionLabel ?? "") + " " + (e.StatusLabel ?? "")).ToLowerInvariant();
                        if (hay.IndexOf(q, StringComparison.Ordinal) < 0) continue;
                    }
                    filteredEntries.Add(e);
                }

                if (grid != null) grid.ItemsSource = filteredEntries;
                if (lblEmpty != null) lblEmpty.Visibility = (filteredEntries.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
                if (lblCount != null) lblCount.Text = filteredEntries.Count.ToString("N0") + " / " + allEntries.Count.ToString("N0") + (isEn ? " row(s)" : " entrée(s)");
                updateRowButtons();
            };

            Action reloadData = delegate
            {
                allEntries = ArchiveHistoryStore.Load(null);
                int archCnt = 0, simCnt = 0, restCnt = 0, cleanCnt = 0;
                long archBytes = 0, archFiles = 0, reclBytes = 0;
                ArchiveHistoryEntry lastArch = null;

                for (int i = 0; i < allEntries.Count; i++)
                {
                    var e = allEntries[i];
                    if (string.Equals(e.OperationType, "Archivage", StringComparison.OrdinalIgnoreCase))
                    {
                        archCnt++;
                        archBytes += e.BytesArchived;
                        archFiles += e.FilesCount;
                        if (e.SourceCleaned) { cleanCnt++; reclBytes += e.ReclaimedBytes; }
                        if (lastArch == null) lastArch = e;
                    }
                    else if (string.Equals(e.OperationType, "Simulation", StringComparison.OrdinalIgnoreCase)) simCnt++;
                    else if (string.Equals(e.OperationType, "Restauration", StringComparison.OrdinalIgnoreCase)) restCnt++;
                }

                if (lblOps != null) lblOps.Text = allEntries.Count.ToString("N0");
                if (lblOpsSub != null) lblOpsSub.Text = archCnt + (isEn ? " arch. · " : " arch. · ") + simCnt + " sim. · " + restCnt + " rest.";
                if (lblVol != null) lblVol.Text = FormatSize(archBytes);
                if (lblFiles != null) lblFiles.Text = archFiles.ToString("N0") + (isEn ? " file(s) archived" : " fichier(s) archivé(s)");
                if (lblRecl != null) lblRecl.Text = FormatSize(reclBytes);
                if (lblCleanSub != null) lblCleanSub.Text = cleanCnt.ToString("N0") + (isEn ? " cleaned source batch(es)" : " lot(s) nettoyé(s) à la source");
                if (lblLast != null) lblLast.Text = lastArch != null ? (lastArch.Timestamp ?? "—") : "—";
                if (lblLastSub != null) lblLastSub.Text = lastArch != null ? ((lastArch.FolderName ?? "") + " (" + lastArch.SizeDisplay + ")") : (isEn ? "No archive yet" : "Aucun archivage effectué");

                applyFilters();
            };

            if (txtSearch != null) txtSearch.TextChanged += delegate { applyFilters(); };
            if (cmbType != null) cmbType.SelectionChanged += delegate { applyFilters(); };
            if (cmbPeriod != null) cmbPeriod.SelectionChanged += delegate { applyFilters(); };
            if (grid != null) grid.SelectionChanged += delegate { updateRowButtons(); };
            if (btnRefresh != null) btnRefresh.Click += delegate { reloadData(); };
            if (btnClose != null) btnClose.Click += delegate { dlg.Close(); };

            if (btnOpenHtml != null) btnOpenHtml.Click += delegate
            {
                var sel = grid != null ? grid.SelectedItem as ArchiveHistoryEntry : null;
                if (sel != null && !string.IsNullOrWhiteSpace(sel.PrimaryHtmlPath) && File.Exists(sel.PrimaryHtmlPath))
                    ShellHelper.OpenInExplorer(sel.PrimaryHtmlPath, false);
            };
            if (btnOpenDir != null) btnOpenDir.Click += delegate
            {
                var sel = grid != null ? grid.SelectedItem as ArchiveHistoryEntry : null;
                if (sel != null && !string.IsNullOrWhiteSpace(sel.ArchivePath) && Directory.Exists(sel.ArchivePath))
                    ShellHelper.OpenInExplorer(sel.ArchivePath, true);
            };
            if (btnOpenMan != null) btnOpenMan.Click += delegate
            {
                var sel = grid != null ? grid.SelectedItem as ArchiveHistoryEntry : null;
                if (sel != null && !string.IsNullOrWhiteSpace(sel.ManifestCsvPath) && File.Exists(sel.ManifestCsvPath))
                    ShellHelper.OpenInExplorer(sel.ManifestCsvPath, false);
            };
            histVerifyTimer.Tick += delegate
            {
                if (histVerifyJob == null) { histVerifyTimer.Stop(); return; }
                if (lblVerifyProg != null)
                {
                    lblVerifyProg.Text = string.Format(
                        isEn ? "SHA-256 check: {0:0}% ({1:N0}/{2:N0})" : "Contrôle SHA-256 : {0:0} % ({1:N0}/{2:N0})",
                        Math.Floor(histVerifyJob.ProgressPercent), histVerifyJob.ProcessedFiles, histVerifyJob.TotalFiles);
                }
                if (!histVerifyJob.TaskHandle.IsCompleted) return;

                histVerifyTimer.Stop();
                histVerifySw.Stop();
                var finished = histVerifyJob;
                var entry = histVerifyEntry;
                histVerifyJob = null;
                histVerifyEntry = null;
                if (lblVerifyProg != null) lblVerifyProg.Text = "";
                updateRowButtons();

                try
                {
                    var vRes = finished.TaskHandle.GetAwaiter().GetResult();
                    int anom = vRes.MissingInSourceCount + vRes.SizeMismatchCount + vRes.HashMismatchCount + vRes.ReadErrorCount;
                    if (entry != null)
                    {
                        entry.Sha256Status = vRes.IsStrictlyIdentical
                            ? (isEn ? "Verified 100%" : "Validé 100 %")
                            : (isEn ? ("Mismatch (" + anom + ")") : ("Divergence (" + anom + ")"));
                        try { ArchiveHistoryStore.Upsert(entry, null); reloadData(); } catch { }
                    }
                    string msg = vRes.IsStrictlyIdentical
                        ? (isEn
                            ? ("ARCHIVE INTACT (100% SHA-256 verified in " + histVerifySw.Elapsed.ToString(@"mm\:ss") + ")\n\n• Files verified against CSV manifest seals: " + vRes.VerifiedIdenticalCount.ToString("N0") + " (" + FormatSize(vRes.VerifiedBytes) + ")\n• Original source folder is NOT required for this check.")
                            : ("ARCHIVE INTÈGRE (vérifiée à 100 % par SHA-256 en " + histVerifySw.Elapsed.ToString(@"mm\:ss") + ")\n\n• Fichiers conformes au scellé SHA-256 du manifeste CSV : " + vRes.VerifiedIdenticalCount.ToString("N0") + " (" + FormatSize(vRes.VerifiedBytes) + ")\n• Cette vérification fonctionne même si les fichiers d'origine ont été supprimés."))
                        : (isEn
                            ? ("ARCHIVE INTEGRITY ANOMALIES DETECTED (" + anom + ")\n\n• Verified intact: " + vRes.VerifiedIdenticalCount.ToString("N0") + " / " + vRes.TotalDestFiles.ToString("N0") + "\n• Missing: " + vRes.MissingInSourceCount + " | Size mismatch: " + vRes.SizeMismatchCount + " | SHA-256 mismatch: " + vRes.HashMismatchCount + " | Errors: " + vRes.ReadErrorCount)
                            : ("ANOMALIES DÉTECTÉES DANS L'ARCHIVE (" + anom + ")\n\n• Intacts : " + vRes.VerifiedIdenticalCount.ToString("N0") + " / " + vRes.TotalDestFiles.ToString("N0") + "\n• Manquants : " + vRes.MissingInSourceCount + " | Taille : " + vRes.SizeMismatchCount + " | SHA-256 divergent : " + vRes.HashMismatchCount + " | Erreurs : " + vRes.ReadErrorCount));
                    MessageBox.Show(msg, winTitle, MessageBoxButton.OK, vRes.IsStrictlyIdentical ? MessageBoxImage.Information : MessageBoxImage.Warning);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, winTitle, MessageBoxButton.OK, MessageBoxImage.Error);
                }
            };

            if (btnVerifySha != null) btnVerifySha.Click += delegate
            {
                if (histVerifyJob != null) return;
                var sel = grid != null ? grid.SelectedItem as ArchiveHistoryEntry : null;
                if (sel == null || string.IsNullOrWhiteSpace(sel.ManifestCsvPath) || !File.Exists(sel.ManifestCsvPath)) return;
                try
                {
                    var plan = MirrorSafetyEngine.ParseMirrorManifestCsv(sel.ManifestCsvPath, isEn);
                    histVerifyEntry = sel;
                    histVerifySw.Restart();
                    histVerifyJob = MirrorSafetyEngine.StartArchiveIntegrityFromManifest(plan, isEn);
                    updateRowButtons();
                    histVerifyTimer.Start();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, winTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            };

            dlg.Closing += delegate { if (histVerifyJob != null) histVerifyJob.Cancel(); histVerifyTimer.Stop(); };

            if (btnRestore != null) btnRestore.Click += delegate
            {
                var sel = grid != null ? grid.SelectedItem as ArchiveHistoryEntry : null;
                if (sel == null || string.IsNullOrWhiteSpace(sel.ManifestCsvPath) || !File.Exists(sel.ManifestCsvPath)) return;
                InvokeGuidedRestoreWizardForManifest(
                    Path.GetDirectoryName(sel.ManifestCsvPath),
                    sel.SourcePath ?? "",
                    sel.ManifestCsvPath,
                    delegate { try { if (dlg.IsLoaded) reloadData(); } catch { } });
            };
            if (btnExport != null) btnExport.Click += delegate
            {
                if (filteredEntries.Count == 0) return;
                bool autoSaved;
                string outCsv = ResolveExportFilePath("TreeGauge_Suivi_Archivages_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv", "Fichier CSV (*.csv)|*.csv", out autoSaved);
                if (string.IsNullOrWhiteSpace(outCsv)) return;
                try
                {
                    ArchiveHistoryStore.ExportToCsv(filteredEntries, outCsv, isEn);
                    var doneDlg = BuildCsvExportDoneDialog(outCsv, filteredEntries.Count);
                    doneDlg.ShowDialog();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, winTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            };

            reloadData();
            return dlg;
        }

        internal void InvokeArchiveHistoryWindow()
        {
            if (_openArchiveHistoryWin != null && _openArchiveHistoryWin.IsLoaded)
            {
                try
                {
                    if (_openArchiveHistoryWin.WindowState == WindowState.Minimized)
                        _openArchiveHistoryWin.WindowState = WindowState.Normal;
                    _openArchiveHistoryWin.Activate();
                }
                catch { }
                return;
            }
            var win = BuildArchiveHistoryWindow();
            _openArchiveHistoryWin = win;
            win.Closed += delegate { if (_openArchiveHistoryWin == win) _openArchiveHistoryWin = null; };
            win.Show();
        }
    }
}
