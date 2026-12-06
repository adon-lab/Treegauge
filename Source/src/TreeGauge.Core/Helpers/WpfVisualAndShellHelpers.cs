using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace TreeGaugeCore
{

    public static class ThemeHelper
    {
        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static void SetTitleBarDarkMode(IntPtr hwnd, bool dark)
        {
            if (hwnd == IntPtr.Zero) return;
            int useDark = dark ? 1 : 0;
            try
            {
                if (DwmSetWindowAttribute(hwnd, 20, ref useDark, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(hwnd, 19, ref useDark, sizeof(int));
                }
            }
            catch { }
        }
    }

    public static class WpfVisualHelper
    {
        public static FolderNode FindFolderNodeFromHit(DependencyObject hit)
        {
            DependencyObject curr = hit;
            while (curr != null)
            {
                var fe = curr as FrameworkElement;
                if (fe != null && fe.DataContext is FolderNode)
                {
                    return (FolderNode)fe.DataContext;
                }
                if (curr is Visual || curr is System.Windows.Media.Media3D.Visual3D)
                {
                    curr = VisualTreeHelper.GetParent(curr);
                }
                else
                {
                    curr = LogicalTreeHelper.GetParent(curr);
                }
            }
            return null;
        }

        public static bool IsRectVisibleOnAnyScreen(double left, double top, double width, double height)
        {
            if (double.IsNaN(left) || double.IsNaN(top) || width < 300 || height < 200) return false;
            double vLeft = SystemParameters.VirtualScreenLeft;
            double vTop = SystemParameters.VirtualScreenTop;
            double vRight = vLeft + SystemParameters.VirtualScreenWidth;
            double vBottom = vTop + SystemParameters.VirtualScreenHeight;
            double rRight = left + width;
            double rBottom = top + height;
            double interW = Math.Min(vRight, rRight) - Math.Max(vLeft, left);
            double interH = Math.Min(vBottom, rBottom) - Math.Max(vTop, top);
            return (interW >= 120.0 && interH >= 80.0);
        }

        public static System.Windows.Controls.DataGridRow FindDataGridRowFromHit(DependencyObject hit)
        {
            DependencyObject curr = hit;
            while (curr != null)
            {
                var row = curr as System.Windows.Controls.DataGridRow;
                if (row != null) return row;
                if (curr is Visual || curr is System.Windows.Media.Media3D.Visual3D)
                {
                    curr = VisualTreeHelper.GetParent(curr);
                }
                else
                {
                    curr = LogicalTreeHelper.GetParent(curr);
                }
            }
            return null;
        }

        public static bool IsInsideCheckBox(DependencyObject hit)
        {
            DependencyObject curr = hit;
            while (curr != null)
            {
                if (curr is System.Windows.Controls.Primitives.ToggleButton) return true;
                if (curr is Visual || curr is System.Windows.Media.Media3D.Visual3D)
                {
                    curr = VisualTreeHelper.GetParent(curr);
                }
                else
                {
                    curr = LogicalTreeHelper.GetParent(curr);
                }
            }
            return false;
        }
    }

    public static class TabDragHelper
    {
        private const string DragFormat = "TreeGaugeTabItemDrag";
        private static readonly Brush DropIndicatorBrush;
        public static bool IsReordering { get; private set; }

        static TabDragHelper()
        {
            var b = new SolidColorBrush(Color.FromRgb(37, 99, 235));
            b.Freeze();
            DropIndicatorBrush = b;
        }

        private class Controller
        {
            private readonly System.Windows.Controls.TabControl _tc;
            private readonly Action _onOrderChanged;
            private Point _startPoint;
            private System.Windows.Controls.TabItem _candidate;
            private System.Windows.Controls.TabItem _hoveredTarget;
            private bool _isDragging;

            public Controller(System.Windows.Controls.TabControl tc, Action onOrderChanged)
            {
                _tc = tc;
                _onOrderChanged = onOrderChanged;
                _tc.AllowDrop = true;
                _tc.PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
                _tc.PreviewMouseMove += OnPreviewMouseMove;
                _tc.PreviewMouseLeftButtonUp += OnPreviewMouseLeftButtonUp;
                _tc.PreviewDragOver += OnPreviewDragOver;
                _tc.PreviewDragLeave += OnPreviewDragLeave;
                _tc.PreviewDrop += OnPreviewDrop;
            }

            private System.Windows.Controls.TabItem FindTabItem(DependencyObject origin)
            {
                DependencyObject curr = origin;
                while (curr != null && curr != _tc)
                {
                    var ti = curr as System.Windows.Controls.TabItem;
                    if (ti != null && System.Windows.Controls.ItemsControl.ItemsControlFromItemContainer(ti) == _tc)
                    {
                        return ti;
                    }
                    if (curr is Visual || curr is System.Windows.Media.Media3D.Visual3D)
                    {
                        curr = VisualTreeHelper.GetParent(curr);
                    }
                    else
                    {
                        curr = LogicalTreeHelper.GetParent(curr);
                    }
                }
                return null;
            }

            private void ClearDropVisual()
            {
                if (_hoveredTarget != null)
                {
                    if (_hoveredTarget.Template != null)
                    {
                        var bd = _hoveredTarget.Template.FindName("TabBd", _hoveredTarget) as System.Windows.Controls.Border;
                        if (bd != null)
                        {
                            bd.BorderBrush = null;
                            bd.BorderThickness = new Thickness(0);
                        }
                    }
                    _hoveredTarget = null;
                }
            }

            private void ShowDropVisual(System.Windows.Controls.TabItem target, bool insertAfter)
            {
                if (_hoveredTarget != target)
                {
                    ClearDropVisual();
                    _hoveredTarget = target;
                }
                if (target != null && target.Template != null)
                {
                    var bd = target.Template.FindName("TabBd", target) as System.Windows.Controls.Border;
                    if (bd != null)
                    {
                        bd.BorderBrush = DropIndicatorBrush;
                        bd.BorderThickness = insertAfter ? new Thickness(0, 0, 3, 0) : new Thickness(3, 0, 0, 0);
                    }
                }
            }

            private void OnPreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
            {
                var ti = FindTabItem(e.OriginalSource as DependencyObject);
                if (ti != null)
                {
                    _candidate = ti;
                    _startPoint = e.GetPosition(_tc);
                }
                else
                {
                    _candidate = null;
                }
            }

            private void OnPreviewMouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
            {
                _candidate = null;
            }

            private void OnPreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
            {
                if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed)
                {
                    _candidate = null;
                    return;
                }
                if (_candidate == null || _isDragging) return;

                Point pos = e.GetPosition(_tc);
                if (Math.Abs(pos.X - _startPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(pos.Y - _startPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
                {
                    return;
                }

                var dragged = _candidate;
                _candidate = null;
                _isDragging = true;
                double prevOpacity = dragged.Opacity;
                dragged.Opacity = 0.45;
                try
                {
                    var data = new DataObject(DragFormat, dragged);
                    DragDrop.DoDragDrop(dragged, data, DragDropEffects.Move);
                }
                catch { }
                finally
                {
                    dragged.Opacity = prevOpacity;
                    ClearDropVisual();
                    _isDragging = false;
                }
            }

            private void OnPreviewDragOver(object sender, DragEventArgs e)
            {
                if (!e.Data.GetDataPresent(DragFormat)) return;
                var sourceTab = e.Data.GetData(DragFormat) as System.Windows.Controls.TabItem;
                var targetTab = FindTabItem(e.OriginalSource as DependencyObject);

                if (sourceTab != null && targetTab != null && targetTab != sourceTab)
                {
                    bool insertAfter = e.GetPosition(targetTab).X >= (targetTab.ActualWidth / 2.0);
                    ShowDropVisual(targetTab, insertAfter);
                    e.Effects = DragDropEffects.Move;
                }
                else if (sourceTab != null && targetTab == sourceTab)
                {
                    ClearDropVisual();
                    e.Effects = DragDropEffects.Move;
                }
                else
                {
                    ClearDropVisual();
                    e.Effects = DragDropEffects.None;
                }
                e.Handled = true;
            }

            private void OnPreviewDragLeave(object sender, DragEventArgs e)
            {
                if (!e.Data.GetDataPresent(DragFormat)) return;
                var leavingTab = FindTabItem(e.OriginalSource as DependencyObject);
                if (leavingTab == null || leavingTab == _hoveredTarget)
                {
                    ClearDropVisual();
                }
            }

            private void OnPreviewDrop(object sender, DragEventArgs e)
            {
                if (!e.Data.GetDataPresent(DragFormat)) return;
                var sourceTab = e.Data.GetData(DragFormat) as System.Windows.Controls.TabItem;
                var targetTab = FindTabItem(e.OriginalSource as DependencyObject);
                ClearDropVisual();
                e.Handled = true;

                if (sourceTab == null || targetTab == null || sourceTab == targetTab) return;

                int sourceIdx = _tc.Items.IndexOf(sourceTab);
                int targetIdx = _tc.Items.IndexOf(targetTab);
                if (sourceIdx < 0 || targetIdx < 0) return;

                bool insertAfter = e.GetPosition(targetTab).X >= (targetTab.ActualWidth / 2.0);
                int newIdx = targetIdx + (insertAfter ? 1 : 0);
                if (sourceIdx < newIdx) newIdx--;
                if (newIdx < 0) newIdx = 0;
                if (newIdx >= _tc.Items.Count) newIdx = _tc.Items.Count - 1;
                if (newIdx == sourceIdx) return;

                IsReordering = true;
                try
                {
                    _tc.Items.RemoveAt(sourceIdx);
                    _tc.Items.Insert(newIdx, sourceTab);
                    _tc.SelectedItem = sourceTab;
                }
                finally
                {
                    IsReordering = false;
                }

                if (_onOrderChanged != null) _onOrderChanged();
            }
        }

        public static void Attach(System.Windows.Controls.TabControl tabControl, Action onOrderChanged)
        {
            if (tabControl == null) return;
            new Controller(tabControl, onOrderChanged);
        }
    }

    public static class ShellHelper
    {
        public static bool OpenInExplorer(string fullPath, bool isDir)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return false;
            string clean = fullPath.Trim().Trim('"');
            if (clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    Process.Start(new ProcessStartInfo { FileName = clean, UseShellExecute = true });
                    return true;
                }
                catch { return false; }
            }
            string explorerExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

            try
            {
                if (clean.Length < 255)
                {
                    if (isDir && Directory.Exists(clean))
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = explorerExe,
                            Arguments = "\"" + clean + "\"",
                            UseShellExecute = false
                        });
                        return true;
                    }

                    if (!isDir && File.Exists(clean))
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = explorerExe,
                            Arguments = "/select,\"" + clean + "\"",
                            UseShellExecute = false
                        });
                        return true;
                    }

                    if (Directory.Exists(clean))
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = explorerExe,
                            Arguments = "\"" + clean + "\"",
                            UseShellExecute = false
                        });
                        return true;
                    }
                }

                // Repli pour chemins longs (> 255 car.) ou fichier introuvable : remonte au parent accessible
                string candidate = clean;
                while (!string.IsNullOrEmpty(candidate))
                {
                    int idx = candidate.LastIndexOf('\\');
                    if (idx <= 2) break;
                    candidate = candidate.Substring(0, idx);
                    if (candidate.Length < 248 && Directory.Exists(candidate))
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = explorerExe,
                            Arguments = "\"" + candidate + "\"",
                            UseShellExecute = false
                        });
                        return true;
                    }
                }
            }
            catch { }

            return false;
        }

        private static readonly HashSet<string> DangerousExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".exe", ".com", ".bat", ".cmd", ".ps1", ".psm1", ".psd1",
            ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta",
            ".msi", ".msp", ".mst", ".scr", ".lnk", ".cpl", ".jar", ".reg",
            ".chm", ".settingcontent-ms", ".application", ".appref-ms",
            ".pif", ".msc", ".inf", ".url", ".scf", ".iso", ".img", ".vhd", ".vhdx",
            ".dll", ".ocx", ".sys"
        };

        public static bool IsDangerousExecutableExtension(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return false;
            try
            {
                string trimmed = fullPath.Trim().TrimEnd('.', ' ');
                string ext = Path.GetExtension(trimmed);
                return !string.IsNullOrEmpty(ext) && DangerousExtensions.Contains(ext);
            }
            catch { return true; }
        }

        public static bool IsNetworkPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string p = path.Trim();
            if (p.StartsWith(@"\\", StringComparison.Ordinal) ||
                p.StartsWith("//", StringComparison.Ordinal) ||
                p.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            try
            {
                string root = Path.GetPathRoot(p);
                if (!string.IsNullOrEmpty(root))
                {
                    if (root.StartsWith(@"\\", StringComparison.Ordinal)) return true;
                    if (root.Length >= 2 && root[1] == ':')
                    {
                        var di = new DriveInfo(root);
                        return di.DriveType == DriveType.Network;
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool OpenFileWithDefaultApp(string fullPath)
        {
            return OpenFileWithDefaultApp(fullPath, false);
        }

        public static bool OpenFileWithDefaultApp(string fullPath, bool allowDangerous)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return false;
            if (fullPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                Uri u;
                if (Uri.TryCreate(fullPath.Trim(), UriKind.Absolute, out u) &&
                    string.Equals(u.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
                    string.IsNullOrEmpty(u.UserInfo))
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo { FileName = u.AbsoluteUri, UseShellExecute = true });
                        return true;
                    }
                    catch { return false; }
                }
                return false;
            }
            if (fullPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return false;
            if (!File.Exists(fullPath)) return false;
            if (!allowDangerous && IsDangerousExecutableExtension(fullPath)) return false;
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = fullPath,
                    UseShellExecute = true
                });
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static Task<List<DriveDisplayItem>> LoadDrivesAsync()
        {
            return Task.Run(() =>
            {
                DriveInfo[] drives;
                try { drives = DriveInfo.GetDrives(); }
                catch { return new List<DriveDisplayItem>(); }

                var tasks = new Task<DriveDisplayItem>[drives.Length];
                for (int i = 0; i < drives.Length; i++)
                {
                    var d = drives[i];
                    tasks[i] = Task.Run(() =>
                    {
                        try
                        {
                            if (!d.IsReady) return null;
                            long total = d.TotalSize;
                            if (total <= 0) return null;
                            long free = d.AvailableFreeSpace;
                            double pct = Math.Round(((double)free / (double)total) * 100.0, 1);
                            return new DriveDisplayItem
                            {
                                Name = d.Name,
                                TotalStr = FolderNode.FormatBytes(total),
                                FreeStr = FolderNode.FormatBytes(free),
                                FreePct = pct,
                                FreePctStr = pct.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture) + " %"
                            };
                        }
                        catch { return null; }
                    });
                }

                try { Task.WaitAll(tasks, 4000); } catch { }

                var list = new List<DriveDisplayItem>();
                for (int i = 0; i < tasks.Length; i++)
                {
                    if (tasks[i].IsCompleted && !tasks[i].IsFaulted && tasks[i].Result != null)
                    {
                        list.Add(tasks[i].Result);
                    }
                }
                return list;
            });
        }
    }

}
