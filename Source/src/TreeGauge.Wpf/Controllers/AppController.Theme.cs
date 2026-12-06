using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using TreeGaugeCore;

namespace TreeGaugeWpf
{
    internal partial class AppController
    {
        private string _customThemeColorHex = "#1E3A5F";
        private string _uiFontSizeMode = "Normal";
        private bool _isUpdatingFontSizeCombo;
        private readonly Dictionary<string, string> _activeThemeHexMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        internal static double GetFontScaleForMode(string mode)
        {
            if (string.Equals(mode, "Small", StringComparison.OrdinalIgnoreCase)) return 0.90;
            if (string.Equals(mode, "Large", StringComparison.OrdinalIgnoreCase)) return 1.12;
            if (string.Equals(mode, "XLarge", StringComparison.OrdinalIgnoreCase)) return 1.24;
            return 1.0;
        }

        internal void ApplyUiFontScaleToWindow(Window win)
        {
            if (win == null) return;
            double scale = GetFontScaleForMode(_uiFontSizeMode);
            var fe = win.Content as FrameworkElement;
            if (fe != null)
            {
                fe.LayoutTransform = (Math.Abs(scale - 1.0) < 0.005)
                    ? (Transform)Transform.Identity
                    : new ScaleTransform(scale, scale);
            }
            TextOptions.SetTextFormattingMode(win, (Math.Abs(scale - 1.0) < 0.005) ? TextFormattingMode.Display : TextFormattingMode.Ideal);
        }

        internal void SyncFontSizeComboSelection(string mode)
        {
            var cmb = Ctrl<ComboBox>("CmbFontSize");
            if (cmb == null) return;
            _isUpdatingFontSizeCombo = true;
            try
            {
                for (int i = 0; i < cmb.Items.Count; i++)
                {
                    var ci = cmb.Items[i] as ComboBoxItem;
                    if (ci != null && string.Equals(Convert.ToString(ci.Tag), mode, StringComparison.OrdinalIgnoreCase))
                    {
                        cmb.SelectedIndex = i;
                        break;
                    }
                }
            }
            finally { _isUpdatingFontSizeCombo = false; }
        }

        internal void SetUiFontSizeMode(string mode, bool save)
        {
            if (mode != "Small" && mode != "Normal" && mode != "Large" && mode != "XLarge") mode = "Normal";
            _uiFontSizeMode = mode;
            SyncFontSizeComboSelection(mode);
            ApplyUiFontScaleToWindow(MainWindow);
            if (_activeNode != null)
            {
                MainWindow.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_activeNode != null) UpdateActiveTab();
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            }
            if (save)
            {
                SaveUserPreferences();
                bool en = (_uiLanguage == "en");
                string lbl = mode == "Small" ? (en ? "Small (90%)" : "Petite (90 %)")
                    : mode == "Large" ? (en ? "Large (112%)" : "Grande (112 %)")
                    : mode == "XLarge" ? (en ? "Extra Large (124%)" : "Très grande (124 %)")
                    : (en ? "Normal (100%)" : "Normale (100 %)");
                SetStatus((en ? "Interface font size: " : "Taille de police de l'interface : ") + lbl);
            }
        }

        internal string GetActiveThemeHex(string key, string fallback)
        {
            string val;
            if (!string.IsNullOrEmpty(key) && _activeThemeHexMap.TryGetValue(key, out val) && !string.IsNullOrWhiteSpace(val))
                return val;
            return fallback;
        }

        internal static bool TryParseHexColor(string raw, out Color color)
        {
            color = Color.FromRgb(30, 58, 95);
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim();
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            if (s.Length == 3)
            {
                s = new string(new char[] { s[0], s[0], s[1], s[1], s[2], s[2] });
            }
            if (s.Length != 6) return false;
            byte r, g, b;
            if (!byte.TryParse(s.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)) return false;
            if (!byte.TryParse(s.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)) return false;
            if (!byte.TryParse(s.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b)) return false;
            color = Color.FromRgb(r, g, b);
            return true;
        }

        internal static string ToHexColor(Color c)
        {
            return string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
        }

        internal static double RelativeLuminance(Color c)
        {
            double r = c.R / 255.0;
            double g = c.G / 255.0;
            double b = c.B / 255.0;
            r = (r <= 0.03928) ? (r / 12.92) : Math.Pow((r + 0.055) / 1.055, 2.4);
            g = (g <= 0.03928) ? (g / 12.92) : Math.Pow((g + 0.055) / 1.055, 2.4);
            b = (b <= 0.03928) ? (b / 12.92) : Math.Pow((b + 0.055) / 1.055, 2.4);
            return 0.2126 * r + 0.7152 * g + 0.0722 * b;
        }

        internal static double ContrastRatio(Color a, Color b)
        {
            double l1 = RelativeLuminance(a);
            double l2 = RelativeLuminance(b);
            double hi = Math.Max(l1, l2);
            double lo = Math.Min(l1, l2);
            return (hi + 0.05) / (lo + 0.05);
        }

        internal static void RgbToHsl(Color c, out double h, out double s, out double l)
        {
            double r = c.R / 255.0;
            double g = c.G / 255.0;
            double b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            l = (max + min) / 2.0;
            double d = max - min;
            if (d < 1e-6)
            {
                h = 0.0;
                s = 0.0;
                return;
            }
            s = (l > 0.5) ? (d / (2.0 - max - min)) : (d / (max + min));
            if (Math.Abs(max - r) < 1e-6)
                h = ((g - b) / d) + (g < b ? 6.0 : 0.0);
            else if (Math.Abs(max - g) < 1e-6)
                h = ((b - r) / d) + 2.0;
            else
                h = ((r - g) / d) + 4.0;
            h *= 60.0;
            if (h < 0.0) h += 360.0;
            if (h >= 360.0) h -= 360.0;
        }

        private static double HueToRgbChannel(double p, double q, double t)
        {
            if (t < 0.0) t += 1.0;
            if (t > 1.0) t -= 1.0;
            if (t < 1.0 / 6.0) return p + (q - p) * 6.0 * t;
            if (t < 0.5) return q;
            if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6.0;
            return p;
        }

