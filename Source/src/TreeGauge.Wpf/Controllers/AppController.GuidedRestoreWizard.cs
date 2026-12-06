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
    internal partial class AppController
    {
        /// <summary>
        /// Nouvel assistant dédié de RESTAURATION guidée en 4 étapes (copie uniquement, 0 risque) :
        ///   Étape 1 : Sélectionner le fichier manifeste CSV de l'archive (TreeGauge_Archive_Manifest_*.csv)
        ///   Étape 2 : Choisir l'emplacement de restauration (origine ou autre dossier disque interne/réseau — USB bloqué) + règle d'écrasement
        ///   Étape 3 : Récapitulatif & Copie de restauration (bouton dans la barre inférieure — l'archive reste 100 % intacte)
        ///   Étape 4 : Validation automatique SHA-256 prouvant que les données restaurées sont 100 % identiques à l'état d'avant archivage
        /// </summary>
        internal Window BuildGuidedRestoreWizardWindow(string initialArchiveDir, string initialRestoreTarget)
        {
            return BuildGuidedRestoreWizardWindow(initialArchiveDir, initialRestoreTarget, "");
        }

        internal Window BuildGuidedRestoreWizardWindow(string initialArchiveDir, string initialRestoreTarget, string initialManifestCsvPath)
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
            string bgRed = _isDarkTheme ? "#331A1D" : "#FEF2F2";
            string bdRed = _isDarkTheme ? "#8F323B" : "#FCA5A5";
            string fgRed = _isDarkTheme ? "#FCA5A5" : "#B91C1C";
            string bgGridRow = _isDarkTheme ? "#20242C" : "#FFFFFF";
            string bgGridAlt = _isDarkTheme ? "#262B35" : "#F8FAFC";

            string winTitle = isEn
                ? "TreeGauge 1.0.0 — Guided Safe Restore Wizard (4 Steps — Copy Only)"
                : "TreeGauge 1.0.0 — Assistant de Restauration Guidé & Sécurisé (4 étapes — Copie uniquement)";

            string xaml =
"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
"Title=\"" + XmlEsc(winTitle) + "\" Width=\"900\" Height=\"750\" MinWidth=\"740\" MinHeight=\"600\" WindowStartupLocation=\"CenterScreen\" ShowInTaskbar=\"True\" Background=\"" + bgApp + "\" Foreground=\"" + fgPri + "\" FontFamily=\"Segoe UI\">" +
"<Window.Resources>" + BuildWizardButtonStyleXaml(_isDarkTheme) + "</Window.Resources>" +
"<DockPanel Margin=\"16\">" +

"<!-- BANDEAU SUPÉRIEUR + 4 ÉTAPES -->" +
"<Border DockPanel.Dock=\"Top\" Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"10\" Padding=\"15,12\" Margin=\"0,0,0,12\"><StackPanel>" +
"<DockPanel Margin=\"0,0,0,10\">" +
"<Button x:Name=\"BtnRwHelp\" DockPanel.Dock=\"Right\" Width=\"30\" Height=\"30\" Padding=\"0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"Bold\" Content=\"?\" ToolTip=\"" + XmlEsc(isEn ? "Open restore help" : "Ouvrir l'aide de la restauration") + "\"/>" +
"<StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Guided Safe Restore Assistant (Copy Only)" : "Assistant de restauration guidé (Copie uniquement)") + "\" FontSize=\"16\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Zero-risk recovery: files are strictly COPIED back from your archive (never moved or deleted), then verified by SHA-256 against their pre-archive state. External USB drives are blocked." : "Restauration 0 risque : les fichiers sont strictement COPIÉS depuis votre archive (jamais déplacés ni supprimés), puis validés par SHA-256 par rapport à leur état d'avant archivage. Supports USB bloqués.") + "\" FontSize=\"11.5\" Foreground=\"" + fgMut + "\" Margin=\"0,2,0,0\" TextWrapping=\"Wrap\"/>" +
"</StackPanel>" +
"</DockPanel>" +

"<UniformGrid Columns=\"4\">" +
"<Border x:Name=\"RwPill1\" Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"1.5\" CornerRadius=\"6\" Padding=\"8,6\" Margin=\"0,0,6,0\"><TextBlock x:Name=\"RwTxt1\" Text=\"" + XmlEsc(isEn ? "1. CSV Manifest" : "1. Manifeste CSV") + "\" FontSize=\"11.5\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\" HorizontalAlignment=\"Center\"/></Border>" +
"<Border x:Name=\"RwPill2\" Background=\"" + bgHdr + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"6\" Padding=\"8,6\" Margin=\"3,0,3,0\"><TextBlock x:Name=\"RwTxt2\" Text=\"" + XmlEsc(isEn ? "2. Destination" : "2. Destination") + "\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgMut + "\" HorizontalAlignment=\"Center\"/></Border>" +
"<Border x:Name=\"RwPill3\" Background=\"" + bgHdr + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"6\" Padding=\"8,6\" Margin=\"3,0,3,0\"><TextBlock x:Name=\"RwTxt3\" Text=\"" + XmlEsc(isEn ? "3. Copy Restore" : "3. Copie") + "\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgMut + "\" HorizontalAlignment=\"Center\"/></Border>" +
"<Border x:Name=\"RwPill4\" Background=\"" + bgHdr + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"6\" Padding=\"8,6\" Margin=\"6,0,0,0\"><TextBlock x:Name=\"RwTxt4\" Text=\"" + XmlEsc(isEn ? "4. SHA-256 Check" : "4. Validation SHA-256") + "\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgMut + "\" HorizontalAlignment=\"Center\"/></Border>" +
"</UniformGrid>" +
"</StackPanel></Border>" +

"<!-- BARRE DE BOUTONS BASSE -->" +
"<Border DockPanel.Dock=\"Bottom\" Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,9\" Margin=\"0,12,0,0\">" +
"<DockPanel>" +
"<StackPanel Orientation=\"Horizontal\" DockPanel.Dock=\"Right\">" +
"<Button x:Name=\"BtnRwBack\" Content=\"" + XmlEsc(isEn ? "← Previous" : "← Précédent") + "\" MinWidth=\"104\" Height=\"34\" Padding=\"14,0\" Margin=\"0,0,8,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" Visibility=\"Collapsed\"/>" +
"<Button x:Name=\"BtnRwNext\" Content=\"" + XmlEsc(isEn ? "Next →" : "Suivant →") + "\" MinWidth=\"120\" Height=\"34\" Padding=\"18,0\" Background=\"#2563EB\" Foreground=\"#FFFFFF\" BorderBrush=\"#1D4ED8\" FontWeight=\"Bold\" FontSize=\"12.5\" IsEnabled=\"False\"/>" +
"<Button x:Name=\"BtnRwStartCopy\" Visibility=\"Collapsed\" Height=\"34\" Padding=\"18,0\" Background=\"#059669\" Foreground=\"#FFFFFF\" BorderBrush=\"#047857\" FontWeight=\"Bold\" FontSize=\"12.5\" Content=\"" + XmlEsc(isEn ? "Start Copy-Only Restore →" : "Lancer la restauration (copie uniquement) →") + "\"/>" +
"<Button x:Name=\"BtnRwStop\" Visibility=\"Collapsed\" Height=\"34\" Padding=\"14,0\" Margin=\"8,0,0,0\" Background=\"#DC2626\" Foreground=\"#FFFFFF\" BorderBrush=\"#991B1B\" FontWeight=\"Bold\" Content=\"" + XmlEsc(isEn ? "Stop" : "Arrêter") + "\"/>" +
"<Button x:Name=\"BtnRwClose\" Content=\"" + XmlEsc(isEn ? "Cancel" : "Annuler") + "\" MinWidth=\"104\" Height=\"34\" Padding=\"16,0\" Margin=\"8,0,0,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"/>" +
"</StackPanel>" +
"<TextBlock x:Name=\"LblRwFooter\" Text=\"\" VerticalAlignment=\"Center\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgMut + "\" TextWrapping=\"Wrap\" Margin=\"0,0,12,0\"/>" +
"</DockPanel>" +
"</Border>" +

