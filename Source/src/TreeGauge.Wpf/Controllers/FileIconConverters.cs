using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TreeGaugeWpf
{
    /// <summary>
    /// Résolveur natif d'icônes Shell Windows (SHGetFileInfoW / SHGetStockIconInfo)
    /// 100 % C# 5 compatible (.NET Framework 4.8 & .NET 8), zéro dépendance externe,
    /// zéro accès disque/réseau sur les fichiers (SHGFI_USEFILEATTRIBUTES), cache O(1) gelé par extension,
    /// libération systématique des handles GDI (DestroyIcon) et repli vectoriel couleur automatique.
    /// </summary>
    internal static class WindowsShellIconProvider
    {
        private const uint SHGFI_ICON = 0x000000100;
        private const uint SHGFI_LARGEICON = 0x000000000; // 32x32 net en HiDPI 100%-200%
        private const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
        private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;
        private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;

        private const uint SHGSI_ICON = 0x000000100;
        private const uint SHGSI_LARGEICON = 0x000000000;
        private const uint SIID_DOCNOASSOC = 0;
        private const uint SIID_FOLDER = 3;
        private const uint SIID_DRIVEFIXED = 8;
        private const uint SIID_DRIVENET = 9;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEINFOW
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHSTOCKICONINFO
        {
            public uint cbSize;
            public IntPtr hIcon;
            public int iSysImageIndex;
            public int iIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szPath;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfoW(
            string pszPath,
            uint dwFileAttributes,
            ref SHFILEINFOW psfi,
            uint cbFileInfo,
            uint uFlags);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHGetStockIconInfo(
            uint siid,
            uint uFlags,
            ref SHSTOCKICONINFO psii);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private static readonly ConcurrentDictionary<string, ImageSource> _cache =
            new ConcurrentDictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, string> FamilyRepresentativeExt =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "Images", ".png" },
                { "Vidéos", ".mp4" },
                { "Videos", ".mp4" },
                { "Audio", ".mp3" },
                { "Documents", ".docx" },
                { "Archives", ".zip" },
                { "Code / Config", ".ps1" },
                { "Code", ".ps1" },
                { "Exécutables", ".exe" },
                { "Executables", ".exe" }
            };

        private static ImageSource _folderIcon;
        private static ImageSource _genericFileIcon;
        private static ImageSource _fixedDriveIcon;
        private static ImageSource _netDriveIcon;

        private static ImageSource BitmapFromHIcon(IntPtr hIcon)
        {
            if (hIcon == IntPtr.Zero) return null;
            try
            {
                var src = Imaging.CreateBitmapSourceFromHIcon(
                    hIcon,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                if (src != null && src.CanFreeze) src.Freeze();
                return src;
            }
            catch
            {
                return null;
            }
            finally
            {
                DestroyIcon(hIcon);
            }
        }

        private static ImageSource LoadStockIcon(uint siid)
        {
            try
            {
                var info = new SHSTOCKICONINFO();
                info.cbSize = (uint)Marshal.SizeOf(typeof(SHSTOCKICONINFO));
                int hr = SHGetStockIconInfo(siid, SHGSI_ICON | SHGSI_LARGEICON, ref info);
                if (hr == 0 && info.hIcon != IntPtr.Zero)
                    return BitmapFromHIcon(info.hIcon);
            }
            catch { }
            return null;
        }

        private static ImageSource LoadShellFileIconByPseudoPath(string pseudoPath, uint fileAttrs, bool useFileAttributes)
        {
            try
            {
                var shfi = new SHFILEINFOW();
                uint flags = SHGFI_ICON | SHGFI_LARGEICON | (useFileAttributes ? SHGFI_USEFILEATTRIBUTES : 0u);
                IntPtr res = SHGetFileInfoW(pseudoPath, fileAttrs, ref shfi, (uint)Marshal.SizeOf(typeof(SHFILEINFOW)), flags);
                if (res != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
                    return BitmapFromHIcon(shfi.hIcon);
            }
            catch { }
            return null;
        }

        internal static ImageSource GetFolderIcon()
        {
            if (_folderIcon != null) return _folderIcon;
            ImageSource ico = LoadStockIcon(SIID_FOLDER);
            if (ico == null) ico = LoadShellFileIconByPseudoPath("folder", FILE_ATTRIBUTE_DIRECTORY, true);
            if (ico == null) ico = BuildFallbackFolderDrawing();
            _folderIcon = ico;
            return ico;
        }

        internal static ImageSource GetGenericFileIcon()
        {
            if (_genericFileIcon != null) return _genericFileIcon;
            ImageSource ico = LoadStockIcon(SIID_DOCNOASSOC);
            if (ico == null) ico = LoadShellFileIconByPseudoPath("file", FILE_ATTRIBUTE_NORMAL, true);
            if (ico == null) ico = BuildFallbackFileDrawing(null);
            _genericFileIcon = ico;
            return ico;
        }

        internal static ImageSource GetDriveIcon(string driveName)
        {
            string key = ":drive:" + ((driveName ?? "").Trim().ToUpperInvariant());
            ImageSource cached;
            if (_cache.TryGetValue(key, out cached)) return cached;

            ImageSource ico = null;
            string clean = (driveName ?? "").Trim();
            if (clean.Length >= 2 && clean[1] == ':')
            {
                string root = clean.Substring(0, 2) + "\\";
                try
                {
                    var di = new DriveInfo(root);
                    if (di.DriveType == DriveType.Network)
                    {
                        if (_netDriveIcon == null) _netDriveIcon = LoadStockIcon(SIID_DRIVENET);
                        ico = _netDriveIcon;
                    }
                    else if (di.DriveType == DriveType.Fixed || di.DriveType == DriveType.Removable || di.DriveType == DriveType.CDRom)
                    {
                        // Lecture directe pour le lecteur local (affiche le logo Windows sur C:\, clé USB, etc.)
                        ico = LoadShellFileIconByPseudoPath(root, 0, false);
                    }
                }
                catch { }
            }
            else if (clean.StartsWith("\\\\", StringComparison.Ordinal))
            {
                if (_netDriveIcon == null) _netDriveIcon = LoadStockIcon(SIID_DRIVENET);
                ico = _netDriveIcon;
            }

            if (ico == null)
            {
                if (_fixedDriveIcon == null) _fixedDriveIcon = LoadStockIcon(SIID_DRIVEFIXED);
                ico = _fixedDriveIcon ?? GetFolderIcon();
            }

            _cache[key] = ico;
            return ico;
        }

        /// <summary>
        /// Récupère l'icône réelle Explorateur Windows d'un dossier spécial du PC (Bureau, Téléchargements, Documents, OneDrive...)
        /// ou d'un lecteur existant, avec mise en cache par chemin et repli vers l'icône dossier standard.
        /// </summary>
        internal static ImageSource GetSpecialFolderIcon(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return GetFolderIcon();
            string clean = fullPath.Trim();
            if (clean.StartsWith("\\\\", StringComparison.Ordinal)) return GetFolderIcon();

            string key = ":path:" + clean.ToLowerInvariant();
            ImageSource cached;
            if (_cache.TryGetValue(key, out cached)) return cached;

            ImageSource ico = null;
            try
            {
                if (Directory.Exists(clean))
                    ico = LoadShellFileIconByPseudoPath(clean, 0, false);
            }
            catch { }

            if (ico == null) ico = GetFolderIcon();
            if (_cache.Count < 4096) _cache[key] = ico;
            return ico;
        }

        internal static ImageSource GetFileIcon(string rawNameOrExt)
        {
            if (string.IsNullOrWhiteSpace(rawNameOrExt)) return GetGenericFileIcon();
            string s = rawNameOrExt.Trim();

            // Gère les en-têtes de groupes doublons du type "rapport.pdf (3 copies)"
            int parenIdx = s.IndexOf(" (", StringComparison.Ordinal);
            if (parenIdx > 0) s = s.Substring(0, parenIdx).Trim();

            // Familles groupées dans l'onglet Extensions -> extension représentative Windows
            string famExt;
            if (FamilyRepresentativeExt.TryGetValue(s, out famExt))
                s = famExt;

            string ext = "";
            if (s.StartsWith(".", StringComparison.Ordinal) && s.IndexOfAny(new char[] { '\\', '/', ' ' }) < 0)
            {
                ext = s.ToLowerInvariant();
            }
            else
            {
                int dot = s.LastIndexOf('.');
                int sep = Math.Max(s.LastIndexOf('\\'), s.LastIndexOf('/'));
                if (dot > sep && dot < s.Length - 1)
                    ext = s.Substring(dot).ToLowerInvariant();
            }

            if (string.IsNullOrEmpty(ext) || ext == "." || ext.Length > 24 || string.Equals(s, "(sans ext.)", StringComparison.OrdinalIgnoreCase))
                return GetGenericFileIcon();

            ImageSource cached;
            if (_cache.TryGetValue(ext, out cached)) return cached;

            // Interroge uniquement l'association Shell Windows par extension (zéro lecture disque/réseau)
            ImageSource ico = LoadShellFileIconByPseudoPath("treegauge" + ext, FILE_ATTRIBUTE_NORMAL, true);
            if (ico == null) ico = BuildFallbackFileDrawing(ext);

            // Garde le cache borné si un volume contient des milliers d'extensions aléatoires
            if (_cache.Count < 4096) _cache[ext] = ico;
            return ico;
        }

        private static ImageSource BuildFallbackFolderDrawing()
        {
            var grp = new DrawingGroup();
            var backBrush = new SolidColorBrush(Color.FromRgb(224, 168, 46)); backBrush.Freeze();
            var frontBrush = new SolidColorBrush(Color.FromRgb(249, 214, 107)); frontBrush.Freeze();
            var penBrush = new SolidColorBrush(Color.FromRgb(184, 128, 12)); penBrush.Freeze();
            var pen = new Pen(penBrush, 0.6); pen.Freeze();

            grp.Children.Add(new GeometryDrawing(backBrush, pen, Geometry.Parse("M 0.8,3 A 1.3,1.3 0 0 1 2.1,1.7 H 6.1 L 7.6,3.4 H 13.9 A 1.3,1.3 0 0 1 15.2,4.7 V 11.7 A 1.3,1.3 0 0 1 13.9,13 H 2.1 A 1.3,1.3 0 0 1 0.8,11.7 Z")));
            grp.Children.Add(new GeometryDrawing(frontBrush, null, Geometry.Parse("M 1.2,4.8 H 14.8 V 11.6 A 1,1 0 0 1 13.8,12.6 H 2.2 A 1,1 0 0 1 1.2,11.6 Z")));
            grp.Freeze();
            var img = new DrawingImage(grp);
            img.Freeze();
            return img;
        }

        private static ImageSource BuildFallbackFileDrawing(string ext)
        {
            var grp = new DrawingGroup();
            Brush main = FileIconBrushConverter.ResolveBrush(ext, false);
            Brush fold = FileIconBrushConverter.ResolveBrush(ext, true);
            grp.Children.Add(new GeometryDrawing(main, null, Geometry.Parse("M 2.2,1.2 H 9.2 L 12.8,4.8 V 13.3 A 0.9,0.9 0 0 1 11.9,14.2 H 3.1 A 0.9,0.9 0 0 1 2.2,13.3 Z")));
            grp.Children.Add(new GeometryDrawing(fold, null, Geometry.Parse("M 9.2,1.2 L 12.8,4.8 H 9.9 A 0.7,0.7 0 0 1 9.2,4.1 Z")));
            grp.Freeze();
            var img = new DrawingImage(grp);
            img.Freeze();
            return img;
        }
    }

    internal sealed class PathDropdownItem
    {
        public string DisplayLabel { get; set; }
        public string Path { get; set; }
        public ImageSource Icon { get; set; }

        public override string ToString()
        {
            return Path ?? DisplayLabel ?? "";
        }
    }

    internal sealed class ShellFileIconConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return WindowsShellIconProvider.GetFileIcon(value as string);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    internal sealed class ShellDriveIconConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return WindowsShellIconProvider.GetDriveIcon(value as string);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    /// <summary>
    /// Palette vectorielle de secours conservée pour le repli si une icône Shell système est indisponible.
    /// </summary>
    internal sealed class FileIconBrushConverter : IValueConverter
    {
        private readonly bool _isFold;

        private static readonly Brush DefaultMain = FreezeBrush(91, 127, 166);
        private static readonly Brush DefaultFold = FreezeBrush(147, 197, 253);
        private static readonly Brush WordMain = FreezeBrush(24, 90, 189);
        private static readonly Brush WordFold = FreezeBrush(96, 165, 250);
        private static readonly Brush ExcelMain = FreezeBrush(16, 124, 65);
        private static readonly Brush ExcelFold = FreezeBrush(74, 222, 128);
        private static readonly Brush PptMain = FreezeBrush(196, 62, 28);
        private static readonly Brush PptFold = FreezeBrush(251, 146, 60);
        private static readonly Brush PdfMain = FreezeBrush(209, 52, 56);
        private static readonly Brush PdfFold = FreezeBrush(248, 113, 113);
        private static readonly Brush ImageMain = FreezeBrush(2, 132, 199);
        private static readonly Brush ImageFold = FreezeBrush(125, 211, 252);
        private static readonly Brush VideoMain = FreezeBrush(124, 58, 237);
        private static readonly Brush VideoFold = FreezeBrush(196, 181, 253);
        private static readonly Brush AudioMain = FreezeBrush(192, 38, 211);
        private static readonly Brush AudioFold = FreezeBrush(240, 171, 252);
        private static readonly Brush ArchiveMain = FreezeBrush(202, 138, 4);
        private static readonly Brush ArchiveFold = FreezeBrush(253, 224, 71);
        private static readonly Brush CodeMain = FreezeBrush(13, 148, 136);
        private static readonly Brush CodeFold = FreezeBrush(94, 234, 212);
        private static readonly Brush ExecMain = FreezeBrush(79, 70, 229);
        private static readonly Brush ExecFold = FreezeBrush(165, 180, 252);

        private static readonly Dictionary<string, Brush[]> ExtPalette = BuildPalette();

        public FileIconBrushConverter(bool isFold) { _isFold = isFold; }

        private static Brush FreezeBrush(byte r, byte g, byte b)
        {
            var br = new SolidColorBrush(Color.FromRgb(r, g, b));
            br.Freeze();
            return br;
        }

        private static void AddGroup(Dictionary<string, Brush[]> map, Brush main, Brush fold, params string[] keys)
        {
            var pair = new Brush[] { main, fold };
            for (int i = 0; i < keys.Length; i++) map[keys[i]] = pair;
        }

        private static Dictionary<string, Brush[]> BuildPalette()
        {
            var m = new Dictionary<string, Brush[]>(StringComparer.OrdinalIgnoreCase);
            AddGroup(m, WordMain, WordFold, ".doc", ".docx", ".rtf", ".odt");
            AddGroup(m, ExcelMain, ExcelFold, ".xls", ".xlsx", ".csv", ".ods");
            AddGroup(m, PptMain, PptFold, ".ppt", ".pptx", ".odp");
            AddGroup(m, PdfMain, PdfFold, ".pdf");
            AddGroup(m, ImageMain, ImageFold, ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".svg", ".ico", ".tif", ".tiff");
            AddGroup(m, VideoMain, VideoFold, ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm");
            AddGroup(m, AudioMain, AudioFold, ".mp3", ".wav", ".flac", ".aac", ".ogg", ".m4a");
            AddGroup(m, ArchiveMain, ArchiveFold, ".zip", ".7z", ".rar", ".tar", ".gz", ".iso");
            AddGroup(m, CodeMain, CodeFold, ".ps1", ".cs", ".js", ".ts", ".py", ".html", ".css", ".json", ".xml", ".sql");
            AddGroup(m, ExecMain, ExecFold, ".exe", ".msi", ".dll", ".sys");
            return m;
        }

        internal static Brush ResolveBrush(string rawNameOrExt, bool isFold)
        {
            if (string.IsNullOrWhiteSpace(rawNameOrExt)) return isFold ? DefaultFold : DefaultMain;
            string s = rawNameOrExt.Trim();
            int parenIdx = s.IndexOf(" (", StringComparison.Ordinal);
            if (parenIdx > 0) s = s.Substring(0, parenIdx).Trim();

            Brush[] pair;
            if (ExtPalette.TryGetValue(s, out pair)) return isFold ? pair[1] : pair[0];
            int dot = s.LastIndexOf('.');
            if (dot >= 0 && dot < s.Length - 1 && ExtPalette.TryGetValue(s.Substring(dot), out pair))
                return isFold ? pair[1] : pair[0];
            return isFold ? DefaultFold : DefaultMain;
        }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return ResolveBrush(value as string, _isFold);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    internal static class FileIconResourceHelper
    {
        private static readonly ShellFileIconConverter ShellFileConv = new ShellFileIconConverter();
        private static readonly ShellDriveIconConverter ShellDriveConv = new ShellDriveIconConverter();
        private static readonly FileIconBrushConverter MainConv = new FileIconBrushConverter(false);
        private static readonly FileIconBrushConverter FoldConv = new FileIconBrushConverter(true);

        /// <summary>
        /// Enregistre les convertisseurs et icônes Shell Windows dans Application.Current.Resources
        /// avant le chargement de MainWindow.xaml (.NET 8 WPF & .NET Framework 4.8 PS1).
        /// </summary>
        internal static void EnsureRegistered()
        {
            var app = Application.Current;
            if (app == null) return;
            app.Resources["ShellFileIconConv"] = ShellFileConv;
            app.Resources["ShellDriveIconConv"] = ShellDriveConv;
            app.Resources["Win11ShellFolderImg"] = WindowsShellIconProvider.GetFolderIcon();
            app.Resources["Win11ShellGenericFileImg"] = WindowsShellIconProvider.GetGenericFileIcon();
            app.Resources["Win11ShellWordImg"] = WindowsShellIconProvider.GetFileIcon(".docx");
            app.Resources["Win11ShellCsvImg"] = WindowsShellIconProvider.GetFileIcon(".csv");
            app.Resources["FileIconMainConv"] = MainConv;
            app.Resources["FileIconFoldConv"] = FoldConv;
        }

        internal static Image CreateWin11DriveOrFolderIcon(string fullPath)
        {
            string p = (fullPath ?? "").Trim();
            ImageSource src = (p.Length >= 2 && p.Length <= 3 && p[1] == ':')
                ? WindowsShellIconProvider.GetDriveIcon(p)
                : WindowsShellIconProvider.GetFolderIcon();
            var img = new Image
            {
                Source = src,
                Width = 16,
                Height = 16,
                SnapsToDevicePixels = true,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            return img;
        }

        internal static Image CreateWin11FolderIcon()
        {
            var img = new Image
            {
                Source = WindowsShellIconProvider.GetFolderIcon(),
                Width = 16,
                Height = 16,
                SnapsToDevicePixels = true,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            return img;
        }

        internal static Image CreateWin11FileIcon(string nameOrExt)
        {
            var img = new Image
            {
                Source = string.IsNullOrEmpty(nameOrExt)
                    ? WindowsShellIconProvider.GetGenericFileIcon()
                    : WindowsShellIconProvider.GetFileIcon(nameOrExt),
                Width = 16,
                Height = 16,
                SnapsToDevicePixels = true,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            return img;
        }
    }

    /// <summary>
    /// Fabrique d'icônes vectorielles 16x16 en couleurs inspirées de TreeSize pour tous les onglets principaux.
    /// 100 % C# 5 compatible (.NET 4.8 / PS1 & .NET 8 WPF), brushes et géométries gelés en cache.
    /// </summary>
    internal static class TabHeaderIconFactory
    {
        private static Brush Br(byte r, byte g, byte b)
        {
            var br = new SolidColorBrush(Color.FromRgb(r, g, b));
            br.Freeze();
            return br;
        }

        private static System.Windows.Shapes.Path P(string data, Brush fill, Brush stroke, double strokeW)
        {
            var g = Geometry.Parse(data);
            if (g.CanFreeze) g.Freeze();
            return new System.Windows.Shapes.Path
            {
                Data = g,
                Fill = fill,
                Stroke = stroke,
                StrokeThickness = strokeW,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                IsHitTestVisible = false
            };
        }

        private static readonly Brush BlueMain = Br(59, 130, 196);     // #3B82C4 (TreeSize pie blue)
        private static readonly Brush BlueDeep = Br(37, 99, 235);      // #2563EB
        private static readonly Brush BlueWin = Br(0, 120, 212);       // #0078D4
        private static readonly Brush SkyBlue = Br(56, 189, 248);      // #38BDF8
        private static readonly Brush YellowPie = Br(250, 204, 21);    // #FACC15
        private static readonly Brush Amber = Br(245, 158, 11);        // #F59E0B
        private static readonly Brush AmberDark = Br(180, 83, 9);      // #B45309
        private static readonly Brush OrangeRed = Br(220, 68, 30);     // #DC441E
        private static readonly Brush RedArrow = Br(217, 56, 36);      // #D93824
        private static readonly Brush GreenMain = Br(22, 163, 74);     // #16A34A
        private static readonly Brush GreenBright = Br(16, 185, 129);  // #10B981
        private static readonly Brush Teal = Br(13, 148, 136);         // #0D9488
        private static readonly Brush Purple = Br(124, 58, 237);       // #7C3AED
        private static readonly Brush Skin = Br(234, 179, 130);        // #EAB382
        private static readonly Brush SkinDark = Br(180, 120, 76);     // #B4784C
        private static readonly Brush Slate = Br(100, 116, 139);       // #64748B
        private static readonly Brush SlateDark = Br(51, 65, 85);      // #334155
        private static readonly Brush SlateLight = Br(203, 213, 225);  // #CBD5E1
        private static readonly Brush Paper = Br(255, 255, 255);       // #FFFFFF

        internal static string StripLeadingEmoji(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            string s = text.Trim();
            int i = 0;
            while (i < s.Length)
            {
                char c = s[i];
                if (char.IsLetterOrDigit(c) || c == '(' || c == '[') break;
                i++;
            }
            string clean = i < s.Length ? s.Substring(i).Trim() : s;
            return string.IsNullOrEmpty(clean) ? s : clean;
        }

        internal static Canvas CreateTabIcon(string tag)
        {
            var c = new Canvas { Width = 16, Height = 16, IsHitTestVisible = false };
            string key = (tag ?? "").Trim();

            if (string.Equals(key, "Graphique", StringComparison.OrdinalIgnoreCase))
            {
                // Camembert 3 couleurs façon TreeSize (bleu, jaune, orange-rouge)
                c.Children.Add(P("M 8,8 L 8,1.5 A 6.5,6.5 0 1 1 2.8,11.8 Z", BlueMain, null, 0));
                c.Children.Add(P("M 7.4,7.4 L 2.2,4.4 A 6.4,6.4 0 0 1 7.4,1.3 Z", YellowPie, null, 0));
                c.Children.Add(P("M 7.2,8.1 L 2.3,11.6 A 6.4,6.4 0 0 1 1.9,5.1 Z", OrangeRed, null, 0));
            }
            else if (string.Equals(key, "Details", StringComparison.OrdinalIgnoreCase))
            {
                // Liste détaillée façon TreeSize (3 petites vignettes colorées + colonnes)
                c.Children.Add(P("M 1,2 H 5.5 V 14 H 1 Z", Paper, Slate, 0.8));
                c.Children.Add(P("M 2,3.2 H 4.5 V 5.4 H 2 Z", GreenBright, null, 0));
                c.Children.Add(P("M 2,6.8 H 4.5 V 9.0 H 2 Z", BlueMain, null, 0));
                c.Children.Add(P("M 2,10.4 H 4.5 V 12.6 H 2 Z", Amber, null, 0));
                c.Children.Add(P("M 7,3.5 H 14.8 M 7,5.2 H 12.2 M 7,7.5 H 14.8 M 7,9.2 H 13.0 M 7,11.5 H 14.8 M 7,13.2 H 11.5", null, Slate, 1.1));
            }
            else if (string.Equals(key, "Extensions", StringComparison.OrdinalIgnoreCase))
            {
                // Miniatures types de fichiers empilées façon TreeSize
                c.Children.Add(P("M 1.2,1.5 H 8.2 V 7.2 H 1.2 Z", Paper, Slate, 0.8));
                c.Children.Add(P("M 2,2.3 H 7.4 V 4.8 H 2 Z", SkyBlue, null, 0));
                c.Children.Add(P("M 2,6.4 L 4.2,4.1 L 6,5.6 L 7.4,4.7 V 6.4 Z", BlueMain, null, 0));
                c.Children.Add(P("M 9.8,3.2 H 14.8 M 9.8,5.4 H 13.4", null, Slate, 1.1));

                c.Children.Add(P("M 1.2,8.8 H 8.2 V 14.5 H 1.2 Z", Paper, Slate, 0.8));
                c.Children.Add(P("M 2,9.6 H 7.4 V 11.8 H 2 Z", YellowPie, null, 0));
                c.Children.Add(P("M 2,13.7 L 4.4,11.3 L 6.1,12.8 L 7.4,11.9 V 13.7 Z", GreenMain, null, 0));
                c.Children.Add(P("M 9.8,10.6 H 14.8 M 9.8,12.8 H 13.4", null, Slate, 1.1));
            }
            else if (string.Equals(key, "Age", StringComparison.OrdinalIgnoreCase))
            {
                // Calendrier en-tête bleu façon TreeSize
                c.Children.Add(P("M 1.5,3.2 H 14.5 V 14.2 A 1,1 0 0 1 13.5,15.2 H 2.5 A 1,1 0 0 1 1.5,14.2 Z", Paper, Slate, 0.9));
                c.Children.Add(P("M 1.5,3.2 A 1,1 0 0 1 2.5,2.2 H 13.5 A 1,1 0 0 1 14.5,3.2 V 5.8 H 1.5 Z", BlueWin, null, 0));
                c.Children.Add(P("M 4.5,1.1 V 3.6 M 11.5,1.1 V 3.6", null, SlateDark, 1.4));
                c.Children.Add(P("M 3.6,8 H 6.0 V 10.2 H 3.6 Z M 7.0,8 H 9.4 V 10.2 H 7.0 Z M 10.4,8 H 12.8 V 10.2 H 10.4 Z M 3.6,11.4 H 6.0 V 13.6 H 3.6 Z M 7.0,11.4 H 9.4 V 13.6 H 7.0 Z", SlateDark, null, 0));
                c.Children.Add(P("M 10.4,11.4 H 12.8 V 13.6 H 10.4 Z", OrangeRed, null, 0));
            }
            else if (string.Equals(key, "Proprietaires", StringComparison.OrdinalIgnoreCase))
            {
                // Deux utilisateurs vert + bleu façon TreeSize
                c.Children.Add(P("M 10.6,2.8 A 2.1,2.1 0 1 1 10.59,2.8 Z", Skin, SkinDark, 0.6));
                c.Children.Add(P("M 7.2,13.6 C 7.2,10.5 8.6,9.2 10.8,9.2 C 13.0,9.2 14.5,10.5 14.5,13.6 Z", BlueMain, BlueDeep, 0.6));
                c.Children.Add(P("M 5.6,3.8 A 2.2,2.2 0 1 1 5.59,3.8 Z", Skin, SkinDark, 0.6));
                c.Children.Add(P("M 1.5,14.4 C 1.5,11.1 3.1,9.7 5.6,9.7 C 8.1,9.7 9.7,11.1 9.7,14.4 Z", GreenMain, Teal, 0.6));
            }
            else if (string.Equals(key, "Top100", StringComparison.OrdinalIgnoreCase))
            {
                // Document blanc + flèche rouge vers le haut façon TreeSize
                c.Children.Add(P("M 4.8,1.3 H 10.6 L 14,4.7 V 14.5 H 4.8 Z", Paper, Slate, 0.85));
                c.Children.Add(P("M 10.6,1.3 L 14,4.7 H 10.6 Z", SlateLight, Slate, 0.7));
                c.Children.Add(P("M 6.8,7.2 H 12.2 M 6.8,9.5 H 12.2 M 6.8,11.8 H 10.8", null, Slate, 1.0));
                c.Children.Add(P("M 4.6,6.2 L 8.2,10.2 H 6.1 V 14.8 H 3.1 V 10.2 H 1.0 Z", RedArrow, null, 0));
            }
            else if (string.Equals(key, "Historique", StringComparison.OrdinalIgnoreCase))
            {
                // Graphique aires multicolores façon TreeSize (rouge, jaune, bleu)
                c.Children.Add(P("M 1.5,14.2 L 4.5,3.2 L 7.8,9.0 L 11.4,5.4 L 14.5,9.5 V 14.2 Z", OrangeRed, null, 0));
                c.Children.Add(P("M 1.5,14.2 L 5.6,8.0 L 8.8,3.6 L 12.2,9.2 L 14.5,7.4 V 14.2 Z", YellowPie, null, 0));
                c.Children.Add(P("M 1.5,14.2 L 2.8,7.6 L 6.2,10.2 L 9.8,5.2 L 14.5,12.2 V 14.2 Z", BlueMain, null, 0));
            }
            else if (string.Equals(key, "Cout", StringComparison.OrdinalIgnoreCase))
            {
                // Simulation coûts : barres émeraude + pièce dorée
                c.Children.Add(P("M 1.5,10 H 4.3 V 14.5 H 1.5 Z", GreenBright, null, 0));
                c.Children.Add(P("M 5.6,7.2 H 8.4 V 14.5 H 5.6 Z", BlueMain, null, 0));
                c.Children.Add(P("M 9.7,4.2 H 12.5 V 14.5 H 9.7 Z", Teal, null, 0));
                c.Children.Add(P("M 11.5,1.2 A 3.4,3.4 0 1 1 11.49,1.2 Z", YellowPie, AmberDark, 0.7));
            }
            else if (string.Equals(key, "Archivage", StringComparison.OrdinalIgnoreCase))
            {
                // Boîte d'archive ambre doré + flèche bleue
                c.Children.Add(P("M 1.4,2.2 H 14.6 V 5.4 H 1.4 Z", Amber, AmberDark, 0.7));
                c.Children.Add(P("M 2.3,5.4 H 13.7 V 13.8 A 0.9,0.9 0 0 1 12.8,14.7 H 3.2 A 0.9,0.9 0 0 1 2.3,13.8 Z", YellowPie, AmberDark, 0.7));
                c.Children.Add(P("M 8,6.8 V 12.2 M 5.6,10 L 8,12.5 L 10.4,10", null, BlueDeep, 1.6));
            }
            else if (string.Equals(key, "Anomalies", StringComparison.OrdinalIgnoreCase))
            {
                // Triangle d'avertissement ambre + point d'exclamation
                c.Children.Add(P("M 8,1.6 L 14.8,14.0 H 1.2 Z", YellowPie, AmberDark, 0.9));
                c.Children.Add(P("M 8,5.6 V 10.0", null, SlateDark, 1.7));
                c.Children.Add(P("M 8,11.6 A 0.9,0.9 0 1 1 7.99,11.6 Z", SlateDark, null, 0));
            }
            else if (string.Equals(key, "Doublons", StringComparison.OrdinalIgnoreCase))
            {
                // Deux documents jumeaux superposés bleu ciel & bleu roi
                c.Children.Add(P("M 1.8,1.5 H 8.8 L 10.8,3.5 V 11.5 H 1.8 Z", SkyBlue, BlueMain, 0.7));
                c.Children.Add(P("M 5.4,4.2 H 12.2 L 14.4,6.4 V 14.5 H 5.4 Z", Paper, BlueDeep, 0.9));
                c.Children.Add(P("M 7.2,8.4 H 12.4 M 7.2,10.6 H 12.4 M 7.2,12.6 H 10.8", null, BlueMain, 1.0));
            }
            else if (string.Equals(key, "Comparaison", StringComparison.OrdinalIgnoreCase))
            {
                // Double flèche de comparaison émeraude / bleu
                c.Children.Add(P("M 2,5.2 H 12.6 M 9.5,2.4 L 13.0,5.2 L 9.5,8.0", null, GreenMain, 1.8));
                c.Children.Add(P("M 14,10.8 H 3.4 M 6.5,8.0 L 3.0,10.8 L 6.5,13.6", null, BlueDeep, 1.8));
            }
            else if (string.Equals(key, "ExportsIA", StringComparison.OrdinalIgnoreCase))
            {
                // Étoile IA violet/cyan + plateau d'export bleu
                c.Children.Add(P("M 8,1.0 L 9.5,5.3 L 13.8,6.8 L 9.5,8.3 L 8,12.6 L 6.5,8.3 L 2.2,6.8 L 6.5,5.3 Z", Purple, null, 0));
                c.Children.Add(P("M 13.2,1.6 L 13.8,3.2 L 15.4,3.8 L 13.8,4.4 L 13.2,6.0 L 12.6,4.4 L 11.0,3.8 L 12.6,3.2 Z", SkyBlue, null, 0));
                c.Children.Add(P("M 2.5,12.8 V 14.5 H 13.5 V 12.8", null, BlueWin, 1.6));
            }
            else if (string.Equals(key, "Changelog", StringComparison.OrdinalIgnoreCase))
            {
                // Bloc-notes notes de version avec puces colorées
                c.Children.Add(P("M 2.4,1.6 H 13.6 V 14.4 H 2.4 Z", Paper, Slate, 0.85));
                c.Children.Add(P("M 2.4,1.6 H 13.6 V 4.4 H 2.4 Z", Teal, null, 0));
                c.Children.Add(P("M 4.2,6.6 H 5.6 V 8.0 H 4.2 Z", BlueDeep, null, 0));
                c.Children.Add(P("M 4.2,9.4 H 5.6 V 10.8 H 4.2 Z", Amber, null, 0));
                c.Children.Add(P("M 4.2,12.0 H 5.6 V 13.4 H 4.2 Z", GreenBright, null, 0));
                c.Children.Add(P("M 7.0,7.3 H 12.0 M 7.0,10.1 H 11.4 M 7.0,12.7 H 10.4", null, Slate, 1.1));
            }
            else if (string.Equals(key, "Aide", StringComparison.OrdinalIgnoreCase))
            {
                // Cercle d'aide bleu Windows + point d'interrogation blanc
                c.Children.Add(P("M 8,1.3 A 6.7,6.7 0 1 1 7.99,1.3 Z", BlueWin, BlueDeep, 0.6));
                c.Children.Add(P("M 6.0,6.2 C 6.0,4.7 7.0,4.0 8.2,4.0 C 9.4,4.0 10.2,4.7 10.2,5.8 C 10.2,6.7 9.6,7.2 8.7,7.7 C 8.1,8.0 8.0,8.4 8.0,9.2", null, Paper, 1.6));
                c.Children.Add(P("M 8.0,11.2 A 0.9,0.9 0 1 1 7.99,11.2 Z", Paper, null, 0));
            }
            else if (string.Equals(key, "QuickStart", StringComparison.OrdinalIgnoreCase))
            {
                // Fusée démarrage rapide (bleu / cyan / flamme orange-jaune)
                c.Children.Add(P("M 8,1.2 C 11.2,3.4 11.8,7.4 10.4,11.2 H 5.6 C 4.2,7.4 4.8,3.4 8,1.2 Z", BlueWin, BlueDeep, 0.6));
                c.Children.Add(P("M 8,4.6 A 1.5,1.5 0 1 1 7.99,4.6 Z", SkyBlue, Paper, 0.6));
                c.Children.Add(P("M 5.4,8.6 L 2.5,11.5 L 5.6,11.2 Z M 10.6,8.6 L 13.5,11.5 L 10.4,11.2 Z", OrangeRed, null, 0));
                c.Children.Add(P("M 6.4,11.6 L 8,15.0 L 9.6,11.6 Z", YellowPie, OrangeRed, 0.6));
            }
            else if (string.Equals(key, "SharePoint", StringComparison.OrdinalIgnoreCase))
            {
                // Nuage SharePoint / OneDrive dégradé bleu-cyan-turquoise
                c.Children.Add(P("M 4.4,12.8 H 12.2 A 2.8,2.8 0 0 0 12.6,7.3 A 4.0,4.0 0 0 0 5.0,6.2 A 3.2,3.2 0 0 0 4.4,12.8 Z", SkyBlue, BlueWin, 0.8));
                c.Children.Add(P("M 9.2,9.2 A 2.6,2.6 0 1 1 9.19,9.2 Z", Teal, Paper, 0.6));
            }
            else if (string.Equals(key, "Shortcuts", StringComparison.OrdinalIgnoreCase))
            {
                // Clavier / raccourcis couleur (ardoise + touches bleu/vert/ambre)
                c.Children.Add(P("M 1.2,3.6 H 14.8 V 12.6 H 1.2 Z", SlateLight, SlateDark, 0.8));
                c.Children.Add(P("M 2.6,5.2 H 5.0 V 7.2 H 2.6 Z", BlueWin, null, 0));
                c.Children.Add(P("M 6.2,5.2 H 8.6 V 7.2 H 6.2 Z", GreenMain, null, 0));
                c.Children.Add(P("M 9.8,5.2 H 13.4 V 7.2 H 9.8 Z", Amber, null, 0));
                c.Children.Add(P("M 2.6,8.6 H 4.8 V 10.8 H 2.6 Z M 5.8,8.6 H 10.6 V 10.8 H 5.8 Z M 11.6,8.6 H 13.4 V 10.8 H 11.6 Z", SlateDark, null, 0));
            }
            else if (string.Equals(key, "Security", StringComparison.OrdinalIgnoreCase))
            {
                // Bouclier sécurité émeraude + coche blanche
                c.Children.Add(P("M 8,1.3 L 13.8,3.6 V 8.0 C 13.8,11.6 11.2,13.9 8,15.0 C 4.8,13.9 2.2,11.6 2.2,8.0 V 3.6 Z", GreenMain, Teal, 0.7));
                c.Children.Add(P("M 5.2,8.2 L 7.2,10.2 L 11.0,6.0", null, Paper, 1.7));
            }
            else if (string.Equals(key, "TabsGuide", StringComparison.OrdinalIgnoreCase))
            {
                // Onglets multicolores empilés
                c.Children.Add(P("M 1.4,4.2 H 5.6 V 6.6 H 1.4 Z", BlueWin, null, 0));
                c.Children.Add(P("M 6.0,4.2 H 10.2 V 6.6 H 6.0 Z", GreenBright, null, 0));
                c.Children.Add(P("M 10.6,4.2 H 14.6 V 6.6 H 10.6 Z", Amber, null, 0));
                c.Children.Add(P("M 1.4,6.4 H 14.6 V 13.8 H 1.4 Z", Paper, Slate, 0.85));
                c.Children.Add(P("M 3.2,8.8 H 12.8 M 3.2,11.2 H 10.2", null, BlueMain, 1.2));
            }
            else if (string.Equals(key, "TipBulb", StringComparison.OrdinalIgnoreCase))
            {
                // Ampoule dorée Tips
                c.Children.Add(P("M 8,1.5 A 4.4,4.4 0 0 0 5.3,9.4 V 11.2 H 10.7 V 9.4 A 4.4,4.4 0 0 0 8,1.5 Z", YellowPie, AmberDark, 0.8));
                c.Children.Add(P("M 6.0,11.6 H 10.0 V 13.6 H 6.0 Z", Slate, null, 0));
                c.Children.Add(P("M 6.8,13.8 H 9.2", null, SlateDark, 1.2));
            }
            else
            {
                c.Children.Add(P("M 2,3 H 14 V 13 H 2 Z", BlueMain, null, 0));
            }

            return c;
        }

        internal static StackPanel BuildTabHeader(string tag, string rawLabel)
        {
            var sp = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            var icon = CreateTabIcon(tag);
            icon.Margin = new Thickness(0, 0, 6, 0);
            icon.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(icon);
            sp.Children.Add(new TextBlock
            {
                Text = StripLeadingEmoji(rawLabel),
                VerticalAlignment = VerticalAlignment.Center
            });
            return sp;
        }

        internal static StackPanel BuildShellIconLabel(ImageSource icon, string rawLabel, double size)
        {
            var sp = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            var img = new Image
            {
                Source = icon ?? WindowsShellIconProvider.GetFolderIcon(),
                Width = size,
                Height = size,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center,
                SnapsToDevicePixels = true,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            sp.Children.Add(img);
            sp.Children.Add(new TextBlock
            {
                Text = StripLeadingEmoji(rawLabel),
                VerticalAlignment = VerticalAlignment.Center
            });
            return sp;
        }

        internal static void UpgradeMenuItemShellIcon(MenuItem mi)
        {
            if (mi == null) return;
            string raw = mi.Header as string;
            if (string.IsNullOrEmpty(raw)) return;
            if (raw.StartsWith("📂", StringComparison.Ordinal) || raw.StartsWith("📁", StringComparison.Ordinal))
            {
                mi.Header = BuildShellIconLabel(WindowsShellIconProvider.GetFolderIcon(), raw, 15);
            }
            else if (raw.StartsWith("📄", StringComparison.Ordinal))
            {
                mi.Header = BuildShellIconLabel(WindowsShellIconProvider.GetGenericFileIcon(), raw, 15);
            }
        }
    }
}
