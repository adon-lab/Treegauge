using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Microsoft.Win32;
using TreeGaugeCore;

namespace TreeGaugeWpf
{
    internal class AiDialogOptions
    {
        public string Tool { get; set; }
        public string CustomUrl { get; set; }
        public string LocalPath { get; set; }
        public string LocalName { get; set; }
        public string OutDir { get; set; }
        public bool Pseudonymize { get; set; }
    }

    internal sealed class DetectedCopilotClient
    {
        public string DisplayName { get; set; }
        public string LaunchTarget { get; set; }
        public string SourceKind { get; set; } // "Configured", "M365CopilotApp", "WindowsCopilotApp", "Shortcut", "Executable"
    }

    internal partial class AppController
    {
        internal static bool TestSafeAiHttpsUrl(string rawUrl)
        {
            if (string.IsNullOrWhiteSpace(rawUrl)) return false;
            Uri u;
            if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out u)) return false;
            if (!string.Equals(u.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrEmpty(u.UserInfo) || string.IsNullOrEmpty(u.Host)) return false;
            return true;
        }

        internal static bool TestSafeAiLocalTarget(string rawTarget)
        {
            if (string.IsNullOrWhiteSpace(rawTarget)) return false;
            string t = rawTarget.Trim();
            if (t.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase))
            {
                string id = t.Substring("shell:AppsFolder\\".Length);
                return id.Length >= 3 && id.Length <= 260 && id.IndexOfAny(new char[] { '"', ';', '|', '&', '`', '<', '>' }) < 0;
            }
            if (!File.Exists(t)) return false;
            string full;
            try { full = Path.GetFullPath(t); } catch { return false; }

            if (full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                string[] roots = new string[]
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs")
                };
                foreach (var r in roots)
                    if (!string.IsNullOrEmpty(r) && full.StartsWith(r.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }
            if (full.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                string[] lnkRoots = new string[]
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                    Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu)
                };
                foreach (var r in lnkRoots)
                    if (!string.IsNullOrEmpty(r) && full.StartsWith(r.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }
            return false;
        }

