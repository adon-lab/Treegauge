using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using TreeGaugeCore;

namespace TreeGaugeWpf
{
    internal partial class AppController
    {
        private static FolderNode FindFolderNodeByPath(FolderNode root, string targetPath)
        {
            if (root == null || string.IsNullOrWhiteSpace(targetPath)) return null;
            string norm = targetPath.Trim().Replace('/', '\\');
            if (!(norm.Length == 3 && norm[1] == ':' && norm[2] == '\\')) norm = norm.TrimEnd('\\');
            var st = new Stack<FolderNode>();
            st.Push(root);
            while (st.Count > 0)
            {
                var n = st.Pop();
                if (n == null || n.IsVirtualFilesNode) continue;
                string np = (n.FullPath ?? "").Trim().Replace('/', '\\');
                if (!(np.Length == 3 && np[1] == ':' && np[2] == '\\')) np = np.TrimEnd('\\');
                if (string.Equals(np, norm, StringComparison.OrdinalIgnoreCase)) return n;
                if (n.SubFolders != null)
                {
                    for (int i = 0; i < n.SubFolders.Count; i++) st.Push(n.SubFolders[i]);
                }
            }
            return null;
        }

        /// <summary>
        /// Boîte de dialogue interactive en cas de fichier déjà présent à destination (Archivage ou Restauration) :
        /// affiche Source vs Destination (taille, date), propose Écraser / Ignorer / Appliquer à tous / Annuler.
        /// </summary>
        internal FileConflictChoice ShowFileConflictDialog(FileConflictInfo info, Window ownerWin)
        {
            if (info == null) return FileConflictChoice.Skip;
            bool isEn = (_uiLanguage == "en");
            string bgApp = GetActiveThemeHex("BgApp", _isDarkTheme ? "#1B1E24" : "#F3F6FA");
            string bgCard = GetActiveThemeHex("BgSurface", _isDarkTheme ? "#252932" : "#FFFFFF");
            string bgHdr = GetActiveThemeHex("BgHeader", _isDarkTheme ? "#20242C" : "#F8FAFC");
            string bgSec = GetActiveThemeHex("BgInput", _isDarkTheme ? "#2E3440" : "#F1F5F9");
            string bdCard = GetActiveThemeHex("BorderStrong", _isDarkTheme ? "#3F4756" : "#CBD5E1");
            string fgPri = GetActiveThemeHex("FgPrimary", _isDarkTheme ? "#F8FAFC" : "#0F172A");
            string fgMut = GetActiveThemeHex("FgMuted", _isDarkTheme ? "#94A3B8" : "#64748B");
            string bgAmber = GetActiveThemeHex("BgKpiAmber", _isDarkTheme ? "#332714" : "#FFFBEB");
            string bdAmber = GetActiveThemeHex("BdKpiAmber", _isDarkTheme ? "#92671D" : "#FCD34D");
            string fgAmber = GetActiveThemeHex("FgKpiAmber", _isDarkTheme ? "#FDE68A" : "#B45309");
            string bgBlue = GetActiveThemeHex("BgKpiBlue", _isDarkTheme ? "#17273A" : "#EFF6FF");
            string bdBlue = GetActiveThemeHex("BdKpiBlue", _isDarkTheme ? "#2D5B8E" : "#93C5FD");
            string fgBlue = GetActiveThemeHex("FgKpiBlue", _isDarkTheme ? "#60CDFF" : "#1D4ED8");

            string destSafe = (info.DestPath ?? "").TrimEnd('\\', '/');
            int lastSep = destSafe.LastIndexOfAny(new char[] { '\\', '/' });
            string fName = lastSep >= 0 ? destSafe.Substring(lastSep + 1) : destSafe;
            bool sameSize = (info.SourceSize == info.DestSize);
            bool sameDate = (info.SourceModified > DateTime.MinValue && info.DestModified > DateTime.MinValue &&
                             Math.Abs((info.SourceModified - info.DestModified).TotalSeconds) < 3.0);
            string diffBadge = (sameSize && sameDate)
                ? (isEn ? "Same size & same modification date" : "Même taille et même date de modification")
                : (sameSize
                    ? (isEn ? "Same size, different modification date" : "Même taille, date de modification différente")
                    : (isEn ? "Different file size" : "Taille de fichier différente"));

            string winTitle = info.IsRestoreOperation
                ? (isEn ? "TreeGauge 1.0.0 — File Already Exists at Restore Target" : "TreeGauge 1.0.0 — Fichier déjà existant à destination (Restauration)")
                : (isEn ? "TreeGauge 1.0.0 — File Already Exists in Archive" : "TreeGauge 1.0.0 — Fichier déjà existant à destination (Archivage)");

            string srcModStr = info.SourceModified > DateTime.MinValue ? info.SourceModified.ToString("yyyy-MM-dd HH:mm:ss") : "—";
            string dstModStr = info.DestModified > DateTime.MinValue ? info.DestModified.ToString("yyyy-MM-dd HH:mm:ss") : "—";

            string xaml =
"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
"Title=\"" + XmlEsc(winTitle) + "\" Width=\"680\" SizeToContent=\"Height\" ResizeMode=\"NoResize\" WindowStartupLocation=\"CenterOwner\" ShowInTaskbar=\"False\" Background=\"" + bgApp + "\" Foreground=\"" + fgPri + "\" FontFamily=\"Segoe UI\">" +
"<Window.Resources>" + BuildWizardButtonStyleXaml(_isDarkTheme) + "</Window.Resources>" +
"<StackPanel Margin=\"18\">" +

"<Border Background=\"" + bgAmber + "\" BorderBrush=\"" + bdAmber + "\" BorderThickness=\"4,1,1,1\" CornerRadius=\"8\" Padding=\"13,10\" Margin=\"0,0,0,12\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc((isEn ? "File already exists at destination: " : "Un fichier du même nom existe déjà à destination : ") + fName) + "\" FontSize=\"14\" FontWeight=\"Bold\" Foreground=\"" + fgAmber + "\" TextWrapping=\"Wrap\"/>" +
"<TextBlock Text=\"" + XmlEsc(diffBadge) + "\" FontSize=\"11.8\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" Margin=\"0,4,0,0\"/>" +
"</StackPanel></Border>" +

"<UniformGrid Columns=\"2\" Margin=\"0,0,0,12\">" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"1.5\" CornerRadius=\"8\" Padding=\"12,10\" Margin=\"0,0,6,0\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(info.IsRestoreOperation ? (isEn ? "ARCHIVED FILE (TO RESTORE)" : "FICHIER D'ARCHIVE (À RESTAURER)") : (isEn ? "SOURCE FILE (TO ARCHIVE)" : "FICHIER SOURCE (À COPIER)")) + "\" FontSize=\"10.8\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\" Margin=\"0,0,0,5\"/>" +
"<TextBlock Text=\"" + XmlEsc((isEn ? "Size: " : "Taille : ") + FormatSize(info.SourceSize) + " (" + info.SourceSize.ToString("N0") + (isEn ? " B)" : " o)")) + "\" FontSize=\"12\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\"/>" +
"<TextBlock Text=\"" + XmlEsc((isEn ? "Modified: " : "Modifié : ") + srcModStr) + "\" FontSize=\"11.5\" Foreground=\"" + fgMut + "\" Margin=\"0,2,0,6\"/>" +
"<TextBlock Text=\"" + XmlEsc(info.SourcePath ?? "") + "\" FontFamily=\"Consolas\" FontSize=\"10.5\" Foreground=\"" + fgMut + "\" TextWrapping=\"Wrap\"/>" +
"</StackPanel></Border>" +

"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1.5\" CornerRadius=\"8\" Padding=\"12,10\" Margin=\"6,0,0,0\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "EXISTING FILE AT DESTINATION" : "FICHIER DÉJÀ PRÉSENT À DESTINATION") + "\" FontSize=\"10.8\" FontWeight=\"Bold\" Foreground=\"" + fgAmber + "\" Margin=\"0,0,0,5\"/>" +
"<TextBlock Text=\"" + XmlEsc((isEn ? "Size: " : "Taille : ") + FormatSize(info.DestSize) + " (" + info.DestSize.ToString("N0") + (isEn ? " B)" : " o)")) + "\" FontSize=\"12\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\"/>" +
"<TextBlock Text=\"" + XmlEsc((isEn ? "Modified: " : "Modifié : ") + dstModStr) + "\" FontSize=\"11.5\" Foreground=\"" + fgMut + "\" Margin=\"0,2,0,6\"/>" +
"<TextBlock Text=\"" + XmlEsc(info.DestPath ?? "") + "\" FontFamily=\"Consolas\" FontSize=\"10.5\" Foreground=\"" + fgMut + "\" TextWrapping=\"Wrap\"/>" +
"</StackPanel></Border>" +
"</UniformGrid>" +

"<Border Background=\"" + bgHdr + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"7\" Padding=\"12,9\" Margin=\"0,0,0,14\">" +
"<CheckBox x:Name=\"ChkConflictApplyAll\" IsChecked=\"False\" FontSize=\"12.2\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" Content=\"" + XmlEsc(isEn ? "Apply this action to all remaining conflicting files" : "Appliquer cette action à tous les fichiers existants suivants") + "\"/>" +
"</Border>" +

"<DockPanel>" +
"<Button x:Name=\"BtnConfCancel\" DockPanel.Dock=\"Left\" Height=\"34\" Padding=\"14,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" Content=\"" + XmlEsc(isEn ? "Cancel operation" : "Annuler l'opération") + "\"/>" +
"<StackPanel Orientation=\"Horizontal\" DockPanel.Dock=\"Right\">" +
"<Button x:Name=\"BtnConfOverwrite\" Height=\"34\" Padding=\"16,0\" Margin=\"0,0,8,0\" Background=\"#D97706\" Foreground=\"#FFFFFF\" BorderBrush=\"#B45309\" FontWeight=\"Bold\" Content=\"" + XmlEsc(isEn ? "Overwrite existing" : "Écraser le fichier") + "\"/>" +
"<Button x:Name=\"BtnConfSkip\" Height=\"34\" Padding=\"18,0\" Background=\"#2563EB\" Foreground=\"#FFFFFF\" BorderBrush=\"#1D4ED8\" FontWeight=\"Bold\" IsDefault=\"True\" Content=\"" + XmlEsc(isEn ? "Skip (Keep existing)" : "Ignorer (Conserver l'existant)") + "\"/>" +
"</StackPanel>" +
"</DockPanel>" +
"</StackPanel></Window>";

            var dlg = Program.LoadXamlWindow(xaml);
            ApplyUiFontScaleToWindow(dlg);
            if (ownerWin != null && ownerWin.IsVisible) dlg.Owner = ownerWin;
            dlg.SourceInitialized += delegate { try { IntPtr h = new WindowInteropHelper(dlg).Handle; if (h != IntPtr.Zero) ThemeHelper.SetTitleBarDarkMode(h, _isDarkTheme); } catch { } };

            var chkAll = dlg.FindName("ChkConflictApplyAll") as CheckBox;
            var btnSkip = dlg.FindName("BtnConfSkip") as Button;
            var btnOvw = dlg.FindName("BtnConfOverwrite") as Button;
            var btnCan = dlg.FindName("BtnConfCancel") as Button;

            FileConflictChoice chosen = FileConflictChoice.Skip;
            if (btnSkip != null) btnSkip.Click += delegate
            {
                chosen = (chkAll != null && chkAll.IsChecked == true) ? FileConflictChoice.SkipAll : FileConflictChoice.Skip;
                dlg.DialogResult = true; dlg.Close();
            };
            if (btnOvw != null) btnOvw.Click += delegate
            {
                chosen = (chkAll != null && chkAll.IsChecked == true) ? FileConflictChoice.OverwriteAll : FileConflictChoice.Overwrite;
                dlg.DialogResult = true; dlg.Close();
            };
            if (btnCan != null) btnCan.Click += delegate
            {
                chosen = FileConflictChoice.Cancel;
                dlg.DialogResult = false; dlg.Close();
            };

            dlg.ShowDialog();
            return chosen;
        }

