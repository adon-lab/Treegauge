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
        internal static string BuildWizardButtonStyleXaml(bool isDark)
        {
            string disBg = isDark ? "#313744" : "#E2E8F0";
            string disBd = isDark ? "#475166" : "#CBD5E1";
            string disFg = isDark ? "#8A94A6" : "#64748B";
            return
"<Style TargetType=\"Button\">" +
"<Setter Property=\"Cursor\" Value=\"Hand\"/>" +
"<Setter Property=\"BorderThickness\" Value=\"1\"/>" +
"<Setter Property=\"Template\"><Setter.Value><ControlTemplate TargetType=\"Button\">" +
"<Border x:Name=\"BtnBd\" Background=\"{TemplateBinding Background}\" BorderBrush=\"{TemplateBinding BorderBrush}\" BorderThickness=\"{TemplateBinding BorderThickness}\" CornerRadius=\"6\" Padding=\"{TemplateBinding Padding}\" SnapsToDevicePixels=\"True\">" +
"<ContentPresenter HorizontalAlignment=\"{TemplateBinding HorizontalContentAlignment}\" VerticalAlignment=\"{TemplateBinding VerticalContentAlignment}\" RecognizesAccessKey=\"True\"/>" +
"</Border>" +
"<ControlTemplate.Triggers>" +
"<Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"BtnBd\" Property=\"Opacity\" Value=\"0.90\"/></Trigger>" +
"<Trigger Property=\"IsPressed\" Value=\"True\"><Setter TargetName=\"BtnBd\" Property=\"Opacity\" Value=\"0.78\"/></Trigger>" +
"<Trigger Property=\"IsEnabled\" Value=\"False\">" +
"<Setter TargetName=\"BtnBd\" Property=\"Background\" Value=\"" + disBg + "\"/>" +
"<Setter TargetName=\"BtnBd\" Property=\"BorderBrush\" Value=\"" + disBd + "\"/>" +
"<Setter Property=\"Foreground\" Value=\"" + disFg + "\"/>" +
"<Setter Property=\"Cursor\" Value=\"Arrow\"/>" +
"</Trigger>" +
"</ControlTemplate.Triggers>" +
"</ControlTemplate></Setter.Value></Setter>" +
"</Style>";
        }

        /// <summary>
        /// Véritable assistant d'archivage pas à pas en 4 étapes, 0 risque pour les données métier :
        ///   Étape 1 : Avertissement partage complet + Critère (Non modifiées vs Non accédées)
        ///   Étape 2 : Ancienneté (> 6 mois, 1 an, 2 ans, 3 ans, 5 ans ou Tout)
        ///   Étape 3 : Dossier source + Emplacement temporaire (disque interne local / partage réseau uniquement — USB bloqué) + option ignorer temporaires/thumbs.db/desktop.ini + volumétrie + Copie sécurisée (bouton dans la barre du bas)
        ///   Étape 4 : Vérification SHA-256 de la copie + suppression sécurisée manuelle à la source (avec suppression complète des dossiers vides)
        /// </summary>
        internal Window BuildGuidedArchiveWizardWindow(FolderNode initialNode, int initMonths, bool initUseAccess)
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

            string winTitle = isEn
                ? "TreeGauge 1.0.0 — Guided Safe Archiving Wizard (4 Steps)"
                : "TreeGauge 1.0.0 — Assistant d'Archivage Guidé & Sécurisé (4 étapes)";

            string xaml =
"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
"Title=\"" + XmlEsc(winTitle) + "\" Width=\"910\" Height=\"770\" MinWidth=\"750\" MinHeight=\"620\" WindowStartupLocation=\"CenterScreen\" ShowInTaskbar=\"True\" Background=\"" + bgApp + "\" Foreground=\"" + fgPri + "\" FontFamily=\"Segoe UI\">" +
"<Window.Resources>" + BuildWizardButtonStyleXaml(_isDarkTheme) + "</Window.Resources>" +
"<DockPanel Margin=\"16\">" +

"<!-- BANDEAU SUPÉRIEUR : TITRE + INDICATEUR DES 4 ÉTAPES -->" +
"<Border DockPanel.Dock=\"Top\" Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"10\" Padding=\"15,12\" Margin=\"0,0,0,12\"><StackPanel>" +
"<DockPanel Margin=\"0,0,0,10\">" +
"<Button x:Name=\"BtnWizHelp\" DockPanel.Dock=\"Right\" Width=\"30\" Height=\"30\" Padding=\"0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"Bold\" Content=\"?\" ToolTip=\"" + XmlEsc(isEn ? "Open archiving help" : "Ouvrir l'aide de l'archivage") + "\"/>" +
"<StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Guided Safe Archiving Assistant" : "Assistant d'archivage guidé (copie sécurisée)") + "\" FontSize=\"16\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Zero-risk workflow: files are copied first to an internal local disk or network share (USB blocked), verified by SHA-256, then cleaned only with your manual confirmation." : "Méthode 0 risque : vos fichiers sont d'abord copiés vers un disque interne local ou un partage réseau (supports USB bloqués), vérifiés par SHA-256, puis supprimés uniquement sur confirmation manuelle.") + "\" FontSize=\"11.5\" Foreground=\"" + fgMut + "\" Margin=\"0,2,0,0\" TextWrapping=\"Wrap\"/>" +
"</StackPanel>" +
"</DockPanel>" +

"<UniformGrid Columns=\"4\">" +
"<Border x:Name=\"StepPill1\" Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"1.5\" CornerRadius=\"6\" Padding=\"8,6\" Margin=\"0,0,6,0\"><TextBlock x:Name=\"StepTxt1\" Text=\"" + XmlEsc(isEn ? "1. Date criterion" : "1. Critère") + "\" FontSize=\"11.5\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\" HorizontalAlignment=\"Center\"/></Border>" +
"<Border x:Name=\"StepPill2\" Background=\"" + bgHdr + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"6\" Padding=\"8,6\" Margin=\"3,0,3,0\"><TextBlock x:Name=\"StepTxt2\" Text=\"" + XmlEsc(isEn ? "2. File age" : "2. Ancienneté") + "\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgMut + "\" HorizontalAlignment=\"Center\"/></Border>" +
"<Border x:Name=\"StepPill3\" Background=\"" + bgHdr + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"6\" Padding=\"8,6\" Margin=\"3,0,3,0\"><TextBlock x:Name=\"StepTxt3\" Text=\"" + XmlEsc(isEn ? "3. Folders & Copy" : "3. Dossiers & Copie") + "\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgMut + "\" HorizontalAlignment=\"Center\"/></Border>" +
"<Border x:Name=\"StepPill4\" Background=\"" + bgHdr + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"6\" Padding=\"8,6\" Margin=\"6,0,0,0\"><TextBlock x:Name=\"StepTxt4\" Text=\"" + XmlEsc(isEn ? "4. Verify & Clean" : "4. Vérification & Nettoyage") + "\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgMut + "\" HorizontalAlignment=\"Center\"/></Border>" +
"</UniformGrid>" +
"</StackPanel></Border>" +

"<!-- BARRE DE NAVIGATION BASSE (AVEC BOUTON DE LANCEMENT D'ARCHIVAGE INTÉGRÉ) -->" +
"<Border DockPanel.Dock=\"Bottom\" Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,9\" Margin=\"0,12,0,0\">" +
"<DockPanel>" +
"<StackPanel Orientation=\"Horizontal\" DockPanel.Dock=\"Right\">" +
"<Button x:Name=\"BtnWizBack\" Content=\"" + XmlEsc(isEn ? "← Previous" : "← Précédent") + "\" MinWidth=\"104\" Height=\"34\" Padding=\"14,0\" Margin=\"0,0,8,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" Visibility=\"Collapsed\"/>" +
"<Button x:Name=\"BtnWizNext\" Content=\"" + XmlEsc(isEn ? "Next →" : "Suivant →") + "\" MinWidth=\"120\" Height=\"34\" Padding=\"18,0\" Background=\"#2563EB\" Foreground=\"#FFFFFF\" BorderBrush=\"#1D4ED8\" FontWeight=\"Bold\" FontSize=\"12.5\"/>" +
"<Button x:Name=\"BtnWizStartCopy\" Visibility=\"Collapsed\" Height=\"34\" Padding=\"18,0\" Background=\"#059669\" Foreground=\"#FFFFFF\" BorderBrush=\"#047857\" FontWeight=\"Bold\" FontSize=\"12.5\" Content=\"" + XmlEsc(isEn ? "Start Safe Copy (CSV + Azure HTML Index) →" : "Lancer la copie sécurisée (CSV + Index HTML Azure) →") + "\"/>" +
"<Button x:Name=\"BtnWizStopCopy\" Visibility=\"Collapsed\" Height=\"34\" Padding=\"14,0\" Margin=\"8,0,0,0\" Background=\"#DC2626\" Foreground=\"#FFFFFF\" BorderBrush=\"#991B1B\" FontWeight=\"Bold\" Content=\"" + XmlEsc(isEn ? "Stop" : "Arrêter") + "\"/>" +
"<Button x:Name=\"BtnWizClose\" Content=\"" + XmlEsc(isEn ? "Cancel" : "Annuler") + "\" MinWidth=\"104\" Height=\"34\" Padding=\"16,0\" Margin=\"8,0,0,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"/>" +
"</StackPanel>" +
"<TextBlock x:Name=\"LblWizFooterHint\" Text=\"\" VerticalAlignment=\"Center\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgMut + "\" TextWrapping=\"Wrap\" Margin=\"0,0,12,0\"/>" +
"</DockPanel>" +
"</Border>" +

"<!-- CONTENU DES 4 ÉTAPES -->" +
"<ScrollViewer VerticalScrollBarVisibility=\"Auto\"><Grid>" +

"<!-- ==================== ÉTAPE 1 : AVERTISSEMENT & CRITÈRE ==================== -->" +
"<StackPanel x:Name=\"PnlStep1\" Visibility=\"Visible\">" +

"<Border Background=\"" + bgAmber + "\" BorderBrush=\"" + bdAmber + "\" BorderThickness=\"4,1,1,1\" CornerRadius=\"8\" Padding=\"14,11\" Margin=\"0,0,0,12\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Important recommendation before starting" : "Recommandations importantes avant de démarrer") + "\" FontSize=\"13\" FontWeight=\"Bold\" Foreground=\"" + fgAmber + "\" Margin=\"0,0,0,4\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "• Do NOT run archiving copy on an entire corporate network share or full drive at once: copying and SHA-256 verification on massive volumes can take several hours. Archive one specific business subfolder at a time." : "• Ne lancez PAS la copie sur un partage réseau complet ou un disque entier d'un seul coup : en raison de la durée potentielle de copie et de vérification SHA-256, privilégiez un sous-dossier métier précis à la fois.") + "\" FontSize=\"12\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\" Margin=\"0,0,0,4\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "• Enterprise Zero-Exfiltration Security (DLP): copying or archiving to external USB/removable drives OR to OneDrive, SharePoint, Google Drive, Dropbox, iCloud, Box, WebDAV, or any cloud sync is strictly BLOCKED. Only an internal local disk (drive letter) or a corporate SMB network share (UNC) is permitted." : "• Sécurité entreprise (0 exfiltration / DLP) : la copie et l'archivage vers un support externe USB/amovible OU vers une synchronisation OneDrive, SharePoint, Google Drive, Dropbox, iCloud, Box, WebDAV ou tout cloud sont strictement BLOQUÉS. Seuls un disque local interne (lettre de lecteur) ou un partage réseau UNC d'entreprise sont autorisés.") + "\" FontSize=\"12\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\"/>" +
"</StackPanel></Border>" +

"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"10\" Padding=\"20,16\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Step 1 of 4 — Which files should be considered inactive?" : "Étape 1 sur 4 — Quelles données souhaitez-vous archiver ?") + "\" FontSize=\"15.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,6\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Choose how TreeGauge identifies old files eligible for archiving:" : "Choisissez le critère qui permet d'identifier les fichiers anciens à archiver :") + "\" FontSize=\"12.5\" Foreground=\"" + fgMut + "\" TextWrapping=\"Wrap\" Margin=\"0,0,0,14\"/>" +

"<Border x:Name=\"CardCritModif\" Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"2\" CornerRadius=\"9\" Padding=\"15,13\" Margin=\"0,0,0,10\" Cursor=\"Hand\"><StackPanel>" +
"<RadioButton x:Name=\"RbWizModif\" GroupName=\"WizCrit\" IsChecked=\"True\" FontSize=\"14\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Content=\"" + XmlEsc(isEn ? "Files not modified (Recommended)" : "Données non modifiées (Recommandé)") + "\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Archives files that have not been edited or saved since the chosen timeframe. Most reliable criterion on Windows and network shares." : "Archive les fichiers qui n'ont plus été enregistrés ou modifiés depuis la durée choisie. C'est le critère le plus fiable sur Windows et les serveurs de fichiers.") + "\" FontSize=\"12\" Foreground=\"" + fgMut + "\" TextWrapping=\"Wrap\" Margin=\"24,5,0,0\"/>" +
"</StackPanel></Border>" +