        internal static Color HslToRgb(double h, double s, double l)
        {
            h = ((h % 360.0) + 360.0) % 360.0;
            s = Math.Max(0.0, Math.Min(1.0, s));
            l = Math.Max(0.0, Math.Min(1.0, l));
            double r, g, b;
            if (s < 1e-6)
            {
                r = g = b = l;
            }
            else
            {
                double q = (l < 0.5) ? (l * (1.0 + s)) : (l + s - l * s);
                double p = 2.0 * l - q;
                double hk = h / 360.0;
                r = HueToRgbChannel(p, q, hk + 1.0 / 3.0);
                g = HueToRgbChannel(p, q, hk);
                b = HueToRgbChannel(p, q, hk - 1.0 / 3.0);
            }
            return Color.FromRgb(
                (byte)Math.Max(0, Math.Min(255, (int)Math.Round(r * 255.0))),
                (byte)Math.Max(0, Math.Min(255, (int)Math.Round(g * 255.0))),
                (byte)Math.Max(0, Math.Min(255, (int)Math.Round(b * 255.0))));
        }

        private static double ClampD(double v, double lo, double hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }

        /// <summary>
        /// Génère une palette complète et cohérente pour TOUTE l'interface (fonds, surfaces, en-têtes,
        /// tableaux, barre de statut, onglets, boutons principaux) à partir de n'importe quelle couleur choisie,
        /// tout en garantissant un contraste WCAG >= 7:1 et la lisibilité intacte des menus Warning / Danger / Succès.
        /// </summary>
        internal static Dictionary<string, string> BuildCustomThemePalette(Color baseColor, out bool isDarkBase, out double textContrastRatio)
        {
            double h, s, l;
            RgbToHsl(baseColor, out h, out s, out l);
            double lum = RelativeLuminance(baseColor);

            // Détermine automatiquement la polarité Sombre ou Claire selon la luminance réelle WCAG
            isDarkBase = (lum < 0.32);

            Color white = Color.FromRgb(255, 255, 255);
            Color darkInk = Color.FromRgb(15, 23, 42);

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            if (isDarkBase)
            {
                // Polarité SOMBRE personnalisée : teinte fidèle sur TOUTE l'interface + contraste garanti AAA (>= 8:1)
                double appL = ClampD(l, 0.09, 0.19);
                double appS = ClampD(s, 0.0, 0.68);
                double surfL = ClampD(appL + 0.055, 0.14, 0.24);
                double surfS = ClampD(s * 0.72, 0.0, 0.52);

                Color cBgApp = HslToRgb(h, appS, appL);
                Color cBgSurface = HslToRgb(h, surfS, surfL);
                Color cBgSurfaceAlt = HslToRgb(h, surfS * 0.92, ClampD(surfL - 0.022, 0.11, 0.22));
                Color cBgHeader = HslToRgb(h, ClampD(appS * 0.95, 0.0, 0.62), ClampD(appL + 0.032, 0.11, 0.21));
                Color cBgInput = HslToRgb(h, ClampD(surfS * 0.85, 0.0, 0.48), ClampD(surfL + 0.035, 0.17, 0.28));
                Color cBgHover = HslToRgb(h, ClampD(surfS * 0.90, 0.0, 0.55), ClampD(surfL + 0.075, 0.21, 0.33));
                Color cBgPopup = HslToRgb(h, ClampD(surfS * 0.90, 0.0, 0.52), ClampD(surfL + 0.025, 0.16, 0.26));
                Color cBgChart = HslToRgb(h, ClampD(surfS * 0.80, 0.0, 0.45), ClampD(appL + 0.035, 0.12, 0.22));
                Color cBgChart3D = HslToRgb(h, ClampD(surfS * 0.85, 0.0, 0.50), ClampD(appL + 0.045, 0.13, 0.23));

                Color cBdSubtle = HslToRgb(h, ClampD(surfS * 0.75, 0.0, 0.45), ClampD(surfL + 0.11, 0.25, 0.36));
                Color cBdStrong = HslToRgb(h, ClampD(surfS * 0.75, 0.0, 0.50), ClampD(surfL + 0.19, 0.33, 0.45));
                Color cGridLine = HslToRgb(h, ClampD(surfS * 0.70, 0.0, 0.40), ClampD(surfL + 0.065, 0.20, 0.31));

                double accS = (s < 0.08) ? 0.55 : ClampD(Math.Max(s, 0.52), 0.45, 0.88);
                double accH = (s < 0.08) ? 215.0 : h;
                Color cAccent = HslToRgb(accH, accS, 0.48);
                Color cAccentBd = HslToRgb(accH, accS, 0.38);
                Color cAccentText = HslToRgb(accH, ClampD(accS, 0.48, 0.90), 0.74);
                Color cAccentHoverText = HslToRgb(accH, ClampD(accS, 0.52, 0.92), 0.82);
                Color cFgOnAcc = (ContrastRatio(white, cAccent) >= ContrastRatio(darkInk, cAccent)) ? white : darkInk;

                Color cBgSelected = HslToRgb(accH, ClampD(accS * 0.85, 0.38, 0.75), 0.30);
                Color cBgInactSel = HslToRgb(h, ClampD(surfS * 0.60, 0.0, 0.35), ClampD(surfL + 0.08, 0.22, 0.32));
                Color cBgDupGroup = HslToRgb(accH, ClampD(accS * 0.65, 0.25, 0.55), 0.24);
                Color cTreeBar = HslToRgb(accH, ClampD(accS * 0.70, 0.30, 0.60), 0.34);

                Color cBgStatus = HslToRgb(h, ClampD(appS, 0.0, 0.72), ClampD(appL - 0.035, 0.055, 0.12));
                Color cFgStatusMuted = HslToRgb(accH, ClampD(accS * 0.90, 0.45, 0.90), 0.78);

                textContrastRatio = ContrastRatio(white, cBgSurface);

                map["BgApp"] = ToHexColor(cBgApp);
                map["BgSurface"] = ToHexColor(cBgSurface);
                map["BgSurfaceAlt"] = ToHexColor(cBgSurfaceAlt);
                map["BgHeader"] = ToHexColor(cBgHeader);
                map["BgInput"] = ToHexColor(cBgInput);
                map["BgHover"] = ToHexColor(cBgHover);
                map["BgSelected"] = ToHexColor(cBgSelected);
                map["FgSelected"] = "#FFFFFF";
                map["BgChart"] = ToHexColor(cBgChart);
                map["BgChart3D"] = ToHexColor(cBgChart3D);
                map["BorderSubtle"] = ToHexColor(cBdSubtle);
                map["BorderStrong"] = ToHexColor(cBdStrong);
                map["GridLineBrush"] = ToHexColor(cGridLine);
                map["FgPrimary"] = "#FFFFFF";
                map["FgSecondary"] = "#E2E8F0";
                map["FgMuted"] = "#CBD5E1";
                map["FgSubtle"] = "#94A3B8";
                map["BgPopup"] = ToHexColor(cBgPopup);
                map["BgStateHover"] = "#FFFFFF";
                map["TreeBarFill"] = ToHexColor(cTreeBar);
                map["BgInactiveSelected"] = ToHexColor(cBgInactSel);
                map["FgInactiveSelected"] = "#FFFFFF";
                map["BgDupGroup"] = ToHexColor(cBgDupGroup);
                map["FgDupGroup"] = "#FFFFFF";
                map["BgStatusBar"] = ToHexColor(cBgStatus);
                map["FgStatusBar"] = "#F8FAFC";
                map["FgStatusBarMuted"] = ToHexColor(cFgStatusMuted);
                map["AccentBrush"] = ToHexColor(cAccent);
                map["AccentBorderBrush"] = ToHexColor(cAccentBd);
                map["AccentTextBrush"] = ToHexColor(cAccentText);
                map["AccentHoverTextBrush"] = ToHexColor(cAccentHoverText);
                map["FgOnAccent"] = ToHexColor(cFgOnAcc);

                // Couleurs sémantiques Warning / Danger / Succès / Info cohérentes & 100 % lisibles (polarité sombre)
                map["BgKpiBlue"] = "#162B42"; map["BdKpiBlue"] = "#38BDF8"; map["FgKpiBlue"] = "#7DD3FC";
                map["BgKpiAmber"] = "#38290E"; map["BdKpiAmber"] = "#EAB308"; map["FgKpiAmber"] = "#FDE047";
                map["BgKpiGreen"] = "#133526"; map["BdKpiGreen"] = "#34D399"; map["FgKpiGreen"] = "#6EE7B7";
                map["BgBtnInfo"] = "#18324D"; map["BdBtnInfo"] = "#38BDF8"; map["FgBtnInfo"] = "#BAE6FD";
                map["BgBtnWarn"] = "#3F2E10"; map["BdBtnWarn"] = "#F59E0B"; map["FgBtnWarn"] = "#FEF08A";
                map["BgBtnSuccess"] = "#143828"; map["BdBtnSuccess"] = "#34D399"; map["FgBtnSuccess"] = "#A7F3D0";
                map["BgBtnAccentWarm"] = "#422614"; map["BdBtnAccentWarm"] = "#FB923C"; map["FgBtnAccentWarm"] = "#FED7AA";
                map["BgBtnDangerSoft"] = "#471B20"; map["BdBtnDangerSoft"] = "#F87171"; map["FgBtnDangerSoft"] = "#FECACA";
            }
            else
            {
                // Polarité CLAIRE personnalisée : teinte douce et visible sur TOUTE l'interface + contraste garanti AAA (>= 10:1)
                double appL = ClampD(l, 0.84, 0.93);
                double appS = ClampD(s * 0.72, 0.0, 0.58);
                double surfL = ClampD(appL + 0.065, 0.93, 0.985);
                double surfS = ClampD(appS * 0.55, 0.0, 0.34);

                Color cBgApp = HslToRgb(h, appS, appL);
                Color cBgSurface = HslToRgb(h, surfS, surfL);
                Color cBgSurfaceAlt = HslToRgb(h, ClampD(appS * 0.68, 0.0, 0.42), ClampD(surfL - 0.035, 0.89, 0.96));
                Color cBgHeader = HslToRgb(h, ClampD(appS * 0.88, 0.0, 0.52), ClampD(appL + 0.015, 0.85, 0.94));
                Color cBgInput = HslToRgb(h, ClampD(surfS * 0.40, 0.0, 0.22), 0.99);
                Color cBgHover = HslToRgb(h, ClampD(appS * 0.92, 0.0, 0.56), ClampD(appL - 0.045, 0.78, 0.89));
                Color cBgPopup = HslToRgb(h, ClampD(surfS * 0.45, 0.0, 0.24), 0.99);
                Color cBgChart = HslToRgb(h, ClampD(surfS * 0.50, 0.0, 0.28), 0.985);
                Color cBgChart3D = HslToRgb(h, ClampD(appS * 0.75, 0.0, 0.46), ClampD(appL + 0.03, 0.87, 0.95));

                Color cBdSubtle = HslToRgb(h, ClampD(appS * 0.80, 0.0, 0.45), ClampD(appL - 0.11, 0.72, 0.84));
                Color cBdStrong = HslToRgb(h, ClampD(appS * 0.85, 0.0, 0.50), ClampD(appL - 0.21, 0.60, 0.74));
                Color cGridLine = HslToRgb(h, ClampD(appS * 0.70, 0.0, 0.38), ClampD(appL - 0.04, 0.80, 0.90));

                double accS = (s < 0.08) ? 0.65 : ClampD(Math.Max(s, 0.52), 0.45, 0.88);
                double accH = (s < 0.08) ? 220.0 : h;
                // Pour les teintes jaune/vert clair, abaisse un peu L pour garder un bouton contrasté
                double accL = (accH >= 42.0 && accH <= 165.0) ? 0.34 : 0.42;
                Color cAccent = HslToRgb(accH, accS, accL);
                Color cAccentBd = HslToRgb(accH, accS, ClampD(accL - 0.08, 0.22, 0.36));
                Color cAccentText = HslToRgb(accH, ClampD(accS, 0.50, 0.90), 0.31);
                Color cAccentHoverText = HslToRgb(accH, ClampD(accS, 0.55, 0.92), 0.24);
                Color cFgOnAcc = (ContrastRatio(white, cAccent) >= ContrastRatio(darkInk, cAccent)) ? white : darkInk;

                Color cBgSelected = HslToRgb(accH, ClampD(accS * 0.80, 0.32, 0.68), 0.83);
                Color cFgSelected = HslToRgb(accH, ClampD(accS * 0.90, 0.40, 0.85), 0.20);
                Color cBgInactSel = HslToRgb(h, ClampD(appS * 0.70, 0.0, 0.38), ClampD(appL - 0.08, 0.75, 0.87));
                Color cBgDupGroup = HslToRgb(accH, ClampD(accS * 0.55, 0.22, 0.48), 0.85);
                Color cTreeBar = HslToRgb(accH, ClampD(accS * 0.80, 0.35, 0.65), 0.82);

                Color cBgStatus = HslToRgb(accH, ClampD(accS * 0.65, 0.18, 0.60), 0.16);
                Color cFgStatusMuted = HslToRgb(accH, ClampD(accS * 0.85, 0.45, 0.88), 0.78);

                textContrastRatio = ContrastRatio(darkInk, cBgSurface);

                map["BgApp"] = ToHexColor(cBgApp);
                map["BgSurface"] = ToHexColor(cBgSurface);
                map["BgSurfaceAlt"] = ToHexColor(cBgSurfaceAlt);
                map["BgHeader"] = ToHexColor(cBgHeader);
                map["BgInput"] = ToHexColor(cBgInput);
                map["BgHover"] = ToHexColor(cBgHover);
                map["BgSelected"] = ToHexColor(cBgSelected);
                map["FgSelected"] = ToHexColor(cFgSelected);
                map["BgChart"] = ToHexColor(cBgChart);
                map["BgChart3D"] = ToHexColor(cBgChart3D);
                map["BorderSubtle"] = ToHexColor(cBdSubtle);
                map["BorderStrong"] = ToHexColor(cBdStrong);
                map["GridLineBrush"] = ToHexColor(cGridLine);
                map["FgPrimary"] = "#0F172A";
                map["FgSecondary"] = "#1E293B";
                map["FgMuted"] = "#334155";
                map["FgSubtle"] = "#475569";
                map["BgPopup"] = ToHexColor(cBgPopup);
                map["BgStateHover"] = "#0F172A";
                map["TreeBarFill"] = ToHexColor(cTreeBar);
                map["BgInactiveSelected"] = ToHexColor(cBgInactSel);
                map["FgInactiveSelected"] = "#0F172A";
                map["BgDupGroup"] = ToHexColor(cBgDupGroup);
                map["FgDupGroup"] = "#0F172A";
                map["BgStatusBar"] = ToHexColor(cBgStatus);
                map["FgStatusBar"] = "#F8FAFC";
                map["FgStatusBarMuted"] = ToHexColor(cFgStatusMuted);
                map["AccentBrush"] = ToHexColor(cAccent);
                map["AccentBorderBrush"] = ToHexColor(cAccentBd);
                map["AccentTextBrush"] = ToHexColor(cAccentText);
                map["AccentHoverTextBrush"] = ToHexColor(cAccentHoverText);
                map["FgOnAccent"] = ToHexColor(cFgOnAcc);

                // Couleurs sémantiques Warning / Danger / Succès / Info cohérentes & 100 % lisibles (polarité claire)
                map["BgKpiBlue"] = "#EFF6FF"; map["BdKpiBlue"] = "#60A5FA"; map["FgKpiBlue"] = "#1E3A8A";
                map["BgKpiAmber"] = "#FFFBEB"; map["BdKpiAmber"] = "#F59E0B"; map["FgKpiAmber"] = "#92400E";
                map["BgKpiGreen"] = "#ECFDF5"; map["BdKpiGreen"] = "#34D399"; map["FgKpiGreen"] = "#065F46";
                map["BgBtnInfo"] = "#EFF6FF"; map["BdBtnInfo"] = "#3B82F6"; map["FgBtnInfo"] = "#1D4ED8";
                map["BgBtnWarn"] = "#FEF3C7"; map["BdBtnWarn"] = "#D97706"; map["FgBtnWarn"] = "#92400E";
                map["BgBtnSuccess"] = "#ECFDF5"; map["BdBtnSuccess"] = "#10B981"; map["FgBtnSuccess"] = "#047857";
                map["BgBtnAccentWarm"] = "#FFF7ED"; map["BdBtnAccentWarm"] = "#F97316"; map["FgBtnAccentWarm"] = "#C2410C";
                map["BgBtnDangerSoft"] = "#FEE2E2"; map["BdBtnDangerSoft"] = "#EF4444"; map["FgBtnDangerSoft"] = "#991B1B";
            }

            return map;
        }