        /// <summary>
        /// Boîte de dialogue pré-copie lorsque des chemins longs (> 240 / > 255 car.) sont détectés
        /// vers le dossier de destination sélectionné : affiche les dossiers impactés, ouvre le rapport
        /// CSV / HTML généré et propose 3 actions concrètes (Annuler & corriger, Exclure > 255 car., Copier via Win32).
        /// </summary>
        internal LongPathPreFlightChoice ShowLongPathPreFlightDialog(LongPathPreFlightResult analysis, int remainingSafeFilesCount, Window ownerWin)
        {
            if (analysis == null) return LongPathPreFlightChoice.CopyAnywayWithWin32LongPath;
            bool isEn = (_uiLanguage == "en");
            string bgApp = GetActiveThemeHex("BgApp", _isDarkTheme ? "#1B1E24" : "#F3F6FA");
            string bgCard = GetActiveThemeHex("BgSurface", _isDarkTheme ? "#252932" : "#FFFFFF");
            string bgHdr = GetActiveThemeHex("BgHeader", _isDarkTheme ? "#20242C" : "#F8FAFC");
            string bgSec = GetActiveThemeHex("BgInput", _isDarkTheme ? "#2E3440" : "#F1F5F9");
            string bdCard = GetActiveThemeHex("BorderStrong", _isDarkTheme ? "#3F4756" : "#CBD5E1");
            string fgPri = GetActiveThemeHex("FgPrimary", _isDarkTheme ? "#F8FAFC" : "#0F172A");
            string fgMut = GetActiveThemeHex("FgMuted", _isDarkTheme ? "#94A3B8" : "#64748B");
            string bgAmber = GetActiveThemeHex("BgKpiAmber", _isDarkTheme ? "#332714" : "#FFFBEB");
            string bdAmber = GetActiveThemeHex("BdKpiAmber", _isDarkTheme ? "#92671D" : "#FCD34D");
            string fgAmber = GetActiveThemeHex("FgKpiAmber", _isDarkTheme ? "#FDE68A" : "#B45309");
            string bgRed = _isDarkTheme ? "#331A1D" : "#FEF2F2";
            string bdRed = _isDarkTheme ? "#8F323B" : "#FCA5A5";
            string fgRed = _isDarkTheme ? "#FCA5A5" : "#B91C1C";
            string bgBlue = GetActiveThemeHex("BgKpiBlue", _isDarkTheme ? "#17273A" : "#EFF6FF");
            string bdBlue = GetActiveThemeHex("BdKpiBlue", _isDarkTheme ? "#2D5B8E" : "#93C5FD");
            string fgBlue = GetActiveThemeHex("FgKpiBlue", _isDarkTheme ? "#60CDFF" : "#1D4ED8");
            string bgGridRow = _isDarkTheme ? "#20242C" : "#FFFFFF";
            string bgGridAlt = _isDarkTheme ? "#262B35" : "#F8FAFC";

            bool hasCrit = analysis.CriticalCount > 0;
            string hdrBg = hasCrit ? bgRed : bgAmber;
            string hdrBd = hasCrit ? bdRed : bdAmber;
            string hdrFg = hasCrit ? fgRed : fgAmber;

            string winTitle = isEn
                ? "TreeGauge 1.0.0 — Pre-Archiving Long-Path Analysis & Action Required"
                : "TreeGauge 1.0.0 — Analyse des chemins longs avant copie : choisissez une action";

            string hdrHeadline = hasCrit
                ? (isEn
                    ? ("Long paths detected toward destination: " + analysis.CriticalCount.ToString("N0") + " file(s) exceed 255 characters (max " + analysis.MaxProjectedLength + " chars) across " + analysis.ImpactedFoldersCount.ToString("N0") + " folder(s).")
                    : ("Chemins longs détectés vers la destination choisie : " + analysis.CriticalCount.ToString("N0") + " fichier(s) dépassent 255 caractères (max " + analysis.MaxProjectedLength + " car.) dans " + analysis.ImpactedFoldersCount.ToString("N0") + " dossier(s)."))
                : (isEn
                    ? ("Paths close to Windows 255-char limit: " + analysis.WarningCount.ToString("N0") + " file(s) reach 241–255 characters (max " + analysis.MaxProjectedLength + " chars).")
                    : ("Chemins proches de la limite Windows (255 car.) : " + analysis.WarningCount.ToString("N0") + " fichier(s) atteignent 241–255 caractères (max " + analysis.MaxProjectedLength + " car.)."));

            string tipVis = "Visible";
            string tipTxt = (analysis.DestShorteningPotentialChars >= 10
                ? (isEn
                    ? ("Short destination tip: choosing an ultra-short root (e.g. D:\\A) immediately saves ~" + analysis.DestShorteningPotentialChars + " chars on every file. ")
                    : ("Astuce destination courte : choisir une racine ultra-courte (ex. D:\\A) fait gagner ~" + analysis.DestShorteningPotentialChars + " car. par fichier. "))
                : "") +
                (isEn
                    ? "Network & long-path tool advice: TreeGauge copies natively using Win32 extended paths (\\\\?\\). For any subsequent network share transfer (SMB/NAS), use robocopy (/E /COPY:DAT /R:2 /W:2) rather than Windows Explorer."
                    : "Outil adapté aux copies réseau & chemins longs : TreeGauge copie nativement via le préfixe étendu Win32 (\\\\?\\). Pour tout transfert réseau ultérieur (SMB/NAS), privilégiez robocopy (/E /COPY:DAT /R:2 /W:2) plutôt que l'Explorateur Windows.");

            string srcWarnTxt = isEn
                ? ("Warning: Even though Win32 (\\\\?\\) and robocopy copy long paths without error, it remains strongly advisable to review and shorten overly long original source paths (" + analysis.SourceCriticalCount.ToString("N0") + " file(s) already > 255 chars at source) BEFORE copying into the temporary archive folder (for Windows Explorer, Office, Azure Storage and future restore compatibility).")
                : ("Avertissement : Même si le moteur Win32 (\\\\?\\) et robocopy copient les chemins longs sans erreur, il reste vivement souhaitable de vérifier et raccourcir les chemins d'origine trop longs (" + analysis.SourceCriticalCount.ToString("N0") + " fichier(s) déjà > 255 car. à la source) AVANT la copie dans le dossier temporaire d'archive (compatibilité Explorateur Windows, Office, Azure Storage et restaurations futures).");

            bool canExclude = (analysis.CriticalCount > 0 && remainingSafeFilesCount > 0);
            string exclLabel = isEn
                ? ("Exclude > 255 chars (" + analysis.CriticalCount.ToString("N0") + ") & Copy " + remainingSafeFilesCount.ToString("N0") + " Safe File(s)")
                : ("Exclure les > 255 car. (" + analysis.CriticalCount.ToString("N0") + ") et copier les " + remainingSafeFilesCount.ToString("N0") + " autres");

            string xaml =
"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
"Title=\"" + XmlEsc(winTitle) + "\" Width=\"920\" Height=\"650\" MinWidth=\"760\" MinHeight=\"520\" WindowStartupLocation=\"CenterOwner\" ShowInTaskbar=\"False\" Background=\"" + bgApp + "\" Foreground=\"" + fgPri + "\" FontFamily=\"Segoe UI\">" +
"<Window.Resources>" + BuildWizardButtonStyleXaml(_isDarkTheme) + "</Window.Resources>" +
"<DockPanel Margin=\"16\">" +

"<StackPanel DockPanel.Dock=\"Top\" Margin=\"0,0,0,10\">" +
"<Border Background=\"" + hdrBg + "\" BorderBrush=\"" + hdrBd + "\" BorderThickness=\"4,1,1,1\" CornerRadius=\"8\" Padding=\"14,10\" Margin=\"0,0,0,8\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(hdrHeadline) + "\" FontSize=\"14\" FontWeight=\"Bold\" Foreground=\"" + hdrFg + "\" TextWrapping=\"Wrap\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn
    ? "The detailed Long-Path Analysis report (CSV + HTML) has been automatically generated in your destination folder so you can review every affected folder and file."
    : "Le rapport détaillé des chemins longs (CSV + HTML) a été généré automatiquement dans votre dossier de destination afin de consulter chaque dossier et fichier concerné.") + "\" FontSize=\"11.8\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\" Margin=\"0,4,0,0\"/>" +
"</StackPanel></Border>" +

"<Border Visibility=\"" + tipVis + "\" Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"4,1,1,1\" CornerRadius=\"7\" Padding=\"11,8\" Margin=\"0,0,0,7\">" +
"<TextBlock Text=\"" + XmlEsc(tipTxt) + "\" FontSize=\"11.4\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\"/>" +
"</Border>" +

"<Border Background=\"" + bgAmber + "\" BorderBrush=\"" + bdAmber + "\" BorderThickness=\"4,1,1,1\" CornerRadius=\"7\" Padding=\"11,8\" Margin=\"0,0,0,8\">" +
"<TextBlock Text=\"" + XmlEsc(srcWarnTxt) + "\" FontSize=\"11.4\" FontWeight=\"Bold\" Foreground=\"" + fgAmber + "\" TextWrapping=\"Wrap\"/>" +
"</Border>" +

"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"10,8\">" +
"<WrapPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\">" +
"<Button x:Name=\"BtnLpOpenHtml\" Height=\"30\" Padding=\"13,0\" Margin=\"0,2,8,2\" Background=\"#0284C7\" Foreground=\"#FFFFFF\" BorderBrush=\"#0369A1\" FontWeight=\"Bold\" Content=\"" + XmlEsc(isEn ? "Open Long-Path HTML Report" : "Ouvrir le rapport HTML") + "\"/>" +
"<Button x:Name=\"BtnLpOpenCsv\" Height=\"30\" Padding=\"13,0\" Margin=\"0,2,8,2\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" Content=\"" + XmlEsc(isEn ? "Open Long-Path CSV" : "Ouvrir le fichier CSV") + "\"/>" +
"<Button x:Name=\"BtnLpOpenFolder\" Height=\"30\" Padding=\"13,0\" Margin=\"0,2,0,2\" Background=\"" + bgSec + "\" Foreground=\"" + fgBlue + "\" BorderBrush=\"" + bdBlue + "\" FontWeight=\"SemiBold\" IsEnabled=\"False\" Content=\"" + XmlEsc(isEn ? "Open Selected Source Folder in Explorer" : "Ouvrir le dossier source sélectionné dans l'Explorateur") + "\"/>" +
"</WrapPanel></Border>" +
"</StackPanel>" +

"<Border DockPanel.Dock=\"Bottom\" Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,10\" Margin=\"0,10,0,0\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Choose the action to perform for these long paths:" : "Quelle action souhaitez-vous effectuer pour ces fichiers et dossiers ?") + "\" FontSize=\"12.2\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,8\"/>" +
"<WrapPanel Orientation=\"Horizontal\" HorizontalAlignment=\"Right\">" +
"<Button x:Name=\"BtnLpCopyWin32\" Height=\"34\" Padding=\"14,0\" Margin=\"0,2,8,2\" Background=\"#D97706\" Foreground=\"#FFFFFF\" BorderBrush=\"#B45309\" FontWeight=\"Bold\" Content=\"" + XmlEsc(isEn ? "Copy with Win32 \\\\?\\ Engine (Long-Path Safe)" : "Copier via moteur Win32 \\\\?\\ (chemins longs)") + "\"/>" +
"<Button x:Name=\"BtnLpExclude\" Height=\"34\" Padding=\"14,0\" Margin=\"0,2,8,2\" Background=\"#059669\" Foreground=\"#FFFFFF\" BorderBrush=\"#047857\" FontWeight=\"Bold\" IsEnabled=\"" + (canExclude ? "True" : "False") + "\" Content=\"" + XmlEsc(exclLabel) + "\"/>" +
"<Button x:Name=\"BtnLpCancel\" Height=\"34\" Padding=\"16,0\" Margin=\"0,2,0,2\" Background=\"#2563EB\" Foreground=\"#FFFFFF\" BorderBrush=\"#1D4ED8\" FontWeight=\"Bold\" IsDefault=\"True\" Content=\"" + XmlEsc(isEn ? "Cancel & Shorten First (Recommended)" : "Annuler & corriger avant copie (Recommandé)") + "\"/>" +
"</WrapPanel>" +
"</StackPanel></Border>" +

"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"8\"><DockPanel>" +
"<TextBlock DockPanel.Dock=\"Top\" Text=\"" + XmlEsc(isEn ? "Priority folders causing long paths (select a folder and click Open in Explorer to rename/shorten it):" : "Dossiers prioritaires à l'origine des chemins longs (sélectionnez un dossier puis ouvrez-le dans l'Explorateur pour le raccourcir) :") + "\" FontSize=\"11.8\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"2,0,0,6\"/>" +
"<DataGrid x:Name=\"LpFoldersGrid\" AutoGenerateColumns=\"False\" IsReadOnly=\"True\" SelectionMode=\"Single\" HeadersVisibility=\"Column\" GridLinesVisibility=\"Horizontal\" RowHeight=\"26\" HorizontalScrollBarVisibility=\"Auto\" VerticalScrollBarVisibility=\"Auto\" Background=\"" + bgGridRow + "\" RowBackground=\"" + bgGridRow + "\" AlternatingRowBackground=\"" + bgGridAlt + "\" Foreground=\"" + fgPri + "\" BorderThickness=\"1\" BorderBrush=\"" + bdCard + "\">" +
"<DataGrid.Columns>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Crit > 255" : "Crit. > 255") + "\" Binding=\"{Binding CriticalFilesCount}\" Width=\"72\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Src Max" : "Orig. max") + "\" Binding=\"{Binding MaxSourceDisplay}\" Width=\"76\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Arch Max" : "Cible max") + "\" Binding=\"{Binding MaxLenDisplay}\" Width=\"78\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Excess" : "Excédent") + "\" Binding=\"{Binding ExcessDisplay}\" Width=\"68\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Source Folder" : "Dossier source") + "\" Binding=\"{Binding SourceFolder}\" Width=\"240\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Length Breakdown (Folder + File + Prefix)" : "Décomposition (Dossier + Fichier + Préfixe)") + "\" Binding=\"{Binding BreakdownDisplay}\" Width=\"290\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Recommended Action" : "Action recommandée") + "\" Binding=\"{Binding RecommendedAction}\" Width=\"250\"/>" +
"</DataGrid.Columns></DataGrid>" +
"</DockPanel></Border>" +
"</DockPanel></Window>";

            var dlg = Program.LoadXamlWindow(xaml);
            ApplyUiFontScaleToWindow(dlg);
            if (ownerWin != null && ownerWin.IsVisible) dlg.Owner = ownerWin;
            dlg.SourceInitialized += delegate { try { IntPtr h = new WindowInteropHelper(dlg).Handle; if (h != IntPtr.Zero) ThemeHelper.SetTitleBarDarkMode(h, _isDarkTheme); } catch { } };

            var grid = dlg.FindName("LpFoldersGrid") as DataGrid;
            var btnHtml = dlg.FindName("BtnLpOpenHtml") as Button;
            var btnCsv = dlg.FindName("BtnLpOpenCsv") as Button;
            var btnOpenDir = dlg.FindName("BtnLpOpenFolder") as Button;
            var btnCancel = dlg.FindName("BtnLpCancel") as Button;
            var btnExcl = dlg.FindName("BtnLpExclude") as Button;
            var btnWin32 = dlg.FindName("BtnLpCopyWin32") as Button;

            if (grid != null)
            {
                grid.ItemsSource = analysis.ImpactedFolders;
                if (analysis.ImpactedFolders.Count > 0) grid.SelectedIndex = 0;
                grid.SelectionChanged += delegate
                {
                    var sel = grid.SelectedItem as LongPathFolderRiskItem;
                    if (btnOpenDir != null) btnOpenDir.IsEnabled = (sel != null && !string.IsNullOrWhiteSpace(sel.SourceFolder) && Directory.Exists(sel.SourceFolder));
                };
                if (btnOpenDir != null && analysis.ImpactedFolders.Count > 0)
                    btnOpenDir.IsEnabled = !string.IsNullOrWhiteSpace(analysis.ImpactedFolders[0].SourceFolder) && Directory.Exists(analysis.ImpactedFolders[0].SourceFolder);
            }

            if (btnHtml != null) btnHtml.Click += delegate { if (!string.IsNullOrWhiteSpace(analysis.HtmlPath) && File.Exists(analysis.HtmlPath)) ShellHelper.OpenInExplorer(analysis.HtmlPath, false); };
            if (btnCsv != null) btnCsv.Click += delegate { if (!string.IsNullOrWhiteSpace(analysis.CsvPath) && File.Exists(analysis.CsvPath)) ShellHelper.OpenInExplorer(analysis.CsvPath, false); };
            if (btnOpenDir != null) btnOpenDir.Click += delegate
            {
                var sel = grid != null ? grid.SelectedItem as LongPathFolderRiskItem : null;
                if (sel != null && !string.IsNullOrWhiteSpace(sel.SourceFolder) && Directory.Exists(sel.SourceFolder))
                    ShellHelper.OpenInExplorer(sel.SourceFolder, true);
            };

            LongPathPreFlightChoice chosen = LongPathPreFlightChoice.CancelToShorten;
            if (btnCancel != null) btnCancel.Click += delegate { chosen = LongPathPreFlightChoice.CancelToShorten; dlg.DialogResult = false; dlg.Close(); };
            if (btnExcl != null) btnExcl.Click += delegate { chosen = LongPathPreFlightChoice.ExcludeLongPathsAndCopy; dlg.DialogResult = true; dlg.Close(); };
            if (btnWin32 != null) btnWin32.Click += delegate { chosen = LongPathPreFlightChoice.CopyAnywayWithWin32LongPath; dlg.DialogResult = true; dlg.Close(); };

            dlg.ShowDialog();
            return chosen;
        }

        /// <summary>
        /// Fenêtre dédiée : Restauration d'une archive miroir depuis son fichier manifeste CSV par COPIE UNIQUEMENT.
        /// Crée le dossier racine A dans la destination pour conserver une arborescence strictement identique.
        /// L'archive d'origine n'est jamais modifiée, déplacée ni supprimée.
        /// </summary>
        internal void ShowMirrorCopyOnlyRestoreDialog(string initialArchiveRoot, string initialRestoreTarget, Window ownerWin)
        {
            bool isEn = (_uiLanguage == "en");
            string bgApp = _isDarkTheme ? "#1B1E24" : "#F3F6FA";
            string bgCard = _isDarkTheme ? "#242830" : "#FFFFFF";
            string bgInp = _isDarkTheme ? "#1E222A" : "#FFFFFF";
            string bgSec = _isDarkTheme ? "#2E3440" : "#F1F5F9";
            string fgPri = _isDarkTheme ? "#F1F5F9" : "#0F172A";
            string fgMut = _isDarkTheme ? "#94A3B8" : "#64748B";
            string bdCard = _isDarkTheme ? "#3A4252" : "#CBD5E1";
            string bgBlue = _isDarkTheme ? "#18283B" : "#EFF6FF";
            string bdBlue = _isDarkTheme ? "#2E5485" : "#93C5FD";
            string fgBlue = _isDarkTheme ? "#93C5FD" : "#1D4ED8";
            string bgGreen = _isDarkTheme ? "#162C22" : "#ECFDF5";
            string bdGreen = _isDarkTheme ? "#246B4C" : "#6EE7B7";
            string fgGreen = _isDarkTheme ? "#6EE7B7" : "#047857";

            string winTitle = isEn
                ? "TreeGauge 1.0.0 — Safe Archive Restore from CSV Manifest (Copy Only)"
                : "TreeGauge 1.0.0 — Restauration sécurisée depuis manifeste CSV (Copie uniquement)";

            string xaml =
"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
"Title=\"" + XmlEsc(winTitle) + "\" Width=\"820\" Height=\"650\" MinWidth=\"680\" MinHeight=\"540\" WindowStartupLocation=\"CenterScreen\" ShowInTaskbar=\"True\" Background=\"" + bgApp + "\" Foreground=\"" + fgPri + "\" FontFamily=\"Segoe UI\">" +
"<Window.Resources>" + BuildWizardButtonStyleXaml(_isDarkTheme) + "</Window.Resources>" +
"<DockPanel Margin=\"16\">" +

"<Border DockPanel.Dock=\"Top\" Background=\"" + bgGreen + "\" BorderBrush=\"" + bdGreen + "\" BorderThickness=\"4,1,1,1\" CornerRadius=\"8\" Padding=\"14,10\" Margin=\"0,0,0,12\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Safe Restore from CSV Manifest — COPY ONLY" : "Restauration sécurisée depuis le manifeste CSV — COPIE UNIQUEMENT") + "\" FontSize=\"14.5\" FontWeight=\"Bold\" Foreground=\"" + fgGreen + "\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Select the archive's CSV manifest file (TreeGauge_Archive_Manifest_*.csv). Folder A and its exact subfolder hierarchy are recreated by COPY ONLY — the archive is NEVER moved or deleted." : "Sélectionnez le fichier manifeste CSV de l'archive (TreeGauge_Archive_Manifest_*.csv). Le dossier racine A et son arborescence exacte sont recréés par COPIE UNIQUEMENT — l'archive n'est JAMAIS déplacée ni supprimée.") + "\" FontSize=\"11.5\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\" Margin=\"0,4,0,0\"/>" +
"</StackPanel></Border>" +

