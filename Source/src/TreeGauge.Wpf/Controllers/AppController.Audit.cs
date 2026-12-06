using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using TreeGaugeCore;

namespace TreeGaugeWpf
{
    internal class AuditLogEntryRow
    {
        public string DateHeure { get; set; }
        public string Utilisateur { get; set; }
        public string Machine { get; set; }
        public string Source { get; set; }
        public string Action { get; set; }
        public string Type { get; set; }
        public string Taille { get; set; }
        public string Statut { get; set; }
        public string Chemin { get; set; }
    }

    internal partial class AppController
    {
        internal int _auditAutoRotateMb = 5;

        internal bool RotateAuditLogIfNeeded(string logPath)
        {
            if (_auditAutoRotateMb <= 0 || string.IsNullOrWhiteSpace(logPath) || !File.Exists(logPath)) return false;
            try
            {
                var fi = new FileInfo(logPath);
                long maxBytes = (long)_auditAutoRotateMb * 1024L * 1024L;
                if (fi.Length < maxBytes) return false;

                string dir = Path.GetDirectoryName(logPath);
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string zipPath = Path.Combine(dir, "TreeGauge_DeleteAudit_" + stamp + ".zip");
                int idx = 1;
                while (File.Exists(zipPath)) { zipPath = Path.Combine(dir, "TreeGauge_DeleteAudit_" + stamp + "_" + idx + ".zip"); idx++; }

                try
                {
                    using (var fs = new FileStream(zipPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                    using (var za = new ZipArchive(fs, ZipArchiveMode.Create))
                    {
                        za.CreateEntryFromFile(logPath, "TreeGauge_DeleteAudit_" + stamp + ".csv", CompressionLevel.Optimal);
                    }
                    File.Delete(logPath);
                    return true;
                }
                catch
                {
                    try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
                    string bakPath = Path.Combine(dir, "TreeGauge_DeleteAudit_" + stamp + ".csv");
                    File.Move(logPath, bakPath);
                    return true;
                }
            }
            catch { return false; }
        }

        internal static string InferCommonFolderPrefix(List<string> paths)
        {
            if (paths == null || paths.Count == 0) return "";
            string common = null;
            for (int i = 0; i < paths.Count; i++)
            {
                string p = paths[i];
                if (string.IsNullOrWhiteSpace(p)) continue;
                string dir = p;
                try { dir = Path.GetDirectoryName(p.TrimEnd('\\', '/')) ?? p; } catch { dir = p; }
                if (common == null) { common = dir; continue; }
                while (!string.IsNullOrEmpty(common) && !dir.StartsWith(common, StringComparison.OrdinalIgnoreCase))
                {
                    int sep = common.LastIndexOf('\\');
                    if (sep <= 2)
                    {
                        common = (common.Length >= 3 && common[1] == ':') ? common.Substring(0, 3) : "";
                        break;
                    }
                    common = common.Substring(0, sep);
                }
                if (string.IsNullOrEmpty(common)) break;
            }
            return common ?? "";
        }

        internal string[] GetAuditRotatedArchiveFiles(string logPath)
        {
            if (string.IsNullOrWhiteSpace(logPath)) return new string[0];
            try
            {
                string dir = Path.GetDirectoryName(logPath);
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return new string[0];
                var list = new List<string>();
                list.AddRange(Directory.GetFiles(dir, "TreeGauge_DeleteAudit_*.zip"));
                list.AddRange(Directory.GetFiles(dir, "TreeGauge_DeleteAudit_*.csv"));
                return list.Where(p => !string.Equals(p, logPath, StringComparison.OrdinalIgnoreCase)).OrderByDescending(p => p).ToArray();
            }
            catch { return new string[0]; }
        }

        private static string[] ParseCsvSemicolonLine(string line)
        {
            var cols = new List<string>();
            if (line == null) return new string[0];
            var sb = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                        else inQuotes = false;
                    }
                    else sb.Append(c);
                }
                else
                {
                    if (c == '"') inQuotes = true;
                    else if (c == ';') { cols.Add(sb.ToString()); sb.Length = 0; }
                    else sb.Append(c);
                }
            }
            cols.Add(sb.ToString());
            return cols.ToArray();
        }