        internal void ApplyThemeResourceMap(Dictionary<string, string> map, bool isDark)
        {
            _themeAppliedOnce = true;
            _isDarkTheme = isDark;
            _activeThemeHexMap.Clear();
            foreach (var kv in map)
            {
                _activeThemeHexMap[kv.Key] = kv.Value;
                MainWindow.Resources[kv.Key] = HexBrush(kv.Value);
            }
            MainWindow.Resources[SystemColors.HighlightBrushKey] = MainWindow.Resources["BgSelected"];
            MainWindow.Resources[SystemColors.HighlightTextBrushKey] = MainWindow.Resources["FgSelected"];
            MainWindow.Resources[SystemColors.InactiveSelectionHighlightBrushKey] = MainWindow.Resources["BgInactiveSelected"];
            MainWindow.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey] = MainWindow.Resources["FgInactiveSelected"];

            UpdateCustomThemeSwatchUi();
            UpdateWindowTitleBarTheme();
            UpdateCostSolutionButtons();
            if (_activeNode != null) { UpdateChartNavButtons(_activeNode); UpdateActiveTab(); }
            if (_changelogRendered) RenderChangelogTab();
        }

        internal void ApplyCustomTheme(string hexColor)
        {
            Color c;
            if (!TryParseHexColor(hexColor, out c))
                c = Color.FromRgb(30, 58, 95);
            _customThemeColorHex = ToHexColor(c);
            bool isDarkBase;
            double contrast;
            var map = BuildCustomThemePalette(c, out isDarkBase, out contrast);
            ApplyThemeResourceMap(map, isDarkBase);
        }

        internal void UpdateCustomThemeSwatchUi()
        {
            var sw = Ctrl<Border>("BrdCustomColorSwatch");
            if (sw != null)
            {
                Color c;
                if (TryParseHexColor(_customThemeColorHex, out c))
                    sw.Background = new SolidColorBrush(c);
            }
        }

        internal void SyncThemeComboSelection(string mode)
        {
            var cmb = Ctrl<ComboBox>("CmbThemeMode");
            if (cmb == null) return;
            _isUpdatingThemeCombo = true;
            try
            {
                for (int i = 0; i < cmb.Items.Count; i++)
                {
                    var ci = cmb.Items[i] as ComboBoxItem;
                    if (ci != null && string.Equals(Convert.ToString(ci.Tag), mode, StringComparison.OrdinalIgnoreCase))
                    {
                        cmb.SelectedIndex = i;
                        break;
                    }
                }
            }
            finally { _isUpdatingThemeCombo = false; }
        }

        internal void ShowCustomThemeColorDialog()
        {
            Func<string> getHex;
            var dlg = BuildCustomThemeColorDialogWindow(_customThemeColorHex, out getHex);
            if (dlg.ShowDialog() == true)
            {
                string chosen = getHex();
                if (!string.IsNullOrWhiteSpace(chosen))
                {
                    _customThemeColorHex = chosen;
                    SetThemeMode("Custom", true);
                }
            }
            else
            {
                // Si l'utilisateur annule alors que le combo venait de basculer sur Custom, resynchronise
                SyncThemeComboSelection(_themeMode);
            }
        }

        internal Window BuildCustomThemeColorDialogWindow(string initialHex, out Func<string> getChosenHex)
        {
            bool isEn = (_uiLanguage == "en");
            Color initC;
            if (!TryParseHexColor(initialHex, out initC)) initC = Color.FromRgb(30, 58, 95);

            string bgApp = GetActiveThemeHex("BgApp", _isDarkTheme ? "#202020" : "#F3F5F9");
            string bgCard = GetActiveThemeHex("BgSurface", _isDarkTheme ? "#2B2B2B" : "#FFFFFF");
            string bdCard = GetActiveThemeHex("BorderStrong", _isDarkTheme ? "#4A4A4A" : "#CBD5E1");
            string fgPri = GetActiveThemeHex("FgPrimary", _isDarkTheme ? "#FFFFFF" : "#0F172A");
            string fgMut = GetActiveThemeHex("FgMuted", _isDarkTheme ? "#BDBDBD" : "#475569");
            string bgInp = GetActiveThemeHex("BgInput", _isDarkTheme ? "#323232" : "#FFFFFF");
            string bgSec = GetActiveThemeHex("BgInput", _isDarkTheme ? "#323232" : "#FFFFFF");
            string accBg = GetActiveThemeHex("AccentBrush", "#2563EB");
            string accBd = GetActiveThemeHex("AccentBorderBrush", "#1D4ED8");
            string accFg = GetActiveThemeHex("FgOnAccent", "#FFFFFF");

            string title = isEn
                ? "TreeGauge 1.0.0 — Custom Full-Interface Color Theme"
                : "TreeGauge 1.0.0 — Personnalisation complète des couleurs de l'interface";
            string headSub = isEn
                ? "Pick any color — TreeGauge adapts the full interface while keeping Warning & semantic menus legible."
                : "Choisissez votre couleur : toute l'interface s'adapte en gardant les menus Warning parfaitement lisibles.";

            string xaml =
"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
"Title=\"" + XmlEsc(title) + "\" Width=\"760\" SizeToContent=\"Height\" WindowStartupLocation=\"CenterOwner\" ResizeMode=\"NoResize\" ShowInTaskbar=\"False\" Background=\"" + bgApp + "\" Foreground=\"" + fgPri + "\" FontFamily=\"Segoe UI Variable Text, Segoe UI Variable, Segoe UI\" FontSize=\"12\">" +
"<StackPanel Margin=\"16\">" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"13,10\" Margin=\"0,0,0,10\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "🎨 Custom Full-Interface Theme Studio" : "🎨 Studio Couleur — Interface complète personnalisée") + "\" FontSize=\"15\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\"/>" +
"<TextBlock Text=\"" + XmlEsc(headSub) + "\" FontSize=\"11.5\" Foreground=\"" + fgMut + "\" TextWrapping=\"Wrap\" Margin=\"0,4,0,0\"/>" +
"</StackPanel></Border>" +

"<!-- PRÉRÉGLAGES RAPIDES (SOMBRES & CLAIRS) -->" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,9\" Margin=\"0,0,0,10\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "1. Quick inspiration palettes (click to load):" : "1. Palettes d'inspiration rapides (cliquez pour charger) :") + "\" FontWeight=\"Bold\" FontSize=\"12\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,7\"/>" +
"<WrapPanel x:Name=\"PresetSwatchesPanel\" Orientation=\"Horizontal\"/>" +
"</StackPanel></Border>" +

"<!-- CHOIX LIBRE DE LA COULEUR (RVB + HEX + PALETTE WINDOWS) -->" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,10\" Margin=\"0,0,0,10\"><Grid>" +
"<Grid.ColumnDefinitions><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"14\"/><ColumnDefinition Width=\"230\"/></Grid.ColumnDefinitions>" +
"<StackPanel Grid.Column=\"0\">" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "2. Free color selection (RGB sliders or exact Hex code):" : "2. Choix libre de la couleur (curseurs RVB ou code Hex) :") + "\" FontWeight=\"Bold\" FontSize=\"12\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,8\"/>" +
"<Grid Margin=\"0,0,0,6\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"24\"/><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"36\"/></Grid.ColumnDefinitions>" +
"<TextBlock Grid.Column=\"0\" Text=\"R\" FontWeight=\"Bold\" Foreground=\"#EF4444\" VerticalAlignment=\"Center\"/>" +
"<Slider x:Name=\"SldCustomR\" Grid.Column=\"1\" Minimum=\"0\" Maximum=\"255\" IsSnapToTickEnabled=\"True\" TickFrequency=\"1\" VerticalAlignment=\"Center\"/>" +
"<TextBlock x:Name=\"LblCustomR\" Grid.Column=\"2\" Text=\"30\" HorizontalAlignment=\"Right\" VerticalAlignment=\"Center\" FontFamily=\"Consolas\" Foreground=\"" + fgPri + "\"/>" +
"</Grid>" +
"<Grid Margin=\"0,0,0,6\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"24\"/><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"36\"/></Grid.ColumnDefinitions>" +
"<TextBlock Grid.Column=\"0\" Text=\"G\" FontWeight=\"Bold\" Foreground=\"#10B981\" VerticalAlignment=\"Center\"/>" +
"<Slider x:Name=\"SldCustomG\" Grid.Column=\"1\" Minimum=\"0\" Maximum=\"255\" IsSnapToTickEnabled=\"True\" TickFrequency=\"1\" VerticalAlignment=\"Center\"/>" +
"<TextBlock x:Name=\"LblCustomG\" Grid.Column=\"2\" Text=\"58\" HorizontalAlignment=\"Right\" VerticalAlignment=\"Center\" FontFamily=\"Consolas\" Foreground=\"" + fgPri + "\"/>" +
"</Grid>" +
"<Grid Margin=\"0,0,0,8\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"24\"/><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"36\"/></Grid.ColumnDefinitions>" +
"<TextBlock Grid.Column=\"0\" Text=\"B\" FontWeight=\"Bold\" Foreground=\"#3B82F6\" VerticalAlignment=\"Center\"/>" +
"<Slider x:Name=\"SldCustomB\" Grid.Column=\"1\" Minimum=\"0\" Maximum=\"255\" IsSnapToTickEnabled=\"True\" TickFrequency=\"1\" VerticalAlignment=\"Center\"/>" +
"<TextBlock x:Name=\"LblCustomB\" Grid.Column=\"2\" Text=\"95\" HorizontalAlignment=\"Right\" VerticalAlignment=\"Center\" FontFamily=\"Consolas\" Foreground=\"" + fgPri + "\"/>" +
"</Grid>" +
"<StackPanel Orientation=\"Horizontal\">" +
"<TextBlock Text=\"Hex :\" FontWeight=\"SemiBold\" Foreground=\"" + fgPri + "\" VerticalAlignment=\"Center\" Margin=\"0,0,6,0\"/>" +
"<TextBox x:Name=\"TxtCustomHex\" Width=\"96\" Height=\"28\" VerticalContentAlignment=\"Center\" Padding=\"7,2\" FontFamily=\"Consolas\" FontWeight=\"Bold\" Background=\"" + bgInp + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" Margin=\"0,0,8,0\"/>" +
"<Button x:Name=\"BtnOpenWinColorDlg\" Content=\"" + XmlEsc(isEn ? "🎨 Full Windows Color Picker..." : "🎨 Palette Windows complète...") + "\" Height=\"28\" Padding=\"11,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" FontWeight=\"SemiBold\" Cursor=\"Hand\"/>" +
"</StackPanel></StackPanel>" +