"<DockPanel DockPanel.Dock=\"Bottom\" Margin=\"0,12,0,0\">" +
"<StackPanel Orientation=\"Horizontal\" DockPanel.Dock=\"Right\">" +
"<Button x:Name=\"BtnResCancel\" Content=\"" + XmlEsc(isEn ? "Close" : "Fermer") + "\" MinWidth=\"96\" Height=\"32\" Padding=\"14,0\" Margin=\"0,0,8,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"/>" +
"<Button x:Name=\"BtnResRun\" Content=\"" + XmlEsc(isEn ? "Start Copy-Only Restore" : "Lancer la restauration (copie)") + "\" Height=\"32\" Padding=\"16,0\" Background=\"#059669\" Foreground=\"#FFFFFF\" BorderBrush=\"#047857\" FontWeight=\"Bold\" IsEnabled=\"False\"/>" +
"</StackPanel>" +
"<TextBlock x:Name=\"LblResStatus\" Text=\"\" VerticalAlignment=\"Center\" FontWeight=\"SemiBold\" Foreground=\"" + fgMut + "\" TextWrapping=\"Wrap\" Margin=\"0,0,12,0\"/>" +
"</DockPanel>" +

"<ScrollViewer VerticalScrollBarVisibility=\"Auto\"><StackPanel>" +