"<Border x:Name=\"CardCritAccess\" Background=\"" + bgHdr + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"9\" Padding=\"15,13\" Cursor=\"Hand\"><StackPanel>" +
"<RadioButton x:Name=\"RbWizAccess\" GroupName=\"WizCrit\" FontSize=\"14\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Content=\"" + XmlEsc(isEn ? "Files not accessed / not opened" : "Données non accédées (non ouvertes)") + "\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Archives files that have not been opened or read since the chosen timeframe. Useful if last-access tracking is enabled on your server." : "Archive les fichiers qui n'ont pas été ouverts ou consultés depuis la durée choisie. Utile si le suivi de date de dernier accès est activé sur votre serveur.") + "\" FontSize=\"12\" Foreground=\"" + fgMut + "\" TextWrapping=\"Wrap\" Margin=\"24,5,0,0\"/>" +
"</StackPanel></Border>" +
"</StackPanel></Border>" +
"</StackPanel>" +

"<!-- ==================== ÉTAPE 2 : ANCIENNETÉ ==================== -->" +
"<StackPanel x:Name=\"PnlStep2\" Visibility=\"Collapsed\">" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"10\" Padding=\"20,18\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Step 2 of 4 — How old should archived files be?" : "Étape 2 sur 4 — Quelle ancienneté souhaitez-vous archiver ?") + "\" FontSize=\"16\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,6\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Select the minimum age of files to archive. More recent files will remain completely untouched in their original folder." : "Choisissez l'ancienneté minimale des fichiers à archiver. Les fichiers plus récents resteront intacts à leur emplacement d'origine.") + "\" FontSize=\"12.5\" Foreground=\"" + fgMut + "\" TextWrapping=\"Wrap\" Margin=\"0,0,0,16\"/>" +

"<UniformGrid Columns=\"2\" Margin=\"0,0,0,14\">" +
"<Border Background=\"" + bgHdr + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"14,12\" Margin=\"0,0,8,8\"><RadioButton x:Name=\"RbAge6m\" GroupName=\"WizAge\" Tag=\"6\" FontSize=\"13.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" Content=\"" + XmlEsc(isEn ? "Older than 6 months" : "Plus de 6 mois") + "\"/></Border>" +
"<Border Background=\"" + bgHdr + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"14,12\" Margin=\"8,0,0,8\"><RadioButton x:Name=\"RbAge1y\" GroupName=\"WizAge\" Tag=\"12\" FontSize=\"13.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" Content=\"" + XmlEsc(isEn ? "Older than 1 year" : "Plus d'1 an") + "\"/></Border>" +
"<Border Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"1.5\" CornerRadius=\"8\" Padding=\"14,12\" Margin=\"0,0,8,8\"><RadioButton x:Name=\"RbAge2y\" GroupName=\"WizAge\" Tag=\"24\" IsChecked=\"True\" FontSize=\"13.5\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\" Content=\"" + XmlEsc(isEn ? "Older than 2 years (Recommended)" : "Plus de 2 ans (Recommandé)") + "\"/></Border>" +
"<Border Background=\"" + bgHdr + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"14,12\" Margin=\"8,0,0,8\"><RadioButton x:Name=\"RbAge3y\" GroupName=\"WizAge\" Tag=\"36\" FontSize=\"13.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" Content=\"" + XmlEsc(isEn ? "Older than 3 years" : "Plus de 3 ans") + "\"/></Border>" +
"<Border Background=\"" + bgHdr + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"14,12\" Margin=\"0,0,8,0\"><RadioButton x:Name=\"RbAge5y\" GroupName=\"WizAge\" Tag=\"60\" FontSize=\"13.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" Content=\"" + XmlEsc(isEn ? "Older than 5 years" : "Plus de 5 ans") + "\"/></Border>" +
"<Border Background=\"" + bgAmber + "\" BorderBrush=\"" + bdAmber + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"14,12\" Margin=\"8,0,0,0\"><RadioButton x:Name=\"RbAgeAll\" GroupName=\"WizAge\" Tag=\"0\" FontSize=\"13.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgAmber + "\" Content=\"" + XmlEsc(isEn ? "Archive entire folder (100%, no age filter)" : "Tout archiver (100 % du dossier, sans filtre d'âge)") + "\"/></Border>" +
"</UniformGrid>" +

"<Border Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"1\" CornerRadius=\"7\" Padding=\"12,9\">" +
"<TextBlock x:Name=\"LblWizCutoffSummary\" Text=\"\" FontSize=\"12.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\"/>" +
"</Border>" +
"</StackPanel></Border>" +
"</StackPanel>" +

"<!-- ==================== ÉTAPE 3 : DOSSIERS, VOLUMÉTRIE & COPIE ==================== -->" +
"<StackPanel x:Name=\"PnlStep3\" Visibility=\"Collapsed\">" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"10\" Padding=\"18,15\" Margin=\"0,0,0,10\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Step 3 of 4 — Select Folders, Review Volume & Copy" : "Étape 3 sur 4 — Choisir les dossiers, vérifier le volume et lancer la copie") + "\" FontSize=\"15.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,10\"/>" +

"<TextBlock Text=\"" + XmlEsc(isEn ? "1. Folder to archive (choose a targeted subfolder, not a complete network share):" : "1. Dossier à archiver (privilégiez un dossier précis, pas un partage réseau complet) :") + "\" FontSize=\"12\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,4\"/>" +
"<Grid Margin=\"0,0,0,10\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"Auto\"/></Grid.ColumnDefinitions>" +
"<TextBox x:Name=\"TxtWizSrc\" Grid.Column=\"0\" Height=\"30\" VerticalContentAlignment=\"Center\" Padding=\"9,2\" Margin=\"0,0,8,0\" IsReadOnly=\"True\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\"/>" +
"<Button x:Name=\"BtnWizBrowseSrc\" Grid.Column=\"1\" Height=\"30\" Padding=\"12,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgBlue + "\" BorderBrush=\"" + bdBlue + "\" FontWeight=\"SemiBold\"><StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\"><Image Source=\"{StaticResource Win11ShellFolderImg}\" Width=\"15\" Height=\"15\" Margin=\"0,0,6,0\" RenderOptions.BitmapScalingMode=\"HighQuality\"/><TextBlock Text=\"" + XmlEsc(isEn ? "Browse (Windows Explorer)..." : "Parcourir (Explorateur)...") + "\" VerticalAlignment=\"Center\"/></StackPanel></Button>" +
"</Grid>" +

"<TextBlock Text=\"" + XmlEsc(isEn ? "2. Temporary copy location (internal local drive or corporate UNC network share ONLY — USB, OneDrive, SharePoint & cloud syncs blocked):" : "2. Emplacement de copie temporaire (disque local interne ou partage réseau UNC UNIQUEMENT — USB, OneDrive, SharePoint & clouds bloqués) :") + "\" FontSize=\"12\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,4\"/>" +
"<Grid Margin=\"0,0,0,4\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"Auto\"/><ColumnDefinition Width=\"Auto\"/></Grid.ColumnDefinitions>" +
"<TextBox x:Name=\"TxtWizTempDest\" Grid.Column=\"0\" Height=\"30\" VerticalContentAlignment=\"Center\" Padding=\"9,2\" Margin=\"0,0,8,0\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\"/>" +
"<Button x:Name=\"BtnWizBrowseDest\" Grid.Column=\"1\" Content=\"" + XmlEsc(isEn ? "Browse..." : "Parcourir...") + "\" Height=\"30\" Padding=\"12,0\" Margin=\"0,0,6,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"/>" +
"<Button x:Name=\"BtnWizNewDest\" Grid.Column=\"2\" Height=\"30\" Padding=\"11,0\" Background=\"" + bgSec + "\" Foreground=\"#059669\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"><StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\"><Image Source=\"{StaticResource Win11ShellFolderImg}\" Width=\"14\" Height=\"14\" Margin=\"0,0,5,0\" RenderOptions.BitmapScalingMode=\"HighQuality\"/><TextBlock Text=\"" + XmlEsc(isEn ? "+ New folder" : "+ Nouveau dossier") + "\" VerticalAlignment=\"Center\"/></StackPanel></Button>" +
"</Grid>" +
"<TextBlock x:Name=\"LblWizDestPreview\" Text=\"\" FontFamily=\"Consolas\" FontSize=\"11.2\" FontWeight=\"SemiBold\" Foreground=\"" + fgBlue + "\" Margin=\"2,0,0,8\" TextTrimming=\"CharacterEllipsis\"/>" +

"<Border x:Name=\"BrdWizUsbBlock\" Visibility=\"Collapsed\" Background=\"" + bgRed + "\" BorderBrush=\"" + bdRed + "\" BorderThickness=\"2\" CornerRadius=\"7\" Padding=\"11,8\" Margin=\"0,0,0,10\">" +
"<TextBlock x:Name=\"LblWizUsbBlock\" Text=\"\" FontSize=\"11.8\" FontWeight=\"Bold\" Foreground=\"" + fgRed + "\" TextWrapping=\"Wrap\"/>" +
"</Border>" +

"<Border Background=\"" + bgHdr + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"7\" Padding=\"11,8\" Margin=\"0,0,0,12\">" +
"<CheckBox x:Name=\"ChkWizSkipTemp\" IsChecked=\"True\" Foreground=\"" + fgPri + "\" FontSize=\"12\" FontWeight=\"SemiBold\" Content=\"" + XmlEsc(isEn ? "Do not copy temporary & system files (thumbs.db, desktop.ini, .tmp, ~$*, .bak)" : "Ne pas copier les fichiers temporaires et système (thumbs.db, desktop.ini, .tmp, ~$*, .bak)") + "\"/>" +
"</Border>" +

"<!-- VOLUMÉTRIE EN DIRECT -->" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Estimated volume to archive:" : "Volumétrie qui sera archivée :") + "\" FontSize=\"12\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,6\"/>" +
"<UniformGrid Columns=\"3\" Margin=\"0,0,0,10\">" +
"<Border Background=\"" + bgAmber + "\" BorderBrush=\"" + bdAmber + "\" BorderThickness=\"3,1,1,1\" CornerRadius=\"7\" Padding=\"11,8\" Margin=\"0,0,6,0\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "FOLDERS" : "DOSSIERS") + "\" FontSize=\"10.5\" FontWeight=\"Bold\" Foreground=\"" + fgAmber + "\"/>" +
"<TextBlock x:Name=\"LblWizVolDirs\" Text=\"0\" FontSize=\"15.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,2,0,0\"/>" +
"<TextBlock x:Name=\"LblWizVolDirsSub\" Text=\"\" FontSize=\"10.8\" Foreground=\"" + fgAmber + "\"/>" +
"</StackPanel></Border>" +
"<Border Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"3,1,1,1\" CornerRadius=\"7\" Padding=\"11,8\" Margin=\"3,0,3,0\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "FILES TO COPY" : "FICHIERS À COPIER") + "\" FontSize=\"10.5\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\"/>" +
"<TextBlock x:Name=\"LblWizVolFiles\" Text=\"0\" FontSize=\"15.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,2,0,0\"/>" +
"<TextBlock x:Name=\"LblWizVolSkipped\" Text=\"\" FontSize=\"10.8\" Foreground=\"" + fgBlue + "\"/>" +
"</StackPanel></Border>" +
"<Border Background=\"" + bgGreen + "\" BorderBrush=\"" + bdGreen + "\" BorderThickness=\"3,1,1,1\" CornerRadius=\"7\" Padding=\"11,8\" Margin=\"6,0,0,0\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "TOTAL SIZE" : "TAILLE TOTALE") + "\" FontSize=\"10.5\" FontWeight=\"Bold\" Foreground=\"" + fgGreen + "\"/>" +
"<TextBlock x:Name=\"LblWizVolSize\" Text=\"0 o\" FontSize=\"15.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,2,0,0\"/>" +
"<TextBlock x:Name=\"LblWizVolLive\" Text=\"\" FontSize=\"10.8\" Foreground=\"" + fgGreen + "\"/>" +
"</StackPanel></Border>" +
"</UniformGrid>" +

