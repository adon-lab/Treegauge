using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using TreeGaugeCore;

namespace TreeGaugeWpf
{
    internal partial class AppController
    {
        private Dictionary<string, object> _i18nBundle;
        private Dictionary<string, string> _uiStaticFrToEn = new Dictionary<string, string>(StringComparer.Ordinal);
        private Dictionary<string, string> _uiStaticEnToFr = new Dictionary<string, string>(StringComparer.Ordinal);

        internal void LoadI18nBundle()
        {
            try
            {
                string json = Program.LoadEmbeddedText("TreeGauge.I18nBundle.json");
                _i18nBundle = _jsonSer.Deserialize<Dictionary<string, object>>(json);
                var stMap = GetSubDict(_i18nBundle, "UiStaticFrToEn");
                if (stMap != null)
                {
                    foreach (var kv in stMap)
                    {
                        string v = Convert.ToString(kv.Value ?? "");
                        _uiStaticFrToEn[kv.Key] = v;
                        if (!_uiStaticEnToFr.ContainsKey(v)) _uiStaticEnToFr[v] = kv.Key;
                    }
                }
            }
            catch { _i18nBundle = new Dictionary<string, object>(); }
        }

        private static Dictionary<string, object> GetSubDict(Dictionary<string, object> d, string key)
        {
            object o;
            return (d != null && d.TryGetValue(key, out o)) ? (o as Dictionary<string, object>) : null;
        }

        internal string GetT(string key, params object[] fmtArgs)
        {
            var ext = GetSubDict(_i18nBundle, "I18nExt");
            var langDict = GetSubDict(ext, _uiLanguage);
            var frDict = GetSubDict(ext, "fr");
            string tpl = GetDictStr(langDict, key, null);
            if (tpl == null) tpl = GetDictStr(frDict, key, key);
            if (fmtArgs != null && fmtArgs.Length > 0)
            {
                try { return string.Format(tpl, fmtArgs); } catch { }
            }
            return tpl;
        }

        internal static bool IsNet8Runtime()
        {
            return Environment.Version.Major >= 8;
        }

        internal string GetExtraStr(string key, string fallback)
        {
            var ext = GetSubDict(_i18nBundle, "I18nExtended");
            var langDict = GetSubDict(ext, _uiLanguage) ?? GetSubDict(ext, "fr");
            return GetDictStr(langDict, key, fallback);
        }

        internal void UpdateIntegrityWarningBanner()
        {
            var banner = Ctrl<UIElement>("IntegrityWarningBanner");
            if (banner == null) return;
            if (_integrityWarnings.Count > 0)
            {
                SetText("LblIntegrityWarning", GetT("IntegrityBanner", string.Join(", ", _integrityWarnings.Distinct().ToArray())));
                banner.Visibility = Visibility.Visible;
            }
            else banner.Visibility = Visibility.Collapsed;
        }

        internal void UpdateSummaryBarEmpty()
        {
            SetText("LblSumSize", GetT("KpiSize", "—"));
            SetText("LblSumFiles", GetT("KpiFiles", "—"));
            SetText("LblSumFolders", GetT("KpiFolders", "—"));
            SetText("LblSumModif", GetT("KpiModif", "—"));
            SetText("LblSumAccess", GetT("KpiAccess", "—"));
            SetText("LblSumOwner", GetT("KpiOwner", "—"));
        }

        private void ApplyKpiTooltips(string langCode)
        {
            bool en = (langCode == "en");
            var tips = new Tuple<string, string>[]
            {
                Tuple.Create("LblSumSize", en ? "Total size of the currently selected folder (read-only indicator)" : "Taille totale du dossier sélectionné (indicateur informatif non cliquable)"),
                Tuple.Create("LblSumFiles", en ? "Total number of files in the selected folder (read-only indicator)" : "Nombre total de fichiers dans le dossier sélectionné (indicateur informatif)"),
                Tuple.Create("LblSumFolders", en ? "Total number of subfolders in the selected folder (read-only indicator)" : "Nombre total de sous-dossiers dans le dossier sélectionné (indicateur informatif)"),
                Tuple.Create("LblSumModif", en ? "Most recent modification date in the selected folder (read-only indicator)" : "Date de dernière modification du dossier sélectionné (indicateur informatif)"),
                Tuple.Create("LblSumAccess", en ? "Most recent access date in the selected folder (read-only indicator)" : "Date de dernier accès du dossier sélectionné (indicateur informatif)"),
                Tuple.Create("LblSumOwner", en ? "Windows NTFS owner of the selected folder (read-only indicator)" : "Propriétaire NTFS Windows du dossier sélectionné (indicateur informatif)")
            };
            foreach (var t in tips)
            {
                var fe = Ctrl<FrameworkElement>(t.Item1);
                if (fe != null) fe.ToolTip = t.Item2;
            }
            var cmbTh = Ctrl<ComboBox>("CmbThemeMode");
            if (cmbTh != null)
            {
                cmbTh.ToolTip = en
                    ? "Choose interface theme (Auto Windows, Light, Dark, or Full Custom Color)"
                    : "Choisir le thème de l'interface (Auto Windows, Clair, Sombre ou Couleur personnalisée complète)";
                foreach (object item in cmbTh.Items)
                {
                    var ci = item as ComboBoxItem;
                    if (ci == null || ci.Tag == null) continue;
                    string tag = Convert.ToString(ci.Tag);
                    if (tag == "System") ci.Content = en ? "🖥 Auto (Windows)" : "🖥 Auto (Windows)";
                    else if (tag == "Light") ci.Content = en ? "☀ Light" : "☀ Clair";
                    else if (tag == "Dark") ci.Content = en ? "🌙 Dark" : "🌙 Sombre";
                    else if (tag == "Custom") ci.Content = en ? "🎨 Custom Color" : "🎨 Personnalisé";
                }
            }
            var btnCust = Ctrl<Button>("BtnCustomThemeColor");
            if (btnCust != null)
                btnCust.ToolTip = en
                    ? "Customize the full color of the entire interface (free palette with guaranteed readable contrast)"
                    : "Personnaliser complètement la couleur de toute l'interface (palette libre avec contraste lisible garanti)";
            var cmbFs = Ctrl<ComboBox>("CmbFontSize");
            if (cmbFs != null)
            {
                cmbFs.ToolTip = en
                    ? "Choose interface font size (Small, Normal, Large, Extra Large)"
                    : "Choisir la taille de police de l'interface (Petite, Normale, Grande, Très grande)";
                foreach (object item in cmbFs.Items)
                {
                    var ci = item as ComboBoxItem;
                    if (ci == null || ci.Tag == null) continue;
                    string tag = Convert.ToString(ci.Tag);
                    if (tag == "Small") ci.Content = en ? "Aa Small" : "Aa Petite";
                    else if (tag == "Normal") ci.Content = en ? "Aa Normal" : "Aa Normale";
                    else if (tag == "Large") ci.Content = en ? "Aa Large" : "Aa Grande";
                    else if (tag == "XLarge") ci.Content = en ? "Aa Extra Large" : "Aa Très grande";
                }
            }
            var rbTm = Ctrl<RadioButton>("RbChartTreemap");
            if (rbTm != null)
                rbTm.Content = en ? "3D Map (Extensions)" : "Carte 3D (Extensions)";
            var btnTopAud = Ctrl<Button>("BtnTopAuditReport");
            if (btnTopAud != null)
                btnTopAud.ToolTip = en ? "Audit report: view recent operations & purge log" : "Rapport d'audit : consulter les opérations récentes et purger le journal";
            var lblTopAud = Ctrl<TextBlock>("LblTopAuditReport");
            if (lblTopAud != null) lblTopAud.Text = en ? "Audit" : "Audit";
            var btnQH = Ctrl<Button>("BtnQuickToolHelp");
            if (btnQH != null)
                btnQH.ToolTip = en ? "Tips & guide for the active tool (F1)" : "Tips & guide de l'outil actif (F1)";
            var lblQH = Ctrl<TextBlock>("LblQuickToolHelp");
            if (lblQH != null) lblQH.Text = en ? "Tips" : "Tips";
            var btnHC = Ctrl<Button>("BtnHelpCost");
            if (btnHC != null) btnHC.Content = en ? "? Guide" : "? Guide";
            var btnPickHub = Ctrl<Button>("BtnHubPickFolder");
            if (btnPickHub != null) btnPickHub.Content = TabHeaderIconFactory.BuildShellIconLabel(WindowsShellIconProvider.GetFolderIcon(), en ? "Choose analyzed folder..." : "Choisir un dossier analysé...", 14);
            var btnBgGo = Ctrl<Button>("BtnTabBgGoTab");
            if (btnBgGo != null) btnBgGo.Content = en ? "👁 View tab" : "👁 Voir l'onglet";
            var btnBgCancel = Ctrl<Button>("BtnTabBgCancel");
            if (btnBgCancel != null) btnBgCancel.Content = en ? "⏹ Stop" : "⏹ Arrêter";
            var btnBgToastGo = Ctrl<Button>("BtnTabBgToastGoTab");
            if (btnBgToastGo != null) btnBgToastGo.Content = en ? "👁 View tab" : "👁 Voir l'onglet";
            var btnHR = Ctrl<Button>("BtnHelpAiDisclaimer");
            if (btnHR != null) btnHR.Content = en ? "ℹ Clause & privacy" : "ℹ Clause & confidentialité";
            var btnHB = Ctrl<Button>("BtnHelpExportsBestPractices");
            if (btnHB != null) btnHB.Content = en ? "📘 Best practices & Guide" : "📘 Bonnes pratiques & Guide";
            UpdateTreemapZoomUi();
        }