"<!-- ÉTAPE 1 : SÉLECTION DU MANIFESTE CSV -->" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"14,12\" Margin=\"0,0,0,10\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "1. Select Archive CSV Manifest File (TreeGauge_Archive_Manifest_*.csv)" : "1. Sélectionner le fichier manifeste CSV de l'archive (TreeGauge_Archive_Manifest_*.csv)") + "\" FontSize=\"12.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,6\"/>" +
"<Grid Margin=\"0,0,0,8\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"Auto\"/></Grid.ColumnDefinitions>" +
"<TextBox x:Name=\"TxtResManifest\" Grid.Column=\"0\" Height=\"30\" VerticalContentAlignment=\"Center\" Padding=\"8,2\" Margin=\"0,0,8,0\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\"/>" +
"<Button x:Name=\"BtnResBrowseManifest\" Grid.Column=\"1\" Content=\"" + XmlEsc(isEn ? "Choose CSV manifest..." : "Choisir le manifeste CSV...") + "\" Height=\"30\" Padding=\"12,0\" Background=\"#2563EB\" Foreground=\"#FFFFFF\" BorderBrush=\"#1D4ED8\" FontWeight=\"SemiBold\"/>" +
"</Grid>" +
"<Border x:Name=\"BrdResManifestSummary\" Visibility=\"Collapsed\" Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"1\" CornerRadius=\"6\" Padding=\"10,7\">" +
"<StackPanel>" +
"<TextBlock x:Name=\"LblResManifestTitle\" Text=\"\" FontSize=\"12\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\"/>" +
"<TextBlock x:Name=\"LblResManifestSub\" Text=\"\" FontSize=\"11.2\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\" Margin=\"0,2,0,0\"/>" +
"</StackPanel></Border>" +
"</StackPanel></Border>" +

"<!-- ÉTAPE 2 : EMPLACEMENT DE RESTAURATION (AVEC CRÉATION DU DOSSIER A) -->" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"14,12\" Margin=\"0,0,0,10\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "2. Restore Location (identical folder tree including folder A)" : "2. Emplacement de restauration (arborescence identique avec dossier A)") + "\" FontSize=\"12.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,8\"/>" +
"<RadioButton x:Name=\"RbResOrigLoc\" GroupName=\"ResLoc\" IsChecked=\"True\" Foreground=\"" + fgPri + "\" FontWeight=\"SemiBold\" Margin=\"0,0,0,6\" Content=\"" + XmlEsc(isEn ? "Restore to original location recorded in CSV manifest" : "Restaurer à l'emplacement d'origine inscrit dans le manifeste CSV") + "\"/>" +
"<RadioButton x:Name=\"RbResCustomLoc\" GroupName=\"ResLoc\" Foreground=\"" + fgPri + "\" FontWeight=\"SemiBold\" Margin=\"0,0,0,6\" Content=\"" + XmlEsc(isEn ? "Restore into another folder (folder A will be created automatically inside it):" : "Restaurer dans un autre emplacement (le dossier A y sera créé automatiquement) :") + "\"/>" +
"<Grid Margin=\"22,0,0,4\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"Auto\"/></Grid.ColumnDefinitions>" +
"<TextBox x:Name=\"TxtResTarget\" Grid.Column=\"0\" Height=\"30\" VerticalContentAlignment=\"Center\" Padding=\"8,2\" Margin=\"0,0,8,0\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" IsEnabled=\"False\"/>" +
"<Button x:Name=\"BtnResBrowseTgt\" Grid.Column=\"1\" Content=\"" + XmlEsc(isEn ? "Browse..." : "Parcourir...") + "\" Height=\"30\" Padding=\"12,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" IsEnabled=\"False\"/>" +
"</Grid>" +
"<TextBlock x:Name=\"LblResEffectiveTarget\" Text=\"\" FontFamily=\"Consolas\" FontSize=\"11\" FontWeight=\"SemiBold\" Foreground=\"" + fgBlue + "\" Margin=\"22,2,0,0\" TextTrimming=\"CharacterEllipsis\"/>" +
"</StackPanel></Border>" +

"<!-- ÉTAPE 3 : RÈGLE DE CONFLIT -->" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"14,12\" Margin=\"0,0,0,10\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "3. Existing file handling (safety rule)" : "3. Comportement si un fichier existe déjà à destination") + "\" FontSize=\"12.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,8\"/>" +
"<RadioButton x:Name=\"RbResSkipExisting\" GroupName=\"ResConflict\" IsChecked=\"True\" Foreground=\"" + fgPri + "\" FontWeight=\"SemiBold\" Margin=\"0,0,0,6\" Content=\"" + XmlEsc(isEn ? "Do NOT overwrite existing files (recommended — zero risk to living data)" : "Ne pas écraser les fichiers déjà présents (recommandé — aucun risque pour les données vivantes)") + "\"/>" +
"<RadioButton x:Name=\"RbResOverwriteDiff\" GroupName=\"ResConflict\" Foreground=\"" + fgPri + "\" Content=\"" + XmlEsc(isEn ? "Overwrite only if existing file differs (size or SHA-256 mismatch)" : "Écraser uniquement si le fichier existant est différent (taille ou SHA-256 différent)") + "\"/>" +
"</StackPanel></Border>" +

"<Border x:Name=\"PnlResProgress\" Visibility=\"Collapsed\" Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"14,10\"><StackPanel>" +
"<DockPanel Margin=\"0,0,0,6\">" +
"<TextBlock x:Name=\"LblResPct\" DockPanel.Dock=\"Right\" Text=\"0 %\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\"/>" +
"<TextBlock x:Name=\"LblResPhase\" Text=\"\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" TextTrimming=\"CharacterEllipsis\"/>" +
"</DockPanel>" +
"<ProgressBar x:Name=\"PbRes\" Minimum=\"0\" Maximum=\"100\" Value=\"0\" Height=\"10\"/>" +
"<TextBlock x:Name=\"LblResDetail\" Text=\"\" FontSize=\"11\" Foreground=\"" + fgMut + "\" Margin=\"0,5,0,0\" TextTrimming=\"CharacterEllipsis\"/>" +
"</StackPanel></Border>" +