"<Border x:Name=\"BrdWizLongPathNote\" Visibility=\"Collapsed\" Background=\"" + bgAmber + "\" BorderBrush=\"" + bdAmber + "\" BorderThickness=\"4,1,1,1\" CornerRadius=\"7\" Padding=\"11,8\" Margin=\"0,0,0,8\">" +
"<DockPanel>" +
"<Button x:Name=\"BtnWizExportLongPaths\" DockPanel.Dock=\"Right\" Height=\"30\" Padding=\"12,0\" Margin=\"10,0,0,0\" VerticalAlignment=\"Center\" Background=\"#D97706\" Foreground=\"#FFFFFF\" BorderBrush=\"#B45309\" FontWeight=\"Bold\" Content=\"" + XmlEsc(isEn ? "Analyze & Export (CSV + HTML)" : "Analyser & exporter (CSV + HTML)") + "\"/>" +
"<TextBlock x:Name=\"LblWizLongPathNote\" Text=\"\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\" VerticalAlignment=\"Center\"/>" +
"</DockPanel></Border>" +

"<!-- OPTION FORTEMENT CONSEILLÉE : SIMULATION À BLANC AVANT / APRÈS (HTML + CSV) -->" +
"<Border x:Name=\"BrdWizSimCard\" Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"4,1,1,1\" CornerRadius=\"8\" Padding=\"13,10\" Margin=\"0,2,0,8\"><StackPanel>" +
"<DockPanel>" +
"<Button x:Name=\"BtnWizRunSim\" DockPanel.Dock=\"Right\" Height=\"32\" Padding=\"14,0\" Margin=\"10,0,0,0\" Background=\"#2563EB\" Foreground=\"#FFFFFF\" BorderBrush=\"#1D4ED8\" FontWeight=\"Bold\" IsEnabled=\"False\" Content=\"" + XmlEsc(isEn ? "Run Dry-Run Simulation (HTML + CSV)" : "Simuler avant archivage (HTML + CSV)") + "\"/>" +
"<StackPanel VerticalAlignment=\"Center\">" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "STRONGLY RECOMMENDED — Dry-Run Simulation (Before / After Validation, 0 file copied)" : "FORTEMENT CONSEILLÉ — Simulation à blanc (Validation Avant / Après, 0 fichier copié)") + "\" FontSize=\"12\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\"/>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Generate a clear Before/After HTML report (per folder & full file list) plus a complete CSV so you can review and approve the exact archiving scope before copying any data." : "Générez d'abord un rapport HTML clair (état Avant / Après par dossier + liste complète des fichiers) et un CSV complet pour valider le périmètre avant de lancer la copie.") + "\" FontSize=\"11.3\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\" Margin=\"0,2,0,0\"/>" +
"</StackPanel>" +
"</DockPanel>" +
"<Border x:Name=\"BrdWizSimDone\" Visibility=\"Collapsed\" Background=\"" + bgGreen + "\" BorderBrush=\"" + bdGreen + "\" BorderThickness=\"1\" CornerRadius=\"6\" Padding=\"10,7\" Margin=\"0,8,0,0\"><StackPanel>" +
"<TextBlock x:Name=\"LblWizSimDone\" Text=\"\" FontSize=\"11.5\" FontWeight=\"SemiBold\" Foreground=\"" + fgGreen + "\" TextWrapping=\"Wrap\" Margin=\"0,0,0,6\"/>" +
"<WrapPanel Orientation=\"Horizontal\">" +
"<Button x:Name=\"BtnWizOpenSimHtml\" Height=\"28\" Padding=\"11,0\" Margin=\"0,2,8,2\" Background=\"#059669\" Foreground=\"#FFFFFF\" BorderBrush=\"#047857\" FontWeight=\"Bold\" Content=\"" + XmlEsc(isEn ? "Open Before/After HTML Report" : "Ouvrir le rapport HTML (Avant / Après)") + "\"/>" +
"<Button x:Name=\"BtnWizOpenSimCsv\" Height=\"28\" Padding=\"11,0\" Margin=\"0,2,8,2\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" Content=\"" + XmlEsc(isEn ? "Open Simulation CSV" : "Ouvrir le CSV de simulation") + "\"/>" +
"<Button x:Name=\"BtnWizOpenSimDir\" Height=\"28\" Padding=\"11,0\" Margin=\"0,2,0,2\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" Content=\"" + XmlEsc(isEn ? "Open Folder" : "Ouvrir le dossier") + "\"/>" +
"</WrapPanel>" +
"</StackPanel></Border>" +
"</StackPanel></Border>" +

"<Border x:Name=\"PnlWizCopyProg\" Visibility=\"Collapsed\" Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,9\" Margin=\"0,6,0,0\"><StackPanel>" +
"<DockPanel Margin=\"0,0,0,5\"><TextBlock x:Name=\"LblWizCopyPct\" DockPanel.Dock=\"Right\" Text=\"0 %\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\"/><TextBlock x:Name=\"LblWizCopyPhase\" Text=\"\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" TextTrimming=\"CharacterEllipsis\"/></DockPanel>" +
"<ProgressBar x:Name=\"PbWizCopy\" Minimum=\"0\" Maximum=\"100\" Value=\"0\" Height=\"10\"/>" +
"<TextBlock x:Name=\"LblWizCopyDet\" Text=\"\" FontSize=\"11\" Foreground=\"" + fgMut + "\" Margin=\"0,4,0,0\" TextTrimming=\"CharacterEllipsis\"/>" +
"</StackPanel></Border>" +
"</StackPanel></Border>" +
"</StackPanel>" +

"<!-- ==================== ÉTAPE 4 : VÉRIFICATION & SUPPRESSION SÉCURISÉE ==================== -->" +
"<StackPanel x:Name=\"PnlStep4\" Visibility=\"Collapsed\">" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"10\" Padding=\"18,15\" Margin=\"0,0,0,10\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Step 4 of 4 — Copy Verification (SHA-256) & Safe Source Cleanup" : "Étape 4 sur 4 — Vérification de la copie (SHA-256) & Suppression sécurisée") + "\" FontSize=\"15.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,8\"/>" +

"<Border x:Name=\"BrdWizCopyAnom\" Visibility=\"Collapsed\" Background=\"" + bgAmber + "\" BorderBrush=\"" + bdAmber + "\" BorderThickness=\"2\" CornerRadius=\"8\" Padding=\"12,9\" Margin=\"0,0,0,10\"><DockPanel>" +
"<Button x:Name=\"BtnWizOpenAnomCsv\" DockPanel.Dock=\"Right\" Height=\"30\" Padding=\"12,0\" Margin=\"10,0,0,0\" Background=\"#D97706\" Foreground=\"#FFFFFF\" BorderBrush=\"#B45309\" FontWeight=\"Bold\" Content=\"" + XmlEsc(isEn ? "Open Anomalies CSV" : "Ouvrir le fichier d'anomalies (CSV)") + "\"/>" +
"<TextBlock x:Name=\"LblWizCopyAnom\" Text=\"\" FontSize=\"11.8\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\" VerticalAlignment=\"Center\"/>" +
"</DockPanel></Border>" +

"<WrapPanel Orientation=\"Horizontal\" Margin=\"0,0,0,10\">" +
"<Button x:Name=\"BtnWizVerifyNow\" Height=\"32\" Padding=\"14,0\" Margin=\"0,2,8,2\" Background=\"#2563EB\" Foreground=\"#FFFFFF\" BorderBrush=\"#1D4ED8\" FontWeight=\"Bold\" Content=\"" + XmlEsc(isEn ? "Re-run SHA-256 Verification" : "Relancer la vérification SHA-256") + "\"/>" +
"<Button x:Name=\"BtnWizOpenHtmlIndex\" Height=\"32\" Padding=\"13,0\" Margin=\"0,2,8,2\" Background=\"#0284C7\" Foreground=\"#FFFFFF\" BorderBrush=\"#0369A1\" FontWeight=\"Bold\" Content=\"" + XmlEsc(isEn ? "Open HTML Search Index (Azure)" : "Ouvrir l'index HTML (Recherche Azure)") + "\"/>" +
"<Button x:Name=\"BtnWizOpenArchDir\" Height=\"32\" Padding=\"12,0\" Margin=\"0,2,8,2\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" Content=\"" + XmlEsc(isEn ? "Open Archive Folder" : "Ouvrir le dossier d'archive") + "\"/>" +
"<Button x:Name=\"BtnWizOpenDataCsv\" Height=\"32\" Padding=\"12,0\" Margin=\"0,2,8,2\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" Content=\"" + XmlEsc(isEn ? "Open Archived Data CSV" : "Ouvrir le CSV des données") + "\"/>" +
"<Button x:Name=\"BtnWizOpenManifestCsv\" Height=\"32\" Padding=\"12,0\" Margin=\"0,2,0,2\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" Content=\"" + XmlEsc(isEn ? "Open Restore Manifest" : "Ouvrir le manifeste CSV") + "\"/>" +
"</WrapPanel>" +

"<Border x:Name=\"PnlWizVerProg\" Visibility=\"Collapsed\" Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,9\" Margin=\"0,0,0,10\"><StackPanel>" +
"<DockPanel Margin=\"0,0,0,5\"><TextBlock x:Name=\"LblWizVerPct\" DockPanel.Dock=\"Right\" Text=\"0 %\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\"/><TextBlock x:Name=\"LblWizVerPhase\" Text=\"\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" TextTrimming=\"CharacterEllipsis\"/></DockPanel>" +
"<ProgressBar x:Name=\"PbWizVer\" Minimum=\"0\" Maximum=\"100\" Value=\"0\" Height=\"10\"/>" +
"<TextBlock x:Name=\"LblWizVerDet\" Text=\"\" FontSize=\"11\" Foreground=\"" + fgMut + "\" Margin=\"0,4,0,0\" TextTrimming=\"CharacterEllipsis\"/>" +
"</StackPanel></Border>" +

"<UniformGrid x:Name=\"PnlWizVerKpis\" Visibility=\"Collapsed\" Columns=\"3\" Margin=\"0,0,0,10\">" +
"<Border Background=\"" + bgGreen + "\" BorderBrush=\"" + bdGreen + "\" BorderThickness=\"3,1,1,1\" CornerRadius=\"7\" Padding=\"11,8\" Margin=\"0,0,6,0\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "VERIFIED 100% IDENTICAL" : "VÉRIFIÉS 100 % IDENTIQUES") + "\" FontSize=\"10.5\" FontWeight=\"Bold\" Foreground=\"" + fgGreen + "\"/>" +
"<TextBlock x:Name=\"LblWizVerOk\" Text=\"0\" FontSize=\"15\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,2,0,0\"/>" +
"</StackPanel></Border>" +
"<Border Background=\"" + bgRed + "\" BorderBrush=\"" + bdRed + "\" BorderThickness=\"3,1,1,1\" CornerRadius=\"7\" Padding=\"11,8\" Margin=\"3,0,3,0\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "DIVERGENCES / ERRORS" : "DIVERGENCES / ERREURS") + "\" FontSize=\"10.5\" FontWeight=\"Bold\" Foreground=\"" + fgRed + "\"/>" +
"<TextBlock x:Name=\"LblWizVerErr\" Text=\"0\" FontSize=\"15\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,2,0,0\"/>" +
"</StackPanel></Border>" +
"<Border Background=\"" + bgBlue + "\" BorderBrush=\"" + bdBlue + "\" BorderThickness=\"3,1,1,1\" CornerRadius=\"7\" Padding=\"11,8\" Margin=\"6,0,0,0\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "RECLAIMABLE SPACE" : "ESPACE LIBÉRABLE") + "\" FontSize=\"10.5\" FontWeight=\"Bold\" Foreground=\"" + fgBlue + "\"/>" +
"<TextBlock x:Name=\"LblWizVerBytes\" Text=\"0 o\" FontSize=\"15\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,2,0,0\"/>" +
"</StackPanel></Border>" +
"</UniformGrid>" +

"<Border x:Name=\"BrdWizVerBanner\" Visibility=\"Collapsed\" Background=\"" + bgGreen + "\" BorderBrush=\"" + bdGreen + "\" BorderThickness=\"1\" CornerRadius=\"7\" Padding=\"11,8\" Margin=\"0,0,0,10\">" +
"<TextBlock x:Name=\"LblWizVerBanner\" Text=\"\" FontSize=\"12\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\"/>" +
"</Border>" +