"<ScrollViewer VerticalScrollBarVisibility=\"Auto\"><Grid>" +

"<!-- ==================== ÉTAPE 1 : MANIFESTE CSV ==================== -->" +
"<StackPanel x:Name=\"PnlRwStep1\" Visibility=\"Visible\">" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"10\" Padding=\"20,18\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Step 1 of 4 — Select the Archive CSV Manifest File" : "Étape 1 sur 4 — Sélectionnez le fichier manifeste CSV de l'archive") + "\" FontSize=\"15.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,6\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Select the TreeGauge_Archive_Manifest_*.csv file created inside your archive folder. TreeGauge will automatically read the original folder tree and file list." : "Sélectionnez le fichier TreeGauge_Archive_Manifest_*.csv créé dans le dossier d'archive. TreeGauge retrouve automatiquement le dossier d'origine et toute l'arborescence exacte.") + "\" FontSize=\"12.5\" Foreground=\"" + fgMut + "\" TextWrapping=\"Wrap\" Margin=\"0,0,0,14\"/>" +

"<Grid Margin=\"0,0,0,12\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"Auto\"/></Grid.ColumnDefinitions>" +
"<TextBox x:Name=\"TxtRwManifest\" Grid.Column=\"0\" Height=\"32\" VerticalContentAlignment=\"Center\" Padding=\"9,2\" Margin=\"0,0,8,0\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\"/>" +
"<Button x:Name=\"BtnRwBrowseManifest\" Grid.Column=\"1\" Height=\"32\" Padding=\"14,0\" Background=\"#2563EB\" Foreground=\"#FFFFFF\" BorderBrush=\"#1D4ED8\" FontWeight=\"Bold\" Content=\"" + XmlEsc(isEn ? "Choose CSV Manifest..." : "Choisir le manifeste CSV...") + "\"/>" +
"</Grid>" +

"<Border x:Name=\"BrdRwManifestOk\" Visibility=\"Collapsed\" Background=\"" + bgGreen + "\" BorderBrush=\"" + bdGreen + "\" BorderThickness=\"3,1,1,1\" CornerRadius=\"8\" Padding=\"14,11\" Margin=\"0,0,0,10\"><StackPanel>" +
"<TextBlock x:Name=\"LblRwManTitle\" Text=\"\" FontSize=\"13.5\" FontWeight=\"Bold\" Foreground=\"" + fgGreen + "\"/>" +
"<TextBlock x:Name=\"LblRwManDetails\" Text=\"\" FontSize=\"12\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\" Margin=\"0,4,0,0\"/>" +
"</StackPanel></Border>" +

"<Border x:Name=\"BrdRwManifestErr\" Visibility=\"Collapsed\" Background=\"" + bgRed + "\" BorderBrush=\"" + bdRed + "\" BorderThickness=\"1.5\" CornerRadius=\"8\" Padding=\"12,9\">" +
"<TextBlock x:Name=\"LblRwManErr\" Text=\"\" FontSize=\"12\" FontWeight=\"SemiBold\" Foreground=\"" + fgRed + "\" TextWrapping=\"Wrap\"/>" +
"</Border>" +
"</StackPanel></Border>" +
"</StackPanel>" +

"<!-- ==================== ÉTAPE 2 : EMPLACEMENT & SÉCURITÉ ==================== -->" +
"<StackPanel x:Name=\"PnlRwStep2\" Visibility=\"Collapsed\">" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"10\" Padding=\"20,16\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Step 2 of 4 — Restore Location & Safety Rule" : "Étape 2 sur 4 — Emplacement de restauration & règle de sécurité") + "\" FontSize=\"15.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,6\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Only internal local drives (drive letter) or corporate SMB network shares (UNC) are permitted — external USB media, OneDrive, SharePoint, WebDAV, and cloud syncs are strictly blocked." : "Seuls un disque local interne (lettre de lecteur) ou un partage réseau UNC d'entreprise sont autorisés — les supports USB, OneDrive, SharePoint, WebDAV et synchronisations cloud sont strictement bloqués.") + "\" FontSize=\"12\" Foreground=\"" + fgMut + "\" TextWrapping=\"Wrap\" Margin=\"0,0,0,12\"/>" +

"<Border x:Name=\"CardRwOrig\" Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"2\" CornerRadius=\"8\" Padding=\"14,11\" Margin=\"0,0,0,10\"><StackPanel>" +
"<RadioButton x:Name=\"RbRwOrig\" GroupName=\"RwLoc\" IsChecked=\"True\" FontSize=\"13.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Content=\"" + XmlEsc(isEn ? "Restore to original pre-archive location (Recommended)" : "Restaurer à l'emplacement d'origine d'avant archivage (Recommandé)") + "\"/>" +
"<TextBlock x:Name=\"LblRwOrigPath\" Text=\"\" FontFamily=\"Consolas\" FontSize=\"11.5\" Foreground=\"" + fgBlue + "\" Margin=\"24,5,0,0\" TextTrimming=\"CharacterEllipsis\"/>" +
"</StackPanel></Border>" +

"<Border x:Name=\"CardRwCustom\" Background=\"" + bgHdr + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"14,11\" Margin=\"0,0,0,10\"><StackPanel>" +
"<RadioButton x:Name=\"RbRwCustom\" GroupName=\"RwLoc\" FontSize=\"13.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Content=\"" + XmlEsc(isEn ? "Restore into another folder (folder A will be created automatically inside it):" : "Restaurer dans un autre emplacement (le dossier d'origine A y sera recréé automatiquement) :") + "\"/>" +
"<Grid Margin=\"24,8,0,4\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"Auto\"/></Grid.ColumnDefinitions>" +
"<TextBox x:Name=\"TxtRwCustomTarget\" Grid.Column=\"0\" Height=\"30\" VerticalContentAlignment=\"Center\" Padding=\"8,2\" Margin=\"0,0,8,0\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" IsEnabled=\"False\"/>" +
"<Button x:Name=\"BtnRwBrowseTarget\" Grid.Column=\"1\" Content=\"" + XmlEsc(isEn ? "Browse (Windows Explorer)..." : "Parcourir (Explorateur)...") + "\" Height=\"30\" Padding=\"12,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" IsEnabled=\"False\"/>" +
"</Grid>" +
"<TextBlock x:Name=\"LblRwCustomPreview\" Text=\"\" FontFamily=\"Consolas\" FontSize=\"11.2\" FontWeight=\"SemiBold\" Foreground=\"" + fgBlue + "\" Margin=\"24,2,0,0\" TextTrimming=\"CharacterEllipsis\"/>" +
"</StackPanel></Border>" +