        private static string TryResolveAppxAumid(string packageFamilyName, string packagePrefix, string defaultAppId)
        {
            // 1. Recherche dans HKCU AppModel Repository\Families\<PFN> ou Packages\<prefix>*
            string matchedFullName = null;
            try
            {
                using (var famKey = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Families\" + packageFamilyName))
                {
                    if (famKey != null)
                    {
                        var names = famKey.GetSubKeyNames();
                        if (names != null && names.Length > 0) matchedFullName = names[0];
                    }
                }
            }
            catch { }

            if (string.IsNullOrEmpty(matchedFullName))
            {
                try
                {
                    using (var pkgRoot = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"))
                    {
                        if (pkgRoot != null)
                        {
                            foreach (string sub in pkgRoot.GetSubKeyNames())
                            {
                                if (sub.StartsWith(packagePrefix, StringComparison.OrdinalIgnoreCase)) { matchedFullName = sub; break; }
                            }
                        }
                    }
                }
                catch { }
            }

            if (string.IsNullOrEmpty(matchedFullName))
            {
                try
                {
                    using (var allUsers = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Appx\AppxAllUserStore\Applications"))
                    {
                        if (allUsers != null)
                        {
                            foreach (string sub in allUsers.GetSubKeyNames())
                            {
                                if (sub.StartsWith(packagePrefix, StringComparison.OrdinalIgnoreCase)) { matchedFullName = sub; break; }
                            }
                        }
                    }
                }
                catch { }
            }

            // 2. Fallback dossier %LOCALAPPDATA%\Packages\<PFN>
            bool pkgDirExists = false;
            try
            {
                string pDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", packageFamilyName);
                pkgDirExists = Directory.Exists(pDir);
            }
            catch { }

            if (string.IsNullOrEmpty(matchedFullName) && !pkgDirExists) return null;

            // 3. Extraction dynamique de l'AppId exact dans Windows.Launch si disponible
            if (!string.IsNullOrEmpty(matchedFullName))
            {
                try
                {
                    using (var launchKey = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Extensions\ContractId\Windows.Launch\PackageId\" + matchedFullName + @"\ActivatableClassId"))
                    {
                        if (launchKey != null)
                        {
                            foreach (string cls in launchKey.GetSubKeyNames())
                            {
                                using (var cKey = launchKey.OpenSubKey(cls))
                                {
                                    if (cKey == null) continue;
                                    string appId = Convert.ToString(cKey.GetValue("AppUserModelId") ?? "").Trim();
                                    if (!string.IsNullOrEmpty(appId) && appId.Contains("!")) return appId;
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            return packageFamilyName + "!" + defaultAppId;
        }

        private static string TryFindCopilotStartMenuShortcut()
        {
            string[] roots = new string[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
            };
            string bestFallback = null;
            foreach (var r in roots)
            {
                if (string.IsNullOrWhiteSpace(r) || !Directory.Exists(r)) continue;
                var dirs = new List<string> { r };
                try
                {
                    foreach (var sub in Directory.GetDirectories(r))
                    {
                        string dn = Path.GetFileName(sub) ?? "";
                        if (dn.IndexOf("Copilot", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            dn.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            dn.IndexOf("Edge", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            dn.IndexOf("Chrome", StringComparison.OrdinalIgnoreCase) >= 0)
                            dirs.Add(sub);
                    }
                }
                catch { }

                foreach (var d in dirs)
                {
                    try
                    {
                        foreach (var f in Directory.GetFiles(d, "*Copilot*.lnk"))
                        {
                            string fn = Path.GetFileNameWithoutExtension(f) ?? "";
                            if (fn.IndexOf("365", StringComparison.OrdinalIgnoreCase) >= 0) return f;
                            if (bestFallback == null) bestFallback = f;
                        }
                    }
                    catch { }
                }
            }
            return bestFallback;
        }

        private bool _copilotAutoDetectDone;
        private bool _copilotAutoDetectRunning;
        private DetectedCopilotClient _cachedAutoCopilot;

        internal void RefreshHubCopilotStatusLabel()
        {
            bool en = (_uiLanguage == "en");
            var eff = GetEffectiveCopilotClientFast();
            if (eff != null)
            {
                string disp = eff.DisplayName;
                if (eff.SourceKind == "M365CopilotApp")
                    disp = en ? "Microsoft 365 Copilot (Windows App)" : "Microsoft 365 Copilot (Application Windows)";
                else if (eff.SourceKind == "WindowsCopilotApp")
                    disp = en ? "Microsoft Copilot (Windows App)" : "Microsoft Copilot (Application Windows)";
                SetText("LblHubCopilotStatus", (en ? "🟢 Local Copilot: " : "🟢 Copilot local : ") + disp);
            }
            else
            {
                SetText("LblHubCopilotStatus", en ? "🌐 Copilot: Microsoft 365 Web (internal)" : "🌐 Copilot : Microsoft 365 Web interne");
            }
        }

        internal void TriggerAsyncCopilotStatusUpdate()
        {
            if (_copilotAutoDetectRunning) return;
            _copilotAutoDetectRunning = true;
            System.Threading.Tasks.Task.Run(delegate
            {
                DetectedCopilotClient detected = null;
                try { detected = DetectInstalledCopilotClient(true); } catch { }
                _cachedAutoCopilot = detected;
                _copilotAutoDetectDone = true;
                _copilotAutoDetectRunning = false;
                try
                {
                    if (MainWindow != null)
                    {
                        MainWindow.Dispatcher.BeginInvoke(new Action(delegate
                        {
                            RefreshHubCopilotStatusLabel();
                        }), System.Windows.Threading.DispatcherPriority.Background);
                    }
                }
                catch { }
            });
        }

        private DetectedCopilotClient GetEffectiveCopilotClientFast()
        {
            if (!string.IsNullOrWhiteSpace(_preferredAiLocalPath) && TestSafeAiLocalTarget(_preferredAiLocalPath))
            {
                string lbl = !string.IsNullOrWhiteSpace(_preferredAiLocalName)
                    ? _preferredAiLocalName
                    : (_preferredAiLocalPath.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase)
                        ? "Microsoft Copilot"
                        : Path.GetFileNameWithoutExtension(_preferredAiLocalPath));
                return new DetectedCopilotClient { DisplayName = lbl, LaunchTarget = _preferredAiLocalPath.Trim(), SourceKind = "Configured" };
            }
            return _cachedAutoCopilot;
        }

        internal DetectedCopilotClient DetectInstalledCopilotClient(bool ignoreConfigured)
        {
            bool isEn = (_uiLanguage == "en");

            // 1. Chemin configuré manuellement dans ⚙ Réglages
            if (!ignoreConfigured && !string.IsNullOrWhiteSpace(_preferredAiLocalPath) && TestSafeAiLocalTarget(_preferredAiLocalPath))
            {
                string lbl = !string.IsNullOrWhiteSpace(_preferredAiLocalName)
                    ? _preferredAiLocalName
                    : (_preferredAiLocalPath.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase)
                        ? "Microsoft Copilot"
                        : Path.GetFileNameWithoutExtension(_preferredAiLocalPath));
                return new DetectedCopilotClient { DisplayName = lbl, LaunchTarget = _preferredAiLocalPath.Trim(), SourceKind = "Configured" };
            }

            // 2. Application entreprise Microsoft 365 Copilot (Microsoft.MicrosoftOfficeHub_8wekyb3d8bbwe)
            string m365Aumid = TryResolveAppxAumid("Microsoft.MicrosoftOfficeHub_8wekyb3d8bbwe", "Microsoft.MicrosoftOfficeHub_", "Microsoft.MicrosoftOfficeHub");
            if (!string.IsNullOrEmpty(m365Aumid))
            {
                return new DetectedCopilotClient
                {
                    DisplayName = isEn ? "Microsoft 365 Copilot (Windows App)" : "Microsoft 365 Copilot (Application Windows)",
                    LaunchTarget = "shell:AppsFolder\\" + m365Aumid,
                    SourceKind = "M365CopilotApp"
                };
            }

            // 3. Application Windows Microsoft Copilot (Microsoft.Copilot_8wekyb3d8bbwe)
            string winCopAumid = TryResolveAppxAumid("Microsoft.Copilot_8wekyb3d8bbwe", "Microsoft.Copilot_", "App");
            if (!string.IsNullOrEmpty(winCopAumid))
            {
                return new DetectedCopilotClient
                {
                    DisplayName = isEn ? "Microsoft Copilot (Windows App)" : "Microsoft Copilot (Application Windows)",
                    LaunchTarget = "shell:AppsFolder\\" + winCopAumid,
                    SourceKind = "WindowsCopilotApp"
                };
            }

            // 4. Raccourci / PWA Microsoft Copilot dans le Menu Démarrer
            string lnk = TryFindCopilotStartMenuShortcut();
            if (!string.IsNullOrEmpty(lnk) && TestSafeAiLocalTarget(lnk))
            {
                return new DetectedCopilotClient
                {
                    DisplayName = Path.GetFileNameWithoutExtension(lnk) + (isEn ? " (Start Menu)" : " (Menu Démarrer)"),
                    LaunchTarget = lnk,
                    SourceKind = "Shortcut"
                };
            }

            // 5. Exécutable Win32 Microsoft Copilot standard (si présent)
            string[] exeCandidates = new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Microsoft Copilot", "Copilot.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft Copilot", "Copilot.exe")
            };
            foreach (var c in exeCandidates)
            {
                if (!string.IsNullOrEmpty(c) && File.Exists(c) && TestSafeAiLocalTarget(c))
                {
                    return new DetectedCopilotClient
                    {
                        DisplayName = "Microsoft Copilot (Desktop)",
                        LaunchTarget = c,
                        SourceKind = "Executable"
                    };
                }
            }

            return null;
        }

        internal AiDialogOptions ShowAiAssistantDialog(string title, string contextSummary, string[] fileNames)
        {
            Func<AiDialogOptions> getResult;
            var dlg = BuildAiAssistantDialogWindow(title, contextSummary, fileNames, out getResult);
            return dlg.ShowDialog() == true ? getResult() : null;
        }

        internal Window BuildAiAssistantDialogWindow(string title, string contextSummary, string[] fileNames, out Func<AiDialogOptions> getResult)
        {
            bool isEn = (_uiLanguage == "en");
            string bgApp = GetActiveThemeHex("BgApp", _isDarkTheme ? "#202020" : "#F3F5F9");
            string bgCard = GetActiveThemeHex("BgSurface", _isDarkTheme ? "#2B2B2B" : "#FFFFFF");
            string bdCard = GetActiveThemeHex("BorderStrong", _isDarkTheme ? "#4A4A4A" : "#CBD5E1");
            string fgPri = GetActiveThemeHex("FgPrimary", _isDarkTheme ? "#FFFFFF" : "#0F172A");
            string fgMut = GetActiveThemeHex("FgMuted", _isDarkTheme ? "#BDBDBD" : "#64748B");
            string bgInp = GetActiveThemeHex("BgInput", _isDarkTheme ? "#323232" : "#FFFFFF");
            string bgSec = GetActiveThemeHex("BgInput", _isDarkTheme ? "#323232" : "#FFFFFF");

            string bgWarn = GetActiveThemeHex("BgBtnDangerSoft", _isDarkTheme ? "#3A1E1E" : "#FEF2F2");
            string bdWarn = GetActiveThemeHex("BdBtnDangerSoft", _isDarkTheme ? "#DC2626" : "#FCA5A5");
            string fgWarnTitle = GetActiveThemeHex("FgBtnDangerSoft", _isDarkTheme ? "#FCA5A5" : "#991B1B");
            string fgWarnBody = GetActiveThemeHex("FgBtnDangerSoft", _isDarkTheme ? "#FECACA" : "#7F1D1D");

            var detectedCopilot = DetectInstalledCopilotClient(false);
            bool hasLocalAi = (detectedCopilot != null);
            string autoBadge = (detectedCopilot != null && detectedCopilot.SourceKind != "Configured")
                ? (isEn ? " [Auto-detected on this PC]" : " [Détecté automatiquement sur ce PC]")
                : (isEn ? " [Configured in Settings]" : " [Configuré dans Réglages]");
            string localAiLabel = hasLocalAi
                ? ((isEn ? "💻 Local Microsoft Copilot client: " : "💻 Client Microsoft Copilot local : ") + detectedCopilot.DisplayName + autoBadge)
                : (isEn ? "💻 Local Microsoft Copilot client (not detected on this PC — optional path in ⚙ Settings)" : "💻 Client Microsoft Copilot local (non détecté sur ce PC — chemin optionnel dans ⚙ Réglages)");

            string warnTitle = isEn
                ? "⚠️ Enterprise Copilot only — Verify AI results before any decision"
                : "⚠️ Microsoft 365 Copilot interne uniquement — Résultats IA à vérifier";
            string warnLine1 = isEn
                ? "100% local generation (no data uploaded by TreeGauge). Use strictly inside corporate Copilot."
                : "Génération 100 % locale (aucun envoi réseau). Usage réservé au Copilot d'entreprise ; relecture humaine obligatoire.";

            string xaml =
"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
"Title=\"" + XmlEsc(title) + "\" Width=\"680\" SizeToContent=\"Height\" WindowStartupLocation=\"CenterOwner\" ResizeMode=\"NoResize\" ShowInTaskbar=\"False\" Background=\"" + bgApp + "\" FontFamily=\"Segoe UI\">" +
"<StackPanel Margin=\"16\">" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,9\" Margin=\"0,0,0,10\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(title) + "\" FontSize=\"15\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\"/>" +
"<TextBlock Text=\"" + XmlEsc(contextSummary) + "\" FontSize=\"12\" Foreground=\"" + fgMut + "\" Margin=\"0,2,0,0\" TextWrapping=\"Wrap\"/>" +
"<TextBlock Text=\"" + XmlEsc(string.Join("  •  ", fileNames ?? new string[0])) + "\" FontSize=\"11\" Foreground=\"#2563EB\" Margin=\"0,3,0,0\" TextWrapping=\"Wrap\"/></StackPanel></Border>" +
"<Border x:Name=\"BrdAiDisclaimer\" Background=\"" + bgWarn + "\" BorderBrush=\"" + bdWarn + "\" BorderThickness=\"1.3\" CornerRadius=\"8\" Padding=\"11,8\" Margin=\"0,0,0,10\"><DockPanel>" +
"<Button x:Name=\"BtnAiDisclaimerDetails\" DockPanel.Dock=\"Right\" Content=\"" + XmlEsc(isEn ? "ℹ Full clause" : "ℹ Clause complète") + "\" Height=\"25\" Padding=\"9,0\" Margin=\"10,0,0,0\" FontSize=\"11\" VerticalAlignment=\"Center\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" Cursor=\"Hand\"/>" +
"<StackPanel><TextBlock Text=\"" + XmlEsc(warnTitle) + "\" FontSize=\"12\" FontWeight=\"Bold\" Foreground=\"" + fgWarnTitle + "\"/>" +
"<TextBlock Text=\"" + XmlEsc(warnLine1) + "\" FontSize=\"11\" Foreground=\"" + fgWarnBody + "\" TextWrapping=\"Wrap\" Margin=\"0,2,0,0\"/></StackPanel>" +
"</DockPanel></Border>" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,10\" Margin=\"0,0,0,10\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "Copilot launch mode:" : "Ouverture de Microsoft 365 Copilot :") + "\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,7\"/>" +
"<RadioButton x:Name=\"RbAiLocalApp\" GroupName=\"AiTool\" Content=\"" + XmlEsc(localAiLabel) + "\" Foreground=\"" + (hasLocalAi ? "#10B981" : fgMut) + "\" IsEnabled=\"" + (hasLocalAi ? "True" : "False") + "\" FontWeight=\"" + (hasLocalAi ? "SemiBold" : "Normal") + "\" Margin=\"0,0,0,5\"/>" +
"<RadioButton x:Name=\"RbAiCopilotWeb\" GroupName=\"AiTool\" Content=\"" + XmlEsc(isEn ? "🛡️ Microsoft 365 Copilot Web (internal enterprise)" : "🛡️ Microsoft 365 Copilot Web (interne entreprise)") + "\" Foreground=\"#10B981\" FontWeight=\"SemiBold\" Margin=\"0,0,0,5\"/>" +
"<RadioButton x:Name=\"RbAiNone\" GroupName=\"AiTool\" Foreground=\"" + fgPri + "\"><StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\"><Image Source=\"{StaticResource Win11ShellFolderImg}\" Width=\"14\" Height=\"14\" Margin=\"0,0,5,0\" RenderOptions.BitmapScalingMode=\"HighQuality\"/><TextBlock Text=\"" + XmlEsc(isEn ? "Export & copy prompt only" : "Exporter et copier le prompt uniquement") + "\" VerticalAlignment=\"Center\"/></StackPanel></RadioButton>" +
"<CheckBox x:Name=\"ChkAiPseudonymize\" IsChecked=\"False\" Foreground=\"#059669\" FontWeight=\"SemiBold\" Margin=\"0,9,0,0\" Content=\"" + XmlEsc(isEn ? "🛡️ Pseudonymize paths & names (DIR_001 / USER_001 — optional DLP)" : "🛡️ Pseudonymiser chemins & noms (DIR_001 / USER_001 — DLP optionnel)") + "\"/>" +
"</StackPanel></Border>" +
"<StackPanel Margin=\"0,0,0,10\"><TextBlock Text=\"" + XmlEsc(isEn ? "Export folder:" : "Dossier d'export :") + "\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,4\"/>" +
"<Grid><Grid.ColumnDefinitions><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"Auto\"/><ColumnDefinition Width=\"Auto\"/></Grid.ColumnDefinitions>" +
"<TextBox x:Name=\"TxtAiOutDir\" Grid.Column=\"0\" Height=\"28\" VerticalContentAlignment=\"Center\" Padding=\"8,3\" Margin=\"0,0,6,0\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\"/>" +
"<Button x:Name=\"BtnAiBrowse\" Grid.Column=\"1\" Content=\"" + XmlEsc(isEn ? "Browse..." : "Parcourir...") + "\" Height=\"28\" Padding=\"10,0\" Margin=\"0,0,5,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"/>" +
"<Button x:Name=\"BtnAiNewDir\" Grid.Column=\"2\" Height=\"28\" Padding=\"10,0\" Background=\"" + bgSec + "\" Foreground=\"#059669\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\"><StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\"><Image Source=\"{StaticResource Win11ShellFolderImg}\" Width=\"14\" Height=\"14\" Margin=\"0,0,5,0\" RenderOptions.BitmapScalingMode=\"HighQuality\"/><TextBlock Text=\"" + XmlEsc(isEn ? "+ New folder" : "+ Nouveau dossier") + "\" VerticalAlignment=\"Center\"/></StackPanel></Button>" +
"</Grid></StackPanel>" +
"<DockPanel><StackPanel Orientation=\"Horizontal\" DockPanel.Dock=\"Right\">" +
"<Button x:Name=\"BtnAiCancel\" Content=\"" + XmlEsc(isEn ? "Cancel" : "Annuler") + "\" Width=\"95\" Height=\"30\" Margin=\"0,0,8,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" IsCancel=\"True\"/>" +
"<Button x:Name=\"BtnAiOk\" Content=\"" + XmlEsc(isEn ? "✨ Export & Launch Copilot" : "✨ Exporter & ouvrir Copilot") + "\" Padding=\"14,0\" Height=\"30\" Background=\"#2563EB\" Foreground=\"#FFFFFF\" BorderBrush=\"#1D4ED8\" FontWeight=\"SemiBold\" IsDefault=\"True\"/></StackPanel>" +
"<TextBlock x:Name=\"LblAiErr\" Text=\"\" Foreground=\"#EF4444\" VerticalAlignment=\"Center\" TextWrapping=\"Wrap\"/></DockPanel>" +
"</StackPanel></Window>";

            var dlg = Program.LoadXamlWindow(xaml);
            ApplyUiFontScaleToWindow(dlg);
            if (MainWindow != null && MainWindow.IsVisible) dlg.Owner = MainWindow;
            dlg.SourceInitialized += delegate { try { IntPtr h = new WindowInteropHelper(dlg).Handle; if (h != IntPtr.Zero) ThemeHelper.SetTitleBarDarkMode(h, _isDarkTheme); } catch { } };

            var btnAiClause = dlg.FindName("BtnAiDisclaimerDetails") as Button;
            if (btnAiClause != null) btnAiClause.Click += delegate { ShowToolHelpDialog("AiRisk", dlg); };
            var rbCop = dlg.FindName("RbAiCopilotWeb") as RadioButton;
            var rbLoc = dlg.FindName("RbAiLocalApp") as RadioButton;
            var rbNon = dlg.FindName("RbAiNone") as RadioButton;
            var txtOut = dlg.FindName("TxtAiOutDir") as TextBox;
            var chkPseudo = dlg.FindName("ChkAiPseudonymize") as CheckBox;
            var btnBrw = dlg.FindName("BtnAiBrowse") as Button;
            var btnNewDir = dlg.FindName("BtnAiNewDir") as Button;
            var lblErr = dlg.FindName("LblAiErr") as TextBlock;
            var btnOk = dlg.FindName("BtnAiOk") as Button;

            if (chkPseudo != null && TreeGaugePolicy.ForceAiPseudonymize)
            {
                chkPseudo.IsChecked = true;
                chkPseudo.IsEnabled = false;
            }

            if (txtOut != null)
            {
                string defOut = !string.IsNullOrWhiteSpace(_globalExportDir)
                    ? _globalExportDir
                    : (!string.IsNullOrWhiteSpace(_lastAiExportDir) ? _lastAiExportDir : GetSafeDefaultExportDir());
                string dlpDefErr;
                if (!MirrorSafetyEngine.ValidateEnterpriseStorageDestination(defOut, isEn, out dlpDefErr))
                    defOut = GetSafeDefaultExportDir();
                txtOut.Text = defOut;
            }

            if (_preferredAiTool == "None" && rbNon != null) rbNon.IsChecked = true;
            else if (_preferredAiTool == "CopilotWeb" && rbCop != null) rbCop.IsChecked = true;
            else if (hasLocalAi && rbLoc != null) rbLoc.IsChecked = true;
            else if (rbCop != null) rbCop.IsChecked = true;

            if (btnBrw != null) btnBrw.Click += delegate
            {
                string picked = PickModernFolder(dlg, isEn ? "Select export folder" : "Sélectionner un dossier d'export", txtOut != null ? txtOut.Text : "");
                if (!string.IsNullOrWhiteSpace(picked) && txtOut != null) txtOut.Text = picked;
            };
            if (btnNewDir != null) btnNewDir.Click += delegate
            {
                string created = ShowCreateSubFolderDialog(dlg, txtOut != null ? txtOut.Text : "");
                if (!string.IsNullOrWhiteSpace(created) && txtOut != null) txtOut.Text = created;
            };

            AiDialogOptions res = null;
            if (btnOk != null) btnOk.Click += delegate
            {
                string tool = (rbLoc != null && rbLoc.IsChecked == true && hasLocalAi) ? "LocalAi"
                    : (rbNon != null && rbNon.IsChecked == true) ? "None" : "CopilotWeb";
                string outD = txtOut != null ? (txtOut.Text ?? "").Trim() : "";
                if (string.IsNullOrWhiteSpace(outD)) { if (lblErr != null) lblErr.Text = isEn ? "Choose an export folder." : "Choisissez un dossier d'export."; return; }
                string dlpOutErr;
                if (!MirrorSafetyEngine.ValidateEnterpriseStorageDestination(outD, isEn, out dlpOutErr))
                {
                    if (lblErr != null) lblErr.Text = dlpOutErr;
                    return;
                }

                _preferredAiTool = tool;
                _lastAiExportDir = outD;
                SaveUserPreferences();
                bool pseudo = TreeGaugePolicy.ForceAiPseudonymize || (chkPseudo != null && chkPseudo.IsChecked == true);
                res = new AiDialogOptions
                {
                    Tool = tool,
                    CustomUrl = "",
                    LocalPath = (tool == "LocalAi" && detectedCopilot != null) ? detectedCopilot.LaunchTarget : "",
                    LocalName = (tool == "LocalAi" && detectedCopilot != null) ? detectedCopilot.DisplayName : "",
                    OutDir = outD,
                    Pseudonymize = pseudo
                };
                dlg.DialogResult = true; dlg.Close();
            };

            getResult = delegate { return res; };
            return dlg;
        }

        private void CompleteAiWorkflow(AiDialogOptions opts, string outDir, string promptBody, string title)
        {
            try { Clipboard.SetText(promptBody); } catch { }
            ShellHelper.OpenInExplorer(outDir, true);
            if (opts.Tool == "LocalAi")
            {
                string target = !string.IsNullOrWhiteSpace(opts.LocalPath) ? opts.LocalPath : _preferredAiLocalPath;
                if (TestSafeAiLocalTarget(target))
                {
                    try { Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true }); } catch { }
                }
            }
            else if (opts.Tool == "CopilotWeb" || opts.Tool == "Copilot")
            {
                const string copilotUrl = "https://m365.cloud.microsoft/chat";
                try { Process.Start(new ProcessStartInfo { FileName = copilotUrl, UseShellExecute = true }); } catch { }
            }
            string riskNote = "\n\nℹ️ Rappel : vérifiez toujours les chiffres et recommandations produits par Microsoft 365 Copilot avant toute décision.";
            SetStatus("Pack Copilot exporté dans : " + outDir + " (prompt copié dans le presse-papiers).");
            MessageBox.Show("Pack Microsoft 365 Copilot généré avec succès dans :\n" + outDir + "\n\nLe prompt a été copié dans votre presse-papiers (Ctrl+V dans Microsoft 365 Copilot + joignez les fichiers CSV)." + riskNote, title, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        internal bool GetHubUseAccessDateMode()
        {
            return IsChecked("RbHubInactAccess");
        }

        private string GetHubDateCriterionLabel()
        {
            bool useAcc = GetHubUseAccessDateMode();
            return (_uiLanguage == "en")
                ? (useAcc ? "Last accessed (no access)" : "Last modified (no modification)")
                : (useAcc ? "Sans accès (date de dernier accès)" : "Sans modification (date de dernière modification)");
        }

        private void SyncCostCriterionFromHub(bool useAccess)
        {
            var rbAcc = Ctrl<RadioButton>("RbCostAccess");
            var rbMod = Ctrl<RadioButton>("RbCostModif");
            if (useAccess && rbAcc != null && rbAcc.IsChecked != true) rbAcc.IsChecked = true;
            else if (!useAccess && rbMod != null && rbMod.IsChecked != true) rbMod.IsChecked = true;
        }

        private bool _isSyncingHubHorizon;

        internal int GetHubArchiveHorizonMonths()
        {
            var cmb = Ctrl<ComboBox>("CmbHubArchiveHorizon");
            var sel = cmb != null ? cmb.SelectedItem as ComboBoxItem : null;
            if (sel != null && sel.Tag != null && int.TryParse(Convert.ToString(sel.Tag), out int m) && m >= 0)
                return m;
            int simM = GetCostSliderMonths();
            return simM < 0 ? 24 : simM;
        }

        internal static string FormatArchiveHorizonExplicit(int months, bool useAccess)
        {
            string crit = useAccess ? "sans accès" : "sans modification";
            if (months == 0)
                return "Archivage complet (100 % des fichiers, sans filtre d'âge)";
            if (months < 0)
                return "Aucun archivage (0 % archivé)";
            if (months < 12)
                return "> " + months + " mois (fichiers " + crit + " depuis plus de " + months + " mois)";
            int yrs = months / 12;
            int rem = months % 12;
            string dur = rem == 0
                ? (yrs == 1 ? "1 an (12 mois)" : (yrs + " ans (" + months + " mois)"))
                : ((yrs == 1 ? "1 an" : (yrs + " ans")) + " " + rem + " mois (" + months + " mois)");
            return "> " + dur + " (fichiers " + crit + " depuis plus de " + (rem == 0 ? (yrs == 1 ? "1 an" : (yrs + " ans")) : (months + " mois")) + ")";
        }

        private void SyncArchiveHorizonFromHub(int months)
        {
            if (_isSyncingHubHorizon) return;
            _isSyncingHubHorizon = true;
            try
            {
                var sld = Ctrl<Slider>("SldCostMonths");
                if (sld != null)
                {
                    _isUpdatingCostSlider = true;
                    try
                    {
                        sld.Value = GetCostSliderStepFromMonths(months);
                        SetText("LblCostSliderAge", FormatCostMonthsLabel(months));
                    }
                    finally { _isUpdatingCostSlider = false; }
                }
                var cmbArch = Ctrl<ComboBox>("CmbArchThreshold");
                if (cmbArch != null && months >= 12)
                {
                    int yrs = Math.Max(1, (int)Math.Round(months / 12.0));
                    for (int i = 0; i < cmbArch.Items.Count; i++)
                    {
                        var ci = cmbArch.Items[i] as ComboBoxItem;
                        if (ci != null && ci.Tag != null && int.TryParse(Convert.ToString(ci.Tag), out int y) && y == yrs)
                        {
                            cmbArch.SelectedIndex = i;
                            break;
                        }
                    }
                }
            }
            finally { _isSyncingHubHorizon = false; }
        }

        internal void ExportCostAiPack()
        {
            if (TreeGaugePolicy.IsAiDisabled)
            {
                MessageBox.Show("L'Assistant IA est désactivé par la stratégie centrale GPO (HKLM\\SOFTWARE\\Policies\\TreeGauge).", "TreeGauge 1.0.0 — Politique de sécurité", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (_activeNode == null) { MessageBox.Show("Lancez d'abord une analyse pour générer le rapport simplifié.", "TreeGauge 1.0.0", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            var node = _activeNode;
            var snap = CaptureReportUiSnapshot();
            bool hubUseAcc = snap.HubUseAccess;
            int simMonths = GetHubArchiveHorizonMonths();
            snap.CostMonths = simMonths;
            string horizonExplicit = FormatArchiveHorizonExplicit(simMonths, hubUseAcc);
            string critHubLbl = GetHubDateCriterionLabel();

            var opts = ShowAiAssistantDialog(
                _uiLanguage == "en" ? "Simplified Report (Word .docx)" : "Rapport simplifié (Word .docx)",
                (_uiLanguage == "en" ? "Folder: " : "Dossier : ") + node.FullPath + " (" + FormatSize(node.RawSize) + ")\n" + (_uiLanguage == "en" ? "Archiving horizon: " : "Échéance d'archivage : ") + horizonExplicit,
                new string[] { "01_Synthese_Simulation_Couts.csv", "02_Top_Dossiers_A_Archiver.csv", "03_Age_Fichiers.csv", "04_Synthese_Anomalies_Doublons.csv", "Prompt_Rapport_Simplifie_IA.txt" });
            if (opts == null) return;

            var pseudo = opts.Pseudonymize ? new AiPseudonymizer() : null;
            string packDir = Path.Combine(opts.OutDir, "TreeGauge_Rapport_Simplifie_IA_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            double rateFilerMonth = snap.RateFiler;
            double rateSpMonth = snap.RateSharePoint;
            double rateNetAppMonth = snap.RateNetApp;
            double rateArchMonth = snap.RateArchive;
            string ageLabel = FormatCostMonthsLabel(simMonths);

            RunTabComputeWithProgressAsync<string>(
                "ExportsIA",
                _uiLanguage == "en" ? "AI Report — Simplified (.docx)" : "Rapport IA — Simplifié (.docx)",
                "aicost|" + packDir,
                node.Name,
                true,
                node.TotalFilesCount,
                delegate(CancellationToken ct, Action<int, string> report)
                {
                    report(5, "Étape 1/5 — Calcul du profil d'ancienneté et des volumes archivables...");
                    ct.ThrowIfCancellationRequested();

                    string rootDisplay = pseudo != null ? pseudo.PseudonymizePath(node.FullPath, false) : node.FullPath;
                    Directory.CreateDirectory(packDir);
                    var utf8Bom = new UTF8Encoding(true);

                    var prof = CostEngine.BuildMonthlyProfile(node, hubUseAcc);
                    long totAlloc = prof.TotalBytes;
                    long coldB = simMonths < 0 ? 0L : (simMonths == 0 ? totAlloc : prof.ColdBytesByMonth[Math.Min(120, simMonths)]);
                    long hotB = Math.Max(0L, totAlloc - coldB);
                    double coldPct = totAlloc > 0 ? Math.Round((coldB / (double)totAlloc) * 100.0, 1) : 0.0;
                    double hotPct = Math.Round(100.0 - coldPct, 1);
                    double totGb = totAlloc / 1073741824.0, hotGb = hotB / 1073741824.0, coldGb = coldB / 1073741824.0;
                    double refFilerY = Math.Round(totGb * rateFilerMonth * 12.0, 2);

                    report(25, "Étape 2/5 — Génération de 01_Synthese_Simulation_Couts.csv (5 scénarios)...");
                    ct.ThrowIfCancellationRequested();

                    var simDefs = new Tuple<string, string, double, double, bool>[]
                    {
                        Tuple.Create("100 % Filer actuel (Référence)", FormatRateEur(rateFilerMonth) + " €", totGb * rateFilerMonth, 0.0, true),
                        Tuple.Create("Filer + Archive", FormatRateEur(rateFilerMonth) + " / " + FormatRateEur(rateArchMonth) + " €", hotGb * rateFilerMonth, coldGb * rateArchMonth, false),
                        Tuple.Create("SharePoint + Archive (Prioritaire)", FormatRateEur(rateSpMonth) + " / " + FormatRateEur(rateArchMonth) + " €", hotGb * rateSpMonth, coldGb * rateArchMonth, false),
                        Tuple.Create("NetApp + Archive (Données non compatibles SharePoint uniquement)", FormatRateEur(rateNetAppMonth) + " / " + FormatRateEur(rateArchMonth) + " €", hotGb * rateNetAppMonth, coldGb * rateArchMonth, false),
                        Tuple.Create("100 % Archive", FormatRateEur(rateArchMonth) + " €", 0.0, totGb * rateArchMonth, false)
                    };
                    var simRows = new List<Dictionary<string, string>>(simDefs.Length);
                    foreach (var sd in simDefs)
                    {
                        double actM = Math.Round(sd.Item3, 2), archM = Math.Round(sd.Item4, 2), totM = Math.Round(actM + archM, 2);
                        double actY = Math.Round(sd.Item3 * 12.0, 2), archY = Math.Round(sd.Item4 * 12.0, 2), totY = Math.Round(actY + archY, 2);
                        double tot3 = Math.Round(totY * 3.0, 2);
                        double savY = sd.Item5 ? 0.0 : Math.Round(refFilerY - totY, 2);
                        double sav3 = Math.Round(savY * 3.0, 2);
                        double savPct = (sd.Item5 || refFilerY <= 0.0001) ? 0.0 : Math.Round((savY / refFilerY) * 100.0, 1);
                        simRows.Add(new Dictionary<string, string>
                        {
                            {"EcheanceArchivage", horizonExplicit},
                            {"Scenario", sd.Item1},
                            {"TarifEurGoMois", sd.Item2},
                            {"PartActiveEurMois", string.Format("{0:N2} €", actM)},
                            {"PartArchiveEurMois", string.Format("{0:N2} €", archM)},
                            {"TotalEurMois", string.Format("{0:N2} €", totM)},
                            {"PartActiveEurAn", string.Format("{0:N2} €", actY)},
                            {"PartArchiveEurAn", string.Format("{0:N2} €", archY)},
                            {"TotalEurAn", string.Format("{0:N2} €", totY)},
                            {"Total3Ans", string.Format("{0:N2} €", tot3)},
                            {"EconomieVsFilerEurAn", string.Format("{0:N2} €", savY)},
                            {"EconomieVsFiler3Ans", string.Format("{0:N2} €", sav3)},
                            {"PctEconomieVsFiler", string.Format("{0:0.#} %", savPct)}
                        });
                    }
                    WriteCsvFileDirect(Path.Combine(packDir, "01_Synthese_Simulation_Couts.csv"), simRows,
                        new string[] { "EcheanceArchivage","Scenario","TarifEurGoMois","PartActiveEurMois","PartArchiveEurMois","TotalEurMois","PartActiveEurAn","PartArchiveEurAn","TotalEurAn","Total3Ans","EconomieVsFilerEurAn","EconomieVsFiler3Ans","PctEconomieVsFiler" }, ct);

                    report(45, "Étape 3/5 — Calcul des dossiers prioritaires à archiver (02_Top_Dossiers_A_Archiver.csv)...");
                    ct.ThrowIfCancellationRequested();

                    int thresholdYears = simMonths == 0 ? 0 : Math.Max(1, (int)Math.Round(simMonths / 12.0));
                    var archRep = ArchiveReportEngine.BuildReport(node, thresholdYears, hubUseAcc);
                    var dirRows = new List<Dictionary<string, string>>();
                    int rank = 0;
                    if (archRep != null && archRep.TopFolders != null && archRep.TopFolders.Count > 0)
                    {
                        int totDirs = archRep.TopFolders.Count;
                        foreach (var rec in archRep.TopFolders)
                        {
                            rank++;
                            if ((rank & 255) == 0) { ct.ThrowIfCancellationRequested(); report(45 + Math.Min(20, (int)((rank * 20L) / Math.Max(1, totDirs))), "Étape 3/5 — Export 02_Top_Dossiers_A_Archiver.csv (" + rank.ToString("N0") + " / " + totDirs.ToString("N0") + ")..."); }
                            string fullP = pseudo != null ? pseudo.PseudonymizePath(rec.Target, false) : rec.Target;
                            string leafName = Path.GetFileName((fullP ?? "").TrimEnd('\\', '/'));
                            if (string.IsNullOrWhiteSpace(leafName)) leafName = fullP;
                            double gb = rec.TotalSize / (1024.0 * 1024.0 * 1024.0);
                            double savMonth = Math.Max(0.0, gb * (rateFilerMonth - rateArchMonth));
                            double savYear = savMonth * 12.0;
                            dirRows.Add(new Dictionary<string, string>
                            {
                                {"Rang", rank.ToString()},
                                {"NomDossier", leafName},
                                {"CheminComplet", fullP},
                                {"VolumeArchivable", rec.SizeStr},
                                {"VolumeArchivableOctets", rec.TotalSize.ToString()},
                                {"PctArchivable", rec.PercentStr},
                                {"FichiersArchivables", rec.FileCount.ToString()},
                                {"EconomieMensuelleEstimee", string.Format("{0:N2} €/mois", savMonth)},
                                {"EconomieAnnuelleEstimee", string.Format("{0:N2} €/an", savYear)}
                            });
                        }
                    }
                    else
                    {
                        foreach (var d in node.SubFolders.OrderByDescending(s => s.RawSize))
                        {
                            rank++;
                            string dPath = pseudo != null ? pseudo.PseudonymizePath(d.FullPath, false) : d.FullPath;
                            string dName = pseudo != null ? Path.GetFileName(dPath.TrimEnd('\\', '/')) : d.Name;
                            dirRows.Add(new Dictionary<string, string>
                            {
                                {"Rang", rank.ToString()}, {"NomDossier", dName}, {"CheminComplet", dPath},
                                {"VolumeArchivable", FormatSize(d.RawSize)}, {"VolumeArchivableOctets", d.RawSize.ToString()},
                                {"PctArchivable", d.PercentOfParent + " %"}, {"FichiersArchivables", d.TotalFilesCount.ToString()},
                                {"EconomieMensuelleEstimee", "—"}, {"EconomieAnnuelleEstimee", "—"}
                            });
                        }
                    }
                    WriteCsvFileDirect(Path.Combine(packDir, "02_Top_Dossiers_A_Archiver.csv"), dirRows,
                        new string[] { "Rang","NomDossier","CheminComplet","VolumeArchivable","VolumeArchivableOctets","PctArchivable","FichiersArchivables","EconomieMensuelleEstimee","EconomieAnnuelleEstimee" }, ct);

                    report(72, "Étape 4/5 — Synthèse Âge des fichiers & Anomalies clés...");
                    ct.ThrowIfCancellationRequested();

                    var ths = snap.AgeThresholds;
                    var buckets = AgeEngine.ComputeBuckets(node, ths.Select(t => t.Days).ToArray(), ths.Select(t => t.Label).ToArray(), hubUseAcc);
                    long ageTot = buckets.Sum(b => b.TotalSize);
                    var ageRows = buckets.Select(b => new Dictionary<string, string>
                    {
                        {"TrancheAge", b.Label}, {"Fichiers", b.FileCount.ToString()}, {"Volume", FormatSize(b.TotalSize)}, {"VolumeOctets", b.TotalSize.ToString()},
                        {"Pct", (ageTot > 0 ? Math.Round((b.TotalSize / (double)ageTot) * 100.0, 1) : 0.0) + " %"}
                    });
                    WriteCsvFileDirect(Path.Combine(packDir, "03_Age_Fichiers.csv"), ageRows, new string[] { "TrancheAge","Fichiers","Volume","VolumeOctets","Pct" }, ct);

                    var anomRes = AnomaliesEngine.BuildAnomalies(node);
                    long dupWaste = 0L;
                    int dupGroupsCount = snap.DupGroups != null ? snap.DupGroups.Count : 0;
                    if (snap.DupGroups != null)
                        foreach (var g in snap.DupGroups) dupWaste += (g.FileSize * Math.Max(0, g.Entries.Count - 1));
                    var synthAnom = new List<Dictionary<string, string>>
                    {
                        new Dictionary<string, string> { {"EnjeuQualite", "Chemins longs (> 255 car. — risque blocage migration SharePoint/Windows)"}, {"Nombre", anomRes.LongPathCount.ToString()}, {"ImpactEstime", anomRes.LongPathCount > 0 ? "Élevé (blocage copie/synchro)" : "Aucun"} },
                        new Dictionary<string, string> { {"EnjeuQualite", "Fichiers temporaires / Office (~$, .tmp, .bak)"}, {"Nombre", anomRes.TempFileCount.ToString()}, {"ImpactEstime", "Nettoyage rapide sans risque métier"} },
                        new Dictionary<string, string> { {"EnjeuQualite", "Dossiers vides"}, {"Nombre", anomRes.EmptyFolderCount.ToString()}, {"ImpactEstime", "Encombrement de l'arborescence"} },
                        new Dictionary<string, string> { {"EnjeuQualite", "Fichiers vides (0 octet)"}, {"Nombre", anomRes.EmptyFileCount.ToString()}, {"ImpactEstime", "Résidus techniques à purger"} },
                        new Dictionary<string, string> { {"EnjeuQualite", "Groupes de doublons analysés"}, {"Nombre", dupGroupsCount.ToString()}, {"ImpactEstime", dupGroupsCount > 0 ? ("Espace récupérable : " + FormatSize(dupWaste)) : "Non analysés sur cette session"} }
                    };
                    WriteCsvFileDirect(Path.Combine(packDir, "04_Synthese_Anomalies_Doublons.csv"), synthAnom, new string[] { "EnjeuQualite","Nombre","ImpactEstime" }, ct);

                    if (pseudo != null)
                    {
                        var mapLines = new List<string> { "CodePseudonyme;ValeurReelle" };
                        foreach (var kv in pseudo.ExportMappings())
                            mapLines.Add(EscapeCsvField(kv.Key) + ";" + EscapeCsvField(kv.Value));
                        File.WriteAllLines(Path.Combine(packDir, "_LOCAL_Correspondance_CONFIDENTIEL_NE_PAS_ENVOYER.csv"), mapLines.ToArray(), utf8Bom);
                    }

                    report(92, "Étape 5/5 — Rédaction du prompt du rapport simplifié...");
                    ct.ThrowIfCancellationRequested();

                    string prompt =
                        "MISSION OBLIGATOIRE : GÉNÈRE DIRECTEMENT UN RAPPORT SIMPLIFIÉ AU FORMAT WORD (.docx) TÉLÉCHARGEABLE, clair, visuel, court (2 à 3 pages) et directement lisible par des utilisateurs non techniques.\n\n" +
                        "TON ET STYLE IMPÉRATIFS :\n" +
                        "- Sois TRÈS PÉDAGOGUE, simple et concret : mets immédiatement en avant les principaux messages de volume à archiver selon l'échéance sélectionnée et les économies associées.\n" +
                        "- NE RENTRE JAMAIS DANS LES DÉTAILS TECHNIQUES : aucun jargon informatique (ne parle pas de NTFS, SMB, API, protocole, cluster, octets ou script — parle simplement de « dossiers actifs du quotidien », « dossiers anciens à archiver », « archivage économique » et « économies par mois / par an »).\n" +
                        "- NE PAS inclure d'analyse par propriétaire ou par utilisateur.\n" +
                        "- Mise en page Word (.docx) soignée et aérée : encadrés colorés, tableaux lisibles et graphiques simples si possible.\n\n" +
                        "ÉCHÉANCE D'ARCHIVAGE SÉLECTIONNÉE (À PRÉCISER CLAIREMENT EN EN-TÊTE ET DANS CHAQUE TABLEAU) : " + horizonExplicit + ".\n" +
                        "PÉRIMÈTRE ANALYSÉ : " + rootDisplay + "\n" +
                        "CHIFFRES CLÉS :\n" +
                        "- Volume total occupé : " + FormatSize(node.RawSize) + " (" + node.TotalFilesCount.ToString("N0") + " fichiers dans " + node.TotalFoldersCount.ToString("N0") + " dossiers)\n" +
                        "- Critère retenu : " + critHubLbl + " | Échéance d'archivage sélectionnée : " + horizonExplicit + "\n" +
                        "- Données actives du quotidien : " + FormatSize(hotB) + " (" + hotPct + " %)\n" +
                        "- Volume à archiver à l'échéance sélectionnée (" + ageLabel + ") : " + FormatSize(coldB) + " (" + coldPct + " %)\n" +
                        "- Points de nettoyage identifiés : " + anomRes.Items.Count.ToString("N0") + " éléments (dont " + anomRes.LongPathCount.ToString("N0") + " noms/chemins trop longs)\n\n" +
                        "FICHIERS CSV JOINTS : 01_Synthese_Simulation_Couts.csv, 02_Top_Dossiers_A_Archiver.csv, 03_Age_Fichiers.csv, 04_Synthese_Anomalies_Doublons.csv.\n" +
                        (pseudo != null ? "NOTE CONFIDENTIALITÉ : Les noms de dossiers ont été pseudonymisés (DIR_001...). Conserve exactement ces codes.\n\n" : "\n") +
                        "RÈGLES DE STOCKAGE À EXPLIQUER SIMPLEMENT :\n" +
                        "- SharePoint Online (+ Archive) est la solution prioritaire pour les documents bureautiques et collaboratifs courants.\n" +
                        "- NetApp est réservé uniquement aux fichiers spécifiques incompatibles avec SharePoint.\n" +
                        "- L'archivage économique conserve exactement le même classement de dossiers pour retrouver facilement ses documents.\n\n" +
                        "STRUCTURE DU DOCUMENT WORD (.docx) :\n" +
                        "1. ENCADRÉ « L'ESSENTIEL EN UN COUP D'ŒIL » : les 4 messages clés en précisant clairement l'échéance sélectionnée (" + horizonExplicit + ") : volume total, volume à archiver (Go et %), économie annuelle associée et économie cumulée sur 3 ans.\n" +
                        "2. VOLUME À ARCHIVER & ÉCONOMIES ASSOCIÉES (01_Synthese_Simulation_Couts.csv) : tableau très lisible comparant les 5 scénarios (coût par mois, par an, sur 3 ans et % d'économie) + explication simple en 3 lignes du gain obtenu à l'échéance " + horizonExplicit + ".\n" +
                        "3. PRINCIPAUX DOSSIERS À ARCHIVER EN PRIORITÉ (02_Top_Dossiers_A_Archiver.csv) : Top 10 des dossiers représentant le plus gros volume à archiver et les économies annuelles associées.\n" +
                        "4. POINTS D'ATTENTION RAPIDES (03_Age_Fichiers.csv & 04_Synthese_Anomalies_Doublons.csv) : 3 puces simples sur l'ancienneté des fichiers et les nettoyages rapides (chemins trop longs, temporaires, doublons).\n" +
                        "5. PROCHAINES ÉTAPES SIMPLES : 3 actions concrètes pour lancer l'archivage et concrétiser les économies.\n\n" +
                        "LIVRABLE FINAL : Génère directement le fichier Word (.docx) téléchargeable et prêt à être partagé (ne te contente pas d'un plan).";
                    File.WriteAllText(Path.Combine(packDir, "Prompt_Rapport_Simplifie_IA.txt"), prompt, utf8Bom);

                    report(100, "Rapport simplifié prêt !");
                    return prompt;
                },
                delegate(string prompt)
                {
                    CompleteAiWorkflow(opts, packDir, prompt, "TreeGauge 1.0.0 — Rapport simplifié");
                },
                null);
        }

        internal void ExportAnomaliesAiPack()
        {
            if (TreeGaugePolicy.IsAiDisabled)
            {
                MessageBox.Show("L'Assistant IA est désactivé par la stratégie centrale GPO (HKLM\\SOFTWARE\\Policies\\TreeGauge).", "TreeGauge 1.0.0 — Politique de sécurité", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (_activeNode == null) { MessageBox.Show("Lancez d'abord une analyse.", "TreeGauge 1.0.0", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            var node = _activeNode;
            var opts = ShowAiAssistantDialog("Assistant IA — Remédiation Anomalies", "Dossier : " + node.FullPath + " (" + FormatSize(node.RawSize) + ")", new string[] { "Anomalies.csv", "Prompt_Anomalies_IA.txt" });
            if (opts == null) return;

            var pseudo = opts.Pseudonymize ? new AiPseudonymizer() : null;
            string packDir = Path.Combine(opts.OutDir, "TreeGauge_Anomalies_IA_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            string anomKey = node.FullPath + "|" + node.TotalFilesCount + "|" + node.TotalFoldersCount + "|" + node.RawSize;
            var cachedRes = (_cachedAnomKey == anomKey) ? _cachedAnomResult : null;

            RunTabComputeAsync<Tuple<int, string>>(
                "ExportsIA",
                _uiLanguage == "en" ? "AI Pack — Anomalies" : "Pack IA — Anomalies",
                "aianom|" + packDir,
                node.Name,
                true,
                node.TotalFilesCount,
                delegate
                {
                    var res = cachedRes ?? AnomaliesEngine.BuildAnomalies(node);
                    var items = res != null ? res.Items : null;
                    if (items == null || items.Count == 0) return Tuple.Create(0, "");
                    string rootDisplay = pseudo != null ? pseudo.PseudonymizePath(node.FullPath, false) : node.FullPath;
                    Directory.CreateDirectory(packDir);
                    var utf8Bom = new UTF8Encoding(true);
                    using (var sw = new StreamWriter(Path.Combine(packDir, "Anomalies.csv"), false, utf8Bom, 65536))
                    {
                        sw.WriteLine("Categorie;Nom;Taille;Longueur;Modifie;Chemin");
                        for (int i = 0; i < items.Count; i++)
                        {
                            var a = items[i];
                            string aPath = pseudo != null ? pseudo.PseudonymizePath(a.FullPath, !a.IsDir) : a.FullPath;
                            string aName = pseudo != null ? Path.GetFileName(aPath) : a.Name;
                            sw.Write(EscapeCsvField(a.CategoryLabel)); sw.Write(';');
                            sw.Write(EscapeCsvField(aName)); sw.Write(';');
                            sw.Write(EscapeCsvField(a.SizeStr)); sw.Write(';');
                            sw.Write(a.PathLength); sw.Write(';');
                            sw.Write(EscapeCsvField(a.ModifStr)); sw.Write(';');
                            sw.WriteLine(EscapeCsvField(aPath));
                        }
                    }

                    if (pseudo != null)
                    {
                        using (var msw = new StreamWriter(Path.Combine(packDir, "_LOCAL_Correspondance_CONFIDENTIEL_NE_PAS_ENVOYER.csv"), false, utf8Bom, 65536))
                        {
                            msw.WriteLine("CodePseudonyme;ValeurReelle");
                            foreach (var kv in pseudo.ExportMappings())
                                msw.WriteLine(EscapeCsvField(kv.Key) + ";" + EscapeCsvField(kv.Value));
                        }
                    }

                    string prompt = "Tu es un ingénieur système Windows/SharePoint. Analyse l'intégralité du fichier Anomalies.csv joint (" + items.Count.ToString("N0") + " anomalies complètes sans troncature sur " + rootDisplay +
                        " — Dossiers vides : " + res.EmptyFolderCount.ToString("N0") +
                        ", Fichiers vides : " + res.EmptyFileCount.ToString("N0") +
                        ", Temporaires & Office : " + res.TempFileCount.ToString("N0") +
                        ", Chemins > 255 car. : " + res.LongPathCount.ToString("N0") +
                        ") et propose un plan de remédiation priorisé en citant les chemins exacts (chemins longs >255, fichiers temporaires, dossiers vides, fichiers 0 o).";
                    File.WriteAllText(Path.Combine(packDir, "Prompt_Anomalies_IA.txt"), prompt, utf8Bom);
                    return Tuple.Create(items.Count, prompt);
                },
                delegate(Tuple<int, string> res)
                {
                    if (res == null || res.Item1 == 0)
                    {
                        MessageBox.Show("Aucune anomalie détectée à exporter.", "TreeGauge 1.0.0", MessageBoxButton.OK, MessageBoxImage.Information);
                        return;
                    }
                    CompleteAiWorkflow(opts, packDir, res.Item2, "TreeGauge 1.0.0 — Assistant IA Anomalies");
                },
                null);
        }

        internal class ReportUiSnapshot
        {
            public List<AgeThresholdConfig> AgeThresholds;
            public bool AgeUseAccess;
            public bool HubUseAccess;
            public bool OwnerUseAccess;
            public string OwnerPersonMode;
            public int OwnerColdYears;
            public int CostMonths;
            public double RateFiler;
            public double RateSharePoint;
            public double RateNetApp;
            public double RateArchive;
            public int ArchYears;
            public string DetailsColorMode;
            public List<DuplicateGroup> DupGroups;
            public SnapshotDiffResult DiffResult;
        }

        internal ReportUiSnapshot CaptureReportUiSnapshot()
        {
            var cmbArch = Ctrl<ComboBox>("CmbArchThreshold");
            var selArchY = cmbArch != null ? cmbArch.SelectedItem as ComboBoxItem : null;
            int archYears = 2;
            if (selArchY != null && selArchY.Tag != null) int.TryParse(Convert.ToString(selArchY.Tag), out archYears);
            return new ReportUiSnapshot
            {
                AgeThresholds = GetConfiguredAgeThresholds(),
                AgeUseAccess = IsChecked("RbAgeAccess"),
                HubUseAccess = GetHubUseAccessDateMode(),
                OwnerUseAccess = GetOwnerUseAccessDateMode(),
                OwnerPersonMode = GetOwnerPersonMode(),
                OwnerColdYears = GetOwnerColdYears(),
                CostMonths = GetCostSliderMonths(),
                RateFiler = ParseDoubleSafe(GetTbText("TxtRateFiler"), 0.13),
                RateSharePoint = ParseDoubleSafe(GetTbText("TxtRateSharePoint"), 0.04),
                RateNetApp = ParseDoubleSafe(GetTbText("TxtRateNetApp"), 0.036),
                RateArchive = ParseDoubleSafe(GetTbText("TxtRateArchive"), 0.006),
                ArchYears = archYears,
                DetailsColorMode = _detailsColorMode,
                DupGroups = _dupAllGroups != null ? new List<DuplicateGroup>(_dupAllGroups) : null,
                DiffResult = _currentDiffResult
            };
        }

        private List<Dictionary<string, string>> BuildCostScenarioCsvRows(FolderNode node, ReportUiSnapshot snap)
        {
            var prof = CostEngine.BuildMonthlyProfile(node, snap.HubUseAccess);
            long totAlloc = prof.TotalBytes;
            int months = snap.CostMonths;
            long coldB = months < 0 ? 0L : (months == 0 ? totAlloc : prof.ColdBytesByMonth[Math.Min(120, months)]);
            long hotB = Math.Max(0L, totAlloc - coldB);
            double totGb = totAlloc / 1073741824.0, hotGb = hotB / 1073741824.0, coldGb = coldB / 1073741824.0;
            double refFilerY = Math.Round(totGb * snap.RateFiler * 12.0, 2);

            var simDefs = new Tuple<string, string, double, double, bool>[]
            {
                Tuple.Create("100 % Filer actuel (Référence)", FormatRateEur(snap.RateFiler) + " €", totGb * snap.RateFiler, 0.0, true),
                Tuple.Create("Filer + Archive", FormatRateEur(snap.RateFiler) + " / " + FormatRateEur(snap.RateArchive) + " €", hotGb * snap.RateFiler, coldGb * snap.RateArchive, false),
                Tuple.Create("SharePoint + Archive (Prioritaire)", FormatRateEur(snap.RateSharePoint) + " / " + FormatRateEur(snap.RateArchive) + " €", hotGb * snap.RateSharePoint, coldGb * snap.RateArchive, false),
                Tuple.Create("NetApp + Archive (Données non compatibles SharePoint uniquement)", FormatRateEur(snap.RateNetApp) + " / " + FormatRateEur(snap.RateArchive) + " €", hotGb * snap.RateNetApp, coldGb * snap.RateArchive, false),
                Tuple.Create("100 % Archive", FormatRateEur(snap.RateArchive) + " €", 0.0, totGb * snap.RateArchive, false)
            };
            var rows = new List<Dictionary<string, string>>();
            foreach (var sd in simDefs)
            {
                double actM = Math.Round(sd.Item3, 2), archM = Math.Round(sd.Item4, 2), totM = Math.Round(actM + archM, 2);
                double actY = Math.Round(sd.Item3 * 12.0, 2), archY = Math.Round(sd.Item4 * 12.0, 2), totY = Math.Round(actY + archY, 2);
                double savY = sd.Item5 ? 0.0 : Math.Round(refFilerY - totY, 2);
                double savPct = (sd.Item5 || refFilerY <= 0.0001) ? 0.0 : Math.Round((savY / refFilerY) * 100.0, 1);
                rows.Add(new Dictionary<string, string>
                {
                    {"Scenario", sd.Item1},
                    {"TarifEurGoMois", sd.Item2},
                    {"PartActiveEurAn", string.Format("{0:N2} €", actY)},
                    {"PartArchiveEurAn", string.Format("{0:N2} €", archY)},
                    {"TotalEurMois", string.Format("{0:N2} €", totM)},
                    {"TotalEurAn", string.Format("{0:N2} €", totY)},
                    {"GainVsFilerEurAn", sd.Item5 ? "Référence (0 %)" : string.Format("+{0:N2} € ({1:0.#} %)", savY, savPct)}
                });
            }
            return rows;
        }

        internal void ExportGlobalReportHtml()
        {
            if (_activeNode == null) { MessageBox.Show("Lancez d'abord une analyse.", "TreeGauge 1.0.0", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            bool autoSaved;
            string defaultFile = "TreeGauge_Rapport_Global_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".html";
            string targetFile = ResolveExportFilePath(defaultFile, "Rapport Web HTML dynamique (*.html)|*.html", out autoSaved);
            if (string.IsNullOrWhiteSpace(targetFile)) return;

            var node = _activeNode;
            var snap = CaptureReportUiSnapshot();
            bool openAfter = _openHtmlAfterExport;

            RunTabComputeAsync<string>(
                "ExportsIA",
                _uiLanguage == "en" ? "HTML Global Report" : "Rapport HTML Global",
                "html|" + targetFile,
                node.Name,
                true,
                node.TotalFilesCount,
                delegate
                {
                    string html = BuildGlobalReportHtmlContent(node, snap);
                    File.WriteAllText(targetFile, html, new UTF8Encoding(true));
                    return targetFile;
                },
                delegate(string savedFile)
                {
                    SetStatus("✅ Rapport HTML dynamique généré : " + savedFile);
                    if (openAfter)
                    {
                        try { Process.Start(new ProcessStartInfo { FileName = savedFile, UseShellExecute = true }); } catch { }
                    }
                },
                "✅ Rapport HTML dynamique généré : " + Path.GetFileName(targetFile));
        }

        internal string BuildGlobalReportHtmlContent(FolderNode node)
        {
            return BuildGlobalReportHtmlContent(node, CaptureReportUiSnapshot());
        }

        internal string BuildGlobalReportHtmlContent(FolderNode node, ReportUiSnapshot snap)
        {
            if (snap == null) snap = CaptureReportUiSnapshot();
            Func<string, string> enc = delegate(string s) { return WebUtility.HtmlEncode(s ?? ""); };
            string genDate = DateTime.Now.ToString("dd/MM/yyyy à HH:mm");
            string rootPathEsc = enc(node.FullPath);
            string ownerEsc = enc(node.Owner);
            string rawStr = FormatSize(node.RawSize);

            // 1. Synthèse & Top 25 Sous-dossiers
            var subItems = new List<Tuple<string, long, double, int>>();
            foreach (var s in node.SubFolders)
                subItems.Add(Tuple.Create(s.Name, s.RawSize, s.PercentOfParent, s.TotalFilesCount));
            if (!node.IsVirtualFilesNode && node.DirectFilesCount > 0)
            {
                double fPct = node.RawSize > 0 ? Math.Round(((double)node.DirectFilesRawSize / (double)node.RawSize) * 100.0, 1) : 0.0;
                subItems.Add(Tuple.Create("[" + node.DirectFilesCount + " Fichiers directs]", node.DirectFilesRawSize, fPct, node.DirectFilesCount));
            }
            var sbSubs = new StringBuilder();
            foreach (var it in subItems.OrderByDescending(x => x.Item2).Take(25))
            {
                int pctW = Math.Min(100, Math.Max(1, (int)Math.Round(it.Item3)));
                sbSubs.AppendLine("<tr><td><b>" + enc(it.Item1) + "</b></td><td data-val='" + it.Item2 + "'>" + FormatSize(it.Item2) + "</td><td data-val='" + it.Item4 + "'>" + it.Item4.ToString("N0") + "</td><td data-val='" + it.Item3.ToString(CultureInfo.InvariantCulture) + "'><div class='bar-wrap'><div class='bar-fill' style='width:" + pctW + "%'></div><span>" + it.Item3 + " %</span></div></td></tr>");
            }
            string subsHtml = sbSubs.Length > 0 ? sbSubs.ToString() : "<tr><td colspan='4' class='muted'>Aucun sous-dossier dans ce répertoire.</td></tr>";

            // 2. Détails (Top 300)
            var detRows = DetailsEngine.BuildRows(node, snap.DetailsColorMode);
            var sbDet = new StringBuilder();
            int detLim = Math.Min(300, detRows.Count);
            for (int i = 0; i < detLim; i++)
            {
                var r = detRows[i];
                sbDet.AppendLine("<tr><td>" + enc(r.DisplayName) + "</td><td>" + enc(r.Type) + "</td><td data-val='" + r.RawSize + "'>" + enc(r.SizeStr) + "</td><td data-val='" + r.PctVal.ToString(CultureInfo.InvariantCulture) + "'>" + enc(r.PctStr) + "</td><td>" + enc(r.ModifStr) + "</td><td>" + enc(r.AccessStr) + "</td></tr>");
            }
            string detHtml = sbDet.Length > 0 ? sbDet.ToString() : "<tr><td colspan='6' class='muted'>Aucun élément.</td></tr>";

            // 3. Extensions & Familles
            var extRows = ExtensionsEngine.BuildExtensionRows(node, false);
            var famRows = ExtensionsEngine.BuildExtensionRows(node, true);
            var sbExt = new StringBuilder();
            foreach (var e in extRows.Take(60))
                sbExt.AppendLine("<tr><td><b>" + enc(e.Label) + "</b></td><td data-val='" + e.Count + "'>" + e.Count.ToString("N0") + "</td><td data-val='" + e.RawSize + "'>" + enc(e.SizeStr) + "</td><td data-val='" + e.Percent.ToString(CultureInfo.InvariantCulture) + "'>" + enc(e.PctStr) + "</td></tr>");
            var sbFam = new StringBuilder();
            foreach (var f in famRows)
                sbFam.AppendLine("<tr><td><b>" + enc(f.Label) + "</b></td><td data-val='" + f.Count + "'>" + f.Count.ToString("N0") + "</td><td data-val='" + f.RawSize + "'>" + enc(f.SizeStr) + "</td><td data-val='" + f.Percent.ToString(CultureInfo.InvariantCulture) + "'>" + enc(f.PctStr) + "</td></tr>");

            // 4. Âge des fichiers (7 tranches)
            var thresholds = snap.AgeThresholds;
            bool useAgeAcc = snap.AgeUseAccess;
            var daysArr = thresholds.Select(t => t.Days).ToArray();
            var labelsArr = thresholds.Select(t => t.Label).ToArray();
            var ageBuckets = AgeEngine.ComputeBuckets(node, daysArr, labelsArr, useAgeAcc);
            long ageTotSize = ageBuckets.Sum(ab => ab.TotalSize);
            var sbAge = new StringBuilder();
            foreach (var ab in ageBuckets)
            {
                double apct = ageTotSize > 0 ? Math.Round(((double)ab.TotalSize / (double)ageTotSize) * 100.0, 1) : 0.0;
                int apW = Math.Min(100, Math.Max(0, (int)Math.Round(apct)));
                sbAge.AppendLine("<tr><td><b>" + enc(ab.Label) + "</b></td><td data-val='" + ab.FileCount + "'>" + ab.FileCount.ToString("N0") + "</td><td data-val='" + ab.TotalSize + "'>" + FormatSize(ab.TotalSize) + "</td><td data-val='" + apct.ToString(CultureInfo.InvariantCulture) + "'><div class='bar-wrap'><div class='bar-fill' style='width:" + apW + "%'></div><span>" + apct + " %</span></div></td></tr>");
            }
            string ageCritLbl = useAgeAcc ? "Dernier accès" : "Dernière modification";

            // 5. Top 100 fichiers
            var top100 = Top100Engine.BuildTopFiles(node, 100);
            var sbTop = new StringBuilder();
            foreach (var t in top100)
                sbTop.AppendLine("<tr><td data-val='" + t.Rank + "'>" + t.Rank + "</td><td><b>" + enc(t.Name) + "</b></td><td data-val='" + t.RawSize + "'>" + enc(t.SizeStr) + "</td><td>" + enc(t.ModifStr) + "</td><td class='path-cell'>" + enc(t.FullPath) + "</td></tr>");
            string topHtml = sbTop.Length > 0 ? sbTop.ToString() : "<tr><td colspan='5' class='muted'>Aucun fichier.</td></tr>";

            // 6. Propriétaires (Top 50 — 100 % des fichiers comptabilisés)
            var ownersRows = OwnersEngine.BuildOwnerQuotas(node, snap.OwnerColdYears, snap.OwnerPersonMode, snap.OwnerUseAccess);
            var sbOwn = new StringBuilder();
            foreach (var ow in ownersRows.Take(50))
                sbOwn.AppendLine("<tr><td><b>" + enc(ow.Owner) + "</b></td><td>" + enc(ow.LastEditorDisplay ?? "—") + "</td><td data-val='" + ow.FilesCount + "'>" + ow.FilesCount.ToString("N0") + "</td><td data-val='" + ow.RawSize + "'>" + enc(ow.SizeStr) + "</td><td data-val='" + ow.Percent.ToString(CultureInfo.InvariantCulture) + "'>" + enc(ow.PctStr) + "</td><td data-val='" + ow.ColdSize + "'>" + enc(ow.ColdSizeStr) + "</td><td data-val='" + ow.ColdPercent.ToString(CultureInfo.InvariantCulture) + "'>" + enc(ow.ColdPctStr) + "</td><td>" + enc(ow.OldestStr) + "</td></tr>");
            string ownHtml = sbOwn.Length > 0 ? sbOwn.ToString() : "<tr><td colspan='8' class='muted'>Aucun propriétaire détecté.</td></tr>";

            // 7. Historique
            var histEntries = SaveAndLoadHistory(node.FullPath, node.RawSize, node.AllocatedSize, false);
            var sbHist = new StringBuilder();
            foreach (var he in histEntries)
                sbHist.AppendLine("<tr><td>" + enc(he.Date) + "</td><td data-val='" + he.RawSize + "'>" + FormatSize(he.RawSize) + "</td></tr>");
            string histHtml = sbHist.Length > 0 ? sbHist.ToString() : "<tr><td colspan='2' class='muted'>Aucun historique enregistré pour ce dossier.</td></tr>";

            // 8. Simulation Coûts (5 scénarios en €/Go/mois + règle NetApp)
            int months = snap.CostMonths;
            double rFiler = snap.RateFiler;
            double rSp = snap.RateSharePoint;
            double rNetApp = snap.RateNetApp;
            double rArchive = snap.RateArchive;
            bool useCostAcc = snap.HubUseAccess;
            var prof = CostEngine.BuildMonthlyProfile(node, useCostAcc);
            long totAlloc = prof.TotalBytes;
            long coldB = months < 0 ? 0L : (months == 0 ? totAlloc : prof.ColdBytesByMonth[Math.Min(120, months)]);
            int coldC = months < 0 ? 0 : (months == 0 ? prof.TotalCount : prof.ColdCountByMonth[Math.Min(120, months)]);
            long hotB = Math.Max(0L, totAlloc - coldB);
            int hotC = Math.Max(0, prof.TotalCount - coldC);
            double coldPct = totAlloc > 0 ? Math.Round((coldB / (double)totAlloc) * 100.0, 1) : 0.0;
            double hotPct = Math.Round(100.0 - coldPct, 1);
            string costAgeLbl = FormatCostMonthsLabel(months);
            string costCritTxt = months < 0 ? "Aucun archivage (100 % actif)" : months == 0 ? "Toutes les données archivées (100 %)" : (useCostAcc ? ("Sans accès " + costAgeLbl) : ("Sans modification " + costAgeLbl));
            double totGb = totAlloc / 1073741824.0, hotGb = hotB / 1073741824.0, coldGb = coldB / 1073741824.0;
            double refFilerY = Math.Round(totGb * rFiler * 12.0, 2);

            var sbCost = new StringBuilder();
            var simDefs = new Tuple<string, string, double, double, bool>[]
            {
                Tuple.Create("100 % Filer actuel (Référence)", FormatRateEur(rFiler) + " €", totGb * rFiler, 0.0, true),
                Tuple.Create("Filer + Archive", FormatRateEur(rFiler) + " / " + FormatRateEur(rArchive) + " €", hotGb * rFiler, coldGb * rArchive, false),
                Tuple.Create("SharePoint + Archive (Prioritaire)", FormatRateEur(rSp) + " / " + FormatRateEur(rArchive) + " €", hotGb * rSp, coldGb * rArchive, false),
                Tuple.Create("NetApp + Archive (Données non compatibles SharePoint uniquement)", FormatRateEur(rNetApp) + " / " + FormatRateEur(rArchive) + " €", hotGb * rNetApp, coldGb * rArchive, false),
                Tuple.Create("100 % Archive", FormatRateEur(rArchive) + " €", 0.0, totGb * rArchive, false)
            };
            foreach (var sd in simDefs)
            {
                double actM = Math.Round(sd.Item3, 2), archM = Math.Round(sd.Item4, 2), totM = Math.Round(actM + archM, 2);
                double actY = Math.Round(sd.Item3 * 12.0, 2), archY = Math.Round(sd.Item4 * 12.0, 2), totY = Math.Round(actY + archY, 2);
                double savY = sd.Item5 ? 0.0 : Math.Round(refFilerY - totY, 2);
                double savPct = (sd.Item5 || refFilerY <= 0.0001) ? 0.0 : Math.Round((savY / refFilerY) * 100.0, 1);
                double sav3 = Math.Round(savY * 3.0, 2);
                string gainCell = sd.Item5 ? "Référence (0 %)" : string.Format("+{0:N2} € ({1:0.#} %)", savY, savPct);
                string gain3Cell = sd.Item5 ? "—" : string.Format("+{0:N2} €", sav3);
                sbCost.AppendLine("<tr><td><b>" + enc(sd.Item1) + "</b></td><td>" + enc(sd.Item2) + "</td><td data-val='" + actY.ToString(CultureInfo.InvariantCulture) + "'>" + string.Format("{0:N2} €", actY) + "</td><td data-val='" + archY.ToString(CultureInfo.InvariantCulture) + "'>" + string.Format("{0:N2} €", archY) + "</td><td data-val='" + totM.ToString(CultureInfo.InvariantCulture) + "'>" + string.Format("{0:N2} €", totM) + "</td><td data-val='" + totY.ToString(CultureInfo.InvariantCulture) + "'><b>" + string.Format("{0:N2} €", totY) + "</b></td><td data-val='" + savY.ToString(CultureInfo.InvariantCulture) + "' class='gain'>" + enc(gainCell) + "</td><td data-val='" + sav3.ToString(CultureInfo.InvariantCulture) + "' class='gain'>" + enc(gain3Cell) + "</td></tr>");
            }

            // 9. Anomalies
            var anomRes = AnomaliesEngine.BuildAnomalies(node);
            var sbAnom = new StringBuilder();
            int anomLim = Math.Min(250, anomRes.Items.Count);
            for (int i = 0; i < anomLim; i++)
            {
                var a = anomRes.Items[i];
                sbAnom.AppendLine("<tr><td>" + enc(a.CategoryLabel) + "</td><td><b>" + enc(a.Name) + "</b></td><td data-val='" + a.RawSize + "'>" + enc(a.SizeStr) + "</td><td data-val='" + a.PathLength + "'>" + a.PathLength + "</td><td>" + enc(a.ModifStr) + "</td><td class='path-cell'>" + enc(a.FullPath) + "</td></tr>");
            }
            string anomHtml = sbAnom.Length > 0 ? sbAnom.ToString() : "<tr><td colspan='6' class='muted'>Aucune anomalie détectée.</td></tr>";

            // 10. Doublons
            var sbDup = new StringBuilder();
            string dupSummary = "Aucune recherche de doublons lancée dans cette session.";
            if (snap.DupGroups != null && snap.DupGroups.Count > 0)
            {
                int dupTotalFiles = 0; long dupWaste = 0L;
                foreach (var g in snap.DupGroups) { dupTotalFiles += g.Entries.Count; dupWaste += (g.FileSize * Math.Max(0, g.Entries.Count - 1)); }
                dupSummary = snap.DupGroups.Count + " groupes de doublons (" + dupTotalFiles + " fichiers — espace récupérable estimé : " + FormatSize(dupWaste) + ")";
                foreach (var g in snap.DupGroups.Take(120))
                {
                    string pathsList = string.Join("<br/>", g.Entries.Select(e => enc(e.FullPath)).ToArray());
                    sbDup.AppendLine("<tr><td><b>" + enc(g.Name) + "</b></td><td data-val='" + g.Entries.Count + "'>" + g.Entries.Count + "</td><td data-val='" + g.FileSize + "'>" + FormatSize(g.FileSize) + "</td><td data-val='" + g.TotalSize + "'>" + FormatSize(g.TotalSize) + "</td><td class='path-cell'>" + pathsList + "</td></tr>");
                }
            }
            string dupHtml = sbDup.Length > 0 ? sbDup.ToString() : "<tr><td colspan='5' class='muted'>" + enc(dupSummary) + "</td></tr>";

            // 11. Archivage
            int archYears = snap.ArchYears;
            var archRep = ArchiveReportEngine.BuildReport(node, archYears, useCostAcc);
            double archPct = archRep.TotalRawSize > 0 ? Math.Round(((double)archRep.InactiveRawSize / (double)archRep.TotalRawSize) * 100.0, 1) : 0.0;
            var sbArchF = new StringBuilder();
            foreach (var af in archRep.TopFolders)
                sbArchF.AppendLine("<tr><td class='path-cell'>" + enc(af.Target) + "</td><td data-val='" + af.FileCount + "'>" + af.FileCount.ToString("N0") + "</td><td data-val='" + af.TotalSize + "'>" + enc(af.SizeStr) + "</td><td data-val='" + af.PercentOfInactive.ToString(CultureInfo.InvariantCulture) + "'>" + enc(af.PercentStr) + "</td></tr>");
            var sbArchE = new StringBuilder();
            foreach (var ae in archRep.TopExtensions)
                sbArchE.AppendLine("<tr><td><b>" + enc(ae.Target) + "</b></td><td data-val='" + ae.FileCount + "'>" + ae.FileCount.ToString("N0") + "</td><td data-val='" + ae.TotalSize + "'>" + enc(ae.SizeStr) + "</td><td data-val='" + ae.PercentOfInactive.ToString(CultureInfo.InvariantCulture) + "'>" + enc(ae.PercentStr) + "</td></tr>");

            // 12. Comparaison
            var sbDiff = new StringBuilder();
            string diffSummary = "Aucune comparaison de snapshots effectuée dans cette session.";
            if (snap.DiffResult != null)
            {
                var dr = snap.DiffResult;
                string netSign = dr.NetDeltaBytes > 0 ? "+" : (dr.NetDeltaBytes < 0 ? "-" : "");
                diffSummary = "Variation nette : " + netSign + FormatSize(Math.Abs(dr.NetDeltaBytes)) + " | Ajoutés : +" + FormatSize(dr.AddedBytes) + " (" + dr.AddedCount + " fich.) | Supprimés : -" + FormatSize(dr.RemovedBytes) + " (" + dr.RemovedCount + " fich.) | Modifiés : " + dr.ModifiedCount + " fich.";
                foreach (var row in dr.FolderRows.Where(r => r.StatusCode != "Unchanged").Take(120))
                    sbDiff.AppendLine("<tr><td><b>" + enc(row.StatusLabel) + "</b></td><td class='path-cell'>" + enc(row.DisplayPath) + "</td><td data-val='" + row.SizeA + "'>" + enc(row.SizeAStr) + "</td><td data-val='" + row.SizeB + "'>" + enc(row.SizeBStr) + "</td><td data-val='" + row.DeltaRawSize + "'><b>" + enc(row.DeltaStr) + "</b></td><td data-val='" + row.DeltaPct.ToString(CultureInfo.InvariantCulture) + "'>" + enc(row.DeltaPctStr) + "</td></tr>");
            }
            string diffHtml = sbDiff.Length > 0 ? sbDiff.ToString() : "<tr><td colspan='6' class='muted'>" + enc(diffSummary) + "</td></tr>";

            string initThemeAttr = _isDarkTheme ? " data-theme=\"dark\"" : "";
            var sb = new StringBuilder(32768);
            sb.AppendLine("<!DOCTYPE html>");
            sb.AppendLine("<html lang=\"fr\"" + initThemeAttr + ">");
            sb.AppendLine("<head>");
            sb.AppendLine("<meta charset=\"UTF-8\">");
            sb.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1.0\">");
            sb.AppendLine("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; img-src data:; base-uri 'none'; form-action 'none';\"/>");
            sb.AppendLine("<title>TreeGauge 1.0.0 — Rapport Global Dynamique</title>");
            sb.AppendLine(@"<style>
  :root {
    --bg: #F3F5F9; --surface: #FFFFFF; --header: #F8FAFC; --border: #E2E8F0;
    --fg: #0F172A; --muted: #475569; --accent: #2563EB; --gain: #059669;
    --bar-bg: #E2E8F0; --bar-fill: #2563EB; --pill-bg: #EFF6FF; --pill-fg: #1E3A8A;
    --input-bg: #FFFFFF;
  }
  [data-theme=""dark""] {
    --bg: #202020; --surface: #2B2B2B; --header: #252525; --border: #3A3A3A;
    --fg: #FFFFFF; --muted: #BDBDBD; --accent: #60CDFF; --gain: #6CCB5F;
    --bar-bg: #3A3A3A; --bar-fill: #0078D4; --pill-bg: #1C2E40; --pill-fg: #60CDFF;
    --input-bg: #323232;
  }
  * { box-sizing: border-box; }
  body { font-family: 'Segoe UI Variable', 'Segoe UI', sans-serif; background: var(--bg); color: var(--fg); margin: 0; padding: 20px; }
  .wrap { max-width: 1360px; margin: auto; }
  .topbar { background: var(--surface); border: 1px solid var(--border); border-radius: 10px; padding: 16px 20px; margin-bottom: 14px; display: flex; justify-content: space-between; align-items: center; flex-wrap: wrap; gap: 12px; }
  .topbar h1 { margin: 0; font-size: 20px; }
  .topbar .sub { color: var(--muted); font-size: 13px; margin-top: 4px; word-break: break-all; }
  .actions { display: flex; align-items: center; flex-wrap: wrap; gap: 8px; }
  .actions input { background: var(--input-bg); color: var(--fg); border: 1px solid var(--border); border-radius: 6px; padding: 7px 11px; min-width: 220px; font-size: 12.5px; }
  .actions button { background: var(--header); color: var(--fg); border: 1px solid var(--border); border-radius: 6px; padding: 7px 12px; cursor: pointer; font-weight: 600; }
  .actions button:hover { border-color: var(--accent); }
  .kpis { display: grid; grid-template-columns: repeat(auto-fit, minmax(175px, 1fr)); gap: 10px; margin-bottom: 14px; }
  .kpi { background: var(--surface); border: 1px solid var(--border); border-top: 3px solid var(--accent); border-radius: 8px; padding: 12px 14px; }
  .kpi .lbl { font-size: 11.5px; color: var(--muted); font-weight: 600; }
  .kpi .val { font-size: 18px; font-weight: 700; margin-top: 4px; }
  .tabs { display: flex; flex-wrap: wrap; gap: 6px; margin-bottom: 12px; }
  .tab-btn { background: var(--surface); color: var(--muted); border: 1px solid var(--border); border-radius: 6px; padding: 8px 12px; cursor: pointer; font-weight: 600; font-size: 12.5px; }
  .tab-btn.active { background: var(--accent); color: #FFFFFF; border-color: var(--accent); }
  [data-theme=""dark""] .tab-btn.active { color: #111111; }
  .panel { display: none; background: var(--surface); border: 1px solid var(--border); border-radius: 10px; padding: 16px 18px; }
  .panel.active { display: block; }
  h2 { margin: 0 0 10px 0; font-size: 16px; }
  .banner { background: var(--pill-bg); color: var(--pill-fg); border: 1px solid var(--border); border-radius: 6px; padding: 10px 14px; margin-bottom: 12px; font-weight: 600; font-size: 13px; line-height: 1.5; }
  table { width: 100%; border-collapse: collapse; font-size: 12.5px; margin-bottom: 14px; }
  th, td { border-bottom: 1px solid var(--border); padding: 8px 10px; text-align: left; vertical-align: top; }
  th { background: var(--header); color: var(--muted); font-weight: 600; cursor: pointer; user-select: none; position: sticky; top: 0; }
  th:hover { color: var(--fg); }
  .path-cell { font-family: Consolas, monospace; font-size: 11.5px; word-break: break-all; }
  .muted { color: var(--muted); font-style: italic; text-align: center; padding: 16px; }
  .gain { color: var(--gain); font-weight: 700; }
  .bar-wrap { display: flex; align-items: center; gap: 8px; min-width: 140px; }
  .bar-fill { height: 10px; background: var(--bar-fill); border-radius: 4px; transition: width 0.25s ease; }
  .grid-2 { display: grid; grid-template-columns: 1fr 1fr; gap: 14px; }
  @media (max-width: 900px) { .grid-2 { grid-template-columns: 1fr; } }
  @media print { .tabs, .actions { display: none; } .panel { display: block !important; page-break-after: always; } }
</style>");
            sb.AppendLine("</head><body><div class=\"wrap\">");
            sb.AppendLine("<div class=\"topbar\"><div><h1>TreeGauge 1.0.0 — Rapport Global Dynamique</h1>");
            sb.AppendLine("<div class=\"sub\"><b>Dossier :</b> " + rootPathEsc + " &nbsp;|&nbsp; <b>Généré le :</b> " + enc(genDate) + " &nbsp;|&nbsp; <b>Propriétaire :</b> " + ownerEsc + "</div></div>");
            sb.AppendLine("<div class=\"actions\"><input id=\"qFilter\" type=\"search\" placeholder=\"🔎 Filtrer dynamiquement les lignes...\" oninput=\"filterRows(this.value)\"/><button onclick=\"toggleTheme()\">🌓 Thème</button><button onclick=\"window.print()\">🖨 Imprimer / PDF</button></div></div>");

            sb.AppendLine("<div class=\"kpis\">");
            sb.AppendLine("<div class=\"kpi\"><div class=\"lbl\">Taille réelle</div><div class=\"val\">" + enc(rawStr) + "</div></div>");
            sb.AppendLine("<div class=\"kpi\"><div class=\"lbl\">Fichiers</div><div class=\"val\">" + node.TotalFilesCount.ToString("N0") + "</div></div>");
            sb.AppendLine("<div class=\"kpi\"><div class=\"lbl\">Dossiers</div><div class=\"val\">" + node.TotalFoldersCount.ToString("N0") + "</div></div>");
            sb.AppendLine("<div class=\"kpi\"><div class=\"lbl\">Anomalies détectées</div><div class=\"val\">" + anomRes.Items.Count.ToString("N0") + "</div></div>");
            sb.AppendLine("<div class=\"kpi\"><div class=\"lbl\">Archivable (&gt; " + archYears + " an(s))</div><div class=\"val\">" + FormatSize(archRep.InactiveRawSize) + " (" + archPct + " %)</div></div>");
            sb.AppendLine("</div>");

            sb.AppendLine("<div class=\"tabs\">");
            sb.AppendLine("<button class=\"tab-btn active\" onclick=\"openTab('t-graph', this)\">📊 Sous-dossiers</button>");
            sb.AppendLine("<button class=\"tab-btn\" onclick=\"openTab('t-details', this)\">📋 Détails</button>");
            sb.AppendLine("<button class=\"tab-btn\" onclick=\"openTab('t-ext', this)\">🧩 Extensions</button>");
            sb.AppendLine("<button class=\"tab-btn\" onclick=\"openTab('t-age', this)\">⏳ Âge</button>");
            sb.AppendLine("<button class=\"tab-btn\" onclick=\"openTab('t-top100', this)\">🏆 Top 100</button>");
            sb.AppendLine("<button class=\"tab-btn\" onclick=\"openTab('t-owners', this)\">👤 Propriétaires</button>");
            sb.AppendLine("<button class=\"tab-btn\" onclick=\"openTab('t-hist', this)\">📈 Historique</button>");
            sb.AppendLine("<button class=\"tab-btn\" onclick=\"openTab('t-cost', this)\">💶 Simulation Coûts</button>");
            sb.AppendLine("<button class=\"tab-btn\" onclick=\"openTab('t-anom', this)\">⚠️ Anomalies</button>");
            sb.AppendLine("<button class=\"tab-btn\" onclick=\"openTab('t-dup', this)\">📑 Doublons</button>");
            sb.AppendLine("<button class=\"tab-btn\" onclick=\"openTab('t-arch', this)\">📦 Archivage</button>");
            sb.AppendLine("<button class=\"tab-btn\" onclick=\"openTab('t-diff', this)\">⚖️ Comparaison</button>");
            sb.AppendLine("</div>");

            sb.AppendLine("<div id=\"t-graph\" class=\"panel active\"><h2>Top 25 des sous-dossiers</h2><table><thead><tr><th onclick=\"sortTable(this,0)\">Dossier</th><th onclick=\"sortTable(this,1)\">Taille réelle</th><th onclick=\"sortTable(this,2)\">Fichiers</th><th onclick=\"sortTable(this,3)\">% du parent</th></tr></thead><tbody>" + subsHtml + "</tbody></table></div>");
            sb.AppendLine("<div id=\"t-details\" class=\"panel\"><h2>Détails du dossier actif (Top 300 sur " + detRows.Count + " éléments)</h2><table><thead><tr><th onclick=\"sortTable(this,0)\">Nom</th><th onclick=\"sortTable(this,1)\">Type</th><th onclick=\"sortTable(this,2)\">Taille</th><th onclick=\"sortTable(this,3)\">%</th><th onclick=\"sortTable(this,4)\">Modifié</th><th onclick=\"sortTable(this,5)\">Dernier accès</th></tr></thead><tbody>" + detHtml + "</tbody></table></div>");
            sb.AppendLine("<div id=\"t-ext\" class=\"panel\"><h2>Répartition par grandes familles &amp; Top 60 extensions</h2><div class=\"grid-2\"><div><table><thead><tr><th onclick=\"sortTable(this,0)\">Famille</th><th onclick=\"sortTable(this,1)\">Fichiers</th><th onclick=\"sortTable(this,2)\">Taille</th><th onclick=\"sortTable(this,3)\">%</th></tr></thead><tbody>" + sbFam.ToString() + "</tbody></table></div><div><table><thead><tr><th onclick=\"sortTable(this,0)\">Extension</th><th onclick=\"sortTable(this,1)\">Fichiers</th><th onclick=\"sortTable(this,2)\">Taille</th><th onclick=\"sortTable(this,3)\">%</th></tr></thead><tbody>" + sbExt.ToString() + "</tbody></table></div></div></div>");
            sb.AppendLine("<div id=\"t-age\" class=\"panel\"><h2>Âge des fichiers (critère : " + enc(ageCritLbl) + ")</h2><table><thead><tr><th onclick=\"sortTable(this,0)\">Tranche d'âge</th><th onclick=\"sortTable(this,1)\">Fichiers</th><th onclick=\"sortTable(this,2)\">Volume</th><th onclick=\"sortTable(this,3)\">% du volume</th></tr></thead><tbody>" + sbAge.ToString() + "</tbody></table></div>");
            sb.AppendLine("<div id=\"t-top100\" class=\"panel\"><h2>Top 100 des fichiers les plus volumineux</h2><table><thead><tr><th onclick=\"sortTable(this,0)\">#</th><th onclick=\"sortTable(this,1)\">Fichier</th><th onclick=\"sortTable(this,2)\">Taille</th><th onclick=\"sortTable(this,3)\">Modifié</th><th onclick=\"sortTable(this,4)\">Chemin complet</th></tr></thead><tbody>" + topHtml + "</tbody></table></div>");
            string ownPeriodLabel = snap.OwnerColdYears == 0 ? "tous les fichiers" : ("inactif &gt; " + snap.OwnerColdYears + " an(s)");
            sb.AppendLine("<div id=\"t-owners\" class=\"panel\"><h2>Top 50 propriétaires / quotas (" + ownPeriodLabel + ")</h2><table><thead><tr><th onclick=\"sortTable(this,0)\">Propriétaire</th><th onclick=\"sortTable(this,1)\">Dernier enregistrement</th><th onclick=\"sortTable(this,2)\">Fichiers</th><th onclick=\"sortTable(this,3)\">Volume</th><th onclick=\"sortTable(this,4)\">% Total</th><th onclick=\"sortTable(this,5)\">Volume période</th><th onclick=\"sortTable(this,6)\">% Période</th><th onclick=\"sortTable(this,7)\">Plus ancien</th></tr></thead><tbody>" + ownHtml + "</tbody></table></div>");
            sb.AppendLine("<div id=\"t-hist\" class=\"panel\"><h2>Historique des analyses enregistrées</h2><table><thead><tr><th onclick=\"sortTable(this,0)\">Date</th><th onclick=\"sortTable(this,1)\">Taille réelle</th></tr></thead><tbody>" + histHtml + "</tbody></table></div>");
            sb.AppendLine("<div id=\"t-cost\" class=\"panel\"><h2>Simulation des Coûts de Stockage (5 scénarios — tarifs en €/Go/mois)</h2><div class=\"banner\">Scénario : " + enc(costCritTxt) + " — Tarif Azure Archive : " + enc(FormatRateEur(rArchive)) + " €/Go/mois<br/>Actif : " + FormatSize(hotB) + " (" + hotC.ToString("N0") + " fichiers, " + hotPct + " %) &nbsp;|&nbsp; Archivable : " + FormatSize(coldB) + " (" + coldC.ToString("N0") + " fichiers, " + coldPct + " %)<br/>ℹ️ Gouvernance : SharePoint Online est la cible prioritaire. La solution NetApp ne doit être utilisée que pour les données non compatibles avec l'usage de SharePoint.</div><table><thead><tr><th onclick=\"sortTable(this,0)\">Scénario</th><th onclick=\"sortTable(this,1)\">Tarif (€/Go/mois)</th><th onclick=\"sortTable(this,2)\">Actif / an</th><th onclick=\"sortTable(this,3)\">Archive / an</th><th onclick=\"sortTable(this,4)\">Total / mois</th><th onclick=\"sortTable(this,5)\">Total / an</th><th onclick=\"sortTable(this,6)\">Gain vs Filer / an</th><th onclick=\"sortTable(this,7)\">Gain sur 3 ans</th></tr></thead><tbody>" + sbCost.ToString() + "</tbody></table></div>");
            sb.AppendLine("<div id=\"t-anom\" class=\"panel\"><h2>Anomalies détectées (Top 250 sur " + anomRes.Items.Count + ")</h2><div class=\"banner\">Dossiers vides : " + anomRes.EmptyFolderCount + " &nbsp;|&nbsp; Fichiers vides : " + anomRes.EmptyFileCount + " &nbsp;|&nbsp; Temporaires &amp; Office : " + anomRes.TempFileCount + " &nbsp;|&nbsp; Chemins &gt; 255 car. : " + anomRes.LongPathCount + "</div><table><thead><tr><th onclick=\"sortTable(this,0)\">Catégorie</th><th onclick=\"sortTable(this,1)\">Nom</th><th onclick=\"sortTable(this,2)\">Taille</th><th onclick=\"sortTable(this,3)\">Long.</th><th onclick=\"sortTable(this,4)\">Modifié</th><th onclick=\"sortTable(this,5)\">Chemin complet</th></tr></thead><tbody>" + anomHtml + "</tbody></table></div>");
            sb.AppendLine("<div id=\"t-dup\" class=\"panel\"><h2>Doublons (Top 120 groupes)</h2><div class=\"banner\">" + enc(dupSummary) + "</div><table><thead><tr><th onclick=\"sortTable(this,0)\">Fichier</th><th onclick=\"sortTable(this,1)\">Exemplaires</th><th onclick=\"sortTable(this,2)\">Taille unitaire</th><th onclick=\"sortTable(this,3)\">Volume total</th><th onclick=\"sortTable(this,4)\">Emplacements</th></tr></thead><tbody>" + dupHtml + "</tbody></table></div>");
            sb.AppendLine("<div id=\"t-arch\" class=\"panel\"><h2>Rapport exécutif &amp; Recommandations d'archivage (seuil &gt; " + archYears + " an(s))</h2><div class=\"banner\">&lt; 1 an : " + FormatSize(archRep.SizeUnder1Y) + " &nbsp;|&nbsp; 1-2 ans : " + FormatSize(archRep.Size1To2Y) + " &nbsp;|&nbsp; 2-5 ans : " + FormatSize(archRep.Size2To5Y) + " &nbsp;|&nbsp; &gt; 5 ans : " + FormatSize(archRep.SizeOver5Y) + "</div><div class=\"grid-2\"><div><h3>Top 25 dossiers à archiver</h3><table><thead><tr><th onclick=\"sortTable(this,0)\">Dossier</th><th onclick=\"sortTable(this,1)\">Fichiers</th><th onclick=\"sortTable(this,2)\">Volume</th><th onclick=\"sortTable(this,3)\">%</th></tr></thead><tbody>" + sbArchF.ToString() + "</tbody></table></div><div><h3>Top 25 extensions à archiver</h3><table><thead><tr><th onclick=\"sortTable(this,0)\">Extension</th><th onclick=\"sortTable(this,1)\">Fichiers</th><th onclick=\"sortTable(this,2)\">Volume</th><th onclick=\"sortTable(this,3)\">%</th></tr></thead><tbody>" + sbArchE.ToString() + "</tbody></table></div></div></div>");
            sb.AppendLine("<div id=\"t-diff\" class=\"panel\"><h2>Comparaison de Scans (Snapshot Diff)</h2><div class=\"banner\">" + enc(diffSummary) + "</div><table><thead><tr><th onclick=\"sortTable(this,0)\">État</th><th onclick=\"sortTable(this,1)\">Dossier (relatif)</th><th onclick=\"sortTable(this,2)\">Taille A</th><th onclick=\"sortTable(this,3)\">Taille B</th><th onclick=\"sortTable(this,4)\">Delta</th><th onclick=\"sortTable(this,5)\">% Var.</th></tr></thead><tbody>" + diffHtml + "</tbody></table></div>");

            sb.AppendLine("<footer style=\"margin-top:18px;padding-top:10px;border-top:1px solid var(--border);font-size:11.5px;color:var(--muted);text-align:center;line-height:1.6;\"><div><b>&copy; 2026 Arnaud Donne. Tous droits réservés.</b></div><div>Logiciel conçu et développé avec l'assistance de technologies d'intelligence artificielle. Toute reproduction, modification ou redistribution non autorisée de ce logiciel ou de ses composants est interdite.</div></footer>");
            sb.AppendLine(@"</div>
<script>
var sortDirs = {};
function openTab(id, btn) {
  document.querySelectorAll('.panel').forEach(function(p){ p.classList.remove('active'); });
  document.querySelectorAll('.tab-btn').forEach(function(b){ b.classList.remove('active'); });
  var el = document.getElementById(id); if (el) el.classList.add('active');
  if (btn) btn.classList.add('active');
  filterRows(document.getElementById('qFilter').value);
}
function toggleTheme() {
  var h = document.documentElement;
  if (h.getAttribute('data-theme') === 'dark') h.removeAttribute('data-theme');
  else h.setAttribute('data-theme', 'dark');
}
function filterRows(q) {
  var needle = (q || '').toLowerCase().trim();
  var activePanel = document.querySelector('.panel.active');
  if (!activePanel) return;
  activePanel.querySelectorAll('tbody tr').forEach(function(tr){
    if (tr.querySelector('.muted')) return;
    var txt = tr.innerText.toLowerCase();
    tr.style.display = (!needle || txt.indexOf(needle) !== -1) ? '' : 'none';
  });
}
function sortTable(th, colIdx) {
  var tbl = th.closest('table');
  var tbody = tbl.querySelector('tbody');
  var rows = Array.from(tbody.querySelectorAll('tr')).filter(function(r){ return !r.querySelector('.muted'); });
  if (rows.length < 2) return;
  var key = (tbl.closest('.panel').id || '') + '_' + colIdx;
  var asc = !(sortDirs[key]);
  sortDirs[key] = asc;
  rows.sort(function(a, b) {
    var ca = a.children[colIdx], cb = b.children[colIdx];
    var va = ca ? (ca.getAttribute('data-val') !== null ? parseFloat(ca.getAttribute('data-val')) : ca.innerText.trim().toLowerCase()) : '';
    var vb = cb ? (cb.getAttribute('data-val') !== null ? parseFloat(cb.getAttribute('data-val')) : cb.innerText.trim().toLowerCase()) : '';
    if (typeof va === 'number' && typeof vb === 'number' && !isNaN(va) && !isNaN(vb)) return asc ? (va - vb) : (vb - va);
    if (va < vb) return asc ? -1 : 1;
    if (va > vb) return asc ? 1 : -1;
    return 0;
  });
  rows.forEach(function(r){ tbody.appendChild(r); });
}
</script>
</body></html>");

            return sb.ToString();
        }

        internal string BuildOwnersAiPackFiles(FolderNode node, int coldY, bool useAcc, string packDir, AiPseudonymizer pseudo)
        {
            Directory.CreateDirectory(packDir);
            var utf8Bom = new UTF8Encoding(true);
            string rootDisplay = pseudo != null ? pseudo.PseudonymizePath(node.FullPath, false) : node.FullPath;

            var creators = OwnersEngine.BuildOwnerQuotas(node, coldY, "Creator", useAcc);
            var editors = OwnersEngine.BuildOwnerQuotas(node, coldY, "LastEditor", useAcc);

            var csvCreators = new List<string> { "Createur;DernierEnregistrement;Fichiers;Volume;VolumeOctets;PctTotal;FichiersInactifs;VolumeInactif;VolumeInactifOctets;PctInactif;PlusAncien" };
            foreach (var r in creators)
            {
                string who = pseudo != null ? pseudo.PseudonymizeOwner(r.Owner) : r.Owner;
                string lastEd = pseudo != null ? (!string.IsNullOrEmpty(r.LastEditorName) ? pseudo.PseudonymizeOwner(r.LastEditorName) : "—") : (r.LastEditorDisplay ?? "—");
                csvCreators.Add(string.Join(";", new string[] { EscapeCsvField(who), EscapeCsvField(lastEd), r.FilesCount.ToString(), EscapeCsvField(r.SizeStr), r.RawSize.ToString(), EscapeCsvField(r.PctStr), r.ColdFilesCount.ToString(), EscapeCsvField(r.ColdSizeStr), r.ColdSize.ToString(), EscapeCsvField(r.ColdPctStr), EscapeCsvField(r.OldestStr) }));
            }
            File.WriteAllLines(Path.Combine(packDir, "Quotas_Createurs.csv"), csvCreators.ToArray(), utf8Bom);

            var csvEditors = new List<string> { "DernierModificateur;Fichiers;Volume;VolumeOctets;PctTotal;FichiersInactifs;VolumeInactif;VolumeInactifOctets;PctInactif;PlusAncien" };
            foreach (var r in editors)
            {
                string who = pseudo != null ? pseudo.PseudonymizeOwner(r.Owner) : r.Owner;
                csvEditors.Add(string.Join(";", new string[] { EscapeCsvField(who), r.FilesCount.ToString(), EscapeCsvField(r.SizeStr), r.RawSize.ToString(), EscapeCsvField(r.PctStr), r.ColdFilesCount.ToString(), EscapeCsvField(r.ColdSizeStr), r.ColdSize.ToString(), EscapeCsvField(r.ColdPctStr), EscapeCsvField(r.OldestStr) }));
            }
            File.WriteAllLines(Path.Combine(packDir, "Quotas_Derniers_Modificateurs.csv"), csvEditors.ToArray(), utf8Bom);

            if (pseudo != null)
            {
                var mapLines = new List<string> { "CodePseudonyme;ValeurReelle" };
                foreach (var kv in pseudo.ExportMappings()) mapLines.Add(EscapeCsvField(kv.Key) + ";" + EscapeCsvField(kv.Value));
                File.WriteAllLines(Path.Combine(packDir, "_LOCAL_Correspondance_CONFIDENTIEL_NE_PAS_ENVOYER.csv"), mapLines.ToArray(), utf8Bom);
            }

            string dateCrit = useAcc ? "date de dernier accès" : "date de dernière modification";
            string periodCrit = coldY == 0 ? "tous les fichiers (sans filtre d'âge)" : ("> " + coldY + " an(s)");
            string prompt =
                "MISSION : GÉNÈRE DIRECTEMENT LE DOCUMENT DE SORTIE COMPLET (note de gouvernance & sensibilisation prête à être partagée au Management — fichier Word .docx téléchargeable si possible, sinon rapport exécutif visuel coloré).\n\n" +
                "PUBLIC CIBLE : Direction / Management (langage simple, clair, zéro jargon technique).\n" +
                "DONNÉES JOINTES (TreeGauge 1.0.0 — 100 % des fichiers comptabilisés, comptes système regroupés sous (Non identifié / Système)) pour " + rootDisplay + " (Volume total : " + FormatSize(node.RawSize) + ", critère : " + dateCrit + ", période : " + periodCrit + ") :\n" +
                "• Quotas_Createurs.csv : répartition par CRÉATEUR d'origine des fichiers avec la colonne DernierEnregistrement (" + creators.Count + " entrée(s)).\n" +
                "• Quotas_Derniers_Modificateurs.csv : répartition par DERNIÈRE PERSONNE AYANT MODIFIÉ / ENREGISTRÉ les fichiers (" + editors.Count + " entrée(s)).\n" +
                (pseudo != null ? "NOTE CONFIDENTIALITÉ : Les chemins et noms de personnes ont été pseudonymisés de manière cohérente entre les deux CSV (USER_001 = même personne). Conserve exactement ces codes.\n\n" : "\n") +
                "ATTENDUS :\n" +
                "1. ENCADRÉ VISUEL « L'ESSENTIEL EN 30 SECONDES » : concentration du stockage, volume sur la période (" + periodCrit + "), Top 5 créateurs vs Top 5 derniers modificateurs.\n" +
                "2. FOCUS COMPARATIF — CRÉATEUR DU FICHIER vs DERNIÈRE PERSONNE AYANT MODIFIÉ LE FICHIER :\n" +
                "   • Croise Quotas_Createurs.csv et Quotas_Derniers_Modificateurs.csv pour mettre en évidence les différences entre qui a créé les fichiers à l'origine et qui les fait réellement vivre / les a enregistrés en dernier.\n" +
                "   • Identifie les 3 profils clés : (a) Créateurs historiques à fort volume inactif dont les fichiers ont été repris par d'autres ou laissés dormants, (b) Derniers modificateurs actifs qui détiennent aujourd'hui la connaissance métier réelle des dossiers, (c) Personnes cumulant les deux rôles (créateur ET dernier modificateur).\n" +
                "   • Présente un tableau comparatif coloré mettant face à face les principaux Créateurs et les principaux Derniers modificateurs (fichiers, volume total, volume inactif, écart constaté) et explique clairement QUI contacter en priorité (le dernier modificateur actif plutôt qu'un ancien créateur) pour arbitrer l'archivage ou la suppression.\n" +
                "3. PLAN DE SOLLICITATION PRIORISÉ : tableau concret des personnes clés à contacter en priorité (en citant les noms exacts, leur rôle Créateur / Dernier modificateur / Les deux, leurs volumes totaux et volumes inactifs).\n" +
                "4. MODÈLE D'E-MAIL BIENVEILLANT ET CONCRET : propose un modèle d'e-mail prêt à envoyer (avec variante selon que le destinataire est le créateur historique ou la dernière personne ayant modifié les fichiers) pour valider le nettoyage ou l'archivage.\n" +
                "5. RAPPEL GOUVERNANCE : SharePoint Online est la cible prioritaire pour les documents courants ; NetApp est réservé aux seules données incompatibles avec SharePoint ; l'archivage conserve la même arborescence que les données d'origine pour faciliter les recherches futures.";

            File.WriteAllText(Path.Combine(packDir, "Prompt_Proprietaires_IA.txt"), prompt, utf8Bom);
            return prompt;
        }

        internal void ExportOwnersAiPack()
        {
            if (TreeGaugePolicy.IsAiDisabled)
            {
                MessageBox.Show("L'Assistant IA est désactivé par la stratégie centrale GPO (HKLM\\SOFTWARE\\Policies\\TreeGauge).", "TreeGauge 1.0.0 — Politique de sécurité", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (_activeNode == null) { MessageBox.Show("Lancez d'abord une analyse.", "TreeGauge 1.0.0", MessageBoxButton.OK, MessageBoxImage.Information); return; }

            var cmbC = Ctrl<ComboBox>("CmbOwnerColdYears");
            var selC = cmbC != null ? cmbC.SelectedItem as ComboBoxItem : null;
            int coldY = 2;
            if (selC != null && selC.Tag != null) int.TryParse(Convert.ToString(selC.Tag), out coldY);
            bool useAcc = GetHubUseAccessDateMode();
            var quotasCheck = OwnersEngine.BuildOwnerQuotas(_activeNode, coldY, "Both", useAcc);
            if (quotasCheck == null || quotasCheck.Count == 0) { MessageBox.Show("Aucune personne réelle (créateur / dernier enregistrement) détectée sur ce dossier.", "TreeGauge 1.0.0", MessageBoxButton.OK, MessageBoxImage.Information); return; }

            var opts = ShowAiAssistantDialog(
                "Assistant Copilot — Gouvernance Propriétaires (Créateur vs Dernier modificateur)",
                quotasCheck.Count + " personne(s) réelle(s) sur " + _activeNode.FullPath + " (" + FormatSize(_activeNode.RawSize) + " • Critère : " + GetHubDateCriterionLabel() + ")",
                new string[] { "Quotas_Createurs.csv", "Quotas_Derniers_Modificateurs.csv", "Prompt_Proprietaires_IA.txt" });
            if (opts == null) return;

            var pseudo = opts.Pseudonymize ? new AiPseudonymizer() : null;
            string packDir = Path.Combine(opts.OutDir, "TreeGauge_Proprietaires_IA_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            var node = _activeNode;
            RunTabComputeAsync<string>(
                "ExportsIA",
                _uiLanguage == "en" ? "AI Pack — Owners" : "Pack IA — Propriétaires",
                "aiown|" + packDir,
                node.Name,
                true,
                node.TotalFilesCount,
                delegate { return BuildOwnersAiPackFiles(node, coldY, useAcc, packDir, pseudo); },
                delegate(string prompt) { CompleteAiWorkflow(opts, packDir, prompt, "TreeGauge 1.0.0 — Assistant Copilot Propriétaires"); },
                null);
        }

        private static void WriteCsvFileDirect(string filePath, IEnumerable<Dictionary<string, string>> rows, string[] headers, CancellationToken ct = default(CancellationToken), Action<int> onRowsWritten = null)
        {
            using (var sw = new StreamWriter(filePath, false, new UTF8Encoding(true), 65536))
            {
                sw.WriteLine(string.Join(";", headers));
                if (rows == null) return;
                int count = 0;
                foreach (var r in rows)
                {
                    if ((count & 511) == 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (onRowsWritten != null && count > 0) onRowsWritten(count);
                    }
                    for (int h = 0; h < headers.Length; h++)
                    {
                        if (h > 0) sw.Write(';');
                        string v = null;
                        if (r != null) r.TryGetValue(headers[h], out v);
                        sw.Write(EscapeCsvField(v ?? ""));
                    }
                    sw.WriteLine();
                    count++;
                }
                if (onRowsWritten != null) onRowsWritten(count);
            }
        }

        internal void ExportAllAuditBundle()
        {
            if (_activeNode == null) { MessageBox.Show("Lancez d'abord une analyse.", "TreeGauge 1.0.0", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            string baseDir = (_globalExportDir ?? "").Trim();
            if (string.IsNullOrWhiteSpace(baseDir))
            {
                baseDir = PickModernFolder(MainWindow,
                    _uiLanguage == "en" ? "Select destination folder for Full Audit Pack" : "Sélectionner le dossier de destination du Pack Audit Complet",
                    "");
                if (string.IsNullOrWhiteSpace(baseDir)) return;
            }
            if (!EnsureEnterpriseDestinationAllowed(baseDir, MainWindow)) return;
            string bundleDir = Path.Combine(baseDir, "TreeGauge_Audit_Complet_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            Directory.CreateDirectory(bundleDir);
            var node = _activeNode;
            var snap = CaptureReportUiSnapshot();

            RunTabComputeWithProgressAsync<string>(
                "ExportsIA",
                _uiLanguage == "en" ? "Full Audit Pack (HTML + CSV)" : "Pack Audit Complet (HTML + CSV)",
                "bundle|" + bundleDir,
                node.Name,
                true,
                node.TotalFilesCount,
                delegate(CancellationToken ct, Action<int, string> report)
                {
                    report(5, "Étape 1/9 — Génération du Rapport HTML Global (12 onglets)...");
                    ct.ThrowIfCancellationRequested();
                    // 00. Rapport HTML Global dynamique (12 onglets)
                    File.WriteAllText(Path.Combine(bundleDir, "00_Rapport_Global_Dynamique.html"), BuildGlobalReportHtmlContent(node, snap), new UTF8Encoding(true));

                    report(20, "Étape 2/9 — Export de 01_Details.csv...");
                    ct.ThrowIfCancellationRequested();
                    // 01. Détails
                    var detRows = DetailsEngine.BuildRows(node, snap.DetailsColorMode).Select(r => new Dictionary<string, string>
                    {
                        {"Nom", r.DisplayName}, {"Type", r.Type}, {"Taille", r.SizeStr}, {"TailleOctets", r.RawSize.ToString()},
                        {"Alloue", r.AllocStr}, {"PctParent", r.PctStr}, {"Modifie", r.ModifStr}, {"DernierAcces", r.AccessStr}, {"Proprietaire", r.Owner}, {"Chemin", r.FullPath}
                    });
                    WriteCsvFileDirect(Path.Combine(bundleDir, "01_Details.csv"), detRows, new string[] { "Nom","Type","Taille","TailleOctets","Alloue","PctParent","Modifie","DernierAcces","Proprietaire","Chemin" }, ct);

                    report(32, "Étape 3/9 — Export de 02_Extensions.csv...");
                    ct.ThrowIfCancellationRequested();
                    // 02. Extensions
                    var extRows = ExtensionsEngine.BuildExtensionRows(node, false).Select(e => new Dictionary<string, string>
                    {
                        {"Extension", e.Label}, {"Fichiers", e.Count.ToString()}, {"Taille", e.SizeStr}, {"TailleOctets", e.RawSize.ToString()}, {"Pct", e.PctStr}
                    });
                    WriteCsvFileDirect(Path.Combine(bundleDir, "02_Extensions.csv"), extRows, new string[] { "Extension","Fichiers","Taille","TailleOctets","Pct" }, ct);

                    report(42, "Étape 4/9 — Export de 03_Age_Fichiers.csv & 04_Top100_Fichiers.csv...");
                    ct.ThrowIfCancellationRequested();
                    // 03. Âge
                    var ths = snap.AgeThresholds;
                    var buckets = AgeEngine.ComputeBuckets(node, ths.Select(t => t.Days).ToArray(), ths.Select(t => t.Label).ToArray(), snap.AgeUseAccess);
                    long ageTot = buckets.Sum(b => b.TotalSize);
                    var ageRows = buckets.Select(b => new Dictionary<string, string>
                    {
                        {"TrancheAge", b.Label}, {"Fichiers", b.FileCount.ToString()}, {"Volume", FormatSize(b.TotalSize)}, {"VolumeOctets", b.TotalSize.ToString()},
                        {"Pct", (ageTot > 0 ? Math.Round((b.TotalSize / (double)ageTot) * 100.0, 1) : 0.0) + " %"}
                    });
                    WriteCsvFileDirect(Path.Combine(bundleDir, "03_Age_Fichiers.csv"), ageRows, new string[] { "TrancheAge","Fichiers","Volume","VolumeOctets","Pct" }, ct);

                    // 04. Top 100
                    var topRows = Top100Engine.BuildTopFiles(node, 100).Select(t => new Dictionary<string, string>
                    {
                        {"Rang", t.Rank.ToString()}, {"Nom", t.Name}, {"Taille", t.SizeStr}, {"TailleOctets", t.RawSize.ToString()}, {"Modifie", t.ModifStr}, {"DernierAcces", t.AccessStr}, {"Chemin", t.FullPath}
                    });
                    WriteCsvFileDirect(Path.Combine(bundleDir, "04_Top100_Fichiers.csv"), topRows, new string[] { "Rang","Nom","Taille","TailleOctets","Modifie","DernierAcces","Chemin" }, ct);

                    report(54, "Étape 5/9 — Export de 05_Proprietaires_Quotas.csv...");
                    ct.ThrowIfCancellationRequested();
                    // 05. Propriétaires (100 % des fichiers comptabilisés, créateur + dernier enregistrement)
                    var ownRows = OwnersEngine.BuildOwnerQuotas(node, snap.OwnerColdYears, snap.OwnerPersonMode, snap.HubUseAccess).Select(r => new Dictionary<string, string>
                    {
                        {"Utilisateur", r.Owner}, {"DernierEnregistrement", r.LastEditorDisplay ?? "—"}, {"Fichiers", r.FilesCount.ToString()}, {"Volume", r.SizeStr}, {"VolumeOctets", r.RawSize.ToString()},
                        {"PctTotal", r.PctStr}, {"FichiersInactifs", r.ColdFilesCount.ToString()}, {"VolumeInactif", r.ColdSizeStr}, {"PctInactif", r.ColdPctStr}, {"PlusAncien", r.OldestStr}
                    });
                    WriteCsvFileDirect(Path.Combine(bundleDir, "05_Proprietaires_Quotas.csv"), ownRows, new string[] { "Utilisateur","DernierEnregistrement","Fichiers","Volume","VolumeOctets","PctTotal","FichiersInactifs","VolumeInactif","PctInactif","PlusAncien" }, ct);

                    report(66, "Étape 6/9 — Export de 06_Simulation_Couts_5Scenarios.csv...");
                    ct.ThrowIfCancellationRequested();
                    // 06. Simulation 5 scénarios
                    var sRows = BuildCostScenarioCsvRows(node, snap);
                    WriteCsvFileDirect(Path.Combine(bundleDir, "06_Simulation_Couts_5Scenarios.csv"), sRows, new string[] { "Scenario","TarifEurGoMois","PartActiveEurAn","PartArchiveEurAn","TotalEurMois","TotalEurAn","GainVsFilerEurAn" }, ct);

                    report(76, "Étape 7/9 — Export de 07_Top_Dossiers_Archivables.csv...");
                    ct.ThrowIfCancellationRequested();
                    // 07. Archivage (Dossiers archivables complets)
                    var archRep = ArchiveReportEngine.BuildReport(node, snap.ArchYears, snap.HubUseAccess);
                    var archRows = archRep.TopFolders.Select(a => new Dictionary<string, string>
                    {
                        {"Dossier", a.Target}, {"Fichiers", a.FileCount.ToString()}, {"Volume", a.SizeStr}, {"VolumeOctets", a.TotalSize.ToString()}, {"PctInactif", a.PercentStr}
                    });
                    WriteCsvFileDirect(Path.Combine(bundleDir, "07_Top_Dossiers_Archivables.csv"), archRows, new string[] { "Dossier","Fichiers","Volume","VolumeOctets","PctInactif" }, ct);

                    report(85, "Étape 8/9 — Export complet de 08_Anomalies.csv...");
                    ct.ThrowIfCancellationRequested();
                    // 08. Anomalies (100 % sans troncature)
                    var anomRes = AnomaliesEngine.BuildAnomalies(node);
                    var anomRows = anomRes.Items.Select(a => new Dictionary<string, string>
                    {
                        {"Categorie", a.CategoryLabel}, {"Nom", a.Name}, {"Taille", a.SizeStr}, {"Longueur", a.PathLength.ToString()}, {"Modifie", a.ModifStr}, {"Chemin", a.FullPath}
                    });
                    WriteCsvFileDirect(Path.Combine(bundleDir, "08_Anomalies.csv"), anomRows, new string[] { "Categorie","Nom","Taille","Longueur","Modifie","Chemin" }, ct);

                    // 09. Doublons (si déjà calculés)
                    if (snap.DupGroups != null && snap.DupGroups.Count > 0)
                    {
                        report(94, "Étape 9/9 — Export de 09_Doublons.csv...");
                        ct.ThrowIfCancellationRequested();
                        var dRows = snap.DupGroups.SelectMany((g, idx) => g.Entries.Select(e => new Dictionary<string, string>
                        {
                            {"GroupeId", (idx + 1).ToString()}, {"Nom", g.Name}, {"Taille", FormatSize(g.FileSize)}, {"Modifie", e.ModifStr}, {"Chemin", e.FullPath}
                        }));
                        WriteCsvFileDirect(Path.Combine(bundleDir, "09_Doublons.csv"), dRows, new string[] { "GroupeId","Nom","Taille","Modifie","Chemin" }, ct);
                    }
                    report(100, "Pack Audit Complet terminé !");
                    return bundleDir;
                },
                delegate(string outDir)
                {
                    ShellHelper.OpenInExplorer(outDir, true);
                    MessageBox.Show("Pack Audit Complet généré avec succès dans :\n" + outDir, "TreeGauge 1.0.0 — Pack Audit Complet", MessageBoxButton.OK, MessageBoxImage.Information);
                },
                "✅ Pack Audit Complet généré : " + Path.GetFileName(bundleDir));
        }

        private static string ExtractSafeLeafName(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            string p = path.TrimEnd('\\', '/');
            int idx = p.LastIndexOfAny(new char[] { '\\', '/' });
            return (idx >= 0 && idx + 1 < p.Length) ? p.Substring(idx + 1) : p;
        }

        internal int GenerateGlobalAuditAiPackFiles(FolderNode node, string packDir, AiPseudonymizer pseudo, out string promptText)
        {
            return GenerateGlobalAuditAiPackFiles(node, packDir, pseudo, CaptureReportUiSnapshot(), CancellationToken.None, null, out promptText);
        }

        internal int GenerateGlobalAuditAiPackFiles(FolderNode node, string packDir, AiPseudonymizer pseudo, ReportUiSnapshot snap, out string promptText)
        {
            return GenerateGlobalAuditAiPackFiles(node, packDir, pseudo, snap, CancellationToken.None, null, out promptText);
        }

        internal int GenerateGlobalAuditAiPackFiles(FolderNode node, string packDir, AiPseudonymizer pseudo, ReportUiSnapshot snap, CancellationToken ct, Action<int, string> reportProgress, out string promptText)
        {
            if (snap == null) snap = CaptureReportUiSnapshot();
            Action<int, string> report = reportProgress ?? delegate(int p, string s) { };
            Directory.CreateDirectory(packDir);
            var utf8Bom = new UTF8Encoding(true);
            var exportedFiles = new List<string>();
            Func<string, bool, string> mapPath = delegate(string p, bool isFile)
            {
                if (string.IsNullOrEmpty(p)) return "";
                return pseudo != null ? pseudo.PseudonymizePath(p, isFile) : p;
            };

            bool hubUseAcc = snap.HubUseAccess;
            int horizonMonths = snap.CostMonths >= 0 ? snap.CostMonths : 24;
            int archYears = horizonMonths == 0 ? 0 : Math.Max(1, (int)Math.Round(horizonMonths / 12.0));
            string horizonExplicit = FormatArchiveHorizonExplicit(horizonMonths, hubUseAcc);
            string rootDisplay = mapPath(node.FullPath, false);

            // 01. Détails (complet, sans colonne propriétaire)
            report(8, "Étape 1/8 — Génération de 01_Details.csv...");
            ct.ThrowIfCancellationRequested();
            var detList = DetailsEngine.BuildRows(node, snap.DetailsColorMode);
            var detRows = detList.Select(r => new Dictionary<string, string>
            {
                {"Nom", pseudo != null ? ExtractSafeLeafName(mapPath(r.FullPath, r.Type != "Dossier")) : r.DisplayName},
                {"Type", r.Type}, {"Taille", r.SizeStr}, {"TailleOctets", r.RawSize.ToString()},
                {"Alloue", r.AllocStr}, {"PctParent", r.PctStr}, {"Modifie", r.ModifStr}, {"DernierAcces", r.AccessStr},
                {"Chemin", mapPath(r.FullPath, r.Type != "Dossier")}
            });
            WriteCsvFileDirect(Path.Combine(packDir, "01_Details.csv"), detRows,
                new string[] { "Nom","Type","Taille","TailleOctets","Alloue","PctParent","Modifie","DernierAcces","Chemin" },
                ct, written => report(8 + Math.Min(12, (int)((written * 12L) / Math.Max(1, detList.Count))), "Étape 1/8 — 01_Details.csv (" + written.ToString("N0") + " / " + detList.Count.ToString("N0") + ")..."));
            exportedFiles.Add("01_Details.csv");

            // 02. Extensions
            report(22, "Étape 2/8 — Génération de 02_Extensions.csv...");
            ct.ThrowIfCancellationRequested();
            var extRows = ExtensionsEngine.BuildExtensionRows(node, false).Select(e => new Dictionary<string, string>
            {
                {"Extension", e.Label}, {"Fichiers", e.Count.ToString()}, {"Taille", e.SizeStr}, {"TailleOctets", e.RawSize.ToString()}, {"Pct", e.PctStr}
            });
            WriteCsvFileDirect(Path.Combine(packDir, "02_Extensions.csv"), extRows, new string[] { "Extension","Fichiers","Taille","TailleOctets","Pct" }, ct);
            exportedFiles.Add("02_Extensions.csv");

            // 03. Âge
            report(32, "Étape 3/8 — Génération de 03_Age_Fichiers.csv...");
            ct.ThrowIfCancellationRequested();
            var ths = snap.AgeThresholds;
            var buckets = AgeEngine.ComputeBuckets(node, ths.Select(t => t.Days).ToArray(), ths.Select(t => t.Label).ToArray(), hubUseAcc);
            long ageTot = buckets.Sum(b => b.TotalSize);
            var ageRows = buckets.Select(b => new Dictionary<string, string>
            {
                {"TrancheAge", b.Label}, {"Fichiers", b.FileCount.ToString()}, {"Volume", FormatSize(b.TotalSize)}, {"VolumeOctets", b.TotalSize.ToString()},
                {"Pct", (ageTot > 0 ? Math.Round((b.TotalSize / (double)ageTot) * 100.0, 1) : 0.0) + " %"}
            });
            WriteCsvFileDirect(Path.Combine(packDir, "03_Age_Fichiers.csv"), ageRows, new string[] { "TrancheAge","Fichiers","Volume","VolumeOctets","Pct" }, ct);
            exportedFiles.Add("03_Age_Fichiers.csv");

            // 04. Top 100 fichiers
            report(42, "Étape 4/8 — Génération de 04_Top100_Fichiers.csv...");
            ct.ThrowIfCancellationRequested();
            var topRows = Top100Engine.BuildTopFiles(node, 100).Select(t =>
            {
                string mp = mapPath(t.FullPath, true);
                return new Dictionary<string, string>
                {
                    {"Rang", t.Rank.ToString()}, {"Nom", pseudo != null ? ExtractSafeLeafName(mp) : t.Name},
                    {"Taille", t.SizeStr}, {"TailleOctets", t.RawSize.ToString()}, {"Modifie", t.ModifStr}, {"DernierAcces", t.AccessStr}, {"Chemin", mp}
                };
            });
            WriteCsvFileDirect(Path.Combine(packDir, "04_Top100_Fichiers.csv"), topRows, new string[] { "Rang","Nom","Taille","TailleOctets","Modifie","DernierAcces","Chemin" }, ct);
            exportedFiles.Add("04_Top100_Fichiers.csv");

            // 05. Simulation 5 scénarios (€/Go/mois) — avec échéance d'archivage explicite (SANS Propriétaires)
            report(52, "Étape 5/8 — Génération de 05_Simulation_Couts_5Scenarios.csv...");
            ct.ThrowIfCancellationRequested();
            var sRows = BuildCostScenarioCsvRows(node, snap);
            if (sRows != null && sRows.Count > 0)
            {
                foreach (var sr in sRows) sr["EcheanceArchivage"] = horizonExplicit;
                WriteCsvFileDirect(Path.Combine(packDir, "05_Simulation_Couts_5Scenarios.csv"), sRows,
                    new string[] { "EcheanceArchivage","Scenario","TarifEurGoMois","PartActiveEurAn","PartArchiveEurAn","TotalEurMois","TotalEurAn","GainVsFilerEurAn" }, ct);
                exportedFiles.Add("05_Simulation_Couts_5Scenarios.csv");
            }

            // 06. Dossiers archivables (100 % sans troncature)
            report(62, "Étape 6/8 — Calcul & export de 06_Top_Dossiers_Archivables.csv...");
            ct.ThrowIfCancellationRequested();
            var archRep = ArchiveReportEngine.BuildReport(node, archYears, hubUseAcc);
            int archCount = archRep.TopFolders != null ? archRep.TopFolders.Count : 0;
            var archRows = archRep.TopFolders.Select(a => new Dictionary<string, string>
            {
                {"EcheanceArchivage", horizonExplicit}, {"Dossier", mapPath(a.Target, false)}, {"Fichiers", a.FileCount.ToString()}, {"Volume", a.SizeStr}, {"VolumeOctets", a.TotalSize.ToString()}, {"PctInactif", a.PercentStr}
            });
            WriteCsvFileDirect(Path.Combine(packDir, "06_Top_Dossiers_Archivables.csv"), archRows,
                new string[] { "EcheanceArchivage","Dossier","Fichiers","Volume","VolumeOctets","PctInactif" },
                ct, written => report(62 + Math.Min(10, (int)((written * 10L) / Math.Max(1, archCount))), "Étape 6/8 — 06_Top_Dossiers_Archivables.csv (" + written.ToString("N0") + " / " + archCount.ToString("N0") + ")..."));
            exportedFiles.Add("06_Top_Dossiers_Archivables.csv");

            // 07. Anomalies (100 % sans troncature)
            report(74, "Étape 7/8 — Détection & export complet de 07_Anomalies.csv...");
            ct.ThrowIfCancellationRequested();
            var anomRes = AnomaliesEngine.BuildAnomalies(node);
            int anomCount = anomRes.Items != null ? anomRes.Items.Count : 0;
            var anomRows = anomRes.Items.Select(a =>
            {
                bool isF = !a.IsDir;
                string mp = mapPath(a.FullPath, isF);
                return new Dictionary<string, string>
                {
                    {"Categorie", a.CategoryLabel}, {"Nom", pseudo != null ? ExtractSafeLeafName(mp) : a.Name},
                    {"Taille", a.SizeStr}, {"Longueur", a.PathLength.ToString()}, {"Modifie", a.ModifStr}, {"Chemin", mp}
                };
            });
            WriteCsvFileDirect(Path.Combine(packDir, "07_Anomalies.csv"), anomRows,
                new string[] { "Categorie","Nom","Taille","Longueur","Modifie","Chemin" },
                ct, written => report(74 + Math.Min(14, (int)((written * 14L) / Math.Max(1, anomCount))), "Étape 7/8 — 07_Anomalies.csv (" + written.ToString("N0") + " / " + anomCount.ToString("N0") + ")..."));
            exportedFiles.Add("07_Anomalies.csv");

            // 08. Doublons (si analysés — 100 % sans troncature)
            bool hasDups = (snap.DupGroups != null && snap.DupGroups.Count > 0);
            if (hasDups)
            {
                report(89, "Étape 8/8 — Export complet de 08_Doublons.csv...");
                ct.ThrowIfCancellationRequested();
                IEnumerable<Dictionary<string, string>> dupRowsEnum = snap.DupGroups.SelectMany((g, gIdx) =>
                    g.Entries.Select(e =>
                    {
                        string mp = mapPath(e.FullPath, true);
                        return new Dictionary<string, string>
                        {
                            {"GroupeId", (gIdx + 1).ToString()}, {"Nom", pseudo != null ? ExtractSafeLeafName(mp) : g.Name},
                            {"Taille", FormatSize(g.FileSize)}, {"Modifie", e.ModifStr}, {"Chemin", mp}
                        };
                    }));
                WriteCsvFileDirect(Path.Combine(packDir, "08_Doublons.csv"), dupRowsEnum, new string[] { "GroupeId","Nom","Taille","Modifie","Chemin" }, ct);
                exportedFiles.Add("08_Doublons.csv");
            }

            if (pseudo != null)
            {
                var mapLines = new List<string> { "CodePseudonyme;ValeurReelle" };
                foreach (var kv in pseudo.ExportMappings()) mapLines.Add(EscapeCsvField(kv.Key) + ";" + EscapeCsvField(kv.Value));
                File.WriteAllLines(Path.Combine(packDir, "_LOCAL_Correspondance_CONFIDENTIEL_NE_PAS_ENVOYER.csv"), mapLines.ToArray(), utf8Bom);
            }

            report(95, "Finalisation — Rédaction de Prompt_Rapport_Complet_IA.txt...");
            ct.ThrowIfCancellationRequested();

            string critLbl = hubUseAcc ? "Sans accès (dernier accès)" : "Sans modification (dernière modification)";
            string filesListTxt = string.Join(", ", exportedFiles.ToArray());
            promptText =
                "MISSION OBLIGATOIRE : GÉNÈRE DIRECTEMENT UN RAPPORT COMPLET AU FORMAT WORD (.docx) TÉLÉCHARGEABLE, structuré, visuel et facile à lire.\n\n" +
                "PUBLIC CIBLE : Utilisateurs MÉTIER / responsables de dossiers — NON INFORMATICIENS (non IT) qui doivent comprendre leurs données, faire le tri et préparer l'archivage.\n" +
                "TON ET STYLE IMPÉRATIFS :\n" +
                "- Sois PÉDAGOGUE, bienveillant, simple et concret : explique clairement ce que signifie chaque tableau, pourquoi c'est important et quoi faire concrètement.\n" +
                "- NE RENTRE PAS DANS LES DÉTAILS TECHNIQUES : interdiction stricte du jargon informatique (pas de NTFS, SMB, API, protocole, cluster, octets bruts, encodage URL, script ou commande technique — utilise des mots simples comme « dossiers volumineux », « documents anciens », « noms de dossiers trop longs », « copies en double », « archive économique qui conserve le même classement »).\n" +
                "- NE PAS inclure d'analyse par propriétaire ou par utilisateur.\n" +
                "- Mise en page Word (.docx) claire et agréable : sommaire, encadrés « À retenir », tableaux aérés avec couleurs douces et conseils pratiques.\n\n" +
                "ÉCHÉANCE D'ARCHIVAGE RETENUE (À RAPPELER EXPLICITEMENT EN EN-TÊTE ET DANS CHAQUE PARTIE CONCERNÉE) : " + horizonExplicit + ".\n" +
                "PÉRIMÈTRE ANALYSÉ : " + rootDisplay + "\n" +
                "CHIFFRES CLÉS : Volume total = " + FormatSize(node.RawSize) + " | " + node.TotalFilesCount.ToString("N0") + " fichiers | " + node.TotalFoldersCount.ToString("N0") + " dossiers | " +
                "Critère d'inactivité = " + critLbl + " | Échéance d'archivage = " + horizonExplicit + " (" + FormatSize(archRep.InactiveRawSize) + " archivables) | " +
                "Points de nettoyage = " + anomCount.ToString("N0") + " (Noms/chemins trop longs > 255 car. : " + anomRes.LongPathCount.ToString("N0") + ", Fichiers temporaires : " + anomRes.TempFileCount.ToString("N0") + ", Dossiers vides : " + anomRes.EmptyFolderCount.ToString("N0") + ", Fichiers vides : " + anomRes.EmptyFileCount.ToString("N0") + ").\n" +
                "FICHIERS CSV JOINTS (100 % complets, sans troncature — TreeGauge 1.0.0) : " + filesListTxt + ".\n" +
                (pseudo != null ? "NOTE CONFIDENTIALITÉ : Les chemins ont été pseudonymisés (DIR_001 / FILE_0001). Conserve exactement ces codes.\n\n" : "\n") +
                "STRUCTURE DU DOCUMENT WORD (.docx) ATTENDUE (100 % ACCESSIBLE AUX NON-IT) :\n" +
                "1. INTRODUCTION PÉDAGOGIQUE & CHIFFRES CLÉS : explique en quelques lignes simples ce qui a été analysé, le critère choisi (" + critLbl + ") et l'échéance d'archivage retenue (" + horizonExplicit + "), avec un encadré visuel « Ce qu'il faut retenir ».\n" +
                "2. ÉTAT DES LIEUX COMPLET DES DOSSIERS ET FICHIERS : analyse claire et commentée de 01_Details.csv (quels dossiers pèsent le plus lourd), 02_Extensions.csv (quels types de documents dominent : PDF, bureautique, vidéos, images…), 03_Age_Fichiers.csv (part des documents récents vs anciens) et 04_Top100_Fichiers.csv (exemples concrets des fichiers les plus volumineux à vérifier en priorité).\n" +
                "3. COÛTS ET DOSSIERS À ARCHIVER À L'ÉCHÉANCE (" + horizonExplicit + ") : présentation simple et illustrée des 5 scénarios (05_Simulation_Couts_5Scenarios.csv) et liste commentée des principaux dossiers pouvant être archivés (06_Top_Dossiers_Archivables.csv). RAPPEL SIMPLE DES RÈGLES : SharePoint Online est privilégié pour les documents de travail courants ; NetApp ne sert que pour les fichiers spécifiques incompatibles avec SharePoint ; l'archive économique conserve exactement le même classement de dossiers pour retrouver facilement ses fichiers.\n" +
                "4. NETTOYAGE ET GUIDE PRATIQUE POUR LES CHEMINS TROP LONGS (07_Anomalies.csv) :\n" +
                "   • Explique simplement ce que sont les 4 catégories détectées (noms/chemins trop longs, fichiers temporaires, fichiers vides, dossiers vides) et indique lesquels peuvent être supprimés sans risque.\n" +
                "   • Pour les chemins trop longs (> 255 caractères), explique pédagogiquement pourquoi cela peut bloquer l'ouverture ou le transfert vers SharePoint, et propose une méthode simple en 5 étapes pour les raccourcir TOUT EN GARDANT LE MÊME CLASSEMENT DE DOSSIERS : (1) raccourcir d'abord les noms des grands dossiers en haut de l'arborescence, (2) supprimer les mots répétés entre le dossier parent, les sous-dossiers et le nom du fichier, (3) adopter quelques abréviations simples et cohérentes (ex. Docs, Admin, Compta, RH), (4) simplifier les noms de fichiers à rallonge (ex. « _v2_final_definitif_corrige »), (5) valider avec l'équipe un tableau simple Avant / Après sur les exemples les plus longs issus du CSV.\n" +
                (hasDups ? "5. FICHIERS EN DOUBLE (08_Doublons.csv) : explication simple de l'espace gaspillé par les copies identiques, principaux exemples et bons réflexes pour ne garder qu'un seul exemplaire.\n" : "") +
                (hasDups ? "6." : "5.") + " PLAN D'ACTION PRATIQUE ÉTAPE PAR ÉTAPE (30 / 60 / 90 JOURS) : check-list claire et accessible pour les équipes métier (quoi faire en premier, comment valider, gains attendus à l'échéance " + horizonExplicit + ").\n\n" +
                "LIVRABLE FINAL : Génère directement le fichier Word (.docx) complet, illustré, pédagogique et prêt à être téléchargé (ne te contente pas d'un résumé ou d'un plan).";

            File.WriteAllText(Path.Combine(packDir, "Prompt_Rapport_Complet_IA.txt"), promptText, utf8Bom);
            report(100, "Rapport complet prêt (" + exportedFiles.Count + " CSV générés) !");
            return exportedFiles.Count;
        }

        internal void ExportGlobalAuditAiPack()
        {
            if (TreeGaugePolicy.IsAiDisabled)
            {
                MessageBox.Show("L'Assistant IA est désactivé par la stratégie centrale GPO (HKLM\\SOFTWARE\\Policies\\TreeGauge).", "TreeGauge 1.0.0 — Politique de sécurité", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (_activeNode == null)
            {
                MessageBox.Show("Sélectionnez d'abord un dossier dans la colonne de gauche après avoir lancé une analyse.", "TreeGauge 1.0.0", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var snap = CaptureReportUiSnapshot();
            int horizonMonths = GetHubArchiveHorizonMonths();
            snap.CostMonths = horizonMonths;
            snap.ArchYears = horizonMonths == 0 ? 0 : Math.Max(1, (int)Math.Round(horizonMonths / 12.0));
            string horizonExplicit = FormatArchiveHorizonExplicit(horizonMonths, snap.HubUseAccess);

            var previewFiles = new List<string>
            {
                "01_Details.csv", "02_Extensions.csv", "03_Age_Fichiers.csv", "04_Top100_Fichiers.csv",
                "05_Simulation_Couts_5Scenarios.csv", "06_Top_Dossiers_Archivables.csv", "07_Anomalies.csv"
            };
            if (_dupAllGroups != null && _dupAllGroups.Count > 0) previewFiles.Add("08_Doublons.csv");
            previewFiles.Add("Prompt_Rapport_Complet_IA.txt");

            var opts = ShowAiAssistantDialog(
                _uiLanguage == "en" ? "Full Report (Word .docx)" : "Rapport complet (Word .docx)",
                _activeNode.FullPath + " (" + FormatSize(_activeNode.RawSize) + " — " + _activeNode.TotalFilesCount.ToString("N0") + (_uiLanguage == "en" ? " files)\nArchiving horizon: " : " fichiers)\nÉchéance d'archivage : ") + horizonExplicit,
                previewFiles.ToArray());
            if (opts == null) return;

            var pseudo = opts.Pseudonymize ? new AiPseudonymizer() : null;
            string packDir = Path.Combine(opts.OutDir, "TreeGauge_Rapport_Complet_IA_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            var node = _activeNode;

            RunTabComputeWithProgressAsync<Tuple<int, string>>(
                "ExportsIA",
                _uiLanguage == "en" ? "AI Report — Full (.docx)" : "Rapport IA — Complet (.docx)",
                "aiglobal|" + packDir,
                node.Name,
                true,
                node.TotalFilesCount,
                delegate(CancellationToken ct, Action<int, string> report)
                {
                    string pText;
                    int cnt = GenerateGlobalAuditAiPackFiles(node, packDir, pseudo, snap, ct, report, out pText);
                    return Tuple.Create(cnt, pText);
                },
                delegate(Tuple<int, string> res)
                {
                    if (res == null) return;
                    SetStatus("Rapport complet généré (" + res.Item1 + " CSV) : " + packDir);
                    CompleteAiWorkflow(opts, packDir, res.Item2, "TreeGauge 1.0.0 — Rapport complet");
                },
                null);
        }

        internal void RenderExportsAiHubTab(FolderNode node)
        {
            bool isEn = (_uiLanguage == "en");
            bool hasNode = (node != null);

            SetText("LblHubActiveFolderTitle", isEn
                ? "Active folder:"
                : "Dossier actif :");

            if (hasNode)
            {
                SetText("LblHubActiveFolderBig", node.FullPath);
                SetText("LblHubActiveScope", FormatSize(node.RawSize) + "   •   " + node.TotalFilesCount.ToString("N0") + (isEn ? " files   •   " : " fichiers   •   ") + node.TotalFoldersCount.ToString("N0") + (isEn ? " folders" : " dossiers"));
            }
            else
            {
                SetText("LblHubActiveFolderBig", isEn
                    ? "No analysis loaded — select a folder on the left."
                    : "Aucune analyse — sélectionnez un dossier à gauche.");
                SetText("LblHubActiveScope", isEn
                    ? "Run a scan to enable exports and Copilot assistants."
                    : "Lancez une analyse pour activer les exports et assistants Copilot.");
            }

            string gDir = (_globalExportDir ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(gDir))
                SetText("LblHubGlobalDir", (isEn ? "Export folder: " : "Dossier d'export : ") + gDir + (_autoSaveToGlobalExportDir ? (isEn ? "  [Auto]" : "  [Auto]") : ""));
            else
                SetText("LblHubGlobalDir", isEn ? "Export folder: Not set (configure in ⚙ Settings)" : "Dossier d'export : Non configuré (voir ⚙ Réglages)");

            if (!string.IsNullOrWhiteSpace(_preferredAiLocalPath) && TestSafeAiLocalTarget(_preferredAiLocalPath))
            {
                RefreshHubCopilotStatusLabel();
            }
            else if (_copilotAutoDetectDone)
            {
                RefreshHubCopilotStatusLabel();
            }
            else
            {
                SetText("LblHubCopilotStatus", isEn ? "🌐 Copilot: Microsoft 365 Web (detecting local app...)" : "🌐 Copilot : Microsoft 365 Web (détection locale...)");
                TriggerAsyncCopilotStatusUpdate();
            }

            // Localisation complète et cohérente du Hub Exports & IA (zéro mélange FR/EN)
            SetText("LblHubMainTitle", isEn ? "📤 Exports & AI Assistants" : "📤 Exports & Assistants IA");
            SetText("LblHubArchHorizonTitle", isEn ? "Archiving horizon:" : "Échéance d'archivage :");
            SetText("LblHubDateCritTitle", isEn ? "Criterion:" : "Critère :");
            var rbM = Ctrl<RadioButton>("RbHubInactModif");
            if (rbM != null) rbM.Content = isEn ? "Not modified" : "Sans modification";
            var rbA = Ctrl<RadioButton>("RbHubInactAccess");
            if (rbA != null) rbA.Content = isEn ? "Not accessed" : "Sans accès";
            var cmbH = Ctrl<ComboBox>("CmbHubArchiveHorizon");
            if (cmbH != null)
            {
                foreach (object obj in cmbH.Items)
                {
                    var ci = obj as ComboBoxItem;
                    if (ci == null || ci.Tag == null) continue;
                    string tg = Convert.ToString(ci.Tag);
                    if (tg == "6") ci.Content = isEn ? "> 6 months" : "> 6 mois (6 mois)";
                    else if (tg == "12") ci.Content = isEn ? "> 1 year (12 months)" : "> 1 an (12 mois)";
                    else if (tg == "24") ci.Content = isEn ? "> 2 years (24 months)" : "> 2 ans (24 mois)";
                    else if (tg == "36") ci.Content = isEn ? "> 3 years (36 months)" : "> 3 ans (36 mois)";
                    else if (tg == "60") ci.Content = isEn ? "> 5 years (60 months)" : "> 5 ans (60 mois)";
                    else if (tg == "0") ci.Content = isEn ? "Full archiving (100%)" : "Archivage complet (100 %)";
                }
            }
            SetText("LblHubSec1Title", isEn ? "✨ 1. Microsoft 365 Copilot AI Reports (2 formats)" : "✨ 1. Rapports IA Microsoft 365 Copilot (2 formats)");
            SetText("LblHubAiWarnText", isEn
                ? "⚠️ Internal Microsoft 365 Copilot only — Always review AI outputs before acting (100% local generation)."
                : "⚠️ Usage réservé à Microsoft 365 Copilot interne — Vérifiez toujours les résultats IA avant décision (génération 100 % locale).");
            SetText("LblHubAiFullTitle", isEn ? "Full Report (Word .docx)" : "Rapport complet (Word .docx)");
            SetText("LblHubAiFullDesc", isEn
                ? "Complete, easy-to-read analysis: folders, file types, file age, costs at the chosen horizon, anomalies and duplicates."
                : "Analyse complète et accessible : dossiers, types de fichiers, ancienneté, coûts à l'échéance choisie, anomalies et doublons.");
            var bFull = Ctrl<Button>("BtnHubAiGlobalAudit");
            if (bFull != null) bFull.Content = TabHeaderIconFactory.BuildShellIconLabel(WindowsShellIconProvider.GetFileIcon(".docx"), isEn ? "Generate Full Report (.docx)" : "Générer le rapport complet (.docx)", 15);
            SetText("LblHubAiSimpleTitle", isEn ? "Simplified Report (Word .docx)" : "Rapport simplifié (Word .docx)");
            SetText("LblHubAiSimpleDesc", isEn
                ? "Key takeaways: volume to archive at the selected horizon, associated savings and priority folders."
                : "Principaux messages clés : volume à archiver selon l'échéance sélectionnée, économies associées et dossiers prioritaires.");
            var bSimp = Ctrl<Button>("BtnHubAiCost");
            if (bSimp != null) bSimp.Content = TabHeaderIconFactory.BuildShellIconLabel(WindowsShellIconProvider.GetFileIcon(".docx"), isEn ? "Generate Simplified Report (.docx)" : "Générer le rapport simplifié (.docx)", 15);

            bool hasAnyScan = (_rootNodes != null && _rootNodes.Count > 0) || hasNode;
            SetEnabled("BtnHubPickFolder", hasAnyScan);
            var bPickF = Ctrl<Button>("BtnHubPickFolder");
            if (bPickF != null) bPickF.Content = TabHeaderIconFactory.BuildShellIconLabel(WindowsShellIconProvider.GetFolderIcon(), isEn ? "Choose analyzed folder..." : "Choisir un dossier analysé...", 14);

            bool aiAllowed = !TreeGaugePolicy.IsAiDisabled;
            foreach (string bn in new string[] { "BtnHubGlobalHtml","BtnHubExportAllBundle","BtnHubCsvDetails","BtnHubCsvExtensions","BtnHubCsvAge","BtnHubCsvTop100","BtnHubCsvOwners","BtnHubCsvCost","BtnHubCsvArchive","BtnHubCsvAnomalies","BtnHubSaveSnapshot" })
                SetEnabled(bn, hasNode);
            foreach (string aiBtn in new string[] { "BtnHubAiGlobalAudit","BtnHubAiCost" })
                SetEnabled(aiBtn, hasNode && aiAllowed);
            SetEnabled("BtnHubCsvDuplicates", _dupAllGroups != null && _dupAllGroups.Count > 0);
            SetEnabled("BtnHubCsvDiff", _currentDiffResult != null);
            SetEnabled("BtnHubCardAuditLog", true);
        }

        internal List<FolderNode> GetAllAnalyzedRootNodes()
        {
            var roots = new List<FolderNode>();
            if (_rootNodes != null && _rootNodes.Count > 0)
            {
                for (int i = 0; i < _rootNodes.Count; i++)
                    if (_rootNodes[i] != null) roots.Add(_rootNodes[i]);
            }
            if (roots.Count == 0 && _activeNode != null)
            {
                var r = GetRootOfNode(_activeNode);
                if (r != null) roots.Add(r);
            }
            return roots;
        }

        internal void WireExportsAiHubEvents()
        {
            var bPickFolder = Ctrl<Button>("BtnHubPickFolder");
            if (bPickFolder != null) bPickFolder.Click += delegate
            {
                var roots = GetAllAnalyzedRootNodes();
                if (roots.Count == 0) return;
                var picked = ShowScannedFolderTreePickerDialog(roots, _activeNode ?? roots[0], MainWindow);
                if (picked != null && !object.ReferenceEquals(picked, _activeNode))
                {
                    SelectFolderNode(picked, true, true, true);
                }
            };

            var bAiGlobal = Ctrl<Button>("BtnHubAiGlobalAudit"); if (bAiGlobal != null) bAiGlobal.Click += delegate { ExportGlobalAuditAiPack(); };
            var bAiCost = Ctrl<Button>("BtnHubAiCost"); if (bAiCost != null) bAiCost.Click += delegate { ExportCostAiPack(); };
            var cmbHubHor = Ctrl<ComboBox>("CmbHubArchiveHorizon");
            if (cmbHubHor != null) cmbHubHor.SelectionChanged += delegate
            {
                SyncArchiveHorizonFromHub(GetHubArchiveHorizonMonths());
            };

            var bHtml = Ctrl<Button>("BtnHubGlobalHtml"); if (bHtml != null) bHtml.Click += delegate { ExportGlobalReportHtml(); };
            var bAll = Ctrl<Button>("BtnHubExportAllBundle"); if (bAll != null) bAll.Click += delegate { ExportAllAuditBundle(); };

            var bDet = Ctrl<Button>("BtnHubCsvDetails");
            if (bDet != null) bDet.Click += delegate
            {
                if (_activeNode == null) return;
                var rows = DetailsEngine.BuildRows(_activeNode, _detailsColorMode).Select(r => new Dictionary<string, string>
                {
                    {"Nom", r.DisplayName}, {"Type", r.Type}, {"Taille", r.SizeStr}, {"TailleOctets", r.RawSize.ToString()},
                    {"Alloue", r.AllocStr}, {"PctParent", r.PctStr}, {"Modifie", r.ModifStr}, {"DernierAcces", r.AccessStr}, {"Proprietaire", r.Owner}, {"Chemin", r.FullPath}
                }).ToList();
                ExportCsvFrench(rows, new string[] { "Nom","Type","Taille","TailleOctets","Alloue","PctParent","Modifie","DernierAcces","Proprietaire","Chemin" }, "TreeGauge_Details_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
            };

            var bExt = Ctrl<Button>("BtnHubCsvExtensions");
            if (bExt != null) bExt.Click += delegate
            {
                if (_activeNode == null) return;
                var node = _activeNode;
                RunTabComputeAsync<List<Dictionary<string, string>>>(
                    "ExportsIA", "Export CSV Extensions", "csvext|" + node.FullPath + "|" + DateTime.UtcNow.Ticks, node.Name, false, node.TotalFilesCount,
                    delegate
                    {
                        return ExtensionsEngine.BuildExtensionRows(node, false).Select(e => new Dictionary<string, string>
                        {
                            {"Extension", e.Label}, {"Fichiers", e.Count.ToString()}, {"Taille", e.SizeStr}, {"TailleOctets", e.RawSize.ToString()}, {"Pct", e.PctStr}
                        }).ToList();
                    },
                    delegate(List<Dictionary<string, string>> rows)
                    {
                        ExportCsvFrench(rows, new string[] { "Extension","Fichiers","Taille","TailleOctets","Pct" }, "TreeGauge_Extensions_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
                    }, null);
            };

            var bAge = Ctrl<Button>("BtnHubCsvAge");
            if (bAge != null) bAge.Click += delegate
            {
                if (_activeNode == null) return;
                var node = _activeNode;
                var ths = GetConfiguredAgeThresholds();
                bool useAcc = GetHubUseAccessDateMode();
                RunTabComputeAsync<List<Dictionary<string, string>>>(
                    "ExportsIA", "Export CSV Âge", "csvage|" + node.FullPath + "|" + DateTime.UtcNow.Ticks, node.Name, false, node.TotalFilesCount,
                    delegate
                    {
                        var buckets = AgeEngine.ComputeBuckets(node, ths.Select(t => t.Days).ToArray(), ths.Select(t => t.Label).ToArray(), useAcc);
                        long tot = buckets.Sum(b => b.TotalSize);
                        return buckets.Select(b => new Dictionary<string, string>
                        {
                            {"TrancheAge", b.Label}, {"Fichiers", b.FileCount.ToString()}, {"Volume", FormatSize(b.TotalSize)}, {"VolumeOctets", b.TotalSize.ToString()},
                            {"Pct", (tot > 0 ? Math.Round((b.TotalSize / (double)tot) * 100.0, 1) : 0.0) + " %"}
                        }).ToList();
                    },
                    delegate(List<Dictionary<string, string>> rows)
                    {
                        ExportCsvFrench(rows, new string[] { "TrancheAge","Fichiers","Volume","VolumeOctets","Pct" }, "TreeGauge_Age_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
                    }, null);
            };

            var bTop = Ctrl<Button>("BtnHubCsvTop100");
            if (bTop != null) bTop.Click += delegate
            {
                if (_activeNode == null) return;
                var node = _activeNode;
                RunTabComputeAsync<List<Dictionary<string, string>>>(
                    "ExportsIA", "Export CSV Top 100", "csvtop|" + node.FullPath + "|" + DateTime.UtcNow.Ticks, node.Name, false, node.TotalFilesCount,
                    delegate
                    {
                        return Top100Engine.BuildTopFiles(node, 100).Select(t => new Dictionary<string, string>
                        {
                            {"Rang", t.Rank.ToString()}, {"Nom", t.Name}, {"Taille", t.SizeStr}, {"TailleOctets", t.RawSize.ToString()}, {"Modifie", t.ModifStr}, {"DernierAcces", t.AccessStr}, {"Chemin", t.FullPath}
                        }).ToList();
                    },
                    delegate(List<Dictionary<string, string>> rows)
                    {
                        ExportCsvFrench(rows, new string[] { "Rang","Nom","Taille","TailleOctets","Modifie","DernierAcces","Chemin" }, "TreeGauge_Top100_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
                    }, null);
            };

            var bOwn = Ctrl<Button>("BtnHubCsvOwners");
            if (bOwn != null) bOwn.Click += delegate
            {
                if (_activeNode == null) return;
                var node = _activeNode;
                string pMode = GetOwnerPersonMode();
                int coldY = GetOwnerColdYears();
                bool useAcc = GetHubUseAccessDateMode();
                RunTabComputeAsync<List<Dictionary<string, string>>>(
                    "ExportsIA", "Export CSV Propriétaires", "csvown|" + node.FullPath + "|" + DateTime.UtcNow.Ticks, node.Name, true, node.TotalFilesCount,
                    delegate
                    {
                        return OwnersEngine.BuildOwnerQuotas(node, coldY, pMode, useAcc).Select(r => new Dictionary<string, string>
                        {
                            {"Utilisateur", r.Owner}, {"DernierEnregistrement", r.LastEditorDisplay ?? "—"}, {"Fichiers", r.FilesCount.ToString()}, {"Volume", r.SizeStr}, {"VolumeOctets", r.RawSize.ToString()},
                            {"PctTotal", r.PctStr}, {"FichiersInactifs", r.ColdFilesCount.ToString()}, {"VolumeInactif", r.ColdSizeStr}, {"PctInactif", r.ColdPctStr}, {"PlusAncien", r.OldestStr}
                        }).ToList();
                    },
                    delegate(List<Dictionary<string, string>> rows)
                    {
                        ExportCsvFrench(rows, new string[] { "Utilisateur","DernierEnregistrement","Fichiers","Volume","VolumeOctets","PctTotal","FichiersInactifs","VolumeInactif","PctInactif","PlusAncien" }, "TreeGauge_Proprietaires_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
                    }, null);
            };

            var bCost = Ctrl<Button>("BtnHubCsvCost");
            if (bCost != null) bCost.Click += delegate
            {
                if (_activeNode == null) return;
                var node = _activeNode;
                var snap = CaptureReportUiSnapshot();
                RunTabComputeAsync<List<Dictionary<string, string>>>(
                    "ExportsIA",
                    "Export CSV Simulation",
                    "csvcost|" + node.FullPath + "|" + DateTime.UtcNow.Ticks,
                    node.Name,
                    false,
                    node.TotalFilesCount,
                    delegate { return BuildCostScenarioCsvRows(node, snap); },
                    delegate(List<Dictionary<string, string>> rows)
                    {
                        if (rows == null || rows.Count == 0) return;
                        ExportCsvFrench(rows, new string[] { "Scenario","TarifEurGoMois","PartActiveEurAn","PartArchiveEurAn","TotalEurMois","TotalEurAn","GainVsFilerEurAn" }, "TreeGauge_Simulation_Couts_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
                    },
                    null);
            };

            var bArch = Ctrl<Button>("BtnHubCsvArchive");
            if (bArch != null) bArch.Click += delegate
            {
                if (_activeNode == null) return;
                var node = _activeNode;
                var cmb = Ctrl<ComboBox>("CmbArchThreshold");
                var sel = cmb != null ? cmb.SelectedItem as ComboBoxItem : null;
                int yrs = 2; if (sel != null && sel.Tag != null) int.TryParse(Convert.ToString(sel.Tag), out yrs);
                bool useAcc = GetHubUseAccessDateMode();
                RunTabComputeAsync<List<Dictionary<string, string>>>(
                    "ExportsIA", "Export CSV Archivage", "csvarch|" + node.FullPath + "|" + DateTime.UtcNow.Ticks, node.Name, false, node.TotalFilesCount,
                    delegate
                    {
                        var rep = ArchiveReportEngine.BuildReport(node, yrs, useAcc);
                        return rep.EligibleFiles.Select(f => new Dictionary<string, string>
                        {
                            {"Nom", f.Name}, {"Extension", f.Extension}, {"Taille", f.SizeStr}, {"TailleOctets", f.RawSize.ToString()}, {"Inactivite", f.AgeStr}, {"Modifie", f.ModifStr}, {"Chemin", f.FullPath}
                        }).ToList();
                    },
                    delegate(List<Dictionary<string, string>> rows)
                    {
                        ExportCsvFrench(rows, new string[] { "Nom","Extension","Taille","TailleOctets","Inactivite","Modifie","Chemin" }, "TreeGauge_Archivage_Eligibles_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
                    }, null);
            };

            var bAnom = Ctrl<Button>("BtnHubCsvAnomalies");
            if (bAnom != null) bAnom.Click += delegate
            {
                if (_activeNode == null) return;
                var node = _activeNode;
                RunTabComputeAsync<List<Dictionary<string, string>>>(
                    "ExportsIA", "Export CSV Anomalies", "csvanom|" + node.FullPath + "|" + DateTime.UtcNow.Ticks, node.Name, false, node.TotalFilesCount,
                    delegate
                    {
                        var res = AnomaliesEngine.BuildAnomalies(node);
                        return res.Items.Select(a => new Dictionary<string, string>
                        {
                            {"Categorie", a.CategoryLabel}, {"Nom", a.Name}, {"Taille", a.SizeStr}, {"Longueur", a.PathLength.ToString()}, {"Modifie", a.ModifStr}, {"Chemin", a.FullPath}
                        }).ToList();
                    },
                    delegate(List<Dictionary<string, string>> rows)
                    {
                        ExportCsvFrench(rows, new string[] { "Categorie","Nom","Taille","Longueur","Modifie","Chemin" }, "TreeGauge_Anomalies_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
                    }, null);
            };

            var bDup = Ctrl<Button>("BtnHubCsvDuplicates");
            if (bDup != null) bDup.Click += delegate
            {
                if (_dupAllGroups == null || _dupAllGroups.Count == 0) { MessageBox.Show("Lancez d'abord une recherche dans l'onglet Doublons.", "TreeGauge 1.0.0", MessageBoxButton.OK, MessageBoxImage.Information); return; }
                var rows = new List<Dictionary<string, string>>();
                int gid = 0;
                foreach (var g in _dupAllGroups)
                {
                    gid++;
                    foreach (var e in g.Entries)
                        rows.Add(new Dictionary<string, string> { {"GroupeId", gid.ToString()}, {"Nom", g.Name}, {"Taille", FormatSize(g.FileSize)}, {"TailleOctets", g.FileSize.ToString()}, {"Modifie", e.ModifStr}, {"Chemin", e.FullPath} });
                }
                ExportCsvFrench(rows, new string[] { "GroupeId","Nom","Taille","TailleOctets","Modifie","Chemin" }, "TreeGauge_Doublons_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv");
            };

            var bDiff = Ctrl<Button>("BtnHubCsvDiff");
            if (bDiff != null) bDiff.Click += delegate
            {
                if (_currentDiffResult == null) { MessageBox.Show("Lancez d'abord une comparaison dans l'onglet Comparaison.", "TreeGauge 1.0.0", MessageBoxButton.OK, MessageBoxImage.Information); return; }
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmm");
                var rows = _currentDiffResult.FolderRows.Where(r => r.StatusCode != "Unchanged").Select(r => new Dictionary<string, string>
                {
                    {"Etat", r.StatusLabel}, {"DossierRelatif", r.DisplayPath}, {"TailleA", r.SizeAStr}, {"TailleB", r.SizeBStr},
                    {"DeltaOctets", r.DeltaRawSize.ToString()}, {"PctVariation", r.DeltaPctStr}, {"DeltaFichiers", r.DeltaFiles.ToString()}
                }).ToList();
                ExportCsvFrench(rows, new string[] { "Etat","DossierRelatif","TailleA","TailleB","DeltaOctets","PctVariation","DeltaFichiers" }, "TreeGauge_Diff_Dossiers_" + stamp + ".csv");
            };

            var bCardAudit = Ctrl<Button>("BtnHubCardAuditLog");
            if (bCardAudit != null) bCardAudit.Click += delegate { OpenDeleteAuditLog(); };

            var bSnap = Ctrl<Button>("BtnHubSaveSnapshot");
            if (bSnap != null) bSnap.Click += delegate
            {
                var origSnap = Ctrl<Button>("BtnSaveSnapshot");
                if (origSnap != null && origSnap.IsEnabled)
                    origSnap.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
        }
    }
}