        internal List<AuditLogEntryRow> ReadRecentAuditEntries(string logPath, int maxRows, out int totalLines, out long fileBytes)
        {
            totalLines = 0;
            fileBytes = 0;
            var result = new List<AuditLogEntryRow>();
            if (string.IsNullOrWhiteSpace(logPath) || !File.Exists(logPath)) return result;

            try
            {
                var fi = new FileInfo(logPath);
                fileBytes = fi.Length;
                int cap = Math.Max(10, maxRows);
                var ring = new Queue<string>(cap + 1);
                using (var sr = new StreamReader(logPath, Encoding.UTF8, true))
                {
                    bool first = true;
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        if (first)
                        {
                            first = false;
                            if (line.StartsWith("DateHeure;", StringComparison.OrdinalIgnoreCase)) continue;
                        }
                        totalLines++;
                        if (ring.Count >= cap) ring.Dequeue();
                        ring.Enqueue(line);
                    }
                }
                var arr = ring.ToArray();
                for (int i = arr.Length - 1; i >= 0; i--)
                {
                    string[] c = ParseCsvSemicolonLine(arr[i]);
                    if (c.Length < 10) continue;
                    result.Add(new AuditLogEntryRow
                    {
                        DateHeure = c[0],
                        Utilisateur = c[1],
                        Machine = c[2],
                        Source = c[3],
                        Action = c[4],
                        Type = c[5],
                        Taille = c[7],
                        Statut = c[8],
                        Chemin = c[9]
                    });
                }
            }
            catch { }
            return result;
        }

        internal string GetAuditLogStatusSummary(string logPath)
        {
            bool en = (_uiLanguage == "en");
            int totalLines; long fileBytes;
            ReadRecentAuditEntries(logPath, 1, out totalLines, out fileBytes);
            var rotated = GetAuditRotatedArchiveFiles(logPath);
            string rotPart = rotated.Length > 0
                ? (en ? (" • " + rotated.Length + " rotated archive(s)") : (" • " + rotated.Length + " archive(s) tournée(s)"))
                : "";
            if (fileBytes == 0 && totalLines == 0)
            {
                return (en ? "Audit log is empty (0 B)" : "Journal d'audit vide (0 o)") + rotPart;
            }
            return FormatSize(fileBytes) + " (" + totalLines.ToString("N0") + (en ? " entries)" : " entrées)") + rotPart;
        }

        internal bool PurgeDeleteAuditLog(bool includeRotated, bool skipConfirm, Window ownerWin)
        {
            bool en = (_uiLanguage == "en");
            string logPath = GetDeleteAuditLogPath();
            var rotated = GetAuditRotatedArchiveFiles(logPath);
            bool hasMain = File.Exists(logPath);

            if (!hasMain && (!includeRotated || rotated.Length == 0))
            {
                if (!skipConfirm)
                {
                    MessageBox.Show(
                        en ? "The audit log is already empty." : "Le journal d'audit est déjà vide.",
                        "TreeGauge 1.0.0 — Audit", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                return false;
            }

            if (!skipConfirm)
            {
                string summary = GetAuditLogStatusSummary(logPath);
                string msg = en
                    ? ("Permanently purge the TreeGauge audit log?\n\nCurrent log: " + summary + "\nPath: " + logPath +
                       (includeRotated && rotated.Length > 0 ? ("\n\n" + rotated.Length + " rotated archive file(s) will also be removed.") : "") +
                       "\n\n(This never deletes any of your scanned or archived user files.)")
                    : ("Purger définitivement le journal d'audit TreeGauge ?\n\nJournal actuel : " + summary + "\nEmplacement : " + logPath +
                       (includeRotated && rotated.Length > 0 ? ("\n\nLes " + rotated.Length + " archive(s) de rotation précédente(s) seront également supprimées.") : "") +
                       "\n\n(Cela ne supprime aucun de vos fichiers analysés ou archivés.)");
                var ans = MessageBox.Show(msg, en ? "TreeGauge — Purge Audit Log" : "TreeGauge — Purger le journal d'audit", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (ans != MessageBoxResult.Yes) return false;
            }

            try
            {
                if (File.Exists(logPath)) File.Delete(logPath);
                if (includeRotated)
                {
                    for (int i = 0; i < rotated.Length; i++)
                    {
                        try { if (File.Exists(rotated[i])) File.Delete(rotated[i]); } catch { }
                    }
                }
                SetStatus(en ? "🧹 Audit log purged." : "🧹 Journal d'audit purgé.");
                return true;
            }
            catch (Exception ex)
            {
                if (!skipConfirm)
                {
                    MessageBox.Show((en ? "Unable to purge audit log: " : "Impossible de purger le journal d'audit : ") + ex.Message,
                        "TreeGauge — Audit", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                return false;
            }
        }

        internal void OpenRawDeleteAuditCsv()
        {
            string logPath = GetDeleteAuditLogPath();
            if (File.Exists(logPath))
            {
                try { Process.Start(new ProcessStartInfo { FileName = logPath, UseShellExecute = true }); }
                catch { ShellHelper.OpenInExplorer(logPath, false); }
                SetStatus("Journal d'audit CSV ouvert : " + logPath);
            }
            else
            {
                MessageBox.Show(
                    (_uiLanguage == "en"
                        ? "The audit log is still empty (no deletion or archiving has been performed yet).\nLocation:\n"
                        : "Le journal d'audit est encore vide (aucune suppression ni archivage effectué).\nEmplacement :\n") + logPath,
                    "TreeGauge 1.0.0 — Audit", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        internal Window BuildAuditReportDialogWindow(Window ownerWin)
        {
            bool isEn = (_uiLanguage == "en");
            string bgApp = GetActiveThemeHex("BgApp", _isDarkTheme ? "#202020" : "#F3F5F9");
            string bgCard = GetActiveThemeHex("BgSurface", _isDarkTheme ? "#2B2B2B" : "#FFFFFF");
            string bgHdr = GetActiveThemeHex("BgHeader", _isDarkTheme ? "#252525" : "#F8FAFC");
            string bgAlt = GetActiveThemeHex("BgRowAlt", _isDarkTheme ? "#272727" : "#F8FAFC");
            string bgSel = GetActiveThemeHex("BgSelected", _isDarkTheme ? "#1A3A52" : "#DBEAFE");
            string fgSel = GetActiveThemeHex("FgSelected", _isDarkTheme ? "#FFFFFF" : "#1E3A8A");
            string bdCard = GetActiveThemeHex("BorderStrong", _isDarkTheme ? "#4A4A4A" : "#CBD5E1");
            string bdSub = GetActiveThemeHex("BorderSubtle", _isDarkTheme ? "#3A3A3A" : "#E2E8F0");
            string fgPri = GetActiveThemeHex("FgPrimary", _isDarkTheme ? "#FFFFFF" : "#0F172A");
            string fgSec = GetActiveThemeHex("FgSecondary", _isDarkTheme ? "#D6D6D6" : "#334155");
            string fgMut = GetActiveThemeHex("FgMuted", _isDarkTheme ? "#BDBDBD" : "#475569");
            string bgInp = GetActiveThemeHex("BgInput", _isDarkTheme ? "#323232" : "#FFFFFF");
            string bgBtn = GetActiveThemeHex("BgInput", _isDarkTheme ? "#323232" : "#FFFFFF");
            string bgBtnHov = GetActiveThemeHex("BgHover", _isDarkTheme ? "#3E3E3E" : "#EEF2F7");
            string bgDng = GetActiveThemeHex("BgBtnDangerSoft", _isDarkTheme ? "#421B1D" : "#FEF2F2");
            string fgDng = GetActiveThemeHex("FgBtnDangerSoft", _isDarkTheme ? "#FCA5A5" : "#B91C1C");
            string bdDng = GetActiveThemeHex("BdBtnDangerSoft", _isDarkTheme ? "#7F2326" : "#FCA5A5");
            string bgBlue = GetActiveThemeHex("BgKpiBlue", _isDarkTheme ? "#1C2E40" : "#EFF6FF");
            string bdBlue = GetActiveThemeHex("BdKpiBlue", _isDarkTheme ? "#2B4C6F" : "#BFDBFE");
            string fgBlue = GetActiveThemeHex("FgKpiBlue", _isDarkTheme ? "#60CDFF" : "#1E3A8A");

            string title = isEn ? "TreeGauge 1.0.0 — Audit Report & Purge" : "TreeGauge 1.0.0 — Rapport d'audit & Purge";
            string rotLbl = _auditAutoRotateMb > 0
                ? (isEn ? ("Auto-rotation: > " + _auditAutoRotateMb + " MB (ZIP)") : ("Rotation auto : > " + _auditAutoRotateMb + " Mo (ZIP)"))
                : (isEn ? "Auto-rotation: Disabled" : "Rotation auto : Désactivée");
            string shaBadge = !string.IsNullOrWhiteSpace(Program.ExecutableSha256)
                ? ((isEn ? "  •  🛡️ EXE SHA-256 verified: " : "  •  🛡️ SHA-256 EXE vérifié : ") + Program.ExecutableSha256.Substring(0, 16) + "…")
                : "";
            string modeNote = (isEn ? "Summary mode: 1 line per archiving batch (full file list stays in each archive HTML/CSV index)"
                                    : "Mode synthèse : 1 ligne par lot d'archivage (le détail complet reste dans l'index HTML/CSV de l'archive)")
                              + "  •  " + rotLbl + shaBadge;

            string xaml =
"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
"Title=\"" + XmlEsc(title) + "\" Width=\"960\" Height=\"590\" MinWidth=\"760\" MinHeight=\"440\" WindowStartupLocation=\"CenterOwner\" ShowInTaskbar=\"False\" Background=\"" + bgApp + "\" Foreground=\"" + fgPri + "\" FontFamily=\"Segoe UI\">" +
"<Window.Resources>" +
"<Style TargetType=\"Button\">" +
"<Setter Property=\"Cursor\" Value=\"Hand\"/>" +
"<Setter Property=\"BorderThickness\" Value=\"1\"/>" +
"<Setter Property=\"Template\"><Setter.Value><ControlTemplate TargetType=\"Button\">" +
"<Border x:Name=\"BtnBd\" Background=\"{TemplateBinding Background}\" BorderBrush=\"{TemplateBinding BorderBrush}\" BorderThickness=\"{TemplateBinding BorderThickness}\" CornerRadius=\"5\" Padding=\"{TemplateBinding Padding}\" SnapsToDevicePixels=\"True\">" +
"<ContentPresenter HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\"/>" +
"</Border>" +
"<ControlTemplate.Triggers>" +
"<Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"BtnBd\" Property=\"Opacity\" Value=\"0.88\"/></Trigger>" +
"<Trigger Property=\"IsPressed\" Value=\"True\"><Setter TargetName=\"BtnBd\" Property=\"Opacity\" Value=\"0.76\"/></Trigger>" +
"<Trigger Property=\"IsEnabled\" Value=\"False\"><Setter TargetName=\"BtnBd\" Property=\"Opacity\" Value=\"0.42\"/></Trigger>" +
"</ControlTemplate.Triggers>" +
"</ControlTemplate></Setter.Value></Setter>" +
"</Style>" +
"<Style TargetType=\"DataGridColumnHeader\">" +
"<Setter Property=\"Background\" Value=\"" + bgHdr + "\"/><Setter Property=\"Foreground\" Value=\"" + fgSec + "\"/><Setter Property=\"FontWeight\" Value=\"SemiBold\"/><Setter Property=\"Padding\" Value=\"8,6\"/>" +
"<Setter Property=\"BorderBrush\" Value=\"" + bdSub + "\"/><Setter Property=\"BorderThickness\" Value=\"0,0,1,1\"/>" +
"<Setter Property=\"Template\"><Setter.Value><ControlTemplate TargetType=\"DataGridColumnHeader\"><Border Background=\"{TemplateBinding Background}\" BorderBrush=\"{TemplateBinding BorderBrush}\" BorderThickness=\"{TemplateBinding BorderThickness}\" Padding=\"{TemplateBinding Padding}\"><ContentPresenter VerticalAlignment=\"Center\"/></Border></ControlTemplate></Setter.Value></Setter>" +
"</Style>" +
"<Style TargetType=\"DataGridRow\"><Setter Property=\"Background\" Value=\"" + bgCard + "\"/><Setter Property=\"Foreground\" Value=\"" + fgPri + "\"/>" +
"<Style.Triggers><Trigger Property=\"AlternationIndex\" Value=\"1\"><Setter Property=\"Background\" Value=\"" + bgAlt + "\"/></Trigger>" +
"<Trigger Property=\"IsSelected\" Value=\"True\"><Setter Property=\"Background\" Value=\"" + bgSel + "\"/><Setter Property=\"Foreground\" Value=\"" + fgSel + "\"/></Trigger></Style.Triggers></Style>" +
"<Style TargetType=\"DataGridCell\"><Setter Property=\"BorderThickness\" Value=\"0\"/><Setter Property=\"Padding\" Value=\"6,3\"/>" +
"<Style.Triggers><Trigger Property=\"IsSelected\" Value=\"True\"><Setter Property=\"Background\" Value=\"Transparent\"/><Setter Property=\"Foreground\" Value=\"" + fgSel + "\"/></Trigger></Style.Triggers></Style>" +
"</Window.Resources>" +
"<DockPanel Margin=\"14\">" +
"<Border DockPanel.Dock=\"Top\" Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"1.2\" CornerRadius=\"8\" Padding=\"12,9\" Margin=\"0,0,0,10\"><StackPanel>" +
"<DockPanel>" +
"<TextBlock x:Name=\"LblAuditStats\" DockPanel.Dock=\"Right\" Text=\"\" FontSize=\"12\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\" VerticalAlignment=\"Center\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "📋 Operations Audit Log (Archiving & Deletions)" : "📋 Rapport d'audit des opérations (Archivages & Suppressions)") + "\" FontSize=\"14.5\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\"/>" +
"</DockPanel>" +
"<TextBlock Text=\"" + XmlEsc(modeNote) + "\" FontSize=\"11.5\" Foreground=\"" + fgBlue + "\" Margin=\"0,3,0,0\" TextWrapping=\"Wrap\"/>" +
"<TextBlock x:Name=\"LblAuditPath\" Text=\"\" FontFamily=\"Consolas\" FontSize=\"11\" Foreground=\"" + fgMut + "\" Margin=\"0,3,0,0\" TextTrimming=\"CharacterEllipsis\"/>" +
"</StackPanel></Border>" +

"<DockPanel DockPanel.Dock=\"Top\" Margin=\"0,0,0,8\">" +
"<CheckBox x:Name=\"ChkAuditPurgeRotated\" DockPanel.Dock=\"Right\" Content=\"" + XmlEsc(isEn ? "Also purge rotated .zip archives" : "Purger aussi les archives .zip de rotation") + "\" IsChecked=\"True\" Foreground=\"" + fgSec + "\" VerticalAlignment=\"Center\" Margin=\"12,0,0,0\"/>" +
"<TextBox x:Name=\"TxtAuditSearch\" Height=\"28\" VerticalContentAlignment=\"Center\" Padding=\"8,2\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" ToolTip=\"" + XmlEsc(isEn ? "Filter audit entries by action, folder, status or user..." : "Filtrer les entrées d'audit par action, dossier, statut ou utilisateur...") + "\"/>" +
"</DockPanel>" +

"<DockPanel DockPanel.Dock=\"Bottom\" Margin=\"0,10,0,0\">" +
"<StackPanel DockPanel.Dock=\"Left\" Orientation=\"Horizontal\">" +
"<Button x:Name=\"BtnAuditPurge\" Content=\"" + XmlEsc(isEn ? "🧹 Purge Audit Log" : "🧹 Purger le journal d'audit") + "\" Height=\"31\" Padding=\"13,0\" Margin=\"0,0,8,0\" Background=\"" + bgDng + "\" Foreground=\"" + fgDng + "\" BorderBrush=\"" + bdDng + "\" FontWeight=\"Bold\" ToolTip=\"" + XmlEsc(isEn ? "Delete the audit log file (never affects user data)" : "Vider et supprimer le fichier d'audit (aucun impact sur vos fichiers)") + "\"/>" +
"<Button x:Name=\"BtnAuditOpenCsv\" Height=\"31\" Padding=\"12,0\" Margin=\"0,0,8,0\" Background=\"" + bgBtn + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"><StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\"><Image Source=\"{StaticResource Win11ShellCsvImg}\" Width=\"15\" Height=\"15\" Margin=\"0,0,6,0\" RenderOptions.BitmapScalingMode=\"HighQuality\"/><TextBlock Text=\"" + XmlEsc(isEn ? "Open CSV" : "Ouvrir le CSV") + "\" VerticalAlignment=\"Center\"/></StackPanel></Button>" +
"<Button x:Name=\"BtnAuditOpenDir\" Height=\"31\" Padding=\"12,0\" Background=\"" + bgBtn + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"><StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\"><Image Source=\"{StaticResource Win11ShellFolderImg}\" Width=\"15\" Height=\"15\" Margin=\"0,0,6,0\" RenderOptions.BitmapScalingMode=\"HighQuality\"/><TextBlock Text=\"" + XmlEsc(isEn ? "Open Folder" : "Ouvrir le dossier") + "\" VerticalAlignment=\"Center\"/></StackPanel></Button>" +
"</StackPanel>" +
"<StackPanel DockPanel.Dock=\"Right\" Orientation=\"Horizontal\">" +
"<Button x:Name=\"BtnAuditClose\" Content=\"" + XmlEsc(isEn ? "Close" : "Fermer") + "\" IsCancel=\"True\" Width=\"96\" Height=\"31\" Background=\"" + bgBtn + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"/>" +
"</StackPanel>" +
"<TextBlock x:Name=\"LblAuditFootNote\" Text=\"\" FontSize=\"11\" Foreground=\"" + fgMut + "\" VerticalAlignment=\"Center\" Margin=\"10,0\"/>" +
"</DockPanel>" +

"<DataGrid x:Name=\"AuditEntriesGrid\" AutoGenerateColumns=\"False\" IsReadOnly=\"True\" HeadersVisibility=\"Column\" GridLinesVisibility=\"Horizontal\" HorizontalGridLinesBrush=\"" + bdSub + "\" Background=\"" + bgCard + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" AlternationCount=\"2\" RowHeight=\"26\" SelectionMode=\"Single\" SelectionUnit=\"FullRow\">" +
"<DataGrid.Columns>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Date / Time" : "Date / Heure") + "\" Binding=\"{Binding DateHeure}\" Width=\"132\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Source" : "Onglet") + "\" Binding=\"{Binding Source}\" Width=\"92\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Action" : "Action") + "\" Binding=\"{Binding Action}\" Width=\"135\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Type" : "Type") + "\" Binding=\"{Binding Type}\" Width=\"115\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Size" : "Taille") + "\" Binding=\"{Binding Taille}\" Width=\"82\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Status" : "Statut") + "\" Binding=\"{Binding Statut}\" Width=\"105\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Target / Summary" : "Cible / Synthèse") + "\" Binding=\"{Binding Chemin}\" Width=\"*\"/>" +
"</DataGrid.Columns>" +
"</DataGrid>" +
"</DockPanel></Window>";

            var dlg = Program.LoadXamlWindow(xaml);
            ApplyUiFontScaleToWindow(dlg);
            Window resolvedOwner = ownerWin ?? ((MainWindow != null && MainWindow.IsVisible) ? MainWindow : null);
            if (resolvedOwner != null && resolvedOwner.IsVisible) dlg.Owner = resolvedOwner;
            dlg.SourceInitialized += delegate { try { IntPtr h = new WindowInteropHelper(dlg).Handle; if (h != IntPtr.Zero) ThemeHelper.SetTitleBarDarkMode(h, _isDarkTheme); } catch { } };

            var lblStats = dlg.FindName("LblAuditStats") as TextBlock;
            var lblPath = dlg.FindName("LblAuditPath") as TextBlock;
            var lblFoot = dlg.FindName("LblAuditFootNote") as TextBlock;
            var txtSearch = dlg.FindName("TxtAuditSearch") as TextBox;
            var chkRot = dlg.FindName("ChkAuditPurgeRotated") as CheckBox;
            var dg = dlg.FindName("AuditEntriesGrid") as DataGrid;
            var btnPurge = dlg.FindName("BtnAuditPurge") as Button;
            var btnCsv = dlg.FindName("BtnAuditOpenCsv") as Button;
            var btnDir = dlg.FindName("BtnAuditOpenDir") as Button;

            List<AuditLogEntryRow> allRecent = new List<AuditLogEntryRow>();
            Action applyFilter = delegate
            {
                string q = txtSearch != null ? (txtSearch.Text ?? "").Trim() : "";
                var shown = string.IsNullOrEmpty(q)
                    ? allRecent
                    : allRecent.Where(r =>
                        (r.Action ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (r.Source ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (r.Statut ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (r.Chemin ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (r.Utilisateur ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                if (dg != null) dg.ItemsSource = shown;
            };

            Action reload = delegate
            {
                string logPath = GetDeleteAuditLogPath();
                int totalLines; long bytes;
                allRecent = ReadRecentAuditEntries(logPath, 250, out totalLines, out bytes);
                var rotated = GetAuditRotatedArchiveFiles(logPath);
                if (lblPath != null) lblPath.Text = logPath;
                if (lblStats != null) lblStats.Text = GetAuditLogStatusSummary(logPath);
                if (lblFoot != null)
                {
                    lblFoot.Text = totalLines > allRecent.Count
                        ? (isEn ? ("Showing last " + allRecent.Count + " of " + totalLines.ToString("N0") + " entries")
                                : ("Affichage des " + allRecent.Count + " dernières entrées sur " + totalLines.ToString("N0")))
                        : "";
                }
                bool hasAny = File.Exists(logPath) || rotated.Length > 0;
                if (btnPurge != null) btnPurge.IsEnabled = hasAny;
                if (btnCsv != null) btnCsv.IsEnabled = File.Exists(logPath);
                applyFilter();
            };

            reload();
            if (txtSearch != null) txtSearch.TextChanged += delegate { applyFilter(); };
            if (btnPurge != null) btnPurge.Click += delegate
            {
                bool incRot = chkRot != null && chkRot.IsChecked == true;
                if (PurgeDeleteAuditLog(incRot, false, dlg)) reload();
            };
            if (btnCsv != null) btnCsv.Click += delegate { OpenRawDeleteAuditCsv(); };
            if (btnDir != null) btnDir.Click += delegate
            {
                string logPath = GetDeleteAuditLogPath();
                string dir = Path.GetDirectoryName(logPath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); ShellHelper.OpenInExplorer(dir, true); } catch { }
                }
            };

            return dlg;
        }

        internal void ShowAuditReportDialog()
        {
            try
            {
                var dlg = BuildAuditReportDialogWindow(MainWindow);
                dlg.ShowDialog();
            }
            catch
            {
                OpenRawDeleteAuditCsv();
            }
        }
    }
}