"<Border x:Name=\"BrdRwUsbBlock\" Visibility=\"Collapsed\" Background=\"" + bgRed + "\" BorderBrush=\"" + bdRed + "\" BorderThickness=\"2\" CornerRadius=\"7\" Padding=\"11,8\" Margin=\"0,0,0,10\">" +
"<TextBlock x:Name=\"LblRwUsbBlock\" Text=\"\" FontSize=\"11.8\" FontWeight=\"Bold\" Foreground=\"" + fgRed + "\" TextWrapping=\"Wrap\"/>" +
"</Border>" +

"<Border Background=\"" + bgHdr + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"14,11\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "If an identical file already exists at destination:" : "Si un fichier du même nom existe déjà à destination :") + "\" FontSize=\"12.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,7\"/>" +
"<RadioButton x:Name=\"RbRwAskConflict\" GroupName=\"RwConflict\" IsChecked=\"True\" Foreground=\"" + fgPri + "\" FontWeight=\"Bold\" Margin=\"0,0,0,5\" Content=\"" + XmlEsc(isEn ? "Ask me what to do (Overwrite, Skip, or Apply to all) — Recommended" : "Me demander l'action à effectuer (Écraser, Ignorer ou Appliquer à tous) — Recommandé") + "\"/>" +
"<RadioButton x:Name=\"RbRwSkipExist\" GroupName=\"RwConflict\" Foreground=\"" + fgPri + "\" FontWeight=\"SemiBold\" Margin=\"0,0,0,5\" Content=\"" + XmlEsc(isEn ? "Never overwrite existing files (automatically skip all)" : "Ne jamais écraser les fichiers déjà présents (ignorer tout automatiquement)") + "\"/>" +
"<RadioButton x:Name=\"RbRwOvwDiff\" GroupName=\"RwConflict\" Foreground=\"" + fgPri + "\" Content=\"" + XmlEsc(isEn ? "Automatically overwrite only if existing file differs (size or SHA-256 mismatch)" : "Écraser automatiquement uniquement si le fichier existant est différent (taille ou SHA-256)") + "\"/>" +
"</StackPanel></Border>" +
"</StackPanel></Border>" +
"</StackPanel>" +

"<!-- ==================== ÉTAPE 3 : RÉCAPITULATIF & COPIE ==================== -->" +
"<StackPanel x:Name=\"PnlRwStep3\" Visibility=\"Collapsed\">" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"10\" Padding=\"20,16\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Step 3 of 4 — Review & Copy-Only Restore" : "Étape 3 sur 4 — Récapitulatif & Copie de restauration") + "\" FontSize=\"15.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,10\"/>" +

"<Border Background=\"" + bgGreen + "\" BorderBrush=\"" + bdGreen + "\" BorderThickness=\"3,1,1,1\" CornerRadius=\"8\" Padding=\"14,11\" Margin=\"0,0,0,12\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "READY FOR COPY-ONLY RESTORE (ARCHIVE REMAINS 100% INTACT)" : "PRÊT POUR LA RESTAURATION PAR COPIE UNIQUEMENT (ARCHIVE 100 % INTACTE)") + "\" FontSize=\"11\" FontWeight=\"Bold\" Foreground=\"" + fgGreen + "\" Margin=\"0,0,0,5\"/>" +
"<TextBlock x:Name=\"LblRwRecap\" Text=\"\" FontSize=\"12.2\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\" LineHeight=\"20\"/>" +
"</StackPanel></Border>" +

"<Border x:Name=\"PnlRwCopyProg\" Visibility=\"Collapsed\" Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"13,10\"><StackPanel>" +
"<DockPanel Margin=\"0,0,0,5\"><TextBlock x:Name=\"LblRwCopyPct\" DockPanel.Dock=\"Right\" Text=\"0 %\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\"/><TextBlock x:Name=\"LblRwCopyPhase\" Text=\"\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" TextTrimming=\"CharacterEllipsis\"/></DockPanel>" +
"<ProgressBar x:Name=\"PbRwCopy\" Minimum=\"0\" Maximum=\"100\" Value=\"0\" Height=\"10\"/>" +
"<TextBlock x:Name=\"LblRwCopyDet\" Text=\"\" FontSize=\"11\" Foreground=\"" + fgMut + "\" Margin=\"0,4,0,0\" TextTrimming=\"CharacterEllipsis\"/>" +
"</StackPanel></Border>" +
"</StackPanel></Border>" +
"</StackPanel>" +

"<!-- ==================== ÉTAPE 4 : VALIDATION SHA-256 POST-RESTAURATION ==================== -->" +
"<StackPanel x:Name=\"PnlRwStep4\" Visibility=\"Collapsed\">" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"10\" Padding=\"20,16\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Step 4 of 4 — Pre-Archive Integrity Validation (SHA-256)" : "Étape 4 sur 4 — Validation d'identité par rapport à l'état d'avant archivage (SHA-256)") + "\" FontSize=\"15.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,10\"/>" +

"<WrapPanel Orientation=\"Horizontal\" Margin=\"0,0,0,10\">" +
"<Button x:Name=\"BtnRwReverify\" Height=\"32\" Padding=\"14,0\" Margin=\"0,2,8,2\" Background=\"#2563EB\" Foreground=\"#FFFFFF\" BorderBrush=\"#1D4ED8\" FontWeight=\"Bold\" Content=\"" + XmlEsc(isEn ? "Re-run SHA-256 Validation" : "Relancer la validation SHA-256") + "\"/>" +
"<Button x:Name=\"BtnRwOpenRestored\" Height=\"32\" Padding=\"14,0\" Margin=\"0,2,0,2\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" Content=\"" + XmlEsc(isEn ? "Open Restored Folder" : "Ouvrir le dossier restauré") + "\"/>" +
"</WrapPanel>" +

"<Border x:Name=\"PnlRwValProg\" Visibility=\"Collapsed\" Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,9\" Margin=\"0,0,0,10\"><StackPanel>" +
"<DockPanel Margin=\"0,0,0,5\"><TextBlock x:Name=\"LblRwValPct\" DockPanel.Dock=\"Right\" Text=\"0 %\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\"/><TextBlock x:Name=\"LblRwValPhase\" Text=\"\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" TextTrimming=\"CharacterEllipsis\"/></DockPanel>" +
"<ProgressBar x:Name=\"PbRwVal\" Minimum=\"0\" Maximum=\"100\" Value=\"0\" Height=\"10\"/>" +
"<TextBlock x:Name=\"LblRwValDet\" Text=\"\" FontSize=\"11\" Foreground=\"" + fgMut + "\" Margin=\"0,4,0,0\" TextTrimming=\"CharacterEllipsis\"/>" +
"</StackPanel></Border>" +