"</StackPanel></ScrollViewer>" +
"</DockPanel></Window>";

            var dlg = Program.LoadXamlWindow(xaml);
            ApplyUiFontScaleToWindow(dlg);
            // Fenêtre non-modale indépendante (ne bloque jamais TreeGauge)
            dlg.SourceInitialized += delegate { try { IntPtr h = new WindowInteropHelper(dlg).Handle; if (h != IntPtr.Zero) ThemeHelper.SetTitleBarDarkMode(h, _isDarkTheme); } catch { } };

            var txtMan = dlg.FindName("TxtResManifest") as TextBox;
            var btnBrwMan = dlg.FindName("BtnResBrowseManifest") as Button;
            var brdManSum = dlg.FindName("BrdResManifestSummary") as UIElement;
            var lblManTitle = dlg.FindName("LblResManifestTitle") as TextBlock;
            var lblManSub = dlg.FindName("LblResManifestSub") as TextBlock;
            var rbOrigLoc = dlg.FindName("RbResOrigLoc") as RadioButton;
            var rbCustLoc = dlg.FindName("RbResCustomLoc") as RadioButton;
            var txtTgt = dlg.FindName("TxtResTarget") as TextBox;
            var btnBrwTgt = dlg.FindName("BtnResBrowseTgt") as Button;
            var lblEffTgt = dlg.FindName("LblResEffectiveTarget") as TextBlock;
            var rbOverwrite = dlg.FindName("RbResOverwriteDiff") as RadioButton;
            var pnlProg = dlg.FindName("PnlResProgress") as UIElement;
            var pb = dlg.FindName("PbRes") as ProgressBar;
            var lblPct = dlg.FindName("LblResPct") as TextBlock;
            var lblPhase = dlg.FindName("LblResPhase") as TextBlock;
            var lblDet = dlg.FindName("LblResDetail") as TextBlock;
            var lblSt = dlg.FindName("LblResStatus") as TextBlock;
            var btnRun = dlg.FindName("BtnResRun") as Button;
            var btnCancel = dlg.FindName("BtnResCancel") as Button;

            ManifestRestorePlan loadedPlan = null;

            Action updateEffectiveTargetUi = delegate
            {
                bool custom = (rbCustLoc != null && rbCustLoc.IsChecked == true);
                if (txtTgt != null) txtTgt.IsEnabled = custom;
                if (btnBrwTgt != null) btnBrwTgt.IsEnabled = custom;
                if (lblEffTgt == null) return;
                if (loadedPlan == null) { lblEffTgt.Text = ""; return; }
                if (!custom)
                {
                    lblEffTgt.Text = (isEn ? "Restored folder: " : "Dossier restauré : ") + loadedPlan.CommonOriginalRoot;
                }
                else
                {
                    string rawTgt = txtTgt != null ? (txtTgt.Text ?? "").Trim() : "";
                    if (string.IsNullOrWhiteSpace(rawTgt)) lblEffTgt.Text = "";
                    else
                    {
                        string eff = ArchiveActionEngine.ComputeMirrorEffectiveDestRoot(
                            !string.IsNullOrWhiteSpace(loadedPlan.CommonOriginalRoot) ? loadedPlan.CommonOriginalRoot : loadedPlan.ManifestDir,
                            rawTgt);
                        lblEffTgt.Text = (isEn ? "Restored folder created: " : "Dossier restauré créé : ") + eff;
                    }
                }
            };

            Action<string> tryLoadManifest = delegate(string csvPath)
            {
                loadedPlan = null;
                if (brdManSum != null) brdManSum.Visibility = Visibility.Collapsed;
                if (btnRun != null) btnRun.IsEnabled = false;
                if (string.IsNullOrWhiteSpace(csvPath) || !File.Exists(csvPath))
                {
                    updateEffectiveTargetUi();
                    return;
                }
                try
                {
                    loadedPlan = MirrorSafetyEngine.ParseMirrorManifestCsv(csvPath, isEn);
                    if (brdManSum != null) brdManSum.Visibility = Visibility.Visible;
                    if (lblManTitle != null) lblManTitle.Text = isEn
                        ? ("Manifest loaded — Folder \"" + loadedPlan.RootFolderName + "\" • " + loadedPlan.TotalFiles.ToString("N0") + " file(s) • " + FormatSize(loadedPlan.TotalBytes))
                        : ("Manifeste chargé — Dossier « " + loadedPlan.RootFolderName + " » • " + loadedPlan.TotalFiles.ToString("N0") + " fichier(s) • " + FormatSize(loadedPlan.TotalBytes));
                    if (lblManSub != null) lblManSub.Text = (isEn ? "Original path: " : "Emplacement d'origine : ") + loadedPlan.CommonOriginalRoot;
                    if (btnRun != null) btnRun.IsEnabled = true;
                    if (lblSt != null) lblSt.Text = isEn ? "Manifest ready for copy-only restore." : "Manifeste prêt pour restauration par copie.";
                }
                catch (Exception ex)
                {
                    if (lblSt != null) lblSt.Text = ex.Message;
                }
                updateEffectiveTargetUi();
            };

            if (rbOrigLoc != null) rbOrigLoc.Checked += delegate { updateEffectiveTargetUi(); };
            if (rbCustLoc != null) rbCustLoc.Checked += delegate { updateEffectiveTargetUi(); };
            if (txtTgt != null) txtTgt.TextChanged += delegate { updateEffectiveTargetUi(); };

            // Pré-détection automatique du manifeste CSV le plus récent s'il existe dans le dossier d'archive courant
            if (!string.IsNullOrWhiteSpace(initialArchiveRoot) && Directory.Exists(initialArchiveRoot))
            {
                try
                {
                    string latestCsv = Directory.GetFiles(initialArchiveRoot, "TreeGauge_Archive_Manifest_*.csv")
                        .OrderByDescending(f => File.GetLastWriteTimeUtc(f))
                        .FirstOrDefault();
                    if (!string.IsNullOrWhiteSpace(latestCsv) && txtMan != null)
                    {
                        txtMan.Text = latestCsv;
                        tryLoadManifest(latestCsv);
                    }
                }
                catch { }
            }
            if (txtTgt != null && !string.IsNullOrWhiteSpace(initialRestoreTarget))
                txtTgt.Text = initialRestoreTarget;

            if (btnBrwMan != null) btnBrwMan.Click += delegate
            {
                var ofd = new Microsoft.Win32.OpenFileDialog
                {
                    Title = isEn ? "Select TreeGauge Archive CSV Manifest" : "Sélectionner le fichier manifeste CSV TreeGauge",
                    Filter = isEn
                        ? "TreeGauge CSV Manifest (*.csv)|*.csv|All files (*.*)|*.*"
                        : "Manifeste CSV TreeGauge (*.csv)|*.csv|Tous les fichiers (*.*)|*.*",
                    CheckFileExists = true
                };
                if (!string.IsNullOrWhiteSpace(initialArchiveRoot) && Directory.Exists(initialArchiveRoot))
                    ofd.InitialDirectory = initialArchiveRoot;
                if (ofd.ShowDialog(dlg) == true && txtMan != null)
                {
                    txtMan.Text = ofd.FileName;
                    tryLoadManifest(ofd.FileName);
                }
            };
            if (txtMan != null) txtMan.LostFocus += delegate { tryLoadManifest((txtMan.Text ?? "").Trim()); };

            if (btnBrwTgt != null) btnBrwTgt.Click += delegate
            {
                string p = PickModernFolder(dlg, isEn ? "Select restore destination folder (Windows Explorer)" : "Sélectionner l'emplacement de restauration (Explorateur Windows)", txtTgt != null ? txtTgt.Text : "");
                if (!string.IsNullOrWhiteSpace(p) && txtTgt != null) txtTgt.Text = p;
            };

            MirrorRestoreJob activeJob = null;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            var sw = new Stopwatch();

            timer.Tick += delegate
            {
                if (activeJob == null) { timer.Stop(); return; }
                double pct = activeJob.ProgressPercent;
                if (pb != null) pb.Value = pct;
                if (lblPct != null) lblPct.Text = string.Format("{0:0} %", Math.Floor(pct));
                if (lblPhase != null) lblPhase.Text = activeJob.PhaseLabel ?? "";
                if (lblDet != null) lblDet.Text = activeJob.ProcessedFiles.ToString("N0") + " / " + activeJob.TotalFiles.ToString("N0") + " • " + FormatSize(activeJob.ProcessedBytes) + " / " + FormatSize(activeJob.TotalBytes) + " • " + (activeJob.CurrentFile ?? "");

                if (!activeJob.TaskHandle.IsCompleted) return;
                timer.Stop();
                sw.Stop();
                var finishedJob = activeJob;
                activeJob = null;
                if (btnRun != null) btnRun.IsEnabled = (loadedPlan != null);
                if (btnCancel != null) btnCancel.Content = isEn ? "Close" : "Fermer";

                try
                {
                    var res = finishedJob.TaskHandle.GetAwaiter().GetResult();
                    WriteDeleteAuditEntry(res.TargetRoot, res.RestoredBytes, true, "RestaurationManifesteCopie", "Archivage", "Restored=" + res.RestoredCount + ";Skipped=" + res.SkippedExistingCount + ";Errors=" + res.ErrorCount);
                    string summary = isEn
                        ? ("Copy-only restore finished in " + sw.Elapsed.ToString(@"mm\:ss") + "\n\n" +
                           "• Restored root folder: " + res.TargetRoot + "\n" +
                           "• Files restored (copied): " + res.RestoredCount.ToString("N0") + " (" + FormatSize(res.RestoredBytes) + ")\n" +
                           "• Existing files skipped: " + res.SkippedExistingCount.ToString("N0") + "\n" +
                           "• Errors: " + res.ErrorCount.ToString("N0") + "\n\n" +
                           "The archive folder remains 100% untouched.")
                        : ("Restauration par copie terminée en " + sw.Elapsed.ToString(@"mm\:ss") + "\n\n" +
                           "• Dossier restauré : " + res.TargetRoot + "\n" +
                           "• Fichiers restaurés (copiés) : " + res.RestoredCount.ToString("N0") + " (" + FormatSize(res.RestoredBytes) + ")\n" +
                           "• Fichiers déjà présents ignorés : " + res.SkippedExistingCount.ToString("N0") + "\n" +
                           "• Erreurs : " + res.ErrorCount.ToString("N0") + "\n\n" +
                           "Le dossier d'archive est resté 100 % intact.");
                    if (res.Errors.Count > 0)
                        summary += "\n\n" + string.Join("\n", res.Errors.Take(8).ToArray());
                    if (lblSt != null) lblSt.Text = isEn
                        ? (res.RestoredCount.ToString("N0") + " restored, " + res.SkippedExistingCount.ToString("N0") + " skipped, " + res.ErrorCount + " error(s).")
                        : (res.RestoredCount.ToString("N0") + " restauré(s), " + res.SkippedExistingCount.ToString("N0") + " ignoré(s), " + res.ErrorCount + " erreur(s).");
                    MessageBox.Show(summary, winTitle, MessageBoxButton.OK, res.ErrorCount > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    if (lblSt != null) lblSt.Text = ex.Message;
                    MessageBox.Show(ex.Message, winTitle, MessageBoxButton.OK, MessageBoxImage.Error);
                }
            };

            if (btnRun != null) btnRun.Click += delegate
            {
                if (loadedPlan == null)
                {
                    tryLoadManifest(txtMan != null ? (txtMan.Text ?? "").Trim() : "");
                    if (loadedPlan == null)
                    {
                        if (lblSt != null) lblSt.Text = isEn ? "Select a valid TreeGauge CSV manifest first." : "Sélectionnez d'abord un fichier manifeste CSV TreeGauge valide.";
                        return;
                    }
                }
                bool restoreToOrig = (rbOrigLoc == null || rbOrigLoc.IsChecked == true);
                string customDir = txtTgt != null ? (txtTgt.Text ?? "").Trim() : "";
                if (!restoreToOrig && string.IsNullOrWhiteSpace(customDir))
                {
                    if (lblSt != null) lblSt.Text = isEn ? "Choose a restore destination folder." : "Choisissez un emplacement de restauration.";
                    return;
                }
                bool ovw = (rbOverwrite != null && rbOverwrite.IsChecked == true);
                if (pnlProg != null) pnlProg.Visibility = Visibility.Visible;
                if (pb != null) pb.Value = 0;
                if (btnRun != null) btnRun.IsEnabled = false;
                if (btnCancel != null) btnCancel.Content = isEn ? "Stop" : "Arrêter";
                if (lblSt != null) lblSt.Text = isEn ? "Copy-only restore in progress..." : "Restauration par copie en cours...";

                sw.Restart();
                activeJob = MirrorSafetyEngine.StartCopyOnlyRestoreFromManifest(loadedPlan, customDir, restoreToOrig, ovw, isEn);
                timer.Start();
            };

            if (btnCancel != null) btnCancel.Click += delegate
            {
                if (activeJob != null) { activeJob.Cancel(); return; }
                dlg.Close();
            };
            dlg.Closing += delegate { if (activeJob != null) activeJob.Cancel(); timer.Stop(); };

            dlg.Show();
        }

        /// <summary>
        /// Fenêtre dédiée : Vérification stricte SHA-256 à partir du dossier de niveau 1
        /// (y compris si le dossier de niveau 1 destination porte un nom différent de la source),
        /// puis suppression MANUELLE optionnelle à la source uniquement si 100 % strictement identiques (0 anomalie).
        /// </summary>
        internal void ShowMirrorVerifyAndPurgeSourceDialog(string initialSourceRoot, string initialDestRoot, Window ownerWin)
        {
            bool isEn = (_uiLanguage == "en");
            string bgApp = _isDarkTheme ? "#1B1E24" : "#F3F6FA";
            string bgCard = _isDarkTheme ? "#242830" : "#FFFFFF";
            string bgInp = _isDarkTheme ? "#1E222A" : "#FFFFFF";
            string bgSec = _isDarkTheme ? "#2E3440" : "#F1F5F9";
            string fgPri = _isDarkTheme ? "#F1F5F9" : "#0F172A";
            string fgMut = _isDarkTheme ? "#94A3B8" : "#64748B";
            string bdCard = _isDarkTheme ? "#3A4252" : "#CBD5E1";
            string bgBlue = _isDarkTheme ? "#18283B" : "#EFF6FF";
            string bdBlue = _isDarkTheme ? "#2E5485" : "#93C5FD";
            string fgBlue = _isDarkTheme ? "#93C5FD" : "#1D4ED8";
            string bgGreen = _isDarkTheme ? "#162C22" : "#ECFDF5";
            string bdGreen = _isDarkTheme ? "#246B4C" : "#6EE7B7";
            string fgGreen = _isDarkTheme ? "#6EE7B7" : "#047857";
            string bgRed = _isDarkTheme ? "#331A1D" : "#FEF2F2";
            string bdRed = _isDarkTheme ? "#8F323B" : "#FCA5A5";
            string fgRed = _isDarkTheme ? "#FCA5A5" : "#B91C1C";
            string bgGridRow = _isDarkTheme ? "#20242C" : "#FFFFFF";
            string bgGridAlt = _isDarkTheme ? "#262B35" : "#F8FAFC";

            string winTitle = isEn
                ? "TreeGauge 1.0.0 — Strict Level-1 Verification & Manual Source Cleanup"
                : "TreeGauge 1.0.0 — Vérification stricte (niveau 1) & Suppression manuelle à la source";

            string xaml =
"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
"Title=\"" + XmlEsc(winTitle) + "\" Width=\"860\" Height=\"720\" MinWidth=\"700\" MinHeight=\"560\" WindowStartupLocation=\"CenterScreen\" ShowInTaskbar=\"True\" Background=\"" + bgApp + "\" Foreground=\"" + fgPri + "\" FontFamily=\"Segoe UI\">" +
"<Window.Resources>" + BuildWizardButtonStyleXaml(_isDarkTheme) + "</Window.Resources>" +
"<DockPanel Margin=\"16\">" +

"<Border DockPanel.Dock=\"Top\" Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"4,1,1,1\" CornerRadius=\"8\" Padding=\"13,9\" Margin=\"0,0,0,10\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Strict Level-1 Integrity Check (SHA-256) Before Source Cleanup" : "Contrôle strict d'identité (SHA-256) à partir du dossier de niveau 1 avant suppression source") + "\" FontSize=\"14\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Compares every archived file (relative path below level-1 root + exact byte size + SHA-256 hash). The level-1 destination folder may have a DIFFERENT name than the original source folder. Source deletion stays strictly LOCKED until 100% identity (0 anomaly) is proven and manually confirmed." : "Compare chaque fichier archivé (chemin relatif sous le dossier de niveau 1 + taille exacte + empreinte SHA-256). Le dossier de niveau 1 destination peut porter un NOM DIFFÉRENT du dossier source d'origine. La suppression à la source reste strictement VERROUILLÉE tant que l'identité à 100 % (0 anomalie) n'est pas prouvée et confirmée manuellement.") + "\" FontSize=\"11.3\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\" Margin=\"0,3,0,0\"/>" +
"</StackPanel></Border>" +