"<!-- BLOC SUPPRESSION SÉCURISÉE À LA SOURCE (UNIQUEMENT APRÈS VALIDATION SHA-256) -->" +
"<Border x:Name=\"PnlWizSafeDelete\" Visibility=\"Collapsed\" Background=\"" + bgRed + "\" BorderBrush=\"" + bdRed + "\" BorderThickness=\"1.5\" CornerRadius=\"8\" Padding=\"14,12\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Optional: Safely remove verified files and emptied folders from original location" : "Option facultative : Supprimer de manière sécurisée les fichiers validés et dossiers vides à la source") + "\" FontSize=\"13\" FontWeight=\"Bold\" Foreground=\"" + fgRed + "\" Margin=\"0,0,0,5\"/>" +
"<TextBlock x:Name=\"LblWizSafeDeleteNote\" Text=\"" + XmlEsc(isEn ? "Only files verified 100% identical in the archive (and resulting empty folders) will be removed. Recent files and any uncopied anomaly files remain untouched." : "Seuls les fichiers vérifiés 100 % identiques dans l'archive (ainsi que les dossiers devenus totalement vides) seront supprimés. Les fichiers récents et d'éventuelles anomalies non copiées restent totalement intacts.") + "\" FontSize=\"11.5\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\" Margin=\"0,0,0,8\"/>" +
"<RadioButton x:Name=\"RbWizDelRecycle\" GroupName=\"WizDelMode\" IsChecked=\"True\" Foreground=\"" + fgPri + "\" FontWeight=\"SemiBold\" Margin=\"0,0,0,5\" Content=\"" + XmlEsc(isEn ? "Send to Windows Recycle Bin (recommended — reversible on local disk)" : "Envoyer vers la Corbeille Windows (recommandé — réversible sur disque local)") + "\"/>" +
"<RadioButton x:Name=\"RbWizDelDirect\" GroupName=\"WizDelMode\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,7\" Content=\"" + XmlEsc(isEn ? "Direct permanent deletion (for network shares / very large volumes)" : "Suppression définitive directe (partages réseau SMB ou très gros volumes)") + "\"/>" +
"<CheckBox x:Name=\"ChkWizDelEmptyDirs\" IsChecked=\"True\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,8\" Content=\"" + XmlEsc(isEn ? "Automatically delete all empty folders (including emptied subfolders & source folder if 100% empty)" : "Supprimer également tous les dossiers vides (sous-dossiers vidés et dossier source s'il devient 100 % vide)") + "\"/>" +
"<CheckBox x:Name=\"ChkWizDelConfirm\" IsChecked=\"False\" Foreground=\"" + fgPri + "\" FontWeight=\"Bold\" Margin=\"0,0,0,10\" Content=\"" + XmlEsc(isEn ? "I confirm the archive copy is verified and I want to delete these files from the original folder." : "Je confirme que la copie est validée et je souhaite supprimer ces fichiers du dossier d'origine.") + "\"/>" +
"<StackPanel Orientation=\"Horizontal\">" +
"<Button x:Name=\"BtnWizExecuteDelete\" Height=\"34\" Padding=\"16,0\" Background=\"#DC2626\" Foreground=\"#FFFFFF\" BorderBrush=\"#991B1B\" FontWeight=\"Bold\" IsEnabled=\"False\" Content=\"" + XmlEsc(isEn ? "Safely Delete Verified Original Files & Empty Folders" : "Supprimer les données validées et dossiers vides") + "\"/>" +
"</StackPanel>" +
"</StackPanel></Border>" +
"</StackPanel></Border>" +
"</StackPanel>" +

