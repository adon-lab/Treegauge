using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using TreeGaugeCore;

namespace TreeGaugeWpf
{
    internal class ArchiveDialogOptions
    {
        public string Mode { get; set; }
        public string SourceRoot { get; set; }
        public string DestRoot { get; set; }
        public string SeExePath { get; set; }
        public string SeDeepLink { get; set; }
        public string IndexFilePrefix { get; set; }
        public bool PreserveTree { get; set; }
        public bool GenerateManifest { get; set; }
        public bool DeleteAfterZip { get; set; }
        public bool VerifyAndPromptDeleteAfterCopy { get; set; }
        public List<string> SelectedFolders { get; set; }
        public List<string> SelectedFiles { get; set; }
        public ArchiveDialogOptions()
        {
            SelectedFolders = new List<string>();
            SelectedFiles = new List<string>();
        }
    }

    internal class ArchiveJobMeta
    {
        public ArchiveDialogOptions Opts { get; set; }
        public string ModeLabel { get; set; }
        public List<ArchiveFileItem> ArchiveItems { get; set; }
    }

    internal partial class AppController
    {
        internal void WireArchiveEvents()
        {
            _archTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            _archTimer.Tick += OnArchTimerTick;

            var bCancel = Ctrl<Button>("BtnArchCancel");
            if (bCancel != null) bCancel.Click += delegate
            {
                if (_archJob != null) { _archJob.Cancel(); bCancel.IsEnabled = false; SetStatus("Annulation de l'archivage en cours..."); }
            };

            var bComb = Ctrl<Button>("BtnArchCombined");
            if (bComb != null) bComb.Click += delegate { InvokeArchiveCombinedSelection(); };

            var bMirror = Ctrl<Button>("BtnArchMirrorWizard");
            if (bMirror != null) bMirror.Click += delegate { InvokeMirrorArchiveWizard(); };

            var bRestore = Ctrl<Button>("BtnArchRestoreWizard");
            if (bRestore != null) bRestore.Click += delegate { InvokeGuidedRestoreWizard(); };

            var bHist = Ctrl<Button>("BtnArchHistory");
            if (bHist != null) bHist.Click += delegate { InvokeArchiveHistoryWindow(); };

            var bArchAct = Ctrl<Button>("BtnArchAction");
            if (bArchAct != null) bArchAct.Click += delegate
            {
                var sel = _archFilteredFiles != null ? ArchiveReportEngine.GetSelectedItems(_archFilteredFiles) : new List<ArchiveFileItem>();
                if (sel.Count == 0)
                {
                    MessageBox.Show("Cochez au moins un fichier dans la liste (ou sélectionnez un dossier) pour lancer l'archivage.", "TreeGauge 1.0.0 — Archivage", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                InvokeRunArchiveMulti(new List<string>(), sel, sel.Count + " fichier(s) coché(s)");
            };

            var bFullDir = Ctrl<Button>("BtnArchFullFolder");
            if (bFullDir != null) bFullDir.Click += delegate { InvokeArchiveFullFolder(""); };

            var bRecArch = Ctrl<Button>("BtnArchRecArchiveSelected");
            if (bRecArch != null) bRecArch.Click += delegate { InvokeArchiveSelectedRecommendations(); };

            var bAudit = Ctrl<Button>("BtnOpenDeleteAudit");
            if (bAudit != null) bAudit.Click += delegate
            {
                bool en = (_uiLanguage == "en");
                string af = GetDeleteAuditLogPath();
                if (!File.Exists(af))
                {
                    MessageBox.Show(
                        en ? ("The audit log is still empty (no deletion or archiving performed yet).\nLocation: " + af)
                           : ("Le journal d'audit est encore vide (aucune suppression ni archivage effectué).\nEmplacement : " + af),
                        "TreeGauge 1.0.0 — Audit", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                if (!InvokeOpenFileSafe(af))
                    ShellHelper.OpenInExplorer(af, false);
            };
        }

        internal bool InvokeOpenAzureStorageExplorer(string seExe, string deepLink, string indexFolderOrFile, string indexHtmlPath)
        {
            if (TreeGaugePolicy.IsAzureDisabled) return false;
            bool launched = false;

            // Vérification stricte de la signature Authenticode Microsoft + UseShellExecute = false
            if (!string.IsNullOrWhiteSpace(seExe))
            {
                string authErr;
                if (AuthenticodeVerifier.VerifyMicrosoftSignedExecutable(seExe, out authErr))
                {
                    try
                    {
                        var psi = new ProcessStartInfo
                        {
                            FileName = Path.GetFullPath(seExe),
                            UseShellExecute = false
                        };
                        if (!string.IsNullOrWhiteSpace(deepLink) && ArchiveActionEngine.ValidateStorageExplorerDeepLink(deepLink))
                            psi.Arguments = "\"" + deepLink.Trim() + "\"";
                        Process.Start(psi);
                        launched = true;
                    }
                    catch { }
                }
                else
                {
                    SafeFileSecurity.WriteWindowsEventLogAudit("Lancement StorageExplorer.exe bloqué : " + authErr + " (" + seExe + ")", true);
                    MessageBox.Show(
                        (_uiLanguage == "en"
                            ? "Blocked launching Azure Storage Explorer for security reasons:\n"
                            : "Lancement d'Azure Storage Explorer bloqué par sécurité :\n") + authErr,
                        "TreeGauge 1.0.0 — Sécurité Authenticode", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            else if (!string.IsNullOrWhiteSpace(deepLink) && ArchiveActionEngine.ValidateStorageExplorerDeepLink(deepLink))
            {
                string detected = ArchiveActionEngine.FindStorageExplorerExecutable();
                string authErr;
                if (!string.IsNullOrWhiteSpace(detected) && AuthenticodeVerifier.VerifyMicrosoftSignedExecutable(detected, out authErr))
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = detected,
                            Arguments = "\"" + deepLink.Trim() + "\"",
                            UseShellExecute = false
                        });
                        launched = true;
                    }
                    catch { }
                }
            }

            // Ouvrir le dossier contenant INDEX.html et INDEX.csv dans l'Explorateur Windows
            if (!string.IsNullOrWhiteSpace(indexHtmlPath) && File.Exists(indexHtmlPath))
            {
                ShellHelper.OpenInExplorer(indexHtmlPath, false);
                // Ouvrir le rapport HTML interactif dans le navigateur par défaut
                if (_openHtmlAfterExport)
                {
                    try { Process.Start(new ProcessStartInfo { FileName = indexHtmlPath, UseShellExecute = true }); } catch { }
                }
            }
            else if (!string.IsNullOrWhiteSpace(indexFolderOrFile) && Directory.Exists(indexFolderOrFile))
            {
                ShellHelper.OpenInExplorer(indexFolderOrFile, true);
            }
            return launched;
        }

        private string ShowCreateSubFolderDialog(Window ownerWin, string baseDir)
        {
            bool isEn = (_uiLanguage == "en");
            string parentDir = (baseDir ?? "").Trim();
            if (string.IsNullOrWhiteSpace(parentDir))
                parentDir = !string.IsNullOrWhiteSpace(_globalExportDir) ? _globalExportDir : Environment.GetFolderPath(Environment.SpecialFolder.Desktop);

            string bgApp = _isDarkTheme ? "#1E222A" : "#F8FAFC";
            string bdCard = _isDarkTheme ? "#374151" : "#CBD5E1";
            string fgPri = _isDarkTheme ? "#F1F5F9" : "#0F172A";
            string fgMut = _isDarkTheme ? "#94A3B8" : "#64748B";
            string bgInp = _isDarkTheme ? "#181C23" : "#FFFFFF";
            string bgBtnSec = _isDarkTheme ? "#2D3340" : "#FFFFFF";

            string xaml =
"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
"Title=\"" + XmlEsc(isEn ? "Create new output folder" : "Créer un nouveau dossier de sortie") + "\" Width=\"480\" SizeToContent=\"Height\" WindowStartupLocation=\"CenterOwner\" ResizeMode=\"NoResize\" ShowInTaskbar=\"False\" Background=\"" + bgApp + "\" FontFamily=\"Segoe UI\">" +
"<StackPanel Margin=\"16\">" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Parent folder:" : "Dossier parent :") + "\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgMut + "\" Margin=\"0,0,0,2\"/>" +
"<TextBlock Text=\"" + XmlEsc(parentDir) + "\" FontSize=\"11.5\" FontFamily=\"Consolas\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\" Margin=\"0,0,0,10\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "New folder name:" : "Nom du nouveau dossier :") + "\" FontSize=\"12\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,4\"/>" +
"<TextBox x:Name=\"TxtNewSubFolderName\" Height=\"30\" Padding=\"8,4\" VerticalContentAlignment=\"Center\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" Margin=\"0,0,0,8\"/>" +
"<TextBlock x:Name=\"LblNewSubErr\" Text=\"\" FontSize=\"11\" Foreground=\"#EF4444\" Margin=\"0,0,0,8\" TextWrapping=\"Wrap\"/>" +
"<StackPanel Orientation=\"Horizontal\" HorizontalAlignment=\"Right\">" +
"<Button x:Name=\"BtnNewSubCancel\" Content=\"" + XmlEsc(isEn ? "Cancel" : "Annuler") + "\" Width=\"90\" Height=\"30\" Margin=\"0,0,8,0\" Background=\"" + bgBtnSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" IsCancel=\"True\"/>" +
"<Button x:Name=\"BtnNewSubOk\" Padding=\"14,0\" Height=\"30\" Background=\"#2563EB\" Foreground=\"#FFFFFF\" BorderBrush=\"#1D4ED8\" FontWeight=\"SemiBold\" IsDefault=\"True\"><StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\"><Image Source=\"{StaticResource Win11ShellFolderImg}\" Width=\"14\" Height=\"14\" Margin=\"0,0,5,0\" RenderOptions.BitmapScalingMode=\"HighQuality\"/><TextBlock Text=\"" + XmlEsc(isEn ? "+ Create" : "+ Créer") + "\" VerticalAlignment=\"Center\"/></StackPanel></Button>" +
"</StackPanel></StackPanel></Window>";

            var subDlg = Program.LoadXamlWindow(xaml);
            if (ownerWin != null && ownerWin.IsVisible) subDlg.Owner = ownerWin;
            subDlg.SourceInitialized += delegate { try { IntPtr h = new WindowInteropHelper(subDlg).Handle; if (h != IntPtr.Zero) ThemeHelper.SetTitleBarDarkMode(h, _isDarkTheme); } catch { } };

            var txtName = subDlg.FindName("TxtNewSubFolderName") as TextBox;
            var lblErr = subDlg.FindName("LblNewSubErr") as TextBlock;
            var btnOk = subDlg.FindName("BtnNewSubOk") as Button;
            if (txtName != null)
            {
                txtName.Text = "Archive_" + DateTime.Now.ToString("yyyyMMdd");
                txtName.SelectAll();
                txtName.Focus();
            }

            string createdPath = null;
            if (btnOk != null) btnOk.Click += delegate
            {
                string raw = txtName != null ? (txtName.Text ?? "").Trim() : "";
                if (string.IsNullOrWhiteSpace(raw) || raw == "." || raw == ".." || raw.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                {
                    if (lblErr != null) lblErr.Text = isEn ? "Enter a valid folder name (no \\ / : * ? \" < > |)." : "Saisissez un nom de dossier valide (sans \\ / : * ? \" < > |).";
                    return;
                }
                try
                {
                    if (!Directory.Exists(parentDir)) Directory.CreateDirectory(parentDir);
                    string target = Path.Combine(parentDir, raw);
                    Directory.CreateDirectory(target);
                    createdPath = target;
                    subDlg.DialogResult = true;
                    subDlg.Close();
                }
                catch (Exception ex)
                {
                    if (lblErr != null) lblErr.Text = ex.Message;
                }
            };

            return subDlg.ShowDialog() == true ? createdPath : null;
        }

        internal ArchiveDialogOptions ShowArchiveActionDialog(List<string> initialFolders, List<string> initialFiles, long initialBytes, string contextLabel)
        {
            bool isEn = (_uiLanguage == "en");
            bool azureBlockedByGpo = TreeGaugePolicy.IsAzureDisabled;

            var foldersList = new List<string>();
            var foldersSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (initialFolders != null)
                foreach (var d in initialFolders)
                    if (!string.IsNullOrWhiteSpace(d) && foldersSet.Add(d))
                        foldersList.Add(d);

            var filesList = new List<string>();
            var filesSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (initialFiles != null)
                foreach (var f in initialFiles)
                    if (!string.IsNullOrWhiteSpace(f) && filesSet.Add(f))
                        filesList.Add(f);

            string bgApp = GetActiveThemeHex("BgApp", _isDarkTheme ? "#202020" : "#F3F5F9");
            string bgCard = GetActiveThemeHex("BgSurface", _isDarkTheme ? "#2B2B2B" : "#FFFFFF");
            string bgHeader = GetActiveThemeHex("BgHeader", _isDarkTheme ? "#252525" : "#EFF6FF");
            string bgAzCard = GetActiveThemeHex("BgKpiBlue", _isDarkTheme ? "#1B2838" : "#F0F9FF");
            string bgAzInfo = GetActiveThemeHex("BgBtnInfo", _isDarkTheme ? "#162A3E" : "#E0F2FE");
            string bgAdvice = GetActiveThemeHex("BgKpiAmber", _isDarkTheme ? "#3B2811" : "#FFFBEB");
            string bdAdvice = GetActiveThemeHex("BdKpiAmber", _isDarkTheme ? "#D97706" : "#F59E0B");
            string fgAdvice = GetActiveThemeHex("FgKpiAmber", _isDarkTheme ? "#FDE68A" : "#92400E");
            string bdCard = GetActiveThemeHex("BorderStrong", _isDarkTheme ? "#4A4A4A" : "#CBD5E1");
            string bdAz = GetActiveThemeHex("BdKpiBlue", _isDarkTheme ? "#1D4ED8" : "#93C5FD");
            string fgPri = GetActiveThemeHex("FgPrimary", _isDarkTheme ? "#FFFFFF" : "#0F172A");
            string fgSec = GetActiveThemeHex("FgSecondary", _isDarkTheme ? "#CBD5E1" : "#334155");
            string fgMut = GetActiveThemeHex("FgMuted", _isDarkTheme ? "#BDBDBD" : "#64748B");
            string bgInp = GetActiveThemeHex("BgInput", _isDarkTheme ? "#323232" : "#FFFFFF");
            string bgBtnSec = GetActiveThemeHex("BgInput", _isDarkTheme ? "#323232" : "#FFFFFF");

            string azLabel = azureBlockedByGpo
                ? (isEn ? "☁ Azure Storage — Interactive HTML + CSV Index only (disabled by GPO)" : "☁ Azure Storage — Index HTML interactif & CSV uniquement (désactivé par GPO)")
                : (isEn ? "☁ Azure Storage — Interactive HTML Transfer Plan + CSV Index only (no copy, no ZIP)" : "☁ Azure Storage — Rapport HTML interactif & Index CSV uniquement (sans copie, sans ZIP)");

            string azDesc = isEn
                ? "Creates ONLY *_INDEX.html (interactive checklist with exact folder/file locations to copy into Azure Storage Explorer) and *_INDEX.csv in your export folder. Zero local file copy, zero ZIP."
                : "Crée UNIQUEMENT *_INDEX.html (rapport interactif avec emplacements exacts et checklist de copie vers Azure Storage Explorer) et *_INDEX.csv dans votre dossier d'export. Aucune copie locale, aucun ZIP.";

            string xaml =
"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
"Title=\"" + XmlEsc(isEn ? "TreeGauge 1.0.0 — Archiving (Folders & Files)" : "TreeGauge 1.0.0 — Archivage (Dossiers & Fichiers)") + "\" " +
"Width=\"690\" SizeToContent=\"Height\" WindowStartupLocation=\"CenterOwner\" ResizeMode=\"NoResize\" ShowInTaskbar=\"False\" Background=\"" + bgApp + "\" FontFamily=\"Segoe UI\">" +
"<Window.Resources>" + BuildWizardButtonStyleXaml(_isDarkTheme) + "</Window.Resources>" +
"<StackPanel Margin=\"16\">" +
"<Border Background=\"" + bgHeader + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,10\" Margin=\"0,0,0,10\"><StackPanel>" +
"<DockPanel><StackPanel Orientation=\"Horizontal\" DockPanel.Dock=\"Right\">" +
"<Button x:Name=\"BtnArchAddFolder\" Content=\"" + XmlEsc(isEn ? "+ Add folder..." : "+ Dossier...") + "\" Padding=\"8,3\" Margin=\"0,0,5,0\" Background=\"" + bgBtnSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontSize=\"11\" Cursor=\"Hand\"/>" +
"<Button x:Name=\"BtnArchAddFiles\" Content=\"" + XmlEsc(isEn ? "+ Add files..." : "+ Fichiers...") + "\" Padding=\"8,3\" Margin=\"0,0,5,0\" Background=\"" + bgBtnSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontSize=\"11\" Cursor=\"Hand\"/>" +
"<Button x:Name=\"BtnArchRemoveTarget\" Content=\"" + XmlEsc(isEn ? "✕ Remove" : "✕ Retirer") + "\" Padding=\"8,3\" Background=\"" + bgBtnSec + "\" Foreground=\"#EF4444\" BorderBrush=\"" + bdCard + "\" FontSize=\"11\" Cursor=\"Hand\"/>" +
"</StackPanel>" +
"<TextBlock x:Name=\"DlgArchTitle\" Text=\"" + XmlEsc(isEn ? "Folders & Files Selection to Archive" : "Sélection des dossiers et/ou fichiers à archiver") + "\" FontSize=\"14\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" VerticalAlignment=\"Center\"/></DockPanel>" +
"<TextBlock x:Name=\"DlgArchSummary\" Text=\"\" FontSize=\"12\" FontWeight=\"SemiBold\" Foreground=\"#2563EB\" Margin=\"0,4,0,6\"/>" +
"<ListBox x:Name=\"LstArchDlgTargets\" Height=\"92\" SelectionMode=\"Extended\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontFamily=\"Consolas\" FontSize=\"11\"/>" +
"</StackPanel></Border>" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,10\" Margin=\"0,0,0,10\"><StackPanel>" +
"<RadioButton x:Name=\"RbArchModeAzure\" GroupName=\"ArchActionMode\" IsChecked=\"" + (azureBlockedByGpo ? "False" : "True") + "\" IsEnabled=\"" + (azureBlockedByGpo ? "False" : "True") + "\" Foreground=\"#0284C7\" FontWeight=\"Bold\" Margin=\"0,0,0,2\" Content=\"" + XmlEsc(azLabel) + "\"/>" +
"<TextBlock Text=\"" + XmlEsc(azDesc) + "\" FontSize=\"11\" Foreground=\"" + fgMut + "\" Margin=\"22,0,0,8\" TextWrapping=\"Wrap\"/>" +
"<RadioButton x:Name=\"RbArchModeCopy\" GroupName=\"ArchActionMode\" IsChecked=\"" + (azureBlockedByGpo ? "True" : "False") + "\" Foreground=\"" + fgPri + "\" FontWeight=\"SemiBold\" Margin=\"0,0,0,2\" Content=\"" + XmlEsc(isEn ? "Safe Local Copy to an archive folder (recommended — keeps originals intact)" : "Copie locale sécurisée vers un dossier d'archive (recommandé — originaux intacts)") + "\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Keeps original files untouched in their current location and generates a CSV manifest & copy-only restore script." : "Conserve les fichiers originaux intacts à leur emplacement actuel et génère un manifeste CSV + script de restauration par copie.") + "\" FontSize=\"11\" Foreground=\"" + fgMut + "\" Margin=\"22,0,0,6\" TextWrapping=\"Wrap\"/>" +
"<RadioButton x:Name=\"RbArchModeZip\" GroupName=\"ArchActionMode\" Foreground=\"" + fgPri + "\" FontWeight=\"SemiBold\" Margin=\"0,0,0,2\" Content=\"" + XmlEsc(isEn ? "🗜 Local Fast ZIP archive (.zip)" : "🗜 Compression locale dans une archive ZIP rapide (.zip)") + "\"/>" +
"<CheckBox x:Name=\"ChkArchDeleteAfterZip\" IsEnabled=\"False\" IsChecked=\"False\" Margin=\"22,2,0,0\" Foreground=\"" + fgSec + "\" Content=\"" + XmlEsc(isEn ? "Send originals to Recycle Bin after verified ZIP creation" : "Envoyer les originaux vers la Corbeille après création vérifiée du ZIP") + "\"/>" +
"</StackPanel></Border>" +
"<StackPanel x:Name=\"PanelArchDlgLocalDest\" Visibility=\"Collapsed\" Margin=\"0,0,0,10\">" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Local archive destination folder:" : "Dossier de destination de l'archive locale :") + "\" FontWeight=\"Bold\" FontSize=\"12\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,5\"/>" +
"<DockPanel><Button x:Name=\"BtnArchDlgNewDir\" DockPanel.Dock=\"Right\" Padding=\"10,5\" Margin=\"6,0,0,0\" Background=\"" + bgBtnSec + "\" Foreground=\"#059669\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" Cursor=\"Hand\"><StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\"><Image Source=\"{StaticResource Win11ShellFolderImg}\" Width=\"14\" Height=\"14\" Margin=\"0,0,5,0\" RenderOptions.BitmapScalingMode=\"HighQuality\"/><TextBlock Text=\"" + XmlEsc(isEn ? "+ New folder" : "+ Nouveau dossier") + "\" VerticalAlignment=\"Center\"/></StackPanel></Button>" +
"<Button x:Name=\"BtnArchDlgBrowse\" DockPanel.Dock=\"Right\" Padding=\"10,5\" Margin=\"8,0,0,0\" Background=\"" + bgBtnSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" Cursor=\"Hand\"><StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\"><Image Source=\"{StaticResource Win11ShellFolderImg}\" Width=\"14\" Height=\"14\" Margin=\"0,0,5,0\" RenderOptions.BitmapScalingMode=\"HighQuality\"/><TextBlock Text=\"" + XmlEsc(isEn ? "Browse..." : "Parcourir...") + "\" VerticalAlignment=\"Center\"/></StackPanel></Button>" +
"<TextBox x:Name=\"TxtArchDlgDest\" Height=\"28\" Padding=\"8,3\" VerticalContentAlignment=\"Center\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\"/></DockPanel></StackPanel>" +
"<Border x:Name=\"PanelArchDlgAzure\" Visibility=\"Visible\" Background=\"" + bgAzCard + "\" BorderBrush=\"" + bdAz + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,10\" Margin=\"0,0,0,10\"><StackPanel>" +
"<Border Background=\"" + bgAzInfo + "\" BorderBrush=\"" + bdAz + "\" BorderThickness=\"1\" CornerRadius=\"6\" Padding=\"9,6\" Margin=\"0,0,0,6\">" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "✨ Direct Azure workflow: TreeGauge creates ONLY index_YYYYMMDD_HHMMSS.html (interactive transfer explorer + folder index) and .csv. No files are copied or zipped locally." : "✨ Mode Azure direct : TreeGauge crée UNIQUEMENT le fichier d'index HTML (explorateur interactif de transfert + index par dossier) et le fichier CSV. Aucune copie locale, aucun ZIP.") + "\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\"/></Border>" +
"<Border x:Name=\"BrdArchTreeAdvice\" Background=\"" + bgAdvice + "\" BorderBrush=\"" + bdAdvice + "\" BorderThickness=\"1.2\" CornerRadius=\"6\" Padding=\"9,6\" Margin=\"0,0,0,8\">" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "💡 Archiving tip: keep the exact same folder hierarchy in Azure Storage as on your original storage so future searches and restores remain fast and straightforward." : "💡 Conseil d'archivage : conservez la même arborescence de dossiers dans Azure Storage que sur vos données d'origine afin de faciliter toutes vos recherches et restaurations futures.") + "\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgAdvice + "\" TextWrapping=\"Wrap\"/></Border>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Index file name (default « index » — archiving timestamp is always appended automatically):" : "Nom du fichier d'index (par défaut « index » — l'horodatage est toujours ajouté automatiquement) :") + "\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,4\"/>" +
"<TextBox x:Name=\"TxtArchDlgIndexPrefix\" Height=\"28\" Padding=\"8,3\" VerticalContentAlignment=\"Center\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" Text=\"index\"/>" +
"<TextBlock x:Name=\"LblArchDlgIndexPreview\" Text=\"\" FontSize=\"11\" FontFamily=\"Consolas\" Foreground=\"#0284C7\" Margin=\"0,3,0,8\" TextTrimming=\"CharacterEllipsis\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Output folder for HTML & CSV index (default from ⚙ Settings):" : "Dossier de sortie pour les fichiers d'index HTML & CSV (défini dans ⚙ Réglages) :") + "\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,4\"/>" +
"<DockPanel Margin=\"0,0,0,8\"><Button x:Name=\"BtnArchDlgSeNewDir\" DockPanel.Dock=\"Right\" Padding=\"10,4\" Margin=\"6,0,0,0\" Background=\"" + bgBtnSec + "\" Foreground=\"#059669\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" Cursor=\"Hand\"><StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\"><Image Source=\"{StaticResource Win11ShellFolderImg}\" Width=\"14\" Height=\"14\" Margin=\"0,0,5,0\" RenderOptions.BitmapScalingMode=\"HighQuality\"/><TextBlock Text=\"" + XmlEsc(isEn ? "+ New folder" : "+ Nouveau dossier") + "\" VerticalAlignment=\"Center\"/></StackPanel></Button>" +
"<Button x:Name=\"BtnArchDlgSeStageBrowse\" DockPanel.Dock=\"Right\" Padding=\"10,4\" Margin=\"8,0,0,0\" Background=\"" + bgBtnSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" Cursor=\"Hand\"><StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\"><Image Source=\"{StaticResource Win11ShellFolderImg}\" Width=\"14\" Height=\"14\" Margin=\"0,0,5,0\" RenderOptions.BitmapScalingMode=\"HighQuality\"/><TextBlock Text=\"" + XmlEsc(isEn ? "Browse..." : "Parcourir...") + "\" VerticalAlignment=\"Center\"/></StackPanel></Button>" +
"<TextBox x:Name=\"TxtArchDlgSeStageDir\" Height=\"28\" Padding=\"8,3\" VerticalContentAlignment=\"Center\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\"/></DockPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Azure Storage Explorer executable (optional — Authenticode verified if set):" : "Exécutable StorageExplorer.exe (optionnel — signature Microsoft vérifiée si renseigné) :") + "\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,4\"/>" +
"<DockPanel Margin=\"0,0,0,3\"><Button x:Name=\"BtnArchDlgSeBrowse\" DockPanel.Dock=\"Right\" Padding=\"10,4\" Margin=\"8,0,0,0\" Background=\"" + bgBtnSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" Cursor=\"Hand\"><StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\"><Image Source=\"{StaticResource Win11ShellFolderImg}\" Width=\"14\" Height=\"14\" Margin=\"0,0,5,0\" RenderOptions.BitmapScalingMode=\"HighQuality\"/><TextBlock Text=\"" + XmlEsc(isEn ? "Browse..." : "Parcourir...") + "\" VerticalAlignment=\"Center\"/></StackPanel></Button>" +
"<TextBox x:Name=\"TxtArchDlgSeExe\" Height=\"28\" Padding=\"8,3\" VerticalContentAlignment=\"Center\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\"/></DockPanel>" +
"<TextBlock x:Name=\"LblArchDlgSeStatus\" Text=\"\" FontSize=\"11\" Foreground=\"" + fgMut + "\" Margin=\"0,0,0,6\" TextWrapping=\"Wrap\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Optional direct link to Azure container (storageexplorer://...):" : "Lien direct optionnel vers le conteneur Azure (storageexplorer://...) :") + "\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,4\"/>" +
"<TextBox x:Name=\"TxtArchDlgSeDeepLink\" Height=\"26\" Padding=\"8,3\" VerticalContentAlignment=\"Center\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\"/>" +
"</StackPanel></Border>" +
"<Border x:Name=\"PanelArchDlgLocalOpts\" Visibility=\"Collapsed\" Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,9\" Margin=\"0,0,0,10\"><StackPanel>" +
"<CheckBox x:Name=\"ChkArchDlgPreserveTree\" IsChecked=\"True\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,6\" Content=\"" + XmlEsc(isEn ? "Preserve relative subfolder hierarchy" : "Conserver l'arborescence relative des sous-dossiers") + "\"/>" +
"<CheckBox x:Name=\"ChkArchDlgManifest\" IsChecked=\"True\" Foreground=\"" + fgPri + "\" Content=\"" + XmlEsc(isEn ? "Generate CSV manifest & copy-only restore script" : "Générer le manifeste CSV et le script de restauration (copie uniquement)") + "\"/></StackPanel></Border>" +
"<DockPanel><StackPanel Orientation=\"Horizontal\" DockPanel.Dock=\"Right\">" +
"<Button x:Name=\"BtnArchDlgCancel\" Content=\"" + XmlEsc(isEn ? "Cancel" : "Annuler") + "\" Width=\"96\" Height=\"32\" Margin=\"0,0,8,0\" Background=\"" + bgBtnSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" IsCancel=\"True\"/>" +
"<Button x:Name=\"BtnArchDlgOk\" Content=\"" + XmlEsc(isEn ? "☁ Generate HTML + CSV Index" : "☁ Générer Index HTML & CSV") + "\" Padding=\"14,0\" Height=\"32\" Background=\"#2563EB\" Foreground=\"#FFFFFF\" BorderBrush=\"#1D4ED8\" FontWeight=\"SemiBold\" IsDefault=\"True\"/></StackPanel>" +
"<TextBlock x:Name=\"DlgArchErr\" Text=\"\" Foreground=\"#EF4444\" FontSize=\"11.5\" VerticalAlignment=\"Center\" TextWrapping=\"Wrap\"/></DockPanel>" +
"</StackPanel></Window>";

            var dlg = Program.LoadXamlWindow(xaml);
            if (MainWindow.IsVisible) dlg.Owner = MainWindow;
            dlg.SourceInitialized += delegate { try { IntPtr h = new WindowInteropHelper(dlg).Handle; if (h != IntPtr.Zero) ThemeHelper.SetTitleBarDarkMode(h, _isDarkTheme); } catch { } };

            var lblSum = dlg.FindName("DlgArchSummary") as TextBlock;
            var lstTargets = dlg.FindName("LstArchDlgTargets") as ListBox;
            var btnAddDir = dlg.FindName("BtnArchAddFolder") as Button;
            var btnAddFiles = dlg.FindName("BtnArchAddFiles") as Button;
            var btnRemT = dlg.FindName("BtnArchRemoveTarget") as Button;
            var rbMove = dlg.FindName("RbArchModeMove") as RadioButton;
            var rbCopy = dlg.FindName("RbArchModeCopy") as RadioButton;
            var rbZip = dlg.FindName("RbArchModeZip") as RadioButton;
            var rbAzure = dlg.FindName("RbArchModeAzure") as RadioButton;
            var chkDelZ = dlg.FindName("ChkArchDeleteAfterZip") as CheckBox;
            var pnlLocal = dlg.FindName("PanelArchDlgLocalDest") as UIElement;
            var pnlLocalOpts = dlg.FindName("PanelArchDlgLocalOpts") as UIElement;
            var pnlAzure = dlg.FindName("PanelArchDlgAzure") as UIElement;
            var txtSeExe = dlg.FindName("TxtArchDlgSeExe") as TextBox;
            var btnSeBrw = dlg.FindName("BtnArchDlgSeBrowse") as Button;
            var lblSeSt = dlg.FindName("LblArchDlgSeStatus") as TextBlock;
            var txtSeStage = dlg.FindName("TxtArchDlgSeStageDir") as TextBox;
            var btnSeStage = dlg.FindName("BtnArchDlgSeStageBrowse") as Button;
            var btnSeNewDir = dlg.FindName("BtnArchDlgSeNewDir") as Button;
            var txtIdxPrefix = dlg.FindName("TxtArchDlgIndexPrefix") as TextBox;
            var lblIdxPrev = dlg.FindName("LblArchDlgIndexPreview") as TextBlock;
            var txtSeLink = dlg.FindName("TxtArchDlgSeDeepLink") as TextBox;
            var txtDest = dlg.FindName("TxtArchDlgDest") as TextBox;
            var btnBrw = dlg.FindName("BtnArchDlgBrowse") as Button;
            var btnNewDir = dlg.FindName("BtnArchDlgNewDir") as Button;
            var chkTree = dlg.FindName("ChkArchDlgPreserveTree") as CheckBox;
            var chkMan = dlg.FindName("ChkArchDlgManifest") as CheckBox;
            var lblErr = dlg.FindName("DlgArchErr") as TextBlock;
            var btnOk = dlg.FindName("BtnArchDlgOk") as Button;

            Action refreshTargetList = delegate
            {
                if (lstTargets != null)
                {
                    lstTargets.Items.Clear();
                    const int maxPreview = 400;
                    int shown = 0;
                    for (int i = 0; i < foldersList.Count && shown < maxPreview; i++, shown++)
                    {
                        var spF = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                        var icoF = FileIconResourceHelper.CreateWin11DriveOrFolderIcon(foldersList[i]);
                        icoF.Margin = new Thickness(0, 0, 6, 0);
                        spF.Children.Add(icoF);
                        spF.Children.Add(new TextBlock { Text = foldersList[i], VerticalAlignment = VerticalAlignment.Center });
                        lstTargets.Items.Add(new ListBoxItem { Content = spF, Tag = "D|" + foldersList[i] });
                    }
                    for (int i = 0; i < filesList.Count && shown < maxPreview; i++, shown++)
                    {
                        var spFi = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                        var icoFi = FileIconResourceHelper.CreateWin11FileIcon(filesList[i]);
                        icoFi.Margin = new Thickness(0, 0, 6, 0);
                        spFi.Children.Add(icoFi);
                        spFi.Children.Add(new TextBlock { Text = filesList[i], VerticalAlignment = VerticalAlignment.Center });
                        lstTargets.Items.Add(new ListBoxItem { Content = spFi, Tag = "F|" + filesList[i] });
                    }
                    int totalTargets = foldersList.Count + filesList.Count;
                    if (totalTargets > maxPreview)
                    {
                        int hidden = totalTargets - maxPreview;
                        lstTargets.Items.Add(isEn
                            ? ("... +" + hidden.ToString("N0") + " more item(s) — ALL " + totalTargets.ToString("N0") + " items will be included in the index")
                            : ("... +" + hidden.ToString("N0") + " autre(s) élément(s) — TOUS les " + totalTargets.ToString("N0") + " éléments seront inclus dans l'index"));
                    }
                }
                if (lblSum != null)
                {
                    string extraVol = initialBytes > 0 ? ("  •  ~" + FormatSize(initialBytes)) : "";
                    lblSum.Text = isEn
                        ? (foldersList.Count.ToString("N0") + " folder(s)  +  " + filesList.Count.ToString("N0") + " individual file(s)" + extraVol + (string.IsNullOrWhiteSpace(contextLabel) ? "" : "  (" + contextLabel + ")"))
                        : (foldersList.Count.ToString("N0") + " dossier(s)  +  " + filesList.Count.ToString("N0") + " fichier(s) individuel(s)" + extraVol + (string.IsNullOrWhiteSpace(contextLabel) ? "" : "  (" + contextLabel + ")"));
                }
            };
            refreshTargetList();

            if (btnAddDir != null) btnAddDir.Click += delegate
            {
                string picked = PickModernFolder(dlg,
                    isEn ? "Select a folder to add to this archive batch" : "Sélectionner un dossier à ajouter au lot d'archivage",
                    _activeNode != null ? _activeNode.FullPath : "");
                if (!string.IsNullOrWhiteSpace(picked))
                {
                    string p = Path.GetFullPath(picked);
                    if (p.Length > 3) p = p.TrimEnd('\\');
                    if (foldersSet.Add(p)) foldersList.Add(p);
                    refreshTargetList();
                }
            };

            if (btnAddFiles != null) btnAddFiles.Click += delegate
            {
                var ofd = new System.Windows.Forms.OpenFileDialog { Multiselect = true, Title = isEn ? "Select one or more files to add" : "Sélectionnez un ou plusieurs fichiers à ajouter" };
                if (_activeNode != null && Directory.Exists(_activeNode.FullPath)) ofd.InitialDirectory = _activeNode.FullPath;
                if (ofd.ShowDialog() == System.Windows.Forms.DialogResult.OK && ofd.FileNames != null)
                {
                    foreach (var fn in ofd.FileNames)
                        if (!string.IsNullOrWhiteSpace(fn) && filesSet.Add(fn))
                            filesList.Add(fn);
                    refreshTargetList();
                }
            };

            if (btnRemT != null) btnRemT.Click += delegate
            {
                if (lstTargets == null || lstTargets.SelectedItems.Count == 0) return;
                var toRem = new List<string>();
                foreach (var it in lstTargets.SelectedItems)
                {
                    var lbi = it as ListBoxItem;
                    toRem.Add(lbi != null && lbi.Tag != null ? Convert.ToString(lbi.Tag) : Convert.ToString(it));
                }
                foreach (var s in toRem)
                {
                    if (s.StartsWith("D|", StringComparison.Ordinal)) { string p = s.Substring(2); foldersSet.Remove(p); foldersList.RemoveAll(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase)); }
                    else if (s.StartsWith("F|", StringComparison.Ordinal)) { string p = s.Substring(2); filesSet.Remove(p); filesList.RemoveAll(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase)); }
                }
                refreshTargetList();
            };

            if (txtDest != null && !string.IsNullOrWhiteSpace(_lastArchiveDestDir)) txtDest.Text = _lastArchiveDestDir;
            if (txtSeLink != null && !string.IsNullOrWhiteSpace(_lastStorageExplorerLink)) txtSeLink.Text = _lastStorageExplorerLink;
            if (txtSeStage != null) txtSeStage.Text = !string.IsNullOrWhiteSpace(_globalExportDir)
                ? _globalExportDir
                : (!string.IsNullOrWhiteSpace(_lastAzureStageDir) ? _lastAzureStageDir : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "TreeGauge_Azure_Index"));

            string detSe = (!string.IsNullOrWhiteSpace(_lastStorageExplorerExe) && File.Exists(_lastStorageExplorerExe)) ? _lastStorageExplorerExe : ArchiveActionEngine.FindStorageExplorerExecutable();
            if (!string.IsNullOrWhiteSpace(detSe))
            {
                if (txtSeExe != null) txtSeExe.Text = detSe;
                string vErr;
                bool sigOk = AuthenticodeVerifier.VerifyMicrosoftSignedExecutable(detSe, out vErr);
                if (lblSeSt != null)
                {
                    lblSeSt.Text = sigOk
                        ? (isEn ? "✅ Microsoft Azure Storage Explorer detected (Authenticode Microsoft signature verified)." : "✅ Microsoft Azure Storage Explorer détecté (signature Authenticode Microsoft vérifiée).")
                        : (isEn ? ("⚠ Detected binary failed verification: " + vErr) : ("⚠ Vérification Authenticode échouée : " + vErr));
                    lblSeSt.Foreground = HexBrush(sigOk ? "#059669" : "#D97706");
                }
            }
            else if (lblSeSt != null)
            {
                lblSeSt.Text = isEn ? "ℹ️ StorageExplorer.exe not set (optional — INDEX.html & INDEX.csv will still be generated and opened)." : "ℹ️ StorageExplorer.exe non détecté (optionnel — INDEX.html et INDEX.csv seront générés et ouverts normalement).";
                lblSeSt.Foreground = HexBrush(fgMut);
            }

            Action syncUi = delegate
            {
                bool isZ = rbZip != null && rbZip.IsChecked == true;
                bool isAz = !azureBlockedByGpo && rbAzure != null && rbAzure.IsChecked == true;
                if (chkDelZ != null) { chkDelZ.IsEnabled = isZ; if (!isZ) chkDelZ.IsChecked = false; }
                if (pnlLocal != null) pnlLocal.Visibility = isAz ? Visibility.Collapsed : Visibility.Visible;
                if (pnlLocalOpts != null) pnlLocalOpts.Visibility = isAz ? Visibility.Collapsed : Visibility.Visible;
                if (pnlAzure != null) pnlAzure.Visibility = isAz ? Visibility.Visible : Visibility.Collapsed;
                if (btnOk != null) btnOk.Content = isAz
                    ? (isEn ? "☁ Generate HTML + CSV Index" : "☁ Générer Index HTML & CSV")
                    : (isEn ? "📦 Start local archiving" : "📦 Lancer l'archivage local");
                if (lblErr != null) lblErr.Text = "";
            };
            if (rbMove != null) rbMove.Checked += delegate { syncUi(); };
            if (rbCopy != null) rbCopy.Checked += delegate { syncUi(); };
            if (rbZip != null) rbZip.Checked += delegate { syncUi(); };
            if (rbAzure != null) rbAzure.Checked += delegate { syncUi(); };
            syncUi();

            if (btnSeBrw != null) btnSeBrw.Click += delegate
            {
                var ofd = new System.Windows.Forms.OpenFileDialog { Filter = "Azure Storage Explorer|StorageExplorer.exe" };
                if (ofd.ShowDialog() == System.Windows.Forms.DialogResult.OK && txtSeExe != null)
                {
                    txtSeExe.Text = ofd.FileName;
                    string vErr;
                    bool sigOk = AuthenticodeVerifier.VerifyMicrosoftSignedExecutable(ofd.FileName, out vErr);
                    if (lblSeSt != null)
                    {
                        lblSeSt.Text = sigOk ? "✅ Signature Microsoft vérifiée." : ("❌ " + vErr);
                        lblSeSt.Foreground = HexBrush(sigOk ? "#059669" : "#EF4444");
                    }
                }
            };
            Action updateIndexPreview = delegate
            {
                if (lblIdxPrev == null) return;
                string rawP = txtIdxPrefix != null ? (txtIdxPrefix.Text ?? "").Trim() : "index";
                string cleanP = string.IsNullOrWhiteSpace(rawP) ? "index" : new string(rawP.Select(c => (c < 32 || c == ' ' || c == '.' || Path.GetInvalidFileNameChars().Contains(c)) ? '_' : c).ToArray()).Trim('_');
                if (string.IsNullOrWhiteSpace(cleanP)) cleanP = "index";
                string ts = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                lblIdxPrev.Text = (isEn ? "Preview: " : "Aperçu : ") + cleanP + "_" + ts + ".html  &  " + cleanP + "_" + ts + ".csv";
            };
            if (txtIdxPrefix != null) txtIdxPrefix.TextChanged += delegate { updateIndexPreview(); };
            updateIndexPreview();

            if (btnSeStage != null) btnSeStage.Click += delegate
            {
                string picked = PickModernFolder(dlg, isEn ? "Select index output folder" : "Sélectionner le dossier d'enregistrement de l'index", txtSeStage != null ? txtSeStage.Text : "");
                if (!string.IsNullOrWhiteSpace(picked) && txtSeStage != null) txtSeStage.Text = picked;
            };
            if (btnSeNewDir != null) btnSeNewDir.Click += delegate
            {
                string cur = txtSeStage != null ? txtSeStage.Text : "";
                string created = ShowCreateSubFolderDialog(dlg, cur);
                if (!string.IsNullOrWhiteSpace(created) && txtSeStage != null) txtSeStage.Text = created;
            };
            if (btnBrw != null) btnBrw.Click += delegate
            {
                string picked = PickModernFolder(dlg, isEn ? "Select destination folder" : "Sélectionner le dossier de destination", txtDest != null ? txtDest.Text : "");
                if (!string.IsNullOrWhiteSpace(picked) && txtDest != null) txtDest.Text = picked;
            };
            if (btnNewDir != null) btnNewDir.Click += delegate
            {
                string cur = txtDest != null ? txtDest.Text : "";
                string created = ShowCreateSubFolderDialog(dlg, cur);
                if (!string.IsNullOrWhiteSpace(created) && txtDest != null) txtDest.Text = created;
            };

            ArchiveDialogOptions result = null;
            if (btnOk != null) btnOk.Click += delegate
            {
                if (foldersList.Count == 0 && filesList.Count == 0)
                {
                    if (lblErr != null) lblErr.Text = isEn ? "Add at least one folder or file." : "Ajoutez au moins un dossier ou un fichier.";
                    return;
                }

                bool isAz = rbAzure != null && rbAzure.IsChecked == true;
                if (isAz)
                {
                    if (TreeGaugePolicy.IsAzureDisabled)
                    { if (lblErr != null) lblErr.Text = isEn ? "Azure archiving is disabled by GPO policy." : "L'archivage Azure est désactivé par stratégie GPO."; return; }
                    string seExe = txtSeExe != null ? (txtSeExe.Text ?? "").Trim() : "";
                    string seLink = txtSeLink != null ? (txtSeLink.Text ?? "").Trim() : "";
                    if (!string.IsNullOrWhiteSpace(seLink) && !ArchiveActionEngine.ValidateStorageExplorerDeepLink(seLink))
                    { if (lblErr != null) lblErr.Text = isEn ? "Invalid storageexplorer:// link." : "Lien direct storageexplorer:// invalide."; return; }
                    if (!string.IsNullOrWhiteSpace(seExe))
                    {
                        string authErr = "";
                        if (!AuthenticodeVerifier.VerifyMicrosoftSignedExecutable(seExe, out authErr))
                        {
                            if (lblErr != null) lblErr.Text = authErr;
                            return;
                        }
                    }
                    string stageDir = txtSeStage != null ? (txtSeStage.Text ?? "").Trim() : "";
                    if (string.IsNullOrWhiteSpace(stageDir))
                    { if (lblErr != null) lblErr.Text = isEn ? "Choose an output folder for INDEX.html & INDEX.csv." : "Choisissez un dossier de sortie pour INDEX.html & INDEX.csv."; return; }

                    string idxPrefix = txtIdxPrefix != null ? (txtIdxPrefix.Text ?? "").Trim() : "index";
                    if (string.IsNullOrWhiteSpace(idxPrefix)) idxPrefix = "index";

                    _lastStorageExplorerExe = seExe;
                    _lastStorageExplorerLink = seLink;
                    _lastAzureStageDir = stageDir;
                    result = new ArchiveDialogOptions
                    {
                        Mode = "AzureStorageExplorer",
                        DestRoot = stageDir,
                        SeExePath = seExe,
                        SeDeepLink = seLink,
                        IndexFilePrefix = idxPrefix,
                        PreserveTree = true,
                        GenerateManifest = true,
                        SelectedFolders = new List<string>(foldersList),
                        SelectedFiles = new List<string>(filesList)
                    };
                    dlg.DialogResult = true; dlg.Close(); return;
                }

                string dest = txtDest != null ? (txtDest.Text ?? "").Trim() : "";
                if (string.IsNullOrWhiteSpace(dest)) { if (lblErr != null) lblErr.Text = isEn ? "Choose a destination folder." : "Choisissez un dossier de destination."; return; }
                string usbBlockErr;
                if (!MirrorSafetyEngine.ValidateEnterpriseStorageDestination(dest, isEn, out usbBlockErr))
                {
                    if (lblErr != null) lblErr.Text = usbBlockErr;
                    return;
                }
                string mode = (rbZip != null && rbZip.IsChecked == true) ? "Zip" : "Copy";
                _lastArchiveDestDir = dest;
                result = new ArchiveDialogOptions
                {
                    Mode = mode, DestRoot = dest, PreserveTree = chkTree != null && chkTree.IsChecked == true,
                    GenerateManifest = chkMan != null && chkMan.IsChecked == true,
                    DeleteAfterZip = (mode == "Zip" && chkDelZ != null && chkDelZ.IsChecked == true),
                    SelectedFolders = new List<string>(foldersList),
                    SelectedFiles = new List<string>(filesList)
                };
                dlg.DialogResult = true; dlg.Close();
            };

            return dlg.ShowDialog() == true ? result : null;
        }

        private void ResetArchProgressUi()
        {
            var p = Ctrl<UIElement>("ArchProgressPanel"); if (p != null) p.Visibility = Visibility.Collapsed;
            SetEnabled("BtnArchAction", _archFilteredFiles != null && _archFilteredFiles.Count > 0);
            SetEnabled("BtnArchFullFolder", true);
            SetEnabled("BtnArchCancel", true);
            UpdateArchCombinedSummary();
            HideBottomProgress();
        }

        private void OnArchTimerTick(object sender, EventArgs e)
        {
            var job = _archJob;
            if (job == null) { _archTimer.Stop(); ResetArchProgressUi(); return; }

            double pct = job.ProgressPercent;
            double elapsedSec = Math.Max(0.1, _archStopwatch.Elapsed.TotalSeconds);
            string elStr = _archStopwatch.Elapsed.ToString(@"mm\:ss");
            long procB = job.ProcessedBytes, totB = job.TotalBytes;
            double speedMb = procB > 0 ? Math.Round((procB / 1048576.0) / elapsedSec, 1) : 0.0;
            string speedTxt = speedMb > 0 ? (speedMb + " Mo/s") : "—";
            string curTxt = !string.IsNullOrWhiteSpace(job.CurrentFile) ? ("  •  " + job.CurrentFile) : "";

            var apb = Ctrl<ProgressBar>("ArchProgressBar"); if (apb != null) apb.Value = pct;
            SetText("LblArchProgressPct", string.Format("{0:0} %", Math.Floor(pct)));
            SetText("LblArchProgressStage", job.PhaseLabel);
            SetText("LblArchProgressDetail", job.ProcessedFiles + " / " + job.TotalFiles + " fichiers  •  " + FormatSize(procB) + " / " + FormatSize(totB) + "  •  " + speedTxt + "  •  " + elStr + curTxt);
            var spb = Ctrl<ProgressBar>("ScanProgressBar");
            if (spb != null) { spb.Visibility = Visibility.Visible; spb.IsIndeterminate = false; spb.Minimum = 0; spb.Maximum = 100; spb.Value = pct; }
            SetStatus(job.PhaseLabel + " — " + string.Format("{0:0} %", Math.Floor(pct)) + " (" + job.ProcessedFiles + "/" + job.TotalFiles + " fichiers, " + speedTxt + ", " + elStr + ")");

            if (!job.TaskHandle.IsCompleted) return;

            _archTimer.Stop(); _archStopwatch.Stop();
            var meta = _archJobMeta; _archJob = null; _archJobMeta = null;
            ResetArchProgressUi();

            ArchiveActionResult res;
            try { res = job.TaskHandle.GetAwaiter().GetResult(); }
            catch (Exception ex)
            {
                SetStatus("Erreur lors de l'archivage : " + ex.Message);
                MessageBox.Show("Erreur lors de l'archivage :\n" + ex.Message, "TreeGauge 1.0.0 — Erreur d'archivage", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var opts = meta.Opts;
            WriteDeleteAuditBatch(res.Items, meta.ModeLabel, "Archivage");
            var succeededSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var mi in res.Items) if (mi.Succeeded) succeededSet.Add(mi.SourcePath);

            var removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (opts.Mode == "Move" || opts.Mode == "MirrorMove") { foreach (var p in succeededSet) removed.Add(p); }
            else if (opts.Mode == "Zip" && opts.DeleteAfterZip && !res.WasCancelled && succeededSet.Count > 0 && !string.IsNullOrWhiteSpace(res.ZipFilePath) && File.Exists(res.ZipFilePath))
            {
                var arr = succeededSet.ToArray();
                var conf = ConfirmTreeGaugeDeletion(arr, arr.Length + " fichier(s) originaux déjà compressés dans " + res.ZipFilePath, "Archivage ZIP");
                if (conf.Confirmed)
                {
                    foreach (var sp in arr)
                    {
                        string delErr;
                        if (SafeDeleteToRecycleBin(sp, false, out delErr)) removed.Add(sp);
                    }
                }
            }

            if (removed.Count > 0 && _activeNode != null)
            {
                ArchiveActionEngine.RemovePathsFromTree(GetRootOfNode(_activeNode), removed);
                InvalidateAnalysisCaches();
                UpdateSummaryBar(_activeNode);
                UpdateActiveTab();
            }

            string stateTitle = res.WasCancelled ? (meta.ModeLabel + " interrompu") : (res.ErrorCount > 0 && res.SucceededCount == 0) ? (meta.ModeLabel + " en échec") : (meta.ModeLabel + " terminé");
            SetStatus(stateTitle + " en " + elStr + " : " + res.SucceededCount + " fichier(s) (" + FormatSize(res.ProcessedBytes) + "), " + res.ErrorCount + " erreur(s).");

            var lines = new List<string>
            {
                stateTitle + " (" + elStr + ")", "",
                "• Fichiers indexés / traités : " + res.SucceededCount + " (" + FormatSize(res.ProcessedBytes) + ")",
                "• Erreurs : " + res.ErrorCount
            };
            if (opts.Mode == "AzureStorageExplorer")
            {
                bool isEn = (_uiLanguage == "en");
                if (!string.IsNullOrWhiteSpace(res.IndexHtmlPath)) lines.Add("• Rapport HTML interactif (Plan de transfert & Index) : " + res.IndexHtmlPath);
                if (!string.IsNullOrWhiteSpace(res.IndexCsvPath)) lines.Add("• Index CSV complet : " + res.IndexCsvPath);
                if (!res.WasCancelled && res.SucceededCount > 0)
                {
                    InvokeOpenAzureStorageExplorer(opts.SeExePath, opts.SeDeepLink, res.DestinationRoot, res.IndexHtmlPath ?? "");
                    lines.Add("");
                    if (isEn)
                    {
                        lines.Add("Zero local file copied, zero ZIP created.");
                        lines.Add("1. The interactive HTML report has been opened with your top-level folders (click any folder to progressively expand subfolders), full Index by Folder & Global File Index.");
                        lines.Add("2. Upload the HTML and CSV index files into your Azure container for instant offline search.");
                        lines.Add("3. Tip: keep the EXACT same folder hierarchy in Azure Storage as on your original storage to make future searches easy.");
                    }
                    else
                    {
                        lines.Add("Aucune copie locale effectuée, aucun ZIP créé.");
                        lines.Add("1. Le rapport HTML interactif vient de s'ouvrir avec les dossiers de 1er niveau (cliquez sur un dossier pour déplier progressivement ses sous-dossiers), l'Index par dossier et l'Index global.");
                        lines.Add("2. Déposez les fichiers d'index HTML et CSV dans votre conteneur Azure pour consulter vos archives hors ligne.");
                        lines.Add("3. 💡 Conseil : conservez exactement la même arborescence de dossiers dans Azure Storage que sur vos données d'origine pour faciliter toutes vos recherches futures.");
                    }
                    MessageBox.Show(string.Join("\n", lines.ToArray()), "TreeGauge 1.0.0 — " + stateTitle, MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else MessageBox.Show(string.Join("\n", lines.ToArray()), "TreeGauge 1.0.0 — " + stateTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!string.IsNullOrWhiteSpace(res.ZipFilePath)) lines.Add("• Archive ZIP : " + res.ZipFilePath);
            else lines.Add("• Dossier temporaire d'archive miroir : " + res.DestinationRoot);
            if (!string.IsNullOrWhiteSpace(res.IndexHtmlPath)) lines.Add("• Index HTML interactif (format Azure Storage) : " + res.IndexHtmlPath);
            if (!string.IsNullOrWhiteSpace(res.IndexCsvPath) && !string.Equals(res.IndexCsvPath, res.ManifestCsvPath, StringComparison.OrdinalIgnoreCase))
                lines.Add("• Index CSV (format Azure Storage) : " + res.IndexCsvPath);
            if (!string.IsNullOrWhiteSpace(res.ManifestCsvPath)) lines.Add("• Manifeste / Plan CSV : " + res.ManifestCsvPath);
            if (!string.IsNullOrWhiteSpace(res.RestoreScriptPath)) lines.Add("• Script de restauration PowerShell : " + res.RestoreScriptPath);
            if (opts.Mode == "MirrorMove")
            {
                lines.Add("• Données vivantes : conservées intactes à leur emplacement d'origine.");
                lines.Add("• Étape suivante : chargez les dossiers préparés (+ index HTML/CSV) dans Azure Storage via Azure Storage Explorer.");
            }
            else if (opts.Mode == "MirrorCopy")
            {
                lines.Add("• Étape suivante : vérifiez l'arborescence temporaire puis chargez les dossiers (+ index HTML/CSV) dans Azure Storage.");
                if (opts.VerifyAndPromptDeleteAfterCopy && !res.WasCancelled && res.ErrorCount == 0 && res.SucceededCount > 0)
                    lines.Add("• Contrôle strict demandé : la fenêtre de vérification SHA-256 (niveau 1) et suppression manuelle à la source va s'ouvrir.");
            }
            else if (opts.Mode == "MirrorDryRun")
                lines.Add("• Simulation à blanc : aucun fichier déplacé ni modifié.");
            if (res.ErrorCount > 0)
            {
                var fe = res.Items.FirstOrDefault(i => !i.Succeeded && !string.IsNullOrWhiteSpace(i.ErrorMessage));
                if (fe != null) lines.Add("• Détail erreur : " + fe.ErrorMessage);
            }
            if (opts.Mode == "MirrorCopy" && opts.VerifyAndPromptDeleteAfterCopy && !res.WasCancelled && res.ErrorCount == 0 && res.SucceededCount > 0)
            {
                MessageBox.Show(string.Join("\n", lines.ToArray()), "TreeGauge 1.0.0 — " + stateTitle, MessageBoxButton.OK, MessageBoxImage.Information);
                ShowMirrorVerifyAndPurgeSourceDialog(opts.SourceRoot ?? "", res.DestinationRoot ?? opts.DestRoot ?? "", MainWindow);
            }
            else
            {
                lines.Add(""); lines.Add("Ouvrir le dossier d'archive dans l'Explorateur ?");
                if (MessageBox.Show(string.Join("\n", lines.ToArray()), "TreeGauge 1.0.0 — " + stateTitle, MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                {
                    if (!string.IsNullOrWhiteSpace(res.ZipFilePath) && File.Exists(res.ZipFilePath)) ShellHelper.OpenInExplorer(res.ZipFilePath, false);
                    else ShellHelper.OpenInExplorer(opts.DestRoot, true);
                }
            }
        }

        internal void InvokeRunArchiveAction(List<ArchiveFileItem> archiveItems, string contextLabel, string fullFolderSource)
        {
            var dirs = new List<string>();
            if (!string.IsNullOrWhiteSpace(fullFolderSource))
                dirs.Add(fullFolderSource);
            var files = (dirs.Count > 0) ? new List<ArchiveFileItem>() : (archiveItems ?? new List<ArchiveFileItem>());
            InvokeRunArchiveMulti(dirs, files, contextLabel);
        }

        internal void InvokeRunArchiveMulti(List<string> selectedFolders, List<ArchiveFileItem> selectedFiles, string contextLabel)
        {
            // Politique sécurité entreprise (0 exfiltration hors entreprise) :
            // Toute opération d'archivage passe EXCLUSIVEMENT par l'Assistant d'archivage guidé en 4 étapes
            // (disque local interne ou partage réseau UNC uniquement — USB, OneDrive, SharePoint et clouds bloqués).
            string targetDir = "";
            if (selectedFolders != null)
            {
                for (int i = 0; i < selectedFolders.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(selectedFolders[i]) && Directory.Exists(selectedFolders[i]))
                    {
                        targetDir = selectedFolders[i];
                        break;
                    }
                }
            }
            if (string.IsNullOrWhiteSpace(targetDir) && selectedFiles != null)
            {
                for (int i = 0; i < selectedFiles.Count; i++)
                {
                    if (selectedFiles[i] != null && !string.IsNullOrWhiteSpace(selectedFiles[i].FullPath))
                    {
                        string pDir = Path.GetDirectoryName(selectedFiles[i].FullPath);
                        if (!string.IsNullOrWhiteSpace(pDir) && Directory.Exists(pDir)) { targetDir = pDir; break; }
                    }
                }
            }
            InvokeMirrorArchiveWizardForFolder(targetDir);
        }

        internal void InvokeArchiveFullFolder(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath))
            {
                folderPath = PickModernFolder(MainWindow,
                    _uiLanguage == "en" ? "Select a folder for Guided Safe Archiving" : "Sélectionner un dossier pour l'Assistant d'archivage guidé",
                    _activeNode != null ? _activeNode.FullPath : "");
                if (string.IsNullOrWhiteSpace(folderPath)) return;
            }
            if (!Directory.Exists(folderPath)) { MessageBox.Show("Dossier introuvable :\n" + folderPath, "TreeGauge 1.0.0", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            InvokeMirrorArchiveWizardForFolder(folderPath);
        }

        internal void InvokeArchiveCombinedSelection()
        {
            var selFolders = new List<string>();
            var selFiles = new List<ArchiveFileItem>();
            var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var recList = GetActiveArchRecList();
            bool isExt = IsChecked("RbArchByExt");
            if (recList != null)
            {
                var checkedRecs = ArchiveReportEngine.GetSelectedRecs(recList);
                if (!isExt)
                {
                    foreach (var r in checkedRecs)
                        if (!string.IsNullOrWhiteSpace(r.Target))
                            selFolders.Add(r.Target);
                }
                else if (_archReportResult != null)
                {
                    foreach (var r in checkedRecs)
                    {
                        var sub = ArchiveReportEngine.FilterByTarget(_archReportResult.EligibleFiles, "Extension", r.Target);
                        foreach (var fi in sub) if (seenFiles.Add(fi.FullPath)) selFiles.Add(fi);
                    }
                }
            }

            if (_archFilteredFiles != null)
            {
                foreach (var fi in ArchiveReportEngine.GetSelectedItems(_archFilteredFiles))
                    if (seenFiles.Add(fi.FullPath)) selFiles.Add(fi);
            }

            if (selFolders.Count == 0 && selFiles.Count == 0)
            {
                MessageBox.Show("Cochez au moins un dossier et/ou un fichier à archiver.", "TreeGauge 1.0.0 — Archivage", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string lbl = selFolders.Count + " dossier(s) + " + selFiles.Count + " fichier(s)";
            InvokeRunArchiveMulti(selFolders, selFiles, lbl);
        }

        internal void InvokeArchiveSelectedRecommendations()
        {
            var list = GetActiveArchRecList();
            if (list == null) return;
            var sel = ArchiveReportEngine.GetSelectedRecs(list);
            if (sel.Count == 0) return;
            bool isExt = IsChecked("RbArchByExt");
            if (!isExt)
            {
                var dirs = new List<string>();
                foreach (var r in sel)
                    if (!string.IsNullOrWhiteSpace(r.Target))
                        dirs.Add(r.Target);
                if (dirs.Count > 0)
                    InvokeRunArchiveMulti(dirs, new List<ArchiveFileItem>(), dirs.Count + " dossier(s) coché(s)");
                return;
            }
            var gathered = new List<ArchiveFileItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in sel)
            {
                var sub = ArchiveReportEngine.FilterByTarget(_archReportResult.EligibleFiles, "Extension", r.Target);
                foreach (var fi in sub) if (seen.Add(fi.FullPath)) gathered.Add(fi);
            }
            if (gathered.Count > 0) InvokeRunArchiveMulti(new List<string>(), gathered, sel.Count + " extension(s) cochée(s)");
        }

        internal void InvokeDeleteArchiveFiles(List<ArchiveFileItem> items)
        {
            if (items == null || items.Count == 0) return;
            long tot = items.Sum(i => i.RawSize);
            var conf = ConfirmTreeGaugeDeletion(items.Select(i => i.FullPath).ToArray(), items.Count + " fichier(s) (" + FormatSize(tot) + ")", "Archivage");
            if (!conf.Confirmed) return;
            var rem = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int del = 0, err = 0;
            foreach (var it in items)
            {
                string delErr;
                if (SafeDeleteToRecycleBin(it.FullPath, false, out delErr))
                {
                    rem.Add(it.FullPath);
                    WriteDeleteAuditEntry(it.FullPath, it.RawSize, false, conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille", "Archivage", "OK");
                    del++;
                }
                else
                {
                    WriteDeleteAuditEntry(it.FullPath, it.RawSize, false, "BloqueSecurite", "Archivage", delErr);
                    err++;
                }
            }
            if (rem.Count > 0 && _activeNode != null)
            {
                ArchiveActionEngine.RemovePathsFromTree(GetRootOfNode(_activeNode), rem);
                InvalidateAnalysisCaches();
                UpdateSummaryBar(_activeNode);
                RenderArchiveReportTab(_activeNode, true);
            }
            SetStatus("Archivage : " + del + " fichier(s) supprimé(s) (" + err + " erreur(s)).");
        }

        internal sealed class MirrorArchiveWizardOptions
        {
            public ArchiveActionEngine.MirrorArchivePreview Preview { get; set; }
            public string DestRoot { get; set; }
            public string MirrorMode { get; set; } // "MirrorMove", "MirrorCopy", "MirrorDryRun"
            public bool MirrorAllFolders { get; set; }
            public bool PruneEmptySourceDirs { get; set; }
            public bool GenerateManifestAndIndex { get; set; }
            public bool VerifyAndPromptDeleteAfterCopy { get; set; }
        }

        internal FolderNode ShowScannedFolderTreePickerDialog(FolderNode rootNode, FolderNode initialSelection, Window ownerWin)
        {
            var roots = new List<FolderNode>();
            if (rootNode != null) roots.Add(rootNode);
            return ShowScannedFolderTreePickerDialog(roots, initialSelection, ownerWin);
        }

        internal FolderNode ShowScannedFolderTreePickerDialog(List<FolderNode> rootNodes, FolderNode initialSelection, Window ownerWin)
        {
            Func<FolderNode> getChosen;
            var dlg = BuildScannedFolderTreePickerWindow(rootNodes, initialSelection, ownerWin, out getChosen);
            return dlg.ShowDialog() == true ? getChosen() : null;
        }

        internal Window BuildScannedFolderTreePickerWindow(FolderNode rootNode, FolderNode initialSelection, Window ownerWin, out Func<FolderNode> getChosenNode)
        {
            var roots = new List<FolderNode>();
            if (rootNode != null) roots.Add(rootNode);
            return BuildScannedFolderTreePickerWindow(roots, initialSelection, ownerWin, out getChosenNode);
        }

        internal Window BuildScannedFolderTreePickerWindow(List<FolderNode> rootNodes, FolderNode initialSelection, Window ownerWin, out Func<FolderNode> getChosenNode)
        {
            var validRoots = new List<FolderNode>();
            if (rootNodes != null)
            {
                for (int i = 0; i < rootNodes.Count; i++)
                    if (rootNodes[i] != null) validRoots.Add(rootNodes[i]);
            }
            FolderNode firstRoot = validRoots.Count > 0 ? validRoots[0] : null;
            bool isEn = (_uiLanguage == "en");
            string bgApp = GetActiveThemeHex("BgApp", _isDarkTheme ? "#202020" : "#F3F5F9");
            string bgCard = GetActiveThemeHex("BgSurface", _isDarkTheme ? "#2B2B2B" : "#FFFFFF");
            string bgHdr = GetActiveThemeHex("BgHeader", _isDarkTheme ? "#252525" : "#F8FAFC");
            string bgSel = GetActiveThemeHex("BgSelected", _isDarkTheme ? "#1A3A52" : "#DBEAFE");
            string fgSel = GetActiveThemeHex("FgSelected", _isDarkTheme ? "#FFFFFF" : "#1E3A8A");
            string bdCard = GetActiveThemeHex("BorderStrong", _isDarkTheme ? "#4A4A4A" : "#CBD5E1");
            string fgPri = GetActiveThemeHex("FgPrimary", _isDarkTheme ? "#FFFFFF" : "#0F172A");
            string fgMut = GetActiveThemeHex("FgMuted", _isDarkTheme ? "#BDBDBD" : "#475569");
            string bgInp = GetActiveThemeHex("BgInput", _isDarkTheme ? "#323232" : "#FFFFFF");
            string bgSec = GetActiveThemeHex("BgInput", _isDarkTheme ? "#323232" : "#FFFFFF");
            string accBg = GetActiveThemeHex("AccentBrush", "#2563EB");
            string accBd = GetActiveThemeHex("AccentBorderBrush", "#1D4ED8");
            string accFg = GetActiveThemeHex("FgOnAccent", "#FFFFFF");
            string fgBlue = GetActiveThemeHex("FgKpiBlue", _isDarkTheme ? "#60CDFF" : "#1D4ED8");

            string title = isEn ? "TreeGauge 1.0.0 — Choose Folder in Scanned Tree" : "TreeGauge 1.0.0 — Choisir un dossier dans l'arborescence";
            string xaml =
"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
"Title=\"" + XmlEsc(title) + "\" Width=\"680\" Height=\"540\" MinWidth=\"520\" MinHeight=\"400\" WindowStartupLocation=\"CenterOwner\" ShowInTaskbar=\"False\" Background=\"" + bgApp + "\" Foreground=\"" + fgPri + "\" FontFamily=\"Segoe UI Variable, Segoe UI\">" +
"<Window.Resources>" +
"<SolidColorBrush x:Key=\"{x:Static SystemColors.HighlightBrushKey}\" Color=\"" + bgSel + "\"/>" +
"<SolidColorBrush x:Key=\"{x:Static SystemColors.HighlightTextBrushKey}\" Color=\"" + fgSel + "\"/>" +
"<SolidColorBrush x:Key=\"{x:Static SystemColors.InactiveSelectionHighlightBrushKey}\" Color=\"" + bgSel + "\"/>" +
"<SolidColorBrush x:Key=\"{x:Static SystemColors.InactiveSelectionHighlightTextBrushKey}\" Color=\"" + fgSel + "\"/>" +
"<Style TargetType=\"TreeViewItem\"><Setter Property=\"Foreground\" Value=\"" + fgPri + "\"/><Setter Property=\"Padding\" Value=\"4,2\"/></Style>" +
"</Window.Resources>" +
"<DockPanel Margin=\"14\">" +
"<Border DockPanel.Dock=\"Top\" Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"11,8\" Margin=\"0,0,0,8\"><StackPanel>" +
"<StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\" Margin=\"0,0,0,6\">" +
"<Image Source=\"{StaticResource Win11ShellFolderImg}\" Width=\"18\" Height=\"18\" Margin=\"0,0,7,0\" VerticalAlignment=\"Center\" RenderOptions.BitmapScalingMode=\"HighQuality\" SnapsToDevicePixels=\"True\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Browse scanned folder hierarchy" : "Naviguer dans l'arborescence analysée") + "\" FontSize=\"14\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" VerticalAlignment=\"Center\"/>" +
"</StackPanel>" +
"<DockPanel>" +
"<Button x:Name=\"BtnTreePickClear\" DockPanel.Dock=\"Right\" Content=\"✕\" Width=\"28\" Height=\"27\" Margin=\"6,0,0,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" ToolTip=\"" + XmlEsc(isEn ? "Clear filter" : "Effacer le filtre") + "\"/>" +
"<TextBox x:Name=\"TxtTreePickSearch\" Height=\"27\" VerticalContentAlignment=\"Center\" Padding=\"8,2\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" ToolTip=\"" + XmlEsc(isEn ? "Filter folders by name or path..." : "Filtrer un dossier par nom ou chemin...") + "\"/>" +
"</DockPanel>" +
"<TextBlock x:Name=\"LblTreePickSelected\" Text=\"\" FontFamily=\"Consolas\" FontSize=\"11\" FontWeight=\"SemiBold\" Foreground=\"" + fgBlue + "\" TextTrimming=\"CharacterEllipsis\" Margin=\"0,6,0,0\"/>" +
"</StackPanel></Border>" +

"<DockPanel DockPanel.Dock=\"Bottom\" Margin=\"0,10,0,0\">" +
"<StackPanel Orientation=\"Horizontal\" DockPanel.Dock=\"Right\">" +
"<Button x:Name=\"BtnTreePickCancel\" Content=\"" + XmlEsc(isEn ? "Cancel" : "Annuler") + "\" Width=\"92\" Height=\"30\" Margin=\"0,0,8,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" IsCancel=\"True\"/>" +
"<Button x:Name=\"BtnTreePickOk\" Content=\"" + XmlEsc(isEn ? "✔ Select this folder" : "✔ Choisir ce dossier") + "\" Padding=\"14,0\" Height=\"30\" Background=\"" + accBg + "\" Foreground=\"" + accFg + "\" BorderBrush=\"" + accBd + "\" FontWeight=\"Bold\" IsDefault=\"True\"/>" +
"</StackPanel>" +
"<TextBlock x:Name=\"LblTreePickHint\" Text=\"" + XmlEsc(isEn ? "Double-click a folder or click Select." : "Double-cliquez sur un dossier ou cliquez sur Choisir.") + "\" FontSize=\"11\" Foreground=\"" + fgMut + "\" VerticalAlignment=\"Center\"/>" +
"</DockPanel>" +

"<Grid>" +
"<TreeView x:Name=\"TvMirFolderPicker\" Background=\"" + bgCard + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" Padding=\"4\"/>" +
"<ListBox x:Name=\"LstMirFolderSearch\" Visibility=\"Collapsed\" Background=\"" + bgCard + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" Padding=\"4\"/>" +
"</Grid>" +
"</DockPanel></Window>";

            var dlg = Program.LoadXamlWindow(xaml);
            ApplyUiFontScaleToWindow(dlg);
            Window resolvedOwner = ownerWin ?? ((MainWindow != null && MainWindow.IsVisible) ? MainWindow : null);
            if (resolvedOwner != null && resolvedOwner.IsVisible) dlg.Owner = resolvedOwner;
            dlg.SourceInitialized += delegate { try { IntPtr h = new WindowInteropHelper(dlg).Handle; if (h != IntPtr.Zero) ThemeHelper.SetTitleBarDarkMode(h, _isDarkTheme); } catch { } };

            var tv = dlg.FindName("TvMirFolderPicker") as TreeView;
            var lst = dlg.FindName("LstMirFolderSearch") as ListBox;
            var txtSearch = dlg.FindName("TxtTreePickSearch") as TextBox;
            var btnClear = dlg.FindName("BtnTreePickClear") as Button;
            var lblSel = dlg.FindName("LblTreePickSelected") as TextBlock;
            var btnOk = dlg.FindName("BtnTreePickOk") as Button;

            FolderNode currentSel = initialSelection ?? firstRoot;
            FolderNode confirmed = null;
            if (lblSel != null && currentSel != null)
                lblSel.Text = (isEn ? "Selected: " : "Sélectionné : ") + currentSel.FullPath + "  (" + FormatSize(currentSel.RawSize) + ")";

            Func<FolderNode, TreeViewItem> makeTvi = null;
            Action<TreeViewItem, FolderNode> ensureChildrenLoaded = null;
            ensureChildrenLoaded = delegate(TreeViewItem parentItem, FolderNode fn)
            {
                if (parentItem.Items.Count == 1 && (parentItem.Items[0] as string) == "__LAZY__")
                {
                    parentItem.Items.Clear();
                    var subs = fn.SubFolders.Where(s => s != null && !s.IsVirtualFilesNode).OrderByDescending(s => s.RawSize).ToList();
                    for (int i = 0; i < subs.Count; i++) parentItem.Items.Add(makeTvi(subs[i]));
                }
            };

            makeTvi = delegate(FolderNode fn)
            {
                string nm = string.IsNullOrWhiteSpace(fn.Name) ? fn.FullPath : fn.Name;
                var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var ico = FileIconResourceHelper.CreateWin11DriveOrFolderIcon(fn.FullPath);
                ico.Margin = new Thickness(0, 0, 6, 0);
                ico.VerticalAlignment = VerticalAlignment.Center;
                sp.Children.Add(ico);
                sp.Children.Add(new TextBlock { Text = nm, FontWeight = FontWeights.SemiBold, Foreground = HexBrush(fgPri), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
                sp.Children.Add(new TextBlock { Text = "(" + FormatSize(fn.RawSize) + " • " + fn.TotalFilesCount.ToString("N0") + (isEn ? " files)" : " fich.)"), FontSize = 11, Foreground = HexBrush(fgMut), VerticalAlignment = VerticalAlignment.Center });

                var tvi = new TreeViewItem { Header = sp, Tag = fn };
                bool hasRealSub = fn.SubFolders.Any(s => s != null && !s.IsVirtualFilesNode);
                if (hasRealSub)
                {
                    tvi.Items.Add("__LAZY__");
                    tvi.Expanded += delegate { ensureChildrenLoaded(tvi, fn); };
                }
                return tvi;
            };

            if (tv != null && validRoots.Count > 0)
            {
                TreeViewItem matchedRootTvi = null;
                FolderNode matchedRootNode = null;
                FolderNode initRoot = initialSelection != null ? GetRootOfNode(initialSelection) : firstRoot;
                for (int r = 0; r < validRoots.Count; r++)
                {
                    var rn = validRoots[r];
                    var rtvi = makeTvi(rn);
                    tv.Items.Add(rtvi);
                    if (validRoots.Count == 1 || object.ReferenceEquals(rn, initRoot))
                    {
                        rtvi.IsExpanded = true;
                        ensureChildrenLoaded(rtvi, rn);
                        matchedRootTvi = rtvi;
                        matchedRootNode = rn;
                    }
                }
                if (matchedRootTvi == null && tv.Items.Count > 0)
                {
                    matchedRootTvi = tv.Items[0] as TreeViewItem;
                    matchedRootNode = validRoots[0];
                    if (matchedRootTvi != null) { matchedRootTvi.IsExpanded = true; ensureChildrenLoaded(matchedRootTvi, matchedRootNode); }
                }

                // Déplie automatiquement jusqu'au dossier actif initial
                if (initialSelection != null && matchedRootNode != null && matchedRootTvi != null && !object.ReferenceEquals(initialSelection, matchedRootNode))
                {
                    var chain = new Stack<FolderNode>();
                    var cur = initialSelection;
                    while (cur != null && !object.ReferenceEquals(cur, matchedRootNode)) { chain.Push(cur); cur = cur.Parent; }
                    TreeViewItem curTvi = matchedRootTvi;
                    while (chain.Count > 0 && curTvi != null)
                    {
                        var nextNode = chain.Pop();
                        ensureChildrenLoaded(curTvi, (FolderNode)curTvi.Tag);
                        TreeViewItem match = null;
                        foreach (object ch in curTvi.Items)
                        {
                            var ct = ch as TreeViewItem;
                            if (ct != null && object.ReferenceEquals(ct.Tag, nextNode)) { match = ct; break; }
                        }
                        if (match == null) break;
                        match.IsExpanded = (chain.Count > 0);
                        curTvi = match;
                    }
                    if (curTvi != null) { curTvi.IsSelected = true; curTvi.BringIntoView(); }
                }
                else if (matchedRootTvi != null)
                {
                    matchedRootTvi.IsSelected = true;
                }

                tv.SelectedItemChanged += delegate
                {
                    var stvi = tv.SelectedItem as TreeViewItem;
                    var fn = stvi != null ? stvi.Tag as FolderNode : null;
                    if (fn != null)
                    {
                        currentSel = fn;
                        if (lblSel != null) lblSel.Text = (isEn ? "Selected: " : "Sélectionné : ") + fn.FullPath + "  (" + FormatSize(fn.RawSize) + ")";
                    }
                };
                tv.MouseDoubleClick += delegate
                {
                    var stvi = tv.SelectedItem as TreeViewItem;
                    var fn = stvi != null ? stvi.Tag as FolderNode : null;
                    if (fn != null) { confirmed = fn; dlg.DialogResult = true; dlg.Close(); }
                };
            }

            // Index plat paresseux pour recherche instantanée dans l'arborescence
            List<FolderNode> flatFolders = null;
            if (txtSearch != null && lst != null && tv != null)
            {
                txtSearch.TextChanged += delegate
                {
                    string q = (txtSearch.Text ?? "").Trim();
                    if (string.IsNullOrEmpty(q))
                    {
                        lst.Visibility = Visibility.Collapsed;
                        tv.Visibility = Visibility.Visible;
                        return;
                    }
                    if (flatFolders == null && validRoots.Count > 0)
                    {
                        flatFolders = new List<FolderNode>();
                        var st = new Stack<FolderNode>();
                        for (int r = validRoots.Count - 1; r >= 0; r--) st.Push(validRoots[r]);
                        while (st.Count > 0)
                        {
                            var n = st.Pop();
                            if (n == null || n.IsVirtualFilesNode) continue;
                            flatFolders.Add(n);
                            for (int i = 0; i < n.SubFolders.Count; i++) st.Push(n.SubFolders[i]);
                        }
                        flatFolders.Sort((a, b) => b.RawSize.CompareTo(a.RawSize));
                    }
                    lst.Items.Clear();
                    if (flatFolders != null)
                    {
                        int added = 0;
                        for (int i = 0; i < flatFolders.Count && added < 200; i++)
                        {
                            var n = flatFolders[i];
                            if ((n.FullPath ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                                var ico = FileIconResourceHelper.CreateWin11DriveOrFolderIcon(n.FullPath);
                                ico.Margin = new Thickness(0, 0, 6, 0);
                                ico.VerticalAlignment = VerticalAlignment.Center;
                                sp.Children.Add(ico);
                                sp.Children.Add(new TextBlock { Text = n.FullPath, FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 11.5, Foreground = HexBrush(fgPri), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
                                sp.Children.Add(new TextBlock { Text = "(" + FormatSize(n.RawSize) + ")", FontSize = 11, Foreground = HexBrush(fgMut), VerticalAlignment = VerticalAlignment.Center });
                                lst.Items.Add(new ListBoxItem { Content = sp, Tag = n });
                                added++;
                            }
                        }
                    }
                    tv.Visibility = Visibility.Collapsed;
                    lst.Visibility = Visibility.Visible;
                };
                lst.SelectionChanged += delegate
                {
                    var li = lst.SelectedItem as ListBoxItem;
                    var fn = li != null ? li.Tag as FolderNode : null;
                    if (fn != null)
                    {
                        currentSel = fn;
                        if (lblSel != null) lblSel.Text = (isEn ? "Selected: " : "Sélectionné : ") + fn.FullPath + "  (" + FormatSize(fn.RawSize) + ")";
                    }
                };
                lst.MouseDoubleClick += delegate
                {
                    var li = lst.SelectedItem as ListBoxItem;
                    var fn = li != null ? li.Tag as FolderNode : null;
                    if (fn != null) { confirmed = fn; dlg.DialogResult = true; dlg.Close(); }
                };
            }
            if (btnClear != null && txtSearch != null) btnClear.Click += delegate { txtSearch.Text = ""; };

            if (btnOk != null) btnOk.Click += delegate
            {
                if (currentSel == null) return;
                confirmed = currentSel;
                dlg.DialogResult = true;
                dlg.Close();
            };

            getChosenNode = delegate { return confirmed; };
            return dlg;
        }

        internal Window BuildMirrorArchiveWizardWindow(FolderNode targetNode, int initYears, string initExt, out Func<MirrorArchiveWizardOptions> getSelectedOptions, bool initUseAccess = false)
        {
            bool isEn = (_uiLanguage == "en");
            string bgApp = GetActiveThemeHex("BgApp", _isDarkTheme ? "#202020" : "#F3F5F9");
            string bgCard = GetActiveThemeHex("BgSurface", _isDarkTheme ? "#2B2B2B" : "#FFFFFF");
            string bgHdr = GetActiveThemeHex("BgHeader", _isDarkTheme ? "#252525" : "#F8FAFC");
            string bgHover = GetActiveThemeHex("BgHover", _isDarkTheme ? "#3A3A3A" : "#F1F5F9");
            string bgSel = GetActiveThemeHex("BgSelected", _isDarkTheme ? "#1A3A52" : "#DBEAFE");
            string fgSel = GetActiveThemeHex("FgSelected", _isDarkTheme ? "#FFFFFF" : "#1E3A8A");
            string bgPopup = GetActiveThemeHex("BgPopup", _isDarkTheme ? "#2C2C2C" : "#FFFFFF");
            string bdCard = GetActiveThemeHex("BorderStrong", _isDarkTheme ? "#4A4A4A" : "#CBD5E1");
            string gridLine = GetActiveThemeHex("GridLineBrush", _isDarkTheme ? "#333333" : "#E5E7EB");
            string fgPri = GetActiveThemeHex("FgPrimary", _isDarkTheme ? "#FFFFFF" : "#0F172A");
            string fgMut = GetActiveThemeHex("FgMuted", _isDarkTheme ? "#BDBDBD" : "#475569");
            string bgInp = GetActiveThemeHex("BgInput", _isDarkTheme ? "#323232" : "#FFFFFF");
            string bgSec = GetActiveThemeHex("BgInput", _isDarkTheme ? "#323232" : "#FFFFFF");
            string bgBlue = GetActiveThemeHex("BgKpiBlue", _isDarkTheme ? "#1C2E40" : "#EFF6FF");
            string bdBlue = GetActiveThemeHex("BdKpiBlue", _isDarkTheme ? "#3B6E9C" : "#93C5FD");
            string fgBlue = GetActiveThemeHex("FgKpiBlue", _isDarkTheme ? "#60CDFF" : "#1D4ED8");
            string bgGreen = GetActiveThemeHex("BgKpiGreen", _isDarkTheme ? "#1C3328" : "#ECFDF5");
            string bdGreen = GetActiveThemeHex("BdKpiGreen", _isDarkTheme ? "#2E7D5B" : "#6EE7B7");
            string fgGreen = GetActiveThemeHex("FgKpiGreen", _isDarkTheme ? "#6CCB5F" : "#047857");
            string bgAmber = GetActiveThemeHex("BgKpiAmber", _isDarkTheme ? "#332B1D" : "#FFFBEB");
            string bdAmber = GetActiveThemeHex("BdKpiAmber", _isDarkTheme ? "#8A6D3B" : "#FCD34D");
            string fgAmber = GetActiveThemeHex("FgKpiAmber", _isDarkTheme ? "#FCE100" : "#B45309");
            string bgGridRow = GetActiveThemeHex("BgSurface", _isDarkTheme ? "#2B2B2B" : "#FFFFFF");
            string bgGridAlt = GetActiveThemeHex("BgSurfaceAlt", _isDarkTheme ? "#262626" : "#F8FAFC");
            string sbThumb = _isDarkTheme ? "#5A6577" : "#CBD5E1";
            string sbHover = _isDarkTheme ? "#7C8AA0" : "#94A3B8";

            string title = isEn
                ? "TreeGauge 1.0.0 — Selective Mirror Archiving Wizard (Inactive Data Only)"
                : "TreeGauge 1.0.0 — Assistant d'Archivage Miroir Sélectif (Données inactives uniquement)";
            string headTitle = isEn
                ? "Selective Mirror Archiving"
                : "Archivage Miroir Sélectif";
            string headSub = isEn
                ? "Copies/moves ONLY inactive files into a mirrored temporary tree — living files stay untouched."
                : "Déplace ou copie uniquement les données inactives dans une arborescence miroir — données vivantes intactes.";

            string guideSummary = isEn
                ? "1. Build mirrored folder tree locally  •  2. Upload folders + HTML/CSV index to Azure Storage  •  3. Verify SHA-256 & restore copy-only anytime"
                : "1. Préparer l'arborescence miroir locale  •  2. Charger dossiers + index HTML/CSV dans Azure  •  3. Vérifier en SHA-256 ou restaurer par copie à tout moment";

            string xaml =
"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
"Title=\"" + XmlEsc(title) + "\" Width=\"940\" Height=\"830\" MinWidth=\"780\" MinHeight=\"640\" WindowStartupLocation=\"CenterOwner\" ShowInTaskbar=\"False\" Background=\"" + bgApp + "\" Foreground=\"" + fgPri + "\" FontFamily=\"Segoe UI\">" +
"<Window.Resources>" +
"<Style TargetType=\"DataGridColumnHeader\">" +
"<Setter Property=\"Background\" Value=\"" + bgHdr + "\"/>" +
"<Setter Property=\"Foreground\" Value=\"" + fgPri + "\"/>" +
"<Setter Property=\"FontWeight\" Value=\"SemiBold\"/>" +
"<Setter Property=\"FontSize\" Value=\"12\"/>" +
"<Setter Property=\"Padding\" Value=\"10,8\"/>" +
"<Setter Property=\"BorderBrush\" Value=\"" + bdCard + "\"/>" +
"<Setter Property=\"BorderThickness\" Value=\"0,0,1,1\"/>" +
"<Setter Property=\"HorizontalContentAlignment\" Value=\"Left\"/>" +
"<Setter Property=\"Template\"><Setter.Value><ControlTemplate TargetType=\"DataGridColumnHeader\">" +
"<Border x:Name=\"HdrBd\" Background=\"{TemplateBinding Background}\" BorderBrush=\"{TemplateBinding BorderBrush}\" BorderThickness=\"{TemplateBinding BorderThickness}\" Padding=\"{TemplateBinding Padding}\" SnapsToDevicePixels=\"True\">" +
"<ContentPresenter HorizontalAlignment=\"{TemplateBinding HorizontalContentAlignment}\" VerticalAlignment=\"Center\" RecognizesAccessKey=\"True\"/>" +
"</Border>" +
"<ControlTemplate.Triggers><Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"HdrBd\" Property=\"Background\" Value=\"" + bgHover + "\"/></Trigger></ControlTemplate.Triggers>" +
"</ControlTemplate></Setter.Value></Setter>" +
"</Style>" +
"<Style TargetType=\"DataGridRow\">" +
"<Setter Property=\"Background\" Value=\"" + bgGridRow + "\"/>" +
"<Setter Property=\"Foreground\" Value=\"" + fgPri + "\"/>" +
"<Style.Triggers>" +
"<Trigger Property=\"ItemsControl.AlternationIndex\" Value=\"1\"><Setter Property=\"Background\" Value=\"" + bgGridAlt + "\"/></Trigger>" +
"<Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter Property=\"Background\" Value=\"" + bgHover + "\"/></Trigger>" +
"<Trigger Property=\"IsSelected\" Value=\"True\"><Setter Property=\"Background\" Value=\"" + bgSel + "\"/><Setter Property=\"Foreground\" Value=\"" + fgSel + "\"/></Trigger>" +
"</Style.Triggers></Style>" +
"<Style TargetType=\"DataGridCell\">" +
"<Setter Property=\"BorderThickness\" Value=\"0\"/><Setter Property=\"Padding\" Value=\"8,4\"/>" +
"<Setter Property=\"Template\"><Setter.Value><ControlTemplate TargetType=\"DataGridCell\"><Border Background=\"{TemplateBinding Background}\" Padding=\"{TemplateBinding Padding}\"><ContentPresenter VerticalAlignment=\"Center\"/></Border></ControlTemplate></Setter.Value></Setter>" +
"<Style.Triggers><Trigger Property=\"IsSelected\" Value=\"True\"><Setter Property=\"Background\" Value=\"" + bgSel + "\"/><Setter Property=\"Foreground\" Value=\"" + fgSel + "\"/></Trigger></Style.Triggers>" +
"</Style>" +
"<Style TargetType=\"ScrollBar\">" +
"<Setter Property=\"Background\" Value=\"" + bgHdr + "\"/><Setter Property=\"Width\" Value=\"9\"/><Setter Property=\"MinWidth\" Value=\"9\"/>" +
"<Setter Property=\"Template\"><Setter.Value><ControlTemplate TargetType=\"ScrollBar\">" +
"<Grid Background=\"" + bgHdr + "\"><Track x:Name=\"PART_Track\" IsDirectionReversed=\"True\"><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType=\"Thumb\">" +
"<Border x:Name=\"Tb\" Background=\"" + sbThumb + "\" CornerRadius=\"4\" Margin=\"1\"/>" +
"<ControlTemplate.Triggers><Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"Tb\" Property=\"Background\" Value=\"" + sbHover + "\"/></Trigger></ControlTemplate.Triggers>" +
"</ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track></Grid>" +
"</ControlTemplate></Setter.Value></Setter>" +
"<Style.Triggers><Trigger Property=\"Orientation\" Value=\"Horizontal\"><Setter Property=\"Height\" Value=\"9\"/><Setter Property=\"MinHeight\" Value=\"9\"/><Setter Property=\"Width\" Value=\"Auto\"/>" +
"<Setter Property=\"Template\"><Setter.Value><ControlTemplate TargetType=\"ScrollBar\">" +
"<Grid Background=\"" + bgHdr + "\"><Track x:Name=\"PART_Track\" IsDirectionReversed=\"False\"><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType=\"Thumb\">" +
"<Border x:Name=\"Tb\" Background=\"" + sbThumb + "\" CornerRadius=\"4\" Margin=\"1\"/>" +
"<ControlTemplate.Triggers><Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"Tb\" Property=\"Background\" Value=\"" + sbHover + "\"/></Trigger></ControlTemplate.Triggers>" +
"</ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track></Grid>" +
"</ControlTemplate></Setter.Value></Setter></Trigger></Style.Triggers>" +
"</Style>" +
"<Style TargetType=\"ComboBoxItem\">" +
"<Setter Property=\"Background\" Value=\"" + bgPopup + "\"/><Setter Property=\"Foreground\" Value=\"" + fgPri + "\"/><Setter Property=\"Padding\" Value=\"7,5\"/>" +
"<Setter Property=\"Template\"><Setter.Value><ControlTemplate TargetType=\"ComboBoxItem\">" +
"<Border x:Name=\"CbBd\" Background=\"{TemplateBinding Background}\" Padding=\"{TemplateBinding Padding}\"><ContentPresenter/></Border>" +
"<ControlTemplate.Triggers><Trigger Property=\"IsHighlighted\" Value=\"True\"><Setter TargetName=\"CbBd\" Property=\"Background\" Value=\"" + bgSel + "\"/><Setter Property=\"Foreground\" Value=\"" + fgSel + "\"/></Trigger></ControlTemplate.Triggers>" +
"</ControlTemplate></Setter.Value></Setter>" +
"</Style>" +
"</Window.Resources>" +
"<DockPanel Margin=\"16\">" +

"<!-- EN-TÊTE CLAIR + GUIDE COMPACT -->" +
"<Border DockPanel.Dock=\"Top\" Background=\"" + bgCard + "\" BorderBrush=\"#059669\" BorderThickness=\"4,1,1,1\" CornerRadius=\"8\" Padding=\"15,11\" Margin=\"0,0,0,10\"><StackPanel>" +
"<DockPanel>" +
"<Button x:Name=\"BtnMirFullGuide\" DockPanel.Dock=\"Right\" Content=\"" + XmlEsc(isEn ? "? Full guide" : "? Guide détaillé") + "\" Height=\"26\" Padding=\"10,0\" Margin=\"10,0,0,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgBlue + "\" BorderBrush=\"" + bdBlue + "\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Cursor=\"Hand\"/>" +
"<StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(headTitle) + "\" FontSize=\"15.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\"/>" +
"<TextBlock Text=\"" + XmlEsc(guideSummary) + "\" FontSize=\"11.5\" Foreground=\"" + fgMut + "\" TextWrapping=\"Wrap\" Margin=\"0,3,0,0\"/>" +
"</StackPanel>" +
"</DockPanel>" +
"<Border Height=\"1\" Background=\"" + bdCard + "\" Opacity=\"0.45\" Margin=\"0,8,0,8\"/>" +
"<DockPanel>" +
"<Button x:Name=\"BtnMirPickSourceTree\" DockPanel.Dock=\"Right\" Height=\"28\" Padding=\"11,0\" Margin=\"10,0,0,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgBlue + "\" BorderBrush=\"" + bdBlue + "\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Cursor=\"Hand\"><StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\"><Image Source=\"{StaticResource Win11ShellFolderImg}\" Width=\"15\" Height=\"15\" Margin=\"0,0,6,0\" RenderOptions.BitmapScalingMode=\"HighQuality\"/><TextBlock Text=\"" + XmlEsc(isEn ? "Change source folder..." : "Changer le dossier source...") + "\" VerticalAlignment=\"Center\"/></StackPanel></Button>" +
"<TextBlock x:Name=\"LblMirSource\" Text=\"" + XmlEsc((isEn ? "Source folder: " : "Dossier source analysé : ") + (targetNode != null ? targetNode.FullPath : "")) + "\" FontFamily=\"Consolas\" FontSize=\"12\" FontWeight=\"SemiBold\" Foreground=\"" + fgBlue + "\" VerticalAlignment=\"Center\" TextTrimming=\"CharacterEllipsis\"/>" +
"</DockPanel>" +
"</StackPanel></Border>" +

"<!-- PIED DE PAGE -->" +
"<DockPanel DockPanel.Dock=\"Bottom\" Margin=\"0,12,0,0\">" +
"<StackPanel Orientation=\"Horizontal\" DockPanel.Dock=\"Right\">" +
"<Button x:Name=\"BtnMirCancel\" Content=\"" + XmlEsc(isEn ? "Cancel" : "Annuler") + "\" MinWidth=\"96\" Height=\"34\" Padding=\"14,0\" Margin=\"0,0,10,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" IsCancel=\"True\"/>" +
"<Button x:Name=\"BtnMirRun\" Content=\"" + XmlEsc(isEn ? "Start Mirror Archiving" : "Lancer l'archivage miroir") + "\" Padding=\"18,0\" Height=\"34\" Background=\"#059669\" Foreground=\"#FFFFFF\" BorderBrush=\"#047857\" FontWeight=\"Bold\" FontSize=\"12.5\" IsDefault=\"True\"/>" +
"</StackPanel>" +
"<TextBlock x:Name=\"LblMirErr\" Text=\"\" Foreground=\"#EF4444\" FontWeight=\"SemiBold\" VerticalAlignment=\"Center\" TextWrapping=\"Wrap\" Margin=\"0,0,12,0\"/>" +
"</DockPanel>" +

"<ScrollViewer VerticalScrollBarVisibility=\"Auto\"><StackPanel>" +

"<!-- ÉTAPE 1 : CRITÈRES D'INACTIVITÉ & APERÇU EN DIRECT -->" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"15,12\" Margin=\"0,0,0,12\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "1. Inactivity Scope & Live Preview" : "1. Seuil des données inactives & Aperçu en direct") + "\" FontSize=\"13.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,10\"/>" +
"<WrapPanel Orientation=\"Horizontal\" Margin=\"0,0,0,12\">" +
"<StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\" Margin=\"0,2,16,2\">" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Inactive for:" : "Inactifs depuis :") + "\" VerticalAlignment=\"Center\" FontWeight=\"SemiBold\" Foreground=\"" + fgMut + "\" Margin=\"0,0,6,0\"/>" +
"<ComboBox x:Name=\"CmbMirYears\" Width=\"96\" Height=\"28\">" +
"<ComboBoxItem Content=\"&gt; 1 an\" Tag=\"1\"/><ComboBoxItem Content=\"&gt; 2 ans\" Tag=\"2\"/><ComboBoxItem Content=\"&gt; 3 ans\" Tag=\"3\"/><ComboBoxItem Content=\"&gt; 5 ans\" Tag=\"5\"/>" +
"</ComboBox></StackPanel>" +
"<StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\" Margin=\"0,2,16,2\">" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Date criterion:" : "Critère de date :") + "\" VerticalAlignment=\"Center\" FontWeight=\"SemiBold\" Foreground=\"" + fgMut + "\" Margin=\"0,0,6,0\"/>" +
"<ComboBox x:Name=\"CmbMirDateMode\" Width=\"172\" Height=\"28\" SelectedIndex=\"0\">" +
"<ComboBoxItem Content=\"" + XmlEsc(isEn ? "Last modified" : "Dernière modification") + "\" Tag=\"Modif\"/>" +
"<ComboBoxItem Content=\"" + XmlEsc(isEn ? "Last accessed" : "Dernier accès") + "\" Tag=\"Access\"/>" +
"</ComboBox></StackPanel>" +
"<StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\" Margin=\"0,2,0,2\">" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "File type:" : "Type de fichier :") + "\" VerticalAlignment=\"Center\" FontWeight=\"SemiBold\" Foreground=\"" + fgMut + "\" Margin=\"0,0,6,0\"/>" +
"<ComboBox x:Name=\"CmbMirExt\" Width=\"158\" Height=\"28\"/>" +
"</StackPanel>" +
"</WrapPanel>" +

"<UniformGrid Columns=\"3\" Margin=\"0,0,0,12\">" +
"<Border Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"3,1,1,1\" CornerRadius=\"7\" Padding=\"12,9\" Margin=\"0,0,7,0\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "INACTIVE DATA TO ARCHIVE" : "DONNÉES INACTIVES À ARCHIVER") + "\" FontSize=\"10.5\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\"/>" +
"<TextBlock x:Name=\"LblMirKpiArch\" Text=\"0\" FontSize=\"15\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,3,0,1\"/>" +
"<TextBlock x:Name=\"LblMirKpiArchSub\" Text=\"\" FontSize=\"11\" Foreground=\"" + fgBlue + "\"/>" +
"</StackPanel></Border>" +
"<Border Background=\"" + bgGreen + "\" BorderBrush=\"" + bdGreen + "\" BorderThickness=\"3,1,1,1\" CornerRadius=\"7\" Padding=\"12,9\" Margin=\"3,0,3,0\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "LIVING DATA KEPT UNTOUCHED" : "DONNÉES VIVANTES CONSERVÉES") + "\" FontSize=\"10.5\" FontWeight=\"Bold\" Foreground=\"" + fgGreen + "\"/>" +
"<TextBlock x:Name=\"LblMirKpiLive\" Text=\"0\" FontSize=\"15\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,3,0,1\"/>" +
"<TextBlock x:Name=\"LblMirKpiLiveSub\" Text=\"" + XmlEsc(isEn ? "Kept untouched at source" : "Restent intactes à l'origine") + "\" FontSize=\"11\" Foreground=\"" + fgGreen + "\"/>" +
"</StackPanel></Border>" +
"<Border Background=\"" + bgAmber + "\" BorderBrush=\"" + bdAmber + "\" BorderThickness=\"3,1,1,1\" CornerRadius=\"7\" Padding=\"12,9\" Margin=\"7,0,0,0\"><StackPanel>" +
"<StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\"><Image Source=\"{StaticResource Win11ShellFolderImg}\" Width=\"13\" Height=\"13\" Margin=\"0,0,5,0\" RenderOptions.BitmapScalingMode=\"HighQuality\"/><TextBlock Text=\"" + XmlEsc(isEn ? "MIRRORED SUBFOLDERS" : "SOUS-DOSSIERS MIROIRS") + "\" FontSize=\"10.5\" FontWeight=\"Bold\" Foreground=\"" + fgAmber + "\" VerticalAlignment=\"Center\"/></StackPanel>" +
"<TextBlock x:Name=\"LblMirKpiDirs\" Text=\"0\" FontSize=\"15\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,3,0,1\"/>" +
"<TextBlock x:Name=\"LblMirKpiDirsSub\" Text=\"\" FontSize=\"11\" Foreground=\"" + fgAmber + "\"/>" +
"</StackPanel></Border>" +
"</UniformGrid>" +

"<DataGrid x:Name=\"MirPreviewGrid\" Height=\"165\" AutoGenerateColumns=\"False\" IsReadOnly=\"True\" HeadersVisibility=\"Column\" GridLinesVisibility=\"Horizontal\" RowHeight=\"26\" AlternationCount=\"2\" " +
"Background=\"" + bgGridRow + "\" RowBackground=\"" + bgGridRow + "\" AlternatingRowBackground=\"" + bgGridAlt + "\" HorizontalGridLinesBrush=\"" + gridLine + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" " +
"EnableRowVirtualization=\"True\" VirtualizingPanel.IsVirtualizing=\"True\" VirtualizingPanel.VirtualizationMode=\"Recycling\">" +
"<DataGrid.Columns>" +
"<DataGridTemplateColumn Header=\"" + XmlEsc(isEn ? "Mirrored subfolder (exact relative tree)" : "Sous-dossier (arborescence miroir exacte)") + "\" SortMemberPath=\"RelPath\" Width=\"*\"><DataGridTemplateColumn.CellTemplate><DataTemplate>" +
"<StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\">" +
"<Image Source=\"{StaticResource Win11ShellFolderImg}\" Width=\"16\" Height=\"16\" Margin=\"0,0,6,0\" VerticalAlignment=\"Center\" RenderOptions.BitmapScalingMode=\"HighQuality\" SnapsToDevicePixels=\"True\"/>" +
"<TextBlock Text=\"{Binding RelPath}\" TextTrimming=\"CharacterEllipsis\" VerticalAlignment=\"Center\"/>" +
"</StackPanel></DataTemplate></DataGridTemplateColumn.CellTemplate></DataGridTemplateColumn>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Inactive to archive" : "Inactifs à archiver") + "\" Binding=\"{Binding InactiveSummary}\" Width=\"155\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Living kept in place" : "Vivants conservés") + "\" Binding=\"{Binding LivingSummary}\" Width=\"155\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Folder state" : "État du dossier") + "\" Binding=\"{Binding StatusLabel}\" Width=\"165\"/>" +
"</DataGrid.Columns></DataGrid>" +
"</StackPanel></Border>" +

"<!-- ÉTAPE 2 : DOSSIER D'ARCHIVAGE & MODE D'EXÉCUTION (CARTES LISIBLES) -->" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"15,12\" Margin=\"0,0,0,12\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "2. Archive Destination Folder & Execution Mode" : "2. Dossier de destination d'archive & Mode d'exécution") + "\" FontSize=\"13.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,4\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Select or create a destination folder outside the source (folder A is automatically created inside it):" : "Choisissez ou créez un emplacement d'archivage hors source (le dossier racine A y est créé automatiquement) :") + "\" FontSize=\"11.5\" Foreground=\"" + fgMut + "\" TextWrapping=\"Wrap\" Margin=\"0,0,0,8\"/>" +
"<Grid Margin=\"0,0,0,4\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"Auto\"/><ColumnDefinition Width=\"Auto\"/></Grid.ColumnDefinitions>" +
"<TextBox x:Name=\"TxtMirDest\" Grid.Column=\"0\" Height=\"30\" VerticalContentAlignment=\"Center\" Padding=\"9,2\" Margin=\"0,0,8,0\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\"/>" +
"<Button x:Name=\"BtnMirBrowse\" Grid.Column=\"1\" Content=\"" + XmlEsc(isEn ? "Browse..." : "Parcourir...") + "\" Height=\"30\" Padding=\"12,0\" Margin=\"0,0,6,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"/>" +
"<Button x:Name=\"BtnMirNewDir\" Grid.Column=\"2\" Height=\"30\" Padding=\"11,0\" Background=\"" + bgSec + "\" Foreground=\"#059669\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"><StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\"><Image Source=\"{StaticResource Win11ShellFolderImg}\" Width=\"14\" Height=\"14\" Margin=\"0,0,5,0\" RenderOptions.BitmapScalingMode=\"HighQuality\"/><TextBlock Text=\"" + XmlEsc(isEn ? "+ New folder" : "+ Nouveau dossier") + "\" VerticalAlignment=\"Center\"/></StackPanel></Button>" +
"</Grid>" +
"<TextBlock x:Name=\"LblMirEffectiveDest\" Text=\"\" FontFamily=\"Consolas\" FontSize=\"11\" FontWeight=\"SemiBold\" Foreground=\"" + fgBlue + "\" Margin=\"2,0,0,10\" TextTrimming=\"CharacterEllipsis\"/>" +

"<Border Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"1\" CornerRadius=\"7\" Padding=\"11,8\" Margin=\"0,0,0,7\"><StackPanel>" +
"<RadioButton x:Name=\"RbMirCopy\" GroupName=\"MirMode\" IsChecked=\"True\" Foreground=\"" + fgBlue + "\" FontWeight=\"Bold\" FontSize=\"12.5\" Content=\"" + XmlEsc(isEn ? "Copy inactive files (recommended — keeps originals intact)" : "Copier les fichiers inactifs (recommandé — originaux conservés intacts)") + "\"/>" +
"<CheckBox x:Name=\"ChkMirVerifyAndPurge\" IsChecked=\"False\" Foreground=\"" + fgPri + "\" FontSize=\"11.5\" Margin=\"22,6,0,0\" Content=\"" + XmlEsc(isEn ? "After copy, run strict level-1 SHA-256 verification and offer manual deletion at source" : "Après la copie, vérifier l'identité stricte (niveau 1, SHA-256) et proposer la suppression manuelle à la source") + "\"/>" +
"</StackPanel></Border>" +

"<Border Background=\"" + bgGreen + "\" BorderBrush=\"" + bdGreen + "\" BorderThickness=\"1\" CornerRadius=\"7\" Padding=\"11,8\" Margin=\"0,0,0,7\">" +
"<RadioButton x:Name=\"RbMirMove\" GroupName=\"MirMode\" Foreground=\"" + fgGreen + "\" FontWeight=\"Bold\" FontSize=\"12.5\" Content=\"" + XmlEsc(isEn ? "Move inactive files immediately (frees source space, copy-only restore script included)" : "Déplacer les fichiers inactifs immédiatement (libère la source, script de restauration par copie inclus)") + "\"/>" +
"</Border>" +

"<Border Background=\"" + bgHdr + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"7\" Padding=\"11,8\" Margin=\"0,0,0,10\">" +
"<RadioButton x:Name=\"RbMirDryRun\" GroupName=\"MirMode\" Foreground=\"" + fgPri + "\" FontWeight=\"SemiBold\" FontSize=\"12\" Content=\"" + XmlEsc(isEn ? "Dry-Run simulation (CSV plan only, zero files modified)" : "Simulation à blanc (plan CSV uniquement, 0 fichier modifié)") + "\"/>" +
"</Border>" +

"<WrapPanel Orientation=\"Horizontal\">" +
"<CheckBox x:Name=\"ChkMirAllFolders\" IsChecked=\"False\" Foreground=\"" + fgPri + "\" Margin=\"0,3,18,3\" Content=\"" + XmlEsc(isEn ? "Recreate empty subfolders too (full skeleton)" : "Reproduire aussi les sous-dossiers vides (squelette complet)") + "\"/>" +
"<CheckBox x:Name=\"ChkMirPruneEmpty\" IsChecked=\"False\" Foreground=\"" + fgPri + "\" Margin=\"0,3,18,3\" Content=\"" + XmlEsc(isEn ? "Remove emptied source subfolders (Move mode)" : "Supprimer les sous-dossiers source devenus vides (Déplacement)") + "\"/>" +
"<CheckBox x:Name=\"ChkMirManifest\" IsChecked=\"True\" Foreground=\"" + fgPri + "\" Margin=\"0,3,0,3\" Content=\"" + XmlEsc(isEn ? "Generate HTML/CSV index, manifest & copy-only restore script" : "Générer l'index HTML/CSV, le manifeste et le script de restauration (copie)") + "\"/>" +
"</WrapPanel>" +
"</StackPanel></Border>" +

"<!-- ÉTAPE 3 : SÉCURITÉ, VÉRIFICATION POST-COPIE & RESTAURATION PAR COPIE UNIQUEMENT -->" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"15,12\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "3. Post-Copy Verification & Anomaly Recovery Tools" : "3. Contrôle post-copie & Restauration en cas d'anomalie") + "\" FontSize=\"13.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,8\"/>" +
"<UniformGrid Columns=\"2\">" +
"<Border Background=\"" + bgHdr + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"1\" CornerRadius=\"7\" Padding=\"12,10\" Margin=\"0,0,6,0\"><DockPanel>" +
"<Button x:Name=\"BtnMirVerifyPurge\" DockPanel.Dock=\"Bottom\" Height=\"30\" Margin=\"0,8,0,0\" Background=\"#2563EB\" Foreground=\"#FFFFFF\" BorderBrush=\"#1D4ED8\" FontWeight=\"SemiBold\" Content=\"" + XmlEsc(isEn ? "Verify (SHA-256) & Clean Source..." : "Vérifier (SHA-256) & purger la source...") + "\"/>" +
"<StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Post-copy source cleanup (manual confirmation)" : "Suppression à la source après copie (confirmation manuelle)") + "\" FontSize=\"12\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Proves 100% SHA-256 identity from level-1 folder (even if level-1 folder was renamed) before allowing manual source deletion." : "Vérifie l'identité stricte SHA-256 à partir du dossier niveau 1 (même renommé) avant d'autoriser la suppression manuelle à la source.") + "\" FontSize=\"11\" Foreground=\"" + fgMut + "\" TextWrapping=\"Wrap\" Margin=\"0,3,0,0\"/>" +
"</StackPanel>" +
"</DockPanel></Border>" +

"<Border Background=\"" + bgHdr + "\" BorderBrush=\"" + bdGreen + "\" BorderThickness=\"1\" CornerRadius=\"7\" Padding=\"12,10\" Margin=\"6,0,0,0\"><DockPanel>" +
"<Button x:Name=\"BtnMirCopyRestore\" DockPanel.Dock=\"Bottom\" Height=\"30\" Margin=\"0,8,0,0\" Background=\"#059669\" Foreground=\"#FFFFFF\" BorderBrush=\"#047857\" FontWeight=\"SemiBold\" Content=\"" + XmlEsc(isEn ? "Restore Archive (Copy Only)..." : "Restaurer une archive (copie uniquement)...") + "\"/>" +
"<StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Safe anomaly recovery (Copy Only)" : "Restauration sécurisée en cas d'anomalie (Copie uniquement)") + "\" FontSize=\"12\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Restores archived files by COPY ONLY back to the original or recovery folder. Never deletes or moves files in the archive." : "Restaure les fichiers archivés par COPIE UNIQUEMENT vers le dossier d'origine ou de secours. Ne supprime ni ne déplace jamais l'archive.") + "\" FontSize=\"11\" Foreground=\"" + fgMut + "\" TextWrapping=\"Wrap\" Margin=\"0,3,0,0\"/>" +
"</StackPanel>" +
"</DockPanel></Border>" +
"</UniformGrid>" +
"</StackPanel></Border>" +

"</StackPanel></ScrollViewer>" +
"</DockPanel></Window>";

            var dlg = Program.LoadXamlWindow(xaml);
            ApplyUiFontScaleToWindow(dlg);
            if (MainWindow != null && MainWindow.IsVisible) dlg.Owner = MainWindow;
            dlg.SourceInitialized += delegate { try { IntPtr h = new WindowInteropHelper(dlg).Handle; if (h != IntPtr.Zero) ThemeHelper.SetTitleBarDarkMode(h, _isDarkTheme); } catch { } };

            var btnMirGuide = dlg.FindName("BtnMirFullGuide") as Button;
            if (btnMirGuide != null) btnMirGuide.Click += delegate { ShowToolHelpDialog("Archivage", dlg); };
            var btnPickTree = dlg.FindName("BtnMirPickSourceTree") as Button;
            var lblMirSrc = dlg.FindName("LblMirSource") as TextBlock;
            var cmbY = dlg.FindName("CmbMirYears") as ComboBox;
            var cmbDt = dlg.FindName("CmbMirDateMode") as ComboBox;
            var cmbExt = dlg.FindName("CmbMirExt") as ComboBox;
            var lblArch = dlg.FindName("LblMirKpiArch") as TextBlock;
            var lblArchSub = dlg.FindName("LblMirKpiArchSub") as TextBlock;
            var lblLive = dlg.FindName("LblMirKpiLive") as TextBlock;
            var lblDirs = dlg.FindName("LblMirKpiDirs") as TextBlock;
            var lblDirsSub = dlg.FindName("LblMirKpiDirsSub") as TextBlock;
            var grid = dlg.FindName("MirPreviewGrid") as DataGrid;
            var txtDest = dlg.FindName("TxtMirDest") as TextBox;
            var lblEffDest = dlg.FindName("LblMirEffectiveDest") as TextBlock;
            var btnBrw = dlg.FindName("BtnMirBrowse") as Button;
            var btnNew = dlg.FindName("BtnMirNewDir") as Button;
            var rbMove = dlg.FindName("RbMirMove") as RadioButton;
            var rbCopy = dlg.FindName("RbMirCopy") as RadioButton;
            var rbDry = dlg.FindName("RbMirDryRun") as RadioButton;
            var chkAll = dlg.FindName("ChkMirAllFolders") as CheckBox;
            var chkPrune = dlg.FindName("ChkMirPruneEmpty") as CheckBox;
            var chkMan = dlg.FindName("ChkMirManifest") as CheckBox;
            var chkVerifyPurge = dlg.FindName("ChkMirVerifyAndPurge") as CheckBox;
            var btnVerifyPurge = dlg.FindName("BtnMirVerifyPurge") as Button;
            var btnCopyRestore = dlg.FindName("BtnMirCopyRestore") as Button;
            var lblErr = dlg.FindName("LblMirErr") as TextBlock;
            var btnRun = dlg.FindName("BtnMirRun") as Button;

            // Sélectionne le critère de date repris de l'onglet Archivage (Sans accès vs Sans modification)
            if (cmbDt != null) cmbDt.SelectedIndex = initUseAccess ? 1 : 0;

            // Sélectionne le seuil initial repris de CmbArchThreshold
            if (cmbY != null)
            {
                int idx = 1;
                for (int i = 0; i < cmbY.Items.Count; i++)
                {
                    var ci = cmbY.Items[i] as ComboBoxItem;
                    if (ci != null && Convert.ToString(ci.Tag) == initYears.ToString()) { idx = i; break; }
                }
                cmbY.SelectedIndex = idx;
            }

            FolderNode activeSourceNode = targetNode;
            bool isRebuildingExt = false;

            // Remplit la liste des extensions disponibles dans le dossier source actif
            Action<string> rebuildExtCombo = delegate(string preferExt)
            {
                if (cmbExt == null) return;
                isRebuildingExt = true;
                try
                {
                    cmbExt.Items.Clear();
                    cmbExt.Items.Add(new ComboBoxItem { Content = isEn ? "All file types" : "Tous les fichiers", Tag = "ALL" });
                    var extCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    if (activeSourceNode != null)
                    {
                        var st = new Stack<FolderNode>(); st.Push(activeSourceNode);
                        while (st.Count > 0)
                        {
                            var n = st.Pop();
                            if (n == null || n.IsVirtualFilesNode) continue;
                            for (int i = 0; i < n.DirectFiles.Count; i++)
                            {
                                string e = n.DirectFiles[i].Extension;
                                if (!string.IsNullOrWhiteSpace(e)) { int c; extCounts.TryGetValue(e, out c); extCounts[e] = c + 1; }
                            }
                            for (int s = 0; s < n.SubFolders.Count; s++) st.Push(n.SubFolders[s]);
                        }
                    }
                    foreach (var kv in extCounts.OrderByDescending(k => k.Value).Take(40))
                        cmbExt.Items.Add(new ComboBoxItem { Content = kv.Key + " (" + kv.Value.ToString("N0") + ")", Tag = kv.Key });

                    int eIdx = 0;
                    if (!string.IsNullOrWhiteSpace(preferExt) && !string.Equals(preferExt, "ALL", StringComparison.OrdinalIgnoreCase))
                    {
                        for (int i = 0; i < cmbExt.Items.Count; i++)
                        {
                            var ci = cmbExt.Items[i] as ComboBoxItem;
                            if (ci != null && string.Equals(Convert.ToString(ci.Tag), preferExt, StringComparison.OrdinalIgnoreCase)) { eIdx = i; break; }
                        }
                    }
                    cmbExt.SelectedIndex = eIdx;
                }
                finally { isRebuildingExt = false; }
            };
            rebuildExtCombo(initExt);

            if (txtDest != null)
                txtDest.Text = !string.IsNullOrWhiteSpace(_lastArchiveDestDir) ? _lastArchiveDestDir : (_globalExportDir ?? "");

            ArchiveActionEngine.MirrorArchivePreview currentPreview = null;
            Action refreshPreview = delegate
            {
                if (isRebuildingExt) return;
                int yrs = 2;
                var selY = cmbY != null ? cmbY.SelectedItem as ComboBoxItem : null;
                if (selY != null && selY.Tag != null) int.TryParse(Convert.ToString(selY.Tag), out yrs);
                var selDt = cmbDt != null ? cmbDt.SelectedItem as ComboBoxItem : null;
                bool useAcc = selDt != null && string.Equals(Convert.ToString(selDt.Tag), "Access", StringComparison.OrdinalIgnoreCase);
                var selE = cmbExt != null ? cmbExt.SelectedItem as ComboBoxItem : null;
                string extF = (selE != null && selE.Tag != null) ? Convert.ToString(selE.Tag) : "ALL";

                currentPreview = ArchiveActionEngine.BuildMirrorArchivePreview(activeSourceNode, yrs, useAcc, extF, isEn);

                if (lblArch != null) lblArch.Text = currentPreview.ArchiveFilesCount.ToString("N0") + (isEn ? " files — " : " fichiers — ") + FormatSize(currentPreview.ArchiveBytes);
                if (lblArchSub != null) lblArchSub.Text = (isEn ? "Older than " : "Plus anciens que ") + currentPreview.CutoffDate.ToString("yyyy-MM-dd");
                if (lblLive != null) lblLive.Text = currentPreview.LivingFilesCount.ToString("N0") + (isEn ? " files — " : " fichiers — ") + FormatSize(currentPreview.LivingBytes);
                if (lblDirs != null) lblDirs.Text = currentPreview.MirrorSubfolderCount.ToString("N0") + (isEn ? " folder(s)" : " dossier(s)");
                if (lblDirsSub != null) lblDirsSub.Text = currentPreview.MixedFolderCount.ToString("N0") + (isEn ? " mixed folder(s) with living files" : " dossier(s) mixte(s) avec données vivantes");
                if (grid != null) grid.ItemsSource = currentPreview.FolderRows;
                if (btnRun != null) btnRun.IsEnabled = (currentPreview.ArchiveFilesCount > 0);
                if (lblErr != null) lblErr.Text = currentPreview.ArchiveFilesCount == 0
                    ? (isEn ? "No inactive file matches this threshold in the selected folder." : "Aucun fichier inactif ne correspond à ce seuil dans ce dossier.")
                    : "";
            };

            Action updateEffectiveDestHint = delegate
            {
                if (lblEffDest == null) return;
                string rawDest = txtDest != null ? (txtDest.Text ?? "").Trim() : "";
                string srcPath = activeSourceNode != null ? (activeSourceNode.FullPath ?? "") : "";
                if (string.IsNullOrWhiteSpace(rawDest) || string.IsNullOrWhiteSpace(srcPath))
                {
                    lblEffDest.Text = "";
                    return;
                }
                string eff = ArchiveActionEngine.ComputeMirrorEffectiveDestRoot(srcPath, rawDest);
                lblEffDest.Text = (isEn ? "Archive folder created: " : "Dossier d'archive créé : ") + eff;
            };
            if (txtDest != null) txtDest.TextChanged += delegate { updateEffectiveDestHint(); };
            updateEffectiveDestHint();

            if (btnPickTree != null) btnPickTree.Click += delegate
            {
                string startDir = activeSourceNode != null ? activeSourceNode.FullPath : "";
                string pickedPath = PickModernFolder(dlg,
                    isEn ? "Choose source folder to archive (Windows Explorer)" : "Choisir le dossier source à archiver (Explorateur Windows)",
                    startDir);
                if (string.IsNullOrWhiteSpace(pickedPath) || !Directory.Exists(pickedPath)) return;

                // 1. Recherche instantanée dans l'arborescence déjà analysée
                FolderNode scanRoot = activeSourceNode != null ? GetRootOfNode(activeSourceNode) : (_activeNode != null ? GetRootOfNode(_activeNode) : null);
                FolderNode found = FindFolderNodeByPath(scanRoot, pickedPath);
                if (found == null)
                {
                    // 2. Si le dossier choisi dans l'Explorateur est hors du scan actuel, analyse rapide dédiée
                    try
                    {
                        if (lblErr != null) lblErr.Text = isEn ? "Scanning selected folder..." : "Analyse rapide du dossier sélectionné...";
                        dlg.Cursor = System.Windows.Input.Cursors.Wait;
                        var sc = new Scanner();
                        using (var cts = new System.Threading.CancellationTokenSource())
                        {
                            var sr = sc.StartScanAsync(pickedPath, cts.Token).GetAwaiter().GetResult();
                            if (sr != null && sr.Root != null)
                            {
                                sr.Root.FinalizeTree();
                                found = sr.Root;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        if (lblErr != null) lblErr.Text = ex.Message;
                        return;
                    }
                    finally { dlg.Cursor = null; }
                }

                if (found != null)
                {
                    activeSourceNode = found;
                    if (lblMirSrc != null) lblMirSrc.Text = (isEn ? "Source folder: " : "Dossier source analysé : ") + activeSourceNode.FullPath;
                    rebuildExtCombo("ALL");
                    refreshPreview();
                    updateEffectiveDestHint();
                }
            };

            if (cmbY != null) cmbY.SelectionChanged += delegate { refreshPreview(); };
            if (cmbDt != null) cmbDt.SelectionChanged += delegate { refreshPreview(); };
            if (cmbExt != null) cmbExt.SelectionChanged += delegate { refreshPreview(); };
            refreshPreview();

            Action syncModeChecks = delegate
            {
                bool isMoveMode = (rbMove != null && rbMove.IsChecked == true);
                bool isCopyMode = (rbCopy != null && rbCopy.IsChecked == true);
                bool isDryMode = (rbDry != null && rbDry.IsChecked == true);
                if (chkPrune != null) { chkPrune.IsEnabled = isMoveMode; if (!isMoveMode) chkPrune.IsChecked = false; }
                if (chkVerifyPurge != null) { chkVerifyPurge.IsEnabled = isCopyMode; if (!isCopyMode) chkVerifyPurge.IsChecked = false; }
                if (chkAll != null) chkAll.IsEnabled = !isDryMode;
                if (chkMan != null) chkMan.IsEnabled = !isDryMode;
            };
            if (rbMove != null) rbMove.Checked += delegate { syncModeChecks(); };
            if (rbCopy != null) rbCopy.Checked += delegate { syncModeChecks(); };
            if (rbDry != null) rbDry.Checked += delegate { syncModeChecks(); };
            syncModeChecks();

            if (btnVerifyPurge != null) btnVerifyPurge.Click += delegate
            {
                string srcPath = activeSourceNode != null ? activeSourceNode.FullPath : "";
                string rawDst = txtDest != null ? (txtDest.Text ?? "").Trim() : "";
                string effDst = (!string.IsNullOrWhiteSpace(srcPath) && !string.IsNullOrWhiteSpace(rawDst))
                    ? ArchiveActionEngine.ComputeMirrorEffectiveDestRoot(srcPath, rawDst)
                    : rawDst;
                string dstPath = (!string.IsNullOrWhiteSpace(effDst) && Directory.Exists(effDst)) ? effDst : rawDst;
                ShowMirrorVerifyAndPurgeSourceDialog(srcPath, dstPath, dlg);
            };
            if (btnCopyRestore != null) btnCopyRestore.Click += delegate
            {
                string srcPath = activeSourceNode != null ? activeSourceNode.FullPath : "";
                string rawDst = txtDest != null ? (txtDest.Text ?? "").Trim() : "";
                string effDst = (!string.IsNullOrWhiteSpace(srcPath) && !string.IsNullOrWhiteSpace(rawDst))
                    ? ArchiveActionEngine.ComputeMirrorEffectiveDestRoot(srcPath, rawDst)
                    : rawDst;
                string archDir = (!string.IsNullOrWhiteSpace(effDst) && Directory.Exists(effDst)) ? effDst : rawDst;
                ShowMirrorCopyOnlyRestoreDialog(archDir, srcPath, dlg);
            };

            if (btnBrw != null) btnBrw.Click += delegate
            {
                string picked = PickModernFolder(dlg,
                    isEn ? "Select archive root destination folder" : "Sélectionner le dossier racine de l'archive miroir",
                    txtDest != null ? txtDest.Text : "");
                if (!string.IsNullOrWhiteSpace(picked) && txtDest != null) txtDest.Text = picked;
            };
            if (btnNew != null) btnNew.Click += delegate
            {
                string created = ShowCreateSubFolderDialog(dlg, txtDest != null ? txtDest.Text : "");
                if (!string.IsNullOrWhiteSpace(created) && txtDest != null) txtDest.Text = created;
            };

            MirrorArchiveWizardOptions chosen = null;
            if (btnRun != null) btnRun.Click += delegate
            {
                if (currentPreview == null || currentPreview.ArchiveFilesCount == 0)
                {
                    if (lblErr != null) lblErr.Text = isEn ? "No inactive file to archive." : "Aucun fichier inactif à archiver.";
                    return;
                }
                string dest = txtDest != null ? (txtDest.Text ?? "").Trim() : "";
                if (string.IsNullOrWhiteSpace(dest))
                {
                    if (lblErr != null) lblErr.Text = isEn ? "Choose a destination archive folder." : "Choisissez un dossier racine de destination pour l'archive.";
                    return;
                }
                if (ArchiveActionEngine.IsDestinationInsideOrEqualSource(currentPreview.SourceRoot, dest))
                {
                    if (lblErr != null) lblErr.Text = isEn ? "Destination cannot be the same as or inside the source folder!" : "La destination ne peut pas être identique au dossier source ni située à l'intérieur !";
                    return;
                }

                string mMode = (rbDry != null && rbDry.IsChecked == true) ? "MirrorDryRun"
                    : (rbCopy != null && rbCopy.IsChecked == true) ? "MirrorCopy" : "MirrorMove";

                if (mMode == "MirrorMove")
                {
                    string effDestPreview = ArchiveActionEngine.ComputeMirrorEffectiveDestRoot(currentPreview.SourceRoot, dest);
                    string confTxt = isEn
                        ? ("Confirm selective mirror MOVE?\n\n" +
                           "• Source: " + currentPreview.SourceRoot + "\n" +
                           "• Archive folder created: " + effDestPreview + "\n" +
                           "• Inactive files to MOVE (> " + currentPreview.InactiveYears + " yr): " + currentPreview.ArchiveFilesCount.ToString("N0") + " (" + FormatSize(currentPreview.ArchiveBytes) + ")\n" +
                           "• Living files KEPT untouched in place: " + currentPreview.LivingFilesCount.ToString("N0") + " (" + FormatSize(currentPreview.LivingBytes) + ")\n\n" +
                           "A copy-only PowerShell restore script & CSV manifest will be generated inside the archive folder.")
                        : ("Confirmer le DÉPLACEMENT sélectif en arborescence miroir ?\n\n" +
                           "• Source : " + currentPreview.SourceRoot + "\n" +
                           "• Dossier d'archive créé : " + effDestPreview + "\n" +
                           "• Fichiers inactifs à DÉPLACER (> " + currentPreview.InactiveYears + " an(s)) : " + currentPreview.ArchiveFilesCount.ToString("N0") + " (" + FormatSize(currentPreview.ArchiveBytes) + ")\n" +
                           "• Données vivantes CONSERVÉES intactes en place : " + currentPreview.LivingFilesCount.ToString("N0") + " (" + FormatSize(currentPreview.LivingBytes) + ")\n\n" +
                           "Un manifeste CSV et un script PowerShell de restauration (copie uniquement) seront générés dans le dossier d'archive.");
                    if (MessageBox.Show(confTxt, "TreeGauge 1.0.0 — Confirmation Archivage Miroir", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                        return;
                }

                _lastArchiveDestDir = dest;
                chosen = new MirrorArchiveWizardOptions
                {
                    Preview = currentPreview,
                    DestRoot = dest,
                    MirrorMode = mMode,
                    MirrorAllFolders = chkAll != null && chkAll.IsChecked == true,
                    PruneEmptySourceDirs = (mMode == "MirrorMove" && chkPrune != null && chkPrune.IsChecked == true),
                    GenerateManifestAndIndex = chkMan != null && chkMan.IsChecked == true,
                    VerifyAndPromptDeleteAfterCopy = (mMode == "MirrorCopy" && chkVerifyPurge != null && chkVerifyPurge.IsChecked == true)
                };
                dlg.DialogResult = true;
                dlg.Close();
            };

            getSelectedOptions = delegate { return chosen; };
            return dlg;
        }

        internal void InvokeMirrorArchiveWizard()
        {
            InvokeMirrorArchiveWizardForFolder("");
        }

        internal void InvokeMirrorArchiveWizardForFolder(string specificFolderPath)
        {
            if (_openGuidedArchiveWin != null && _openGuidedArchiveWin.IsLoaded)
            {
                try
                {
                    if (_openGuidedArchiveWin.WindowState == WindowState.Minimized)
                        _openGuidedArchiveWin.WindowState = WindowState.Normal;
                    _openGuidedArchiveWin.Activate();
                }
                catch { }
                return;
            }

            if (_archJob != null && _archJob.TaskHandle != null && !_archJob.TaskHandle.IsCompleted)
            {
                MessageBox.Show("Un archivage est déjà en cours. Patientez ou cliquez sur Arrêter.", "TreeGauge 1.0.0 — Archivage guidé", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var cmbY = Ctrl<ComboBox>("CmbArchThreshold");
            var selY = cmbY != null ? cmbY.SelectedItem as ComboBoxItem : null;
            int initYears = 2;
            if (selY != null && selY.Tag != null) int.TryParse(Convert.ToString(selY.Tag), out initYears);
            bool initUseAccess = IsChecked("RbArchByAccess");

            Action<FolderNode> openNonModalWizard = delegate(FolderNode nodeToUse)
            {
                if (nodeToUse == null || string.IsNullOrWhiteSpace(nodeToUse.FullPath))
                {
                    MessageBox.Show("Lancez d'abord une analyse et sélectionnez un dossier dans la colonne de gauche.", "TreeGauge 1.0.0 — Archivage guidé", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                if (nodeToUse.FullPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                    nodeToUse.FullPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show("L'assistant d'archivage guidé opère uniquement sur les dossiers locaux internes ou partages réseau SMB (consultation seule pour SharePoint Online).", "TreeGauge 1.0.0 — Archivage guidé", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                var guidedDlg = BuildGuidedArchiveWizardWindow(nodeToUse, initYears * 12, initUseAccess);
                _openGuidedArchiveWin = guidedDlg;
                guidedDlg.Closed += delegate { if (_openGuidedArchiveWin == guidedDlg) _openGuidedArchiveWin = null; };
                guidedDlg.Show();
            };

            FolderNode targetNode = _activeNode;
            if (!string.IsNullOrWhiteSpace(specificFolderPath) && Directory.Exists(specificFolderPath))
            {
                FolderNode root = _activeNode != null ? GetRootOfNode(_activeNode) : null;
                FolderNode found = FindFolderNodeByPath(root, specificFolderPath);
                if (found != null)
                {
                    openNonModalWizard(found);
                    return;
                }
                // Analyse asynchrone en arrière-plan pour ne jamais bloquer l'interface TreeGauge
                string pathToScan = specificFolderPath;
                System.Threading.Tasks.Task.Run(delegate
                {
                    FolderNode scanned = null;
                    try
                    {
                        var sc = new Scanner();
                        using (var cts = new System.Threading.CancellationTokenSource())
                        {
                            var sr = sc.StartScanAsync(pathToScan, cts.Token).GetAwaiter().GetResult();
                            if (sr != null && sr.Root != null) { sr.Root.FinalizeTree(); scanned = sr.Root; }
                        }
                    }
                    catch { }
                    MainWindow.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        openNonModalWizard(scanned ?? targetNode);
                    }));
                });
                return;
            }

            openNonModalWizard(targetNode);
        }
    }
}