"<UniformGrid x:Name=\"PnlRwValKpis\" Visibility=\"Collapsed\" Columns=\"3\" Margin=\"0,0,0,10\">" +
"<Border Background=\"" + bgGreen + "\" BorderBrush=\"" + bdGreen + "\" BorderThickness=\"3,1,1,1\" CornerRadius=\"7\" Padding=\"11,8\" Margin=\"0,0,6,0\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "IDENTICAL TO PRE-ARCHIVE" : "IDENTIQUES À L'ORIGINE") + "\" FontSize=\"10.5\" FontWeight=\"Bold\" Foreground=\"" + fgGreen + "\"/>" +
"<TextBlock x:Name=\"LblRwValOk\" Text=\"0\" FontSize=\"15\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,2,0,0\"/>" +
"</StackPanel></Border>" +
"<Border Background=\"" + bgRed + "\" BorderBrush=\"" + bdRed + "\" BorderThickness=\"3,1,1,1\" CornerRadius=\"7\" Padding=\"11,8\" Margin=\"3,0,3,0\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "ANOMALIES / DIFFERENCES" : "ANOMALIES / DIFFÉRENCES") + "\" FontSize=\"10.5\" FontWeight=\"Bold\" Foreground=\"" + fgRed + "\"/>" +
"<TextBlock x:Name=\"LblRwValErr\" Text=\"0\" FontSize=\"15\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,2,0,0\"/>" +
"</StackPanel></Border>" +
"<Border Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"3,1,1,1\" CornerRadius=\"7\" Padding=\"11,8\" Margin=\"6,0,0,0\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "VALIDATED VOLUME" : "VOLUME VALIDÉ") + "\" FontSize=\"10.5\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\"/>" +
"<TextBlock x:Name=\"LblRwValBytes\" Text=\"0 o\" FontSize=\"15\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,2,0,0\"/>" +
"</StackPanel></Border>" +
"</UniformGrid>" +

"<Border x:Name=\"BrdRwValBanner\" Visibility=\"Collapsed\" Background=\"" + bgGreen + "\" BorderBrush=\"" + bdGreen + "\" BorderThickness=\"1.5\" CornerRadius=\"7\" Padding=\"12,9\" Margin=\"0,0,0,10\">" +
"<TextBlock x:Name=\"LblRwValBanner\" Text=\"\" FontSize=\"12.2\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\"/>" +
"</Border>" +

"<DataGrid x:Name=\"RwValAnomGrid\" Visibility=\"Collapsed\" Height=\"140\" AutoGenerateColumns=\"False\" IsReadOnly=\"True\" HeadersVisibility=\"Column\" GridLinesVisibility=\"Horizontal\" RowHeight=\"24\" Background=\"" + bgGridRow + "\" RowBackground=\"" + bgGridRow + "\" AlternatingRowBackground=\"" + bgGridAlt + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\">" +
"<DataGrid.Columns>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Relative path" : "Chemin relatif") + "\" Binding=\"{Binding RelPath}\" Width=\"*\"/>" +
"<DataGridTextColumn Header=\"" + XmlEsc(isEn ? "Difference / Anomaly" : "Différence / Anomalie") + "\" Binding=\"{Binding Reason}\" Width=\"270\"/>" +
"</DataGrid.Columns></DataGrid>" +
"</StackPanel></Border>" +
"</StackPanel>" +