"</Grid></ScrollViewer>" +
"</DockPanel></Window>";

            var dlg = Program.LoadXamlWindow(xaml);
            ApplyUiFontScaleToWindow(dlg);
            // Fenêtre non-modale indépendante (ShowInTaskbar=True, sans Owner verrouillant MainWindow)
            dlg.SourceInitialized += delegate { try { IntPtr h = new WindowInteropHelper(dlg).Handle; if (h != IntPtr.Zero) ThemeHelper.SetTitleBarDarkMode(h, _isDarkTheme); } catch { } };

            var pills = new Border[] { dlg.FindName("StepPill1") as Border, dlg.FindName("StepPill2") as Border, dlg.FindName("StepPill3") as Border, dlg.FindName("StepPill4") as Border };
            var pillTxts = new TextBlock[] { dlg.FindName("StepTxt1") as TextBlock, dlg.FindName("StepTxt2") as TextBlock, dlg.FindName("StepTxt3") as TextBlock, dlg.FindName("StepTxt4") as TextBlock };
            var panels = new UIElement[] { dlg.FindName("PnlStep1") as UIElement, dlg.FindName("PnlStep2") as UIElement, dlg.FindName("PnlStep3") as UIElement, dlg.FindName("PnlStep4") as UIElement };

            var btnHelp = dlg.FindName("BtnWizHelp") as Button;
            var btnBack = dlg.FindName("BtnWizBack") as Button;
            var btnNext = dlg.FindName("BtnWizNext") as Button;
            var btnStartCopy = dlg.FindName("BtnWizStartCopy") as Button;
            var btnStopCopy = dlg.FindName("BtnWizStopCopy") as Button;
            var btnClose = dlg.FindName("BtnWizClose") as Button;
            var lblFoot = dlg.FindName("LblWizFooterHint") as TextBlock;

            // Step 1
            var cardModif = dlg.FindName("CardCritModif") as Border;
            var cardAccess = dlg.FindName("CardCritAccess") as Border;
            var rbModif = dlg.FindName("RbWizModif") as RadioButton;
            var rbAccess = dlg.FindName("RbWizAccess") as RadioButton;

            // Step 2
            var rbAges = new RadioButton[] {
                dlg.FindName("RbAge6m") as RadioButton, dlg.FindName("RbAge1y") as RadioButton,
                dlg.FindName("RbAge2y") as RadioButton, dlg.FindName("RbAge3y") as RadioButton,
                dlg.FindName("RbAge5y") as RadioButton, dlg.FindName("RbAgeAll") as RadioButton
            };
            var lblCutoff = dlg.FindName("LblWizCutoffSummary") as TextBlock;

            // Step 3
            var txtSrc = dlg.FindName("TxtWizSrc") as TextBox;
            var btnBrwSrc = dlg.FindName("BtnWizBrowseSrc") as Button;
            var txtDest = dlg.FindName("TxtWizTempDest") as TextBox;
            var btnBrwDest = dlg.FindName("BtnWizBrowseDest") as Button;
            var btnNewDest = dlg.FindName("BtnWizNewDest") as Button;
            var lblDestPrev = dlg.FindName("LblWizDestPreview") as TextBlock;
            var brdUsb = dlg.FindName("BrdWizUsbBlock") as UIElement;
            var lblUsb = dlg.FindName("LblWizUsbBlock") as TextBlock;
            var chkSkipTemp = dlg.FindName("ChkWizSkipTemp") as CheckBox;
            var lblVolDirs = dlg.FindName("LblWizVolDirs") as TextBlock;
            var lblVolDirsSub = dlg.FindName("LblWizVolDirsSub") as TextBlock;
            var lblVolFiles = dlg.FindName("LblWizVolFiles") as TextBlock;
            var lblVolSkipped = dlg.FindName("LblWizVolSkipped") as TextBlock;
            var lblVolSize = dlg.FindName("LblWizVolSize") as TextBlock;
            var lblVolLive = dlg.FindName("LblWizVolLive") as TextBlock;
            var brdLongNote = dlg.FindName("BrdWizLongPathNote") as UIElement;
            var lblLongNote = dlg.FindName("LblWizLongPathNote") as TextBlock;
            var btnExpLong = dlg.FindName("BtnWizExportLongPaths") as Button;
            var btnRunSim = dlg.FindName("BtnWizRunSim") as Button;
            var brdSimDone = dlg.FindName("BrdWizSimDone") as UIElement;
            var lblSimDone = dlg.FindName("LblWizSimDone") as TextBlock;
            var btnOpenSimHtml = dlg.FindName("BtnWizOpenSimHtml") as Button;
            var btnOpenSimCsv = dlg.FindName("BtnWizOpenSimCsv") as Button;
            var btnOpenSimDir = dlg.FindName("BtnWizOpenSimDir") as Button;
            var pnlCopyProg = dlg.FindName("PnlWizCopyProg") as UIElement;
            var pbCopy = dlg.FindName("PbWizCopy") as ProgressBar;
            var lblCopyPct = dlg.FindName("LblWizCopyPct") as TextBlock;
            var lblCopyPhase = dlg.FindName("LblWizCopyPhase") as TextBlock;
            var lblCopyDet = dlg.FindName("LblWizCopyDet") as TextBlock;

            // Step 4
            var brdCopyAnom = dlg.FindName("BrdWizCopyAnom") as UIElement;
            var lblCopyAnom = dlg.FindName("LblWizCopyAnom") as TextBlock;
            var btnOpenAnom = dlg.FindName("BtnWizOpenAnomCsv") as Button;
            var btnVerifyNow = dlg.FindName("BtnWizVerifyNow") as Button;
            var btnOpenHtml = dlg.FindName("BtnWizOpenHtmlIndex") as Button;
            var btnOpenArchDir = dlg.FindName("BtnWizOpenArchDir") as Button;
            var btnOpenDataCsv = dlg.FindName("BtnWizOpenDataCsv") as Button;
            var btnOpenManCsv = dlg.FindName("BtnWizOpenManifestCsv") as Button;
            var pnlVerProg = dlg.FindName("PnlWizVerProg") as UIElement;
            var pbVer = dlg.FindName("PbWizVer") as ProgressBar;
            var lblVerPct = dlg.FindName("LblWizVerPct") as TextBlock;
            var lblVerPhase = dlg.FindName("LblWizVerPhase") as TextBlock;
            var lblVerDet = dlg.FindName("LblWizVerDet") as TextBlock;
            var pnlVerKpis = dlg.FindName("PnlWizVerKpis") as UIElement;
            var lblVerOk = dlg.FindName("LblWizVerOk") as TextBlock;
            var lblVerErr = dlg.FindName("LblWizVerErr") as TextBlock;
            var lblVerBytes = dlg.FindName("LblWizVerBytes") as TextBlock;
            var brdVerBanner = dlg.FindName("BrdWizVerBanner") as Border;
            var lblVerBanner = dlg.FindName("LblWizVerBanner") as TextBlock;
            var pnlSafeDel = dlg.FindName("PnlWizSafeDelete") as UIElement;
            var rbDelDirect = dlg.FindName("RbWizDelDirect") as RadioButton;
            var chkDelEmpty = dlg.FindName("ChkWizDelEmptyDirs") as CheckBox;
            var chkDelConf = dlg.FindName("ChkWizDelConfirm") as CheckBox;
            var btnExecDel = dlg.FindName("BtnWizExecuteDelete") as Button;

            int currentStep = 1;
            FolderNode activeNode = initialNode;
            GuidedArchivePreview currentPreview = null;
            LongPathPreFlightResult currentLongPathAnalysis = null;
            LongPathPreFlightResult lastCopyPreFlightLongPaths = null;
            GuidedSimulationResult simResult = null;
            ArchiveHistoryEntry activeArchHistory = null;
            bool isSimulating = false;
            bool isScanningSrc = false;
            CancellationTokenSource srcScanCts = null;
            GuidedCopyArchiveJob copyJob = null;
            GuidedCopyArchiveResult copyResult = null;
            MirrorVerifyJob verifyJob = null;
            MirrorVerifyResult verifyResult = null;
            bool isDeleting = false;
            bool sourceHasBeenCleaned = false;
            bool lastVerifyWasArchiveOnly = false;

            if (initUseAccess && rbAccess != null) rbAccess.IsChecked = true;
            else if (rbModif != null) rbModif.IsChecked = true;

            foreach (var rb in rbAges)
            {
                if (rb == null) continue;
                int m;
                if (int.TryParse(Convert.ToString(rb.Tag ?? ""), out m) && m == initMonths) { rb.IsChecked = true; break; }
            }

            if (txtSrc != null && activeNode != null) txtSrc.Text = activeNode.FullPath ?? "";
            if (txtDest != null)
            {
                string prefDest = !string.IsNullOrWhiteSpace(_lastArchiveDestDir) ? _lastArchiveDestDir : (_globalExportDir ?? "");
                string dlpErr;
                if (!string.IsNullOrWhiteSpace(prefDest) && !MirrorSafetyEngine.ValidateEnterpriseStorageDestination(prefDest, isEn, out dlpErr))
                    prefDest = "";
                txtDest.Text = prefDest;
            }

            Func<bool> getUseAccess = delegate { return rbAccess != null && rbAccess.IsChecked == true; };
            Func<int> getSelectedMonths = delegate
            {
                foreach (var rb in rbAges)
                {
                    if (rb != null && rb.IsChecked == true)
                    {
                        int m;
                        if (int.TryParse(Convert.ToString(rb.Tag ?? ""), out m)) return m;
                    }
                }
                return 24;
            };

            Action updateStep1Cards = delegate
            {
                bool acc = getUseAccess();
                if (cardModif != null) { cardModif.Background = HexBrush(!acc ? bgBlue : bgHdr); cardModif.BorderBrush = HexBrush(!acc ? bdBlue : bdCard); cardModif.BorderThickness = new Thickness(!acc ? 2 : 1); }
                if (cardAccess != null) { cardAccess.Background = HexBrush(acc ? bgBlue : bgHdr); cardAccess.BorderBrush = HexBrush(acc ? bdBlue : bdCard); cardAccess.BorderThickness = new Thickness(acc ? 2 : 1); }
            };
            if (rbModif != null) rbModif.Checked += delegate { updateStep1Cards(); };
            if (rbAccess != null) rbAccess.Checked += delegate { updateStep1Cards(); };
            if (cardModif != null) cardModif.MouseLeftButtonUp += delegate { if (rbModif != null) rbModif.IsChecked = true; };
            if (cardAccess != null) cardAccess.MouseLeftButtonUp += delegate { if (rbAccess != null) rbAccess.IsChecked = true; };
            updateStep1Cards();

            Action updateStep2Summary = delegate
            {
                if (lblCutoff == null) return;
                int m = getSelectedMonths();
                bool acc = getUseAccess();
                if (m <= 0)
                {
                    lblCutoff.Text = isEn
                        ? "All files in the selected folder (100%) will be copied into the timestamped archive."
                        : "Tous les fichiers du dossier sélectionné (100 %) seront copiés dans l'archive horodatée.";
                }
                else
                {
                    DateTime cut = DateTime.Now.AddMonths(-m);
                    lblCutoff.Text = isEn
                        ? ("Files " + (acc ? "not accessed" : "not modified") + " since " + cut.ToString("yyyy-MM-dd") + " will be copied into the archive. Newer files remain untouched.")
                        : ("Seront copiés dans l'archive les fichiers " + (acc ? "non accédés" : "non modifiés") + " avant le " + cut.ToString("dd/MM/yyyy") + ". Les fichiers plus récents resteront intacts.");
                }
            };
            foreach (var rb in rbAges) if (rb != null) rb.Checked += delegate { updateStep2Summary(); };

            Func<bool> validateDestAndPreview = delegate
            {
                string rawD = txtDest != null ? (txtDest.Text ?? "").Trim() : "";
                string srcP = activeNode != null ? (activeNode.FullPath ?? "") : "";
                if (lblDestPrev != null)
                {
                    lblDestPrev.Text = (!string.IsNullOrWhiteSpace(rawD) && !string.IsNullOrWhiteSpace(srcP))
                        ? ((isEn ? "Archive folder created: " : "Dossier d'archive créé : ") + MirrorSafetyEngine.ComputeTimestampedArchiveFolderA(srcP, rawD, DateTime.Now))
                        : "";
                }
                bool okDest = true;
                string blockMsg = "";
                if (!string.IsNullOrWhiteSpace(rawD))
                {
                    if (!MirrorSafetyEngine.ValidateEnterpriseStorageDestination(rawD, isEn, out blockMsg))
                        okDest = false;
                    else if (!string.IsNullOrWhiteSpace(srcP) && MirrorSafetyEngine.ArePathsNestedOrEqual(srcP, rawD))
                    {
                        okDest = false;
                        blockMsg = isEn ? "Temporary location cannot be identical to or inside the source folder." : "L'emplacement temporaire ne peut pas être identique ni situé à l'intérieur du dossier source.";
                    }
                }
                if (brdUsb != null && lblUsb != null)
                {
                    brdUsb.Visibility = (!okDest && !string.IsNullOrWhiteSpace(blockMsg)) ? Visibility.Visible : Visibility.Collapsed;
                    lblUsb.Text = blockMsg;
                }

                // Analyse dynamique pré-copie des chemins longs en tenant compte de la destination choisie
                currentLongPathAnalysis = (currentPreview != null && currentPreview.ArchiveFilesCount > 0)
                    ? MirrorSafetyEngine.AnalyzeLongPathsBeforeArchive(currentPreview, okDest ? rawD : "", DateTime.Now, isEn)
                    : null;

                if (brdLongNote != null && lblLongNote != null)
                {
                    if (currentLongPathAnalysis != null && currentLongPathAnalysis.HasAnyRisk)
                    {
                        brdLongNote.Visibility = Visibility.Visible;
                        string lpMsg;
                        if (currentLongPathAnalysis.CriticalCount > 0)
                        {
                            lpMsg = isEn
                                ? ("Long-path warning: " + currentLongPathAnalysis.CriticalCount.ToString("N0") + " file(s) across " + currentLongPathAnalysis.ImpactedFoldersCount.ToString("N0") + " folder(s) exceed 255 chars (max " + currentLongPathAnalysis.MaxProjectedLength + " chars; " + currentLongPathAnalysis.SourceCriticalCount.ToString("N0") + " already > 255 at source). Even if Win32 (\\\\?\\) / robocopy copies them without error, reviewing & shortening overly long source paths before archiving is strongly advised.")
                                : ("Avertissement chemins longs : " + currentLongPathAnalysis.CriticalCount.ToString("N0") + " fichier(s) dans " + currentLongPathAnalysis.ImpactedFoldersCount.ToString("N0") + " dossier(s) dépassent 255 car. (max " + currentLongPathAnalysis.MaxProjectedLength + " car., dont " + currentLongPathAnalysis.SourceCriticalCount.ToString("N0") + " déjà > 255 car. à l'origine). Même si la copie Win32 (\\\\?\\) / robocopy passe sans erreur, il reste vivement souhaitable de vérifier les chemins d'origine trop longs avant copie.");
                        }
                        else
                        {
                            lpMsg = isEn
                                ? ("Near 255-char limit: " + currentLongPathAnalysis.WarningCount.ToString("N0") + " file(s) reach 241–255 chars (max " + currentLongPathAnalysis.MaxProjectedLength + " chars). Reviewing original long paths before archiving is recommended.")
                                : ("Chemins proches de 255 car. : " + currentLongPathAnalysis.WarningCount.ToString("N0") + " fichier(s) atteignent 241–255 caractères (max " + currentLongPathAnalysis.MaxProjectedLength + " car.). Il est conseillé de vérifier ces chemins d'origine avant archivage.");
                        }
                        if (currentLongPathAnalysis.DestShorteningPotentialChars >= 10)
                        {
                            lpMsg += isEn
                                ? (" Tip: a shorter destination folder saves ~" + currentLongPathAnalysis.DestShorteningPotentialChars + " chars.")
                                : (" Astuce : un dossier destination plus court fait gagner ~" + currentLongPathAnalysis.DestShorteningPotentialChars + " car.");
                        }
                        lblLongNote.Text = lpMsg;
                        if (btnExpLong != null) btnExpLong.IsEnabled = okDest && !string.IsNullOrWhiteSpace(rawD);
                    }
                    else
                    {
                        brdLongNote.Visibility = Visibility.Collapsed;
                    }
                }

                bool canCopy = okDest && !string.IsNullOrWhiteSpace(rawD) && currentPreview != null && currentPreview.ArchiveFilesCount > 0 && copyJob == null && !isSimulating;
                if (btnStartCopy != null) btnStartCopy.IsEnabled = canCopy;
                if (btnRunSim != null) btnRunSim.IsEnabled = canCopy;
                return okDest;
            };

            Action refreshStep3Volume = delegate
            {
                bool skipTmp = (chkSkipTemp != null && chkSkipTemp.IsChecked == true);
                currentPreview = MirrorSafetyEngine.BuildGuidedArchivePreview(activeNode, getSelectedMonths(), getUseAccess(), skipTmp, isEn);

                if (lblVolDirs != null) lblVolDirs.Text = (currentPreview.ArchiveSubfoldersCount + 1).ToString("N0") + (isEn ? " folder(s)" : " dossier(s)");
                if (lblVolDirsSub != null) lblVolDirsSub.Text = currentPreview.ArchiveSubfoldersCount.ToString("N0") + (isEn ? " subfolder(s) + root" : " sous-dossier(s) + racine");
                if (lblVolFiles != null) lblVolFiles.Text = currentPreview.ArchiveFilesCount.ToString("N0") + (isEn ? " file(s)" : " fichier(s)");
                if (lblVolSkipped != null) lblVolSkipped.Text = skipTmp
                    ? (currentPreview.SkippedTempFilesCount.ToString("N0") + (isEn ? " temp/system skipped" : " temp./système ignoré(s)"))
                    : (isEn ? "Temp/system files included" : "Fichiers temp./système inclus");
                if (lblVolSize != null) lblVolSize.Text = FormatSize(currentPreview.ArchiveBytes);
                if (lblVolLive != null) lblVolLive.Text = currentPreview.LivingFilesCount.ToString("N0") + (isEn ? " recent file(s) kept untouched" : " fichier(s) récent(s) intact(s)");

                validateDestAndPreview();
            };

            if (txtDest != null) txtDest.TextChanged += delegate { validateDestAndPreview(); };
            if (chkSkipTemp != null)
            {
                chkSkipTemp.Checked += delegate { refreshStep3Volume(); };
                chkSkipTemp.Unchecked += delegate { refreshStep3Volume(); };
            }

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
                if (btnStopCopy != null && currentStep != 3) btnStopCopy.Visibility = Visibility.Collapsed;
                if (btnClose != null) btnClose.Content = (currentStep == 4) ? (isEn ? "Finish" : "Terminer") : (isEn ? "Cancel" : "Annuler");

                if (currentStep == 1 && lblFoot != null) lblFoot.Text = isEn ? "Step 1/4 — Choose date criterion then click Next." : "Étape 1/4 — Choisissez le critère puis cliquez sur Suivant.";
                if (currentStep == 2) { updateStep2Summary(); if (lblFoot != null) lblFoot.Text = isEn ? "Step 2/4 — Choose file age then click Next." : "Étape 2/4 — Choisissez l'ancienneté puis cliquez sur Suivant."; }
                if (currentStep == 3) { refreshStep3Volume(); if (lblFoot != null) lblFoot.Text = isEn ? "Step 3/4 — Verify volume then launch safe copy." : "Étape 3/4 — Vérifiez la volumétrie puis lancez la copie sécurisée."; }
                if (currentStep == 4 && lblFoot != null) lblFoot.Text = isEn ? "Step 4/4 — Verify copy before any optional source deletion." : "Étape 4/4 — Vérification SHA-256 de la copie avant toute suppression.";
            };

            // Step 4 Verification Runner
            var verTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            var verSw = new Stopwatch();
            Action startStep4Verification = delegate
            {
                if (copyResult == null || string.IsNullOrWhiteSpace(copyResult.ArchivedFolderARoot) || !Directory.Exists(copyResult.ArchivedFolderARoot)) return;
                if (verifyJob != null) return;
                verifyResult = null;
                if (pnlVerProg != null) pnlVerProg.Visibility = Visibility.Visible;
                if (pnlVerKpis != null) pnlVerKpis.Visibility = Visibility.Collapsed;
                if (brdVerBanner != null) brdVerBanner.Visibility = Visibility.Collapsed;
                if (pnlSafeDel != null) pnlSafeDel.Visibility = Visibility.Collapsed;
                if (pbVer != null) pbVer.Value = 0;
                if (btnVerifyNow != null) btnVerifyNow.IsEnabled = false;
                bool useArchiveSealsOnly = sourceHasBeenCleaned
                    || string.IsNullOrWhiteSpace(copyResult.SourceRoot)
                    || !Directory.Exists(copyResult.SourceRoot);
                bool hasSeals = (copyResult.CopiedSeals != null && copyResult.CopiedSeals.Count > 0);
                verSw.Restart();
                if (useArchiveSealsOnly && hasSeals)
                {
                    lastVerifyWasArchiveOnly = true;
                    if (lblFoot != null) lblFoot.Text = isEn
                        ? "Verifying archive integrity via SHA-256..."
                        : "Vérification de l'intégrité SHA-256 de l'archive...";
                    verifyJob = MirrorSafetyEngine.StartArchiveIntegrityFromSeals(copyResult.ArchivedFolderARoot, copyResult.CopiedSeals, isEn);
                }
                else
                {
                    lastVerifyWasArchiveOnly = false;
                    if (lblFoot != null) lblFoot.Text = isEn
                        ? "SHA-256 verification in progress..."
                        : "Vérification SHA-256 en cours...";
                    verifyJob = MirrorSafetyEngine.StartStrictLevel1Verification(copyResult.SourceRoot, copyResult.ArchivedFolderARoot, isEn, copyResult.CopiedSeals);
                }
                verTimer.Start();
            };

            verTimer.Tick += delegate
            {
                if (verifyJob == null) { verTimer.Stop(); return; }
                double pct = verifyJob.ProgressPercent;
                if (pbVer != null) pbVer.Value = pct;
                if (lblVerPct != null) lblVerPct.Text = string.Format("{0:0} %", Math.Floor(pct));
                if (lblVerPhase != null) lblVerPhase.Text = verifyJob.PhaseLabel ?? "";
                if (lblVerDet != null) lblVerDet.Text = verifyJob.ProcessedFiles.ToString("N0") + " / " + verifyJob.TotalFiles.ToString("N0") + " • " + FormatSize(verifyJob.ProcessedBytes) + " / " + FormatSize(verifyJob.TotalBytes) + " • " + (verifyJob.CurrentFile ?? "");
                if (!verifyJob.TaskHandle.IsCompleted) return;

                verTimer.Stop();
                verSw.Stop();
                var finished = verifyJob;
                verifyJob = null;
                if (btnVerifyNow != null) btnVerifyNow.IsEnabled = true;

                try
                {
                    verifyResult = finished.TaskHandle.GetAwaiter().GetResult();
                    int anomCnt = verifyResult.MissingInSourceCount + verifyResult.SizeMismatchCount + verifyResult.HashMismatchCount + verifyResult.ReadErrorCount;
                    if (pnlVerKpis != null) pnlVerKpis.Visibility = Visibility.Visible;
                    if (lblVerOk != null) lblVerOk.Text = verifyResult.VerifiedIdenticalCount.ToString("N0") + " / " + verifyResult.TotalDestFiles.ToString("N0");
                    if (lblVerErr != null) lblVerErr.Text = anomCnt.ToString("N0");
                    if (lblVerBytes != null) lblVerBytes.Text = FormatSize(verifyResult.VerifiedBytes);
                    if (brdVerBanner != null) brdVerBanner.Visibility = Visibility.Visible;

                    if (verifyResult.IsStrictlyIdentical)
                    {
                        if (brdVerBanner != null) { brdVerBanner.Background = HexBrush(bgGreen); brdVerBanner.BorderBrush = HexBrush(bdGreen); }
                        if (lastVerifyWasArchiveOnly)
                        {
                            if (lblVerBanner != null) lblVerBanner.Text = isEn
                                ? ("ARCHIVE INTACT (100% matches pre-deletion sealed SHA-256 in " + verSw.Elapsed.ToString(@"mm\:ss") + "): " + verifyResult.VerifiedIdenticalCount.ToString("N0") + " archived file(s) (" + FormatSize(verifyResult.VerifiedBytes) + ") verified intact (original source files already cleaned).")
                                : ("ARCHIVE INTÈGRE (100 % conforme au SHA-256 d'origine scellé avant suppression en " + verSw.Elapsed.ToString(@"mm\:ss") + ") : " + verifyResult.VerifiedIdenticalCount.ToString("N0") + " fichier(s) archivé(s) (" + FormatSize(verifyResult.VerifiedBytes) + ") intacts (fichiers d'origine déjà supprimés).");
                            if (pnlSafeDel != null) pnlSafeDel.Visibility = Visibility.Collapsed;
                            if (lblFoot != null) lblFoot.Text = isEn ? "Archive verified 100% intact against sealed SHA-256 hashes." : "Archive vérifiée 100 % intègre par rapport aux empreintes SHA-256 scellées.";
                        }
                        else
                        {
                            if (lblVerBanner != null) lblVerBanner.Text = isEn
                                ? ("COPY VALIDATED (100% SHA-256 identical in " + verSw.Elapsed.ToString(@"mm\:ss") + "): " + verifyResult.VerifiedIdenticalCount.ToString("N0") + " file(s) (" + FormatSize(verifyResult.VerifiedBytes) + ") match the original folder byte-for-byte.")
                                : ("COPIE VALIDÉE (100 % identique par SHA-256 en " + verSw.Elapsed.ToString(@"mm\:ss") + ") : " + verifyResult.VerifiedIdenticalCount.ToString("N0") + " fichier(s) (" + FormatSize(verifyResult.VerifiedBytes) + ") sont strictement conformes au dossier d'origine.");

                            if (!TreeGaugePolicy.OtHardenedMode)
                            {
                                if (pnlSafeDel != null) pnlSafeDel.Visibility = Visibility.Visible;
                                if (chkDelConf != null)
                                {
                                    chkDelConf.IsChecked = false;
                                    chkDelConf.Content = isEn
                                        ? ("I confirm the copy is verified and I want to delete " + verifyResult.VerifiedIdenticalCount.ToString("N0") + " validated file(s) (" + FormatSize(verifyResult.VerifiedBytes) + ") and emptied folders from source.")
                                        : ("Je confirme que la copie est validée et je souhaite supprimer les " + verifyResult.VerifiedIdenticalCount.ToString("N0") + " fichier(s) validé(s) (" + FormatSize(verifyResult.VerifiedBytes) + ") et dossiers vides à la source.");
                                }
                                if (btnExecDel != null) btnExecDel.IsEnabled = false;
                            }
                            if (lblFoot != null) lblFoot.Text = isEn ? "Copy verified 100% identical. You may Finish or optionally clean original files." : "Copie validée à 100 %. Vous pouvez Terminer ou supprimer les fichiers validés à la source.";
                        }
                        if (activeArchHistory != null)
                        {
                            activeArchHistory.Sha256Status = isEn ? "Verified 100%" : "Validé 100 %";
                            if (!sourceHasBeenCleaned)
                                activeArchHistory.StatusLabel = isEn ? "Archived & SHA-256 Verified" : "Archivé & Vérifié SHA-256";
                            try { ArchiveHistoryStore.Upsert(activeArchHistory, null); } catch { }
                        }
                    }
                    else
                    {
                        if (brdVerBanner != null) { brdVerBanner.Background = HexBrush(bgRed); brdVerBanner.BorderBrush = HexBrush(bdRed); }
                        if (lblVerBanner != null) lblVerBanner.Text = isEn
                            ? ("VERIFICATION FAILED (" + anomCnt + " divergence(s)): source deletion is strictly blocked. Your original files remain untouched.")
                            : ("VÉRIFICATION NON CONFORME (" + anomCnt + " divergence(s)) : la suppression à la source est strictement bloquée. Vos fichiers d'origine restent intacts.");
                        if (pnlSafeDel != null) pnlSafeDel.Visibility = Visibility.Collapsed;
                        if (lblFoot != null) lblFoot.Text = isEn ? "Verification found mismatches — source deletion blocked." : "Anomalies détectées — suppression à la source bloquée.";
                        if (activeArchHistory != null)
                        {
                            activeArchHistory.Sha256Status = isEn ? ("Mismatch (" + anomCnt + ")") : ("Divergence (" + anomCnt + ")");
                            activeArchHistory.StatusLabel = isEn ? "Verification mismatch (source kept)" : "Anomalies vérification (source intacte)";
                            try { ArchiveHistoryStore.Upsert(activeArchHistory, null); } catch { }
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (lblFoot != null) lblFoot.Text = ex.Message;
                }
            };

            // Step 3 Copy Timer
            var copyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            var copySw = new Stopwatch();
            copyTimer.Tick += delegate
            {
                if (copyJob == null) { copyTimer.Stop(); return; }
                double pct = copyJob.ProgressPercent;
                if (pbCopy != null) pbCopy.Value = pct;
                if (lblCopyPct != null) lblCopyPct.Text = string.Format("{0:0} %", Math.Floor(pct));
                if (lblCopyPhase != null) lblCopyPhase.Text = copyJob.PhaseLabel ?? "";
                if (lblCopyDet != null) lblCopyDet.Text = copyJob.ProcessedFiles.ToString("N0") + " / " + copyJob.TotalFiles.ToString("N0") + " • " + FormatSize(copyJob.ProcessedBytes) + " / " + FormatSize(copyJob.TotalBytes) + " • " + (copyJob.CurrentFile ?? "");
                if (!copyJob.TaskHandle.IsCompleted) return;

                copyTimer.Stop();
                copySw.Stop();
                var finishedCopy = copyJob;
                copyJob = null;
                if (btnBack != null) btnBack.IsEnabled = true;
                if (btnStopCopy != null) btnStopCopy.Visibility = Visibility.Collapsed;
                validateDestAndPreview();

                try
                {
                    copyResult = finishedCopy.TaskHandle.GetAwaiter().GetResult();
                    WriteDeleteAuditBatch(copyResult.Items, "ArchivageGuideCopie", "Archivage");

                    if (copyResult.WasCancelled)
                    {
                        if (lblFoot != null) lblFoot.Text = isEn ? "Copy cancelled by user." : "Copie interrompue par l'utilisateur.";
                        return;
                    }

                    // Enregistrement automatique dans l'Historique de suivi des archivages
                    try
                    {
                        int selM = getSelectedMonths();
                        string critStr = (getUseAccess() ? (isEn ? "Not accessed" : "Non accédés") : (isEn ? "Not modified" : "Non modifiés"))
                            + (selM <= 0 ? (isEn ? " (100%)" : " (100 %)") : (" > " + (selM >= 12 ? ((selM / 12) + (isEn ? "y" : " an(s)")) : (selM + (isEn ? "m" : " mois")))));
                        activeArchHistory = new ArchiveHistoryEntry
                        {
                            Id = Guid.NewGuid().ToString("N"),
                            Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                            OperationType = "Archivage",
                            FolderName = currentPreview != null ? currentPreview.SourceFolderName : ArchiveActionEngine.ExtractTopFolderName(copyResult.SourceRoot),
                            SourcePath = copyResult.SourceRoot ?? "",
                            ArchivePath = copyResult.ArchivedFolderARoot ?? "",
                            CriterionLabel = critStr,
                            FilesCount = copyResult.SucceededCount + copyResult.SkippedExistingCount,
                            BytesArchived = copyResult.CopiedBytes,
                            SkippedCount = copyResult.SkippedExistingCount,
                            ErrorCount = copyResult.ErrorCount,
                            Sha256Status = isEn ? "Pending" : "En attente",
                            SourceCleaned = false,
                            ManifestCsvPath = copyResult.ManifestCsvPath ?? "",
                            HtmlIndexPath = copyResult.HtmlIndexPath ?? "",
                            AnomaliesCsvPath = copyResult.AnomaliesCsvPath ?? "",
                            StatusLabel = copyResult.ErrorCount > 0
                                ? (isEn ? ("Copied with " + copyResult.ErrorCount + " anomaly(ies)") : ("Copié avec " + copyResult.ErrorCount + " anomalie(s)"))
                                : (isEn ? "Copied (SHA-256 check running)" : "Copié (vérification SHA-256)")
                        };
                        ArchiveHistoryStore.Upsert(activeArchHistory, null);
                    }
                    catch { }

                    if (brdCopyAnom != null && lblCopyAnom != null)
                    {
                        if (copyResult.ErrorCount > 0 && !string.IsNullOrWhiteSpace(copyResult.AnomaliesCsvPath))
                        {
                            brdCopyAnom.Visibility = Visibility.Visible;
                            if (btnOpenAnom != null) btnOpenAnom.Content = isEn ? "Open Anomalies CSV" : "Ouvrir le fichier d'anomalies (CSV)";
                            lblCopyAnom.Text = isEn
                                ? (copyResult.ErrorCount.ToString("N0") + " file(s) could not be copied" + (copyResult.LongPathErrorCount > 0 ? (" (including " + copyResult.LongPathErrorCount + " path(s) too long)") : "") + ". They remain safely untouched at source and are listed in the Anomalies CSV for manual handling.")
                                : (copyResult.ErrorCount.ToString("N0") + " fichier(s) n'ont pas pu être copiés" + (copyResult.LongPathErrorCount > 0 ? (" (dont " + copyResult.LongPathErrorCount + " chemin(s) trop long(s))") : "") + ". Ils restent intacts à la source et sont listés dans le fichier d'anomalies CSV pour traitement manuel.");
                        }
                        else if (lastCopyPreFlightLongPaths != null && lastCopyPreFlightLongPaths.HasAnyRisk && !string.IsNullOrWhiteSpace(lastCopyPreFlightLongPaths.HtmlPath))
                        {
                            brdCopyAnom.Visibility = Visibility.Visible;
                            if (btnOpenAnom != null) btnOpenAnom.Content = isEn ? "Open Long-Path Report (HTML)" : "Ouvrir le rapport chemins longs (HTML)";
                            lblCopyAnom.Text = isEn
                                ? ("Warning — Long paths detected (" + lastCopyPreFlightLongPaths.CriticalCount.ToString("N0") + " > 255 chars, including " + lastCopyPreFlightLongPaths.SourceCriticalCount.ToString("N0") + " already > 255 at source): Win32/robocopy copied them cleanly, but reviewing & shortening overly long source paths remains strongly advisable.")
                                : ("Avertissement — Chemins longs détectés (" + lastCopyPreFlightLongPaths.CriticalCount.ToString("N0") + " > 255 car., dont " + lastCopyPreFlightLongPaths.SourceCriticalCount.ToString("N0") + " déjà > 255 car. à l'origine) : la copie Win32/robocopy a réussi sans erreur, mais il reste vivement souhaitable de vérifier ces chemins d'origine trop longs.");
                        }
                        else brdCopyAnom.Visibility = Visibility.Collapsed;
                    }

                    goToStep(4);
                    if (copyResult.SucceededCount + copyResult.SkippedExistingCount > 0) startStep4Verification();
                }
                catch (Exception ex)
                {
                    if (lblFoot != null) lblFoot.Text = ex.Message;
                    MessageBox.Show(ex.Message, winTitle, MessageBoxButton.OK, MessageBoxImage.Error);
                }
            };

            if (btnHelp != null) btnHelp.Click += delegate { ShowToolHelpDialog("Archivage", dlg); };
            if (btnBack != null) btnBack.Click += delegate { if (copyJob == null && verifyJob == null && !isDeleting) goToStep(currentStep - 1); };
            if (btnNext != null) btnNext.Click += delegate { if (copyJob == null && verifyJob == null && !isDeleting) goToStep(currentStep + 1); };
            if (btnClose != null) btnClose.Click += delegate
            {
                if (copyJob != null) { copyJob.Cancel(); return; }
                if (verifyJob != null) { verifyJob.Cancel(); return; }
                if (isDeleting) return;
                dlg.Close();
            };

            if (btnBrwSrc != null) btnBrwSrc.Click += delegate
            {
                if (isScanningSrc || copyJob != null) return;
                string startDir = activeNode != null ? activeNode.FullPath : "";
                string picked = PickModernFolder(dlg, isEn ? "Choose folder to archive (Windows Explorer)" : "Choisir le dossier à archiver (Explorateur Windows)", startDir);
                if (string.IsNullOrWhiteSpace(picked) || !Directory.Exists(picked)) return;
                FolderNode scanRoot = activeNode != null ? GetRootOfNode(activeNode) : (_activeNode != null ? GetRootOfNode(_activeNode) : null);
                FolderNode found = FindFolderNodeByPath(scanRoot, picked);
                if (found != null)
                {
                    activeNode = found;
                    if (txtSrc != null) txtSrc.Text = activeNode.FullPath;
                    refreshStep3Volume();
                    return;
                }

                // Analyse asynchrone non-bloquante en arrière-plan
                isScanningSrc = true;
                try { if (srcScanCts != null) srcScanCts.Cancel(); } catch { }
                srcScanCts = new CancellationTokenSource();
                var scanToken = srcScanCts.Token;
                if (btnBrwSrc != null) btnBrwSrc.IsEnabled = false;
                if (btnStartCopy != null) btnStartCopy.IsEnabled = false;
                if (btnRunSim != null) btnRunSim.IsEnabled = false;
                if (lblFoot != null) lblFoot.Text = isEn ? "Scanning selected folder..." : "Analyse du dossier sélectionné...";

                string pickedPath = picked;
                Task.Run(delegate
                {
                    FolderNode scanned = null;
                    Exception scanEx = null;
                    try
                    {
                        var sc = new Scanner();
                        var sr = sc.StartScanAsync(pickedPath, scanToken).GetAwaiter().GetResult();
                        if (sr != null && sr.Root != null) { sr.Root.FinalizeTree(); scanned = sr.Root; }
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception ex) { scanEx = ex; }

                    dlg.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        isScanningSrc = false;
                        if (btnBrwSrc != null) btnBrwSrc.IsEnabled = true;
                        if (scanToken.IsCancellationRequested) return;
                        if (scanEx != null)
                        {
                            validateDestAndPreview();
                            MessageBox.Show(scanEx.Message, winTitle, MessageBoxButton.OK, MessageBoxImage.Error);
                            return;
                        }
                        if (scanned != null)
                        {
                            activeNode = scanned;
                            if (txtSrc != null) txtSrc.Text = activeNode.FullPath;
                            refreshStep3Volume();
                            if (lblFoot != null) lblFoot.Text = isEn ? "Step 3/4 — Verify volume then launch safe copy." : "Étape 3/4 — Vérifiez la volumétrie puis lancez la copie sécurisée.";
                        }
                        else validateDestAndPreview();
                    }));
                });
            };

            if (btnBrwDest != null) btnBrwDest.Click += delegate
            {
                string picked = PickModernFolder(dlg, isEn ? "Select temporary location (internal local disk or network share only)" : "Choisir l'emplacement temporaire (disque interne ou partage réseau uniquement)", txtDest != null ? txtDest.Text : "");
                if (!string.IsNullOrWhiteSpace(picked) && txtDest != null) txtDest.Text = picked;
            };
            if (btnNewDest != null) btnNewDest.Click += delegate
            {
                string created = ShowCreateSubFolderDialog(dlg, txtDest != null ? txtDest.Text : "");
                if (!string.IsNullOrWhiteSpace(created) && txtDest != null) txtDest.Text = created;
            };

            if (btnRunSim != null) btnRunSim.Click += delegate
            {
                if (isSimulating || copyJob != null || currentPreview == null || currentPreview.ArchiveFilesCount == 0) return;
                if (!validateDestAndPreview()) return;
                string destParent = txtDest != null ? (txtDest.Text ?? "").Trim() : "";
                if (string.IsNullOrWhiteSpace(destParent)) return;

                isSimulating = true;
                simResult = null;
                if (brdSimDone != null) brdSimDone.Visibility = Visibility.Collapsed;
                if (btnRunSim != null) btnRunSim.IsEnabled = false;
                if (btnStartCopy != null) btnStartCopy.IsEnabled = false;
                if (lblFoot != null) lblFoot.Text = isEn ? "Generating Before/After dry-run simulation (HTML + CSV)..." : "Génération de la simulation Avant / Après (HTML + CSV)...";
                dlg.Cursor = System.Windows.Input.Cursors.Wait;

                var snapPreview = currentPreview;
                Task.Run(delegate
                {
                    try
                    {
                        var res = MirrorSafetyEngine.GenerateGuidedSimulationReport(snapPreview, destParent, DateTime.Now, isEn);
                        dlg.Dispatcher.BeginInvoke(new Action(delegate
                        {
                            isSimulating = false;
                            dlg.Cursor = null;
                            simResult = res;
                            validateDestAndPreview();
                            if (brdSimDone != null) brdSimDone.Visibility = Visibility.Visible;
                            if (lblSimDone != null) lblSimDone.Text = isEn
                                ? ("Simulation ready (0 file copied): " + res.ArchiveFilesCount.ToString("N0") + " file(s) (" + FormatSize(res.ArchiveBytes) + ") to archive vs " + res.AfterRemainingFiles.ToString("N0") + " kept at source (" + FormatSize(res.AfterRemainingBytes) + "). Open the HTML report to review & validate!")
                                : ("Simulation prête (0 fichier copié) : " + res.ArchiveFilesCount.ToString("N0") + " fichier(s) (" + FormatSize(res.ArchiveBytes) + ") à archiver contre " + res.AfterRemainingFiles.ToString("N0") + " conservé(s) à la source (" + FormatSize(res.AfterRemainingBytes) + "). Ouvrez le rapport HTML pour valider !");
                            if (lblFoot != null) lblFoot.Text = isEn
                                ? "Simulation generated (HTML + CSV). Review Before/After state then click Start Safe Copy when validated."
                                : "Simulation générée (HTML + CSV). Validez l'état Avant / Après puis cliquez sur Lancer la copie sécurisée.";
                            try
                            {
                                int selM = snapPreview.InactiveMonths;
                                string critStr = (snapPreview.UseAccessDate ? (isEn ? "Not accessed" : "Non accédés") : (isEn ? "Not modified" : "Non modifiés"))
                                    + (selM <= 0 ? (isEn ? " (100%)" : " (100 %)") : (" > " + (selM >= 12 ? ((selM / 12) + (isEn ? "y" : " an(s)")) : (selM + (isEn ? "m" : " mois")))));
                                ArchiveHistoryStore.Upsert(new ArchiveHistoryEntry
                                {
                                    Id = Guid.NewGuid().ToString("N"),
                                    Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                                    OperationType = "Simulation",
                                    FolderName = snapPreview.SourceFolderName ?? "",
                                    SourcePath = snapPreview.SourceRoot ?? "",
                                    ArchivePath = res.OutputDir ?? "",
                                    CriterionLabel = critStr,
                                    FilesCount = res.ArchiveFilesCount,
                                    BytesArchived = res.ArchiveBytes,
                                    Sha256Status = "N/A",
                                    SourceCleaned = false,
                                    SimulationHtmlPath = res.HtmlPath ?? "",
                                    StatusLabel = isEn ? "Before/After Simulation Ready" : "Simulation Avant/Après prête"
                                }, null);
                            }
                            catch { }
                            try { if (!string.IsNullOrWhiteSpace(res.HtmlPath) && File.Exists(res.HtmlPath)) ShellHelper.OpenInExplorer(res.HtmlPath, false); } catch { }
                        }));
                    }
                    catch (Exception ex)
                    {
                        dlg.Dispatcher.BeginInvoke(new Action(delegate
                        {
                            isSimulating = false;
                            dlg.Cursor = null;
                            validateDestAndPreview();
                            if (lblFoot != null) lblFoot.Text = ex.Message;
                            MessageBox.Show(ex.Message, winTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                        }));
                    }
                });
            };
            if (btnOpenSimHtml != null) btnOpenSimHtml.Click += delegate { if (simResult != null && !string.IsNullOrWhiteSpace(simResult.HtmlPath) && File.Exists(simResult.HtmlPath)) ShellHelper.OpenInExplorer(simResult.HtmlPath, false); };
            if (btnOpenSimCsv != null) btnOpenSimCsv.Click += delegate { if (simResult != null && !string.IsNullOrWhiteSpace(simResult.CsvPath) && File.Exists(simResult.CsvPath)) ShellHelper.OpenInExplorer(simResult.CsvPath, false); };
            if (btnOpenSimDir != null) btnOpenSimDir.Click += delegate { if (simResult != null && !string.IsNullOrWhiteSpace(simResult.OutputDir) && Directory.Exists(simResult.OutputDir)) ShellHelper.OpenInExplorer(simResult.OutputDir, true); };

            if (btnExpLong != null) btnExpLong.Click += delegate
            {
                if (currentPreview == null || !validateDestAndPreview()) return;
                string destParent = txtDest != null ? (txtDest.Text ?? "").Trim() : "";
                if (string.IsNullOrWhiteSpace(destParent)) return;
                try
                {
                    var lp = MirrorSafetyEngine.AnalyzeLongPathsBeforeArchive(currentPreview, destParent, DateTime.Now, isEn);
                    MirrorSafetyEngine.ExportLongPathPreFlightReport(lp, isEn);
                    if (lblFoot != null) lblFoot.Text = isEn
                        ? ("Long-path analysis exported (CSV + HTML): " + lp.ImpactedFiles.Count.ToString("N0") + " file(s) across " + lp.ImpactedFoldersCount.ToString("N0") + " folder(s).")
                        : ("Analyse des chemins longs générée (CSV + HTML) : " + lp.ImpactedFiles.Count.ToString("N0") + " fichier(s) dans " + lp.ImpactedFoldersCount.ToString("N0") + " dossier(s).");
                    if (!string.IsNullOrWhiteSpace(lp.HtmlPath) && File.Exists(lp.HtmlPath))
                        ShellHelper.OpenInExplorer(lp.HtmlPath, false);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, winTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            };

            if (btnStartCopy != null) btnStartCopy.Click += delegate
            {
                if (copyJob != null || currentPreview == null || currentPreview.ArchiveFilesCount == 0) return;
                if (!validateDestAndPreview()) return;
                string destParent = txtDest != null ? (txtDest.Text ?? "").Trim() : "";
                if (string.IsNullOrWhiteSpace(destParent)) return;

                DateTime batchStamp = DateTime.Now;
                GuidedArchivePreview effectivePreview = currentPreview;

                // Contrôle pré-copie automatique des chemins longs vers le dossier de destination choisi
                lastCopyPreFlightLongPaths = null;
                var lpCheck = MirrorSafetyEngine.AnalyzeLongPathsBeforeArchive(currentPreview, destParent, batchStamp, isEn);
                if (lpCheck.HasAnyRisk)
                {
                    try { MirrorSafetyEngine.ExportLongPathPreFlightReport(lpCheck, isEn); }
                    catch (Exception lpEx)
                    {
                        MessageBox.Show(lpEx.Message, winTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    lastCopyPreFlightLongPaths = lpCheck;

                    int safeRemaining = Math.Max(0, currentPreview.ArchiveFilesCount - lpCheck.CriticalCount);
                    var lpChoice = ShowLongPathPreFlightDialog(lpCheck, safeRemaining, dlg);
                    if (lpChoice == LongPathPreFlightChoice.CancelToShorten)
                    {
                        if (lblFoot != null) lblFoot.Text = isEn
                            ? "Copy cancelled before start — Long-Path CSV & HTML report saved in destination folder."
                            : "Copie annulée avant lancement — rapport des chemins longs (CSV + HTML) enregistré dans le dossier destination.";
                        return;
                    }
                    if (lpChoice == LongPathPreFlightChoice.ExcludeLongPathsAndCopy)
                    {
                        effectivePreview = MirrorSafetyEngine.FilterOutPathsFromPreview(currentPreview, lpCheck.CriticalSourcePathSet);
                        if (effectivePreview == null || effectivePreview.ArchiveFilesCount == 0)
                        {
                            MessageBox.Show(
                                isEn ? "No eligible file remains after excluding long paths (> 255 chars)." : "Aucun fichier ne reste à copier après exclusion des chemins longs (> 255 car.).",
                                winTitle, MessageBoxButton.OK, MessageBoxImage.Information);
                            return;
                        }
                    }
                }

                _lastArchiveDestDir = destParent;
                sourceHasBeenCleaned = false;
                lastVerifyWasArchiveOnly = false;
                if (btnVerifyNow != null) btnVerifyNow.Content = isEn ? "Re-run SHA-256 Verification" : "Relancer la vérification SHA-256";
                if (pnlCopyProg != null) pnlCopyProg.Visibility = Visibility.Visible;
                if (pbCopy != null) pbCopy.Value = 0;
                if (btnStartCopy != null) btnStartCopy.IsEnabled = false;
                if (btnStopCopy != null) btnStopCopy.Visibility = Visibility.Visible;
                if (btnBack != null) btnBack.IsEnabled = false;
                if (lblFoot != null) lblFoot.Text = isEn ? "Safe copy in progress..." : "Copie sécurisée en cours...";

                copySw.Restart();
                FileConflictResolver archConflict = delegate(FileConflictInfo info)
                {
                    return (FileConflictChoice)dlg.Dispatcher.Invoke(new Func<FileConflictChoice>(delegate { return ShowFileConflictDialog(info, dlg); }));
                };
                copyJob = MirrorSafetyEngine.StartGuidedCopyArchive(effectivePreview, destParent, batchStamp, isEn, archConflict);
                copyTimer.Start();
            };
            if (btnStopCopy != null) btnStopCopy.Click += delegate { if (copyJob != null) copyJob.Cancel(); };

            if (btnVerifyNow != null) btnVerifyNow.Click += delegate { startStep4Verification(); };
            if (btnOpenHtml != null) btnOpenHtml.Click += delegate { if (copyResult != null && !string.IsNullOrWhiteSpace(copyResult.HtmlIndexPath) && File.Exists(copyResult.HtmlIndexPath)) ShellHelper.OpenInExplorer(copyResult.HtmlIndexPath, false); };
            if (btnOpenArchDir != null) btnOpenArchDir.Click += delegate { if (copyResult != null && Directory.Exists(copyResult.BatchFolderRoot)) ShellHelper.OpenInExplorer(copyResult.BatchFolderRoot, true); };
            if (btnOpenDataCsv != null) btnOpenDataCsv.Click += delegate { if (copyResult != null && !string.IsNullOrWhiteSpace(copyResult.ArchivedDataCsvPath) && File.Exists(copyResult.ArchivedDataCsvPath)) ShellHelper.OpenInExplorer(copyResult.ArchivedDataCsvPath, false); };
            if (btnOpenManCsv != null) btnOpenManCsv.Click += delegate { if (copyResult != null && !string.IsNullOrWhiteSpace(copyResult.ManifestCsvPath) && File.Exists(copyResult.ManifestCsvPath)) ShellHelper.OpenInExplorer(copyResult.ManifestCsvPath, false); };
            if (btnOpenAnom != null) btnOpenAnom.Click += delegate
            {
                if (copyResult != null && !string.IsNullOrWhiteSpace(copyResult.AnomaliesCsvPath) && File.Exists(copyResult.AnomaliesCsvPath))
                    ShellHelper.OpenInExplorer(copyResult.AnomaliesCsvPath, false);
                else if (lastCopyPreFlightLongPaths != null && !string.IsNullOrWhiteSpace(lastCopyPreFlightLongPaths.HtmlPath) && File.Exists(lastCopyPreFlightLongPaths.HtmlPath))
                    ShellHelper.OpenInExplorer(lastCopyPreFlightLongPaths.HtmlPath, false);
            };

            if (chkDelConf != null)
            {
                chkDelConf.Checked += delegate { if (btnExecDel != null && verifyResult != null && verifyResult.IsStrictlyIdentical) btnExecDel.IsEnabled = true; };
                chkDelConf.Unchecked += delegate { if (btnExecDel != null) btnExecDel.IsEnabled = false; };
            }

            if (btnExecDel != null) btnExecDel.Click += delegate
            {
                if (isDeleting || verifyResult == null || !verifyResult.IsStrictlyIdentical) return;
                if (chkDelConf == null || chkDelConf.IsChecked != true) return;
                bool useDirect = (rbDelDirect != null && rbDelDirect.IsChecked == true);
                bool pruneEmpty = (chkDelEmpty != null && chkDelEmpty.IsChecked == true);

                string confPrompt = isEn
                    ? ("FINAL CONFIRMATION\n\n• Verified identical files to delete from original folder: " + verifyResult.VerifiedIdenticalCount.ToString("N0") + " (" + FormatSize(verifyResult.VerifiedBytes) + ")\n• Empty folders cleanup: " + (pruneEmpty ? "Yes (all emptied folders)" : "No") + "\n• Safe archive copy kept at:\n  " + verifyResult.DestRoot + "\n• Mode: " + (useDirect ? "Direct permanent deletion" : "Windows Recycle Bin") + "\n\nProceed?")
                    : ("CONFIRMATION FINALE\n\n• Fichiers vérifiés à supprimer du dossier d'origine : " + verifyResult.VerifiedIdenticalCount.ToString("N0") + " (" + FormatSize(verifyResult.VerifiedBytes) + ")\n• Suppression des dossiers vides : " + (pruneEmpty ? "Oui (tous les dossiers devenus vides)" : "Non") + "\n• Copie d'archive validée conservée dans :\n  " + verifyResult.DestRoot + "\n• Mode : " + (useDirect ? "Suppression définitive directe" : "Corbeille Windows") + "\n\nConfirmez-vous cette suppression ?");
                if (MessageBox.Show(confPrompt, winTitle, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

                isDeleting = true;
                if (btnExecDel != null) btnExecDel.IsEnabled = false;
                if (btnClose != null) btnClose.IsEnabled = false;
                if (pnlVerProg != null) pnlVerProg.Visibility = Visibility.Visible;
                if (pbVer != null) pbVer.Value = 0;
                if (lblVerPhase != null) lblVerPhase.Text = isEn ? "Safely removing verified files & empty folders from source..." : "Suppression sécurisée des fichiers validés et dossiers vides à la source...";

                var pairsCopy = new List<MirrorVerifiedFilePair>(verifyResult.VerifiedPairs);
                string srcRootCopy = verifyResult.SourceRoot;
                string dstRootCopy = verifyResult.DestRoot;

                Task.Run(delegate
                {
                    int delOk = 0, delErr = 0, emptyDirsRemoved = 0;
                    long delBytes = 0;
                    var removedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var auditItems = new List<ArchiveActionItem>(pairsCopy.Count);

                    for (int i = 0; i < pairsCopy.Count; i++)
                    {
                        var p = pairsCopy[i];
                        bool ok = false;
                        string errMsg = "";
                        try
                        {
                            if (p.DestPath.Length < 255 && !File.Exists(p.DestPath)) errMsg = "Archive copy missing";
                            else if (useDirect)
                            {
                                if (p.SourcePath.Length < 255)
                                {
                                    string canon;
                                    if (SafeFileSecurity.ValidatePathForDelete(p.SourcePath, false, out canon, out errMsg))
                                    { File.Delete(canon); ok = true; }
                                }
                                else { NativeWin32SafeDelete(p.SourcePath); ok = true; }
                            }
                            else { ok = SafeDeleteToRecycleBin(p.SourcePath, false, out errMsg); }
                        }
                        catch (Exception ex) { errMsg = ex.Message; }

                        if (ok) { delOk++; delBytes += p.SizeBytes; removedSet.Add(p.SourcePath); }
                        else delErr++;

                        auditItems.Add(new ArchiveActionItem { SourcePath = p.SourcePath, DestPath = p.DestPath, SizeBytes = p.SizeBytes, Succeeded = ok, ErrorMessage = errMsg });

                        if ((i & 31) == 0 || i == pairsCopy.Count - 1)
                        {
                            int ci = i + 1; int tot = pairsCopy.Count;
                            dlg.Dispatcher.BeginInvoke(new Action(delegate
                            {
                                double pct = tot > 0 ? (ci * 100.0 / tot) : 100.0;
                                if (pbVer != null) pbVer.Value = pct;
                                if (lblVerPct != null) lblVerPct.Text = string.Format("{0:0} %", Math.Floor(pct));
                                if (lblVerDet != null) lblVerDet.Text = ci.ToString("N0") + " / " + tot.ToString("N0") + " • " + FormatSize(delBytes);
                            }));
                        }
                    }

                    // Suppression complète bottom-up des dossiers vides (chemins longs supportés, y compris le dossier source s'il devient 100 % vide)
                    if (pruneEmpty)
                    {
                        try { emptyDirsRemoved = MirrorSafetyEngine.RemoveEmptyDirectoriesBottomUp(srcRootCopy, true); }
                        catch { }
                    }

                    dlg.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        isDeleting = false;
                        if (delOk > 0)
                        {
                            sourceHasBeenCleaned = true;
                            if (btnVerifyNow != null) btnVerifyNow.Content = isEn
                                ? "Verify Archive Integrity (Sealed SHA-256)"
                                : "Vérifier l'intégrité de l'archive (SHA-256 scellé)";
                        }
                        if (btnClose != null) btnClose.IsEnabled = true;
                        if (pnlSafeDel != null) pnlSafeDel.Visibility = Visibility.Collapsed;
                        WriteDeleteAuditBatch(auditItems, useDirect ? "SuppressionSourceGuideeDirecte" : "SuppressionSourceGuideeCorbeille", "Archivage");
                        if (activeArchHistory != null)
                        {
                            activeArchHistory.SourceCleaned = true;
                            activeArchHistory.SourceCleanedFiles = delOk;
                            activeArchHistory.SourceCleanedEmptyDirs = emptyDirsRemoved;
                            activeArchHistory.ReclaimedBytes = delBytes;
                            activeArchHistory.StatusLabel = isEn ? "Archived, Verified & Source Cleaned" : "Archivé, Vérifié & Source nettoyée";
                            try { ArchiveHistoryStore.Upsert(activeArchHistory, null); } catch { }
                        }
                        if (removedSet.Count > 0 && _activeNode != null)
                        {
                            ArchiveActionEngine.RemovePathsFromTree(GetRootOfNode(_activeNode), removedSet);
                            InvalidateAnalysisCaches();
                            UpdateSummaryBar(_activeNode);
                            UpdateActiveTab();
                        }
                        string doneTxt = isEn
                            ? ("Source cleanup finished.\n\n• Verified files removed from original folder: " + delOk.ToString("N0") + " (" + FormatSize(delBytes) + ")\n• Empty folders removed: " + emptyDirsRemoved.ToString("N0") + "\n• Errors: " + delErr + "\n\nYour verified archive remains intact at:\n" + dstRootCopy)
                            : ("Nettoyage sécurisé terminé.\n\n• Fichiers validés supprimés à la source : " + delOk.ToString("N0") + " (" + FormatSize(delBytes) + ")\n• Dossiers vides supprimés : " + emptyDirsRemoved.ToString("N0") + "\n• Erreurs : " + delErr + "\n\nVotre archive vérifiée reste intacte dans :\n" + dstRootCopy);
                        if (lblFoot != null) lblFoot.Text = isEn
                            ? (delOk.ToString("N0") + " file(s) & " + emptyDirsRemoved.ToString("N0") + " empty folder(s) safely removed.")
                            : (delOk.ToString("N0") + " fichier(s) et " + emptyDirsRemoved.ToString("N0") + " dossier(s) vide(s) supprimé(s).");
                        MessageBox.Show(doneTxt, winTitle, MessageBoxButton.OK, delErr > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
                    }));
                });
            };

            dlg.Closing += delegate { try { if (srcScanCts != null) srcScanCts.Cancel(); } catch { } if (copyJob != null) copyJob.Cancel(); if (verifyJob != null) verifyJob.Cancel(); copyTimer.Stop(); verTimer.Stop(); };
            goToStep(1);
            return dlg;
        }
    }
}