"<DockPanel DockPanel.Dock=\"Bottom\" Margin=\"0,10,0,0\">" +
"<StackPanel Orientation=\"Horizontal\" DockPanel.Dock=\"Right\">" +
"<Button x:Name=\"BtnVerClose\" Content=\"" + XmlEsc(isEn ? "Close" : "Fermer") + "\" MinWidth=\"96\" Height=\"32\" Padding=\"14,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"/>" +
"</StackPanel>" +
"<TextBlock x:Name=\"LblVerStatus\" Text=\"\" VerticalAlignment=\"Center\" FontWeight=\"SemiBold\" Foreground=\"" + fgMut + "\" TextWrapping=\"Wrap\" Margin=\"0,0,12,0\"/>" +
"</DockPanel>" +

"<ScrollViewer VerticalScrollBarVisibility=\"Auto\"><StackPanel>" +

"<!-- ÉTAPE 1 : SÉLECTION DES 2 DOSSIERS DE NIVEAU 1 -->" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"13,11\" Margin=\"0,0,0,10\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "1. Select Level-1 Source & Copied Archive Folders" : "1. Dossiers de niveau 1 à comparer (Source d'origine vs Archive copiée)") + "\" FontSize=\"13\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,8\"/>" +

"<TextBlock Text=\"" + XmlEsc(isEn ? "Original source folder (level 1):" : "Dossier source d'origine (niveau 1) :") + "\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgMut + "\" Margin=\"0,0,0,4\"/>" +
"<Grid Margin=\"0,0,0,8\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"Auto\"/></Grid.ColumnDefinitions>" +
"<TextBox x:Name=\"TxtVerSrc\" Grid.Column=\"0\" Height=\"29\" VerticalContentAlignment=\"Center\" Padding=\"8,2\" Margin=\"0,0,8,0\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\"/>" +
"<Button x:Name=\"BtnVerBrowseSrc\" Grid.Column=\"1\" Content=\"" + XmlEsc(isEn ? "Browse..." : "Parcourir...") + "\" Height=\"29\" Padding=\"12,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"/>" +
"</Grid>" +

"<TextBlock Text=\"" + XmlEsc(isEn ? "Copied archive folder (level 1 — may have a different folder name):" : "Dossier destination de l'archive copiée (niveau 1 — même si renommé) :") + "\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgMut + "\" Margin=\"0,0,0,4\"/>" +
"<Grid Margin=\"0,0,0,10\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"Auto\"/></Grid.ColumnDefinitions>" +
"<TextBox x:Name=\"TxtVerDst\" Grid.Column=\"0\" Height=\"29\" VerticalContentAlignment=\"Center\" Padding=\"8,2\" Margin=\"0,0,8,0\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\"/>" +
"<Button x:Name=\"BtnVerBrowseDst\" Grid.Column=\"1\" Content=\"" + XmlEsc(isEn ? "Browse..." : "Parcourir...") + "\" Height=\"29\" Padding=\"12,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"/>" +
"</Grid>" +

"<StackPanel Orientation=\"Horizontal\">" +
"<Button x:Name=\"BtnVerRun\" Content=\"" + XmlEsc(isEn ? "1. Run Strict SHA-256 Verification" : "1. Lancer la vérification stricte (SHA-256)") + "\" Height=\"32\" Padding=\"16,0\" Background=\"#2563EB\" Foreground=\"#FFFFFF\" BorderBrush=\"#1D4ED8\" FontWeight=\"Bold\" Margin=\"0,0,10,0\"/>" +
"<Button x:Name=\"BtnVerStop\" Content=\"" + XmlEsc(isEn ? "Stop" : "Arrêter") + "\" Height=\"32\" Padding=\"12,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" Visibility=\"Collapsed\"/>" +
"</StackPanel>" +

"<StackPanel x:Name=\"PnlVerProg\" Visibility=\"Collapsed\" Margin=\"0,10,0,0\">" +
"<DockPanel Margin=\"0,0,0,4\"><TextBlock x:Name=\"LblVerPct\" DockPanel.Dock=\"Right\" Text=\"0 %\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\"/><TextBlock x:Name=\"LblVerPhase\" Text=\"\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" TextTrimming=\"CharacterEllipsis\"/></DockPanel>" +
"<ProgressBar x:Name=\"PbVer\" Minimum=\"0\" Maximum=\"100\" Value=\"0\" Height=\"9\"/>" +
"<TextBlock x:Name=\"LblVerDet\" Text=\"\" FontSize=\"11\" Foreground=\"" + fgMut + "\" Margin=\"0,4,0,0\" TextTrimming=\"CharacterEllipsis\"/>" +
"</StackPanel>" +
"</StackPanel></Border>" +

"<!-- ÉTAPE 2 : RÉSULTAT DU CONTRÔLE STRICT -->" +
"<Border x:Name=\"PnlVerResult\" Visibility=\"Collapsed\" Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"13,11\" Margin=\"0,0,0,10\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "2. Strict Verification Result (Level-1 Relative Tree)" : "2. Résultat du contrôle strict (à partir du niveau 1)") + "\" FontSize=\"13\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,8\"/>" +

"<UniformGrid Columns=\"3\" Margin=\"0,0,0,8\">" +
"<Border Background=\"" + bgGreen + "\" BorderBrush=\"" + bdGreen + "\" BorderThickness=\"1\" CornerRadius=\"7\" Padding=\"10,7\" Margin=\"0,0,6,0\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Identical verified (SHA-256)" : "Identiques vérifiés (SHA-256)") + "\" FontSize=\"11\" FontWeight=\"Bold\" Foreground=\"" + fgGreen + "\"/>" +
"<TextBlock x:Name=\"LblVerOkCnt\" Text=\"0\" FontSize=\"15\" FontWeight=\"Bold\" Foreground=\"" + fgGreen + "\" Margin=\"0,2,0,0\"/>" +
"</StackPanel></Border>" +
"<Border x:Name=\"BrdVerAnom\" Background=\"" + bgRed + "\" BorderBrush=\"" + bdRed + "\" BorderThickness=\"1\" CornerRadius=\"7\" Padding=\"10,7\" Margin=\"3,0,3,0\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Anomalies / mismatches" : "Anomalies / divergences") + "\" FontSize=\"11\" FontWeight=\"Bold\" Foreground=\"" + fgRed + "\"/>" +
"<TextBlock x:Name=\"LblVerAnomCnt\" Text=\"0\" FontSize=\"15\" FontWeight=\"Bold\" Foreground=\"" + fgRed + "\" Margin=\"0,2,0,0\"/>" +
"</StackPanel></Border>" +
"<Border Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"1\" CornerRadius=\"7\" Padding=\"10,7\" Margin=\"6,0,0,0\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Reclaimable source volume" : "Volume libérable à la source") + "\" FontSize=\"11\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\"/>" +
"<TextBlock x:Name=\"LblVerBytes\" Text=\"0 o\" FontSize=\"15\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\" Margin=\"0,2,0,0\"/>" +
"</StackPanel></Border>" +
"</UniformGrid>" +

"<Border x:Name=\"BrdVerBanner\" Background=\"" + bgGreen + "\" BorderBrush=\"" + bdGreen + "\" BorderThickness=\"1\" CornerRadius=\"6\" Padding=\"10,7\" Margin=\"0,0,0,8\">" +
"<TextBlock x:Name=\"LblVerBanner\" Text=\"\" FontSize=\"12\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\"/>" +
"</Border>" +

"<DataGrid x:Name=\"VerAnomGrid\" Visibility=\"Collapsed\" Height=\"130\" AutoGenerateColumns=\"False\" IsReadOnly=\"True\" HeadersVisibility=\"Column\" GridLinesVisibility=\"Horizontal\" RowHeight=\"24\" Background=\"" + bgGridRow + "\" RowBackground=\"" + bgGridRow + "\" AlternatingRowBackground=\"" + bgGridAlt + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\">" +
"<DataGrid.Columns>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Relative path (below level 1)" : "Chemin relatif (sous niveau 1)") + "\" Binding=\"{Binding RelPath}\" Width=\"*\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Detected anomaly" : "Anomalie détectée") + "\" Binding=\"{Binding Reason}\" Width=\"260\"/>" +
"</DataGrid.Columns></DataGrid>" +
"</StackPanel></Border>" +

"<!-- ÉTAPE 3 : SUPPRESSION MANUELLE À LA SOURCE (DÉVERROUILLÉE UNIQUEMENT SI 100 % IDENTIQUE) -->" +
"<Border x:Name=\"PnlVerPurge\" Visibility=\"Collapsed\" Background=\"" + bgRed + "\" BorderBrush=\"" + bdRed + "\" BorderThickness=\"1.5\" CornerRadius=\"8\" Padding=\"13,11\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "3. Manual Source Deletion of Verified Archived Files" : "3. Suppression manuelle à la source des fichiers vérifiés") + "\" FontSize=\"13\" FontWeight=\"Bold\" Foreground=\"" + fgRed + "\" Margin=\"0,0,0,6\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Only files proven 100% identical in the archive will be removed from the source folder. Living (non-archived) files in the source folder stay completely untouched." : "Seuls les fichiers prouvés 100 % identiques dans l'archive seront supprimés du dossier source. Les données vivantes (non archivées) restent totalement intactes.") + "\" FontSize=\"11.5\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\" Margin=\"0,0,0,8\"/>" +

