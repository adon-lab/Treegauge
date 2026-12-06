using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using TreeGaugeCore;

namespace TreeGaugeWpf
{
    // =========================================================================
    // TreeGauge 1.0.0 — HÔTE MICROSOFT EDGE WEBVIEW2 NATIF (COM DIRECT, ZÉRO IE WEBBROWSER,
    //       ZÉRO DLL EXTERNE À LIVRER, SIGNATURE AUTHENTICODE MICROSOFT VÉRIFIÉE)
    // =========================================================================
    internal static class WebView2SsoHost
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string lpLibFileName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)]
        private delegate int CreateWebViewEnvironmentWithOptionsInternalDelegate(
            [MarshalAs(UnmanagedType.I1)] bool checkRunningInstance,
            int runtimeType,
            [MarshalAs(UnmanagedType.LPWStr)] string userDataFolder,
            IntPtr environmentOptions,
            [MarshalAs(UnmanagedType.Interface)] ICoreWebView2CreateCoreWebView2EnvironmentCompletedHandler environmentCreatedHandler);

        private static IntPtr _loadedModule = IntPtr.Zero;
        private static CreateWebViewEnvironmentWithOptionsInternalDelegate _createEnvFn;

        // ---------------------------------------------------------------------
        // Interfaces COM officielles Microsoft Edge WebView2 (WebView2.h ABI)
        // ---------------------------------------------------------------------
        [ComImport, Guid("4E8A3389-C9D8-4BD2-B6B5-124FEE6CC14D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICoreWebView2CreateCoreWebView2EnvironmentCompletedHandler
        {
            [PreserveSig]
            int Invoke(int errorCode, [MarshalAs(UnmanagedType.Interface)] ICoreWebView2Environment createdEnvironment);
        }

        [ComImport, Guid("B96D755E-0319-4E92-A296-23436F46A1FC"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICoreWebView2Environment
        {
            [PreserveSig]
            int CreateCoreWebView2Controller(
                IntPtr parentWindow,
                [MarshalAs(UnmanagedType.Interface)] ICoreWebView2CreateCoreWebView2ControllerCompletedHandler handler);
        }

        [ComImport, Guid("6C4819F3-C9B7-4260-8127-C9F5BDE7F68C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICoreWebView2CreateCoreWebView2ControllerCompletedHandler
        {
            [PreserveSig]
            int Invoke(int errorCode, [MarshalAs(UnmanagedType.Interface)] ICoreWebView2Controller createdController);
        }

        [ComImport, Guid("4D00C0D1-9434-4EB6-8078-8697A560334F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICoreWebView2Controller
        {
            [PreserveSig] int get_IsVisible([MarshalAs(UnmanagedType.Bool)] out bool isVisible);
            [PreserveSig] int put_IsVisible([MarshalAs(UnmanagedType.Bool)] bool isVisible);
            [PreserveSig] int get_Bounds(out RECT bounds);
            [PreserveSig] int put_Bounds(RECT bounds);
            [PreserveSig] int get_ZoomFactor(out double zoomFactor);
            [PreserveSig] int put_ZoomFactor(double zoomFactor);
            [PreserveSig] int add_ZoomFactorChanged(IntPtr eventHandler, out long token);
            [PreserveSig] int remove_ZoomFactorChanged(long token);
            [PreserveSig] int SetBoundsAndZoomFactor(RECT bounds, double zoomFactor);
            [PreserveSig] int MoveFocus(int reason);
            [PreserveSig] int add_MoveFocusRequested(IntPtr eventHandler, out long token);
            [PreserveSig] int remove_MoveFocusRequested(long token);
            [PreserveSig] int add_GotFocus(IntPtr eventHandler, out long token);
            [PreserveSig] int remove_GotFocus(long token);
            [PreserveSig] int add_LostFocus(IntPtr eventHandler, out long token);
            [PreserveSig] int remove_LostFocus(long token);
            [PreserveSig] int add_AcceleratorKeyPressed(IntPtr eventHandler, out long token);
            [PreserveSig] int remove_AcceleratorKeyPressed(long token);
            [PreserveSig] int get_ParentWindow(out IntPtr parentWindow);
            [PreserveSig] int put_ParentWindow(IntPtr parentWindow);
            [PreserveSig] int NotifyParentWindowPositionChanged();
            [PreserveSig] int Close();
            [PreserveSig] int get_CoreWebView2([MarshalAs(UnmanagedType.Interface)] out ICoreWebView2 coreWebView2);
        }

        [ComImport, Guid("76ECEACB-0462-4D94-AC83-423A6793775E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICoreWebView2
        {
            [PreserveSig] int get_Settings(out IntPtr settings);
            [PreserveSig] int get_Source([MarshalAs(UnmanagedType.LPWStr)] out string uri);
            [PreserveSig] int Navigate([MarshalAs(UnmanagedType.LPWStr)] string uri);
        }

        // ICoreWebView2_2 hérite des 58 méthodes de ICoreWebView2 avant ses 6 méthodes propres jusqu'à get_CookieManager
        [ComImport, Guid("9E8F0CF8-E670-4B5E-B2BC-73E061E3184C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICoreWebView2_2
        {
            // Slots 1..58 de ICoreWebView2 (IUnknown = 0..2)
            void _P01(); void _P02(); void _P03(); void _P04(); void _P05();
            void _P06(); void _P07(); void _P08(); void _P09(); void _P10();
            void _P11(); void _P12(); void _P13(); void _P14(); void _P15();
            void _P16(); void _P17(); void _P18(); void _P19(); void _P20();
            void _P21(); void _P22(); void _P23(); void _P24(); void _P25();
            void _P26(); void _P27(); void _P28(); void _P29(); void _P30();
            void _P31(); void _P32(); void _P33(); void _P34(); void _P35();
            void _P36(); void _P37(); void _P38(); void _P39(); void _P40();
            void _P41(); void _P42(); void _P43(); void _P44(); void _P45();
            void _P46(); void _P47(); void _P48(); void _P49(); void _P50();
            void _P51(); void _P52(); void _P53(); void _P54(); void _P55();
            void _P56(); void _P57(); void _P58();
            // Slots 59..64 de ICoreWebView2_2
            void _AddWebResourceResponseReceived();
            void _RemoveWebResourceResponseReceived();
            void _NavigateWithWebResourceRequest();
            void _AddDOMContentLoaded();
            void _RemoveDOMContentLoaded();
            [PreserveSig] int get_CookieManager([MarshalAs(UnmanagedType.Interface)] out ICoreWebView2CookieManager cookieManager);
        }

        [ComImport, Guid("177CD9E7-B6F5-451A-94A0-5D7A3A4C4141"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICoreWebView2CookieManager
        {
            void _CreateCookie();
            void _CopyCookie();
            [PreserveSig]
            int GetCookies(
                [MarshalAs(UnmanagedType.LPWStr)] string uri,
                [MarshalAs(UnmanagedType.Interface)] ICoreWebView2GetCookiesCompletedHandler handler);
        }

        [ComImport, Guid("5A4F5069-5C15-47C3-8646-F4DE1C116670"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICoreWebView2GetCookiesCompletedHandler
        {
            [PreserveSig]
            int Invoke(int errorCode, [MarshalAs(UnmanagedType.Interface)] ICoreWebView2CookieList cookieList);
        }

        [ComImport, Guid("F7F6F714-5D2A-43C6-9503-346ECE02D186"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICoreWebView2CookieList
        {
            [PreserveSig] int get_Count(out uint count);
            [PreserveSig] int GetValueAtIndex(uint index, [MarshalAs(UnmanagedType.Interface)] out ICoreWebView2Cookie cookie);
        }

        [ComImport, Guid("AD26D6BE-1486-43E6-BF87-A2034006CA21"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICoreWebView2Cookie
        {
            [PreserveSig] int get_Name([MarshalAs(UnmanagedType.LPWStr)] out string name);
            [PreserveSig] int get_Value([MarshalAs(UnmanagedType.LPWStr)] out string value);
        }

        // ---------------------------------------------------------------------
        // Handlers COM managés
        // ---------------------------------------------------------------------
        private sealed class EnvCompletedHandler : ICoreWebView2CreateCoreWebView2EnvironmentCompletedHandler
        {
            private readonly Action<int, ICoreWebView2Environment> _cb;
            public EnvCompletedHandler(Action<int, ICoreWebView2Environment> cb) { _cb = cb; }
            public int Invoke(int errorCode, ICoreWebView2Environment createdEnvironment)
            {
                try { _cb(errorCode, createdEnvironment); } catch { }
                return 0;
            }
        }

        private sealed class ControllerCompletedHandler : ICoreWebView2CreateCoreWebView2ControllerCompletedHandler
        {
            private readonly Action<int, ICoreWebView2Controller> _cb;
            public ControllerCompletedHandler(Action<int, ICoreWebView2Controller> cb) { _cb = cb; }
            public int Invoke(int errorCode, ICoreWebView2Controller createdController)
            {
                try { _cb(errorCode, createdController); } catch { }
                return 0;
            }
        }

        private sealed class GetCookiesHandler : ICoreWebView2GetCookiesCompletedHandler
        {
            private readonly Action<int, ICoreWebView2CookieList> _cb;
            public GetCookiesHandler(Action<int, ICoreWebView2CookieList> cb) { _cb = cb; }
            public int Invoke(int errorCode, ICoreWebView2CookieList cookieList)
            {
                try { _cb(errorCode, cookieList); } catch { }
                return 0;
            }
        }

        // ---------------------------------------------------------------------
        // Détection sécurisée du Runtime Microsoft Edge WebView2
        // ---------------------------------------------------------------------
        internal static string FindVerifiedWebView2Dll(out string error)
        {
            error = "";
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string pf64 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

            // Priorité stricte : Evergreen WebView2 Runtime (EdgeWebView\Application) — requis pour runtimeType=0.
            // Repli uniquement si absent sur Edge Beta/Dev/Canary/Stable.
            string[][] rootGroups = new string[][]
            {
                new string[]
                {
                    Path.Combine(pf86 ?? "", @"Microsoft\EdgeWebView\Application"),
                    Path.Combine(pf64 ?? "", @"Microsoft\EdgeWebView\Application")
                },
                new string[]
                {
                    Path.Combine(pf86 ?? "", @"Microsoft\Edge\Application"),
                    Path.Combine(pf64 ?? "", @"Microsoft\Edge\Application")
                }
            };

            string lastErr = "";
            for (int g = 0; g < rootGroups.Length; g++)
            {
                var candidates = new List<Tuple<Version, string>>();
                for (int r = 0; r < rootGroups[g].Length; r++)
                {
                    string root = rootGroups[g][r];
                    if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
                    try
                    {
                        foreach (string dir in Directory.GetDirectories(root))
                        {
                            string name = Path.GetFileName(dir);
                            Version ver;
                            if (!Version.TryParse(name, out ver)) continue;
                            string dll = Path.Combine(dir, @"EBWebView\x64\EmbeddedBrowserWebView.dll");
                            if (File.Exists(dll))
                                candidates.Add(Tuple.Create(ver, dll));
                        }
                    }
                    catch { }
                }

                if (candidates.Count == 0) continue;
                candidates.Sort(delegate(Tuple<Version, string> a, Tuple<Version, string> b)
                {
                    return b.Item1.CompareTo(a.Item1);
                });

                for (int i = 0; i < candidates.Count; i++)
                {
                    string dll = candidates[i].Item2;
                    string authErr;
                    if (AuthenticodeVerifier.VerifyMicrosoftSignedBinary(dll, true, out authErr))
                        return dll;
                    lastErr = authErr;
                }
            }

            error = string.IsNullOrWhiteSpace(lastErr)
                ? "Microsoft Edge WebView2 Runtime introuvable ou signature Microsoft non vérifiée."
                : lastErr;
            return "";
        }

        private static bool EnsureLoaded(out string error)
        {
            error = "";
            if (_createEnvFn != null) return true;
            string dll = FindVerifiedWebView2Dll(out error);
            if (string.IsNullOrEmpty(dll)) return false;

            IntPtr h = LoadLibraryW(dll);
            if (h == IntPtr.Zero)
            {
                error = "Impossible de charger EmbeddedBrowserWebView.dll (Win32=" + Marshal.GetLastWin32Error() + ").";
                return false;
            }
            IntPtr proc = GetProcAddress(h, "CreateWebViewEnvironmentWithOptionsInternal");
            if (proc == IntPtr.Zero)
            {
                error = "Point d'entrée CreateWebViewEnvironmentWithOptionsInternal introuvable.";
                return false;
            }
            _loadedModule = h;
            _createEnvFn = (CreateWebViewEnvironmentWithOptionsInternalDelegate)Marshal.GetDelegateForFunctionPointer(
                proc, typeof(CreateWebViewEnvironmentWithOptionsInternalDelegate));
            return true;
        }

        // ---------------------------------------------------------------------
        // Fenêtre modale SSO Microsoft Edge WebView2 (capture FedAuth / rtFa)
        // ---------------------------------------------------------------------
        internal static string ShowSharePointSsoDialog(Window owner, string siteUrl, bool isDarkTheme, bool isEn, out string errorMsg)
        {
            errorMsg = "";
            Uri targetUri;
            if (string.IsNullOrWhiteSpace(siteUrl) || !Uri.TryCreate(siteUrl.Trim(), UriKind.Absolute, out targetUri) ||
                !string.Equals(targetUri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
            {
                errorMsg = isEn ? "Invalid HTTPS SharePoint URL." : "URL SharePoint HTTPS invalide.";
                return "";
            }

            string loadErr;
            if (!EnsureLoaded(out loadErr))
            {
                errorMsg = loadErr;
                return "";
            }

            string userDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TreeGauge", "WebView2SSO");
            try
            {
                if (!Directory.Exists(userDataDir)) Directory.CreateDirectory(userDataDir);
                SafeFileSecurity.HardenAppDataDirectoryAcl(userDataDir);
            }
            catch { }

            string capturedCookie = "";
            string targetHost = targetUri.Host ?? "";

            var form = new System.Windows.Forms.Form
            {
                Text = isEn ? "TreeGauge 1.0.0 — SharePoint SSO (Microsoft Edge WebView2)" : "TreeGauge 1.0.0 — Connexion SharePoint SSO (Microsoft Edge WebView2)",
                Width = 1020,
                Height = 740,
                MinimumSize = new System.Drawing.Size(760, 520),
                StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen,
                BackColor = isDarkTheme ? Color.FromArgb(32, 32, 32) : Color.FromArgb(243, 245, 249),
                ForeColor = isDarkTheme ? Color.White : Color.FromArgb(15, 23, 42)
            };

            var topBar = new System.Windows.Forms.Panel
            {
                Dock = System.Windows.Forms.DockStyle.Top,
                Height = 52,
                Padding = new System.Windows.Forms.Padding(12, 8, 12, 8),
                BackColor = isDarkTheme ? Color.FromArgb(30, 53, 77) : Color.FromArgb(239, 246, 255)
            };

            var lblInfo = new System.Windows.Forms.Label
            {
                Dock = System.Windows.Forms.DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 9.5f, System.Drawing.FontStyle.Regular),
                ForeColor = isDarkTheme ? Color.FromArgb(153, 214, 255) : Color.FromArgb(30, 58, 138),
                Text = isEn
                    ? "Starting Microsoft Edge WebView2 SSO for " + targetHost + "..."
                    : "Démarrage de Microsoft Edge WebView2 SSO pour " + targetHost + "..."
            };

            var btnCapture = new System.Windows.Forms.Button
            {
                Dock = System.Windows.Forms.DockStyle.Right,
                Width = 185,
                Text = isEn ? "Capture session now" : "Capturer la session",
                FlatStyle = System.Windows.Forms.FlatStyle.Flat,
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9f, System.Drawing.FontStyle.Bold),
                Enabled = false,
                Cursor = System.Windows.Forms.Cursors.Hand
            };
            btnCapture.FlatAppearance.BorderSize = 0;

            var btnCancel = new System.Windows.Forms.Button
            {
                Dock = System.Windows.Forms.DockStyle.Right,
                Width = 95,
                Text = isEn ? "Cancel" : "Annuler",
                FlatStyle = System.Windows.Forms.FlatStyle.Flat,
                BackColor = isDarkTheme ? Color.FromArgb(55, 55, 55) : Color.White,
                ForeColor = isDarkTheme ? Color.White : Color.FromArgb(15, 23, 42),
                Font = new Font("Segoe UI", 9f, System.Drawing.FontStyle.Regular),
                Cursor = System.Windows.Forms.Cursors.Hand
            };
            btnCancel.FlatAppearance.BorderColor = isDarkTheme ? Color.FromArgb(90, 90, 90) : Color.FromArgb(203, 213, 225);

            var spacer = new System.Windows.Forms.Panel { Dock = System.Windows.Forms.DockStyle.Right, Width = 8 };

            topBar.Controls.Add(lblInfo);
            topBar.Controls.Add(spacer);
            topBar.Controls.Add(btnCapture);
            topBar.Controls.Add(new System.Windows.Forms.Panel { Dock = System.Windows.Forms.DockStyle.Right, Width = 8 });
            topBar.Controls.Add(btnCancel);

            var hostPanel = new System.Windows.Forms.Panel
            {
                Dock = System.Windows.Forms.DockStyle.Fill,
                BackColor = isDarkTheme ? Color.FromArgb(32, 32, 32) : Color.White
            };

            form.Controls.Add(hostPanel);
            form.Controls.Add(topBar);

            ICoreWebView2Controller controller = null;
            ICoreWebView2 webview = null;
            ICoreWebView2CookieManager cookieMgr = null;
            bool pollBusy = false;
            bool closing = false;
            bool capturedDone = false;
            var pollTimer = new System.Windows.Forms.Timer { Interval = 550 };

            // Garde les références COM vivantes tant que le formulaire est ouvert
            var keptHandlers = new List<object>();

            Action<string> setInfoSafe = delegate(string msg)
            {
                if (closing || form.IsDisposed) return;
                try
                {
                    if (form.InvokeRequired) form.BeginInvoke(new Action(delegate { if (!closing && !form.IsDisposed) lblInfo.Text = msg; }));
                    else lblInfo.Text = msg;
                }
                catch { }
            };

            Action updateBounds = delegate
            {
                if (controller == null || closing) return;
                try
                {
                    var r = new RECT { Left = 0, Top = 0, Right = hostPanel.ClientSize.Width, Bottom = hostPanel.ClientSize.Height };
                    controller.put_Bounds(r);
                }
                catch { }
            };

            Action<bool> tryCaptureCookies = delegate(bool forceManual)
            {
                if (closing || capturedDone || cookieMgr == null || pollBusy) return;
                // En mode auto, on attend que WebView2 soit effectivement sur l'hôte SharePoint cible (pas encore sur login.microsoftonline.com)
                if (!forceManual && webview != null)
                {
                    try
                    {
                        string curUri;
                        if (webview.get_Source(out curUri) == 0 && !string.IsNullOrWhiteSpace(curUri))
                        {
                            Uri cu;
                            if (!Uri.TryCreate(curUri, UriKind.Absolute, out cu) ||
                                !string.Equals(cu.Host, targetHost, StringComparison.OrdinalIgnoreCase))
                            {
                                return;
                            }
                        }
                        else return;
                    }
                    catch { return; }
                }

                pollBusy = true;
                var hCookies = new GetCookiesHandler(delegate(int hr, ICoreWebView2CookieList list)
                {
                    pollBusy = false;
                    if (closing || capturedDone || hr != 0 || list == null) return;
                    try
                    {
                        uint cnt;
                        if (list.get_Count(out cnt) != 0 || cnt == 0)
                        {
                            if (forceManual)
                            {
                                setInfoSafe(isEn
                                    ? "No SharePoint cookie found yet — finish signing in on " + targetHost + " first."
                                    : "Aucun cookie SharePoint trouvé — terminez d'abord la connexion sur " + targetHost + ".");
                            }
                            return;
                        }

                        var pairs = new List<string>();
                        bool hasAuth = false;
                        for (uint i = 0; i < cnt; i++)
                        {
                            ICoreWebView2Cookie ck;
                            if (list.GetValueAtIndex(i, out ck) == 0 && ck != null)
                            {
                                string n, v;
                                if (ck.get_Name(out n) == 0 && ck.get_Value(out v) == 0 && !string.IsNullOrEmpty(n))
                                {
                                    pairs.Add(n + "=" + (v ?? ""));
                                    if (string.Equals(n, "FedAuth", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(n, "rtFa", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(n, "SPOIDCRL", StringComparison.OrdinalIgnoreCase))
                                    {
                                        hasAuth = true;
                                    }
                                }
                            }
                        }

                        if (hasAuth && pairs.Count > 0)
                        {
                            capturedDone = true;
                            capturedCookie = string.Join("; ", pairs.ToArray());
                            // IMPORTANT : ne JAMAIS appeler form.Close() / controller.Close() de façon synchrone
                            // depuis l'intérieur d'un callback COM WebView2 (crash réentrant dans EmbeddedBrowserWebView.dll).
                            // On diffère toujours la fermeture via BeginInvoke après retour de Invoke().
                            try
                            {
                                if (!form.IsDisposed && form.IsHandleCreated)
                                {
                                    form.BeginInvoke(new Action(delegate
                                    {
                                        try { pollTimer.Stop(); } catch { }
                                        if (!form.IsDisposed)
                                        {
                                            form.DialogResult = System.Windows.Forms.DialogResult.OK;
                                            form.Close();
                                        }
                                    }));
                                }
                            }
                            catch { }
                        }
                        else if (forceManual)
                        {
                            setInfoSafe(isEn
                                ? "Authenticated session cookie (FedAuth / rtFa) not ready yet — wait for SharePoint to load."
                                : "Cookie de session (FedAuth / rtFa) pas encore reçu — attendez l'affichage complet du site SharePoint.");
                        }
                    }
                    catch { }
                });
                keptHandlers.Add(hCookies);
                try { cookieMgr.GetCookies(targetUri.AbsoluteUri, hCookies); }
                catch { pollBusy = false; }
            };

            btnCapture.Click += delegate { tryCaptureCookies(true); };
            btnCancel.Click += delegate { form.DialogResult = System.Windows.Forms.DialogResult.Cancel; form.Close(); };
            pollTimer.Tick += delegate { tryCaptureCookies(false); };
            hostPanel.Resize += delegate { updateBounds(); };
            form.Move += delegate { try { if (controller != null && !closing) controller.NotifyParentWindowPositionChanged(); } catch { } };

            form.Shown += delegate
            {
                try
                {
                    if (form.Handle != IntPtr.Zero) ThemeHelper.SetTitleBarDarkMode(form.Handle, isDarkTheme);
                }
                catch { }

                var envHandler = new EnvCompletedHandler(delegate(int hrEnv, ICoreWebView2Environment env)
                {
                    if (closing) return;
                    if (hrEnv != 0 || env == null)
                    {
                        setInfoSafe((isEn ? "WebView2 init error: 0x" : "Erreur initialisation WebView2 : 0x") + hrEnv.ToString("X8"));
                        return;
                    }
                    var ctrlHandler = new ControllerCompletedHandler(delegate(int hrCtrl, ICoreWebView2Controller ctrl)
                    {
                        if (closing)
                        {
                            try { if (ctrl != null) ctrl.Close(); } catch { }
                            return;
                        }
                        if (hrCtrl != 0 || ctrl == null)
                        {
                            setInfoSafe((isEn ? "WebView2 controller error: 0x" : "Erreur contrôleur WebView2 : 0x") + hrCtrl.ToString("X8"));
                            return;
                        }
                        controller = ctrl;
                        try
                        {
                            updateBounds();
                            controller.put_IsVisible(true);
                            if (controller.get_CoreWebView2(out webview) == 0 && webview != null)
                            {
                                var wv2 = webview as ICoreWebView2_2;
                                if (wv2 != null)
                                {
                                    wv2.get_CookieManager(out cookieMgr);
                                }
                                setInfoSafe(isEn
                                    ? "Sign in via Microsoft SSO — TreeGauge will capture your session automatically once SharePoint loads."
                                    : "Connectez-vous en SSO — TreeGauge capturera automatiquement la session dès l'affichage de SharePoint.");
                                btnCapture.Enabled = (cookieMgr != null);
                                webview.Navigate(targetUri.AbsoluteUri);
                                pollTimer.Start();
                            }
                        }
                        catch (Exception ex)
                        {
                            setInfoSafe("Erreur WebView2 : " + ex.Message);
                        }
                    });
                    keptHandlers.Add(ctrlHandler);
                    try { env.CreateCoreWebView2Controller(hostPanel.Handle, ctrlHandler); }
                    catch (Exception ex) { setInfoSafe("Erreur contrôleur WebView2 : " + ex.Message); }
                });
                keptHandlers.Add(envHandler);

                try
                {
                    int hr = _createEnvFn(true, 0, userDataDir, IntPtr.Zero, envHandler);
                    if (hr != 0)
                    {
                        setInfoSafe((isEn ? "Failed to create WebView2 environment: 0x" : "Échec création environnement WebView2 : 0x") + hr.ToString("X8"));
                    }
                }
                catch (Exception ex)
                {
                    setInfoSafe("Erreur WebView2 : " + ex.Message);
                }
            };

            form.FormClosing += delegate
            {
                closing = true;
                try { pollTimer.Stop(); pollTimer.Dispose(); } catch { }
                // Ferme proprement le contrôleur WebView2 sans forcer Marshal.ReleaseComObject sur les RCW en cours
                var cToClose = controller;
                controller = null;
                cookieMgr = null;
                webview = null;
                if (cToClose != null)
                {
                    try { cToClose.Close(); } catch { }
                }
            };

            if (owner != null)
            {
                try
                {
                    IntPtr ownerHwnd = new WindowInteropHelper(owner).Handle;
                    if (ownerHwnd != IntPtr.Zero)
                    {
                        form.ShowDialog(new Win32WindowWrapper(ownerHwnd));
                        return capturedCookie;
                    }
                }
                catch { }
            }
            form.ShowDialog();
            return capturedCookie;
        }

        private sealed class Win32WindowWrapper : System.Windows.Forms.IWin32Window
        {
            private readonly IntPtr _hwnd;
            public Win32WindowWrapper(IntPtr hwnd) { _hwnd = hwnd; }
            public IntPtr Handle { get { return _hwnd; } }
        }
    }
}