        internal void WireI18nAndHelpEvents()
        {
            foreach (string cn in new string[] { "CmbLanguage", "CmbAideLanguage" })
            {
                var cb = Ctrl<ComboBox>(cn);
                if (cb != null) cb.SelectionChanged += delegate
                {
                    if (_isUpdatingLangCombo) return;
                    var ci = cb.SelectedItem as ComboBoxItem;
                    if (ci != null && ci.Tag != null) ApplyLanguage(Convert.ToString(ci.Tag), true);
                };
            }

            foreach (var pair in new Tuple<string, string>[] {
                Tuple.Create("BtnChgAll", "All"),
                Tuple.Create("BtnChgPerf", "Perf"),
                Tuple.Create("BtnChgCost", "Cost"),
                Tuple.Create("BtnChgUi", "UI"),
                Tuple.Create("BtnChgExport", "Export")
            })
            {
                var b = Ctrl<Button>(pair.Item1);
                string cat = pair.Item2;
                if (b != null) b.Click += delegate { _changelogCategory = cat; RenderChangelogTab(); };
            }

            var txtChg = Ctrl<TextBox>("TxtChangelogFilter");
            if (txtChg != null) txtChg.TextChanged += delegate { RenderChangelogTab(); };
        }

        internal void ApplyStaticUiTranslations(string langCode)
        {
            var map = langCode == "en" ? _uiStaticFrToEn : _uiStaticEnToFr;
            var q = new Queue<object>();
            q.Enqueue(MainWindow);
            while (q.Count > 0)
            {
                object cur = q.Dequeue();
                string repl;
                var tb = cur as TextBlock;
                if (tb != null && !string.IsNullOrEmpty(tb.Text) && map.TryGetValue(tb.Text, out repl)) tb.Text = repl;
                var hcc = cur as HeaderedContentControl;
                if (hcc != null && hcc.Header is string && map.TryGetValue((string)hcc.Header, out repl)) hcc.Header = repl;
                var cc = cur as ContentControl;
                if (cc != null && cc.Content is string && map.TryGetValue((string)cc.Content, out repl)) cc.Content = repl;
                var cb = cur as ComboBox;
                if (cb != null)
                {
                    foreach (object it in cb.Items)
                    {
                        var ci = it as ComboBoxItem;
                        if (ci != null && ci.Content is string && map.TryGetValue((string)ci.Content, out repl)) ci.Content = repl;
                    }
                }
                var dep = cur as DependencyObject;
                if (dep != null)
                {
                    foreach (object ch in LogicalTreeHelper.GetChildren(dep))
                        if (ch != null) q.Enqueue(ch);
                }
            }
        }