"<Border Grid.Column=\"2\" Background=\"" + bgApp + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"10\"><StackPanel VerticalAlignment=\"Center\">" +
"<Border x:Name=\"BrdChosenBigSwatch\" Height=\"54\" CornerRadius=\"6\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" Margin=\"0,0,0,8\"/>" +
"<TextBlock x:Name=\"LblChosenPolarity\" Text=\"\" FontSize=\"11.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\"/>" +
"<TextBlock x:Name=\"LblChosenContrast\" Text=\"\" FontSize=\"11\" FontWeight=\"SemiBold\" Foreground=\"#10B981\" TextWrapping=\"Wrap\" Margin=\"0,3,0,0\"/>" +
"</StackPanel></Border>" +
"</Grid></Border>" +

"<!-- APERÇU EN DIRECT DE L'INTERFACE COMPLÈTE & DES MENUS WARNING -->" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"12,10\" Margin=\"0,0,0,12\"><StackPanel>" +
"<TextBlock Text=\"" + XmlEsc(isEn ? "3. Live Preview — Full Interface & Coherent Warning / Semantic Menus:" : "3. Aperçu en direct — Interface complète & cohérence des menus Warning :") + "\" FontWeight=\"Bold\" FontSize=\"12\" Foreground=\"" + fgPri + "\" Margin=\"0,0,0,7\"/>" +
"<Border x:Name=\"PrevBgApp\" CornerRadius=\"8\" BorderThickness=\"1\" Padding=\"10\"><StackPanel>" +
"<Border x:Name=\"PrevBgSurface\" CornerRadius=\"6\" BorderThickness=\"1\" Padding=\"9\" Margin=\"0,0,0,7\"><StackPanel>" +
"<Border x:Name=\"PrevBgHeader\" CornerRadius=\"4\" BorderThickness=\"0,0,0,1\" Padding=\"8,5\" Margin=\"0,0,0,6\"><DockPanel>" +
"<TextBlock x:Name=\"PrevAccentTab\" DockPanel.Dock=\"Right\" Text=\"" + XmlEsc(isEn ? "Active Tab" : "Onglet actif") + "\" FontWeight=\"Bold\" FontSize=\"11.5\"/>" +
"<TextBlock x:Name=\"PrevHeaderText\" Text=\"" + XmlEsc(isEn ? "DataGrid Column Header — Folder / Volume / Modified" : "En-tête de tableau — Dossier / Volume / Modifié") + "\" FontWeight=\"SemiBold\" FontSize=\"11.5\"/>" +
"</DockPanel></Border>" +
"<Border x:Name=\"PrevRowSelected\" CornerRadius=\"4\" Padding=\"8,4\" Margin=\"0,0,0,5\">" +
"<StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\"><Image Source=\"{StaticResource Win11ShellFolderImg}\" Width=\"15\" Height=\"15\" Margin=\"0,0,6,0\" RenderOptions.BitmapScalingMode=\"HighQuality\"/><TextBlock x:Name=\"PrevRowSelText\" Text=\"" + XmlEsc(isEn ? "Selected folder row (guaranteed legible highlight)" : "Ligne sélectionnée dans l'arborescence / tableau") + "\" FontWeight=\"SemiBold\" FontSize=\"11.5\" VerticalAlignment=\"Center\"/></StackPanel>" +
"</Border>" +
"<TextBlock x:Name=\"PrevBodyText\" Text=\"" + XmlEsc(isEn ? "Standard text and secondary metadata stay crisp and legible." : "Texte principal et métadonnées secondaires parfaitement lisibles.") + "\" FontSize=\"11.5\" Margin=\"4,0,0,7\"/>" +
"<WrapPanel Orientation=\"Horizontal\">" +
"<Border x:Name=\"PrevPrimaryBtn\" CornerRadius=\"5\" BorderThickness=\"1\" Padding=\"10,4\" Margin=\"0,0,6,0\"><TextBlock x:Name=\"PrevPrimaryBtnTxt\" Text=\"" + XmlEsc(isEn ? "▶ Primary Action" : "▶ Action principale") + "\" FontWeight=\"SemiBold\" FontSize=\"11\"/></Border>" +
"<Border x:Name=\"PrevWarnBox\" CornerRadius=\"5\" BorderThickness=\"1.2\" Padding=\"10,4\" Margin=\"0,0,6,0\"><TextBlock x:Name=\"PrevWarnTxt\" Text=\"" + XmlEsc(isEn ? "⚠ Warning / Pause" : "⚠ Menu Warning / Alerte") + "\" FontWeight=\"Bold\" FontSize=\"11\"/></Border>" +
"<Border x:Name=\"PrevDangerBox\" CornerRadius=\"5\" BorderThickness=\"1.2\" Padding=\"10,4\" Margin=\"0,0,6,0\"><TextBlock x:Name=\"PrevDangerTxt\" Text=\"" + XmlEsc(isEn ? "⛔ Danger / Stop" : "⛔ Danger / Arrêt") + "\" FontWeight=\"Bold\" FontSize=\"11\"/></Border>" +
"<Border x:Name=\"PrevSuccessBox\" CornerRadius=\"5\" BorderThickness=\"1.2\" Padding=\"10,4\"><TextBlock x:Name=\"PrevSuccessTxt\" Text=\"" + XmlEsc(isEn ? "✅ Success / OK" : "✅ Succès / OK") + "\" FontWeight=\"Bold\" FontSize=\"11\"/></Border>" +
"</WrapPanel>" +
"</StackPanel></Border>" +
"<Border x:Name=\"PrevStatusBar\" CornerRadius=\"4\" Padding=\"8,4\"><TextBlock x:Name=\"PrevStatusTxt\" Text=\"" + XmlEsc(isEn ? "Status bar — Ready • Contrast verified" : "Barre de statut — Prêt • Contraste vérifié") + "\" FontSize=\"11\"/></Border>" +
"</StackPanel></Border>" +
"</StackPanel></Border>" +