"<RadioButton x:Name=\"RbPurgeRecycle\" GroupName=\"PurgeMode\" IsChecked=\"True\" Foreground=\"" + fgPri + "\" FontWeight=\"SemiBold\" Margin=\"0,0,0,5\" Content=\"" + XmlEsc(isEn ? "Send verified source files to Windows Recycle Bin (recommended on local drives)" : "Envoyer les fichiers source vérifiés vers la Corbeille Windows (recommandé en local)") + "\"/>" +
"<RadioButton x:Name=\"RbPurgeDirect\" GroupName=\"PurgeMode\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,8\" Content=\"" + XmlEsc(isEn ? "Direct permanent deletion (for SMB network shares or very large volumes)" : "Suppression définitive directe (partages réseau SMB ou très gros volumes)") + "\"/>" +
"<CheckBox x:Name=\"ChkPurgeEmptyDirs\" IsChecked=\"True\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,9\" Content=\"" + XmlEsc(isEn ? "Also remove source subfolders that become 100% empty" : "Supprimer aussi les sous-dossiers source devenus totalement vides") + "\"/>" +

"<CheckBox x:Name=\"ChkPurgeManualConfirm\" IsChecked=\"False\" Foreground=\"" + fgPri + "\" FontWeight=\"Bold\" Margin=\"0,0,0,10\" Content=\"" + XmlEsc(isEn ? "I manually confirm removing the verified archived files from the source folder." : "Je confirme manuellement la suppression à la source des fichiers archivés vérifiés 100 % identiques.") + "\"/>" +

"<Button x:Name=\"BtnPurgeExecute\" HorizontalAlignment=\"Left\" Height=\"32\" Padding=\"16,0\" Background=\"#DC2626\" Foreground=\"#FFFFFF\" BorderBrush=\"#991B1B\" FontWeight=\"Bold\" IsEnabled=\"False\" Content=\"" + XmlEsc(isEn ? "2. Delete Verified Archived Files from Source" : "2. Supprimer à la source les fichiers vérifiés") + "\"/>" +
"</StackPanel></Border>" +