        internal void ApplyLanguage(string langCode, bool savePref)
        {
            if (langCode != "fr" && langCode != "en") langCode = "fr";
            _uiLanguage = langCode;
            ApplyStaticUiTranslations(langCode);

            var i18n = GetSubDict(_i18nBundle, "I18n");
            var pack = GetSubDict(i18n, langCode) ?? GetSubDict(i18n, "fr");
            if (pack != null)
            {
                // Tab headers (icônes couleur façon TreeSize + libellé FR/EN)
                var tabsMap = GetSubDict(pack, "Tabs");
                var tc = Ctrl<TabControl>("MainTabs");
                if (tc != null && tabsMap != null)
                {
                    foreach (object obj in tc.Items)
                    {
                        var ti = obj as TabItem;
                        if (ti != null && ti.Tag != null)
                        {
                            string tag = Convert.ToString(ti.Tag);
                            string hdr = GetDictStr(tabsMap, tag, null);
                            if (hdr == null && tag == "ExportsIA") hdr = GetDictStr(tabsMap, "ExportsAi", null);
                            if (hdr != null) ti.Header = TabHeaderIconFactory.BuildTabHeader(tag, hdr);
                        }
                    }
                }

                // Controls
                var ctrlMap = GetSubDict(pack, "Controls");
                if (ctrlMap != null)
                {
                    foreach (var kv in ctrlMap)
                    {
                        object el;
                        if (!_controls.TryGetValue(kv.Key, out el) || el == null) continue;
                        string val = Convert.ToString(kv.Value ?? "");
                        var tb = el as TextBlock; if (tb != null) { tb.Text = val; continue; }
                        var cc = el as ContentControl; if (cc != null) { cc.Content = val; continue; }
                        var hcc = el as HeaderedContentControl; if (hcc != null) { hcc.Header = val; continue; }
                    }
                }

                // Tooltips
                var tipMap = GetSubDict(pack, "Tooltips");
                if (tipMap != null)
                {
                    foreach (var kv in tipMap)
                    {
                        var fe = Ctrl<FrameworkElement>(kv.Key);
                        if (fe != null) fe.ToolTip = Convert.ToString(kv.Value ?? "");
                    }
                }
            }

            // Extended DataGrid column headers (under I18nExt.<lang>.Grids)
            var ext = GetSubDict(_i18nBundle, "I18nExt");
            var ep = GetSubDict(ext, langCode) ?? GetSubDict(ext, "fr");
            var gridsMap = GetSubDict(ep, "Grids");
            if (gridsMap != null)
            {
                foreach (var kv in gridsMap)
                {
                    var dg = Ctrl<DataGrid>(kv.Key);
                    var arr = kv.Value as IList;
                    if (dg != null && arr != null)
                    {
                        for (int i = 0; i < arr.Count && i < dg.Columns.Count; i++)
                        {
                            if (dg.Columns[i].Header is UIElement) continue;
                            dg.Columns[i].Header = Convert.ToString(arr[i] ?? "");
                        }
                    }
                }
            }

            // Extended UI labels & tooltips
            var extDict = GetSubDict(_i18nBundle, "I18nExtended");
            var vp = GetSubDict(extDict, langCode) ?? GetSubDict(extDict, "fr");
            if (vp != null)
            {
                var tabOwn = GetDictStr(vp, "TabOwners", null);
                var tc = Ctrl<TabControl>("MainTabs");
                if (tc != null)
                {
                    foreach (object obj in tc.Items)
                    {
                        var ti = obj as TabItem;
                        if (ti == null) continue;
                        string tg = Convert.ToString(ti.Tag ?? "");
                        if (tg == "Proprietaires" && tabOwn != null) ti.Header = TabHeaderIconFactory.BuildTabHeader("Proprietaires", tabOwn);
                        else if (tg == "Cout") ti.Header = TabHeaderIconFactory.BuildTabHeader("Cout", "Simulation");
                        else if (tg == "Archivage") ti.Header = TabHeaderIconFactory.BuildTabHeader("Archivage", langCode == "en" ? "Archiving" : "Archivage");
                    }
                }
                SetText("LblBtnTop100OpenFolder", langCode == "en" ? "Open folder" : "Ouvrir le dossier");
                SetText("LblOwnersCold", langCode == "en" ? "Period:" : "Période :");
                var cmbOwnCold = Ctrl<ComboBox>("CmbOwnerColdYears");
                if (cmbOwnCold != null)
                {
                    foreach (object obj in cmbOwnCold.Items)
                    {
                        var ci = obj as ComboBoxItem;
                        if (ci == null || ci.Tag == null) continue;
                        string tg = Convert.ToString(ci.Tag);
                        if (tg == "0") ci.Content = langCode == "en" ? "All files" : "Tous les fichiers";
                        else if (tg == "1") ci.Content = langCode == "en" ? "> 1 year" : "> 1 an";
                        else if (tg == "2") ci.Content = langCode == "en" ? "> 2 years" : "> 2 ans";
                        else if (tg == "3") ci.Content = langCode == "en" ? "> 3 years" : "> 3 ans";
                        else if (tg == "5") ci.Content = langCode == "en" ? "> 5 years" : "> 5 ans";
                    }
                }
                var dgOwnCols = Ctrl<DataGrid>("OwnersGrid");
                var ownColArr = vp.ContainsKey("OwnersCols") ? vp["OwnersCols"] as IList : null;
                if (dgOwnCols != null && ownColArr != null)
                {
                    for (int i = 0; i < ownColArr.Count && i < dgOwnCols.Columns.Count; i++)
                    {
                        if (dgOwnCols.Columns[i].Header is UIElement) continue;
                        dgOwnCols.Columns[i].Header = Convert.ToString(ownColArr[i] ?? "");
                    }
                }
                SetText("LblArchFilesTitle", langCode == "en" ? "Eligible individual files" : "Fichiers individuels éligibles");
                ApplyContextMenuShellIcons();
                SetText("LblArchRecTopNLbl", langCode == "en" ? "Show:" : "Afficher :");
                SetText("LblArchRecCustomNLbl", langCode == "en" ? "Custom:" : "Libre :");
                SetText("LblArchExtLbl", langCode == "en" ? "File type:" : "Type de fichier :");
                SetText("LblBtnArchMirrorWizard", langCode == "en" ? "Guided Safe Archiving (4 Steps)" : "Assistant d'archivage guidé (4 étapes)");
                SetText("LblBtnArchRestoreWizard", langCode == "en" ? "Guided Safe Restore (4 Steps)" : "Assistant de restauration guidé (4 étapes)");
                SetText("LblBtnArchHistory", langCode == "en" ? "Archiving History" : "Historique des archivages");
                var btnArchHist = Ctrl<FrameworkElement>("BtnArchHistory");
                if (btnArchHist != null) btnArchHist.ToolTip = langCode == "en"
                    ? "View complete history and follow-up registry of all archiving runs, simulations, and restores (cumulative volume, reclaimed space, HTML index & 1-click restore)"
                    : "Consulter l'historique complet et le suivi de tous les archivages, simulations et restaurations (volume cumulé, espace libéré, index HTML et restauration en 1 clic)";
                var btnResWiz = Ctrl<FrameworkElement>("BtnArchRestoreWizard");
                if (btnResWiz != null) btnResWiz.ToolTip = langCode == "en"
                    ? "Open the 4-step Guided Safe Restore Assistant: CSV manifest, local/network target (USB blocked), copy-only restore, and final SHA-256 verification"
                    : "Ouvrir l'assistant de restauration guidé en 4 étapes : manifeste CSV, destination locale/réseau (USB bloqué), copie sécurisée et validation SHA-256 finale";
                var btnFullF = Ctrl<FrameworkElement>("BtnArchFullFolder");
                if (btnFullF != null) btnFullF.ToolTip = langCode == "en"
                    ? "Pick any full folder to archive (Copy, ZIP or Azure Storage)"
                    : "Choisir manuellement un dossier complet à archiver (Copier, ZIP ou Azure Storage)";
                var chkSha = Ctrl<CheckBox>("ChkDupSha256"); if (chkSha != null) chkSha.Content = GetDictStr(vp, "ChkDupSha256", "Contenu réel (SHA-256)");
                var tipP = GetSubDict(pack, "Tooltips");
                if (tipP != null)
                {
                    foreach (string pfx in new string[] { "BtnOwnerFiles", "BtnArchRec", "BtnExtFiles", "BtnAgeFiles" })
                    {
                        var f = Ctrl<FrameworkElement>(pfx + "First"); if (f != null) f.ToolTip = GetDictStr(tipP, "BtnDetailsFirst", "Première page");
                        var pr = Ctrl<FrameworkElement>(pfx + "Prev"); if (pr != null) pr.ToolTip = GetDictStr(tipP, "BtnDetailsPrev", "Page précédente");
                        var nx = Ctrl<FrameworkElement>(pfx + "Next"); if (nx != null) nx.ToolTip = GetDictStr(tipP, "BtnDetailsNext", "Page suivante");
                        var la = Ctrl<FrameworkElement>(pfx + "Last"); if (la != null) la.ToolTip = GetDictStr(tipP, "BtnDetailsLast", "Dernière page");
                    }
                }
            }

            // Sync language ComboBoxes
            _isUpdatingLangCombo = true;
            try
            {
                foreach (string cn in new string[] { "CmbLanguage", "CmbAideLanguage" })
                {
                    var cb = Ctrl<ComboBox>(cn);
                    if (cb == null) continue;
                    for (int i = 0; i < cb.Items.Count; i++)
                    {
                        var ci = cb.Items[i] as ComboBoxItem;
                        if (ci != null && string.Equals(Convert.ToString(ci.Tag), langCode, StringComparison.OrdinalIgnoreCase))
                        { cb.SelectedIndex = i; break; }
                    }
                }
            }
            finally { _isUpdatingLangCombo = false; }

            ApplyKpiTooltips(langCode);
            RenderExportsAiHubTab(_activeNode);
            if (MainWindow != null && MainWindow.IsVisible)
            {
                RenderAideTab(langCode);
                RenderChangelogTab();
            }
            if (_activeNode != null) UpdateSummaryBar(_activeNode);
            else UpdateSummaryBarEmpty();
            UpdateArchiveRecommendationsView();
            UpdateAnomaliesCategoryLabels(_cachedAnomResult);
            if (savePref) SaveUserPreferences();
        }