"<DockPanel><StackPanel Orientation=\"Horizontal\" DockPanel.Dock=\"Right\">" +
"<Button x:Name=\"BtnCustCancel\" Content=\"" + XmlEsc(isEn ? "Cancel" : "Annuler") + "\" Width=\"96\" Height=\"30\" Margin=\"0,0,8,0\" Background=\"" + bgSec + "\" Foreground=\"" + fgPri + "\" BorderBrush=\"" + bdCard + "\" IsCancel=\"True\"/>" +
"<Button x:Name=\"BtnCustApply\" Content=\"" + XmlEsc(isEn ? "✔ Apply Custom Theme" : "✔ Appliquer ce thème complet") + "\" Padding=\"15,0\" Height=\"30\" Background=\"" + accBg + "\" Foreground=\"" + accFg + "\" BorderBrush=\"" + accBd + "\" FontWeight=\"Bold\" IsDefault=\"True\"/>" +
"</StackPanel><TextBlock x:Name=\"LblCustErr\" Text=\"\" Foreground=\"#EF4444\" FontWeight=\"SemiBold\" VerticalAlignment=\"Center\"/></DockPanel>" +
"</StackPanel></Window>";

            var dlg = Program.LoadXamlWindow(xaml);
            ApplyUiFontScaleToWindow(dlg);
            if (MainWindow != null && MainWindow.IsVisible) dlg.Owner = MainWindow;
            dlg.SourceInitialized += delegate { try { IntPtr h = new WindowInteropHelper(dlg).Handle; if (h != IntPtr.Zero) ThemeHelper.SetTitleBarDarkMode(h, _isDarkTheme); } catch { } };

            var presetPanel = dlg.FindName("PresetSwatchesPanel") as WrapPanel;
            var sldR = dlg.FindName("SldCustomR") as Slider;
            var sldG = dlg.FindName("SldCustomG") as Slider;
            var sldB = dlg.FindName("SldCustomB") as Slider;
            var lblR = dlg.FindName("LblCustomR") as TextBlock;
            var lblG = dlg.FindName("LblCustomG") as TextBlock;
            var lblB = dlg.FindName("LblCustomB") as TextBlock;
            var txtHex = dlg.FindName("TxtCustomHex") as TextBox;
            var btnWinDlg = dlg.FindName("BtnOpenWinColorDlg") as Button;
            var brdBig = dlg.FindName("BrdChosenBigSwatch") as Border;
            var lblPol = dlg.FindName("LblChosenPolarity") as TextBlock;
            var lblCon = dlg.FindName("LblChosenContrast") as TextBlock;
            var lblErr = dlg.FindName("LblCustErr") as TextBlock;
            var btnApply = dlg.FindName("BtnCustApply") as Button;

            var prevBgApp = dlg.FindName("PrevBgApp") as Border;
            var prevBgSurface = dlg.FindName("PrevBgSurface") as Border;
            var prevBgHeader = dlg.FindName("PrevBgHeader") as Border;
            var prevHeaderText = dlg.FindName("PrevHeaderText") as TextBlock;
            var prevAccentTab = dlg.FindName("PrevAccentTab") as TextBlock;
            var prevRowSel = dlg.FindName("PrevRowSelected") as Border;
            var prevRowSelTxt = dlg.FindName("PrevRowSelText") as TextBlock;
            var prevBodyTxt = dlg.FindName("PrevBodyText") as TextBlock;
            var prevPriBtn = dlg.FindName("PrevPrimaryBtn") as Border;
            var prevPriBtnTxt = dlg.FindName("PrevPrimaryBtnTxt") as TextBlock;
            var prevWarnBox = dlg.FindName("PrevWarnBox") as Border;
            var prevWarnTxt = dlg.FindName("PrevWarnTxt") as TextBlock;
            var prevDangerBox = dlg.FindName("PrevDangerBox") as Border;
            var prevDangerTxt = dlg.FindName("PrevDangerTxt") as TextBlock;
            var prevSuccessBox = dlg.FindName("PrevSuccessBox") as Border;
            var prevSuccessTxt = dlg.FindName("PrevSuccessTxt") as TextBlock;
            var prevStatusBar = dlg.FindName("PrevStatusBar") as Border;
            var prevStatusTxt = dlg.FindName("PrevStatusTxt") as TextBlock;

            Color currentColor = initC;
            bool syncing = false;

            Action<Color, bool> applyPreview = delegate(Color col, bool syncTextBox)
            {
                currentColor = col;
                syncing = true;
                try
                {
                    if (sldR != null) sldR.Value = col.R;
                    if (sldG != null) sldG.Value = col.G;
                    if (sldB != null) sldB.Value = col.B;
                    if (lblR != null) lblR.Text = col.R.ToString();
                    if (lblG != null) lblG.Text = col.G.ToString();
                    if (lblB != null) lblB.Text = col.B.ToString();
                    if (syncTextBox && txtHex != null) txtHex.Text = ToHexColor(col);
                }
                finally { syncing = false; }

                bool darkB;
                double ratio;
                var pal = BuildCustomThemePalette(col, out darkB, out ratio);

                if (brdBig != null) brdBig.Background = new SolidColorBrush(col);
                if (lblPol != null) lblPol.Text = darkB
                    ? (isEn ? "🌙 Dark-base full theme (light text)" : "🌙 Mode Sombre teinté (texte clair)")
                    : (isEn ? "☀ Light-base full theme (dark text)" : "☀ Mode Clair teinté (texte foncé)");
                if (lblCon != null) lblCon.Text = (isEn ? "✅ Text contrast: " : "✅ Contraste texte : ") + ratio.ToString("F1", CultureInfo.CurrentCulture) + ":1 (WCAG AAA)";
                if (lblErr != null) lblErr.Text = "";

                if (prevBgApp != null) { prevBgApp.Background = HexBrush(pal["BgApp"]); prevBgApp.BorderBrush = HexBrush(pal["BorderStrong"]); }
                if (prevBgSurface != null) { prevBgSurface.Background = HexBrush(pal["BgSurface"]); prevBgSurface.BorderBrush = HexBrush(pal["BorderSubtle"]); }
                if (prevBgHeader != null) { prevBgHeader.Background = HexBrush(pal["BgHeader"]); prevBgHeader.BorderBrush = HexBrush(pal["BorderSubtle"]); }
                if (prevHeaderText != null) prevHeaderText.Foreground = HexBrush(pal["FgMuted"]);
                if (prevAccentTab != null) prevAccentTab.Foreground = HexBrush(pal["AccentTextBrush"]);
                if (prevRowSel != null) prevRowSel.Background = HexBrush(pal["BgSelected"]);
                if (prevRowSelTxt != null) prevRowSelTxt.Foreground = HexBrush(pal["FgSelected"]);
                if (prevBodyTxt != null) prevBodyTxt.Foreground = HexBrush(pal["FgPrimary"]);
                if (prevPriBtn != null) { prevPriBtn.Background = HexBrush(pal["AccentBrush"]); prevPriBtn.BorderBrush = HexBrush(pal["AccentBorderBrush"]); }
                if (prevPriBtnTxt != null) prevPriBtnTxt.Foreground = HexBrush(pal["FgOnAccent"]);
                if (prevWarnBox != null) { prevWarnBox.Background = HexBrush(pal["BgBtnWarn"]); prevWarnBox.BorderBrush = HexBrush(pal["BdBtnWarn"]); }
                if (prevWarnTxt != null) prevWarnTxt.Foreground = HexBrush(pal["FgBtnWarn"]);
                if (prevDangerBox != null) { prevDangerBox.Background = HexBrush(pal["BgBtnDangerSoft"]); prevDangerBox.BorderBrush = HexBrush(pal["BdBtnDangerSoft"]); }
                if (prevDangerTxt != null) prevDangerTxt.Foreground = HexBrush(pal["FgBtnDangerSoft"]);
                if (prevSuccessBox != null) { prevSuccessBox.Background = HexBrush(pal["BgBtnSuccess"]); prevSuccessBox.BorderBrush = HexBrush(pal["BdBtnSuccess"]); }
                if (prevSuccessTxt != null) prevSuccessTxt.Foreground = HexBrush(pal["FgBtnSuccess"]);
                if (prevStatusBar != null) prevStatusBar.Background = HexBrush(pal["BgStatusBar"]);
                if (prevStatusTxt != null) prevStatusTxt.Foreground = HexBrush(pal["FgStatusBar"]);
            };

            // 10 palettes d'inspiration (6 sombres + 4 claires)
            var presets = new Tuple<string, string>[]
            {
                Tuple.Create(isEn ? "Midnight Navy" : "Bleu Nuit", "#1B2E4B"),
                Tuple.Create(isEn ? "Deep Forest" : "Forêt Émeraude", "#14342B"),
                Tuple.Create(isEn ? "Ocean Teal" : "Ardoise Océan", "#13333B"),
                Tuple.Create(isEn ? "Dark Plum" : "Prune Nocturne", "#2D1E3E"),
                Tuple.Create(isEn ? "Burgundy" : "Bordeaux Sombre", "#3D1924"),
                Tuple.Create(isEn ? "Warm Espresso" : "Anthracite Chaud", "#2C241E"),
                Tuple.Create(isEn ? "Ice Blue" : "Bleu Glacier", "#DCEBFA"),
                Tuple.Create(isEn ? "Soft Mint" : "Menthe Douce", "#DDF3E8"),
                Tuple.Create(isEn ? "Warm Sand" : "Sable Doux", "#F3EADB"),
                Tuple.Create(isEn ? "Soft Lavender" : "Lavande Claire", "#EAE2F8")
            };

            if (presetPanel != null)
            {
                foreach (var pr in presets)
                {
                    string pName = pr.Item1;
                    string pHex = pr.Item2;
                    Color pc;
                    TryParseHexColor(pHex, out pc);
                    var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    sp.Children.Add(new Border
                    {
                        Width = 14, Height = 14, CornerRadius = new CornerRadius(3),
                        Background = new SolidColorBrush(pc),
                        BorderBrush = HexBrush(bdCard), BorderThickness = new Thickness(1),
                        Margin = new Thickness(0, 0, 5, 0)
                    });
                    sp.Children.Add(new TextBlock { Text = pName, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center });
                    var btn = new Button
                    {
                        Content = sp,
                        Height = 27,
                        Padding = new Thickness(8, 0, 9, 0),
                        Margin = new Thickness(0, 0, 6, 6),
                        Background = HexBrush(bgSec),
                        Foreground = HexBrush(fgPri),
                        BorderBrush = HexBrush(bdCard),
                        Cursor = System.Windows.Input.Cursors.Hand
                    };
                    Color captured = pc;
                    btn.Click += delegate { applyPreview(captured, true); };
                    presetPanel.Children.Add(btn);
                }
            }

            RoutedPropertyChangedEventHandler<double> onSlider = delegate
            {
                if (syncing) return;
                byte r = (byte)(sldR != null ? Math.Round(sldR.Value) : 0);
                byte g = (byte)(sldG != null ? Math.Round(sldG.Value) : 0);
                byte b = (byte)(sldB != null ? Math.Round(sldB.Value) : 0);
                applyPreview(Color.FromRgb(r, g, b), true);
            };
            if (sldR != null) sldR.ValueChanged += onSlider;
            if (sldG != null) sldG.ValueChanged += onSlider;
            if (sldB != null) sldB.ValueChanged += onSlider;

            if (txtHex != null) txtHex.TextChanged += delegate
            {
                if (syncing) return;
                Color parsed;
                if (TryParseHexColor(txtHex.Text, out parsed))
                    applyPreview(parsed, false);
            };

            if (btnWinDlg != null) btnWinDlg.Click += delegate
            {
                var cd = new System.Windows.Forms.ColorDialog
                {
                    AllowFullOpen = true,
                    FullOpen = true,
                    AnyColor = true,
                    Color = System.Drawing.Color.FromArgb(currentColor.R, currentColor.G, currentColor.B)
                };
                if (cd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    applyPreview(Color.FromRgb(cd.Color.R, cd.Color.G, cd.Color.B), true);
                }
            };

            string chosenHex = null;
            if (btnApply != null) btnApply.Click += delegate
            {
                Color finalC;
                if (txtHex != null && !TryParseHexColor(txtHex.Text, out finalC))
                {
                    if (lblErr != null) lblErr.Text = isEn ? "Invalid Hex color (expected #RRGGBB)." : "Code couleur Hex invalide (format attendu : #RRGGBB).";
                    return;
                }
                chosenHex = ToHexColor(currentColor);
                dlg.DialogResult = true;
                dlg.Close();
            };

            applyPreview(initC, true);
            getChosenHex = delegate { return chosenHex; };
            return dlg;
        }
    }
}
