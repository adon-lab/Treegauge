using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml;
using TreeGaugeCore;

namespace TreeGaugeWpf
{
    public partial class App : Application
    {
        [STAThread]
        public static int Main(string[] args)
        {
            // Force TLS 1.2 / 1.3
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls13;
            }
            catch { }

            string cliPath = string.Empty;
            bool cliSilent = false;
            bool cliSaveSnapshot = false;
            string cliExportHtml = string.Empty;
            string cliExportOwnersCsv = string.Empty;
            string cliExclude = string.Empty;

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = (args[i] ?? string.Empty).Trim();
                    if (string.Equals(a, "-Silent", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "--silent", StringComparison.OrdinalIgnoreCase))
                        cliSilent = true;
                    else if (string.Equals(a, "-SaveSnapshot", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "--save-snapshot", StringComparison.OrdinalIgnoreCase))
                        cliSaveSnapshot = true;
                    else if ((string.Equals(a, "-Path", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "--path", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                        cliPath = args[++i];
                    else if ((string.Equals(a, "-ExportHtml", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "--export-html", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                        cliExportHtml = args[++i];
                    else if ((string.Equals(a, "-ExportOwnersCsv", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "--export-owners-csv", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                        cliExportOwnersCsv = args[++i];
                    else if ((string.Equals(a, "-Exclude", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "--exclude", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                        cliExclude = args[++i];
                    else if (!a.StartsWith("-", StringComparison.Ordinal) && string.IsNullOrEmpty(cliPath) && Directory.Exists(a))
                        cliPath = a;
                }
            }

            // Affiche le Splash Screen IMMÉDIATEMENT en mode GUI avant le contrôle SHA-256 (retour visuel instantané)
            App app = null;
            if (!cliSilent)
            {
                app = new App();
                app.InitializeComponent();
                Program.ShowSplashScreen();
                Program.UpdateSplashStatus("Vérification d'intégrité SHA-256...", 15);
            }

            // Contrôle d'auto-intégrité SHA-256 en streaming compatible Single-File (.NET 8 : Environment.ProcessPath)
            // Contrôle toujours .sha256 compagnon (y compris en SingleFile compressé) + slot scellé si présent.
            const bool allowUnsealedDev = true;
            string selfPath = Environment.ProcessPath ?? string.Empty;
            if (!ExecutableIntegrityVerifier.VerifyExecutable(
                    selfPath,
                    allowUnsealedDev,
                    out string expSelf,
                    out string compSelf,
                    out string extSha,
                    out string errReason))
            {
                Program.CloseSplashScreen(true);
                SafeFileSecurity.WriteWindowsEventLogAudit(
                    "ALERTE SÉCURITÉ TreeGauge .NET 8 : échec du contrôle d'auto-intégrité SHA-256 ! Raison=" + errReason +
                    " | Expected=" + expSelf + " | Computed=" + compSelf + " | ExeSHA256=" + extSha + " | Path=" + selfPath,
                    true);

                MessageBox.Show(
                    "⛔ ALERTE SÉCURITÉ — Contrôle d'intégrité SHA-256 échoué !\n\n" +
                    "TreeGauge refuse de démarrer car l'exécutable semble avoir été modifié ou corrompu.\n\n" +
                    "Détail : " + errReason + "\n" +
                    "Empreinte attendue (interne) : " + (string.IsNullOrEmpty(expSelf) ? "—" : expSelf) + "\n" +
                    "Empreinte calculée (interne) : " + (string.IsNullOrEmpty(compSelf) ? "—" : compSelf) + "\n" +
                    "SHA-256 actuel du fichier : " + (string.IsNullOrEmpty(extSha) ? "—" : extSha) + "\n\n" +
                    "Action recommandée : récupérez une copie officielle depuis le dépôt en lecture seule.",
                    "TreeGauge 1.0.0 — Alerte Intégrité SHA-256",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return 2;
            }

            if (cliSilent)
                return RunSilentCli(cliPath, cliSaveSnapshot, cliExportHtml, cliExportOwnersCsv, cliExclude);

            try
            {
                Program.UpdateSplashStatus("Chargement de l'interface WPF (.NET 8)...", 40);

                var controller = new AppController(cliPath);
                Program.UpdateSplashStatus("Chargement des préférences et du thème...", 80);
                controller.Initialize();
                Program.UpdateSplashStatus("Ouverture de TreeGauge 1.0.0 (.NET 8)...", 100);

                app.MainWindow = controller.MainWindow;
                app.Run(controller.MainWindow);
                return 0;
            }
            catch (Exception ex)
            {
                Program.CloseSplashScreen(true);
                MessageBox.Show("Erreur fatale au démarrage de TreeGauge 1.0.0 :\n\n" + ex.Message + "\n\n" + ex.StackTrace,
                    "TreeGauge 1.0.0", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
            finally
            {
                Program.CloseSplashScreen(true);
            }
        }

        private static int RunSilentCli(string path, bool saveSnapshot, string exportHtml, string exportOwnersCsv, string exclude)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
                {
                    Console.Error.WriteLine("[TreeGauge 1.0.0 CLI] ERREUR : spécifiez un répertoire existant via -Path \"C:\\Dossier\".");
                    return 1;
                }

                string appDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TreeGauge");
                try
                {
                    if (!Directory.Exists(appDir)) Directory.CreateDirectory(appDir);
                    SafeFileSecurity.HardenAppDataDirectoryAcl(appDir);
                }
                catch { }

                var exclList = new List<string>();
                if (!string.IsNullOrWhiteSpace(exclude))
                {
                    foreach (string part in exclude.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string t = part.Trim();
                        if (!string.IsNullOrEmpty(t)) exclList.Add(t);
                    }
                }
                else
                {
                    string exFile = Path.Combine(appDir, "TreeGauge_Exclusions.json");
                    if (File.Exists(exFile))
                    {
                        string payload = JsonIntegrityHelper.ReadProtectedJson(exFile, out bool tampered);
                        if (!tampered && !string.IsNullOrWhiteSpace(payload))
                        {
                            try
                            {
                                var arr = SafeJsonFactory.CreateSerializer().Deserialize<List<string>>(payload);
                                if (arr != null) exclList.AddRange(arr);
                            }
                            catch { }
                        }
                    }
                }

                var sw = Stopwatch.StartNew();
                var sc = new Scanner();
                if (exclList.Count > 0) sc.SetExcludedFolders(exclList.ToArray());
                using var cts = new CancellationTokenSource();
                ScanResult scanRes = sc.StartScanAsync(path, cts.Token).GetAwaiter().GetResult();
                sw.Stop();

                if (scanRes?.Root == null)
                {
                    Console.Error.WriteLine("[TreeGauge 1.0.0 CLI] ERREUR : aucun résultat renvoyé pour " + path);
                    return 1;
                }
                scanRes.Root.FinalizeTree();
                FolderNode rootNode = scanRes.Root;

                try
                {
                    string histFile = Path.Combine(appDir, "TreeGauge_HistoryLog.json");
                    var ser = SafeJsonFactory.CreateSerializer();
                    var entries = new List<Dictionary<string, object>>();
                    if (File.Exists(histFile))
                    {
                        string ph = JsonIntegrityHelper.ReadProtectedJson(histFile, out bool th);
                        if (!th && !string.IsNullOrWhiteSpace(ph))
                        {
                            var loaded = ser.Deserialize<List<Dictionary<string, object>>>(ph);
                            if (loaded != null) entries.AddRange(loaded);
                        }
                    }
                    entries.Add(new Dictionary<string, object>
                    {
                        { "Date", DateTime.Now.ToString("yyyy-MM-dd HH:mm") },
                        { "Path", rootNode.FullPath },
                        { "RawSize", rootNode.RawSize },
                        { "AllocSize", rootNode.AllocatedSize }
                    });
                    JsonIntegrityHelper.WriteProtectedJson(histFile, ser.Serialize(entries));
                }
                catch { }

                string savedSnapPath = string.Empty;
                if (saveSnapshot)
                {
                    string snapDir = Path.Combine(appDir, "Snapshots");
                    if (!Directory.Exists(snapDir)) Directory.CreateDirectory(snapDir);
                    var snapObj = SnapshotDiffEngine.CaptureFromRoot(rootNode, Guid.NewGuid().ToString("N"), rootNode.Name);
                    savedSnapPath = Path.Combine(snapDir, "snap_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_cli.tgsnap");
                    SnapshotStore.SaveBinary(savedSnapPath, snapObj);
                }

                // Politique sécurité entreprise (DLP) : bloque tout export CLI vers USB, OneDrive, SharePoint ou cloud
                if (!string.IsNullOrWhiteSpace(exportHtml))
                {
                    string hDir = Path.GetDirectoryName(Path.GetFullPath(exportHtml)) ?? "";
                    string dlpErr;
                    if (!MirrorSafetyEngine.ValidateEnterpriseStorageDestination(hDir, false, out dlpErr))
                    {
                        Console.Error.WriteLine("[TreeGauge 1.0.0 CLI] DLP BLOQUÉ (-ExportHtml) : " + dlpErr);
                        return 3;
                    }
                }
                if (!string.IsNullOrWhiteSpace(exportOwnersCsv))
                {
                    string cDir = Path.GetDirectoryName(Path.GetFullPath(exportOwnersCsv)) ?? "";
                    string dlpErr;
                    if (!MirrorSafetyEngine.ValidateEnterpriseStorageDestination(cDir, false, out dlpErr))
                    {
                        Console.Error.WriteLine("[TreeGauge 1.0.0 CLI] DLP BLOQUÉ (-ExportOwnersCsv) : " + dlpErr);
                        return 3;
                    }
                }

                if (!string.IsNullOrWhiteSpace(exportOwnersCsv))
                {
                    var ownRows = OwnersEngine.BuildOwnerQuotas(rootNode, 2);
                    var csvOut = new StringBuilder();
                    csvOut.AppendLine("Proprietaire;DernierEnregistrement;Fichiers;Volume;VolumeOctets;PctTotal;FichiersInactifs;VolumeInactif;PctInactif;PlusAncien");
                    foreach (var r in ownRows)
                    {
                        csvOut.Append(CsvSecurity.SanitizeField(r.Owner)).Append(';')
                              .Append(CsvSecurity.SanitizeField(r.LastEditorDisplay ?? "—")).Append(';')
                              .Append(r.FilesCount).Append(';')
                              .Append(CsvSecurity.SanitizeField(r.SizeStr)).Append(';')
                              .Append(r.RawSize).Append(';')
                              .Append(CsvSecurity.SanitizeField(r.PctStr)).Append(';')
                              .Append(r.ColdFilesCount).Append(';')
                              .Append(CsvSecurity.SanitizeField(r.ColdSizeStr)).Append(';')
                              .Append(CsvSecurity.SanitizeField(r.ColdPctStr)).Append(';')
                              .AppendLine(CsvSecurity.SanitizeField(r.OldestStr));
                    }
                    exportOwnersCsv = SafeFileSecurity.WriteTextFileCreateNew(exportOwnersCsv, csvOut.ToString(), new UTF8Encoding(true));
                }

                if (!string.IsNullOrWhiteSpace(exportHtml))
                {
                    var topFiles = Top100Engine.BuildTopFiles(rootNode, 25);
                    var ownRows = OwnersEngine.BuildOwnerQuotas(rootNode, 2);
                    var topDirs = rootNode.SubFolders.OrderByDescending(d => d.RawSize).Take(25).ToList();

                    var sb = new StringBuilder();
                    sb.AppendLine("<!DOCTYPE html><html lang='fr'><head><meta charset='utf-8'/>" + HtmlJsSecurity.StrictReportCspMeta + "<title>TreeGauge 1.0.0 — Rapport d'audit</title>");
                    sb.AppendLine("<style>body{font-family:'Segoe UI',sans-serif;background:#0f172a;color:#e2e8f0;margin:24px;}h1{color:#38bdf8;}h2{color:#93c5fd;margin-top:26px;}table{width:100%;border-collapse:collapse;background:#1e293b;border-radius:8px;overflow:hidden;}th,td{padding:8px 10px;border-bottom:1px solid #334155;text-align:left;font-size:13px;}th{background:#0b1220;color:#cbd5e1;}.kpi{display:inline-block;background:#1e293b;border:1px solid #334155;border-radius:8px;padding:10px 16px;margin:0 10px 10px 0;}</style></head><body>");
                    sb.AppendLine("<h1>TreeGauge 1.0.0 (.NET 8) — Rapport d'audit planifié</h1>");
                    sb.AppendLine("<p>Cible : <b>" + WebUtility.HtmlEncode(rootNode.FullPath) + "</b> | Généré le " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " (durée : " + sw.Elapsed.ToString(@"mm\:ss") + ")</p>");
                    sb.AppendLine("<div class='kpi'><b>Volume total</b><br/>" + FolderNode.FormatBytes(rootNode.RawSize) + "</div>");
                    sb.AppendLine("<div class='kpi'><b>Fichiers</b><br/>" + scanRes.TotalFiles + "</div>");
                    sb.AppendLine("<div class='kpi'><b>Dossiers</b><br/>" + scanRes.TotalFolders + "</div>");
                    sb.AppendLine("<h2>Top 25 sous-dossiers</h2><table><tr><th>Dossier</th><th>Taille</th><th>Fichiers</th><th>Propriétaire</th></tr>");
                    foreach (var d in topDirs)
                        sb.AppendLine("<tr><td>" + WebUtility.HtmlEncode(d.Name) + "</td><td>" + FolderNode.FormatBytes(d.RawSize) + "</td><td>" + d.TotalFilesCount + "</td><td>" + WebUtility.HtmlEncode(d.Owner) + "</td></tr>");
                    sb.AppendLine("</table><h2>Top 15 propriétaires (&gt; 2 ans inactifs)</h2><table><tr><th>Propriétaire</th><th>Dernier enregistrement</th><th>Fichiers</th><th>Volume</th><th>% Total</th><th>Volume inactif</th><th>% Inactif</th></tr>");
                    foreach (var o in ownRows.Take(15))
                        sb.AppendLine("<tr><td>" + WebUtility.HtmlEncode(o.Owner) + "</td><td>" + WebUtility.HtmlEncode(o.LastEditorDisplay ?? "—") + "</td><td>" + o.FilesCount + "</td><td>" + WebUtility.HtmlEncode(o.SizeStr) + "</td><td>" + WebUtility.HtmlEncode(o.PctStr) + "</td><td>" + WebUtility.HtmlEncode(o.ColdSizeStr) + "</td><td>" + WebUtility.HtmlEncode(o.ColdPctStr) + "</td></tr>");
                    sb.AppendLine("</table><h2>Top 25 plus gros fichiers</h2><table><tr><th>Fichier</th><th>Taille</th><th>Modifié</th><th>Chemin</th></tr>");
                    foreach (var tf in topFiles)
                        sb.AppendLine("<tr><td>" + WebUtility.HtmlEncode(tf.Name) + "</td><td>" + WebUtility.HtmlEncode(tf.SizeStr) + "</td><td>" + WebUtility.HtmlEncode(tf.ModifStr) + "</td><td>" + WebUtility.HtmlEncode(tf.FullPath) + "</td></tr>");
                    sb.AppendLine("</table></body></html>");
                    exportHtml = SafeFileSecurity.WriteTextFileCreateNew(exportHtml, sb.ToString(), new UTF8Encoding(true));
                }

                Console.WriteLine($"[TreeGauge 1.0.0 CLI] OK | Path={rootNode.FullPath} | Size={FolderNode.FormatBytes(rootNode.RawSize)} | Files={scanRes.TotalFiles} | Folders={scanRes.TotalFolders} | Elapsed={sw.Elapsed:mm\\:ss}");
                if (!string.IsNullOrEmpty(savedSnapPath)) Console.WriteLine("[TreeGauge 1.0.0 CLI] Snapshot: " + savedSnapPath);
                if (!string.IsNullOrEmpty(exportHtml)) Console.WriteLine("[TreeGauge 1.0.0 CLI] HTML: " + exportHtml);
                if (!string.IsNullOrEmpty(exportOwnersCsv)) Console.WriteLine("[TreeGauge 1.0.0 CLI] Owners CSV: " + exportOwnersCsv);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[TreeGauge 1.0.0 CLI] ERREUR : " + ex.Message);
                return 1;
            }
        }
    }

    /// <summary>
    /// Services UI partagés (chargement sécurisé des ressources embarquées, XamlReader sans XXE, SplashScreen).
    /// </summary>
    internal static class Program
    {
        private static Window _splashWindow;
        private static TextBlock _splashStatusText;
        private static ProgressBar _splashProgressBar;
        private static DateTime _splashStartUtc = DateTime.UtcNow;

        internal static BitmapImage SplashBitmap { get; private set; }
        internal static bool SelfIntegrityVerified => ExecutableIntegrityVerifier.IsVerified;
        internal static string ExecutableSha256 => ExecutableIntegrityVerifier.ExecutableSha256;

        internal static string LoadEmbeddedText(string resourceName)
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException("Ressource embarquée introuvable : " + resourceName);
            using var sr = new StreamReader(s, Encoding.UTF8);
            return sr.ReadToEnd();
        }

        internal static BitmapImage LoadEmbeddedBitmap(string resourceName)
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
            if (s == null) return null;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            ms.Position = 0;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }

        internal static Window LoadXamlWindow(string xamlText)
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            };
            using var sr = new StringReader(xamlText);
            using var xr = XmlReader.Create(sr, settings);
            return (Window)XamlReader.Load(xr);
        }

        internal static void ShowSplashScreen()
        {
            try
            {
                _splashStartUtc = DateTime.UtcNow;
                string spXaml = LoadEmbeddedText("TreeGauge.SplashWindow.xaml");
                _splashWindow = LoadXamlWindow(spXaml);
                var imgBorder = _splashWindow.FindName("ImgSplashBorder") as Border;
                _splashStatusText = _splashWindow.FindName("LblSplashStatus") as TextBlock;
                _splashProgressBar = _splashWindow.FindName("SplashProgress") as ProgressBar;

                SplashBitmap = LoadEmbeddedBitmap("TreeGauge.Splash.jpg");
                if (imgBorder != null && SplashBitmap != null)
                {
                    var brush = new ImageBrush(SplashBitmap) { Stretch = Stretch.UniformToFill };
                    RenderOptions.SetBitmapScalingMode(imgBorder, BitmapScalingMode.HighQuality);
                    imgBorder.Background = brush;
                }
                _splashWindow.Show();
                UpdateSplashStatus("Démarrage natif .NET 8 WPF...", 20);
            }
            catch
            {
                CloseSplashScreen(true);
            }
        }

        internal static void UpdateSplashStatus(string msg, int pct)
        {
            if (_splashWindow == null) return;
            try
            {
                if (_splashStatusText != null) _splashStatusText.Text = msg;
                if (_splashProgressBar != null) _splashProgressBar.Value = Math.Max(0, Math.Min(100, pct));
                _splashWindow.Dispatcher.Invoke(new Action(delegate { }), DispatcherPriority.Render);
            }
            catch { }
        }

        internal static void CloseSplashScreen(bool immediate)
        {
            if (_splashWindow == null) return;
            Window sw = _splashWindow;
            _splashWindow = null;
            try
            {
                if (immediate) { sw.Close(); return; }
                double elapsedMs = (DateTime.UtcNow - _splashStartUtc).TotalMilliseconds;
                int delayMs = Math.Max(0, (int)(450.0 - elapsedMs));
                void FadeOut()
                {
                    try
                    {
                        var anim = new DoubleAnimation(1.0, 0.0, new Duration(TimeSpan.FromMilliseconds(160)));
                        anim.Completed += delegate { try { sw.Close(); } catch { } };
                        sw.BeginAnimation(UIElement.OpacityProperty, anim);
                    }
                    catch { try { sw.Close(); } catch { } }
                }
                if (delayMs > 40)
                {
                    var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(delayMs) };
                    t.Tick += delegate { t.Stop(); FadeOut(); };
                    t.Start();
                }
                else FadeOut();
            }
            catch { try { sw.Close(); } catch { } }
        }
    }
}