        internal void RenderAideTab(string langCode)
        {
            var container = Ctrl<StackPanel>("AideDynamicCardsPanel");
            if (container == null) return;
            container.Children.Clear();

            bool en = (langCode == "en");
            bool isNet8 = IsNet8Runtime();
            string rtBadge = isNet8 ? ".NET 8" : ".NET Framework 4.8";

            // Header & About card texts
            SetText("LblAideTitle", en
                ? ("TreeGauge 1.0.0 (" + rtBadge + ") — Complete User Guide & Security Reference")
                : ("TreeGauge 1.0.0 (" + rtBadge + ") — Guide d'utilisation complet & Référence Sécurité"));
            SetText("LblAideSubtitle", en
                ? ("High-performance modular " + rtBadge + " WPF disk space analyzer without admin rights for local drives, SMB network shares and SharePoint / OneDrive libraries.")
                : ("Analyseur d'espace disque haute performance en " + rtBadge + " WPF natif sans droits administrateur pour lecteurs locaux, partages réseau SMB et bibliothèques SharePoint / OneDrive."));
            SetText("LblAideLangLabel", en ? "🌐 Language:" : "🌐 Langue :");
            SetText("LblAboutTitle", en ? "© About & Legal Notice" : "© À propos & Mentions légales");
            SetText("LblAboutCopyright", en ? "© 2026 Arnaud Donne. All rights reserved." : "© 2026 Arnaud Donne. Tous droits réservés.");
            SetText("LblAboutAiNote", en
                ? "Software designed and developed with the assistance of artificial intelligence technologies."
                : "Logiciel conçu et développé avec l'assistance de technologies d'intelligence artificielle.");
            SetText("LblAboutRights", en
                ? "Any unauthorized reproduction, modification or redistribution of this software or its components is prohibited."
                : "Toute reproduction, modification ou redistribution non autorisée de ce logiciel ou de ses composants est interdite.");

            // =========================================================================
            // CARD 1 : QUICK START, SETTINGS, THEME / FONT SIZE & AUDIT
            // =========================================================================
            var c1 = AddAideCard(container, "QuickStart", en
                ? "1. Quick Start, Settings, Themes, Font Size & Audit"
                : "1. Démarrage rapide, Réglages, Thèmes, Police & Audit");
            if (en)
            {
                AddAideBullet(c1, "1. Mandatory Default Export Folder (1st launch)", "On first startup, TreeGauge requires a single Default Storage Folder where all exports (HTML reports, CSVs, Word .docx AI packs, Full Audit Bundles and TreeGauge_DeleteAudit.csv) are saved cleanly.");
                AddAideBullet(c1, "2. Toolbar Theme, Custom Color, Font Size & Audit", "Switch Auto Windows / Light / Dark / Custom Color and global Font Size (Small 90% to Extra Large 124%) directly on the main toolbar. The top Audit button opens a searchable viewer of recent operations with 1-click Purge (summary mode: 1 line per archiving batch + automatic ZIP rotation > 5 MB).");
                AddAideBullet(c1, "3. Select a target & non-blocking background engine", "Pick a local drive, type/browse a local or UNC network folder (\\\\server\\share), or click « SharePoint » (synced OneDrive or WebView2 SSO Turbo). Heavy tabs and AI exports run in the background without freezing TreeGauge.");
                AddAideBullet(c1, "4. Contextual Tips (F1) & synchronized navigation", "Click the Tips button (or press F1) from any tab to open the dedicated guide for the active tool. Clicking any folder in the left tree synchronizes all tabs and the 6 live KPI pills.");
            }
            else
            {
                AddAideBullet(c1, "1. Dossier d'export obligatoire (1er lancement)", "Au premier démarrage, TreeGauge demande un dossier unique de stockage pour tous vos exports (rapports HTML, CSV, packs Word .docx Copilot, Packs Audit Complet et journal TreeGauge_DeleteAudit.csv).");
                AddAideBullet(c1, "2. Barre principale : Thème, Couleur perso, Police & Audit", "Changez le thème (Auto Windows / Clair / Sombre / Couleur personnalisée) et la taille de police globale (90 % à 124 %) directement sur la barre principale. Le bouton Audit en haut ouvre un visualiseur filtrable des opérations avec purge en 1 clic (mode synthèse 1 ligne/lot + rotation ZIP auto > 5 Mo).");
                AddAideBullet(c1, "3. Choisir une cible & traitements non bloquants", "Sélectionnez un lecteur local, un dossier/partage SMB (\\\\serveur\\partage) ou « SharePoint » (OneDrive synchronisé ou mode Turbo WebView2 SSO). Tous les onglets lourds et exports IA s'exécutent en arrière-plan sans figer l'interface.");
                AddAideBullet(c1, "4. Tips contextuels (F1) & navigation synchronisée", "Cliquez sur le bouton Tips (ou appuyez sur F1) depuis n'importe quel onglet pour ouvrir son guide dédié. Un clic dans l'arborescence de gauche synchronise tous les onglets et les 6 pastilles KPI.");
            }

            // =========================================================================
            // CARD 2 : COMPLETE GUIDE TO ALL 15 TABS (COLOR VECTOR ICONS)
            // =========================================================================
            var c2 = AddAideCard(container, "TabsGuide", en
                ? "2. Complete Guide to All 15 Tabs"
                : "2. Guide complet des 15 onglets");
            var tabRows = en ? new Tuple<string, string, string>[]
            {
                Tuple.Create("Graphique", "Chart", "Interactive visualizations of the selected folder: 3D Bar chart, 3D Pie chart (1st click explodes slice, 2nd click enters folder) and 3D cushioned Treemap (mouse-wheel zoom 100% -> 1000%, up to 48 extensions)."),
                Tuple.Create("Details", "Details", "Full paginated listing of subfolders and files with checkboxes, sorting, Size/Age heatmaps, horizontal scroll for long paths and full right-click menu."),
                Tuple.Create("Extensions", "Extensions", "Breakdown by exact extension or file family (Images, Videos, Documents, Archives, Code…). Click any row to display its files below."),
                Tuple.Create("Age", "File Age", "3D distribution across 7 customizable age brackets (Last Modified or Last Accessed). Click any bar to inspect matching files."),
                Tuple.Create("Proprietaires", "Owners", "Non-blocking background analysis showing both Owner (Creator) and « Last Saved By » (person's name), « All files » period option alongside > 1/2/3/5 years, parallel Office reading (up to 10,000 docs), and 100% exact file-count coherence (non-human/system accounts grouped under « (Non identifié / Système) »)."),
                Tuple.Create("Top100", "Top 100", "The 100 largest files in the selected folder (fast PriorityQueue) with horizontal path scroll, checkboxes and right-click actions."),
                Tuple.Create("Historique", "History", "Chronological evolution chart of scanned folders with vector zoom (+ / − / 100%)."),
                Tuple.Create("Cout", "Simulation", "Monthly €/GB/month cost simulation across 5 scenarios with sticky smooth month-by-month slider (0% No archiving -> 1..60 months -> 100% Full), 5 visual views and NetApp governance rule."),
                Tuple.Create("Archivage", "Archiving", "Includes two non-blocking zero-risk 4-step guided wizards (usable alongside active scans): (1) Guided Safe Archiving (copy-only to internal local drive or SMB network share, USB/OneDrive/SharePoint/cloud drives strictly blocked, Before/After Dry-Run Simulation HTML + CSV, timestamped folder, temp-file filter, offline searchable Azure Storage HTML index, CSV + manifest + anomalies, accelerated parallel SHA-256 verification with zero redundant source re-read, and safe source cleanup with empty-folder removal), (2) Guided Safe Restore (CSV manifest, copy-only, parallel triple SHA-256 validation), plus the Archiving History follow-up registry."),
                Tuple.Create("Anomalies", "Anomalies", "Dynamic category checkboxes with live counts (Empty folders, Empty files 0 B, Temp & Office, Paths > 255 chars), full horizontal scroll to read complete long paths, and 100% untruncated CSV export."),
                Tuple.Create("Doublons", "Duplicates", "Compares 1 to 3 folders (Local, SMB, SharePoint) in Fast mode or 3-stage zero-LOH parallel SHA-256 (0% -> 100% progress bar) with 1-click « Keep 1 copy / group »."),
                Tuple.Create("Comparaison", "Comparison", "Loads two signed TreeGauge snapshots (.tgsnap) to inspect added, removed and modified folders/files with exact size and count deltas."),
                Tuple.Create("ExportsIA", "Exports & AI", "Single hub featuring an analyzed-folder picker, explicit Archiving Horizon selector (> 6M / 1Y / 2Y / 3Y / 5Y / 100%), 2 pedagogical Word (.docx) Copilot reports (Full Report & Simplified Report), real-time 0% -> 100% progress bar, Global HTML Report (12 tabs), Full Audit Bundle and untruncated CSVs."),
                Tuple.Create("Changelog", "Changelog", "Complete bilingual searchable release history (FR / EN) with category filters."),
                Tuple.Create("Aide", "Help", "This up-to-date bilingual guide (FR / EN) for TreeGauge 1.0.0 (" + rtBadge + ").")
            } : new Tuple<string, string, string>[]
            {
                Tuple.Create("Graphique", "Graphique", "Visualisations interactives du dossier actif : barres 3D, camembert 3D (1er clic détache, 2e clic ouvre le dossier) et Carte 3D Treemap (zoom molette 100 % → 1 000 %, jusqu'à 48 extensions)."),
                Tuple.Create("Details", "Détails", "Liste paginée complète avec cases à cocher, tri, coloration taille/âge, défilement horizontal pour les chemins longs et menu clic droit complet."),
                Tuple.Create("Extensions", "Extensions", "Répartition par extension ou grande famille (Images, Vidéos, Documents, Archives, Code…). Cliquez une ligne pour lister ses fichiers."),
                Tuple.Create("Age", "Âge des fichiers", "Histogramme 3D sur 7 tranches configurables (Dernière modification ou Dernier accès). Cliquez une barre 3D pour inspecter ses fichiers."),
                Tuple.Create("Proprietaires", "Propriétaires", "Analyse non bloquante avec colonne « Dernier enregistrement » (nom de la personne), option de période « Tous les fichiers » en plus de > 1/2/3/5 ans, lecture Office parallèle (jusqu'à 10 000 docs) et cohérence 100 % exacte du nombre de fichiers (« (Non identifié / Système) » pour les comptes techniques)."),
                Tuple.Create("Top100", "Top 100", "Les 100 plus gros fichiers du dossier actif avec défilement latéral des chemins complets, cases à cocher et menu clic droit."),
                Tuple.Create("Historique", "Historique", "Courbe d'évolution chronologique des dossiers analysés avec zoom vectoriel (+ / − / 100 %)."),
                Tuple.Create("Cout", "Simulation", "Simulation mensuelle (€/Go/mois) sur 5 scénarios avec curseur fluide mois par mois épinglé en haut (0 % → 1..60 mois → 100 % complet), grands graphiques haute lisibilité (5 vues) et règle de gouvernance NetApp."),
                Tuple.Create("Archivage", "Archivage", "Intègre deux assistants guidés non-bloquants en 4 étapes à zéro risque (utilisables en parallèle de vos scans) : (1) Assistant d'archivage guidé (copie sécurisée vers disque local ou partage réseau uniquement, USB/OneDrive/SharePoint/clouds bloqués, simulation Avant/Après HTML + CSV, dossier horodaté, filtre fichiers temporaires, index HTML autonome Azure Storage, CSV + manifeste + anomalies, vérification SHA-256 parallèle accélérée sans double lecture source et suppression sécurisée avec dossiers vides), (2) Assistant de restauration guidé (manifeste CSV, copie uniquement, triple validation SHA-256 parallèle) et le registre d'Historique des archivages."),
                Tuple.Create("Anomalies", "Anomalies", "4 cases à cocher dynamiques avec compteurs en direct (Dossiers vides, Fichiers vides 0 o, Temporaires & Office, Chemins > 255 car.), défilement horizontal complet des chemins longs et export CSV 100 % sans troncature."),
                Tuple.Create("Doublons", "Doublons", "Compare 1 à 3 dossiers (Local, SMB, SharePoint) en mode Rapide ou Contenu réel SHA-256 parallèle (barre 0 % → 100 %, zéro pic RAM) avec sélection automatique (conserver 1 copie)."),
                Tuple.Create("Comparaison", "Comparaison", "Compare deux snapshots signés (.tgsnap) pris à deux dates pour afficher ajouts, suppressions, modifications et deltas exacts."),
                Tuple.Create("ExportsIA", "Exports & IA", "Hub central avec sélecteur de dossier analysé, sélecteur d'Échéance d'archivage explicite (> 6 mois / 1 an / 2 ans / 3 ans / 5 ans / 100 %), 2 rapports Word (.docx) pédagogiques (Rapport complet & Rapport simplifié), barre de progression réelle 0 % → 100 %, Rapport HTML 12 onglets, Pack Complet et CSV sans troncature."),
                Tuple.Create("Changelog", "Changelog", "Historique complet et filtrable (FR / EN) de toutes les versions de TreeGauge."),
                Tuple.Create("Aide", "Aide", "Ce guide pratique bilingue (Français / Anglais) mis à jour pour TreeGauge 1.0.0 (" + rtBadge + ").")
            };
            AddAideIconTwoColTable(c2, tabRows, 165);

            // =========================================================================
            // CARD 3 : SIMPLIFIED EXPORTS & 2 PEDAGOGICAL WORD (.DOCX) AI REPORTS
            // =========================================================================
            var c3 = AddAideCard(container, "ExportsIA", en
                ? "3. « Exports & AI » Hub — 2 Pedagogical Word (.docx) Copilot Reports & Privacy"
                : "3. Hub « Exports & IA » — 2 Rapports Word (.docx) Pédagogiques & Confidentialité");
            if (en)
            {
                AddAideBullet(c3, "Analyzed folder & explicit Archiving Horizon", "Pick any scanned folder directly via « Choose analyzed folder... » and set the exact Archiving Horizon (> 6M, > 1Y, > 2Y, > 3Y, > 5Y or 100% Full) and date criterion (Last Modified / Last Accessed). This horizon is written explicitly into CSVs and every section of both reports.");
                AddAideBullet(c3, "2 focused Word (.docx) reports", "(1) Full Report (Word .docx): exports complete untruncated CSVs (Details, Extensions, Age, Top 100, 5 Scenarios, Archivable Folders, 100% Anomalies + 5-step long-path shortening guide, Duplicates) in plain pedagogical language. (2) Simplified Report (Word .docx): highlights key takeaways on volume to archive at the selected horizon, associated savings and priority folders.");
                AddAideBullet(c3, "Live determinate progress bar (0% -> 100%)", "Displays the active step, current CSV file, row count progress, elapsed time and a Cancel button right inside Exports & AI (and in the global banner if you switch tabs).");
                AddAideBullet(c3, "Enterprise Microsoft 365 Copilot only & Non-responsibility", "100% local generation (zero network upload by TreeGauge), automatic desktop Copilot detection (background cached), optional DLP masking (DIR_001 / FILE_0001). AI outputs are indicative only — mandatory human verification is required before any decision.");
            }
            else
            {
                AddAideBullet(c3, "Dossier analysé & Échéance d'archivage explicite", "Choisissez directement le dossier analysé via « Choisir un dossier analysé... » puis réglez l'Échéance d'archivage (> 6 mois, > 1 an, > 2 ans, > 3 ans, > 5 ans ou 100 % complet) et le critère (Sans modification / Sans accès). Cette échéance est précisée dans les CSV et dans chaque partie des deux rapports.");
                AddAideBullet(c3, "2 rapports Word (.docx) pédagogiques", "(1) Rapport complet (Word .docx) : génère tous les CSV sans troncature (Détails, Extensions, Âge, Top 100, Coûts 5 scénarios, Dossiers archivables, 100 % Anomalies + méthode simple pour raccourcir les chemins longs, Doublons) dans un langage accessible. (2) Rapport simplifié (Word .docx) : reprend les principaux messages de volume à archiver selon l'échéance sélectionnée, les économies associées et les dossiers prioritaires.");
                AddAideBullet(c3, "Barre de progression réelle (0 % → 100 %)", "Affiche en direct l'étape en cours, le CSV en cours d'écriture, l'avancement par lignes, le chronomètre et un bouton Annuler directement dans Exports & IA (et dans le bandeau global si vous changez d'onglet).");
                AddAideBullet(c3, "Microsoft 365 Copilot interne uniquement & Non-responsabilité", "Génération 100 % locale (zéro envoi sur Internet par TreeGauge), détection automatique asynchrone du client Copilot local, pseudonymisation DLP optionnelle (DIR_001 / FILE_0001). Les sorties IA sont indicatives : une relecture humaine est impérative avant toute décision.");
            }

            // =========================================================================
            // CARD 4 : COST SIMULATION, NETAPP RULE & MIRROR / AZURE ARCHIVING
            // =========================================================================
            var c4 = AddAideCard(container, "Cout", en
                ? "4. Cost Simulation (€/GB/month), NetApp Rule & Mirror / Azure Archiving"
                : "4. Simulation (€/Go/mois), Règle NetApp & Archivage Miroir / Azure");
            if (en)
            {
                AddAideBullet(c4, "Smooth monthly slider & 5 visualizations", "Default monthly rates (€/GB/month): Filer 0.13 | SharePoint 0.04 | NetApp 0.036 | Archive 0.006, with continuous month-by-month slider (0% -> 1..60 months -> 100%) and 5 dynamic visual views.");
                AddAideBullet(c4, "SharePoint vs NetApp Governance Rule", "SharePoint Online (+ Archive) is the priority target for standard office and collaborative documents. NetApp (+ Archive) is reserved strictly for data incompatible with SharePoint (CAD/BIM, large binaries, local apps).");
                AddAideBullet(c4, "Mirror Archiving & Azure Storage best practice", "Mirror Archiving recreates the exact source tree for inactive files only (living files untouched, full >260-char \\\\?\\ support, 3-tab interactive offline HTML + CSV index, PowerShell restore script). Always preserve the exact same folder tree in Azure Storage.");
            }
            else
            {
                AddAideBullet(c4, "Curseur fluide mois par mois & 5 modes graphiques", "Tarifs par défaut (€/Go/mois) : Filer 0,13 | SharePoint 0,04 | NetApp 0,036 | Archive 0,006, curseur fluide continu (0 % → 1..60 mois → 100 %) et 5 vues graphiques interactives.");
                AddAideBullet(c4, "Règle de gouvernance SharePoint vs NetApp", "SharePoint Online (+ Archive) est la cible prioritaire pour les documents courants et collaboratifs. NetApp (+ Archive) est réservé exclusivement aux données incompatibles avec SharePoint (CAO/DAO, gros binaires, applicatifs locaux).");
                AddAideBullet(c4, "Archivage Miroir & Conseil Azure Storage", "L'Archivage Miroir recrée le classement à l'identique pour les seuls fichiers inactifs (données vivantes intactes, chemins longs \\\\?\\ supportés, index HTML 3 onglets + CSV, script PowerShell de restauration). Conservez toujours la même arborescence dans Azure Storage.");
            }

            // =========================================================================
            // CARD 5 : ANOMALIES, LONG-PATH SHORTENING & DUPLICATES (SHA-256)
            // =========================================================================
            var c5 = AddAideCard(container, "Anomalies", en
                ? "5. Anomalies, Shortening Long Paths (> 255 chars) & Duplicates (SHA-256)"
                : "5. Anomalies, Raccourcir les chemins longs (> 255 car.) & Doublons (SHA-256)");
            if (en)
            {
                AddAideBullet(c5, "Dynamic Anomalies filters & horizontal scroll", "Check/uncheck Empty folders, Empty files, Temp & Office and Paths > 255 chars dynamically; scroll horizontally to inspect full paths and export 100% of anomalies to CSV.");
                AddAideBullet(c5, "How to shorten long paths while keeping your folder tree", "(1) Aim for < 220 characters; (2) shorten top-level folder names first to fix hundreds of sub-paths at once; (3) remove words repeated across parent folder, subfolder and filename; (4) use consistent abbreviations (Docs, Admin, HR, Fin); (5) simplify verbose filename suffixes (_v2_final_OK) and validate a Before/After table.");
                AddAideBullet(c5, "Duplicates (Fast vs 3-stage parallel SHA-256)", "Fast Name+Size mode (Local, SMB & SharePoint) or exact binary SHA-256 (Size -> 4 KB head -> full streaming ArrayPool SHA-256 with 0% -> 100% progress bar) + 1-click « Keep 1 copy / group ».");
            }
            else
            {
                AddAideBullet(c5, "Filtres dynamiques Anomalies & défilement latéral", "Cochez/décochez dynamiquement Dossiers vides, Fichiers vides, Temporaires & Office et Chemins > 255 car. ; faites défiler latéralement pour lire chaque chemin complet et exportez 100 % des anomalies en CSV.");
                AddAideBullet(c5, "Méthode simple pour raccourcir les chemins longs sans changer l'arborescence", "(1) Visez < 220 caractères ; (2) raccourcissez d'abord les noms des grands dossiers en haut pour corriger d'un coup des centaines de sous-chemins ; (3) supprimez les mots répétés entre parent, sous-dossier et fichier ; (4) utilisez des abréviations homogènes (Docs, Admin, Compta, RH) ; (5) allégez les suffixes à rallonge (_v2_final_definitif) après validation d'un tableau Avant/Après.");
                AddAideBullet(c5, "Doublons (Rapide vs Contenu réel SHA-256)", "Mode Rapide (Nom + Taille, compatible SharePoint) ou Contenu réel en 3 étapes parallèles (Taille → 4 Ko → SHA-256 streaming ArrayPool sans pic RAM, barre 0 % → 100 %) avec conservation automatique d'1 exemplaire par groupe.");
            }

            // =========================================================================
            // CARD 6 : SHAREPOINT & ONEDRIVE TURBO
            // =========================================================================
            var c6 = AddAideCard(container, "SharePoint", en
                ? "6. SharePoint & OneDrive Library Analysis (Turbo Engine)"
                : "6. Analyse SharePoint & OneDrive (Moteur Turbo)");
            if (en)
            {
                AddAideBullet(c6, "Synced OneDrive / SharePoint folders", "Click « SharePoint » to list locally synchronized OneDrive / SharePoint libraries. Scans at native speed including cloud-only Files On-Demand placeholders without downloading them.");
                AddAideBullet(c6, "Direct SharePoint Online Turbo (WebView2 SSO)", "Authenticates via modern Microsoft Edge WebView2 SSO (session cookies sanitized from all logs/exports and cleared on exit) and enumerates massive libraries 20×–50× faster via paginated RenderListDataAsStream with Creator and Last Modified By metadata.");
            }
            else
            {
                AddAideBullet(c6, "Dossiers synchronisés OneDrive / SharePoint", "Cliquez sur « SharePoint » pour détecter automatiquement vos bibliothèques OneDrive / SharePoint synchronisées. L'analyse tourne à vitesse native, y compris sur les « Fichiers à la demande » sans les télécharger.");
                AddAideBullet(c6, "SharePoint Online Turbo (WebView2 SSO)", "Connexion SSO moderne via Microsoft Edge WebView2 (cookies de session automatiquement masqués dans tous les logs/exports et effacés à la fermeture) et parcours paginé RenderListDataAsStream 20× à 50× plus rapide.");
            }

            // =========================================================================
            // CARD 7 : KEYBOARD SHORTCUTS, MOUSE & NAVIGATION
            // =========================================================================
            var c7 = AddAideCard(container, "Shortcuts", en
                ? "7. Keyboard Shortcuts, Mouse Buttons, Horizontal Scroll & Pagination"
                : "7. Raccourcis clavier, Souris, Défilement latéral & Pagination");
            var scRows = en ? new Tuple<string, string, string>[]
            {
                Tuple.Create("TipBulb", "F1 / Tips", "Open the contextual Tips & Guide popup directly on the active tab."),
                Tuple.Create("", "F5", "Refresh / restart the scan on the current root path (full reset of all tabs & Duplicates)."),
                Tuple.Create("", "Alt + ← / Alt + →", "Navigate Backward / Forward in your folder browsing history."),
                Tuple.Create("", "Mouse Back / Fwd", "Use your mouse side thumb buttons (XButton1 / XButton2) to navigate folder history from any tab."),
                Tuple.Create("", "Ctrl + O", "Browse and select a new folder to scan."),
                Tuple.Create("", "Horizontal scroll", "All file and folder grids auto-enable horizontal scrolling so 255+ character paths can be read end-to-end."),
                Tuple.Create("", "Right-click / Dbl-click", "Explorer-style double-click opens files safely; right-click everywhere provides Open, Explorer, Copy path, Archive and Safe Recycle Bin.")
            } : new Tuple<string, string, string>[]
            {
                Tuple.Create("TipBulb", "F1 / Tips", "Ouvre la fenêtre de Tips & Guide contextuel directement sur l'onglet actif."),
                Tuple.Create("", "F5", "Relance l'analyse complète sur le chemin racine actif (réinitialisation intégrale des onglets & Doublons)."),
                Tuple.Create("", "Alt + ← / Alt + →", "Recule / Avance dans l'historique de navigation entre dossiers."),
                Tuple.Create("", "Boutons Souris", "Utilisez les boutons latéraux Précédent / Suivant de votre souris (XButton1 / XButton2) depuis tous les onglets."),
                Tuple.Create("", "Ctrl + O", "Ouvre le sélecteur de dossier pour choisir une nouvelle cible."),
                Tuple.Create("", "Défilement latéral", "Toutes les grilles de fichiers/dossiers activent la barre horizontale pour lire l'intégralité des chemins longs (> 255 car.)."),
                Tuple.Create("", "Clic droit / Double-clic", "Le double-clic ouvre les fichiers en sécurité ; le clic droit propose Ouvrir, Explorateur, Copier le chemin, Archiver et Corbeille sécurisée.")
            };
            AddAideIconTwoColTable(c7, scRows, 170);

            // =========================================================================
            // CARD 8 : CLI -SILENT, VERSIONED EXE & HARDENED SECURITY (v1.0.0)
            // =========================================================================
            var c8 = AddAideCard(container, "Security", en
                ? ("8. CLI Mode (-Silent), Versioned Executables & " + rtBadge + " Security (v1.0.0)")
                : ("8. Mode CLI (-Silent), Exécutables versionnés & Sécurité " + rtBadge + " (v1.0.0)"));
            if (en)
            {
                AddAideBullet(c8, "Headless automated reporting (-Silent, Anti-Symlink)", "Run TreeGauge from Windows Task Scheduler without opening the UI. CLI HTML/CSV outputs use FileMode.CreateNew (blocking symlinks/reparse points) with strict CSP and CSV formula neutralization:");
                AddAideCodeBlock(c8, "TreeGauge_1.0.0.exe -Silent -Path \"\\\\server\\share\" -ExportHtml \"C:\\Reports\\audit.html\" -ExportOwnersCsv \"C:\\Reports\\owners.csv\" -SaveSnapshot");
                AddAideBullet(c8, "Dual Audit Log (Summary Mode + ZIP Rotation + SIEM Event Log)", "Deletions and archiving batches (1 concise summary line/batch, auto-rotated to ZIP > 5 MB) are logged both in TreeGauge_DeleteAudit.csv and in the Windows Application Event Log.");
                AddAideBullet(c8,
                    isNet8 ? "Modern .NET 8 Single-File Self-Contained + ReadyToRun" : "Native Windows .NET Framework 4.8 Edition (Zero External Runtime)",
                    isNet8
                        ? "Standalone 64-bit .NET 8 WPF executable (TreeGauge_1.0.0.exe with companion .sha256 & VERSIONS_HISTORY.md), streaming SHA-256 startup integrity verifier, BinaryFormatter explicitly disabled, High-Entropy ASLR, TLS 1.2/1.3, DPAPI CurrentUser + hardened NTFS ACLs, and zero-leak SharePoint cookie sanitization."
                        : "Lightweight native 64-bit .NET Framework 4.8 WPF executable / auditable .ps1 script (TreeGauge_1.0.0.exe with sealed internal PE SHA-256 slot + companion .sha256), High-Entropy ASLR (/highentropyva+), TLS 1.2/1.3, DPAPI CurrentUser + hardened NTFS ACLs, and zero-leak SharePoint cookie sanitization.");
                AddAideBullet(c8, "Enterprise Zero-Exfiltration Policy (Global DLP)", "TreeGauge operates strictly in consultation mode across all tabs (zero data exfiltration): saving, exporting, copying, or archiving to external USB/removable media, OneDrive, SharePoint synced folders, Google Drive, Dropbox, iCloud, Box, WebDAV, or any external URL is strictly blocked everywhere. Archiving is restricted exclusively to the 4-step Guided Safe Archiving Wizard toward internal fixed local drives or corporate SMB/UNC shares.");
                AddAideBullet(c8, "ReparsePoint Guard, Dangerous Extensions & Central GPO", "Verifies absence of junctions/symlinks before every delete/open, warns before launching risky formats (.exe, .lnk, .ps1, .hta, .vbs…), validates local AI targets and obeys central GPO under HKLM\\SOFTWARE\\Policies\\TreeGauge. Active policy: " + TreeGaugePolicy.GetSummary(true));
            }
            else
            {
                AddAideBullet(c8, "Rapports automatisés sans interface (-Silent, Anti-Symlink)", "Exécutez TreeGauge depuis le Planificateur de tâches Windows sans ouvrir l'interface. Les sorties CLI HTML/CSV utilisent FileMode.CreateNew (blocage des liens symboliques) avec CSP stricte et neutralisation des formules CSV :");
                AddAideCodeBlock(c8, "TreeGauge_1.0.0.exe -Silent -Path \"\\\\serveur\\partage\" -ExportHtml \"C:\\Rapports\\audit.html\" -ExportOwnersCsv \"C:\\Rapports\\proprietaires.csv\" -SaveSnapshot");
                AddAideBullet(c8, "Double journal d'audit (Mode synthèse + Rotation ZIP + Event Log SIEM)", "Les suppressions et lots d'archivage (1 ligne de synthèse par lot, rotation ZIP auto > 5 Mo, visualiseur/purge dans Réglages) sont tracés dans TreeGauge_DeleteAudit.csv ET dans le Journal d'événements Windows (Application).");
                AddAideBullet(c8,
                    isNet8 ? "Exécutable .NET 8 Single-File ReadyToRun & Sécurité durcie" : "Édition native Windows .NET Framework 4.8 & Sécurité durcie",
                    isNet8
                        ? "Binaire 64 bits .NET 8 autonome historisé (TreeGauge_1.0.0.exe + .sha256 + VERSIONS_HISTORY.md), auto-vérification SHA-256 au démarrage, BinaryFormatter désactivé, ASLR haute entropie, TLS 1.2/1.3, DPAPI CurrentUser avec ACL NTFS durcies et masquage strict des cookies SharePoint."
                        : "Exécutable léger 64 bits .NET Framework 4.8 intégré à Windows / script source .ps1 auditable (TreeGauge_1.0.0.exe avec slot PE SHA-256 scellé + fichier compagnon .sha256), ASLR haute entropie (/highentropyva+), TLS 1.2/1.3, DPAPI CurrentUser avec ACL NTFS durcies et masquage strict des cookies SharePoint.");
                AddAideBullet(c8, "Politique Zéro Exfiltration Entreprise (DLP Globale)", "TreeGauge fonctionne en mode consultation stricte sur l'ensemble du logiciel (aucune sortie de données hors entreprise) : tout enregistrement, export, copie ou archivage vers un support externe USB/amovible, une synchronisation OneDrive ou SharePoint, Google Drive, Dropbox, iCloud, Box, WebDAV ou protocole externe est bloqué partout. L'archivage passe exclusivement par l'Assistant d'archivage guidé en 4 étapes vers un disque local interne ou un partage réseau UNC.");
                AddAideBullet(c8, "Protection ReparsePoint, Extensions dangereuses & GPO Centrale", "Vérifie l'absence de jonction/symlink avant chaque suppression ou ouverture, alerte sur les formats à risque (.exe, .lnk, .ps1, .hta, .vbs…), sécurise le lancement de l'IA locale et respecte la GPO centrale HKLM\\SOFTWARE\\Policies\\TreeGauge. Politique active : " + TreeGaugePolicy.GetSummary(false));
            }
        }

