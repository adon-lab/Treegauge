using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace TreeGaugeWpf
{
    internal class TabBgTaskState
    {
        public int JobId;
        public string TabKey;
        public string TabLabel;
        public string CacheKey;
        public string TargetName;
        public CancellationTokenSource Cts;
        public Stopwatch Watch;
        public bool ShowImmediately;
        public bool IsRunning;
        public volatile bool IsDeterminate;
        public volatile int ProgressPercent;
        public volatile string StepDetail = "";
    }

    internal partial class AppController
    {
        internal int AsyncTabFileThreshold = 2500;
        internal int AsyncTabBannerDelayMs = 180;
        private readonly Dictionary<string, TabBgTaskState> _tabBgJobs = new Dictionary<string, TabBgTaskState>(StringComparer.OrdinalIgnoreCase);
        private int _tabBgNextJobId = 0;
        private DispatcherTimer _tabBgTimer;
        private string _tabBgDisplayedJobTabKey = "";
        private string _tabBgToastTabKey = "";

        internal void WireTabBgEvents()
        {
            _tabBgTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _tabBgTimer.Tick += OnTabBgTimerTick;

            var bGo = Ctrl<Button>("BtnTabBgGoTab");
            if (bGo != null) bGo.Click += delegate
            {
                if (!string.IsNullOrEmpty(_tabBgDisplayedJobTabKey)) SwitchToTabByKey(_tabBgDisplayedJobTabKey);
            };
            var bCancel = Ctrl<Button>("BtnTabBgCancel");
            if (bCancel != null) bCancel.Click += delegate
            {
                if (!string.IsNullOrEmpty(_tabBgDisplayedJobTabKey))
                    CancelTabBgJob(_tabBgDisplayedJobTabKey, false);
                else
                    CancelAllTabBgJobs(false);
            };
            var bHubAiCancel = Ctrl<Button>("BtnHubAiCancel");
            if (bHubAiCancel != null) bHubAiCancel.Click += delegate
            {
                CancelTabBgJob("ExportsIA", false);
            };
            var bToastGo = Ctrl<Button>("BtnTabBgToastGoTab");
            if (bToastGo != null) bToastGo.Click += delegate
            {
                var toast = Ctrl<UIElement>("TabBgDoneToastBanner");
                if (toast != null) toast.Visibility = Visibility.Collapsed;
                if (!string.IsNullOrEmpty(_tabBgToastTabKey)) SwitchToTabByKey(_tabBgToastTabKey);
            };
            var bToastClose = Ctrl<Button>("BtnTabBgToastClose");
            if (bToastClose != null) bToastClose.Click += delegate
            {
                var toast = Ctrl<UIElement>("TabBgDoneToastBanner");
                if (toast != null) toast.Visibility = Visibility.Collapsed;
            };
        }

        internal void SwitchToTabByKey(string tabKey)
        {
            if (string.IsNullOrWhiteSpace(tabKey)) return;
            var tc = Ctrl<TabControl>("MainTabs");
            if (tc == null) return;
            for (int i = 0; i < tc.Items.Count; i++)
            {
                var ti = tc.Items[i] as TabItem;
                if (ti != null && ti.Tag != null && string.Equals(Convert.ToString(ti.Tag), tabKey, StringComparison.OrdinalIgnoreCase))
                {
                    tc.SelectedItem = ti;
                    return;
                }
            }
        }

        internal string GetTabFriendlyLabel(string tabKey)
        {
            bool en = (_uiLanguage == "en");
            switch (tabKey)
            {
                case "Graphique": return en ? "3D Map" : "Carte 3D";
                case "Details": return en ? "Details" : "Détails";
                case "Extensions": return "Extensions";
                case "Age": return en ? "File Age" : "Âge des fichiers";
                case "Top100": return "Top 100";
                case "Anomalies": return "Anomalies";
                case "Cout": return "Simulation";
                case "Archivage": return en ? "Archiving" : "Archivage";
                case "Comparaison": return en ? "Comparison" : "Comparaison";
                case "ExportsIA": return en ? "Exports & AI" : "Exports & IA";
                default: return tabKey;
            }
        }

        internal bool HasRunningTabBgJob()
        {
            foreach (var kv in _tabBgJobs)
            {
                if (kv.Value != null && kv.Value.IsRunning) return true;
            }
            return false;
        }

        internal bool IsTabBgJobRunningForKey(string tabKey, string cacheKey)
        {
            TabBgTaskState st;
            if (_tabBgJobs.TryGetValue(tabKey, out st) && st != null && st.IsRunning)
            {
                return string.Equals(st.CacheKey, cacheKey, StringComparison.Ordinal);
            }
            return false;
        }

        internal void CancelTabBgJob(string tabKey, bool silent)
        {
            if (string.IsNullOrWhiteSpace(tabKey)) return;
            TabBgTaskState st;
            if (_tabBgJobs.TryGetValue(tabKey, out st) && st != null)
            {
                st.IsRunning = false;
                try { if (st.Cts != null) st.Cts.Cancel(); } catch { }
                _tabBgJobs.Remove(tabKey);
                if (!silent)
                {
                    bool en = (_uiLanguage == "en");
                    SetStatus(en
                        ? ("Background task '" + st.TabLabel + "' cancelled.")
                        : ("Traitement « " + st.TabLabel + " » annulé."));
                }
            }
            if (!HasRunningTabBgJob() && _tabBgTimer != null) _tabBgTimer.Stop();
            SyncTabBgBannerVisibility();
        }

        internal void CancelAllTabBgJobs(bool silent)
        {
            var keys = _tabBgJobs.Keys.ToList();
            for (int i = 0; i < keys.Count; i++) CancelTabBgJob(keys[i], true);
            if (!silent && keys.Count > 0)
            {
                bool en = (_uiLanguage == "en");
                SetStatus(en ? "Calculations cancelled." : "Traitements annulés.");
            }
            var toast = Ctrl<UIElement>("TabBgDoneToastBanner");
            if (toast != null) toast.Visibility = Visibility.Collapsed;
            SyncTabBgBannerVisibility();
        }

        private TabBgTaskState PickBannerJobToDisplay(out int totalRunning)
        {
            totalRunning = 0;
            TabBgTaskState activeTabMatch = null;
            TabBgTaskState latestRunning = null;
            string activeKey = GetActiveTabKey();

            foreach (var kv in _tabBgJobs)
            {
                var st = kv.Value;
                if (st == null || !st.IsRunning) continue;
                totalRunning++;
                if (string.Equals(st.TabKey, activeKey, StringComparison.OrdinalIgnoreCase))
                    activeTabMatch = st;
                if (latestRunning == null || st.JobId > latestRunning.JobId)
                    latestRunning = st;
            }
            return activeTabMatch ?? latestRunning;
        }

        internal void SyncTabBgBannerVisibility()
        {
            var banner = Ctrl<UIElement>("TabBgRunningBanner");
            var hubPanel = Ctrl<UIElement>("HubAiProgressPanel");

            TabBgTaskState exportsJob = null;
            _tabBgJobs.TryGetValue("ExportsIA", out exportsJob);
            bool exportsRunning = (exportsJob != null && exportsJob.IsRunning);

            if (hubPanel != null)
            {
                if (exportsRunning)
                {
                    hubPanel.Visibility = Visibility.Visible;
                    int ePct = Math.Max(0, Math.Min(100, exportsJob.ProgressPercent));
                    string eElapsed = exportsJob.Watch.Elapsed.ToString(@"mm\:ss");
                    string eStep = exportsJob.StepDetail ?? "";
                    var prgHub = Ctrl<ProgressBar>("PrgHubAi");
                    if (prgHub != null)
                    {
                        prgHub.IsIndeterminate = !exportsJob.IsDeterminate;
                        if (exportsJob.IsDeterminate) prgHub.Value = ePct;
                    }
                    SetText("LblHubAiProgPct", exportsJob.IsDeterminate ? (ePct + " %") : eElapsed);
                    SetText("LblHubAiProgPhase", "⏳ " + exportsJob.TabLabel + (string.IsNullOrWhiteSpace(eStep) ? "" : (" — " + eStep)));
                    bool isEn = (_uiLanguage == "en");
                    SetText("LblHubAiProgDetail",
                        (isEn ? "Elapsed: " : "Temps écoulé : ") + eElapsed +
                        (!string.IsNullOrWhiteSpace(exportsJob.TargetName) ? ((isEn ? "  •  Folder: " : "  •  Dossier : ") + exportsJob.TargetName) : "") +
                        (isEn ? "  —  💡 You can keep using TreeGauge while the export runs." : "  —  💡 Vous pouvez continuer à utiliser TreeGauge pendant la génération."));
                }
                else
                {
                    hubPanel.Visibility = Visibility.Collapsed;
                }
            }

            if (banner == null) return;

            int totalRunning;
            var job = PickBannerJobToDisplay(out totalRunning);
            if (job == null)
            {
                _tabBgDisplayedJobTabKey = "";
                banner.Visibility = Visibility.Collapsed;
                return;
            }

            // Évite le scintillement sur les traitements très rapides (< 180 ms)
            if (!job.ShowImmediately && job.Watch.ElapsedMilliseconds < AsyncTabBannerDelayMs)
            {
                banner.Visibility = Visibility.Collapsed;
                return;
            }

            string activeKey = GetActiveTabKey();
            bool onSameTab = string.Equals(activeKey, job.TabKey, StringComparison.OrdinalIgnoreCase);

            // Si l'utilisateur est déjà sur Exports & IA, le panneau détaillé in-tab suffit (évite le doublon visuel)
            if (onSameTab && string.Equals(job.TabKey, "ExportsIA", StringComparison.OrdinalIgnoreCase) && hubPanel != null)
            {
                _tabBgDisplayedJobTabKey = job.TabKey;
                banner.Visibility = Visibility.Collapsed;
                return;
            }

            _tabBgDisplayedJobTabKey = job.TabKey;
            banner.Visibility = Visibility.Visible;

            bool en = (_uiLanguage == "en");
            string elapsed = job.Watch.Elapsed.ToString(@"mm\:ss");
            int pct = Math.Max(0, Math.Min(100, job.ProgressPercent));
            string step = job.StepDetail ?? "";

            var prg = Ctrl<ProgressBar>("PrgTabBg");
            if (prg != null)
            {
                prg.IsIndeterminate = !job.IsDeterminate;
                if (job.IsDeterminate) prg.Value = pct;
            }
            SetText("LblTabBgPct", job.IsDeterminate ? (pct + " %") : "");

            string extra = totalRunning > 1
                ? (en ? (" (+" + (totalRunning - 1) + " more)") : (" (+" + (totalRunning - 1) + " autre" + (totalRunning > 2 ? "s" : "") + ")"))
                : "";
            string targetPart = !string.IsNullOrWhiteSpace(job.TargetName) ? ((en ? " on " : " sur ") + job.TargetName) : "";
            string stepPart = !string.IsNullOrWhiteSpace(step) ? (" — " + step) : "";

            SetText("LblTabBgStatus", "⏳ " + job.TabLabel + targetPart + extra + stepPart);
            SetText("LblTabBgElapsed", elapsed);

            var bGo = Ctrl<Button>("BtnTabBgGoTab");
            if (bGo != null) bGo.Visibility = onSameTab ? Visibility.Collapsed : Visibility.Visible;
        }

        private void OnTabBgTimerTick(object sender, EventArgs e)
        {
            if (!HasRunningTabBgJob())
            {
                if (_tabBgTimer != null) _tabBgTimer.Stop();
            }
            SyncTabBgBannerVisibility();
        }

        internal void RunTabComputeAsync<T>(
            string tabKey,
            string tabLabel,
            string cacheKey,
            string targetName,
            bool forceAsync,
            int estimatedFiles,
            Func<CancellationToken, T> compute,
            Action<T> applyUi,
            string customDoneMsg)
        {
            if (compute == null) return;
            RunTabComputeWithProgressAsync<T>(
                tabKey, tabLabel, cacheKey, targetName, forceAsync, estimatedFiles,
                delegate(CancellationToken ct, Action<int, string> report) { return compute(ct); },
                applyUi, customDoneMsg);
        }

        internal void RunTabComputeWithProgressAsync<T>(
            string tabKey,
            string tabLabel,
            string cacheKey,
            string targetName,
            bool forceAsync,
            int estimatedFiles,
            Func<CancellationToken, Action<int, string>, T> computeWithProgress,
            Action<T> applyUi,
            string customDoneMsg)
        {
            if (computeWithProgress == null || applyUi == null) return;

            // Chemin synchrone instantané pour les petits dossiers (< seuil), sans aucun clignotement
            if (!forceAsync && estimatedFiles < AsyncTabFileThreshold)
            {
                CancelTabBgJob(tabKey, true);
                try
                {
                    T syncResult = computeWithProgress(CancellationToken.None, delegate(int p, string s) { });
                    applyUi(syncResult);
                }
                catch (OperationCanceledException) { }
                catch (InvalidOperationException)
                {
                    // Tolère les modifications concurrentes de l'arborescence pendant un scan / rafraîchissement actif
                }
                return;
            }

            // Déduplication : même calcul déjà en cours pour cet onglet -> ne pas relancer
            if (!string.IsNullOrEmpty(cacheKey) && IsTabBgJobRunningForKey(tabKey, cacheKey))
            {
                SyncTabBgBannerVisibility();
                return;
            }

            // Remplace tout calcul obsolète du même onglet
            CancelTabBgJob(tabKey, true);

            int jobId = Interlocked.Increment(ref _tabBgNextJobId);
            var cts = new CancellationTokenSource();
            var state = new TabBgTaskState
            {
                JobId = jobId,
                TabKey = tabKey,
                TabLabel = !string.IsNullOrWhiteSpace(tabLabel) ? tabLabel : GetTabFriendlyLabel(tabKey),
                CacheKey = cacheKey ?? "",
                TargetName = targetName ?? "",
                Cts = cts,
                Watch = Stopwatch.StartNew(),
                ShowImmediately = forceAsync || estimatedFiles >= 20000,
                IsRunning = true,
                IsDeterminate = false,
                ProgressPercent = 0,
                StepDetail = ""
            };
            _tabBgJobs[tabKey] = state;

            Action<int, string> reportProgress = delegate(int pct, string detail)
            {
                state.IsDeterminate = true;
                state.ProgressPercent = Math.Max(0, Math.Min(100, pct));
                if (detail != null) state.StepDetail = detail;
            };

            if (_tabBgTimer != null && !_tabBgTimer.IsEnabled) _tabBgTimer.Start();
            SyncTabBgBannerVisibility();

            Task.Factory.StartNew(delegate
            {
                T result = default(T);
                Exception error = null;
                try
                {
                    if (!cts.IsCancellationRequested)
                        result = computeWithProgress(cts.Token, reportProgress);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { error = ex; }

                Action finishUi = delegate
                {
                    state.Watch.Stop();
                    state.IsRunning = false;

                    TabBgTaskState current;
                    bool isLatest = _tabBgJobs.TryGetValue(tabKey, out current) && current != null && current.JobId == jobId;
                    if (isLatest) _tabBgJobs.Remove(tabKey);
                    if (!HasRunningTabBgJob() && _tabBgTimer != null) _tabBgTimer.Stop();

                    if (cts.IsCancellationRequested || !isLatest)
                    {
                        SyncTabBgBannerVisibility();
                        return;
                    }

                    if (error != null)
                    {
                        bool en = (_uiLanguage == "en");
                        SetStatus((en ? "❌ Error in " : "❌ Erreur dans ") + state.TabLabel + " : " + error.Message);
                        SyncTabBgBannerVisibility();
                        return;
                    }

                    bool wasLong = state.ShowImmediately || state.Watch.ElapsedMilliseconds >= 450;
                    applyUi(result);

                    if (wasLong)
                    {
                        bool en = (_uiLanguage == "en");
                        string durStr = state.Watch.ElapsedMilliseconds < 1000
                            ? (state.Watch.ElapsedMilliseconds + " ms")
                            : (Math.Round(state.Watch.ElapsedMilliseconds / 1000.0, 1).ToString("0.0") + " s");
                        string msg = !string.IsNullOrWhiteSpace(customDoneMsg)
                            ? customDoneMsg
                            : (en
                                ? ("✅ " + state.TabLabel + " ready in " + durStr + (!string.IsNullOrWhiteSpace(state.TargetName) ? (" (" + state.TargetName + ")") : ""))
                                : ("✅ " + state.TabLabel + " prêt en " + durStr + (!string.IsNullOrWhiteSpace(state.TargetName) ? (" (" + state.TargetName + ")") : "")));

                        bool otherScanBusy = (_scanTask != null && !_scanTask.IsCompleted) || (_dupJob != null && _dupJob.TaskHandle != null && !_dupJob.TaskHandle.IsCompleted);
                        if (!otherScanBusy) SetStatus(msg);

                        bool onSameTab = string.Equals(GetActiveTabKey(), tabKey, StringComparison.OrdinalIgnoreCase);
                        if (!onSameTab)
                        {
                            _tabBgToastTabKey = tabKey;
                            SetText("LblTabBgDoneToast", msg);
                            var toast = Ctrl<UIElement>("TabBgDoneToastBanner");
                            if (toast != null) toast.Visibility = Visibility.Visible;
                            try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
                        }
                    }

                    SyncTabBgBannerVisibility();
                };

                try
                {
                    if (MainWindow != null) MainWindow.Dispatcher.BeginInvoke(finishUi, DispatcherPriority.Normal);
                }
                catch { }
            }, TaskCreationOptions.LongRunning);
        }
    }
}