"</StackPanel></ScrollViewer>" +
"</DockPanel></Window>";

            var dlg = Program.LoadXamlWindow(xaml);
            ApplyUiFontScaleToWindow(dlg);
            // Fenêtre non-modale indépendante (ne bloque jamais TreeGauge)
            dlg.SourceInitialized += delegate { try { IntPtr h = new WindowInteropHelper(dlg).Handle; if (h != IntPtr.Zero) ThemeHelper.SetTitleBarDarkMode(h, _isDarkTheme); } catch { } };

            var txtSrc = dlg.FindName("TxtVerSrc") as TextBox;
            var txtDst = dlg.FindName("TxtVerDst") as TextBox;
            var btnBrwSrc = dlg.FindName("BtnVerBrowseSrc") as Button;
            var btnBrwDst = dlg.FindName("BtnVerBrowseDst") as Button;
            var btnRun = dlg.FindName("BtnVerRun") as Button;
            var btnStop = dlg.FindName("BtnVerStop") as Button;
            var btnClose = dlg.FindName("BtnVerClose") as Button;
            var pnlProg = dlg.FindName("PnlVerProg") as UIElement;
            var pb = dlg.FindName("PbVer") as ProgressBar;
            var lblPct = dlg.FindName("LblVerPct") as TextBlock;
            var lblPhase = dlg.FindName("LblVerPhase") as TextBlock;
            var lblDet = dlg.FindName("LblVerDet") as TextBlock;
            var lblSt = dlg.FindName("LblVerStatus") as TextBlock;
            var pnlRes = dlg.FindName("PnlVerResult") as UIElement;
            var lblOk = dlg.FindName("LblVerOkCnt") as TextBlock;
            var lblAnom = dlg.FindName("LblVerAnomCnt") as TextBlock;
            var lblBytes = dlg.FindName("LblVerBytes") as TextBlock;
            var brdBanner = dlg.FindName("BrdVerBanner") as Border;
            var lblBanner = dlg.FindName("LblVerBanner") as TextBlock;
            var anomGrid = dlg.FindName("VerAnomGrid") as DataGrid;
            var pnlPurge = dlg.FindName("PnlVerPurge") as UIElement;
            var rbDirect = dlg.FindName("RbPurgeDirect") as RadioButton;
            var chkEmptyDirs = dlg.FindName("ChkPurgeEmptyDirs") as CheckBox;
            var chkConfirm = dlg.FindName("ChkPurgeManualConfirm") as CheckBox;
            var btnPurge = dlg.FindName("BtnPurgeExecute") as Button;

            if (txtSrc != null) txtSrc.Text = initialSourceRoot ?? "";
            if (txtDst != null) txtDst.Text = initialDestRoot ?? "";

            MirrorVerifyResult lastVerify = null;
            MirrorVerifyJob activeJob = null;
            bool isPurging = false;

            Action resetVerificationUi = delegate
            {
                lastVerify = null;
                if (pnlRes != null) pnlRes.Visibility = Visibility.Collapsed;
                if (pnlPurge != null) pnlPurge.Visibility = Visibility.Collapsed;
                if (chkConfirm != null) chkConfirm.IsChecked = false;
                if (btnPurge != null) btnPurge.IsEnabled = false;
            };

            if (txtSrc != null) txtSrc.TextChanged += delegate { resetVerificationUi(); };
            if (txtDst != null) txtDst.TextChanged += delegate { resetVerificationUi(); };

            if (btnBrwSrc != null) btnBrwSrc.Click += delegate
            {
                string p = PickModernFolder(dlg, isEn ? "Select original source folder (level 1)" : "Sélectionner le dossier source d'origine (niveau 1)", txtSrc != null ? txtSrc.Text : "");
                if (!string.IsNullOrWhiteSpace(p) && txtSrc != null) txtSrc.Text = p;
            };
            if (btnBrwDst != null) btnBrwDst.Click += delegate
            {
                string p = PickModernFolder(dlg, isEn ? "Select copied archive folder (level 1)" : "Sélectionner le dossier d'archive copié (niveau 1)", txtDst != null ? txtDst.Text : "");
                if (!string.IsNullOrWhiteSpace(p) && txtDst != null) txtDst.Text = p;
            };

            if (chkConfirm != null)
            {
                chkConfirm.Checked += delegate { if (btnPurge != null && lastVerify != null && lastVerify.IsStrictlyIdentical) btnPurge.IsEnabled = true; };
                chkConfirm.Unchecked += delegate { if (btnPurge != null) btnPurge.IsEnabled = false; };
            }

            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            var sw = new Stopwatch();
            timer.Tick += delegate
            {
                if (activeJob == null) { timer.Stop(); return; }
                double pct = activeJob.ProgressPercent;
                if (pb != null) pb.Value = pct;
                if (lblPct != null) lblPct.Text = string.Format("{0:0} %", Math.Floor(pct));
                if (lblPhase != null) lblPhase.Text = activeJob.PhaseLabel ?? "";
                if (lblDet != null) lblDet.Text = activeJob.ProcessedFiles.ToString("N0") + " / " + activeJob.TotalFiles.ToString("N0") + " • " + FormatSize(activeJob.ProcessedBytes) + " / " + FormatSize(activeJob.TotalBytes) + " • " + (activeJob.CurrentFile ?? "");

                if (!activeJob.TaskHandle.IsCompleted) return;
                timer.Stop();
                sw.Stop();
                var finishedJob = activeJob;
                activeJob = null;
                if (btnRun != null) btnRun.IsEnabled = true;
                if (btnStop != null) btnStop.Visibility = Visibility.Collapsed;

                try
                {
                    var res = finishedJob.TaskHandle.GetAwaiter().GetResult();
                    lastVerify = res;
                    int anomTotal = res.MissingInSourceCount + res.SizeMismatchCount + res.HashMismatchCount + res.ReadErrorCount;
                    if (pnlRes != null) pnlRes.Visibility = Visibility.Visible;
                    if (lblOk != null) lblOk.Text = res.VerifiedIdenticalCount.ToString("N0") + " / " + res.TotalDestFiles.ToString("N0");
                    if (lblAnom != null) lblAnom.Text = anomTotal.ToString("N0");
                    if (lblBytes != null) lblBytes.Text = FormatSize(res.VerifiedBytes);

                    string level1Note = res.Level1NamesDiffer
                        ? (isEn
                            ? (" (Level-1 folder renamed: \"" + Path.GetFileName(res.SourceRoot.TrimEnd('\\')) + "\" -> \"" + Path.GetFileName(res.DestRoot.TrimEnd('\\')) + "\")")
                            : (" (Dossier niveau 1 renommé : « " + Path.GetFileName(res.SourceRoot.TrimEnd('\\')) + " » → « " + Path.GetFileName(res.DestRoot.TrimEnd('\\')) + " »)"))
                        : "";

                    if (res.IsStrictlyIdentical)
                    {
                        if (brdBanner != null) { brdBanner.Background = HexBrush(bgGreen); brdBanner.BorderBrush = HexBrush(bdGreen); }
                        if (lblBanner != null) lblBanner.Text = isEn
                            ? ("100% STRICTLY IDENTICAL from level-1 root" + level1Note + " — " + res.VerifiedIdenticalCount.ToString("N0") + " file(s) (" + FormatSize(res.VerifiedBytes) + ") verified by SHA-256 in " + sw.Elapsed.ToString(@"mm\:ss") + ". Zero anomaly.")
                            : ("100 % STRICTEMENT IDENTIQUES à partir du niveau 1" + level1Note + " — " + res.VerifiedIdenticalCount.ToString("N0") + " fichier(s) (" + FormatSize(res.VerifiedBytes) + ") vérifiés par SHA-256 en " + sw.Elapsed.ToString(@"mm\:ss") + ". Aucune anomalie.");
                        if (anomGrid != null) anomGrid.Visibility = Visibility.Collapsed;

                        bool gpoForbidsDelete = TreeGaugePolicy.OtHardenedMode;
                        if (gpoForbidsDelete)
                        {
                            if (pnlPurge != null) pnlPurge.Visibility = Visibility.Collapsed;
                            if (lblSt != null) lblSt.Text = isEn
                                ? "Verified 100% identical, but deletion is disabled by enterprise GPO policy."
                                : "Identité 100 % validée, mais la suppression est désactivée par la stratégie GPO d'entreprise.";
                        }
                        else
                        {
                            if (pnlPurge != null) pnlPurge.Visibility = Visibility.Visible;
                            if (chkConfirm != null)
                            {
                                chkConfirm.IsChecked = false;
                                chkConfirm.Content = isEn
                                    ? ("I manually confirm deleting " + res.VerifiedIdenticalCount.ToString("N0") + " verified file(s) (" + FormatSize(res.VerifiedBytes) + ") from the source folder.")
                                    : ("Je confirme manuellement vouloir supprimer à la source les " + res.VerifiedIdenticalCount.ToString("N0") + " fichier(s) vérifié(s) (" + FormatSize(res.VerifiedBytes) + ").");
                            }
                            if (btnPurge != null) btnPurge.IsEnabled = false;
                            if (lblSt != null) lblSt.Text = isEn ? "Ready for manual confirmation." : "Prêt pour confirmation manuelle.";
                        }
                    }
                    else
                    {
                        if (brdBanner != null) { brdBanner.Background = HexBrush(bgRed); brdBanner.BorderBrush = HexBrush(bdRed); }
                        if (lblBanner != null) lblBanner.Text = res.TotalDestFiles == 0
                            ? (isEn ? "No archived file found in the destination folder. Source deletion remains blocked." : "Aucun fichier archivé trouvé dans le dossier destination. La suppression à la source reste bloquée.")
                            : (isEn
                                ? ("SOURCE DELETION BLOCKED: " + anomTotal.ToString("N0") + " anomaly/mismatch(es) detected (missing: " + res.MissingInSourceCount + ", size: " + res.SizeMismatchCount + ", SHA-256: " + res.HashMismatchCount + ", errors: " + res.ReadErrorCount + "). Source and destination are NOT strictly identical.")
                                : ("SUPPRESSION À LA SOURCE BLOQUÉE : " + anomTotal.ToString("N0") + " anomalie(s) détectée(s) (absent source : " + res.MissingInSourceCount + ", taille : " + res.SizeMismatchCount + ", SHA-256 : " + res.HashMismatchCount + ", erreurs : " + res.ReadErrorCount + "). La source et la destination ne sont pas strictement identiques."));
                        if (anomGrid != null)
                        {
                            anomGrid.ItemsSource = res.Anomalies;
                            anomGrid.Visibility = res.Anomalies.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                        }
                        if (pnlPurge != null) pnlPurge.Visibility = Visibility.Collapsed;
                        if (lblSt != null) lblSt.Text = isEn ? "Deletion blocked due to anomalies." : "Suppression bloquée (anomalies détectées).";
                    }
                }
                catch (Exception ex)
                {
                    if (lblSt != null) lblSt.Text = ex.Message;
                    MessageBox.Show(ex.Message, winTitle, MessageBoxButton.OK, MessageBoxImage.Error);
                }
            };

            if (btnRun != null) btnRun.Click += delegate
            {
                string src = txtSrc != null ? (txtSrc.Text ?? "").Trim() : "";
                string dst = txtDst != null ? (txtDst.Text ?? "").Trim() : "";
                if (string.IsNullOrWhiteSpace(src) || !Directory.Exists(src))
                {
                    if (lblSt != null) lblSt.Text = isEn ? "Choose an existing source folder." : "Choisissez un dossier source existant.";
                    return;
                }
                if (string.IsNullOrWhiteSpace(dst) || !Directory.Exists(dst))
                {
                    if (lblSt != null) lblSt.Text = isEn ? "Choose an existing archive folder." : "Choisissez un dossier d'archive existant.";
                    return;
                }
                if (MirrorSafetyEngine.ArePathsNestedOrEqual(src, dst))
                {
                    if (lblSt != null) lblSt.Text = isEn ? "Source and archive folders cannot be identical or nested!" : "Le dossier source et l'archive ne peuvent pas être identiques ni imbriqués !";
                    return;
                }
                resetVerificationUi();
                if (pnlProg != null) pnlProg.Visibility = Visibility.Visible;
                if (pb != null) pb.Value = 0;
                if (btnRun != null) btnRun.IsEnabled = false;
                if (btnStop != null) btnStop.Visibility = Visibility.Visible;
                if (lblSt != null) lblSt.Text = isEn ? "Running strict SHA-256 verification..." : "Vérification stricte SHA-256 en cours...";

                sw.Restart();
                activeJob = MirrorSafetyEngine.StartStrictLevel1Verification(src, dst, isEn);
                timer.Start();
            };

            if (btnStop != null) btnStop.Click += delegate { if (activeJob != null) activeJob.Cancel(); };

            if (btnPurge != null) btnPurge.Click += delegate
            {
                if (isPurging || lastVerify == null || !lastVerify.IsStrictlyIdentical) return;
                if (chkConfirm == null || chkConfirm.IsChecked != true) return;

                bool useDirectDelete = (rbDirect != null && rbDirect.IsChecked == true);
                bool pruneEmpty = (chkEmptyDirs != null && chkEmptyDirs.IsChecked == true);
                string finalPrompt = isEn
                    ? ("FINAL MANUAL CONFIRMATION\n\n" +
                       "• Source folder: " + lastVerify.SourceRoot + "\n" +
                       "• Verified archive folder: " + lastVerify.DestRoot + "\n" +
                       "• Strictly identical files to delete from source: " + lastVerify.VerifiedIdenticalCount.ToString("N0") + " (" + FormatSize(lastVerify.VerifiedBytes) + ")\n" +
                       "• Mode: " + (useDirectDelete ? "Direct permanent deletion" : "Windows Recycle Bin") + "\n\n" +
                       "Proceed with source deletion?")
                    : ("CONFIRMATION MANUELLE FINALE\n\n" +
                       "• Dossier source : " + lastVerify.SourceRoot + "\n" +
                       "• Archive vérifiée 100 % identique : " + lastVerify.DestRoot + "\n" +
                       "• Fichiers vérifiés à supprimer à la source : " + lastVerify.VerifiedIdenticalCount.ToString("N0") + " (" + FormatSize(lastVerify.VerifiedBytes) + ")\n" +
                       "• Mode : " + (useDirectDelete ? "Suppression définitive directe" : "Corbeille Windows") + "\n\n" +
                       "Confirmez-vous la suppression à la source ?");
                if (MessageBox.Show(finalPrompt, winTitle, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                    return;

                isPurging = true;
                if (btnPurge != null) btnPurge.IsEnabled = false;
                if (btnRun != null) btnRun.IsEnabled = false;
                if (btnClose != null) btnClose.IsEnabled = false;
                if (pnlProg != null) pnlProg.Visibility = Visibility.Visible;
                if (pb != null) pb.Value = 0;
                if (lblPhase != null) lblPhase.Text = isEn ? "Deleting verified files from source..." : "Suppression à la source des fichiers vérifiés...";

                var pairsCopy = new List<MirrorVerifiedFilePair>(lastVerify.VerifiedPairs);
                string srcRootCopy = lastVerify.SourceRoot;

                Task.Run(delegate
                {
                    int deleted = 0, errors = 0;
                    long deletedBytes = 0;
                    var removedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var auditItems = new List<ArchiveActionItem>(pairsCopy.Count);
                    var candDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    string srcPrefix = srcRootCopy.TrimEnd('\\') + "\\";

                    for (int i = 0; i < pairsCopy.Count; i++)
                    {
                        var pair = pairsCopy[i];
                        bool ok = false;
                        string errMsg = "";
                        try
                        {
                            // Sécurité ultime : re-vérifie que la copie archive existe toujours avant de supprimer la source
                            if (!File.Exists(pair.DestPath) && pair.DestPath.Length < 255)
                            {
                                errMsg = "Archive copy missing";
                            }
                            else if (useDirectDelete)
                            {
                                if (pair.SourcePath.Length < 255)
                                {
                                    string canon;
                                    if (!SafeFileSecurity.ValidatePathForDelete(pair.SourcePath, false, out canon, out errMsg))
                                    {
                                        ok = false;
                                    }
                                    else
                                    {
                                        File.Delete(canon);
                                        ok = true;
                                    }
                                }
                                else
                                {
                                    NativeWin32SafeDelete(pair.SourcePath);
                                    ok = true;
                                }
                            }
                            else
                            {
                                ok = SafeDeleteToRecycleBin(pair.SourcePath, false, out errMsg);
                            }
                        }
                        catch (Exception ex) { errMsg = ex.Message; }

                        if (ok)
                        {
                            deleted++;
                            deletedBytes += pair.SizeBytes;
                            removedSet.Add(pair.SourcePath);
                            if (pruneEmpty)
                            {
                                string cur = Path.GetDirectoryName(pair.SourcePath);
                                while (!string.IsNullOrEmpty(cur))
                                {
                                    string cNorm = cur.TrimEnd('\\');
                                    if (!cNorm.StartsWith(srcPrefix, StringComparison.OrdinalIgnoreCase)) break;
                                    candDirs.Add(cNorm);
                                    cur = Path.GetDirectoryName(cNorm);
                                }
                            }
                        }
                        else errors++;

                        auditItems.Add(new ArchiveActionItem
                        {
                            SourcePath = pair.SourcePath,
                            DestPath = pair.DestPath,
                            SizeBytes = pair.SizeBytes,
                            Succeeded = ok,
                            ErrorMessage = errMsg
                        });

                        if ((i & 31) == 0 || i == pairsCopy.Count - 1)
                        {
                            int curIdx = i + 1;
                            int tot = pairsCopy.Count;
                            dlg.Dispatcher.BeginInvoke(new Action(delegate
                            {
                                double p = tot > 0 ? (curIdx * 100.0 / tot) : 100.0;
                                if (pb != null) pb.Value = p;
                                if (lblPct != null) lblPct.Text = string.Format("{0:0} %", Math.Floor(p));
                                if (lblDet != null) lblDet.Text = curIdx.ToString("N0") + " / " + tot.ToString("N0") + " • " + FormatSize(deletedBytes);
                            }));
                        }
                    }

                    if (pruneEmpty && candDirs.Count > 0)
                    {
                        foreach (var d in candDirs.OrderByDescending(x => x.Length))
                        {
                            try
                            {
                                if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any())
                                    Directory.Delete(d, false);
                            }
                            catch { }
                        }
                    }

                    dlg.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        isPurging = false;
                        if (btnRun != null) btnRun.IsEnabled = true;
                        if (btnClose != null) btnClose.IsEnabled = true;
                        if (pnlPurge != null) pnlPurge.Visibility = Visibility.Collapsed;

                        WriteDeleteAuditBatch(auditItems, useDirectDelete ? "PurgeSourcePostCopieDirecte" : "PurgeSourcePostCopieCorbeille", "Archivage");
                        if (removedSet.Count > 0 && _activeNode != null)
                        {
                            ArchiveActionEngine.RemovePathsFromTree(GetRootOfNode(_activeNode), removedSet);
                            InvalidateAnalysisCaches();
                            UpdateSummaryBar(_activeNode);
                            UpdateActiveTab();
                        }

                        string doneMsg = isEn
                            ? ("Source cleanup completed.\n\n• Verified files deleted from source: " + deleted.ToString("N0") + " (" + FormatSize(deletedBytes) + ")\n• Errors: " + errors + "\n\nArchive copy remains intact at:\n" + lastVerify.DestRoot)
                            : ("Suppression à la source terminée.\n\n• Fichiers vérifiés supprimés à la source : " + deleted.ToString("N0") + " (" + FormatSize(deletedBytes) + ")\n• Erreurs : " + errors + "\n\nVotre archive reste intacte dans :\n" + lastVerify.DestRoot);
                        if (lblSt != null) lblSt.Text = isEn
                            ? (deleted.ToString("N0") + " source file(s) deleted (" + errors + " error(s)).")
                            : (deleted.ToString("N0") + " fichier(s) supprimé(s) à la source (" + errors + " erreur(s)).");
                        lastVerify = null;
                        MessageBox.Show(doneMsg, winTitle, MessageBoxButton.OK, errors > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
                    }));
                });
            };

            if (btnClose != null) btnClose.Click += delegate
            {
                if (activeJob != null) activeJob.Cancel();
                dlg.Close();
            };
            dlg.Closing += delegate { if (activeJob != null) activeJob.Cancel(); timer.Stop(); };

            dlg.Show();
        }

        private static void NativeWin32SafeDelete(string longPath)
        {
            string lp = longPath.StartsWith(@"\\?\", StringComparison.Ordinal) ? longPath
                : longPath.StartsWith(@"\\", StringComparison.Ordinal) ? (@"\\?\UNC\" + longPath.Substring(2))
                : (@"\\?\" + longPath);
            File.Delete(lp);
        }
    }
}