        private StackPanel AddAideCard(StackPanel parent, string iconTag, string title)
        {
            var sp = new StackPanel();
            var hdrRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
            if (!string.IsNullOrEmpty(iconTag))
            {
                var ic = TabHeaderIconFactory.CreateTabIcon(iconTag);
                ic.Margin = new Thickness(0, 0, 8, 0);
                ic.VerticalAlignment = VerticalAlignment.Center;
                hdrRow.Children.Add(ic);
            }
            var hdr = new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            hdr.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
            hdrRow.Children.Add(hdr);
            sp.Children.Add(hdrRow);
            var b = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 11, 14, 11), Margin = new Thickness(0, 0, 0, 10), Child = sp };
            b.SetResourceReference(Border.BackgroundProperty, "BgSurface");
            b.SetResourceReference(Border.BorderBrushProperty, "BorderSubtle");
            parent.Children.Add(b);
            return sp;
        }

        private void AddAideBullet(StackPanel card, string lead, string body)
        {
            var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 0, 0, 6), FontSize = 12.5, LineHeight = 19 };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "FgSecondary");
            var runLead = new Run("• " + lead + " : ") { FontWeight = FontWeights.SemiBold };
            runLead.SetResourceReference(Run.ForegroundProperty, "FgPrimary");
            tb.Inlines.Add(runLead);
            tb.Inlines.Add(new Run(body));
            card.Children.Add(tb);
        }

        private void AddAideIconTwoColTable(StackPanel card, Tuple<string, string, string>[] rows, double col1Width)
        {
            var grid = new Grid { Margin = new Thickness(2, 2, 2, 2) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(col1Width) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            for (int i = 0; i < rows.Length; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var col1Panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 0, 5) };
                if (!string.IsNullOrEmpty(rows[i].Item1))
                {
                    var ic = TabHeaderIconFactory.CreateTabIcon(rows[i].Item1);
                    ic.Margin = new Thickness(0, 1, 7, 0);
                    ic.VerticalAlignment = VerticalAlignment.Top;
                    col1Panel.Children.Add(ic);
                }
                var tb1 = new TextBlock { Text = rows[i].Item2, FontWeight = FontWeights.SemiBold, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                tb1.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
                col1Panel.Children.Add(tb1);
                Grid.SetRow(col1Panel, i); Grid.SetColumn(col1Panel, 0);
                grid.Children.Add(col1Panel);

                var tb2 = new TextBlock { Text = rows[i].Item3, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, LineHeight = 18.5, Margin = new Thickness(0, 3, 0, 5) };
                tb2.SetResourceReference(TextBlock.ForegroundProperty, "FgSecondary");
                Grid.SetRow(tb2, i); Grid.SetColumn(tb2, 2);
                grid.Children.Add(tb2);
            }
            card.Children.Add(grid);
        }

        private void AddAideCodeBlock(StackPanel card, string code)
        {
            var tb = new TextBlock
            {
                Text = code,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "FgKpiBlue");
            var b = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(12, 0, 0, 8),
                Child = tb
            };
            b.SetResourceReference(Border.BackgroundProperty, "BgKpiBlue");
            b.SetResourceReference(Border.BorderBrushProperty, "BdKpiBlue");
            card.Children.Add(b);
        }

        private void UpdateChangelogFilterButtonStyles()
        {
            var map = new Tuple<string, string>[]
            {
                Tuple.Create("BtnChgAll", "All"),
                Tuple.Create("BtnChgPerf", "Perf"),
                Tuple.Create("BtnChgCost", "Cost"),
                Tuple.Create("BtnChgUi", "UI"),
                Tuple.Create("BtnChgExport", "Export")
            };
            foreach (var p in map)
            {
                var b = Ctrl<Button>(p.Item1);
                if (b == null) continue;
                bool active = string.Equals(_changelogCategory, p.Item2, StringComparison.OrdinalIgnoreCase);
                b.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
                if (active)
                {
                    b.SetResourceReference(Button.BackgroundProperty, "BgKpiBlue");
                    b.SetResourceReference(Button.BorderBrushProperty, "BdKpiBlue");
                    b.SetResourceReference(Button.ForegroundProperty, "FgKpiBlue");
                }
                else
                {
                    b.ClearValue(Button.BackgroundProperty);
                    b.ClearValue(Button.BorderBrushProperty);
                    b.ClearValue(Button.ForegroundProperty);
                }
            }
        }

        private string GetChangelogCategoryLabel(string cat)
        {
            bool en = (_uiLanguage == "en");
            string c = (cat ?? "").Trim();
            if (string.Equals(c, "Perf", StringComparison.OrdinalIgnoreCase)) return en ? "Engine & Perf" : "Moteur & Perf.";
            if (string.Equals(c, "Cost", StringComparison.OrdinalIgnoreCase)) return en ? "Cost & Archiving" : "Coûts & Archivage";
            if (string.Equals(c, "UI", StringComparison.OrdinalIgnoreCase)) return en ? "Themes & UI" : "Thèmes & UI";
            if (string.Equals(c, "Export", StringComparison.OrdinalIgnoreCase)) return en ? "Exports & Snapshots" : "Exports & Snapshots";
            return c;
        }

        internal void RenderChangelogTab()
        {
            _changelogRendered = true;
            UpdateChangelogFilterButtonStyles();
            var container = Ctrl<StackPanel>("ChangelogEntriesPanel");
            if (container == null) return;
            container.Children.Clear();

            string q = GetTbText("TxtChangelogFilter").Trim().ToLowerInvariant();
            string srcKey = (_uiLanguage == "en") ? "ChangelogEn" : "ChangelogFr";
            var list = (_i18nBundle != null && _i18nBundle.ContainsKey(srcKey)) ? (_i18nBundle[srcKey] as IList) : null;
            if (list == null) return;

            int shown = 0;
            foreach (object obj in list)
            {
                var d = obj as Dictionary<string, object>;
                if (d == null) continue;
                string tag = GetDictStr(d, "Tag", "");
                if (string.IsNullOrEmpty(tag)) tag = GetDictStr(d, "Ver", "");
                string title = GetDictStr(d, "Title", "");
                string summary = GetDictStr(d, "Summary", "");
                string cat = GetDictStr(d, "Cat", "");
                var items = d.ContainsKey("Items") ? d["Items"] as IList : null;

                if (_changelogCategory != "All" && !string.Equals(cat, _changelogCategory, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(q))
                {
                    bool hit = tag.ToLowerInvariant().Contains(q)
                        || title.ToLowerInvariant().Contains(q)
                        || summary.ToLowerInvariant().Contains(q)
                        || cat.ToLowerInvariant().Contains(q)
                        || GetChangelogCategoryLabel(cat).ToLowerInvariant().Contains(q);
                    if (!hit && items != null)
                        foreach (object io in items) if (Convert.ToString(io ?? "").ToLowerInvariant().Contains(q)) { hit = true; break; }
                    if (!hit) continue;
                }

                var sp = new StackPanel();

                // Header row: [Tag Badge] [Category Pill] Title
                var hdrPanel = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) };

                var tagLbl = new TextBlock { Text = tag, FontWeight = FontWeights.Bold, FontSize = 11.5 };
                tagLbl.SetResourceReference(TextBlock.ForegroundProperty, "FgKpiBlue");
                var tagBadge = new Border
                {
                    CornerRadius = new CornerRadius(5),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(7, 2, 7, 2),
                    Margin = new Thickness(0, 0, 7, 2),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = tagLbl
                };
                tagBadge.SetResourceReference(Border.BackgroundProperty, "BgKpiBlue");
                tagBadge.SetResourceReference(Border.BorderBrushProperty, "BdKpiBlue");
                hdrPanel.Children.Add(tagBadge);

                string catLblText = GetChangelogCategoryLabel(cat);
                if (!string.IsNullOrEmpty(catLblText))
                {
                    var catLbl = new TextBlock { Text = catLblText, FontWeight = FontWeights.SemiBold, FontSize = 11 };
                    catLbl.SetResourceReference(TextBlock.ForegroundProperty, "FgSecondary");
                    var catBadge = new Border
                    {
                        CornerRadius = new CornerRadius(5),
                        BorderThickness = new Thickness(1),
                        Padding = new Thickness(7, 2, 7, 2),
                        Margin = new Thickness(0, 0, 8, 2),
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = catLbl
                    };
                    catBadge.SetResourceReference(Border.BackgroundProperty, "BgHeader");
                    catBadge.SetResourceReference(Border.BorderBrushProperty, "BorderSubtle");
                    hdrPanel.Children.Add(catBadge);
                }

                var hTitle = new TextBlock { Text = title, FontSize = 13.5, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                hTitle.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
                hdrPanel.Children.Add(hTitle);
                sp.Children.Add(hdrPanel);

                if (!string.IsNullOrEmpty(summary))
                {
                    var tbSum = new TextBlock { Text = summary, TextWrapping = TextWrapping.Wrap, FontStyle = FontStyles.Italic, FontSize = 12, Margin = new Thickness(2, 0, 0, 7) };
                    tbSum.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
                    sp.Children.Add(tbSum);
                }

                if (items != null)
                {
                    foreach (object io in items)
                    {
                        var tb = new TextBlock { Text = "• " + Convert.ToString(io ?? ""), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 0, 0, 3.5), FontSize = 12.2, LineHeight = 18 };
                        tb.SetResourceReference(TextBlock.ForegroundProperty, "FgSecondary");
                        sp.Children.Add(tb);
                    }
                }

                var card = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(13, 10, 13, 10), Margin = new Thickness(0, 0, 0, 8), Child = sp };
                card.SetResourceReference(Border.BackgroundProperty, "BgSurface");
                card.SetResourceReference(Border.BorderBrushProperty, "BorderSubtle");
                container.Children.Add(card);
                shown++;
            }

            if (shown == 0)
            {
                var emptyTb = new TextBlock
                {
                    Text = (_uiLanguage == "en") ? "No changelog entries match your filter." : "Aucune entrée du changelog ne correspond à votre filtre.",
                    FontStyle = FontStyles.Italic,
                    Margin = new Thickness(6, 12, 6, 12)
                };
                emptyTb.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
                container.Children.Add(emptyTb);
            }
        }
    }
}