"</Grid></ScrollViewer>" +
"</DockPanel></Window>";

            var dlg = Program.LoadXamlWindow(xaml);
            ApplyUiFontScaleToWindow(dlg);
            // Fenêtre non-modale indépendante (ShowInTaskbar=True, sans Owner verrouillant MainWindow)
            dlg.SourceInitialized += delegate { try { IntPtr h = new WindowInteropHelper(dlg).Handle; if (h != IntPtr.Zero) ThemeHelper.SetTitleBarDarkMode(h, _isDarkTheme); } catch { } };

            var pills = new Border[] { dlg.FindName("RwPill1") as Border, dlg.FindName("RwPill2") as Border, dlg.FindName("RwPill3") as Border, dlg.FindName("RwPill4") as Border };
            var pillTxts = new TextBlock[] { dlg.FindName("RwTxt1") as TextBlock, dlg.FindName("RwTxt2") as TextBlock, dlg.FindName("RwTxt3") as TextBlock, dlg.FindName("RwTxt4") as TextBlock };
            var panels = new UIElement[] { dlg.FindName("PnlRwStep1") as UIElement, dlg.FindName("PnlRwStep2") as UIElement, dlg.FindName("PnlRwStep3") as UIElement, dlg.FindName("PnlRwStep4") as UIElement };

            var btnHelp = dlg.FindName("BtnRwHelp") as Button;
            var btnBack = dlg.FindName("BtnRwBack") as Button;
            var btnNext = dlg.FindName("BtnRwNext") as Button;
            var btnStartCopy = dlg.FindName("BtnRwStartCopy") as Button;
            var btnStop = dlg.FindName("BtnRwStop") as Button;
            var btnClose = dlg.FindName("BtnRwClose") as Button;
            var lblFoot = dlg.FindName("LblRwFooter") as TextBlock;

            // Step 1
            var txtMan = dlg.FindName("TxtRwManifest") as TextBox;
            var btnBrwMan = dlg.FindName("BtnRwBrowseManifest") as Button;
            var brdManOk = dlg.FindName("BrdRwManifestOk") as UIElement;
            var lblManTitle = dlg.FindName("LblRwManTitle") as TextBlock;
            var lblManDet = dlg.FindName("LblRwManDetails") as TextBlock;
            var brdManErr = dlg.FindName("BrdRwManifestErr") as UIElement;
            var lblManErr = dlg.FindName("LblRwManErr") as TextBlock;

            // Step 2
            var cardOrig = dlg.FindName("CardRwOrig") as Border;
            var cardCustom = dlg.FindName("CardRwCustom") as Border;
            var rbOrig = dlg.FindName("RbRwOrig") as RadioButton;
            var rbCustom = dlg.FindName("RbRwCustom") as RadioButton;
            var lblOrigPath = dlg.FindName("LblRwOrigPath") as TextBlock;
            var txtCustomTgt = dlg.FindName("TxtRwCustomTarget") as TextBox;
            var btnBrwTgt = dlg.FindName("BtnRwBrowseTarget") as Button;
            var lblCustomPrev = dlg.FindName("LblRwCustomPreview") as TextBlock;
            var brdUsb = dlg.FindName("BrdRwUsbBlock") as UIElement;
            var lblUsb = dlg.FindName("LblRwUsbBlock") as TextBlock;
            var rbAskConflict = dlg.FindName("RbRwAskConflict") as RadioButton;
            var rbOvwDiff = dlg.FindName("RbRwOvwDiff") as RadioButton;

            // Step 3
            var lblRecap = dlg.FindName("LblRwRecap") as TextBlock;
            var pnlCopyProg = dlg.FindName("PnlRwCopyProg") as UIElement;
            var pbCopy = dlg.FindName("PbRwCopy") as ProgressBar;
            var lblCopyPct = dlg.FindName("LblRwCopyPct") as TextBlock;
            var lblCopyPhase = dlg.FindName("LblRwCopyPhase") as TextBlock;
            var lblCopyDet = dlg.FindName("LblRwCopyDet") as TextBlock;

            // Step 4
            var btnReverify = dlg.FindName("BtnRwReverify") as Button;
            var btnOpenRest = dlg.FindName("BtnRwOpenRestored") as Button;
            var pnlValProg = dlg.FindName("PnlRwValProg") as UIElement;
            var pbVal = dlg.FindName("PbRwVal") as ProgressBar;
            var lblValPct = dlg.FindName("LblRwValPct") as TextBlock;
            var lblValPhase = dlg.FindName("LblRwValPhase") as TextBlock;
            var lblValDet = dlg.FindName("LblRwValDet") as TextBlock;
            var pnlValKpis = dlg.FindName("PnlRwValKpis") as UIElement;
            var lblValOk = dlg.FindName("LblRwValOk") as TextBlock;
            var lblValErr = dlg.FindName("LblRwValErr") as TextBlock;
            var lblValBytes = dlg.FindName("LblRwValBytes") as TextBlock;
            var brdValBanner = dlg.FindName("BrdRwValBanner") as Border;
            var lblValBanner = dlg.FindName("LblRwValBanner") as TextBlock;
            var anomGrid = dlg.FindName("RwValAnomGrid") as DataGrid;

            int currentStep = 1;
            ManifestRestorePlan loadedPlan = null;
            MirrorRestoreJob restoreJob = null;
            MirrorRestoreResult restoreResult = null;
            ArchiveHistoryEntry activeRestHistory = null;
            MirrorVerifyJob valJob = null;

            if (txtCustomTgt != null && !string.IsNullOrWhiteSpace(initialRestoreTarget))
                txtCustomTgt.Text = initialRestoreTarget;

            Func<bool> validateStep2Dest = delegate
            {
                bool custom = (rbCustom != null && rbCustom.IsChecked == true);
                if (cardOrig != null) { cardOrig.Background = HexBrush(!custom ? bgBlue : bgHdr); cardOrig.BorderBrush = HexBrush(!custom ? bdBlue : bdCard); cardOrig.BorderThickness = new Thickness(!custom ? 2 : 1); }
                if (cardCustom != null) { cardCustom.Background = HexBrush(custom ? bgBlue : bgHdr); cardCustom.BorderBrush = HexBrush(custom ? bdBlue : bdCard); cardCustom.BorderThickness = new Thickness(custom ? 2 : 1); }
                if (txtCustomTgt != null) txtCustomTgt.IsEnabled = custom;
                if (btnBrwTgt != null) btnBrwTgt.IsEnabled = custom;

                string targetToCheck = "";
                if (!custom && loadedPlan != null) targetToCheck = loadedPlan.CommonOriginalRoot ?? "";
                else if (custom) targetToCheck = txtCustomTgt != null ? (txtCustomTgt.Text ?? "").Trim() : "";

                if (lblCustomPrev != null)
                {
                    if (custom && loadedPlan != null && !string.IsNullOrWhiteSpace(targetToCheck))
                    {
                        string eff = ArchiveActionEngine.ComputeMirrorEffectiveDestRoot(
                            !string.IsNullOrWhiteSpace(loadedPlan.CommonOriginalRoot) ? loadedPlan.CommonOriginalRoot : loadedPlan.ManifestDir,
                            targetToCheck);
                        lblCustomPrev.Text = (isEn ? "Folder created: " : "Dossier restauré créé : ") + eff;
                    }
                    else lblCustomPrev.Text = "";
                }

                bool ok = !string.IsNullOrWhiteSpace(targetToCheck);
                string blockMsg = "";
                if (ok)
                {
                    if (!MirrorSafetyEngine.ValidateEnterpriseStorageDestination(targetToCheck, isEn, out blockMsg))
                        ok = false;
                    else if (loadedPlan != null && MirrorSafetyEngine.ArePathsNestedOrEqual(loadedPlan.ManifestDir, targetToCheck))
                    {
                        ok = false;
                        blockMsg = isEn ? "Restore target cannot be identical to or inside the archive folder." : "La destination de restauration ne peut pas être identique ni imbriquée dans l'archive.";
                    }
                }
                if (brdUsb != null && lblUsb != null)
                {
                    brdUsb.Visibility = (!ok && !string.IsNullOrWhiteSpace(blockMsg)) ? Visibility.Visible : Visibility.Collapsed;
                    lblUsb.Text = blockMsg;
                }
                if (currentStep == 2 && btnNext != null) btnNext.IsEnabled = ok && loadedPlan != null;
                return ok;
            };

            Action<string> tryLoadManifest = delegate(string csvPath)
            {
                loadedPlan = null;
                if (brdManOk != null) brdManOk.Visibility = Visibility.Collapsed;
                if (brdManErr != null) brdManErr.Visibility = Visibility.Collapsed;
                if (string.IsNullOrWhiteSpace(csvPath) || !File.Exists(csvPath))
                {
                    if (currentStep == 1 && btnNext != null) btnNext.IsEnabled = false;
                    return;
                }
                try
                {
                    loadedPlan = MirrorSafetyEngine.ParseMirrorManifestCsv(csvPath, isEn);
                    if (brdManOk != null) brdManOk.Visibility = Visibility.Visible;
                    if (lblManTitle != null) lblManTitle.Text = isEn
                        ? ("Manifest valid — Folder \"" + loadedPlan.RootFolderName + "\" (" + loadedPlan.TotalFiles.ToString("N0") + " file(s) • " + FormatSize(loadedPlan.TotalBytes) + ")")
                        : ("Manifeste valide — Dossier « " + loadedPlan.RootFolderName + " » (" + loadedPlan.TotalFiles.ToString("N0") + " fichier(s) • " + FormatSize(loadedPlan.TotalBytes) + ")");
                    if (lblManDet != null)
                    {
                        string shaInfo = loadedPlan.SealedSha256Count > 0
                            ? (isEn
                                ? ("\nPre-archive SHA-256 seals recorded in manifest: " + loadedPlan.SealedSha256Count.ToString("N0") + " / " + loadedPlan.TotalFiles.ToString("N0"))
                                : ("\nEmpreintes SHA-256 d'origine scellées dans le manifeste : " + loadedPlan.SealedSha256Count.ToString("N0") + " / " + loadedPlan.TotalFiles.ToString("N0")))
                            : "";
                        lblManDet.Text = (isEn ? "Original location: " : "Emplacement d'origine : ") + loadedPlan.CommonOriginalRoot + shaInfo;
                    }
                    if (lblOrigPath != null) lblOrigPath.Text = loadedPlan.CommonOriginalRoot;
                    if (currentStep == 1 && btnNext != null) btnNext.IsEnabled = true;
                    if (lblFoot != null) lblFoot.Text = isEn ? "Manifest loaded. Click Next to choose restore destination." : "Manifeste chargé. Cliquez sur Suivant pour choisir la destination.";
                }
                catch (Exception ex)
                {
                    if (brdManErr != null) brdManErr.Visibility = Visibility.Visible;
                    if (lblManErr != null) lblManErr.Text = ex.Message;
                    if (currentStep == 1 && btnNext != null) btnNext.IsEnabled = false;
                }
            };

            Action<int> goToStep = delegate(int step)
            {
                currentStep = Math.Max(1, Math.Min(4, step));
                for (int i = 0; i < 4; i++)
                {
                    int idx = i + 1;
                    if (panels[i] != null) panels[i].Visibility = (idx == currentStep) ? Visibility.Visible : Visibility.Collapsed;
                    if (pills[i] != null && pillTxts[i] != null)
                    {
                        if (idx == currentStep)
                        {
                            pills[i].Background = HexBrush(bgBlue); pills[i].BorderBrush = HexBrush(bdBlue); pills[i].BorderThickness = new Thickness(1.5);
                            pillTxts[i].Foreground = HexBrush(fgBlue); pillTxts[i].FontWeight = FontWeights.Bold;
                        }
                        else if (idx < currentStep)
                        {
                            pills[i].Background = HexBrush(bgGreen); pills[i].BorderBrush = HexBrush(bdGreen); pills[i].BorderThickness = new Thickness(1);
                            pillTxts[i].Foreground = HexBrush(fgGreen); pillTxts[i].FontWeight = FontWeights.SemiBold;
                        }
                        else
                        {
                            pills[i].Background = HexBrush(bgHdr); pills[i].BorderBrush = HexBrush(bdCard); pills[i].BorderThickness = new Thickness(1);
                            pillTxts[i].Foreground = HexBrush(fgMut); pillTxts[i].FontWeight = FontWeights.SemiBold;
                        }
                    }
                }
                if (btnBack != null) btnBack.Visibility = (currentStep > 1 && currentStep < 4) ? Visibility.Visible : Visibility.Collapsed;
                if (btnNext != null) btnNext.Visibility = (currentStep < 3) ? Visibility.Visible : Visibility.Collapsed;
                if (btnStartCopy != null) btnStartCopy.Visibility = (currentStep == 3) ? Visibility.Visible : Visibility.Collapsed;
                if (btnStop != null && currentStep != 3) btnStop.Visibility = Visibility.Collapsed;
                if (btnClose != null) btnClose.Content = (currentStep == 4) ? (isEn ? "Finish" : "Terminer") : (isEn ? "Cancel" : "Annuler");

                if (currentStep == 1)
                {
                    if (btnNext != null) btnNext.IsEnabled = (loadedPlan != null);
                    if (lblFoot != null) lblFoot.Text = isEn ? "Step 1/4 — Select the CSV manifest file then click Next." : "Étape 1/4 — Sélectionnez le manifeste CSV puis cliquez sur Suivant.";
                }
                else if (currentStep == 2)
                {
                    validateStep2Dest();
                    if (lblFoot != null) lblFoot.Text = isEn ? "Step 2/4 — Choose destination (local disk or network share only)." : "Étape 2/4 — Choisissez la destination (disque interne ou partage réseau).";
                }
                else if (currentStep == 3)
                {
                    bool restoreOrig = (rbOrig == null || rbOrig.IsChecked == true);
                    bool askConf = (rbAskConflict != null && rbAskConflict.IsChecked == true);
                    bool ovw = (rbOvwDiff != null && rbOvwDiff.IsChecked == true);
                    string effTarget = restoreOrig
                        ? (loadedPlan != null ? loadedPlan.CommonOriginalRoot : "")
                        : ArchiveActionEngine.ComputeMirrorEffectiveDestRoot(
                            loadedPlan != null && !string.IsNullOrWhiteSpace(loadedPlan.CommonOriginalRoot) ? loadedPlan.CommonOriginalRoot : (loadedPlan != null ? loadedPlan.ManifestDir : ""),
                            txtCustomTgt != null ? (txtCustomTgt.Text ?? "").Trim() : "");
                    string ruleTxtEn = askConf ? "Ask for each existing file (Overwrite / Skip / Apply to all)" : (ovw ? "Overwrite only if different (size/SHA-256)" : "Never overwrite existing files (skip all)");
                    string ruleTxtFr = askConf ? "Demander pour chaque fichier existant (Écraser / Ignorer / Appliquer à tous)" : (ovw ? "Écraser uniquement si différent (taille/SHA-256)" : "Ne jamais écraser les fichiers existants (ignorer tout)");
                    if (lblRecap != null && loadedPlan != null)
                    {
                        lblRecap.Text = isEn
                            ? ("• Archived folder: " + loadedPlan.RootFolderName + " (" + loadedPlan.TotalFiles.ToString("N0") + " file(s) • " + FormatSize(loadedPlan.TotalBytes) + ")\n" +
                               "• Restore destination: " + effTarget + "\n" +
                               "• Conflict rule: " + ruleTxtEn + "\n" +
                               "• Post-restore check: Automatic triple SHA-256 validation (Restored == Archive == Original manifest seal)")
                            : ("• Dossier archivé : " + loadedPlan.RootFolderName + " (" + loadedPlan.TotalFiles.ToString("N0") + " fichier(s) • " + FormatSize(loadedPlan.TotalBytes) + ")\n" +
                               "• Emplacement restauré : " + effTarget + "\n" +
                               "• Si fichier existant : " + ruleTxtFr + "\n" +
                               "• Contrôle final : Triple validation SHA-256 automatique (Restauré == Archive == Empreinte d'origine du manifeste)");
                    }
                    if (btnStartCopy != null) btnStartCopy.IsEnabled = (loadedPlan != null && restoreJob == null);
                    if (lblFoot != null) lblFoot.Text = isEn ? "Step 3/4 — Click Start Copy-Only Restore below." : "Étape 3/4 — Cliquez sur Lancer la restauration (copie uniquement).";
                }
                else if (currentStep == 4 && lblFoot != null)
                {
                    lblFoot.Text = isEn ? "Step 4/4 — Validating restored data against pre-archive state..." : "Étape 4/4 — Validation des données restaurées par rapport à l'état d'avant archivage...";
                }
            };

            // Step 4 Post-Restore Validation
            var valTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            var valSw = new Stopwatch();
            Action startPostRestoreValidation = delegate
            {
                if (loadedPlan == null || restoreResult == null || valJob != null) return;
                bool restoreOrig = (rbOrig == null || rbOrig.IsChecked == true);
                if (pnlValProg != null) pnlValProg.Visibility = Visibility.Visible;
                if (pnlValKpis != null) pnlValKpis.Visibility = Visibility.Collapsed;
                if (brdValBanner != null) brdValBanner.Visibility = Visibility.Collapsed;
                if (anomGrid != null) anomGrid.Visibility = Visibility.Collapsed;
                if (pbVal != null) pbVal.Value = 0;
                if (btnReverify != null) btnReverify.IsEnabled = false;
                valSw.Restart();
                valJob = MirrorSafetyEngine.StartPostRestoreValidation(loadedPlan, restoreResult.TargetRoot, restoreOrig, isEn);
                valTimer.Start();
            };

            valTimer.Tick += delegate
            {
                if (valJob == null) { valTimer.Stop(); return; }
                double pct = valJob.ProgressPercent;
                if (pbVal != null) pbVal.Value = pct;
                if (lblValPct != null) lblValPct.Text = string.Format("{0:0} %", Math.Floor(pct));
                if (lblValPhase != null) lblValPhase.Text = valJob.PhaseLabel ?? "";
                if (lblValDet != null) lblValDet.Text = valJob.ProcessedFiles.ToString("N0") + " / " + valJob.TotalFiles.ToString("N0") + " • " + FormatSize(valJob.ProcessedBytes) + " / " + FormatSize(valJob.TotalBytes) + " • " + (valJob.CurrentFile ?? "");
                if (!valJob.TaskHandle.IsCompleted) return;

                valTimer.Stop();
                valSw.Stop();
                var finished = valJob;
                valJob = null;
                if (btnReverify != null) btnReverify.IsEnabled = true;

                try
                {
                    var vRes = finished.TaskHandle.GetAwaiter().GetResult();
                    int anomCnt = vRes.MissingInSourceCount + vRes.SizeMismatchCount + vRes.HashMismatchCount + vRes.ReadErrorCount;
                    if (pnlValKpis != null) pnlValKpis.Visibility = Visibility.Visible;
                    if (lblValOk != null) lblValOk.Text = vRes.VerifiedIdenticalCount.ToString("N0") + " / " + vRes.TotalDestFiles.ToString("N0");
                    if (lblValErr != null) lblValErr.Text = anomCnt.ToString("N0");
                    if (lblValBytes != null) lblValBytes.Text = FormatSize(vRes.VerifiedBytes);
                    if (brdValBanner != null) brdValBanner.Visibility = Visibility.Visible;

                    if (vRes.IsStrictlyIdentical)
                    {
                        if (brdValBanner != null) { brdValBanner.Background = HexBrush(bgGreen); brdValBanner.BorderBrush = HexBrush(bdGreen); }
                        if (lblValBanner != null) lblValBanner.Text = isEn
                            ? ("RESTORE VALIDATED (100% IDENTICAL TO PRE-ARCHIVE STATE in " + valSw.Elapsed.ToString(@"mm\:ss") + "): All " + vRes.VerifiedIdenticalCount.ToString("N0") + " file(s) (" + FormatSize(vRes.VerifiedBytes) + ") match the pre-archive manifest & SHA-256 checksums. Archive remains 100% intact.")
                            : ("RESTAURATION VALIDÉE (100 % IDENTIQUE À L'ÉTAT D'AVANT ARCHIVAGE en " + valSw.Elapsed.ToString(@"mm\:ss") + ") : les " + vRes.VerifiedIdenticalCount.ToString("N0") + " fichier(s) (" + FormatSize(vRes.VerifiedBytes) + ") correspondent exactement au manifeste et aux empreintes SHA-256. L'archive reste 100 % intacte.");
                        if (lblFoot != null) lblFoot.Text = isEn ? "Restore 100% validated against pre-archive state." : "Restauration validée à 100 % (identique à l'état d'avant archivage).";
                        if (activeRestHistory != null)
                        {
                            activeRestHistory.Sha256Status = isEn ? "Verified 100%" : "Validé 100 %";
                            activeRestHistory.StatusLabel = isEn ? "Restored & Triple SHA-256 Validated" : "Restauré & Validé SHA-256";
                            try { ArchiveHistoryStore.Upsert(activeRestHistory, null); } catch { }
                        }
                    }
                    else
                    {
                        if (brdValBanner != null) { brdValBanner.Background = HexBrush(bgAmber); brdValBanner.BorderBrush = HexBrush(bdAmber); }
                        if (lblValBanner != null) lblValBanner.Text = isEn
                            ? ("DIFFERENCES DETECTED (" + anomCnt + " item(s)): Note that if you kept newer existing files untouched, they may differ from the archived version. Review the table below.")
                            : ("DIFFÉRENCES DÉTECTÉES (" + anomCnt + " élément(s)) : si vous avez choisi de ne pas écraser des fichiers déjà présents plus récents, ils peuvent différer de l'archive. Consultez le détail ci-dessous.");
                        if (anomGrid != null) { anomGrid.ItemsSource = vRes.Anomalies; anomGrid.Visibility = vRes.Anomalies.Count > 0 ? Visibility.Visible : Visibility.Collapsed; }
                        if (lblFoot != null) lblFoot.Text = isEn ? (anomCnt + " difference(s) reported.") : (anomCnt + " différence(s) signalée(s).");
                        if (activeRestHistory != null)
                        {
                            activeRestHistory.Sha256Status = isEn ? ("Diff (" + anomCnt + ")") : ("Écarts (" + anomCnt + ")");
                            activeRestHistory.StatusLabel = isEn ? ("Restored with " + anomCnt + " diff(s)") : ("Restauré (" + anomCnt + " écart(s))");
                            try { ArchiveHistoryStore.Upsert(activeRestHistory, null); } catch { }
                        }
                    }
                }
                catch (Exception ex) { if (lblFoot != null) lblFoot.Text = ex.Message; }
            };

            // Step 3 Copy Restore Timer
            var copyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            var copySw = new Stopwatch();
            copyTimer.Tick += delegate
            {
                if (restoreJob == null) { copyTimer.Stop(); return; }
                double pct = restoreJob.ProgressPercent;
                if (pbCopy != null) pbCopy.Value = pct;
                if (lblCopyPct != null) lblCopyPct.Text = string.Format("{0:0} %", Math.Floor(pct));
                if (lblCopyPhase != null) lblCopyPhase.Text = restoreJob.PhaseLabel ?? "";
                if (lblCopyDet != null) lblCopyDet.Text = restoreJob.ProcessedFiles.ToString("N0") + " / " + restoreJob.TotalFiles.ToString("N0") + " • " + FormatSize(restoreJob.ProcessedBytes) + " / " + FormatSize(restoreJob.TotalBytes) + " • " + (restoreJob.CurrentFile ?? "");
                if (!restoreJob.TaskHandle.IsCompleted) return;

                copyTimer.Stop();
                copySw.Stop();
                var finished = restoreJob;
                restoreJob = null;
                if (btnBack != null) btnBack.IsEnabled = true;
                if (btnStop != null) btnStop.Visibility = Visibility.Collapsed;
                if (btnStartCopy != null) btnStartCopy.IsEnabled = true;

                try
                {
                    restoreResult = finished.TaskHandle.GetAwaiter().GetResult();
                    WriteDeleteAuditEntry(restoreResult.TargetRoot, restoreResult.RestoredBytes, true, "RestaurationGuideeCopie", "Archivage", "Restored=" + restoreResult.RestoredCount + ";Skipped=" + restoreResult.SkippedExistingCount + ";Errors=" + restoreResult.ErrorCount);
                    if (restoreResult.WasCancelled)
                    {
                        if (lblFoot != null) lblFoot.Text = isEn ? "Restore cancelled." : "Restauration interrompue.";
                        return;
                    }
                    try
                    {
                        activeRestHistory = new ArchiveHistoryEntry
                        {
                            Id = Guid.NewGuid().ToString("N"),
                            Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                            OperationType = "Restauration",
                            FolderName = loadedPlan != null ? loadedPlan.RootFolderName : "",
                            SourcePath = loadedPlan != null ? loadedPlan.ManifestDir : "",
                            ArchivePath = restoreResult.TargetRoot ?? "",
                            CriterionLabel = isEn ? "Copy-only from CSV manifest" : "Copie depuis manifeste CSV",
                            FilesCount = restoreResult.RestoredCount,
                            BytesArchived = restoreResult.RestoredBytes,
                            SkippedCount = restoreResult.SkippedExistingCount,
                            ErrorCount = restoreResult.ErrorCount,
                            Sha256Status = isEn ? "Validating..." : "Validation...",
                            SourceCleaned = false,
                            ManifestCsvPath = loadedPlan != null ? loadedPlan.ManifestPath : "",
                            StatusLabel = isEn ? "Restored (SHA-256 check running)" : "Restauré (validation SHA-256)"
                        };
                        ArchiveHistoryStore.Upsert(activeRestHistory, null);
                    }
                    catch { }
                    goToStep(4);
                    startPostRestoreValidation();
                }
                catch (Exception ex)
                {
                    if (lblFoot != null) lblFoot.Text = ex.Message;
                    MessageBox.Show(ex.Message, winTitle, MessageBoxButton.OK, MessageBoxImage.Error);
                }
            };

            // Wire events
            if (btnHelp != null) btnHelp.Click += delegate { ShowToolHelpDialog("Archivage", dlg); };
            if (btnBack != null) btnBack.Click += delegate { if (restoreJob == null && valJob == null) goToStep(currentStep - 1); };
            if (btnNext != null) btnNext.Click += delegate { if (restoreJob == null && valJob == null) goToStep(currentStep + 1); };
            if (btnClose != null) btnClose.Click += delegate
            {
                if (restoreJob != null) { restoreJob.Cancel(); return; }
                if (valJob != null) { valJob.Cancel(); return; }
                dlg.Close();
            };

            if (btnBrwMan != null) btnBrwMan.Click += delegate
            {
                var ofd = new Microsoft.Win32.OpenFileDialog
                {
                    Title = isEn ? "Select TreeGauge Archive CSV Manifest" : "Sélectionner le fichier manifeste CSV TreeGauge",
                    Filter = isEn ? "TreeGauge CSV Manifest (*.csv)|*.csv|All files (*.*)|*.*" : "Manifeste CSV TreeGauge (*.csv)|*.csv|Tous les fichiers (*.*)|*.*",
                    CheckFileExists = true
                };
                if (!string.IsNullOrWhiteSpace(initialArchiveDir) && Directory.Exists(initialArchiveDir))
                    ofd.InitialDirectory = initialArchiveDir;
                if (ofd.ShowDialog(dlg) == true && txtMan != null)
                {
                    txtMan.Text = ofd.FileName;
                    tryLoadManifest(ofd.FileName);
                }
            };
            if (txtMan != null) txtMan.LostFocus += delegate { tryLoadManifest((txtMan.Text ?? "").Trim()); };

            if (rbOrig != null) rbOrig.Checked += delegate { validateStep2Dest(); };
            if (rbCustom != null) rbCustom.Checked += delegate { validateStep2Dest(); };
            if (txtCustomTgt != null) txtCustomTgt.TextChanged += delegate { validateStep2Dest(); };
            if (btnBrwTgt != null) btnBrwTgt.Click += delegate
            {
                string p = PickModernFolder(dlg, isEn ? "Select restore destination (local disk or network share only)" : "Choisir l'emplacement de restauration (disque interne ou partage réseau uniquement)", txtCustomTgt != null ? txtCustomTgt.Text : "");
                if (!string.IsNullOrWhiteSpace(p) && txtCustomTgt != null) txtCustomTgt.Text = p;
            };

            if (btnStartCopy != null) btnStartCopy.Click += delegate
            {
                if (restoreJob != null || loadedPlan == null) return;
                if (!validateStep2Dest()) return;
                bool restoreOrig = (rbOrig == null || rbOrig.IsChecked == true);
                bool askConf = (rbAskConflict != null && rbAskConflict.IsChecked == true);
                bool ovw = (rbOvwDiff != null && rbOvwDiff.IsChecked == true);
                string customDir = txtCustomTgt != null ? (txtCustomTgt.Text ?? "").Trim() : "";

                if (pnlCopyProg != null) pnlCopyProg.Visibility = Visibility.Visible;
                if (pbCopy != null) pbCopy.Value = 0;
                if (btnStartCopy != null) btnStartCopy.IsEnabled = false;
                if (btnStop != null) btnStop.Visibility = Visibility.Visible;
                if (btnBack != null) btnBack.IsEnabled = false;
                if (lblFoot != null) lblFoot.Text = isEn ? "Copy-only restore in progress..." : "Restauration par copie uniquement en cours...";

                copySw.Restart();
                FileConflictResolver restoreConflict = askConf
                    ? (FileConflictResolver)delegate(FileConflictInfo info)
                    {
                        return (FileConflictChoice)dlg.Dispatcher.Invoke(new Func<FileConflictChoice>(delegate { return ShowFileConflictDialog(info, dlg); }));
                    }
                    : null;
                restoreJob = MirrorSafetyEngine.StartCopyOnlyRestoreFromManifest(loadedPlan, customDir, restoreOrig, ovw, isEn, restoreConflict);
                copyTimer.Start();
            };
            if (btnStop != null) btnStop.Click += delegate { if (restoreJob != null) restoreJob.Cancel(); };
            if (btnReverify != null) btnReverify.Click += delegate { startPostRestoreValidation(); };
            if (btnOpenRest != null) btnOpenRest.Click += delegate { if (restoreResult != null && Directory.Exists(restoreResult.TargetRoot)) ShellHelper.OpenInExplorer(restoreResult.TargetRoot, true); };

            dlg.Closing += delegate { if (restoreJob != null) restoreJob.Cancel(); if (valJob != null) valJob.Cancel(); copyTimer.Stop(); valTimer.Stop(); };
            goToStep(1);
            if (!string.IsNullOrWhiteSpace(initialManifestCsvPath) && File.Exists(initialManifestCsvPath))
            {
                if (txtMan != null) txtMan.Text = initialManifestCsvPath;
                tryLoadManifest(initialManifestCsvPath);
            }
            return dlg;
        }

        internal void InvokeGuidedRestoreWizard()
        {
            string archDir = !string.IsNullOrWhiteSpace(_lastArchiveDestDir) ? _lastArchiveDestDir : (_globalExportDir ?? "");
            string origDir = _activeNode != null ? (_activeNode.FullPath ?? "") : "";
            InvokeGuidedRestoreWizardForManifest(archDir, origDir, "", null);
        }

        internal void InvokeGuidedRestoreWizardForManifest(string initialArchiveDir, string initialRestoreTarget, string initialManifestCsvPath, Action onClosed)
        {
            if (_openGuidedRestoreWin != null && _openGuidedRestoreWin.IsLoaded && string.IsNullOrWhiteSpace(initialManifestCsvPath))
            {
                try
                {
                    if (_openGuidedRestoreWin.WindowState == WindowState.Minimized)
                        _openGuidedRestoreWin.WindowState = WindowState.Normal;
                    _openGuidedRestoreWin.Activate();
                }
                catch { }
                return;
            }
            var dlg = BuildGuidedRestoreWizardWindow(initialArchiveDir, initialRestoreTarget, initialManifestCsvPath);
            _openGuidedRestoreWin = dlg;
            dlg.Closed += delegate
            {
                if (_openGuidedRestoreWin == dlg) _openGuidedRestoreWin = null;
                if (onClosed != null) { try { onClosed(); } catch { } }
            };
            dlg.Show();
        }
    }
}
